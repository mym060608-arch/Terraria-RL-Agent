# P03-T04：面向泛化的观测架构审查与分批修订建议

> **实施状态更新（2026-11-16，后续授权）**：负责人已授权一次性实施 A/B/C/D 四批代码改造与 E 批训练接入准备。
> 本文件保留审查时的原始判断与计划；实际实施范围、版本号、测试结果与已知限制见
> [P03-T04 统一交付报告](phase-03-t04-generalization.md) 与 [Observation V2 契约](phase-03-t04-observation-v2-contract.md)。
> 实施已完成并全部自动测试通过；游戏内人工验收尚未执行，并未 Commit / Push / Tag，也未启动 PPO 训练。

日期：2026-11-16。状态：**审查与方案已完成，以下架构修改均待负责人批准，尚未实施。**

本轮以最新任务要求为准：先审查，等待确认实施范围。没有改变现有有效性语义、观测契约、动作控制或奖励算法，没有训练或 Commit / Push。此前已授权加入的签名诊断留在工作区，见第 10 节；它不是本方案的实现，也没有解除当前游戏阻塞。

## 1. 建议结论

1. **固定装备签名应退出泛化任务的通用样本有效性条件。** 将其定位为实验配置指纹和旧固定配装实验的可选约束。真实状态可信与“等于某个历史配置”是不同判断。
2. **保留并细化独立有效性；由任务决定必要信息。** 九组已有独立掩码，但汇总和消费规则将它们重新绑定成了全有或全无。掩码应允许可信的局部未知，不能洗白采集错误。
3. **2755 维不够支撑目标中的完整泛化。** 现有动态移动参数有价值，但武器能力、Buff 效果、终态和奖励任务状态存在缺口。必要时升级契约，不能仅把哈希检查删掉就宣称可训练。
4. **优先批准批次 A：有明确版本的移动奖励验收准入规则。** 在同次原始采样中证明仅有固定签名不匹配、其余必要检查仍成立，允许验证移动奖励；旧 V1 的 sample_usable、字段与含义保留。A 是有边界的过渡，不是最终泛化架构。
5. **批次 B/C 才实现普遍的部分观测与动态能力。** 新 Observation V2 与现有 TCP 动作协议 V2 必须明确区分，避免名称相同被误当兼容。

不建议：直接注释 `EquipmentSignature` 比较、强制 `sample_usable=true`、只在 Python 根据一条错误字符串豁免整个样本，或继续换一个哈希来代表“支持泛化”。

## 2. 实际代码依赖与证据

基线：`main / 1025bcda3f032f954e968714ecd06bcfcca1c389`。工作区已有未提交 T04 奖励实现和后续签名诊断。本审查依据工作区代码，不能把这些变更当成已经人工验收的 main 功能。

```mermaid
flowchart TD
    G[游戏主线程同次状态] --> C[九组 Source / Mapper]
    C --> S[PlayerObservationStream 原始采样]
    S --> V[ObservationV1Assembler]
    V --> M[LatestV1 / SnapshotMailbox]
    M --> T[TCP V1 序列化与 Python 严格解码]
    T --> E[TerrariaEnv 身份 / 新鲜性 / sample_usable]
    E --> R[MovementReward 实际横坐标进度]
    A[本地授权 / 焦点 / 急停 / 生命周期] --> Q[RemoteActions + RLControlPlayer]
    Q --> E
    E -->|TCP V2 动作| Q
```

