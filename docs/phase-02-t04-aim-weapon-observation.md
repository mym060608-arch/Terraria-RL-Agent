# P02-T04 修订 v2：交付与人工游戏验收

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

日期：2026-11-04。基线 `main / 6927fb5`。交付状态：**等待人工游戏验收**。

本次在上一轮尚未提交的 T04 改动上修订。用户确认 T03 已验收并推送。本卡仅覆盖真实开荒武器选择、自然词条及相应场景；38 字段/2749 维契约、Phase 01 控制器、T02/T03 的模型字段和采样规则保持不变。

## 文件清单

相对仓库根目录，最终 T04 工作区包含以下新增/修改，无删除：

| 文件 | 变化 |
|---|---|
| `terraria_mod/TerrariaRLBridge/Observation/AimWeaponObservation.cs` | 新增瞄准、计时、配置校验与近似范围数据；v2 增加独立诊断值类型，区分身份与前缀配置失配 |
| `terraria_mod/TerrariaRLBridge/Observation/AimWeaponSource.cs` | 新增只读游戏适配；v2 增加三个 ItemID 身份、配置目录选择、弹药及活动投射物诊断 |
| `terraria_mod/TerrariaRLBridge/Observation/weapon-profile.json` | 三个独立配置入口，默认均 null |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationSystem.cs` | 同一 S 回调采集，输出 T04 及 DETAIL 日志 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationStream.cs` | 同一会话快照附带 T04；身份/弹药诊断变化加入日志条件 |
| `terraria_mod/tests/AimWeaponObservation.Tests/AimWeaponObservation.Tests.csproj` | 无第三方包的测试工程 |
| `terraria_mod/tests/AimWeaponObservation.Tests/Program.cs` | 19 组自动测试 |
| `terraria_mod/tests/TargetObservation.Tests/GameStubs.cs` | 测试专用游戏替身扩展 |
| `terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj` | 链接快照所需类型 |
| `docs/phase-02-t04-aim-weapon-observation.md` | 本文，替换上轮未验收交付说明 |

未修改主类、控制器、总任务卡、既定契约、模组工程、编译配置、本地化、安装文件、存档、Junction、依赖或 Git 配置。

## 武器和有效性

| 实物 | 身份来源 / 配置入口 | 攻击模板与当前支持边界 |
|---|---|---|
| Ice Blade | `ItemID.IceBlade` / `ice_blade` | 明确识别 `swing+ice_projectile:unsupported_adapter`；剑本体与冰弹分层，hybrid 完整适配未核验，配置存在时返回 unsupported_hybrid_adapter，两个模型计时清零且 weapon_valid=false，范围始终无效 |
| Musket | `ItemID.Musket` / `musket` | gun 诊断模板；契约 attack_mode=projectile，要求实际 useAmmo=Bullet、useStyle=Shoot、shoot>0、noMelee=true、非 channel |
| Undertaker | `ItemID.TheUndertaker` / `undertaker` | 同属 gun 模板，但逐次读取自身实际 useTime/useAnimation/shootSpeed/damage/knockBack，不共用固定数值 |

身份仅依据 ItemID，不用显示名称或前缀。自然获得的任意合法前缀均可识别；配置必须填写实际 prefix 和物品属性。改变前缀不改变 identity，但旧配置返回 weapon_prefix_profile_mismatch，防止旧计时或校准被沿用；这保留原契约 type/prefix 匹配要求，不要求重铸成任何指定词条。

仅三个原有模型字段：aim_direction（世界鼠标减玩家中心的单位向量）、weapon_animation_ticks（itemAnimation）、weapon_use_timer_ticks（itemTime）。非法数据不裁剪成有效值；瞄准和武器分组失效。位置轴 X 右、Y 下；距离 <=0.001 px 时瞄准无效且零向量。暂停/菜单/多人不发布；失焦/UI 输入占用使瞄准无效；死亡/幽灵使武器和瞄准无效。

