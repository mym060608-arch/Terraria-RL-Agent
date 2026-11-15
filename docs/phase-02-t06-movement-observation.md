# P02-T06：移动能力与运动参数只读观测（v2 修订）

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

日期：2026-11-04。状态：代码、编译与自动测试完成；**游戏内运行与人工验收未测试**。仅执行 P02-T06（含 v2 修订），未进入 T07（地形/危险/性能聚合），未实现 TCP、Gymnasium、PPO；未执行 Commit、Push、Tag。

v2 修订在 v1 已实现的六个能力字段基础上，补齐史莱姆王战前阶段的快跑、跳跃增强与运动参数观测。原六个字段的名称、类型与有效性语义不变；v1 的 20 组自动测试全部保留。

## 1. 文件变更

新增（v1 起，本次未新增文件）：

- `terraria_mod/TerrariaRLBridge/Observation/MovementObservation.cs`：十二字段值快照、纯值输入、映射与有效性规则（不依赖游戏运行时）。
- `terraria_mod/TerrariaRLBridge/Observation/MovementObservationSource.cs`：只读状态读取、受支持能力目录、诊断与状态摘要。
- `terraria_mod/tests/MovementObservation.Tests/MovementObservation.Tests.csproj`、`Program.cs`：无第三方依赖的 30 组测试。
- `docs/phase-02-t06-movement-observation.md`：本报告。

修改：

| 文件 | v2 改动 |
|---|---|
| `Observation/MovementObservation.cs` | 字段由 6 增至 12；输入新增六个运动参数；新增 `invalid_run_parameters`、`invalid_jump_parameters` 失败闭合 |
| `Observation/MovementObservationSource.cs` | 读取 `maxRunSpeed/accRunSpeed/runAcceleration/Player.jumpSpeed/Player.jumpHeight/autoJump`；诊断新增鞋/沙地/气球/蛙腿标志；状态摘要新增 `run/jump/auto_jump` |
| `Observation/PlayerObservationSystem.cs` | `[P02-T06]` 日志追加六个新字段与五个原始标志；不改采样时序与生命周期 |
| `tests/TargetObservation.Tests/GameStubs.cs` | 只为测试替身补充运动参数字段（含 `Player.jumpSpeed/jumpHeight` 静态字段） |
| `tests/MovementObservation.Tests/Program.cs` | 新增 10 组测试并更新 2 处旧断言（基线不再全零）；新增合成开销初查输出 |
| `docs/phase-02-observation-contract.md` | 契约同步修订：移动能力组 6→12 字段，总量 38/2749 → **44/2755** |
| `tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj` | （v1 起）链接新增值类型文件 |

无删除。Phase 01 主类与控制器、T04 武器、T05 钩爪逻辑、武器配置、正式模组工程、依赖、本地化、存档和 Junction 均未修改。

## 2. 契约冲突核查与处理

| 项 | 核查结果 | 处理 |
|---|---|---|
| 原 38 字段/2749 维是否包含速度、加速度、跳跃参数 | 不包含。4.1 只有 `player_velocity`（当前速度），4.2 六个字段全是“能力存在/资源”语义 | 若隐式增加训练输入会与已声明的 38 字段冲突；按 v2 任务卡第 6 节同步修订契约 |
| 更新任务卡“移动能力六个最小实时字段”表述 | 与 v2 要求的运动参数直接冲突 | 以 v2 卡为准，在契约中说明修订来源与理由，旧六字段保持不动 |
| T02 是否已输出当前速度 | 已输出 `player_velocity`（世界 px/Tick，`Player.velocity`） | 直接复用，不新增速度字段 |
| 新增字段是否重复 | 两个上限、一个加速度、两个跳跃参数、一个行为开关，与既有 29 个模型字段无语义重叠 | 只增加上述 6 个字段 |
| 修订后总量 | 29 字段/34 标量（含移动组 12）+ 地形 2076 + 环境 579 + 投射物 57 + 有效性 9 | **44 字段 / 2755 标量**，契约第 1、4.5、8、9、11 节已同步 |

未改变已确认的设计目标（能力优先、只读、固定配装、九组有效性、三层分离）；未提前实现 T07 聚合、性能采样或训练接口。

## 3. 本机程序集 API 与状态语义核验

