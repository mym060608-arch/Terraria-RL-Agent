# P04-T06：Boss PPO 连续训练

实现完成，等待游戏内人工验收。未启动游戏、未进行真实游戏训练、未 Commit/Push。

## 启动短训

1. 在 tModLoader 开发模组界面编译并重新加载 TerrariaRLBridge。使用软核 `RLTraining` 角色进入已有 `rltraining-arena-v1` 标记世界。保持自动暂停关闭，先不要启动回合。
2. 游戏聊天输入 `/rlbridge start`。
3. PowerShell 在仓库根目录运行：

```powershell
.venv-train\Scripts\python.exe -m training.train_boss --timesteps 256 --checkpoint-every 128
```

4. 等终端提示 TCP 已连接后回到游戏，依次输入 `/rlbridge enable`、`/rlarena train confirm 10`，15 秒内关闭聊天。首次连接等待授权最多 120 秒。`confirm` 与 T05 一样会替换测试角色背包、装备及永久属性。
5. 保持游戏前台，不打开聊天、背包或切换窗口。预期角色组合移动/跳跃/冲刺/射击；每轮死亡或 10 秒超时后自动补装、回位并生成唯一 Boss。偶尔不射击或不移动是初始随机策略的正常表现。

训练输出位于新的 `runs/boss-时间/`：`config.json`、`episodes.csv`、`last.zip` 和 `checkpoints/`。CSV 每轮记录结果、游戏存活秒数、Boss 伤害、累计奖励。控制台显示 `Boss episode` 与 PPO 统计；输出已被现有 Git 忽略规则排除。256 步预计约一分钟以上，取决于帧率；PPO 按 128 步 rollout 向上取整总步数。这里的时长不是已测性能。

继续训练时重新按上述连接和授权顺序操作：

```powershell
.venv-train\Scripts\python.exe -m training.train_boss --timesteps 10000 --resume runs\boss-实际时间\last.zip
```

默认 CPU、seed=42、12 游戏帧/动作、PPO 128 步采样、batch=64、4 epochs。`--resume` 恢复模型和优化器，开始新的游戏回合及日志，不恢复世界状态或未完成 rollout。结束或异常会关闭连接并保存当前模型；异常保存不代表模型已有效训练。NumPad3 急停，失焦/断线/UI 安全停止均保留；安全中断后必须重新运行并在游戏授权。

## 接口与奖励

- 原 `TerrariaEnv` 和动作类型 11 保持不变。新增类型 14 战斗动作、15 回合 reset 请求；沿用现有身份验证、动作时限和单客户端 TCP。
- `MultiDiscrete([3,2,2,3,2])`：左/停/右、跳跃、射击、Boss 方向偏角 -0.15/0/+0.15 弧度、原生方向双击冲刺。瞄准以该回合 Boss 的中心为基准，不读取真实鼠标来决定弹道。使用 [ModPlayer 官方射击与自动连射钩子](https://docs.tmodloader.net/docs/stable/class_mod_player.html)，保留火枪弹药、伤害、冷却。
- T05 状态接口追加同帧的 12 维紧凑战斗观测：生命比例、玩家速度、Boss 相对位置及速度、Boss 生命比例、冲刺冷却、武器冷却、回合时间比例、死亡标记。位置除以 1000、速度除以 20、冷却除以 60。原 V1/V2 观测布局不变。
- 胜利 +1；死亡、超时或 Boss 消失 -1。仅该 Boss 的生命历史最低值增量提供 `0.2 × 新伤害 / 初始最大生命`，整轮至多 +0.2，不计小史莱姆，不反复奖励回血后的重复伤害。超时返回 truncated，死亡/胜利/消失返回 terminated；安全停止抛错，不伪装成输赢。
- 新命令 `train` 使终态保持到带 session/round 的 reset 握手，重复/旧轮请求不能重复生成 Boss。原 `start confirm` 自动等待三秒下一轮行为保留。游戏仍实时推进，PPO 更新期间可能受伤或结束；终态保存到下一次读取，网络线程仅保活，不执行游戏修改。
- 专属训练世界中，RLTraining 墓碑弹幕在回合外也拦截。旧墓碑每帧预算 8192 格增量清理；大世界在 60 FPS 下全图一轮约 41 秒，低帧率更久。普通世界不启用。

## 验证边界

本机实际 C# 编译、动作/回合和训练世界桩测试、Python 模拟回合及短时 PPO 保存恢复测试用于自动验证。游戏内射击朝向、原生双击冲刺、连续真实回合和加载仍需负责人验收；自动测试不代表已学会击败 Boss。

实际自动验证：正式模组 BuildMod=false 编译通过（1 项既有 AimWeaponSource 警告）；训练世界 90 项、TCP 动作回环 12 项、原 TerrariaEnv 回环 10 项、Boss 环境 4 项（含 CPU PPO 16 步保存后续训 8 步）通过。动作控制新增战斗输入/断线用例也通过。游戏 API 桩验证不代表真实游戏运行。