| 位置 | 已核对的行为 | 设计影响 |
|---|---|---|
| `Observation/AimWeaponSource.cs` | 每次采样计算完整装备状态串 SHA256；profile 按持有武器选择 | 哈希变化可以来自正常动态状态，不能自动归类为数据损坏 |
| `Observation/AimWeaponObservation.cs` / `Map` | 类型/前缀、签名、基础计时、模板串行校验；仅匹配后检查负计时 | **首个失配原因会遮住后续失败**；不能看到 equipment_signature_mismatch 就推断其余武器数据正确 |
| `Observation/MovementObservationSource.cs` | 读取实际跑速上限、加速度、跳跃参数及部分能力；某些 unsupported_sources 只在诊断中出现 | “移动组 valid”不等于已完整表达所有能力；不能删除签名后继续假定模型看到全部状态 |
| `Observation/ObservationV1.cs` / `Assemble` | 九组单独校验；无效组不调用 WriteGroup，向量对应段保持全零；all + matches + alive/input/lifecycle 汇总 sample_usable | 已有独立数据结构，但最终准入过严，且部分可信数据未保留到模型 |
| 同文件 `HasCaptureFault` | 通过原因字符串中的 failed/invalid 等片段判断故障，并补查地形/环境逐格异常 | 过渡规则不可忽略 capture_fault；长期应使用结构化故障分类，不能依靠英文字符串猜语义 |
| `TerrainObservation.cs` / `EnvironmentObservation.cs` | 内部未知格使整组失效；正常窗口越界使用逐格掩码 | 原始组内可能还有已知格，但 V1 组装丢弃整组；仅解除 sample_usable 门禁不能恢复这些信息 |
| `Transport/BridgeProtocol.cs` | 固定 schema、2755 维，传输全部掩码及全局 usable；不可用样本仍可传输 | 传输能力与任务可用性可分离；无需把不可用样本伪装为可用 |
| `rl_agent/tcp_client.py` / `decode_snapshot` | 严格长度、类型、有限值、字段序校验；usable=true 必须全组有效且 profile_matches | 只修改 C# usable 规则会被 Python 拒绝；契约语义必须成套更新 |
| `rl_agent/terraria_env.py` | 拒绝 unusable/capture_fault；死亡中断；先 completed 再观测屏障，非原子动作/观测配对 | 准入集中在环境；死亡终态与精确时序还需独立设计 |
| `rl_agent/movement_reward.py` | 使用相邻有效样本 player_center_world.x，首次目标进度奖励，累计最多 1 | 不需要武器哈希相等；但需要可信坐标、连续身份和目标历史状态 |
| `Players/RLControlPlayer.cs`、`Transport/RemoteActions.cs` | 本地授权、单人本地角色、焦点/UI、死亡/幽灵、主线程心跳、有限动作和超时取消 | 控制安全已经基本独立于装备哈希，必须保留；**safe 不表示前方无危险** |

`profile_matches` 也不是单纯哈希匹配：V1 将武器 profile 匹配、非空 profile_id、hook 有效和 movement 有效合并。不能把这个旧字段直接改名当“状态可信”。

## 3. 对当前签名阻塞的判断

已比对 `0b4b7cd`、引入当前配置的 `50684f4` 与本轮修改前源码，签名算法相同：

```text
equipment-v1|width|height|item.scale:R|GetAttackSpeed(item.DamageType):R|
armor 各槽 type:prefix;|miscEquips 各槽 type:prefix;|buffType 各槽整数;
```

上述实际为一行 UTF-8 字符串，包含所有槽、空槽和顺序。头部数值采用 invariant/R 格式，Buff 用 invariant，装备整数沿用 StringBuilder.Append；本轮没有调整格式化规则。

| 输入 | 正常变化如何影响签名 |
|---|---|
| Buff | 新增、到期、类型变化、槽位压缩/顺序变化、槽数量变化均可能改变；剩余时间不参与 |
| width/height | 任意实际尺寸变化均参与，历史原值未知，不能仅凭外观判断 |
| item.scale / attack speed | 使用实际浮点值精确比较的效果，微小修正也会改变；不能由 useTime=20 推出它们相同 |
| armor / miscEquips | 所有数组元素参与，非仅负责人列出的功能饰品；type、prefix、槽位和数组长度都影响 |
| 持有武器 type/prefix、useTime/useAnimation | 不在此哈希中，另外校验；它们相同不足以证明哈希应相同 |

历史报告只有负责人提供的稳定哈希与配装摘要，未找到完整原始哈希输入；仓库备份 profile 也未提供这些输入。因此 **36394D… 与 E3BF51… 两个哈希不能定位具体字段，也不能据此认定 Buff 就是原因**。当前运行 DLL 是否等于仓库源码仍应通过负责人 Build & Reload 确认。

