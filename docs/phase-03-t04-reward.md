# P03-T04 — 最小移动奖励机制

2026-11-16：代码已实现，自动测试通过；游戏内运行及人工验收**未测试，待负责人验收**。不启动 PPO，不进入下一阶段，不执行 Commit / Push / Tag。

## 1. 基线与范围

开始时工作区干净，分支 main，HEAD 与本地 origin/main 均为 `1025bcda3f032f954e968714ecd06bcfcca1c389`；未 fetch，不据此证明远端实时状态。已阅读 AGENTS、README、T01～T03 报告、Observation V1 契约及相关 Python 实现和测试。当前任务卡明确 T03 已验收并授权 T04；历史 README/T03 报告的旧进度不覆盖当前授权，也不补造历史验收证据。

实测 Python 3.13.17、Gymnasium 1.4.0、NumPy 2.5.5。未安装或改变依赖。只改 Python 环境、奖励、测试和本文；C#、游戏物理、TCP V1/V2、44 字段/2755 维向量、配置签名及安全门禁保持现有契约。

## 2. 目标、公式与配置

目标为从本次 reset 的有效玩家中心横坐标 `x0` 出发，向固定方向走到有限距离 D。默认向右 160 px；到达或越过目标即成功。使用已有元数据 `player_center_world[0]`（世界 px，右为正），不从动作、朝向或归一化速度推算位移。

对每个成功验证的 step：

```text
dx_t = x_t - x_(t-1)
p_t = clip(direction * (x_t - x0) / D, 0, 1)
b_0 = 0
b_t = max(b_(t-1), p_t)
r_t = b_t - b_(t-1)
```

其中 p 是当前目标进度，b 是本回合最大已到达进度。唯一奖励组成是 `new_progress`；无存活奖励、动作奖励、成功额外奖金或时间惩罚。累计奖励严格望远镜求和为 b，理论范围 [0,1]，浮点比较允许舍入误差。达到目标共计 1，目标外多走不额外计分。

- 正向首次探索新区间：按新进度奖励。
- 后退：当前进度降低、奖励为 0；再次回到已达到位置仍为 0。无显式后退惩罚，避免加入不必要权重。
- 静止或对墙持续按键：dx=0，奖励为 0。
- 停止输入、反向按键时仍存在正向惯性：按实际位置计分，仅越过历史最大进度部分有奖励。停止输入不等于速度为零。
- 左右反复往返：旧区间不能重复计分。每个软重置新回合重新设目标和计分；此机制不保证跨回合得分不能累加，调用方不得把多个 reset 当一个回合。

配置入口：

```python
from rl_agent.movement_reward import MovementRewardConfig
from rl_agent.terraria_env import TerrariaEnv

env = TerrariaEnv(reward_config=MovementRewardConfig(
    direction=1, target_distance_px=160.0, max_step_displacement_px=256.0))
```

配置为冻结 dataclass，direction 仅整数 ±1，距离和位移阈值必须有限且为正，不接受布尔值。默认回合上限仍为 200，动作仍为 0 停止输入/1 左/2 右，默认 4 Tick。reset 只重设 Python 奖励基线及计数，不复位世界、位置、速度、生命或装备。

## 3. 异常位移与回合语义

当 `abs(dx)>max_step_displacement_px` 时抛 `MovementAnomaly`，环境转换为 `EpisodeInterrupted`，关闭连接、使回合失效；不返回五元组、不更新进度或有效步数。异常对象的 `diagnostics` 保留前后坐标、原始位移、阈值和异常标记。恰好等于阈值可接受。非有限位置也拒绝（实际 TCP 解码通常更早拒绝）。

这里采用**拒绝整步**，避免把异常位移裁剪后伪装成正常移动或将被裁掉的进度在后续静止 step 补发。256 px 是可配置的工程防护阈值，未做游戏内标定，不是已验证物理速度上限；低于阈值的传送/击退无法仅靠位置可靠辨别。过大的采样间隔或合法高速移动也可能超限，应记录后人工判断，不能自动放宽阈值。game_tick 按契约仅用于诊断，不当作有效物理 Tick 数。

| 情形 | 返回或异常 |
|---|---|
| 有效新观测、完成动作、安全授权仍有效、未达目标或上限 | terminated=False，truncated=False，end_reason=None |
| 有效到达目标 | terminated=True，truncated=False，end_reason=goal_reached |
| 未达目标、达到有效步数上限 | terminated=False，truncated=True，end_reason=step_limit |
| 同一步到目标且达到上限 | 成功优先：terminated=True，truncated=False |
| 取消、拒绝、超时、断线、安全/授权失效、身份变化、无效/缺失观测 | EpisodeInterrupted；无有效 transition |
| 死亡 | 沿用 V1 不可用观测规则，抛异常；不补零、不用旧观测伪造有效终态 |
| 异常位移 | EpisodeInterrupted，附异常诊断；无有效 transition |
| 回合结束/中断后继续 step | reset_required |

