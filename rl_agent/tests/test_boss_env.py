import unittest
from unittest.mock import patch
import numpy as np
from rl_agent.boss_env import BossEnv


class FakeClient:
    def __init__(self):
        self.sock = True
        self.status = dict(enabled=True, safe=True, transport_instance_id="a", action_world_id="b",
                           state="completed", action_id=0, reason="")
        self.arena = dict(synchronized=True, session_id="s", phase="armed", round=0,
                          ticks=0, damage=0, boss_max_life=100, last_reward=0,
                          result="none", observation=[0.] * 12)
        self.result = "timeout"
        self.resets = 0

    def action_status(self):
        return self.status.copy()

    def arena_status(self):
        return {"arena": self.arena.copy()}

    @staticmethod
    def _identity(status):
        return {key: status[key] for key in ("transport_instance_id", "action_world_id")}

    def _action_request(self, kind, data):
        if kind == 15:
            self.status.update(safe=True, state="completed")
            self.resets += 1
            self.arena.update(phase="running", round=self.resets, ticks=0, damage=0)
        else:
            self.status["action_id"] += 1
            self.arena.update(phase="waiting", ticks=60, result=self.result, damage=50,
                              last_reward=1 if self.result == "victory" else -1)
            if self.result == "death":
                self.status.update(safe=False, state="cancelled", reason="unsafe_context")
        return dict(state="received", action_id=self.status["action_id"])

    def close(self):
        self.sock = None


class BossTests(unittest.TestCase):
    def env(self):
        env = BossEnv()
        env.client = FakeClient()
        self.addCleanup(env.close)
        return env

    def test_terminal_rewards_and_continuous_resets(self):
        for result in ("victory", "death", "timeout", "despawn"):
            env = self.env()
            env.client.result = result
            for round_id in range(1, 4):
                obs, info = env.reset()
                self.assertEqual(info["round"], round_id)
                obs, reward, terminated, truncated, info = env.step(np.array([2, 1, 1, 1, 1]))
                self.assertAlmostEqual(reward, 1.1 if result == "victory" else -.9)
                self.assertEqual(truncated, result == "timeout")
                self.assertEqual(terminated, result != "timeout")
                with self.assertRaisesRegex(RuntimeError, "reset required"):
                    env.step([0]*5)
                env.client.status.update(safe=True, state="completed")
            self.assertEqual(env.client.resets, 3)

    def test_stop_is_not_loss(self):
        env = self.env()
        env.reset()
        env.client.status["enabled"] = False
        with self.assertRaises(RuntimeError):
            env.step([0]*5)

    def test_damage_delta_not_repeated(self):
        env = self.env()
        env.reset()
        env.damage = 50
        self.assertEqual(env.step([0]*5)[1], -1)

    def test_ppo_smoke_and_checkpoint(self):
        from stable_baselines3 import PPO
        import tempfile
        from pathlib import Path
        env = self.env()
        model = PPO("MlpPolicy", env, n_steps=8, batch_size=8, n_epochs=1, device="cpu", seed=42)
        model.learn(16)
        with tempfile.TemporaryDirectory(dir=".ai-scratch") as folder:
            path = Path(folder) / "boss.zip"
            model.save(path)
            restored = PPO.load(path, env=self.env(), device="cpu")
            restored.learn(8, reset_num_timesteps=False)
            self.assertEqual(restored.num_timesteps, 24)


if __name__ == "__main__":
    unittest.main()
