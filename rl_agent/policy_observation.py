"""策略观测（`policy-observation-1`）：V2 原始向量 + 任务状态，固定 3493 维。

规范来源：MASTER-SPEC §8。
- 输入必须是 observation-v2-1 且 dimension 3487，不做截断/补零，否则 ValueError；
- 归一化按 layout 常量逐段应用：identity 保持原值，signed_log 用
  `sign(x)*log1p(|x|/scale)`（有限、保序、不截断）；
- 二值掩码 / one-hot / 比例保持 0/1 或原值，输出全为有限 float32；
- 任务状态 6 分量顺序固定，追加在 offset 3487；
- 依赖仅 numpy + gymnasium。
"""
from __future__ import annotations

import math
from dataclasses import dataclass

import gymnasium as gym
import numpy as np

from .observation_v2_layout import (
    AIM_ELEMENTS,
    BINARY_MASK_RANGES,
    BUFF_VALUES,
    DETAIL,
    DIMENSION,
    FIELDS,
    GROUPS,
    HOOK_ELEMENTS,
    MASK_INDICES,
    MOVEMENT_ELEMENTS,
    PLAYER_ELEMENTS,
    PROJECTILE_FEATURES,
    PROJECTILE_SLOTS,
    SCHEMA,
    TARGET_ELEMENTS,
    WEAPON_AMMO,
    WEAPON_CATEGORY,
    WEAPON_MODE,
    WEAPON_VALUES,
    field_range,
)

POLICY_SCHEMA = "policy-observation-1"
POLICY_DIMENSION = 3493
NORMALIZATION_VERSION = "policy-normalization-1"
TASK_STATE_OFFSET = DIMENSION
TASK_STATE_LENGTH = 6
TASK_STATE_VALID_INDEX = TASK_STATE_OFFSET + TASK_STATE_LENGTH - 1
TASK_STATE_NAMES = ("direction", "signed_progress", "distance_to_target_normalized",
                    "best_progress", "step_fraction", "valid")
# 任务状态自身收敛到 float32 可表示范围；V2 原始值不允许截断。
_TASK_STATE_RATIO_LIMIT = 1.0
_RATIO_EPSILON = 1e-6

# 由 layout 的 binary_mask_ranges 派生（禁止手写偏移）。
MASK_RANGES = tuple(BINARY_MASK_RANGES)

_MIXED_TRANSFORMS = {
    # (transform, scale) 逐元素；顺序与 layout 元素顺序一致。
    "target_values": (
        ("signed_log", 1200.0), ("signed_log", 1200.0),
        ("signed_log", 32.0), ("signed_log", 32.0),
        ("identity", None),
    ),
    "weapon_values": (
        ("signed_log", 120.0), ("signed_log", 120.0), ("signed_log", 120.0), ("signed_log", 120.0),
        ("signed_log", 100.0), ("signed_log", 20.0), ("signed_log", 32.0),
        ("signed_log", 640.0), ("identity", None), ("signed_log", 640.0),
    ),
    "buff_values": (
        ("signed_log", 32.0), ("identity", None),
        ("identity", None), ("identity", None), ("identity", None),
        ("identity", None), ("identity", None), ("identity", None),
        ("identity", None), ("identity", None), ("identity", None),
        ("identity", None), ("identity", None), ("identity", None),
        ("identity", None),
        ("signed_log", 300.0), ("identity", None),
        ("identity", None), ("identity", None),
        ("signed_log", 16.0), ("identity", None),
        ("signed_log", 100.0), ("identity", None),
        ("identity", None), ("identity", None),
    ),
    "hook_values": (
        ("identity", None), ("identity", None), ("identity", None), ("identity", None),
        ("signed_log", 1200.0), ("signed_log", 1200.0),
    ),
    "movement_values": (
        ("identity", None), ("identity", None), ("identity", None), ("signed_log", 120.0),
        ("identity", None), ("identity", None),
        ("signed_log", 12.0), ("signed_log", 12.0), ("signed_log", 0.2), ("signed_log", 16.0),
        ("signed_log", 20.0), ("identity", None),
    ),
    "projectile_slots": tuple(
        transform
        for _slot in range(PROJECTILE_SLOTS)
        for transform in (("signed_log", 640.0), ("signed_log", 640.0),
                          ("signed_log", 32.0), ("signed_log", 32.0),
                          ("signed_log", 640.0), ("signed_log", 640.0))
    ),
}
_ELEMENT_TABLES = {
    "player_values": PLAYER_ELEMENTS,
    "target_values": TARGET_ELEMENTS,
    "aim_values": AIM_ELEMENTS,
    "weapon_values": WEAPON_VALUES,
    "buff_values": BUFF_VALUES,
    "hook_values": HOOK_ELEMENTS,
    "movement_values": MOVEMENT_ELEMENTS,
}
for _name, _transforms in _MIXED_TRANSFORMS.items():
    _length = field_range(_name)[1]
    if len(_transforms) != _length:
        raise AssertionError("mixed transform table length mismatch for " + _name)
