"""training/synthetic.py：确定性离线环境 + 真实 policy 契约 + 脚本化 interruption。"""
from __future__ import annotations

import dataclasses
import unittest

import numpy as np

import helpers
from training import runtime
from training.synthetic import SYNTHETIC_ENV_SCHEMA, SyntheticMovementEnv

try:
    from rl_agent.terraria_env import EpisodeInterrupted
except Exception:  # pragma: no cover - 集成缺失时整类跳过
    EpisodeInterrupted = None


@unittest.skipUnless(helpers.runtime_available(), "rl_agent runtime modules unavailable")
@unittest.skipIf(EpisodeInterrupted is None, "rl_agent.terraria_env.EpisodeInterrupted unavailable")
class SyntheticMovementEnvTest(unittest.TestCase):
    def setUp(self):
        self.config = helpers.make_config()

    def _env(self, **overrides):
        config = dataclasses.replace(self.config, **overrides) if overrides else self.config
        return SyntheticMovementEnv(config, seed=7)

    def test_gym_contract_and_synthetic_marker(self):
        env = self._env()
        self.assertTrue(env.is_synthetic)
        self.assertEqual(env.metadata.get("synthetic"), True)
        self.assertEqual(env.metadata.get("schema"), SYNTHETIC_ENV_SCHEMA)
        self.assertFalse(hasattr(env, "client"), "synthetic env must not own a TCP client")
        self.assertEqual(env.num_envs, 1)
        self.assertEqual(env.action_space.n, 3)
        self.assertEqual(tuple(env.observation_space.shape), (runtime.resolve_runtime_versions().policy_dimension,))
        self.assertEqual(env.observation_space.dtype, np.float32)

    def test_reset_observation_contract(self):
        env = self._env()
        observation, info = env.reset(seed=7)
        self.assertIsInstance(observation, np.ndarray)
        self.assertEqual(observation.dtype, np.float32)
        self.assertEqual(observation.shape, (3493,))
        self.assertTrue(np.isfinite(observation).all())
        self.assertTrue(env.observation_space.contains(observation))
        masks = observation[np.asarray(runtime.policy_mask_indices(), dtype=np.int64)]
        self.assertTrue(np.all((masks == 0.0) | (masks == 1.0)))
        self.assertEqual(info["observation_version"], "v2")
        self.assertEqual(info["task_contract"], "movement-generalization-1")
        self.assertEqual(info["policy_schema"], "policy-observation-1")
        self.assertEqual(info["policy_normalization"], "policy-normalization-1")
        self.assertTrue(info["admission"]["eligible"])
        self.assertIn("quality_summary", info)
        self.assertTrue(info["synthetic"])
        tail = observation[runtime.resolve_runtime_versions().task_state_offset:].tolist()
        self.assertEqual(tail, [1.0, 0.0, 1.0, 0.0, 0.0, 1.0])

    def test_deterministic_trajectory(self):
        actions = [2, 2, 1, 2, 0]
        first = self._env()
        second = self._env()
        observations_a = []
        observations_b = []
        observation_a, _ = first.reset(seed=3)
        observation_b, _ = second.reset(seed=3)
        observations_a.append(observation_a.copy())
        observations_b.append(observation_b.copy())
        for action in actions:
            observation_a, _, terminated_a, truncated_a, _ = first.step(action)
            observation_b, _, terminated_b, truncated_b, _ = second.step(action)
            self.assertEqual(terminated_a, terminated_b)
            self.assertEqual(truncated_a, truncated_b)
            observations_a.append(observation_a.copy())
            observations_b.append(observation_b.copy())
        for left, right in zip(observations_a, observations_b):
            np.testing.assert_array_equal(left, right)

    def test_goal_reached_is_terminated_with_terminal_observation(self):
        env = self._env()
        observation, _ = env.reset(seed=7)
        total_reward = 0.0
        terminated = truncated = False
        info = {}
        for _ in range(4):
            observation, reward, terminated, truncated, info = env.step(2)
            self.assertFalse(truncated)
            total_reward += reward
        self.assertTrue(terminated)
        self.assertFalse(truncated)
        self.assertEqual(info["end_reason"], "goal_reached")
        self.assertAlmostEqual(total_reward, 1.0, places=6)
        self.assertIn("terminal_observation", info)
        terminal = np.asarray(info["terminal_observation"])
        self.assertEqual(terminal.shape, (3493,))
        np.testing.assert_array_equal(terminal, np.asarray(observation))
        # 终态后必须先 reset。
        with self.assertRaises(EpisodeInterrupted):
            env.step(0)
        self.assertAlmostEqual(float(observation[runtime.resolve_runtime_versions().task_state_offset + 3]), 1.0)

    def test_step_limit_is_truncated(self):
        config = dataclasses.replace(self.config,
                                      env=dataclasses.replace(self.config.env, max_episode_steps=3))
        env = SyntheticMovementEnv(config, seed=7)
        env.reset(seed=7)
        info = {}
        for _ in range(3):
            _observation, _reward, terminated, truncated, info = env.step(0)
        self.assertFalse(terminated)
        self.assertTrue(truncated)
        self.assertEqual(info["end_reason"], "step_limit")
        self.assertIn("terminal_observation", info)
        self.assertEqual(info["episode_steps"], 3)
        tail = np.asarray(info["terminal_observation"])[runtime.resolve_runtime_versions().task_state_offset:]
        self.assertEqual(tail[4], 1.0)  # step_fraction == 1

    def test_direction_minus_one_uses_left_action(self):
        config = dataclasses.replace(self.config,
                                      reward=dataclasses.replace(self.config.reward, direction=-1))
        env = SyntheticMovementEnv(config, seed=7)
        observation, _ = env.reset(seed=7)
        self.assertEqual(observation[3487], -1.0)
        terminated = False
        info = {}
        for _ in range(4):
            observation, _reward, terminated, _truncated, info = env.step(1)
        self.assertTrue(terminated)
        self.assertEqual(info["end_reason"], "goal_reached")

    def test_scripted_interruption_requires_reset_and_recovers(self):
        env = SyntheticMovementEnv(self.config, scripted_interruptions={2: "comm_timeout"}, seed=7)
        env.reset(seed=7)
        env.step(2)
        env.step(2)
        with self.assertRaises(EpisodeInterrupted) as raised:
            env.step(2)
        self.assertIn("synthetic_scripted_interruption:comm_timeout", str(raised.exception))
        with self.assertRaises(EpisodeInterrupted):
            env.step(2)
        observation, info = env.reset(seed=7)
        self.assertEqual(observation.shape, (3493,))
        self.assertEqual(info["episode_steps"], 0)
        env.step(2)

    def test_trajectory_progress_in_task_state(self):
        env = self._env()
        observation, _ = env.reset(seed=7)
        offset = runtime.resolve_runtime_versions().task_state_offset
        observation, _reward, _terminated, _truncated, _info = env.step(2)
        signed_progress = float(observation[offset + 1])
        distance = float(observation[offset + 2])
        best = float(observation[offset + 3])
        self.assertAlmostEqual(signed_progress, 0.25, places=6)
        self.assertAlmostEqual(distance, 0.75, places=6)
        self.assertAlmostEqual(best, 0.25, places=6)
        self.assertGreater(float(observation[offset + 4]), 0.0)

    def test_invalid_action_rejected(self):
        env = self._env()
        env.reset(seed=7)
        for action in (3, -1, True):
            with self.assertRaises(ValueError):
                env.step(action)

    def test_v1_config_rejected(self):
        with self.assertRaises(ValueError):
            SyntheticMovementEnv(helpers.make_v1_config())

    def test_non_config_rejected(self):
        with self.assertRaises(TypeError):
            SyntheticMovementEnv({"observation_version": "v2"})


if __name__ == "__main__":
    unittest.main()
