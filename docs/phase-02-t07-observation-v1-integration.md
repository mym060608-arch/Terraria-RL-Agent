# P02-T07 第四批：Observation V1 集成与稳定性验证

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

2026-11-15，main，起始 HEAD `a0b8faa`，开始时工作区干净。
状态：已实现；源码编译、自动测试与合成压力测试通过；**真实游戏性能验收尚未执行，完整 Observation V1 尚待人工确认**。契约未冻结。

## 文件变更

| 文件 | 说明 |
|---|---|
| `terraria_mod/TerrariaRLBridge/Observation/ObservationV1.cs`（新增） | 固定布局、确定性转换器、独立元数据与不可变模型快照 |
| `terraria_mod/TerrariaRLBridge/Observation/ObservationV1Performance.cs`（新增） | 每世界10000次有界计数、耗时/分配/GC/有效性汇总 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationStream.cs` | 原始样本附带同次读取的存活、输入及生命周期上下文；沿用原编号 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationSystem.cs` | 发布后同步转换、公开读取接口、清理与限频日志 |
| `terraria_mod/tests/ObservationV1.Tests/Program.cs`、`ObservationV1.Tests.csproj`（新增） | 25组独立集成测试，无新增依赖 |
| 本文档（新增） | 布局、证据及人工验收方法 |

无删除；T02～T07采集器/映射器、武器JSON配置、契约、Phase 01主类/控制器、本地化、工程配置均未修改。未修改安装文件、存档或Junction；未执行Git写操作。

## 固定布局与转换

集中常量 `ObservationV1Assembler.SchemaVersion = "observation-v1-proposal-3"`；候选版本，不宣称已批准冻结。
44个命名字段、2755个float32标量；基础34 + 地形2076 + 环境579 + 投射物57 + validity9。
偏移从0开始；表中长度为展开后的标量数。

| 序号 | 字段 | 偏移 | 长度 |
|---|---|---|---|
| 1 | `player_velocity` | 0 | 2 |
| 2 | `player_health_ratio` | 2 | 1 |
| 3 | `player_dead` | 3 | 1 |
| 4 | `player_facing` | 4 | 1 |
| 5 | `player_gravity_direction` | 5 | 1 |
| 6 | `target_present` | 6 | 1 |
| 7 | `target_relative_position` | 7 | 2 |
| 8 | `target_relative_velocity` | 9 | 2 |
| 9 | `target_health_ratio` | 11 | 1 |
| 10 | `aim_direction` | 12 | 2 |
| 11 | `weapon_animation_ticks` | 14 | 1 |
| 12 | `weapon_use_timer_ticks` | 15 | 1 |
| 13 | `hook_equipped` | 16 | 1 |
| 14 | `hook_active` | 17 | 1 |
| 15 | `hook_attached` | 18 | 1 |
| 16 | `hook_anchor_valid` | 19 | 1 |
| 17 | `hook_anchor_relative` | 20 | 2 |
| 18 | `extra_jump_enabled` | 22 | 1 |
| 19 | `extra_jump_available` | 23 | 1 |
| 20 | `dash_enabled` | 24 | 1 |
| 21 | `dash_cooldown_ticks` | 25 | 1 |
| 22 | `flight_enabled` | 26 | 1 |
| 23 | `flight_remaining_ratio` | 27 | 1 |
| 24 | `normal_run_speed_cap` | 28 | 1 |
| 25 | `sprint_speed_cap` | 29 | 1 |
| 26 | `run_acceleration` | 30 | 1 |
| 27 | `jump_launch_speed` | 31 | 1 |
| 28 | `jump_duration_ticks` | 32 | 1 |
| 29 | `auto_jump_enabled` | 33 | 1 |
| 30 | `terrain_solid` | 34 | 289 |
| 31 | `terrain_platform` | 323 | 289 |
| 32 | `terrain_liquid` | 612 | 1156 |
| 33 | `terrain_known` | 1768 | 289 |
| 34 | `terrain_center_offset` | 2057 | 2 |
| 35 | `terrain_support_drop` | 2059 | 17 |
| 36 | `terrain_support_found` | 2076 | 17 |
| 37 | `terrain_support_known` | 2093 | 17 |
| 38 | `environment_contact_hazard` | 2110 | 289 |
| 39 | `environment_hazard_known` | 2399 | 289 |
| 40 | `environment_breath_ratio` | 2688 | 1 |
| 41 | `hazard_projectiles` | 2689 | 48 |
| 42 | `hazard_projectile_present` | 2737 | 8 |
| 43 | `hazard_projectile_overflow` | 2745 | 1 |
| 44 | `validity` | 2746 | 9 |

