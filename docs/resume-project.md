# 简历项目描述：Terraria-RL-Agent

> 以下内容只使用仓库代码、自动化测试和游戏内人工验收能够支持的事实。项目当前没有胜率提升、性能百分比、多 Boss 或团队协作方面的证据，相关表述已排除。

## 项目简介（80–120 字）

Terraria-RL-Agent 是一个面向真实二维游戏的端到端强化学习工程项目：使用 C# tModLoader 模组接入 Terraria，通过本机 TCP 向 Python 训练进程提供游戏观测与动作接口，基于 Gymnasium 与 Stable-Baselines3 PPO 训练史莱姆王战斗智能体，并实现检查点恢复、训练档案管理、中文面板与 Windows 后台训练服务。

## 简历项目经历

- **游戏桥接与安全控制（C# / TCP）**：在 tModLoader 模组中实现观测采集、远程动作和本机 TCP 通道；Boss 环境使用 12 维状态与 5 分量 `MultiDiscrete` 动作，移动任务提供 2755 / 3487 维观测。通过实例 / 会话身份、8 秒控制租约、750 ms 动作过期、断线释放输入和 NumPad3 急停，避免失焦、断线或撤权后残留控制。
- **PPO 训练与恢复（Python / Stable-Baselines3）**：基于 Gymnasium 封装真实游戏环境接口，使用 CPU PPO 训练；保存策略、优化器和累计步数，采用 `pending.zip` → `last.zip` 原子替换；支持暂停续训、从检查点分支、旧 12 维模型兼容和模型 / 配置 / 版本校验，暂停时丢弃未完成 rollout，而不是把旧观测拼成新样本。
- **实验档案与训练服务（Python / PowerShell / Windows）**：设计毫秒时间戳稳定 ID、中文安全目录、原子 JSON 元数据、同名档案隔离、续训 / 分支 / 重命名 / 收藏和 CSV 回合统计；实现 `pythonw` 登录自启服务、端口独占、待命延迟导入 PyTorch、安全停止保存与旧档案兼容。
- **测试与游戏内验收**：补充 C# 254 项、TCP EOF 3 项、Python 22 项自动化测试，覆盖协议、面板逻辑、档案恢复与服务控制；完成真实游戏中的训练面板、双屏失焦与 P04-T08 人工验收，并明确区分桩测试、自动测试与人工验收。

## 技术栈关键词

- **语言 / 运行时**：C# 12、.NET 8、Python 3.13、PowerShell
- **游戏 / 模组**：Terraria 1.4.4.9、tModLoader 2026.x、MonoMod.Cil、FNA/XNA UI
- **强化学习**：Gymnasium、Stable-Baselines3、PyTorch（CPU）、PPO、NumPy
- **通信 / 系统**：TCP、二进制帧、JSON Lines、Windows Task Scheduler、pythonw
- **工程**：unittest、JSON / CSV、TensorBoard、Git、Markdown

## 30 秒面试介绍

这是一个把 Terraria 接进强化学习训练闭环的个人项目。游戏端是 C# tModLoader 模组，负责观测、动作和回合重置；Python 端用 Gymnasium 封装环境、SB3 PPO 训练，通过本机 TCP 与游戏通信。工程重点有三块：失焦 / 断线下的安全控制，PPO 检查点、续训和分支，以及训练档案与 Windows 后台服务。当前只在单人史莱姆王场景完成训练闭环和游戏内验收，没有宣称高胜率或通用性。

## 关键技术难点与解决思路

| 难点 | 实现思路 | 解决的问题 |
|---|---|---|
| 跨进程实时控制与安全 | 4 字节长度前缀二进制帧；校验传输实例、世界会话、竞技场会话与回合号；8 秒控制租约、750 ms 动作过期；新连接先释放旧输入；NumPad3 急停 | 断线、失焦、重连或撤权后残留动作与错误授权 |
| 真实游戏中的 Episode Reset | 专用种子世界与固定竞技场；每轮清理 NPC / 弹幕、传送、清 Buff、重置控制、应用配装并生成 Boss；`GlobalNPC.PreKill` 抑制掉落 | 同一存档连续多轮，起点、装备、生命与 Boss 状态可复现 |
| 失焦后台训练 | 两处最小 MonoMod IL Hook：仅授权训练世界放宽 `Main.DoUpdate` 失焦早退；在 `Player.Update` 的 `ResetControls` 后补 `SetControls`；不修改 `Main.hasFocus` | 副屏失焦后训练停帧，同时保留普通模式失焦暂停 |
| PPO 续训与分支 | 保存策略、优化器和 `num_timesteps`；`PPO.load` 保持累计步数；`pending.zip` → `last.zip` 原子替换；分支复制检查点并记录来源 | 中断后从同一策略继续，分支不污染源档案 |
| 多档案隔离与旧数据兼容 | 时间戳稳定 ID 与显示名分离；中文安全目录；原子 JSON；旧 UUID / 旧 CSV 原位识别；重复 ID 拒绝 | 同名、重命名、旧模型选错或覆盖 |
| 常驻服务与原生 UI | 冷启动待命延迟导入 PyTorch；端口独占；安全停止保存；原生文本输入队列 + 自绘 IME 候选 + UI 坐标自适应 | 常驻资源占用、中文输入与窗口缩放 |

## 使用边界

- 当前训练主线是单人模式下的史莱姆王；移动任务环境保留在仓库中，但没有多 Boss 训练、多人联机或云端服务。
- 没有可量化的胜率提升、样本效率或泛化结论；`last.zip` 是训练检查点，不是“已击败 Boss”的成果证明。
- C# 测试以桩 / 逻辑测试为主，Python 测试使用模拟环境与真实 CPU PPO；自动测试不等同于完整游戏物理或生产环境验证。
- P04-T04 的 256-step pilot 仅准备验收手册，未单独执行；Phase 05 / Phase 06 尚未开始。
- 这是个人项目，不是团队商业项目。

**不建议写入简历的表述**：高胜率、多 Boss、生产级、团队项目、性能提升百分比。当前没有对应证据。

## 相关文档

- [README](../README.md)：项目定位、架构、Quick Start 与限制
- [Phase 04 训练档案与实验管理](phase-04-t08-training-archives.md)：当前使用说明与验收步骤
- [Phase 02 观测契约](phase-02-observation-contract.md)：观测字段与语义
- [文档索引](README.md)：全部验收报告与技术文档
