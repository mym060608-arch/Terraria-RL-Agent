"""P04-T03：纯离线预算、恢复完整性与报告回归。"""
from dataclasses import replace
from pathlib import Path
import copy
import json
import random
import tempfile
import unittest
from unittest.mock import patch
import zipfile

import numpy as np
import torch
from stable_baselines3 import PPO
from training.toolkit_config import load
from training.session import run, load_checkpoint, checkpoint_metadata, restore_rng
from training.records import read_jsonl
from evaluation.report import summarize

ROOT = Path(__file__).resolve().parents[2]


class PilotTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        cls.output = Path(cls.temp.name)
        cls.config = replace(load(ROOT / 'training/configs/movement-smoke.json'),
                             backend='synthetic', output_dir=str(cls.output), total_timesteps=32)
        cls.root = run(cls.config)
        cls.path, _ = checkpoint_metadata(cls.root / 'checkpoints/latest.json')

    def test_budget_tiers_and_boundaries(self):
        for name, budget, interval in [('smoke',16,16), ('pilot',256,64), ('extended',4096,256)]:
            c = load(ROOT / f'training/configs/movement-{name}.json')
            self.assertEqual((c.total_timesteps,c.checkpoint_interval,c.n_steps,c.batch_size,c.n_epochs),
                             (budget,interval,16,8,1))
            self.assertEqual((c.device,c.validate().env.num_envs), ('cpu',1))
        for fields in [dict(total_timesteps=17), dict(total_timesteps=0), dict(total_timesteps=True),
                       dict(checkpoint_interval=17), dict(batch_size=32),
                       dict(backend='game',total_timesteps=4112), dict(backend='game',device='auto')]:
            with self.subTest(fields=fields), self.assertRaises(ValueError):
                replace(self.config, **fields).validate()
        exp = copy.deepcopy(self.config.experiment)
        exp['env']['num_envs'] = 2
        with self.assertRaises(ValueError):
            replace(self.config, experiment=exp).validate()

    def test_full_state_and_rng_restore(self):
        before = PPO.load(self.path, device='cpu')
        after = load_checkpoint(self.path, self.config)
        self.assertEqual((after.num_timesteps, after._n_updates), (32,2))
        for key, value in before.policy.state_dict().items():
            torch.testing.assert_close(value, after.policy.state_dict()[key], rtol=0, atol=0)
        first, second = before.policy.optimizer.state_dict(), after.policy.optimizer.state_dict()
        self.assertEqual(first['param_groups'], second['param_groups'])
        for key, state in first['state'].items():
            for field, value in state.items():
                torch.testing.assert_close(value, second['state'][key][field], rtol=0, atol=0)
        restore_rng(self.path)
        expected = (random.random(), np.random.random(), torch.rand(3))
        restore_rng(self.path)
        self.assertEqual(expected[:2], (random.random(), np.random.random()))
        torch.testing.assert_close(expected[2], torch.rand(3), rtol=0, atol=0)

    def test_resume_additional_budget_and_report(self):
        resumed = run(self.config, self.path)
        model = load_checkpoint(resumed / 'checkpoints/latest.json', self.config)
        self.assertEqual((model.num_timesteps,model._n_updates),(64,4))
        report = summarize(resumed)
        self.assertEqual(report['optimized_steps_session'],32)
        self.assertEqual(report['ppo_epochs_session'],2)
        self.assertEqual(report['observed_steps'],32)
        self.assertEqual(sum(report['action_counts'].values()),32)
        self.assertAlmostEqual(sum(report['action_distribution'].values()),1)
        self.assertEqual(report['kind'],'training')

    def test_synthetic_pilot_exact_budget(self):
        config = replace(self.config, total_timesteps=256, checkpoint_interval=64)
        root = run(config)
        model = load_checkpoint(root / 'checkpoints/latest.json', config)
        self.assertEqual((model.num_timesteps, model._n_updates), (256,16))
        report = summarize(root)
        self.assertEqual(report['observed_steps'],256)
        self.assertEqual(report['completed_rollouts_session'],16)

    def altered(self, name, transform):
        path = self.output / name
        with zipfile.ZipFile(self.path) as source, zipfile.ZipFile(path,'w') as dest:
            for item in source.namelist():
                data = transform(item, source.read(item))
                if data is not None:
                    dest.writestr(item,data)
        return path

    def test_corruption_missing_optimizer_rng_and_counters_refused_before_authorization(self):
        def bad_count(name,data):
            if name == 'toolkit.json':
                meta=json.loads(data); meta['timesteps']=16
                return json.dumps(meta)
            return data
        cases = [self.altered('counter.zip',bad_count)]
        for missing in ['policy.optimizer.pth','rng.json','policy.pth']:
            cases.append(self.altered('missing-'+missing+'.zip',lambda name,data: None if name==missing else data))
        bad=self.output/'broken.zip'; bad.write_bytes(b'not a zip'); cases.append(bad)
        cases.append(self.altered('rng-corrupt.zip',lambda name,data: b'{}' if name=='rng.json' else data))
        for path in cases:
            with self.subTest(path=path), patch('training.session.await_authorization') as auth:
                with self.assertRaises(Exception):
                    run(self.config,path)
                auth.assert_not_called()

    def test_seed_and_configuration_mismatch(self):
        exp=copy.deepcopy(self.config.experiment); exp['seed']+=1
        for config in [replace(self.config,experiment=exp),replace(self.config,gamma=0.5)]:
            with patch('training.session.await_authorization') as auth, self.assertRaises(ValueError):
                run(config,self.path)
            auth.assert_not_called()

    def test_optimization_interruption_does_not_publish_partial_model(self):
        original=PPO.train
        def fail(model):
            original(model)
            raise KeyboardInterrupt('injected-during-optimization')
        before=set(self.output.iterdir())
        with patch.object(PPO,'train',fail), self.assertRaises(KeyboardInterrupt):
            run(self.config,self.path)
        root=next(p for p in set(self.output.iterdir())-before if p.is_dir())
        model=load_checkpoint(root/'checkpoints/latest.json',self.config)
        self.assertEqual((model.num_timesteps,model._n_updates),(32,2))
        report=summarize(root)
        self.assertEqual(report['optimized_steps_session'],0)
        self.assertEqual(report['status']['status'],'interrupted')

    def test_legacy_action_counts_are_unknown_and_corrupt_jsonl_fails(self):
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp); (root/'metrics').mkdir()
            path=root/'metrics/episodes.jsonl'
            row=dict(complete=True,reason='goal_reached',truncated=False,reward=1,steps=3,max_progress=1)
            path.write_text(json.dumps(row)+'\n')
            self.assertIsNone(summarize(root)['action_counts'])
            path.write_text(json.dumps(row))
            with self.assertRaisesRegex(ValueError,'JSONL'):
                summarize(root)

    def test_unauthorized_run_has_no_fabricated_episodes(self):
        with tempfile.TemporaryDirectory() as tmp:
            report=summarize(tmp)
            self.assertEqual(report['episodes'],0)
            self.assertIsNone(report['success_rate'])
            self.assertEqual(report['checkpoint']['state'],'absent')

    def test_independent_evaluation_label(self):
        from evaluation.evaluate import evaluate
        root,_=evaluate(self.path,replace(self.config,evaluation_episodes=1))
        report=summarize(root)
        self.assertEqual(report['kind'],'independent_evaluation')
        self.assertIsNone(report['optimized_steps_session'])


if __name__ == '__main__':
    unittest.main()
