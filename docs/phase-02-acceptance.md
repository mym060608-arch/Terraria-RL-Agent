# Phase 02 正式验收报告

- 任务：P02-T08 — 文档与阶段交付；整理日期：2026-11-15。
- 审查基线：`main / 50684f4`（负责人声明已推送；本次核对本地 HEAD，未联网核验远端）。首次草案整理时工作区干净；最终收尾开始时已有 README、11 份历史文档注记修改及未跟踪的本报告，全部保留并在其上修订。
- 状态：**负责人已于 2026-11-15 确认 Phase 02 人工验收通过；正式报告已收尾，等待负责人封存**。
- Observation 版本：`observation-v1-proposal-3`，建议冻结为 Phase 02 基线，保留现有 schema_version 字符串；冻结决定仍待负责人最终批准，本文不宣布已冻结，也不授权进入 Phase 03。
- 本轮修订本文档、README，并为契约、任务卡和九份历史批次报告添加状态注记；不修改字段表、布局、语义、版本字符串、采集器或 Phase 01 控制功能，不执行 Commit、Push、Tag。

## 1. 目标、范围与证据口径

Phase 02 为后续 Python/Gymnasium 接入提供本地、只读、可版本化的游戏状态快照。当前交付包括玩家、目标 NPC、瞄准/武器、基础钩爪、移动能力、局部地形、有限环境分类、两类危险投射物，以及完整 V1 组装、有效性、诊断与性能计量。

未实现 TCP 真实通信、网络序列化协议、Gymnasium、PPO、奖励、Reset、严格 Tick 冻结/步进、训练、完整可视化或自动战斗。`sample_usable=True` 仅说明当前观测满足消费条件，不表示训练系统已存在或能击败 Boss。

依据为 [AGENTS.md](../AGENTS.md)、[README](../README.md)、[更新任务卡](phase-02-task-card-updated.md)、[候选契约](phase-02-observation-contract.md)、下表各批报告，以及当前源码。历史报告的“本轮未测试”保留其当时含义；不能把其验收步骤/预期日志当作实测。本文区分源码核查、合成自动测试、历史命令行编译、负责人游戏日志证据和最终人工验收。

## 2. P02-T01～T07 完成情况与来源

| 任务 | 实际交付 | 验收证据与边界 |
|---|---|---|
| T01 基线与契约 | 三层分离、字段/形状/单位、版本及有效性方案；T06 v2 更新为 44/2755 | [契约](phase-02-observation-contract.md) 第 11 节记录主体方案已确认；最终冻结仍待批准 |
| T02 玩家 | 五字段、纯映射、单人采样、会话/序号及生命周期 | [T02 报告](phase-02-t02-player-observation.md)；[T03 报告](phase-02-t03-npc-observation.md)前置记录负责人确认 T02 已游戏验收并推送 |
| T03 NPC | 四字段、1200 px 单目标、确定排序/滞回、出生身份 | [T03 报告](phase-02-t03-npc-observation.md)；[T04 报告](phase-02-t04-aim-weapon-observation.md)记录负责人确认 T03 已验收并推送 |
| T04 瞄准/武器 | 世界坐标单位方向、两个实时计时、独立 JSON 配置和签名匹配 | [T04 报告](phase-02-t04-aim-weapon-observation.md)及[T07 配装修订](phase-02-t07-observation-v1-integration.md)；当前夺命枪全有效证据见第 6 节，不补认所有历史近战场景 |
| T05 钩爪 | 五字段、基础抓钩飞行/附着/收回与锚点聚合 | [T05 报告](phase-02-t05-hook-observation.md)；当前配装摘要支持有效状态，完整逐场景人工记录仍待归档 |
| T06 移动 | 原六个能力/资源字段及新增六个运动参数 | [T06 报告及补充](phase-02-t06-movement-observation.md)；配装摘要记录沙暴跳跃、克盾、快跑及气球/蛙腿增强，不推广到所有配装 |
| T07 第一批 | 八个局部地形字段、已知掩码、支撑扫描与未知格诊断 | [地形报告](phase-02-t07-terrain-observation.md)；[环境报告](phase-02-t07-environment-observation.md)明确沿用已验收第一批地形 |
| T07 第二批 | 三个环境字段，安全白名单及呼吸 | [环境报告](phase-02-t07-environment-observation.md)；不是完整危险方块适配 |
| T07 第三批 | 三个危险投射物字段、两种尖刺、八槽排序及限频诊断 | [投射物报告](phase-02-t07-projectile-observation.md)；其中 Cheat Sheet 场景是验收方法，不自动算通过记录 |
| T07 第四批 | 不可变 V1、九组验证、元数据与 10000 次性能窗口；夺命枪签名 v2 | [集成报告及配置修订](phase-02-t07-observation-v1-integration.md)；本次负责人提供真实采样/性能和全有效样本结果，见第 6 节 |

负责人在本轮任务中明确接受第 5 节所列有限实现边界（安全白名单、两类尖刺、代码常量/适配目录配置、严格签名以及未支持移动来源不必然使组无效）。这不是完整能力实现声明。以上模块已实现。负责人最终人工验收已通过（见 E4）；完整逐场景证据缺口仍保留，契约冻结及 Git 封存尚未完成。人工验收依据为负责人本次明确反馈，不是提交标题或自动测试。

