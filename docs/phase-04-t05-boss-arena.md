# P04-T05 v4：史莱姆王自动训练场与特殊种子纯训练世界

最新状态（v4）：已按游戏反馈修复，等待重新游戏内验收；未启动游戏、未 Commit/Push/Tag、不进入 T06。以下 v3 设计及历史测试仍保留，当前以本段为准。

- 每轮金甲、火枪、999 子弹加五件无词条饰品：赫尔墨斯靴、红气球、蛙腿、克苏鲁护盾、沙暴瓶；生命100/魔力20及原生 Boss 难度不变。
- NPC 归属改为按槽位和对象引用保存，避免原生 NewNPC 后 SetDefaults 重建 GlobalNPC 丢标；四种结束路径的清理不触发掉落，不清既有 NPC 或城镇 NPC。
- 有效标记训练世界锁定正午；训练运行中阻止 RLTraining 墓碑弹幕，中央左右160格、地面上64格到下32格区域每秒只清墓碑及文字记录，不改灰砖或其他家具。普通世界不启用这些维护功能。
- 灰砖38加入环境安全白名单；依据实际日志的尺寸、Buff槽数和火枪32/32基础时间更新新配装的严格签名。仍拒绝词条/Buff/不支持状态，不强置 sample_usable；移动观测实现及 V1/V2 契约不变。
- 本轮正式模组 BuildMod=false 编译通过（1项既有警告）；ActionControl 69、TrainingWorld 88、EnvironmentObservation 22、AimWeaponObservation 45、MovementObservation 44、ObservationV1 25、ObservationV2 21 项/组全部通过。测试使用桩，不能证明游戏行为。TCP 自动回归本轮未重跑；**TCP 人工回归由负责人决定跳过，记录为未测试**。
- 复验：五饰品能力及补装；死亡/超时/胜利/急停后无小史莱姆；连续死亡无新墓碑、旧墓碑消失且地面/家具完整；重载仍为白天、普通世界正常；火枪在正常采样条件下不再有灰砖未知或配装失配。其他无效理由仍须按实际日志判断。

状态：v3 增量实现与本轮自动验证完成，等待地图及全部 T05 功能一次性游戏内人工验收。未启动游戏，真实生成/保存/重载、游戏内编译加载与 Boss 行为均未测试。未 Commit / Push / Tag；禁止进入 T06，负责人确认 Push 前不进入下一任务。

## 使用范围

只接受单人模式、名称恰为 `RLTraining`（区分大小写）的可丢弃软核测试角色，世界名称不限。默认关闭，不依赖 Cheat Sheet。`/rlarena` 本身不创建或修改地形；新增特殊种子仅在标准 UI 新建世界时生成训练地面。无需人工准备装备、弹药或角色属性。在有持久标记的训练世界使用固定坐标，不用人工搭平台；普通世界仍沿用玩家当前位置，需自行选择平坦、无遮挡、右侧约 600 像素留空的场地。初始存在 Boss、自动左右移动、鼠标持有物品或生成区阻挡时拒绝启动，训练世界复位点/生成点失去地面支撑也会拒绝。

**使用可丢弃的测试角色。`start confirm` 明确确认替换该角色当前背包、钱币/弹药槽、活动装备、饰品、染料和杂项装备，并清零生命水晶、生命果、魔力水晶使用计数；不会恢复原物品或升级。** 每轮生命及上限为 100、魔力及上限为 20。不使用正常角色，不携带贵重物品，不同时启用其他战斗/刷怪/无敌或修改角色属性的模组。请在实验配置中记录世界难度和其他模组。

## 最短验收步骤

