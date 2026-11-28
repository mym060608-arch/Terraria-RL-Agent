# 文档索引

本页是 Terraria-RL-Agent 的文档导航，同时记录阶段状态与验证边界。根目录 [README](../README.md) 面向第一次接触项目的读者；本页面向需要查实现、验收记录或历史任务的读者。

## 阶段状态

| 阶段 | 状态 | 说明 |
|---|---|---|
| Phase 01 模组基础控制 | 已完成 | 基础控制能力与游戏内人工验收，见 [验收报告](phase-01-acceptance.md) |
| Phase 02 游戏状态观测与契约 | 已完成（2026-11-15） | V1 观测契约、字段 / 偏移核验与 193 项自动测试，见 [验收报告](phase-02-acceptance.md) |
| Phase 03 通信、环境与观测 V2 | 核心链路完成 | TCP / 远程动作已游戏内验收；Gymnasium 环境与 V2 接入通过自动测试，未单独安排游戏内验收 |
| Phase 04 训练与实验管理 | 已完成（2026-11-18） | 史莱姆王训练流程、游戏内面板、训练档案与服务闭环；P04-T08 游戏内人工验收通过 |
| Phase 05 评估与智能体优化 | 进行中 | P05-T01 已人工验收并推送；P05-T02 统计、独立评估与导出已实现，待游戏内人工验收 |
| Phase 06 演示与项目整理 | 计划中 | 未开始；补充演示材料、复现说明与作品集文档 |

### Phase 04 收尾说明

2026-11-18，项目负责人确认 P04-T08 游戏内人工验收通过，Phase 04 据此收尾。这里的“完成”指训练、游戏内控制、档案与服务闭环完成，不等于策略性能验收，也不代表所有子任务都执行了真实长程训练。

当前可核验的证据：

- 模组以 `BuildMod=false` 编译 0 错误；T08 全量构建记录 1 项既有 `AimWeaponSource` 警告。
- C# 254 项测试 + TCP EOF 回归 3 项通过；Python 22 项通过（T08 复测）。
- 真实游戏 16-step PPO smoke（P04-T02，移动任务）；暂停 / 续训检查点测试（模拟环境）通过；P04-T08 游戏内人工验收通过。
- P04-T08 验收覆盖游戏内面板、档案、服务连接与双屏失焦等流程，具体步骤见 [T08 使用说明](phase-04-t08-training-archives.md)。

未覆盖或不能据此宣称的内容：

- P04-T04 的 256-step pilot 仅准备验收手册，未单独执行。
- 没有可量化的胜率提升、样本效率或泛化结论；训练检查点不是“已击败 Boss”的证明。
- C# 测试以桩 / 逻辑测试为主，不覆盖真实装备动画、战斗物理或完整游戏时序。
- Windows 登录自启依赖当前用户的任务计划程序；仓库脚本与自动测试不验证真实登录流程。
- Phase 05 正在开发，Phase 06 尚未开始，不能把规划写成已完成工作。

## 推荐阅读路径

