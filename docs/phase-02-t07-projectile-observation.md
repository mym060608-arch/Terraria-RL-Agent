# P02-T07 第三批 · 动态危险投射物只读观测

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

2026-11-12，基线 main / `174aa8a`。代码与自动验证完成，待负责人在 tModLoader 开发界面编译、加载并执行 Cheat Sheet 场景。

## 模型字段与采样

| 字段 | 结构与语义 |
|---|---|
| hazard_projectiles | float32[8,6]，每行依次为 dx、dy、dvx、dvy、half_width、half_height |
| hazard_projectile_present | bool[8]，对应行占用时为 true |
| hazard_projectile_overflow | bool，有效且范围内候选超过 8 个时为 true |

合计 57 个标量。使用同一次 PostUpdateEverything 取得的玩家中心和速度，发布在同一 PlayerObservationSample 的 Projectiles 属性上。读取原始世界 px 与 px/Tick，位置、速度均减去玩家对应分量。只检查本组所需的玩家输入，任一其他组的有效性变化不控制本组。菜单、暂停、多人和专用服务器沿用采样门禁。世界卸载释放最新快照与事件记录，重进重新计序。

逐槽扫描 Main.projectile 的有效前缀 [0, Main.maxProjectiles)。inactive 和普通非 hostile 实体不进入候选。本批未登记额外的非 hostile 环境伤害类型。hostile 判断不依赖 damage、owner 或 friendly，友敌双标记也走危险检查。原版无害钩爪、己方普通弹丸、视觉效果及 NPC 本体不占用危险槽。未知 hostile 即使同时 friendly、即使很远，也须先验证形状。

两种已核验尖刺共享普通 AABB 适配。当前整数 Hitbox 的左上加浮点半宽高得到中心，奇数边长保留半像素。玩家中心在盒内时距离为零；盒外对两轴分别求超出半边长的距离，平方和 ≤ 409600 时纳入。按 (距离平方, whoAmI) 保留最近八行，每次重新排序。范围内零个为有效全零；一至八个有效并补零，九个起仍有效并置 overflow。

## 本机 API 和运行语义

