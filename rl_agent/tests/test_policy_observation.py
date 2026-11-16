"""策略观测（policy-observation-1）布局、归一化与错误处理测试。"""
import json
import math
import unittest

import numpy as np

from rl_agent import observation_v2_layout as L
from rl_agent import policy_observation as P

import test_observation_v2 as fixtures


def sample_snapshot(**metadata):
    return fixtures.v2_snapshot(**metadata)


def sample_task(**overrides):
    values = dict(direction=1, signed_progress=0.25, distance_to_target_normalized=0.5,
                  best_progress=0.4, step_fraction=0.1, valid=True)
    values.update(overrides)
    return P.TaskState(**values)


class PolicyConstantsTests(unittest.TestCase):
    def test_versions_and_dimensions(self):
        self.assertEqual(P.POLICY_SCHEMA, "policy-observation-1")
        self.assertEqual(P.POLICY_DIMENSION, 3493)
        self.assertEqual(P.NORMALIZATION_VERSION, "policy-normalization-1")
        self.assertEqual(P.TASK_STATE_OFFSET, 3487)
        self.assertEqual(P.TASK_STATE_LENGTH, 6)
        self.assertEqual(P.TASK_STATE_VALID_INDEX, 3492)
        self.assertEqual(P.POLICY_DIMENSION, L.DIMENSION + P.TASK_STATE_LENGTH)
        self.assertEqual(P.TASK_STATE_NAMES, ("direction", "signed_progress",
                                              "distance_to_target_normalized", "best_progress",
                                              "step_fraction", "valid"))

    def test_mask_ranges_are_derived_from_layout(self):
        self.assertEqual(P.MASK_RANGES, L.BINARY_MASK_RANGES)
        indices = P.policy_mask_indices()
        self.assertIsInstance(indices, np.ndarray)
        self.assertEqual(indices.dtype, np.int64)
        self.assertEqual(indices.tolist(), list(L.MASK_INDICES))
        self.assertFalse(indices.flags.writeable)
        with self.assertRaises(ValueError):
            indices[0] = -1
        for _name, offset, length in P.MASK_RANGES:
            self.assertLessEqual(offset + length, L.DIMENSION)

    def test_transform_ranges_partition_the_vector(self):
        ranges = P.TRANSFORM_RANGES
        cursor = 0
        for _name, offset, length, transform, scale in ranges:
            self.assertEqual(offset, cursor)
            self.assertIn(transform, ("identity", "signed_log"))
            if transform == "signed_log":
                self.assertGreater(scale, 0)
                self.assertTrue(math.isfinite(scale))
            else:
                self.assertIsNone(scale)
            cursor += length
        self.assertEqual(cursor, L.DIMENSION)
        # layout JSON 明确要求的 signed_log 段
        self.assertIn(("terrain_support_drop", 2508, 17, "signed_log", 64.0), ranges)
        self.assertIn(("player_values", 70, 6, "identity", None), ranges)
        self.assertIn(("quality_flags", 0, 70, "identity", None), ranges)
        # 混合字段被逐元素展开：目标相对位置用 signed_log(scale=1200)
        self.assertIn(("target_values[0:2]", 82, 2, "signed_log", 1200.0), ranges)
        self.assertIn(("target_values[2:4]", 84, 2, "signed_log", 32.0), ranges)
        self.assertIn(("target_health_ratio", 86, 1, "identity", None), ranges)
        self.assertIn(("slot0.relative_x", 3428, 2, "signed_log", 640.0), ranges)
        self.assertIn(("slot7.half_width", 3474, 2, "signed_log", 640.0), ranges)

    def test_masks_stay_identity(self):
        transform = {}
        for _name, offset, length, kind, scale in P.TRANSFORM_RANGES:
            for index in range(offset, offset + length):
                transform[index] = (kind, scale)
        for index in L.MASK_INDICES:
            self.assertEqual(transform[index], ("identity", None), str(index))

    def test_policy_layout_is_machine_readable(self):
        layout = P.policy_layout()
        self.assertEqual(layout["schema"], P.POLICY_SCHEMA)
        self.assertEqual(layout["dimension"], P.POLICY_DIMENSION)
        self.assertEqual(layout["normalization_version"], P.NORMALIZATION_VERSION)
        self.assertEqual(layout["observation_schema"], L.SCHEMA)
        self.assertEqual(layout["observation_dimension"], L.DIMENSION)
        self.assertEqual(layout["task_state"],
                         {"offset": 3487, "length": 6,
                          "names": list(P.TASK_STATE_NAMES), "valid_index": 3492})
        self.assertEqual([(r["name"], r["offset"], r["length"]) for r in layout["mask_ranges"]],
                         list(P.MASK_RANGES))
        self.assertEqual([(r["name"], r["offset"], r["length"], r["transform"], r["scale"])
                          for r in layout["transform_ranges"]], list(P.TRANSFORM_RANGES))
        self.assertEqual(layout["mask_indices_count"], len(L.MASK_INDICES))
        encoded = json.dumps(layout)
        self.assertIn("policy-observation-1", encoded)
        # 返回结构可独立修改，不污染模块常量
        layout["mask_ranges"].clear()
        self.assertEqual(len(P.policy_layout()["mask_ranges"]), len(P.MASK_RANGES))

    def test_observation_space(self):
        space = P.policy_observation_space()
        self.assertEqual(space.shape, (P.POLICY_DIMENSION,))
        self.assertEqual(space.dtype, np.float32)
        observation = P.build_policy_observation(sample_snapshot(), sample_task())
        self.assertTrue(space.contains(observation))


