"""训练实验配置（`experiment-config-1`）：单实例限制、版本追溯、可指纹化。

设计要点（MASTER-SPEC §10.2）：
- 所有版本字符串必须与运行时真实常量一致（`training.runtime`），未知 schema 版本
  或合同/观测/策略/归一化版本不匹配一律 `ExperimentConfigError`（ValueError 子类）。
- 单个游戏实例：`env.num_envs` 固定 1，不提供并行多环境配置。
- `fingerprint()` 为规范化 JSON 的 sha256；`model_version()` 由“配置指纹 + 代码修订 +
  版本集合”派生的稳定短哈希。`model.version` 是训练产物标签，**不参与自身推导**
  （否则会自引用），且非空时必须等于推导值，用于追溯。
- 代码修订通过只读 `git rev-parse HEAD` / `git status --porcelain` 尽力获取；
  git 不可用时记为 `unknown` 且 `dirty=True`（不确定按脏工作区处理）。
"""
from __future__ import annotations

import datetime
import hashlib
import json
import math
import re
import subprocess
from dataclasses import dataclass, replace
from pathlib import Path
from typing import Any

from . import runtime

EXPERIMENT_SCHEMA = "experiment-config-1"
ACTION_PROTOCOL = "tcp-action-v2"
CONTROL_PROTOCOL = "remote-actions-1"
FIXED_NUM_ENVS = 1
OBSERVATION_VERSIONS = ("v1", "v2")

_FINGERPRINT_RE = re.compile(r"equipment-v1:[0-9A-Fa-f]+")
_MAX_SEED = 2**32 - 1
_UTC_RE = re.compile(r"(Z|[+-]00:00)$")

_TOP_LEVEL_KEYS = frozenset((
    "schema", "name", "seed", "env", "reward", "policy", "versions", "model", "reproducibility",
))
_ENV_KEYS = frozenset((
    "num_envs", "port", "action_ticks", "max_episode_steps", "timeout",
    "observation_version", "task_contract", "required_fingerprint",
))
_REWARD_KEYS = frozenset(("direction", "target_distance_px", "max_step_displacement_px"))
_POLICY_KEYS = frozenset(("policy_observation_version", "normalization_version"))
_VERSION_KEYS = frozenset((
    "observation_schema", "quality_schema", "admission_schema", "action_protocol",
    "control", "game_version", "tmodloader_version",
))
_MODEL_KEYS = frozenset(("policy_id", "version"))
_REPRO_KEYS = frozenset(("code_revision", "dirty", "created_at_utc"))


class ExperimentConfigError(ValueError):
    """配置结构/取值/版本不合法；`code` 为稳定错误码，供 CLI 分类与测试断言。"""

    def __init__(self, code: str, detail: str = ""):
        super().__init__(code if not detail else code + ": " + detail)
        self.code = code
        self.detail = detail


def _fail(code: str, detail: str = "") -> None:
    raise ExperimentConfigError(code, detail)


# --- 严格 JSON 结构读取 -------------------------------------------------------


def _mapping(value: Any, where: str, keys: frozenset[str]) -> dict:
    if not isinstance(value, dict):
        _fail("invalid_config", where + " must be a JSON object")
    actual = frozenset(value.keys())
    if actual != keys:
        _fail("invalid_config",
              where + " keys mismatch: missing=" + repr(sorted(keys - actual))
              + " unknown=" + repr(sorted(actual - keys)))
    return value


def _string(value: Any, where: str, *, allow_empty: bool = False) -> str:
    if not isinstance(value, str) or (not allow_empty and not value):
        _fail("invalid_config", where + " must be a non-empty string")
    return value


def _integer(value: Any, where: str, minimum: int, maximum: int) -> int:
    if type(value) is not int or not minimum <= value <= maximum:
        _fail("invalid_config", f"{where} must be an integer in [{minimum}, {maximum}]")
    return value


def _number(value: Any, where: str, *, positive: bool = False) -> float:
    if type(value) not in (int, float):
        _fail("invalid_config", where + " must be a finite number")
    number = float(value)
    if not math.isfinite(number) or (positive and number <= 0):
        _fail("invalid_config", where + " must be a finite " + ("positive " if positive else "") + "number")
    return number


def _boolean(value: Any, where: str) -> bool:
    if type(value) is not bool:
        _fail("invalid_config", where + " must be a boolean")
    return value


