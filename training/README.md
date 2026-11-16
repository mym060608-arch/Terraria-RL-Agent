# P04-T01 当前入口

## P04-T01-A 独立 CPU 训练环境（2026-11-16 实测）

离线验证通过，人工验收待负责人完成。训练验证使用 `.venv-train`，原 `.venv` 保持原用途；下文 P03 与 P04-T01 初次交付的“未安装”描述为历史记录。精确结果、边界及本地证据见 [交付记录的 P04-T01-A 节](../docs/phase-04-t01-training-toolkit.md#p04-t01-a-独立环境与真实离线验收2026-11-16)。

实测：Python 3.13.17 / PyTorch 2.10.0+cpu / SB3 2.9.2 / Gymnasium 1.4.0 / NumPy 2.5.5 / TensorBoard 2.21.0。以下命令在仓库根目录执行；已有 `.venv-train` 时跳过创建。没有使用 system-site-packages，不需要 CUDA。

```powershell
# 仅设置当前 PowerShell 进程的临时目录和 CPU 线程数
New-Item -ItemType Directory -Force .ai-scratch/p04-t01-a/temp | Out-Null
$env:TEMP = 'D:\Terraria-RL-Agent\.ai-scratch\p04-t01-a\temp'
$env:TMP = $env:TEMP
$env:OMP_NUM_THREADS = '1'
$env:MKL_NUM_THREADS = '1'
$env:PYTHONDONTWRITEBYTECODE = '1'
# 仅新环境执行
.venv\Scripts\python.exe -m venv .venv-train
# 若创建时 ensurepip 因临时目录失败，在设置 TEMP/TMP 后执行：
# .venv-train\Scripts\python.exe -m ensurepip --upgrade --default-pip
.venv-train\Scripts\python.exe -m pip install --dry-run --only-binary=:all: --index-url https://pypi.org/simple --extra-index-url https://download.pytorch.org/whl/cpu 'torch==2.10.0+cpu' 'stable-baselines3==2.9.2' 'tensorboard==2.21.0' -r training/requirements.txt --no-cache-dir
.venv-train\Scripts\python.exe -m pip install --only-binary=:all: --index-url https://pypi.org/simple --extra-index-url https://download.pytorch.org/whl/cpu 'torch==2.10.0+cpu' 'stable-baselines3==2.9.2' 'tensorboard==2.21.0' -r training/requirements.txt --no-cache-dir
.venv-train\Scripts\python.exe -m pip check
.venv-train\Scripts\python.exe -m training.preflight
.venv-train\Scripts\python.exe -m unittest training.tests.test_toolkit -v
# 可单独复现真实 smoke：16 步训练 + 16 步恢复 + 1 回合合成评估
.venv-train\Scripts\python.exe -m unittest training.tests.test_toolkit.ToolkitTests.test_real_sb3_smoke_resume_evaluate -v
```

本次完整解析与安装清单保存在忽略目录 `.ai-scratch/p04-t01-a/` 的 `dry-run.json`、`install.json`、`resolved-constraints.txt` 和 `freeze.txt`。重现本机全依赖组合可为安装命令增加 `-c .ai-scratch/p04-t01-a/resolved-constraints.txt`；该本地证据不随 Git 分发，上述核心版本命令不是跨机器完整锁文件。依赖约束未修改。虚拟环境、模型、日志均不入 Git。

训练配置与命令、依赖、恢复和验收状态见 [工具包交付说明](../docs/phase-04-t01-training-toolkit.md)。`python -m training.preflight` 默认检查新 PPO 配置；`training.readiness` 继续支持旧 `experiment-config-1`。下文为 P03 训练准备阶段的历史说明。

# training/ — P03-T04 批次 E 训练接入准备

本目录只做**训练前准备与离线验证**：实验配置、预检查、离线合成环境、片段化 rollout 工具
和就绪检查 CLI。**不启动训练、不连接游戏、不安装新依赖**（仅现有 Gymnasium 1.4.0 + NumPy 2.5.5）。

阶段规范见 `.ai-scratch/p03-t04/spec/MASTER-SPEC.md` §10；观察/准入/策略版本的权威定义在
`rl_agent/`（observation-v2-1 / observation-quality-1 / task-admission-1 /
policy-observation-1 / policy-normalization-1）。训练侧**不复制布局数字**，统一通过
`training/runtime.py` 惰性读取真实常量。

## 1. 目录结构

| 文件 | 作用 |
|---|---|
| `experiment.py` | `ExperimentConfig`（schema `experiment-config-1`）：结构/版本校验、JSON 往返、配置指纹、模型版本、只读 git 追溯 |
| `runtime.py` | 训练侧到 `rl_agent` 运行时对象的惰性适配层（唯一集成缝；模块缺失时显式 `RuntimeUnavailable`） |
| `preflight.py` | `PreflightReport` / `preflight(env, config)` / `preflight_synthetic(config)`：Gym 接口、维度、掩码、有限性、终态、info 版本、单实例检查 |
| `synthetic.py` | `SyntheticMovementEnv`：确定性离线移动环境（**synthetic，不代表游戏**），使用真实 V2 解码/策略观测/任务准入，可脚本化 interruption |
| `rollout.py` | `RolloutFragment` / `collect_fragments`：失败 step 丢弃、片段边界、不跨中断拼接、不自行补步/自举 |
| `readiness.py` | 离线就绪检查 CLI：输出 JSON 报告并返回退出码 |
| `configs/movement-v2-offline.json` | 离线 smoke 示例配置（v2 + movement-generalization-1 + policy-observation-1） |
| `tests/` | unittest 单元测试（配置/预检查/合成环境/rollout/CLI） |

## 2. 快速开始（仓库根目录）

```powershell
# 单元测试
.venv\Scripts\python.exe -m unittest discover -s training/tests -v

# 离线就绪检查（不启动游戏、不训练）；返回码 0 = 就绪
.venv\Scripts\python.exe -m training.readiness --config training/configs/movement-v2-offline.json
```

`training.readiness` 在 `main()` 内把仓库根加入 `sys.path`，因此在仓库根用 `-m` 运行即可；
报告写到 stdout（JSON，schema `training-readiness-1`），`--output <path>` 可另存。
返回码：`0` 就绪；`1` 配置有效但 preflight 未通过；`2` 配置/运行时不可用或内部错误。

## 3. ExperimentConfig（experiment-config-1）

顶层字段：`schema`、`name`、`seed`、`env`、`reward`、`policy`、`versions`、`model`、
`reproducibility`。未知键/缺失键、未知 schema 版本、非法取值范围一律 `ExperimentConfigError`
（`ValueError` 子类，带稳定 `code`），禁止静默降级。

校验规则（`validate()`）：

- 观测版本 / 合同 / 策略版本 / 归一化版本必须与**运行时真实常量**一致（`training.runtime`）；
  合同与观测版本必须匹配（`legacy-v1-1`/`movement-validation-1` → v1，
  `movement-generalization-1` → v2）；
- `required_fingerprint` 仅用于非 legacy 合同，格式 `equipment-v1:<hex>`；
- `versions.action_protocol` 固定 `tcp-action-v2`，`versions.control` 固定 `remote-actions-1`；
- **单游戏实例**：`env.num_envs` 固定 1，不支持并行多环境；
- `model.version` 非空时必须等于 `model_version()` 推导值，配置变更后未重新标记会报
  `model_version_stale`。

指纹与版本追溯：

- `fingerprint()` = 规范化 JSON（`sort_keys`、无空白、`model.version` 置空）的 sha256；
- `model_version()` = “配置指纹 + `reproducibility.code_revision` + 版本集合”的 sha256 前 16 位，
  形如 `mv-<16hex>`；`model.version` 是训练产物标签，**不参与自身推导**；
- `reproducibility.code_revision` / `dirty` 由只读 `git rev-parse HEAD`、`git status --porcelain`
  尽力获取（`git_state()` / `capture_reproducibility()`，2 秒超时，失败记 `unknown` 且 `dirty=True`）；
  `created_at_utc` 为 UTC ISO-8601 时间。

## 4. Preflight 检查项

`preflight(env, config)` 返回 `PreflightReport(ok, checks, errors)`，`to_dict()` 可直接 JSON 化。
检查项名称稳定，包括：

- `runtime_available` / `config_valid`（版本一致性）；
- `gymnasium_interface`、`action_space_discrete_3`、`observation_space`；
- `single_game_instance`、`env_observation_version`、`env_task_contract`；
- `reset`、`reset_returns_pair`、`step`、`step_returns_five_tuple`；
- `observation_is_ndarray` / `observation_dimension`（v2=3493，v1=2755）/
  `observation_dtype_float32` / `observation_finite` / `observation_space_contains`；
- `mask_binary`（v2：策略掩码索引必须 0/1）/ `validity_binary`（v1：validity 9 位 0/1）；
- `reward_numeric`、`terminated_type`、`truncated_type`、`terminated_truncated_exclusive`；
- `terminal_observation`（terminated/truncated 时必须存在、维度正确、有限；预算内未出现终态时
  标记 `applicable=False`，不算失败）；
- `info_observation_version` / `info_task_contract` / `info_policy_schema` /
  `info_policy_normalization` / `info_admission` / `info_quality_summary`。

注意：`preflight(env, config)` 会真实调用 `reset()/step()`（默认 8 步）并向目标方向发送动作；
**只应在游戏内已授权/安全场景**对真实环境运行。离线场景请使用
`preflight_synthetic(config)`（`SyntheticMovementEnv`，`synthetic_env_construct` /
`synthetic_marker` / `synthetic_no_network` 检查）。

## 5. SyntheticMovementEnv（离线合成环境，明确不代表性）

- 确定性：相同配置 + 相同动作序列 → 相同观测/奖励/终态；不监听端口、不创建 TCP 连接；
- 观测契约与真实 v2 环境一致：每步构造完整 `observation-v2-1` 快照，
  用真实 `tcp_client.decode_v2_snapshot` 严格解码，再用真实
  `policy_observation.build_policy_observation` 生成 3493 维观测；
- 准入使用真实 `task_admission.evaluate(..., "movement-generalization-1")`；
- 奖励沿用真实 `MovementReward` 数学（不复制公式）；
- 动作 `Discrete(3)`：0=停止、1=左移、2=右移；任务：4 步到达目标（terminated，
  `end_reason="goal_reached"`），或按 `max_episode_steps` 截断（`goal_reached` 优先）；
- `scripted_interruptions={步数: 原因}` 注入故障：在指定步抛真实 `EpisodeInterrupted`，
  该步不产生 transition，环境要求 `reset` 后才能继续（用于 rollout 完整性测试）。

限制：仅覆盖“水平移动 + 地面 + 全部 known 质量事实”的合成状态，**不代表真实地形/敌人/
网络故障/游戏时序**；不得据其宣称游戏内训练可用。

## 6. Rollout 片段规则

`collect_fragments(env_or_step_fn, policy_fn, steps, *, interrupted_types=None, reset_fn=None,
versions=None, max_fragments=None)`：

- 失败 step（默认捕获 `rl_agent.terraria_env.EpisodeInterrupted`，可用 `interrupted_types`
  显式声明）**不进入片段**，片段在故障处结束（`end_reason="interruption"`）；
- 下一个片段必须从 `reset()` 之后开始，**不跨中断拼接**，不用旧观测补步；
- 片段只在 terminated/truncated 正常结束或故障/预算结束时结束；预算耗尽保留部分片段
  （`end_reason="step_budget"`），但**不计算价值目标、不对未知末状态自举**；
- 片段记录 `observation/action/reward/terminated/truncated/terminal_observation` 与版本标签
  （`observation_version`/`task_contract`/`policy_schema`/`policy_normalization` 等，
  来自 env 属性、reset info 或调用方显式传入）；
- 中断过于频繁（超过 `max_fragments`，默认 `2*steps+2`）抛 `RolloutError`，避免死循环。

## 7. 版本追溯与单实例限制

一次实验必须固定：Observation schema、quality schema、任务准入 schema、policy schema、
归一化版本、动作协议、控制协议、游戏/tModLoader 版本、代码修订、配置指纹、模型版本。
任何版本不匹配都会在校验/构造阶段显式失败（禁止静默降级）。

单实例限制：`env.num_envs` 固定 1；本阶段不实现也不验证并行多环境/VecEnv。真实游戏同一
时刻只能有一个环境实例。

## 8. 未安装/未验证边界（重要）

- **Stable-Baselines3、PyTorch 未安装**：本目录没有、也不会在没有授权时安装它们；
  PPO 训练入口属于**未验证的未来路径**。
- 未来接入方向（仅文档化，未实现、未测试）：`stable_baselines3.common.env_checker.check_env`、
  SB3 `VecEnv` 封装（`terminal_observation`/截断语义需自定义）以及
  `VecNormalize`（不得复用旧布局统计）都必须先在本目录提供新的版本化实现与测试。
- 真实游戏内验收仍需负责人执行（启动 tModLoader、`/rlbridge enable`、人工观察）；
  readiness 的 “ok” 只表示离线配置/契约/合成 rollout 检查通过。

## 9. 测试与证据

```powershell
# 全量 training 单元测试（发现式）
.venv\Scripts\python.exe -m unittest discover -s training/tests -v
```

测试覆盖：配置 schema/往返/指纹/模型版本/版本不匹配/单实例/时间戳/git best-effort、
preflight 正常与各类破坏场景（维度、NaN、终态互斥、terminal_observation、info 版本、
动作空间、单实例、reset/step 异常、v1 兼容）、合成环境契约/确定性/成功/截断/脚本化中断、
rollout 失败 step 丢弃/片段边界/不拼接/callable 源/版本标签、readiness 报告/返回码/acceptance 命令。