class PolicyTransformTests(unittest.TestCase):
    def setUp(self):
        self.snapshot = sample_snapshot()
        self.raw = np.asarray(self.snapshot.values, dtype=np.float64)
        self.observation = P.build_policy_observation(self.snapshot, sample_task())

    def test_shape_dtype_finiteness(self):
        self.assertEqual(self.observation.shape, (P.POLICY_DIMENSION,))
        self.assertEqual(self.observation.dtype, np.float32)
        self.assertTrue(np.isfinite(self.observation).all())

    def test_task_state_tail_order(self):
        expected = np.asarray([1.0, 0.25, 0.5, 0.4, 0.1, 1.0], dtype=np.float32)
        self.assertEqual(self.observation[P.TASK_STATE_OFFSET:].tolist(), expected.tolist())

    def test_identity_segments_are_preserved(self):
        for index in L.MASK_INDICES:
            self.assertEqual(float(self.observation[index]), float(self.raw[index]), str(index))
        # one-hot 段保持
        onehot, length = L.field_range("weapon_onehot")
        self.assertEqual(self.observation[onehot:onehot + length].tolist(),
                         [float(x) for x in self.raw[onehot:onehot + length]])
        # 有界的 identity 值保持
        player, _ = L.field_range("player_values")
        self.assertEqual(self.observation[player:player + 6].tolist(),
                         [float(x) for x in self.raw[player:player + 6]])

    def test_signed_log_formula(self):
        for _name, offset, length, transform, scale in P.TRANSFORM_RANGES:
            if transform != "signed_log":
                continue
            raw = self.raw[offset:offset + length]
            expected = np.sign(raw) * np.log1p(np.abs(raw) / scale)
            actual = self.observation[offset:offset + length]
            self.assertTrue(np.allclose(actual, expected.astype(np.float32), atol=1e-6),
                            _name)
        # 明确数值样例：目标相对位置 x=300px, scale=1200
        metadata = fixtures.v2_metadata()
        values = fixtures.v2_values()
        values[L.field_range("target_values")[0]] = 300.0
        snapshot = fixtures.v2_snapshot(values=values)
        observation = P.build_policy_observation(snapshot, sample_task())
        self.assertAlmostEqual(float(observation[82]), math.log1p(300 / 1200), places=6)

    def test_negative_values_keep_sign_and_zero_stays_zero(self):
        values = fixtures.v2_values()
        offset, _ = L.field_range("terrain_support_drop")
        values[offset] = -128.0
        values[offset + 1] = 0.0
        observation = P.build_policy_observation(fixtures.v2_snapshot(values=values), sample_task())
        self.assertLess(float(observation[offset]), 0.0)
        self.assertAlmostEqual(float(observation[offset]),
                               -math.log1p(128 / 64), places=6)
        self.assertEqual(float(observation[offset + 1]), 0.0)

    def test_dimension_independent_of_equipment(self):
        other = fixtures.default_quality()
        values = fixtures.v2_values()
        weapon, length = L.field_range("weapon_values")
        buff, buff_length = L.field_range("buff_values")
        for index in range(weapon, weapon + length):
            values[index] = 999.0
        values[buff] = 7.0
        changed = P.build_policy_observation(fixtures.v2_snapshot(values=values), sample_task())
        self.assertEqual(changed.shape, self.observation.shape)
        self.assertFalse(np.array_equal(changed[weapon:weapon + length],
                                        self.observation[weapon:weapon + length]))
        # 无关段（移动）保持不变
        movement, movement_length = L.field_range("movement_values")
        self.assertTrue(np.array_equal(changed[movement:movement + movement_length],
                                       self.observation[movement:movement + movement_length]))
        self.assertAlmostEqual(float(changed[buff]), math.log1p(7 / 32), places=6)

    def test_input_is_not_mutated(self):
        values = fixtures.v2_values()
        snapshot = fixtures.v2_snapshot(values=values)
        before = list(snapshot.values)
        P.build_policy_observation(snapshot, sample_task())
        self.assertEqual(list(snapshot.values), before)

    def test_duck_typed_snapshot_is_accepted(self):
        class Snapshot:
            def __init__(self, metadata, values):
                self.metadata = metadata
                self.values = values
        snapshot = Snapshot(fixtures.v2_metadata(), tuple(fixtures.v2_values()))
        observation = P.build_policy_observation(snapshot, sample_task())
        self.assertEqual(observation.shape, (P.POLICY_DIMENSION,))

    def test_ratio_boundaries_and_clamping(self):
        near_one = P.build_policy_observation(
            self.snapshot, sample_task(best_progress=1.0 + 1e-8, step_fraction=1.0))
        self.assertEqual(float(near_one[P.TASK_STATE_OFFSET + 3]), 1.0)
        self.assertEqual(float(near_one[P.TASK_STATE_OFFSET + 4]), 1.0)
        invalid = P.build_policy_observation(self.snapshot, sample_task(valid=False))
        self.assertEqual(float(invalid[P.TASK_STATE_VALID_INDEX]), 0.0)


