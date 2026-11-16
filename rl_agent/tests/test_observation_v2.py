"""Observation V2 / observation-quality-1 布局与严格解码测试。

本文件同时导出其他 T5 测试文件复用的合成快照构造器；所有数据均为离线合成，
不代表游戏内验证。
"""
import json
import math
import struct
import unittest
from pathlib import Path

from rl_agent import observation_v2_layout as L
from rl_agent.observation_layout import DIMENSION as V1_DIMENSION
from rl_agent.observation_layout import FIELDS as V1_FIELDS
from rl_agent.observation_layout import SCHEMA as V1_SCHEMA
from rl_agent.observation_quality import decode_quality, parse_quality
from rl_agent.tcp_client import (Observation, ObservationV2, ProtocolError, _decode_v1_snapshot,
                                 decode_snapshot, decode_v2_snapshot)

ROOT = Path(__file__).resolve().parents[2]
SPEC_PATH = ROOT / ".ai-scratch/p03-t04/spec/layout-v2.json"
TRANSPORT_ID = "0123456789abcdef0123456789abcdef"
V2_SCHEMA = L.SCHEMA
QUALITY_SCHEMA = L.QUALITY_SCHEMA
DIMENSION = L.DIMENSION
GROUPS = L.GROUPS


# --------------------------------------------------------------------------- #
# 合成快照构造器（V1 / V2 / quality），供 test_task_admission / test_policy_observation 复用
# --------------------------------------------------------------------------- #
def default_quality():
    """健康玩家 + 火枪的默认质量事实；返回可变 dict，测试可原地调整。"""
    groups = {name: {"read_status": "ok", "support_status": "known", "present": False,
                     "reason_codes": []} for name in GROUPS}
    for name in ("player", "aim", "weapon", "movement", "terrain", "environment"):
        groups[name]["present"] = True
    return {
        "capture_fault": False,
        "capture_fault_codes": [],
        "context": {"alive": True, "input_available": True, "lifecycle_normal": True},
        "fingerprint": {"version": "equipment-v1", "value": "equipment-v1:" + "AB" * 32},
        "groups": groups,
        "weapon": {"read_ok": True, "measurement_valid": True, "measurement_reason_codes": [],
                   "profile_id": "musket", "profile_matches": True, "profile_differences": []},
        "movement": {"read_ok": True, "field_known": [True] * 12,
                     "supported_sources": [], "unsupported_sources": [], "reason_codes": []},
        "terrain": {"cells_total": 289, "cells_known": 289, "cells_unknown": 0, "cells_error": 0},
        "environment": {"cells_total": 289, "cells_known": 289, "cells_unknown": 0, "cells_error": 0},
        "target": {"read_ok": True, "scan_complete": True, "present": False},
        "projectiles": {"read_ok": True, "coverage_complete": True,
                        "unsupported_count": 0, "overflow": False},
    }


def apply_quality_flags(values, quality):
    """把 quality.groups 映射到向量 quality_flags 段（组先序 × 7 标志）。"""
    read_flag = {"ok": "read_ok", "missing": "read_missing", "error": "read_error"}
    support_flag = {"known": "support_known", "partial": "support_partial", "unknown": "support_unknown"}
    for group in GROUPS:
        facts = quality["groups"][group]
        for flag in ("read_ok", "read_missing", "read_error"):
            values[L.quality_flag_index(group, flag)] = 1.0 if flag == read_flag[facts["read_status"]] else 0.0
        for flag in ("support_known", "support_partial", "support_unknown"):
            values[L.quality_flag_index(group, flag)] = 1.0 if flag == support_flag[facts["support_status"]] else 0.0
        values[L.quality_flag_index(group, "present")] = 1.0 if facts["present"] else 0.0
    return values


def _put(values, field, entries):
    offset, length = L.field_range(field)
    if len(entries) != length:
        raise AssertionError(field + " expects " + str(length) + " entries")
    for index, value in enumerate(entries):
        values[offset + index] = float(value)


