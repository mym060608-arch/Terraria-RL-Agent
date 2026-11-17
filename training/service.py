"""Local UI control service: python[w] -m training.service (no child processes)."""
from __future__ import annotations

import json
import logging
import os
from pathlib import Path
import socket
import threading
import time
from datetime import datetime

ROOT = Path(__file__).resolve().parents[1]


class TrainingService:
    def __init__(self, root=ROOT):
        self.root = Path(root)
        self.lock = threading.RLock()
        self.cancel = threading.Event()
        self.worker = None
        self.last_poll = time.monotonic()
        self.stop_kind = "stopped"
        self.status = dict(state="idle", steps=0, episodes=0, wins=0, reward=0., error="", reason="")

    def check_lease(self, now=None):
        with self.lock:
            age = (time.monotonic() if now is None else now) - self.last_poll
            # 仅动作通道仍反馈游戏停顿时给有界恢复窗口，断线不恢复。
            limit = 35 if self.status['state'] == 'waiting_game' else 8
            if self.worker and self.worker.is_alive() and age > limit and not self.cancel.is_set():
                self.status.update(reason='control_channel_timeout', state='saving')
                logging.warning('control_channel_timeout age=%.3f limit=%s', age, limit)
                self.cancel.set()

    def latest(self):
        files = list((self.root / "runs").glob("boss-*/last.zip"))
        return max(files, key=lambda p: p.stat().st_mtime_ns) if files else None

    def request(self, data):
        with self.lock:
            self.last_poll = time.monotonic()
            command = data.get("command")
            busy = self.worker is not None and self.worker.is_alive()
            if command in ("new", "resume"):
                if busy:
                    raise ValueError("training_already_active")
                steps = data.get("steps", 10000)
                seconds = data.get("seconds", 30)
                if type(steps) is not int or not 1 <= steps <= 10000000 or seconds not in (10, 20, 30, 60):
                    raise ValueError("invalid_training_settings")
                checkpoint = self.latest() if command == "resume" else None
                if command == "resume" and checkpoint is None:
                    raise ValueError("no_saved_model")
                self.cancel.clear()
                self.stop_kind = "stopped"
                self.status = dict(state="connecting", steps=0, episodes=0, wins=0, reward=0., error="", reason="")
                logging.info('training_start command=%s steps=%s seconds=%s resume=%s', command, steps, seconds, checkpoint)
                self.worker = threading.Thread(target=self.train, args=(steps, seconds, checkpoint), daemon=True)
                self.worker.start()
            elif command in ("pause", "stop"):
                if busy and not self.cancel.is_set():
                    self.stop_kind = "paused" if command == "pause" else "stopped"
                    self.status['reason'] = str(data.get('reason') or ('user_pause' if command == 'pause' else 'user_stop'))[:200]
                    logging.info('training_stop_request reason=%s', self.status['reason'])
                    self.status["state"] = "saving"
                    self.cancel.set()
            elif command != "status":
                raise ValueError("unknown_command")
            return dict(self.status)

    def train(self, steps, seconds, checkpoint):
        env = model = episodes = None
        run = self.root / "runs" / ("boss-" + datetime.now().strftime("%Y%m%d-%H%M%S-%f"))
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
                        service.status["steps"] = self.num_timesteps
                        if self.locals["dones"][0]:
                            info = self.locals["infos"][0]
                            service.status["episodes"] += 1
                            service.status["wins"] += int(info["result"] == "victory")
                            service.status["reward"] = episodes.last_reward
                    return not service.cancel.is_set()

            run.mkdir(parents=True)
            (run / "config.json").write_text(json.dumps(dict(steps=steps, seconds=seconds,
                resume=str(checkpoint) if checkpoint else None, seed=42, action_ticks=12)), encoding="utf-8")
            def waiting(details):
                with self.lock:
                    if not self.cancel.is_set():
                        self.status.update(state='waiting_game', reason='game_update_stall')
            env = BossEnv(ready_timeout=30, cancel=self.cancel, on_wait=waiting)
            env.connect()  # 完成游戏端释放旧连接输入后，UI 才能重新授权。
            env.client.action_status()
            model = PPO.load(checkpoint, env=env, device="cpu") if checkpoint else PPO(
                "MlpPolicy", env, n_steps=128, batch_size=64, n_epochs=4, seed=42, device="cpu", verbose=0)
            episodes = Episodes(run / "episodes.csv")
            with self.lock:
                if not self.cancel.is_set():
                    self.status["state"] = "awaiting_authorization"
            model.learn(total_timesteps=steps, reset_num_timesteps=checkpoint is None,
                        callback=[episodes, Progress()])
        except InterruptedError:
            pass
        except Exception as exc:
            logging.exception("Training failed")
            with self.lock:
                self.status["error"] = f"{type(exc).__name__}: {exc}"
                self.status['reason'] = str(exc).split(':', 1)[0]
        finally:
            try:
                if env is not None:
                    env.close()
                if episodes is not None:
                    episodes.file.close()
                if model is not None:
                    # 原子发布；写入失败不替换最近的有效检查点。
                    model.save(run / "pending.zip")
                    os.replace(run / "pending.zip", run / "last.zip")
            except Exception as exc:
                logging.exception("Checkpoint failed")
                with self.lock:
                    self.status["error"] += f" save_failed: {exc}"
            with self.lock:
                self.status["state"] = "error" if self.status["error"] else self.stop_kind if self.cancel.is_set() else "completed"
                logging.info('training_finished run=%s status=%s', run, json.dumps(self.status))


def serve(service, port=7779, shutdown=None):
    # 独占绑定同时充当进程锁；仅接受 IPv4 loopback，协议不接受文件路径或 shell 命令。
    with socket.socket() as listener:
        if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
            listener.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        listener.bind(("127.0.0.1", port))
        listener.listen(4)
        listener.settimeout(.5)
        while shutdown is None or not shutdown.is_set():
            service.check_lease()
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
            serve(TrainingService())
        except Exception:
            logging.exception("Service stopped (port occupied or startup error)")
            raise


if __name__ == "__main__":
    main()
