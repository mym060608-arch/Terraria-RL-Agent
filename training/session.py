"""单实例训练会话；失败 rollout 不重用，检查点仅在优化完成后发布。"""
from dataclasses import asdict
from pathlib import Path
import importlib.metadata
import json
import os
import random
import sys
import time
import uuid
import zipfile

import numpy as np
from .toolkit_config import TrainConfig, compatibility
from .records import Store, RecordedEnv, atomic_json, now
from .experiment import git_state


def dependencies():
    result = {}
    for name in ("gymnasium", "numpy", "torch", "stable-baselines3", "tensorboard"):
        try:
            result[name] = importlib.metadata.version(name)
        except importlib.metadata.PackageNotFoundError:
            result[name] = None
    return result


def require_framework():
    missing = [k for k, v in dependencies().items() if v is None]
    if missing:
        raise RuntimeError("缺少训练依赖: " + ", ".join(missing) + "; 见 docs/phase-04-t01-training-toolkit.md 安装步骤")
    from stable_baselines3 import PPO
    return PPO


def make_env(config):
    exp = config.validate()
    if config.backend == "synthetic":
        from .synthetic import SyntheticMovementEnv
        return SyntheticMovementEnv(exp, seed=exp.seed)
    from .game_env import TrainingTerrariaEnv
    from rl_agent.movement_reward import MovementRewardConfig
    fields = exp.env.to_dict()
    fields.pop("num_envs")
    return TrainingTerrariaEnv(**fields, reward_config=MovementRewardConfig(**exp.reward.to_dict()))


def await_authorization(env, config):
    """仅首次连接等待人工 enable；没有自动重连、发动作或修改授权。"""
    if config.backend != "game":
        return
    from rl_agent.terraria_env import EpisodeInterrupted
    env.client.connect()
    deadline = time.monotonic() + config.authorization_timeout
    identity = None
    while time.monotonic() < deadline:
        status = env._status()
        if identity is None:
            # 首个响应说明服务端已完成 accept 撤权，避免终端提示早于撤权。
            print("TCP 已连接。请在游戏内执行 /rlbridge enable，关闭聊天框并保持游戏焦点。", flush=True)
        current = (status["transport_instance_id"], status["action_world_id"])
        if identity is not None and current != identity:
            raise EpisodeInterrupted("authorization_identity_changed")
        identity = current
        if status["enabled"] and status["safe"]:
            return
        time.sleep(0.2)
    raise EpisodeInterrupted("authorization_timeout")


def checkpoint_metadata(path, config=None):
    path = Path(path)
    if path.suffix == ".json":
        ref = json.loads(path.read_text(encoding="utf-8"))["file"]
        if Path(ref).name != ref:
            raise ValueError("invalid checkpoint pointer")
        path = path.parent / ref
    with zipfile.ZipFile(path) as archive:
        meta = json.loads(archive.read("toolkit.json"))
    saved = TrainConfig(**meta["config"])
    saved.validate()
    if meta.get("schema") != "ppo-checkpoint-1" or meta["compatibility"] != compatibility(config or saved):
        raise ValueError("checkpoint contract/config incompatible")
    if meta["dependencies"] != dependencies():
        raise ValueError("checkpoint dependency versions differ; install recorded versions")
    if config is not None and saved.validate().seed != config.validate().seed:
        raise ValueError("checkpoint seed incompatible")
    return path, meta


def load_checkpoint(path, config, model_class=None):
    """离线验证完整 ZIP 后才允许建立游戏连接；仅加载可信本地产物。"""
    path, meta = checkpoint_metadata(path, config)
    with zipfile.ZipFile(path) as archive:
        required = {"data", "policy.pth", "policy.optimizer.pth", "rng.json"}
        if not required.issubset(archive.namelist()) or archive.testzip() is not None:
            raise ValueError("incomplete or corrupt checkpoint")
    model = (model_class or require_framework()).load(path, device=config.device, force_reset=True)
    if (type(meta.get("timesteps")) is not int or model.num_timesteps != meta["timesteps"]
            or model.num_timesteps < 0 or model.num_timesteps % config.n_steps
            or model._n_updates != model.num_timesteps // config.n_steps * config.n_epochs
            or model.n_envs != 1 or model.seed != config.validate().seed
            or model.observation_space.shape != (3493,) or model.action_space.n != 3):
        raise ValueError("checkpoint counters/space/seed incompatible")
    for key in ("n_steps", "batch_size", "n_epochs", "gamma", "gae_lambda", "ent_coef", "learning_rate"):
        if getattr(model, key) != getattr(config, key):
            raise ValueError("checkpoint PPO parameters incompatible: " + key)
    if model.clip_range(1.0) != config.clip_range:
        raise ValueError("checkpoint clip_range incompatible")
    import torch
    tensors = list(model.policy.state_dict().values())
    optimizer = model.policy.optimizer.state_dict()
    if model._n_updates and not optimizer["state"]:
        raise ValueError("missing optimizer state")
    tensors += [v for state in optimizer["state"].values() for v in state.values() if torch.is_tensor(v)]
    if any(not torch.isfinite(t).all() for t in tensors):
        raise ValueError("nonfinite checkpoint state")
    restore_rng(path)
    return model