架构判断不依赖反推出该字段：即使两份数据都真实，只要正常 Buff 或槽状态变化就让移动奖励无法验收，说明固定实验一致性被用作了通用任务准入。这需要分离职责，而非绕过读取错误。

## 4. 建议的数据与准入语义

### 4.1 四类判断独立保存

| 判断 | 负责内容 | 不负责内容 |
|---|---|---|
| 传输完整性 `packet_valid` | schema、类型、长度、有限值、身份和响应关联 | 判断某装备是否属于旧实验 |
| 观测质量 `measurement_status` | 字段是否读到、是否可信、能力是否受支持、是否有覆盖缺口 | 直接决定全部任务都能或不能训练 |
| 任务准入 `task_eligible` | 当前任务的动作、奖励、终态及策略输入所需条件 | 授权远程控制或覆盖急停 |
| 控制许可 `control_allowed` | 本地授权、生命周期、焦点、心跳、动作范围和取消机制 | 承诺物理环境绝对安全 |

装备指纹另外记录为 `configuration_fingerprint`；旧实验可要求一致，泛化实验只记录变化。支持域变化可使任务不适用，但“哈希不同”本身不是数据错误。

建议一个纯 `ObservationEligibility` 模块提供 `Evaluate(snapshot, task_contract) -> decision + reason_codes`；采集侧保存事实，任务模块集中解释事实。实现可分层，避免 C#、TCP、Python 各写一套不一致的规则。

### 4.2 新质量结构

不要把现有 valid bool 直接扩成一串原因字符串。建议拆为：

- `read_status`：ok / missing / error，表示采集完整性。
- `support_status`：known / partial / unsupported，表示解释能力覆盖。
- `present`：实体/能力实际是否存在；“已确认没有”与“没读到”不同。
- `value_mask`：字段、槽或格级可用性；unknown 填约定中性值但 mask=0。
- `reason_codes`、`overflow`、时间/身份信息用于诊断和任务规则。

数值异常必须在采集或编码处显式标为 error，不输出 NaN/Infinity；TCP 中出现非有限值仍整包拒绝。可选组读取错误只有在能证明错误已隔离、与当前任务及控制无关时才允许屏蔽；核心采样/身份/组装结构错误不允许降级。第一批继续保守拒绝所有 capture_fault。

未知地形需要保留其他已知格；未知危险投射物还需表示“扫描不完整/威胁覆盖未知”，不能当作 present=false 或无危险。无敌帧、短暂无目标等正常状态也不应当作读失败。

### 4.3 什么应中断、什么可屏蔽

| 情况 | 建议处理 |
|---|---|
| 断线、超时、协议不兼容、跨世界/服务、错 action_id、损坏快照、核心坐标无效 | 中断，失败 step 不入轨迹 |
| 未授权、NumPad3、失焦/UI、暂停、取消或未完成动作 | 继续使用现有取消/异常路径；不将缺失结果包装为截断 |
| 已确认没有目标/钩爪/某能力 | 有效的 absent，present=false，正常继续 |
| 固定配置不匹配但测量正确 | 泛化任务正常状态；旧固定实验记录违约；按任务支持域评估，不直接丢回合 |
| 瞄准向量缺失，而任务只有水平移动 | 可屏蔽；必须单独确认 input_available，不能借此忽略失焦/UI |
| 武器能力未知，而本任务不使用武器 | 支持域明确时可屏蔽；若武器改变移动/生命等必要状态，其影响必须被对应动态字段捕获 |
| 可选观测组的孤立读取错误 | B 批及以后按明确错误隔离证据和任务规则处理；A 批不接受 |
| 非必要远处地形未知 | 保留已知区域与 mask，可继续；不整组清零、不默认为空气 |
| 任务要经过的区域缺乏必要碰撞/危险信息 | 部分观测训练是否允许承担此游戏风险必须由任务显式定义；保守任务拒绝相关动作/暂停采集，不宣称未知安全 |
| 必要移动效果、死亡状态或奖励坐标未知 | 不足以形成该任务 transition，中断或不启动该任务 |
| 有效观测达到采样步数上限 | truncated=True，使用真实末观测 |
| 目标成功/可信死亡事件 | 成功可 terminated=True；死亡须先完成 D 批终态契约，当前仍抛异常 |