## 3. 当前源码与只读消费接口

正式源码均在 [Observation 目录](../terraria_mod/TerrariaRLBridge/Observation/)：

| 文件 | 职责 |
|---|---|
| `PlayerObservation.cs`、`PlayerObservationStream.cs`、`PlayerObservationSystem.cs` | 玩家映射、原始样本发布、采样与生命周期、日志及 V1 入口 |
| `TargetObservation.cs`、`NpcObservationSource.cs` | NPC 筛选、滞回、身份及游戏适配 |
| `AimWeaponObservation.cs`、`AimWeaponSource.cs`、`weapon-profile.json` | 瞄准、武器、模板与装备匹配 |
| `HookObservation.cs`、`HookObservationSource.cs` | 基础钩爪映射与读取 |
| `MovementObservation.cs`、`MovementObservationSource.cs` | 十二字段及能力适配 |
| `TerrainObservation.cs`、`TerrainObservationSource.cs` | 地形分类、网格与支撑 |
| `EnvironmentObservation.cs`、`EnvironmentObservationSource.cs` | 安全白名单与呼吸 |
| `ProjectileObservation.cs`、`ProjectileObservationSource.cs`、`ProjectileDiagnostics.cs` | 危险候选、八槽选取及事件诊断 |
| `ObservationV1.cs`、`ObservationV1Performance.cs` | 布局、归一化、防御验证、不可变发布与性能统计 |

通过 `ModContent.GetInstance<PlayerObservationSystem>().LatestV1` 获取 `ObservationV1Snapshot` 或 null。读取不触发采集、不推进序号。索引器只读；`CopyVector()` 返回副本，`CopyTo(Span<float>)` 复制到调用方缓冲区；`Metadata` 为不可变记录，`InvalidReasons` 为只读包装。内部模型数组不对外暴露，以 Volatile 替换引用。原始 `Latest` 的部分数组仍可变，只适合作诊断；未来消费者使用 `LatestV1`。

正常单人 `PostUpdateEverything` 回调顺序采集各组、发布原始样本，再由同一原始样本组装 V1；不是引擎原子快照或截图同帧保证。暂停/菜单/多人/专用服务器返回 null。失焦/UI 占用仍可记录物理状态，但不可训练。世界加载清理旧引用，session 递增、seq 从 1 开始；卸载/清理释放当前快照。调用方持有的旧快照仍可读，必须自行核对身份和新鲜度。session 只在模组实例生命周期内有效；重启后的持久化身份规则尚未定义。

元数据共九项：`schema_version`、`world_session_id`、`sample_sequence`、`game_tick`、`player_center_world`、`target_identity`、`active_profile_id`、`profile_matches`、`sample_usable`。C# 使用对应 PascalCase 名称，尚无线上字段编码；元数据、无效原因与性能诊断不进入模型向量。

## 4. Observation V1 字段布局与有效性

核对 [ObservationV1.cs](../terraria_mod/TerrariaRLBridge/Observation/ObservationV1.cs) 的 `Fields`、`WriteGroup` 与契约第 4 节。共有 **44 个命名字段、2755 个 float32 分量**；偏移从 0 开始。下表是原始逻辑形状，模型展平后 bool 为 0/1，方向为 ±1，其余按契约缩放。

| 序号 | 字段 | 形状 | 偏移 | 长度 |
|---|---|---|---:|---:|
| 1 | `player_velocity` | [2] | 0 | 2 |
| 2 | `player_health_ratio` | 标量 | 2 | 1 |
| 3 | `player_dead` | 标量 | 3 | 1 |
| 4 | `player_facing` | 标量 | 4 | 1 |
| 5 | `player_gravity_direction` | 标量 | 5 | 1 |
| 6 | `target_present` | 标量 | 6 | 1 |
| 7 | `target_relative_position` | [2] | 7 | 2 |
| 8 | `target_relative_velocity` | [2] | 9 | 2 |
| 9 | `target_health_ratio` | 标量 | 11 | 1 |
| 10 | `aim_direction` | [2] | 12 | 2 |
| 11 | `weapon_animation_ticks` | 标量 | 14 | 1 |
| 12 | `weapon_use_timer_ticks` | 标量 | 15 | 1 |
| 13 | `hook_equipped` | 标量 | 16 | 1 |
| 14 | `hook_active` | 标量 | 17 | 1 |
| 15 | `hook_attached` | 标量 | 18 | 1 |
| 16 | `hook_anchor_valid` | 标量 | 19 | 1 |
| 17 | `hook_anchor_relative` | [2] | 20 | 2 |
| 18 | `extra_jump_enabled` | 标量 | 22 | 1 |
| 19 | `extra_jump_available` | 标量 | 23 | 1 |
| 20 | `dash_enabled` | 标量 | 24 | 1 |
| 21 | `dash_cooldown_ticks` | 标量 | 25 | 1 |
| 22 | `flight_enabled` | 标量 | 26 | 1 |
| 23 | `flight_remaining_ratio` | 标量 | 27 | 1 |
| 24 | `normal_run_speed_cap` | 标量 | 28 | 1 |
| 25 | `sprint_speed_cap` | 标量 | 29 | 1 |
| 26 | `run_acceleration` | 标量 | 30 | 1 |
| 27 | `jump_launch_speed` | 标量 | 31 | 1 |
| 28 | `jump_duration_ticks` | 标量 | 32 | 1 |
| 29 | `auto_jump_enabled` | 标量 | 33 | 1 |
| 30 | `terrain_solid` | [17,17] | 34 | 289 |
| 31 | `terrain_platform` | [17,17] | 323 | 289 |
| 32 | `terrain_liquid` | [4,17,17] | 612 | 1156 |
| 33 | `terrain_known` | [17,17] | 1768 | 289 |
| 34 | `terrain_center_offset` | [2] | 2057 | 2 |
| 35 | `terrain_support_drop` | [17] | 2059 | 17 |
| 36 | `terrain_support_found` | [17] | 2076 | 17 |
| 37 | `terrain_support_known` | [17] | 2093 | 17 |
| 38 | `environment_contact_hazard` | [17,17] | 2110 | 289 |
| 39 | `environment_hazard_known` | [17,17] | 2399 | 289 |
| 40 | `environment_breath_ratio` | 标量 | 2688 | 1 |
| 41 | `hazard_projectiles` | [8,6] | 2689 | 48 |
| 42 | `hazard_projectile_present` | [8] | 2737 | 8 |
| 43 | `hazard_projectile_overflow` | 标量 | 2745 | 1 |
| 44 | `validity` | [9] | 2746 | 9 |

