import csv
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch, Mock
from evaluation.boss_statistics import Statistics, normalize, read_rows, chart
from evaluation.boss_export import export
from training.service import TrainingService
from training.service_lifecycle import PROTOCOL_VERSION
from training.archives import config

class AnalyticsTests(unittest.TestCase):
    def row(self, **kw):
        return normalize(dict(dict(result='timeout',reward=-2,model_steps=10,survival_seconds=20,boss_damage=50,boss_initial_life=100,player_life_lost=10,player_max_life=100),**kw))

    def test_windows_missing_and_bounds(self):
        stats=Statistics();self.assertIsNone(stats.summary()['win_rate'])
        stats.add(self.row(result='victory',reward=4));stats.add(self.row())
        s=stats.summary();self.assertEqual(s['win_rate'],.5);self.assertEqual(s['recent_10']['reward'],dict(value=1,n=2))
        self.assertEqual(s['kill_seconds'],dict(value=20,n=1));self.assertEqual(s['player_ratio']['value'],.1)
        for i in range(1000):stats.add(self.row())
        self.assertEqual(len(stats.points),400);self.assertEqual(stats.summary()['recent_100']['reward']['n'],100)
        self.assertEqual(stats.summary()['episodes'],1002)
        self.assertIsNone(normalize(dict(result='user_stop',reward=1)))

    def test_live_training_round_axis_preserves_historical_steps(self):
        rows=[self.row(model_steps=step) for step in (93,186,245,323)]
        stats=Statistics(rows)
        self.assertEqual([p['steps'] for p in stats.points],[1,2,3,4])
        self.assertEqual([p['model_steps'] for p in stats.points],[93,186,245,323])
        self.assertEqual([p['steps'] for p in chart(rows)['points']],[93,186,245,323])
        for i in range(400):stats.add(self.row(model_steps=400+i))
        self.assertEqual(len(stats.points),400)
        self.assertEqual(stats.points[0]['steps'],5)
        self.assertEqual(stats.points[-1]['steps'],404)

    def test_legacy_cross_file_and_session_identity(self):
        with tempfile.TemporaryDirectory() as root:
            path=Path(root)
            old='round,result,survival_seconds,boss_damage,reward\n1,timeout,10,30,-2\n'
            (path/'episodes.csv').write_text(old,encoding='utf-8');(path/'episodes-v2.csv').write_text(old,encoding='utf-8')
            (path/'episodes-v3.csv').write_text('episode_id,round,result,reward,boss_initial_life,boss_damage\na,1,victory,3,100,100\nb,1,death,-3,100,10\n',encoding='utf-8')
            (path/'episodes-stats.csv').write_text('episode_id,round,result,reward,model_steps\na,1,victory,3,100\nc,1,timeout,-2,200\n',encoding='utf-8')
            rows=list(read_rows(path));self.assertEqual(len(rows),4)
            self.assertIsNone(rows[0]['model_steps']);self.assertIsNone(rows[0]['player_ratio'])
            self.assertEqual(chart(rows)['missing_steps'],3)
            self.assertEqual(Statistics(read_rows(path/'branch')).summary()['episodes'],None)

    def test_chart_and_export(self):
        rows=[self.row(model_steps=i,reward=-i) for i in range(1200)]
        graph=chart(rows,window=100);self.assertEqual(len(graph['points']),400)
        self.assertAlmostEqual(graph['points'][-1]['reward'],-1149.5)
        with tempfile.TemporaryDirectory() as root:
            png=Path(export(root,'测试档案',rows,'reward',10,'png'))
            from PIL import Image
            with Image.open(png) as image:self.assertEqual(image.size,(1600,900))
            csv_path=Path(export(root,'测试档案',rows,'reward',10,'csv'))
            with csv_path.open(encoding='utf-8-sig',newline='') as stream:self.assertEqual(len(list(csv.DictReader(stream))),1200)

    def test_evaluation_preserves_source_model_and_metadata(self):
        from stable_baselines3 import PPO
        from rl_agent.boss_env import BossEnv
        from training.tests.test_archives import fake_env
        with tempfile.TemporaryDirectory() as root:
            service=TrainingService(root);archive=service.archives.create('来源',config());path=service.archives.path(archive['id'])
            env=BossEnv();model=PPO('MlpPolicy',env,device='cpu',n_steps=8,batch_size=8);model.num_timesteps=123;model.save(path/'last.zip');env.close()
            before={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in path.iterdir() if p.is_file()}
            with patch('rl_agent.boss_env.BossEnv',side_effect=fake_env), patch.object(PPO,'learn',side_effect=AssertionError('learn called')), patch.object(PPO,'save',side_effect=AssertionError('save called')):
                service.request(dict(command='evaluate',client_version=PROTOCOL_VERSION,archive_id=archive['id'],evaluation_episodes=3))
                service.worker.join(20)
            self.assertFalse(service.worker.is_alive());self.assertEqual(service.status['state'],'completed',service.status)
            self.assertEqual(service.status['steps'],0);self.assertEqual(service.status['model_steps'],123)
            self.assertEqual(service.status['statistics']['episodes'],3)
            response=json.loads(json.dumps(service.request(dict(command='status'))))
            self.assertEqual([p['steps'] for p in response.get('trend',[])],[1,2,3])
            self.assertEqual(before,{p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in path.iterdir() if p.is_file()})
            result=service.request(dict(command='statistics',archive_id=archive['id']))['analytics']
            self.assertEqual(result['summary']['episodes'],None);self.assertEqual(len(result['evaluations']),1)
            service.worker=Mock();service.worker.is_alive.return_value=True
            with self.assertRaisesRegex(ValueError,'environment_busy'):service.request(dict(command='evaluate',archive_id=archive['id']))

    def test_evaluation_interrupt_and_write_failure_publish_terminal_status(self):
        from evaluation.boss_evaluate import run
        for mode in ('stop','disconnect','disk'):
            with self.subTest(mode=mode), tempfile.TemporaryDirectory() as root:
                service=TrainingService(root);service.active_archive='source';service.evaluation_checkpoint='last.zip'
                folder=Path(root)/'evaluation';folder.mkdir();checkpoint=Path(root)/'last.zip';checkpoint.write_bytes(b'unchanged')
                env=Mock();env.reset.side_effect=InterruptedError('user_stop') if mode=='stop' else RuntimeError('disconnected')
                model=Mock();model.num_timesteps=123
                with patch('stable_baselines3.PPO.load',return_value=model),patch('rl_agent.boss_env.BossEnv',return_value=env):
                    if mode=='disk':
                        with patch('evaluation.boss_evaluate.atomic_json',side_effect=OSError('disk full')):
                            run(service,checkpoint,config(),20,True,folder)
                    else: run(service,checkpoint,config(),20,True,folder)
                self.assertEqual(service.status['state'],'stopped' if mode=='stop' else 'error')
                self.assertEqual(checkpoint.read_bytes(),b'unchanged');model.learn.assert_not_called();model.save.assert_not_called()
                if mode!='disk':
                    record=json.loads((folder/'evaluation.json').read_text(encoding='utf-8'))
                    self.assertIsNone(record['statistics']['episodes']);self.assertIsNone(record['statistics']['win_rate'])
                    env.close.assert_called_once()

    def test_evaluation_chart_uses_ordinals_without_changing_model_steps(self):
        rows=[self.row(model_steps=1035) for _ in range(13)]
        data=chart(rows,evaluation=True)
        self.assertEqual([p['steps'] for p in data['points']],list(range(1,14)))
        self.assertEqual(data['axis'],'episode')
        self.assertEqual([r['model_steps'] for r in rows],[1035]*13)
        self.assertEqual(chart(rows)['points'][-1]['steps'],1035)

    def test_training_target_completion_survives_arena_cleanup_notification(self):
        from training.tests.test_archives import fake_env
        with tempfile.TemporaryDirectory() as root:
            service=TrainingService(root)
            def make_env(**kwargs):
                env=fake_env(**kwargs);close=env.close
                def notify_close():
                    # 游戏因连接关闭撤销竞技场授权，恰好此时上报停止。
                    service.request(dict(command='stop',reason='arena_authorization_or_world_changed'))
                    service.check_lease(service.last_poll+60)
                    close()
                env.close=notify_close
                return env
            with patch('rl_agent.boss_env.BossEnv',side_effect=make_env):
                service.request(dict(command='new',steps=2))
                service.worker.join(20)
            self.assertFalse(service.worker.is_alive())
            self.assertEqual(service.status['state'],'completed',service.status)
            self.assertEqual(service.status['model_steps'],2)
            self.assertEqual(service.status['reason'],'')

    def test_evaluation_worker_status_history_export_to_csharp_chart(self):
        """真实 PPO 推理/服务请求/JSON/Mod 共用解析入口；游戏传输使用可控模拟器。"""
        import subprocess
        import torch
        from PIL import Image
        from stable_baselines3 import PPO
        from rl_agent.boss_env import BossEnv
        from training.tests.test_archives import fake_env
        project=Path(__file__).resolve().parents[2]
        consumer=project/'terraria_mod/tests/TrainingPanel.Tests/bin/Debug/net8.0/TrainingPanel.Tests.dll'
        self.assertTrue(consumer.exists(),'Build TrainingPanel.Tests before this integration test')
        with tempfile.TemporaryDirectory() as root:
            service=TrainingService(root);archive=service.archives.create('评估链路',config())
            path=service.archives.path(archive['id'])
            env=BossEnv();model=PPO('MlpPolicy',env,device='cpu',n_steps=8,batch_size=8)
            model.num_timesteps=1035;model.save(path/'last.zip');env.close()
            before={p.name:p.read_bytes() for p in path.iterdir() if p.is_file()}
            weights={k:v.clone() for k,v in model.policy.state_dict().items()}
            load=PPO.load
            loaded=[]
            def capture_load(*args,**kwargs):
                result=load(*args,**kwargs);loaded.append(result);return result
            cases=[]
            for stopped in (False,True):
                snapshots=[]
                def snapshot():return json.loads(json.dumps(service.request(dict(command='status'))))
                def make_env(**kwargs):
                    simulated=fake_env(**kwargs);reset=simulated.reset;attempt=0
                    def reset_round(**kwargs):
                        nonlocal attempt
                        if attempt:
                            snapshots.append(snapshot())
                            if stopped and attempt==4:
                                service.request(dict(command='stop',reason='user_stop'))
                                raise InterruptedError('user_stop')
                        simulated.client.result=('victory','death','timeout','victory')[attempt%4]
                        attempt+=1
                        return reset(**kwargs)
                    simulated.reset=reset_round
                    return simulated
                with patch('rl_agent.boss_env.BossEnv',side_effect=make_env), patch.object(PPO,'load',side_effect=capture_load), patch.object(PPO,'learn',side_effect=AssertionError('learn called')), patch.object(PPO,'save',side_effect=AssertionError('save called')):
                    service.request(dict(command='evaluate',client_version=PROTOCOL_VERSION,archive_id=archive['id'],evaluation_episodes=20 if stopped else 4))
                    service.worker.join(20)
                    if service.worker.is_alive():service.cancel.set();service.worker.join(5);self.fail('evaluation timed out')
                final=snapshot();snapshots.append(final)
                self.assertEqual(final['state'],'stopped' if stopped else 'completed',final)
                self.assertEqual([s['episodes'] for s in snapshots[:3]],[1,2,3])
                for response in snapshots:
                    count=response['episodes'];points=response['trend']
                    self.assertEqual([p['steps'] for p in points],list(range(1,count+1)))
                    rewards=[p['reward'] for p in points]
                    for i,point in enumerate(points):self.assertAlmostEqual(point['average'],sum(rewards[max(0,i-9):i+1])/len(rewards[max(0,i-9):i+1]))
                    self.assertEqual(response['model_steps'],1035);self.assertEqual(response['steps'],0)
                    cases.append(dict(response=response,expected=points))
                self.assertEqual(snapshot()['trend'],final['trend'])
                cases.append(dict(response=dict(mode='evaluation',state=final['state']),expected=final['trend']))
                listing=service.request(dict(command='statistics',archive_id=archive['id']))['analytics']
                evaluation=next(e for e in listing['evaluations'] if e['state']==final['state'])
                query=dict(archive_id=archive['id'],evaluation_id=evaluation['id'],metric='reward',window=10)
                history=service.request(dict(command='statistics',**query))['analytics']['chart']
                self.assertEqual(history['axis'],'episode');self.assertEqual([p['steps'] for p in history['points']],[1,2,3,4])
                self.assertEqual([p['raw_reward'] for p in history['points']],[p['reward'] for p in final['trend']])
                png=service.request(dict(command='export',format='png',**query))['export_path']
                with Image.open(png) as picture:
                    colors=dict((color,count) for count,color in picture.crop((100,150,1501,751)).getcolors(1600*900))
                    self.assertGreater(colors.get((23,100,192),0),10)
                    self.assertGreater(colors.get((211,84,0),0),10)
                self.assertEqual(before,{p.name:p.read_bytes() for p in path.iterdir() if p.is_file()})
            for result in loaded:
                self.assertEqual(result.num_timesteps,1035)
                for key,value in result.policy.state_dict().items():self.assertTrue(torch.equal(value,weights[key]))
            fixture=Path(root)/'wire.json';fixture.write_text(json.dumps(cases),encoding='utf-8')
            checked=subprocess.run(['dotnet',str(consumer),str(fixture)],capture_output=True,text=True,encoding="utf-8",timeout=20)
            self.assertEqual(checked.returncode,0,checked.stdout+checked.stderr)

if __name__=='__main__':unittest.main()
