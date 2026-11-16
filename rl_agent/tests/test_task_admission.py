"""任务准入（task-admission-1）合同规则测试：三个合同、版本交叉、指纹、容忍组。"""
import dataclasses
import unittest

from rl_agent import observation_v2_layout as L
from rl_agent import task_admission as A
from rl_agent.observation_quality import QUALITY_SCHEMA
from rl_agent.tcp_client import Observation, ObservationV2

import test_observation_v2 as fixtures

V1_VALIDITY = 2746
V1_WEAPON_BIT = V1_VALIDITY + 3
V1_PLAYER_DEAD = 3


def quality_with_difference(field="equipment_signature", expected="a", actual="b"):
    quality = fixtures.default_quality()
    quality["weapon"]["profile_matches"] = False
    quality["weapon"]["profile_differences"] = [
        {"field": field, "expected": expected, "actual": actual},
    ]
    return quality


class ContractRegistryTests(unittest.TestCase):
    def test_schema_and_contracts_are_fixed(self):
        self.assertEqual(A.ADMISSION_SCHEMA, "task-admission-1")
        self.assertEqual(A.CONTRACTS, ("legacy-v1-1", "movement-validation-1",
                                       "movement-generalization-1"))

    def test_contract_observation_version(self):
        self.assertEqual(A.contract_observation_version("legacy-v1-1"), "v1")
        self.assertEqual(A.contract_observation_version("movement-validation-1"), "v1")
        self.assertEqual(A.contract_observation_version("movement-generalization-1"), "v2")

    def test_unknown_contract_raises_admission_error(self):
        for contract in ("legacy-v1-2", "movement-generalization-2", "LEGACY-V1-1", ""):
            with self.subTest(contract=contract):
                with self.assertRaises(A.AdmissionError):
                    A.contract_observation_version(contract)
                with self.assertRaises(A.AdmissionError):
                    A.evaluate(fixtures.v1_snapshot(), contract)
        with self.assertRaises(A.AdmissionError):
            A.contract_observation_version(None)
        self.assertTrue(issubclass(A.AdmissionError, ValueError))

    def test_snapshot_type_contract(self):
        with self.assertRaises(ValueError):
            A.evaluate({"metadata": {}}, "legacy-v1-1")


class LegacyContractTests(unittest.TestCase):
    def test_healthy_v1_snapshot_is_eligible_without_quality(self):
        snapshot = fixtures.v1_snapshot()
        decision = A.evaluate(snapshot)
        self.assertTrue(decision.eligible)
        self.assertEqual(decision.contract, "legacy-v1-1")
        self.assertEqual(decision.contract_version, 1)
        self.assertEqual(decision.observation_version, "v1")
        self.assertEqual(decision.reason_codes, ())
        self.assertEqual(decision.ignored_group_errors, ())
        self.assertIsNone(decision.configuration_fingerprint)
        self.assertEqual(decision.details["schema_version"], snapshot.metadata["schema_version"])
        self.assertEqual(decision.details["world_session_id"], 1)
        self.assertEqual(decision.details["observation_dimension"], 2755)
        self.assertIsNone(decision.details["required_fingerprint"])

    def test_quality_extension_is_ignored_by_legacy(self):
        decision = A.evaluate(fixtures.v1_snapshot(fixtures.default_quality()))
        self.assertTrue(decision.eligible)
        self.assertIsNone(decision.configuration_fingerprint)

    def test_unusable_rejected(self):
        snapshot = fixtures.v1_snapshot(sample_usable=False)
        decision = A.evaluate(snapshot)
        self.assertFalse(decision.eligible)
        self.assertIn("snapshot_unusable", decision.reason_codes)

    def test_capture_fault_rejected(self):
        snapshot = fixtures.v1_snapshot(capture_fault=True)
        decision = A.evaluate(snapshot)
        self.assertFalse(decision.eligible)
        self.assertEqual(decision.reason_codes, ("capture_fault",))

    def test_profile_mismatch_rejected(self):
        decision = A.evaluate(fixtures.v1_snapshot(profile_matches=False))
        self.assertFalse(decision.eligible)
        self.assertIn("snapshot_unusable", decision.reason_codes)

    def test_combined_reasons_are_stable_and_deduplicated(self):
        decision = A.evaluate(fixtures.v1_snapshot(sample_usable=False, capture_fault=True,
                                                   profile_matches=False))
        self.assertEqual(decision.reason_codes, ("snapshot_unusable", "capture_fault"))

    def test_v2_snapshot_rejected_by_v1_contract(self):
        decision = A.evaluate(fixtures.v2_snapshot(), "legacy-v1-1")
        self.assertFalse(decision.eligible)
        self.assertEqual(decision.reason_codes, ("snapshot_schema_mismatch",))
        self.assertEqual(decision.details["observed_observation_version"], "v2")

    def test_required_fingerprint_forbidden_for_legacy(self):
        with self.assertRaises(ValueError):
            A.evaluate(fixtures.v1_snapshot(), "legacy-v1-1", required_fingerprint="equipment-v1:AA")


