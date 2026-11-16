"""Observation quality extension (`observation-quality-1`) 严格解码。

对应 MASTER-SPEC §3：V1 快照的追加键与 V2 元数据使用同一个 quality 对象。
本模块只做纯数据校验/解析，不访问游戏、不读取向量；向量掩码一致性由
`tcp_client.decode_v2_snapshot` 负责。

严格性要求（§3.3）：
- 类型/键集合/长度逐项校验，未知键直接拒绝，禁止静默忽略造成语义漂移；
- quality 版本不支持时抛 `QualityError("unsupported_quality_schema")`；
- 无扩展时 `parse_quality` 返回 None（旧 V1 快照）。

错误码（稳定）：
    quality_extension_malformed  仅出现 quality_schema / quality 之一
    unsupported_quality_schema   版本不是 observation-quality-1
    invalid_quality_extension    结构/类型/取值不合法
"""
from __future__ import annotations

import re
from dataclasses import dataclass
from typing import Any, Mapping, Sequence

from .observation_v2_layout import GROUPS, QUALITY_SCHEMA, TERRAIN_CELLS

QUALITY_GROUPS = GROUPS
READ_STATUSES = ("ok", "missing", "error")
SUPPORT_STATUSES = ("known", "partial", "unknown")
PROFILE_DIFFERENCE_FIELDS = (
    "weapon_type", "weapon_prefix", "equipment_signature", "base_use_ticks", "base_animation_ticks",
)
MOVEMENT_FIELD_COUNT = 12
_FINGERPRINT = re.compile(r"equipment-v1:[0-9A-Fa-f]+")
_GROUP_KEYS = frozenset(("read_status", "support_status", "present", "reason_codes"))
_QUALITY_KEYS = frozenset((
    "capture_fault", "capture_fault_codes", "context", "fingerprint", "groups", "weapon",
    "movement", "terrain", "environment", "target", "projectiles",
))
_CONTEXT_KEYS = frozenset(("alive", "input_available", "lifecycle_normal"))
_FINGERPRINT_KEYS = frozenset(("version", "value"))
_WEAPON_KEYS = frozenset((
    "read_ok", "measurement_valid", "measurement_reason_codes", "profile_id",
    "profile_matches", "profile_differences",
))
_MOVEMENT_KEYS = frozenset((
    "read_ok", "field_known", "supported_sources", "unsupported_sources", "reason_codes",
))
_CELL_KEYS = frozenset(("cells_total", "cells_known", "cells_unknown", "cells_error"))
_TARGET_KEYS = frozenset(("read_ok", "scan_complete", "present"))
_PROJECTILE_KEYS = frozenset(("read_ok", "coverage_complete", "unsupported_count", "overflow"))
_DIFFERENCE_KEYS = frozenset(("field", "expected", "actual"))
GROUP_INDEX = {name: index for index, name in enumerate(GROUPS)}


class QualityError(ValueError):
    """质量扩展解码失败；`code` 为稳定错误码，`detail` 仅供诊断。"""

    def __init__(self, code: str, detail: str = ""):
        super().__init__(code if not detail else code + ": " + detail)
        self.code = code
        self.detail = detail


@dataclass(frozen=True)
class GroupQuality:
    """单组质量事实；read_status/support_status 与 quality_flags 7 标志一一对应。"""

    read_status: str
    support_status: str
    present: bool
    reason_codes: tuple[str, ...]


@dataclass(frozen=True)
class ProfileDifference:
    field: str
    expected: str
    actual: str


@dataclass(frozen=True)
class WeaponQuality:
    read_ok: bool
    measurement_valid: bool
    measurement_reason_codes: tuple[str, ...]
    profile_id: str
    profile_matches: bool
    profile_differences: tuple[ProfileDifference, ...]

    @property
    def difference_fields(self) -> tuple[str, ...]:
        return tuple(difference.field for difference in self.profile_differences)


@dataclass(frozen=True)
class MovementQuality:
    read_ok: bool
    field_known: tuple[bool, ...]
    supported_sources: tuple[str, ...]
    unsupported_sources: tuple[str, ...]
    reason_codes: tuple[str, ...]


@dataclass(frozen=True)
class CellQualitySummary:
    cells_total: int
    cells_known: int
    cells_unknown: int
    cells_error: int

    @property
    def unknown_ratio(self) -> float:
        return self.cells_unknown / self.cells_total if self.cells_total else 0.0

    @property
    def error_ratio(self) -> float:
        return self.cells_error / self.cells_total if self.cells_total else 0.0


@dataclass(frozen=True)
class TargetQuality:
    read_ok: bool
    scan_complete: bool
    present: bool


@dataclass(frozen=True)
class ProjectileQuality:
    read_ok: bool
    coverage_complete: bool
    unsupported_count: int
    overflow: bool


