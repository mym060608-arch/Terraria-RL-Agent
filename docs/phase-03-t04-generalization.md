# P03-T04 — 泛化观测、任务准入与训练环境综合改造（统一交付报告）

日期：2026-11-16。状态：**代码与自动测试完成；游戏内人工验收未执行**。
本报告对应负责人一次性授权：A 批（任务准入解阻）、B 批（Observation V2 与质量契约）、C 批（动态能力与策略输入）、
D 批（终态与交互时序）、E 批（训练接入准备）。**未执行 Commit / Push / Tag，未启动正式 PPO 训练，未安装新依赖。**

相关契约文档：[Observation V2 与任务准入契约](phase-03-t04-observation-v2-contract.md)。
历史文档：[架构审查](phase-03-t04-observation-architecture-review.md)（保留原始判断，文首已标注实施状态）、
[移动奖励](phase-03-t04-reward.md)（本任务未修改其数学公式）、[Phase 02 观测契约](phase-02-observation-contract.md)。

---

## 1. 交付摘要

| 项目 | 结果 |
|---|---|
| 任务准入 | 新增版本化 `task-admission-1`，三个合同：`legacy-v1-1`（旧行为）、`movement-validation-1`（A 批解阻）、`movement-generalization-1`（B/C 泛化） |
| 固定装备签名 | 退出通用任务准入，改为 `configuration_fingerprint`（实验指纹）**可选约束**；旧 V1 的 `sample_usable`/`profile_matches`/`capture_fault` 语义与数值**保持不变** |
| Observation V2 | 独立 schema `observation-v2-1`，**3487 维、36 个粗粒度字段、10 个语义组**；不覆盖 V1 的 2755 维结构 |
| 质量事实 | 新增 `observation-quality-1`：字段级/网格级掩码，区分 ok/missing/error、known/partial/unknown 与 present/absent；V1 元数据只追加扩展键 |
| 动态能力 | 移动实际参数与逐字段可信度、武器类别/攻击模式/计时/战斗属性/弹药、Buff 六类效果与未知效果、钩爪、地形逐格状态、危险投射物覆盖状态、目标状态 |
| 策略输入 | `policy-observation-1` 固定 **3493 维**（3487 + 6 维任务状态：方向/有符号进度/相对目标距离/历史最佳进度/步数比例/有效位）；维度不随装备/Buff 变化 |
| 环境 | 支持 V1/V2 观测与任务准入；可信死亡终态（带完整证据与真实终态观测）、成功/截断/中断语义、软重置与重新授权、失败步不产生 transition |
| 训练接入准备 | `training/` 包：实验配置与版本追溯、环境预检查、离线合成环境、rollout 片段完整性收集器、readiness CLI；**未安装 SB3/PyTorch**，PPO 训练入口为未验证未来路径 |
| 自动测试 | C# 11 个测试工程全部通过（合计 300 项/组断言级检查，其中 ActionControl 39 项）；TCP 宿主自测 6 组/90 checks；Python `rl_agent` **151/151**；`training` **65/65**；readiness CLI 35 checks/退出码 0；正式模组 `BuildMod=false` 编译成功 |
| 真实游戏 | **未测试**。以下“通过”均指静态检查/合成替身自动测试，不等于游戏内验收 |

**交付边界**：本报告完成代码、自动测试与交付文档后停止；游戏内人工验收由负责人执行（见 §9）。

---

## 2. 基线与工作区

- 分支 `main`，HEAD `1025bcd`（未 fetch，不据此声称远端状态）。
- 任务开始时工作区已有未提交的上一轮 P03-T04 移动奖励/测试与签名诊断实现（`rl_agent/movement_reward.py`、
  `rl_agent/tests/test_movement_reward.py`、`docs/phase-03-t04-reward.md`、`docs/phase-03-t04-observation-architecture-review.md`、
  `AimWeaponSource.cs` 签名诊断及其测试）。**本任务保留并扩展这些改动，未回退，也未删除既有断言。**
- 环境：Windows 11、.NET SDK 8.0.427、Python 3.13.17（`.venv`）、Gymnasium 1.4.0、NumPy 2.5.5。
  未安装 Stable-Baselines3 / PyTorch，未修改 `rl_agent/requirements.txt`。

---

## 3. Observation V2 字段布局与版本

### 3.1 版本常量

