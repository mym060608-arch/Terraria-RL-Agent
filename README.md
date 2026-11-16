# Terraria-RL-Agent

## 基于深度强化学习的《泰拉瑞亚》游戏智能体设计与实现

## P04-T01 工具包快速开始

已提供单实例 PPO 训练、恢复、评估和本地数据记录入口，**等待人工验收**。当前已验证合成环境与日志链路；本机未安装 PyTorch/SB3/TensorBoard，真实 PPO 参数更新、保存/恢复 smoke 尚未执行，未验证新克隆跨机器安装。当前动作仅停止、左移、右移，跳跃/攻击等仍是未来目标。

在仓库根目录使用 PowerShell（已有 `.venv` 时跳过创建）：

```powershell
py -3.13 -m venv .venv
.venv\Scripts\python.exe -m pip install -r rl_agent/requirements.txt
.venv\Scripts\python.exe -m training.preflight
# 按交付文档安装可选 CPU 训练依赖后：
.venv\Scripts\python.exe -m training.train --config training/configs/ppo-offline.json
.venv\Scripts\python.exe -m training.resume --checkpoint runs/<run>/checkpoints/latest.json
.venv\Scripts\python.exe -m evaluation.evaluate --model runs/<run>/checkpoints/latest.json
.venv\Scripts\python.exe -m evaluation.report runs/<run>
```

`<run>` 替换为实际输出目录名。真实游戏配置是 `training/configs/movement.json`，仅在负责人验收并另行授权后启动。启动时保持游戏运行，看到 TCP 连接提示后在游戏执行 `/rlbridge enable` 并关闭聊天框；不会自动授权或重连。软重置不复位物理世界，死亡/失焦/急停可能中止训练，需要人工恢复后重新启动。

模型、优化器、指标和死亡记录保存在本地 `runs/`，Git 默认忽略。安装资源需求、参数说明、TensorBoard、版本兼容、数据量控制、常见问题和完整人工验收步骤见 [P04-T01 交付文档](docs/phase-04-t01-training-toolkit.md)。[接力记录](.ai-handoff/P04-T01-status.md)记录实际进度和未验证事项。下文阶段记录保留历史口径，不能代替当前验收。

本项目为大学课程设计，旨在研究深度强化学习算法在真实二维游戏环境中的应用。项目以《泰拉瑞亚》（Terraria）为实验平台，通过 tModLoader 模组获取游戏状态并执行控制指令，利用 Python 构建强化学习训练系统，使智能体逐步学习自主移动、跳跃、躲避敌人攻击等行为。

## 一、项目目标

**基础目标**

- 构建 Terraria 与 Python 之间的双向通信接口。
- 实现符合 Gymnasium 规范的强化学习环境。
- 使用 PPO 算法训练游戏智能体。
- 实现自动移动、跳跃与基础敌人躲避。
- 通过实验指标评估智能体的学习效果。

**进阶目标**

- 设计针对史莱姆王的战斗任务。
- 尝试训练能够自主挑战并击败史莱姆王的智能体。

## 二、技术方案

| 模块 | 技术 |
|---|---|
| 游戏环境 | Terraria |
| 游戏模组 | tModLoader / C# |
| 跨进程通信 | TCP |
| 强化学习环境 | Python / Gymnasium |
| 强化学习算法 | PPO |
| 训练框架 | Stable-Baselines3 / PyTorch |
| 实验评估 | Python |

计划采用游戏模组与 Python 训练程序分离的架构，通过 TCP 交换状态、动作及奖励相关信息。

## 三、项目结构

- `terraria_mod/`：tModLoader 模组源代码。
- `rl_agent/`：Gymnasium 环境、通信接口及智能体相关代码。
- `training/`：训练脚本与实验配置。
- `evaluation/`：模型评估与实验分析。
- `models/`：本地模型权重与检查点。
- `logs/`：本地训练日志。
- `demo/`：功能演示相关文件。
- `docs/`：技术方案、实验记录及课程文档。

以上为规划中的目录职责，具体实现将随开发阶段逐步完善。

## 四、开发进度

- [x] Phase 00：基础开发环境配置。
- [x] Phase 01：项目初始化与游戏模组基础控制（已验收）。
- [x] Phase 02：游戏状态观测与接口契约（2026-11-15 人工验收通过，待负责人封存）。
- [ ] Phase 03：通信、远程动作、Gymnasium 环境与 P03-T04 泛化观测改造（P03-T01/T02 已通过人工验收；P03-T03/T04 代码与自动测试完成，游戏内人工验收待执行）。
- [ ] Phase 04：PPO 基础训练。
- [ ] Phase 05：实验评估与智能体优化。
- [ ] Phase 06：项目演示与课程答辩。

Phase 02 以[更新任务卡](docs/phase-02-task-card-updated.md)为准，仅处理只读观测与接口契约；TCP 实际通信移交下一阶段，与 Phase 03 的 Gymnasium 接入衔接。Phase 03～06 的总体目标保持不变。