没有增加模型输入。DETAIL、独立配置、包络、原始值都是诊断/配置层。weapon_profile_matches 只表示 T04 子模块，不能当作完整 V1 的 profile_matches 或 sample_usable。

冰雪刃的限制依据原契约第 5.2 节“hybrid 未完成适配则不支持”，也符合 v2 对不支持子模板必须显式报告的要求。识别到挥砍及冰弹不等于已实现混合武器训练支持。即使手填 range_verified=true，也不会绕过 unsupported_hybrid_adapter。

## 配置与诊断

源码路径：`terraria_mod/TerrariaRLBridge/Observation/weapon-profile.json`。通过 Mod.GetFileBytes 读取打包资源，入世界解析一次，每次采样按当前身份选择条目；切换物品不沿用上一条。修改源码 JSON 后必须 **Build & Reload 再入世界**。配置损坏清空加载结果，不使用旧配置。

默认内容：

```json
{
  "ice_blade": null,
  "musket": null,
  "undertaker": null
}
```

先保留默认配置入世界，从日志收集实际属性。然后把当前世界的一把枪和冰雪刃对应的 null 替换为配置对象；另一把枪可继续 null。每个对象包含下列所有字段：

```json
{
  "profile_id": "my-reviewed-loadout-v1",
  "weapon_type": 0,
  "weapon_prefix": 0,
  "attack_mode": "projectile",
  "aim_mode": "cursor_direction",
  "range_shape": "none",
  "range_reach_px": 0,
  "range_half_angle_rad": 0,
  "range_width_px": 0,
  "range_verified": false,
  "base_use_ticks": 0,
  "base_animation_ticks": 0,
  "equipment_signature": "REPLACE"
}
```

上面的 type、基础计时和签名是占位符，不能直接作为有效配置。分别用日志 raw_type、raw_prefix、raw_use_time、raw_use_animation、equipment_signature 替换；不得给两把枪复制假定的相同属性。profile_id 自行命名并随配装/校准变更递增。

冰雪刃对象改为 attack_mode=hybrid、aim_mode=facing、range_shape=sector，范围数值先均 0、range_verified=false。它仍会保持混合适配不支持，同时明确显示未校准。无需为让日志“变绿”填写经验范围。枪械范围为 none，校准为 not_applicable，不使用有限半径代表枪弹射程。

配装签名覆盖人物宽高、物品 scale、该 DamageClass 的玩家攻速修正、armor/miscEquips 各槽 type/prefix、buffType。忽略 Buff 剩余时长和弹药数量；Buff 槽位变化可能保守触发失配。普通重力、无坐骑、仅加载本模组和 tModLoader；其他模组/未知状态不冒充已支持。签名不是完整游戏机制证明；实际配装需人工复核。

| 情况 | 日志诊断 / 预期 |
|---|---|
| 已知武器未配置 | weapon_reason=profile_missing，range_status/calibration_status=unconfigured |
| 配置有近战范围但未校准 | calibration_status=uncalibrated；不输出有效范围 |
| 冰雪刃配置存在 | unsupported_hybrid_adapter；template 同时指出挥砍和投射物，range_valid=false |
| 空手 / 其他武器 | identity=empty / unsupported，weapon_reason=unsupported_weapon |
| 自然前缀与旧配置不同 | identity 不变，weapon_prefix_profile_mismatch；用实际属性重新建立配置 |
| 配置 JSON 损坏 / 类型不匹配 | profile_load_failed:异常类型；属于配置故障，不是正常无弹药 |
| 物品读取故障 | weapon_read_failed；武器组无效，不复用旧值 |
| 诊断读取故障 | ammo_status=diagnostic_read_failed:异常类型；默认诊断数值不得当实际值 |

## 弹药与实际射弹的解释

只用 Player.ChooseAmmo 查询游戏选中的弹药栈，不调用 PickAmmo、消耗、射击或随机伤害计算。对于当前合法上下文中的枪械：