if field_range("weapon_onehot")[1] != len(WEAPON_CATEGORY) + len(WEAPON_MODE):
    raise AssertionError("weapon_onehot element table mismatch")
if field_range("weapon_ammo")[1] != len(WEAPON_AMMO):
    raise AssertionError("weapon_ammo element table mismatch")


def _build_transform_arrays():
    """从 layout DETAIL + mixed 展开表构建逐索引变换；启动即校验完整划分。"""
    kind = np.zeros(DIMENSION, dtype=np.int8)  # 0 identity, 1 signed_log
    scale = np.ones(DIMENSION, dtype=np.float64)
    covered = np.zeros(DIMENSION, dtype=np.int8)
    segments = []

    def fill(field: str, offset: int, length: int, transforms) -> None:
        for index, (transform, value) in enumerate(transforms):
            flat = offset + index
            if covered[flat]:
                raise AssertionError("overlapping transform assignment at " + str(flat))
            covered[flat] = 1
            if transform == "signed_log":
                if not isinstance(value, float) or not math.isfinite(value) or value <= 0:
                    raise AssertionError("invalid signed_log scale for " + field)
                kind[flat] = 1
                scale[flat] = value
            elif transform != "identity":
                raise AssertionError("unknown transform " + transform)
        segments.append((field, offset, length, transforms))

    expected_offset = 0
    for name, offset, length, _block, _detail_kind, transform, value in DETAIL:
        if offset != expected_offset:
            raise AssertionError("layout detail is not contiguous at " + name)
        expected_offset = offset + length
        if transform == "mixed":
            transforms = _MIXED_TRANSFORMS.get(name)
            if transforms is None:
                raise AssertionError("missing mixed transform table for " + name)
            fill(name, offset, length, transforms)
        elif transform == "signed_log":
            fill(name, offset, length, (("signed_log", float(value)),) * length)
        else:
            fill(name, offset, length, (("identity", None),) * length)
    if expected_offset != DIMENSION or not covered.all():
        raise AssertionError("transform table does not cover the V2 vector")

    mask_indices = np.asarray(MASK_INDICES, dtype=np.int64)
    if kind[mask_indices].any():
        raise AssertionError("binary mask indices must stay identity")
    return kind, scale, tuple(segments)


_TRANSFORM_KIND, _TRANSFORM_SCALE, _TRANSFORM_SEGMENTS = _build_transform_arrays()
_POLICY_MASK_INDICES = np.asarray(MASK_INDICES, dtype=np.int64)
_POLICY_MASK_INDICES.setflags(write=False)


def _segment_name(field: str, offset: int, length: int) -> str:
    field_offset, field_length = field_range(field)
    elements = _ELEMENT_TABLES.get(field)
    if elements is not None and length == 1 and field_offset <= offset < field_offset + field_length:
        return elements[offset - field_offset]
    if field == "projectile_slots":
        slot, feature = divmod(offset - field_offset, len(PROJECTILE_FEATURES))
        return "slot" + str(slot) + "." + PROJECTILE_FEATURES[feature]
    if offset == field_offset and length == field_length:
        return field
    return field + "[" + str(offset - field_offset) + ":" + str(offset - field_offset + length) + "]"


def _build_transform_ranges() -> tuple[tuple[str, int, int, str, float | None], ...]:
    """把逐索引变换折叠成连续区间（不跨 layout 字段），便于诊断 / preflight 断言。"""
    result = []
    for field, offset, length, _block, _kind, _transform, _scale in DETAIL:
        cursor = offset
        while cursor < offset + length:
            kind = int(_TRANSFORM_KIND[cursor])
            scale = float(_TRANSFORM_SCALE[cursor]) if kind else None
            stop = cursor + 1
            while stop < offset + length:
                other_kind = int(_TRANSFORM_KIND[stop])
                other_scale = float(_TRANSFORM_SCALE[stop]) if other_kind else None
                if other_kind != kind or other_scale != scale:
                    break
                stop += 1
            transform = "signed_log" if kind else "identity"
            result.append((_segment_name(field, cursor, stop - cursor), cursor, stop - cursor, transform, scale))
            cursor = stop
    return tuple(result)


TRANSFORM_RANGES = _build_transform_ranges()


@dataclass(frozen=True)
class TaskState:
    """任务状态；6 分量顺序即 policy 观测尾部顺序。"""

    direction: int
    signed_progress: float
    distance_to_target_normalized: float
    best_progress: float
    step_fraction: float
    valid: bool


def _finite_number(value, name: str) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError("task_state." + name + " must be a finite number")
    number = float(value)
    if not math.isfinite(number):
        raise ValueError("task_state." + name + " must be finite")
    return number


