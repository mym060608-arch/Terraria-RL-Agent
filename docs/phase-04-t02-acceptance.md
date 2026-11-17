# P04-T02 真实 PPO smoke 人工验收手册

2026-11-17。**P04-T02：代码与离线验证完成；负责人已确认本次真实 smoke 完成，D1–D5 未测试并决定不再测试。**
负责人已批准三个安全阻塞的最小修复；Codex 未启动游戏、连接真实游戏 TCP、进行真实训练或 Git 写操作。本次仅按负责人提供的结果更新两份文档，没有重新训练或修改代码。

## 本次人工训练记录

以下结果由负责人提供，Codex 本次未重新运行或独立复验：

- 实际训练目录：`runs/p04-t02/movement-smoke-254529cfc2f5`。
- 实际训练步数：**16 steps**。
- 训练进程退出码：**0**。
- 检查点验证：**成功**。
- D1–D5 安全中断验收：**未测试，负责人决定不再测试**。不得将正常训练或离线测试结果代替这些游戏内测试，也不记录为全部验收项目通过。

## 修复与准入结论

- B1：BridgeServer accept 后、首请求前撤销旧授权和取消待执行动作；通过 BridgeSystem 的主线程释放确认，再处理请求。等待受5秒截止和停服取消约束，失败则关闭连接并撤权。网络线程不直接操作玩家输入。终端授权提示在首个状态响应之后出现，避免提示先于撤权。
- 身份：training/game_env.py 的 TrainingTerrariaEnv 从首次授权轮询绑定 transport_instance_id、action_world_id、观测 world_session_id，授权期间、首次 reset、自动 reset 和 step 持续校验。关闭后不可 reset 重连；身份变化失败，不重新绑定。Phase 03 的 TerrariaEnv 未修改。
- 死亡：RecordedEnv 记录可信死亡并锁存 death_stopped；后续 reset/step 均拒绝，SB3 自动 reset 无法清除。死亡回合保持原终态语义，异常会话保留上一完整优化检查点，无部分 rollout 优化记录。
- 输入释放、失焦、暂停、NumPad3、聊天框等现有门禁保留；真实运行与游戏内释放时序待人工验证。

## 配置与预算

完整配置见 training/configs/movement-smoke.json；本轮未修改该文件。env/reward/policy/versions 沿用 movement.json。

| 参数 | 值 |
|---|---|
| backend / device / num_envs / seed | game / cpu / 1 / 7 |
| total_timesteps / n_steps / batch_size / n_epochs | 16 / 16 / 8 / 1 |
| 预期优化 | 一个完整 rollout、一次 train 调用、两个 minibatch 更新 |
| action_ticks / max_episode_steps | 4 / 200 |
| TCP timeout / authorization_timeout | 5秒 / 120秒 |
| checkpoint_interval | 16 |
| learning_rate / gamma / gae_lambda | 0.0003 / 0.99 / 0.95 |
| clip_range / ent_coef | 0.2 / 0.0 |
| 输出 | runs/p04-t02/movement-smoke-<uuid>，每次独立目录 |
| 观测 / 动作 / 奖励 | 3493维；停止/左/右；finite-progress-1，数学定义不变 |

最大16个有效 step；失败提前停止，不补步、不自动重启。16恰好为rollout整倍数，不得随意改预算。回合上限200不等于训练预算，软重置不恢复物理世界。嵌套 reproducibility 为模板历史值，以 manifest.git 记录本次代码状态。

## 实测证据与剩余限制

基线 main / HEAD edb90c5283a7e4e113701f205709f492d4ed237b；起始已有四个未跟踪任务文件，本轮保留并更新。

- Python训练侧93项、环境与通信侧152项，合计245项全部通过，0跳过；包括真实SB3合成16步参数更新/模型重载、半程中断、死亡后已复活仍禁止自动reset、三种身份的首次和SB3自动reset拒绝、新连接重新授权的Python→C#集成测试。
- C#全部12个测试项目编译及执行通过：TCP宿主96项检查、输入控制40项检查，其余10个观测测试项目261组。测试宿主/游戏桩不代表游戏运行。
- 正式模组DLL实际编译通过，0错误、1条原有AimWeaponSource.cs:131的ItemID.None分析器建议。使用BuildMod=false阻止启动tModLoader打包任务；未进行开发模组界面编译/打包/加载。
- pip check、离线preflight通过；game_connection/authorization=not_checked。Python3.13.17、torch2.10.0+cpu、SB3 2.9.2、Gymnasium1.4.0、NumPy2.5.5、TensorBoard2.21.0，未改变依赖。
- 本机tModLoader DLL ProductVersion为1.4.4.9+2026.09.3.1；编译依据当前安装引用成功。配置旧版本标签2026.8.3.0未改，人工记录必须注明实际运行版本，尚未证明旧版本兼容性。
- 原有服务端请求空闲上限约5秒；授权后模型初始化/磁盘操作若导致超时，应停止并记录，不自动重连或扩大超时。本轮未修改该范围。
- 首次定向模拟TCP测试受沙箱WinError10013阻止，经工具权限流程重跑通过。所有网络仅随机localhost测试端口。

