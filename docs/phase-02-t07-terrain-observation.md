# P02-T07 第一批：局部地形只读观测

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

日期：2026-11-08。状态：**已实现，待人工游戏验收**。

## 范围与基线

开始时 `main` 工作区干净，HEAD `b062dba`（T06），前序 `2144804`、`bc1f9d2`。依照 AGENTS.md、Observation V1 第 4.3/4.5 节与更新任务卡，本批仅实现八个地形字段，共 2076 标量。未改字段契约，未实现完整向量、危险采集、TCP、训练或下一批功能；未执行 Commit/Push/Tag。

## 文件变更

| 文件（仓库相对路径） | 用途 |
|---|---|
| `terraria_mod/TerrariaRLBridge/Observation/TerrainObservation.cs`（新增） | 八字段、结果、只读源接口、纯网格映射、支撑扫描及短诊断 |
| `terraria_mod/TerrariaRLBridge/Observation/TerrainObservationSource.cs`（新增） | 当前玩家与 Main.tile 的只读适配及分类 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationSystem.cs` | 同一 S 回调采样、输出摘要与轮换格诊断 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationStream.cs` | 附带地形结果；复用 session/seq/tick 与原因变化节流 |
| `terraria_mod/tests/TerrainObservation.Tests/Program.cs`（新增） | 25 组控制台自动测试 |
| `terraria_mod/tests/TerrainObservation.Tests/TerrainObservation.Tests.csproj`（新增） | 复用现有 .NET 8 控制台方式与共享替身，无新增依赖 |
| `terraria_mod/tests/TargetObservation.Tests/GameStubs.cs` | Tile/Tilemap、分类表与玩家 Bottom 替身及读取故障注入 |
| `terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj` | 链接新增的纯地形数据类型，保持流测试可编译 |
| 本文档（新增） | API 依据、测试证据及人工验收步骤 |

无删除。Phase 01 主类、控制器、快捷键、现有工程/构建配置、契约、本地化、安装目录、Junction、存档均未修改。临时 API 核验资料放在已忽略的 `.ai-scratch/t07/`。

## API 实际核验

本机 `F:\Steam\steamapps\common\tModLoader\tModLoader.dll` 产品版本：

`1.4.4.9+2026.09.3.1|2026.09|stable|Stable|4f072c7a2aaad0c35ef7455f5195c526f2a9066a|5250978667663313130`

SHA256：`BF2CA4D53512D064FAE664170A0D21ECC5E2ED51B5E917D871EC78CC449263E9`。

与初始化验收记录 2026.8.3.0 不同；本次绑定以上实际版本。复用仓库临时目录已有 Mono.Cecil 工具，只读读取程序集元数据/IL，未安装依赖或执行游戏更新。

- Tile 是值类型，但其属性引用底层方块数据；复制 Tile 不等于深拷贝。采集只读 `HasUnactuatedTile`、`TileType`、`Slope`、`TileFrameX/Y`、`LiquidType`、`LiquidAmount`，不写属性。
- 本机 `HasUnactuatedTile` getter 明确为 `HasTile && !IsActuated`。因此空气/虚化块不占前景阻挡；背景墙不参与几何。
- `Main.tile` 为 Tilemap，索引器返回 Tile，具有 Width/Height。先核验世界尺寸及存储尺寸，再逐格检查世界边界；不 clamp、不调用可能分配/修改 Tile 的辅助函数。
- `Main.tileSolid`、`tileSolidTop`、`tileFrameImportant` 与 `TileID.Sets.Platforms` 均存在。普通原版、非帧重要、solid=true 且 solidTop=false 的砖按整格阻挡。半砖和四种斜坡保守占整格，不读取精确表面。
- `Main.Initialize_TileAndNPCData2/3` 的本机 IL 核验：Dirt=0、Stone=1 为 solid；Plants=3、Torches=4、OpenDoor=11 非 solid；ClosedDoor=10 为 solid；Platforms=19 同时为 solid 与 solidTop。门、平台和上述装饰均 frameImportant=true。
- 平台仅支持已核验的原版 TileID.Platforms，且 Sets.Platforms=true，优先于 solid；包含平台台阶保守近似。门按当前 TileType 区分开/关，闭门还核验 solid/solidTop 表。门和平台拒绝负帧或非 18 像素对齐帧；不宣称枚举验证每种美术样式。
- 本机 `Collision.TileCollision` IL 确认 inactive/actuated 排除，以及 solidTop 的帧分支。因此不能把所有 solidTop 家具都套成普通平台，也不能仅凭 HasTile 判实心。本批其他家具/特殊帧返回 unknown。
- LiquidID 元数据确认 Water=0、Lava=1、Honey=2、Shimmer=3。通道固定此顺序，量值除 255f。零液体量允许忽略残留类型；非零未知类型使该格未知。

