"""Local UI control service: python[w] -m training.service (no child processes)."""
from __future__ import annotations

import json
import gc
import logging
import os
from pathlib import Path
import socket
import threading
import time
from datetime import datetime

from training.service_lifecycle import LocalUpdate, PROTOCOL_VERSION, UPDATE_EXIT_CODE, BUSY

from training.archives import Archives, config, now, environment, round_seconds
from rl_agent.boss_reward import reward_parameters

ROOT = Path(__file__).resolve().parents[1]


def learn_budget(model, steps, callbacks, cancel):
    """SB3 rounds up to a rollout. Use a shorter final buffer for the exact remaining budget."""
    size = model.n_steps
    tail = steps % size
    if steps > tail:
        model.learn(total_timesteps=steps-tail, reset_num_timesteps=False, callback=callbacks)
    if tail and not cancel.is_set():
        original = model.rollout_buffer
        try:
            model.n_steps = tail
            model.rollout_buffer = model.rollout_buffer_class(tail, model.observation_space, model.action_space,
                device=model.device, gamma=model.gamma, gae_lambda=model.gae_lambda, n_envs=model.n_envs,
                **model.rollout_buffer_kwargs)
            model.learn(total_timesteps=tail, reset_num_timesteps=False, callback=callbacks)
        finally:
            model.n_steps, model.rollout_buffer = size, original


def snapshot(run, model_steps):
    import shutil
    folder = run / "checkpoints"
    folder.mkdir(exist_ok=True)
    if folder.resolve() != run.resolve() / "checkpoints":
        raise ValueError("invalid_checkpoint_directory")
    target = folder / f"ppo_{model_steps}_steps.zip"
    if not target.exists():
        temporary = folder / (target.name + ".tmp")
        shutil.copyfile(run / "last.zip", temporary)
        temporary.rename(target)


