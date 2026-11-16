"""片段化 rollout 收集：失败 step 不入片段、不跨中断拼接、不自行补步/自举。

语义（MASTER-SPEC §9.3 / §10.5）：
- 环境 step 抛 `EpisodeInterrupted`（或调用方声明的错误类型）时，该失败 step **不产生
  transition**，当前片段在故障处结束（`end_reason="interruption"`），随后必须从 reset 之后
  重新开始下一个片段；
- 片段只能由 terminated/truncated 正常结束或故障结束；预算耗尽保留部分片段但绝不拼接；
- 片段只记录真实返回的 observation/action/reward/terminated/truncated/terminal_observation
  与版本标签，不计算价值/自举目标（未来 SB3 路径未验证）。
"""
from __future__ import annotations

import math
from dataclasses import dataclass, field
from typing import Any, Callable, Mapping, Sequence

import numpy as np

VERSION_KEYS = (
    "observation_version", "task_contract", "policy_schema",
    "policy_normalization", "observation_schema", "quality_schema", "admission_schema",
)


class RolloutError(RuntimeError):
    """rollout 收集失败（环境返回结构不合法、中断过于频繁等）。"""


@dataclass(frozen=True)
class RolloutStep:
    """一个真实完成的 transition；失败/取消的 step 不会出现在片段中。"""

    observation: np.ndarray
    action: Any
    reward: float
    terminated: bool
    truncated: bool
    terminal_observation: np.ndarray | None
    info: Mapping[str, Any]

    def to_dict(self) -> dict:
        return {
            "action": _jsonable(self.action),
            "reward": float(self.reward),
            "terminated": bool(self.terminated),
            "truncated": bool(self.truncated),
            "terminal_observation": _jsonable(self.terminal_observation),
        }


@dataclass
class RolloutFragment:
    """一次连续、可训练采样的片段；中断后不会与下一片段拼接。"""

    index: int
    steps: list[RolloutStep] = field(default_factory=list)
    versions: Mapping[str, Any] = field(default_factory=dict)
    reset_info: Mapping[str, Any] = field(default_factory=dict)
    complete: bool = False
    end_reason: str | None = None
    interruption: str | None = None

    def __len__(self) -> int:
        return len(self.steps)

    @property
    def terminal_observation(self) -> np.ndarray | None:
        if not self.steps:
            return None
        return self.steps[-1].terminal_observation

    @property
    def last_observation(self) -> np.ndarray | None:
        if not self.steps:
            return None
        return self.steps[-1].observation

    def to_dict(self) -> dict:
        return {
            "index": self.index,
            "length": len(self.steps),
            "complete": bool(self.complete),
            "end_reason": self.end_reason,
            "interruption": self.interruption,
            "versions": dict(self.versions),
            "steps": [step.to_dict() for step in self.steps],
        }


def _jsonable(value: Any) -> Any:
    if isinstance(value, np.ndarray):
        return value.tolist()
    if isinstance(value, (np.integer,)):
        return int(value)
    return value


def default_interrupted_types() -> tuple[type[BaseException], ...]:
    """默认为真实环境契约的 `EpisodeInterrupted`；导入失败时返回空元组（显式不捕获）。"""
    try:
        from rl_agent.terraria_env import EpisodeInterrupted
    except Exception:
        return ()
    return (EpisodeInterrupted,)


def _normalize_reset(result: Any) -> tuple[Any, Mapping[str, Any]]:
    if isinstance(result, tuple) and len(result) == 2 and isinstance(result[1], Mapping):
        return result[0], result[1]
    return result, {}


def _fragment_versions(env: Any, reset_info: Mapping[str, Any], provided: Mapping[str, Any] | None) -> dict:
    if provided is not None:
        return dict(provided)
    versions: dict[str, Any] = {}
    for key in VERSION_KEYS:
        value = getattr(env, key, None)
        if value is None and isinstance(reset_info, Mapping):
            value = reset_info.get(key)
        if value is not None:
            versions[key] = value
    return versions


def _interruption_reason(exc: BaseException) -> str:
    text = str(exc)
    return text if text else type(exc).__name__


