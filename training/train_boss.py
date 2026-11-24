"""python -m training.train_boss --timesteps 10000"""
import argparse
import csv
import json
from datetime import datetime
from pathlib import Path

from stable_baselines3 import PPO
from stable_baselines3.common.callbacks import BaseCallback, CheckpointCallback
from rl_agent.boss_env import BossEnv


class Episodes(BaseCallback):
    def __init__(self, path, on_episode=None):
        super().__init__()
        self.fields = ["round", "result", "survival_seconds", "boss_damage", "reward", "boss_remaining_life",
                       "boss_initial_life", "boss_max_life", "boss_damage_reward", "player_hurt_penalty",
                       "terminal_reward", "step_penalty", "episode_reward", "player_life_lost", "episode_steps", "player_max_life", "episode_id", "model_steps"]
        existing = path.exists() and path.stat().st_size > 0
        if existing:
            with path.open(encoding="utf-8", newline="") as previous:
                if next(csv.reader(previous)) != self.fields:
                    path = path.with_name("episodes-stats.csv")
        existing = path.exists() and path.stat().st_size > 0
        if existing:
            with path.open(encoding="utf-8", newline="") as previous:
                if next(csv.reader(previous)) != self.fields:
                    raise ValueError("incompatible_episode_csv_header")
        self.file = path.open("a", newline="", encoding="utf-8")
        self.writer = csv.writer(self.file)
        if not existing:
            self.writer.writerow(self.fields)
        self.on_episode = on_episode
        self.reward = 0
        self.last_reward = 0

    def _on_step(self):
        self.reward += float(self.locals["rewards"][0])
        if self.locals["dones"][0]:
            info = self.locals["infos"][0]
            row = [info["round"], info["result"], info["ticks"] / 60, info["damage"], self.reward]
            row.extend(info.get(key, "") for key in self.fields[5:])
            if info.get("episode_reward") is not None:
                row[self.fields.index("episode_reward")] = self.reward
            import uuid
            row[self.fields.index("episode_id")] = uuid.uuid4().hex
            row[self.fields.index("model_steps")] = self.num_timesteps
            self.writer.writerow(row)
            self.file.flush()
            if self.on_episode:
                self.on_episode(dict(zip(self.fields, row)))
            self.last_reward = self.reward
            print("Boss episode:", row, flush=True)
            self.reward = 0
        return True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--timesteps", type=int, default=10000)
    parser.add_argument("--resume", type=Path)
    parser.add_argument("--port", type=int, default=7778)
    parser.add_argument("--seed", type=int, default=42)
    parser.add_argument("--action-ticks", type=int, default=12)
    parser.add_argument("--checkpoint-every", type=int, default=1000)
    args = parser.parse_args()
    if args.timesteps < 1 or args.checkpoint_every < 1:
        parser.error("timesteps/checkpoint-every must be positive")
    run = Path("runs") / ("boss-" + datetime.now().strftime("%Y%m%d-%H%M%S-%f"))
    run.mkdir(parents=True)
    (run / "config.json").write_text(json.dumps(vars(args), default=str, indent=2), encoding="utf-8")
    env = BossEnv(args.port, args.action_ticks)
    episodes = Episodes(run / "episodes.csv")
    model = None
    try:
        model = PPO.load(args.resume, env=env, device="cpu") if args.resume else PPO(
            "MlpPolicy", env, n_steps=128, batch_size=64, n_epochs=4,
            seed=args.seed, device="cpu", verbose=1)
        model.learn(total_timesteps=args.timesteps, reset_num_timesteps=not bool(args.resume),
            callback=[episodes, CheckpointCallback(args.checkpoint_every, str(run / "checkpoints"))])
    finally:
        env.close()
        episodes.file.close()
        if model is not None:
            model.save(run / "last.zip")
        print("本地输出:", run.resolve(), flush=True)


if __name__ == "__main__":
    main()
