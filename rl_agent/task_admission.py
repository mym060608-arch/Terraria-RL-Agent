"""任务准入（`task-admission-1`）：稳定性契约 + 版本匹配 + 指纹约束。

规范来源：MASTER-SPEC §7。要点：
- 未知/不支持的合同名一律抛 `AdmissionError`（ValueError 子类），运行期禁止静默降级；
- 跨版本快照（V1 合同拿 V2 快照，或反之）返回 `eligible=False` + `snapshot_schema_mismatch`；
- `legacy-v1-1` 保持旧行为（sample_usable / capture_fault / profile_matches）；
- `movement-validation-1` 只允许 weapon 段因 `equipment_signature` 单一差异而无效；
- `movement-generalization-1` 只要求移动所必需的字段，可选组错误被记录但不阻止准入。
"""
from __future__ import annotations

import math
from dataclasses import dataclass
from typing import Any

from .observation_layout import DIMENSION as V1_DIMENSION, SCHEMA as V1_SCHEMA
from .observation_quality import QUALITY_SCHEMA, QualityFacts
from .observation_v2_layout import (
    DIMENSION as V2_DIMENSION,
    GROUPS as V2_GROUPS,
    SCHEMA as V2_SCHEMA,
    movement_mask_index,
    player_mask_index,
    player_value_index,
)
from .tcp_client import Observation, ObservationV2

ADMISSION_SCHEMA = "task-admission-1"

LEGACY_V1 = "legacy-v1-1"
MOVEMENT_VALIDATION = "movement-validation-1"
MOVEMENT_GENERALIZATION = "movement-generalization-1"
CONTRACTS = (LEGACY_V1, MOVEMENT_VALIDATION, MOVEMENT_GENERALIZATION)

_OBSERVATION_VERSION = {LEGACY_V1: "v1", MOVEMENT_VALIDATION: "v1", MOVEMENT_GENERALIZATION: "v2"}
_CONTRACT_VERSION = {contract: int(contract.rsplit("-", 1)[1]) for contract in CONTRACTS}

# V1 validity 段：2746 起 9 位，组顺序与 ObservationV1Assembler.Groups 一致。
V1_VALIDITY_OFFSET = 2746
V1_VALIDITY_GROUPS = ("player", "target", "aim", "weapon", "hook", "movement",
                      "terrain", "environment", "projectiles")
V1_VALIDITY_INDEX = {group: index for index, group in enumerate(V1_VALIDITY_GROUPS)}
V1_PLAYER_DEAD_INDEX = 3
_V1_REQUIRED_VALIDITY = tuple(group for group in V1_VALIDITY_GROUPS if group != "weapon")

# movement-validation-1：weapon 段只允许签名差异。
ALLOWED_WEAPON_DIFFERENCES = frozenset(("equipment_signature",))
# movement-generalization-1：移动必需字段（语义名，索引由 layout 常量派生）。
V2_OPTIONAL_GROUPS = ("target", "aim", "weapon", "buff", "hook", "terrain", "environment", "projectiles")
_REQUIRED_MOVEMENT_MASKS = ("normal_run_speed_cap", "sprint_speed_cap", "run_acceleration")
_REQUIRED_PLAYER_MASKS = ("player_velocity_x", "player_velocity_y")


class AdmissionError(ValueError):
    """未知/不支持的合同名；构造期即抛出，禁止运行期静默降级。"""


@dataclass(frozen=True)
class AdmissionDecision:
    contract: str
    contract_version: int
    observation_version: str
    eligible: bool
    reason_codes: tuple[str, ...]
    ignored_group_errors: tuple[str, ...]
    configuration_fingerprint: str | None
    details: dict


def contract_observation_version(contract: str) -> str:
    """返回合同要求的观测版本（"v1" | "v2"）；未知合同抛 AdmissionError。"""
    try:
        return _OBSERVATION_VERSION[contract]
    except (KeyError, TypeError):
        raise AdmissionError("unknown task contract: " + repr(contract)) from None


def _ordered_unique(codes: list[str]) -> tuple[str, ...]:
    return tuple(dict.fromkeys(codes))