| 标识 | 值 |
|---|---|
| V1 观测 schema（不变） | `observation-v1-proposal-3`，2755 维 / 44 字段 |
| **V2 观测 schema** | `observation-v2-1`，**3487 维 / 36 个粗粒度字段 / 10 个语义组** |
| **质量事实 schema** | `observation-quality-1` |
| 任务准入 schema | `task-admission-1` |
| 策略观测 schema | `policy-observation-1`，**3493 维** |
| 归一化版本 | `policy-normalization-1` |
| V2 请求/响应帧 | 帧版本 1；请求类型 **3**（GetObservationV2），响应 **132**；无快照仍为 130 |
| V1 / 动作帧 | V1 请求 1 / 响应 129 / 130；动作帧版本 2、类型 10/11/12、响应 140（**均未改**） |

### 3.2 向量块摘要（偏移与长度以契约文档为准）

| 块 | 维度 | 内容 |
|---|---|---|
| quality_flags | 70 | 10 组 × 7 标志（read_ok/read_missing/read_error/support_known/support_partial/support_unknown/present） |
| player_values/masks | 6+6 | 速度 2、生命比、死亡、朝向、重力方向 |
| target_values/masks | 5+5 | 相对位置 2、相对速度 2、生命比（敌人/目标单一最近槽） |
| aim_values/masks | 2+2 | 单位瞄准方向 |
| weapon_onehot/values/ammo/masks | 11+10+4+10 | 类别 6 + 攻击模式 5；基础计时 2、当前计时 2、伤害/击退/射速 3、射程 3；弹药 4 状态；逐字段掩码 |
| buff_values | 25 | Buff 数量、六类效果 active/known、未知效果标志、最短剩余时间、移速倍率/防御/最大生命/减伤 |
| hook_values/masks | 6+6 | 装备/启用/附着/锚点有效/相对锚点 |
| movement_values/masks | 12+12 | 额外跳跃、冲刺、飞行、跑速上限、加速度、跳跃参数、自动跳跃 |
| terrain_* | 2367 | 17×17 实心/平台/液体 4 通道、逐格 geometry_known/geometry_error、中心偏移、支撑列 |
| environment_* | 869 | 17×17 接触危险值 + known/error 掩码、呼吸比 + 掩码 |
| projectile_* | 59 | 8 槽 × 6 属性、槽掩码、overflow、覆盖完整标志、危险未知标志 |

关键规则：未知/错误/缺失/已确认不存在四者由 `quality_flags` + 逐字段/逐格掩码区分；**未知地形与未知危险不得被当作安全**；
所有值必须是有限 float32，非法读数不写入向量而置 mask=0 并记录稳定原因码；维度恒定。

### 3.3 质量事实（V1 扩展 + V2 元数据共用）

`quality` 对象包含：`capture_fault`（**V2 语义仅核心采样故障**：player 组读取失败或组装失败）、`capture_fault_codes`、
`context`（alive/input_available/lifecycle_normal）、`fingerprint`（version=`equipment-v1`、value 为旧签名原文）、
`groups`（10 组，各含 read_status/support_status/present/reason_codes）、
`weapon`（read_ok/measurement_valid/measurement_reason_codes/profile_id/profile_matches/profile_differences）、
`movement`（read_ok/field_known[12]/supported_sources/unsupported_sources/reason_codes）、
terrain/environment 计数、target 扫描状态、projectiles 覆盖状态。
V1 快照**只追加** `quality_schema`/`quality` 两个键，旧键名称/类型/顺序/字节前缀不变（C# 自测逐字节验证）。

---

## 4. 新任务准入规则

准入与“数据可信”“控制许可”彻底分离。Python `rl_agent/task_admission.py` 为唯一规则实现；C# 只发布结构化事实，避免三处规则漂移。

| 合同 | 观测 | 规则 |
|---|---|---|
| `legacy-v1-1` | V1 | 与旧依赖逐项等价：`sample_usable=True`、`capture_fault=False`、`profile_matches=True`；旧实验回归用 |
| `movement-validation-1` | V1 + quality | A 批解阻：其余八个旧组仍按旧严格规则；**允许 weapon 组唯一差异为 `equipment_signature`**，且要求武器原始测量有效（模板/计时/数值全部检查，不能把首个无效原因当完整结论）；`capture_fault=False`、context 存活/输入可用/生命周期正常、序号与世界有效；可选 `required_fingerprint` 作为旧固定配装约束 |
| `movement-generalization-1` | V2 | B/C 泛化：只要求 player 组读取 ok 且死亡字段可信、上下文正常、movement 组读取 ok 且跑速上限/加速度/玩家速度掩码已知；**武器/Buff/瞄准/敌人/投射物/地形为可选组**，异常记入 `ignored_group_errors` 不阻止移动任务；可选 `required_fingerprint` |

