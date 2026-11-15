# P02-T07 第二批修订：固定训练场最小环境观测

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

日期：2026-11-09。状态：**已实现，自动测试及源码编译通过，待项目负责人游戏内人工验收**。

## 范围与实现

以本次任务指令收窄 Observation V1 第 4.4 节的危险适配范围；不修改契约字段、形状或顺序。沿用已验收第一批地形实现，其两个源码文件无改动。仅增加以下三个字段，共 579 标量：

1. `environment_contact_hazard`：bool[17,17]。
2. `environment_hazard_known`：bool[17,17]。
3. `environment_breath_ratio`：float32。

空气（HasTile=false）、土块（TileID.Dirt=0）、石块（Stone=1）、普通木平台（Platforms=19，frameY=0、frameX非负且18像素对齐）返回 known=true、hazard=false。土石半砖、合法斜坡和已支持方块的虚化不改变安全分类；坡度超出0～4拒绝。其他平台样式、类型或非法帧返回未知。未知类型即使虚化也不会冒充安全空气。背景墙和无前景块时残留的 TileType 不作为接触危险。

未核验尖刺、荆棘、仙人掌、陨石、狱石、家具、机关、模组方块等；这些均保持 known=false、hazard=false，内部未知使环境组无效。因此本批没有任何 hazard=true 的适配，false 只有配合 known 才能解释为已知安全。

