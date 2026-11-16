"""Observation V2 (observation-v2-1) 固定布局常量。

权威来源：`.ai-scratch/p03-t04/spec/layout-v2.json`（P03-T04 规范，机器可读）；
本文件的偏移/长度/掩码区间/变换信息均由该 JSON 生成，禁止手改数字。
`rl_agent/tests/test_observation_v2.py` 在规范文件存在时会逐项核对本文件。

约定：
- FIELDS 为线上顺序的 (name, offset, length) 元组，offset 为 3487 维扁平索引。
- mask 字段元素顺序与其配对的 values 字段一致（player_*、movement_* 等）。
- DETAIL 只保留生成 TRANSFORM_RANGES 所需的 block/kind/transform/scale。
"""
from __future__ import annotations

SCHEMA = "observation-v2-1"
QUALITY_SCHEMA = "observation-quality-1"
DIMENSION = 3487
DTYPE = "float32-be"


GROUPS = (
    "player",
    "target",
    "aim",
    "weapon",
    "buff",
    "hook",
    "movement",
    "terrain",
    "environment",
    "projectiles",
);

QUALITY_FLAG_ORDER = (
    "read_ok",
    "read_missing",
    "read_error",
    "support_known",
    "support_partial",
    "support_unknown",
    "present",
);

FIELDS = (
    ("quality_flags", 0, 70),
    ("player_values", 70, 6),
    ("player_masks", 76, 6),
    ("target_values", 82, 5),
    ("target_masks", 87, 5),
    ("aim_values", 92, 2),
    ("aim_masks", 94, 2),
    ("weapon_onehot", 96, 11),
    ("weapon_values", 107, 10),
    ("weapon_ammo", 117, 4),
    ("weapon_masks", 121, 10),
    ("buff_values", 131, 25),
    ("hook_values", 156, 6),
    ("hook_masks", 162, 6),
    ("movement_values", 168, 12),
    ("movement_masks", 180, 12),
    ("terrain_solid", 192, 289),
    ("terrain_platform", 481, 289),
    ("terrain_liquid", 770, 1156),
    ("terrain_geometry_known", 1926, 289),
    ("terrain_geometry_error", 2215, 289),
    ("terrain_center_offset", 2504, 2),
    ("terrain_center_offset_mask", 2506, 2),
    ("terrain_support_drop", 2508, 17),
    ("terrain_support_found", 2525, 17),
    ("terrain_support_known", 2542, 17),
    ("environment_hazard", 2559, 289),
    ("environment_hazard_known", 2848, 289),
    ("environment_hazard_error", 3137, 289),
    ("environment_breath_ratio", 3426, 1),
    ("environment_breath_mask", 3427, 1),
    ("projectile_slots", 3428, 48),
    ("projectile_slots_present", 3476, 8),
    ("projectile_overflow", 3484, 1),
    ("projectile_coverage_complete", 3485, 1),
    ("projectile_hazard_unknown", 3486, 1),
);