- 未知合同/版本不匹配：构造期 `ValueError`/`AdmissionError`；运行期合同与快照版本不匹配返回 `snapshot_schema_mismatch` 并拒绝，**禁止静默降级**。
- 签名不同但测量真实有效时可训练（由 movement-validation-1/generalization-1 判定）；**真实数值错误仍拒绝**（非有限、计时为负、模板不符、必要字段未知等）。
- 旧 V1 的 `sample_usable` 保持 false（签名失配时），仅新任务合同可消费该样本；两套判断同时记录在 info 日志中。
- 控制许可完全独立：本地 enable、NumPad3、失焦/UI/暂停/死亡、断线撤权、250ms 心跳、750ms 动作期限、取消与身份校验全部保持。

---

## 5. 修改文件清单

### 5.1 C# 模组（新增 5 + 修改 17）

新增：
| 文件 | 作用 |
|---|---|
| `Observation/ObservationQuality.cs` | 质量事实类型、分类器、质量 JSON 序列化 |
| `Observation/ObservationV2.cs` | V2 元数据/快照/组装器（3487 维、36 字段） |
| `Observation/BuffObservation.cs` | Buff V2 纯数据类型 |
| `Observation/BuffObservationSource.cs` | 只读 Buff 采集（6 类效果白名单 + 未知效果标记 + 实际能力值） |
| `tests/ObservationV2.Tests/` | 新增 V2 测试工程 |

修改：
| 文件 | 作用 |
|---|---|
| `Observation/AimWeaponObservation.cs` | 武器 V2 事实（`WeaponV2Facts`/纯映射器/属性输入）；旧 `Map` 逐字节保留 |
| `Observation/AimWeaponSource.cs` | 只读弹药状态与武器属性采集、V2 事实附加；签名诊断保留 |
| `Observation/MovementObservation.cs` / `MovementObservationSource.cs` | 移动 V2 容错逐字段映射；`Capture(out rawInput)`；旧理由不变 |
| `Observation/TerrainObservation.cs` / `TerrainObservationSource.cs` | 逐格 Known/Unknown/Error 状态；局部可信数据保留 |
| `Observation/EnvironmentObservation.cs` / `EnvironmentObservationSource.cs` | 逐格危险 known/error 分离；未知≠安全 |
| `Observation/HookObservation.cs` / `HookObservationSource.cs` | 钩爪 V2 事实；单次扫描两条视图；旧理由不变 |
| `Observation/ProjectileObservation.cs` / `ProjectileObservationSource.cs` | 危险投射物 V2 事实、覆盖不完整标志、overflow；遇不支持类型继续扫描 |
| `Observation/ObservationV1.cs` | V1 元数据追加可选质量事实；向量/字段/有效性不变 |
| `Observation/PlayerObservationStream.cs` | 采样结构追加 Buff/质量事实；新增完整采样发布入口 |
| `Observation/PlayerObservationSystem.cs` | 同 Tick 生成质量事实与 V1/V2；Buff/质量/V2 日志 |
| `Transport/BridgeProtocol.cs` | V1 元数据追加质量扩展；新增 V2 编码（严格 17 键元数据 + 3487 float32-be） |
| `Transport/BridgeServer.cs` | 新增类型 3 → 132/130 路由；旧路由不变 |
| `Transport/SnapshotMailbox.cs` | 同 Tick V1+V2 不可变 bundle、单一 500ms 新鲜度；保留旧重载 |
| `Transport/BridgeSystem.cs` | 发布 bundle；安全/生命周期逻辑不变 |

### 5.2 C# 测试（修改 9 + 新增 2 文件）

修改：`AimWeaponObservation.Tests`（29→44 组）、`MovementObservation.Tests`（33→43 组）、`TerrainObservation.Tests`（31→35）、
`EnvironmentObservation.Tests`（18→21）、`HookObservation.Tests`（15→19）、`ProjectileObservation.Tests`（17→24）、
`TcpBridge.Tests`（V1 扩展 + V2 双路径 + 90 checks）、`TargetObservation.Tests/GameStubs.cs`（纯追加 Buff/BuffID 替身）、
`PlayerObservation.Tests.csproj`（纳入纯类型文件）。
新增：`ObservationV2.Tests/{csproj,Program.cs}`（21 组）。

### 5.3 Python（新增 9 + 修改 4）

