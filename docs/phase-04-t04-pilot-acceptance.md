# P04-T04：真实 256-step Pilot 训练验收准备

日期：2026-11-17。状态：**准备完成，等待负责人执行真实训练并提供证据；尚未人工验收。**

## 基线与范围

- 本轮开始工作区干净，`main`、本地远程跟踪引用 `origin/main` 均为 `6aa428ee56048f569fa2b478027148ca505b3169`。已推送状态依据负责人说明和本地引用，未联网刷新远程。
- 已核对 README、P04-T02/T03 文档、训练入口、预检查、会话、报告及服务端超时实现。本轮只新增本手册并更新 README 入口，没有修改训练/C#代码、配置或依赖。
- 真实训练、游戏启动、角色操作、加载模组与游戏内验收全部由负责人执行。仅执行一次新的 pilot，不执行 resume、evaluate、extended 或 probe-game。失败后保留证据，先分析再决定下一次尝试。
- P04-T02 的 D1–D5 均未测试；过去接受剩余风险不代表这些测试通过，本轮不自动安排补测。

## 配置和保存策略

使用原文件 `training/configs/movement-pilot.json`，不另建或改写配置。

| 项目 | 核对结果 |
|---|---|
| backend / device / 环境数 / seed | game / cpu / 1 / 7 |
| total_timesteps / n_steps / batch_size / n_epochs | 256 / 16 / 8 / 1 |
| 动作 / 输入 | 停止、左、右；3493 维策略观测 |
| action_ticks / max_episode_steps | 4 / 200（回合上限不是总训练预算） |
| 请求超时 / 首次授权等待 | 5 秒 / 120 秒 |
| checkpoint_interval / data_level | 64 / standard |
| 输出目录 | `runs/p04-t03/movement-pilot-<uuid>`，沿用 T03 配置，不能误找 `runs/p04-t04` |

授权成功后保存初始 ZIP；完整优化后按距上次保存至少 64 步或训练回合均值改善保存；正常完成后再保存最终 ZIP。改善保存会重置间隔起点，因此不要求恰好只有 64/128/192/256 四份。最多 18 份 ZIP（初始 + 最多16次优化后 + 最终），无自动清理。`latest.json` 指向最后发布的文件；`best-training-reward.json` 不保证指向最终256步模型，也不是独立评估最优模型。

所有产物在 Git 忽略的 `runs/`，本任务离线证据在 `.ai-scratch/p04-t04/`；已核验忽略规则。准备时 D 盘可用约 532 GiB，需在执行时重新检查。轨迹10MiB限制只适用于 detailed 轨迹，不是整个 run 的空间上限。

嵌套 experiment 的名称、代码修订及 tModLoader 版本仍是历史模板；以 `manifest.git`、实际加载版本和人工场景记录追溯。T02 曾记录 DLL 2026.09.3.1，不将它当成本次已验证版本。软 reset 不复位位置、速度、血量或世界。

## A. 负责人执行前的离线命令

在同一个 PowerShell 窗口按 A、C、D 顺序执行。A 不连接游戏；任何检查失败都停止，不安装或升级依赖。

```powershell
Set-Location D:\Terraria-RL-Agent
$env:OMP_NUM_THREADS = '1'
$env:MKL_NUM_THREADS = '1'
$env:PYTHONIOENCODING = 'utf-8'
$env:PYTHONDONTWRITEBYTECODE = '1'
$pilotEvidence = Join-Path $PWD ('.ai-scratch/p04-t04/manual-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $pilotEvidence -ErrorAction Stop | Out-Null
git status --short --branch
git rev-parse HEAD
Get-PSDrive D | Select-Object Used,Free
Start-Transcript -Path (Join-Path $pilotEvidence 'preflight-console.txt') -ErrorAction Stop
try {
    .venv-train\Scripts\python.exe -m pip check
    if ($LASTEXITCODE -ne 0) { throw '依赖检查失败，停止' }
    .venv-train\Scripts\python.exe -m training.preflight --config training/configs/movement-pilot.json
    if ($LASTEXITCODE -ne 0) { throw '离线预检查失败，停止' }
} finally { Stop-Transcript }
```

须同时看到 `offline.ok=true`、`framework_installed=true`、`output_parent_writable=true`；`game_connection/authorization=not_checked` 正常，不能当作游戏准入通过。保留本手册造成的文档 dirty 状态，不回退用户修改；若还有不明代码/配置差异，先核对后再训练。

## B. 游戏内准备（仅负责人）

