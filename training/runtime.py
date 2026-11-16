"""training/ 到 rl_agent 运行时对象的惰性适配层（唯一集成缝）。

训练侧不在导入期硬依赖 P03-T04 的观察层新模块（`rl_agent.policy_observation`、
`rl_agent.task_admission` 等）：这些模块由 T5 并发交付，因此这里按需导入，
使 config / rollout 等纯训练单测可以离线运行。最终集成/验收路径仍然调用真实模块：

- `resolve_runtime_versions()` 读取真实版本常量并做一致性校验；
- `build_policy_observation()` / `policy_observation_space()` / `policy_mask_indices()`
  直接转调真实策略观测模块，训练侧不复制布局或归一化逻辑。

任何模块缺失/符号缺失/版本不自洽都抛 `RuntimeUnavailable`，由 preflight/readiness
显式报告 integration-pending，禁止静默降级。
"""
from __future__ import annotations

import importlib
from dataclasses import dataclass
from functools import lru_cache
from types import ModuleType
from typing import Any, Mapping

V1_LAYOUT_MODULE = "rl_agent.observation_layout"
V2_LAYOUT_MODULE = "rl_agent.observation_v2_layout"
QUALITY_MODULE = "rl_agent.observation_quality"
ADMISSION_MODULE = "rl_agent.task_admission"
POLICY_MODULE = "rl_agent.policy_observation"
TCP_MODULE = "rl_agent.tcp_client"

OBSERVATION_VERSIONS = ("v1", "v2")
KNOWN_CONTRACTS = ("legacy-v1-1", "movement-validation-1", "movement-generalization-1")


class RuntimeUnavailable(RuntimeError):
    """rl_agent 运行时模块/常量不可用：训练侧必须显式报告，不得用本地副本替代。"""


@lru_cache(maxsize=None)
def _import_module(module_name: str) -> ModuleType:
    try:
        return importlib.import_module(module_name)
    except Exception as exc:  # ImportError / SyntaxError / 依赖缺失 / 循环导入
        raise RuntimeUnavailable(
            f"cannot import {module_name}: {type(exc).__name__}: {exc}"
        ) from exc


def _required(module: ModuleType, name: str) -> Any:
    try:
        return getattr(module, name)
    except AttributeError:
        raise RuntimeUnavailable(
            f"{module.__name__} is missing required symbol {name!r} (integration pending)"
        ) from None


def v1_layout_module() -> ModuleType:
    return _import_module(V1_LAYOUT_MODULE)


def v2_layout_module() -> ModuleType:
    return _import_module(V2_LAYOUT_MODULE)


def quality_module() -> ModuleType:
    return _import_module(QUALITY_MODULE)


def admission_module() -> ModuleType:
    return _import_module(ADMISSION_MODULE)


def policy_module() -> ModuleType:
    return _import_module(POLICY_MODULE)


def tcp_module() -> ModuleType:
    return _import_module(TCP_MODULE)


@dataclass(frozen=True)
class RuntimeVersions:
    """真实运行时常量快照；由 `resolve_runtime_versions()` 解析，禁止手写等价副本。"""

    observation_schema_v1: str
    observation_schema_v2: str
    quality_schema: str
    admission_schema: str
    policy_schema: str
    normalization_version: str
    policy_dimension: int
    v1_dimension: int
    v2_dimension: int
    task_state_offset: int
    task_state_length: int
    contract_versions: Mapping[str, str]

    def observation_schema(self, observation_version: str) -> str:
        if observation_version == "v1":
            return self.observation_schema_v1
        if observation_version == "v2":
            return self.observation_schema_v2
        raise ValueError("unknown observation_version: " + repr(observation_version))

    def observation_dimension(self, observation_version: str) -> int:
        """环境返回给训练侧的观测维度：v1 为原始 2755 向量，v2 为策略观测 3493。"""
        if observation_version == "v1":
            return self.v1_dimension
        if observation_version == "v2":
            return self.policy_dimension
        raise ValueError("unknown observation_version: " + repr(observation_version))

    def contract_observation_version(self, contract: str) -> str:
        try:
            return self.contract_versions[contract]
        except KeyError:
            raise ValueError(
                "unknown task contract: " + repr(contract) + "; known=" + repr(tuple(self.contract_versions))
            ) from None