新增：`observation_v2_layout.py`（布局常量，与 JSON 规范逐项对照）、`observation_quality.py`（严格质量解码）、
`task_admission.py`（版本化准入）、`policy_observation.py`（3493 维策略观测 + 无状态归一化）、
`tests/test_observation_v2.py`(24)、`test_task_admission.py`(38)、`test_policy_observation.py`(18)、
`test_tcp_bridge_v2.py`(13，含真实 C# 宿主端到端)、`test_env_terminal.py`(17)。
修改：`tcp_client.py`（V1 质量扩展可选解码 + V2 严格解码 + `observation_v2()`）、`terraria_env.py`（V2/准入/终态/中断/软重置）、
`tests/test_terraria_env.py`（Mock 支持质量扩展/V2/多连接/死亡模式；死亡测试按新规范重写）、
`tests/test_tcp_bridge.py`（类型 3 从“非法包”改为合法 V2 路径；新增 V1/V2 双路径集成测试）。

### 5.4 训练（新增 15）

`training/{__init__,runtime,experiment,preflight,synthetic,rollout,readiness}.py`、`training/configs/movement-v2-offline.json`、
`training/README.md`、`training/tests/{helpers,test_experiment,test_preflight,test_synthetic,test_rollout,test_readiness}.py`。

### 5.5 文档（新增 1 + 更新 2）

新增本报告；新增 `docs/phase-03-t04-observation-v2-contract.md`；更新 `docs/phase-03-t04-observation-architecture-review.md`（文首状态）
与 `README.md`（进度与状态）。无删除文件、无 Git 写操作。

---

## 6. 关键实现说明

### 6.1 观测质量与 V2 组装

- 每次主线程采样产出不可变 `PlayerObservationSample`（含 V1 视图、V2 事实、Buff、质量事实、指纹）；V1/V2 从**同一份原始采样**转换，
  作为 bundle 一次发布，请求时不再读游戏状态。
- `ObservationQualityClassifier` 为纯函数：各组 read/support/present/原因码；只有 player 核心读取失败或组装失败才置全局 `capture_fault`。
- V2 组装器逐组隔离：单组异常只清该组并标记 error，不泄露部分值；未知/错误格不影响同组其他已知格；非有限值绝不写入向量。
- V1 组装器只把质量事实挂到元数据，2755 维向量与旧有效性完全一致（`ObservationV1.Tests` 25 组原断言通过）。

### 6.2 动态能力

- 移动：逐字段 mask（未知冲刺类型/无限飞行/参数非法/额外跳跃状态不可读等只降对应字段或 partial，不整组丢弃）。
- 武器：类别/攻击模式 one-hot（6+5）、基础与当前计时、伤害/击退/射速（可读时写原始值，否则 mask=0）、弹药 4 状态、profile 验证射程；
  原始测量是否有效与“是否等于旧 profile”分离，支持 A 批仅签名差异解阻。
- Buff：按已核验 BuffID 分类六类效果（移速/防御/回复/伤害/最大生命/危险免疫），未分类来源只标 `unknown_effect`，不编造数值；
  另采集实际移速倍率、防御、最大生命、减伤。
- 地形/环境：逐格 Known/Unknown/Error；已知格原样保留，未知不等于安全；危险投射物遇不支持敌对类型继续扫描并标记覆盖不完整 + 危险未知。
- 奖励任务状态（方向/有符号进度/相对目标距离/历史最佳进度/步数比例）由 Python 环境在策略观测末尾提供；移动奖励数学公式未改。

### 6.3 终态与轨迹

一个 step 的提交顺序：动作前状态/安全校验 → 发送并等待完整动作 → 取屏障后严格递增的新采样 → 死亡证据判定 → 任务准入 → 奖励/终止/截断 → 一次性提交观测与诊断。
- 可信死亡（动作完成且 ticks 一致、同实例/世界/session、序号推进、玩家组可信且死亡字段已知、无核心故障）→ `terminated=True` + `reward=0` +
  `end_reason=player_dead` + 真实 `terminal_observation` + `info["terminal"]["evidence"]`；死亡优先于同一步的成功/截断。
- 证据不足的死亡 → `EpisodeInterrupted("player_dead_unverified:...")`，不伪造终态；取消/超时/断线/撤权/身份变化/准入失败均中断且**不产生 transition**。
- 成功/截断均携带真实末观测；失败步不推进奖励高水位/有效步数；中断前缀由调用方保留但不得跨中断拼接。
- 软重置在正常终态后可直接 reset；中断后 reset 重新连接并校验身份/授权；未授权要求负责人游戏内重新 enable，不自动重试动作或绕过门禁。

### 6.4 训练接入准备

- `ExperimentConfig`（`experiment-config-1`）固定并校验观测/准入/策略/归一化/动作协议/控制版本，记录代码修订（只读 git HEAD）、
  游戏与 tModLoader 版本、场景与随机种子、实际配置指纹；`fingerprint()`/`model_version()` 支持可追溯；单游戏实例 `num_envs=1` 显式校验。
- `preflight` 检查 Gymnasium 接口、观测维度/掩码 0-1/有限性、terminated/truncated 互斥、`terminal_observation` 传递、info 版本一致性、单实例限制。
- `training/synthetic.py` 为确定性离线合成环境（真实走 V2 解码 + policy 观测 + 准入 + 奖励数学），`training/rollout.py` 保证失败步不入片段、
  片段不跨中断拼接、不自举未知末状态；`training/readiness.py` 输出 JSON 报告与退出码。
- **未安装** Stable-Baselines3 / PyTorch；未实现/未验证真实 PPO 训练循环，训练入口路径明确标注为“未验证未来路径”。

---

## 7. 自动测试结果（实际执行）

### 7.1 全量验证脚本 19 项全部通过

`.ai-scratch/p03-t04/verify.ps1`（临时脚本，不纳入 Git）在仓库根执行结果：`FAILED_CHECKS=0 TOTAL_CHECKS=19`。

| 检查 | 结果 |
|---|---|
| Python 语法（`rl_agent`+`training` 全部 .py） | 通过 |
| Python `rl_agent` 全量 | **151 tests, OK** |
| Python `training` 全量 | **65 tests, OK** |
| `training.readiness` CLI（movement-v2-offline 配置） | 退出码 0，`ok=true`，35 checks |
| `TcpBridge.Tests` Debug 构建 | 0 warning / 0 error |
| C# 11 个测试工程 | 全部退出码 0（见下表） |
| `TcpBridge.Tests --self-test` | 6 组 PASS / 90 checks（含 V1 扩展、V2 payload、类型 3→132、无快照→130） |
| 正式模组编译 `/p:BuildMod=false` | 成功（仅命令行编译，**不是**游戏内 Build & Reload） |
| `git diff --check` | 通过（仅有既有 CRLF 提示） |

### 7.2 C# 测试工程明细

| 工程 | 结果 |
|---|---|
| ObservationV2.Tests | 21/21 组通过（新增：布局/掩码/one-hot/局部未知保留/未知与错误分离/固定维度/质量分类/Buff） |
| ObservationV1.Tests | 25/25 组通过（含既有 44 字段/2755 维/有效性/10000 次转换压力） |
| AimWeaponObservation.Tests | 44/44 组通过（原 29 组 V1 断言未删改 + 15 组 V2/测量分离/属性） |
| MovementObservation.Tests | 43/43 组通过（原 33 组 + 10 组 V2 逐字段掩码） |
| TerrainObservation.Tests | 35/35（原 31 + 4） |
| EnvironmentObservation.Tests | 21/21（原 18 + 3） |
| HookObservation.Tests | 19/19（原 15 + 4） |
| ProjectileObservation.Tests | 24/24（原 17 + 7） |
| PlayerObservation.Tests | 14/14 组通过 |
| TargetObservation.Tests | 15/15 组通过 |
| ActionControl.Tests | 39 passed / 0 failed（安全控制回归） |

### 7.3 Python 测试明细

| 文件 | 结果 |
|---|---|
| `test_action_bridge.py` | 10/10（未改） |
| `test_terraria_env.py` | 10/10（Mock 扩展；原 7 项保留，死亡测试按新规范重写，新增不可信死亡/死亡未完成/死亡-取消） |
| `test_movement_reward.py` | 9/9（**未修改文件**，奖励数学回归） |
| `test_tcp_bridge.py` | 12/12（新增 V2/V1 双路径；类型 3 从非法包改为合法路径并保留畸形 type-3 载荷 255 断言） |
| `test_observation_v2.py` | 24/24 |
| `test_task_admission.py` | 38/38 |
| `test_policy_observation.py` | 18/18 |
| `test_tcp_bridge_v2.py` | 13/13（含 2 项真实 C# 宿主 → Python V2/V1 端到端解码） |
| `test_env_terminal.py` | 17/17（成功/截断/可信死亡 V1+V2/不可信死亡/通信中断/准入失败无 transition/无跨中断拼接/软重置与重授权/版本守卫） |

### 7.4 跨语言端到端（合成数据）

C# `TcpBridge.Tests` 宿主（合成快照，无游戏）→ Python 严格解码：V2（17 键元数据/36 字段/3487 float32-be/quality_flags 交叉校验/one-hot/mask）
与 V1（2755 + quality 扩展）均通过；`legacy-v1-1` 准入 eligible，`movement-validation-1`/`movement-generalization-1` 对合成不满足数据如实拒绝。
**这不代表真实游戏帧已验证。**

---

## 8. 新旧协议兼容性检查

| 检查项 | 结论与证据 |
|---|---|
| V1 2755 维向量/44 字段/顺序/语义 | 未改。`ObservationV1.Tests` 25/25；V2 测试含“legacy metadata mirrors V1 assembler” |
| V1 元数据旧键名称/类型/顺序/字节前缀 | 未改，只追加 `quality_schema`/`quality`。C# 自测“V1 legacy json bytes unchanged”（逐字节前缀比较 + 键序断言） |
| 旧客户端忽略额外 JSON 键 | 旧 Python 解码路径对 V1 仍只校验旧键（新增质量扩展为可选）；`test_tcp_bridge.py` 12/12 |
| 动作 V2 协议/安全控制 | 未改。`ActionControl.Tests` 39 项 + `test_action_bridge` 10 项通过；NumPad3/失焦/UI/暂停/断线撤权/心跳/超时取消/身份校验保持 |
| 移动奖励数学 | 未改；`test_movement_reward` 9/9 原样通过；仅新增只读状态访问器 |
| V1/V2 混用防护 | V1 合同 + V2 快照、V2 合同 + V1 快照均被拒绝（`test_task_admission`/`test_env_terminal`/env 构造期 ValueError）；V2 解码严格校验 schema/dimension/字段/17 键元数据 |
| 旧固定配装实验 | 可用 `required_fingerprint` 维持严格约束；或用 `legacy-v1-1` 沿用旧 `sample_usable` 规则；旧结果仍属原实验范围 |
| 签名诊断 | `[P03-T04-SIGNATURE]` 日志与算法保留；新增 `[P03-T04-V2]`/`[P03-T04-QUALITY]`/`[P03-T04-BUFF`] 诊断日志 |

