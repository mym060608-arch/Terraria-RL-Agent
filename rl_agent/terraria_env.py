"""P03-T04：串行软重置环境；V1/V2 观测、任务准入、可信死亡终态与中断语义。

关键语义（MASTER-SPEC §9）：
- 动作前状态检查 / 安全门禁 / 单动作执行沿用 P03-T03 实现；
- 只接受屏障之后严格递增的新采样，再经任务准入（task_admission）判定；
- 准入失败 -> EpisodeInterrupted("task_ineligible:...")，无 transition、不推进奖励/步数；
- 仅凭完整证据（动作完成、身份/session 一致、seq 推进、玩家组可信、无采集故障）才把死亡
  作为 terminated 返回，并附真实终态观测；证据不足一律 EpisodeInterrupted；
- 成功优先于同一步的截断；终止/截断都提供 info["terminal_observation"]；
- observation_version="v1" 返回 2755 维 V1 向量，="v2" 返回 3493 维 policy 观测。
"""
from __future__ import annotations

import dataclasses
import re
import time

import gymnasium as gym
import numpy as np

from .movement_reward import MovementReward, MovementRewardConfig, MovementAnomaly
from .observation_layout import DIMENSION
from .observation_v2_layout import (GROUPS as V2_GROUPS, QUALITY_SCHEMA,
                                    player_mask_index, player_value_index)
from .policy_observation import (NORMALIZATION_VERSION, POLICY_SCHEMA,
                                 TaskState, build_policy_observation,
                                 policy_observation_space)
from .task_admission import AdmissionError, contract_observation_version, evaluate
from .tcp_client import BridgeClient, BridgeTimeout, ConnectionError, ProtocolError

OBSERVATION_VERSIONS = ("v1", "v2")
DEFAULT_CONTRACTS = {"v1": "legacy-v1-1", "v2": "movement-generalization-1"}
FINGERPRINT_CONTRACTS = ("movement-validation-1", "movement-generalization-1")
V1_VALIDITY_OFFSET = 2746
V1_PLAYER_DEAD_INDEX = 3
V1_PLAYER_VALIDITY_INDEX = 0
# 死亡字段偏移从 V2 布局常量派生，禁止手写数字。
V2_PLAYER_DEAD_VALUE_INDEX = player_value_index("player_dead")
V2_PLAYER_DEAD_MASK_INDEX = player_mask_index("player_dead")


class EpisodeInterrupted(RuntimeError):
    """回合已失效，无可返回的可靠 transition；调用方必须丢弃本次 step。"""

    def __init__(self, reason: str, diagnostics: dict | None = None):
        super().__init__(reason)
        self.diagnostics = diagnostics or {}


def _quality_group_status(quality, group: str, attribute: str):
    """读取 QualityFacts 中某组的 read/support/present；无质量扩展时返回 None。"""
    if quality is None:
        return None
    group_method = getattr(quality, "group", None)
    if not callable(group_method):
        return None
    try:
        facts = group_method(group)
    except (KeyError, TypeError):
        return None
    return getattr(facts, attribute, None)


def _quality_summary(sample) -> dict:
    """§9.4 quality_summary：只读诊断视图，不参与训练输入。"""
    quality = getattr(sample, "quality", None)
    metadata = sample.metadata
    legacy_fault = metadata.get("capture_fault")
    if quality is None:
        return {"available": False,
                "capture_fault": legacy_fault if type(legacy_fault) is bool else None,
                "groups": {}}
    groups = {}
    for name in V2_GROUPS:
        facts = quality.group(name)
        groups[name] = {"read_status": facts.read_status,
                        "support_status": facts.support_status,
                        "present": bool(facts.present),
                        "reason_codes": list(facts.reason_codes)}
    return {
        "available": True,
        "schema": getattr(quality, "schema", QUALITY_SCHEMA),
        "capture_fault": bool(quality.capture_fault),
        "capture_fault_codes": list(quality.capture_fault_codes),
        "context": {"alive": bool(quality.alive),
                    "input_available": bool(quality.input_available),
                    "lifecycle_normal": bool(quality.lifecycle_normal)},
        "fingerprint": {"version": quality.fingerprint_version,
                        "value": quality.fingerprint_value},
        "groups": groups,
        "weapon": {"read_ok": bool(quality.weapon.read_ok),
                   "measurement_valid": bool(quality.weapon.measurement_valid),
                   "profile_matches": bool(quality.weapon.profile_matches),
                   "difference_fields": list(quality.weapon.difference_fields)},
        "movement": {"read_ok": bool(quality.movement.read_ok),
                     "field_known": list(quality.movement.field_known),
                     "unsupported_sources": list(quality.movement.unsupported_sources)},
        "terrain": {"cells_total": quality.terrain.cells_total,
                    "cells_known": quality.terrain.cells_known,
                    "cells_unknown": quality.terrain.cells_unknown,
                    "cells_error": quality.terrain.cells_error},
        "environment": {"cells_total": quality.environment.cells_total,
                        "cells_known": quality.environment.cells_known,
                        "cells_unknown": quality.environment.cells_unknown,
                        "cells_error": quality.environment.cells_error},
        "target": {"read_ok": bool(quality.target.read_ok),
                   "scan_complete": bool(quality.target.scan_complete),
                   "present": bool(quality.target.present)},
        "projectiles": {"read_ok": bool(quality.projectiles.read_ok),
                        "coverage_complete": bool(quality.projectiles.coverage_complete),
                        "unsupported_count": int(quality.projectiles.unsupported_count),
                        "overflow": bool(quality.projectiles.overflow)},
    }