1. 启动 tModLoader，确认加载的是 P04-T03 基线对应的 TerrariaRLBridge；必要时通过开发模组界面编译并重新加载。记录实际 Terraria/tModLoader 版本和编译加载结果。本轮 Codex 未编译、未加载。
2. 进入单人测试世界，人物存活，选择宽阔安全平地，两侧留足256步随机移动余量，远离敌人、洞穴、悬崖和岩浆。记录角色装备、地形、起点、日期和操作者。
3. 确认旧 Python 客户端已退出；按 NumPad3 关闭旧自动控制，核对急停热键未重映射，不按旧左右自动移动热键。
4. 聊天输入 `/rlbridge start`，确认监听 `127.0.0.1:7778`；再输入 `/rlbridge disable`。此时不要 enable。
5. 关闭聊天、背包、地图、设置和对话；准备执行 C。训练期间保持游戏焦点，不切到终端查看进度，不另开 TCP 客户端。

## C. 真实训练（仅负责人执行一次）

下列命令会连接真实游戏；前两节完成后才执行。

```powershell
Start-Transcript -Path (Join-Path $pilotEvidence 'training-console.txt') -ErrorAction Stop
$pilotStarted = Get-Date
$pilotExitCode = $null
try {
    .venv-train\Scripts\python.exe -u -m training.train --config training/configs/movement-pilot.json
    $pilotExitCode = $LASTEXITCODE
    Write-Host "Pilot 退出码: $pilotExitCode"
} finally {
    [ordered]@{started=$pilotStarted.ToString('o'); ended=(Get-Date).ToString('o'); exit_code=$pilotExitCode} |
        ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $pilotEvidence 'execution.json')
    Stop-Transcript
}
```

看到“TCP 已连接。请在游戏内执行 /rlbridge enable，关闭聊天框并保持游戏焦点。”后，负责人切回游戏，输入 `/rlbridge enable` 并关闭聊天。首次等待上限120秒；无授权或门禁失败应非零退出，不反复 enable、不重连、不补步。

只允许停止/左/右，不应自动跳跃或攻击。发现危险、异常动作或输入不释放，立即 NumPad3，必要时 `/rlbridge disable` 或 `/rlbridge stop`，停止本轮并记录。正常结束后由负责人确认手动左右移动恢复，再查询 `/rlbridge status`，记录 `remote_enabled=False`。停止输入后仍有少量物理惯性不能单凭目视判为输入残留。

## D. 进程结束后的离线证据采集

保留 C 的退出码及控制台全部输出。成功时终端末行会打印实际 run 路径；失败时可用以下只读命令找出本次新建目录并与时间对应，**不要自动把最近一次成功目录当成本次目录**。

```powershell
Get-ChildItem -LiteralPath .\runs\p04-t03 -Directory -Filter 'movement-pilot-*' |
    Sort-Object CreationTimeUtc -Descending | Select-Object Name,CreationTimeUtc,FullName
$pilotRun = Read-Host '粘贴本次实际 movement-pilot 目录完整路径'
if (-not (Test-Path -LiteralPath $pilotRun -PathType Container)) { throw '本次目录不存在' }
Start-Transcript -Path (Join-Path $pilotEvidence 'offline-analysis.txt') -ErrorAction Stop
try {
    .venv-train\Scripts\python.exe -m evaluation.report $pilotRun
    Write-Host "报告退出码: $LASTEXITCODE"
    .venv-train\Scripts\python.exe -m training.preflight --config (Join-Path $pilotRun 'config.snapshot.json') --checkpoint (Join-Path $pilotRun 'checkpoints/latest.json')
    Write-Host "完整 ZIP 验证退出码: $LASTEXITCODE"
} finally { Stop-Transcript }
```

两条分析命令均不连接游戏。授权前失败可能没有检查点；验证失败按原样保留。`evaluation.report` 的 `metadata_validated` 仅检查元数据；必须另有 `preflight --checkpoint` 完整加载成功，不能只看 ZIP 存在。

向 Codex 提供：本次 run 完整路径、`$pilotEvidence` 路径、退出码、游戏现象和实际版本。保留整个 run（包括 config.snapshot、manifest、session-start、status、metrics、events、summaries、checkpoints、TensorBoard）；无需提交到 Git。另保留当前游戏会话的 tModLoader `client.log`，可通过实际安装位置/游戏日志入口定位，在下次启动或重载前保存到本任务证据目录，提供源路径和时间范围。不要猜测默认日志路径，也不要复制人物/世界存档。

## 验收指标（等待实测）

“256个优化步”在本任务指256个已用于完整PPO优化的环境样本步，**不是256次 optimizer.step**。本配置是16次 train 调用 × 每次1 epoch × 每epoch2 minibatch，即32次 minibatch 更新。