二维采用row→column，液体channel→row→column，投射物slot→属性；最后一维最快。
布尔值为0/1。玩家/相对速度除32、目标及钩爪位置除1200，均裁至[-1,1]；武器/冲刺计时除120裁至[0,1]。奔跑/快跑除12、加速度除0.2、跳速除16、跳跃时长除20并裁至[0,1]。地形中心偏移除8，支撑距离除272；比例不改变。投射物位置除640、速度除32裁至[-1,1]，半尺寸除640裁至[0,1]。

转换只读取传入的同一个 `PlayerObservationSample`，不访问游戏对象；每次新建一份2755维数组。原有效性为false则整组不读取/不复制、填零；原有效性为true但结构/数值不合法则仅该组清零，记录 `assembly_invalid:<异常类型>`。这是传输模型前的防御校验，不改写原映射器的分类语义。原始地形/环境局部数据仍留诊断；反复转换同一未改动原始样本结果完全相同。

## 九组有效性与元数据

| index | 来源 |
|---|---|
| 0 player | Player.Valid |
| 1 target | Target.Valid |
| 2 aim | AimWeapon.Aim.Valid |
| 3 weapon | AimWeapon.Weapon.Valid |
| 4 hook | Hook.Valid |
| 5 movement | Movement.Valid |
| 6 terrain | Terrain.Valid |
| 7 environment | Environment.Valid |
| 8 projectiles | Projectiles.Valid |

模型还进行上述防御校验。正常无目标、空弹幕、无能力仍有效；真实装备钩爪但未发射为equipped=1、active=0。未匹配/混合武器只清零武器组；输入不可用只使瞄准无效，玩家物理观测仍保留。无效原因不进模型。

元数据单独保存：SchemaVersion、WorldSessionId、SampleSequence、GameTick、PlayerCenterWorld（不可变X/Y值）、TargetIdentity（世界/槽/出生序号字符串或null）、ActiveProfileId、ProfileMatches、SampleUsable。名称使用C# PascalCase对应契约snake_case；本批没有网络序列化。

`profile_matches` = 已有武器配置匹配且ID非空，并且钩爪、移动组均通过已有适配验证；没有新增或伪造装备签名。固定配装签名沿用武器来源中的既有装备/状态检查。
`sample_usable` = 九组转换后全有效 + profile_matches + 同次上下文存活且非幽灵 + 输入可用 + 正常采样生命周期 + 非死亡 + 非零session/seq。
合成匹配火枪样本为true；冰雪刃unsupported_hybrid_adapter、装备签名不符、死亡、幽灵、失焦、任意无效组均为false。死亡仍保留player_dead；此布尔值不是terminated/truncated。

## 公开接口与生命周期

通过现有 `ModContent.GetInstance<PlayerObservationSystem>().LatestV1` 读取 `ObservationV1Snapshot` 或null。读取不采集、不推进序号、不需要网络客户端。可用索引器读取float；`CopyVector()`取得副本，或 `CopyTo(Span<float>)` 写入调用方缓冲区。Metadata是不可变记录，InvalidReasons是只读包装；内部模型数组不暴露。每次模型发布以Volatile引用替换，下一Tick的原始数组及外部副本修改不能改变旧模型快照。