---

## 9. 最小游戏内人工验收脚本（**由负责人执行，AI 未执行**）

前提：单人世界、游戏未暂停、使用负责人已知安全的平地；已在游戏内 `/rlbridge start` 与 `/rlbridge enable`，关闭聊天/背包；
脚本启动后 5 秒内切回游戏并保持焦点。每次运行结束后确认手动控制恢复；中断后再次运行需重新 `/rlbridge enable`。
若动作自然结束才发生失焦/急停，该次不算急停验证，需重试。

在仓库根目录 PowerShell 运行（`.venv` 已就绪，无需安装）：

```powershell
@'
import json, time
from rl_agent.terraria_env import TerrariaEnv, EpisodeInterrupted
from rl_agent.movement_reward import MovementRewardConfig

# CASE: v2_move | v1_validation | v2_weapon_switch | v2_buff | v2_limit
CASE = "v2_move"

def show(tag, *values):
    print(tag, *values, flush=True)

def make_env(**kwargs):
    if CASE == "v1_validation":
        return TerrariaEnv(observation_version="v1", task_contract="movement-validation-1", **kwargs)
    return TerrariaEnv(observation_version="v2", task_contract="movement-generalization-1", **kwargs)

time.sleep(5)
try:
    with make_env(action_ticks=4, max_episode_steps=4,
                  reward_config=MovementRewardConfig(target_distance_px=160)) as env:
        obs, info = env.reset(seed=42)
        show("reset", obs.shape, obs.dtype,
             "version=", info["observation_version"], "contract=", info["task_contract"],
             "eligible=", info["admission"]["eligible"], "reasons=", info["admission"]["reason_codes"],
             "ignored=", info["admission"]["ignored_group_errors"],
             "quality_fault=", info["quality_summary"]["capture_fault"],
             "fingerprint=", info["quality_summary"].get("fingerprint", {}).get("value", "")[:24],
             "policy=", info.get("policy_schema"))
        actions = {"v2_move": [2, 0, 1, 0], "v2_limit": [0, 0, 0, 0],
                   "v2_weapon_switch": [2, 2, 2, 0], "v2_buff": [2, 0, 2, 0],
                   "v1_validation": [2, 0, 1, 0]}[CASE]
        for index, action in enumerate(actions):
            if CASE == "v2_weapon_switch" and index == 1:
                print(">>> 现在手动切换快捷栏武器（1~0），然后脚本继续", flush=True)
                time.sleep(3)
            if CASE == "v2_buff" and index == 1:
                print(">>> 现在喝一瓶迅捷药水（或等待任意 Buff 变化），然后脚本继续", flush=True)
                time.sleep(3)
            obs, reward, terminated, truncated, info = env.step(action)
            show("step", action, "reward=", reward, "terminated=", terminated, "truncated=", truncated,
                 "shape=", obs.shape, "end=", info["end_reason"],
                 "eligible=", None if info["admission"] is None else info["admission"]["eligible"],
                 "ignored=", None if info["admission"] is None else info["admission"]["ignored_group_errors"],
                 "buff_group=", info["quality_summary"]["groups"].get("buff"),
                 "terrain_known=", info["quality_summary"].get("terrain", {}).get("cells_known"),
                 "terrain_unknown=", info["quality_summary"].get("terrain", {}).get("cells_unknown"),
                 "terminal=", info["terminal"]["cause"] if "terminal" in info else None)
            if terminated or truncated:
                if "terminal_observation" in info:
                    show("terminal_observation_present", True, "shape=", info["terminal_observation"].shape)
                break
except EpisodeInterrupted as exc:
    print("INTERRUPTED (failed step discarded):", str(exc), flush=True)
    print("diagnostics:", json.dumps(getattr(exc, "diagnostics", {}), ensure_ascii=False)[:800], flush=True)
'@ | .venv/Scripts/python.exe -
```

