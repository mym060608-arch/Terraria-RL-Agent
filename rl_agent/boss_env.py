"""P04-T06: 独立 Boss 环境，终态保持到下一次 reset 握手。"""
from __future__ import annotations

import threading
import time
import json
import logging
import gymnasium as gym
import numpy as np
from .tcp_client import BridgeClient, ConnectionError as BridgeConnectionError
from .boss_rewards import BOSS_REWARD_VERSIONS, LEGACY_BOSS_REWARD

class BossEnv(gym.Env):
    def __init__(self, port: int = 7778, action_ticks: int = 12, ready_timeout: float = 120, cancel=None,
                 stall_timeout: float = 30, on_wait=None, reward_version: str = LEGACY_BOSS_REWARD):
        if not 4 <= action_ticks <= 30:
            raise ValueError("action_ticks must be 4..30")
        if reward_version not in BOSS_REWARD_VERSIONS:
            raise ValueError("unsupported boss reward version")
        self.reward_version = reward_version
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
        self.cancel = cancel
        self.stall_timeout = stall_timeout
        self.on_wait = on_wait
        self.waiting = False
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
        if self.cancel is not None and self.cancel.is_set():
            raise InterruptedError("training stopped by service")
        if self._error:
            raise RuntimeError("action_channel_disconnected: " + str(self._error)) from self._error
        try:
            status = self.client.action_status()
            arena = self.client.arena_status()["arena"]
        except BridgeConnectionError as exc:
            raise RuntimeError("action_channel_disconnected: " + str(exc)) from exc
        if self.identity and self.client._identity(status) != self.identity:
            raise RuntimeError("bridge/world changed")
        if self.session and arena.get("session_id") != self.session:
            raise RuntimeError("arena session changed")
        return status, arena

    def _interrupted(self, status, arena):
        if not status['enabled'] or arena['phase'] == 'stopped':
            raise RuntimeError("authorization_revoked: " + json.dumps(dict(
                disable_reason=status.get('disable_reason'), action_reason=status.get('reason'),
                arena_result=arena.get('result'), round=arena.get('round')), ensure_ascii=False))

    def _wait(self, deadline, status, arena):
        details = dict(action=status, phase=arena['phase'], round=arena.get('round'), ticks=arena.get('ticks'))
        if not self.waiting:
            logging.warning("game_update_wait %s", json.dumps(details))
            self.waiting = True
        if self.on_wait:
            self.on_wait(details)
        if time.monotonic() >= deadline:
            raise TimeoutError("game_update_timeout: " + json.dumps(details))
        time.sleep(.01)

    def _ready(self, deadline):
        while True:
            status, arena = self._read()
            self._interrupted(status, arena)
            if arena['phase'] == 'waiting':
                return status, arena
            if status.get('main_thread_age_ms', 0) > 250:
                self._wait(deadline, status, arena)
                continue
            if not status['safe']:
                raise RuntimeError("unsafe_context: " + json.dumps(status))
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
                self._interrupted(status, arena)
            if status.get('main_thread_age_ms', 0) > 250:
                self._wait(deadline, status, arena)
                continue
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
        deadline = time.monotonic() + self.stall_timeout
        status, arena = self._ready(deadline)
        action_id = None
        while arena["phase"] == "running":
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
                    self._interrupted(status, arena)
                    if receipt.get('reason') == 'unsafe_context' and status.get('main_thread_age_ms', 0) > 250:
                        self._wait(deadline, status, arena)
                        status, arena = self._ready(deadline)
                        continue
                    raise RuntimeError(str(receipt))
            else:
                action_id = receipt["action_id"]
            break
        start_tick = arena["ticks"]
        while True:
            status, arena = self._read()
            if not status["enabled"] or arena["phase"] == "stopped" or arena["round"] != self.round:
                self._interrupted(status, arena)
                raise RuntimeError("round_changed: " + json.dumps(arena))
            if arena["phase"] == "waiting":
                break
            if action_id is not None and status["action_id"] != action_id:
                raise RuntimeError("action identity changed")
            if status["state"] == "completed" and arena["ticks"] > start_tick:
                break
            if status["state"] == "cancelled" and status["reason"] not in ("unsafe_context", "arena_round_ended"):
                if status['reason'] != 'timeout' or 'main_thread_age_ms' not in status:
                    raise RuntimeError("action cancelled: " + status["reason"])
                # 保留动作 750ms 过期；等待新游戏帧，绝不重放过期输入。
                if status['safe'] and status['main_thread_age_ms'] <= 250 and arena['ticks'] > start_tick:
                    logging.warning("action_timeout_recovered action=%s applied_ticks=%s", action_id, status.get('applied_ticks'))
                    break
            if time.monotonic() >= deadline:
                raise TimeoutError("game_update_timeout: " + json.dumps(dict(action=status, arena=arena)))
            if status.get('main_thread_age_ms', 0) > 250 or status.get('reason') == 'timeout':
                self._wait(deadline, status, arena)
            else:
                time.sleep(.01)
        if self.waiting:
            logging.info("game_update_resumed round=%s tick=%s", self.round, arena['ticks'])
            self.waiting = False
        terminal = arena["phase"] == "waiting"
        damage = arena["damage"]
        damage_delta = max(0, damage - self.damage)
        reward = damage_delta
        if self.reward_version == LEGACY_BOSS_REWARD:
            reward = .2 * damage_delta / max(1, arena["boss_max_life"])
            if terminal:
                reward += arena["last_reward"]
        self.damage = damage
        if terminal:
            self.active = False
        timeout = terminal and arena["result"] == "timeout"
        return self._observation(arena), float(reward), terminal and not timeout, timeout, dict(arena)

    def close(self):
        self.active = False
        self._stop.set()
        if self._thread:
            self._thread.join(timeout=3)
        self.client.close()