## 五、课程安排

- **2026 年 12 月 8 日**：文献综述与技术方案汇报。
- **后续约 20 天**：完成模型训练、实验分析及最终演示。

## 六、项目状态

Phase 01 已完成人工验收：玩家左右自动移动、停止后恢复手动控制及相关安全机制已通过历史游戏内测试，详见 [Phase 01 验收报告](docs/phase-01-acceptance.md)。世界切换状态重置在该报告中仍为“未独立验证”。

Phase 02 的 P02-T01～T07 已完成只读观测实现与自动测试，P02-T08 正式验收文档已完成；负责人于 2026-11-15 确认游戏运行及人工操作正常、暂未发现异常，人工验收通过。[Observation V1 契约](docs/phase-02-observation-contract.md)当前版本 `observation-v1-proposal-3`（44 个命名字段、2755 维模型向量）建议作为 Phase 02 冻结基线；保留现有 schema_version，冻结仍待负责人最终批准。实现边界、193/193 自动测试、原始游戏日志核验结果和证据缺口详见 [Phase 02 正式验收报告](docs/phase-02-acceptance.md)。

当前接受的有限范围包括环境安全白名单、两类尖刺投射物、部分由代码常量/适配目录约束的配置及严格装备签名；未支持移动来源不一定使移动组无效。这些限制不代表完整能力已经实现。未核验场景与日志中的内存警告仍保留；“暂未发现异常”不证明不存在缺陷或内存泄漏。

负责人已确认 Phase 02 人工验收通过、P02-T08 已推送，并授权 P03-T01；本任务按 `observation-v1-proposal-3`、44 字段、2755 个 float32 分量接入，不改既有契约。P03-T01 已实现默认关闭的本机只读 TCP 服务与 Python 客户端，11 项 TCP 合成自动测试和 4 项邮箱检查通过，本机程序集引用编译通过。负责人于 2026-11-15 根据两轮游戏测试、TCP 输出及 client.log，确认游戏内编译加载、真实观测传输、2755 维兼容、暂停/失焦保护、世界切换、断线重连/服务启停及 NumPad1/2/3 控制通过验收，测试中未发现卡顿、冻结或崩溃。**P03-T01 在当前任务范围内通过人工验收**；Ctrl+C 断连的 `EndOfStreamException` 根因尚未核查完成，模组重载内存警告仍存在，两项均未修复，作为不阻止本次有限范围验收的待跟踪风险保留。证据口径、协议和操作步骤见 [P03-T01 交付报告](docs/phase-03-t01-tcp-baseline.md)。文档已收尾，Git 提交由负责人执行。Gymnasium、远程动作、奖励、PPO 和 Reset 尚未实现；本次不启动下一任务。历史 Phase 01 报告关于下一阶段 TCP 的表述属于旧计划，当前范围以已批准的分批任务为准。

2026-11-16，**P03-T04 泛化观测与训练环境综合改造**已完成代码与自动测试（A/B/C/D 四批代码改造 + E 批训练接入准备）。新增独立 [Observation V2 契约](docs/phase-03-t04-observation-v2-contract.md)（`observation-v2-1`，3487 维 / 36 字段 / 10 组，不覆盖 V1 的 2755 维）、`observation-quality-1` 质量事实、版本化任务准入 `task-admission-1`（`legacy-v1-1` / `movement-validation-1` / `movement-generalization-1`）与固定 3493 维 `policy-observation-1` 策略输入；固定装备签名改为实验指纹与旧固定配装的可选约束，不再作为通用样本有效性条件。V1 向量与旧 `sample_usable`/`profile_matches`/`capture_fault` 语义、动作 V2 协议、NumPad3 急停、失焦/UI/暂停保护、撤权与身份校验保持不变。自动测试：C# 11 个测试工程全部通过（含新增 ObservationV2.Tests），Python `rl_agent` 151 项、`training` 65 项通过，`training.readiness` 可离线执行；正式模组仅命令行编译（`BuildMod=false`）。**游戏内人工验收未执行，未 Commit / Push / Tag，未启动正式 PPO 训练**；已知限制、兼容性检查、改动清单与负责人验收脚本见 [P03-T04 统一交付报告](docs/phase-03-t04-generalization.md)。`training/` 目前只包含训练前配置/预检查/离线合成验证，不含可运行的真实 PPO 训练（Stable-Baselines3 与 PyTorch 未安装）。

## 七、AI 辅助开发说明

本项目使用 Codex、DSH 等 AI Agent 辅助代码开发与技术调研。

AI Agent 负责具体实现和初步测试，项目负责人负责技术决策、代码审核、实际运行验收及版本管理。

所有 AI Agent 须遵循项目根目录中的 [AGENTS.md](AGENTS.md)，未经授权不得修改 Git 历史或执行提交、推送操作。
