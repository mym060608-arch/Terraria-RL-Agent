"""流式审计记录；损坏尾部必须报告，禁止悄悄拼接。"""
from collections import deque
from datetime import datetime, timezone
from pathlib import Path
import json
import os
import uuid

import gymnasium as gym
import numpy as np
from rl_agent.observation_v2_layout import field_range
from rl_agent.terraria_env import EpisodeInterrupted


def now():
    return datetime.now(timezone.utc).isoformat()


def clean(value):
    if isinstance(value, np.ndarray):
        return value.tolist()
    if isinstance(value, np.generic):
        return value.item()
    if isinstance(value, dict):
        return {k: clean(v) for k, v in value.items()}
    if isinstance(value, (list, tuple, deque)):
        return [clean(v) for v in value]
    return value


def atomic_json(path, value):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_name(path.name + ".tmp")
    with temp.open("w", encoding="utf-8") as f:
        json.dump(clean(value), f, ensure_ascii=False, allow_nan=False, indent=2)
        f.flush()
        os.fsync(f.fileno())
    os.replace(temp, path)


def read_jsonl(path):
    with Path(path).open(encoding="utf-8") as f:
        for number, line in enumerate(f, 1):
            if not line.endswith("\n"):
                raise ValueError(f"incomplete JSONL tail: {path}:{number}")
            try:
                yield json.loads(line)
            except ValueError as exc:
                raise ValueError(f"corrupt JSONL: {path}:{number}") from exc


class Store:
    def __init__(self, root):
        self.root = Path(root)
        self.root.mkdir(parents=True, exist_ok=False)
        self.checkpoint = None

    def append(self, name, value, max_bytes=None):
        path = self.root / (name + ".jsonl")
        path.parent.mkdir(parents=True, exist_ok=True)
        payload = json.dumps(clean(value), ensure_ascii=False, allow_nan=False) + "\n"
        if max_bytes is not None and (path.stat().st_size if path.exists() else 0) + len(payload.encode()) > max_bytes:
            return False
        with path.open("a", encoding="utf-8") as f:
            f.write(payload)
            f.flush()
        return True


def summary(obs, info):
    fields = {}
    # 保存策略编码值和有效性，不将归一化数值冒充物理单位。
    for name in ("player_values", "player_masks", "movement_values", "movement_masks", "target_values", "target_masks", "projectile_slots",
                 "projectile_slots_present", "projectile_coverage_complete", "projectile_hazard_unknown",
                 "environment_hazard", "environment_hazard_known", "environment_hazard_error"):
        offset, length = field_range(name)
        fields[name] = obs[offset:offset + length].tolist()
    return {"encoding": "policy-normalization-1", "fields": fields,
            "quality": info.get("quality_summary"), "metadata": info.get("observation_metadata"),
            "best_progress": float(obs[-3]), "position_x_px": info.get("position_x_px")}


class RecordedEnv(gym.Wrapper):
    def __init__(self, env, config, store):
        super().__init__(env)
        self.config, self.store = config, store
        self.active = False
        self.total_complete = 0
        self.completed = deque(maxlen=100)
        self.window = deque(maxlen=config.death_window)
        self.last_summary = None
        self.death_stopped = False

    def reset(self, **kwargs):
        if self.death_stopped:
            raise EpisodeInterrupted("training_stopped_after_death")
        if self.active:
            self.interrupt("explicit_reset")
        self.episode_id = uuid.uuid4().hex
        self.started = now()
        self.steps, self.reward, self.progress = 0, 0.0, 0.0
        self.action_counts = {str(a): 0 for a in range(3)}
        self.window.clear()
        self.last_summary = None
        self.active = True
        try:
            obs, info = self.env.reset(**kwargs)
            self.previous_observation = obs.copy()
            self.last_summary = summary(obs, info)
            return obs, info
        except BaseException as exc:
            self.interrupt(str(exc))
            raise

    def step(self, action):
        if self.death_stopped:
            raise EpisodeInterrupted("training_stopped_after_death")
        try:
            obs, reward, terminated, truncated, info = self.env.step(action)
        except BaseException as exc:
            self.interrupt(str(exc))
            raise
        self.steps += 1
        self.action_counts[str(int(action))] += 1
        self.reward += float(reward)
        self.last_summary = summary(obs, info)
        self.progress = max(self.progress, self.last_summary["best_progress"])
        record = {"step": self.steps, "action": int(action), "reward": float(reward), "state": self.last_summary}
        self.window.append(record)
        if self.config.data_level == "detailed" and self.steps % self.config.trajectory_interval == 0:
            self.store.append("trajectories/sampled", {**record, "episode_id": self.episode_id, "observation": obs,
                              "previous_observation": self.previous_observation,
                              "terminated": terminated, "truncated": truncated}, self.config.trajectory_max_bytes)
        self.previous_observation = obs.copy()
        if terminated or truncated:
            reason = info.get("end_reason") or ("terminated" if terminated else "truncated")
            self.finish(reason, True, terminated, truncated)
            if reason == "player_dead" and terminated and info.get("terminal", {}).get("cause") == "death" and info["terminal"].get("evidence"):
                # 跨回合保留，不能因角色复活或 SB3 自动 reset 清除。
                self.death_stopped = True
                death = {"episode_id": self.episode_id, "reward": self.reward, "evidence": info["terminal"],
                         "last_observed": self.last_summary, "window": list(self.window),
                         "action_counts": {str(a): sum(r["action"] == a for r in self.window) for a in range(3)},
                         "cause": "unknown", "limitations": "仅有限观测窗口；无法判定致死来源或因果；不是策略文字记忆"}
                self.store.append("events/deaths", death)
        return obs, reward, terminated, truncated, info

    def finish(self, reason, complete, terminated=False, truncated=False):
        row = {"experiment_id": self.store.root.name, "episode_id": self.episode_id,
               "config_fingerprint": self.config.fingerprint(), "task": "movement-generalization-1",
               "observation": "policy-observation-1", "started": self.started, "ended": now(),
               "steps": self.steps, "reward": self.reward, "max_progress": self.progress,
               "action_counts": dict(self.action_counts),
               "reason": reason, "complete": complete, "terminated": terminated, "truncated": truncated,
               "checkpoint": self.store.checkpoint, "last_observed": self.last_summary}
        self.store.append("metrics/episodes", row)
        if self.config.data_level != "minimal":
            self.store.append("summaries/episode_summaries", {**row, "window": list(self.window)})
        self.completed.append(row)
        self.total_complete += int(complete)
        self.active = False

    def interrupt(self, reason):
        if self.active:
            self.finish(reason, False)
            self.store.append("events/interruptions", {"episode_id": self.episode_id, "reason": reason, "time": now()})

    def close(self):
        try:
            self.interrupt("session_closed")
        finally:
            self.env.close()