转换发生在原始流成功发布之后，模型和原始样本共享session/seq/tick；没有第二套采样编号。进入新世界原流session递增、seq从1起；卸载清空模型与原流，不能再次读取旧世界当前快照。暂停/菜单/多人/服务器门禁返回null，暂停不发布。game_tick保留引擎计数及回绕语义。调用方自行保留的历史快照当然仍可读，消费端需核对身份；不表示它仍是最新数据。原始Latest保留既有诊断接口，数组可变；未来消费者应使用LatestV1。

## 性能测量方法

每世界进入时创建一个计量窗口，最多10000次；只在单人正常采样且本次输入上下文可用时累计。失焦/UI占用的物理快照仍可发布但不可训练、不进入此窗口；暂停不采样。恢复后在同一session继续，所以统计count不一定等于last_seq。退出前未满10000输出 `status=interrupted_world_unload`，重进创建新的计量窗口，绝不跨世界拼接。

`Stopwatch.GetTimestamp/Frequency`单调计时：capture_duration_us涵盖玩家及各组采集和原始Publish；assembly_duration_us涵盖转换及发布模型引用。两段测量均不包含后续诊断格式化、日志IO和统计排序，因此不是整帧耗时。每1000次输出一条PERF进度，第10000次输出complete后停止统计；V1摘要首样本/每60次及首个可用样本输出，无整向量倾倒。原有各组日志策略保留。

两组固定double[10000]约160KB，记录期间不按帧创建统计数组；进度/最终摘要复制当前前缀并排序计算nearest-rank p50/p95/p99，另列count、均值、最大值。进度排序有短时成本，仍需真机观察。
`GC.GetAllocatedBytesForCurrentThread`记录采集+转换线程的托管分配差值；GC.CollectionCount差值为进程级统计，可能受整个游戏影响。分配量不是驻留内存/泄漏判断，不包含GPU、原生内存及日志分配。每组valid_counts/valid_ratios、all_valid及sample_usable数量/比例分别记录。

`fault_free`排除捕获异常、非有限/非法数值、结构校验失败；检查地形/环境全部未知格中的异常，避免第一条不支持原因遮住后续异常。unsupported_samples标记未知/不支持场景，other_invalid_samples另记不匹配、缺失、玩家状态等原因；计数可重叠。fault_free不是九组全有效，也不是“无任何未知风险”的证明。无效原因按组及冒号前原因类别累计，最多32类别加溢出类别；详情用相同session/seq的已有组日志定位。

不设未经测量的毫秒合格线，不改变速度/Tick/物理状态。

## 自动验证与真实编译

| 项目 | 结果 |
|---|---|
| Player / Target / AimWeapon / Hook / Movement | 14 / 15 / 25 / 15 / 33 全通过 |
| Terrain / Environment / Projectile | 31 / 18 / 17 全通过 |
| 既有回归 | 168/168 |
| 新增 ObservationV1 | 25/25 |
| 合计 | 193/193，合成/替身测试 |
| 引用本机真实程序集源码编译 | 通过，0警告、0错误；BuildMod=false，未部署 |
| Phase 01控制源码及本地化差异、git diff --check | 无差异/通过 |
| 游戏界面编译/加载、游戏控制回归、真实10000次性能采样 | **未测试** |
| 完整Observation V1人工验收 | **未执行** |

新增测试覆盖44字段每个偏移/长度、所有多维数组顺序、归一化裁剪、九位独立失败、正常空场/待机钩爪、未知格、冰雪刃拒绝、匹配火枪、可用性正反例、NaN/Inf、比例非法、缺失字段异常隔离、尺寸验证、不可变副本、同样本身份、暂停/失焦/卸载/重进与无游戏状态回写。数组由生产类型固定尺寸创建且getter不可替换；错误尺寸测试直接调用同一校验器，未用反射破坏readonly字段。

