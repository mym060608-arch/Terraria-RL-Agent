"""python -m training.train_boss --timesteps 10000"""
import argparse
import csv
import json
from datetime import datetime
from pathlib import Path

from stable_baselines3 import PPO
from stable_baselines3.common.callbacks import BaseCallback, CheckpointCallback
from rl_agent.boss_env import BossEnv
from rl_agent.boss_rewards import DAMAGE_ONLY_BOSS_REWARD, LEGACY_BOSS_REWARD


class Episodes(BaseCallback):
    def __init__(self, path):
        super().__init__()
        existing = path.exists() and path.stat().st_size > 0
        if existing:
            with path.open(encoding="utf-8") as previous:
                extended = "boss_remaining_life" in previous.readline()
            if not extended:
                # 保留旧表原样，新回合写扩展表，统计同时读取两者。
                path = path.with_name("episodes-v2.csv")
                existing = path.exists() and path.stat().st_size > 0
        self.extended = True
        self.file = path.open("a", newline="", encoding="utf-8")
        self.writer = csv.writer(self.file)
        if not existing:
            self.writer.writerow(["round", "result", "survival_seconds", "boss_damage", "reward", "boss_remaining_life"])
        self.reward = 0
        self.last_reward = 0

    def _on_step(self):
        self.reward += float(self.locals["rewards"][0])
        if self.locals["dones"][0]:
            info = self.locals["infos"][0]
            row = [info["round"], info["result"], info["ticks"] / 60, info["damage"], self.reward]
            if self.extended:
                row.append(info.get("boss_remaining_life", ""))
            self.writer.writerow(row)
            self.file.flush()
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
    reward_version = DAMAGE_ONLY_BOSS_REWARD
    if args.resume:
        config_path = args.resume.parent / "config.json"
        saved_config = json.loads(config_path.read_text(encoding="utf-8")) if config_path.exists() else {}
        reward_version = saved_config.get("reward_version", LEGACY_BOSS_REWARD)
    run = Path("runs") / ("boss-" + datetime.now().strftime("%Y%m%d-%H%M%S-%f"))
    run.mkdir(parents=True)
    (run / "config.json").write_text(json.dumps(dict(vars(args), reward_version=reward_version), default=str, indent=2), encoding="utf-8")
    env = BossEnv(args.port, args.action_ticks, reward_version=reward_version)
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