def _timestamp(value: Any, where: str) -> str:
    text = _string(value, where)
    if not _UTC_RE.search(text):
        _fail("invalid_config", where + " must be an ISO-8601 UTC timestamp ending in Z or +00:00")
    try:
        parsed = datetime.datetime.fromisoformat(text.replace("Z", "+00:00"))
    except ValueError:
        _fail("invalid_config", where + " is not parseable as ISO-8601")
    if parsed.tzinfo is None:
        _fail("invalid_config", where + " must carry a UTC offset")
    return text


# --- 嵌套配置 -----------------------------------------------------------------


@dataclass(frozen=True)
class EnvSettings:
    num_envs: int
    port: int
    action_ticks: int
    max_episode_steps: int
    timeout: float
    observation_version: str
    task_contract: str
    required_fingerprint: str | None

    @classmethod
    def from_dict(cls, data: Any) -> "EnvSettings":
        obj = _mapping(data, "env", _ENV_KEYS)
        fingerprint = obj["required_fingerprint"]
        if fingerprint is not None and (not isinstance(fingerprint, str) or not _FINGERPRINT_RE.fullmatch(fingerprint)):
            _fail("invalid_config", "env.required_fingerprint must be null or 'equipment-v1:<hex>'")
        return cls(
            num_envs=_integer(obj["num_envs"], "env.num_envs", 1, 1),
            port=_integer(obj["port"], "env.port", 1, 65535),
            action_ticks=_integer(obj["action_ticks"], "env.action_ticks", 1, 30),
            max_episode_steps=_integer(obj["max_episode_steps"], "env.max_episode_steps", 1, 10**6),
            timeout=_number(obj["timeout"], "env.timeout", positive=True),
            observation_version=_string(obj["observation_version"], "env.observation_version"),
            task_contract=_string(obj["task_contract"], "env.task_contract"),
            required_fingerprint=fingerprint,
        )

    def to_dict(self) -> dict:
        return {
            "num_envs": self.num_envs,
            "port": self.port,
            "action_ticks": self.action_ticks,
            "max_episode_steps": self.max_episode_steps,
            "timeout": self.timeout,
            "observation_version": self.observation_version,
            "task_contract": self.task_contract,
            "required_fingerprint": self.required_fingerprint,
        }

    def validate(self) -> None:
        if type(self.num_envs) is not int or self.num_envs != FIXED_NUM_ENVS:
            _fail("invalid_single_instance", "env.num_envs must be exactly 1 (single game instance)")
        if type(self.port) is not int or not 1 <= self.port <= 65535:
            _fail("invalid_config", "env.port must be an integer in [1, 65535]")
        if type(self.action_ticks) is not int or not 1 <= self.action_ticks <= 30:
            _fail("invalid_config", "env.action_ticks must be an integer in [1, 30]")
        if type(self.max_episode_steps) is not int or self.max_episode_steps < 1:
            _fail("invalid_config", "env.max_episode_steps must be a positive integer")
        if type(self.timeout) not in (int, float) or not math.isfinite(float(self.timeout)) or not 0 < float(self.timeout) <= 5:
            _fail("invalid_config", "env.timeout must be a finite number in (0, 5]")
        if self.observation_version not in OBSERVATION_VERSIONS:
            _fail("invalid_observation_version", repr(self.observation_version))
        if not isinstance(self.task_contract, str) or not self.task_contract:
            _fail("invalid_config", "env.task_contract must be a non-empty string")
        if self.required_fingerprint is not None:
            if not isinstance(self.required_fingerprint, str) or not _FINGERPRINT_RE.fullmatch(self.required_fingerprint):
                _fail("invalid_config", "env.required_fingerprint must be null or 'equipment-v1:<hex>'")


@dataclass(frozen=True)
class RewardSettings:
    direction: int
    target_distance_px: float
    max_step_displacement_px: float

    @classmethod
    def from_dict(cls, data: Any) -> "RewardSettings":
        obj = _mapping(data, "reward", _REWARD_KEYS)
        return cls(
            direction=_integer(obj["direction"], "reward.direction", -1, 1),
            target_distance_px=_number(obj["target_distance_px"], "reward.target_distance_px", positive=True),
            max_step_displacement_px=_number(obj["max_step_displacement_px"], "reward.max_step_displacement_px", positive=True),
        )

    def to_dict(self) -> dict:
        return {
            "direction": self.direction,
            "target_distance_px": self.target_distance_px,
            "max_step_displacement_px": self.max_step_displacement_px,
        }

    def validate(self) -> None:
        if type(self.direction) is not int or self.direction not in (-1, 1):
            _fail("invalid_config", "reward.direction must be -1 or 1")
        for name in ("target_distance_px", "max_step_displacement_px"):
            value = getattr(self, name)
            if type(value) not in (int, float) or not math.isfinite(float(value)) or float(value) <= 0:
                _fail("invalid_config", "reward." + name + " must be a finite positive number")