维度复核：34 + 2076（地形）+ 579（环境）+ 57（投射物）+ 9 = 2755。二维 row→column；液体 channel→row→column（水、熔岩、蜂蜜、微光）；投射物 slot→属性（dx、dy、dvx、dvy、half_width、half_height）；最后一维最快。

坐标为世界 px，X 右 Y 下，相对位置以玩家中心为原点，速度为 px/逻辑 Tick。玩家/目标相对速度除 32，目标/钩爪相对位置除 1200，均裁至 [-1,1]；瞄准是单位方向。武器/冲刺计时除 120、奔跑/快跑除 12、加速度除 0.2、跳速除 16、跳跃时长除 20，裁至 [0,1]。中心偏移除 8，支撑距离除 272；投射物位置除 640、速度除 32、半尺寸除 640。比例保持原值，非法比例和非有限数不作为有效值接受。

`validity[9]` 固定顺序：0 player、1 target、2 aim、3 weapon、4 hook、5 movement、6 terrain、7 environment、8 projectiles。原组无效时不复制；转换发现非法值/尺寸时只清零该组，记录 `assembly_invalid:<异常类型>`，不复用上一 Tick。正常无目标、无能力、空投射物为有效空集合；装备钩爪但未发射为 equipped=true、active=false。地形/环境世界内部未知使对应组无效；正常世界边界裁出只置格 known=false，不独立使组无效；原始局部数据可保留诊断，但无效组在模型中全零。

`profile_matches` = 武器匹配且 profile ID 非空，且原钩爪、移动结果有效。它不是“九组均有效”的别名。`sample_usable` = 转换后九组全有效 + profile_matches + 同次上下文存活/非幽灵 + 输入可用 + 正常生命周期 + 非死亡 + 非零 session/seq。死亡证据由玩家组/诊断保留，不能把 usable=false 当成 Gymnasium 的 terminated/truncated。

## 5. 固定配置、支持能力与限制

当前 [weapon-profile.json](../terraria_mod/TerrariaRLBridge/Observation/weapon-profile.json) 的夺命枪：`P02-T04-undertaker-test1-v2`，type=800、prefix=0、基础 use/animation=20/20，projectile/cursor_direction、range_shape=none。签名为：

```text
equipment-v1:36394D787D27F423CCFDB7A3CC039E045211A12DF64D7D400E23AFDCA929D9F1
```

签名由 `AimWeaponSource.EquipmentSignature` 对 UTF-8 状态串做 SHA256：版本、人物宽高、武器 scale、GetAttackSpeed 修正，随后按槽顺序写全部 armor/miscEquips 的 type/prefix、全部 buffType（含空槽）。Buff 时间、弹药数量、库存数量、独立染料数组不参与；武器 type/prefix 和基础计时另行校验。Buff 到期、槽位变化或其他装备槽改变可能失配；不能从哈希反推当时 Buff，也不能自动接受新签名。修改配置需 Build & Reload 并重新入世界。

历史配装摘要来源为集成报告补充：无前缀夺命枪、赫尔墨斯靴、闪亮红气球、蛙腿、克苏鲁护盾、沙暴瓶、基础钩爪，仅本模组与 ModLoader；其余槽位、前缀、Buff 明细不能由摘要补造。已有火枪配置不等于当前人物匹配；冰雪刃识别与诊断已实现，但 hybrid 训练适配仍拒绝。