- `ammo_status=musket_ball_available`：选中普通火枪子弹；记录 ammo_type、selected_stack、ammo_damage、ammo_shoot_speed、projectile_type。
- `empty`：没有可选弹药；属性清零。不让上一栈信息残留。
- `unsupported_ammo`：实际选中其他弹药，不宣称本轮已核验其射击机制。
- `unavailable_context`：死亡、幽灵或不支持状态，不执行弹药查询。

无弹药不会自动使两个原有计时字段无效：契约明确计时不承诺有弹药或能成功攻击。weapon_valid=true 且计时 0、ammo_status=empty 是允许的真实状态，不是“可以射击”。没有新增 can_fire 或弹药模型字段。

item_damage/item_knockback/item_shoot_speed 来自当前 Item（含该物品的词条修正），不是最终命中伤害。弹药自身属性也单列，不用两者简单相加伪称完整伤害/弹速计算。

active_same_type_count / representative_slot / projectile_velocity_raw 只读取当前 owner=本地玩家、type=对应弹丸类型的活动 Projectile；取最小数组槽作代表。冰雪刃使用当前 item.shoot，枪械使用实际选中 ammo.shoot。方向保持原始 X/Y，不用 aim_direction 伪造实际飞行方向，也不把 raw velocity 冒充已验证的每游戏 Tick 位移。无弹药/死亡时可能不扫描仍在飞的旧弹丸，count=0 不证明世界没有旧子弹。

`attribution=current_owner_and_type_only` 明确这不是发射事件或武器来源关联。两把枪的旧子弹可能同类型；切换后不会沿用缓存，但不能据当前实体推断“由新枪刚发射”。本轮不做历史追踪、碰撞模拟、伤害窗口或射程预测。

## 验证与复现

- 本机 .NET SDK 8.0.427；实际 tModLoader 程序集 1.4.4.9+2026.09.3.1。
- 命令行模组编译：通过，0 警告、0 错误；BuildMod=false，仅仓库 DLL，不部署。
- T04 自动测试：19/19 组通过。包含原有坐标/配置/计时/生命周期/只读性，以及三种身份与多前缀、独立枪械属性、冰雪刃分层、弹药状态、切换清零、实际射弹方向和 owner/type 过滤。
- T02：14/14；T03：15/15 组通过。
- Diff：已检查已跟踪和新增文本；保护文件无差异，无无关改动。
- 游戏内 Build & Reload、配置资源实际加载、实际弹药选择/射击、人工验收：**未测试**。
- 10,000 次采样和性能：未测试，留 T07；新增诊断扫描开销尚无游戏测量。

测试使用正式源文件和合成游戏替身，不等于引擎真实运行。未调用游戏生成武器、控制射击、修改人物或存档。

```powershell
dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj --no-restore -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0
dotnet run --no-restore --project terraria_mod/tests/AimWeaponObservation.Tests/AimWeaponObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj
dotnet run --no-restore --project terraria_mod/tests/TargetObservation.Tests/TargetObservation.Tests.csproj
git diff --check
```

