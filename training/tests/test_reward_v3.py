import csv
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
from rl_agent.boss_reward import BossRewardV3
from rl_agent.boss_env import BossEnv
from rl_agent.tests.test_boss_env import FakeClient
from training.archives import config
from training.service import TrainingService
from training.train_boss import Episodes


def arena(**values):
    return dict(dict(round=1, phase='running', result='none', damage=0, boss_initial_life=600,
                     boss_max_life=2000, boss_remaining_life=600, player_max_life=100,
                     player_life_lost=0, ticks=12), **values)


class RewardV3Tests(unittest.TestCase):
    def test_components_cap_heal_repeated_read_and_reset(self):
        ledger = BossRewardV3(arena())
        total = 0
        for damage, loss in [(300,20),(300,20),(100,20),(300,20),(900,60)]:
            reward, parts = ledger.step(arena(damage=damage, player_life_lost=loss))
            total += reward
        self.assertAlmostEqual(parts['boss_damage_reward'], 2)
        self.assertAlmostEqual(parts['player_hurt_penalty'], -.6)
        self.assertAlmostEqual(total, 1.4 - .001)
        with self.assertRaises(RuntimeError):
            ledger.step(arena(round=2))
        self.assertEqual(BossRewardV3(arena()).damage, 0)

    def test_terminal_return_bounds_and_last_hit(self):
        for result, expected in [('death',-3),('timeout',-1),('despawn',-1),('victory',9)]:
            ledger = BossRewardV3(arena())
            first, _ = ledger.step(arena(damage=300, player_life_lost=50))
            last, parts = ledger.step(arena(phase='waiting',result=result,damage=600,player_life_lost=100))
            self.assertAlmostEqual(first + last, expected - .0004)
            self.assertAlmostEqual(first + last, parts['episode_reward'])
            with self.assertRaises(RuntimeError):
                ledger.step(arena(phase='waiting',result=result,damage=600))
        for result in ('timeout','despawn'):
            value, _ = BossRewardV3(arena()).step(arena(phase='waiting',result=result,damage=600))
            self.assertLess(value, 0)

    def test_gym_terminal_observation_and_interrupt(self):
        from stable_baselines3.common.vec_env import DummyVecEnv
        for reason in ('timeout','death','victory','despawn'):
            env = BossEnv(reward_version='boss-v3'); env.client = FakeClient(); env.client.result = reason
            vec = DummyVecEnv([lambda: env]); vec.reset()
            _, _, done, infos = vec.step([[0]*5])
            self.assertTrue(done[0])
            self.assertEqual(infos[0]['TimeLimit.truncated'], reason == 'timeout')
            self.assertEqual(infos[0]['terminal_observation'].shape, (12,))
            env.client.status['enabled'] = False
            with self.assertRaises(RuntimeError):
                env.step([0]*5)
            vec.close()

    def test_csv_preserves_both_legacy_headers_and_records_parts(self):
        with tempfile.TemporaryDirectory() as folder:
            folder = Path(folder)
            old = b'round,result,survival_seconds,boss_damage,reward\n'
            (folder/'episodes.csv').write_bytes(old)
            (folder/'episodes-v2.csv').write_text('round,result,survival_seconds,boss_damage,reward,boss_remaining_life\n')
            callback = Episodes(folder/'episodes.csv')
            info = arena(phase='waiting',result='victory',damage=600,boss_remaining_life=0)
            reward, parts = BossRewardV3(arena()).step(info); info.update(parts)
            callback.locals = dict(rewards=[reward],dones=[True],infos=[info])
            callback._on_step(); callback.file.close()
            self.assertEqual((folder/'episodes.csv').read_bytes(), old)
            with (folder/'episodes-stats.csv').open() as stream:
                row = next(csv.DictReader(stream))
            self.assertAlmostEqual(float(row['reward']), sum(float(row[k]) for k in ('boss_damage_reward','player_hurt_penalty','terminal_reward','step_penalty')))
            self.assertEqual(row['boss_initial_life'], '600')

    def test_hp_branch_copy_resume_and_legacy(self):
        with tempfile.TemporaryDirectory() as root, patch('threading.Thread.start'):
            service = TrainingService(root)
            origin = service.request(dict(command='new',boss_initial_hp_percent=30))['archive_id']
            path = service.archives.path(origin)
            (path/'last.zip').write_bytes(b'checkpoint')
            before = (path/'archive.json').read_bytes()
            with patch.object(service.archives,'inspect',return_value=(128,'',config()['ppo'])):
                for percent in (60,100):
                    branch = service.request(dict(command='branch',archive_id=origin,boss_initial_hp_percent=percent))
                    self.assertEqual(branch['config']['boss_initial_hp_percent'], percent)
                    branch_path = service.archives.path(branch['archive_id'])
                    self.assertEqual((branch_path/'last.zip').read_bytes(), b'checkpoint')
                    self.assertEqual(branch['target_steps'], 10128)
                    self.assertEqual((path/'archive.json').read_bytes(), before)
                with self.assertRaisesRegex(ValueError,'health_change'):
                    service.request(dict(command='resume',archive_id=origin,boss_initial_hp_percent=60))
                self.assertEqual(service.request(dict(command='resume',archive_id=origin))['config']['boss_initial_hp_percent'],30)
                data = service.archives.read(path); del data['config']['boss_initial_hp_percent']
                data['config']['reward_version']='boss-v2'; service.archives.write(data)
                loaded = service.archives.read(path)['config']
                self.assertEqual((loaded['boss_initial_hp_percent'],loaded['reward_version']),(100,'boss-v2'))
        for value in (0,101,True,30.5,'30'):
            with self.assertRaises(ValueError): config(boss_initial_hp_percent=value)