| 能力 | 已实现边界 | 尚不支持/风险 |
|---|---|---|
| NPC | 单目标 1200 px；距离平方/槽号排序，0.8 距离滞回；会话/槽/出生身份 | 不含全部威胁，不合并 Boss 肢节；不保证单目标足以训练 Boss |
| 瞄准/武器 | MouseWorld − Center 归一化；实时计时、固定枪械匹配 | 不表示实际命中或弹药充足；混合武器、完整近战命中框、全武器适配未完成 |
| 钩爪 | miscEquips[4] 的基础抓钩（84→13）或无钩爪；附着点聚合 | 库存直接发射、其他钩爪不支持；发射请求无实体只能报告证据不足，不能推断完整失败原因 |
| 移动 | 五类瓶/罐额外跳跃；已支持 dash 类型；有限翅膀资源；快跑/跳跃参数 | 火箭靴/脚蹼不并入对应能力字段，只记 unsupported_sources；有翅膀时无限飞行、坐骑、反重力、其他模组上下文等使组无效；聚合字段不代表完整装备清单 |
| 地形 | 17×17 网格，玩家中心格 [6,8]；四液体通道、17 列支撑；支持的原版几何 | 半砖/斜坡保守整格；未核验帧/类型未知；272 为截断哨兵，不是真实坑深或安全落地保证 |
| 环境 | 空气、土、石、普通木平台安全白名单；呼吸比例 | **没有任何 hazard=true 的已适配方块**；尖刺、荆棘、灼热块等未知；液体风险仍由地形通道表达 |
| 投射物 | IceSpike=174、SpikedSlimeSpike=605，已核验普通 AABB、extraUpdates=0；640 px 最近八槽 | 其他形状/速度单位拒绝，未知 hostile 在范围筛选前可使组无效；未登记非 hostile 环境弹射物；无轨迹预测 |

## 6. 人工游戏验收证据与真实性能

**来源 E1：负责人在上一轮 P02-T08 任务中提供的 T07 游戏日志验收摘要。** 本轮只读核验了原始 client.log，与下表一致，新增可追溯证据 E3。本次未启动、操控游戏或重新实施游戏验收。

| 项目 | 负责人提供的结果 |
|---|---|
| 自动测试（与游戏证据区分） | 193/193 通过 |
| 真实采样 | 10,000/10,000 |
| 采集故障 | 0 |
| 可训练样本 | 9,825/10,000（98.25%） |
| 采集耗时 | 平均 46.053 μs；p99 73.8 μs |
| 组装耗时 | 平均 10.113 μs；p99 15.8 μs |
| 固定配置 | P02-T04-undertaker-test1-v2 |
| 全有效记录 | 已出现 validity=111111111、sample_usable=True、profile_matches=True 的游戏记录 |

上述结果属于游戏日志验收证据，不是合成性能数据，也不意味着全部 10000 样本均可训练。初版缺少的统计、窗口身份、时间与日志哈希已通过 E3 补录；逐样本完整原因和全场景人工结论仍受日志采样及证据边界限制。

**来源 E2：仓库历史报告中的负责人确认。** T03 前置确认 T02 验收；T04 前置确认 T03 验收；T07 环境报告确认第一批地形已验收。T07 配装修订记录旧配置失配的 24 条摘要（session=2、seq=3443～4565、validity=111011111），该记录解释签名修订原因，不是当前全有效样本。E1 是随后提供的新结果，不能让旧状态覆盖新证据，也不能把两次数据拼成同一次测量。

### E3：本轮直接核验的原始日志

- 原始路径：`F:\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log`。
- 只读保存的证据快照：`D:\Terraria-RL-Agent\.ai-scratch\p02-t08\client-20261115-snapshot.log`，3,124,612 字节，SHA256：`58C40704C0C6C9B76B33AE8472B2C00C989346252DE0389F7347FC05A46B2D5D`。
- 原文件被游戏进程占用，Get-FileHash 直接打开失败；改用 FileShare.ReadWrite 只读复制并对副本哈希。哈希标识本轮读取到的字节快照，不承诺原文件后续不变。原文件和安装目录未修改；快照在 Git 忽略目录内，尚非永久归档，负责人应按该哈希保存封存副本。
- 以下行号均为该快照一基行号。日志第 1～5 行：日期 2026/11/15，tModLoader `1.4.4.9+2026.09.3.1`、stable、Windows `10.0.26200.0` X64、.NET 8.0.0。日志时钟未带时区偏移，按本机时间引用，不伪造 UTC 时间。
- 第 5026～5032 行记录 16:09:22～16:09:27 编译/合包、0 错误 0 警告及卸载；第 5077～5104 行实际加载/完成记录仅 ModLoader v2026.9.3.1、TerrariaRLBridge v0.1。Workshop 的 Selected/Skipped 列表不等于已加载，不能据此说 Cheat Sheet 正在启用。
- 第 5105、5110 行：16:09:42 进入世界，人物 test1，世界 4200×1200、Evil=1、GameMode=0、IsCloud=False。首次样本第 5111 行 16:09:42.716，最终摘要第 7277 行 16:12:32.005；session=1，first_seq=1，last_seq=10159，共 10000 个纳入窗口的样本。159 次序号差额是未纳入计量窗口的已发布样本，不算这 175 个窗口内不可用样本；源码输入门禁及 seq=120 的 aim_input_unavailable 日志支持该区别。
- 第 3183 行另有较早的 session=1 complete（15:49:49.799、usable=0、旧签名失配等）。中间发生模组重载，session 重新计数；本次采用 16:09 重载后的窗口，绝不合并两条 session=1。