掩码不保证可学习性：它告诉策略什么不知道，不能创造缺失信息。若任务长期依赖被屏蔽的能力，必须增加观测或缩小任务支持域，而非永久丢掉这一组。

## 5. P03-T04 最小可靠条件与优先解阻方案（批次 A）

### 5.1 数学上与操作上所需条件

奖励公式只需要同回合可信起点、相邻实际横坐标、方向/距离、最大历史进度；不需要装备 ID 或哈希相等。安全执行与有效实验还需要：

1. 同服务/世界/玩家身份，新鲜、有限、有效的玩家位置与生命/死亡状态；采样序号推进。
2. 同次采样的 alive、input_available、lifecycle_normal；独立于可选瞄准/武器组。当前 TCP 未传这些完整上下文，**不能只跳过 sample_usable 检查**。
3. 动作获准、完成、实际 ticks 一致，前后控制状态安全；取消、撤权不计分。
4. 已知支持的移动条件与可信速度/能力参数；未知移动来源的影响不靠签名推断。
5. 有限位移及间隔合理，异常整步拒绝；当前 256 px 阈值仅适用于已验收测试域，尚非通用高速移动阈值。
6. 人工选择安全平地进行这次有限验收；当前不新承诺自动避障，也不因哈希失配放行未知地形。

### 5.2 推荐的最小实施

新增独立版本的**元数据扩展** `task_eligibility_schema=movement-validation-1`（名称为提案），不是绕过校验的开关。它与 V1 快照同次生成、不可变发布，至少包含：

```text
context: alive, input_available, lifecycle_normal
measurement_fault: boolean（第一批任一采集错误均拒绝）
weapon_measurement_valid: boolean
profile_differences: 结构化差异集合
movement_reward_eligible: boolean
eligibility_reasons: 稳定原因码数组
```

只在以下条件全部成立时令新任务 eligible：

- 原核心身份、输入、安全上下文、数据检查通过；其余八组仍通过现有规则。
- 武器原始测量有效。必须额外检查全部相关数值及模板检查结果，**不能将现有首个 InvalidReason 当完整结论**；签名失配后负计时等仍需被发现。
- 旧 profile 正常匹配，或结构化差异**仅为 equipment_signature**；后续基本计时、类型、模板等检查确实通过。
- 不发生 capture_fault；移动支持条件满足本次验收范围。

V1 2755 维和旧 `sample_usable/profile_matches/validity` 原样保留：签名失配时 weapon mask 仍为 0、旧 sample_usable 仍为 false。新的移动验收环境显式选择 `movement-validation-1`，只按新任务契约使用状态；日志同时保存两套判断。默认 legacy 模式继续维持原规则。它不能把该数据标成“旧 V1 全量训练合格”。

传输可利用 T01 已允许忽略额外 JSON 元数据键的兼容规则，增加带独立版本的扩展，不重排旧字段。新客户端只有显式选择该任务时才要求并验证扩展；缺失、未知版本或不一致立即拒绝，不静默降级。扩展版本与相同服务/世界/seq 绑定，不能临时再读一份游戏状态。若实现审查发现不能保持旧快照语义，则改用新 schema/响应路径，不能偷换 `sample_usable` 含义。

**A 的退出标准**：在签名不一致、其余必要状态真实有效时完成游戏内前进/后退/惯性/往返/截断验收；错误数值、安全中断、身份变化仍拒绝。无需负责人改变配装或接受新哈希。不以本批结果宣称支持任意 Buff、装备、未知地形或正式 PPO。

这是保守的最小解阻批次，仍暂时保留其余八组要求。B 批必须进一步解除无关组依赖；不能将 A 当成永久架构。

## 6. Observation V2：动态能力与策略输入建议

建议保持原始采样和策略输入两个版本层次：C# `Observation V2` 提供真实值与质量，Python `policy_observation_version` 定义任务使用的空间、归一化和编码。每次实验的空间固定，不随当前装备增减维度；固定容量槽、掩码及 overflow 表达动态数量。

