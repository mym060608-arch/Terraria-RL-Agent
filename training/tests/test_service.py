import json
from pathlib import Path
import socket
import tempfile
import threading
import time
import unittest
from unittest.mock import patch

from training.service import TrainingService, serve


class ServiceTests(unittest.TestCase):
    def test_control_lease_distinguishes_game_stall_and_lost_control(self):
        from unittest.mock import Mock
        service = TrainingService()
        service.worker = Mock()
        service.worker.is_alive.return_value = True
        service.status['state'] = 'waiting_game'
        service.check_lease(service.last_poll + 9)
        self.assertFalse(service.cancel.is_set())
        service.check_lease(service.last_poll + 36)
        self.assertTrue(service.cancel.is_set())
        self.assertEqual(service.status['reason'], 'control_channel_timeout')
        service.request(dict(command='stop', reason='arena_stopped'))
        self.assertEqual(service.status['reason'], 'control_channel_timeout')
        service.cancel.clear()
        service.status['state'] = 'running'
        service.check_lease(service.last_poll + 9)
        self.assertTrue(service.cancel.is_set())  # 普通失联仍为 8 秒

    def test_pause_and_stop_publish_checkpoint(self):
        from rl_agent.tests.test_boss_env import FakeClient
        from rl_agent.boss_env import BossEnv
        for command, expected in [('pause', 'paused'), ('stop', 'stopped')]:
            entered = threading.Event()
            def make_env(**kwargs):
                env = BossEnv(**kwargs)
                env.client = FakeClient()
                env.connect = lambda: None
                original = env.step
                def step(action):
                    entered.set()
                    env.cancel.wait(5)
                    return original(action)
                env.step = step
                return env
            with tempfile.TemporaryDirectory() as root, patch('rl_agent.boss_env.BossEnv', side_effect=make_env):
                service = TrainingService(root)
                service.request(dict(command='new', steps=128))
                self.assertTrue(entered.wait(15))
                self.assertEqual(service.request(dict(command=command))['state'], 'saving')
                service.worker.join(15)
                self.assertEqual(service.status['state'], expected, service.status)
                self.assertTrue(service.latest().is_file())

    def test_service_real_ppo_save_and_resume_on_simulated_rounds(self):
        from rl_agent.tests.test_boss_env import FakeClient
        from rl_agent.boss_env import BossEnv
        from stable_baselines3 import PPO
        def make_env(**kwargs):
            env = BossEnv(**kwargs)
            env.client = FakeClient()
            env.connect = lambda: None
            return env
        with tempfile.TemporaryDirectory() as root, patch('rl_agent.boss_env.BossEnv', side_effect=make_env):
            service = TrainingService(root)
            for command, expected in [('new', 128), ('resume', 256)]:
                service.request(dict(command=command, steps=128))
                service.worker.join(30)
                self.assertFalse(service.worker.is_alive())
                self.assertEqual(service.status['state'], 'completed', service.status)
                model = PPO.load(service.latest(), device='cpu')
                self.assertEqual(model.num_timesteps, expected)
                self.assertTrue(model.policy.optimizer.state_dict()['state'])

    def test_latest_and_validation(self):
        with tempfile.TemporaryDirectory() as root:
            service = TrainingService(root)
            with self.assertRaisesRegex(ValueError, 'no_saved_model'):
                service.request(dict(command='resume'))
            for steps in (0, True, '256', 10000001):
                with self.assertRaises(ValueError):
                    service.request(dict(command='new', steps=steps))
            path = Path(root) / 'runs/boss-test/last.zip'
            path.parent.mkdir(parents=True)
            path.touch()
            self.assertEqual(service.latest(), path)

    def test_single_worker_pause_and_stop(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        service = TrainingService(temporary.name)
        done = threading.Event()
        with patch.object(service, 'train', side_effect=lambda *args: done.wait(2)):
            service.request(dict(command='new', steps=256))
            with self.assertRaisesRegex(ValueError, 'already_active'):
                service.request(dict(command='new'))
            service.request(dict(command='pause'))
            self.assertTrue(service.cancel.is_set())
            self.assertEqual(service.stop_kind, 'paused')
            service.request(dict(command='stop'))
            self.assertEqual(service.stop_kind, 'paused')  # 保留首个已接受的停止原因
            done.set()
            service.worker.join(2)

    def test_local_protocol_and_duplicate_listener(self):
        with socket.socket() as probe:
            probe.bind(('127.0.0.1', 0))
            port = probe.getsockname()[1]
        service = TrainingService()
        shutdown = threading.Event()
        thread = threading.Thread(target=serve, args=(service, port, shutdown))
        thread.start()
        try:
            for _ in range(50):
                try:
                    client = socket.create_connection(('127.0.0.1', port), .2)
                    break
                except OSError:
                    time.sleep(.02)
            with client:
                client.sendall(b'{"command":"status"}\n')
                result = json.loads(client.makefile('rb').readline())
                self.assertEqual(result['state'], 'idle')
            with self.assertRaises(OSError):
                serve(TrainingService(), port, shutdown)
        finally:
            shutdown.set()
            thread.join(3)


if __name__ == '__main__':
    unittest.main()