1. 负责人在 tModLoader 开发模组界面编译并重新加载。普通角色、仅以 `RLTraining` 开头但名称不完全相同的角色，以及多人模式执行 `/rlarena start confirm` 应被拒绝。使用软核角色 `RLTraining` 可在任意名称的单人测试世界启动。
2. 在上述场地执行 `/rlarena start confirm 10`，15 秒内关闭聊天框。预期出现一个史莱姆王；生命 100/100、魔力 20/20，背包仅配火枪与 999 发火枪子弹，活动护甲为金头盔/链甲/护胫，并配齐上述五件无词条移动饰品。无需人工配装；如一次性角色此前使用过生命/魔力升级物品，重置后也应稳定保持上述上限。重复启动不能叠加 Boss。
3. 不攻击，等待 10 秒（或让角色死亡）。预期旧 Boss、训练期间新生敌怪和弹幕被清理；3 秒后自动复活（如死亡）、回原位置、恢复生命/魔力、清状态并补回 999 发弹药，开始下一轮。观察至少 3 轮，武器不累积、弹药不超过配置值。
4. `/rlarena start confirm` 默认每轮 120 秒，允许 10–600 秒。用鼠标手动攻击击败 Boss，预期胜场增加、奖励 +1，无 Boss 战利品与击败进度事件；死亡、超时、Boss 自然消失奖励 -1，消失不算击败。同时死亡与击败优先记死亡。
5. 在战斗中、死亡等待期和下一轮等待期分别按 NumPad3。预期训练实体清理、停止自动召唤，等待超过 3 秒仍无新 Boss。失焦、暂停、打开背包/聊天等 UI 也应停止；关闭 UI 不自动恢复，须重新执行启动命令。`/rlarena stop` 同样停止。退出世界再进入默认关闭。
6. 远程兼容：先启动服务并连接 Python，再 `/rlbridge enable`，最后启动训练场。断开客户端（最迟原服务 5 秒超时）、远程 stop、本地 disable 或停止服务后，不应继续生成下一轮；重新连接/授权不能自动恢复训练场。关闭训练场后复测 NumPad1/2/3 和原移动 smoke。

聊天框本身会触发安全停止，因此运行中的状态优先读日志或 Python；`/rlarena status` 适合停止后查看。

## 实现及接口

