import unittest

from rl_agent.boss_reward import boss_reward, reward_parameters
from rl_agent.boss_env import BossEnv
from rl_agent.tests.test_boss_env import FakeClient


class BossRewardTests(unittest.TestCase):
    def arena(self, result="none", damage=0):
        return dict(phase="running" if result == "none" else "waiting", result=result,
                    damage=damage, boss_max_life=2000, last_reward=1 if result == "victory" else -1)

    def test_terminal_order_and_damage_incentive(self):
        expected = {"victory": 3, "death": -1, "timeout": -1, "despawn": -2}
        for result, terminal in expected.items():
            self.assertEqual(boss_reward(self.arena(result), 0, "boss-v2"), terminal)
            self.assertEqual(boss_reward(self.arena(result, 1000), 0, "boss-v2"), terminal + 1)
        self.assertEqual(boss_reward(self.arena("victory", 2000), 0, "boss-v2"), 5)

    def test_no_passive_or_repeated_damage_reward(self):
        self.assertEqual(boss_reward(self.arena(), 0, "boss-v2"), 0)
        self.assertEqual(boss_reward(self.arena(damage=500), 500, "boss-v2"), 0)
        self.assertEqual(boss_reward(self.arena(damage=400), 500, "boss-v2"), 0)
        total = sum(boss_reward(self.arena(damage=d), d-100, "boss-v2") for d in range(100, 1001, 100))
        self.assertAlmostEqual(total, boss_reward(self.arena(damage=1000), 0, "boss-v2"))

    def test_v1_exact_legacy_and_unknown_rejected(self):
        self.assertEqual(boss_reward(self.arena("despawn", 1000), 0, "boss-v1"), -.9)
        with self.assertRaisesRegex(ValueError, "incompatible_reward_version"):
            reward_parameters("boss-v99")

    def test_env_uses_selected_version_and_resets_damage(self):
        for version, expected in (("boss-v1", -.9), ("boss-v2", -1)):
            env = BossEnv(reward_version=version)
            env.client = FakeClient()
            env.client.result = "despawn"
            try:
                for _ in range(2):
                    env.reset()
                    _, reward, terminated, truncated, _ = env.step([0]*5)
                    self.assertAlmostEqual(reward, expected)
                    self.assertTrue(terminated)
                    self.assertFalse(truncated)
            finally:
                env.close()
