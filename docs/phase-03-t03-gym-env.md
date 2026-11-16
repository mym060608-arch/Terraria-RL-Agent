# P03-T03 — 最小 Gymnasium 环境与交互闭环

2026-11-16：已实现，自动测试通过；真实游戏烟测和人工验收未测试。等待负责人反馈，不进入 P03-T04，不执行 Commit / Push / Tag。

## 基线与文件

开始时工作区干净，main 与本地 origin/main 均为 `519c0f85604db8cf7d2ac54ed382f5e54dd420df`。未 fetch，未独立核验远端是否有更新。已阅读 AGENTS、README、Phase 02 验收报告、T01/T02 报告，并核对客户端、观测布局、动作状态机及测试。历史 T02 报告仍记人工验收待反馈，本次授权不被改写成历史验收证据。

新增四个文件，无修改、无删除：

| 文件 | 用途 |
|---|---|
| rl_agent/terraria_env.py | TerrariaEnv、EpisodeInterrupted、软重置和串行动作 |
| rl_agent/requirements.txt | 固定本次实测直接依赖版本 |
| rl_agent/tests/test_terraria_env.py | 模拟 TCP 服务及环境测试 |
| docs/phase-03-t03-gym-env.md | 本报告及烟测方案 |

未修改 C#、现有客户端、V1、游戏物理或安装配置。README 的“Gymnasium 尚未实现”属于历史 T01 状态，当前实现状态以本文为准。

## 接口与实现

`TerrariaEnv(port=7778, action_ticks=4, max_episode_steps=200, timeout=5.0)`。

- `reset(seed=None, options=None)` 返回 `(observation, info)`；只支持空 options。
- `step(action)` 返回 `(observation, 0.0, terminated, truncated, info)`；奖励为占位。
- `close()` 可重复调用，关闭 TCP，由既有服务端 EOF 路径撤权、取消动作。主线程随后释放输入，不保证物理速度归零。
- `action_space=Discrete(3)`：0 停止水平输入、1 左、2 右，jump 始终 False。
- `observation_space=Box(-inf, inf, (2755,), float32)`：原样复用 V1 44 字段编码，不缩放、不补零、不删除无效组。现有 decode_snapshot 校验 schema、布局、数据编码和有效性。

reset 首次建立连接，后续正常回合复用连接；验证授权、安全、无在途动作、新鲜有效观测，只重建 Python 回合计数及观测身份基线。seed 仅初始化 Python RNG，不能使真实游戏复现或复位；不重启、不传送、不改生命、坐标或速度。安全判断仅依据现有门禁与观测有效性，不承诺预测未来危险。

step 查询状态后发送恰好一个 V2 动作，在同一 socket 每 20ms 串行轮询。received 仅为回执；严格核对 action_id、transport_instance_id、action_world_id 及 applied_ticks 单调性。只有 completed 且实际 Tick 数匹配请求才继续；cancelled 即使已执行部分 Tick，也中断且不重试。

V1/V2 没有原子动作/观测配对接口。动作完成后先读一份缓存作为屏障，再取同世界、序号严格递增的观测，并复查动作状态。reset 同样等待屏障后的新采样。这增加一次观测等待，不保证固定帧间隔或精确动作结束帧。

服务端 750ms 动作期限、250ms 主线程安全心跳均保持原样；Python 轮询不会刷新该心跳。动作终态轮询预算为 1 秒，单个在途请求仍受 timeout（默认及上限 5 秒）约束，所以不是硬实时 1 秒截止。新观测等待预算为 timeout，最后一次在途请求可能延长总等待。服务端 5 秒 TCP 超时不变；两次调用间空闲过久可能断线。没有后台保活、自动 enable、自动重连或动作队列，只支持单客户端、单线程串行调用。

## 结束与故障语义

| 情形 | 结果 |
|---|---|
| 动作完成且有有效新观测，未达上限 | terminated=False、truncated=False |
| 达步数上限且有有效新观测 | truncated=True，end_reason=step_limit，下一次必须 reset |
| 动作完成、有有效新观测，但最后复查失去安全/授权 | truncated=True，end_reason=unsafe_context |
| 取消、拒绝、超时、断线、身份变化、无/无效观测 | 关闭连接、回合失效；step 抛 EpisodeInterrupted，无 transition |
| 死亡 | V1 明确把死亡样本标记为不可用，因此中断并抛异常，不补造终态向量 |
| 结束或失效后直接 step | EpisodeInterrupted(reset_required) |
| 非法动作 | ValueError，不发请求，现有回合保留 |

当前任务没有成功终态；成功返回的 terminated 均为 False。真实死亡无法提供完整有效终态，因此不拿旧观测或补零实现 terminated=True。reset 故障可能抛 EpisodeInterrupted 或现有 ConnectionError/BridgeTimeout/ProtocolError，并关闭连接。

调用方必须停止采集、丢弃失败的本次 step，不得捕获异常后将上一观测包装成训练数据。恢复需要显式 reset，并在撤权后由负责人游戏内重新 enable；不能续接旧回合。尚不保证 PPO 故障自动恢复，这留待后续任务。

info 包含 soft_reset、reward_placeholder、episode_steps、observation_metadata、action_status，保留真实状态及 applied_ticks。