def v2_values(quality=None):
    """默认 3487 维 V2 向量：健康玩家、火枪、无目标/Buff/钩爪/投射物。"""
    q = default_quality() if quality is None else quality
    values = [0.0] * DIMENSION
    _put(values, "player_values", [3.0, -1.0, 1.0, 0.0, 1.0, 1.0])
    _put(values, "player_masks", [1.0] * 6)
    _put(values, "target_values", [0.0] * 5)
    _put(values, "target_masks", [0.0] * 5)
    _put(values, "aim_values", [0.6, 0.8])
    _put(values, "aim_masks", [1.0, 1.0])
    onehot = [0.0] * 11
    onehot[3] = 1.0   # category: ranged_gun
    onehot[6 + 2] = 1.0  # mode: projectile
    _put(values, "weapon_onehot", onehot)
    _put(values, "weapon_values", [32.0, 32.0, 0.0, 0.0, 20.0, 5.0, 16.0, 640.0, 0.1, 100.0])
    _put(values, "weapon_ammo", [0.0, 1.0, 0.0, 0.0])
    _put(values, "weapon_masks", [1.0] * 10)
    buff = [0.0] * 25
    buff[1] = 1.0   # buff_count_mask
    buff[8:14] = [1.0] * 6  # effect_known
    buff[16] = 1.0  # min_remaining_ticks_mask
    buff[17] = 1.0  # move_speed_multiplier
    buff[18] = 1.0
    buff[20] = 1.0
    buff[21] = 100.0
    buff[22] = 1.0
    buff[24] = 1.0
    _put(values, "buff_values", buff)
    _put(values, "hook_values", [0.0, 0.0, 0.0, 0.0, 0.0, 0.0])
    _put(values, "hook_masks", [1.0, 0.0, 0.0, 0.0, 0.0, 0.0])
    _put(values, "movement_values", [0.0, 1.0, 0.0, 0.0, 0.0, 0.0,
                                     8.0, 10.0, 0.2, 16.0, 20.0, 0.0])
    _put(values, "movement_masks", [1.0] * 12)
    _put(values, "terrain_solid", [0.0] * 289)
    _put(values, "terrain_platform", [0.0] * 289)
    _put(values, "terrain_liquid", [0.0] * 1156)
    _put(values, "terrain_geometry_known", [1.0] * 289)
    _put(values, "terrain_geometry_error", [0.0] * 289)
    _put(values, "terrain_center_offset", [0.0, 0.0])
    _put(values, "terrain_center_offset_mask", [1.0, 1.0])
    _put(values, "terrain_support_drop", [0.0] * 17)
    _put(values, "terrain_support_found", [0.0] * 17)
    _put(values, "terrain_support_known", [1.0] * 17)
    _put(values, "environment_hazard", [0.0] * 289)
    _put(values, "environment_hazard_known", [1.0] * 289)
    _put(values, "environment_hazard_error", [0.0] * 289)
    _put(values, "environment_breath_ratio", [1.0])
    _put(values, "environment_breath_mask", [1.0])
    _put(values, "projectile_slots", [0.0] * 48)
    _put(values, "projectile_slots_present", [0.0] * 8)
    _put(values, "projectile_overflow", [0.0])
    _put(values, "projectile_coverage_complete", [1.0])
    _put(values, "projectile_hazard_unknown", [0.0])
    apply_quality_flags(values, q)
    return values


def v2_metadata(quality=None, **overrides):
    q = default_quality() if quality is None else quality
    metadata = {
        "transport_instance_id": TRANSPORT_ID,
        "schema_version": V2_SCHEMA,
        "dtype": "float32-be",
        "dimension": DIMENSION,
        "fields": [{"name": name, "offset": offset, "length": length}
                   for name, offset, length in L.FIELDS],
        "world_session_id": 1,
        "sample_sequence": 1,
        "game_tick": 0,
        "player_center_world": [100.0, 200.0],
        "target_identity": None,
        "active_profile_id": "musket",
        "legacy_sample_usable": True,
        "legacy_profile_matches": True,
        "legacy_capture_fault": False,
        "invalid_reasons": [""] * 10,
        "quality_schema": QUALITY_SCHEMA,
        "quality": q,
    }
    metadata.update(overrides)
    return metadata