完整统计摘要（逐字摘录第 7277 行）：

```text
[16:12:32.005] [Main Thread/INFO] [TerrariaRLBridge]: [P02-T07-V1-PERF] session=1 status=complete count=10000/10000 first_seq=1 last_seq=10159 capture_us=(count=10000,mean=46.053,p50=44.300,p95=59.600,p99=73.800,max=795.600) assembly_us=(count=10000,mean=10.113,p50=9.700,p95=12.100,p99=15.800,max=547.600) allocated_bytes=222082208 bytes_per_sample=22208.2 gc_delta=(944,35,2) fault_free=10000/10000 all_valid=9825/10000 sample_usable=9825/10000 usable_ratio=0.9825 all_valid_ratio=0.9825 fault_free_ratio=1.0000 valid_counts=[10000,10000,10000,9884,10000,10000,9861,9825,10000] valid_ratios=[1.0000,1.0000,1.0000,0.9884,1.0000,1.0000,0.9861,0.9825,1.0000] unsupported_samples=175 other_invalid_samples=0 first_usable_seq=201 reasons=[weapon:unsupported_hybrid_adapter=116;terrain:terrain_cell_unknown=139;environment:environment_cell_unknown=175]
```

首次全有效样本（第 5245 行）：

```text
[16:09:46.038] [Main Thread/INFO] [TerrariaRLBridge]: [P02-T07-V1] schema_version=observation-v1-proposal-3 session=1 seq=201 tick=201 dimension=2755 validity=111111111 sample_usable=True profile_matches=True active_profile_id=P02-T04-undertaker-test1-v2 invalid_groups= capture_duration_us=40.200 assembly_duration_us=8.900
```

**175 个不可用样本的可确认原因：** all_valid=usable=9825，unsupported_samples=175、other_invalid_samples=0；environment_cell_unknown=175、terrain_cell_unknown=139、unsupported_hybrid_adapter=116。这些是按组计数，存在重叠；根据“全部 175 个不可用样本均属于 unsupported 且环境未知计数也是 175”可推得该窗口内每个不可用样本都有环境未知，地形/武器问题与其重叠，不能将三项相加为 430 个样本。

第 5111、5126 行明确记录 ice-blade 配置的 unsupported_hybrid_adapter；seq=1/60 的 UNKNOWN 明细记录 TileType=5，seq=117 的地形明细还记录 TileType=227（第 5148 行）。这些能确认部分实际类型和坐标，不能仅凭限频代表格日志还原 175 次的每个未知格或精确分配各 TileType 次数。具体物块名不作未经核验的解释。first_usable_seq=201 不等于“此前恰有 200 个计量样本”，因为窗口另有输入可用门禁。

**T04～T07 人工确认与运行证据分层：** 本轮任务将既有采集器称为已验收，并明确接受有限范围；这是负责人当前的边界授权，不冒充过去逐场景签字。历史报告对 T04 配装、T06 能力的摘要和 T07 第一批地形确认保留在 E2；E3 补强 T04 v2 匹配、T05/T06 有效状态及 T07 集成运行证据。T04/T05/T06 各完整场景签字、T07 第二批独立人工签字、第三批两种尖刺实际发射/运动的负责人确认未在已查历史报告中找到，标为 **未核验**。日志中出现有效状态不自动证明人工观察通过；本次固定窗口投射物有效也不证明两种尖刺均实际出现。

**游戏运行警告仍需保留：** 第 5033 行有模组重载后 class still using memory 警告，第 5082～5083 行有 icon_small.png 加载/资源阻塞警告，第 5092 行有系统内存超物理容量警告。这些不是计量窗口中的 CaptureFault，不得将 fault_free=10000 解释为整份游戏日志无警告、无内存问题或不卡顿。是否为持续泄漏及实际影响 **未核验**，本轮不修改运行代码排查。

### E4：负责人最终人工验收确认（2026-11-15）

来源：负责人在本次 P02-T08 最终收尾指令中明确要求记录人工验收通过，并提供原话：

> 2026-11-15，游戏运行及人工操作正常，暂未发现异常。

据此记录 **Phase 02 在已接受的有限实现范围内人工验收通过**。本报告由草案转为正式验收报告；确认方式为本次对话中的负责人反馈，不伪造手写签名、逐场景测试记录或额外测试时长。

“暂未发现异常”仅描述负责人本次实际观察，不证明不存在缺陷、内存泄漏或其他潜在问题；E3 中的重载内存、资源加载及系统内存警告全部保留。第 5 节能力限制、E3 的未核验场景、限频日志无法还原的细节及长期内存影响均不因整体验收通过而改为已验证。

建议以当前 `observation-v1-proposal-3`（44 字段/2755 维）作为 Phase 02 冻结基线，**不改 schema_version 字符串**；该建议不等于冻结批准。冻结决定和最终封存提交由负责人批准、执行，Phase 03 不自动启动。

### 测量口径（按当前源码核对）

