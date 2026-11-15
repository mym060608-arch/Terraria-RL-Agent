# P02-T02 玩家基础观测交付与人工验收单

> **P02-T08 历史状态注记（2026-11-15）**：下文“本次/本轮”“未测试”“等待验收”、测试数量及停止点均属于各批交付当时的记录，验收步骤和预期日志不等于实测结果。当前汇总与原始游戏日志核验见 [Phase 02 正式验收报告](phase-02-acceptance.md)；保留已有负责人确认及证据边界，不将旧计划或局部测试改写为全场景通过。负责人于 2026-11-15 确认阶段人工验收通过，见正式报告 E4；未核验场景仍保留，Observation V1 冻结与封存仍待批准。

- 日期：2026-11-04。
- 基线：`main` / `86d74aa`；开始时工作区干净。
- 状态：已实现；命令行 C# 编译及纯数据自动化测试通过；游戏内编译、运行与人工验收未测试。
- 范围依据：[正式任务卡](phase-02-task-card-updated.md)、[Observation V1 契约](phase-02-observation-contract.md) 第 3、4.1、7、11 节，以及负责人本次执行授权。旧提案状态文字保留，未更改已确认的 38 字段/2749 维设计。

## 文件与实现

全部为新增文件，无修改或删除既有文件：

| 文件 | 职责 |
|---|---|
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservation.cs` | 不可变值类型输入、五字段结果、玩家组有效性与纯映射 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationStream.cs` | 当前玩家快照、会话/序号、清理、调试限频 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationSystem.cs` | 独立 ModSystem，只读采样、生命周期和日志 |
| `terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj` | net8.0 控制台测试；直接链接正式映射和快照源码，无第三方包 |
| `terraria_mod/tests/PlayerObservation.Tests/Program.cs` | 14 组自动化测试；失败以非零退出码结束 |
| `docs/phase-02-t02-player-observation.md` | 本任务证据、限制与待执行验收步骤 |

测试项目在模组目录之外，避免测试入口被模组编译/打包。未修改工程配置、依赖、安装文件、Junction、存档或本地化文件。

### 字段映射

| 契约字段 | C# 结果成员 | 读取来源及规则 |
|---|---|---|
| `player_velocity` | `VelocityX`, `VelocityY` | `Player.velocity`，px/逻辑 Tick，X 右 Y 下；死亡仍保留实际速度 |
| `player_health_ratio` | `HealthRatio` | `statLife/statLifeMax2`；分母 >0，原始生命在 [0,max]；死亡强制比例 0 |
| `player_dead` | `Dead` | `Player.dead` |
| `player_facing` | `Facing`（sbyte） | `Player.direction`，仅 ±1 合法 |
| `player_gravity_direction` | `GravityDirection`（sbyte） | `Player.gravDir`，仅 ±1 合法；反重力可以记录，不代表配置匹配或可训练 |

玩家存在且 active 才读取。缺失、不活跃、非有限向量、非法生命/方向/重力使玩家组无效，五字段全零/false，原因单独保存；不裁剪异常原值冒充有效。负生命即使发生在死亡状态也按契约原始范围规则拒绝，原始死亡标志仍在诊断日志中。游戏中是否出现这种边界需实测。

`Player.Center` 仅为元数据；有限性也参与该模块校验。`PlayerObservationResult.Valid` 只表示玩家组有效，不是九组 `validity` 或 `sample_usable`。此步骤不生成完整 V1、模型向量或归一化结果。速度超过 ±32 仍原样保存，模型裁剪留到后续适配层。

`PostUpdateEverything` 每次允许的单人逻辑更新读取并发布新值类型快照。死亡、幽灵、失焦和 UI 占用不直接阻止物理状态记录；不借用控制器的 `CanControl()`。暂停、菜单、多人及专用服务器不发布；公开 `Latest` 在这些状态返回 null。世界加载增加内存会话号并清空快照/序号；卸载、ClearWorld、模组卸载清空观测状态。会话号仅在本次模组实例生命周期内有意义，不是存档 ID。`game_tick` 按本机 uint API 原样读取，允许回绕；样本序号只随发布增长。

读取异常产生本次无效结果，替换旧值；调试记录异常类型，不每 Tick 输出堆栈。日志使用 invariant culture，首样本、每 60 次采样或无效原因变化时输出到 tModLoader 日志，不往聊天刷屏。五字段、中心元数据、原始生命/方向/重力/速度与采样标识可对照。短于日志间隔的瞬时受伤、跳跃或死亡可能未被日志捕获；应重复动作或保持场景，不把缺失日志当作事件不存在。

合成格式示例（对应自动测试静止输入；**不是游戏实测日志**）：

```text
[P02-T02] session=1 seq=1 tick=100 player_valid=True reason= player_velocity=(0,0) player_health_ratio=0.75 player_dead=False player_facing=1 player_gravity_direction=1 player_center_world=(120,240) raw_velocity=(0,0) raw_life=75/100 raw_dead=False raw_facing=1 raw_gravity=1
```

## 验证证据

实际环境：.NET SDK `8.0.427`；本机 `tModLoader.dll` 产品版本 `1.4.4.9+2026.09.3.1`。在线滚动文档只能作参考，本次编译使用本机安装引用。

| 检查 | 结果与界限 |
|---|---|
| 命令行模组 C# 编译 | 通过，0 警告、0 错误；生成仓库内 DLL；关闭 BuildMod 打包后处理，不写游戏 Mods 目录 |
| 自动化 | 14/14 组通过；合成数据，不加载 Terraria，不证明真实游戏时序 |
| 静态范围检查 | Phase 01 两个源文件及正式任务卡、契约相对基线无差异；无新增控制输入写入；新增文件空白检查通过 |
| 游戏内 Build & Reload | 未测试；未检测到游戏进程，本会话无游戏 UI 控制工具 |
| 游戏内场景/控制回归、人工验收 | 未测试，待负责人执行下节 |
| 10,000 次稳定性及性能 | 未执行；本次限 T02，完整稳定性/性能留在 T07 |

从仓库根目录复现：

```powershell
dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj --no-restore -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0
dotnet run --project terraria_mod/tests/PlayerObservation.Tests/PlayerObservation.Tests.csproj
git diff --check
git diff --exit-code 86d74aa -- terraria_mod/TerrariaRLBridge/TerrariaRLBridge.cs terraria_mod/TerrariaRLBridge/Players/RLControlPlayer.cs docs/phase-02-observation-contract.md docs/phase-02-task-card-updated.md
```

自动化覆盖：静止/比例；左右与跳落速度；超归一化边界的原始速度；生命零/满/受伤；死亡；反重力；玩家缺失；非法生命；非法朝向/重力；NaN/Infinity；输入不回写；暂停/会话切换/tick 回绕；失败替换旧样本与恢复；60 次限频和原因切换。它们直接运行正式纯数据源码，不模拟或调用游戏控制器。

API 依据：[ModSystem](https://docs.tmodloader.net/docs/stable/class_mod_system.html)、[Player](https://docs.tmodloader.net/docs/stable/class_player.html)。同时读取了本机 `tModLoader.xml`：PostUpdateEverything 是更新末尾 hook；GameUpdateCount 暂停期间也可增长，因此使用独立样本序号。真实暂停/生命周期时序仍须游戏验证。

## 人工验收步骤（全部待执行）

1. 启动当前 tModLoader，在开发模组界面对 TerrariaRLBridge 执行 **Build & Reload**；保存成功/失败提示，检查自动生成本地化差异。成功后进入既有单人测试人物/世界，不需要修改配装或存档文件。
2. 查看安装目录 `tModLoader-Logs/client.log`，筛选 `[P02-T02]`。可用下面的只读命令实时观察；保留各场景对应日志和必要截图/录屏，填实际结果。

   ```powershell
   Get-Content 'F:\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log' -Tail 100 -Wait | Select-String '\[P02-T02\]'
   ```

3. 依次执行场景表；每个稳定状态维持至少约两秒，跳跃可重复。观察日志原值、字段值、有效性、session/seq/tick；不要把日志输出次数当成采样次数。

| 场景 | 预期核对 | 实际结果 |
|---|---|---|
| 静止平地 | velocity 约 (0,0)，比例与 HUD/原生命对应，dead=false，正常 gravity=1 | 待测 |
| 左右移动 | vx 左负右正；facing 随实际玩家方向为 -1/+1；速度单位不随 FPS 转换 | 待测 |
| 跳跃/下落 | vy 上升负、下落正；与 raw_velocity 相同 | 待测 |
| 普通受伤与恢复 | 比例=raw_life 的两整数之比；有效值保持 [0,1] | 待测 |
| 死亡及复活 | 死亡有效样本 dead=true、ratio=0，速度仍实际读取；复活后新序号/新生命，不沿用死前值 | 待测 |
| 暂停/恢复 | 确认真的暂停（非仅打开非暂停菜单）；暂停无新日志/样本，恢复 seq 接续，tick 可以跳变 | 待测 |
| 失焦、背包、聊天 | 若游戏仍更新可继续记录物理状态；若实际暂停则停止；不冒充可训练状态 | 待测 |
| 退回菜单/重新入世界 | 菜单无采样，新世界 session 改变、seq 从 1 开始，无旧世界值 | 待测 |
| 多人 | 不产生本模块观测，Phase 01 自动控制仍禁用 | 待测 |

4. 回归 Phase 01：NumPad1 向左、NumPad2 向右，左右切换；NumPad3 停止并恢复手动；停止与方向键同时触发时停止优先。分别检查聊天、背包、死亡、失焦、暂停、世界切换和多人禁用保护。日志模块不应改变移动、跳跃、攻击或手动输入表现。
5. 记录异常、实际环境、游戏编译结果及上述场景结果，由负责人决定 P02-T02 是否通过。游戏时序和控制回归未经实际验证，当前不得标记最终验收通过。

## 交付边界与 Git 建议

未进入 P02-T03～T08，未实现 NPC、武器、钩爪、移动能力、地形、完整聚合、TCP 或训练。未执行 Git 写操作。人工验收后可由负责人通过 GitHub Desktop 提交，建议：`feat: 实现P02-T02玩家只读基础观测与测试`。本次完成后停止等待审核。