另有正式System入口在游戏替身中运行10000次计量，插入失焦/暂停验证跳过，检查10条PERF及complete、计数封顶；这仍不是游戏测试。控制保护证据为源码不变和观测不写控制状态，NumPad键实际行为仍待人工。

独立合成转换压力测试：预热200次后10000次，复用一个输入与目标缓冲区，每次核对全部2755项有限且逐项一致。最终记录 elapsed_ms=72.788，allocated_bytes=112880040，11288.0 bytes/转换，GC差值7/0/0。耗时包含逐项断言/复制及循环，不是游戏采集开销；输入数组创建不在计量范围。一个向量有效载荷11020字节，未为了封装重复复制内部巨型向量。不同运行/JIT/后台负载会改变耗时，不作为合格线。

.NET SDK实测8.0.427；引用 `F:\Steam\steamapps\common\tModLoader\tModLoader.dll`，产品版本1.4.4.9+2026.09.3.1，SHA256 `BF2CA4D53512D064FAE664170A0D21ECC5E2ED51B5E917D871EC78CC449263E9`。本批复用既有游戏API绑定，不新增控制或游戏回调；真实程序集编译与替身运行分别验明。

复现命令（PowerShell，项目根目录）：

```powershell
dotnet run --project terraria_mod/tests/ObservationV1.Tests -c Release
# 既有8个工程分别运行同一命令：Player、Target、AimWeapon、Hook、Movement、Terrain、Environment、Projectile + Observation.Tests
dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj -c Release -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0 --no-restore
git diff --check
```

## 适配限制与契约差异

字段、顺序、维度和归一化与契约第4节一致。总任务卡旧“移动六字段”按当前契约/本任务采用十二字段，未改写历史文档。环境继续第二批批准的空气/土/石/普通木平台最小白名单，没有完整危险方块适配；投射物继续第三批两种尖刺AABB/extraUpdates=0白名单；其他模组上下文、混合武器等仍拒绝。上述适配范围小于最初契约的全部危险类型愿景，沿用人工验收语义，不静默扩大。

现有JSON已有火枪/夺命枪配置，没有新增配置阻塞；但它们带固定装备签名，无法仅凭存在配置文件断言当前真实人物匹配。签名、前缀或基础计时不符时必须具体排查，不能自动修改匹配结果。本批未找到真实全有效样本证据，因此不能声称已经可以训练。

## 负责人手动验收

1. **A 纯净训练场**：自行从tModLoader开发界面编译并加载，只启用TerrariaRLBridge，关闭Cheat Sheet和其他第三方模组。进入既有土块/普通木平台区域；手持与既有配置匹配的无前缀火枪或夺命枪及原固定配装。检查T05/T06有效、地形环境完整已知、投射物空场有效。定位 `[P02-T07-V1]`，必须找到 `dimension=2755 validity=111111111 sample_usable=True profile_matches=True` 的真实行，核对与各组同session/seq/tick。找不到时保留invalid_groups和T04签名/计时/类型明细，报告具体原因。
2. **B 长时间稳定性**：保持同一单人世界正常游玩，等待 `[P02-T07-V1-PERF] status=complete count=10000/10000`。若约60次采样/秒，理论约167秒，仅为等待估算；暂停、切出及UI占用会延长。记录采集/聚合均值、分位数、最大值、分配与GC、fault_free/all_valid/usable及各组比例。不要求全程usable=true。观察明显卡顿、进程内存是否持续异常增长、日志身份是否一致。退出或崩溃导致未完成则记录中断；不得合并session。崩溃可能没有卸载汇总，以最后进度和日志尾部为证。
3. **C 控制及生命周期**：NumPad1左移、NumPad2右移、NumPad3停止并恢复手动；钩爪发射/附着/收回；暂停/恢复；退出并重进。确认暂停无新样本、重进session改变且seq从1开始。记录游戏实际表现；本轮无需重测全部危险块/复杂弹幕或Cheat Sheet兼容。