| 证据 | 正常完成要求 | 当前状态 |
|---|---|---|
| execution / status | 退出0；status=completed；人工确认输入释放及授权关闭 | 未测试 |
| manifest / session-start | backend=game，无 parent_checkpoint；起点 timesteps=0、n_updates=0、additional_budget=256 | 未测试 |
| metrics/training.jsonl | 恰好16行；timesteps依次16,32,…,256；train/n_updates依次1,…,16 | 未测试 |
| report | observed_steps=256；optimized_steps_session=256；completed_rollouts_session=16；ppo_epochs_session=16 | 未测试 |
| 动作统计 | action_count_coverage_steps=256；停止/左/右计数和=256，与episodes逐行一致，分布和约为1 | 未测试 |
| 最终检查点 | status.checkpoint与latest指向同一ZIP；完整加载通过；模型num_timesteps=256、_n_updates=16；权重/优化器有限，参数相对step-0发生变化 | 未测试 |
| 原始记录与报告 | JSONL无损坏尾部；回合数、奖励、成功/死亡/截断比例及中断原因按原始记录核对 | 未测试 |

不要求完成16个 episode，也不要求特定成功率或reward阈值。预算结束时 `complete=false/reason=session_closed` 可以是正常清理，零步尾回合也须保留；不能因此删记录或直接判失败。`scope=session` 异常、死亡或断线则要单独解释。训练统计不证明策略能力或泛化。

## 5秒空闲断线专项观察

依据 `Transport/BridgeServer.cs`：默认 `timeoutMs=5000`，每次请求在读取前创建截止时间，涵盖等待请求/处理/响应；新连接的输入释放也有5秒截止。它与Python请求超时5秒、首次授权等待120秒是不同约束。

P04-T03已把模型初始化/加载移到连接之前。授权后的初始ZIP保存、优化、周期/改善保存、TensorBoard和磁盘写入仍可能造成请求空档。**不新增心跳、自动重连、自动授权，不调大超时，不关闭失焦/暂停等门禁。**

负责人观察并记录停顿发生在授权后、首次移动前、训练期间还是结束保存时；不要为了查看终端主动失焦。离线对照：

- 游戏日志 `[P03-T01] connected`、`timeout_or_stop`、`disconnected` 与完整上下文；`timeout_or_stop` 也可能是停服，单条日志不足以证明空闲超时。
- 控制台异常、status.reason、events/interruptions、最后完整优化步数、ZIP内toolkit时间与文件时间。JSONL为UTC，人工记录和日志需标注时区再对齐。
- 大于5秒的相邻优化记录间隔包含采样时间，不能直接当成“连续5秒没有请求”；现有日志没有逐请求时序，无法定位时写“疑似/证据不足”，不伪造精确耗时结论。
- 即使输出256步并保存成功，最终保存期间也可能断线；须结合游戏日志、异常时间及人工释放检查判断，不能仅凭退出0排除该风险。

发生异常保留上一完整检查点和所有失败记录，交回离线分析。不得重试到成功后隐藏失败；仅在证据支持必要修复时做最小修改，修改后重跑相关自动测试，再交负责人验收。

## 本轮准备验证与待填写实测结论

- pip check：通过；离线pilot preflight：通过，依赖齐全、输出父目录可写，游戏连接和授权未检查。
- 当前环境：Python3.13.17、torch2.10.0+cpu、SB3 2.9.2、Gymnasium1.4.0、NumPy2.5.5、TensorBoard2.21.0；未升级。
- 定向自动测试 `PilotTests.test_synthetic_pilot_exact_budget`：1项通过（4.256秒），真实SB3合成256步及ZIP加载/报告计数检查。不是游戏训练；未运行extended或完整回归。
- 以上证据：`.ai-scratch/p04-t04/{pip-check.txt,preflight.json,preflight-stderr.txt,synthetic-pilot.txt}`。Python仍输出既有“Failed to find real location”提示，但本轮三项命令均退出0，未重装或修复环境。
- C#编译、游戏内运行、真实pilot、人工验收：**未测试**。
- D1失焦、D2暂停、D3 NumPad3急停、D4 TCP停服、D5训练进程协作停止：**均未测试**；仅正常结束后的手动控制检查不能替代这些项目。

实测run：待提供。退出码：待提供。异常及5秒风险结论：待证据分析。256/16/16及模型/报告一致性：待验证。最终人工验收：待负责人确认。

任务到此停在人工执行/验收点，不进入下一阶段。建议负责人验收后使用的提交信息：`docs: 准备P04-T04真实256步Pilot训练验收`；本轮未执行 Commit、Push 或 Tag。