def _decision(contract: str, eligible: bool, reasons: list[str], ignored: list[str],
              fingerprint: str | None, details: dict) -> AdmissionDecision:
    return AdmissionDecision(
        contract=contract,
        contract_version=_CONTRACT_VERSION[contract],
        observation_version=_OBSERVATION_VERSION[contract],
        eligible=eligible,
        reason_codes=() if eligible else _ordered_unique(reasons),
        ignored_group_errors=_ordered_unique(ignored),
        configuration_fingerprint=fingerprint,
        details=details,
    )


def _quality_details(quality: QualityFacts) -> dict:
    return {
        "quality_schema": QUALITY_SCHEMA,
        "capture_fault": quality.capture_fault,
        "capture_fault_codes": list(quality.capture_fault_codes),
        "context": {
            "alive": quality.alive,
            "input_available": quality.input_available,
            "lifecycle_normal": quality.lifecycle_normal,
        },
        "fingerprint": {
            "version": quality.fingerprint_version,
            "value": quality.fingerprint_value,
        },
        "groups": quality.group_statuses(),
        "weapon": {
            "read_ok": quality.weapon.read_ok,
            "measurement_valid": quality.weapon.measurement_valid,
            "measurement_reason_codes": list(quality.weapon.measurement_reason_codes),
            "profile_id": quality.weapon.profile_id,
            "profile_matches": quality.weapon.profile_matches,
            "profile_differences": [
                {"field": difference.field, "expected": difference.expected, "actual": difference.actual}
                for difference in quality.weapon.profile_differences
            ],
        },
        "movement": {
            "read_ok": quality.movement.read_ok,
            "field_known": list(quality.movement.field_known),
            "supported_sources": list(quality.movement.supported_sources),
            "unsupported_sources": list(quality.movement.unsupported_sources),
            "reason_codes": list(quality.movement.reason_codes),
        },
        "terrain": _cell_details(quality.terrain),
        "environment": _cell_details(quality.environment),
        "target": {
            "read_ok": quality.target.read_ok,
            "scan_complete": quality.target.scan_complete,
            "present": quality.target.present,
        },
        "projectiles": {
            "read_ok": quality.projectiles.read_ok,
            "coverage_complete": quality.projectiles.coverage_complete,
            "unsupported_count": quality.projectiles.unsupported_count,
            "overflow": quality.projectiles.overflow,
        },
    }


def _cell_details(cells) -> dict:
    return {
        "cells_total": cells.cells_total,
        "cells_known": cells.cells_known,
        "cells_unknown": cells.cells_unknown,
        "cells_error": cells.cells_error,
        "unknown_ratio": cells.unknown_ratio,
        "error_ratio": cells.error_ratio,
    }


def _base_details(snapshot, metadata: dict, required_fingerprint: str | None) -> dict:
    return {
        "snapshot_sequence_state": getattr(snapshot, "sequence_state", None),
        "schema_version": metadata.get("schema_version"),
        "transport_instance_id": metadata.get("transport_instance_id"),
        "world_session_id": metadata.get("world_session_id"),
        "sample_sequence": metadata.get("sample_sequence"),
        "game_tick": metadata.get("game_tick"),
        "required_fingerprint": required_fingerprint,
    }


def _snapshot_observation_version(snapshot, metadata: dict) -> str | None:
    schema = metadata.get("schema_version")
    values = getattr(snapshot, "values", None)
    if schema == V1_SCHEMA and len(values) == V1_DIMENSION:
        return "v1"
    if schema == V2_SCHEMA and len(values) == V2_DIMENSION:
        return "v2"
    return None


