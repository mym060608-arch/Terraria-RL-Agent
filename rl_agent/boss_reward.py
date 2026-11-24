"""版本化 Boss 奖励；纯标准库，档案浏览无需加载训练依赖。"""

REWARDS = {
    "boss-v3": dict(damage=2.0, hurt=-1.0, victory=8.0, death=-4.0, timeout=-2.0, despawn=-2.0, step=-0.0002),
    "boss-v1": dict(damage=0.2, victory=1.0, death=-1.0, timeout=-1.0, despawn=-1.0),
    "boss-v2": dict(damage=2.0, victory=3.0, death=-1.0, timeout=-1.0, despawn=-2.0),
}


def reward_parameters(version):
    if version not in REWARDS:
        raise ValueError("incompatible_reward_version")
    return dict(REWARDS[version])


def boss_reward(arena, previous_damage, version):
    if version == "boss-v3":
        raise ValueError("boss-v3 requires a per-round BossRewardV3 ledger")
    params = reward_parameters(version)
    damage = max(0, arena["damage"] - previous_damage)
    reward = params["damage"] * damage / max(1, arena["boss_max_life"])
    if arena["phase"] == "waiting":
        # V1 完整保留旧协议；V2 按真实终态结算，不奖励单纯移动或开枪。
        reward += arena["last_reward"] if version == "boss-v1" else params[arena["result"]]
    return float(reward)


class BossRewardV3:
    """每回合独立账本；累计损血高水位避免恢复、重复快照或计数回退刷奖励。"""
    def __init__(self, arena):
        self.initial = arena["boss_initial_life"]
        self.player_max = arena["player_max_life"]
        if self.initial < 1 or self.player_max < 1:
            raise ValueError("invalid_round_health")
        self.round = arena["round"]
        self.damage = self.loss = self.steps = 0
        self.done = False
        self.parts = dict(boss_damage_reward=0., player_hurt_penalty=0., terminal_reward=0., step_penalty=0.)

    def step(self, arena):
        if arena["round"] != self.round or arena["phase"] not in ("running", "waiting"):
            raise RuntimeError("invalid_reward_round")
        if self.done:
            raise RuntimeError("reward_already_settled")
        damage = min(self.initial, max(self.damage, arena["damage"]))
        loss = max(self.loss, arena["player_life_lost"])
        terminal = 0.
        if arena["phase"] == "waiting":
            terminal = reward_parameters("boss-v3")[arena["result"]]
            self.done = True
        parts = dict(boss_damage_reward=2. * (damage-self.damage)/self.initial,
                     player_hurt_penalty=-(loss-self.loss)/self.player_max,
                     terminal_reward=terminal, step_penalty=-.0002)
        self.damage, self.loss = damage, loss
        self.steps += 1
        for key, value in parts.items():
            self.parts[key] += value
        return sum(parts.values()), dict(self.parts, episode_steps=self.steps,
                                        episode_reward=sum(self.parts.values()))