- 程序集：`F:\Steam\steamapps\common\tModLoader\tModLoader.dll`，ProductVersion `1.4.4.9+2026.09.3.1|2026.09|stable|Stable|4f072c7a2aaad0c35ef7455f5195c526f2a9066a|5250978667663313130`，SHA256 `BF2CA4D53512D064FAE664170A0D21ECC5E2ED51B5E917D871EC78CC449263E9`。
- .NET SDK 实测 `8.0.427`；只读使用本机已有 Mono.Cecil 0.11.6 反汇编，未安装新工具、未执行游戏逻辑。临时摘录位于被 Git 忽略的 `.ai-scratch/t06/`。

### 3.1 v1 已核验（沿用，未改动）

| 结论 | 证据 |
|---|---|
| `ExtraJumpState` 只有 `_enabled/_available/_active/_disabled`；`Enabled = _enabled && !_disabled`、`Available = Enabled && _available` | `get_Enabled`/`get_Available` IL_0000–0016 |
| `Player.GetJumpState` 引用返回 `extraJumps[jump.Type]`；`Player.extraJumps` 非 public，公开入口为 `Player.ExtraJumps` | `GetJumpState` IL_0000–0016；字段可见性 nonpublic |
| 落地/刷新才恢复 `Available`；`ProcessJumps` 还需 `CanStart` | `ExtraJumpLoader.RefreshJumps`、`ProcessJumps` |
| `blockExtraJumps` 原版只在 `ResetEffects` 置 false | `ResetEffects` IL_0be1；读取于 `JumpMovement` IL_063f、`AnyExtraJumpUsable` IL_0001 |
| `dashType`：Tabi/MasterNinjaGear→1、EoCShield(3097)→2、耀斑→3、水晶忍者→5 | `ApplyEquipFunctional` IL_1077/108b/10ba；`UpdateArmorSets` IL_1384/17c3 |
| `dashDelay>0` 为冷却（每 Tick −1），`-1` 为冲刺进行中，SoC 命中置 30 | `DashMovement` IL_050d–0549、IL_0c46、IL_0d8e/1103/12f6/150d、IL_01f8 |
| `wingTimeMax = GetWingStats(wingSlot).FlyTime`，`wingsLogic = wingSlot` | `ApplyEquipFunctional` IL_1c57–1c72、IL_2007–204f |
| `wingTime` 由 `RefreshMovementAbilities` 置满、飞行递减；`empressBrooch` 每帧重置即无限飞行 | `RefreshMovementAbilities` IL_0002–0008；`WingMovement` IL_078d–07aa |

### 3.2 v2 新增核验

| 结论 | 证据（程序集内 IL） |
|---|---|
| 每帧默认值在 `Player.Update` 开头写入：`jumpHeight=15`、`jumpSpeed=5.01`、`maxRunSpeed=3`、`runAcceleration=0.08`、`runSlowdown=0.2`、`accRunSpeed=maxRunSpeed` | `Player.Update` IL_0048–0086 |
| `UpdateJumpHeight()` 每帧由 `Player.Update` 调用一次，按当前玩家重算静态 `jumpHeight/jumpSpeed` | `Player.Update` IL_31a9 调用 |
| 红气球类：`jumpBoost` 为真时 `jumpHeight=20`、`jumpSpeed=6.51`（同时改变持续时间与初速度） | `UpdateJumpHeight` IL_004a–005e；`ApplyEquipFunctional` IL_1156–115f（item 159 Shiny Red Balloon） |
| 蛙腿：`autoJump=true`、`jumpSpeedBoost += 1.6`、`extraFall += 10`；`frogLegJumpBoost` 在原版无写入点（仅 `ResetEffects` 置 false），属模组预留 | `ApplyEquipFunctional` IL_09a8–09cb（item 2423）；`frogLegJumpBoost` 写入点仅 `ResetEffects` |
| 最终跳跃参数 = 基础值 + `jumpSpeedBoost`（另按 moonLordLegs/wereWolf/portableStool 调整），再按 `sticky`（÷10、÷5）与 `dazed`（÷5、÷2）折算 | `UpdateJumpHeight` IL_0063–0172 |
| 起跳时 `velocity.Y = -jumpSpeed * gravDir`、`Player.jump = jumpHeight`；`Player.jump` 只是剩余驱动帧 | `JumpMovement` IL_05b2–05d5；`Player.jump` 另在碰撞/抓钩/坐骑等 6 处被清零或重设 |
| 水平：`accRunSpeed` 是快跑分支上限，`maxRunSpeed` 是普通上限；`(accRunSpeed+maxRunSpeed)/2` 仅作内部中间量 | `HorizontalMovement` IL_0051–0064、IL_09f7、IL_0ba2；冷伤状态 `accRunSpeed = maxRunSpeed`（IL_0000–000f） |
| 四种基础快跑鞋都把 `accRunSpeed` 写成 **6**：Hermes(54)、Flurry(1579)、Sailfish(3200)；Dunerider/SandBoots(4055) 另置 `desertBoots=true` | `ApplyEquipFunctional` IL_0f64–0f6e、IL_0f8d–0f9a、IL_0fa5–0fb2、IL_0104–0239 |
| 多双鞋不累加：写入是赋值 6，且 `Update` 每帧先重置 `accRunSpeed = maxRunSpeed` | 同上 + `Player.Update` IL_007b–0081 |
| 沙丘行者靴沙地加成：`runningOnSand && desertBoots` 时 `maxRunSpeed/accRunSpeed/runAcceleration/runSlowdown` 各 ×1.75，原地写回 | `Player.Update` IL_434d–439b；`FloorVisuals` IL_00df 设置 `runningOnSand` |
| 其他原地改写上限/加速度的状态：冰面 `slippy/slippy2`、`powerrun`（tile 198，×3.5 上限）、潜行 ×0.3 | `Player.Update` IL_430a–4343、IL_43a5 起、IL_2cf0–2d0f；`FloorVisuals` IL_00b4–00bd |
| 坐骑时跳跃参数改用 `Mount.JumpHeight/JumpSpeed`，故坐骑必须整组无效 | `UpdateJumpHeight` IL_0000–0045 |

