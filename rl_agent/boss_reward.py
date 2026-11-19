"""版本化 Boss 奖励；纯标准库，档案浏览无需加载训练依赖。"""

REWARDS = {
    "boss-v1": dict(damage=0.2, victory=1.0, death=-1.0, timeout=-1.0, despawn=-1.0),
    "boss-v2": dict(damage=2.0, victory=3.0, death=-1.0, timeout=-1.0, despawn=-2.0),
}


def reward_parameters(version):
    if version not in REWARDS:
        raise ValueError("incompatible_reward_version")
    return dict(REWARDS[version])


def boss_reward(arena, previous_damage, version):
    params = reward_parameters(version)
    damage = max(0, arena["damage"] - previous_damage)
    reward = params["damage"] * damage / max(1, arena["boss_max_life"])
    if arena["phase"] == "waiting":
        # V1 完整保留旧协议；V2 按真实终态结算，不奖励单纯移动或开枪。
        reward += arena["last_reward"] if version == "boss-v1" else params[arena["result"]]
    return float(reward)
