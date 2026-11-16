# P03-T04 Observation V2 与任务准入契约

日期：2026-11-16。状态：**已实现，全部自动测试通过；游戏内人工验收未执行**。本文定义新版本契约；V1 契约 `observation-v1-proposal-3`（44 字段、2755 维）及其语义保持不变，见 [Phase 02 观测契约](phase-02-observation-contract.md)。

## 1. 版本标识

| 标识 | 值 | 说明 |
|---|---|---|
| Observation V2 schema | `observation-v2-1` | 独立 V2 向量与元数据，不覆盖 V1 |
| 质量事实 schema | `observation-quality-1` | V1 扩展与 V2 元数据共用的结构化质量事实 |
| 任务准入 schema | `task-admission-1` | Python 版本的准入合同注册表 |
| 策略观测 schema | `policy-observation-1` | 固定 3493 维策略输入 |
| 归一化版本 | `policy-normalization-1` | 无状态、可复现的逐段变换 |
| V2 请求/响应类型 | 3 / 132（无快照仍 130）；帧版本 1 | 新增路径，V1 类型 1/129 不变 |
| 动作协议 | 帧版本 2，类型 10/11/12，响应 140 | 不变 |

## 2. Observation V2 向量布局

V2 固定维度 **3487**，粗粒度字段 36 个，顺序如下；C# `ObservationV2Assembler.Fields` 与 Python `OBSERVATION_V2_FIELDS` 必须与本文逐项一致，Python 解码时还会与 C# 元数据 `fields` 数组严格比较。

| # | 字段 | offset | length |
|---|---|---|---|
| 0 | quality_flags | 0 | 70 |
| 1 | player_values | 70 | 6 |
| 2 | player_masks | 76 | 6 |
| 3 | target_values | 82 | 5 |
| 4 | target_masks | 87 | 5 |
| 5 | aim_values | 92 | 2 |
| 6 | aim_masks | 94 | 2 |
| 7 | weapon_onehot | 96 | 11 |
| 8 | weapon_values | 107 | 10 |
| 9 | weapon_ammo | 117 | 4 |
| 10 | weapon_masks | 121 | 10 |
| 11 | buff_values | 131 | 25 |
| 12 | hook_values | 156 | 6 |
| 13 | hook_masks | 162 | 6 |
| 14 | movement_values | 168 | 12 |
| 15 | movement_masks | 180 | 12 |
| 16 | terrain_solid | 192 | 289 |
| 17 | terrain_platform | 481 | 289 |
| 18 | terrain_liquid | 770 | 1156 |
| 19 | terrain_geometry_known | 1926 | 289 |
| 20 | terrain_geometry_error | 2215 | 289 |
| 21 | terrain_center_offset | 2504 | 2 |
| 22 | terrain_center_offset_mask | 2506 | 2 |
| 23 | terrain_support_drop | 2508 | 17 |
| 24 | terrain_support_found | 2525 | 17 |
| 25 | terrain_support_known | 2542 | 17 |
| 26 | environment_hazard | 2559 | 289 |
| 27 | environment_hazard_known | 2848 | 289 |
| 28 | environment_hazard_error | 3137 | 289 |
| 29 | environment_breath_ratio | 3426 | 1 |
| 30 | environment_breath_mask | 3427 | 1 |
| 31 | projectile_slots | 3428 | 48 |
| 32 | projectile_slots_present | 3476 | 8 |
| 33 | projectile_overflow | 3484 | 1 |
| 34 | projectile_coverage_complete | 3485 | 1 |
| 35 | projectile_hazard_unknown | 3486 | 1 |

### 2.1 内部元素顺序

