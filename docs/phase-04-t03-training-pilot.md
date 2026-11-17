# P04-T03 可控训练扩展与实验评估准备

日期：2026-11-17。基线 `main / 88e8009`，开始时工作区干净。

**离线实现和自动验证完成，待负责人检查；真实 pilot/extended、游戏内人工验收未执行。** 本轮未启动 Terraria、未连接真实游戏 TCP、未修改 C#、奖励、动作、观测协议或游戏门禁，未升级依赖，未 Commit/Push/Tag。P04-T02 真实 smoke 结果沿用负责人提供的基线；D1–D5 仍为未测试，不追加通过结论。

## 预算与检查点策略

| 配置 | 本轮额外步数 | n_steps | batch_size | n_epochs | 完整 rollout / PPO epoch 数 | 定期保存间隔 |
|---|---:|---:|---:|---:|---:|---:|
| movement-smoke.json（原文件未改） | 16 | 16 | 8 | 1 | 1 / 1 | 16 |
| movement-pilot.json | 256 | 16 | 8 | 1 | 16 / 16 | 64 |
| movement-extended.json | 4096 | 16 | 8 | 1 | 256 / 256 | 256 |

三档均单环境、CPU、seed=7、learning_rate=0.0003、gamma=0.99、gae_lambda=0.95、clip_range=0.2、ent_coef=0、action_ticks=4、max_episode_steps=200、3493 维和三动作。保留 smoke 的奖励/环境/版本模板；模板 tModLoader 标签仍是旧版本，不代表当前运行实测版本，负责人记录实际版本。

预算和检查点间隔必须为 n_steps 的正整数倍，batch_size 必须整除 n_steps；真实 game 配置要求 CPU 且每次额外预算不超过 4096。未知参数不会引入多环境、重试或重连。4096 是单次上限，不是累计训练上限；每次恢复仍需明确人工决定。候选预算已通过校验，不能把配置存在理解为真实运行已授权。

每个会话授权成功后保存初始一致状态，完整优化后按间隔或训练回合均值改善保存，完成后再保存最终状态。因此实际文件数可能多于定期保存数；extended 每次最多 258 个 ZIP（初始 + 最多256次优化后 + 最终），没有自动删除或轮转。best-training-reward 只是最近至多100个训练回合均值，不能作为独立评估最优模型。

## 恢复与中断

`training.session.load_checkpoint` 离线核对 ZIP CRC、模型/优化器/RNG 成员、依赖版本、配置契约、seed、3493/3 空间、单环境、PPO 参数、计数及有限参数。必须满足 timesteps 为完整 rollout 倍数且 `_n_updates = timesteps / n_steps * n_epochs`（当前无 target_kl 提前终止）。SB3 `_n_updates` 是 epoch 数，不是 minibatch optimizer.step 次数；本配置每个 epoch 两个 minibatch。

模型和优化器由本机 SB3 ZIP 加载，Python/NumPy/Torch RNG 从同一 ZIP 恢复。只加载可信本地产物，ZIP 内含框架序列化对象，CRC 不是来源认证。损坏/不兼容恢复在任何真实连接授权之前拒绝。支持旧 T02 完整 ZIP，不要求其包含新增日志字段。`checkpoint_metadata` 仅元数据检查；完整核验用 `load_checkpoint` 或 `preflight --checkpoint`。

恢复的 total_timesteps 是**额外预算**；新输出目录的 session-start.json 记录起始累计步数与 epoch。初始化/加载已移到 TCP 授权前，随后仍调用原授权流程；新连接重新人工 enable，服务端/动作世界/观测世界身份锁定保持不变。恢复不继承授权，不恢复位置、速度、血量、世界、环境 RNG 或未完成 rollout，不承诺逐位重现后续轨迹。

可信死亡锁存结束整个会话；失焦、暂停、聊天、急停、断线仍按既有环境中断。不完整 rollout 或优化异常不发布内存模型，仅保留上一致 ZIP。新测试注入在优化已修改参数后抛异常，也确认 latest 保持恢复起点；旧回归继续覆盖部分 rollout、可信死亡、身份变化、授权超时和失败保存。