逐项判定：

1. **v2_move（核心）**：reset/step 观测均为 `(3493,) float32`；`eligible=True`；第 4 步 `truncated=True,end_reason=step_limit` 且带真实 `terminal_observation`；
   日志出现 `[P03-T04-V2] schema_version=observation-v2-1 ... dimension=3487` 与 `[P03-T04-QUALITY]`。
2. **v2_weapon_switch**：切换武器后继续动作不被中断；观测维度仍 3493；若武器组不可用，只出现在 `ignored_group_errors`，movement 任务仍 eligible
   （对应验收要求“切换武器不无故中断无关移动任务”）。
3. **v2_buff**：Buff 变化后继续动作不被中断；`[P03-T04-BUFF]` 中 count/effects 随实际变化；未知 Buff 只标 `unknown_effect`，不伪造数值。
4. **v1_validation（A 批解阻）**：观测 `(2755,)`；若当前装备签名与旧 profile 不同，`info["observation_metadata"]["sample_usable"]` 应为 False（旧语义未改），
   而新准入 `eligible=True` 且 `quality_summary.weapon.difference_fields` 仅含 `equipment_signature`；若仍被拒绝，记录 `reason_codes` 与同期日志，交负责人判断。
5. **v2_limit**：仅停止输入仍可能因惯性产生位移（按实际位移计分，不要求零速度）；`truncated=True,end_reason=step_limit`。
6. **安全中断（单独运行）**：在一次 action 期间按 NumPad3 / 打开背包 / 切出游戏 / 停止服务；应抛 `EpisodeInterrupted` 且**没有** `terminal_observation`，
   手动控制恢复；恢复需重新 enable 与显式 reset。