def collect_fragments(
    step_fn_or_env: Any,
    policy_fn: Callable[[Any], Any],
    steps: int,
    *,
    interrupted_types: Sequence[type[BaseException]] | None = None,
    reset_fn: Callable[[], Any] | None = None,
    versions: Mapping[str, Any] | None = None,
    max_fragments: int | None = None,
) -> list[RolloutFragment]:
    """采集至多 `steps` 个有效 transition，按片段返回。

    `step_fn_or_env` 既可以是带 `reset()/step()` 的环境对象（Gymnasium Env 或真实
    `TerrariaEnv`），也可以是与 `reset_fn` 搭配的 `step_fn(action) -> (obs, reward,
    terminated, truncated, info)` 可调用对象。
    失败 step 抛出的错误类型由 `interrupted_types` 声明；默认使用
    `rl_agent.terraria_env.EpisodeInterrupted`。
    """
    if type(steps) is not int or steps < 0:
        raise ValueError("steps must be a non-negative integer")
    if not callable(policy_fn):
        raise TypeError("policy_fn must be callable")

    if hasattr(step_fn_or_env, "reset") and hasattr(step_fn_or_env, "step"):
        env = step_fn_or_env
        step_call: Callable[[Any], Any] = env.step
        reset_call: Callable[[], Any] = env.reset
        reset_source = env
    elif callable(step_fn_or_env):
        if reset_fn is None:
            raise ValueError("reset_fn is required when step_fn_or_env is a plain callable")
        env = None
        step_call = step_fn_or_env
        reset_call = reset_fn
        reset_source = None
    else:
        raise TypeError("step_fn_or_env must be an env with reset()/step() or a callable step_fn")

    if interrupted_types is None:
        caught: tuple[type[BaseException], ...] = default_interrupted_types()
    else:
        caught = tuple(interrupted_types)
    for exc_type in caught:
        if not (isinstance(exc_type, type) and issubclass(exc_type, BaseException)):
            raise TypeError("interrupted_types must contain exception classes")

    if max_fragments is None:
        max_fragments = 2 * max(steps, 1) + 2
    if type(max_fragments) is not int or max_fragments < 1:
        raise ValueError("max_fragments must be a positive integer")

    fragments: list[RolloutFragment] = []
    collected = 0
    while collected < steps:
        if len(fragments) >= max_fragments:
            raise RolloutError("too_many_fragments: environment kept interrupting without usable transitions")
        reset_result = reset_call()
        observation, reset_info = _normalize_reset(reset_result)
        fragment = RolloutFragment(
            index=len(fragments),
            versions=_fragment_versions(reset_source, reset_info, versions),
            reset_info=dict(reset_info),
        )
        appended = False
        while collected < steps:
            action = policy_fn(observation)
            try:
                step_result = step_call(action)
            except caught as exc:
                fragment.interruption = type(exc).__name__ + ": " + _interruption_reason(exc)
                fragment.complete = False
                fragment.end_reason = "interruption"
                fragments.append(fragment)
                appended = True
                break
            if not isinstance(step_result, tuple) or len(step_result) != 5:
                raise RolloutError("invalid_step_result: expected (observation, reward, terminated, truncated, info)")
            observation, reward, terminated, truncated, info = step_result
            if not isinstance(info, Mapping):
                raise RolloutError("invalid_step_result: info must be a mapping")
            reward_value = float(reward)
            if not math.isfinite(reward_value):
                raise RolloutError("invalid_step_result: reward must be finite")
            terminated_flag = bool(terminated)
            truncated_flag = bool(truncated)
            terminal = info.get("terminal_observation")
            fragment.steps.append(RolloutStep(
                observation=observation,
                action=action,
                reward=reward_value,
                terminated=terminated_flag,
                truncated=truncated_flag,
                terminal_observation=terminal,
                info=dict(info),
            ))
            collected += 1
            if terminated_flag or truncated_flag:
                fragment.complete = True
                end_reason = info.get("end_reason")
                fragment.end_reason = end_reason if isinstance(end_reason, str) and end_reason else (
                    "terminated" if terminated_flag else "truncated")
                fragments.append(fragment)
                appended = True
                break
        if not appended:
            # 预算耗尽：保留部分片段用于诊断/未来训练，但绝不跨片段拼接或补步。
            fragment.complete = False
            fragment.end_reason = "step_budget"
            fragments.append(fragment)
    return fragments