def encode_v2(metadata, values):
    raw = json.dumps(metadata).encode("utf-8")
    return struct.pack("!I", len(raw)) + raw + struct.pack(f"!{DIMENSION}f", *values)


def v2_snapshot(quality=None, values=None, sequence_state="first", **metadata_overrides):
    q = default_quality() if quality is None else quality
    vector = v2_values(q) if values is None else list(values)
    metadata = v2_metadata(q, **metadata_overrides)
    return ObservationV2(metadata, tuple(float(x) for x in vector), decode_quality(q), sequence_state)


def v1_values():
    """默认 2755 维 V1 向量：9 位 validity 全 1，玩家存活。"""
    values = [0.0] * V1_DIMENSION
    values[2] = 1.0   # player_health_ratio
    values[4] = 1.0   # player_facing
    values[5] = 1.0   # player_gravity_direction
    values[12] = 0.6  # aim_direction.x
    values[13] = 0.8
    values[2746:] = [1.0] * 9
    return values


def v1_metadata(quality=None, **overrides):
    metadata = {
        "transport_instance_id": TRANSPORT_ID,
        "schema_version": V1_SCHEMA,
        "world_session_id": 1,
        "sample_sequence": 1,
        "game_tick": 0,
        "player_center_world": [100.0, 200.0],
        "target_identity": None,
        "active_profile_id": "musket",
        "profile_matches": True,
        "sample_usable": True,
        "capture_fault": False,
        "invalid_reasons": [""] * 9,
        "dtype": "float32-be",
        "dimension": V1_DIMENSION,
        "fields": [{"name": name, "offset": offset, "length": length}
                   for name, offset, length in V1_FIELDS],
    }
    if quality is not None:
        metadata["quality_schema"] = QUALITY_SCHEMA
        metadata["quality"] = quality
    metadata.update(overrides)
    return metadata


def encode_v1(metadata, values):
    raw = json.dumps(metadata).encode("utf-8")
    return struct.pack("!I", len(raw)) + raw + struct.pack(f"!{V1_DIMENSION}f", *values)


def v1_snapshot(quality=None, values=None, sequence_state="first", **metadata_overrides):
    metadata = v1_metadata(quality, **metadata_overrides)
    vector = v1_values() if values is None else list(values)
    return Observation(metadata, tuple(float(x) for x in vector), sequence_state, parse_quality(metadata))