@lru_cache(maxsize=None)
def resolve_runtime_versions() -> RuntimeVersions:
    """解析并校验真实运行时常量；失败抛 RuntimeUnavailable。"""
    v1 = v1_layout_module()
    v2 = v2_layout_module()
    admission = admission_module()
    policy = policy_module()

    observation_schema_v1 = str(_required(v1, "SCHEMA"))
    v1_dimension = int(_required(v1, "DIMENSION"))
    observation_schema_v2 = str(_required(v2, "SCHEMA"))
    v2_dimension = int(_required(v2, "DIMENSION"))
    quality_schema = str(_required(v2, "QUALITY_SCHEMA"))
    admission_schema = str(_required(admission, "ADMISSION_SCHEMA"))
    policy_schema = str(_required(policy, "POLICY_SCHEMA"))
    normalization_version = str(_required(policy, "NORMALIZATION_VERSION"))
    policy_dimension = int(_required(policy, "POLICY_DIMENSION"))
    task_state_offset = int(_required(policy, "TASK_STATE_OFFSET"))
    task_state_length = int(_required(policy, "TASK_STATE_LENGTH"))

    contract_versions: dict[str, str] = {}
    for contract in KNOWN_CONTRACTS:
        try:
            contract_versions[contract] = str(admission.contract_observation_version(contract))
        except Exception as exc:
            raise RuntimeUnavailable(
                f"task_admission.contract_observation_version({contract!r}) failed: "
                f"{type(exc).__name__}: {exc}"
            ) from exc
    unknown = {version for version in contract_versions.values()} - set(OBSERVATION_VERSIONS)
    if unknown:
        raise RuntimeUnavailable("task_admission returned unknown observation versions: " + repr(sorted(unknown)))

    if task_state_offset != v2_dimension:
        raise RuntimeUnavailable(
            f"policy TASK_STATE_OFFSET ({task_state_offset}) != V2 dimension ({v2_dimension})"
        )
    if policy_dimension != v2_dimension + task_state_length:
        raise RuntimeUnavailable(
            f"POLICY_DIMENSION ({policy_dimension}) != V2 dimension + task state length "
            f"({v2_dimension} + {task_state_length})"
        )
    if not policy_schema or not normalization_version or not quality_schema or not admission_schema:
        raise RuntimeUnavailable("empty runtime schema/version identifier")

    return RuntimeVersions(
        observation_schema_v1=observation_schema_v1,
        observation_schema_v2=observation_schema_v2,
        quality_schema=quality_schema,
        admission_schema=admission_schema,
        policy_schema=policy_schema,
        normalization_version=normalization_version,
        policy_dimension=policy_dimension,
        v1_dimension=v1_dimension,
        v2_dimension=v2_dimension,
        task_state_offset=task_state_offset,
        task_state_length=task_state_length,
        contract_versions=contract_versions,
    )


# --- 策略观测转调（训练侧不复制布局/归一化） ---------------------------------


def build_policy_observation(snapshot_v2, task_state) -> Any:
    """转调真实 `rl_agent.policy_observation.build_policy_observation`。"""
    return policy_module().build_policy_observation(snapshot_v2, task_state)


def policy_observation_space() -> Any:
    return policy_module().policy_observation_space()


def policy_mask_indices() -> tuple[int, ...]:
    """只读二进制掩码扁平索引；真实模块返回 numpy 数组，这里转成不可变 tuple。"""
    helper = _required(policy_module(), "policy_mask_indices")
    indices = helper() if callable(helper) else helper
    result = tuple(int(index) for index in indices)
    if not result:
        raise RuntimeUnavailable("policy_mask_indices() returned no mask indices")
    versions = resolve_runtime_versions()
    if min(result) < 0 or max(result) >= versions.policy_dimension:
        raise RuntimeUnavailable("policy mask index outside POLICY_DIMENSION")
    return result


def policy_layout() -> dict:
    return policy_module().policy_layout()


def make_task_state(**fields: Any) -> Any:
    """构造真实 `policy_observation.TaskState`（字段名由 MASTER-SPEC §8 固定）。"""
    task_state_cls = _required(policy_module(), "TaskState")
    return task_state_cls(**fields)


# --- V2 快照构造 / 准入转调（供 synthetic.py 使用） --------------------------


def decode_v2_payload(payload: bytes) -> tuple[dict, tuple[float, ...], Any]:
    """转调真实 `tcp_client.decode_v2_snapshot`；返回 (metadata, values, quality)。"""
    decode = _required(tcp_module(), "decode_v2_snapshot")
    return decode(payload)


def make_observation_v2(metadata: dict, values: tuple[float, ...], quality: Any) -> Any:
    """构造真实 `tcp_client.ObservationV2`（synthetic 离线快照）。"""
    observation_cls = _required(tcp_module(), "ObservationV2")
    return observation_cls(metadata=metadata, values=tuple(values), quality=quality)


def evaluate_admission(snapshot, contract: str, *, required_fingerprint: str | None = None) -> Any:
    """转调真实 `rl_agent.task_admission.evaluate`；返回 AdmissionDecision。"""
    evaluate = _required(admission_module(), "evaluate")
    return evaluate(snapshot, contract, required_fingerprint=required_fingerprint)


def admission_decision_dict(decision: Any) -> dict:
    """把 AdmissionDecision 转成 JSON 友好的诊断字段（info["admission"]）。"""
    return {
        "contract": decision.contract,
        "contract_version": decision.contract_version,
        "observation_version": decision.observation_version,
        "eligible": decision.eligible,
        "reason_codes": list(decision.reason_codes),
        "ignored_group_errors": list(decision.ignored_group_errors),
        "configuration_fingerprint": decision.configuration_fingerprint,
    }
