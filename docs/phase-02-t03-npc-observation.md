# P02-T03 目标 NPC 只读观测交付与人工验收单

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

- 日期：2026-11-04；基线：`main / 1c403db`，开始时工作区干净。
- 前置：负责人在本次任务中确认 P02-T02 已通过游戏内人工验收，并完成 GitHub Desktop Commit + Push；T02 历史交付单不回写。
- 状态：**已实现；命令行编译及自动测试通过；游戏内编译、运行和人工验收未测试。**
- 范围：仅 P02-T03，依据任务卡及观测契约第 3、4.1、6、7、11 节。未修改 38 字段/2749 维契约。

## 文件变更

| 文件 | 变化与用途 |
|---|---|
| `terraria_mod/TerrariaRLBridge/Observation/TargetObservation.cs` | 新增四字段值快照、独立有效性、身份注册表、只读数据源接口和筛选/滞回采集器 |
| `terraria_mod/TerrariaRLBridge/Observation/NpcObservationSource.cs` | 新增本机 NPC 读取适配、GlobalNPC 生命周期标记和身份复核 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationStream.cs` | 现有快照附带目标结果，共用会话/序号和诊断限频 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationSystem.cs` | 在同一 PostUpdateEverything 中采集目标，清理观测身份缓存，输出 T03 日志 |
| `terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj` | 链接新增目标类型，保留原 14 组测试 |
| `terraria_mod/tests/TargetObservation.Tests/TargetObservation.Tests.csproj` | 新增无第三方包 net8.0 控制台测试，直接链接正式 Observation 源码 |
| `terraria_mod/tests/TargetObservation.Tests/Program.cs` | 新增 15 组边界/适配器/生命周期测试 |
| `terraria_mod/tests/TargetObservation.Tests/GameStubs.cs` | 测试专用游戏对象替身；不进入模组编译，不等同引擎 |
| `docs/phase-02-t03-npc-observation.md` | 本交付验收单 |

无删除。Phase 01 主类、控制器、工程配置、安装文件、存档、Junction、本地化文件均无修改；无新增依赖。

## 四字段和选取规则

| 契约字段 | 结果成员 | 含义 |
|---|---|---|
| target_present | Present | 本次是否有目标；正常零目标为 false 且 Valid=true |
| target_relative_position | RelativePositionX/Y | NPC.Center − Player.Center，px，X 右 Y 下 |
| target_relative_velocity | RelativeVelocityX/Y | NPC.velocity − Player.velocity，px/逻辑 Tick |
| target_health_ratio | HealthRatio | life/lifeMax，范围 [0,1] |

默认半径 1200 px，边界包含。筛选 active、life>0、lifeMax>0、非 friendly/城镇且 CanBeChasedBy()。不按视线/屏幕/Boss 优先级过滤，不合并分节实体。按 `(中心距离平方, whoAmI)` 取最小值（单次扫描等价于排序取首项）。旧目标仍合格时，仅最近候选距离平方严格小于旧距离平方 ×0.64 才切换；100/90 保留、100/80 保留、100/79 切换。旧目标死亡、失活、超范围或不再合格时当次采样立即重选。

候选坐标/速度非有限、生命超过最大值、身份不一致、读取异常、相对数值溢出等使目标组无效：四字段清零/false、身份 null、记录原因并清空旧锁定。life<=0、lifeMax<=0 按既定筛选规则排除。候选非法数值在半径过滤前检查，不能把未知位置误当正常范围外。正常零目标为有效空集合。下一次成功扫描可恢复，不复用旧样本。

NPC 有效性只依赖其扫描结果及玩家存在、有限中心和速度；玩家生命、方向等校验失败不会连带使 NPC 无效。玩家读取异常导致参考信息不可用时 NPC 也无效；NPC 扫描失败不影响玩家组。死亡玩家存在时仍可观测。未生成完整 validity、sample_usable 或模型向量，也未实施归一化。

## 本机 API 与身份依据

本机 .NET SDK `8.0.427`；`F:\Steam\steamapps\common\tModLoader\tModLoader.dll` 产品版本 `1.4.4.9+2026.09.3.1`，源版本哈希 `4f072c7a2aaad0c35ef7455f5195c526f2a9066a`。实际版本不同于初始化记录，使用本机程序集编译，未改安装。

核对本机 `tModLoader.xml`：

- `GlobalNPC.OnSpawn(NPC, IEntitySource)`（14587 起）：世界 NPC 出生回调，单人或服务器调用。本实现只发布单人观测。
- `GlobalType<T>.InstancePerEntity`（16089 起）：用于每实体保存独立状态。
- `NPC.CanBeChasedBy`（26619 起）：攻击候选查询，包含 chaseable、免伤等额外筛选。不是所有潜在危险 NPC 的集合。
- `SetDefaults(NPC)`、上述 override 及 NPC 字段的签名已通过本机程序集实际编译验证。