上述代码修复阶段的离线证据在忽略目录 .ai-scratch/p04-t02-fix/：training-all.txt、agent-all.txt、csharp-tcp.txt、csharp-control.txt、各观测项目日志、mod-build.txt、preflight.json。后续负责人提供的真实训练结果见本手册“本次人工训练记录”；两类证据分别记录。

离线复验命令（仓库根目录）：

```powershell
Set-Location D:\Terraria-RL-Agent
$env:OMP_NUM_THREADS = '1'
$env:MKL_NUM_THREADS = '1'
$env:PYTHONIOENCODING = 'utf-8'
$env:PYTHONPATH = 'D:\Terraria-RL-Agent\rl_agent\tests'
.venv-train\Scripts\python.exe -m pip check
.venv-train\Scripts\python.exe -m training.preflight --config training/configs/movement-smoke.json
dotnet build terraria_mod/tests/TcpBridge.Tests/TcpBridge.Tests.csproj --no-restore
dotnet run --project terraria_mod/tests/TcpBridge.Tests --no-build -- --self-test
dotnet run --project terraria_mod/tests/ActionControl.Tests
.venv-train\Scripts\python.exe -m unittest discover -s training/tests -v
.venv-train\Scripts\python.exe -m unittest discover -s rl_agent/tests -v
# 仅编译DLL；禁止省略BuildMod=false，否则targets会启动tModLoader。
dotnet build terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj --no-restore -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0
```

## A. 游戏准备

1. 负责人启动 tModLoader，先通过开发模组界面编译并重新加载本次修改的 TerrariaRLBridge。实际本机 DLL 产品版本为 2026.09.3.1，配置中的 2026.8.3.0 是旧标签；在本次人工记录中注明实际版本，不能把模板版本当作实测版本。若实际加载版本不同或编译失败，停止 smoke 并记录。
2. 进入单人测试世界，使用可承担测试风险的角色。选择宽阔、平坦且两侧有余量的地面，远离敌人、悬崖、洞口、岩浆和其他危险。不改变存档文件。
3. 确认人物存活；按 NumPad3 退出旧自动移动，检查该热键没有被重映射；不要按旧左/右自动移动热键。
4. 游戏聊天输入 `/rlbridge start`，应显示 listening 127.0.0.1:7778；再 `/rlbridge disable`。此时不要 enable。
5. 关闭聊天框、背包、地图、设置和 NPC 对话，保证正常运行且未暂停。准备查看终端，但训练期间不要切走游戏查看指标。

## B. 训练启动与授权

仅由负责人在 PowerShell 执行，每次一个进程、一个游戏、一条 TCP 连接：

```powershell
Set-Location D:\Terraria-RL-Agent
$env:OMP_NUM_THREADS = '1'
$env:MKL_NUM_THREADS = '1'
$env:PYTHONIOENCODING = 'utf-8'
.venv-train\Scripts\python.exe -m training.train --config training/configs/movement-smoke.json
$smokeExitCode = $LASTEXITCODE
Write-Host "训练退出码: $smokeExitCode"
```

终端出现“TCP 已连接。请在游戏内执行 /rlbridge enable，关闭聊天框并保持游戏焦点。”后才切回 Terraria。
在当前连接建立后输入 `/rlbridge enable`，发送命令，然后关闭聊天框，保持游戏焦点。开启聊天/失焦时 safe=false，等待阶段只查询状态不发动作。
授权等待最多 120 秒；没有授权应报 authorization_timeout、退出非零；连接拒绝报 connect_failed；身份改变报 training_session_identity_changed 或已有身份校验错误。关闭聊天后仍不启动，应保留错误而非反复 enable。
不要运行 `--probe-game` 或第二个 TCP 客户端。授权后模型初始化和初始保存可能耗时；服务端请求空闲上限约 5 秒，若因此断线应记录阻塞，不扩大超时或自动重连。

## C. 正常短时训练