## 指标与可比性

`python -m evaluation.report runs/<实际目录> [runs/<另一目录>]` 只读 JSONL/元数据，不启动环境。输出：

- 完整 episode 的平均 reward/length；目标达成、死亡、截断、中断比例以全部尝试回合为分母；零回合返回 null。
- 逐回合全量停止(0)/左(1)/右(2)次数及分布，含未完成回合已返回的有效 step；旧 JSONL 无动作计数时返回 null，禁止从抽样轨迹推算全量分布。
- observed_steps 为环境返回并写入回合记录的步数；optimized_steps_session 为完整优化指标减去恢复起点；completed_rollouts_session 为完整优化行数；ppo_epochs_session 为本轮 `_n_updates` 增量。死亡 transition 可已观察但未被优化。
- 状态、中断原因、检查点元数据状态/累计步数。metadata_validated 不等于 ZIP 权重完整验证；缺失检查点是 absent，损坏是 invalid。强杀或断电时未落盘数据无法重建。
- kind 明确区分 training 与 independent_evaluation；历史缺少清单时标 unknown。独立评估另生成 manifest，使用 deterministic=True；训练统计不是独立评估，更不证明泛化。

比较预算需保持奖励、PPO 参数、seed、动作时长、装备、地形、起点和版本一致；报告保留 scenario、experiment 和 PPO 参数供核对。不同 seed 多轮实验应分别报告分布，不挑选单次成功；同一软重置游戏会话会持续改变位置，不能声称起点相同。正常预算结束产生 complete=false/session_closed 记录可能降低全部尝试回合成功率；同时查看完整回合数和步数，不能只比较一个比例。标准独立评估需负责人另行组织固定场景与多 seed，不属于本次真实执行。

## 安全与资源审计

授权等待仍为120秒，仅首次等待；扩大步数不会自动延长授权等待或新增授权租约。训练中安全条件随每条动作核验。服务端 BridgeServer 默认5000ms请求空闲期限保持不变。模型初始化/加载现在先于连接，但授权后的初始保存、优化、周期保存、日志I/O仍可能超过5秒导致断线；本轮没有真实时延证据，不能保证pilot稳定。断线时应保留记录并停止，不使用心跳、重连、自动enable或调大安全超时规避。

standard 日志逐回合写入，death_window=16，轨迹仅 detailed 开启且单文件10MiB封顶；该上限不覆盖全部 JSONL、TensorBoard 或模型 ZIP。步数预算使单次日志有界，但多个会话累积无总磁盘上限。训练前检查磁盘余量与旧 run 大小；磁盘失败按中断处理，不自动清理。`runs/` 默认忽略，已核验模型 ZIP、指标、死亡记录、TensorBoard 和临时证据忽略规则；无需修改 .gitignore。不要将 output_dir 改到可跟踪目录，也不要复制人物/世界文件入实验产物。

## 新克隆与离线预检查

在仓库根目录 PowerShell 执行，已有 `.venv-train` 跳过创建。本轮没有安装/升级；以下为当前已测试版本的重建命令，跨机器安装本轮未测试。

```powershell
py -3.13 -m venv .venv-train
.venv-train\Scripts\python.exe -m pip install -r rl_agent/requirements.txt
.venv-train\Scripts\python.exe -m pip install torch==2.10.0+cpu --index-url https://download.pytorch.org/whl/cpu
.venv-train\Scripts\python.exe -m pip install stable-baselines3==2.9.2 tensorboard==2.21.0
.venv-train\Scripts\python.exe -m pip check
$env:OMP_NUM_THREADS = '1'
$env:MKL_NUM_THREADS = '1'
.venv-train\Scripts\python.exe -m training.preflight --config training/configs/movement-pilot.json
# 只加载可信本地 ZIP，离线核验，不连接游戏；config必须与该模型匹配
.venv-train\Scripts\python.exe -m training.preflight --config training/configs/movement-smoke.json --checkpoint runs/<smoke目录>/checkpoints/latest.json
.venv-train\Scripts\python.exe -m unittest discover -s training/tests -v
.venv-train\Scripts\python.exe -m unittest discover -s rl_agent/tests -v
```

