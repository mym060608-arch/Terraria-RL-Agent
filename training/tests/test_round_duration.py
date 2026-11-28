import hashlib
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
from training.archives import config
from training.service import TrainingService
from training.service_lifecycle import PROTOCOL_VERSION
from training.tests.test_archives import fake_env

class DurationTests(unittest.TestCase):
    def test_range_and_commands(self):
        with tempfile.TemporaryDirectory() as root, patch('threading.Thread.start'):
            service=TrainingService(root)
            source=service.archives.create('source',config(seconds=20))
            path=service.archives.path(source['id']);(path/'last.zip').write_bytes(b'fake')
            with patch.object(service.archives,'inspect',return_value=(123,'',config()['ppo'])):
                for command in ('branch','evaluate'):
                    inherited=service.request(dict(command=command,archive_id=source['id'],client_version=PROTOCOL_VERSION))
                    self.assertEqual(inherited['config']['seconds'],20)
                for seconds in (10,45,600):
                    for command in ('new','branch','evaluate'):
                        result=service.request(dict(command=command,archive_id=source['id'],client_version=PROTOCOL_VERSION,seconds=seconds))
                        self.assertEqual(result['config']['seconds'],seconds)
                for seconds in (9,601,True,45.5,'45'):
                    for command in ('new','branch','evaluate'):
                        with self.assertRaisesRegex(ValueError,'invalid_round_seconds'):
                            service.request(dict(command=command,archive_id=source['id'],client_version=PROTOCOL_VERSION,seconds=seconds))
                self.assertEqual(service.request(dict(command='resume',archive_id=source['id'],seconds=60))['config']['seconds'],20)
            self.assertEqual(service.archives.read(path)['config']['seconds'],20)

    def test_real_model_branch_resume_evaluation_isolation(self):
        from stable_baselines3 import PPO
        with tempfile.TemporaryDirectory() as root, patch('rl_agent.boss_env.BossEnv',side_effect=fake_env):
            service=TrainingService(root)
            def train(command,**values):
                response=service.request(dict(command=command,steps=2,**values));service.worker.join(30)
                self.assertFalse(service.worker.is_alive());self.assertEqual(service.status['state'],'completed',service.status)
                return response
            origin=train('new',name='20秒来源',seconds=20,boss_initial_hp_percent=30)
            source=service.archives.path(origin['archive_id'])
            def hashes(path):return {str(p.relative_to(path)):hashlib.sha256(p.read_bytes()).hexdigest() for p in path.rglob('*') if p.is_file()}
            before=hashes(source)
            with patch('threading.Thread.start'):
                branch=service.request(dict(command='branch',archive_id=origin['archive_id'],seconds=45,boss_initial_hp_percent=60))
            target=service.archives.path(branch['archive_id'])
            self.assertEqual((target/'last.zip').read_bytes(),(source/'last.zip').read_bytes())
            model=PPO.load(target/'last.zip',device='cpu')
            self.assertEqual(model.num_timesteps,2);self.assertTrue(model.policy.optimizer.state_dict()['state'])
            self.assertEqual(service.archives.read(target)['inherited_steps'],2)
            self.assertEqual(service.archives.read(target)['config']['seconds'],45)
            for key in ('ppo','reward_version','observation_version','action_version'):
                self.assertEqual(branch['config'][key],origin['config'][key])
            # 重建服务模拟重启；续训请求中的旧新建页值不能覆盖分支时限。
            service=TrainingService(root)
            resumed=train('resume',archive_id=branch['archive_id'],seconds=20)
            self.assertEqual(resumed['config']['seconds'],45)
            self.assertEqual(service.status['model_steps'],4)
            model_bytes=(target/'last.zip').read_bytes()
            for extra in ({},{'seconds':75}):
                with patch.object(PPO,'learn',side_effect=AssertionError('evaluation called learn')),patch.object(PPO,'save',side_effect=AssertionError('evaluation called save')):
                    response=service.request(dict(command='evaluate',client_version=PROTOCOL_VERSION,archive_id=branch['archive_id'],evaluation_episodes=2,**extra))
                    service.worker.join(30)
                self.assertEqual(service.status['state'],'completed',service.status)
                self.assertEqual(response['config']['seconds'],extra.get('seconds',45))
                self.assertEqual(service.status['model_steps'],4)
            records=[json.loads(p.read_text(encoding='utf-8')) for p in (target/'evaluations').glob('*/evaluation.json')]
            self.assertEqual(sorted(r['config']['seconds'] for r in records),[45,75])
            self.assertEqual((target/'last.zip').read_bytes(),model_bytes)
            self.assertEqual(service.archives.read(target)['config']['seconds'],45)
            self.assertEqual(hashes(source),before)

if __name__=='__main__':unittest.main()