NAMED_OFFSETS = {
    "quality_flags": (0, 70),
    "player_velocity": (70, 2),
    "player_dead": (73, 1),
    "quality_player_read_ok": (0, 1),
    "quality_player_read_missing": (1, 1),
    "quality_player_read_error": (2, 1),
    "quality_player_support_known": (3, 1),
    "quality_player_support_partial": (4, 1),
    "quality_player_support_unknown": (5, 1),
    "quality_player_present": (6, 1),
    "quality_target_read_ok": (7, 1),
    "quality_target_read_missing": (8, 1),
    "quality_target_read_error": (9, 1),
    "quality_target_support_known": (10, 1),
    "quality_target_support_partial": (11, 1),
    "quality_target_support_unknown": (12, 1),
    "quality_target_present": (13, 1),
    "quality_aim_read_ok": (14, 1),
    "quality_aim_read_missing": (15, 1),
    "quality_aim_read_error": (16, 1),
    "quality_aim_support_known": (17, 1),
    "quality_aim_support_partial": (18, 1),
    "quality_aim_support_unknown": (19, 1),
    "quality_aim_present": (20, 1),
    "quality_weapon_read_ok": (21, 1),
    "quality_weapon_read_missing": (22, 1),
    "quality_weapon_read_error": (23, 1),
    "quality_weapon_support_known": (24, 1),
    "quality_weapon_support_partial": (25, 1),
    "quality_weapon_support_unknown": (26, 1),
    "quality_weapon_present": (27, 1),
    "quality_buff_read_ok": (28, 1),
    "quality_buff_read_missing": (29, 1),
    "quality_buff_read_error": (30, 1),
    "quality_buff_support_known": (31, 1),
    "quality_buff_support_partial": (32, 1),
    "quality_buff_support_unknown": (33, 1),
    "quality_buff_present": (34, 1),
    "quality_hook_read_ok": (35, 1),
    "quality_hook_read_missing": (36, 1),
    "quality_hook_read_error": (37, 1),
    "quality_hook_support_known": (38, 1),
    "quality_hook_support_partial": (39, 1),
    "quality_hook_support_unknown": (40, 1),
    "quality_hook_present": (41, 1),
    "quality_movement_read_ok": (42, 1),
    "quality_movement_read_missing": (43, 1),
    "quality_movement_read_error": (44, 1),
    "quality_movement_support_known": (45, 1),
    "quality_movement_support_partial": (46, 1),
    "quality_movement_support_unknown": (47, 1),
    "quality_movement_present": (48, 1),
    "quality_terrain_read_ok": (49, 1),
    "quality_terrain_read_missing": (50, 1),
    "quality_terrain_read_error": (51, 1),
    "quality_terrain_support_known": (52, 1),
    "quality_terrain_support_partial": (53, 1),
    "quality_terrain_support_unknown": (54, 1),
    "quality_terrain_present": (55, 1),
    "quality_environment_read_ok": (56, 1),
    "quality_environment_read_missing": (57, 1),
    "quality_environment_read_error": (58, 1),
    "quality_environment_support_known": (59, 1),
    "quality_environment_support_partial": (60, 1),
    "quality_environment_support_unknown": (61, 1),
    "quality_environment_present": (62, 1),
    "quality_projectiles_read_ok": (63, 1),
    "quality_projectiles_read_missing": (64, 1),
    "quality_projectiles_read_error": (65, 1),
    "quality_projectiles_support_known": (66, 1),
    "quality_projectiles_support_partial": (67, 1),
    "quality_projectiles_support_unknown": (68, 1),
    "quality_projectiles_present": (69, 1),
    "movement_masks": (180, 12),
    "weapon_onehot": (96, 11),
    "weapon_values": (107, 10),
    "weapon_masks": (121, 10),
    "weapon_ammo": (117, 4),
    "hook_values": (156, 6),
    "hook_masks": (162, 6),
    "target_values": (82, 5),
    "target_masks": (87, 5),
    "aim_values": (92, 2),
    "aim_masks": (94, 2),
    "player_masks": (76, 6),
    "buff_values": (131, 25),
    "terrain_solid": (192, 289),
    "terrain_liquid": (770, 1156),
    "terrain_geometry_known": (1926, 289),
    "terrain_geometry_error": (2215, 289),
    "environment_hazard": (2559, 289),
    "environment_hazard_known": (2848, 289),
    "environment_hazard_error": (3137, 289),
    "projectile_slots": (3428, 48),
    "projectile_slots_present": (3476, 8),
    "projectile_hazard_unknown": (3486, 1),
    "projectile_coverage_complete": (3485, 1),
}

