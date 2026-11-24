import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from training.archives import Archives, config, atomic_json, now
from training.service import TrainingService
from rl_agent.boss_env import BossEnv
from rl_agent.tests.test_boss_env import FakeClient


def fake_env(**kwargs):
    env = BossEnv(**kwargs)
    env.client = FakeClient()
    env.connect = lambda: None
    return env


class ArchiveTests(unittest.TestCase):
    def test_environment_persistence_branch_resume_and_legacy(self):
        with tempfile.TemporaryDirectory() as root, patch('threading.Thread.start'):
            service = TrainingService(root)
            for tod in ("day", "night"):
                for weather in ("clear", "rain"):
                    result = service.request(dict(command="new", time_of_day=tod, weather=weather))
                    identity = result['archive_id']
                    path = service.archives.path(identity)
                    self.assertEqual(service.archives.read(path)['config']['time_of_day'], tod)
                    self.assertEqual(service.archives.read(path)['config']['weather'], weather)
            (path/'last.zip').write_bytes(b'test checkpoint never deserialized')
            before = {p.name: p.read_bytes() for p in path.iterdir() if p.is_file()}
            with patch.object(service.archives, 'inspect', return_value=(12, '', config()['ppo'])):
                inherited = service.request(dict(command="branch", archive_id=identity))
                self.assertEqual(inherited['config']['weather'], 'rain')
                changed = service.request(dict(command="branch", archive_id=identity, time_of_day="day", weather="clear"))
                self.assertEqual(changed['config']['time_of_day'], 'day')
                self.assertEqual(changed['config']['weather'], 'clear')
                self.assertEqual(before, {p.name:p.read_bytes() for p in path.iterdir() if p.is_file()})
                resumed = service.request(dict(command="resume", archive_id=identity))
                self.assertEqual((resumed['config']['time_of_day'], resumed['config']['weather']), ('night','rain'))
                with self.assertRaisesRegex(ValueError, 'environment_change_requires_new_branch'):
                    service.request(dict(command="resume", archive_id=identity, weather="clear"))
                old = service.archives.read(path)
                del old['config']['time_of_day']; del old['config']['weather']; del old['config']['boss_id']
                service.archives.write(old)
                resumed = service.request(dict(command="resume", archive_id=identity))
                self.assertEqual((resumed['config']['time_of_day'],resumed['config']['weather'],resumed['config']['boss_id']),('day','clear','king_slime'))
            for values in ({'time_of_day':'dawn'}, {'weather':'storm'}):
                with self.assertRaisesRegex(ValueError, 'invalid_training_environment'):
                    service.request(dict(command="new", **values))


    def test_reward_version_branch_isolation_and_resume(self):
        with tempfile.TemporaryDirectory() as root, patch('rl_agent.boss_env.BossEnv', side_effect=fake_env):
            service = TrainingService(root)
            def run(command, **settings):
                result = service.request(dict(command=command, steps=2, **settings))
                service.worker.join(30)
                self.assertEqual(service.status['state'], 'completed', service.status)
                return result['archive_id']
            origin = run('new', reward_version='boss-v1')
            path = service.archives.path(origin)
            hashes = lambda: {str(p.relative_to(path)): hashlib.sha256(p.read_bytes()).hexdigest()
                              for p in path.rglob('*') if p.is_file()}
            before = hashes()
            with self.assertRaisesRegex(ValueError, 'reward_change_requires_new_branch'):
                service.request(dict(command='resume', archive_id=origin, steps=2, reward_version='boss-v2'))
            with self.assertRaisesRegex(ValueError, 'incompatible_reward_version'):
                service.request(dict(command='branch', archive_id=origin, steps=2, reward_version='boss-v99'))
            branch = run('branch', archive_id=origin, reward_version='boss-v2')
            self.assertEqual(hashes(), before)
            self.assertEqual(service.archives.detail(branch)['config']['reward_params']['despawn'], -2)
            run('resume', archive_id=branch)
            self.assertEqual(service.status['config']['reward_version'], 'boss-v2')
            run('resume', archive_id=origin)
            self.assertEqual(service.status['config']['reward_version'], 'boss-v1')
            legacy = Path(root)/'runs'/'boss-legacy'
            legacy.mkdir()
            self.assertEqual(service.archives.read(legacy)['config']['reward_version'], 'boss-v1')
            fresh = run('new')
            self.assertEqual(service.archives.detail(fresh)['config']['reward_version'], 'boss-v3')

    def test_real_ppo_isolation_resume_branch_and_restart(self):
        from stable_baselines3 import PPO
        with tempfile.TemporaryDirectory() as root, patch('rl_agent.boss_env.BossEnv', side_effect=fake_env):
            service = TrainingService(root)
            def run(command, **kwargs):
                result = service.request(dict(command=command, steps=128, **kwargs))
                service.worker.join(30)
                self.assertFalse(service.worker.is_alive())
                self.assertEqual(service.status['state'], 'completed', service.status)
                return result['archive_id']
            first = run('new', name='史莱姆王-火枪训练', seconds=10, loadout_id='undertaker')
            second = run('new', name='史莱姆王-火枪训练')
            self.assertNotEqual(first, second)
            first_path = service.archives.path(first)
            self.assertEqual(first_path.name, f'{first}-史莱姆王-火枪训练')
            self.assertNotEqual(first_path.name, first)
            before = (first_path / 'episodes.csv').read_bytes()
            run('resume', archive_id=first, seconds=60, loadout_id='musket')
            detail = service.archives.detail(first)
            self.assertEqual(detail['config']['seconds'], 10)
            self.assertEqual(detail['config']['loadout_id'], 'undertaker')
            self.assertEqual(detail['model_steps'], 256)
            self.assertEqual(service.status['steps'], 128)
            self.assertTrue((first_path / 'episodes.csv').read_bytes().startswith(before))
            hashes = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in first_path.iterdir() if p.is_file()}
            branch = run('branch', archive_id=first, name='中文分支')
            self.assertEqual(hashes, {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in first_path.iterdir() if p.is_file()})
            detail = service.archives.detail(branch)
            self.assertEqual((detail['model_steps'], detail['inherited_steps'], detail['added_steps']), (384, 256, 128))
            self.assertTrue(PPO.load(service.archives.path(branch)/'last.zip').policy.optimizer.state_dict()['state'])
            service = TrainingService(root)
            run('resume', archive_id=second)
            self.assertEqual(service.archives.detail(second)['model_steps'], 256)
            service.request(dict(command='rename', archive_id=first, name='renamed'))
            service.request(dict(command='favorite', archive_id=first))
            self.assertEqual(service.archives.path(first), first_path)
            self.assertEqual(service.archives.path(branch).name, f'{branch}-中文分支')
            self.assertEqual(len(service.request(dict(command='archives'))['archives']), 3)
            self.assertTrue(service.archives.detail(first)['favorite'])
            self.assertEqual(service.archives.detail(first)['name'], 'renamed')

    def test_named_branch_from_specific_checkpoint_exact_additional_budget(self):
        from stable_baselines3 import PPO
        with tempfile.TemporaryDirectory() as root, patch('rl_agent.boss_env.BossEnv', side_effect=fake_env):
            service = TrainingService(root)
            def run(command, **settings):
                result = service.request(dict(command=command, **settings))
                service.worker.join(30)
                self.assertEqual(service.status['state'], 'completed', service.status)
                return result['archive_id']
            origin = run('new', steps=128, boss_initial_hp_percent=30)
            run('resume', steps=1, archive_id=origin)
            source = service.archives.path(origin)
            self.assertEqual(PPO.load(source/'last.zip').num_timesteps, 129)
            key = 'checkpoints/ppo_128_steps.zip'
            def hashes():
                return {p.relative_to(source): hashlib.sha256(p.read_bytes()).hexdigest()
                        for p in source.rglob('*') if p.is_file()}
            before = hashes()
            for invalid in ('../last.zip', 'checkpoints/absent.zip', str(source/'last.zip')):
                with self.assertRaisesRegex(ValueError, 'checkpoint_not_found'):
                    service.request(dict(command='branch', archive_id=origin, checkpoint=invalid, steps=1))
            choices = service.request(dict(command='archives'))['archives'][0]['checkpoints']
            self.assertEqual(next(c['steps'] for c in choices if c['key'] == key), 128)
            branch = run('branch', steps=131, archive_id=origin, checkpoint=key, name='指定检查点分支', boss_initial_hp_percent=60)
            detail = service.archives.detail(branch)
            self.assertEqual((detail['source']['checkpoint'], detail['inherited_steps']), (key, 128))
            self.assertEqual(detail['config']['boss_initial_hp_percent'], 60)
            self.assertEqual(service.archives.detail(origin)['config']['boss_initial_hp_percent'], 30)
            self.assertEqual((detail['requested_steps'], detail['target_steps'], detail['model_steps']), (131, 259, 259))
            self.assertEqual(PPO.load(service.archives.path(branch)/'last.zip').n_steps, 128)
            self.assertEqual(hashes(), before)

    def test_timestamp_identity_format_and_same_millisecond_suffix(self):
        from datetime import datetime
        with tempfile.TemporaryDirectory() as root:
            catalog = Archives(root)
            moment = datetime(2026, 11, 18, 12, 0, 0, 123000)
            first = catalog.create('同名训练', config(), moment=moment)
            second = catalog.create('同名训练', config(), moment=moment)
            self.assertRegex(first['id'], r'^boss-20261118-120000-123$')
            self.assertEqual(second['id'], first['id'] + '-1')
            self.assertEqual(catalog.path(first['id']).name, first['id'] + '-同名训练')
            self.assertEqual(catalog.path(second['id']).name, second['id'] + '-同名训练')
            self.assertEqual(len(catalog.listing()), 2)
            item = catalog.read(catalog.path(second['id']))
            item['name'] = '改名后'
            catalog.write(item)
            self.assertEqual(catalog.path(second['id']).name, second['id'] + '-同名训练')
            self.assertEqual(catalog.read(catalog.path(second['id']))['name'], '改名后')

    def test_legacy_uuid_archive_keeps_identity_across_rename_favorite_and_branch(self):
        from stable_baselines3 import PPO
        with tempfile.TemporaryDirectory() as root:
            service = TrainingService(root)
            identity = 'boss-' + 'a' * 32
            path = Path(root) / 'runs' / ('boss-旧UUID档案__' + 'a' * 32)
            path.mkdir(parents=True)
            cfg = config()
            atomic_json(path / 'config.json', cfg)
            atomic_json(path / 'archive.json', dict(id=identity, name='旧UUID档案', favorite=False,
                         created_at=now(), last_trained=None, state='paused', config=cfg,
                         inherited_steps=0, source=None))
            PPO('MlpPolicy', BossEnv(), n_steps=128, batch_size=64).save(path / 'last.zip')
            self.assertEqual(service.archives.path(identity), path)
            self.assertTrue(service.archives.detail(identity)['compatible'])
            service.request(dict(command='rename', archive_id=identity, name='旧档案改名'))
            service.request(dict(command='favorite', archive_id=identity))
            self.assertEqual(service.archives.path(identity), path)
            self.assertEqual(service.archives.read(path)['name'], '旧档案改名')
            self.assertTrue(service.archives.read(path)['favorite'])
            with patch('rl_agent.boss_env.BossEnv', side_effect=fake_env):
                response = service.request(dict(command='branch', archive_id=identity, steps=128))
                service.worker.join(30)
                self.assertEqual(service.status['state'], 'completed', service.status)
            self.assertNotEqual(response['archive_id'], identity)
            self.assertEqual(service.archives.path(identity), path)
            # 续训同样按稳定 ID 找到原目录，并在原目录更新模型。
            with patch('rl_agent.boss_env.BossEnv', side_effect=fake_env):
                service.request(dict(command='resume', archive_id=identity, steps=128))
                service.worker.join(30)
                self.assertEqual(service.status['state'], 'completed', service.status)
            self.assertEqual(service.archives.path(identity), path)
            self.assertEqual(service.archives.detail(identity)['model_steps'], 128)

    def test_legacy_and_incompatible(self):
        from stable_baselines3 import PPO
        with tempfile.TemporaryDirectory() as root:
            service = TrainingService(root)
            path = Path(root)/'runs/boss-old'
            path.mkdir(parents=True)
            atomic_json(path/'config.json', dict(seconds=20, action_ticks=12, seed=42))
            PPO('MlpPolicy', BossEnv(), n_steps=128, batch_size=64).save(path/'last.zip')
            original = (path/'last.zip').read_bytes()
            self.assertTrue(service.archives.detail(path.name)['compatible'])
            self.assertEqual(service.archives.detail(path.name)['config']['ppo']['n_epochs'], 10)
            self.assertFalse((path/'archive.json').exists())
            self.assertEqual((path/'last.zip').read_bytes(), original)
            self.assertIsNone(service.archives.detail(path.name)['stats']['win_rate'])
            source_hashes = {p.name: p.read_bytes() for p in path.iterdir()}
            with patch('rl_agent.boss_env.BossEnv', side_effect=fake_env):
                response = service.request(dict(command='branch', archive_id=path.name, steps=128))
                service.worker.join(30)
                self.assertEqual(service.status['state'], 'completed', service.status)
                self.assertNotEqual(response['archive_id'], path.name)
            self.assertEqual(source_hashes, {p.name: p.read_bytes() for p in path.iterdir()})
            item = service.archives.read(path)
            item['config']['action_version'] = 'unknown'
            service.archives.write(item)
            with self.assertRaisesRegex(ValueError, 'incompatible_action_version'):
                service.request(dict(command='resume', archive_id=path.name))
            with self.assertRaises(ValueError):
                service.archives.path('../boss-old')
            self.assertFalse(service.archives.detail(path.name)['compatible'])

    def test_wrong_spaces_and_missing_optimizer_are_rejected(self):
        import gymnasium as gym
        import zipfile
        from stable_baselines3 import PPO
        with tempfile.TemporaryDirectory() as root:
            service = TrainingService(root)
            item = service.archives.create('bad', config())
            path = service.archives.path(item['id'])/'last.zip'
            env = gym.make('CartPole-v1')
            PPO('MlpPolicy', env, n_steps=8, batch_size=8).save(path)
            env.close()
            with self.assertRaisesRegex(ValueError, 'incompatible_observation_or_action_space'):
                service.request(dict(command='branch', archive_id=item['id']))
            with zipfile.ZipFile(path, 'w') as archive:
                archive.writestr('data', '{}')
            with self.assertRaisesRegex(ValueError, 'missing_policy_or_optimizer'):
                service.request(dict(command='resume', archive_id=item['id']))

    def test_stats_only_completed_and_recent_window(self):
        with tempfile.TemporaryDirectory() as root:
            catalog = Archives(root)
            item = catalog.create('same', config())
            path = catalog.path(item['id'])/'episodes.csv'
            path.write_text('round,result,reward,boss_remaining_life\n' +
                            '1,victory,1,0\n'*5 + '2,timeout,-1,100\n'*100 + '3,stopped,8,90\n4,death,', encoding='utf-8')
            stats = catalog.stats(path.parent)
            self.assertEqual(stats['episodes'], 105)
            self.assertEqual(stats['wins'], 5)
            self.assertEqual(stats['recent_win_rate'], 0)
            self.assertEqual(stats['recent_reward'], -1)
            self.assertAlmostEqual(stats['boss_remaining_life'], 10000/105)

    def test_old_csv_is_preserved_and_new_life_samples_recorded(self):
        from training.train_boss import Episodes
        with tempfile.TemporaryDirectory() as root:
            path = Path(root)/"episodes.csv"
            path.write_text("round,result,survival_seconds,boss_damage,reward\n1,victory,1,100,1\n", encoding="utf-8")
            old = path.read_bytes()
            callback = Episodes(path)
            callback.locals = dict(rewards=[-1.0], dones=[True], infos=[dict(round=2, result="timeout", ticks=60, damage=20, boss_remaining_life=80)])
            callback._on_step()
            callback.file.close()
            self.assertEqual(path.read_bytes(), old)
            stats = Archives(root).stats(Path(root))
            self.assertEqual(stats["episodes"], 2)
            self.assertEqual(stats["win_rate"], 0.5)
            self.assertEqual(stats["boss_remaining_life"], 80)

    def test_atomic_metadata_failure_preserves_old(self):
        with tempfile.TemporaryDirectory() as root:
            catalog = Archives(root)
            item = catalog.create('original', config())
            item['name'] = 'new'
            with patch('training.archives.os.replace', side_effect=OSError('injected')):
                with self.assertRaises(OSError):
                    catalog.write(item)
            self.assertEqual(catalog.read(catalog.path(item['id']))['name'], 'original')


if __name__ == '__main__':
    unittest.main()