@dataclass(frozen=True)
class PolicySettings:
    policy_observation_version: str
    normalization_version: str

    @classmethod
    def from_dict(cls, data: Any) -> "PolicySettings":
        obj = _mapping(data, "policy", _POLICY_KEYS)
        return cls(
            policy_observation_version=_string(obj["policy_observation_version"], "policy.policy_observation_version"),
            normalization_version=_string(obj["normalization_version"], "policy.normalization_version"),
        )

    def to_dict(self) -> dict:
        return {
            "policy_observation_version": self.policy_observation_version,
            "normalization_version": self.normalization_version,
        }

    def validate(self) -> None:
        for name in ("policy_observation_version", "normalization_version"):
            if not isinstance(getattr(self, name), str) or not getattr(self, name):
                _fail("invalid_config", "policy." + name + " must be a non-empty string")


@dataclass(frozen=True)
class VersionSettings:
    observation_schema: str
    quality_schema: str
    admission_schema: str
    action_protocol: str
    control: str
    game_version: str
    tmodloader_version: str

    @classmethod
    def from_dict(cls, data: Any) -> "VersionSettings":
        obj = _mapping(data, "versions", _VERSION_KEYS)
        return cls(**{key: _string(obj[key], "versions." + key) for key in _VERSION_KEYS})

    def to_dict(self) -> dict:
        return {key: getattr(self, key) for key in (
            "observation_schema", "quality_schema", "admission_schema",
            "action_protocol", "control", "game_version", "tmodloader_version",
        )}

    def validate(self) -> None:
        for name in ("observation_schema", "quality_schema", "admission_schema",
                     "action_protocol", "control", "game_version", "tmodloader_version"):
            if not isinstance(getattr(self, name), str) or not getattr(self, name):
                _fail("invalid_config", "versions." + name + " must be a non-empty string")
        if self.action_protocol != ACTION_PROTOCOL:
            _fail("invalid_action_protocol", f"expected {ACTION_PROTOCOL!r}, got {self.action_protocol!r}")
        if self.control != CONTROL_PROTOCOL:
            _fail("invalid_control_protocol", f"expected {CONTROL_PROTOCOL!r}, got {self.control!r}")


@dataclass(frozen=True)
class ModelSettings:
    policy_id: str
    version: str

    @classmethod
    def from_dict(cls, data: Any) -> "ModelSettings":
        obj = _mapping(data, "model", _MODEL_KEYS)
        return cls(
            policy_id=_string(obj["policy_id"], "model.policy_id"),
            version=_string(obj["version"], "model.version", allow_empty=True),
        )

    def to_dict(self) -> dict:
        return {"policy_id": self.policy_id, "version": self.version}

    def validate(self) -> None:
        if not isinstance(self.policy_id, str) or not self.policy_id:
            _fail("invalid_config", "model.policy_id must be a non-empty string")
        if not isinstance(self.version, str):
            _fail("invalid_config", "model.version must be a string (may be empty before stamping)")


@dataclass(frozen=True)
class ReproducibilitySettings:
    code_revision: str
    dirty: bool
    created_at_utc: str

    @classmethod
    def from_dict(cls, data: Any) -> "ReproducibilitySettings":
        obj = _mapping(data, "reproducibility", _REPRO_KEYS)
        return cls(
            code_revision=_string(obj["code_revision"], "reproducibility.code_revision"),
            dirty=_boolean(obj["dirty"], "reproducibility.dirty"),
            created_at_utc=_timestamp(obj["created_at_utc"], "reproducibility.created_at_utc"),
        )

    def to_dict(self) -> dict:
        return {
            "code_revision": self.code_revision,
            "dirty": self.dirty,
            "created_at_utc": self.created_at_utc,
        }

    def validate(self) -> None:
        if not isinstance(self.code_revision, str) or not self.code_revision:
            _fail("invalid_config", "reproducibility.code_revision must be a non-empty string")
        if type(self.dirty) is not bool:
            _fail("invalid_config", "reproducibility.dirty must be a boolean")
        _timestamp(self.created_at_utc, "reproducibility.created_at_utc")