- 每个世界单独创建最多 10000 次计量窗口；正常单人采样且输入上下文可用才计入。暂停不采样，失焦/UI 快照可发布但不计窗口；恢复后同 session 继续，count 不一定等于 last_seq。世界退出不足数时记录 interrupted，不跨世界拼接。
- `Stopwatch.GetTimestamp/Frequency`：capture 从采样入口计时至原始 Publish 后；assembly 从该边界至 V1 转换和引用发布后。包括各组读取、映射与相应分配，不包含之后的日志格式化、日志 IO、统计排序。**不是整帧耗时或 FPS 测量**。
- 每 1000 次进度和最终摘要复制前缀排序，分位数采用 nearest-rank（ceil(N×p)−1）。两段均值可相加得到 56.166 μs 的平均计量区间总和；两个 p99 不可相加称为联合 p99。
- fault_free 排除被实现识别的读取异常、非法/非有限值与组装失败，不等于 all_valid 或 sample_usable，也不证明不存在任何未知故障。
- 分配计量是当前线程采集+组装的托管分配差，GC 差值为进程级；不是驻留内存或泄漏结论。窗口排序及日志开销在计时外，游戏卡顿、长期内存趋势仍须人工观察。
- 历史集成报告的 72.788 ms 合成转换压力测试包含断言/复制，与上表真实游戏耗时不具直接可比性；本次自动回归内部的合成 10000 次也不替代 E1。

## 7. 官方 API 依据与版本边界

2026-11-15 实际查阅以下 tModLoader 官方 stable 文档，页面显示 v2026.09。下列仅引用其明确说明；白名单、归一化、签名、有效性策略是本项目实现，不是官方保证。