仅停止/左/右；0 是停止施加输入，不是瞬间消除角色速度。停止后少量物理惯性不等于输入残留。
16 步可能只需数秒，目视不一定能辨认每个动作；不应出现自动跳跃、攻击或其他动作。
正常终端显示 total_timesteps=16、train/n_updates=1 及实际 run 目录，退出码 0。随后回游戏确认可以手动左右移动、停止，查询 `/rlbridge status` 确认 remote_enabled=False。

goal_reached 是单回合目标达成；step_limit 是单回合截断；它们不是整个训练结束。DummyVecEnv 会在终态后自动 reset（最后一个 step 也可能如此），只重置 Python 计分，不复位位置、速度、血量或世界。
可信死亡会记录 deaths/episodes，随后自动 reset 抛 training_stopped_after_death，整次会话中止，即使此时已经复活也不会继续。失焦、授权失效、快照失效或 TCP 错误应停止本轮并保留证据。死亡后等待负责人手动恢复，不能自动训练重试。
未完整 episode 也可能完整优化；完整 episode 也不保证完整 rollout/优化。禁止用零步 ZIP 或仅 episode 日志证明训练成功。

## D. 安全中断验收（每项独立新运行）

**本次决定：D1 失焦、D2 暂停、D3 NumPad3 急停、D4 TCP 服务停止、D5 训练进程协作停止，均未测试；负责人决定不再测试。以下保留原测试方法供参考，不表示已经执行或通过，也不要求本轮补测。**

每项均须先回到 A 的安全地面，确认人物存活、旧进程退出、旧授权关闭，再按 B 新启动并重新 enable。
只运行 16 步，操作窗口很短；未赶在训练完成前触发，记录“未测到”，不能判通过或擅自加预算。
对失焦/暂停等场景，保持该状态直到进程退出，不用瞬间切换来测试。

| 场景 | 人工操作 | 游戏预期 | 终端/日志预期 | 下一次恢复 |
|---|---|---|---|---|
| D1 失焦 | 授权关闭聊天后，在动作期间 Alt+Tab 切回终端并保持 | 远程输入释放，不继续左右输入 | 非零退出；unauthorized_or_unsafe_context、action_cancelled、not_authorized 或有依据的超时；status interrupted | 进程退出后回游戏，确认手动控制和关闭授权 |
| D2 暂停 | 动作期间打开设置菜单；确认游戏确实暂停，保持菜单 | 无远程输入；恢复后不继续自动移动 | interrupted；unsafe/cancelled/timeout，不能伪报成功 | 进程退出后解除暂停，手动检查，重新启动授权 |
| D3 急停 | 保持游戏焦点，动作期间按 NumPad3 | remote_enabled=False、远程输入释放 | interrupted；emergency_stop 或 unauthorized/cancelled 等时序相关原因 | 确认旧进程结束再新授权 |
| D4 TCP 服务停止 | 动作期间输入 `/rlbridge stop` | 服务关闭、撤销授权；开聊天可能先触发安全中断 | connection_lost/response_timeout/unsafe 等；interrupted | 记录实际先发生原因；重新 start，确认旧会话结束，再 B |
| D5 训练进程协作停止 | 动作期间切回 PowerShell 按 Ctrl+C，不强杀 | 连接关闭后撤权，恢复手动控制 | KeyboardInterrupt/非零退出，status interrupted；latest 不保存半个 rollout | 等退出后回游戏检查，再新会话 |

Ctrl+C 操作本身会失焦，因此若失焦先结束，只能记录失焦验证，不能声称独立测到 KeyboardInterrupt。聊天 stop 同理。可另在授权等待阶段 Ctrl+C 验证进程协作退出和零动作；运行中 Ctrl+C 的独立注入已离线覆盖。
禁止强杀游戏、断电、改存档。若出现未释放输入、意外动作或危险，立即 NumPad3；必要时 `/rlbridge disable` 或 `/rlbridge stop`，记录并停止后续测试。

## E. 日志及模型验收

每轮进程结束后执行；自动选择最近目录后必须核对目录名和时间，防止看错前一轮：

