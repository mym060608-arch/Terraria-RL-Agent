"""离线合成移动环境（**synthetic，不代表游戏**）。

用途：在不启动游戏、不建立 TCP 连接的前提下，为训练前检查（preflight）、rollout 完整性
测试和 readiness CLI 提供确定性的 Gymnasium 环境。它使用与真实环境相同的策略观测契约：

- 每步构造一个完整的 `observation-v2-1` 快照（metadata + 3487 个 float32 大端值），
  用真实 `rl_agent.tcp_client.decode_v2_snapshot` 严格解码为 `ObservationV2`；
- 用真实 `rl_agent.policy_observation.build_policy_observation` 生成 3493 维策略观测；
- 用真实 `rl_agent.task_admission.evaluate` 按 `movement-generalization-1` 判定准入；
- 奖励沿用真实 `rl_agent.movement_reward.MovementReward` 的数学（不复制公式）。

限制：合成状态只覆盖“水平移动 + 地面 + 全 known 质量事实”，不模拟真实地形/敌人/网络
故障；`scripted_interruptions` 是人为注入的故障，仅用于验证“失败 step 不入片段”。
"""
from __future__ import annotations

import copy
import json
import struct
from typing import Any, Callable, Mapping

import gymnasium as gym
import numpy as np

from rl_agent.movement_reward import MovementAnomaly, MovementReward, MovementRewardConfig
from rl_agent.terraria_env import EpisodeInterrupted

from . import runtime
from .experiment import ExperimentConfig

SYNTHETIC_ENV_SCHEMA = "synthetic-movement-env-1"
SYNTHETIC_TASK_CONTRACT = "movement-generalization-1"
SYNTHETIC_TRANSPORT_ID = "0" * 32

_GROUP_PRESENT = {
    "player": True,
    "target": False,
    "aim": True,
    "weapon": False,
    "buff": False,
    "hook": False,
    "movement": True,
    "terrain": True,
    "environment": True,
    "projectiles": False,
}
_TERRAIN_CELLS = 289
_PROJECTILE_SLOTS = 8
_PROJECTILE_FEATURES = 6


def _quality_payload() -> dict:
    """与 `_build_v2_values()` 完全一致的 observation-quality-1 JSON（全 known）。"""
    groups = {
        name: {
            "read_status": "ok",
            "support_status": "known",
            "present": present,
            "reason_codes": [],
        }
        for name, present in _GROUP_PRESENT.items()
    }
    cells = {"cells_total": _TERRAIN_CELLS, "cells_known": _TERRAIN_CELLS, "cells_unknown": 0, "cells_error": 0}
    return {
        "capture_fault": False,
        "capture_fault_codes": [],
        "context": {"alive": True, "input_available": True, "lifecycle_normal": True},
        "fingerprint": {"version": "equipment-v1", "value": "equipment-v1:00000000"},
        "groups": groups,
        "weapon": {
            "read_ok": True,
            "measurement_valid": False,
            "measurement_reason_codes": [],
            "profile_id": "",
            "profile_matches": False,
            "profile_differences": [],
        },
        "movement": {
            "read_ok": True,
            "field_known": [True] * 12,
            "supported_sources": [],
            "unsupported_sources": [],
            "reason_codes": [],
        },
        "terrain": dict(cells),
        "environment": dict(cells),
        "target": {"read_ok": True, "scan_complete": True, "present": False},
        "projectiles": {"read_ok": True, "coverage_complete": True, "unsupported_count": 0, "overflow": False},
    }