在线辅助依据：[官方 GlobalNPC API](https://docs.tmodloader.net/docs/stable/class_global_n_p_c.html)。滚动文档与本机编译证据分开；没有把合成 hook 调用说成实际引擎生命周期测试。

身份为 `(world_session_id, whoAmI, spawn_sequence)`，日志编码 `session/slot/spawn`。每实体 GlobalNPC 持有私有对象标记；OnSpawn 更新标记并分配新的会话内序号，同一个 NPC 对象、同槽同类型、两次采样之间重生也不沿用旧身份。SetDefaults 更新标记作为对象重置/变形的保守失效保障；首次扫描已有实体按标记分配序号。标记只属于观测组件，不写 NPC 游戏状态。

采集候选后复核标记与注册表，最终选中后再次复核，失败整组无效。世界加载/卸载/ClearWorld/模组卸载清空注册表和锁定；新世界使用 T02 递增会话号。序号不是击杀数，SetDefaults 或变形可能产生新观测身份，这是有意的保守处理。会话号只在本次模组实例内有意义。

## 采样和日志

沿用 T02 单人 PostUpdateEverything，玩家和目标共用 session/seq/tick。暂停、菜单、多人、专用服务器不发布，Latest 也拒绝返回这些状态下的旧快照。首样本、每 60 次采样或任一组诊断原因变化时，输出 `[P02-T02]` 和 `[P02-T03]` 两行。正常目标切换不是诊断变化，因此短暂切换可能不出现在日志中；采集仍逐次执行。

合成示例（不是实测日志）：

```text
[P02-T03] session=1 seq=1 tick=100 target_valid=True reason= target_present=True target_relative_position=(100,0) target_relative_velocity=(0,0) target_health_ratio=0.5 target_identity=1/0/1 radius_px=1200
```

## 实际验证

| 检查 | 结果 |
|---|---|
| 命令行模组编译 | 通过，0 警告、0 错误；BuildMod=false，仅仓库内 DLL，不向游戏 Mods 部署 |
| NPC 自动测试 | 15/15 组通过；正式采集/适配器/系统源码 + 合成数据和游戏对象替身 |
| T02 原有测试 | 14/14 组通过 |
| diff/静态边界 | 已检查；控制器、主类、任务卡、契约无差异；观测仅写私有缓存和日志 |
| 游戏内 Build & Reload、运行、人工验收 | **未测试**，等待负责人 |
| 10,000 次稳定性/性能 | 未测试，本轮未进入 T07 |

15 组覆盖：零/单/多目标及半径边界；等距与零距离锁定；100/90/80/79 及 80 相邻浮点值；死亡/失活/超范围/友好/城镇/不可追击/无效最大生命重选；相对位置/速度/生命比；NaN/Infinity/非法生命/身份/半径/溢出；扫描中途失败恢复；读取后和最终身份复核失败；槽位复用消除旧滞回；输入不变及两组有效性独立；正式 OnSpawn/SetDefaults 在同对象同槽同类型上更新身份；世界切换；适配器异常替换旧结果；日志节流；暂停/菜单/多人/服务器与无控制或实体写回。

自动测试不加载 Terraria 引擎，不证明其真实调用顺序、物理时序或游戏控制回归。测试中的无副作用检查覆盖替身的控制输入、位置、速度及生命；真实游戏表现仍须下表验收。

复现命令（仓库根目录 PowerShell）：

```powershell
dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj --no-restore -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0
dotnet run --project terraria_mod/tests/TargetObservation.Tests/TargetObservation.Tests.csproj
dotnet run --project terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj
git diff --check
git diff --exit-code 1c403db -- terraria_mod/TerrariaRLBridge/TerrariaRLBridge.cs terraria_mod/TerrariaRLBridge/Players/RLControlPlayer.cs docs/phase-02-observation-contract.md docs/phase-02-task-card-updated.md
```

## 人工游戏验收单（待负责人填写）

1. tModLoader 开发模组界面执行 Build & Reload，记录编译/加载结果，并检查可能生成的本地化差异。进入已有单人测试世界，观察自然生成或负责人手动安排的普通敌人；本实现不生成/操控 NPC。
2. 只读查看日志，场景尽可能保持两秒以上，记录对应 session/seq/tick、身份和数值。距离以中心为准，屏幕视觉距离不能用于证明精确 80% 边界；精确边界已有合成测试。

```powershell
Get-Content 'F:\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log' -Tail 100 -Wait | Select-String '\[P02-T0[23]\]'
```

| 场景 | 预期依据 | 实测记录 |
|---|---|---|
| 无合格敌人/仅友好或城镇 NPC | valid=true，present=false，数值零，identity=null | 待测 |
| 单个普通敌人 | present=true；左右上下相对方向正确，生命比随受伤变化 | 待测 |
| 玩家与目标都移动 | 相对速度为目标减玩家，单位 px/Tick，保持世界坐标方向 | 待测 |
| 多个敌人接近/交叉 | 小幅距离竞争保持身份，明显更近时切换，观察两秒以上 | 待测 |
| 目标死亡/失活/离开 1200 px | 下一采样重选合格敌人或有效空集合 | 待测 |
| 同槽同类型再生 | 日志槽号相同时出生序号不同；若未自然遇到此情况，保留待测，不臆造证据 | 待测 |
| 玩家死亡与复活 | 玩家仍存在时可读 NPC；不触发任何控制或重置 | 待测 |
| 暂停、菜单、退世界再进入 | 暂停无新样本；新世界 session 改变、seq 从 1 开始，无旧身份 | 待测 |
| 多人/服务器 | 不发布观测，控制禁用规则保持 | 待测 |
| NumPad1/2/3 与手动恢复 | 左右、切换、停止优先、手动恢复均正常 | 待测 |
| 聊天/背包/死亡/失焦/暂停/世界切换安全保护 | Phase 01 行为不受观测模块影响 | 待测 |

故障路径使用自动注入测试，不要求在真实世界制造读取异常或破坏存档。原生不可攻击但危险的 NPC 不在候选集合；单目标不构成完整威胁感知。实际引擎出生回调、重新加载及变形行为仍须游戏证据确认。

- 实测环境/日志证据：待填写。
- 负责人验收结论/日期：待填写。

## Git 与停止边界

未执行 commit/push/tag 或其他 Git 写操作。人工验收后由负责人使用 GitHub Desktop 提交，建议：`feat: 实现P02-T03目标NPC只读观测与测试`。

本轮完成后停止，等待人工游戏验收。未实施 T04～T08、TCP、Gymnasium、PPO 或 Soft Reset。