| 域 | V1 缺口 | V2 首选表达 |
|---|---|---|
| 玩家/运动 | 已有速度和 12 个能力字段，但无完整尺寸、接地/运动模式、逐种额外跳跃资源、重力/摩擦等效果；某些数值归一化后饱和 | 实际尺寸、运动模式、已核验有效参数、逐类能力存在/可用/资源及支持掩码；显式 unsupported_effects |
| 装备 | 模型没有装备结构，依赖外部固定 profile | 先表达影响转移/奖励的实际能力；type/prefix 指纹作为可追溯元数据。确需类别时用已定义类别编码和 unknown，不把 ItemID 大小当连续能力 |
| 武器 | 模型只有 animation/use_timer，类型、damage/速度等多在诊断中 | 类型/攻击模式、实际基础/有效计时、相关攻击能力、弹药可用、资源/范围支持掩码。采集只读，效果值定义和官方 API 逐项核验，不调用耗弹/随机攻击路径 |
| Buff | 无 Buff 类型、剩余时间或受影响效果 | 优先采集对任务相关的实际运动/防御/生命/攻击修正；需要时增加稳定类别及剩余时间、未知效果标记。相同效果不同来源可泛化，未知来源不能声称无影响 |
| 地形/危险 | 内部未知使整组丢失；危险白名单很窄 | 已知格原样保留，逐格几何/液体/危险掩码独立；unknown 和 read_error 分开；窗口外未知仍未知 |
| 敌人/投射物 | 单一目标、类型/攻击行为不足，固定槽有溢出 | 分阶段增加可解释的敌人类别/可见状态、多实体槽及 coverage/overflow；不读取未来 RNG 或计划 |
| 奖励任务状态 | x0、目标方向/距离、best_progress 只在 info，策略看不到 | 相对目标距离、方向、未裁剪的有符号当前位置进度 q、历史最大进度 b；D 可变时提供 D。保留实际坐标仅作奖励/诊断亦可 |
| 时序/终态 | 非原子采样，无关联 terminal event | action/episode/采样关联、有效终态事件、必要年龄/时间间隔；见 D 批 |

