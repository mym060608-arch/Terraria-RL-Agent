# P02-T05：钩爪最小实时观测

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

日期：2026-11-04。状态：代码及自动测试完成，游戏内运行与人工验收未测试。仅 T05，未进入 T06；未执行 Commit、Push、Tag。

## 文件变更

新增：

- `terraria_mod/TerrariaRLBridge/Observation/HookObservation.cs`：五字段值快照、组有效性及独立诊断。
- `terraria_mod/TerrariaRLBridge/Observation/HookObservationSource.cs`：只读槽位检查、基础钩爪适配器、扫描与代表点选择。
- `terraria_mod/tests/HookObservation.Tests/HookObservation.Tests.csproj`、`Program.cs`：无第三方依赖的 15 组测试。
- `docs/phase-02-t05-hook-observation.md`：本报告。

修改：

- `PlayerObservationSystem.cs`：同一 PostUpdateEverything 回调采集、输出 `[P02-T05]`。
- `PlayerObservationStream.cs`：同一 session/seq 快照承载 Hook；原因及状态变化加入原有 D 日志条件。
- `tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj`：链接快照需要的钩爪值类型。
- `tests/TargetObservation.Tests/GameStubs.cs`：仅扩展测试替身，供 T03/T04/T05 共用。

无删除。Phase 01 主类/控制器、契约、任务卡、武器配置、正式模组工程、依赖、安装文件、本地化、存档和 Junction 未修改。

## 支持配置与 API 核验

本次采用明确的固定来源 `Player.miscEquips[4]`，允许原版基础 **Grappling Hook / 抓钩** 或空槽；不自动选择库存来源、不切换装备。空槽且无活动钩爪为有效无钩爪；槽位移除但原钩仍活动时返回 `active_hook_source_mismatch` 并清零，直到实际实体消失，不沿用旧装备或锚点。库存钩爪直接使用不属于本配置。

- `ItemID.GrapplingHook = 84`，对应 `ProjectileID.Hook = 13`。`ItemID.Hook = 118` 是材料，不是所选装备。
- .NET SDK 实测 `8.0.427`。本机 DLL ProductVersion 为 `1.4.4.9+2026.09.3.1|2026.09|stable|Stable|4f072c7a2aaad0c35ef7455f5195c526f2a9066a|5250978667663313130`，不是初始化记录的 2026.8.3.0。
- DLL：`F:\Steam\steamapps\common\tModLoader\tModLoader.dll`，SHA256 `BF2CA4D53512D064FAE664170A0D21ECC5E2ED51B5E917D871EC78CC449263E9`。
- 使用本机已有 Mono.Cecil 0.11.6 只读查看程序集 IL，无安装新工具、无调用游戏 AI。临时摘录位于被 Git 忽略的 `.ai-scratch/t05/`。
- `Item.SetDefaults1`：入口 switch 对 item type 减 1；第 83 项对应 84，跳到 `IL_2056`；`IL_2082–2084` 写入 shoot=13。
- `Projectile.SetDefaults`：`IL_0373` 比较 type=13，`IL_038f–0390` 设置 aiStyle=7，即 `ProjAIStyleID.Hook`。
- `Projectile.AI_007_GrapplingHooks`：`IL_0407–0413` 为 ai[0]=0 的飞行分支；`IL_0ca4–0cb0` 为 1 的收回分支；碰撞附着路径 `IL_0b9c–0ba7` 写入 2；`IL_0e25–0e31` 为 2 的持续附着分支。持续附着支撑失效会改为 1 并返回。
- 首次/持续附着路径分别在 `IL_0979–09aa`、`IL_0ed4–0f05` 写入 `grappling[grapCount]=whoAmI` 并递增计数。因此列表内容是 Projectile 槽号，**不是 identity**；只检查 grapCount 有效前缀，忽略尾部旧值。
- 附着必须同时满足已支持类型、active、本地 owner、ai[0]=2、位于有效 grappling 列表。列表与实体不一致保守输出 `attachment_grappling_mismatch` 或实体错误，不伪造正常未发射。实际采样边界上是否出现瞬时列表不同步，仍须游戏验收。

