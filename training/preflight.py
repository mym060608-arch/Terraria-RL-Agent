"""训练前预检查（PreflightReport）：接口、维度、掩码、终态、info 版本、单实例。

说明：
- `preflight(env, config)` 会真实调用 `reset()/step()` 少量样本（默认 8 步）并在真实环境中
  向目标方向发送动作；因此**只应在安全/已授权场景**对真实游戏环境运行。离线 readiness
  使用 `preflight_synthetic(config)`，不启动游戏、不建立 TCP 连接。
- 检查项名称（`checks[*].name`）是稳定接口，供报告/回归断言使用。
- 失败不抛异常（除参数错误外），统一返回 `PreflightReport(ok=False, errors=[...])` 供 CLI
  以非零返回码报告。
"""
from __future__ import annotations

import math
from dataclasses import dataclass, field
from typing import Any, Callable, Mapping

import gymnasium as gym
import numpy as np

from . import runtime
from .experiment import ExperimentConfig
from .synthetic import SyntheticMovementEnv

V1_VALIDITY_START = 2746
V1_VALIDITY_LENGTH = 9


@dataclass(frozen=True)
class CheckResult:
    name: str
    ok: bool
    detail: str = ""
    applicable: bool = True

    def to_dict(self) -> dict:
        return {"name": self.name, "ok": bool(self.ok), "detail": self.detail,
                "applicable": bool(self.applicable)}


@dataclass
class PreflightReport:
    ok: bool
    checks: list[CheckResult] = field(default_factory=list)
    errors: list[str] = field(default_factory=list)
    synthetic: bool = False

    def to_dict(self) -> dict:
        return {
            "ok": bool(self.ok),
            "synthetic": bool(self.synthetic),
            "checks": [check.to_dict() for check in self.checks],
            "errors": list(self.errors),
        }

    def failures(self) -> list[str]:
        return list(self.errors)


class _Recorder:
    def __init__(self) -> None:
        self.checks: list[CheckResult] = []
        self._index: dict[str, int] = {}

    def add(self, name: str, ok: bool, detail: str = "", applicable: bool = True) -> None:
        self.checks.append(CheckResult(name, bool(ok), str(detail), bool(applicable)))

    def add_once(self, name: str, ok: bool, detail: str = "", applicable: bool = True) -> None:
        """同名检查只保留一条；后续样本失败时覆盖为失败（前一步成功不能掩盖终态错误）。"""
        if name in self._index:
            index = self._index[name]
            existing = self.checks[index]
            if ok or not existing.ok:
                return
            self.checks[index] = CheckResult(name, False, str(detail), bool(applicable))
            return
        self._index[name] = len(self.checks)
        self.add(name, ok, detail, applicable)


def _finalize(checks: list[CheckResult], *, synthetic: bool = False) -> PreflightReport:
    errors = ["{}: {}".format(check.name, check.detail)
              for check in checks if check.applicable and not check.ok]
    return PreflightReport(ok=not errors, checks=list(checks), errors=errors, synthetic=synthetic)


def _default_policy(config: ExperimentConfig) -> Callable[[Any], int]:
    action = 2 if config.reward.direction == 1 else 1
    return lambda _observation: action


def _check_observation(rec: _Recorder, observation: Any, *, expected_dimension: int,
                       observation_version: str, observation_space: Any) -> None:
    is_array = isinstance(observation, np.ndarray)
    rec.add_once("observation_is_ndarray", is_array, type(observation).__name__)
    if not is_array:
        rec.add_once("observation_dimension", False, "observation is not an ndarray")
        rec.add_once("observation_dtype_float32", False, "observation is not an ndarray")
        rec.add_once("observation_finite", False, "observation is not an ndarray")
        rec.add_once("observation_space_contains", False, "observation is not an ndarray")
        rec.add_once("mask_binary" if observation_version == "v2" else "validity_binary", False,
                     "observation is not an ndarray")
        return
    array = np.asarray(observation)
    rec.add_once("observation_dimension", array.ndim == 1 and array.shape[0] == expected_dimension,
                 "shape=" + str(array.shape) + " expected=(" + str(expected_dimension) + ",)")
    rec.add_once("observation_dtype_float32", array.dtype == np.float32, str(array.dtype))
    rec.add_once("observation_finite", bool(np.isfinite(array.astype(np.float64, copy=False)).all()),
                 "non-finite values present" if not bool(np.isfinite(array.astype(np.float64, copy=False)).all()) else "")
    if observation_space is not None:
        try:
            contains = bool(observation_space.contains(array.astype(np.float32, copy=False)))
        except Exception as exc:  # pragma: no cover - defensive
            contains = False
            detail = type(exc).__name__ + ": " + str(exc)
        else:
            detail = ""
        rec.add_once("observation_space_contains", contains, detail)
    if array.ndim == 1 and array.size >= expected_dimension:
        if observation_version == "v2":
            try:
                indices = runtime.policy_mask_indices()
            except runtime.RuntimeUnavailable as exc:
                rec.add_once("mask_binary", False, str(exc))
            else:
                mask_values = array[np.asarray(indices, dtype=np.int64)]
                valid = bool(np.all((mask_values == 0.0) | (mask_values == 1.0)))
                rec.add_once("mask_binary", valid,
                             "mask_count=" + str(len(indices)) if valid else "non-binary mask values")
        else:
            validity = array[V1_VALIDITY_START:V1_VALIDITY_START + V1_VALIDITY_LENGTH]
            valid = bool(len(validity) == V1_VALIDITY_LENGTH
                         and np.all((validity == 0.0) | (validity == 1.0)))
            rec.add_once("validity_binary", valid, "V1 validity segment must be 0/1")