class TrainingService:
    def __init__(self, root=ROOT):
        self.updates = LocalUpdate(ROOT, time.monotonic)
        self.exit_code = 0
        self.root = Path(root)
        self.archives = Archives(root)
        self.active_archive = None
        self.shutdown_requested = threading.Event()
        self.lock = threading.RLock()
        self.cancel = threading.Event()
        self.worker = None
        self.last_poll = time.monotonic()
        self.stop_kind = "stopped"
        self.status = dict(state="idle", steps=0, episodes=0, wins=0, reward=0., error="", reason="")

    def check_lease(self, now=None):
        with self.lock:
            if self.status["state"] == "saving":
                return  # 清理/发布检查点不再占用动作环境，不能改写已确定的结束原因。
            age = (time.monotonic() if now is None else now) - self.last_poll
            # 仅动作通道仍反馈游戏停顿时给有界恢复窗口，断线不恢复。
            limit = 35 if self.status['state'] == 'waiting_game' else 8
            if self.worker and self.worker.is_alive() and age > limit and not self.cancel.is_set():
                self.status.update(reason='control_channel_timeout', state='saving')
                logging.warning('control_channel_timeout age=%.3f limit=%s', age, limit)
                self.cancel.set()

    def check_update(self, force=False):
        with self.lock:
            if self.shutdown_requested.is_set():
                return
            alive = self.worker is not None and self.worker.is_alive()
            if self.updates.check(self.status, alive, force=force) and self.updates.check(self.status, alive, force=True):
                logging.info('Safe local update restart build=%s', self.updates.disk)
                self.exit_code = UPDATE_EXIT_CODE
                self.shutdown_requested.set()

    def response(self, **extra):
        return dict(self.status, **self.updates.metadata(), service_root=str(self.root.resolve()),
                    pid=os.getpid(), **extra)

    def latest(self):
        files = list((self.root / "runs").glob("boss-*/last.zip"))
        return max(files, key=lambda p: p.stat().st_mtime_ns) if files else None

    def request(self, data):
        with self.lock:
            self.last_poll = time.monotonic()
            command = data.get("command")
            if self.shutdown_requested.is_set():
                raise ValueError("service_shutting_down")
            busy = self.worker is not None and self.worker.is_alive()
            if command == "shutdown":
                if busy or self.status["state"] in BUSY:
                    raise ValueError("stop_and_save_before_shutdown")
                if "save_failed" in self.status.get("error", ""):
                    raise ValueError("save_failed_shutdown_blocked")
                self.shutdown_requested.set()
                return self.response(shutdown=True)
            if command in ("archives", "rename", "favorite") and busy:
                raise ValueError("archive_management_wait_for_training_stop")
            if command in ("statistics", "export", "evaluate"):
                if busy: raise ValueError("environment_busy_stop_first")
                path = self.archives.path(data.get("archive_id"))
                archive = self.archives.read(path)
                from evaluation.boss_statistics import Statistics, read_rows, chart
                if command == "evaluate":
                    if data.get('client_version') != PROTOCOL_VERSION:
                        raise ValueError('incompatible_service_protocol_update_mod_and_repository')
                    self.check_update(force=True)
                    if self.updates.state != 'current' or self.shutdown_requested.is_set():
                        raise ValueError('service_update_pending')
                    if 'save_failed' in self.status.get('error',''): raise ValueError('save_failed_resolve_before_evaluation')
                    count = data.get('evaluation_episodes', 20)
                    deterministic = data.get('deterministic', True)
                    if type(count) is not int or not 1 <= count <= 10000 or type(deterministic) is not bool:
                        raise ValueError('invalid_evaluation_settings')
                    key = data.get('checkpoint', 'last.zip')
                    checkpoint = self.archives.checkpoints(path).get(key)
                    if checkpoint is None: raise ValueError('checkpoint_not_found')
                    cfg = dict(archive['config'])
                    initial, error, _ = self.archives.inspect(path, cfg, model_path=checkpoint)
                    if error: raise ValueError(error)
                    from training.archives import health_percent, PRESETS
                    cfg['seconds'] = round_seconds(cfg['seconds'] if data.get('seconds') is None else data['seconds'])
                    cfg.update(environment(data.get('time_of_day') or cfg['time_of_day'], data.get('weather') or cfg['weather']))
                    cfg['boss_initial_hp_percent'] = health_percent(cfg['boss_initial_hp_percent'] if data.get('boss_initial_hp_percent') is None else data['boss_initial_hp_percent'])
                    preset = data.get('loadout_id') or cfg['loadout_id']
                    if preset not in PRESETS: raise ValueError('loadout_unavailable')
                    cfg.update(loadout_id=preset, loadout=PRESETS[preset])
                    import uuid
                    folder = path / 'evaluations' / uuid.uuid4().hex
                    if folder.parent.resolve() != path.resolve() / 'evaluations': raise ValueError('invalid_evaluation_directory')
                    folder.mkdir(parents=True)
                    self.active_archive = archive['id']; self.evaluation_checkpoint = key
                    self.cancel.clear()
                    self.status = dict(state='connecting', steps=0, episodes=0, wins=0, reward=None,error='',reason='',
                        mode='evaluation', archive_id=archive['id'], archive_name=archive['name'],config=cfg,
                        evaluation_episodes=count,model_steps=initial,target_steps=initial,statistics=Statistics().summary(),trend=[])
                    from evaluation.boss_evaluate import run
                    self.worker = threading.Thread(target=run,args=(self,checkpoint,cfg,count,deterministic,folder),daemon=True)
                    self.worker.start()
                    return self.response()
                evaluations = []
                for file in sorted((path / 'evaluations').glob('*/evaluation.json')):
                    if file.resolve().is_relative_to(path.resolve()) and not file.is_symlink():
                        evaluations.append(dict(json.loads(file.read_text(encoding='utf-8')), id=file.parent.name))
                selected = data.get('evaluation_id')
                if selected:
                    if selected not in [e['id'] for e in evaluations]: raise ValueError('evaluation_not_found')
                    rows = list(read_rows(path / 'evaluations' / selected))
                else: rows = list(read_rows(path))
                metric, window = data.get('metric','reward'), data.get('window',10)
                graph = chart(rows,metric,window,evaluation=bool(selected))
                if command == 'export':
                    from evaluation.boss_export import export
                    location = export(self.root, archive['name'] + (' / 独立评估' if selected else ' / 训练'), rows,metric,window,data.get('format','png'),evaluation=bool(selected))
                    return self.response(export_path=location)
                return self.response(analytics=dict(summary=Statistics(rows).summary(),chart=graph,evaluations=evaluations))
            if command == "archives":
                return self.response(archives=self.archives.listing())
            if command in ("rename", "favorite"):
                archive = self.archives.read(self.archives.path(data.get("archive_id")))
                if command == "rename":
                    archive["name"] = self.archives.name(data.get("name", ""))
                else:
                    archive["favorite"] = not archive.get("favorite", False)
                self.archives.write(archive)
                return self.response(archives=self.archives.listing())
            if command in ("new", "resume", "branch"):
                if data.get('client_version', PROTOCOL_VERSION) != PROTOCOL_VERSION:
                    raise ValueError('incompatible_service_protocol_update_mod_and_repository')
                self.check_update(force=True)
                if self.updates.state != 'current' or self.shutdown_requested.is_set():
                    raise ValueError(self.updates.reason or 'service_update_pending')
                if 'save_failed' in self.status.get('error', ''):
                    raise ValueError('save_failed_resolve_before_training')
                if busy:
                    raise ValueError("training_already_active")
                steps = data.get("steps", 10000)
                if type(steps) is not int or not 1 <= steps <= 10000000:
                    raise ValueError("invalid_training_settings")
                checkpoint = None
                initial = 0
                if command == "new":
                    cfg = config(round_seconds(30 if data.get("seconds") is None else data["seconds"]), data.get("loadout_id", "musket"), data.get("boss_id", "king_slime"),
                                 data.get("reward_version") or "boss-v3",
                                 data.get("time_of_day", "day"), data.get("weather", "clear"),
                                 data.get("boss_initial_hp_percent", 100))
                    archive = self.archives.create(data.get("name", ""), cfg)
                else:
                    identity = data.get("archive_id") or self.active_archive
                    if not identity:
                        raise ValueError("no_saved_model_select_archive")
                    path = self.archives.path(identity)
                    source = self.archives.read(path)
                    cfg = source["config"]
                    key = data.get("checkpoint", "last.zip") if command == "branch" else "last.zip"
                    checkpoint = self.archives.checkpoints(path).get(key)
                    if checkpoint is None:
                        raise ValueError("checkpoint_not_found")
                    initial, error, actual = self.archives.inspect(path, cfg, model_path=checkpoint)
                    if error:
                        raise ValueError(error)
                    from training.archives import health_percent
                    hp = data.get("boss_initial_hp_percent")
                    if hp is not None:
                        health_percent(hp)
                        if command == "resume" and hp != cfg["boss_initial_hp_percent"]:
                            raise ValueError("health_change_requires_new_branch")
                        if command == "branch":
                            cfg = dict(cfg, boss_initial_hp_percent=hp)
                    requested_reward = data.get("reward_version")
                    if command == "resume" and requested_reward and requested_reward != cfg["reward_version"]:
                        raise ValueError("reward_change_requires_new_branch")
                    if command == "branch" and requested_reward:
                        # 只改变独立分支配置；来源档案及已完成回合永不重写。
                        cfg = dict(cfg, reward_version=requested_reward,
                                   reward_params=reward_parameters(requested_reward))
                    if command == "branch":
                        cfg = dict(cfg, seconds=round_seconds(cfg["seconds"] if data.get("seconds") is None else data["seconds"]))
                        cfg = dict(cfg, **environment(data.get("time_of_day") or cfg["time_of_day"],
                                                      data.get("weather") or cfg["weather"]))
                    if command == "resume" and any(data.get(k) is not None and data[k] != cfg[k]
                                                    for k in ("time_of_day", "weather")):
                        raise ValueError("environment_change_requires_new_branch")
                    cfg["ppo"] = actual
                    source["model_steps"] = initial
                    archive = self.archives.create(data.get("name", "") or source["name"] + " 分支", cfg, source) if command == "branch" else self.archives.read(self.archives.path(identity))
                archive["config"] = cfg
                self.active_archive = archive["id"]
                run = self.archives.path(archive["id"])
                if command == "branch":
                    archive["source"]["checkpoint"] = key
                    import shutil
                    shutil.copy2(checkpoint, run / "pending.zip")
                    os.replace(run / "pending.zip", run / "last.zip")
                    checkpoint = run / "last.zip"
                archive.update(state="connecting", requested_steps=steps, target_steps=initial+steps)
                self.archives.write(archive)
                seconds = cfg["seconds"]
                self.cancel.clear()
                self.stop_kind = "stopped"
                self.status = dict(state="connecting", steps=0, episodes=0, wins=0, reward=0., error="", reason="")
                self.status.update(mode="training", model_steps=initial, archive_id=archive["id"], archive_name=archive["name"], config=cfg, additional_steps=steps, target_steps=initial+steps)
                logging.info('training_start command=%s steps=%s seconds=%s resume=%s', command, steps, seconds, checkpoint)
                self.worker = threading.Thread(target=self.train, args=(steps, seconds, checkpoint), daemon=True)
                self.worker.start()
            elif command in ("pause", "stop"):
                if busy and self.status["state"] != "saving" and not self.cancel.is_set():
                    self.stop_kind = "paused" if command == "pause" else "stopped"
                    self.status['reason'] = str(data.get('reason') or ('user_pause' if command == 'pause' else 'user_stop'))[:200]
                    logging.info('training_stop_request reason=%s', self.status['reason'])
                    self.status["state"] = "saving"
                    self.cancel.set()
            elif command != "status":
                raise ValueError("unknown_command")
            return self.response()

    def train(self, steps, seconds, checkpoint):
        env = model = episodes = None
        run = self.archives.path(self.active_archive)
        cfg = self.archives.read(run)["config"]
        initial_steps = 0
        try:
            from stable_baselines3 import PPO
            from stable_baselines3.common.callbacks import BaseCallback
            from rl_agent.boss_env import BossEnv
            from training.train_boss import Episodes
            service = self

            class Progress(BaseCallback):
                def _on_step(self):
                    with service.lock:
                        if not service.cancel.is_set():
                            service.status["state"] = "running"
                            service.status['reason'] = ''
                        service.status["model_steps"] = self.num_timesteps
                        service.status["steps"] = self.num_timesteps - initial_steps
                        if self.locals["dones"][0]:
                            info = self.locals["infos"][0]
                            service.status["episodes"] += 1
                            service.status["wins"] += int(info["result"] == "victory")
                            service.status["reward"] = episodes.last_reward
                    return not service.cancel.is_set()

            def waiting(details):
                with self.lock:
                    if not self.cancel.is_set():
                        self.status.update(state='waiting_game', reason='game_update_stall')
            env = BossEnv(action_ticks=cfg["action_ticks"], ready_timeout=30, cancel=self.cancel, on_wait=waiting,
                          reward_version=cfg["reward_version"])
            env.connect()  # 完成游戏端释放旧连接输入后，UI 才能重新授权。
            env.client.action_status()
            model = PPO.load(checkpoint, env=env, device="cpu") if checkpoint else PPO(
                "MlpPolicy", env, **cfg["ppo"], seed=cfg["seed"], device="cpu", verbose=0)
            initial_steps = model.num_timesteps
            from evaluation.boss_statistics import Statistics, read_rows, normalize
            statistics = Statistics(read_rows(run))
            def completed(row):
                statistics.add(normalize(row))
                with self.lock:
                    self.status.update(statistics=statistics.summary(), trend=list(statistics.points))
            episodes = Episodes(run / "episodes.csv", on_episode=completed)
            with self.lock:
                self.status.update(statistics=statistics.summary(), trend=list(statistics.points))
            with self.lock:
                if not self.cancel.is_set():
                    self.status["state"] = "awaiting_authorization"
            learn_budget(model, steps, [episodes, Progress()], self.cancel)
        except InterruptedError:
            pass
        except Exception as exc:
            logging.exception("Training failed")
            with self.lock:
                self.status["error"] = f"{type(exc).__name__}: {exc}"
                self.status['reason'] = str(exc).split(':', 1)[0]
        finally:
            with self.lock:
                self.status["state"] = "saving"
            try:
                if env is not None:
                    env.close()
                if episodes is not None:
                    episodes.file.close()
                if model is not None:
                    # 原子发布；写入失败不替换最近的有效检查点。
                    model.save(run / "pending.zip")
                    os.replace(run / "pending.zip", run / "last.zip")
                    snapshot(run, model.num_timesteps)
            except Exception as exc:
                logging.exception("Checkpoint failed")
                with self.lock:
                    self.status["error"] += f" save_failed: {exc}"
            with self.lock:
                self.status["state"] = "error" if self.status["error"] else self.stop_kind if self.cancel.is_set() else "completed"
                try:
                    archive = self.archives.read(run)
                    archive.update(state=self.status["state"], last_trained=now(), error=self.status["error"])
                    self.archives.write(archive)
                except Exception as exc:
                    self.status.update(state="error", error=self.status["error"] + f" metadata_save_failed: {exc}")
                logging.info('training_finished run=%s status=%s', run, json.dumps(self.status))
            # SB3 callbacks/env contain reference cycles; collect only after saving, never every idle poll.
            model = env = episodes = None
            gc.collect()