# --------------------------------------------------------------------------- #
# 布局与生成 JSON 的一致性
# --------------------------------------------------------------------------- #
class LayoutStructureTests(unittest.TestCase):
    def test_dimension_field_count_and_partition(self):
        self.assertEqual(L.DIMENSION, 3487)
        self.assertEqual(L.SCHEMA, "observation-v2-1")
        self.assertEqual(L.QUALITY_SCHEMA, "observation-quality-1")
        self.assertEqual(L.DTYPE, "float32-be")
        self.assertEqual(len(L.FIELDS), 36)
        self.assertEqual(sum(length for _name, _offset, length in L.FIELDS), L.DIMENSION)
        cursor = 0
        for name, offset, length in L.FIELDS:
            self.assertEqual(offset, cursor, name)
            cursor += length
        self.assertEqual(cursor, L.DIMENSION)
        self.assertEqual(L.OBSERVATION_V2_DIMENSION, L.DIMENSION)
        self.assertEqual(L.OBSERVATION_V2_FIELDS, L.FIELDS)

    def test_groups_and_quality_flags(self):
        self.assertEqual(L.GROUPS, ("player", "target", "aim", "weapon", "buff", "hook",
                                    "movement", "terrain", "environment", "projectiles"))
        self.assertEqual(len(L.QUALITY_FLAG_ORDER), 7)
        for index, group in enumerate(L.GROUPS):
            self.assertEqual(L.quality_group_flag_range(group), (index * 7, 7))
            self.assertEqual(L.quality_flag_index(group, "read_ok"), index * 7)
            self.assertEqual(L.quality_flag_index(group, "present"), index * 7 + 6)

    def test_named_offsets_and_mask_ranges(self):
        for name, (index, length) in L.NAMED_OFFSETS.items():
            self.assertGreaterEqual(index, 0, name)
            self.assertGreaterEqual(length, 1, name)
            self.assertLessEqual(index + length, L.DIMENSION, name)
        self.assertEqual(L.NAMED_OFFSETS["player_dead"], (73, 1))
        self.assertEqual(L.NAMED_OFFSETS["quality_flags"], (0, 70))
        self.assertEqual(L.NAMED_OFFSETS["projectile_hazard_unknown"], (3486, 1))
        self.assertEqual(len(L.MASK_INDICES), len(set(L.MASK_INDICES)))
        for name, offset, length in L.BINARY_MASK_RANGES:
            self.assertLessEqual(offset + length, L.DIMENSION, name)
        self.assertEqual(L.MASK_INDICES[0], 0)
        self.assertEqual(L.MASK_INDICES[-1], 3486)

    def test_element_index_helpers(self):
        self.assertEqual(L.player_value_index("player_dead"), 73)
        self.assertEqual(L.player_mask_index("player_dead"), 79)
        self.assertEqual(L.movement_mask_index("normal_run_speed_cap"), 180 + 6)
        self.assertEqual(L.movement_value_index("run_acceleration"), 168 + 8)
        for field, elements in (("player_values", L.PLAYER_ELEMENTS),
                                ("movement_values", L.MOVEMENT_ELEMENTS),
                                ("hook_values", L.HOOK_ELEMENTS),
                                ("weapon_values", L.WEAPON_VALUES),
                                ("buff_values", L.BUFF_VALUES)):
            self.assertEqual(L.field_range(field)[1], len(elements), field)
        with self.assertRaises(KeyError):
            L.player_mask_index("not_a_field")

    def test_no_hand_written_mask_offsets(self):
        # binary_mask_ranges 必须与 policy 归一化使用的掩码集合一致
        from rl_agent import policy_observation as policy
        self.assertEqual(policy.MASK_RANGES, L.BINARY_MASK_RANGES)
        indices = policy.policy_mask_indices()
        self.assertEqual(indices.tolist(), list(L.MASK_INDICES))
        self.assertFalse(indices.flags.writeable)


@unittest.skipUnless(SPEC_PATH.exists(), "layout-v2.json spec not present")
class LayoutMatchesGeneratedSpecTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.spec = json.loads(SPEC_PATH.read_text(encoding="utf-8"))

    def test_versions(self):
        self.assertEqual(self.spec["schema_version"], L.SCHEMA)
        self.assertEqual(self.spec["quality_schema_version"], L.QUALITY_SCHEMA)
        self.assertEqual(self.spec["dimension"], L.DIMENSION)
        self.assertEqual(tuple(self.spec["groups"]), L.GROUPS)
        self.assertEqual(tuple(self.spec["quality_flag_order"]), L.QUALITY_FLAG_ORDER)

    def test_fields(self):
        expected = [(field["name"], field["offset"], field["length"]) for field in self.spec["fields"]]
        self.assertEqual(expected, list(L.FIELDS))

    def test_named_offsets(self):
        expected = {name: (entry["index"], entry["length"])
                    for name, entry in self.spec["named_offsets"].items()}
        self.assertEqual(expected, L.NAMED_OFFSETS)

    def test_binary_mask_ranges(self):
        expected = [(entry["name"], entry["offset"], entry["length"])
                    for entry in self.spec["binary_mask_ranges"]]
        self.assertEqual(expected, list(L.BINARY_MASK_RANGES))

    def test_detail_and_transform_ranges(self):
        expected_detail = [(entry["name"], entry["offset"], entry["length"], entry["block"],
                            entry["kind"], entry["transform"], entry["scale"])
                           for entry in self.spec["detail"]]
        self.assertEqual(expected_detail, list(L.DETAIL))
        expected = [(entry["name"], entry["offset"], entry["length"], entry["transform"], entry["scale"])
                    for entry in self.spec["detail"] if entry["transform"] != "identity"]
        self.assertEqual(expected, list(L.TRANSFORM_RANGES))
        self.assertEqual(L.TRANSFORM_RANGES[0][0], "target_values")
        self.assertTrue(any(transform == "signed_log" and scale == 64
                            for _n, _o, _l, transform, scale in L.TRANSFORM_RANGES))


