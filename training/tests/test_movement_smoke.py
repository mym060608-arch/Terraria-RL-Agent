"""P04-T02 离线验证；禁止连接真实游戏。"""
from dataclasses import replace
from pathlib import Path
import json
import tempfile
import unittest
from unittest.mock import Mock, patch

import numpy as np
from training.toolkit_config import load
from training.session import await_authorization, run, make_env, checkpoint_metadata
from training.records import read_jsonl
from rl_agent.terraria_env import EpisodeInterrupted

ROOT = Path(__file__).resolve().parents[2]


class MovementSmokeTests(unittest.TestCase):
    def setUp(self):
        self.config = load(ROOT / 'training/configs/movement-smoke.json')
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.output = Path(self.temp.name)

    def test_config_preserves_contract_and_exact_rollout_budget(self):
        original = load(ROOT / 'training/configs/movement.json').validate()
        exp = self.config.validate()
        for name in ('env', 'reward', 'policy', 'versions'):
            self.assertEqual(getattr(exp, name), getattr(original, name))
        self.assertEqual((self.config.backend, self.config.device, exp.env.num_envs), ('game', 'cpu', 1))
        self.assertEqual((self.config.total_timesteps, self.config.n_steps, self.config.batch_size,
                          self.config.n_epochs, exp.seed), (16, 16, 8, 1, 7))
        self.assertEqual(self.config.total_timesteps % self.config.n_steps, 0)
        self.assertNotEqual(self.config.output_dir, 'runs')

    def test_chat_and_focus_wait_sends_no_actions(self):
        env = Mock()
        status = dict(transport_instance_id='a'*32, action_world_id='b'*32)
        env._status.side_effect = [dict(status, enabled=False, safe=False),
                                  dict(status, enabled=True, safe=False),
                                  dict(status, enabled=True, safe=True)]
        with patch('training.session.time.sleep'):
            await_authorization(env, self.config)
        self.assertEqual(env._status.call_count, 3)
        env.client.connect.assert_called_once()
        env.client.action.assert_not_called()
        env.step.assert_not_called()

    def test_authorization_timeout_no_actions_or_reconnect(self):
        env = Mock()
        env._status.return_value = dict(transport_instance_id='a'*32, action_world_id='b'*32,
                                       enabled=False, safe=True)
        with patch('training.session.time.monotonic', side_effect=[0, 0, 121]), \
             patch('training.session.time.sleep'), \
             self.assertRaisesRegex(EpisodeInterrupted, 'authorization_timeout'):
            await_authorization(env, self.config)
        env.client.connect.assert_called_once()
        env.client.action.assert_not_called()

    def test_prompt_follows_first_server_response(self):
        # 新连接的撤权发生于服务端；提示必须晚于首个状态响应。
        env = Mock()
        env._status.return_value = dict(transport_instance_id='a'*32, action_world_id='b'*32,
                                       enabled=True, safe=True)
        with patch('builtins.print') as prompt:
            env._status.side_effect = lambda: (prompt.assert_not_called() or env._status.return_value)
            await_authorization(env, self.config)
            prompt.assert_called_once()
        self.assertEqual(env._status.call_count, 1)

    def test_authorization_failure_closes_session(self):
        config = replace(self.config, output_dir=str(self.output))
        base = make_env(replace(config, backend='synthetic'))
        base.close = Mock(wraps=base.close)
        with patch('training.session.make_env', return_value=base), \
             patch('training.session.await_authorization', side_effect=EpisodeInterrupted('authorization_timeout')), \
             self.assertRaisesRegex(EpisodeInterrupted, 'authorization_timeout'):
            run(config)
        base.close.assert_called_once()
        root = next(self.output.iterdir())
        status = json.loads((root / 'status.json').read_text())
        self.assertEqual(status['status'], 'interrupted')
        self.assertIsNone(status['checkpoint'])

    def test_real_sb3_exact_budget_one_optimization_and_reload(self):
        from stable_baselines3 import PPO
        config = replace(self.config, backend='synthetic', output_dir=str(self.output))
        base = make_env(config)
        base.step = Mock(wraps=base.step)
        base.close = Mock(wraps=base.close)
        with patch('training.session.make_env', return_value=base):
            root = run(config)
        self.assertEqual(base.step.call_count, 16)
        base.close.assert_called_once()
        rows = list(read_jsonl(root / 'metrics/training.jsonl'))
        self.assertEqual([r['timesteps'] for r in rows], [16])
        path, meta = checkpoint_metadata(root / 'checkpoints/latest.json', config)
        self.assertEqual(meta['timesteps'], 16)
        before = PPO.load(next((root / 'checkpoints').glob('step-0-*.zip')))
        after = PPO.load(path)
        self.assertEqual(after._n_updates, 1)
        self.assertTrue(any(not np.array_equal(a.detach().numpy(), b.detach().numpy())
                            for a, b in zip(before.policy.parameters(), after.policy.parameters())))
        for file in root.rglob('*.jsonl'):
            list(read_jsonl(file))

    def test_partial_rollout_keyboard_interrupt_keeps_zero_checkpoint(self):
        config = replace(self.config, backend='synthetic', output_dir=str(self.output))
        base = make_env(config)
        original = base.step
        calls = []
        def step(action):
            calls.append(action)
            if len(calls) == 10:
                raise KeyboardInterrupt('offline-injected')
            return original(action)
        base.step = step
        base.close = Mock(wraps=base.close)
        with patch('training.session.make_env', return_value=base), self.assertRaises(KeyboardInterrupt):
            run(config)
        self.assertEqual(len(calls), 10)
        base.close.assert_called_once()
        root = next(self.output.iterdir())
        _, meta = checkpoint_metadata(root / 'checkpoints/latest.json', config)
        self.assertEqual(meta['timesteps'], 0)
        self.assertFalse((root / 'metrics/training.jsonl').exists())
        self.assertEqual(json.loads((root / 'status.json').read_text())['status'], 'interrupted')
        self.assertEqual(list(read_jsonl(root / 'events/interruptions.jsonl'))[-1]['scope'], 'session')

    def test_death_before_auto_reset_stops_even_if_already_revived(self):
        config = replace(self.config, backend='synthetic', output_dir=str(self.output))
        base = make_env(config)
        original = base.step
        def death(action):
            obs, reward, _, _, info = original(action)
            info.update(end_reason='player_dead', terminal={'cause': 'death', 'evidence': {'fixture': True}},
                        terminal_observation=obs.copy())
            # base.reset 可立即成功：模拟死亡后已复活，但包装器必须阻止调用。
            return obs, reward, True, False, info
        base.step = Mock(side_effect=death)
        base.reset = Mock(wraps=base.reset)
        base.close = Mock(wraps=base.close)
        with patch('training.session.make_env', return_value=base), \
             self.assertRaisesRegex(EpisodeInterrupted, 'training_stopped_after_death'):
            run(config)
        self.assertEqual(base.step.call_count, 1)
        self.assertEqual(base.reset.call_count, 1)
        base.close.assert_called_once()
        root = next(self.output.iterdir())
        _, meta = checkpoint_metadata(root / 'checkpoints/latest.json', config)
        self.assertEqual(meta['timesteps'], 0)
        self.assertFalse((root / 'metrics/training.jsonl').exists())
        self.assertEqual(list(read_jsonl(root / 'metrics/episodes.jsonl'))[0]['reason'], 'player_dead')
        self.assertEqual(len(list(read_jsonl(root / 'events/deaths.jsonl'))), 1)

    def test_death_latch_survives_repeated_reset_and_step(self):
        from training.records import RecordedEnv, Store
        base = make_env(replace(self.config, backend='synthetic'))
        env = RecordedEnv(base, self.config, Store(self.output / 'latch'))
        self.addCleanup(env.close)
        env.death_stopped = True
        with patch.object(base, 'reset') as reset, patch.object(base, 'step') as step:
            for operation in (env.reset, env.reset, lambda: env.step(2)):
                with self.assertRaisesRegex(EpisodeInterrupted, 'training_stopped_after_death'):
                    operation()
            reset.assert_not_called()
            step.assert_not_called()


if __name__ == '__main__':
    unittest.main()
