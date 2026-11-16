"""奖励数值单测与模拟 TCP 闭环；不操作真实游戏。"""
import unittest

import test_terraria_env as baseline
from rl_agent.movement_reward import MovementReward, MovementRewardConfig, MovementAnomaly
from rl_agent.terraria_env import TerrariaEnv, EpisodeInterrupted


class RewardTests(unittest.TestCase):
    def make(self, **kwargs):
        reward = MovementReward(MovementRewardConfig(**kwargs))
        reward.reset(1000.0)
        return reward

    def test_forward_reverse_stationary_and_recovery(self):
        r = self.make(target_distance_px=100)
        for x, expected, progress in [(1020, .2, .2), (1010, 0, .1),
                                      (1010, 0, .1), (1020, 0, .2), (1050, .3, .5)]:
            value, done, info = r.advance(x)
            self.assertAlmostEqual(value, expected)
            self.assertAlmostEqual(info['progress'], progress)
            self.assertFalse(done)

    def test_repeated_round_trips_bounded(self):
        r = self.make(target_distance_px=100)
        total = sum(r.advance(x)[0] for x in [1040, 1000, 990, 1040] * 100)
        self.assertAlmostEqual(total, .4)
        value, done, info = r.advance(1120)
        self.assertAlmostEqual(total + value, 1)
        self.assertTrue(done)
        self.assertEqual(info['best_progress'], 1)
        self.assertEqual(r.advance(1120)[0], 0)

    def test_left_target_and_reset(self):
        r = self.make(direction=-1, target_distance_px=100)
        self.assertEqual(r.advance(1010)[0], 0)
        self.assertAlmostEqual(r.advance(950)[0], .5)
        info = r.reset(2000)
        self.assertEqual(info['best_progress'], 0)
        self.assertEqual(info['target_x_px'], 1900)
        self.assertTrue(r.advance(1900)[1])

    def test_anomaly_rejected_without_reward_state_mutation(self):
        r = self.make(max_step_displacement_px=20)
        for x in (1021, 979, float('nan'), float('inf')):
            with self.assertRaises(MovementAnomaly): r.advance(x)
        value, _, info = r.advance(1020)
        self.assertEqual(info['displacement_px'], 20)
        self.assertAlmostEqual(value, 20 / 160)

    def test_configuration(self):
        for kwargs in ({'direction': True}, {'direction': 0}, {'direction': 1.0},
                       {'target_distance_px': 0}, {'target_distance_px': float('nan')},
                       {'max_step_displacement_px': float('inf')},
                       {'max_step_displacement_px': -1}, {'target_distance_px': True}):
            with self.subTest(kwargs=kwargs), self.assertRaises(ValueError):
                MovementRewardConfig(**kwargs)


class RewardEnvTests(unittest.TestCase):
    def make(self, mode='normal', **kwargs):
        peer = baseline.Peer(mode)
        env = TerrariaEnv(peer.port, timeout=.15, **kwargs)
        self.addCleanup(peer.close)
        self.addCleanup(env.close)
        env.reset()
        return env, peer

    def test_actual_motion_inertia_and_no_key_reward(self):
        env, peer = self.make(reward_config=MovementRewardConfig(target_distance_px=100))
        # 原地右键无奖励；停止/反向指令下向右惯性按实际进度计分。
        for action, x, expected in [(2, 0, 0), (0, 10, .1), (1, 20, .1),
                                     (1, 10, 0), (2, 20, 0), (0, 20, 0)]:
            peer.x = x
            obs, value, terminated, truncated, info = env.step(action)
            self.assertAlmostEqual(value, expected)
            self.assertEqual(value, sum(info['reward_components'].values()))
            self.assertFalse(terminated or truncated)
            self.assertIsNone(info['end_reason'])
            self.assertEqual(obs.shape, (2755,))

    def test_goal_and_limit_precedence_and_soft_reset(self):
        env, peer = self.make(max_episode_steps=1,
                              reward_config=MovementRewardConfig(target_distance_px=10))
        peer.x = 12
        _, reward, terminated, truncated, info = env.step(2)
        self.assertEqual(reward, 1)
        self.assertTrue(terminated)
        self.assertFalse(truncated)
        self.assertEqual(info['end_reason'], 'goal_reached')
        with self.assertRaises(EpisodeInterrupted): env.step(0)
        _, info = env.reset()
        self.assertEqual(info['target_x_px'], 22)
        self.assertEqual(info['best_progress'], 0)
        _, reward, terminated, truncated, info = env.step(0)
        self.assertEqual(reward, 0)
        self.assertFalse(terminated)
        self.assertTrue(truncated)
        self.assertEqual(info['end_reason'], 'step_limit')

    def test_failed_steps_do_not_advance_reward_or_count(self):
        for mode in ('cancel', 'disconnect', 'invalid_step', 'late_unsafe', 'late_disabled', 'death'):
            with self.subTest(mode=mode):
                env, peer = self.make(mode)
                peer.x = 160  # 即使位置达到目标，失败也不返回成功。
                with self.assertRaises(EpisodeInterrupted): env.step(2)
                self.assertEqual(env._steps, 0)
                self.assertEqual(env._reward._best, 0)
                self.assertIsNone(env.client.sock)
                self.assertFalse(env._active)

    def test_anomaly_diagnostics_and_no_transition(self):
        env, peer = self.make(reward_config=MovementRewardConfig(max_step_displacement_px=10))
        peer.x = 11
        with self.assertRaisesRegex(EpisodeInterrupted, 'abnormal_displacement') as raised:
            env.step(2)
        self.assertTrue(raised.exception.diagnostics['displacement_anomaly'])
        self.assertEqual(raised.exception.diagnostics['displacement_px'], 11)
        self.assertEqual(env._steps, 0)
        self.assertEqual(env._reward._best, 0)
        self.assertIsNone(env.client.sock)