class MovementValidationTests(unittest.TestCase):
    def evaluate(self, quality=None, values=None, **metadata):
        snapshot = fixtures.v1_snapshot(quality, values=values, **metadata)
        return A.evaluate(snapshot, "movement-validation-1")

    def test_accepts_healthy_v1_with_quality(self):
        decision = self.evaluate(fixtures.default_quality())
        self.assertTrue(decision.eligible, decision.reason_codes)
        self.assertEqual(decision.contract, "movement-validation-1")
        self.assertEqual(decision.observation_version, "v1")
        self.assertEqual(decision.configuration_fingerprint,
                         fixtures.default_quality()["fingerprint"]["value"])
        self.assertEqual(decision.ignored_group_errors, ())
        self.assertIn("groups", decision.details)
        self.assertTrue(all(decision.details["v1_validity"].values()))

    def test_accepts_weapon_invalid_only_for_equipment_signature(self):
        quality = quality_with_difference("equipment_signature")
        values = fixtures.v1_values()
        values[V1_WEAPON_BIT] = 0.0
        decision = self.evaluate(quality, values=values)
        self.assertTrue(decision.eligible, decision.reason_codes)
        self.assertEqual(decision.details["weapon"]["difference_fields"], ["equipment_signature"])

    def test_rejects_weapon_difference_other_than_signature(self):
        quality = quality_with_difference("weapon_type")
        values = fixtures.v1_values()
        values[V1_WEAPON_BIT] = 0.0
        decision = self.evaluate(quality, values=values)
        self.assertFalse(decision.eligible)
        self.assertIn("weapon_profile_difference:weapon_type", decision.reason_codes)
        self.assertIn("weapon_profile_differences:weapon_type", decision.reason_codes)

    def test_rejects_weapon_invalid_when_measurement_invalid(self):
        quality = fixtures.default_quality()
        quality["weapon"]["measurement_valid"] = False
        quality["weapon"]["measurement_reason_codes"] = ["weapon_negative_timer"]
        values = fixtures.v1_values()
        values[V1_WEAPON_BIT] = 0.0
        decision = self.evaluate(quality, values=values)
        self.assertFalse(decision.eligible)
        self.assertIn("weapon_measurement_invalid:measurement_not_valid", decision.reason_codes)

    def test_rejects_weapon_invalid_when_read_failed(self):
        quality = fixtures.default_quality()
        quality["weapon"]["read_ok"] = False
        quality["groups"]["weapon"]["read_status"] = "error"
        values = fixtures.v1_values()
        values[V1_WEAPON_BIT] = 0.0
        decision = self.evaluate(quality, values=values)
        self.assertFalse(decision.eligible)
        self.assertIn("weapon_measurement_invalid:read_not_ok", decision.reason_codes)

    def test_rejects_weapon_difference_when_weapon_valid(self):
        quality = quality_with_difference("equipment_signature")
        decision = self.evaluate(quality)
        self.assertFalse(decision.eligible)
        self.assertIn("weapon_profile_difference:equipment_signature", decision.reason_codes)

    def test_rejects_invalid_required_group(self):
        values = fixtures.v1_values()
        values[V1_VALIDITY + 1] = 0.0  # target
        decision = self.evaluate(fixtures.default_quality(), values=values)
        self.assertFalse(decision.eligible)
        self.assertIn("group_invalid:target", decision.reason_codes)

    def test_rejects_player_dead(self):
        values = fixtures.v1_values()
        values[V1_PLAYER_DEAD] = 1.0
        decision = self.evaluate(fixtures.default_quality(), values=values)
        self.assertFalse(decision.eligible)
        self.assertIn("player_dead", decision.reason_codes)

    def test_rejects_context_and_capture_flags(self):
        cases = [
            ({"capture_fault": True}, "capture_fault"),
            ({"context": {"alive": False, "input_available": True, "lifecycle_normal": True}},
             "context_not_alive"),
            ({"context": {"alive": True, "input_available": False, "lifecycle_normal": True}},
             "input_unavailable"),
            ({"context": {"alive": True, "input_available": True, "lifecycle_normal": False}},
             "lifecycle_abnormal"),
        ]
        for patch, code in cases:
            quality = fixtures.default_quality()
            if "capture_fault" in patch:
                quality["capture_fault"] = patch["capture_fault"]
                quality["capture_fault_codes"] = ["player_read_failed"]
            else:
                quality["context"] = patch["context"]
            with self.subTest(code=code):
                decision = self.evaluate(quality)
                self.assertFalse(decision.eligible)
                self.assertIn(code, decision.reason_codes)

    def test_rejects_quality_extension_missing_or_unsupported(self):
        decision = self.evaluate(None)
        self.assertFalse(decision.eligible)
        self.assertIn("quality_extension_missing", decision.reason_codes)

        metadata = fixtures.v1_metadata()
        metadata["quality_schema"] = "observation-quality-2"
        snapshot = Observation(metadata, tuple(fixtures.v1_values()), "first", None)
        decision = A.evaluate(snapshot, "movement-validation-1")
        self.assertFalse(decision.eligible)
        self.assertIn("unsupported_quality_schema", decision.reason_codes)

    def test_rejects_invalid_identity(self):
        for overrides in ({"world_session_id": 0}, {"sample_sequence": 0}):
            with self.subTest(overrides=overrides):
                values = fixtures.v1_values()
                decision = self.evaluate(fixtures.default_quality(), values=values, **overrides)
                self.assertFalse(decision.eligible)
                self.assertIn("invalid_identity", decision.reason_codes)

    def test_rejects_unknown_movement_fields(self):
        quality = fixtures.default_quality()
        quality["movement"]["field_known"][11] = False
        decision = self.evaluate(quality)
        self.assertFalse(decision.eligible)
        self.assertIn("movement_fields_unknown", decision.reason_codes)

    def test_fingerprint_optional_constraint(self):
        quality = fixtures.default_quality()
        expected = quality["fingerprint"]["value"]
        snapshot = fixtures.v1_snapshot(quality)
        accepted = A.evaluate(snapshot, "movement-validation-1", required_fingerprint=expected)
        self.assertTrue(accepted.eligible)
        self.assertEqual(accepted.configuration_fingerprint, expected)
        rejected = A.evaluate(snapshot, "movement-validation-1",
                              required_fingerprint="equipment-v1:" + "00" * 32)
        self.assertFalse(rejected.eligible)
        self.assertIn("configuration_fingerprint_mismatch", rejected.reason_codes)
        quality["fingerprint"]["value"] = ""
        empty = A.evaluate(fixtures.v1_snapshot(quality), "movement-validation-1",
                           required_fingerprint=expected)
        self.assertFalse(empty.eligible)
        self.assertIn("configuration_fingerprint_mismatch", empty.reason_codes)

    def test_v2_snapshot_rejected_by_validation_contract(self):
        decision = A.evaluate(fixtures.v2_snapshot(), "movement-validation-1")
        self.assertFalse(decision.eligible)
        self.assertEqual(decision.reason_codes, ("snapshot_schema_mismatch",))


