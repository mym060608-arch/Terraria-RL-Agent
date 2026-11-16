"""training/rollout.py：失败 step 丢弃、片段边界、不跨中断拼接、不自举。"""
from __future__ import annotations

import unittest

import numpy as np

import helpers  # noqa: F401  (插入仓库根到 sys.path)
from training.rollout import RolloutError, collect_fragments, default_interrupted_types


class _FakeEnv:
    """最小 Gym 风格环境；observation 首元素记录 reset 次数，便于断言片段边界。"""

    def __init__(self, *, episode_length=4, mode="terminate", interrupt_at=None,
                 interrupt_once=True, terminal_observation=True, invalid_step_result=False):
        self.episode_length = episode_length
        self.mode = mode
        self.interrupt_at = interrupt_at
        self.interrupt_once = interrupt_once
        self.terminal_observation = terminal_observation
        self.invalid_step_result = invalid_step_result
        self.reset_count = 0
        self.failed_steps = 0
        self.t = 0
        self.observation = np.zeros(3, dtype=np.float32)
        self.observation_version = "v2"
        self.task_contract = "movement-generalization-1"

    def reset(self, *, seed=None, options=None):
        self.reset_count += 1
        self.t = 0
        self.observation = np.array([self.reset_count * 100.0, 0.0, 0.0], dtype=np.float32)
        return self.observation.copy(), {"observation_version": "v2",
                                         "task_contract": "movement-generalization-1"}

    def step(self, action):
        interruption = self.interrupt_at is not None and self.t == self.interrupt_at
        if interruption and (not self.interrupt_once or self.reset_count == 1):
            self.failed_steps += 1
            raise _ScriptedInterruption("scripted_comm_failure")
        if self.invalid_step_result:
            return "not-a-tuple"
        self.t += 1
        self.observation = self.observation + np.array([1.0, float(action), 1.0], dtype=np.float32)
        terminated = self.mode == "terminate" and self.t >= self.episode_length
        truncated = self.mode == "truncate" and self.t >= self.episode_length
        info = {"end_reason": "goal_reached" if terminated else "step_limit" if truncated else None}
        if (terminated or truncated) and self.terminal_observation:
            info["terminal_observation"] = self.observation.copy()
        return self.observation.copy(), 0.1 * self.t, terminated, truncated, info


class _ScriptedInterruption(RuntimeError):
    pass


def _policy(_observation):
    return 2