| 当前源码所用 API | 官方依据及能支持的结论 |
|---|---|
| ModSystem.PostUpdateEverything、世界清理入口 | [ModSystem](https://docs.tmodloader.net/docs/stable/class_mod_system.html)：PostUpdateEverything 是网络更新后的最后更新 hook；不等于冻结/截图同步 |
| Main.GameUpdateCount、MouseWorld | [Main](https://docs.tmodloader.net/docs/stable/class_main.html)：前者暂停时仍增长，后者为鼠标世界位置；因此另设样本序号 |
| Player.miscEquips、GetJumpState、生命/计时/运动字段 | [Player](https://docs.tmodloader.net/docs/stable/class_player.html)：miscEquips 0～4 的最后一槽为 Hook；其余实际绑定见源码与历史本机编译记录 |
| ExtraJumpState.Enabled/Available | [ExtraJumpState](https://docs.tmodloader.net/docs/stable/struct_extra_jump_state.html)：Available 表示未消耗且读取时检查 Enabled；本项目只读，不调用 Enable/Disable |
| GlobalNPC.SetDefaults/OnSpawn | [GlobalNPC](https://docs.tmodloader.net/docs/stable/class_global_n_p_c.html)：提供实体生命周期入口；观测身份策略由本项目维护 |
| Tile.HasTile/HasUnactuatedTile、液体/帧 | [Tile](https://docs.tmodloader.net/docs/stable/struct_tile.html)：存在与未虚化分开，碰撞读取不能仅用 HasTile；不证明所有方块已适配 |
| Projectile.extraUpdates、MaxUpdates | [Projectile](https://docs.tmodloader.net/docs/stable/class_projectile.html)：extraUpdates 为每 Tick 附加更新次数，MaxUpdates=extraUpdates+1；不能把任意子更新速度直接当每 Tick 位移 |

钩爪 ai[0] 编码、两种尖刺伤害 AABB、白名单安全分类等更具体结论来自各批报告记录的**本机程序集只读 IL 核验**，不假称网页提供这些保证。本轮未重复 IL 审计。历史真实程序集编译记录为 .NET SDK 8.0.427、tModLoader 产品版本 `1.4.4.9+2026.09.3.1`，DLL SHA256 `BF2CA4D53512D064FAE664170A0D21ECC5E2ED51B5E917D871EC78CC449263E9`；与初始化记录 2026.8.3.0 不同。本轮 SDK 实测 8.0.427，未将历史 DLL 版本/哈希冒充本次重测。

## 8. 自动测试与本次文档核查

各工程是直接链接正式源码的 .NET 控制台测试，使用纯数据/游戏替身，不加载 Terraria 引擎。“组”可包含多个断言，193 不是游戏场景数。

| 工程（terraria_mod/tests 下） | 本次实际通过组数（各工程退出码均为 0） |
|---|---:|
| PlayerObservation.Tests | 14 |
| TargetObservation.Tests | 15 |
| AimWeaponObservation.Tests | 25 |
| HookObservation.Tests | 15 |
| MovementObservation.Tests | 33 |
| TerrainObservation.Tests | 31 |
| EnvironmentObservation.Tests | 18 |
| ProjectileObservation.Tests | 17 |
| ObservationV1.Tests | 25 |
| 合计 | 193 |

T04 初期 19、T06 v2 初期 30、地形初期 25 等为历史批次计数；补充修订后的最终基线分别为 25、33、31，不应误判为矛盾。V1 测试覆盖布局、展平/归一化、九组失败隔离、非法输入、匹配与拒绝、不可变快照、同次身份、暂停/换世界、只读与合成稳定性。

复现命令（PowerShell，仓库根目录；不安装依赖）：

```powershell
$projects = 'PlayerObservation.Tests','TargetObservation.Tests','AimWeaponObservation.Tests','HookObservation.Tests','MovementObservation.Tests','TerrainObservation.Tests','EnvironmentObservation.Tests','ProjectileObservation.Tests','ObservationV1.Tests'
foreach ($project in $projects) {
    dotnet run --project "terraria_mod/tests/$project" -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Failed: $project" }
}
git diff --check
```

上一轮文档修订于 2026-11-15 重新执行上述九个工程，全部退出码为 0。V1 内部合成 10000 次转换记录为 elapsed_ms=64.562、allocated_bytes=112880040、11288.0 bytes/转换、GC 差值 7/0/0；仅为本次合成回归记录，不替换第 6 节游戏性能。

| 验证层级 | 本次状态 |
|---|---|
| 自动回归 | 上一轮 **193/193 组通过**，合成/替身测试，九工程退出码均为 0；本次只收尾文档，未重复运行 |
| 文档一致性 | 人工核对公式、签名、生命周期和计量边界；脚本核对 44 字段名称/偏移/长度与源码一致、形状乘积、连续偏移总长 2755、契约字段名与候选版本、193 组求和、指标、UTF-8/空白/代码围栏，均通过。13 份文档共 43 个本地链接通过（本文 21 个）；11 份历史文档去除新增注记后与基线正文一致，Phase 03～06 条目逐字不变；差异见第 9 节 |
| 变更范围/空白检查 | git diff --check 通过；新文件另由脚本检查尾随空白；变更仅本文档、README 与历史文档状态注记；运行代码/配置/本地化无变更 |
| 命令行模组编译 | 本次未执行；仅文档变更，历史 T07 报告为 BuildMod=false、0 警告/0 错误、未部署 |
| 游戏界面编译/加载及实际游戏操作 | 本次未操作游戏；E3 核验历史实际编译/加载与采样日志，不能代替全场景人工操作验收 |
| 负责人最终人工验收 | **通过**，依据 E4（2026-11-15）；不补认未核验的逐场景项目，不由自动测试代替 |

临时文档检查脚本位于已忽略的 `.ai-scratch/p02-t08/check_docs.py`，使用项目 `.venv/Scripts/python.exe` 执行，打印 PASS。启动器同时输出 `Failed to find real location` 的本机 Python 路径提示；脚本仍实际运行完成。本任务不据此修复环境或改动配置，也不将提示隐瞒为无警告。

## 9. 文档与源码差异及处理建议

| 差异 | 当前源码/事实 | 本次处理及审核事项 |
|---|---|---|
| README 第六节仍称只完成 T01、运行观测未实现，并停在 T02 前 | T02～T07 已有实现与 193 组测试；本次已有 E1 | 本轮已更新 README；见第 10 节 |
| 任务卡开头“尚未实施”，移动六字段，末尾“尚未写入仓库” | 当前已有实现；T06 v2 为十二字段；卡已在仓库 | 已增加当前状态注记，保留历史原文；不重编号 |
| 契约第 2 节“只有两个 C# 文件”，第 5/6 节未配置/未来实现身份，第 9/11 节未运行测试 | 已有采集器、配置、GlobalNPC 身份及测试 | 已在契约顶部标注历史时间范围并链接当前实现证据；原字段条目未改 |
| 契约第 4.4 节要求最小危险块类型和环境弹射物 | 当前环境只安全白名单、投射物只两类 hostile 尖刺 | 本轮负责人明确接受该有限范围；契约已加注记，不宣称完整满足原愿景 |
| 契约第 5.3 节列 hook_type/hook_adapter_id/extra_jump_types/target_radius_px 为固定配置字段 | JSON 只承载武器配置及 equipment_signature；基础钩爪/移动目录与 NPC 半径在代码中约束 | 负责人接受代码常量/适配目录约束；契约已明确注记，未增加 JSON 接口 |
| 契约第 5.3 节笼统称允许状态清单签名 | 当前是按槽顺序的精确哈希，包括 buffType；无 Buff 白名单机制 | 负责人已接受严格匹配；契约加注记，以第 5 节实际算法为界，不放宽匹配 |
| 未支持移动来源与整体可用性 | 火箭靴/脚蹼只记 unsupported_sources，不直接使 Movement.Valid=false；V1 不另外检查该诊断列表 | 不应宣称所有未支持能力必然触发组无效；当前固定配装另受签名约束，未来更换/批准签名须复核能力覆盖 |
| 契约称无效组局部数据不送训练 | 原始快照保留局部诊断，V1 无效整组清零 | 与训练隔离目标一致，冻结时明确原始/模型两个层次 |
| 字段数、形状、顺序、尺度与版本 | 当前表及组装器为 44/2755、proposal-3，移动十二字段 | 未发现这些结构项不一致；结构一致不代表全部原计划能力已适配 |
| 历史报告游戏测试“未测试” | E1 新增了 T07 真实结果，未提供全部逐场景证据 | 九份批次报告均增加历史状态注记；E3 补录原始证据，不回写为全场景通过 |

候选版本仍不冻结。本任务不通过改动源码或悄悄缩减契约来消除差异；本轮范围说明及配置表示已获负责人接受；冻结决策和版本策略仍需单独批准。若改变模型语义/布局，应评估版本变更，不能把 proposal-3 自动改称正式 v1。

## 10. 最终文件修订与 README 更新

负责人已授权最终更新 README。第四节 Phase 02 勾选为人工验收通过、待封存；第六节记录 2026-11-15 负责人确认，链接正式报告并注明有限范围、建议冻结基线及冻结待批准。TCP/Gymnasium/PPO/Reset 尚未实现。Phase 03～06 的编号和目标保持逐字不变。

正式变更文件共 13 个：README.md、本文、phase-02-observation-contract.md、phase-02-task-card-updated.md，以及九份历史报告（T02 player、T03 npc、T04 aim-weapon、T05 hook、T06 movement、T07 terrain/environment/projectile/observation-v1-integration）。契约、任务卡和九份历史报告仅在标题后添加/同步注记：链接名称改为正式验收报告，区分人工验收已通过与冻结待批准；历史正文不改写。未删除文件。

九份历史报告的完整文件名（均在 `docs/`）：

- `phase-02-t02-player-observation.md`
- `phase-02-t03-npc-observation.md`
- `phase-02-t04-aim-weapon-observation.md`
- `phase-02-t05-hook-observation.md`
- `phase-02-t06-movement-observation.md`
- `phase-02-t07-terrain-observation.md`
- `phase-02-t07-environment-observation.md`
- `phase-02-t07-projectile-observation.md`
- `phase-02-t07-observation-v1-integration.md`

本地临时文档检查/修订脚本和原始日志快照均位于已忽略的 `.ai-scratch/p02-t08/`，不纳入 Git，也未修改游戏安装目录或本机配置。

## 11. 最终验收清单、风险与后续依赖

- [x] 当前基线、44 字段/2755 维、九组有效性与只读接口已核查。
- [x] E1 的真实 10000 次结果、0 故障、9825 可用及性能口径已归档为负责人提供的摘要。
- [x] 已明确安全白名单、两种尖刺、固定装备签名等能力限制。
- [x] 上一轮自动回归 193/193 通过；本次只重新执行文档一致性和 Git 差异检查，见第 8 节。
- [x] 负责人 2026-11-15 确认人工验收通过，原话与边界见 E4。
- [x] 通过 E3 补录日志快照位置/SHA256、时间、版本、session/seq、世界/加载环境及 175 个不可用样本的组级原因。
- [ ] 负责人将 E3 快照保存为永久验收附件；限频日志未覆盖的逐样本细节仍未核验。
- [ ] 确认 T04～T07 逐场景人工证据覆盖情况；未覆盖项目标未测试或明确接受限制，不补造通过。
- [ ] 确认 NumPad1/2/3、停止恢复手动、背包/聊天/死亡/失焦保护、暂停与重进、多人禁用的游戏回归记录；不能只凭源码未改宣告通过。
- [ ] 确认日志/统计开销之外的卡顿与内存观察结果；现有 10000 次不能证明长期无泄漏或所有场景性能。
- [x] 负责人本轮已接受有限范围，第 9 节差异通过状态注记明确，未改字段/语义。
- [ ] 单独批准契约冻结决策；候选版本不自动冻结。
- [x] 按本轮授权更新 README；Phase 03～06 保持不变。
- [x] 已按负责人明确反馈记录阶段人工验收结论；未代签姓名。
- [ ] 由负责人批准冻结，并操作 GitHub Desktop 提交/推送及阶段 Tag。

后续接入依赖：消费端必须校验版本、维度、session/seq 和有效性；明确定义传输格式/线程消费与断连行为；分别设计死亡终止、Reset、动作周期及训练配置。当前接口不保证严格 4 Tick 动作、不提供暂停握手；任何下一阶段实现均需新任务授权。未知危险和未匹配配装会降低样本可用率，不允许为提高比例绕过校验。

| 负责人审核栏 | 填写 |
|---|---|
| 阶段人工验收结论 | 通过；负责人于 2026-11-15 在本次对话明确确认，见 E4 |
| 接受的范围限制与未覆盖场景 | 五项有限边界已由本轮任务接受；未覆盖场景的最终处理仍待填写 |
| 原始日志位置、哈希、实测时间及运行环境 | 已补 E3；永久归档位置待负责人填写 |
| 契约冻结决策、批准版本 | 建议基线 observation-v1-proposal-3，保留 schema_version；冻结待负责人最终批准 |
| README 更新批准情况 | 本轮任务已授权，已更新 |
| 负责人确认方式 / 日期 | 本次对话明确反馈 / 2026-11-15；如需手写签名由负责人另补，本文不代签 |
| 最终提交 SHA / 阶段 Tag | 待填写 |

建议提交说明：`docs: 完成Phase 02正式验收报告与阶段文档收尾`。建议阶段 Tag：`phase-02-green`，由负责人批准冻结并确认最终封存提交后创建。人工验收通过不等于已完成冻结、提交或封存。Codex 本次不执行任何 Git 写操作，交付后停止等待负责人封存。

负责人后续无需仅为补齐已核验的 10000 次统计而重复长采样。仍需确认已有 T04～T07 场景记录及控制/生命周期表现；若无可追溯记录，再补做相应缺失场景。重载内存警告及卡顿/长期内存观察需负责人判断是否另开诊断任务。本次仅记录 E4 已授权的人工验收结论，不代替负责人批准冻结或执行封存。