可用 `Select-String -LiteralPath '<实际client.log路径>' -Pattern '\[P02-T07-V1'` 筛出两个新前缀。预期格式说明（不是实测游戏日志）：

```text
[P02-T07-V1] schema_version=observation-v1-proposal-3 session=... seq=... tick=... dimension=2755 validity=111111111 sample_usable=True ...
[P02-T07-V1-PERF] session=... status=complete count=10000/10000 ... capture_us=(count=10000,mean=...,p50=...,p95=...,p99=...,max=...) ...
```

保留本次client.log和A/B/C实际通过、失败或未测试记录。完成实现、自动测试和本文档后停止，等待负责人提交日志；不进入P02-T08或Phase03。未实现TCP、Gymnasium、PPO、奖励、Reset、训练或游戏自动化。
人工验收通过后可由负责人提交：`feat: 集成Observation V1并增加稳定性与性能验证`。本次未Commit、Push、Tag。

## 第四批补充修订：固定训练配装签名（2026-11-15）

本节为后续配置修订记录，前文保留首次交付时的测试状态。负责人已提供真实配装验证摘要；本次仅将该依据写入配置，不宣称已完成更新后的游戏验收，也不据此补认真实10000次稳定性验收。

### 负责人提供的证据与配置变化

固定配装：无前缀夺命枪（ItemID=800、prefix=0）；赫尔墨斯靴、闪亮红气球、蛙腿、克苏鲁护盾、沙暴瓶；保留当前基础钩爪；不启用Cheat Sheet或其他第三方模组。

据负责人提供的实测摘要，session=2、seq=3443～4565内24条夺命枪日志的签名完全相同：

```text
equipment-v1:36394D787D27F423CCFDB7A3CC039E045211A12DF64D7D400E23AFDCA929D9F1
```

最终movement/hook/terrain/environment/projectile均有效；weapon_valid=False，weapon_reason=equipment_signature_mismatch，validity=111011111。已识别沙暴二段跳、克盾冲刺、快速奔跑及气球/蛙腿增强。本次未收到并独立逐行读取这24条原始client.log，以上明确归属于负责人提供的证据，不是Codex游戏实测。

`weapon-profile.json`仅更新undertaker两项：

| 项目 | 修订前 | 修订后 |
|---|---|---|
| profile_id | P02-T04-undertaker-test1-v1 | P02-T04-undertaker-test1-v2 |
| equipment_signature | equipment-v1:11F234486F04D35702795B6AABCF9232F80DED106495C3E10D0A86056A4CF775 | equipment-v1:36394D787D27F423CCFDB7A3CC039E045211A12DF64D7D400E23AFDCA929D9F1 |

版本递增遵循T04报告“随配装/校准变更递增profile_id”的规则。weapon_type=800、weapon_prefix=0、base_use_ticks=20、base_animation_ticks=20以及其余字段保持不变；musket和ice_blade完整条目保持不变。

### 签名源码核对及适用边界

只读核对 `AimWeaponSource.EquipmentSignature`，其哈希原文按顺序包含：

- 字符串版本equipment-v1、人物width/height。
- 当前武器item.scale、`GetAttackSpeed(item.DamageType)`所得攻速修正值（要求有限且大于0）。DamageType本身的ID不直接写入哈希。
- `p.armor`全部槽的type/prefix，随后是`p.miscEquips`全部槽的type/prefix；保持原遍历顺序，空槽也参与。并非只取五个功能饰品；不自动忽略其他槽位状态。
- `p.buffType`全部槽的整数值，保持槽位顺序，包括空槽0；没有Buff种类白名单或排序去重。Buff剩余时间不参与，Buff新增、消失或换槽均可能使签名改变。