# --- 顶层配置 -----------------------------------------------------------------


@dataclass(frozen=True)
class ExperimentConfig:
    name: str
    seed: int
    env: EnvSettings
    reward: RewardSettings
    policy: PolicySettings
    versions: VersionSettings
    model: ModelSettings
    reproducibility: ReproducibilitySettings
    schema: str = EXPERIMENT_SCHEMA

    # --- JSON 往返 ---
    def to_dict(self) -> dict:
        return {
            "schema": self.schema,
            "name": self.name,
            "seed": self.seed,
            "env": self.env.to_dict(),
            "reward": self.reward.to_dict(),
            "policy": self.policy.to_dict(),
            "versions": self.versions.to_dict(),
            "model": self.model.to_dict(),
            "reproducibility": self.reproducibility.to_dict(),
        }

    @classmethod
    def from_dict(cls, data: Any) -> "ExperimentConfig":
        obj = _mapping(data, "config", _TOP_LEVEL_KEYS)
        schema = obj["schema"]
        if schema != EXPERIMENT_SCHEMA:
            _fail("unsupported_experiment_schema", repr(schema))
        config = cls(
            schema=schema,
            name=_string(obj["name"], "name"),
            seed=_integer(obj["seed"], "seed", 0, _MAX_SEED),
            env=EnvSettings.from_dict(obj["env"]),
            reward=RewardSettings.from_dict(obj["reward"]),
            policy=PolicySettings.from_dict(obj["policy"]),
            versions=VersionSettings.from_dict(obj["versions"]),
            model=ModelSettings.from_dict(obj["model"]),
            reproducibility=ReproducibilitySettings.from_dict(obj["reproducibility"]),
        )
        config._validate_structure()
        return config

    def to_json(self, *, indent: int | None = None) -> str:
        return json.dumps(self.to_dict(), sort_keys=True, indent=indent, ensure_ascii=False)

    @classmethod
    def from_json(cls, text: str) -> "ExperimentConfig":
        try:
            data = json.loads(text)
        except (TypeError, ValueError) as exc:
            raise ExperimentConfigError("invalid_config_json", str(exc)) from exc
        return cls.from_dict(data)

    @classmethod
    def from_file(cls, path: str | Path) -> "ExperimentConfig":
        return load_config(path)

    # --- 指纹 / 模型版本 ---
    def fingerprint(self) -> str:
        payload = self.to_dict()
        payload["model"] = {**payload["model"], "version": ""}
        canonical = json.dumps(payload, sort_keys=True, separators=(",", ":"), ensure_ascii=False)
        return hashlib.sha256(canonical.encode("utf-8")).hexdigest()

    def model_version(self) -> str:
        payload = {
            "schema": EXPERIMENT_SCHEMA,
            "config_fingerprint": self.fingerprint(),
            "code_revision": self.reproducibility.code_revision,
            "versions": self.versions.to_dict(),
            "policy": self.policy.to_dict(),
        }
        canonical = json.dumps(payload, sort_keys=True, separators=(",", ":"), ensure_ascii=False)
        return "mv-" + hashlib.sha256(canonical.encode("utf-8")).hexdigest()[:16]

    def with_reproducibility(self, repo_root: str | Path | None = None) -> "ExperimentConfig":
        """返回带上当前只读 git 状态的新配置（不修改原对象）。"""
        return replace(self, reproducibility=capture_reproducibility(repo_root))

    def stamped(self, repo_root: str | Path | None = None) -> "ExperimentConfig":
        """返回已写入推导 model_version 的新配置（用于生成可追溯实验配置）。"""
        current = self.with_reproducibility(repo_root)
        return replace(current, model=replace(current.model, version=current.model_version()))

    # --- 校验 ---
    def _validate_structure(self) -> None:
        if self.schema != EXPERIMENT_SCHEMA:
            _fail("unsupported_experiment_schema", repr(self.schema))
        if not isinstance(self.name, str) or not self.name:
            _fail("invalid_config", "name must be a non-empty string")
        if len(self.name) > 128:
            _fail("invalid_config", "name must be at most 128 characters")
        if type(self.seed) is not int or not 0 <= self.seed <= _MAX_SEED:
            _fail("invalid_config", f"seed must be an integer in [0, {_MAX_SEED}]")
        self.env.validate()
        self.reward.validate()
        self.policy.validate()
        self.versions.validate()
        self.model.validate()
        self.reproducibility.validate()

    def validate(self, runtime_versions: runtime.RuntimeVersions | None = None) -> None:
        """校验结构 + 与真实运行时常量的一致性；不合法抛 ExperimentConfigError/RuntimeUnavailable。"""
        self._validate_structure()

        resolved = runtime_versions if runtime_versions is not None else runtime.resolve_runtime_versions()
        if self.env.observation_version not in OBSERVATION_VERSIONS:
            _fail("invalid_observation_version", repr(self.env.observation_version))
        try:
            expected_observation = resolved.contract_observation_version(self.env.task_contract)
        except ValueError as exc:
            _fail("unknown_task_contract", str(exc))
        if expected_observation != self.env.observation_version:
            _fail("contract_observation_version_mismatch",
                  f"contract {self.env.task_contract!r} requires {expected_observation}, "
                  f"config declares {self.env.observation_version}")
        if self.env.required_fingerprint is not None:
            if self.env.task_contract == "legacy-v1-1":
                _fail("required_fingerprint_not_supported",
                      "required_fingerprint is only supported by non-legacy contracts")

        expected_schema = resolved.observation_schema(self.env.observation_version)
        if self.versions.observation_schema != expected_schema:
            _fail("observation_schema_mismatch", f"expected {expected_schema!r}, got {self.versions.observation_schema!r}")
        if self.versions.quality_schema != resolved.quality_schema:
            _fail("quality_schema_mismatch", f"expected {resolved.quality_schema!r}, got {self.versions.quality_schema!r}")
        if self.versions.admission_schema != resolved.admission_schema:
            _fail("admission_schema_mismatch", f"expected {resolved.admission_schema!r}, got {self.versions.admission_schema!r}")
        if self.policy.policy_observation_version != resolved.policy_schema:
            _fail("policy_schema_mismatch",
                  f"expected {resolved.policy_schema!r}, got {self.policy.policy_observation_version!r}")
        if self.policy.normalization_version != resolved.normalization_version:
            _fail("normalization_version_mismatch",
                  f"expected {resolved.normalization_version!r}, got {self.policy.normalization_version!r}")

        derived = self.model_version()
        if self.model.version and self.model.version != derived:
            _fail("model_version_stale",
                  f"stored {self.model.version!r} != derived {derived!r} (config changed after stamping)")


