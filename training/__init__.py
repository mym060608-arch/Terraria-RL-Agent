"""P03-T04 批次 E：训练接入准备（config / preflight / synthetic / rollout / readiness）。

约束（MASTER-SPEC §10）：
- 仅依赖 Gymnasium 1.4.0 + NumPy 2.5.5，不引入 SB3/PyTorch；训练入口仅为未验证的未来路径。
- 不启动游戏、不启动训练；离线检查使用 `training.synthetic.SyntheticMovementEnv`。
- 运行时版本常量通过 `training.runtime` 惰性解析 `rl_agent` 模块，禁止在训练侧手写布局数字。
"""

__all__: list[str] = []
