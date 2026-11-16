"""有限方向目标：只奖励首次达到的水平进度，不依赖动作或速度指令。"""
from dataclasses import dataclass
import math


@dataclass(frozen=True)
class MovementRewardConfig:
    direction: int = 1
    target_distance_px: float = 160.0
    max_step_displacement_px: float = 256.0

    def __post_init__(self):
        if type(self.direction) is not int or self.direction not in (-1, 1):
            raise ValueError("direction must be -1 or 1")
        for name in ("target_distance_px", "max_step_displacement_px"):
            value = getattr(self, name)
            if type(value) not in (int, float) or not math.isfinite(value) or value <= 0:
                raise ValueError(f"{name} must be finite and positive")


class MovementAnomaly(ValueError):
    def __init__(self, reason: str, diagnostics: dict):
        super().__init__(reason)
        self.diagnostics = diagnostics


class MovementReward:
    def __init__(self, config: MovementRewardConfig):
        self.config = config
        self._start_x = None
        self._previous_x = None
        self._best = 0.0

    @staticmethod
    def _validate_x(x: float) -> None:
        if not math.isfinite(x):
            raise MovementAnomaly("nonfinite_position", {"position_x_px": x})

    def reset(self, x: float) -> dict:
        self._validate_x(x)
        self._start_x = self._previous_x = x
        self._best = 0.0
        return self._diagnostics(x, 0.0, 0.0, 0.0)

    # 只读状态访问（P03-T04 D 批任务状态派生用）：不参与奖励计算，不修改任何水位。
    @property
    def start_x(self) -> float | None:
        return self._start_x

    @property
    def previous_x(self) -> float | None:
        return self._previous_x

    @property
    def best_progress(self) -> float:
        return self._best

    @property
    def target_x(self) -> float | None:
        if self._start_x is None:
            return None
        return self._start_x + self.config.direction * self.config.target_distance_px

    def state(self) -> dict:
        return dict(start_x=self._start_x, previous_x=self._previous_x,
                    best_progress=self._best, target_x=self.target_x,
                    direction=self.config.direction,
                    target_distance_px=self.config.target_distance_px,
                    max_step_displacement_px=self.config.max_step_displacement_px)

    def _diagnostics(self, x: float, dx: float, progress: float, reward: float) -> dict:
        c = self.config
        return dict(reward_components={"new_progress": reward}, displacement_px=dx,
                    directed_displacement_px=c.direction * dx, position_x_px=x,
                    start_x_px=self._start_x,
                    target_x_px=self._start_x + c.direction * c.target_distance_px,
                    target_direction=c.direction, target_distance_px=c.target_distance_px,
                    progress=progress, best_progress=self._best,
                    max_step_displacement_px=c.max_step_displacement_px,
                    displacement_anomaly=False, goal_reached=self._best >= 1.0)

    def advance(self, x: float) -> tuple[float, bool, dict]:
        if self._start_x is None:
            raise RuntimeError("reward reset required")
        self._validate_x(x)
        dx = x - self._previous_x
        # 超限整步拒绝，不能裁剪后把传送伪装为有效进度，也不更新基线。
        if abs(dx) > self.config.max_step_displacement_px:
            raise MovementAnomaly("abnormal_displacement", dict(
                displacement_px=dx, previous_x_px=self._previous_x, position_x_px=x,
                max_step_displacement_px=self.config.max_step_displacement_px,
                displacement_anomaly=True))
        progress = min(1.0, max(0.0, self.config.direction * (x - self._start_x)
                                / self.config.target_distance_px))
        best = max(self._best, progress)
        reward = best - self._best
        self._best, self._previous_x = best, x
        return reward, best >= 1.0, self._diagnostics(x, dx, progress, reward)
