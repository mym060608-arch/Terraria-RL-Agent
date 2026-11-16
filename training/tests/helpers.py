"""training/tests 共享夹具（不被 unittest discovery 收集）。"""
from __future__ import annotations

import copy
import pathlib
import sys

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))

from training import experiment, runtime  # noqa: E402

CONFIG_PATH = REPO_ROOT / "training" / "configs" / "movement-v2-offline.json"

# 与 MASTER-SPEC §1/§8 固定标识一致；测试用它注入，避免依赖 rl_agent 模块是否已集成。
FAKE_RUNTIME = runtime.RuntimeVersions(
    observation_schema_v1="observation-v1-proposal-3",
    observation_schema_v2="observation-v2-1",
    quality_schema="observation-quality-1",
    admission_schema="task-admission-1",
    policy_schema="policy-observation-1",
    normalization_version="policy-normalization-1",
    policy_dimension=3493,
    v1_dimension=2755,
    v2_dimension=3487,
    task_state_offset=3487,
    task_state_length=6,
    contract_versions={
        "legacy-v1-1": "v1",
        "movement-validation-1": "v1",
        "movement-generalization-1": "v2",
    },
)


def runtime_available() -> bool:
    try:
        runtime.resolve_runtime_versions()
    except runtime.RuntimeUnavailable:
        return False
    return True


def base_config_dict() -> dict:
    return {
        "schema": "experiment-config-1",
        "name": "movement-v2-offline-smoke",
        "seed": 7,
        "env": {
            "num_envs": 1,
            "port": 7778,
            "action_ticks": 4,
            "max_episode_steps": 200,
            "timeout": 5.0,
            "observation_version": "v2",
            "task_contract": "movement-generalization-1",
            "required_fingerprint": None,
        },
        "reward": {"direction": 1, "target_distance_px": 160.0, "max_step_displacement_px": 256.0},
        "policy": {
            "policy_observation_version": "policy-observation-1",
            "normalization_version": "policy-normalization-1",
        },
        "versions": {
            "observation_schema": "observation-v2-1",
            "quality_schema": "observation-quality-1",
            "admission_schema": "task-admission-1",
            "action_protocol": "tcp-action-v2",
            "control": "remote-actions-1",
            "game_version": "v1.4.4.9",
            "tmodloader_version": "v2026.8.3.0",
        },
        "model": {"policy_id": "synthetic-movement-policy", "version": ""},
        "reproducibility": {
            "code_revision": "unknown",
            "dirty": True,
            "created_at_utc": "2026-11-16T00:00:00Z",
        },
    }


def v1_config_dict() -> dict:
    data = base_config_dict()
    data["env"]["observation_version"] = "v1"
    data["env"]["task_contract"] = "legacy-v1-1"
    data["versions"]["observation_schema"] = "observation-v1-proposal-3"
    return data


def _deep_update(base: dict, updates: dict) -> dict:
    for key, value in updates.items():
        if isinstance(value, dict) and isinstance(base.get(key), dict):
            _deep_update(base[key], value)
        else:
            base[key] = value
    return base


def make_config_dict(**overrides) -> dict:
    return _deep_update(base_config_dict(), copy.deepcopy(overrides))


def make_config(**overrides) -> experiment.ExperimentConfig:
    return experiment.ExperimentConfig.from_dict(make_config_dict(**overrides))


def make_v1_config(**overrides) -> experiment.ExperimentConfig:
    data = _deep_update(v1_config_dict(), copy.deepcopy(overrides))
    return experiment.ExperimentConfig.from_dict(data)
