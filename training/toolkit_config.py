"""PPO 工具配置；复用 P03 契约，不改变环境默认值。"""
from dataclasses import dataclass, asdict, field
from pathlib import Path
import hashlib
import json
import math
import re

from .experiment import ExperimentConfig


@dataclass
class TrainConfig:
    experiment: dict
    backend: str = "synthetic"
    name: str = "movement"
    output_dir: str = "runs"
    total_timesteps: int = 256
    learning_rate: float = 0.0003
    n_steps: int = 64
    batch_size: int = 32
    n_epochs: int = 2
    gamma: float = 0.99
    gae_lambda: float = 0.95
    clip_range: float = 0.2
    ent_coef: float = 0.0
    device: str = "cpu"
    checkpoint_interval: int = 64
    episode_log_interval: int = 1
    data_level: str = "standard"
    death_window: int = 16
    trajectory_interval: int = 4
    trajectory_max_bytes: int = 10485760
    evaluation_episodes: int = 5
    scenario: str = "synthetic-flat"
    reward_version: str = "finite-progress-1"
    authorization_timeout: float = 60.0

    def validate(self):
        exp = ExperimentConfig.from_dict(self.experiment)
        exp.validate()
        if exp.env.observation_version != "v2" or exp.env.task_contract != "movement-generalization-1":
            raise ValueError("PPO requires v2 / movement-generalization-1")
        for key in ("total_timesteps", "n_steps", "batch_size", "n_epochs", "checkpoint_interval",
                    "episode_log_interval", "death_window", "trajectory_interval", "trajectory_max_bytes", "evaluation_episodes"):
            if type(getattr(self, key)) is not int or getattr(self, key) < 1:
                raise ValueError(key + " must be a positive integer")
        if self.n_steps < 2 or self.batch_size < 2 or self.n_steps % self.batch_size:
            raise ValueError("n_steps must be divisible by batch_size; both >= 2")
        if self.total_timesteps % self.n_steps or self.checkpoint_interval % self.n_steps:
            raise ValueError("budget and checkpoint_interval must be multiples of n_steps")
        if self.backend == "game" and (self.device != "cpu" or self.total_timesteps > 4096):
            raise ValueError("game training requires CPU and at most 4096 additional steps")
        for key in ("learning_rate", "gamma", "gae_lambda", "clip_range", "ent_coef"):
            v = getattr(self, key)
            if type(v) not in (int, float) or not math.isfinite(v):
                raise ValueError(key + " must be finite")
        if not (0 < self.learning_rate <= 1 and 0 <= self.gamma <= 1 and 0 <= self.gae_lambda <= 1
                and 0 < self.clip_range < 1 and self.ent_coef >= 0):
            raise ValueError("invalid PPO coefficient")
        if self.backend not in ("synthetic", "game") or self.data_level not in ("minimal", "standard", "detailed"):
            raise ValueError("unknown backend/data_level")
        if self.device not in ("cpu", "cuda", "auto") or self.reward_version != "finite-progress-1":
            raise ValueError("unsupported device/reward version")
        if not isinstance(self.name, str) or not re.fullmatch(r"[A-Za-z0-9_-]{1,80}", self.name):
            raise ValueError("name must be a portable directory name")
        if not isinstance(self.output_dir, str) or not self.output_dir or not isinstance(self.scenario, str) or not self.scenario:
            raise ValueError("output_dir/scenario required")
        if type(self.authorization_timeout) not in (int, float) or not math.isfinite(self.authorization_timeout) or not 0 < self.authorization_timeout <= 300:
            raise ValueError("authorization_timeout must be in (0, 300]")
        return exp

    def fingerprint(self):
        return hashlib.sha256(json.dumps(asdict(self), sort_keys=True).encode()).hexdigest()


def load(path):
    data = json.loads(Path(path).read_text(encoding="utf-8-sig"))
    config = TrainConfig(**data)
    config.validate()
    return config


def compatibility(config):
    exp = config.validate()
    return {"versions": exp.versions.to_dict(), "policy": exp.policy.to_dict(),
            "env": exp.env.to_dict(), "reward": exp.reward.to_dict(),
            "reward_version": config.reward_version, "backend": config.backend,
            "observation_shape": [3493], "action_count": 3,
            "normalization": "fixed-policy-transform-no-VecNormalize",
            "ppo": {k: getattr(config, k) for k in ("learning_rate", "n_steps", "batch_size", "n_epochs", "gamma", "gae_lambda", "clip_range", "ent_coef")}}