def _check_terminal_observation(rec: _Recorder, info: Any, *, expected_dimension: int,
                                observation_space: Any) -> None:
    terminal = info.get("terminal_observation") if isinstance(info, Mapping) else None
    if not isinstance(terminal, np.ndarray):
        rec.add("terminal_observation", False, "info['terminal_observation'] missing or not ndarray")
        return
    array = np.asarray(terminal)
    dimension_ok = array.ndim == 1 and array.shape[0] == expected_dimension
    finite_ok = bool(np.isfinite(array.astype(np.float64, copy=False)).all())
    space_ok = True
    if observation_space is not None:
        try:
            space_ok = bool(observation_space.contains(array.astype(np.float32, copy=False)))
        except Exception:
            space_ok = False
    detail = ""
    if not dimension_ok:
        detail = "terminal shape=" + str(array.shape) + " expected=(" + str(expected_dimension) + ",)"
    elif not finite_ok:
        detail = "terminal observation contains non-finite values"
    elif not space_ok:
        detail = "terminal observation outside observation_space"
    rec.add("terminal_observation", dimension_ok and finite_ok and space_ok, detail)


def _check_info(rec: _Recorder, info: Any, config: ExperimentConfig,
                runtime_versions: runtime.RuntimeVersions) -> None:
    if not isinstance(info, Mapping):
        rec.add_once("info_is_mapping", False, type(info).__name__)
        return
    rec.add_once("info_is_mapping", True)
    version = config.env.observation_version
    observed_version = info.get("observation_version")
    rec.add_once("info_observation_version", observed_version == version,
                 "info=" + repr(observed_version) + " config=" + repr(version))
    rec.add_once("info_task_contract", info.get("task_contract") == config.env.task_contract,
                 "info=" + repr(info.get("task_contract")))
    if version == "v2":
        rec.add_once("info_policy_schema", info.get("policy_schema") == runtime_versions.policy_schema,
                     "info=" + repr(info.get("policy_schema")))
        rec.add_once("info_policy_normalization",
                     info.get("policy_normalization") == runtime_versions.normalization_version,
                     "info=" + repr(info.get("policy_normalization")))
        admission = info.get("admission")
        admitted = (isinstance(admission, Mapping)
                    and admission.get("contract") == config.env.task_contract
                    and admission.get("eligible") is True
                    and isinstance(admission.get("reason_codes"), (list, tuple)))
        rec.add_once("info_admission", admitted, "admission=" + repr(admission))
    else:
        rec.add_once("info_policy_schema", True, "v1 legacy info has no policy fields", applicable=False)
        rec.add_once("info_policy_normalization", True, "v1 legacy info has no policy fields", applicable=False)
        admission = info.get("admission")
        rec.add_once("info_admission", admission is None or isinstance(admission, Mapping),
                     "admission=" + repr(admission))
    quality_summary = info.get("quality_summary")
    rec.add_once("info_quality_summary",
                 isinstance(quality_summary, Mapping) and "capture_fault" in quality_summary,
                 "quality_summary=" + repr(quality_summary))