API 依据：本机 tModLoader.xml 中 MouseWorld、HeldItem、itemAnimation、itemTime、Mod.GetFileBytes、ChooseAmmo；绑定通过本机程序集编译。辅助参考：[官方 Player API](https://docs.tmodloader.net/docs/stable/class_player.html)、[官方 Item API](https://docs.tmodloader.net/docs/stable/class_item.html)。ChooseAmmo 的实际库存优先级留人工用普通子弹验证，不以替身测试证明。

## 可以照做的人工验收

1. 启动 tModLoader，开发模组界面 Build & Reload。记录构建/加载结果；检查是否产生本地化差异。
2. 使用现有测试人物和世界，仅需冰雪刃及当前世界自然获得的 Musket 或 Undertaker；保留自然词条，准备普通 Musket Ball，无需另建世界或击败 Boss。
3. 默认三项 null 先运行一次，分别选中两把实物，记录原始字段并按上节配置。两个条目都保存后重新 Build & Reload，便可在游戏中直接切换，无需每次换枪重载。
4. PowerShell 只读跟随日志：

```powershell
Get-Content 'F:\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log' -Tail 100 -Wait | Select-String '\[P02-T04(?:-DETAIL)?\]'
```

T04 和 DETAIL 共享 session/seq；首样本、每 60 次采样或诊断/身份/弹药状态变化记录。数量变化、普通计时变化和实体轨迹不逐帧刷屏。短暂攻击或弹丸可能被日志频率漏过；连续手动攻击数秒并录像，不能以未记录到某一发证明没有采集。

| 场景 | 操作 | 预期现象 | 异常判定 |
|---|---|---|---|
| A | 入世界选空快捷栏或其他武器 | identity=empty/unsupported，计时组无效且清零，范围无效 | 误报为上次枪械或有效范围 |
| B | 选冰雪刃，左右手动挥砍 | identity=ice_blade，无论自然前缀；template=swing+ice_projectile:unsupported_adapter；raw_animation/raw_timer 随动作变化；模型组明确不支持 | 被当作纯近战或枪，或宣布混合适配有效 |
| C | 冰雪刃触发冰弹，保持多次手动攻击 | projectile_type 来自该物品 shoot；当前同类型实体数/速度可被日志采到；range_valid 仍 false | 用冰弹速度/距离填剑身范围；无记录时需延长观察而非猜测通过 |
| D | 选实际枪，鼠标放右/下/左/上/斜角，手动射击 | identity=musket 或 undertaker，template=gun；配置匹配后计时有效且等于 raw；aim 约 (1,0)/(0,1)/(-1,0)/(0,-1)，实际射弹速度单列 | 类型错、模型计时与 raw 不符、以 aim 冒充实际射弹方向 |
| E | 两把实物反复切换 | identity、配置、原始属性及时更新；冰雪刃不支持、枪按自身配置有效；session 不变 | 旧武器配置/有效范围/计时残留 |
| F | 换到未配置的已知武器或其他物品 | 已知未配置为 profile_missing；其他为 unsupported_weapon；不伪造范围 | 把所有无效都写成正常无弹药或输出有效范围 |
| G | 枪械有普通子弹；手动耗尽或将所有普通子弹移入箱子，再取回 | available→empty→available；selected_stack 为当前选中栈而非总数；empty 时弹药属性零；计时可仍有效且为空闲 0 | 空弹药仍报 available、沿用上一栈、因观察日志导致弹药减少 |
| H | 退出再进入世界 | 新 session，seq 从 1；配置重新加载、无旧快照 | 旧序号和缓存跨世界沿用 |
| 补充 | 死亡/复活，失焦、背包、聊天、地图、真正暂停，重新加载 | 死亡两组无效；复活重新读取；UI/失焦瞄准无效；暂停无新样本 | 自动攻击、旧有效数据或控制失效 |
| 控制回归 | NumPad1/2 左右与切换、NumPad3 停止、同时停止优先、停止后手动移动；聊天/背包/死亡/失焦/世界切换/多人禁用 | 保留 Phase 01 行为 | 任一行为改变则本次验收不通过 |

所有场景结果待用户填写。冰雪刃的“识别正确＋明确不支持”是本轮支持边界，不能记为冰雪刃完整混合攻击观测已通过。

需要用户提供：两把实际武器的 raw_type/raw_prefix/raw_use_time/raw_use_animation/equipment_signature 日志、使用配装及 Buff、Build & Reload 结果、A～H 录像/日志和异常。若后续要批准冰雪刃范围，需单独测量剑身整个动作的 reach/半角、左右差异、实际缩放/攻速和测量方法；冰弹射程不能代替这些数据。本轮无需编造范围或把 range_verified 改为 true。

未 Commit、Push 或创建标签。验收通过后由用户通过 GitHub Desktop Commit 和 Push；确认推送成功并得到下一任务授权后才能进入 T05。建议提交信息：`feat: 实现P02-T04开荒武器识别与只读观测诊断`。