def evaluate(snapshot, contract: str = LEGACY_V1, *,
             required_fingerprint: str | None = None) -> AdmissionDecision:
    """评估快照是否满足合同；返回只读决策（不修改快照）。

    `snapshot` 为 `tcp_client.Observation`（V1）或 `tcp_client.ObservationV2`（V2）。
    未知合同立刻抛 `AdmissionError`；其余不满足条件以 `eligible=False` + 稳定 reason code 表达。
    """
    if not isinstance(contract, str) or contract not in CONTRACTS:
        raise AdmissionError("unknown task contract: " + repr(contract))
    if required_fingerprint is not None:
        if not isinstance(required_fingerprint, str):
            raise ValueError("required_fingerprint must be a string or None")
        if contract == LEGACY_V1:
            raise ValueError("required_fingerprint is not supported by legacy contract")
    if not isinstance(snapshot, (Observation, ObservationV2)):
        raise ValueError("snapshot must be tcp_client.Observation or ObservationV2")
    metadata = snapshot.metadata
    if not isinstance(metadata, dict):
        raise ValueError("snapshot metadata must be a dict")
    details = _base_details(snapshot, metadata, required_fingerprint)

    observed = _snapshot_observation_version(snapshot, metadata)
    expected = _OBSERVATION_VERSION[contract]
    details["observed_observation_version"] = observed
    if observed != expected:
        return _decision(contract, False, ["snapshot_schema_mismatch"], [], None, details)

    quality = getattr(snapshot, "quality", None)
    details["observation_dimension"] = len(snapshot.values)
    if quality is not None:
        details.update(_quality_details(quality))

    if contract == LEGACY_V1:
        eligible, reasons = _evaluate_legacy(metadata)
        return _decision(contract, eligible, reasons, [], None, details)
    if contract == MOVEMENT_VALIDATION:
        eligible, reasons = _evaluate_movement_validation(snapshot, metadata, quality, required_fingerprint, details)
        fingerprint = quality.fingerprint_value if quality is not None else None
        return _decision(contract, eligible, reasons, [], fingerprint, details)
    eligible, reasons, ignored = _evaluate_movement_generalization(
        snapshot, metadata, quality, required_fingerprint, details)
    fingerprint = quality.fingerprint_value if quality is not None else None
    return _decision(contract, eligible, reasons, ignored, fingerprint, details)


def _evaluate_legacy(metadata: dict) -> tuple[bool, list[str]]:
    """旧 V1 行为，逐字节等价：usable / capture_fault / profile_matches 三项。"""
    reasons: list[str] = []
    if metadata.get("sample_usable") is not True:
        reasons.append("snapshot_unusable")
    if metadata.get("capture_fault") is not False:
        reasons.append("capture_fault")
    # 旧规则下 usable=True 蕴含 profile 匹配；不一致的快照按 unusable 拒绝。
    if metadata.get("profile_matches") is not True:
        reasons.append("snapshot_unusable")
    return not reasons, reasons


def _check_quality_extension(metadata: dict, quality: QualityFacts | None, reasons: list[str]) -> None:
    if quality is None:
        if metadata.get("quality_schema") is None:
            reasons.append("quality_extension_missing")
        else:
            reasons.append("unsupported_quality_schema")
        return
    if metadata.get("quality_schema") != QUALITY_SCHEMA:
        reasons.append("unsupported_quality_schema")
    if quality.capture_fault:
        reasons.append("capture_fault")


def _evaluate_movement_validation(snapshot, metadata: dict, quality: QualityFacts | None,
                                  required_fingerprint: str | None, details: dict) -> tuple[bool, list[str]]:
    reasons: list[str] = []
    _check_quality_extension(metadata, quality, reasons)
    if quality is None:
        return False, reasons
    if metadata.get("capture_fault") is not False:
        reasons.append("capture_fault")
    if not quality.alive:
        reasons.append("context_not_alive")
    if not quality.input_available:
        reasons.append("input_unavailable")
    if not quality.lifecycle_normal:
        reasons.append("lifecycle_abnormal")

    values = snapshot.values
    validity = values[V1_VALIDITY_OFFSET:V1_VALIDITY_OFFSET + len(V1_VALIDITY_GROUPS)]
    details["v1_validity"] = {group: validity[V1_VALIDITY_INDEX[group]] == 1.0 for group in V1_VALIDITY_GROUPS}
    for group in _V1_REQUIRED_VALIDITY:
        if validity[V1_VALIDITY_INDEX[group]] != 1.0:
            reasons.append("group_invalid:" + group)
    if values[V1_PLAYER_DEAD_INDEX] != 0.0:
        reasons.append("player_dead")

    weapon_valid = validity[V1_VALIDITY_INDEX["weapon"]] == 1.0
    differences = quality.weapon.difference_fields
    details["weapon"] = {
        "v1_validity": weapon_valid,
        "read_ok": quality.weapon.read_ok,
        "measurement_valid": quality.weapon.measurement_valid,
        "difference_fields": list(differences),
        "allowed_difference_fields": sorted(ALLOWED_WEAPON_DIFFERENCES),
    }
    if weapon_valid:
        if differences:
            reasons.append("weapon_profile_differences:" + ",".join(differences))
            reasons.extend("weapon_profile_difference:" + field for field in differences)
    else:
        if not quality.weapon.read_ok:
            reasons.append("weapon_measurement_invalid:read_not_ok")
        if not quality.weapon.measurement_valid:
            reasons.append("weapon_measurement_invalid:measurement_not_valid")
        disallowed = [field for field in differences if field not in ALLOWED_WEAPON_DIFFERENCES]
        if disallowed:
            reasons.append("weapon_profile_differences:" + ",".join(differences))
            reasons.extend("weapon_profile_difference:" + field for field in disallowed)

    field_known = quality.movement.field_known
    details["movement_field_known"] = list(field_known)
    if not all(field_known):
        reasons.append("movement_fields_unknown")

    world, sequence = metadata.get("world_session_id"), metadata.get("sample_sequence")
    if type(world) is not int or world <= 0 or type(sequence) is not int or sequence <= 0:
        reasons.append("invalid_identity")
    if required_fingerprint is not None and quality.fingerprint_value != required_fingerprint:
        reasons.append("configuration_fingerprint_mismatch")
    return not reasons, reasons