def preflight(env: Any, config: ExperimentConfig, *, sample_steps: int = 8,
              policy_fn: Callable[[Any], Any] | None = None,
              runtime_versions: runtime.RuntimeVersions | None = None) -> PreflightReport:
    if not isinstance(config, ExperimentConfig):
        raise TypeError("config must be training.experiment.ExperimentConfig")
    if type(sample_steps) is not int or sample_steps < 1:
        raise ValueError("sample_steps must be a positive integer")

    rec = _Recorder()
    try:
        resolved = runtime_versions if runtime_versions is not None else runtime.resolve_runtime_versions()
    except runtime.RuntimeUnavailable as exc:
        rec.add("runtime_available", False, str(exc))
        return _finalize(rec.checks)

    record_fingerprint = getattr(config, "fingerprint", None)
    rec.add("runtime_available", True,
            "policy_schema=" + resolved.policy_schema + " normalization=" + resolved.normalization_version)
    try:
        config.validate(runtime_versions=resolved)
    except Exception as exc:
        rec.add("config_valid", False, type(exc).__name__ + ": " + str(exc))
        return _finalize(rec.checks)
    rec.add("config_valid", True,
            "fingerprint=" + (record_fingerprint() if callable(record_fingerprint) else "n/a"))

    expected_dimension = resolved.observation_dimension(config.env.observation_version)
    rec.add("observation_dimension_expected", True,
            config.env.observation_version + " -> " + str(expected_dimension))

    missing = [name for name in ("reset", "step") if not callable(getattr(env, name, None))]
    rec.add("gymnasium_interface", not missing,
            "missing callable: " + ",".join(missing) if missing else "reset/step callable")
    action_space = getattr(env, "action_space", None)
    rec.add("action_space_discrete_3",
            isinstance(action_space, gym.spaces.Discrete) and getattr(action_space, "n", None) == 3,
            "action_space=" + type(action_space).__name__)
    observation_space = getattr(env, "observation_space", None)
    space_ok = (isinstance(observation_space, gym.spaces.Box)
                and tuple(observation_space.shape) == (expected_dimension,)
                and np.dtype(observation_space.dtype) == np.float32)
    rec.add("observation_space", space_ok,
            "space=" + str(getattr(observation_space, "shape", None))
            + " dtype=" + str(getattr(observation_space, "dtype", None)))
    num_envs = getattr(env, "num_envs", 1)
    rec.add("single_game_instance", config.env.num_envs == 1 and num_envs == 1,
            "config.num_envs=" + repr(config.env.num_envs) + " env.num_envs=" + repr(num_envs))
    env_version = getattr(env, "observation_version", None)
    rec.add("env_observation_version", env_version is None or env_version == config.env.observation_version,
            "env=" + repr(env_version))
    env_contract = getattr(env, "task_contract", None)
    rec.add("env_task_contract", env_contract is None or env_contract == config.env.task_contract,
            "env=" + repr(env_contract))
    if missing:
        return _finalize(rec.checks)

    try:
        reset_result = env.reset(seed=config.seed)
    except Exception as exc:
        rec.add("reset", False, type(exc).__name__ + ": " + str(exc))
        return _finalize(rec.checks)
    rec.add("reset", True)
    reset_pair = isinstance(reset_result, tuple) and len(reset_result) == 2
    rec.add("reset_returns_pair", reset_pair,
            "type=" + type(reset_result).__name__)
    if not reset_pair:
        return _finalize(rec.checks)
    observation, info = reset_result
    _check_observation(rec, observation, expected_dimension=expected_dimension,
                       observation_version=config.env.observation_version,
                       observation_space=observation_space)
    _check_info(rec, info, config, resolved)

    seen_terminal = False
    blocked = False
    policy = policy_fn if policy_fn is not None else _default_policy(config)
    for _ in range(sample_steps):
        try:
            action = policy(observation)
        except Exception as exc:
            rec.add("policy_action", False, type(exc).__name__ + ": " + str(exc))
            blocked = True
            break
        if not isinstance(action_space, gym.spaces.Discrete) or not action_space.contains(action):
            rec.add("policy_action", False, "policy action outside action_space: " + repr(action))
            blocked = True
            break
        rec.add_once("policy_action", True)
        try:
            step_result = env.step(action)
        except Exception as exc:
            rec.add("step", False, type(exc).__name__ + ": " + str(exc))
            blocked = True
            break
        rec.add_once("step", True)
        five_tuple = isinstance(step_result, tuple) and len(step_result) == 5
        rec.add_once("step_returns_five_tuple", five_tuple, "type=" + type(step_result).__name__)
        if not five_tuple:
            blocked = True
            break
        observation, reward, terminated, truncated, info = step_result
        reward_ok = (type(reward) is not bool and isinstance(reward, (int, float))
                     and math.isfinite(float(reward)))
        rec.add_once("reward_numeric", reward_ok, "reward=" + repr(reward))
        rec.add_once("terminated_type", isinstance(terminated, (bool, np.bool_)), type(terminated).__name__)
        rec.add_once("truncated_type", isinstance(truncated, (bool, np.bool_)), type(truncated).__name__)
        terminated_flag = bool(terminated)
        truncated_flag = bool(truncated)
        rec.add_once("terminated_truncated_exclusive", not (terminated_flag and truncated_flag),
                     "terminated=" + str(terminated_flag) + " truncated=" + str(truncated_flag))
        _check_observation(rec, observation, expected_dimension=expected_dimension,
                           observation_version=config.env.observation_version,
                           observation_space=observation_space)
        _check_info(rec, info, config, resolved)
        if terminated_flag or truncated_flag:
            seen_terminal = True
            _check_terminal_observation(rec, info, expected_dimension=expected_dimension,
                                        observation_space=observation_space)
            break
    if not seen_terminal and not blocked:
        rec.add("terminal_observation", True,
                "terminal state not observed within sample_steps=" + str(sample_steps), applicable=False)
    return _finalize(rec.checks)