武器type/prefix、useTime/useAnimation不在此哈希中，而由已有配置校验分别检查；useStyle、shoot、channel、noMelee由既有模板检查约束。damage、knockBack、shootSpeed是诊断值，不直接纳入签名；当前itemAnimation/itemTime是实时计时，不是固定签名。库存数量、弹药数量、buffTime以及独立的dye/miscDyes数组不在该函数读取范围。装备签名不是所有游戏状态的完整摘要。

结论：负责人确认的配装及这段稳定签名可作为本轮固定训练配置的明确匹配基线，不能仅凭哈希扩展成“这些物品在任意状态下都匹配”。仅凭提供的哈希与汇总，不能反推出当时Buff的具体种类/槽位、饰品前缀、其他armor/miscEquips槽位、人物尺寸、实际scale/攻速修正，也不能证明没有临时Buff参与。保持实际验收时同样状态才有理由预期匹配；临时Buff到期或配装槽位变化后若失配，应记录具体状态差异，不放宽校验、不自动接受新签名。

另需注意校验顺序：签名比较早于基础计时和武器模板判断。因此此前的equipment_signature_mismatch不能独立证明实际基础计时已是20/20或其后的模板检查已通过。新配置保留20/20，更新后由真实日志确认，不伪造配置匹配结果。

### 本次文件范围与自动验证

本次仅修改以下4个文件；保留开始时已有的第四批未提交实现：

1. `terraria_mod/TerrariaRLBridge/Observation/weapon-profile.json`：undertaker签名和版本两行。
2. `terraria_mod/tests/AimWeaponObservation.Tests/Program.cs`：扩展既有配置解析测试组，读取真实JSON，核对夺命枪全部字段、另外两把武器未改变；用明确标为合成的输入测试新签名匹配、旧签名拒绝、前缀及两种基础计时不匹配仍被拒绝。未从哈希伪造游戏装备输入。
3. `terraria_mod/tests/AimWeaponObservation.Tests/AimWeaponObservation.Tests.csproj`：把真实JSON作为测试内容复制到输出目录，使测试不依赖启动时工作目录；不修改模组工程配置。
4. 本报告：追加修订及验收边界。

没有修改采集器、映射器、有效性判断、V1契约、控制器或已有V1实现，没有新增测试组，完整193组计数保持不变。

| 本次实际执行 | 结果 |
|---|---|
| Player / Target / AimWeapon / Hook / Movement | 14 / 15 / 25 / 15 / 33 全通过 |
| Terrain / Environment / Projectile / ObservationV1 | 31 / 18 / 17 / 25 全通过 |
| 完整自动回归 | **193/193通过** |
| 真实程序集源码编译（Release、BuildMod=false、net8.0、C#12、--no-restore） | **0警告、0错误**，未部署 |
| git diff --check | 通过 |
| 更新后的游戏Build + Reload、全有效真实样本 | **未执行，等待负责人** |

按完整回归要求运行了既有V1测试工程，其内部原有合成10000次用例也随套件执行；没有启动游戏、没有重跑或要求重跑真实10000次稳定性测试。完整回归命令沿用前文各工程的 `dotnet run --project ... -c Release --no-restore`；编译命令沿用前文，关闭打包部署。

### 本次停止点与负责人验收

保持上述已验证配装和纯净模组环境，由负责人游戏内Build + Reload。确认日志active_profile_id为 `P02-T04-undertaker-test1-v2`，并至少保留一条同session/seq/tick的真实记录满足：

```text
validity=111111111 sample_usable=True profile_matches=True
```

若仍不满足，保留对应V1的invalid_groups及T04的weapon_reason、raw_type/raw_prefix/raw_use_time/raw_use_animation、equipment_signature；依据实际失败原因核对，不自动改动配置或适配规则。本次不重复真实10000次稳定性验收，不进入P02-T08，未Commit、Push、Tag。

人工确认后建议提交说明：`fix: 更新夺命枪固定训练配装签名`。
