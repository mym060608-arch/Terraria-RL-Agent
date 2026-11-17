"""真实训练适配层 + 随机 localhost 模拟 TCP；不连接游戏。"""
from dataclasses import replace
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'rl_agent/tests'))
from test_terraria_env import Peer
from training.game_env import TrainingTerrariaEnv
from training.session import await_authorization
from training.toolkit_config import load
from rl_agent.terraria_env import EpisodeInterrupted


class GameSessionTests(unittest.TestCase):
    def make(self):
        peer = Peer(observation_version='v2', with_quality=True)
        env = TrainingTerrariaEnv(port=peer.port, timeout=.3, observation_version='v2', max_episode_steps=1)
        self.addCleanup(peer.close)
        self.addCleanup(env.close)
        config = load(Path(__file__).resolve().parents[1] / 'configs/movement-smoke.json')
        await_authorization(env, config)
        self.assertFalse(any(kind == 11 for _, kind in peer.requests))
        return env, peer

    def change(self, peer, identity):
        if identity == 'world_session_id':
            peer._world_session_id = lambda: 2
        else:
            peer.status[identity] = 'c' * 32

    def test_first_reset_rejects_all_identity_changes(self):
        for identity in ('transport_instance_id', 'action_world_id', 'world_session_id'):
            with self.subTest(identity=identity):
                env, peer = self.make()
                self.change(peer, identity)
                with self.assertRaisesRegex(EpisodeInterrupted, 'training_session_identity_changed'):
                    env.reset()
                self.assertIsNone(env.client.sock)
                with self.assertRaisesRegex(EpisodeInterrupted, 'training_session_closed'):
                    env.reset()
                self.assertEqual(peer.connections, 1)
                self.assertFalse(any(kind == 11 for _, kind in peer.requests))

    def test_sb3_auto_reset_rejects_all_identity_changes(self):
        from stable_baselines3.common.vec_env import DummyVecEnv
        for identity in ('transport_instance_id', 'action_world_id', 'world_session_id'):
            with self.subTest(identity=identity):
                env, peer = self.make()
                original = env.step
                def step(action):
                    result = original(action)
                    self.assertTrue(result[3])
                    self.change(peer, identity)
                    return result
                env.step = step
                vector = DummyVecEnv([lambda: env])
                vector.reset()
                with self.assertRaisesRegex(EpisodeInterrupted, 'training_session_identity_changed'):
                    vector.step([0])
                self.assertIsNone(env.client.sock)
                self.assertEqual(sum(kind == 11 for _, kind in peer.requests), 1)

    def test_same_identity_auto_reset_keeps_single_connection(self):
        from stable_baselines3.common.vec_env import DummyVecEnv
        env, peer = self.make()
        vector = DummyVecEnv([lambda: env])
        vector.reset()
        for _ in range(2):
            _, _, done, _ = vector.step([0])
            self.assertTrue(done[0])
        self.assertEqual(peer.connections, 1)

    def test_world_changed_during_authorization_is_rejected_before_reset(self):
        peer = Peer(mode='unauthorized', observation_version='v2', with_quality=True)
        env = TrainingTerrariaEnv(port=peer.port, timeout=.3, observation_version='v2')
        self.addCleanup(peer.close)
        self.addCleanup(env.close)
        config = load(Path(__file__).resolve().parents[1] / 'configs/movement-smoke.json')
        with patch('training.session.time.sleep', side_effect=lambda _: self.change(peer, 'world_session_id')), \
             self.assertRaisesRegex(EpisodeInterrupted, 'training_session_identity_changed'):
            await_authorization(env, config)
        self.assertIsNone(env.client.sock)
        self.assertFalse(any(kind == 11 for _, kind in peer.requests))


if __name__ == '__main__':
    unittest.main()