在线官方资料：[Player API](https://docs.tmodloader.net/docs/stable/class_player.html)（miscEquips 槽次序、grappling/grapCount）、[Projectile API](https://docs.tmodloader.net/docs/stable/class_projectile.html)、[官方 Projectile 补丁](https://github.com/tModLoader/tModLoader/blob/1.4.4/patches/tModLoader/Terraria/Projectile.cs.patch)。滚动网页不证明完整 AI 编码；以上状态结论来自本机实际程序集，版本变化需重新核验。

## 五字段、有效性及只读性

| 契约字段 | 本次来源与条件 |
|---|---|
| hook_equipped | 指定槽内 type=84 且 stack>0；空槽 false 且有效 |
| hook_active | 当前扫描中 active、owner=Main.myPlayer、type=13 且适配器成功解析的对象存在 |
| hook_attached | 当前受支持对象中至少一个 ai[0]=2，且与 grappling 对照一致 |
| hook_anchor_valid | 附着集合非空且所有相关数据有效 |
| hook_anchor_relative | 代表 Projectile.Center 减 Player.Center；两个 C# float，px，X 右 Y 下；无锚点 (0,0) |

代表点按 `(距离平方, identity, whoAmI)` 升序选择；每次重新计算，不缓存轨迹或上次锚点。聚合算法用合成多根基础钩爪测试，**不表示原版基础钩爪支持同时多根，也不表示其他多钩物品已适配**。

L 不成立、反重力/坐骑、其他模组、未知物品/钩爪 Projectile、错误 AI、非法坐标/列表、读失败均使整个钩爪组无效：五字段清零，reason 非空。正常飞行/收回可以 active=true、attached=false。`hook_valid`、state、计数、类型和代表身份属于调试/有效性层，不新增模型字段，也不是完整 V1 的 sample_usable。

只读使用 `controlHook` 辅助诊断，不消费/修改输入；不调用 QuickGrapple、AI、Shoot、NewProjectile、Kill、抓取/移动/控制方法。适配接口只提供类型与状态解析，未来增加类型必须独立核验。

## 发射失败的可观测边界

当前 API 状态快照没有可靠的“尝试发射但失败”事件及原因。最小方案：

- `controlHook=true` 且没有可观测活动钩爪：`hook_valid=False`、`reason=launch_requested_no_projectile_observed`，明确表示证据不足，不称为正常未发射，也不捏造具体失败原因。
- 未命中方块、到达距离限制后，实际实体进入收回状态：有效 `state=retracting`，active=true，锚点清零。不能仅凭收回推断“未命中”，因为手动收回也可能同样表现。
- 输入已释放且实体不存在：`state=idle_no_launch_evidence`，只描述当前无活动对象，不证明历史上没有失败。发生在两个采样间、或游戏已清除输入的失败不能可靠识别。

如要求每一次失败都给出确切原因，需另行批准发射事件观测/短期事件关联；本任务不新增 Hook、不追踪历史、不改字段来伪装满足该更强要求。

## 实测结果

| 项目 | 本次结果 |
|---|---|
| .NET 模组编译 | 通过，最终 0 错误、0 警告；首轮 2 处常量命名警告已修正 |
| T05 自动测试 | 15/15 组通过 |
| T02 / T03 / T04 回归 | 分别 14/14、15/15、19/19 组通过 |
| git diff --check | 通过；新增文本另行检查 |
| 只读及变更范围检查 | 控制器等保护文件无差异，采集无游戏状态写操作；合成只读测试通过 |
| 游戏内 Build & Reload、实际时序及人工验收 | **未测试** |

测试直接链接正式源文件，以游戏替身构造状态；覆盖无钩爪、空闲、飞行、附着、拉动、收回、消失、再次发射、发射请求无实体、未知类型/AI、owner 过滤、三层排序、死亡/复活、换世界、暂停/菜单/多人、读取失败、日志节奏与只读性。多人只测试归属过滤及现有禁用门，不声称支持多人采样。未做 T07 性能/10,000 次测试。

复现命令（项目根目录 PowerShell）：

```powershell
dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj --no-restore -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0
dotnet run --project terraria_mod/tests/HookObservation.Tests/HookObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/TargetObservation.Tests/TargetObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/AimWeaponObservation.Tests/AimWeaponObservation.Tests.csproj
git diff --check
```

BuildMod=false 只构建仓库 DLL，不部署模组。未用编译通过代替加载或游戏内通过。

## 人工游戏验收步骤与预期日志

1. tModLoader 开发模组界面执行 Build & Reload，记录错误/警告及本地化差异。使用单人测试人物/世界，仅加载本模组与 tModLoader，正常重力、无坐骑。
2. 将基础 Grappling Hook（84）放入装备界面钩爪槽。通常可由 Hook 材料与锁链制作；核对实际物品，不能把材料 Hook（118）当成装备。保留手动操作，不启动自动钩爪控制。
3. 只读跟随日志：

```powershell
Get-Content 'F:\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log' -Tail 100 -Wait | Select-String '\[P02-T05\]'
```

| 操作 | 预期日志 |
|---|---|
| 钩爪槽空，库存钩爪先移入箱子，且无旧活动钩爪 | hook_valid=True，state=no_hook；五字段 false/零 |
| 装入基础抓钩，不按发射 | item_type=84，state=idle_no_launch_evidence；equipped=True，其余 false/零 |
| 向空旷方向手动发射 | state=flying；active=True、attached=False、anchor_valid=False、相对值 (0,0) |
| 向近处墙壁/天花板发射并附着 | state=attached；active/attached/anchor_valid=True；右侧锚点 X 正，上方锚点 Y 负 |
| 持续观察附着拉动 | 相对坐标按实际玩家中心变化，接近时距离通常减小；不保留发射时坐标 |
| 手动跳跃脱离/收回，或向过远空旷处发射让其收回 | 收回实体存在时 state=retracting、active=True，其余附着字段 false/零；消失后 idle |
| 反复向不同方向发射 | 新的附着点及时替换；飞行间隙锚点为零 |
| 空钩爪槽且库存无钩爪时按发射，或观察游戏拒绝发射情况 | 若 S 时仍能读到 controlHook 且无实体，输出 launch_requested_no_projectile_observed；否则注明“未捕获发射请求”，不可记为已验证失败原因 |
| 收回后卸下；附着中尝试卸下 | 前者 no_hook；若后者仍有实体，active_hook_source_mismatch、整组清零，实体消失后 no_hook |
| 换未支持的宝石钩/其他钩爪 | unsupported_hook_item，整组无效；换回基础钩后按实际状态恢复 |
| 死亡/复活 | 死亡 player_not_alive 且清零；复活重新读取当前状态 |
| 退出再入世界 | 新 session，seq 从 1，无旧锚点；暂停/菜单不发布新样本 |
| Phase 01 回归 | NumPad1/2 左右切换、NumPad3 停止、恢复手动及聊天/背包/死亡保护行为保持原状 |

首样本、每 60 次采样、诊断原因或状态变化输出；拉动坐标变化本身不逐帧刷屏。快速状态可能未被采样捕获，应录屏并重复操作，不能以缺少一条日志证明该状态不存在。若出现 attachment_grappling_mismatch，请保留前后 session/seq/tick 日志并停止验收判断，不能将其忽略为通过。

其余原版钩爪、模组钩爪、库存发射来源、反重力/坐骑及其他模组上下文未支持。没有轨迹历史、绘图、发射成功事件、失败原因推断或多人生效能力。

人工验收结果由项目负责人填写。验收通过后可用提交信息 `feat: 实现P02-T05基础钩爪只读实时观测`；提交和推送由负责人执行。