@dataclass(frozen=True)
class QualityFacts:
    """observation-quality-1 的完整不可变视图；`groups` 严格按 GROUPS 顺序 10 项。"""

    schema: str
    capture_fault: bool
    capture_fault_codes: tuple[str, ...]
    alive: bool
    input_available: bool
    lifecycle_normal: bool
    fingerprint_version: str
    fingerprint_value: str
    groups: tuple[GroupQuality, ...]
    weapon: WeaponQuality
    movement: MovementQuality
    terrain: CellQualitySummary
    environment: CellQualitySummary
    target: TargetQuality
    projectiles: ProjectileQuality

    def group(self, name: str) -> GroupQuality:
        try:
            return self.groups[GROUP_INDEX[name]]
        except KeyError:
            raise KeyError("unknown observation-quality group: " + str(name)) from None

    def group_statuses(self) -> dict[str, dict[str, Any]]:
        """只读诊断视图：组名 -> read/support/present。"""
        return {
            name: {
                "read_status": quality.read_status,
                "support_status": quality.support_status,
                "present": quality.present,
            }
            for name, quality in zip(GROUPS, self.groups)
        }


def _fail(detail: str) -> QualityError:
    return QualityError("invalid_quality_extension", detail)


def _mapping(value: Any, where: str, keys: frozenset[str]) -> Mapping[str, Any]:
    if not isinstance(value, dict):
        raise _fail(where + " must be an object")
    actual = frozenset(value.keys())
    if actual != keys:
        raise _fail(where + " keys mismatch: missing=" + repr(sorted(keys - actual))
                    + " unknown=" + repr(sorted(actual - keys)))
    return value


def _boolean(value: Any, where: str) -> bool:
    if type(value) is not bool:
        raise _fail(where + " must be a boolean")
    return value


def _string(value: Any, where: str) -> str:
    if not isinstance(value, str):
        raise _fail(where + " must be a string")
    return value


def _integer(value: Any, where: str) -> int:
    if type(value) is not int:
        raise _fail(where + " must be an integer")
    return value


def _strings(value: Any, where: str) -> tuple[str, ...]:
    if not isinstance(value, list) or any(not isinstance(item, str) for item in value):
        raise _fail(where + " must be a list of strings")
    return tuple(value)


def _group(value: Any, where: str) -> GroupQuality:
    obj = _mapping(value, where, _GROUP_KEYS)
    read_status = _string(obj["read_status"], where + ".read_status")
    if read_status not in READ_STATUSES:
        raise _fail(where + ".read_status is not a valid status: " + read_status)
    support_status = _string(obj["support_status"], where + ".support_status")
    if support_status not in SUPPORT_STATUSES:
        raise _fail(where + ".support_status is not a valid status: " + support_status)
    return GroupQuality(read_status, support_status,
                        _boolean(obj["present"], where + ".present"),
                        _strings(obj["reason_codes"], where + ".reason_codes"))


def _differences(value: Any) -> tuple[ProfileDifference, ...]:
    if not isinstance(value, list):
        raise _fail("quality.weapon.profile_differences must be a list")
    result = []
    for index, entry in enumerate(value):
        where = "quality.weapon.profile_differences[" + str(index) + "]"
        obj = _mapping(entry, where, _DIFFERENCE_KEYS)
        field = _string(obj["field"], where + ".field")
        if field not in PROFILE_DIFFERENCE_FIELDS:
            raise _fail(where + ".field is not a known profile difference: " + field)
        result.append(ProfileDifference(field, _string(obj["expected"], where + ".expected"),
                                        _string(obj["actual"], where + ".actual")))
    return tuple(result)


def _weapon(value: Any) -> WeaponQuality:
    obj = _mapping(value, "quality.weapon", _WEAPON_KEYS)
    return WeaponQuality(
        _boolean(obj["read_ok"], "quality.weapon.read_ok"),
        _boolean(obj["measurement_valid"], "quality.weapon.measurement_valid"),
        _strings(obj["measurement_reason_codes"], "quality.weapon.measurement_reason_codes"),
        _string(obj["profile_id"], "quality.weapon.profile_id"),
        _boolean(obj["profile_matches"], "quality.weapon.profile_matches"),
        _differences(obj["profile_differences"]),
    )


def _movement(value: Any) -> MovementQuality:
    obj = _mapping(value, "quality.movement", _MOVEMENT_KEYS)
    field_known = obj["field_known"]
    if (not isinstance(field_known, list) or len(field_known) != MOVEMENT_FIELD_COUNT
            or any(type(flag) is not bool for flag in field_known)):
        raise _fail("quality.movement.field_known must be 12 booleans")
    return MovementQuality(
        _boolean(obj["read_ok"], "quality.movement.read_ok"),
        tuple(field_known),
        _strings(obj["supported_sources"], "quality.movement.supported_sources"),
        _strings(obj["unsupported_sources"], "quality.movement.unsupported_sources"),
        _strings(obj["reason_codes"], "quality.movement.reason_codes"),
    )