- `quality_flags`（70）：组顺序 player, target, aim, weapon, buff, hook, movement, terrain, environment, projectiles；每组 7 个 0/1 标志：`read_ok, read_missing, read_error, support_known, support_partial, support_unknown, present`。
- `player_values` / `player_masks`（各 6）：velocity_x, velocity_y, health_ratio, dead, facing, gravity_direction。
- `target_values` / `target_masks`（各 5）：relative_position_x, relative_position_y, relative_velocity_x, relative_velocity_y, health_ratio。
- `aim_values` / `aim_masks`（各 2）：单位瞄准方向 x, y。
- `weapon_onehot`（11）：类别 6（empty, swing_melee, thrust_melee, ranged_gun, magic_projectile, other_unknown）+ 攻击模式 5（swing, thrust, projectile, hybrid, unknown）。
- `weapon_values` / `weapon_masks`（各 10）：base_use_ticks, base_animation_ticks, animation_remaining, use_remaining, damage, knockback, shoot_speed, range_reach_px, range_half_angle_rad, range_width_px。
- `weapon_ammo`（4）：not_required, available, empty, unknown_or_unsupported。
- `buff_values`（25）：count, count_mask, 6 个效果 active（move_speed, defense, regen, damage, life_max, hazard_immunity）, 6 个效果 known, unknown_effect_present, min_remaining_ticks + mask, move_speed_multiplier + mask, stat_defense + mask, life_max + mask, endurance + mask。
- `hook_values` / `hook_masks`（各 6）：equipped, active, attached, anchor_valid, anchor_relative_x, anchor_relative_y。
- `movement_values` / `movement_masks`（各 12）：extra_jump_enabled, extra_jump_available, dash_enabled, dash_cooldown_ticks, flight_enabled, flight_remaining_ratio, normal_run_speed_cap, sprint_speed_cap, run_acceleration, jump_launch_speed, jump_duration_ticks, auto_jump_enabled。
- `terrain_solid` / `terrain_platform`（289 = 17×17，行优先）：0/1。
- `terrain_liquid`（1156）：通道优先 `k*289 + r*17 + c`，k=水/熔岩/蜂蜜/微光，值为 `LiquidAmount/255`。
- `terrain_geometry_known` / `terrain_geometry_error`（各 289）：逐格 0/1 且互斥；两者皆为 0 = 该格 `unknown`。
- `terrain_center_offset` + mask（各 2）：原始 px（通常 -8..8）。
- `terrain_support_drop`（17，原始 px）与 `terrain_support_found` / `terrain_support_known`（各 17）。
- `environment_hazard` / `environment_hazard_known` / `environment_hazard_error`（各 289）：`known=1` 表示已确认无接触危险；**`known=0` 表示未知，不得当作安全**；`error=1` 为读取异常，与 known 互斥。
- `environment_breath_ratio` + mask（各 1）。
- `projectile_slots`（48 = 8 槽 × 6：relative_x, relative_y, relative_velocity_x, relative_velocity_y, half_width, half_height）；`projectile_slots_present`（8）；`projectile_overflow`、`projectile_coverage_complete`、`projectile_hazard_unknown`（各 1）。`coverage_complete=0` 或 `hazard_unknown=1` 表示威胁覆盖不完整，不得当作无危险。

### 2.2 合法性要求

1. 所有向量值必须是有限 float32；非有限/非法读数不写入向量，对应 mask=0，并通过质量事实给出稳定原因码。
2. `unknown`（掩码 0、无错误）、`missing`（未采集/上下文缺失）、`error`（读取异常/非法值）、`absent`（已确认不存在，present=0 且掩码 0）四者必须可区分，不得合并为“安全/零值”。
3. overflow 必须保留（投射物超过 8 槽时 `overflow=1`）；不得用 0 填充冒充无实体。
4. 维度恒定，不随装备、Buff、武器、敌人或地形变化。

## 3. 质量事实（observation-quality-1）

V1 元数据 JSON 追加键 `quality_schema` 与 `quality`；V2 元数据使用同一对象。顶层结构：

```json
{
  "quality_schema": "observation-quality-1",
  "quality": {
    "capture_fault": false,
    "capture_fault_codes": [],
    "context": {"alive": true, "input_available": true, "lifecycle_normal": true},
    "fingerprint": {"version": "equipment-v1", "value": "equipment-v1:<hex>"},
    "groups": {
      "player": {"read_status": "ok|missing|error", "support_status": "known|partial|unknown", "present": true, "reason_codes": []}
    },
    "weapon": {"read_ok": true, "measurement_valid": true, "measurement_reason_codes": [], "profile_id": "musket", "profile_matches": true, "profile_differences": []},
    "movement": {"read_ok": true, "field_known": [true], "supported_sources": [], "unsupported_sources": [], "reason_codes": []},
    "terrain": {"cells_total": 289, "cells_known": 289, "cells_unknown": 0, "cells_error": 0},
    "environment": {"cells_total": 289, "cells_known": 289, "cells_unknown": 0, "cells_error": 0},
    "target": {"read_ok": true, "scan_complete": true, "present": false},
    "projectiles": {"read_ok": true, "coverage_complete": true, "unsupported_count": 0, "overflow": false}
  }
}
```

- `groups` 必须恰好 10 个键，顺序同 §2.1；`reason_codes` 为稳定英文代码。
- `capture_fault`（V2 语义）只表示**核心采样故障**（player 组 read!=ok 或组装/身份结构失败）；可选组 `read_status=error` 不自动提升为全局故障，由任务准入按合同处理。V1 快照中原有 `capture_fault` 字段保持旧语义，两者不可混用。
- `fingerprint.version` 固定 `equipment-v1`，`value` 与旧签名算法完全一致；它只用于实验追溯和旧固定配装的**可选**约束，不再是通用样本有效性条件。
- `weapon.profile_differences` 的 `field` 取值：`weapon_type`, `weapon_prefix`, `equipment_signature`, `base_use_ticks`, `base_animation_ticks`。