class PolicyValidationTests(unittest.TestCase):
    def setUp(self):
        self.snapshot = sample_snapshot()
        self.task = sample_task()

    def assert_rejected(self, snapshot=None, task_state=None):
        with self.assertRaises(ValueError):
            P.build_policy_observation(self.snapshot if snapshot is None else snapshot,
                                       self.task if task_state is None else task_state)

    def test_input_schema_rejections(self):
        self.assert_rejected(fixtures.v2_snapshot(schema_version="observation-v1-proposal-3"))
        self.assert_rejected(fixtures.v2_snapshot(dimension=3486))
        self.assert_rejected(fixtures.v2_snapshot(dimension=True))
        self.assert_rejected(fixtures.v1_snapshot())
        values = fixtures.v2_values()[:-1]
        self.assert_rejected(fixtures.v2_snapshot(values=values))
        self.assert_rejected(object())

    def test_non_finite_and_mask_rejections(self):
        values = fixtures.v2_values()
        values[70] = float("nan")
        self.assert_rejected(fixtures.v2_snapshot(values=values))

        values = fixtures.v2_values()
        values[L.MASK_INDICES[0]] = 2.0
        self.assert_rejected(fixtures.v2_snapshot(values=values))

        values = fixtures.v2_values()
        values[70] = 1e300
        self.assert_rejected(fixtures.v2_snapshot(values=values))

    def test_task_state_rejections(self):
        cases = [
            dict(direction=0), dict(direction=1.0), dict(direction=True),
            dict(signed_progress=float("nan")), dict(distance_to_target_normalized=float("inf")),
            dict(best_progress=1.5), dict(best_progress=-0.1), dict(step_fraction=2.0),
            dict(valid=1), dict(valid="yes"), dict(signed_progress=1e300),
        ]
        for overrides in cases:
            with self.subTest(overrides=overrides):
                self.assert_rejected(task_state=sample_task(**overrides))
        with self.assertRaises(TypeError):
            P.build_policy_observation(self.snapshot, {"direction": 1})


if __name__ == "__main__":
    unittest.main()