class MovementGeneralizationTests(unittest.TestCase):
    def evaluate(self, quality=None, values=None, **metadata):
        return A.evaluate(fixtures.v2_snapshot(quality, values=values, **metadata),
                          "movement-generalization-1")

    def test_accepts_healthy_v2_snapshot(self):
        decision = self.evaluate()
        self.assertTrue(decision.eligible, decision.reason_codes)
        self.assertEqual(decision.contract, "movement-generalization-1")
        self.assertEqual(decision.contract_version, 1)
        self.assertEqual(decision.observation_version, "v2")
        self.assertEqual(decision.ignored_group_errors, ())
        self.assertEqual(decision.configuration_fingerprint,
                         fixtures.default_quality()["fingerprint"]["value"])
        details = decision.details
        for key in ("groups", "player", "movement", "required_masks", "terrain_unknown_ratio",
                    "environment_unknown_ratio", "projectile_coverage_complete",
                    "player_center_world", "fingerprint"):
            self.assertIn(key, details)
        self.assertEqual(details["player"]["dead_value"], 0.0)
        self.assertEqual(details["player"]["dead_mask"], 1.0)
        self.assertTrue(all(details["required_masks"].values()))

    def test_optional_group_errors_are_tolerated_and_recorded(self):
        quality = fixtures.default_quality()
        quality["groups"]["target"].update(read_status="error", support_status="unknown",
                                          reason_codes=["target_read_failed"])
        quality["groups"]["weapon"].update(support_status="unknown", reason_codes=["weapon_unsupported"])
        quality["groups"]["buff"].update(read_status="error", support_status="unknown")
        quality["groups"]["terrain"].update(support_status="unknown")
        quality["groups"]["projectiles"].update(support_status="unknown")
        quality["projectiles"]["coverage_complete"] = False
        quality["projectiles"]["overflow"] = True
        quality["target"].update(read_ok=False, scan_complete=False)
        quality["terrain"].update(cells_known=250, cells_unknown=39, cells_error=0)
        decision = self.evaluate(quality)
        self.assertTrue(decision.eligible, decision.reason_codes)
        self.assertIn("target:read_error", decision.ignored_group_errors)
        self.assertIn("target:support_unknown", decision.ignored_group_errors)
        self.assertIn("weapon:support_unknown", decision.ignored_group_errors)
        self.assertIn("buff:read_error", decision.ignored_group_errors)
        self.assertIn("terrain:support_unknown", decision.ignored_group_errors)
        self.assertIn("projectiles:support_unknown", decision.ignored_group_errors)
        self.assertGreater(decision.details["terrain_unknown_ratio"], 0)
        self.assertEqual(decision.details["projectile_overflow"], True)
        self.assertEqual(decision.details["projectile_coverage_complete"], False)

    def test_required_movement_group_read_error_blocks(self):
        quality = fixtures.default_quality()
        quality["groups"]["movement"].update(read_status="error", support_status="unknown",
                                            reason_codes=["movement_read_failed"])
        decision = self.evaluate(quality)
        self.assertFalse(decision.eligible)
        self.assertIn("group_read_error:movement", decision.reason_codes)

    def test_required_player_group_blocks(self):
        quality = fixtures.default_quality()
        quality["groups"]["player"].update(read_status="error")
        quality["capture_fault"] = True
        quality["capture_fault_codes"] = ["player_read_failed"]
        decision = self.evaluate(quality)
        self.assertFalse(decision.eligible)
        self.assertIn("group_read_error:player", decision.reason_codes)
        self.assertIn("capture_fault", decision.reason_codes)

        quality = fixtures.default_quality()
        quality["groups"]["player"].update(support_status="partial")
        decision = self.evaluate(quality)
        self.assertFalse(decision.eligible)
        self.assertIn("group_support_unknown:player", decision.reason_codes)

    def test_required_masks_block(self):
        cases = [
            (L.movement_mask_index("normal_run_speed_cap"), "normal_run_speed_cap"),
            (L.movement_mask_index("sprint_speed_cap"), "sprint_speed_cap"),
            (L.movement_mask_index("run_acceleration"), "run_acceleration"),
            (L.player_mask_index("player_velocity_x"), "player_velocity_x"),
            (L.player_mask_index("player_velocity_y"), "player_velocity_y"),
        ]
        for index, name in cases:
            values = fixtures.v2_values()
            values[index] = 0.0
            with self.subTest(name=name):
                decision = self.evaluate(values=values)
                self.assertFalse(decision.eligible)
                self.assertIn("required_field_unknown:" + name, decision.reason_codes)

    def test_dead_player_blocks(self):
        values = fixtures.v2_values()
        values[L.player_value_index("player_dead")] = 1.0
        decision = self.evaluate(values=values)
        self.assertFalse(decision.eligible)
        self.assertIn("player_dead", decision.reason_codes)

        values = fixtures.v2_values()
        values[L.player_mask_index("player_dead")] = 0.0
        decision = self.evaluate(values=values)
        self.assertFalse(decision.eligible)
        self.assertIn("required_field_unknown:player_dead", decision.reason_codes)

    def test_context_flags_block(self):
        cases = [
            ("capture_fault", None, "capture_fault"),
            ("context", {"alive": False, "input_available": True, "lifecycle_normal": True},
             "context_not_alive"),
            ("context", {"alive": True, "input_available": False, "lifecycle_normal": True},
             "input_unavailable"),
            ("context", {"alive": True, "input_available": True, "lifecycle_normal": False},
             "lifecycle_abnormal"),
        ]
        for field, value, code in cases:
            quality = fixtures.default_quality()
            if field == "capture_fault":
                quality["capture_fault"] = True
                quality["capture_fault_codes"] = ["player_read_failed"]
            else:
                quality["context"] = value
            with self.subTest(code=code):
                decision = self.evaluate(quality)
                self.assertFalse(decision.eligible)
                self.assertIn(code, decision.reason_codes)

    def test_invalid_identity_and_position_block(self):
        for overrides in ({"world_session_id": 0}, {"sample_sequence": 0}):
            with self.subTest(overrides=overrides):
                decision = self.evaluate(**overrides)
                self.assertFalse(decision.eligible)
                self.assertIn("invalid_identity", decision.reason_codes)
        decision = self.evaluate(player_center_world=[float("nan"), 0.0])
        self.assertFalse(decision.eligible)
        self.assertIn("player_position_invalid", decision.reason_codes)

    def test_quality_extension_missing_or_unsupported(self):
        metadata = fixtures.v2_metadata()
        del metadata["quality_schema"]
        del metadata["quality"]
        snapshot = ObservationV2(metadata, tuple(fixtures.v2_values()), None)
        decision = A.evaluate(snapshot, "movement-generalization-1")
        self.assertFalse(decision.eligible)
        self.assertIn("quality_extension_missing", decision.reason_codes)

        metadata = fixtures.v2_metadata()
        metadata["quality_schema"] = "observation-quality-2"
        snapshot = ObservationV2(metadata, tuple(fixtures.v2_values()), None)
        decision = A.evaluate(snapshot, "movement-generalization-1")
        self.assertFalse(decision.eligible)
        self.assertIn("unsupported_quality_schema", decision.reason_codes)

    def test_fingerprint_optional_constraint(self):
        expected = fixtures.default_quality()["fingerprint"]["value"]
        accepted = A.evaluate(fixtures.v2_snapshot(), "movement-generalization-1",
                              required_fingerprint=expected)
        self.assertTrue(accepted.eligible)
        rejected = A.evaluate(fixtures.v2_snapshot(), "movement-generalization-1",
                              required_fingerprint="equipment-v1:" + "11" * 32)
        self.assertFalse(rejected.eligible)
        self.assertIn("configuration_fingerprint_mismatch", rejected.reason_codes)

    def test_v1_snapshot_rejected_by_v2_contract(self):
        decision = A.evaluate(fixtures.v1_snapshot(), "movement-generalization-1")
        self.assertFalse(decision.eligible)
        self.assertEqual(decision.reason_codes, ("snapshot_schema_mismatch",))

    def test_decision_is_frozen_and_details_are_plain_data(self):
        decision = self.evaluate()
        with self.assertRaises(dataclasses.FrozenInstanceError):
            decision.eligible = True
        self.assertIsInstance(decision.details, dict)
        self.assertIsInstance(decision.reason_codes, tuple)
        self.assertIsInstance(decision.ignored_group_errors, tuple)


if __name__ == "__main__":
    unittest.main()