def save_checkpoint(model, config, store, *, best=False):
    import torch
    directory = store.root / "checkpoints"
    directory.mkdir(exist_ok=True)
    name = f"step-{model.num_timesteps}-{uuid.uuid4().hex[:8]}.zip"
    temp = directory / (name + ".tmp")
    # 使用文件对象防止 SB3 自动追加 .zip；元数据和随机状态与权重同一原子文件。
    with temp.open("wb") as f:
        model.save(f)
    metadata = {"schema": "ppo-checkpoint-1", "config": asdict(config),
                "compatibility": compatibility(config), "dependencies": dependencies(),
                "timesteps": model.num_timesteps, "time": now(),
                "normalization": "fixed transform; no running statistics", "physical_state_restorable": False}
    npstate = np.random.get_state()
    rng = {"python": random.getstate(), "numpy": [npstate[0], npstate[1].tolist(), *npstate[2:]],
           "torch": torch.get_rng_state().tolist(),
           "cuda": [s.tolist() for s in torch.cuda.get_rng_state_all()] if torch.cuda.is_available() else []}
    with zipfile.ZipFile(temp, "a") as archive:
        archive.writestr("toolkit.json", json.dumps(metadata))
        archive.writestr("rng.json", json.dumps(rng))
    with temp.open("rb+") as f:
        os.fsync(f.fileno())
    os.replace(temp, directory / name)
    atomic_json(directory / "latest.json", {"file": name})
    if best:
        atomic_json(directory / "best-training-reward.json", {"file": name, "selection": "rolling training reward; not generalization evaluation"})
    store.checkpoint = name
    return directory / name


def restore_rng(path):
    import torch
    def tuples(v):
        return tuple(tuples(x) for x in v) if isinstance(v, list) else v
    with zipfile.ZipFile(path) as archive:
        rng = json.loads(archive.read("rng.json"))
    random.setstate(tuples(rng["python"]))
    n = rng["numpy"]
    np.random.set_state((n[0], np.array(n[1], dtype=np.uint32), *n[2:]))
    torch.set_rng_state(torch.tensor(rng["torch"], dtype=torch.uint8))
    if rng["cuda"] and torch.cuda.is_available():
        torch.cuda.set_rng_state_all([torch.tensor(s, dtype=torch.uint8) for s in rng["cuda"]])


def run(config, checkpoint=None):
    config.validate()
    PPO = require_framework()
    import torch
    if config.device == "cuda" and not torch.cuda.is_available():
        raise ValueError("CUDA requested but unavailable")
    source = checkpoint_metadata(checkpoint, config)[0] if checkpoint else None
    store = Store(Path(config.output_dir) / (config.name + "-" + uuid.uuid4().hex[:12]))
    atomic_json(store.root / "config.snapshot.json", asdict(config))
    atomic_json(store.root / "manifest.json", {"time": now(), "git": git_state(), "dependencies": dependencies(),
                "config_fingerprint": config.fingerprint(), "scenario": config.scenario,
                "backend": config.backend, "parent_checkpoint": str(source) if source else None,
                "python": sys.version, "resume_semantics": "weights+optimizer+RNG; fresh environment, no partial rollout"})
    env = RecordedEnv(make_env(config), config, store)

    class SessionPPO(PPO):
        # SB3 回调 rollout_end 位于优化前；在 train 返回后才保存一致版本。
        def train(self):
            super().train()
            rows = [r for r in env.completed if r["complete"]]
            metrics = {k: float(v) for k, v in self.logger.name_to_value.items()
                       if isinstance(v, (int, float, np.number)) and np.isfinite(v)}
            mean = sum(r["reward"] for r in rows) / len(rows) if rows else None
            if rows and env.total_complete - state["logged_episodes"] >= config.episode_log_interval:
                for key, value in {"episode_reward": mean, "episode_length": sum(r["steps"] for r in rows) / len(rows),
                    "success_rate": sum(r["reason"] == "goal_reached" for r in rows) / len(rows),
                    "death_rate": sum(r["reason"] == "player_dead" for r in rows) / len(rows)}.items():
                    self.logger.record("episode/" + key, value)
                    metrics["episode/" + key] = value
                state["logged_episodes"] = env.total_complete
            store.append("metrics/training", {"timesteps": self.num_timesteps, "time": now(), **metrics})
            self.logger.dump(self.num_timesteps)
            is_best = mean is not None and mean > state["best"]
            if self.num_timesteps - state["last"] >= config.checkpoint_interval or is_best:
                save_checkpoint(self, config, store, best=is_best)
                state["last"] = self.num_timesteps
                if is_best:
                    state["best"] = mean

    state = {"last": 0, "best": float("-inf"), "logged_episodes": 0}
    try:
        kwargs = {k: getattr(config, k) for k in ("learning_rate", "n_steps", "batch_size", "n_epochs", "gamma", "gae_lambda", "clip_range", "ent_coef", "device")}
        if source:
            model = load_checkpoint(source, config, SessionPPO)
            model.set_env(env, force_reset=True)
            model.tensorboard_log = str(store.root / "tensorboard")
        else:
            model = SessionPPO("MlpPolicy", env, **kwargs, seed=config.validate().seed,
                               tensorboard_log=str(store.root / "tensorboard"), verbose=1)
        state["last"] = model.num_timesteps
        atomic_json(store.root / "session-start.json", {"timesteps": model.num_timesteps,
                    "n_updates": model._n_updates, "additional_budget": config.total_timesteps})
        await_authorization(env.unwrapped, config)
        save_checkpoint(model, config, store)
        model.learn(total_timesteps=config.total_timesteps, reset_num_timesteps=source is None,
                    log_interval=1)
        save_checkpoint(model, config, store)
        atomic_json(store.root / "status.json", {"status": "completed", "checkpoint": store.checkpoint})
    except BaseException as exc:
        # 不保存可能在 rollout/优化中途损坏的内存模型；保留磁盘上一致快照。
        env.interrupt(str(exc))
        store.append("events/interruptions", {"scope": "session", "reason": str(exc), "time": now()})
        atomic_json(store.root / "status.json", {"status": "interrupted", "reason": str(exc), "checkpoint": store.checkpoint})
        raise
    finally:
        env.close()
    return store.root