BINARY_MASK_RANGES = (
    ("quality_flags", 0, 70),
    ("player_masks", 76, 6),
    ("target_masks", 87, 5),
    ("aim_masks", 94, 2),
    ("weapon_onehot", 96, 11),
    ("weapon_ammo", 117, 4),
    ("weapon_masks", 121, 10),
    ("buff_binary", 132, 1),
    ("buff_values[2]", 133, 1),
    ("buff_values[3]", 134, 1),
    ("buff_values[4]", 135, 1),
    ("buff_values[5]", 136, 1),
    ("buff_values[6]", 137, 1),
    ("buff_values[7]", 138, 1),
    ("buff_values[8]", 139, 1),
    ("buff_values[9]", 140, 1),
    ("buff_values[10]", 141, 1),
    ("buff_values[11]", 142, 1),
    ("buff_values[12]", 143, 1),
    ("buff_values[13]", 144, 1),
    ("buff_values[14]", 145, 1),
    ("buff_values[16]", 147, 1),
    ("buff_values[18]", 149, 1),
    ("buff_values[20]", 151, 1),
    ("buff_values[22]", 153, 1),
    ("buff_values[24]", 155, 1),
    ("hook_masks", 162, 6),
    ("movement_masks", 180, 12),
    ("terrain_solid", 192, 289),
    ("terrain_platform", 481, 289),
    ("terrain_geometry_known", 1926, 289),
    ("terrain_geometry_error", 2215, 289),
    ("terrain_center_offset_mask", 2506, 2),
    ("terrain_support_found", 2525, 17),
    ("terrain_support_known", 2542, 17),
    ("environment_hazard", 2559, 289),
    ("environment_hazard_known", 2848, 289),
    ("environment_hazard_error", 3137, 289),
    ("environment_breath_mask", 3427, 1),
    ("projectile_slots_present", 3476, 8),
    ("projectile_overflow", 3484, 1),
    ("projectile_coverage_complete", 3485, 1),
    ("projectile_hazard_unknown", 3486, 1),
);

DETAIL = (
    ("quality_flags", 0, 70, "quality", "flags", "identity", None),
    ("player_values", 70, 6, "player", "values", "identity", None),
    ("player_masks", 76, 6, "player", "masks", "identity", None),
    ("target_values", 82, 5, "target", "values", "mixed", None),
    ("target_masks", 87, 5, "target", "masks", "identity", None),
    ("aim_values", 92, 2, "aim", "values", "identity", None),
    ("aim_masks", 94, 2, "aim", "masks", "identity", None),
    ("weapon_onehot", 96, 11, "weapon", "onehot", "identity", None),
    ("weapon_values", 107, 10, "weapon", "values", "mixed", None),
    ("weapon_ammo", 117, 4, "weapon", "onehot", "identity", None),
    ("weapon_masks", 121, 10, "weapon", "masks", "identity", None),
    ("buff_values", 131, 25, "buff", "values", "mixed", None),
    ("hook_values", 156, 6, "hook", "values", "mixed", None),
    ("hook_masks", 162, 6, "hook", "masks", "identity", None),
    ("movement_values", 168, 12, "movement", "values", "mixed", None),
    ("movement_masks", 180, 12, "movement", "masks", "identity", None),
    ("terrain_solid", 192, 289, "terrain", "grid", "identity", None),
    ("terrain_platform", 481, 289, "terrain", "grid", "identity", None),
    ("terrain_liquid", 770, 1156, "terrain", "ratio_grid", "identity", None),
    ("terrain_geometry_known", 1926, 289, "terrain", "mask_grid", "identity", None),
    ("terrain_geometry_error", 2215, 289, "terrain", "mask_grid", "identity", None),
    ("terrain_center_offset", 2504, 2, "terrain", "values", "identity", None),
    ("terrain_center_offset_mask", 2506, 2, "terrain", "masks", "identity", None),
    ("terrain_support_drop", 2508, 17, "terrain", "values", "signed_log", 64),
    ("terrain_support_found", 2525, 17, "terrain", "mask", "identity", None),
    ("terrain_support_known", 2542, 17, "terrain", "mask", "identity", None),
    ("environment_hazard", 2559, 289, "environment", "grid", "identity", None),
    ("environment_hazard_known", 2848, 289, "environment", "mask_grid", "identity", None),
    ("environment_hazard_error", 3137, 289, "environment", "mask_grid", "identity", None),
    ("environment_breath_ratio", 3426, 1, "environment", "value", "identity", None),
    ("environment_breath_mask", 3427, 1, "environment", "mask", "identity", None),
    ("projectile_slots", 3428, 48, "projectiles", "values", "mixed", None),
    ("projectile_slots_present", 3476, 8, "projectiles", "mask", "identity", None),
    ("projectile_overflow", 3484, 1, "projectiles", "mask", "identity", None),
    ("projectile_coverage_complete", 3485, 1, "projectiles", "mask", "identity", None),
    ("projectile_hazard_unknown", 3486, 1, "projectiles", "mask", "identity", None),
);