def preflight_synthetic(config: ExperimentConfig, *, sample_steps: int = 8,
                        policy_fn: Callable[[Any], Any] | None = None,
                        runtime_versions: runtime.RuntimeVersions | None = None,
                        env: SyntheticMovementEnv | None = None) -> PreflightReport:
    """离线预检查：使用 `SyntheticMovementEnv`，不连接游戏、不启动训练。"""
    if not isinstance(config, ExperimentConfig):
        raise TypeError("config must be training.experiment.ExperimentConfig")
    checks: list[CheckResult] = []
    owned_env = env is None
    if env is None:
        try:
            env = SyntheticMovementEnv(config)
        except Exception as exc:
            checks.append(CheckResult("synthetic_env_construct", False,
                                      type(exc).__name__ + ": " + str(exc)))
            return _finalize(checks, synthetic=True)
        checks.append(CheckResult("synthetic_env_construct", True, type(env).__name__))
    checks.append(CheckResult("synthetic_marker", getattr(env, "is_synthetic", False) is True,
                              "SyntheticMovementEnv.is_synthetic=True"))
    checks.append(CheckResult("synthetic_no_network", not hasattr(env, "client"),
                              "synthetic env has no BridgeClient"))
    try:
        report = preflight(env, config, sample_steps=sample_steps, policy_fn=policy_fn,
                           runtime_versions=runtime_versions)
    finally:
        if owned_env:
            try:
                env.close()
            except Exception:
                pass
    all_checks = checks + report.checks
    return _finalize(all_checks, synthetic=True)


def main():
    """默认纯离线；不通过隐式连接改变真实游戏授权。"""
    import argparse
    import json
    import sys
    from pathlib import Path
    from .toolkit_config import load
    from .session import dependencies, checkpoint_metadata
    parser = argparse.ArgumentParser()
    parser.add_argument("--config", default="training/configs/ppo-offline.json")
    parser.add_argument("--checkpoint")
    parser.add_argument("--probe-game", action="store_true",
                        help="显式进行一次真实 reset 检查，无动作；关闭连接会撤销该会话授权")
    args = parser.parse_args()
    try:
        config = load(args.config)
        report = preflight_synthetic(config.validate()).to_dict()
        if args.checkpoint:
            checkpoint_metadata(args.checkpoint, config)
        deps = dependencies()
        output = Path(config.output_dir)
        ancestor = output.resolve()
        while not ancestor.exists():
            ancestor = ancestor.parent
        import os
        writable = os.access(ancestor, os.W_OK)
        result = {"offline": report, "dependencies": deps, "framework_installed": all(deps.values()),
                  "python": sys.version, "output_parent_writable": writable,
                  "game_connection": "not_checked", "authorization": "not_checked",
                  "note": "离线检查不等于真实游戏准备就绪；游戏 reset 才核验当前会话授权"}
        if args.probe_game:
            from dataclasses import replace
            from .session import make_env, await_authorization
            game_config = replace(config, backend="game")
            env = make_env(game_config)
            try:
                await_authorization(env, game_config)
                env.reset()
                result.update(game_connection="verified_at_probe", authorization="valid_at_probe_only")
            except Exception as exc:
                result.update(game_connection="probe_failed", authorization="not_verified", game_error=str(exc))
            finally:
                env.close()
            result["note"] = "探测连接已关闭；正式训练的新连接需重新人工授权。"
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return 0 if report["ok"] and writable and result["game_connection"] != "probe_failed" else 1
    except (ValueError, TypeError, RuntimeError, OSError) as exc:
        parser.exit(2, str(exc) + "\n")


if __name__ == "__main__":
    raise SystemExit(main())