- **第一次了解项目**：[README](../README.md) → [简历项目描述](resume-project.md) → [T08 使用说明](phase-04-t08-training-archives.md)
- **运行与训练**：[README Quick Start](../README.md#quick-start) → [T08 使用说明](phase-04-t08-training-archives.md) → [服务补丁说明](phase-04-t08-service-patch.md) → [游戏内训练面板](phase-04-t07-mod-training.md)
- **看实现与契约**：[Observation V1 契约](phase-02-observation-contract.md) → [Observation V2 契约](phase-03-t04-observation-v2-contract.md) → [TCP 基线](phase-03-t01-tcp-baseline.md) → [训练工具包](phase-04-t01-training-toolkit.md)
- **查历史与验收**：[Phase 01](phase-01-acceptance.md) → [Phase 02](phase-02-acceptance.md) → [Phase 03 TCP](phase-03-t01-tcp-baseline.md) → [Phase 04 T08](phase-04-t08-training-archives.md)

## 当前使用与验收

| 文档 | 内容 | 状态 |
|---|---|---|
| [P04-T08 训练档案与实验管理](phase-04-t08-training-archives.md) | 当前使用说明、档案格式、面板交互、验收步骤与限制 | 2026-11-18 游戏内验收通过 |
| [P04-T08 服务补丁](phase-04-t08-service-patch.md) | 登录自启、管理脚本、资源实测、中文档案目录与升级步骤 | 随 T08 验收 |
| [P04-T07 游戏内训练控制](phase-04-t07-mod-training.md) | P 面板、暂停 / 停止保存、后台更新与双屏使用 | 面板与副屏失焦已确认 |
| [P04-T02 真实 PPO smoke](phase-04-t02-acceptance.md) | 真实 16-step PPO、检查点与验收记录 | 真实 smoke 已验收；D1–D5 未测试 |

## 阶段验收报告

| 文档 | 内容 |
|---|---|
| [Phase 01 验收报告](phase-01-acceptance.md) | 模组基础控制、人工验收结论与限制 |
| [Phase 02 正式验收报告](phase-02-acceptance.md) | 观测契约、193 项自动测试、原始日志核验与冻结建议 |
| [P03-T01 TCP 通信基线](phase-03-t01-tcp-baseline.md) | 本机 TCP 协议、断线处理与安全控制 |
| [P03-T02 远程动作与控制](phase-03-t02-action-control.md) | V2 远程动作通道、授权与失焦安全规则 |

## 观测、契约与协议

| 文档 | 内容 |
|---|---|
| [Phase 02 观测契约](phase-02-observation-contract.md) | V1 观测字段、偏移、长度与稳定性规则 |
| [P02-T02 玩家观测](phase-02-t02-player-observation.md) | 玩家生命、位置、速度等基础字段 |
| [P02-T03 目标 NPC 观测](phase-02-t03-npc-observation.md) | 目标 NPC 选择与只读观测 |
| [P02-T04 瞄准与武器观测](phase-02-t04-aim-weapon-observation.md) | 武器识别、瞄准与弹药观测 |
| [P02-T05 钩爪观测](phase-02-t05-hook-observation.md) | 钩爪装备、连接与运动状态 |
| [P02-T06 移动能力观测](phase-02-t06-movement-observation.md) | 移动速度、加速度、跳跃与冲刺参数 |
| [P02-T07 环境观测](phase-02-t07-environment-observation.md) | 时间、天气、光照等环境字段 |
| [P02-T07 危险投射物观测](phase-02-t07-projectile-observation.md) | 敌对投射物槽位与运动特征 |
| [P02-T07 地形观测](phase-02-t07-terrain-observation.md) | 地形格、碰撞与未知格诊断 |
| [P02-T07 V1 集成与稳定性](phase-02-t07-observation-v1-integration.md) | V1 整合、性能与稳定性验收 |
| [P03-T04 Observation V2 契约](phase-03-t04-observation-v2-contract.md) | V2 布局、质量标记、策略观测与任务准入 |
| [P03-T04 观测架构评审](phase-03-t04-observation-architecture-review.md) | 版本化、兼容性与数据流设计取舍 |
| [P03-T04 奖励设计](phase-03-t04-reward.md) | 移动任务奖励、异常与终止条件 |

## 环境、训练与训练场

| 文档 | 内容 |
|---|---|
| [P03-T03 Gymnasium 环境](phase-03-t03-gym-env.md) | 环境接口、软重置与串行动作闭环 |
| [P03-T04 泛化观测与训练接入](phase-03-t04-generalization.md) | Observation V2、任务准入、3493 维策略观测 |
| [P04-T01 训练工具包](phase-04-t01-training-toolkit.md) | CPU 训练环境、配置、预检查、检查点与离线验证 |
| [P04-T03 训练扩展与评估](phase-04-t03-training-pilot.md) | 训练 pilot 配置、恢复完整性与离线报告 |
| [P04-T05 史莱姆王训练场](phase-04-t05-boss-arena.md) | 特殊种子训练世界、竞技场、配装与重置 |
| [P04-T06 Boss PPO 连续训练](phase-04-t06-boss-ppo.md) | Boss 环境、连续训练、检查点与恢复 |

## 历史与未执行项

| 文档 | 内容 | 状态 |
|---|---|---|
| [Phase 02 更新任务卡](phase-02-task-card-updated.md) | Phase 02 任务范围与观测要求的历史记录 | 历史文档 |
| [P04-T04 256-step Pilot 验收手册](phase-04-t04-pilot-acceptance.md) | 真实 256-step pilot 的执行与验收步骤 | 仅准备文档，未执行 |

## 状态口径

- **已验收 / 游戏内验收通过**：项目负责人在实际游戏中确认，不能由自动测试替代。
- **自动测试通过**：本地编译或单元 / 桩测试通过，不代表游戏内行为或生产环境验证。
- **未执行 / 未单独验收**：没有对应证据，不得在 README、简历或演示中写成已完成。

## 维护约定

- 新增长期文档放在 `docs/`，文件名沿用 `phase-XX-...` 或明确的主题名；根目录不新增零散总结。
- README 只保留项目级状态与阅读路径，不逐条罗列内部任务编号；详细任务历史留在本页和对应报告。
- 已归档的验收报告不删除、不改写结论；需要补充时新增说明或修正记录，并保留原证据。
- 文档中的命令、路径和版本在修改后需要实际核对；自动测试、编译通过、游戏内验收分别记录。

Phase 06 是最后一个正式开发阶段；完成后采用自由增量开发，不再新增 Phase 编号。

- [P05-T01 奖励 V3 与 Boss 初始血量：实现及人工验收](phase-05-t01-reward-health.md)

## P05-T02：统计与独立评估

Mod 0.4.1 / 服务协议 v8。在训练状态页查看实时统计；档案详情进入统计子页切换奖励、胜率、伤害和耗时，选择原始 / 10 / 100 回合窗口。检查点可进行默认 20 回合的独立推理评估，训练与评估互斥。导出文件保存至 `logs/exports/`。详细口径与人工验收见 [P05-T02 说明](phase-05-t02-statistics-evaluation.md)。

P05 增量修复：新建、分支与独立评估统一支持 10–600 整数秒时限，默认继承和普通续训规则见 [回合时限说明](phase-05-round-duration-fix.md)。已实现，自动测试与编译通过；游戏内待人工验收，不进入 P05-T03。