def _evaluate_movement_generalization(snapshot, metadata: dict, quality: QualityFacts | None,
                                      required_fingerprint: str | None,
                                      details: dict) -> tuple[bool, list[str], list[str]]:
    reasons: list[str] = []
    ignored: list[str] = []
    _check_quality_extension(metadata, quality, reasons)
    if quality is None:
        return False, reasons, ignored
    if not quality.alive:
        reasons.append("context_not_alive")
    if not quality.input_available:
        reasons.append("input_unavailable")
    if not quality.lifecycle_normal:
        reasons.append("lifecycle_abnormal")

    player = quality.group("player")
    if player.read_status != "ok":
        reasons.append("group_read_error:player")
    if player.support_status != "known":
        reasons.append("group_support_unknown:player")

    values = snapshot.values
    dead_value = values[player_value_index("player_dead")]
    dead_mask = values[player_mask_index("player_dead")]
    details["player"] = {"dead_value": dead_value, "dead_mask": dead_mask}
    if dead_value != 0.0:
        reasons.append("player_dead")
    if dead_mask != 1.0:
        reasons.append("required_field_unknown:player_dead")

    center = metadata.get("player_center_world")
    if (not isinstance(center, list) or len(center) != 2
            or any(type(component) not in (int, float) or not math.isfinite(component) for component in center)):
        reasons.append("player_position_invalid")

    world, sequence = metadata.get("world_session_id"), metadata.get("sample_sequence")
    if type(world) is not int or world <= 0 or type(sequence) is not int or sequence <= 0:
        reasons.append("invalid_identity")

    movement = quality.group("movement")
    details["movement"] = {"read_status": movement.read_status, "support_status": movement.support_status,
                           "present": movement.present}
    if movement.read_status != "ok":
        reasons.append("group_read_error:movement")
    required_masks = {}
    for element in _REQUIRED_MOVEMENT_MASKS:
        index = movement_mask_index(element)
        required_masks[element] = values[index]
        if values[index] != 1.0:
            reasons.append("required_field_unknown:" + element)
    for element in _REQUIRED_PLAYER_MASKS:
        index = player_mask_index(element)
        required_masks[element] = values[index]
        if values[index] != 1.0:
            reasons.append("required_field_unknown:" + element)
    details["required_masks"] = required_masks

    for group in V2_OPTIONAL_GROUPS:
        facts = quality.group(group)
        if facts.read_status == "error":
            ignored.append(group + ":read_error")
        if facts.support_status == "unknown":
            ignored.append(group + ":support_unknown")
    details["ignored_group_errors"] = list(ignored)
    details["terrain_unknown_ratio"] = quality.terrain.unknown_ratio
    details["terrain_error_ratio"] = quality.terrain.error_ratio
    details["environment_unknown_ratio"] = quality.environment.unknown_ratio
    details["environment_error_ratio"] = quality.environment.error_ratio
    details["projectile_coverage_complete"] = quality.projectiles.coverage_complete
    details["projectile_overflow"] = quality.projectiles.overflow
    details["player_center_world"] = list(center) if isinstance(center, list) else None

    if required_fingerprint is not None and quality.fingerprint_value != required_fingerprint:
        reasons.append("configuration_fingerprint_mismatch")
    return not reasons, reasons, ignored