class SyntheticMovementEnv(gym.Env):
    """确定性的离线移动环境；`is_synthetic=True`，不创建任何网络连接。

    动作空间 `Discrete(3)`（0=停止, 1=左移, 2=右移），与真实环境动作映射一致。
    观测空间为真实 `policy_observation_space()`（3493 维策略观测）。
    """

    metadata = {"render_modes": [], "synthetic": True, "schema": SYNTHETIC_ENV_SCHEMA}
    is_synthetic = True

    def __init__(
        self,
        config: ExperimentConfig,
        *,
        scripted_interruptions: Mapping[int, str] | None = None,
        observation_builder: Callable[[Any, Any], np.ndarray] | None = None,
        seed: int = 0,
    ):
        if not isinstance(config, ExperimentConfig):
            raise TypeError("config must be training.experiment.ExperimentConfig")
        if type(seed) is not int or seed < 0:
            raise ValueError("seed must be a non-negative integer")
        super().__init__()

        self._runtime = runtime.resolve_runtime_versions()
        self._layout = runtime.v2_layout_module()
        config.validate(runtime_versions=self._runtime)
        if config.env.observation_version != "v2":
            raise ValueError("SyntheticMovementEnv supports observation_version='v2' only")
        expected_version = self._runtime.contract_observation_version(config.env.task_contract)
        if expected_version != "v2":
            raise ValueError("SyntheticMovementEnv requires a v2 task contract, got "
                             + repr(config.env.task_contract))
        if config.env.required_fingerprint is not None:
            raise ValueError("SyntheticMovementEnv does not enforce required_fingerprint")

        self.config = config
        self.task_contract = config.env.task_contract
        self.observation_version = "v2"
        self.observation_schema = self._runtime.observation_schema_v2
        self.quality_schema = self._runtime.quality_schema
        self.admission_schema = self._runtime.admission_schema
        self.policy_schema = self._runtime.policy_schema
        self.policy_normalization = self._runtime.normalization_version
        self.num_envs = 1
        self.seed_value = seed
        self.max_episode_steps = config.env.max_episode_steps
        self.action_space = gym.spaces.Discrete(3)
        self.observation_space = runtime.policy_observation_space()
        if tuple(self.observation_space.shape) != (self._runtime.policy_dimension,):
            raise runtime.RuntimeUnavailable("policy_observation_space shape mismatch")

        self._observation_builder = observation_builder or runtime.build_policy_observation
        self._reward_config = MovementRewardConfig(
            direction=config.reward.direction,
            target_distance_px=config.reward.target_distance_px,
            max_step_displacement_px=config.reward.max_step_displacement_px,
        )
        self._reward = MovementReward(self._reward_config)
        self._step_px = self._resolve_step_px()
        self._scripted_interruptions = self._validate_interruptions(scripted_interruptions)

        self.world_session_id = 1
        self._sample_sequence = 0
        self._game_tick = 0
        self._episode = 0
        self._x = 0.0
        self._steps = 0
        self._active = False
        self._quality_template = _quality_payload()
        self._last_metadata: dict | None = None
        self._last_quality = None
        self._last_admission: dict | None = None

    # --- Gymnasium API -------------------------------------------------------
    def reset(self, *, seed: int | None = None, options: dict | None = None):
        super().reset(seed=seed)
        if options:
            raise ValueError("reset options are not supported")
        if seed is not None and (type(seed) is not int or seed < 0):
            raise ValueError("seed must be a non-negative integer")
        self._episode += 1
        self._x = 0.0
        self._steps = 0
        self._reward.reset(self._x)
        self._active = True
        try:
            observation = self._observe()
        except BaseException:
            self._active = False
            raise
        return observation, self._info(end_reason=None)

    def step(self, action: int):
        if not self._active:
            raise EpisodeInterrupted("reset_required")
        if isinstance(action, (bool, np.bool_)) or not self.action_space.contains(action):
            raise ValueError("action must be integer 0, 1 or 2")
        if self._steps in self._scripted_interruptions:
            self._active = False
            raise EpisodeInterrupted(
                "synthetic_scripted_interruption:" + self._scripted_interruptions[self._steps])
        move = (0, -1, 1)[int(action)]
        next_x = self._x + move * self._step_px
        try:
            reward, terminated, _diagnostics = self._reward.advance(next_x)
        except MovementAnomaly as exc:
            self._active = False
            raise EpisodeInterrupted(str(exc), getattr(exc, "diagnostics", None)) from exc
        self._x = next_x
        self._steps += 1
        terminated = bool(terminated)
        truncated = bool(not terminated and self._steps >= self.max_episode_steps)
        self._active = not (terminated or truncated)
        try:
            observation = self._observe()
        except BaseException:
            self._active = False
            raise
        end_reason = "goal_reached" if terminated else "step_limit" if truncated else None
        info = self._info(end_reason=end_reason)
        if terminated or truncated:
            info["terminal_observation"] = observation.copy()
        return observation, float(reward), terminated, truncated, info

    def render(self):
        raise NotImplementedError("synthetic env has no renderer")

    def close(self) -> None:
        self._active = False

    # --- 合成状态 ------------------------------------------------------------
    def _resolve_step_px(self) -> float:
        target = float(self._reward_config.target_distance_px)
        maximum = float(self._reward_config.max_step_displacement_px)
        step_px = target / 4.0
        if step_px > maximum:
            step_px = maximum * 0.5
        if not np.isfinite(step_px) or step_px <= 0:
            raise ValueError("invalid synthetic step size")
        return step_px

    @staticmethod
    def _validate_interruptions(scripted: Mapping[int, str] | None) -> dict[int, str]:
        if scripted is None:
            return {}
        if not isinstance(scripted, Mapping):
            raise TypeError("scripted_interruptions must be a mapping of episode_step -> reason")
        result: dict[int, str] = {}
        for key, reason in scripted.items():
            if type(key) is not int or key < 0:
                raise ValueError("scripted interruption steps must be non-negative integers")
            if not isinstance(reason, str) or not reason:
                raise ValueError("scripted interruption reasons must be non-empty strings")
            result[key] = reason
        return result

    def _build_task_state(self) -> Any:
        state = self._reward.state()
        start_x = float(state["start_x"])
        target_x = float(state["target_x"])
        direction = int(state["direction"])
        distance = float(state["target_distance_px"])
        signed_progress = direction * (self._x - start_x) / distance
        distance_to_target = direction * (target_x - self._x) / distance
        best_progress = float(min(1.0, max(0.0, state["best_progress"])))
        step_fraction = min(1.0, self._steps / float(self.max_episode_steps)) if self.max_episode_steps else 1.0
        return runtime.make_task_state(
            direction=direction,
            signed_progress=float(signed_progress),
            distance_to_target_normalized=float(distance_to_target),
            best_progress=best_progress,
            step_fraction=float(step_fraction),
            valid=True,
        )

    def _build_metadata(self) -> dict:
        self._sample_sequence += 1
        self._game_tick += 1
        layout = self._layout
        return {
            "transport_instance_id": SYNTHETIC_TRANSPORT_ID,
            "schema_version": layout.SCHEMA,
            "dtype": layout.DTYPE,
            "dimension": layout.DIMENSION,
            "fields": [{"name": name, "offset": offset, "length": length}
                       for name, offset, length in layout.FIELDS],
            "world_session_id": self.world_session_id,
            "sample_sequence": self._sample_sequence,
            "game_tick": self._game_tick,
            "player_center_world": [float(self._x), 0.0],
            "target_identity": None,
            "active_profile_id": "",
            "legacy_sample_usable": True,
            "legacy_profile_matches": True,
            "legacy_capture_fault": False,
            "invalid_reasons": [""] * 10,
            "quality_schema": layout.QUALITY_SCHEMA,
            "quality": copy.deepcopy(self._quality_template),
        }

    def _build_v2_values(self) -> np.ndarray:
        layout = self._layout
        values = np.zeros(layout.DIMENSION, dtype=np.float64)

        def put(field: str, sequence) -> None:
            offset, length = layout.field_range(field)
            items = tuple(sequence)
            if len(items) != length:
                raise AssertionError(f"synthetic field {field} length mismatch")
            values[offset:offset + length] = items

        for group, present in _GROUP_PRESENT.items():
            values[layout.quality_flag_index(group, "read_ok")] = 1.0
            values[layout.quality_flag_index(group, "support_known")] = 1.0
            values[layout.quality_flag_index(group, "present")] = 1.0 if present else 0.0

        put("player_values", (0.0, 0.0, 1.0, 0.0, 1.0, 1.0))
        put("player_masks", (1.0, 1.0, 1.0, 1.0, 1.0, 1.0))
        put("target_values", (0.0,) * 5)
        put("target_masks", (0.0,) * 5)
        put("aim_values", (1.0, 0.0))
        put("aim_masks", (1.0, 1.0))

        onehot = [0.0] * 11
        onehot[0] = 1.0  # category: empty
        onehot[6 + 4] = 1.0  # mode: unknown
        put("weapon_onehot", onehot)
        put("weapon_values", (0.0,) * 10)
        put("weapon_masks", (0.0,) * 10)
        ammo = [0.0] * 4
        ammo[0] = 1.0  # not_required
        put("weapon_ammo", ammo)

        buff = [0.0] * 25
        buff[1] = 1.0  # buff_count_mask
        buff[8:14] = [1.0] * 6  # 6 effect categories known (none active)
        buff[17] = 1.0  # move_speed_multiplier
        buff[18] = 1.0
        buff[20] = 1.0  # stat_defense mask
        buff[21] = 100.0  # life_max
        buff[22] = 1.0
        buff[24] = 1.0  # endurance mask
        put("buff_values", buff)

        put("hook_values", (0.0,) * 6)
        put("hook_masks", (0.0,) * 6)

        put("movement_values", (
            0.0, 0.0,  # extra jump
            0.0, 0.0,  # dash
            0.0, 0.0,  # flight enabled / ratio
            3.0, 6.0, 0.08, 5.01, 15.0, 0.0,
        ))
        put("movement_masks", (
            1.0, 1.0, 1.0, 1.0,
            1.0, 0.0,  # flight ratio unknown when flight disabled
            1.0, 1.0, 1.0, 1.0, 1.0, 1.0,
        ))

        solid = [0.0] * _TERRAIN_CELLS
        for column in range(17):
            solid[16 * 17 + column] = 1.0  # ground row at the bottom of the window
        put("terrain_solid", solid)
        put("terrain_platform", (0.0,) * _TERRAIN_CELLS)
        put("terrain_liquid", (0.0,) * (_TERRAIN_CELLS * 4))
        put("terrain_geometry_known", (1.0,) * _TERRAIN_CELLS)
        put("terrain_geometry_error", (0.0,) * _TERRAIN_CELLS)
        put("terrain_center_offset", (0.0, 0.0))
        put("terrain_center_offset_mask", (1.0, 1.0))
        put("terrain_support_drop", (0.0,) * 17)
        put("terrain_support_found", (1.0,) * 17)
        put("terrain_support_known", (1.0,) * 17)

        put("environment_hazard", (0.0,) * _TERRAIN_CELLS)
        put("environment_hazard_known", (1.0,) * _TERRAIN_CELLS)
        put("environment_hazard_error", (0.0,) * _TERRAIN_CELLS)
        put("environment_breath_ratio", (1.0,))
        put("environment_breath_mask", (1.0,))

        put("projectile_slots", (0.0,) * (_PROJECTILE_SLOTS * _PROJECTILE_FEATURES))
        put("projectile_slots_present", (0.0,) * _PROJECTILE_SLOTS)
        put("projectile_overflow", (0.0,))
        put("projectile_coverage_complete", (1.0,))
        put("projectile_hazard_unknown", (0.0,))
        return values

    @staticmethod
    def _encode_payload(metadata: dict, values: np.ndarray) -> bytes:
        metadata_bytes = json.dumps(metadata, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
        return (struct.pack("!I", len(metadata_bytes)) + metadata_bytes
                + struct.pack(f"!{values.size}f", *values.tolist()))

    def _observe(self) -> np.ndarray:
        values = self._build_v2_values()
        metadata = self._build_metadata()
        payload = self._encode_payload(metadata, values)
        decoded_metadata, decoded_values, quality = runtime.decode_v2_payload(payload)
        snapshot = runtime.make_observation_v2(decoded_metadata, decoded_values, quality)
        task_state = self._build_task_state()
        observation = np.asarray(self._observation_builder(snapshot, task_state), dtype=np.float32).reshape(-1)
        if observation.shape != (self._runtime.policy_dimension,):
            raise RuntimeError("policy observation dimension mismatch: " + str(observation.shape))
        if not np.isfinite(observation).all():
            raise RuntimeError("policy observation must be finite")
        decision = runtime.evaluate_admission(snapshot, self.task_contract)
        if not decision.eligible:
            self._active = False
            raise EpisodeInterrupted("task_ineligible:" + ",".join(decision.reason_codes))
        self._last_metadata = decoded_metadata
        self._last_quality = quality
        self._last_admission = runtime.admission_decision_dict(decision)
        return observation

    def _quality_summary(self) -> dict:
        quality = self._last_quality
        if quality is None:
            raise RuntimeError("quality facts unavailable before first observation")
        cells_terrain = quality.terrain
        cells_environment = quality.environment
        return {
            "quality_schema": self.quality_schema,
            "capture_fault": quality.capture_fault,
            "groups": quality.group_statuses(),
            "terrain": {
                "cells_total": cells_terrain.cells_total,
                "cells_known": cells_terrain.cells_known,
                "cells_unknown": cells_terrain.cells_unknown,
                "cells_error": cells_terrain.cells_error,
            },
            "environment": {
                "cells_total": cells_environment.cells_total,
                "cells_known": cells_environment.cells_known,
                "cells_unknown": cells_environment.cells_unknown,
                "cells_error": cells_environment.cells_error,
            },
            "fingerprint": {
                "version": quality.fingerprint_version,
                "value": quality.fingerprint_value,
            },
        }

    def _info(self, *, end_reason: str | None) -> dict:
        return {
            "soft_reset": True,
            "synthetic": True,
            "reward_placeholder": False,
            "episode_steps": self._steps,
            "end_reason": end_reason,
            "observation_version": "v2",
            "task_contract": self.task_contract,
            "policy_schema": self.policy_schema,
            "policy_normalization": self.policy_normalization,
            "observation_schema": self.observation_schema,
            "quality_schema": self.quality_schema,
            "admission_schema": self.admission_schema,
            "admission": dict(self._last_admission) if self._last_admission is not None else None,
            "quality_summary": self._quality_summary(),
            "observation_metadata": copy.deepcopy(self._last_metadata),
        }
