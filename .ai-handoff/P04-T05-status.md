# P04-T05 v4 当前交接

v4 最新：已恢复五移动饰品、修复 SetDefaults 导致 NPC 归属丢失、训练世界墓碑清理/正午锁定、灰砖观测白名单及火枪新配装签名；100HP/20MP 与 Boss 难度不变。正式编译通过（1项既有警告），控制69/地图88/环境22/武器45/移动44/V1 25/V2 21测试均通过（桩测试）。未启动游戏，等待负责人复验。TCP 人工回归由负责人决定跳过，记为未测试；未 Commit/Push/Tag，不进入 T06。下文为 v3 历史记录。

2026-11-17；main；基于既有本地未提交 T05/v2 增量实现，未回退/覆盖旧工作。未 Commit / Push / Tag。

**停止点：等待全部 T05 + v3 地图生成一次性游戏内人工验收；禁止进入 T06。负责人完成验收并通过 GitHub Desktop Commit + Push、确认 Push 后才进入下一任务。**

新建入口：标准新世界 UI，种子 `rltraining-arena-v1`，任意世界名，支持小/中/大。匹配原生 UI 解析后的 SeedText，Trim + OrdinalIgnoreCase 完整等值；负责人已确认接受原生 `1.1.1.<seed>` 等完整种子解析，不做 UI 拦截。非目标种子直接返回，原生/其他模组步骤不变。

生成：保留原生 Reset，禁用其余原生 Pass，新增纯灰砖平地与等价收尾；拒绝未知外部生成 Pass。32 格厚全宽地面，Y=height/3，中央出生/复位，Boss 右侧 608px。原生保存流程未改；版本 1 标记及坐标写 `.twld`。载入不生成/修复地形，世界切换清标记。标记世界仅抑制自然刷怪；普通世界仍可使用 T05。

T05 保持单人、精确软核角色名 RLTraining、确认命令、10–600 秒、默认火枪 + 999 子弹 + 金甲、100/20 属性归一、自动轮次、奖励和安全停止。夺命枪/冰雪刃仅预设定义。无战斗 PPO、无协议/观测/动作契约变更。

本机实际程序集：tML 2026.09.3.1，已只读检查真实 IL 顺序、SeedText 写入时机、Reset/Final Cleanup 依赖、缓存 GenPass.Reset 以及 NPC.NewNPC 底部中心坐标语义。临时证据 `.ai-scratch/t05-v3/` 忽略，不含生成存档。

v3 本轮重新执行：正式 mod BuildMod=false 编译通过（1 个既有警告）；TrainingWorld.Tests 最终 72/72；ActionControl.Tests 57/57；TcpBridge.Tests 构建通过；Python action bridge 12/12；git diff --check 通过。新生成测试使用游戏 API 桩/稀疏地图；**不能证明真实世界生成与 Boss 行为**。未启动游戏，未调用真实世界生成/保存入口，未训练。

真实生成、保存重载、原版种子隔离、Boss 战斗及 UI/失焦/断线由负责人依文档 A–D 一次性验收。外部 WorldGen 模组组合不保证支持；修改尺寸、损坏标记和缺失 Reset 明确拒绝。所有细节、逐文件变更、实际命令和验收预期见 [合并交付文档](../docs/phase-04-t05-boss-arena.md)。