- `Training/BossArenaSystem.cs` 在主线程管理 armed → running → waiting → 下一轮；启动等待聊天结束最多 15 秒。`NPC.NewNPC` 生成一个史莱姆王，`Player.Spawn` 复活、`Teleport` 仅用于回合复位，不替代移动动作物理。
- 每轮取消未完成的远程动作，解除抓钩/坐骑、速度、Buff、免疫计时和使用物品状态；固定槽位覆盖装备与弹药。正常移动输入和原动作协议保留。
- `Training/BossLoadout.cs` 集中定义三个可扩展预设：`musket`（火枪、999 发火枪子弹）、`undertaker`（夺命枪、999 发火枪子弹）、`ice_blade`（冰雪刃、无弹药）。本次 `Current` 固定为火枪；另外两个仅保留定义，未启用、未进行战斗测试，不新增命令或 TCP 参数。每轮清零原生永久升级计数，调用 [PlayerLoader.ResetMaxStatsToVanilla](https://docs.tmodloader.net/docs/stable/class_player_loader.html) 重算基础上限，并设置当前及有效生命/魔力为 100/20，避免只改显示值而在下一帧回退。
- `ArenaNpc`/`ArenaProjectile` 为训练期间新生的非友好 NPC、危险弹幕和本地玩家弹幕标记归属，清理直接停用实体，避免触发额外死亡分裂/掉落。训练前已存在的实体和城镇 NPC 不清理，应选择无敌怪干扰的测试场地。标记跟随实体生命周期，Boss 槽位复用不作为原 Boss 胜利证据。
- 官方 [PreKill API](https://docs.tmodloader.net/docs/stable/class_mod_n_p_c.html) 返回 false 允许死亡但跳过掉落、OnKill 和 Boss 死亡事件；训练 NPC 使用此路径，在此记录训练 Boss 击败证据。是否有其他模组干预仍须实际验收。
- `BossEpisode.cs` 提供纯回合结算；超时按实际更新 tick（60 tick/s），终态仅结算一次。每个新会话重置计数，停止中断不增加胜负。`[BossArena]` JSON 日志记录会话、轮数、胜负、超时、奖励和事件，写入 tModLoader 既有 client.log。
- 新增动作协议 V2 类型 13（无请求体），沿用响应 140：`{"state":"idle","arena":{...}}`。`BridgeClient.arena_status()` 只读访问不可变状态，不操作游戏、不授予权限。字段为 `schema=boss-arena-1`、`session_id`、`phase`、`round`、`wins`、`losses`、`timeouts`、`ticks`、`limit_ticks`、`result`、`last_reward`、`total_reward`。`last_reward` 是最近已结算轮次奖励，不是当前轮增量；详细事件保留于日志。
- 远程撤权世代变化会停止场地，即使其后立即重新授权也不会继承训练。场地本地测试不要求 TCP；一旦连接状态变化触发撤权，也必须显式重启。

本阶段**没有 Boss Gym reset/step 契约、攻击/瞄准动作和 PPO 战斗循环**。现有 `TerrariaEnv` 继续用于移动训练，不能将其直接当作 Boss 回合环境；T06 再接入终态消费与完整训练闭环。只读状态接口不修改 V1/V2 观测向量。

## v1/v2 验证记录（历史，不代表 v3 重跑）

- 实际本机引用程序集的正式模组编译通过：`dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0 --no-restore`。本机 targets 声明 `TML_2026_09`，未按历史版本假定；未修改 targets 或游戏安装配置。原 `AimWeaponSource.cs:131` 的魔法数字警告仍在。
- 本次修订重新编译正式模组通过（同上命令及既有警告）。`dotnet run --project terraria_mod/tests/ActionControl.Tests --no-restore`：57 项通过，包括原移动安全控制、回合状态，以及新增火枪预设的属性归一化、升级来源清零、覆盖配装和重复重置不累积物品检查。配装测试使用游戏 API 桩，真实属性重算仍待游戏验收。
- 构建 `TcpBridge.Tests` 后，`.venv/Scripts/python.exe -m unittest discover -s rl_agent/tests -p test_action_bridge.py`：12 项通过，含只读训练状态与动作兼容。沙箱内首次因 WinError 10013 阻止回环通信失败，自动审批允许沙箱外重跑后通过。
- 未运行完整回归、正式训练或游戏。自动测试中的游戏控制使用桩，不能证明真实复活、Boss AI、清理与钩子运行时顺序正确。
- 本次最小修订没有修改移动控制、Python 或 TCP 协议文件；上述 12 项通信结果沿用前次 P04-T05 验证，未重复运行。

建议人工验收通过后由负责人提交：`feat: 增加史莱姆王自动训练场与回合重置`。

## v3 生成规则与设计依据

唯一匹配目标为 `rltraining-arena-v1`，比较 `Main.ActiveWorldFileData.SeedText?.Trim()`，使用 `OrdinalIgnoreCase` 完整等值匹配。没有 Contains、前缀、数字哈希或世界名判断，也没有注册或更改原生彩蛋种子。

**已由负责人确认的 UI 边界**：保持原生 UI 的完整种子解析。原生 `1.1.1.rltraining-arena-v1` 等格式会先提取第四段，再进入生成钩子，因此按其解析后的 SeedText 匹配；不拦截或修改 UI。普通组合字符串只要解析后的 SeedText 不完整等于目标就不触发。

本机只读程序集检查结果：`1.4.4.9+2026.09.3.1`，tML stable commit `4f072c7a2aaad0c35ef7455f5195c526f2a9066a`；程序集 SHA256 `BF2CA4D53512D064FAE664170A0D21ECC5E2ED51B5E917D871EC78CC449263E9`。使用安装目录已有 Mono.Cecil 只读分析 IL，没有执行游戏入口、修改安装文件或下载反编译工具。临时 IL 在忽略的 `.ai-scratch/t05-v3/`。

核对的原生顺序与取舍：

| 原生入口/Pass | v3 处理与依据 |
| --- | --- |
| UI `ProcessSeed` → `WorldFileData.SetSeed` | SeedText 在 `CreateNewWorld` 之前赋值，保留原生字符串解析，不使用数值 Seed |
| `do_worldGenCallBack` | 原流程先 `clearWorld`，后 `GenerateWorld`，最后 `SaveWorld`；本模组不调用这些入口，不触碰旧存档 |
| `GenerateWorld` | 引擎先初始化随机数、结构图和 GenVars，再 `PreWorldGen`，再添加原生 Pass，最后 `ModifyWorldGenTasks` |
| `Reset` | 保留原实例和权重；负责 worldID、生成模式、Liquid 初始化、矿种、背景/天气、生成器元数据，不能直接跳过 |
| Terrain/地牢/神庙/矿物/液体/树/房屋/箱子等 | 目标种子时禁用，避免天然地形及依赖不存在地形的后续 Pass |
| `Spawn Point`、`Guide` | 禁用；由自定义 Pass 设置固定出生点，不做原生地形搜索，不创建向导 |
| `Tile Cleanup`、`Final Cleanup` | 禁用；原生包含地形修复和 Shimmer/彩蛋收尾，不适于空地图。替代逻辑设置深度/出生点/地牢坐标元数据、灰砖帧、钓鱼任务并释放 gen/noTileActions |
| 原生帧跳过 | 本机 `SkipFramingBecauseOfGen = generatingWorld && private skipFramingDuringGen`。只在 `TileFrame` 循环临时将公开 `generatingWorld` 设 false，finally 恢复；不读写私有字段，不 Hook |
| `GenerateWorld_RunTasksAndFinish` | 原生完成 post-gen actions、PostWorldGen、文件元数据与生成记录；保存仍由外层原生回调完成 |
| 下次 `AddGenPassesFromLoadTime` | 引擎对缓存的原生 Pass 调用 `Reset()`，其恢复 Enabled；不修改 Pass Weight，不会把本轮 Disable 带到下一张普通地图 |

`ModifyWorldGenTasks` 对非目标种子直接返回，不写列表、权重、世界标志、出生点。目标种子要求列表第一个为原生 Reset、仅出现一次且启用，全部实例来自 `WorldGen.VanillaGenPasses`；否则在修改前记录失败并抛出异常。原生列表保留，除 Reset 外用官方 `GenPass.Disable()` 禁用，追加 `RLTraining Flat Arena`，只为目标种子重算启用权重。没有 `tasks.Clear()`。

参考官方 [ModSystem 文档](https://docs.tmodloader.net/docs/stable/class_mod_system.html)、[GenPass 文档](https://docs.tmodloader.net/docs/stable/class_gen_pass.html)。最终签名、顺序和私有字段可见性以本机真实程序集及编译结果为准。

### 地形、坐标和持久化

| 世界 | 尺寸（格） | 地面顶面 Y（格） | 出生/复位 X（格） | Boss X（格） |
| --- | --- | --- | --- | --- |
| 小 | 4200 × 1200 | 400 | 2100 | 2138 |
| 中 | 6400 × 1800 | 600 | 3200 | 3238 |
| 大 | 8400 × 2400 | 800 | 4200 | 4238 |

- 全宽 `[0,width)`、高度 `[ground_y,ground_y+32)` 为连续实心灰砖；其他 Tile 清空，包括墙、液体、斜坡和线等数据。不铺草以避免自然长树，不增加视觉装饰。
- 玩家底部中心为 `(spawn_x*16+8, ground_y*16)`；复位左上角按当前角色宽高换算。Boss 使用同一地面、右侧 608 像素的底部中心。真实 `NPC.NewNPC` IL 确认 X 为中心、Y 为底部。训练地图检查 Boss 周围 320×256 像素净空及落脚支撑。
- 下方仍为空域；这是 32 格厚地面而非填满下半张地图，主动挖穿地面不在训练范围。没有额外地下结构、海洋液体、地牢建筑或最底部实体层。世界边缘保留引擎自身边界规则。
- `worldSurface=ground_y+16`、`rockLayer=height*2/3`，设置对应 GenVars 深度；地牢元数据坐标 `(100,ground_y)` 只是有效占位，**没有实际地牢**。原生 Reset 的背景、天气、矿种枚举等元数据仍保留；它们不代表对应地形存在。
- `SaveWorldData` 在 `.twld` 中保存 `is_training_world=true`、`training_world_version=1`、尺寸、地面 Y、spawn_x 和 boss_x。稳定复位位置由已存的地面/出生坐标换算。重载验证版本、尺寸和全部坐标；未知/损坏标记记日志并拒绝启用地图标记。
- `LoadWorldData` 不写 Tile 或出生点；`ClearWorld`/`OnWorldUnload` 清空本模组标记及生成状态。无标记的旧世界不因种子或名称被重新分类。训练世界被人工改坏的地面不会重建，启动时检查并拒绝。
- `TrainingWorldSpawns.EditSpawnRate` 只在标记有效的世界设自然刷怪最大数为 0；不拦截 `NPC.NewNPC`，因此不会屏蔽训练 Boss 和自身召唤实体。世界标记不作为 `/rlarena` 的准入门槛；普通世界仍可训练。

### 限制与未验证项

本功能仅验证标准三种尺寸。目标种子暂不支持含额外/替换 WorldGen Pass 的模组组合，会明确失败；普通种子不干预这些模组。后续 Pass 如改变纯地形或出生点，PostWorldGen 验证会拒绝标记成功；但无法保证其他模组在本模组 PostWorldGen **之后**执行的任意操作，因此人工验收优先仅启用 TerrariaRLBridge。运行时事件、其他模组生成与玩家改地形不属于纯生成保证。

原版 Reset、真实 TileFrame、引擎保存/加载、边缘显示、出生碰撞和 Boss AI 尚未在游戏内执行。自动测试使用 API 桩及稀疏 Tilemap 模型，不证明真实世界生成和 Boss 行为，也不宣称人工验收通过。

## v3 本轮真实执行的验证

| 本轮执行命令 | 真实结果 |
| --- | --- |
| `dotnet run --project terraria_mod/tests/TrainingWorld.Tests`，补充测试后 `dotnet run --project terraria_mod/tests/TrainingWorld.Tests --no-restore` | 首次 70 项；最终 **72 项通过**。实际编译引用生产生成器代码，游戏 API 为桩；包括 3 个正例、32 个非目标种子隔离、三尺寸生成/边界/支撑/标记往返/旧地图不变/下次普通生成、缺失或重复 Reset、外部 Pass 与异常恢复 |
| `dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0 --no-restore` | 最终编译通过，0 错误；仅保留原 `AimWeaponSource.cs:131` 警告。初次编译揭示 private 跳帧字段不可访问，已改用上述公开字段方案后重编译通过 |
| `dotnet run --project terraria_mod/tests/ActionControl.Tests --no-restore` | **57 项通过**，原 T05 回合、配装与移动/急停安全控制 |
| `dotnet build terraria_mod/tests/TcpBridge.Tests --no-restore` | 通过，0 警告/错误 |
| `.venv/Scripts/python.exe -m unittest discover -s rl_agent/tests -p test_action_bridge.py` | **12 项通过**；本轮经自动审批在沙箱外连接随机回环测试端口，未连接游戏或外网服务 |
| `git diff --check` | 通过；仅 Git 的既有 CRLF 转换提示 |

没有运行完整回归、真实世界生成、PPO 或游戏。以上 72/57/12 均为 v3 本轮实际执行结果，不是沿用历史结果。

## v3 负责人最终一次性验收

A. 在标准 UI **新建**一个世界，世界名任意，种子填 `rltraining-arena-v1`，先选小地图；分别补测中/大地图。生成完成后进入、保存退出、重新进入。预期只有连续平坦灰砖地面，角色站在中央地面上；无山洞、树、建筑、箱子、液体，不用人工搭平台；不会自动刷训练 Boss。核对 `[TrainingWorldGen] seed_match=True`、`generated`、`verified_before_native_save` 和 `loaded` 的尺寸/坐标一致。另可测大小写与首尾空格。

B. 在同一游戏进程再新建空种子世界，应有正常地形；再新建 `getfixedboi` 或其他官方彩蛋世界，核对对应原版机制。近似种子 `rltraining-arena-v1-extra` 应正常生成，日志 `seed_match=False`。进入之前已有普通测试世界核对地形完全保留。普通世界自然刷怪正常，训练标记不串到下一世界。

C. 用一次性软核角色 `RLTraining` 进入训练世界，执行 `/rlarena start confirm 10`，15 秒内关闭聊天。预期固定点自动配置火枪、999 子弹、金甲，100 HP/20 MP，Boss 在右侧约 608 像素生成；至少完成三次死亡/超时重置。使用默认 120 秒回合手动击败一次，验证胜利 +1，失败 -1；每轮仅一个训练 Boss，清理不残留，弹药回到 999。分别在运行/等待/死亡期间检查 NumPad3、stop、失焦/UI 安全停止，等待后不能自行重启。普通角色启动被拒绝；普通世界中的原 T05 启动方式仍可使用。

D. A–C 通过后，执行上文最短验收第 6 项 TCP/动作回归，检查断线停止、新连接重新授权、NumPad1/2/3。核对 `client.log` 的 `[BossArena] position_source=training_world_v1`/`player_position`、回合事件与 `[TrainingWorldGen]` 标记加载日志。

若失败，保留日志、世界尺寸和发生步骤供定位，不将自动测试当成游戏验收。全部通过后由负责人使用 GitHub Desktop Commit + Push，建议 `feat: 完成史莱姆王自动训练场与特殊种子训练世界`；**负责人确认 Push 之前不进入下一任务**。

## v3 逐文件变更

| 文件 | 本轮改动 |
| --- | --- |
| `terraria_mod/TerrariaRLBridge/Training/TrainingWorldLayout.cs` | 新增严格种子匹配、版本和三尺寸坐标规则 |
| `terraria_mod/TerrariaRLBridge/Training/TrainingWorldSystem.cs` | 新增 Pass 隔离、生成/收尾/校验、标记持久化、日志及自然刷怪门禁 |
| `terraria_mod/TerrariaRLBridge/Training/BossArenaSystem.cs` | 有标记世界读取固定复位/Boss 坐标和支撑检查；普通世界保留原位置逻辑 |
| `terraria_mod/tests/TrainingWorld.Tests/TrainingWorld.Tests.csproj` | 新增独立短时生成测试项目，直接编译生产代码 |
| `terraria_mod/tests/TrainingWorld.Tests/GameStubs.cs` | 明确隔离的游戏 API/稀疏 Tilemap 桩 |
| `terraria_mod/tests/TrainingWorld.Tests/Program.cs` | 新增 72 项种子、Pass、几何、持久化及失败路径检查 |
| `README.md` | 新增最短新建世界入口和待验收状态 |
| `docs/phase-04-t05-boss-arena.md` | 合并 v3 依据、限制、结果与 A–D 验收 |
| `.ai-handoff/P04-T05-status.md` | 新增完整 T05 当前交接及停止点 |

本轮未删除文件，未改 BossLoadout 三预设、TCP、Python、观测向量或移动动作契约，保留此前全部本地未提交改动。
