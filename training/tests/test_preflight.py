"""training/preflight.py：接口、维度、掩码、终态/info 版本、单实例检查。"""
from __future__ import annotations

import json
import unittest

import gymnasium as gym
import numpy as np

import helpers
from training import experiment, preflight


class StubEnv(gym.Env):
    """可控的 Gym 环境替身：只实现训练侧接口语义，不依赖 rl_agent。"""

    metadata = {"render_modes": []}

    def __init__(self, *, dimension=3493, observation_version="v2", task_contract=None,
                 actual_dimension=None, inject_nan=False, terminal_after=2,
                 terminal_mode="terminate", both_flags=False, missing_terminal=False,
                 info_overrides=None, action_n=3, num_envs=1, fail_reset=False,
                 fail_step=False):
        super().__init__()
        self.observation_version = observation_version
        self.task_contract = task_contract or (
            "movement-generalization-1" if observation_version == "v2" else "legacy-v1-1")
        self.num_envs = num_envs
        self.dimension = dimension
        self.actual_dimension = actual_dimension
        self.inject_nan = inject_nan
        self.terminal_after = terminal_after
        self.terminal_mode = terminal_mode
        self.both_flags = both_flags
        self.missing_terminal = missing_terminal
        self.info_overrides = dict(info_overrides or {})
        self.fail_reset = fail_reset
        self.fail_step = fail_step
        self.action_space = gym.spaces.Discrete(action_n)
        self.observation_space = gym.spaces.Box(-np.inf, np.inf, (dimension,), np.float32)
        self.t = 0

    def _observation(self):
        size = self.actual_dimension or self.dimension
        observation = np.zeros(size, dtype=np.float32)
        if self.inject_nan:
            observation[0] = np.nan
        if self.observation_version == "v1" and size == self.dimension:
            observation[2746:2755] = 1.0
        return observation

    def _info(self, end_reason=None):
        if self.observation_version == "v2":
            info = {
                "observation_version": "v2",
                "task_contract": self.task_contract,
                "policy_schema": "policy-observation-1",
                "policy_normalization": "policy-normalization-1",
                "admission": {"contract": self.task_contract, "eligible": True, "reason_codes": []},
                "quality_summary": {"capture_fault": False},
                "end_reason": end_reason,
            }
        else:
            info = {
                "observation_version": "v1",
                "task_contract": self.task_contract,
                "admission": None,
                "quality_summary": {"available": False, "capture_fault": False},
                "end_reason": end_reason,
            }
        info.update(self.info_overrides)
        return info

    def reset(self, *, seed=None, options=None):
        if self.fail_reset:
            raise RuntimeError("no_snapshot")
        super().reset(seed=seed)
        self.t = 0
        return self._observation(), self._info()

    def step(self, action):
        if self.fail_step:
            raise RuntimeError("bridge_lost")
        self.t += 1
        terminated = truncated = False
        if self.t >= self.terminal_after:
            if self.both_flags:
                terminated = truncated = True
            elif self.terminal_mode == "truncate":
                truncated = True
            elif self.terminal_mode == "terminate":
                terminated = True
        end_reason = "goal_reached" if terminated else "step_limit" if truncated else None
        info = self._info(end_reason=end_reason)
        observation = self._observation()
        if terminated or truncated:
            if not self.missing_terminal:
                info["terminal_observation"] = observation.copy()
        return observation.copy(), 0.1, terminated, truncated, info


def _failed_checks(report):
    return [check.name for check in report.checks if check.applicable and not check.ok]


