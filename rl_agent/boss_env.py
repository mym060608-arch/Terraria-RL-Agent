"""P04-T06: 独立 Boss 环境，终态保持到下一次 reset 握手。"""
from __future__ import annotations

import threading
import time
import gymnasium as gym
import numpy as np
from .tcp_client import BridgeClient


class BossEnv(gym.Env):
    def __init__(self, port: int = 7778, action_ticks: int = 12, ready_timeout: float = 120):
        if not 4 <= action_ticks <= 30:
            raise ValueError("action_ticks must be 4..30")
        self.client = BridgeClient(port, 2)
        self.action_ticks = action_ticks
        self.ready_timeout = ready_timeout
        # 方向、跳跃、射击、瞄准偏角(-0.15/0/+0.15rad)、双击冲刺。
        self.action_space = gym.spaces.MultiDiscrete([3, 2, 2, 3, 2])
        self.observation_space = gym.spaces.Box(-np.inf, np.inf, (12,), np.float32)
        self.identity = None
        self.session = None
        self.round = 0
        self.damage = 0
        self.active = False
        self._stop = threading.Event()
        self._thread = None
        self._error = None
        # PPO 参数更新期间也保活；单连接的请求和响应必须串行。
        self._lock = threading.RLock()
        request = self.client._request
        def locked_request(*args, **kwargs):
            with self._lock:
                return request(*args, **kwargs)
        self.client._request = locked_request

    def connect(self):
        self.client.connect()
        def heartbeat():
            while not self._stop.wait(1):
                try:
                    self.client.action_status()
                except Exception as exc:
                    self._error = exc
                    return
        self._thread = threading.Thread(target=heartbeat, daemon=True)
        self._thread.start()

    def _read(self):
        if self._error:
            raise RuntimeError("bridge heartbeat failed") from self._error
        status = self.client.action_status()
        if self.identity and self.client._identity(status) != self.identity:
            raise RuntimeError("bridge/world changed")
        arena = self.client.arena_status()["arena"]
        if self.session and arena.get("session_id") != self.session:
            raise RuntimeError("arena session changed")
        return status, arena

    @staticmethod
    def _observation(arena):
        values = np.asarray(arena["observation"], dtype=np.float32)
        if values.shape != (12,) or not np.isfinite(values).all():
            raise RuntimeError("invalid boss observation")
        return values

    def reset(self, *, seed=None, options=None):
        super().reset(seed=seed)
        if self.active:
            raise RuntimeError("cannot reset a running round")
        if self.client.sock is None:
            self.connect()
            print("TCP 已连接。回到游戏输入 /rlbridge enable，再输入 /rlarena train confirm 10 并关闭聊天。", flush=True)
        deadline = time.monotonic() + self.ready_timeout
        requested = False
        while time.monotonic() < deadline:
            status, arena = self._read()
            if self.session and (not status["enabled"] or arena["phase"] == "stopped"):
                raise RuntimeError("training authorization revoked: " + arena.get("result", ""))
            if status["enabled"] and (status["safe"] or arena.get("phase") == "waiting") and arena.get("synchronized"):
                if not requested and arena["phase"] in ("armed", "waiting"):
                    self.identity = self.client._identity(status)
                    self.session = arena["session_id"]
                    previous = arena["round"]
                    receipt = self.client._action_request(15, {**self.identity, "session_id": self.session, "round": previous})
                    if receipt["state"] != "received":
                        raise RuntimeError(str(receipt))
                    requested = True
                elif requested and arena["phase"] == "running" and arena["round"] == previous + 1:
                    self.round = arena["round"]
                    self.damage = 0
                    self.active = True
                    return self._observation(arena), dict(arena)
            time.sleep(.02)
        raise TimeoutError("waiting for local authorization / arena reset")

    def step(self, action):
        if not self.active:
            raise RuntimeError("reset required")
        if not self.action_space.contains(action):
            raise ValueError("invalid combat action")
        status, arena = self._read()
        action_id = None
        if arena["phase"] == "running":
            if not status["enabled"] or not status["safe"]:
                raise RuntimeError("unsafe/unauthorized")
            move, jump, shoot, aim, dash = map(int, action)
            receipt = self.client._action_request(14, {**self.identity, "move_x": move - 1,
                "jump": bool(jump), "shoot": bool(shoot), "aim": aim - 1,
                "dash": bool(dash), "ticks": self.action_ticks})
            if receipt["state"] != "received":
                # 死亡可能恰在提交期间发生；只有同回合已发布终态才可结算。
                status, arena = self._read()
                if arena["phase"] != "waiting":
                    raise RuntimeError(str(receipt))
            else:
                action_id = receipt["action_id"]
        deadline = time.monotonic() + 2
        start_tick = arena["ticks"]
        while True:
            status, arena = self._read()
            if not status["enabled"] or arena["phase"] == "stopped" or arena["round"] != self.round:
                raise RuntimeError("training interrupted")
            if arena["phase"] == "waiting":
                break
            if action_id is not None and status["action_id"] != action_id:
                raise RuntimeError("action identity changed")
            if status["state"] == "completed" and arena["ticks"] > start_tick:
                break
            if status["state"] == "cancelled" and status["reason"] not in ("unsafe_context", "arena_round_ended"):
                raise RuntimeError("action cancelled: " + status["reason"])
            if time.monotonic() >= deadline:
                raise TimeoutError("combat action timeout")
            time.sleep(.01)
        terminal = arena["phase"] == "waiting"
        damage = arena["damage"]
        reward = .2 * max(0, damage - self.damage) / max(1, arena["boss_max_life"])
        self.damage = damage
        if terminal:
            reward += arena["last_reward"]
            self.active = False
        timeout = terminal and arena["result"] == "timeout"
        return self._observation(arena), float(reward), terminal and not timeout, timeout, dict(arena)

    def close(self):
        self.active = False
        self._stop.set()
        if self._thread:
            self._thread.join(timeout=3)
        self.client.close()