def _cells(value: Any, where: str) -> CellQualitySummary:
    obj = _mapping(value, where, _CELL_KEYS)
    cells = CellQualitySummary(*(_integer(obj[key], where + "." + key) for key in
                                 ("cells_total", "cells_known", "cells_unknown", "cells_error")))
    if cells.cells_total != TERRAIN_CELLS:
        raise _fail(where + ".cells_total must be " + str(TERRAIN_CELLS))
    if min(cells.cells_known, cells.cells_unknown, cells.cells_error) < 0:
        raise _fail(where + " has a negative cell count")
    if cells.cells_known + cells.cells_unknown + cells.cells_error != cells.cells_total:
        raise _fail(where + " cell counts do not add up to cells_total")
    return cells


def _target(value: Any) -> TargetQuality:
    obj = _mapping(value, "quality.target", _TARGET_KEYS)
    return TargetQuality(_boolean(obj["read_ok"], "quality.target.read_ok"),
                         _boolean(obj["scan_complete"], "quality.target.scan_complete"),
                         _boolean(obj["present"], "quality.target.present"))


def _projectiles(value: Any) -> ProjectileQuality:
    obj = _mapping(value, "quality.projectiles", _PROJECTILE_KEYS)
    unsupported = _integer(obj["unsupported_count"], "quality.projectiles.unsupported_count")
    if unsupported < 0:
        raise _fail("quality.projectiles.unsupported_count must be non-negative")
    return ProjectileQuality(_boolean(obj["read_ok"], "quality.projectiles.read_ok"),
                             _boolean(obj["coverage_complete"], "quality.projectiles.coverage_complete"),
                             unsupported, _boolean(obj["overflow"], "quality.projectiles.overflow"))


def decode_quality(value: Any) -> QualityFacts:
    """严格解析 quality 对象本身；任何偏差抛 QualityError。"""
    obj = _mapping(value, "quality", _QUALITY_KEYS)
    capture_fault = _boolean(obj["capture_fault"], "quality.capture_fault")
    capture_fault_codes = _strings(obj["capture_fault_codes"], "quality.capture_fault_codes")
    context = _mapping(obj["context"], "quality.context", _CONTEXT_KEYS)
    alive = _boolean(context["alive"], "quality.context.alive")
    input_available = _boolean(context["input_available"], "quality.context.input_available")
    lifecycle_normal = _boolean(context["lifecycle_normal"], "quality.context.lifecycle_normal")
    fingerprint = _mapping(obj["fingerprint"], "quality.fingerprint", _FINGERPRINT_KEYS)
    fingerprint_version = _string(fingerprint["version"], "quality.fingerprint.version")
    fingerprint_value = _string(fingerprint["value"], "quality.fingerprint.value")
    if not fingerprint_version:
        raise _fail("quality.fingerprint.version must not be empty")
    if fingerprint_value and not _FINGERPRINT.fullmatch(fingerprint_value):
        raise _fail("quality.fingerprint.value must be equipment-v1:<hex> or empty")
    groups = obj["groups"]
    if not isinstance(groups, dict) or set(groups.keys()) != set(GROUPS):
        raise _fail("quality.groups must contain exactly the 10 group names")
    ordered = tuple(_group(groups[name], "quality.groups." + name) for name in GROUPS)
    return QualityFacts(
        schema=QUALITY_SCHEMA,
        capture_fault=capture_fault,
        capture_fault_codes=capture_fault_codes,
        alive=alive,
        input_available=input_available,
        lifecycle_normal=lifecycle_normal,
        fingerprint_version=fingerprint_version,
        fingerprint_value=fingerprint_value,
        groups=ordered,
        weapon=_weapon(obj["weapon"]),
        movement=_movement(obj["movement"]),
        terrain=_cells(obj["terrain"], "quality.terrain"),
        environment=_cells(obj["environment"], "quality.environment"),
        target=_target(obj["target"]),
        projectiles=_projectiles(obj["projectiles"]),
    )


def quality_extension_present(metadata: Mapping[str, Any]) -> bool:
    """metadata 是否携带 quality 扩展（V1 可选追加键 / V2 必需）。"""
    return "quality_schema" in metadata or "quality" in metadata


def parse_quality(metadata: Mapping[str, Any]) -> QualityFacts | None:
    """从快照 metadata 解析质量扩展；无扩展返回 None。

    - 两个键必须同时出现（`quality_extension_malformed`）；
    - `quality_schema` 必须是 observation-quality-1（`unsupported_quality_schema`）；
    - quality 对象严格解析（`invalid_quality_extension`）。
    """
    if not isinstance(metadata, Mapping):
        raise QualityError("invalid_quality_extension", "metadata must be a mapping")
    has_schema = "quality_schema" in metadata
    has_quality = "quality" in metadata
    if not has_schema and not has_quality:
        return None
    if not has_schema or not has_quality:
        raise QualityError("quality_extension_malformed",
                           "quality_schema and quality must appear together")
    schema = metadata["quality_schema"]
    if not isinstance(schema, str):
        raise QualityError("invalid_quality_extension", "quality_schema must be a string")
    if schema != QUALITY_SCHEMA:
        raise QualityError("unsupported_quality_schema", schema)
    return decode_quality(metadata["quality"])