## 4. 传输

### 4.1 V1 路径（兼容）

- 请求类型 1、响应 129、无快照 130、帧版本 1：**不变**。
- 元数据 JSON 只**追加** `quality_schema`/`quality` 两个键，旧键名称、类型与顺序不变；旧客户端可忽略额外键（T01 兼容规则）。
- 2755 维 float32 向量编码、`sample_usable`/`profile_matches`/`capture_fault` 旧语义不变。

### 4.2 V2 路径（新增）

- 请求：帧版本 1、类型 **3**、无 payload（body 长度 6 字节）。
- 响应：帧版本 1、类型 **132**，payload = 4 字节大端 JSON 长度 + JSON UTF-8 + 3487 个 float32 大端；无快照仍用类型 130 空响应。
- V2 元数据键：`transport_instance_id`, `schema_version`(=observation-v2-1), `dtype`(=float32-be), `dimension`(=3487), `fields`, `world_session_id`, `sample_sequence`, `game_tick`, `player_center_world`, `target_identity`, `active_profile_id`, `legacy_sample_usable`, `legacy_profile_matches`, `legacy_capture_fault`, `invalid_reasons`(10), `quality_schema`, `quality`。
- V2 与 V1 由同一 Tick 的同一原始采样生成，作为不可变 bundle 发布，不允许在请求时重读游戏状态；新鲜度沿用 500ms。

## 5. 任务准入（task-admission-1）

准入是**独立判断**，与“数据可信”“控制许可”分离：

| 合同 | 观测版本 | 规则摘要 |
|---|---|---|
| `legacy-v1-1` | V1 | 与旧 `sample_usable`/`capture_fault` 规则逐项等价，用于旧实验回归 |
| `movement-validation-1` | V1 + quality 扩展 | A 批解阻：其余八组仍按旧严格规则；武器组允许唯一差异为 `equipment_signature`，且要求武器原始测量有效；`capture_fault=false`；可选 `required_fingerprint` 强制旧固定配装 |
| `movement-generalization-1` | V2 | B/C 批泛化：要求 player + movement 组可信、上下文存活/输入可用/生命周期正常；武器/Buff/瞄准/敌人/投射物/地形为可选组，异常只记录到 `ignored_group_errors`，不阻止移动任务；`required_fingerprint` 可选 |

拒绝时返回稳定 `reason_codes`；未知合同/版本不匹配显式拒绝，禁止静默降级。控制许可（本地 enable、NumPad3、失焦/UI、断线撤权、动作超时取消）与准入完全独立。

## 6. 策略观测（policy-observation-1）

`POLICY_DIMENSION = 3493 = 3487 (V2) + 6 (task state)`。任务状态 6 维：`direction, signed_progress, distance_to_target_normalized, best_progress, step_fraction, valid`。归一化 `policy-normalization-1` 为无状态单调变换：掩码/one-hot/比例保持 identity，原始无界量用 `sign(x)*log1p(|x|/scale)`，不截断，输出必须全部有限。维度固定，不随装备变化。

## 7. 兼容性与混用防护

- V1/V2 分别解码；V2 解码要求 schema/dimension/fields 精确匹配，V1 解码路径不接受 V2 元数据。
- 任务合同声明观测版本；环境构造时校验合同与观测版本一致，不匹配即 `ValueError`。
- 布局/语义变化后不得直接加载旧模型/优化器/VecNormalize 统计；旧固定配装实验结果仍标注原实验范围。
- 不强制 `sample_usable=True`、不硬编码装备签名、不忽略真实采集错误。

## 8. 已知限制

- V2 中地形/危险/敌人/投射物仍为局部窗口与白名单覆盖；未知不等于安全，任务必须声明风险容忍策略。
- Buff 效果按已核验的原版 BuffID 白名单分类；未知来源只标记 `unknown_effect`，不推断具体数值。
- 武器类别/攻击模式由 Item 字段与实验 profile 推导，非全部原版武器均已核验；unknown/partial 支持状态如实报告。
- 非原子动作/观测配对、game_tick 不等于物理步数等既有边界仍存在。

## 9. 依据

- 项目内：[P03-T04 架构审查](phase-03-t04-observation-architecture-review.md)、[Observation V1 契约](phase-02-observation-contract.md)、[P03-T03 Gym 环境](phase-03-t03-gym-env.md)、[P03-T04 奖励](phase-03-t04-reward.md)。
- 外部：[Gymnasium Env](https://gymnasium.farama.org/api/env/)、[SB3 VecEnv](https://stable-baselines3.readthedocs.io/en/master/guide/vec_envs.html)。