@unittest.skipUnless(helpers.runtime_available(), "rl_agent runtime modules unavailable")
class PreflightTest(unittest.TestCase):
    def setUp(self):
        self.config = helpers.make_config()
        self.runtime = helpers.FAKE_RUNTIME

    def test_good_env_passes_all_checks(self):
        report = preflight.preflight(StubEnv(), self.config, runtime_versions=self.runtime)
        self.assertTrue(report.ok, msg=report.errors)
        self.assertEqual(report.errors, [])
        names = [check.name for check in report.checks]
        for expected in ("runtime_available", "config_valid", "gymnasium_interface",
                         "action_space_discrete_3", "observation_space", "single_game_instance",
                         "reset", "reset_returns_pair", "observation_dimension",
                         "observation_dtype_float32", "observation_finite",
                         "observation_space_contains", "mask_binary", "info_observation_version",
                         "info_task_contract", "info_policy_schema", "info_policy_normalization",
                         "info_admission", "info_quality_summary", "step_returns_five_tuple",
                         "terminated_truncated_exclusive", "terminal_observation"):
            self.assertIn(expected, names)
        json.dumps(report.to_dict())  # 报告必须可直接 JSON 序列化

    def test_wrong_dimension_fails(self):
        report = preflight.preflight(StubEnv(actual_dimension=100), self.config,
                                     runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("observation_dimension", _failed_checks(report))

    def test_non_finite_observation_fails(self):
        report = preflight.preflight(StubEnv(inject_nan=True), self.config,
                                     runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("observation_finite", _failed_checks(report))

    def test_terminated_and_truncated_exclusive(self):
        report = preflight.preflight(StubEnv(both_flags=True), self.config,
                                     runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("terminated_truncated_exclusive", _failed_checks(report))

    def test_terminal_observation_required_on_terminal(self):
        report = preflight.preflight(StubEnv(missing_terminal=True), self.config,
                                     runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("terminal_observation", _failed_checks(report))

    def test_missing_terminal_within_budget_is_not_a_failure(self):
        report = preflight.preflight(StubEnv(terminal_mode="never"), self.config,
                                     sample_steps=3, runtime_versions=self.runtime)
        self.assertTrue(report.ok, msg=report.errors)
        terminal_checks = [check for check in report.checks if check.name == "terminal_observation"]
        self.assertEqual(len(terminal_checks), 1)
        self.assertFalse(terminal_checks[0].applicable)

    def test_info_version_mismatch_fails(self):
        env = StubEnv(info_overrides={"policy_schema": "policy-observation-0"})
        report = preflight.preflight(env, self.config, runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("info_policy_schema", _failed_checks(report))
        env = StubEnv(info_overrides={"admission": {"contract": "legacy-v1-1", "eligible": False}})
        report = preflight.preflight(env, self.config, runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("info_admission", _failed_checks(report))

    def test_action_space_must_be_discrete_3(self):
        report = preflight.preflight(StubEnv(action_n=2), self.config,
                                     runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("action_space_discrete_3", _failed_checks(report))

    def test_single_instance_rule(self):
        report = preflight.preflight(StubEnv(num_envs=2), self.config,
                                     runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("single_game_instance", _failed_checks(report))

    def test_reset_and_step_failures_are_reported(self):
        report = preflight.preflight(StubEnv(fail_reset=True), self.config,
                                     runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("reset", _failed_checks(report))
        report = preflight.preflight(StubEnv(fail_step=True), self.config,
                                     runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("step", _failed_checks(report))

    def test_invalid_config_fails_before_env_use(self):
        bad_config = helpers.make_config(policy={"policy_observation_version": "policy-observation-0"})
        report = preflight.preflight(StubEnv(), bad_config, runtime_versions=self.runtime)
        self.assertFalse(report.ok)
        self.assertIn("config_valid", _failed_checks(report))

    def test_v1_env_checks_validity_and_skips_policy_fields(self):
        config = helpers.make_v1_config()
        report = preflight.preflight(StubEnv(dimension=2755, observation_version="v1"),
                                     config, runtime_versions=self.runtime)
        self.assertTrue(report.ok, msg=report.errors)
        names = {check.name: check for check in report.checks}
        self.assertIn("validity_binary", names)
        self.assertFalse(names["info_policy_schema"].applicable)
        self.assertFalse(names["info_policy_normalization"].applicable)

    def test_preflight_synthetic_offline(self):
        config = experiment.load_config(helpers.CONFIG_PATH)
        report = preflight.preflight_synthetic(config, sample_steps=8)
        self.assertTrue(report.ok, msg=report.errors)
        self.assertTrue(report.synthetic)
        names = [check.name for check in report.checks]
        self.assertIn("synthetic_env_construct", names)
        self.assertIn("synthetic_marker", names)
        self.assertIn("synthetic_no_network", names)
        self.assertIn("mask_binary", names)
        self.assertIn("terminal_observation", names)

    def test_preflight_synthetic_rejects_v1_config(self):
        report = preflight.preflight_synthetic(helpers.make_v1_config())
        self.assertFalse(report.ok)
        self.assertTrue(report.synthetic)
        self.assertEqual(report.checks[0].name, "synthetic_env_construct")


if __name__ == "__main__":
    unittest.main()