class RolloutCollectTest(unittest.TestCase):
    def test_zero_steps_returns_no_fragments(self):
        self.assertEqual(collect_fragments(_FakeEnv(), _policy, 0), [])

    def test_terminated_fragment_then_budget_fragment(self):
        env = _FakeEnv(episode_length=4, mode="terminate")
        fragments = collect_fragments(env, _policy, 6)
        self.assertEqual(len(fragments), 2)
        first, second = fragments
        self.assertTrue(first.complete)
        self.assertEqual(first.end_reason, "goal_reached")
        self.assertEqual(len(first), 4)
        self.assertTrue(first.steps[-1].terminated)
        self.assertFalse(first.steps[-1].truncated)
        self.assertIsNotNone(first.steps[-1].terminal_observation)
        self.assertEqual(first.terminal_observation.shape, (3,))
        self.assertFalse(second.complete)
        self.assertEqual(second.end_reason, "step_budget")
        self.assertEqual(len(second), 2)
        self.assertEqual([step.action for step in first.steps], [2, 2, 2, 2])
        self.assertEqual(first.versions.get("observation_version"), "v2")

    def test_truncated_fragment_records_end_reason(self):
        fragments = collect_fragments(_FakeEnv(episode_length=3, mode="truncate"), _policy, 3)
        self.assertEqual(len(fragments), 1)
        fragment = fragments[0]
        self.assertTrue(fragment.complete)
        self.assertEqual(fragment.end_reason, "step_limit")
        self.assertTrue(fragment.steps[-1].truncated)
        self.assertFalse(fragment.steps[-1].terminated)

    def test_interruption_drops_failed_step_and_restarts_after_reset(self):
        env = _FakeEnv(episode_length=4, mode="terminate", interrupt_at=2, interrupt_once=True)
        fragments = collect_fragments(env, _policy, 6,
                                      interrupted_types=(_ScriptedInterruption,))
        self.assertEqual(len(fragments), 2)
        first, second = fragments
        self.assertFalse(first.complete)
        self.assertEqual(first.end_reason, "interruption")
        self.assertEqual(len(first), 2, "failed step must not be recorded")
        self.assertEqual(env.failed_steps, 1)
        self.assertIn("scripted_comm_failure", first.interruption)
        self.assertTrue(second.complete)
        self.assertEqual(env.reset_count, 2)
        # 第二个片段必须从 reset 之后开始，不与中断前观测拼接（首元素编码 reset 次数*100+步数）。
        self.assertEqual(first.steps[-1].observation[0], 102.0)
        self.assertEqual(second.steps[0].observation[0], 201.0)
        self.assertEqual(len(first) + len(second), 6)

    def test_interruption_without_declared_type_is_not_swallowed(self):
        env = _FakeEnv(episode_length=4, mode="terminate", interrupt_at=1)
        with self.assertRaises(_ScriptedInterruption):
            collect_fragments(env, _policy, 3, interrupted_types=())

    def test_default_interrupted_types_catch_environment_episode_interruption(self):
        types = default_interrupted_types()
        if not types:
            self.skipTest("rl_agent.terraria_env unavailable for default interruption type")
        env = _FakeEnv(episode_length=4, mode="terminate", interrupt_at=1)
        env_interruption = types[0]

        class _EnvRaisingRealClass(_FakeEnv):
            def step(self, action):
                if self.t == 1:
                    raise env_interruption("cancelled")
                return super().step(action)

        fragments = collect_fragments(_EnvRaisingRealClass(episode_length=4), _policy, 4)
        self.assertEqual(fragments[0].end_reason, "interruption")

    def test_missing_terminal_observation_is_recorded_as_none(self):
        env = _FakeEnv(episode_length=2, mode="terminate", terminal_observation=False)
        fragments = collect_fragments(env, _policy, 2)
        self.assertTrue(fragments[0].complete)
        self.assertIsNone(fragments[0].terminal_observation)

    def test_callable_step_fn_with_reset_fn(self):
        state = {"t": 0, "obs": np.zeros(2, dtype=np.float32), "resets": 0}

        def reset_fn():
            state["t"] = 0
            state["resets"] += 1
            state["obs"] = np.full(2, float(state["resets"]), dtype=np.float32)
            return state["obs"].copy(), {"observation_version": "v2"}

        def step_fn(action):
            state["t"] += 1
            state["obs"] = state["obs"] + np.float32(1.0)
            terminated = state["t"] >= 2
            info = {"terminal_observation": state["obs"].copy()} if terminated else {}
            return state["obs"].copy(), 0.0, terminated, False, info

        fragments = collect_fragments(step_fn, _policy, 4, reset_fn=reset_fn)
        self.assertEqual(len(fragments), 2)
        self.assertEqual([len(fragment) for fragment in fragments], [2, 2])
        self.assertEqual(state["resets"], 2)

    def test_invalid_step_result_raises(self):
        with self.assertRaises(RolloutError):
            collect_fragments(_FakeEnv(invalid_step_result=True), _policy, 1)

    def test_too_many_interruptions_raises_instead_of_looping(self):
        env = _FakeEnv(episode_length=4, mode="terminate", interrupt_at=0, interrupt_once=False)
        with self.assertRaises(RolloutError):
            collect_fragments(env, _policy, 2, interrupted_types=(_ScriptedInterruption,))

    def test_versions_override_and_env_attributes(self):
        env = _FakeEnv(episode_length=2, mode="terminate")
        fragments = collect_fragments(env, _policy, 2)
        self.assertEqual(fragments[0].versions.get("task_contract"), "movement-generalization-1")
        provided = {"observation_version": "v2", "policy_schema": "policy-observation-1"}
        fragments = collect_fragments(_FakeEnv(episode_length=2), _policy, 2, versions=provided)
        self.assertEqual(fragments[0].versions, provided)

    def test_invalid_arguments(self):
        with self.assertRaises(ValueError):
            collect_fragments(_FakeEnv(), _policy, -1)
        with self.assertRaises(TypeError):
            collect_fragments(_FakeEnv(), _policy, 1, interrupted_types=(object,))
        with self.assertRaises(ValueError):
            collect_fragments(lambda action: None, _policy, 1)  # 缺少 reset_fn


if __name__ == "__main__":
    unittest.main()