只读检查 `F:\Steam\steamapps\common\tModLoader\tModLoader.dll`，产品版本 1.4.4.9+2026.09.3.1，SHA256 `BF2CA4D53512D064FAE664170A0D21ECC5E2ED51B5E917D871EC78CC449263E9`。使用工作区已有的 Mono.Cecil 读取工具。官方 API 同样将 extraUpdates 定义为每 Tick 的附加更新次数。[Projectile API](https://docs.tmodloader.net/docs/stable/class_projectile.html)

| 本机程序集入口 | 核验结果 |
|---|---|
| Terraria.ID.ProjectileID、Projectile.SetDefaults1 / SetDefaults2 | IceSpike=174、SpikedSlimeSpike=605。两条类型分支分别从 IL_35cb、IL_1759 比较类型，均设 width=height=6、aiStyle=1（ProjAIStyleID.Arrow）、hostile=true。实现读取实时尺寸。 |
| Entity.get_Hitbox、Projectile.Damage_GetHitbox | 基础矩形均由 (int)position.X/Y、width、height 构成。两种尖刺均不属于伤害矩形的膨胀类型或 aiStyle 29。 |
| Projectile.Damage、Projectile.Colliding | Damage 取伤害矩形，敌对玩家命中分支 IL_4f63 调用 Colliding；这两个原版类型走普通 Rectangle.Intersects。Colliding 也分派模组钩子和特殊碰撞，因此适配限制到已核验类型和 AI，并检查 IsAWhip。采集不调用伤害或碰撞回调。 |
| Projectile.Update、get_MaxUpdates、UpdatePosition | extraUpdates 参与 numUpdates 子更新循环，MaxUpdates=extraUpdates+1。普通位置更新有 position + velocity 路径。只在已核验普通更新且 extraUpdates=0 时取当前 velocity，和玩家速度相减。该量不预测下一 Tick 实际位移。 |

当前白名单只含这两种尖刺。不会把其他 Arrow 风格的实体、落石、激光或长链直接当普通 AABB。对支持类型还检查适用于当前实体的 GlobalProjectile 覆写，包括 Colliding、ModifyDamageHitbox、ShouldUpdatePosition 和 AI 系列。检测到相关覆写会保守拒绝并报告 global 类型，即使该覆写在某次调用中可能不改变行为。模组加载组合与实际游戏表现须在本机验收，无法识别任意外部底层补丁。Cheat Sheet 仅供手动召唤 NPC，无程序依赖或控制调用。

## 无效与诊断

缺失玩家、非法世界坐标、非有限速度、非法扫描边界、空对象、不可表达的位置、非正尺寸、相对速度溢出、读取异常都使本组无效。读取候选时检查数组、对象、active、hostile、whoAmI、identity、type 和 owner 一致性。unsupported_damage_shape 和 unsupported_velocity_unit 在距离筛选前处理。失败时丢弃本次已收集行，返回新建的全零三字段，首次失败原因只进诊断。无效样本中的零计数不能当作空场证据。下次采样重新读取。

日志筛选 `[P02-T07-PROJECTILES]`。摘要含 session、seq、tick、projectile_valid、invalid_reason、范围内两种类型的截断前数量、candidate_count、present_count 和 overflow。每个占用槽的明细带相同序号，含槽号、type、whoAmI、敌友标记、世界中心、六项原始观测、velocity、extraUpdates 和用于排序的距离平方。明细只读本次保留的数值，不重读游戏对象。

首样本及每 60 次采样输出。首次出现各类型、出现/清空、进入/退出多候选或溢出、故障及恢复都可触发事件日志；新出现后若下一样本仍有弹幕，再输出一个运动样本供比对。每类边沿即时输出冷却 30 次采样，共用一次摘要；受限期间的事件标志合并到下一次输出的 events_since_log。该字段表示上次输出以来发生过哪些变化，行数据始终对应当前 seq。相同事件的次数和每次的具体序号不保留。每次最多一条摘要加八条明细；投射物事件不触发其他组输出。

## 成本与限制

扫描 P 个有效数组槽；对 H 个已知活动敌方候选分别检查适用的 G 个扩展，槽位插入上界为 8，时间 O(P + H·(G+8))。每次仅用栈上八行选取最近候选，无按 P 扩容的列表、全量排序或跨帧实体引用。快照每次独立分配结果、字段对象、48 个 float 与 8 个 bool 的数组，以及最多八行诊断的数组；读取错误和日志触发时还分配字符串。钩子覆写检查按实际扩展类型缓存首次反射结论，不缓存游戏实体状态。多弹幕集中出现时可短时产生多条日志。真实帧耗时、GC 和 10,000 次真机采样未测试。

## 文件与自动验证

| 文件 | 变更及用途 |
|---|---|
| terraria_mod/TerrariaRLBridge/Observation/ProjectileObservation.cs | 新增三字段、快照及槽明细 |
| terraria_mod/TerrariaRLBridge/Observation/ProjectileObservationSource.cs | 新增只读扫描、白名单、异常保护及前八选择 |
| terraria_mod/TerrariaRLBridge/Observation/ProjectileDiagnostics.cs | 新增有界事件节流 |
| 同目录 PlayerObservationSystem.cs、PlayerObservationStream.cs | 修改采样入口和快照以承载本组 |
| terraria_mod/tests/ProjectileObservation.Tests/Program.cs、ProjectileObservation.Tests.csproj | 新增 17 组替身测试及独立控制台工程 |
| terraria_mod/tests/TargetObservation.Tests/GameStubs.cs | 补充尖刺类型、当前矩形、模组钩子及读取故障注入 |
| terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj | 将无游戏依赖的投射物快照链接进既有流测试 |
| 本文档 | 交付报告及人工验收步骤 |

无删除。契约与 Phase 01 控制文件无差异。

| 检查 | 结果 |
|---|---|
| 合成测试 T02 玩家 / T03 NPC / T04 武器 / T05 钩爪 / T06 移动 | 14 / 15 / 25 / 15 / 33 组通过 |
| 合成测试 T07 地形 / 环境 / 投射物 | 31 / 18 / 17 组通过 |
| 合计 | 168/168 通过，包括既有回归 151/151 |
| .NET SDK 8.0.427 引用本机真实程序集编译模组源码，BuildMod=false | 0 警告，0 错误，未打包部署 |
| git diff --check | 通过 |
| 游戏界面编译、加载、实际发射与运动、控制回归、负责人验收 | 未测试 |

新测试验证字段顺序、边界与对角线、友方/钩爪/视觉效果、2/8/9/40 候选与完整排序对照、非有限及异常路径、身份改变、恢复时新旧快照隔离。正式系统入口在合成世界中验证短时事件、运动明细、其他组无效时尖刺仍可用、日志有界、无回写、暂停/菜单和世界切换及多人门禁。各工程运行 `dotnet run --project terraria_mod/tests/<工程名> -c Release`。真实编译运行 `dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj -c Release -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0 --no-restore`。

## 负责人游戏内验收

在 tModLoader 开发模组界面编译并重新加载 TerrariaRLBridge，使用已安装的 Cheat Sheet 和单人测试世界。可先后进行下列场景，并记下顺序或时间。日志中优先看 projectile_valid，再看对应 seq 的槽明细。

| 场景 | 操作与判据 |
|---|---|
| A 空场 | 等待已有弹幕消失，静止数秒。有效，present_count=0，overflow=False。 |
| B 史莱姆王 | 单独召唤并保持安全距离。对照同 session/seq 的 T03 与投射物摘要；仅 Boss 本体出现时八槽应空。 |
| C 尖刺冰雪史莱姆 | 单独召唤，亲眼确认射出冰刺并进入 640px。找 IceSpike 和 type=174 的明细。对照相邻样本中心、相对位置、原速和相对速度，消失后查 Cleared 与空槽摘要。 |
| D 尖刺史莱姆 | 重复 C，查 SpikedSlimeSpike 和 type=605。若当前模式没有实际发射，记录该场景未覆盖。 |
| E 玩家射击 | 无敌方弹幕时向安全方向射击。八槽保持空，可对照 T04 武器明细。 |
| F 多弹幕 | 同时手动召唤少量两类尖刺史莱姆。核对多行按 (distance_squared, whoAmI) 升序，候选减少时 present_count 随之减少。溢出边界已由合成测试覆盖。 |
| G 生命周期 | 暂停并恢复，退出并重进，确认暂停无持续采样、新 session 首条 seq=1、无旧弹幕。试 NumPad1/2/3 和恢复手动控制，记录明显卡顿、异常或刷屏。 |

请保留本次 client.log，附上实际发射、暂停重进及控制表现。可用 PowerShell 的 `Select-String -LiteralPath <client.log路径> -SimpleMatch '[P02-T07-PROJECTILES]'` 定位，再用同 session/seq/tick 对照其他组的周期摘要。项目负责人结合游戏表现和日志决定验收。代码交付停在第三批。