## 测试结果

项目 .venv 原先没有 Gymnasium。本次仅安装项目依赖：Gymnasium 1.4.0、NumPy 2.5.5；传递依赖为 cloudpickle 3.1.2、typing-extensions 4.16.0、farama-notifications 0.0.6。未安装训练框架或全局依赖；后续 SB3 兼容性未验证。pip check 通过。

| 检查 | 结果 |
|---|---|
| Python 全部回归 | 29/29 通过（原有 21 + 新增 8）；死亡语义修订后新增 8 再次通过 |
| Gymnasium 接口 | reset 返回契约及 passive step 检查通过；不声称满足确定性世界复位检查 |
| 模拟正常闭环 | 三动作映射、float32/2755、44 字段、零奖励、步数截断、同连接软重置、幂等关闭、非法动作通过 |
| 模拟故障 | 未授权、不安全、无快照、无效/重复快照、死亡、取消、服务端超时、TCP 超时/断线、动作世界/服务实例/观测 session 变化、错误 action_id/applied_ticks、拒绝、无终态均通过 |
| C# TCP 宿主编译 | 0 警告、0 错误；不是正式模组游戏编译 |
| Phase 02 九工程 | 193 组通过（合成/替身） |
| ActionControl.Tests | 39 项通过（合成控制器） |
| TCP mailbox | 4 项通过 |
| Python py_compile、git diff --check | 通过 |
| 正式模组编译、真实游戏、人工验收 | 本次未测试 |

测试初期修正了 Gymnasium 检查器导入名称。沙箱网络限制使首次安装及回环测试失败，获准执行联网安装和本地 TCP 测试后通过。沙箱内 Python 启动器仍有历史 `Failed to find real location` 提示，解释器实际可运行；未重建环境。

复现（项目根目录 PowerShell）：

```powershell
.venv/Scripts/python.exe -m pip install -r rl_agent/requirements.txt
dotnet build terraria_mod/tests/TcpBridge.Tests --no-restore
.venv/Scripts/python.exe -m unittest discover -s rl_agent/tests -v
dotnet run --project terraria_mod/tests/TcpBridge.Tests --no-build -- --self-test
$projects = 'PlayerObservation.Tests','TargetObservation.Tests','AimWeaponObservation.Tests','HookObservation.Tests','MovementObservation.Tests','TerrainObservation.Tests','EnvironmentObservation.Tests','ProjectileObservation.Tests','ObservationV1.Tests','ActionControl.Tests'
foreach ($project in $projects) {
    dotnet run --project "terraria_mod/tests/$project" -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Failed: $project" }
}
```

## 最小真实游戏烟测及使用示例

负责人执行，下列全部未测试。使用既有 Phase 02 支持的配装及安全平地，确认 V1 sample_usable；不能修改签名或关闭安全保护来强行通过。

1. 游戏开发模组界面确认已有模组编译加载正常，进入单人世界。
2. 手动 `/rlbridge start`、`/rlbridge enable`，关闭聊天。运行下面脚本后在 5 秒内切回游戏并保持焦点。
3. 观察短暂左、停止输入、右、停止输入，无瞬移或持续输入；输出应为 (2755,)、float32、completed、实际 Tick 数，最后一步 truncated=True。
4. finally 关闭连接后验证手动恢复。再运行前重新 enable。
5. 另一次单动作期间按 NumPad3 或打开背包，应中断、无伪造样本，并恢复手动。若动作已经自然完成，需重试该场景，不能当作急停成功。
6. 另一次运行中退出世界/断开服务，验证回合中断、不自动重连/续行。记录输出、游戏日志与逐项结论。

```powershell
@'
import time
from rl_agent.terraria_env import TerrariaEnv

time.sleep(5)  # 留出切回游戏并关闭 UI 的时间
with TerrariaEnv(action_ticks=4, max_episode_steps=4) as env:
    obs, info = env.reset(seed=42)
    print("reset", obs.shape, obs.dtype, info, flush=True)
    for action in (1, 0, 2, 0):
        obs, reward, terminated, truncated, info = env.step(action)
        print(action, reward, terminated, truncated, info, flush=True)
        if terminated or truncated:
            break
'@ | .venv/Scripts/python.exe -
```

脚本异常时上下文管理器关闭连接，不捕获故障后续训。动作总时长很短，观察不足可另行重复一次，不启动训练。低帧率、暂停、失焦或观测无效导致明确失败属于安全边界。

## 限制与 Git 建议

未实现移动奖励、目标生成、跳跃动作空间、PPO、自动世界复位或故障自动恢复。历史未知地形/武器导致观测不可用、Ctrl+C 日志问题和模组重载内存警告仍保留。模拟 TCP 不证明真实引擎时序正确。

等待负责人烟测和验收，再由 GitHub Desktop 提交/推送。建议 commit：`feat: 实现最小Gymnasium软重置与串行动作闭环`。未经验收及推送确认不进入 P03-T04。

接口依据：[Gymnasium Env 官方文档](https://gymnasium.farama.org/api/env/)；本地依据：[T01](phase-03-t01-tcp-baseline.md)、[T02](phase-03-t02-action-control.md)、[V1 契约](phase-02-observation-contract.md) 及当前源码。