特意收紧 T03 的一个行为：最后一次动作状态复查发现 unsafe/disabled 时，原先返回 unsafe_context 截断；现在按任务卡要求抛异常，且优先于目标成功与步数上限。其余串行轮询、新鲜观测屏障、身份核验、显式 reset、禁止自动重连行为保持。

调用方只有在 step 正常返回后才能追加轨迹。失败的 step 即使已经在游戏执行部分动作也必须丢弃，不捕获异常后用旧观测、零奖励或伪造终态补一条。已返回的有效前缀不因本次失败自动变成完整回合；未来采集器如何保存中断前缀未在本任务实现。

## 4. info 诊断

保留 `soft_reset`、`episode_steps`、`observation_metadata`、`action_status`；`reward_placeholder` 改为 False。新增字段同时用于 reset 和有效 step（reset 奖励组成、位移、进度均为 0）：

| 字段 | 含义 |
|---|---|
| reward_components.new_progress | 唯一奖励组成，等于返回 reward |
| displacement_px / directed_displacement_px | 实际横向位移 / 沿目标方向位移 |
| start_x_px / position_x_px / target_x_px | 本回合起点、当前位置、目标世界横坐标 |
| target_direction / target_distance_px | 固定目标配置 |
| progress / best_progress | 当前裁剪进度 / 历史最大进度 |
| max_step_displacement_px / displacement_anomaly | 阈值 / 有效 step 始终 False；异常走 exception.diagnostics |
| goal_reached / end_reason | 是否达到目标 / None、goal_reached、step_limit |

异常无 info 返回，用异常消息及可选 diagnostics 表达原因，不把失败包装为有效 transition。所有诊断不进入 2755 维向量。

## 5. 逐文件变更

| 文件 | 操作及原因 |
|---|---|
| rl_agent/movement_reward.py | 新增；独立配置、实际位移校验、有限目标与首次进度奖励 |
| rl_agent/terraria_env.py | 修改；reset/step 接入奖励，成功终态、诊断、异常语义及最后安全复查 |
| rl_agent/tests/test_movement_reward.py | 新增；5 项奖励单测和 4 项模拟 TCP 环境测试（含多个子案例） |
| rl_agent/tests/test_terraria_env.py | 修改；仅扩展合成 Peer 的位置和失败注入能力，原 8 项回归断言保留 |
| docs/phase-03-t04-reward.md | 新增；本交付及人工验收方法 |

无删除；未修改 README 或历史报告，无 Git 操作、训练代码、模型、存档或仓库外文件变更。

## 6. 实际测试结果与复现

| 检查 | 本次结果 |
|---|---|
| Python 全部测试 | **38/38 通过**：T01 11 + T02 10 + T03 8 + T04 9；无跳过 |
| 新增奖励单测 | 前进、后退、停止、回到旧进度、100 次往返、超越目标、左向目标、软重置、阈值双向及边界、非有限输入、非法配置 |
| 新增模拟 TCP 测试 | 原地按键、停止/反向输入下的惯性、诊断求和、2755 维、成功与上限优先级、软重置、步数截断、取消/断线/无效观测/死亡/末次不安全或撤权不提交进度、异常位移诊断 |
| Gymnasium | 原 reset 返回契约及 passive step 检查通过；不宣称确定性世界复位 |
| C# TCP 宿主编译 | 通过，0 警告 / 0 错误 |
| C# ActionControl.Tests | 39 passed，0 failed，0 skipped |
| TCP mailbox 自测 | 4 项通过 |
| Python py_compile、git diff --check | 通过；Git 仅提示已有 CRLF 转换规则 |
| 正式模组编译/游戏内运行/人工验收 | **未测试**，本次无 C# 修改 |

首次沙箱内回环连接被 WinError 10013 阻止，导致网络测试失败；最小 socket 复核确认权限原因。获工具权限批准后重新执行全部 Python 测试，7.195 秒、38 项全部通过。沙箱 Python 启动器仍有历史 `Failed to find real location` 提示，解释器可运行；未重装环境。未运行无关 Phase 02 全量回归。

在仓库根目录 PowerShell 执行（依赖已存在，无须安装）：