呼吸只读取 `Player.breath/breathMax`，要求玩家存在且 active、两值有限、最大值大于0、当前值在[0,max]内。非法值使环境组无效且 ratio=0，不裁剪；合法网格保留供诊断。死亡/幽灵不替换实际呼吸值，不预测或控制溺水。官方字段语义参考 [Player API](https://docs.tmodloader.net/docs/stable/class_player.html)。

环境独立读取同一 S 回调内的 Tile 网格，锚点仍为 floor(Center/16)，左上(tx−8,ty−6)，中心[6,8]，X向右、Y向下。采用独立读取以保留第一批实现且避免几何/液体读取失败传染环境分类；没有把 terrain_known 当环境有效性。世界内部读取失败/未知使环境组无效，但保留其他格；越界不访问、不clamp，格known=false，不单独使组无效。源没有跨帧缓存。玩家缺失、坐标非法、世界未加载时生成新的零值无效结果。

原四通道液体观测保持不变，环境源不读取液体，也不新增液体危险分类。已知空气中的熔岩仍由地形液体通道表达，contact_hazard=false不代表液体安全。

## 文件变更

| 文件（仓库相对路径） | 变更 |
|---|---|
| `terraria_mod/TerrariaRLBridge/Observation/EnvironmentObservation.cs` | 新增三字段、纯映射、独立有效性、快照诊断 |
| `terraria_mod/TerrariaRLBridge/Observation/EnvironmentObservationSource.cs` | 新增玩家/Tile只读适配与安全白名单 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationSystem.cs` | 同一回调采样，增加环境摘要/轮换格诊断 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationStream.cs` | 快照附带环境组，环境无效原因变化参与既有日志门 |
| `terraria_mod/tests/EnvironmentObservation.Tests/Program.cs` | 新增18组自动测试 |
| `terraria_mod/tests/EnvironmentObservation.Tests/EnvironmentObservation.Tests.csproj` | 复用.NET 8控制台与现有共享替身，无新增依赖 |
| `terraria_mod/tests/TargetObservation.Tests/GameStubs.cs` | 增加breath/breathMax替身字段 |
| `terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj` | 链接新增纯数据类型，保持流测试可编译 |
| 本文档 | 交付证据与人工验收步骤 |

无删除。开始时 main 工作区干净。Phase 01 主类/控制器、契约、第一批地形源码、模组工程/构建配置、本地化、存档、Junction、安装配置无改动。不构造完整V1向量、投射物、TCP、Python接口或训练功能。

## API 核验依据

本机.NET SDK 8.0.427。实际引用 `F:\Steam\steamapps\common\tModLoader\tModLoader.dll`，产品版本 `1.4.4.9+2026.09.3.1`，SHA256 `BF2CA4D53512D064FAE664170A0D21ECC5E2ED51B5E917D871EC78CC449263E9`，与第一批记录一致。

使用已有 Mono.Cecil 工具只读核验元数据/IL，不调用游戏伤害函数、不安装依赖：

- Player.breath、breathMax均为public Int32；运行源直接读这两值。
- Collision.CanTileHurt 使用 TouchDamageBleeding、Suffocate、TouchDamageImmediate、TouchDamageHot 等表；读取其静态初始化IL和嵌入常量数组，0、1、19不在这些危险集合中。此处仅核验白名单安全性，未实现这些危险表的通用适配。
- 本机集合：Suffocate为53/112/116/123/224/234；Hot为37/58/76/684/230；Bleeding为48/232；Immediate初始化的类型为32/69/80/352/655/48/232/484。映射仍只允许0、1、19，绝不把“未在危险表中”推广为其他类型安全。
- Item.SetDefaults1的普通木平台物品分支设置createTile=19。平台帧支持有意限制为普通样式和第一批帧对齐规则，不声明核验所有样式。
- 官方参考：[Tile API](https://docs.tmodloader.net/docs/stable/struct_tile.html)、[TileID API](https://docs.tmodloader.net/docs/stable/class_tile_i_d.html)、[TileID.Sets API](https://docs.tmodloader.net/docs/stable/class_tile_i_d_1_1_sets.html)。在线stable会滚动，当前编译兼容性以本机程序集为准。

核验临时文件位于已忽略的 `.ai-scratch/t07/`。安全映射只面向本机已核验原版规则；改变游戏版本或使用会重写原版方块行为的内容模组需重新核验，不承诺通用模组兼容。

## 实际测试结果

| 检查 | 结果 |
|---|---|
| EnvironmentObservation.Tests（本批） | 18/18通过 |
| PlayerObservation.Tests（T02） | 14/14通过 |
| TargetObservation.Tests（T03） | 15/15通过 |
| AimWeaponObservation.Tests（T04） | 25/25通过 |
| HookObservation.Tests（T05） | 15/15通过 |
| MovementObservation.Tests（T06） | 33/33通过 |
| TerrainObservation.Tests（T07第一批） | 31/31通过 |
| 合计 | 151/151组通过，均为合成输入/替身测试 |
| 引用真实程序集的源码编译 | 通过，0警告、0错误；BuildMod=false，未部署 |
| git diff --check | 通过 |
| tModLoader开发界面编译/加载 | 未测试 |
| 游戏内运行、控制回归、人工验收 | 未测试 |
| 真机连续采样及性能 | 未测试 |

自动测试覆盖字段名称/顺序/579维、安全与未知方块、虚化、平台帧、正常/耗尽/恢复/死亡呼吸、非法范围及非有限输入、跨格和朝向、四边界、地形与环境有效性双向独立、液体原值保留、读取异常及恢复、新旧快照隔离、世界/玩家/输入无回写、真实系统采样节流、暂停/世界切换/多人门禁。异常呼吸和危险环境均使用合成输入，不要求人工寻找场景。

复现：`dotnet run --project terraria_mod/tests/<项目名> -c Release`。真实源码编译：`dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj -c Release -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0 --no-restore`。

## 本批人工验收（只需固定训练场、正常呼吸）

1. 负责人从tModLoader开发模组界面编译并加载。使用既定装备和固定训练场，保持正常呼吸。无需寻找或搭建任何危险、溺水场景。
2. 查看client.log中的 `[P02-T07-ENVIRONMENT]`、`[P02-T07-ENVIRONMENT-CELL]`。与地形日志对齐session/seq/tick；环境摘要应为正常呼吸ratio=1，raw_breath与最大值一致。窗口只有空气/土/石/普通木平台且均在世界内时，known=289、hazard=0、environment_valid=True。
3. 在训练场内少量移动，让土/石/木平台进入中心列轮换格；对照环境和地形CELL日志中的同一cell/tile坐标。已支持方块应known=True、hazard=False。慢速跨格或转向时方位保持与地形一致。CELL每次轮换row=7…16，稳定观察约600次更新可看全中心列。
4. 若出现environment_valid=False，查看 `[P02-T07-ENVIRONMENT-UNKNOWN]` 中位置、TileType及reason。每次最多一条代表格，按seq/60轮换；未支持类型是本批范围限制，不能把该样本当作全有效安全场景。无需为了验收专门寻找未知危险块。
5. 暂停、退出/重进确认旧样本不沿用；在固定训练场确认NumPad1/2/3左右、停止及恢复手动正常。记录实际日志/截图和通过、失败或未测试状态，不使用自动测试代替游戏结果。

日志复用首样本/每60次/原因变化门；环境未知位置变化不会新增日志触发源。诊断数组不进入模型。每次最多环境摘要、轮换格、内部未知代表格各一条。

## 限制与停止点

未知危险环境、其他平台样式及模组行为不在本批人工验收范围。本次独立扫描增加一次最多289格读取，未做真机性能结论。当前快照仍不是完整可训练Observation V1。

完成代码和自动验证后停止，等待负责人游戏内人工验收；未Commit、Push或Tag。人工验收后可采用提交说明：`feat: 实现固定训练场最小环境观测`。不进入后续批次或阶段。