def _task_state_array(task_state: TaskState) -> np.ndarray:
    if not isinstance(task_state, TaskState):
        raise TypeError("task_state must be policy_observation.TaskState")
    if type(task_state.direction) is not int or task_state.direction not in (-1, 1):
        raise ValueError("task_state.direction must be -1 or 1")
    state = [
        float(task_state.direction),
        _finite_number(task_state.signed_progress, "signed_progress"),
        _finite_number(task_state.distance_to_target_normalized, "distance_to_target_normalized"),
        _finite_number(task_state.best_progress, "best_progress"),
        _finite_number(task_state.step_fraction, "step_fraction"),
    ]
    if not isinstance(task_state.valid, (bool, np.bool_)):
        raise ValueError("task_state.valid must be a boolean")
    for index, name in ((3, "best_progress"), (4, "step_fraction")):
        if not -_RATIO_EPSILON <= state[index] <= _TASK_STATE_RATIO_LIMIT + _RATIO_EPSILON:
            raise ValueError("task_state." + name + " must be in [0, 1]")
        state[index] = min(max(state[index], 0.0), 1.0)
    state.append(1.0 if task_state.valid else 0.0)
    with np.errstate(over="ignore", invalid="ignore"):
        array = np.asarray(state, dtype=np.float32)
    if not np.isfinite(array).all():
        raise ValueError("task_state is not representable as finite float32")
    return array


def _snapshot_values(snapshot_v2) -> tuple[float, ...]:
    metadata = getattr(snapshot_v2, "metadata", None)
    values = getattr(snapshot_v2, "values", None)
    if not isinstance(metadata, dict) or values is None:
        raise ValueError("snapshot_v2 must expose metadata dict and values")
    if metadata.get("schema_version") != SCHEMA:
        raise ValueError("unsupported observation schema: " + repr(metadata.get("schema_version")))
    if type(metadata.get("dimension")) is not int or metadata["dimension"] != DIMENSION:
        raise ValueError("unsupported observation dimension metadata")
    if len(values) != DIMENSION:
        raise ValueError("observation vector length must be " + str(DIMENSION))
    return values


def _normalize(values: tuple[float, ...]) -> np.ndarray:
    raw = np.asarray(values, dtype=np.float64)
    if not np.isfinite(raw).all():
        raise ValueError("observation vector must be finite")
    mask = _TRANSFORM_KIND.astype(bool)
    normalized = np.array(raw, copy=True)
    if mask.any():
        normalized[mask] = np.sign(raw[mask]) * np.log1p(np.abs(raw[mask]) / _TRANSFORM_SCALE[mask])
    mask_values = raw[_POLICY_MASK_INDICES]
    if np.any((mask_values != 0.0) & (mask_values != 1.0)):
        raise ValueError("binary mask values must be 0 or 1")
    with np.errstate(over="ignore", invalid="ignore"):
        result = normalized.astype(np.float32)
    if not np.isfinite(result).all():
        raise ValueError("observation is not representable as finite float32")
    return result


def build_policy_observation(snapshot_v2, task_state: TaskState) -> np.ndarray:
    """把 observation-v2-1 快照 + 任务状态转换为固定 3493 维 float32 策略观测。"""
    values = _snapshot_values(snapshot_v2)
    task = _task_state_array(task_state)
    observation = np.empty(POLICY_DIMENSION, dtype=np.float32)
    observation[:DIMENSION] = _normalize(values)
    observation[DIMENSION:] = task
    if not np.isfinite(observation).all():
        raise ValueError("policy observation must be finite")
    return observation


def policy_observation_space() -> gym.spaces.Box:
    return gym.spaces.Box(low=-np.inf, high=np.inf, shape=(POLICY_DIMENSION,), dtype=np.float32)


def policy_mask_indices() -> np.ndarray:
    """只读的二进制掩码索引（由 layout binary_mask_ranges 派生，供 preflight 断言 0/1）。"""
    return _POLICY_MASK_INDICES


def policy_layout() -> dict:
    """policy 观测的机器可读布局（schema / 维度 / 掩码区间 / 变换区间 / 任务状态）。"""
    return {
        "schema": POLICY_SCHEMA,
        "dimension": POLICY_DIMENSION,
        "normalization_version": NORMALIZATION_VERSION,
        "observation_schema": SCHEMA,
        "observation_dimension": DIMENSION,
        "observation_groups": list(GROUPS),
        "observation_fields": [
            {"name": name, "offset": offset, "length": length} for name, offset, length in FIELDS
        ],
        "task_state": {
            "offset": TASK_STATE_OFFSET,
            "length": TASK_STATE_LENGTH,
            "names": list(TASK_STATE_NAMES),
            "valid_index": TASK_STATE_VALID_INDEX,
        },
        "mask_ranges": [
            {"name": name, "offset": offset, "length": length} for name, offset, length in MASK_RANGES
        ],
        "mask_indices_count": int(_POLICY_MASK_INDICES.size),
        "transform_ranges": [
            {"name": name, "offset": offset, "length": length, "transform": transform, "scale": scale}
            for name, offset, length, transform, scale in TRANSFORM_RANGES
        ],
    }