```powershell
dotnet build terraria_mod/tests/TcpBridge.Tests --no-restore -v quiet
.venv/Scripts/python.exe -m unittest discover -s rl_agent/tests -v
dotnet run --project terraria_mod/tests/ActionControl.Tests --no-restore
dotnet run --project terraria_mod/tests/TcpBridge.Tests --no-build -- --self-test
.venv/Scripts/python.exe -m py_compile rl_agent/movement_reward.py rl_agent/terraria_env.py rl_agent/tests/test_movement_reward.py rl_agent/tests/test_terraria_env.py
git diff --check
```

## 7. 最小游戏内人工验收（未执行）

负责人使用现有受支持配装、有效 V1 观测和安全平地，不更改世界或关闭门禁。在游戏中手动 `/rlbridge start`、`/rlbridge enable`，关闭聊天，运行脚本后 5 秒内切回游戏。每次结束后检查恢复手动；断线后再次运行需重新 enable。保存 Python 输出及同期游戏日志、实际场景与结论。

在根目录 PowerShell 运行，修改 CASE 分别验收：

```powershell
@'
import time
from rl_agent.movement_reward import MovementRewardConfig
from rl_agent.terraria_env import TerrariaEnv, EpisodeInterrupted

CASE = "goal"  # goal / roundtrip / limit
actions, distance = {
    "goal": ([2] * 40, 160),
    "roundtrip": ([2]*8 + [0]*4 + [1]*8 + [0]*4 + [2]*8, 640),
    "limit": ([0]*3, 160),
}[CASE]
time.sleep(5)
try:
    with TerrariaEnv(max_episode_steps=len(actions),
                     reward_config=MovementRewardConfig(target_distance_px=distance)) as env:
        obs, info = env.reset(seed=42)
        print("reset", obs.shape, obs.dtype, info, flush=True)
        total = 0.0
        for a in actions:
            obs, r, terminated, truncated, info = env.step(a)
            total += r
            print(a, r, total, terminated, truncated,
                  {k: info[k] for k in ("displacement_px", "progress", "best_progress",
                                        "reward_components", "end_reason")}, flush=True)
            if terminated or truncated:
                break
except EpisodeInterrupted as exc:
    print("interrupted: discard failed step", str(exc), exc.diagnostics, flush=True)
'@ | .venv/Scripts/python.exe -
```

1. goal：空旷右侧地面上实际前进时奖励随首次进度增长；达到 160 px，累计约 1，terminated=True、goal_reached；未能走到则只报告真实 step_limit，不视为通过目标项。
2. roundtrip：后退和返回旧区间奖励 0，刷新最大进度才有正值。停止或反向输入时若仍向右滑行，允许新进度奖励；静止后为 0，累计不超过 1。序列不保证回到精确坐标，以日志位移判定。
3. limit：先人工停稳，三次停止输入后 reward=0，truncated=True、step_limit；如初始有惯性则按实际位移检查，不能要求强制零速度。
4. 在已有安全墙边向墙的方向运行短动作，确认实际 dx=0 时无移动奖励。左向目标可设 direction=-1 并把 goal 动作改为 1；不用传送制造场景。
5. 另一次运行中按 NumPad3、打开背包或失焦：应明确中断，无失败 step 返回/后续动作；恢复需显式 reset 和必要的重新授权。若已自然结束则重试，不把该次算作急停验证。
6. 另一次运行中退出世界或停止服务：应中断、不自动重连、不跨世界计分。死亡无需刻意制造损失，自动测试已验证；未实测就保留未测试标记。
7. 异常位移以合成测试验收；不要在游戏传送或改坐标来造异常。如自然出现超限，保留 diagnostics 并停止，由负责人判断是否为阈值问题。

## 8. 已知限制与交付边界

- V1/V2 非原子动作/观测配对，位移覆盖两个成功观测之间的时间，包含轮询等待、惯性及外部影响，不能声称全部由该动作造成。仅看水平坐标不能区分击退、手动移动或小于阈值的传送。
- 目标和历史最大进度仅在 Python/info 中，冻结 V1 向量没有这些状态；不能据此宣称该向量对奖励任务已满足完整 Markov 性或直接适合 PPO。后续训练需另行评审，当前不扩维、不训练。
- 仅水平进度，不保证目标可达、安全路径或避敌能力；不奖励跳跃、不惩罚耗时，可能停滞到上限。到目标不是击败敌人或保证角色静止。
- 软重置会从当前位置建立新目标，不恢复世界。种子不保证游戏可复现，步间停顿/游戏帧率会影响结果；异常阈值尚待真实配装标定。
- 死亡无有效终态、未知地形/武器导致观测不可用、历史 Ctrl+C 日志问题和模组重载内存警告仍保留，未在本任务修复。

完成本任务代码和自动测试后停止，等待负责人游戏内验收。建议验收后由负责人使用 GitHub Desktop 提交：`feat: 实现有限目标移动奖励与回合诊断`。