官方参考：[Tile API](https://docs.tmodloader.net/docs/stable/struct_tile.html)、[Main API](https://docs.tmodloader.net/docs/stable/class_main.html)、[TileID.Sets API](https://docs.tmodloader.net/docs/stable/class_tile_i_d_1_1_sets.html)。在线 stable 会滚动，实际兼容性结论以本机元数据/IL与编译为准。未发现需要改动字段契约的实质 API 冲突。

## 八字段与失败处理

- `terrain_solid/platform/known`：各 bool[17,17]；`terrain_liquid`：float[4,17,17]。C# float 为 float32。
- `terrain_center_offset`：float[2]，中心减锚点方块中心；锚点 floor(Center/16)，左上 tx−8、ty−6，中心格 [6,8]。不读朝向、相机或屏幕坐标。
- `terrain_support_drop/found/known`：分别 float[17]/bool[17]/bool[17]。从 floor(Bottom.Y/16) 对应行到 row=16；遇未知立即停止并保留 false/false/0；遇 solid/platform 返回 true/true/max(0,格顶−Bottom.Y)；全已知无支撑 true/false/272。
- 越界格零值且 known=false，组可有效；内部未知类型、非法液体或读异常使组无效，保留其他已知格供诊断。支撑下方的未知不撤销已找到的列结果，但内部未知仍使整组无效。
- 玩家缺失、非有限/负中心、中心在世界外、脚底非法、脚底超出本窗口、世界未加载或源尺寸读取失败，整组新建零值结果；不保留前帧。中心在世界内但脚底跨出世界底部，按局部未知处理。
- 每次 S 新读全部窗口，数组属于本次结果，不持有 Tile 引用。结果数组可供诊断者读取；外部修改这些数组不修改世界或下一次结果。本批未提供不可变序列化接口。
- 复用系统原有单人/菜单/暂停门禁、Latest 暂停屏蔽、OnWorldLoad/Unload/ClearWorld 清理和 session 递增。地形源本身无跨帧缓存。未改变现有 T02～T06 字段。

## 自动检查结果

| 检查 | 结果 |
|---|---|
| TerrainObservation.Tests | 25/25 组通过 |
| PlayerObservation.Tests（T02） | 14/14 组通过 |
| TargetObservation.Tests（T03） | 15/15 组通过 |
| AimWeaponObservation.Tests（T04） | 25/25 组通过 |
| HookObservation.Tests（T05） | 15/15 组通过 |
| MovementObservation.Tests（T06） | 33/33 组通过 |
| 合计 | 127/127 组通过，均为合成输入/替身测试 |
| 真实程序集源码编译 | 通过，0 警告、0 错误 |
| git diff --check | 通过 |
| 游戏界面编译、打包及加载 | 未测试 |
| 游戏内功能、控制回归、性能、人工验收 | 未测试 |

测试命令：`dotnet run --project terraria_mod/tests/<上述项目名> -c Release`。

编译命令：`dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj -c Release -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0 --no-restore`。BuildMod=false 关闭游戏打包/部署，仅编译仓库输出。

地形 25 组覆盖：精确维度/2076、全空气哨兵、平地、背景墙和装饰、平台优先、半砖/四向斜坡、虚化保留液体、开关门重采、四液体部分填充、未知液体、跨格偏移、四边界、未知先于/后于支撑、未核验家具及非法坡度、玩家/坐标异常、未加载/存储不足、读取异常、无回写/快照独立、流生命周期/原因节流、正式系统暂停换世界、格诊断及 60 次节流、脚底跨世界边界、非法帧/超窗口脚底。

这些测试执行正式扫描器和适配器代码，但 Tile 及引擎由合成替身提供；不能证明真实引擎时序、自动控制或游戏表现已通过。现有 T06 测试内置 20,000 次短循环，本次沿用，不能把其耗时作为真实游戏性能数据。

## 人工游戏验收（负责人执行）

1. 在 tModLoader 开发模组界面编译并重新加载 TerrariaRLBridge，记录实际警告/错误数与加载结果。进入单人测试世界，先用无其他内容模组的固定配装。由负责人选择/搭建场景，本次程序不自动改变方块或存档。
2. 查看 `tModLoader-Logs/client.log` 的 `[P02-T07-TERRAIN]` 与 `[P02-T07-TERRAIN-CELL]`。同一采样的 session/seq/tick 应与 T02～T06 一致。正常首样本、每60次及既有诊断变化才记录；正常静止不逐 Tick 输出数组。
3. 主日志始终诊断 [6,8]；CELL 日志在 column=8 的 row=7…16 轮换（按 seq/60），稳定场景等待约600次逻辑更新即可看全。每行含网格索引、世界方块坐标、known/solid/platform及四液体值。将待验方块放在玩家中心列，按 `row=目标y−center_tile_y+6` 定位；也可把玩家移到目标上方使其落入轮换区。无需 UI。公开 `DescribeCell(row,column)` 可由后续调试工具查询任意格，本批未添加命令/图形界面。
4. 空气与平地：找无前景阻挡的窗口，背景墙可保留。已知空气 known=True、solid/platform=False。中心列从脚底到窗口底均空气时 found=False、known=True、drop=272；立于整砖上时 found=True、known=True，距离应接近0。若窗口含其他未支持方块，先用格诊断定位，不能把 terrain_valid=False 算作通过的有效地形样本。
5. 几何：依次比较整砖、半砖、四向斜坡；都 solid=True/platform=False（保守整格）。平台及平台台阶 platform=True/solid=False。用驱动器虚化同一砖后 solid/platform=False；恢复后重新出现，不需要重新进世界。闭门对应 solid=True，开门对应 False；普通植物/火把不阻挡。观察下一次节流日志体现新状态。
6. 液体：分别选择水、熔岩、蜂蜜、微光场景，把含液体格放入中心列诊断范围。四通道仅对应通道非零，满液体为1、部分液体为0至1。日志统计为非零格数量，不是液体体积；无需让玩家接触危险液体。若无法准备某类液体，明确记为未验收。
7. 跨格/方向：缓慢移动跨过16px边界，center_tile 相应增减，offset 从接近+8回到−8；`16*tile+8+offset` 应连续。只转朝向或移动镜头时，世界格方向保持不变。
8. 支撑三态：平地/平台应 found=True/known=True；足够深且本窗口全部已知的空列应 found=False/known=True/drop=272；窗口底越界或先遇未支持格应 found=False/known=False/drop=0。不得把272称为真实坑深。半砖/坡面距离按整格顶算，不要求等于真实接触点。
9. 世界边界：在安全且游戏可到达的左/右/上/下边界附近观察越界格 unknown、零值，世界内空气保持 known。正常越界本身不令 terrain_valid=False。原版移动限制可能让部分边界不可到达，不修改存档/角色坐标强行验收；该项记录“合成测试通过、游戏不可达/未测试”。
10. 暂停、退出及重进：暂停/菜单期间不持续发布新 S；退出后无旧世界观测，新世界 session增加、seq从1。恢复更新后使用新地形，旧门/砖/液体状态不残留。非法坐标、读取异常用自动故障注入证据验收，不在游戏内破坏世界制造故障。
11. 控制回归：NumPad1 左行、NumPad2 右行与切换、NumPad3 停止、恢复手动；聊天/背包/死亡保护、失焦、暂停及多人禁用。确认 T02～T06 输出仍正常。每项记录场景、session/seq、日志或截图依据及通过/失败/未测试。

结构示例（**非实测日志**）：

```text
[P02-T07-TERRAIN] session=1 seq=60 tick=... terrain_valid=True invalid_reason= center_tile=(50,50) center_offset=(0,0) solid=0 platform=0 known=289 liquid_cells_water_lava_honey_shimmer=0,0,0,0 center_support_drop=272 found=False known=True cell=[6,8] tile=(50,50) known=True solid=False platform=False liquid=(0,0,0,0)
[P02-T07-TERRAIN-CELL] session=1 seq=60 cell=[8,8] tile=(50,52) known=True solid=False platform=False liquid=(0,0,0,0)
```

通过标准：八字段的形状、方位、分类、四液体顺序、支撑三态与上述规则一致；无陈旧跨世界样本、无输入/世界写入、无控制回归；所有必须场景有真实证据。失败或无法验证的项目明确保留，不自动标记整批验收通过。

## 已知限制与停止点

- 桌子/工作台等 solidTop 家具、活板门、高门、其他 frameImportant 特殊块、模组方块及未列入适配的非实心装饰（包括树等）未支持；在活动状态下使该格 unknown、整组无效。实际复杂世界很可能因此频繁无效，这是保守的适配范围，不能用于宣称任意世界已有完整可训练观测。
- 本批不核验所有原版美术帧、所有模组对原版碰撞的改写；改变版本/内容模组需重新核验。斜坡和半砖距离是契约近似；平台向下穿越、液体伤害与路径可达性不由这些字段保证。
- 未执行长时间游戏性能测量、10,000 次真机连续采集、游戏加载及人工验收；未构造完整 V1。
- 负责人完成上述人工验收后，建议提交信息：`feat: 实现P02-T07局部地形只读观测`。Git 操作仍由负责人执行。本批停在待人工游戏验收，不进入第二批。

## 2026-11-08 补充：terrain_cell_unknown 原因定位

状态：**只读诊断已实现，待人工游戏验收**。本节补充第一轮验收后的定位工作，不把前文自动测试当作新诊断的游戏实测。

### 旧日志证据与结论边界

只读核对 `F:\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log`（检查时最后写入 2026-11-08 11:33:44）：

| 会话 | 地形日志条数 | terrain_valid | invalid_reason |
|---|---:|---|---|
| session=1 | 268 | 全部 False | 全部 terrain_cell_unknown |
| session=2 | 195 | 全部 False | 全部 terrain_cell_unknown |
| 总计 | 463 | 全部 False | 全部 terrain_cell_unknown |

首条 session=1/seq=1，中心 (2096,243)，known=256；末条 session=2/seq=9180，中心 (5862,1505)，known=237。这是节流后的463条日志，**不是总采样次数**。

旧日志仅含总数及中心/轮换格的模型分类，没有未知格原始类型、帧或详细失败路径，无法追溯具体方块。当前可确认：所有这些样本都遇到了内部分类不可用，不能据此断言是某种树、家具、平台或液体导致。未支持方块、非法帧/坡度和非法液体是需要新数据区分的候选原因。正常世界越界本身不会生成 terrain_cell_unknown。

### 本次变更（保留任务开始时未提交的第一批代码）

- `TerrainObservationSource.cs`：仅在原分类分支附带失败名称；同一次读取附带 TileType、HasTile、IsActuated、TileFrameX/Y、Slope、LiquidType、LiquidAmount。额外原始属性读取独立 try/catch，失败只丢失原始诊断，不改变已计算的模型分类；不重试、不写 Tile。
- `TerrainObservation.cs`：TerrainCell 追加非模型诊断；结果追加 UnknownCells。逐格记录未知位置/原因；输出按原因和类型分组的有界摘要及轮换代表格。八字段内容、维度、默认值、有效性及支撑扫描保持原样。
- `PlayerObservationSystem.cs`：在原有 `stream.Publish` 返回的日志门内输出 `[P02-T07-TERRAIN-UNKNOWN]`，复用 session/seq/tick。
- `TerrainObservation.Tests/Program.cs`：增加6组自动测试，含先失败后通过的真实系统日志回归。
- 本文档：补充日志核对结果、原因词典、限频规则和人工验证方法。

没有扩大分类白名单；没有改动 Stream 的节流条件、Phase 01 控制代码、观察契约、工程文件、存档或安装目录。本次保留所请求的诊断功能，不删除为临时探针。

### 详细原因词典

| reason | 解释 |
|---|---|
| unsupported_tile_type | 当前活动方块类型超出原版 TileID.Count 适配范围 |
| unsupported_tile | 类型在原版范围，但落入原有未支持几何分支（如未适配家具/特殊帧类型）；并非判断其安全 |
| invalid_frame | 门/平台帧为负或不满足原有18像素对齐检查 |
| invalid_slope | 原有坡度范围校验未通过 |
| unexpected_collision_flags | 已识别门/装饰类型的运行时 solid/solidTop 标志不符合原分类要求 |
| invalid_liquid_type | 非零液体量，但类型不在0～3 |
| invalid_liquid_amount | 量值不在0～255（纯数据源保护；真实 Tile.LiquidAmount 为 byte） |
| out_of_bounds | 正常窗口越界，未访问 Tile；不会单独使组失效 |
| read_exception:异常类型 | 读取该格或分类表抛出异常；整组无效，保留其他格 |
| unsupported_geometry | 无原始细分原因的数据源返回 GeometryKnown=false；正式 Tile 源有更具体的原因 |

几何失败与液体失败同时存在时使用 `+` 连接两者。几何内部沿用原判断先后顺序，报告首先命中的失败，不为了诊断继续执行本来未走到的分类分支。整组 `invalid_reason` 仍使用原来的 terrain_cell_unknown / terrain_cell_read_failed 等，没有用细分原因替换它或改变日志触发条件。

越界/读取异常的原始属性显示 `unavailable`，不是全零。额外诊断属性读取失败也会显示 unavailable，但保留已经得到的分类原因；不伪造原始值。

### 限频、数量与定位方式

- 所有诊断都来自本次快照，不在输出时重读世界。
- 仍只在首样本、每60次正常采样（对应正常逻辑 Tick）或**已有**原因/状态变化时输出。未知类型/位置/数量变化不新增日志触发源。
- 每次最多5条 UNKNOWN 日志：1条总数 + 最多4个“原因+TileType”分组，每组1个代表格。汇总给出 unknown_total、out_of_bounds、internal_unknown、reason_type_groups、shown_groups；代表格给出 group_count、网格索引、世界方块坐标及全部要求的原始属性。
- 按 seq/60 轮换分组及组内格子；不倾倒289格。复杂场景的全部组需要多次节流输出才能看全，组内全部位置可能等待更久；UnknownCells 保留本次全部未知格供代码诊断，不是模型字段。相同组随采样变动时，分页也按当前结果重新计算。
- 既有状态若高频变化，原有日志门可能高频打开；本补充没有引入新的高频触发器，不能把既有“原因变化即记录”描述成绝对每秒硬限额。

以下为**合成格式示例，不是真实世界定位结论**：

```text
[P02-T07-TERRAIN-UNKNOWN] session=1 seq=1 tick=1 unknown_total=1 out_of_bounds=0 internal_unknown=1 reason_type_groups=1 shown_groups=1
[P02-T07-TERRAIN-UNKNOWN] session=1 seq=1 tick=1 reason=unsupported_tile group_count=1 cell=[7,8] tile=(50,51) TileType=21 HasTile=True IsActuated=False TileFrameX=0 TileFrameY=0 Slope=0 LiquidType=0 LiquidAmount=0
```

### 自动验证与人工步骤

诊断测试先于修改执行：`dotnet run --project terraria_mod/tests/TerrainObservation.Tests -c Release`，原25组通过，新增“unknown diagnostics identify unsupported tile in production log”断言失败（退出码1，找不到带TileType和位置的UNKNOWN日志）。添加诊断后同一命令31/31组通过。

新增6组覆盖：正式系统能定位未支持类型；原始属性与未支持/帧/坡度/液体/越界/读取异常的区别；八字段逐元素对照及世界/输入无回写，格式化不重读世界；289未知格分为17类型时每次至多5条且轮换覆盖所有类型；正式系统连续120次更新时仅seq=1/60/120输出（每次汇总+一个代表，共6条），类型变化不额外触发、旧原因变化仍能输出；几何/液体同时失败及零液体量、虚化语义保持不变。

负责人下一轮验收：

1. 从 tModLoader 开发模组界面重新编译并加载本次源码，记录编译/加载结果。进入此前出现问题的世界，保留相同位置与配装，先静止观察至少120次逻辑更新；若汇总 groups>4，延长到各组均被轮换输出。
2. 对齐主日志与UNKNOWN日志的 session/seq/tick。抄录每组 reason、TileType、group_count，以及代表格 cell/tile 坐标和原始字段。根据这些**新**日志判定具体类型/帧/液体问题；未经核验不修改分类。
3. 稍作移动重复采样，确认代表格坐标随窗口变化；相同未知类型变化不导致逐 Tick 输出。正常世界边界若可到达，应显示 out_of_bounds 和 unavailable，不假装实际读取了边缘 Tile。
4. 暂停、退出、重进，确认没有陈旧诊断和持续刷屏。无需在游戏内制造非法帧/读异常，这些路径使用自动测试证据。
5. 通过标准：此前模糊的 terrain_cell_unknown 现在有可定位的内部未知分组和原始值；八字段及原有分类不因诊断而变化；正常稳定状态保持限频。**terrain_valid 仍为 False 是允许且预期的**，本补充只定位，不放宽分类。

本次尚未启动游戏、重新加载模组或取得含新前缀的真实日志。真实世界的具体罪因仍待以上人工采样；不会将合成 TileType=21 的测试误写为两世界的真实根因。状态保留“待人工游戏验收”，不进入第二批，不 Commit/Push。

本次补充最终自动检查：

| 项目 | 结果 |
|---|---|
| T07 地形（含新增诊断6组） | 31/31通过 |
| T02 玩家 | 14/14通过 |
| T03 NPC | 15/15通过 |
| T04 瞄准/武器 | 25/25通过 |
| T05 钩爪 | 15/15通过 |
| T06 移动 | 33/33通过 |
| 自动测试合计 | 133/133通过；全部为合成测试 |
| 真实程序集源码编译 | 0警告、0错误 |
| git diff --check | 通过 |
| 新诊断游戏界面编译/加载、实际输出、人工验收 | 未测试 |

回归命令为 `dotnet run --project terraria_mod/tests/<项目名> -c Release --no-restore`；真实编译命令与前文一致（BuildMod=false，无部署）。本机程序集版本仍为2026.09.3.1，SHA256与前文一致。契约、Phase 01主类/控制器、本地化差异为空。建议人工验收后提交信息：`fix: 补充地形未知格只读原因诊断`，本次未执行提交。