# --- 只读 git 追溯 / 文件读写 --------------------------------------------------


def _run_git(repo_root: str | Path | None, args: list[str], timeout: float = 3.0) -> str | None:
    root = Path(repo_root) if repo_root is not None else Path(__file__).resolve().parents[1]
    try:
        completed = subprocess.run(
            ["git", *args],
            cwd=str(root),
            capture_output=True,
            text=True,
            timeout=timeout,
            check=False,
        )
    except (OSError, subprocess.SubprocessError):
        return None
    if completed.returncode != 0:
        return None
    return completed.stdout.strip()


def git_state(repo_root: str | Path | None = None) -> dict:
    """只读 git 状态（best-effort）：不执行任何写操作；不可用时不抛错。"""
    head = _run_git(repo_root, ["rev-parse", "HEAD"])
    status = _run_git(repo_root, ["status", "--porcelain"])
    if head is None:
        return {"code_revision": "unknown", "dirty": True, "available": False}
    return {"code_revision": head, "dirty": bool(status), "available": True}


def capture_reproducibility(repo_root: str | Path | None = None) -> ReproducibilitySettings:
    state = git_state(repo_root)
    created = datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).isoformat().replace("+00:00", "Z")
    return ReproducibilitySettings(
        code_revision=str(state["code_revision"]),
        dirty=bool(state["dirty"]),
        created_at_utc=created,
    )


def load_config(path: str | Path) -> ExperimentConfig:
    try:
        text = Path(path).read_text(encoding="utf-8")
    except OSError as exc:
        raise ExperimentConfigError("config_unreadable", str(exc)) from exc
    return ExperimentConfig.from_json(text)