# --------------------------------------------------------------------------- #
# V1 质量扩展：可选、严格
# --------------------------------------------------------------------------- #
class V1QualityExtensionTests(unittest.TestCase):
    def decode(self, metadata, values=None):
        return _decode_v1_snapshot(encode_v1(metadata, v1_values() if values is None else values))

    def test_legacy_snapshot_without_extension(self):
        metadata = v1_metadata()
        decoded, values, quality = self.decode(metadata)
        self.assertIsNone(quality)
        self.assertEqual(len(values), V1_DIMENSION)
        public_metadata, public_values = decode_snapshot(encode_v1(metadata, v1_values()))
        self.assertEqual(public_metadata, metadata)
        self.assertEqual(len(public_values), V1_DIMENSION)

    def test_valid_extension_is_parsed(self):
        quality = default_quality()
        metadata, _values, facts = self.decode(v1_metadata(quality))
        self.assertIsNotNone(facts)
        self.assertEqual(facts.fingerprint_version, "equipment-v1")
        self.assertEqual(facts.fingerprint_value, quality["fingerprint"]["value"])
        self.assertEqual(facts.group("player").read_status, "ok")
        self.assertTrue(facts.group("weapon").present)
        self.assertEqual(facts.weapon.difference_fields, ())
        self.assertEqual(facts.terrain.cells_known, 289)

    def test_property_derived_helpers(self):
        quality = default_quality()
        quality["terrain"].update(cells_known=200, cells_unknown=80, cells_error=9)
        facts = parse_quality({"quality_schema": QUALITY_SCHEMA, "quality": quality})
        self.assertAlmostEqual(facts.terrain.unknown_ratio, 80 / 289)
        self.assertAlmostEqual(facts.terrain.error_ratio, 9 / 289)
        with self.assertRaises(KeyError):
            facts.group("bogus")

    def test_missing_quality_object(self):
        metadata = v1_metadata()
        metadata["quality_schema"] = QUALITY_SCHEMA
        with self.assertRaises(ProtocolError) as raised:
            self.decode(metadata)
        self.assertEqual(str(raised.exception), "quality_extension_malformed")

    def test_unsupported_quality_schema(self):
        metadata = v1_metadata(default_quality())
        metadata["quality_schema"] = "observation-quality-2"
        with self.assertRaises(ProtocolError) as raised:
            self.decode(metadata)
        self.assertEqual(str(raised.exception), "unsupported_quality_schema")

    def assert_quality_rejected(self, quality, code="invalid_quality_extension"):
        with self.assertRaises(ProtocolError) as raised:
            self.decode(v1_metadata(quality))
        self.assertEqual(str(raised.exception), code)
        # 公开 decode_snapshot 同样校验扩展
        with self.assertRaises(ProtocolError):
            decode_snapshot(encode_v1(v1_metadata(quality), v1_values()))

    def test_invalid_quality_structures(self):
        cases = []

        def mutated():
            return default_quality()

        quality = mutated(); quality["unexpected"] = 1; cases.append(quality)
        quality = mutated(); quality["groups"].pop("buff"); cases.append(quality)
        quality = mutated(); quality["groups"]["buff"]["read_status"] = "unknown"; cases.append(quality)
        quality = mutated(); quality["groups"]["buff"]["support_status"] = "probably"; cases.append(quality)
        quality = mutated(); quality["groups"]["buff"]["present"] = 1; cases.append(quality)
        quality = mutated(); quality["groups"]["buff"]["reason_codes"] = [1]; cases.append(quality)
        quality = mutated(); quality["weapon"]["profile_differences"] = [{"field": "weapon_type"}]; cases.append(quality)
        quality = mutated(); quality["weapon"]["profile_differences"] = [
            {"field": "bogus", "expected": "", "actual": ""}]; cases.append(quality)
        quality = mutated(); quality["movement"]["field_known"] = [True] * 11; cases.append(quality)
        quality = mutated(); quality["movement"]["supported_sources"] = [None]; cases.append(quality)
        quality = mutated(); quality["terrain"]["cells_total"] = 288; cases.append(quality)
        quality = mutated(); quality["terrain"]["cells_unknown"] = -1; cases.append(quality)
        quality = mutated(); quality["environment"]["cells_known"] = 200; cases.append(quality)
        quality = mutated(); quality["target"]["scan_complete"] = 0; cases.append(quality)
        quality = mutated(); quality["projectiles"]["unsupported_count"] = -1; cases.append(quality)
        quality = mutated(); quality["context"]["alive"] = 1; cases.append(quality)
        quality = mutated(); quality["capture_fault_codes"] = "fault"; cases.append(quality)
        quality = mutated(); quality["fingerprint"]["value"] = "deadbeef"; cases.append(quality)
        quality = mutated(); quality["fingerprint"]["version"] = ""; cases.append(quality)
        for index, quality in enumerate(cases):
            with self.subTest(case=index):
                self.assert_quality_rejected(quality)

    def test_empty_fingerprint_is_unknown_not_error(self):
        quality = default_quality()
        quality["fingerprint"]["value"] = ""
        facts = parse_quality({"quality_schema": QUALITY_SCHEMA, "quality": quality})
        self.assertEqual(facts.fingerprint_value, "")


