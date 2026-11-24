"""Inference-only Boss evaluation. Never calls learn/save or mutates a source archive."""
import csv
import uuid
import hashlib
from training.archives import atomic_json, now
from evaluation.boss_statistics import Statistics, normalize

def run(service, checkpoint, cfg, count, deterministic, folder):
    env = None
    stats = Statistics(evaluation=True)
    record = dict(kind='independent_evaluation', source_archive=service.active_archive,
                  checkpoint=service.evaluation_checkpoint, checkpoint_sha256=None, config=cfg, deterministic=deterministic,
                  requested=count, created_at=now(), state='connecting')
    interrupted = False
    try:
        from stable_baselines3 import PPO
        from rl_agent.boss_env import BossEnv
        with checkpoint.open('rb') as source:
            record['checkpoint_sha256'] = hashlib.file_digest(source, 'sha256').hexdigest()
        atomic_json(folder / 'evaluation.json', record)
        model = PPO.load(checkpoint, device='cpu')
        initial = model.num_timesteps
        record['model_steps'] = initial
        model.policy.set_training_mode(False)
        def waiting(details):
            with service.lock:
                if not service.cancel.is_set(): service.status.update(state='waiting_game',reason='game_update_stall')
        env = BossEnv(on_wait=waiting, action_ticks=cfg['action_ticks'], ready_timeout=30, cancel=service.cancel,
                      reward_version=cfg['reward_version'])
        env.connect(); env.client.action_status()
        with service.lock:
            if service.cancel.is_set(): raise InterruptedError()
            service.status.update(state='awaiting_authorization', model_steps=initial, target_steps=initial)
        with (folder / 'episodes.csv').open('w',encoding='utf-8',newline='') as stream:
            writer = None
            for episode in range(count):
                if service.cancel.is_set(): break
                obs, _ = env.reset(seed=cfg['seed']+episode)
                total=0.; done=False
                while not done:
                    if service.cancel.is_set(): raise InterruptedError()
                    action, _ = model.predict(obs, deterministic=deterministic)
                    obs, reward, terminated, truncated, info = env.step(action)
                    total += reward; done=terminated or truncated
                    with service.lock:
                        if service.cancel.is_set(): raise InterruptedError()
                        service.status.update(state='running',reason='')
                row = dict(info, episode_id=uuid.uuid4().hex, model_steps=initial, reward=total,
                           survival_seconds=info['ticks']/60, boss_damage=info['damage'])
                normalized = normalize(row)
                if normalized is None: raise InterruptedError('non_combat_interruption')
                # 固定列，保留实测值；不写入训练 CSV。
                fields = ['episode_id','model_steps','round','result','reward','survival_seconds','boss_damage',
                          'boss_initial_life','boss_max_life','boss_remaining_life','player_life_lost','player_max_life',
                          'boss_damage_reward','player_hurt_penalty','terminal_reward','step_penalty']
                if writer is None: writer=csv.DictWriter(stream,fieldnames=fields,extrasaction='ignore');writer.writeheader()
                writer.writerow(row);stream.flush();stats.add(normalized)
                with service.lock:
                    service.status.update(episodes=episode+1,wins=stats.counts['victory'],reward=total,statistics=stats.summary(),trend=list(stats.points))
            assert model.num_timesteps == initial
    except InterruptedError as exc:
        interrupted = True
        with service.lock: service.status["reason"] = service.status.get("reason") or str(exc) or "interrupted"
    except Exception as exc:
        with service.lock: service.status['error']=f'{type(exc).__name__}: {exc}'
    finally:
        with service.lock: service.status["state"] = "saving"
        if env is not None:
            try: env.close()
            except Exception as exc:
                with service.lock: service.status['error'] += f' close_failed: {exc}'
        with service.lock:
            service.status['state']='error' if service.status['error'] else 'stopped' if service.cancel.is_set() or interrupted else 'completed'
            record.update(state=service.status['state'], error=service.status['error'], reason=service.status.get('reason'),statistics=stats.summary())
            try: atomic_json(folder / 'evaluation.json',record)
            except Exception as exc: service.status.update(state='error',error=f'evaluation_save_failed: {exc}')