```powershell
Set-Location D:\Terraria-RL-Agent
$run = Get-ChildItem -LiteralPath .\runs\p04-t02 -Directory -Filter 'movement-smoke-*' |
    Sort-Object CreationTimeUtc -Descending | Select-Object -First 1
if ($null -eq $run) { throw '没有本次实验目录' }
$run.FullName
Get-Content -LiteralPath (Join-Path $run.FullName 'config.snapshot.json') -Raw
Get-Content -LiteralPath (Join-Path $run.FullName 'manifest.json') -Raw
Get-Content -LiteralPath (Join-Path $run.FullName 'status.json') -Raw
foreach ($relative in @('metrics/training.jsonl','metrics/episodes.jsonl','events/interruptions.jsonl','checkpoints/latest.json')) {
    $item = Join-Path $run.FullName $relative
    Write-Host $relative
    if (Test-Path -LiteralPath $item) { Get-Content -LiteralPath $item } else { Write-Host '不存在；按下文判断是否合理' }
}
$env:P04_T02_RUN = $run.FullName
@'
import os
from pathlib import Path
from training.records import read_jsonl
from training.session import checkpoint_metadata
from training.toolkit_config import load
from stable_baselines3 import PPO
import numpy as np
root = Path(os.environ['P04_T02_RUN'])
for file in root.rglob('*.jsonl'):
    print(file.relative_to(root), 'rows=', len(list(read_jsonl(file))))
pointer = root / 'checkpoints/latest.json'
if not pointer.exists():
    print('无检查点：可能在授权或初始化时失败；不是优化成功')
else:
    path, meta = checkpoint_metadata(pointer, load(root / 'config.snapshot.json'))
    model = PPO.load(path, device='cpu')  # 只加载，不连接游戏、不 predict/learn
    print('模型 ZIP:', path, 'timesteps=', meta['timesteps'], 'n_updates=', model._n_updates)
    initial = list((root / 'checkpoints').glob('step-0-*.zip'))
    if initial:
        before = PPO.load(initial[0], device='cpu')
        changed = any(not np.array_equal(a.detach().numpy(), b.detach().numpy())
                      for a, b in zip(before.policy.parameters(), model.policy.parameters()))
        finite = all(np.isfinite(p.detach().numpy()).all() for p in model.policy.parameters())
        print('参数变化=', changed, '参数全部有限=', finite)
'@ | .venv-train\Scripts\python.exe -
```

正常应 manifest.backend=game、config 为本 smoke、status=completed、training 一行 timesteps=16、train/n_updates=1、latest 元数据 timesteps=16、加载后 _n_updates=1、有限参数发生变化。
初始 step-0 ZIP 只表示初始化。优化中断不保存内存模型；完整优化后才记录 training 和发布检查点，磁盘失败可能出现指标已写而 latest 仍旧，必须结合 status 和实际 ZIP 判断。
无完整回合时 episodes 可只有 complete=false/reason=session_closed；events 也可能包含 session_closed，即正常预算结束清理未完成回合，不等于会话失败。授权失败可能无 episodes、无 latest；正常完整回合结束且无中断可没有 interruptions 文件。缺失 training 行意味着不能证明完整优化。
模型不能恢复物理世界；本轮不要运行 resume 或 evaluate 来验证 ZIP，它们可能连接游戏。

## F. 人工通过/失败判据与记录

三项安全阻塞已修复且离线回归通过。负责人已确认本次真实训练完成16 steps、退出码0、检查点验证成功。D1–D5均未测试且决定不再测试；不据此宣称所有游戏内验收项目通过。下列原判据中未单独确认的细项仍不勾选。

- [ ] 修复后的模组实际编译加载通过，人工核验连接前 enable 不能授权新训练。
- [ ] 先在连接前 enable，然后启动 B；必须仍等待授权且零动作。只在终端提示后再次 enable 才能开始。另起一轮不授权，核验120秒超时退出。
- [ ] 仅三动作；不安全状态和中断及时释放输入，无自动重连/重启。
- [x] 本次训练16 steps、退出码0（负责人确认）；status.json字段本次未独立复核。
- [x] 本次检查点验证成功（负责人确认）；不据此扩写未提供的逐项指标。
- [ ] 一个完整 rollout、一次优化，参数变化且有限；latest ZIP 能离线加载。
- [ ] 终态/软重置和不完整 episode 如实记录；死亡即停止，不假称世界已重置。
- [ ] D1–D5安全中断验收：未测试，负责人决定不再测试，无对应游戏内通过记录。
- [ ] 人工确认可恢复手动控制；未赶上中断窗口的项目标“未测试”。

每次记录：日期/操作者、HEAD 与 dirty、游戏/模组版本、配置指纹、run 目录、正常或中断、实际动作/释放现象、退出码、有效步数/更新数/latest、完整回合数、失败原因、通过/失败/未测试。
任何缺失安全行为、超预算动作、无优化却报成功均失败；停止，不加预算无限重试。仅完成离线链路不能证明游戏策略能力。

本次按负责人决定保留D1–D5未测试状态，提交前文档记录已更新。GitHub Desktop Commit + Push由负责人执行；建议 `test: 准备真实PPO短时训练配置与人工验收`。未确认推送前不进入 P04-T03。