7. **死亡终态（可选，不主动制造）**：若自然死亡且动作已完成，预期 `terminated=True,end_reason=player_dead,reward=0`，观测等于真实死亡观测；
   若死亡伴随取消/未完成动作，预期 `player_dead_unverified` 中断。未观测到则保留“未测试”。
8. **左侧目标/异常位移**：可选；异常位移以自动测试验收，不要在游戏中用传送或改坐标制造。

同时保存 Python 输出、游戏 `client.log`（`[P03-T04-QUALITY]`/`[P03-T04-V2]`/`[P03-T04-BUFF]`/`[P03-T04-SIGNATURE]`）与实际场景说明。
**未执行人工验收前，不得把本任务标记为最终验收通过，也不得进入 PPO 正式训练。**

---

## 10. 已知限制与未解决问题

1. **未做游戏内验证**：本任务所有“通过”均为静态/合成替身自动测试；未执行 tModLoader 游戏内 Build & Reload、未在真实 Terraria 世界运行 V2/死亡终态/软重置链路。
   正式模组仅以 `BuildMod=false` 命令行编译成功。
2. **V2 主线程成本**：每 Tick 额外组装 3487 维向量（约 14KB 分配）与质量事实；未设性能门槛、未优化（未缓存/复用）。V1 性能统计的 `assembly_us` 现含 V2 转换，口径变化已在日志说明。
3. **地形液体非法格编码**：实现为逐格 `geometry_known=0 + geometry_error=1`（整格不可信），早期草案“geometry_known=1 且 error=1 同时出现”未采用；
   与“known/error 互斥”契约一致，且 Python 解码严格禁止两者同 1。局部可信邻居保留。