特别注意：仅给策略 clipped progress 不够，起点后方不同距离都会编码为 0；应提供有符号相对进度/目标距离。高水位奖励依赖历史 b，必须暴露或使用经验证的记忆策略；不能宣称现有 V1 对该奖励已经 Markov。更大向量也不自动使 Terraria 完全可观测。[Gymnasium 允许环境为部分或完全可观测](https://gymnasium.farama.org/api/env/)，本项目需诚实记录剩余不可观测因素。

可先使用扁平 `Box`；分组 `Dict` 能更清楚地隔离数值、局部网格和掩码。SB3 PPO 官方列出 Dict 观测支持，但这不代表当前安装依赖已验证兼容，也不意味着会自动处理掩码。[PPO 支持矩阵](https://stable-baselines3.readthedocs.io/en/master/modules/ppo.html)。模型输入结构及特征提取器在 C 批固定，不在审查期间安装框架。

## 7. 控制安全、奖励和轨迹一致性

### 7.1 控制安全与未知世界

保留本地 enable、单人本地角色、NumPad3、失焦/UI/暂停/死亡取消、身份校验、250ms 心跳、750ms 动作期限、1～30 ticks、EOF 撤权等原机制。采集有效性调整不能调用 Enable 或绕过 CanRemoteControl。

未知地形是观测不完备，不等于进程控制故障，也不等于允许无条件进入。任务契约需声明危险容忍策略：早期保守移动要求执行范围足够可信；以后如选择在部分未知环境学习，必须明确这是允许承担游戏内失败风险的任务，而不是声称掩码确保无伤。

未来若增加动作前检查，要将已知速度/尺寸、输入持续时间、惯性及覆盖不足纳入判断；停止输入无法立即消除惯性。未知范围过大时拒绝开始/中断收集比虚构“安全停止动作”更诚实。不要静默把策略动作替换为 stop 后仍记录原动作：这会破坏学习中的动作语义。Observation mask 与 action mask 是不同机制，PPO 适配与执行动作记录需另行验证。

### 7.2 一个 transition 的提交顺序

```text
校验前状态与任务准入
→ 校验控制许可并发送一个动作
→ 验证动作结果/身份/执行 ticks
→ 获取关联的新状态（未来包括可信 terminal event）
→ 验证后状态的任务质量、生命周期与时序
→ 计算 reward、terminated/truncated
→ 一次提交观测、奖励历史和有效步数
```

失败的 step 不改变奖励高水位或有效步数，不拼接跨故障/跨 reset 的位移。不相关字段被合法 mask 时可以正常提交；真正必要信息缺失时不提交。中断前已有有效 transition 可保留为有边界的前缀，但不能把故障前后拼成同一 rollout 或用未知末状态算 GAE。

保留当前有限进度奖励；泛化后位移异常阈值应按经验证的运动支持域和观测间隔配置，并诊断击退/传送等来源。不能直接用动作 ticks 乘跑速当相邻观测最大位移：目前两者时间范围不同。game_tick 也不等于实际物理执行步数。

### 7.3 成功、死亡、截断与故障

- 目标到达：在可信后状态下 terminated=True。
- 外部采集步数上限：有真实后状态时 truncated=True，保留价值自举所需末观测。若以后把期限定义为任务内有限时域，则期限属于终止，并应将剩余时间放入观测，不能混用。[Gymnasium 时间限制说明](https://gymnasium.farama.org/tutorials/gymnasium_basics/handling_time_limits/)。
- 死亡：长期应当是可信 terminal event，已知 player core + optional groups 的缺失掩码组成真实终态；不要求死亡时九组均满足存活判定。**当前缺少动作关联终态，仍沿用异常**。D 批要区分动作因死亡而部分执行与因 UI/断线取消，定义死亡优先于同时到达目标及相应奖励，不伪造 completed。
- 断线/取消/无效核心数据：保持故障路径，不用上一观测造 truncated=True。否则学习器可能对错误状态自举。

SB3 VecEnv 会自动 reset，并通过 `terminal_observation` 保留真实末观测，且其 step 接口与 Gymnasium 五元组不同。因此未来必须测试终态传递、软 reset、撤权后人工恢复和中断前缀，不可直接把当前异常循环接入 PPO。[SB3 VecEnv 文档](https://stable-baselines3.readthedocs.io/en/master/guide/vec_envs.html)。

## 8. 分批实施计划及修改范围

以下文件为计划；尚未创建的模块以“新增”标注。每批独立自动测试、游戏验收、负责人确认后再开始下一批。

| 批次 | 范围与主要文件 | 契约影响 | 必须通过的验证 |
|---|---|---|---|
| A：移动验收解阻（优先） | 新增 `Observation/ObservationEligibility.cs`、`rl_agent/observation_policy.py`；修改 `AimWeaponObservation.cs` 分离完整测量校验与旧 profile 比较，`PlayerObservationStream.cs`/`PlayerObservationSystem.cs` 保存同次上下文，`ObservationV1.cs` 附独立元数据，`BridgeProtocol.cs` 编码扩展，`tcp_client.py` 验证扩展，`terraria_env.py` 显式任务选择；不改奖励公式与动作控制 | 新增带版本的任务准入扩展；旧 V1 字段及语义不变；补充 T01 扩展文档与独立任务准入契约 | 签名不同且仅此差异可做移动验收；签名不同+负 timer/坏坐标/未知版本仍拒绝；其余八组、故障、UI/急停、死亡规则保持；老客户端回归；游戏完整 T04 验收 |
| B：观测质量和契约升级 | 新增 `ObservationQuality.cs`、`ObservationV2.cs`；修改各 Source/Mapper、Stream、System，尤其 Terrain/Environment 的局部数据保留；扩展 `SnapshotMailbox.cs`、`BridgeProtocol.cs`、`BridgeServer.cs` 的明确新版观测读取路径；新增 Python V2 layout/decoder | Observation V2 独立 schema；建议新增显式传输版本/请求路径，保留 V1/V2 动作路由，具体类型号在契约中分配；新版本按声明维度且上限受控 | 逐字段/格掩码、unknown/absent/error 区别、无关组缺失不终止任务、必要组错误拒绝、错误不会藏在先出现的 unknown 后；旧新 schema 交叉拒绝；消息大小/超时/主线程成本 |
| C：动态能力与策略输入 | 扩展 Movement/AimWeapon/Player 采集，按需要新增 Buff 描述；新增 Python `policy_observation.py`，调整环境 space 与 task contract；保持旧 profile 文件作为实验资产 | 固定一个可复现 V2 布局与 policy_observation_version；维度允许增加，模型/归一化不复用旧布局 | 装备/Buff 生效与失效改变相应效果；无对应能力与未知能力区分；切换武器不丢无关移动回合；目标 q/b 可见；形状固定、归一化不误裁、unknown/overflow 明确 |
| D：终态与交互时序 | PlayerObservationSystem、SnapshotMailbox、新终态 DTO；需要时扩展 ActionProtocol/RemoteActions 的结果关联信息；tcp_client、terraria_env 统一终态；修改测试 | 新增 action/episode/终态关联契约；只读结果扩展不削弱取消、心跳或权限。精确同步是另行设计，不能从日志推断已有 | 死亡、目标、步数上限、取消/死亡竞争、延迟/重复/跨世界快照；不伪造终态；事故前缀不跨接；软 reset 与重新授权流程 |
| E：训练接入准备（另行授权） | training/evaluation 配置及数据清单；先环境检查与短 smoke test | 明确依赖版本、task/observation/reward/control 版本和模型输入契约 | SB3 check_env、VecEnv terminal_observation/截断语义、异常中止不污染 rollout、单游戏实例不伪造多环境、资源限制；获许可后才训练 |

现有测试落点：`AimWeaponObservation.Tests`、`MovementObservation.Tests`、`TerrainObservation.Tests`、`EnvironmentObservation.Tests`、`ProjectileObservation.Tests`、`ObservationV1.Tests`、`TcpBridge.Tests`、`ActionControl.Tests`，以及 `test_tcp_bridge.py`、`test_action_bridge.py`、`test_terraria_env.py`、`test_movement_reward.py`。新质量/准入模块增加纯数据用例；保留现有测试的旧版本断言，不把预期全改为放行来宣称兼容。

批次 A 的文档和代码变更比“删一行哈希比较”多，是因为现有错误原因有遮蔽、TCP 没传独立上下文。若负责人希望一次完成通用部分观测，可合并 A/B 的契约工作，但不建议把武器全量、Buff 全量、终态和 PPO 一次并入。

## 9. 可追溯性与泛化验收标准

每次数据/实验记录：代码提交及工作区差异标识、游戏/tModLoader 版本、Observation schema/layout hash、policy_observation_version、任务准入版本、奖励配置、控制协议版本、归一化配置、场景/随机种子、实际配置指纹和其变化事件、reset 类型、终止/截断/中断原因。

旧固定配装结果继续标作原实验范围；不事后改写旧样本 usable、填补不存在的字段或声称旧模型具有新能力。布局/语义变化后不直接加载旧 PPO 权重、优化器状态或 VecNormalize 统计。允许显式的离线转换，但缺失字段必须带 unknown，转换数据另起版本，不混淆原始证据。

最终泛化评估需预先划分训练配置与未见测试配置，按装备/Buff 组合、武器模式、地形类型、敌人场景分别报告成功率、进度、死亡/中断率、未知覆盖率及动作干预率。掩码数量与数据准入率是诊断，不是能力提升指标。未知模组机制或未观测到的影响仍是支持域限制，不能用“适应不同状态”宣称任意状态都可安全学习。

当前没有训练结果，不给出虚构提升幅度或保证某种网络一定泛化。

## 10. 本轮变更、实际验证与待人工测试

最新架构审查指令之后仅新增本文件；未实施 A～E。前一条签名诊断任务已完成的代码变更保留如下：

| 文件 | 实际变更 |
|---|---|
| `terraria_mod/TerrariaRLBridge/Observation/AimWeaponSource.cs` | 从实际 SHA256 路径保留原文，仅签名失配时生成 JSON 诊断；不重读玩家状态；首次立即输出，之后至少 300 个采样一次；匹配/失败读取不沿用旧诊断 |
| `terraria_mod/TerrariaRLBridge/Observation/PlayerObservationSystem.cs` | 将该诊断与同次 session/sequence/tick 写入日志 |
| `terraria_mod/tests/AimWeaponObservation.Tests/Program.cs` | 新增 4 组测试；包含历史算法 oracle 对照、日志原文可重算、无状态写入、失配专属与限频、恢复后无陈旧日志 |
| `docs/phase-03-t04-observation-architecture-review.md` | 本次审查、建议、分批范围和已有诊断交付记录 |

先前 T04 的 Python 奖励实现/测试及报告原样保留，不计作本次架构实施。`weapon-profile.json` 未改，V1 向量、sample_usable 判定、动作和奖励算法未改。没有删除文件、安装依赖、启动训练或执行提交。

实际验证：

- 修改前 AimWeapon 测试 **25 组通过**。
- 修改后 AimWeapon 测试 **29 组通过**；历史算法对照覆盖 3 种区域设置 × 64 组合 = 192 例。测试初次将 n=0 的匹配基线误期望为失配，修正测试断言后通过；未为通过测试修改生产算法。
- Observation V1 **25/25 组通过**，含既有 10,000 次合成转换测试；不代表游戏性能测试。
- 正式模组以本机 tModLoader 引用执行命令行 Build 成功，`BuildMod=false`，未安装/加载模组。不能代替游戏内编译和实际运行。
- `git diff --check` 通过，只有已有 CRLF 提示。
- 新架构 **未实施、未测试**；本轮没有重复运行无关 Python 回归，也未将前轮结果当成本轮结果。

复现命令（仓库根目录 PowerShell）：

```powershell
dotnet run --project terraria_mod/tests/AimWeaponObservation.Tests -c Release --no-restore
dotnet run --project terraria_mod/tests/ObservationV1.Tests -c Release --no-restore
dotnet msbuild terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj /t:Build /p:BuildMod=false /p:TargetFramework=net8.0 /v:minimal
git diff --check
```

### 现有签名诊断的游戏内测试步骤（未执行）

1. 在 tModLoader 开发模组界面 Build & Reload，检查生成本地化差异；进入原单人场景。无需 enable 远程动作即可采集日志。
2. 保持负责人确认的配装、夺命枪及当前 Buff，自然进入有效输入上下文。不要为“匹配旧哈希”更换状态或配置。
3. 在实际 `client.log` 查找 `[P03-T04-SIGNATURE]`。日志 JSON 包含 expected/actual、profile_id、session/sequence/tick、`hash_input_utf8`，以及 width、height、item_scale、attack_speed、三个按槽数组。数组索引就是从 0 开始的槽号；装备项为 `type:prefix`，Buff 为类型值，含所有 0 和空槽。
4. 对 JSON 解码后的 `hash_input_utf8` 用 UTF-8 做 SHA256，结果应与 actual 的十六进制部分完全一致。不要对 JSON 转义后的显示文本直接哈希。
5. 持续失配时第一条立即出现，后续至少间隔 300 个采样（通常约 5 秒，但这是采样限频，不是硬实时限频）。Buff/指纹变化不能每帧触发。恢复匹配时不输出失配诊断。
6. 保存完整诊断 JSON 和同期 `[P02-T04]`、`[P02-T07-V1]` 日志。若旧运行有完整原文则逐字段比较；只有旧哈希时只能确定当前输入，不能认定历史具体差异。

该诊断的预期是**仍保持原失配判定且提供证据**，不是立即让 T04 可运行。根据最新任务卡，等待负责人确认 A 批或其他明确范围后才开始准入改造。建议本审查文件的提交信息为 `docs: 审查泛化观测架构并制定分批改造方案`，实际 Git 操作由负责人执行。
