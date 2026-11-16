"""P03-T03：串行软重置环境；故障不生成训练 transition。"""
from __future__ import annotations

import re
import time

import gymnasium as gym
import numpy as np

from .observation_layout import DIMENSION
from .tcp_client import BridgeClient, BridgeTimeout, ConnectionError, ProtocolError, Observation


class EpisodeInterrupted(RuntimeError):
    """回合已失效，无可返回的可靠 transition；调用方必须丢弃本次 step。"""


class TerrariaEnv(gym.Env):
    metadata = {"render_modes": []}

    def __init__(self, port: int = 7778, *, action_ticks: int = 4,
                 max_episode_steps: int = 200, timeout: float = 5.0):
        if type(action_ticks) is not int or not 1 <= action_ticks <= 30:
            raise ValueError("action_ticks must be 1..30")
        if type(max_episode_steps) is not int or max_episode_steps < 1:
            raise ValueError("max_episode_steps must be positive")
        if not 0 < timeout <= 5:
            raise ValueError("timeout must be in (0, 5]")
        self.client = BridgeClient(port, timeout)
        self.action_ticks = action_ticks
        self.max_episode_steps = max_episode_steps
        self.action_space = gym.spaces.Discrete(3)
        # V1 已完成各字段自己的编码；不再缩放、补零或删除无效组。
        self.observation_space = gym.spaces.Box(-np.inf, np.inf, (DIMENSION,), np.float32)
        self._active = False
        self._identity = None
        self._session = None
        self._steps = 0

    def _status(self, action_id: int | None = None) -> dict:
        s = self.client.action_status()
        for key in ("transport_instance_id", "action_world_id"):
            if not isinstance(s.get(key), str) or not re.fullmatch(r"[0-9a-f]{32}", s[key]):
                raise ProtocolError("invalid_action_identity")
        if any(type(s.get(k)) is not bool for k in ("enabled", "safe")):
            raise ProtocolError("invalid_action_safety")
        if (type(s.get("action_id")) is not int or s["action_id"] < 0
                or type(s.get("applied_ticks")) is not int or not 0 <= s["applied_ticks"] <= 30
                or not isinstance(s.get("reason"), str)):
            raise ProtocolError("invalid_action_status")
        if self._identity and any(s[k] != self._identity[k] for k in self._identity):
            raise EpisodeInterrupted("action_identity_changed")
        if action_id is not None and s["action_id"] != action_id:
            raise ProtocolError("action_id_mismatch")
        return s

    @staticmethod
    def _safe(s: dict) -> None:
        if not s["enabled"] or not s["safe"]:
            raise EpisodeInterrupted("unauthorized_or_unsafe_context")

    def _sample(self) -> Observation:
        sample = self.client.observation()
        if sample is None:
            raise EpisodeInterrupted("no_snapshot")
        m = sample.metadata
        if m["transport_instance_id"] != self._identity["transport_instance_id"]:
            raise EpisodeInterrupted("observation_instance_changed")
        if self._session is not None and m["world_session_id"] != self._session:
            raise EpisodeInterrupted("observation_world_changed")
        # 当前 V1 将死亡样本标为不可训练，不能补齐其无效组返回终态。
        if sample.values[2746] == 1 and sample.values[3] == 1:
            raise EpisodeInterrupted("player_dead")
        if not m["sample_usable"] or m["capture_fault"]:
            raise EpisodeInterrupted("unusable_observation: " + str(m["invalid_reasons"]))
        return sample

    def _fresh(self, action_id: int | None = None) -> tuple[Observation, dict]:
        # 丢弃第一份缓存；只接受屏障之后的采样，避免把动作前快照当结果。
        barrier = self._sample()
        if self._session is None:
            self._session = barrier.metadata["world_session_id"]
        deadline = time.monotonic() + self.client.timeout
        while time.monotonic() < deadline:
            time.sleep(.02)
            sample = self._sample()
            status = self._status(action_id)
            if sample.metadata["sample_sequence"] > barrier.metadata["sample_sequence"]:
                return sample, status
            self._safe(status)
        raise BridgeTimeout("fresh_observation_timeout")

    def _info(self, sample: Observation, status: dict) -> dict:
        return {"soft_reset": True, "reward_placeholder": True, "episode_steps": self._steps,
                "observation_metadata": sample.metadata.copy(), "action_status": status.copy()}

    def reset(self, *, seed: int | None = None, options: dict | None = None) -> tuple[np.ndarray, dict]:
        super().reset(seed=seed)
        if options:
            raise ValueError("reset options are not supported")
        self._active = False
        self._identity = None
        self._session = None
        self._steps = 0
        try:
            if self.client.sock is None:
                self.client.connect()
            status = self._status()
            self._safe(status)
            if status["state"] in ("received", "applied"):
                raise EpisodeInterrupted("action_still_in_flight")
            self._identity = self.client._identity(status)
            sample, status = self._fresh()
            self._safe(status)
            if sample.values[3] != 0:
                raise EpisodeInterrupted("player_dead")
            self._active = True
            return np.asarray(sample.values, dtype=np.float32), self._info(sample, status)
        except BaseException:
            self.close()
            raise

    def step(self, action: int) -> tuple[np.ndarray, float, bool, bool, dict]:
        if not self._active:
            raise EpisodeInterrupted("reset_required")
        if isinstance(action, (bool, np.bool_)) or not self.action_space.contains(action):
            raise ValueError("action must be integer 0, 1 or 2")
        try:
            status = self._status()
            self._safe(status)
            if status["state"] in ("received", "applied"):
                raise EpisodeInterrupted("action_still_in_flight")
            receipt = self.client.action(self._identity, (0, -1, 1)[int(action)], False, self.action_ticks)
            action_id = receipt.get("action_id")
            if receipt["state"] != "received":
                raise EpisodeInterrupted("action_rejected: " + str(receipt.get("reason")))
            if type(action_id) is not int or action_id <= status["action_id"]:
                raise ProtocolError("invalid_action_receipt")
            # 750ms 由服务端执行；1s 是客户端等待终态的上限（另受单请求超时约束）。
            deadline = time.monotonic() + 1.0
            applied = 0
            while True:
                status = self._status(action_id)
                if not applied <= status["applied_ticks"] <= self.action_ticks:
                    raise ProtocolError("invalid_applied_ticks")
                applied = status["applied_ticks"]
                if status["state"] == "cancelled":
                    raise EpisodeInterrupted("action_cancelled: " + status["reason"])
                if status["state"] == "completed":
                    if applied != self.action_ticks:
                        raise ProtocolError("incomplete_completed_action")
                    break
                self._safe(status)
                if status["state"] not in ("received", "applied"):
                    raise ProtocolError("unexpected_action_state")
                if time.monotonic() >= deadline:
                    raise BridgeTimeout("action_result_timeout")
                time.sleep(.02)
            sample, status = self._fresh(action_id)
            if status["state"] != "completed" or status["applied_ticks"] != applied:
                raise ProtocolError("action_result_changed")
            self._steps += 1
            terminated = False  # 当前任务没有成功终态；死亡观测由 _sample 明确中断。
            truncated = not terminated and (self._steps >= self.max_episode_steps
                                            or not status["safe"] or not status["enabled"])
            self._active = not (terminated or truncated)
            info = self._info(sample, status)
            if truncated:
                info["end_reason"] = "step_limit" if status["safe"] and status["enabled"] else "unsafe_context"
            return np.asarray(sample.values, dtype=np.float32), 0.0, terminated, truncated, info
        except (ConnectionError, ProtocolError, EpisodeInterrupted) as exc:
            self.close()
            raise EpisodeInterrupted(str(exc)) from exc
        except BaseException:
            self.close()
            raise

    def close(self) -> None:
        # EOF 沿用服务端撤权/取消路径；不重发动作，不把停止 ACK 当成物理停止。
        self._active = False
        self.client.close()