def serve(service, port=7779, shutdown=None):
    # 独占绑定同时充当进程锁；仅接受 IPv4 loopback，协议不接受文件路径或 shell 命令。
    with socket.socket() as listener:
        if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
            listener.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        listener.bind(("127.0.0.1", port))
        listener.listen(4)
        listener.settimeout(.5)
        while not service.shutdown_requested.is_set() and (shutdown is None or not shutdown.is_set()):
            service.check_lease()
            service.check_update()
            if service.shutdown_requested.is_set():
                break
            try:
                conn, _ = listener.accept()
            except socket.timeout:
                continue
            with conn:
                conn.settimeout(2)
                try:
                    raw = conn.makefile("rb").readline(4097)
                    if len(raw) > 4096 or not raw.endswith(b"\n"):
                        raise ValueError("invalid_request")
                    data = json.loads(raw)
                    if not isinstance(data, dict):
                        raise ValueError("expected_object")
                    result = service.request(data)
                except Exception as exc:
                    result = dict(state="rejected", error=str(exc))
                try:
                    conn.sendall(json.dumps(result).encode() + b"\n")
                except OSError:
                    pass
        service.cancel.set()


def main():
    (ROOT / "logs").mkdir(exist_ok=True)
    logging.basicConfig(filename=ROOT / "logs/training-service.log", level=logging.INFO,
                        format='%(asctime)s %(levelname)s %(message)s')
    # pythonw 没有 stdout/stderr；既有回合日志仍写入本地文件。
    import sys
    with (ROOT / "logs/training-service-console.log").open("a", encoding="utf-8", buffering=1) as output:
        sys.stdout = sys.stderr = output
        try:
            service = TrainingService()
            serve(service)
            return service.exit_code
        except Exception:
            logging.exception("Service stopped (port occupied or startup error)")
            raise


if __name__ == "__main__":
    raise SystemExit(main())