FIELD_OFFSETS = {name: offset for name, offset, _length in FIELDS}
FIELD_LENGTHS = {name: length for name, _offset, length in FIELDS}
assert len(FIELDS) == 36 and DIMENSION == 3487, "layout-v2 field count mismatch"
assert sum(length for _name, _offset, length in FIELDS) == DIMENSION, "layout-v2 length mismatch"


def field_range(name: str) -> tuple[int, int]:
    """返回字段 (offset, length)；未知字段立即报错，禁止猜测偏移。"""
    try:
        return FIELD_OFFSETS[name], FIELD_LENGTHS[name]
    except KeyError:
        raise KeyError("unknown observation-v2 field: " + str(name)) from None


# 元素顺序（layout-v2.json detail.note / 规范表格）；mask 与配对 values 同序。
PLAYER_ELEMENTS = (
    "player_velocity_x", "player_velocity_y", "player_health_ratio",
    "player_dead", "player_facing", "player_gravity_direction",
)
TARGET_ELEMENTS = (
    "target_relative_position_x", "target_relative_position_y",
    "target_relative_velocity_x", "target_relative_velocity_y", "target_health_ratio",
)
AIM_ELEMENTS = ("aim_direction_x", "aim_direction_y")
WEAPON_CATEGORY = ("empty", "swing_melee", "thrust_melee", "ranged_gun", "magic_projectile", "other_unknown")
WEAPON_MODE = ("swing", "thrust", "projectile", "hybrid", "unknown")
WEAPON_VALUES = (
    "base_use_ticks", "base_animation_ticks", "animation_remaining", "use_remaining",
    "damage", "knockback", "shoot_speed", "range_reach_px", "range_half_angle_rad", "range_width_px",
)
WEAPON_AMMO = ("not_required", "available", "empty", "unknown_or_unsupported")
BUFF_VALUES = (
    "buff_count", "buff_count_mask",
    "buff_effect_move_speed_active", "buff_effect_defense_active", "buff_effect_regen_active",
    "buff_effect_damage_active", "buff_effect_life_max_active", "buff_effect_hazard_immunity_active",
    "buff_effect_move_speed_known", "buff_effect_defense_known", "buff_effect_regen_known",
    "buff_effect_damage_known", "buff_effect_life_max_known", "buff_effect_hazard_immunity_known",
    "buff_effect_unknown_present", "buff_min_remaining_ticks", "buff_min_remaining_ticks_mask",
    "player_move_speed_multiplier", "player_move_speed_multiplier_mask",
    "player_stat_defense", "player_stat_defense_mask", "player_life_max", "player_life_max_mask",
    "player_endurance", "player_endurance_mask",
)
HOOK_ELEMENTS = (
    "hook_equipped", "hook_active", "hook_attached", "hook_anchor_valid",
    "hook_anchor_relative_x", "hook_anchor_relative_y",
)
MOVEMENT_ELEMENTS = (
    "extra_jump_enabled", "extra_jump_available", "dash_enabled", "dash_cooldown_ticks",
    "flight_enabled", "flight_remaining_ratio", "normal_run_speed_cap", "sprint_speed_cap",
    "run_acceleration", "jump_launch_speed", "jump_duration_ticks", "auto_jump_enabled",
)
PROJECTILE_FEATURES = (
    "relative_x", "relative_y", "relative_velocity_x", "relative_velocity_y", "half_width", "half_height",
)
TERRAIN_SIZE = 17
TERRAIN_CELLS = 289
LIQUID_CHANNELS = 4
SUPPORT_COLUMNS = 17
PROJECTILE_SLOTS = 8
PROJECTILE_STRIDE = 6