4. **Buff 能力覆盖**：仅对已核验原版 BuffID 的六类效果分类；未知来源只标 `unknown_effect`/partial，不推断具体数值；不含剩余时间逐槽。
5. **武器能力覆盖**：类别/攻击模式由 Item 字段与实验 profile 推导，并非所有原版武器已核验；射程只在 profile 声明并校验后可用；
   伤害/击退/射速仅在可读时写原始值，否则 mask=0。切换武器不会导致策略输入维度变化。
6. **危险投射物覆盖仍窄**：白名单仍仅 IceSpike/SpikedSlimeSpike；不支持的敌对投射物只标“覆盖不完整/危险未知”，不提供其几何，也不宣称安全。
7. **敌人观测**：仍为单一最近可追踪目标；无多实体槽位。目标身份/扫描异常在泛化合同中属可选组（不阻塞移动），在严格合同中仍拒绝。
8. **泛化移动合同不保证碰撞/危险安全**：它只要求移动与玩家核心可信；未知地形/危险以掩码如实呈现，训练场安全性由负责人/任务定义保证，**不得把未知当安全**。
9. **死亡终态边界**：只有完整证据才返回 terminated；重生、世界 session 变化、死亡后立即重新授权等路径未游戏内验证；死亡不给进度奖励（同一步成功被死亡优先覆盖）。
10. **非原子动作/观测配对**仍存在：位移覆盖两次成功观测之间（含轮询等待、惯性、外部影响）；`game_tick` 不等于物理步数；
    `max_step_displacement_px` 是工程防护阈值，未按真实高速移动标定。
11. **训练边界**：未安装 SB3/PyTorch，未验证 SB3 `VecEnv`/`terminal_observation` 实际训练路径；单游戏实例限制下只能单环境 rollout；
    策略归一化 scale 为设计选择，未用训练统计拟合；不宣称现有 V2 对奖励任务完全 Markov 或可直接训练出泛化智能体。
12. **V1 兼容范围**：V1 `sample_usable` 在签名/未知地形等情况下仍为 false（有意保留）；A 批只解除“固定签名”对移动验收的阻塞，不等于支持任意装备/Buff/地形。
13. **重连/暂停/低帧率**：服务端 5 秒 TCP 超时、两次调用间空闲可能断线；暂停/失焦会停止采样，恢复需显式 reset；无后台保活/自动重连/自动 enable。
14. **历史遗留风险**：Ctrl+C 断连 `EndOfStreamException` 根因、模组重载内存警告等历史项未在本任务处理。

---

## 11. 复现命令（仓库根目录 PowerShell）

```powershell
# Python 全量（无需安装新依赖）
.venv/Scripts/python.exe -m unittest discover -s rl_agent/tests -v
.venv/Scripts/python.exe -m unittest discover -s training/tests -v
.venv/Scripts/python.exe -m training.readiness --config training/configs/movement-v2-offline.json

# C# TCP 宿主（Python test_tcp_bridge.py 依赖 Debug DLL）
dotnet build terraria_mod/tests/TcpBridge.Tests -c Debug --no-restore
dotnet run --project terraria_mod/tests/TcpBridge.Tests --no-build -- --self-test

# C# 全部测试工程（Release）
$projects = 'PlayerObservation.Tests','TargetObservation.Tests','AimWeaponObservation.Tests','HookObservation.Tests',
  'MovementObservation.Tests','TerrainObservation.Tests','EnvironmentObservation.Tests','ProjectileObservation.Tests',
  'ObservationV1.Tests','ObservationV2.Tests','ActionControl.Tests'
foreach ($project in $projects) {
    dotnet run --project "terraria_mod/tests/$project" -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Failed: $project" }
}

# 正式模组命令行编译（不是游戏内验收）
dotnet msbuild terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj /t:Build /p:BuildMod=false /p:TargetFramework=net8.0 /v:minimal

git diff --check
```

---

## 12. Git 建议（由负责人通过 GitHub Desktop 执行，AI 未执行）

建议提交信息：`feat: 实现 P03-T04 泛化观测V2、任务准入与训练接入准备`

如需拆分，可参考：
- `feat: 增加Observation V2与质量事实采集（C#）`
- `feat: 增加V2 TCP路径与旧V1质量扩展（兼容）`
- `feat: 增加版本化任务准入与环境V2/终态语义（Python）`
- `feat: 增加E批训练接入准备与离线验证（training/）`
- `docs: 补充P03-T04交付报告与V2契约`

**注意**：工作区仍包含上一轮未提交的 P03-T04 移动奖励/签名诊断改动，请一并审核提交。