在线官方资料：[Player API](https://docs.tmodloader.net/docs/stable/class_player.html)（`maxRunSpeed/accRunSpeed/runAcceleration/jumpSpeedBoost/jumpHeight/jumpSpeed/autoJump`）、[ExtraJumpState API](https://docs.tmodloader.net/docs/stable/struct_extra_jump_state.html)、[ExtraJump API](https://docs.tmodloader.net/docs/stable/class_extra_jump.html)。滚动网页只作参考，语义以上表实测为准。

## 4. 十二字段：来源、单位、映射与有效性

| 契约字段 | 类型 | 来源（本机已核验） | 单位/语义 | 映射 | 有效性/缺省 |
|---|---|---|---|---|---|
| `extra_jump_enabled` | bool | 5 个受支持瓶类跳跃的 `GetJumpState(...).Enabled` | 是否存在受支持且启用的额外跳跃 | 任一为 true 即 true | L、F；无能力 false 且有效 |
| `extra_jump_available` | bool | 同上 `.Available` 与 `Player.blockExtraJumps` | 启用且未消耗且未被全局禁止 | `Enabled && Available && !blockExtraJumps` | 同上；不代表下一次按键必成 |
| `dash_enabled` | bool | `Player.dashType` | 是否存在受支持原版冲刺能力 | `dashType != 0` | L、F；无能力 false；未知类型整组无效 |
| `dash_cooldown_ticks` | int32 | `Player.dashDelay` | 再次登记冲刺前的冷却 Tick | 有冲刺时 `max(0, dashDelay)`，无冲刺时 0 | L、F；`-1` 表示冲刺中，映射为 0；`< -1` 整组无效 |
| `flight_enabled` | bool | `Player.wingsLogic` | 是否存在受支持有限时长翅膀 | `wingsLogic > 0` | L、F；无翅膀 false；火箭靴/无限飞行/坐骑不套用 |
| `flight_remaining_ratio` | float32 | `Player.wingTime / wingTimeMax` | 剩余翅膀资源 [0,1] | 原值，不裁剪；无能力 0 | L、F；分母 ≤0 或分子非有限/越界使整组无效；`wingTime=0` 是有效耗尽 |
| `normal_run_speed_cap` | float32 | `Player.maxRunSpeed` | 普通奔跑速度上限，px/Tick | 原值 | L、F；非有限或 ≤0 使整组无效 |
| `sprint_speed_cap` | float32 | `Player.accRunSpeed` | 快跑速度上限，px/Tick | 原值 | 同上 |
| `run_acceleration` | float32 | `Player.runAcceleration` | 水平奔跑加速度，px/Tick² | 原值 | L、F；非有限或 <0 使整组无效 |
| `jump_launch_speed` | float32 | `Player.jumpSpeed`（静态） | 一次普通跳跃的初始竖直速度标量，px/Tick | 原值 | L、F；非有限或 <0 使整组无效 |
| `jump_duration_ticks` | int32 | `Player.jumpHeight`（静态） | 一次普通跳跃的跳跃驱动 Tick 数（总时长参数，非剩余值） | 原值 | L、F；<0 使整组无效；0 表示当前无驱动能力 |
| `auto_jump_enabled` | bool | `Player.autoJump` | 持续按住跳跃键是否自动连续跳跃 | 原值 | L、F；无能力 false 且有效 |

说明：

- **当前速度不用这些字段**：水平/竖直速度仍由 T02 的 `player_velocity`（`Player.velocity`）提供；本组只描述上限、加速度与跳跃参数，避免“当前速度”与“最大速度”混用。
- **始终读取生效值，不由装备 ID 推导**：沙地加成、冰面、潜行等在原版中直接写回上述字段，采集到的是当帧最终值；装备身份只出现在诊断字符串里。
- **静态跳跃参数**：`Player.jumpSpeed/jumpHeight` 是静态字段，由 `Player.UpdateJumpHeight()` 针对当前玩家每帧重算；本项目只在单人、非暂停、非菜单、无坐骑条件下读取（多人已被现有系统禁用），因此与本地玩家一致。
- 单位保持原始游戏单位；模型侧归一化留给后续适配层（本组不实现）。

## 5. 训练装备边界与支持清单

史莱姆王战前（已可击败克苏鲁之眼、未解锁哥布林工匠）阶段需要支持并验收：

| 类别 | 物品 | 观测表现 |
|---|---|---|
| 额外跳跃 | 云朵瓶、暴雪瓶、沙暴瓶 | `extra_jump_enabled/available`、`enabled_jumps` |
| 快跑 | 赫尔墨斯靴、疾风雪靴、沙丘行者靴、旗鱼靴 | `sprint_speed_cap=6`（普通上限 3）、`run=fast`；快跑鞋不是冲刺饰品 |
| 快跑（沙地） | 沙丘行者靴在沙、砂岩、硬化沙上 | `normal_run_speed_cap≈5.25`、`sprint_speed_cap≈10.5`、`run_acceleration≈0.14`、`run=fast_sand`；离开地形恢复 |
| 冲刺 | 克苏鲁护盾（`ItemID.EoCShield=3097`） | `dash_enabled=True`、`raw_dash_type=2`、冷却 Tick |
| 飞行 | 雏翼 | `flight_enabled=True`、`flight_remaining_ratio` 递减/耗尽/恢复 |
| 跳跃增强 | 闪亮红气球 | `jump_launch_speed=6.51`、`jump_duration_ticks=20`、`jump=balloon` |
| 跳跃增强 | 蛙腿 | `jump_launch_speed≈6.61`、`auto_jump_enabled=True`、`jump=frog` |

臭屁瓶、海啸瓶保留已有代码支持与自动测试，但本阶段不强制游戏内验收（臭屁瓶需工匠作坊，不属当前自然进度配装）；其他跳跃瓶按同一路径验收。

本阶段明确不进入验收范围：坐骑及坐骑运动系统；火箭靴、幽灵靴及更高级合成靴；忍者袜/忍者大师装备及其他后期冲刺来源；困难模式翅膀；翱翔徽章、重力球；模组提供的移动能力。现有失败闭合诊断保留，不因缩小训练范围删除兼容代码或测试。

| 不支持项 | 处理 |
|---|---|
| 坐骑/反重力/其他模组 | 整组无效（`unsupported_player_state` / `unsupported_mod_context`） |
| 脚蹼水中额外跳跃 | 不并入字段；`unsupported_sources=flipper` |
| 火箭靴系列飞行 | 不映射到翅膀字段；`unsupported_sources=rocket_boots` |
| 无限飞行（Soaring Insignia 等） | 有翅膀时整组无效（`unsupported_unlimited_flight`） |
| 未知冲刺类型 | 整组无效（`unsupported_dash_type`） |

## 6. 诊断原因

| reason | 触发条件 |
|---|---|
| `movement_player_missing` | 本地玩家不存在/不活跃 |
| `movement_player_not_alive` | 死亡或幽灵 |
| `unsupported_player_state` | 反重力或坐骑（含 `Player.mount` 为空） |
| `unsupported_mod_context` | 除 ModLoader 与本模组外还有其它模组 |
| `unsupported_dash_type` | `dashType` 不在 {0,1,2,3,5} |
| `invalid_dash_delay` | `dashDelay < -1` |
| `invalid_wing_logic` / `invalid_wing_time_max` / `invalid_wing_time` | v1 规则（未改动） |
| `unsupported_unlimited_flight` | 有翅膀且 `empressBrooch` 为真 |
| **`invalid_run_parameters`** | `maxRunSpeed`/`accRunSpeed` 非有限或 ≤0，或 `runAcceleration` 非有限/为负 |
| **`invalid_jump_parameters`** | `Player.jumpSpeed` 非有限或为负，或 `Player.jumpHeight` 为负 |
| `extra_jump_state_unavailable` / `extra_jump_catalog_unavailable` / `extra_jump_index_out_of_range` | 额外跳跃状态读取不可用（v1 规则） |
| `movement_read_failed:<Exception>` | 其它读取异常 |

状态摘要（仅日志与节流判断）：`jumps=<id 列表|none>;available=<True|False>;dash=<none|ready|cooldown|dashing>;flight=<none|wings|wings_exhausted>;run=<normal|fast|fast_sand>;jump=<base|balloon|frog|balloon+frog>;auto_jump=<True|False>`。`run` 由“沙地标志或实际上限差”判断，`jump` 由气球/自动跳跃标志判断，均来自状态而非装备 ID。

## 7. 只读性与性能初步检查

- 新增读取项全部为 `Player` 公开字段与 `Player` 静态跳跃参数：`maxRunSpeed/accRunSpeed/runAcceleration/autoJump/jumpBoost/jumpSpeedBoost/frogLegJumpBoost/desertBoots/runningOnSand/Player.jumpSpeed/Player.jumpHeight`。
- 不调用 `UpdateJumpHeight/HorizontalMovement/JumpMovement/DoCommonDashHandle/RefreshDoubleJumps/AnyExtraJumpUsable/ProcessJumps` 等会改变状态或触发动作的方法；不写任何玩家/世界/输入状态；不装备、不移动、不跳跃、不冲刺、不飞行。
- 自动测试在采集前后比对：`dashType/dashDelay/wingTime/wingTimeMax/maxRunSpeed/accRunSpeed/runAcceleration/autoJump/jumpBoost/desertBoots/runningOnSand`、静态 `jumpSpeed/jumpHeight`、额外跳跃状态均未被修改，两次采集结果完全一致。
- 性能初查（**合成替身**，20,000 次采集）：约 `0.0009 ms/次`。该数值只说明适配层自身没有明显退化，**不代表游戏内开销**；真实测量属 T07。当前实现与 T04/T05 一样，每次采样会构造少量字符串与列表，T07 需连同这些分配一起测量。

## 8. 实测结果

| 项目 | 本次结果 |
|---|---|
| .NET 模组编译 | 通过，0 错误、0 警告 |
| T06 自动测试 | **30/30 组通过**（v1 的 20 组全部保留，新增 10 组） |
| T02 回归 | 14/14 组通过 |
| T03 回归 | 15/15 组通过 |
| T04 回归 | 25/25 组通过 |
| T05 回归 | 15/15 组通过 |
| `git diff --check` | 通过；新增文本另查无尾随空白、UTF-8 无 BOM |
| 游戏内 Build & Reload、实际时序、人工验收 | **未测试** |

新增 10 组测试覆盖：无装备基线（含六个参数的原版基线值）、四种快跑鞋只抬高快跑上限且不产生冲刺、沙丘行者靴沙地加成与离开地形恢复、沙地但未穿沙靴不误报、多双鞋不叠加、快跑鞋与克盾共存、红气球提高初速度与持续时间、蛙腿提高初速度并启用自动跳跃、七种跳跃/能力组合（含“高度提升≠额外跳跃次数”）、雏翼飞行资源与耗尽、非法跑动参数与非法跳跃参数分别失败闭合、换装不残留旧值、日志节流随 `run`/`jump` 状态变化、只读性、系统级快照与暂停/菜单/多人/换世界。

复现命令（项目根目录 PowerShell）：

```powershell
dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj --no-restore -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0
dotnet run --project terraria_mod/tests/MovementObservation.Tests/MovementObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/TargetObservation.Tests/TargetObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/AimWeaponObservation.Tests/AimWeaponObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/HookObservation.Tests/HookObservation.Tests.csproj
git diff --check
```

`BuildMod=false` 只构建仓库 DLL，不部署模组；编译通过不代表加载或游戏内通过。

## 9. 人工验收

准备工作：单人测试人物/世界，仅加载本模组与 tModLoader，正常重力（卸下重力球），不骑坐骑，不装备 Soaring Insignia。

| 用途 | 准备 |
|---|---|
| 基线 | 卸下所有快跑鞋、跳跃饰品、冲刺饰品、翅膀；额外跳跃与脚蹼放箱子 |
| 快跑 | 赫尔墨斯靴、疾风雪靴、旗鱼靴、沙丘行者靴（分别单独装备） |
| 沙地 | 沙块/砂岩/硬化沙平台与普通草地各一段；穿沙丘行者靴在其上奔跑 |
| 冲刺 | 克苏鲁护盾（可与快跑鞋同时装备） |
| 跳跃增强 | 闪亮红气球、蛙腿（分别与组合装备） |
| 飞行 | 雏翼 |
| 额外跳跃 | 云朵瓶（可选：暴雪瓶、沙暴瓶） |

先 Build & Reload 记录错误/警告；随后只读跟随日志：

```powershell
Get-Content 'F:\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log' -Tail 100 -Wait |
    Select-String '\[P02-T06\]'
```

| 操作 | 预期日志（`[P02-T06]` 关键部分） |
|---|---|
| 基线：无移动饰品 | `movement_valid=True`、`normal_run_speed_cap=3`、`sprint_speed_cap=3`、`run_acceleration=0.08`、`jump_launch_speed=5.01`、`jump_duration_ticks=15`、`auto_jump_enabled=False`、`state=...;run=normal;jump=base;auto_jump=False` |
| 分别装备四种快跑鞋 | `sprint_speed_cap=6`、`normal_run_speed_cap=3`、`state=...;run=fast`、`dash_enabled=False`（鞋不是冲刺饰品）；四双结果应一致 |
| 沙丘行者靴在沙/砂岩/硬化沙上 | `normal_run_speed_cap≈5.25`、`sprint_speed_cap≈10.5`、`run_acceleration≈0.14`、`raw_desert_boots=True`、`raw_running_on_sand=True`、`run=fast_sand` |
| 跑回普通草地 | 数值回到 `3 / 6 / 0.08`、`raw_running_on_sand=False`、`run=fast` |
| 同时装备两双快跑鞋 | `sprint_speed_cap` 仍为 `6`，不叠加 |
| 快跑鞋 + 克苏鲁护盾 | `sprint_speed_cap=6` 且 `dash_enabled=True`、`raw_dash_type=2`；冲刺后 `dash_cooldown_ticks` 递减 |
| 装备闪亮红气球 | `jump_launch_speed=6.51`、`jump_duration_ticks=20`、`raw_jump_boost=True`、`jump=balloon` |
| 装备蛙腿 | `jump_launch_speed≈6.61`、`jump_duration_ticks=15`、`auto_jump_enabled=True`、`jump=frog`；按住跳跃可连续跳 |
| 红气球 + 蛙腿 | `jump_launch_speed≈8.11`、`jump_duration_ticks=20`、`auto_jump_enabled=True`、`jump=balloon+frog` |
| 云朵瓶（可加红气球/蛙腿） | `extra_jump_enabled=True`、`extra_jump_available` 随跳跃消耗转 False、落地恢复；跳跃高度提升不改变额外跳跃计数 |
| 装备雏翼并飞行 | `flight_enabled=True`、`raw_wings_logic>0`、`raw_wing_time_max>0`；`flight_remaining_ratio` 由 1 逐渐下降；耗尽时 `=0` 且 `movement_valid=True`、`flight=wings_exhausted`；落地恢复 1 |
| 卸下全部饰品 | 回到基线数值；不残留上一次配装的参数 |
| 装备脚蹼 / 火箭靴 | `movement_valid=True`，`unsupported_sources` 出现 `flipper` / `rocket_boots`；六个参数仍为当前生效值 |
| Soaring Insignia + 翅膀 / 坐骑 / 重力球 | `movement_valid=False`，reason 分别为 `unsupported_unlimited_flight` / `unsupported_player_state`；六字段清零而原始值仍打印 |
| 死亡、复活、暂停、换世界 | 死亡 reason=`movement_player_not_alive` 且清零；暂停不发布样本；换世界新 session、seq 从 1 |
| Phase 01 回归 | NumPad1/2 左右切换、NumPad3 停止、恢复手动与聊天/背包/死亡保护保持原状；T02～T05 日志仍在同一 `seq` |

首样本、每 60 次采样、诊断原因或 `state` 变化时输出。快跑/跳跃参数是配装结果而非逐帧量，正常不会刷屏；但 `runningOnSand` 在沙地边缘可能逐帧翻转，导致 `run=fast_sand` 与 `run=fast` 交替并各记一条日志——这是地形边界造成的状态变化，不是参数抖动，请记录位置与频率。快速状态（冲刺中、跳跃消耗瞬间）可能未被采样捕获，应重复操作并录屏，不能以缺少一条日志证明该状态不存在。

## 10. 剩余风险与未解决项

1. **未进行游戏内验证**：全部结论来自本机程序集反汇编与合成替身测试；实际 `PostUpdateEverything` 时点的数值、沙地加成时序、跳跃参数与真实操作的一致性均未经真机确认。
2. **静态跳跃参数**：`Player.jumpSpeed/jumpHeight` 是全局静态值，由最近一次 `Player.UpdateJumpHeight()` 写入。本项目只在单人且坐骑失效时采样，故与本地玩家一致；若将来支持多人或同帧出现其它玩家更新，该字段会不正确，必须重新设计。
3. **`jump_duration_ticks` 是参数而非实际滞空时间**：松键（`releaseJump`）、撞头、抓钩、冰面都会提前结束跳跃驱动；`jumpHeight` 只说明按住跳跃键一次最多驱动多少 Tick。
4. **上限≠当前速度**：`normal_run_speed_cap`/`sprint_speed_cap` 是加速上限，实际速度见 T02 `player_velocity`；冰面 `slippy/slippy2`、`powerrun`（tile 198，×3.5）、潜行（×0.3）都会原地改写上限或加速度，采集反映最终值但不解释原因。
5. **翅膀水平速度未覆盖**：`wingAccRunSpeed`/`wingRunAccelerationMult` 未映射，飞行状态下的水平上限可能高于 `sprint_speed_cap`，本阶段不新增字段。
6. **快跑≠冲刺**：`sprint_speed_cap=6` 只表示加速上限提高，不含冲刺位移；冲刺只看 `dash_enabled`/`dash_cooldown_ticks`。
7. **不支持来源仅诊断**：火箭靴、脚蹼、模组翅膀与模组冲刺仍按 v1 规则处理；若训练配装依赖它们，字段会低估能力。
8. **性能未在引擎内测量**：合成替身 0.0009 ms/次不构成性能结论，10,000 次连续采集与真实开销属 T07。
9. **契约数值已改**：44 字段/2755 维为修订提案，仍需负责人确认；T07 聚合、九组有效性掩码与归一化尚未实现。
10. **雏翼规格未单独核验**：本阶段不依赖其 ItemID（数值全部来自 `wingsLogic/wingTimeMax/wingTime`）；其实测 `raw_wing_time_max` 以游戏内日志为准。

人工验收结果由项目负责人填写。通过后可用提交信息 `feat: 实现P02-T06移动能力与运动参数只读观测`；提交与推送由负责人执行。

## 11. 2026-11-05：rocket_boots 持续误报修复

状态：误报已复现并完成最小修复、自动测试及源码编译；本次修复的游戏内加载/运行与人工验收未测试。以上各节为此前 v2 实现记录，本节单独记录此次修复。

### 根因与字段语义

只读检查 `F:\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log`（最后写入 2026-11-05 16:53:24）：414 条 T06 记录全部含 `unsupported_sources=rocket_boots`。其中 36 条满足 `normal_run_speed_cap=3 sprint_speed_cap=3 run_acceleration=0.08`，例如 session=3、seq=1。日志未记录三个 rocket 原始字段，因此不能仅凭这些日志逐条断定实际配装；默认资源上限导致无装备误报已由正式采集器测试独立复现。

本次重新读取本机程序集，SHA256 与第 3 节一致；复用已有 Mono.Cecil 工具，只读检查 IL，未安装依赖。官方 [Player API](https://docs.tmodloader.net/docs/stable/class_player.html) 也明确 `rocketBoots > 0` 表示能力，且 `rocketTimeMax` 默认为 7。

| 字段 | 真实语义及本机证据 | 来源判断用途 |
|---|---|---|
| `rocketBoots` | 当帧生效的火箭靴能力/类型；`ResetEffects` IL_019e–01a0 清零；`ApplyEquipFunctional` IL_0fb7–0fcf 对 Item 128（火箭靴）写 1，升级饰品另写正值 | 使用 `> 0` |
| `rocketTime` | 剩余火箭资源计数；`RefreshMovementAbilities` IL_000d–0014 从上限补满；`Update` IL_4ccb–4cda 消耗一次资源并设置 `rocketDelay=10`，不是单纯剩余帧数 | 不用作能力判断；耗尽不代表卸装，正值也不证明装备存在 |
| `rocketTimeMax` | 资源容量；`Player::.ctor` IL_0551–0553 无条件初始化为 7，无装备也为正 | 不用作能力判断 |

原判定 `rocketBoots != 0 || rocketTimeMax > 0` 把默认资源容量误当能力来源。每次 Capture 都新建来源列表，无上一帧缓存；资源残留也不应参与能力判断。旧测试替身将上限默认为 0，掩盖了错误。

### 本次文件变更与最小修复

- `MovementObservationSource.cs`：唯一行为改动为使用 `player.rocketBoots > 0`，补充语义注释。
- `tests/TargetObservation.Tests/GameStubs.cs`：默认 `rocketTimeMax=7`，增加 `rocketTime` 替身字段。
- `tests/MovementObservation.Tests/Program.cs`：新增 3 组回归，覆盖无装备（资源 0/7）、火箭靴生效（资源 7/3/0）、同一玩家卸装（保留上限及资源）后恢复和再装备。断言十二字段不变、采集不修改资源；原有翅膀组合测试保留。
- 本文档：追加诊断与验收依据。无删除；保留任务开始前的所有未提交修改。

“装备”自动测试模拟本机 Item 128 生效后的字段状态，调用正式 `MovementObservationSource.Capture()`；不声称自动执行了真实游戏的装备处理或穿脱操作。原六字段、六个运动参数、映射器、契约、采样与日志格式均未因本次修复改动。未进入 T07，未 Commit / Push。

### 实际验证

1. 修复前仅校正替身默认上限，运行 `dotnet run --project terraria_mod/tests/MovementObservation.Tests -c Release`：退出码 1，原无能力基线在 Program.cs 第 42 行失败，复现来源误报。
2. 添加回归后、修改正式判定前再次运行：同一基线断言失败。
3. 修复后运行同一命令：**33/33** 组通过（原 30 组 + 新增 3 组）。
4. 共享替身相关 smoke test：`TargetObservation.Tests` **15/15**、`AimWeaponObservation.Tests` **25/25**、`HookObservation.Tests` **15/15**，均通过 `dotnet run --project terraria_mod/tests/<项目名> -c Release` 执行。
5. `dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj -c Release -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0 --no-restore`：针对本机真实程序集的源码编译通过，0 警告、0 错误；关闭打包/部署目标，未修改安装文件或加载游戏模组。
6. `git diff --check`：通过。游戏界面编译加载、修复后游戏运行、人工验收：**未测试**。

### 人工验收步骤

在 tModLoader 开发模组界面编译并重新加载后，单人、无其他移动能力条件下依次检查：

1. 无装备：`movement_valid=True`，`unsupported_sources=-`，十二字段仍为对应基线。
2. 功能饰品栏装备火箭靴：`unsupported_sources=rocket_boots`；飞行资源耗尽后仍报告此来源；无翅膀时 `flight_enabled=False`、`flight_remaining_ratio=0`。
3. 卸下火箭靴：下一次有效观测恢复 `unsupported_sources=-`，无旧来源残留。

本次修复建议提交信息：`fix: 修复T06火箭靴默认资源上限导致的误报`。提交仍由负责人在验收后执行。