# 二进制掩码扁平索引（由 BINARY_MASK_RANGES 派生，供解码校验 / preflight / policy）。
MASK_INDICES = tuple(
    sorted(index for _name, offset, length in BINARY_MASK_RANGES for index in range(offset, offset + length))
)
assert len(MASK_INDICES) == len(set(MASK_INDICES)), "overlapping binary mask ranges"
# 非 identity 段（policy 归一化用；从 DETAIL 派生，禁止手写偏移）。
TRANSFORM_RANGES = tuple(
    (name, offset, length, transform, scale)
    for name, offset, length, _block, _kind, transform, scale in DETAIL
    if transform != "identity"
)
QUALITY_GROUP_FLAG_OFFSETS = {group: 7 * index for index, group in enumerate(GROUPS)}


def quality_flag_index(group: str, flag: str) -> int:
    """返回 quality_flags 中某组某标志的扁平索引。"""
    if group not in QUALITY_GROUP_FLAG_OFFSETS:
        raise KeyError("unknown observation-quality group: " + str(group))
    if flag not in QUALITY_FLAG_ORDER:
        raise KeyError("unknown observation-quality flag: " + str(flag))
    return QUALITY_GROUP_FLAG_OFFSETS[group] + QUALITY_FLAG_ORDER.index(flag)


def _element_index(field: str, elements: tuple[str, ...], element: str) -> int:
    offset, length = field_range(field)
    if length != len(elements):
        raise AssertionError(field + " element table mismatch")
    try:
        return offset + elements.index(element)
    except ValueError:
        raise KeyError("unknown " + field + " element: " + str(element)) from None


def player_value_index(element: str) -> int:
    return _element_index("player_values", PLAYER_ELEMENTS, element)


def player_mask_index(element: str) -> int:
    return _element_index("player_masks", PLAYER_ELEMENTS, element)


def target_value_index(element: str) -> int:
    return _element_index("target_values", TARGET_ELEMENTS, element)


def target_mask_index(element: str) -> int:
    return _element_index("target_masks", TARGET_ELEMENTS, element)


def aim_value_index(element: str) -> int:
    return _element_index("aim_values", AIM_ELEMENTS, element)


def aim_mask_index(element: str) -> int:
    return _element_index("aim_masks", AIM_ELEMENTS, element)


def weapon_value_index(element: str) -> int:
    return _element_index("weapon_values", WEAPON_VALUES, element)


def weapon_mask_index(element: str) -> int:
    return _element_index("weapon_masks", WEAPON_VALUES, element)


def hook_value_index(element: str) -> int:
    return _element_index("hook_values", HOOK_ELEMENTS, element)


def hook_mask_index(element: str) -> int:
    return _element_index("hook_masks", HOOK_ELEMENTS, element)


def movement_value_index(element: str) -> int:
    return _element_index("movement_values", MOVEMENT_ELEMENTS, element)


def movement_mask_index(element: str) -> int:
    return _element_index("movement_masks", MOVEMENT_ELEMENTS, element)


def quality_group_flag_range(group: str) -> tuple[int, int]:
    """返回某质量组 7 个标志的 (offset, 7)。"""
    try:
        return QUALITY_GROUP_FLAG_OFFSETS[group], len(QUALITY_FLAG_ORDER)
    except KeyError:
        raise KeyError("unknown observation-quality group: " + str(group)) from None


# MASTER-SPEC §2 的自描述长名称别名（与短名同一对象，供 training/实验配置引用）。
OBSERVATION_V2_SCHEMA = SCHEMA
OBSERVATION_V2_DIMENSION = DIMENSION
OBSERVATION_V2_FIELDS = FIELDS
V2_GROUPS = GROUPS