class TerrariaEnv(gym.Env):
    metadata = {"render_modes": []}

    def __init__(self, port: int = 7778, *, action_ticks: int = 4,
                 max_episode_steps: int = 200, timeout: float = 5.0,
                 reward_config: MovementRewardConfig | None = None,
                 observation_version: str = "v1", task_contract: str | None = None,
                 required_fingerprint: str | None = None):
        if type(action_ticks) is not int or not 1 <= action_ticks <= 30:
            raise ValueError("action_ticks must be 1..30")
        if type(max_episode_steps) is not int or max_episode_steps < 1:
            raise ValueError("max_episode_steps must be positive")
        if not 0 < timeout <= 5:
            raise ValueError("timeout must be in (0, 5]")
        if type(observation_version) is not str or observation_version not in OBSERVATION_VERSIONS:
            raise ValueError("observation_version must be 'v1' or 'v2'")
        if task_contract is None:
            task_contract = DEFAULT_CONTRACTS[observation_version]
        if type(task_contract) is not str:
            raise ValueError("task_contract must be a string")
        try:
            contract_version = contract_observation_version(task_contract)
        except (AdmissionError, ValueError) as exc:
            raise ValueError("unsupported task_contract: " + repr(task_contract)) from exc
        if contract_version != observation_version:
            raise ValueError("task_contract " + repr(task_contract)
                             + " requires observation_version " + repr(contract_version))
        if required_fingerprint is not None:
            if type(required_fingerprint) is not str or not required_fingerprint:
                raise ValueError("required_fingerprint must be a non-empty string")
            if task_contract not in FINGERPRINT_CONTRACTS:
                raise ValueError("required_fingerprint is only valid for quality contracts")
        self.client = BridgeClient(port, timeout)
        if reward_config is not None and not isinstance(reward_config, MovementRewardConfig):
            raise TypeError("reward_config must be MovementRewardConfig")
        self._reward = MovementReward(reward_config or MovementRewardConfig())
        self.action_ticks = action_ticks
        self.max_episode_steps = max_episode_steps
        self.observation_version = observation_version
        self.task_contract = task_contract
        self.required_fingerprint = required_fingerprint
        self.action_space = gym.spaces.Discrete(3)
        # V1 已完成各字段自己的编码；V2 返回固定 3493 维 policy 观测。
        if observation_version == "v2":
            self.observation_space = policy_observation_space()
        else:
            self.observation_space = gym.spaces.Box(-np.inf, np.inf, (DIMENSION,), np.float32)
        self._active = False
        self._identity = None
        self._session = None
        self._steps = 0

    # ---- 动作通道（P03-T03 语义保持不变） ---------------------------------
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

    # ---- 观测 / 准入 ------------------------------------------------------
    def _sample(self):
        """取一份原始快照；只校验协议与实例/世界身份，不在此处判定可用性。"""
        if self.observation_version == "v2":
            sample = self.client.observation_v2()
        else:
            sample = self.client.observation()
        if sample is None:
            raise EpisodeInterrupted("no_snapshot")
        m = sample.metadata
        if m["transport_instance_id"] != self._identity["transport_instance_id"]:
            raise EpisodeInterrupted("observation_instance_changed")
        if self._session is not None and m["world_session_id"] != self._session:
            raise EpisodeInterrupted("observation_world_changed")
        return sample

    def _fresh(self, action_id: int | None = None):
        # 丢弃第一份缓存；只接受屏障之后严格递增的采样，避免把动作前快照当结果。
        barrier = self._sample()
        if self._session is None:
            self._session = barrier.metadata["world_session_id"]
        barrier_sequence = barrier.metadata["sample_sequence"]
        deadline = time.monotonic() + self.client.timeout
        while time.monotonic() < deadline:
            time.sleep(.02)
            sample = self._sample()
            status = self._status(action_id)
            if sample.metadata["sample_sequence"] > barrier_sequence:
                return sample, status, barrier_sequence
            self._safe(status)
        raise BridgeTimeout("fresh_observation_timeout")

    def _admission(self, sample):
        return evaluate(sample, self.task_contract,
                        required_fingerprint=self.required_fingerprint)

    @staticmethod
    def _admission_dict(decision) -> dict | None:
        if decision is None:
            return None
        try:
            return dataclasses.asdict(decision)
        except TypeError:
            return {name: getattr(decision, name, None) for name in
                    ("contract", "contract_version", "observation_version", "eligible",
                     "reason_codes", "ignored_group_errors", "configuration_fingerprint",
                     "details")}

    def _center_x(self, sample) -> float:
        center = sample.metadata["player_center_world"]
        if not isinstance(center, (list, tuple)) or len(center) != 2:
            raise ProtocolError("invalid_center")
        x = float(center[0])
        if not np.isfinite(x):
            raise ProtocolError("invalid_center")
        return x

    # ---- 死亡证据（§9.2） -------------------------------------------------
    @staticmethod
    def _dead_facts(sample, observation_version: str) -> dict:
        if observation_version == "v1":
            values = sample.values
            return {"dead": values[V1_PLAYER_DEAD_INDEX] == 1.0,
                    "player_dead": values[V1_PLAYER_DEAD_INDEX],
                    "player_validity": values[V1_VALIDITY_OFFSET + V1_PLAYER_VALIDITY_INDEX],
                    "player_dead_mask": None,
                    "player_read_status": None,
                    "capture_fault": sample.metadata.get("capture_fault")}
        values = sample.values
        quality = getattr(sample, "quality", None)
        return {"dead": values[V2_PLAYER_DEAD_VALUE_INDEX] == 1.0,
                "player_dead": values[V2_PLAYER_DEAD_VALUE_INDEX],
                "player_validity": None,
                "player_dead_mask": values[V2_PLAYER_DEAD_MASK_INDEX],
                "player_read_status": _quality_group_status(quality, "player", "read_status"),
                "capture_fault": getattr(quality, "capture_fault", None)}

    def _death_evidence(self, sample, status: dict, action_id: int,
                        barrier_sequence: int) -> dict | None:
        """返回可信死亡证据；非死亡返回 None；死亡但证据不足抛 EpisodeInterrupted。"""
        facts = self._dead_facts(sample, self.observation_version)
        if not facts["dead"]:
            return None
        reasons = []
        if self.observation_version == "v1":
            if facts["player_validity"] != 1.0:
                reasons.append("player_group_invalid")
        else:
            if facts["player_read_status"] != "ok":
                reasons.append("player_group_invalid")
            if facts["player_dead_mask"] != 1.0:
                reasons.append("player_dead_mask_unknown")
        if facts["capture_fault"] is not False:
            reasons.append("capture_fault")
        sequence = sample.metadata["sample_sequence"]
        if type(sequence) is not int or sequence <= barrier_sequence:
            reasons.append("sequence_not_advanced")
        if status.get("state") != "completed" or status.get("applied_ticks") != self.action_ticks:
            reasons.append("action_not_completed")
        if status.get("action_id") != action_id:
            reasons.append("action_id_changed")
        if sample.metadata.get("transport_instance_id") != self._identity.get("transport_instance_id"):
            reasons.append("instance_changed")
        if sample.metadata.get("world_session_id") != self._session:
            reasons.append("world_changed")
        evidence = {
            "observation_version": self.observation_version,
            "transport_instance_id": sample.metadata.get("transport_instance_id"),
            "world_session_id": sample.metadata.get("world_session_id"),
            "sample_sequence": sequence,
            "barrier_sample_sequence": barrier_sequence,
            "action_id": action_id,
            "applied_ticks": status.get("applied_ticks"),
            "action_ticks": self.action_ticks,
            "player_dead": facts["player_dead"],
            "player_validity": facts["player_validity"],
            "player_read_status": facts["player_read_status"],
            "player_dead_mask": facts["player_dead_mask"],
            "capture_fault": facts["capture_fault"],
        }
        if reasons:
            raise EpisodeInterrupted("player_dead_unverified:" + ",".join(reasons),
                                     {"death_evidence": evidence})
        return evidence

    # ---- policy 观测 ------------------------------------------------------
    def _task_state(self, x: float) -> TaskState:
        config = self._reward.config
        start, target = self._reward.start_x, self._reward.target_x
        if start is None or target is None:
            signed_progress = distance = 0.0
        else:
            signed_progress = config.direction * (x - start) / config.target_distance_px
            distance = config.direction * (target - x) / config.target_distance_px
        step_fraction = min(1.0, max(0.0, self._steps / self.max_episode_steps))
        return TaskState(direction=config.direction,
                         signed_progress=float(signed_progress),
                         distance_to_target_normalized=float(distance),
                         best_progress=float(self._reward.best_progress),
                         step_fraction=float(step_fraction), valid=True)

    def _observation(self, sample, x: float | None = None) -> np.ndarray:
        if self.observation_version == "v1":
            return np.asarray(sample.values, dtype=np.float32)
        if x is None:
            x = self._center_x(sample)
        return np.asarray(build_policy_observation(sample, self._task_state(x)),
                          dtype=np.float32)

    def _info(self, sample, status: dict, admission) -> dict:
        info = {"soft_reset": True, "reward_placeholder": False, "episode_steps": self._steps,
                "end_reason": None,
                "observation_metadata": sample.metadata.copy(),
                "action_status": status.copy(),
                "observation_version": self.observation_version,
                "task_contract": self.task_contract,
                "admission": self._admission_dict(admission),
                "quality_summary": _quality_summary(sample)}
        if self.observation_version == "v2":
            info["policy_schema"] = POLICY_SCHEMA
            info["policy_normalization"] = NORMALIZATION_VERSION
        return info

    # ---- Gym API ----------------------------------------------------------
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
            sample, status, _barrier = self._fresh()
            self._safe(status)
            if self._dead_facts(sample, self.observation_version)["dead"]:
                raise EpisodeInterrupted("player_dead")
            admission = self._admission(sample)
            if not admission.eligible:
                raise EpisodeInterrupted("task_ineligible:" + ";".join(admission.reason_codes),
                                         {"admission": self._admission_dict(admission)})
            x = self._center_x(sample)
            diagnostics = self._reward.reset(x)
            observation = self._observation(sample, x)
            self._active = True
            return observation, {**self._info(sample, status, admission), **diagnostics}
        except EpisodeInterrupted as exc:
            self.close()
            # §9.3 重新授权：reset 的未授权/不安全统一映射为稳定原因 not_authorized。
            if str(exc).startswith("unauthorized_or_unsafe_context"):
                raise EpisodeInterrupted("not_authorized", exc.diagnostics) from exc
            raise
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
            sample, status, barrier_sequence = self._fresh(action_id)
            if status["state"] != "completed" or status["applied_ticks"] != applied:
                raise ProtocolError("action_result_changed")
            # 死亡判定先于准入：可信死亡是终态，不是"不可用观测"。
            death_evidence = self._death_evidence(sample, status, action_id, barrier_sequence)
            if death_evidence is not None:
                self._steps += 1
                observation = self._observation(sample)
                info = self._info(sample, status, None)
                info["end_reason"] = "player_dead"
                info["terminal"] = {"cause": "death", "evidence": death_evidence}
                info["terminal_observation"] = observation.copy()
                self._active = False
                return observation, 0.0, True, False, info
            self._safe(status)
            admission = self._admission(sample)
            if not admission.eligible:
                raise EpisodeInterrupted("task_ineligible:" + ";".join(admission.reason_codes),
                                         {"admission": self._admission_dict(admission)})
            x = self._center_x(sample)
            reward, terminated, diagnostics = self._reward.advance(x)
            self._steps += 1
            # 有效目标到达优先于同一步的时限；死亡已在上面优先处理。
            truncated = not terminated and self._steps >= self.max_episode_steps
            observation = self._observation(sample, x)
            self._active = not (terminated or truncated)
            info = self._info(sample, status, admission)
            info.update(diagnostics)
            info["end_reason"] = "goal_reached" if terminated else "step_limit" if truncated else None
            if terminated or truncated:
                info["terminal_observation"] = observation.copy()
            return observation, float(reward), terminated, truncated, info
        except EpisodeInterrupted:
            self.close()
            raise
        except (ConnectionError, ProtocolError, MovementAnomaly) as exc:
            self.close()
            raise EpisodeInterrupted(str(exc), getattr(exc, "diagnostics", None)) from exc
        except BaseException:
            self.close()
            raise

    def close(self) -> None:
        # EOF 沿用服务端撤权/取消路径；不重发动作，不把停止 ACK 当成物理停止。
        self._active = False
        self.client.close()