普通 preflight 不需要训练框架即可做合成接口检查；带 checkpoint 的完整加载需要 CPU 训练依赖。不加 `--probe-game`。基础 Gymnasium=1.4.0、NumPy=2.5.5；Python实测3.13.17。

## 实际自动验证

- training 103/103、rl_agent 152/152，通过，无跳过、未删减旧测试；其中新增10项 T03 测试。
- 真实 SB3/PyTorch **合成环境** 256步、16次完整优化；保存/加载与32→64步恢复；权重、优化器状态、RNG 精确核对；坏 ZIP、缺成员、坏RNG、计数错误、seed/参数不匹配及优化中断均通过。
- JSONL 动作统计、报告恢复增量、旧数据未知值、缺失回合、损坏尾部、独立评估标签通过。
- 既有真实 smoke 目录 `runs/p04-t02/movement-smoke-254529cfc2f5` 的 ZIP 本轮仅离线完整加载通过；旧日志报告确认观察16步、完整优化16步、1个epoch，动作计数返回null。证据 `.ai-scratch/p04-t03-legacy-checkpoint.json`、`p04-t03-legacy-report.json`；未重新训练或连接游戏。
- 离线 pilot preflight、pip check 通过。Python 启动输出既有“Failed to find real location”提示，但命令退出0，测试实际完成；没有重装解释器。
- 首次测试受系统临时目录权限限制，改用 `.ai-scratch/p04-t03-temp`；回环模拟TCP受沙箱 WinError10013限制后，经工具权限审核重跑通过。仅连接测试创建的随机 localhost 端口，不是真实游戏。
- 证据在忽略目录 `.ai-scratch/p04-t03-training-final.txt`、`p04-t03-agent-final.txt`、`p04-t03-preflight.json`。C#未改，编译/游戏运行未测试。

## 文件变更

新增：training/configs/movement-pilot.json、movement-extended.json；training/tests/test_training_pilot.py；本文；.ai-handoff/P04-T03-status.md。

修改：training/toolkit_config.py（预算边界）；training/session.py（完整恢复/初始化顺序/起始计数）；training/records.py（全量动作计数）；training/preflight.py（离线完整加载）；evaluation/report.py（指标汇总）；evaluation/evaluate.py（独立评估标识及预先完整加载）；README.md（实际状态和入口）。删除：无。

## 负责人后续人工验收与停止点

先检查差异、离线结果与剩余风险。本轮到此停止；是否启动真实pilot由负责人另行决定，extended仅留配置。若另行批准：

1. 按 T02 验收文档A准备安全平地、存活角色、正确加载模组；记录实际版本、装备/地形/起点、seed和代码状态，确认旧进程退出、旧授权关闭。
2. 负责人运行 `.venv-train\Scripts\python.exe -m training.train --config training/configs/movement-pilot.json`。看到连接提示后才 `/rlbridge enable`，关闭聊天保持焦点；120秒未授权应退出。禁止同时运行 probe/evaluate/第二客户端。
3. 正常应本轮256步、16个完整rollout/epoch、退出0；核对 status、report、latest，离线preflight完整重载。检查远程授权关闭、手动输入恢复，记录实际保存/优化停顿或空闲断线；异常立即停止，不自动重试。
4. 如另行测试恢复，负责人指定与原模型兼容配置和额外预算，执行 `training.resume --checkpoint <latest.json> --config training/configs/movement-pilot.json`；核对新目录、新连接新授权、累计步数加256及优化次数加16。人工恢复世界条件，绝不把ZIP当世界快照。
5. 游戏内失焦/暂停/聊天/急停/停服/协作停止、死亡与恢复均需人工操作和独立记录。T02 D1–D5仍未测；负责人决定是否在新授权下测试，未测不打勾。独立评估须另行授权 `evaluation.evaluate`，使用明确场景/模型/seed与单独日志，不由训练成功率替代。

负责人验收后使用 GitHub Desktop Commit + Push，确认推送后才能进入下一任务。建议提交：`feat: 完成可控训练预算与离线恢复评估准备`。