# --------------------------------------------------------------------------- #
# V2 快照严格解码
# --------------------------------------------------------------------------- #
class V2DecodeTests(unittest.TestCase):
    def setUp(self):
        self.quality = default_quality()
        self.values = v2_values(self.quality)

    def test_valid_round_trip(self):
        metadata = v2_metadata(self.quality)
        m, values, quality = decode_v2_snapshot(encode_v2(metadata, self.values))
        self.assertEqual(m, metadata)
        expected = struct.unpack(f"!{DIMENSION}f", struct.pack(f"!{DIMENSION}f", *self.values))
        self.assertEqual(values, expected)
        self.assertEqual(quality.capture_fault, False)
        self.assertEqual(quality.group("movement").read_status, "ok")
        self.assertTrue(quality.group("player").present)
        self.assertTrue(quality.alive and quality.input_available and quality.lifecycle_normal)

    def test_decode_v1_and_v2_are_not_interchangeable(self):
        v1_payload = encode_v1(v1_metadata(), v1_values())
        with self.assertRaises(ProtocolError):
            decode_v2_snapshot(v1_payload)
        with self.assertRaises(ProtocolError):
            _decode_v1_snapshot(encode_v2(v2_metadata(self.quality), self.values))

    def assert_v2_rejected(self, payload, code=None):
        with self.assertRaises(ProtocolError) as raised:
            decode_v2_snapshot(payload)
        if code is not None:
            self.assertEqual(str(raised.exception), code)

    def mutated_metadata(self, **overrides):
        metadata = v2_metadata(self.quality)
        metadata.update(overrides)
        return metadata

    def test_malformed_framing(self):
        payload = encode_v2(v2_metadata(self.quality), self.values)
        bad_json = b'{"broken":'
        self.assert_v2_rejected(payload[:-1])
        self.assert_v2_rejected(payload + b"x")
        self.assert_v2_rejected(b"")
        for raw in (b"\xff", b"{", b'{"x":1,"x":2}', b"[]"):
            self.assert_v2_rejected(struct.pack("!I", len(raw)) + raw
                                    + struct.pack(f"!{DIMENSION}f", *self.values))

    def test_metadata_rejections(self):
        cases = [
            ({"schema_version": "observation-v2-0"}, "incompatible_schema_or_dtype"),
            ({"dtype": "float64-be"}, "incompatible_schema_or_dtype"),
            ({"dimension": 3486}, "invalid_dimension"),
            ({"dimension": True}, "invalid_dimension"),
            ({"fields": list(reversed([{"name": n, "offset": o, "length": l}
                                       for n, o, l in L.FIELDS]))}, "invalid_field_order"),
            ({"transport_instance_id": "bad"}, "invalid_transport_instance"),
            ({"world_session_id": True}, "invalid_metadata_integer"),
            ({"sample_sequence": -1}, "invalid_metadata_integer"),
            ({"game_tick": 2 ** 32}, "invalid_metadata_integer"),
            ({"legacy_sample_usable": 1}, "invalid_metadata_boolean"),
            ({"player_center_world": [float("nan"), 0]}, "non_finite_json"),
            ({"player_center_world": [0]}, "invalid_center"),
            ({"target_identity": 7}, "invalid_identity"),
            ({"active_profile_id": None}, "invalid_identity"),
            ({"invalid_reasons": [""] * 9}, "invalid_reasons"),
            ({"quality_schema": "observation-quality-2"}, "unsupported_quality_schema"),
            ({"quality": None}, "invalid_quality_extension"),
            ({"unexpected_key": 1}, "invalid_v2_metadata_keys"),
        ]
        for overrides, code in cases:
            with self.subTest(code=code, overrides=overrides):
                self.assert_v2_rejected(encode_v2(self.mutated_metadata(**overrides), self.values), code)
        metadata = v2_metadata(self.quality)
        del metadata["game_tick"]
        self.assert_v2_rejected(encode_v2(metadata, self.values), "invalid_v2_metadata_keys")

    def test_quality_object_rejected_by_v2_decode(self):
        broken = default_quality()
        broken["groups"]["player"]["read_status"] = "bogus"
        self.assert_v2_rejected(encode_v2(v2_metadata(broken), v2_values()),
                                "invalid_quality_extension")

    def test_vector_rejections(self):
        metadata = v2_metadata(self.quality)
        offset, _length = L.field_range("movement_masks")
        for index, value in ((offset, 0.5), (L.DIMENSION - 1, 2.0)):
            values = list(self.values)
            values[index] = value
            with self.subTest(index=index):
                self.assert_v2_rejected(encode_v2(metadata, values), "invalid_mask")

        values = list(self.values)
        values[0] = float("nan")
        self.assert_v2_rejected(encode_v2(metadata, values), "non_finite_vector")

        # geometry_known 与 geometry_error 互斥
        values = list(self.values)
        known, _ = L.field_range("terrain_geometry_known")
        error, _ = L.field_range("terrain_geometry_error")
        values[known], values[error] = 1.0, 1.0
        self.assert_v2_rejected(encode_v2(metadata, values), "invalid_mask_exclusivity")

        # weapon one-hot 必须恰好一个 1
        values = list(self.values)
        onehot, _ = L.field_range("weapon_onehot")
        values[onehot] = 1.0
        self.assert_v2_rejected(encode_v2(metadata, values), "invalid_one_hot")

    def test_quality_flags_must_match_quality_facts(self):
        metadata = v2_metadata(self.quality)
        values = list(self.values)
        values[L.quality_flag_index("player", "read_ok")] = 0.0
        values[L.quality_flag_index("player", "read_error")] = 1.0
        self.assert_v2_rejected(encode_v2(metadata, values), "inconsistent_quality_flags")

        values = list(self.values)
        for flag in ("read_ok", "read_missing", "read_error"):
            values[L.quality_flag_index("buff", flag)] = 0.0
        self.assert_v2_rejected(encode_v2(metadata, values), "invalid_quality_flags")

        values = list(self.values)
        values[L.quality_flag_index("player", "present")] = 0.0
        self.assert_v2_rejected(encode_v2(metadata, values), "inconsistent_quality_flags")


if __name__ == "__main__":
    unittest.main()
