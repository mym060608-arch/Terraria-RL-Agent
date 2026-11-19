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
    def test_stalled_game_has_bounded_wait_and_does_not_submit_stale_input(self):
        env = self.env()
        env.reset()
        env.client.status['main_thread_age_ms'] = 5000
        with patch.object(env.client, '_action_request') as submit, patch('rl_agent.boss_env.time.monotonic', side_effect=[0, 31]):
            with self.assertRaisesRegex(TimeoutError, 'game_update_timeout'):
                env.step([0]*5)
            submit.assert_not_called()

    def test_emergency_revocation_during_stall_is_not_recovered(self):
        env = self.env()
        env.reset()
        env.client.status.update(enabled=False, disable_reason='emergency_stop', main_thread_age_ms=5000)
        with self.assertRaisesRegex(RuntimeError, 'emergency_stop'):
            env.step([0]*5)

    def test_action_channel_disconnect_is_not_recovered(self):
        from rl_agent.tcp_client import ConnectionError
        env = self.env()
        env.reset()
        with patch.object(env.client, 'action_status', side_effect=ConnectionError('peer_closed')):
            with self.assertRaisesRegex(RuntimeError, 'action_channel_disconnected'):
                env.step([0]*5)

    def test_display_move_timeout_waits_for_fresh_tick_without_replaying_action(self):
        env = self.env()
        env.reset()
        client = env.client
        submitted = []
        reads = 0
        def submit(kind, payload):
            submitted.append(payload)
            client.status.update(state="cancelled", reason="timeout", action_id=1, main_thread_age_ms=5000)
            return dict(state="received", action_id=1)
        def status():
            nonlocal reads
            reads += 1
            if reads >= 4:
                client.status['main_thread_age_ms'] = 0
                client.arena['ticks'] = 1
            return client.status.copy()
        client._action_request = submit
        client.action_status = status
        with patch('rl_agent.boss_env.time.sleep'):
            _, _, terminated, truncated, _ = env.step([0]*5)
        self.assertFalse(terminated or truncated)
        self.assertEqual(len(submitted), 1)  # 过期输入不能重放
        self.assertGreaterEqual(reads, 4)  # 不能返回冻结的观测

    def env(self, **kwargs):
        env = BossEnv(**kwargs)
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

    def test_damage_only_reward_ignores_boss_max_health_and_round_outcome(self):
        from rl_agent.boss_rewards import DAMAGE_ONLY_BOSS_REWARD

        for result in ("victory", "death", "timeout", "despawn"):
            for prior_damage, expected_reward in ((0, 50), (50, 0)):
                with self.subTest(result=result, prior_damage=prior_damage):
                    env = self.env(reward_version=DAMAGE_ONLY_BOSS_REWARD)
                    env.client.result = result
                    env.reset()
                    env.damage = prior_damage
                    _, reward, terminated, truncated, _ = env.step([0] * 5)
                    self.assertEqual(reward, expected_reward)
                    self.assertEqual(truncated, result == "timeout")
                    self.assertTrue(terminated or truncated)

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
