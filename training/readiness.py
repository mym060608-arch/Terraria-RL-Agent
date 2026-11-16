"""训练就绪检查 CLI（离线，不启动游戏、不启动训练）。

用法（仓库根目录）：

    .venv\\Scripts\\python.exe -m training.readiness --config training/configs/movement-v2-offline.json

行为：加载并校验 `experiment-config-1` 配置 → 解析真实运行时版本常量 → 读取只读 git HEAD
→ 用 `SyntheticMovementEnv` 跑 `preflight_synthetic` → 输出 JSON 报告到 stdout（可选 --output）。

返回码：0 = 就绪；1 = 配置有效但 preflight 未通过；2 = 配置/运行时不可用/内部错误。
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parents[1]
READINESS_SCHEMA = "training-readiness-1"


def _ensure_import_path() -> None:
    """允许从任意工作目录运行；仓库根必须可导入 rl_agent / training。"""
    root = str(REPO_ROOT)
    if root not in sys.path:
        sys.path.insert(0, root)


_ensure_import_path()

from . import experiment, preflight, runtime  # noqa: E402  (path bootstrap must run first)


def _error_report(code: str, detail: str, *, config_path: str | None = None) -> dict:
    report: dict[str, Any] = {
        "schema": READINESS_SCHEMA,
        "ok": False,
        "error": {"code": code, "detail": detail},
    }
    if config_path is not None:
        report["config_path"] = config_path
    return report


def build_report(config_path: str | Path, *, sample_steps: int = 8) -> dict:
    config = experiment.load_config(config_path)
    versions = runtime.resolve_runtime_versions()
    config.validate(runtime_versions=versions)
    git = experiment.git_state(REPO_ROOT)
    config_revision = config.reproducibility.code_revision
    if not git.get("available") or config_revision == "unknown":
        revision_matches: bool | None = None
    else:
        revision_matches = config_revision == git.get("code_revision")

    report = preflight.preflight_synthetic(config, sample_steps=sample_steps, runtime_versions=versions)
    notes = [
        "preflight 使用离线 SyntheticMovementEnv；不代表游戏内行为，真实游戏仍需人工验收。",
        "本命令只检查旧版离线配置；PPO 依赖与训练配置使用 python -m training.preflight 检查。",
        "单游戏实例限制：env.num_envs 固定为 1，不支持并行多环境。",
    ]
    if git.get("dirty"):
        notes.append("工作区存在未提交改动：配置指纹稳定，但实际运行时代码可能与 code_revision 不同。")
    if revision_matches is False:
        notes.append("配置记录的 code_revision 与当前 HEAD 不同（配置文件为历史快照）。")
    if not config.model.version:
        notes.append("model.version 为空；本次报告给出推导的候选 model_version，写入配置后即为追溯标签。")
    return {
        "schema": READINESS_SCHEMA,
        "ok": bool(report.ok),
        "config": {
            "path": str(Path(config_path)),
            "schema": config.schema,
            "name": config.name,
            "seed": config.seed,
            "fingerprint": config.fingerprint(),
            "model_version": config.model_version(),
            "model_version_stored": config.model.version,
            "observation_version": config.env.observation_version,
            "task_contract": config.env.task_contract,
            "num_envs": config.env.num_envs,
            "max_episode_steps": config.env.max_episode_steps,
            "code_revision": config_revision,
            "dirty": config.reproducibility.dirty,
            "created_at_utc": config.reproducibility.created_at_utc,
        },
        "runtime": {
            "policy_schema": versions.policy_schema,
            "normalization_version": versions.normalization_version,
            "policy_dimension": versions.policy_dimension,
            "observation_schema_v1": versions.observation_schema_v1,
            "observation_schema_v2": versions.observation_schema_v2,
            "quality_schema": versions.quality_schema,
            "admission_schema": versions.admission_schema,
            "v1_dimension": versions.v1_dimension,
            "v2_dimension": versions.v2_dimension,
            "contract_versions": dict(versions.contract_versions),
        },
        "reward": config.reward.to_dict(),
        "git": {"code_revision": git.get("code_revision"), "dirty": git.get("dirty"),
                "available": git.get("available")},
        "config_revision_matches_head": revision_matches,
        "preflight": report.to_dict(),
        "notes": notes,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="python -m training.readiness",
        description="Offline training-readiness check for the movement-v2 experiment config.",
    )
    parser.add_argument("--config", required=True, help="experiment-config-1 JSON path")
    parser.add_argument("--sample-steps", type=int, default=8,
                        help="preflight synthetic rollout budget (default: 8)")
    parser.add_argument("--output", default=None, help="optional path to also write the JSON report")
    args = parser.parse_args(argv)

    if args.sample_steps < 1:
        report = _error_report("invalid_arguments", "--sample-steps must be positive",
                               config_path=args.config)
        print(json.dumps(report, indent=2, ensure_ascii=False))
        return 2

    try:
        report = build_report(args.config, sample_steps=args.sample_steps)
    except experiment.ExperimentConfigError as exc:
        report = _error_report(exc.code, str(exc), config_path=args.config)
        code = 2
    except runtime.RuntimeUnavailable as exc:
        report = _error_report("runtime_unavailable", str(exc), config_path=args.config)
        code = 2
    except OSError as exc:
        report = _error_report("config_unreadable", str(exc), config_path=args.config)
        code = 2
    except Exception as exc:  # pragma: no cover - defensive
        report = _error_report("internal_error", type(exc).__name__ + ": " + str(exc),
                               config_path=args.config)
        code = 2
    else:
        code = 0 if report["ok"] else 1

    payload = json.dumps(report, indent=2, ensure_ascii=False)
    print(payload)
    if args.output:
        try:
            Path(args.output).write_text(payload + "\n", encoding="utf-8")
        except OSError as exc:
            print("warning: cannot write --output: " + str(exc), file=sys.stderr)
    return code


if __name__ == "__main__":
    raise SystemExit(main())
