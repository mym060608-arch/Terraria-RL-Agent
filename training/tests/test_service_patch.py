import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

from training.archives import Archives, config, directory_label, atomic_json
from training.service import TrainingService
from training.service_control import stop_service


class PatchTests(unittest.TestCase):
    def test_windows_names(self):
        for raw in ['CON', 'nul.txt', 'COM1', 'LPT9.log', 'COM¹', '...   ', '<>:"/\\|?*', '中文 abc-123_（测试）', '长'*80, '😀'*80, '尾部.  ', 'x\x00y']:
            label = directory_label(raw)
            self.assertTrue(label)
            self.assertFalse(any(c in label for c in '<>:"/\\|?*'))
            self.assertEqual(label, label.rstrip('. '))
            self.assertLessEqual(len(label.encode('utf-16-le')), 98)
        self.assertEqual(directory_label('史莱姆王-火枪训练'), '史莱姆王-火枪训练')
        self.assertEqual(directory_label('CON'), '_CON')
        self.assertEqual(directory_label('nul.txt'), '_nul.txt')

    def test_invalid_display_characters_create_safe_real_directories(self):
        with tempfile.TemporaryDirectory() as root:
            catalog = Archives(root)
            for name in ['CON', 'A<B>:C/D\\E|F?G*', '尾部.  ', 'x\x00y']:
                item = catalog.create(name, config())
                path = catalog.path(item['id'])
                self.assertTrue(path.is_dir())
                self.assertFalse(any(c in path.name for c in '<>:"/\\|?*'))
                self.assertEqual(catalog.read(path)['id'], item['id'])

    def test_legacy_ids_and_duplicate_ids_fail_closed(self):
        with tempfile.TemporaryDirectory() as root:
            catalog = Archives(root)
            names = ['boss-'+'a'*32, 'boss-20261118-120000-001']
            for name in names:
                path = Path(root)/'runs'/name
                path.mkdir(parents=True)
                self.assertEqual(catalog.path(name), path)
                item = catalog.read(path)
                catalog.write(item)
                self.assertEqual(catalog.path(name), path)
            item = catalog.create('中文', config())
            old_path = catalog.path(item['id'])
            item['name'] = '重命名'
            catalog.write(item)
            self.assertEqual(Archives(root).path(item['id']), old_path)
            other = Path(root)/'runs/boss-duplicate'
            other.mkdir()
            atomic_json(other/'archive.json', item)
            with self.assertRaisesRegex(ValueError, 'duplicate_archive_id'):
                catalog.path(item['id'])

    def test_idle_and_archive_listing_never_import_training_stack(self):
        code = r'''import sys, tempfile, zipfile, json
from training.service import TrainingService
from training.archives import config
with tempfile.TemporaryDirectory() as root:
    service = TrainingService(root)
    item = service.archives.create('中文模型', config())
    with zipfile.ZipFile(service.archives.path(item['id'])/'last.zip', 'w') as z:
        z.writestr('policy.pth', b'placeholder')
        z.writestr('policy.optimizer.pth', b'placeholder')
        z.writestr('data', json.dumps(dict(num_timesteps=123)))
    for _ in range(3):
        assert service.request(dict(command='status'))['state'] == 'idle'
        rows = service.request(dict(command='archives'))['archives']
        assert rows[0]['model_steps'] == 123
        assert rows[0]['validation'] == 'summary'
    assert service.worker is None
    assert not any(k in sys.modules for k in ('torch', 'stable_baselines3', 'numpy', 'gymnasium'))
'''
        subprocess.run([sys.executable, '-X', 'utf8', '-c', code], check=True, timeout=15)

    def test_completed_training_releases_model_and_environment(self):
        import gc
        import weakref
        from stable_baselines3 import PPO
        from training.tests.test_archives import fake_env
        model_refs, env_refs = [], []
        def construct(*args, **kwargs):
            model = PPO(*args, **kwargs)
            model_refs.append(weakref.ref(model))
            return model
        def environment(**kwargs):
            env = fake_env(**kwargs)
            env_refs.append(weakref.ref(env))
            return env
        with tempfile.TemporaryDirectory() as root:
            service = TrainingService(root)
            with patch('stable_baselines3.PPO', new=construct), patch('rl_agent.boss_env.BossEnv', new=environment):
                service.request(dict(command='new', steps=128, name='资源释放测试'))
                service.worker.join(30)
            self.assertFalse(service.worker.is_alive())
            self.assertEqual(service.status['state'], 'completed', service.status)
            gc.collect()
            self.assertTrue(model_refs and env_refs)
            self.assertTrue(all(ref() is None for ref in model_refs + env_refs))

    def test_shutdown_does_not_interrupt_saving_or_allow_new_training(self):
        with tempfile.TemporaryDirectory() as root:
            service = TrainingService(root)
            service.worker = Mock()
            service.worker.is_alive.return_value = True
            with self.assertRaisesRegex(ValueError, 'stop_and_save'):
                service.request(dict(command='shutdown'))
            self.assertFalse(service.shutdown_requested.is_set())
            service.worker.is_alive.return_value = False
            service.request(dict(command='shutdown'))
            with self.assertRaisesRegex(ValueError, 'shutting_down'):
                service.request(dict(command='new'))
            self.assertFalse((Path(root)/'runs').exists())
            restarted = TrainingService(root)
            self.assertEqual(restarted.status['state'], 'idle')
            self.assertIsNone(restarted.worker)

    def test_control_refuses_legacy_and_save_failure(self):
        from training.service_control import ROOT
        with patch('training.service_control.request', return_value=dict(state='idle')) as call:
            with self.assertRaisesRegex(RuntimeError, '旧服务'):
                stop_service()
            self.assertEqual(call.call_count, 1)
        status = dict(state='error', service_version=2, service_root=str(ROOT), error='save_failed: disk')
        with patch('training.service_control.request', return_value=status) as call:
            with self.assertRaisesRegex(RuntimeError, '保存失败'):
                stop_service()
            self.assertNotIn('shutdown', [c.args[0] for c in call.call_args_list])

    def test_control_stops_before_shutdown(self):
        from training.service_control import ROOT
        status = dict(state='stopped', service_version=2, service_root=str(ROOT), error='')
        with patch('training.service_control.request', return_value=status) as call:
            stop_service()
            self.assertEqual([c.args[0] for c in call.call_args_list], ['status', 'stop', 'status', 'shutdown'])
