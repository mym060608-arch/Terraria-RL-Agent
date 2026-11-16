# P04-T01 训练工具包交付记录

> 当前补充结论：P04-T01-A 独立 CPU 环境及真实 SB3 离线验证通过，详见文末同名节。下列原 P04-T01 交付记录保留历史口径；其中“尚未安装/尚未验证”不代表本次执行后的状态。游戏内与人工验收仍未执行。

## 完成状态（2026-11-16）

**代码与基础离线自动验证已交付，整体待验收；真实 SB3 优化验证尚未完成。** 当前虚拟环境为 Python 3.13.17、Gymnasium 1.4.0、NumPy 2.5.5，未安装 torch、stable-baselines3、tensorboard。本次没有下载大型 CUDA/CPU 包，没有执行正式训练、游戏内人工验收、Commit/Push/Tag。不能称为跨机器开箱即用已验证。

动作仍仅有 0 停止输入、1 左、2 右。跳跃、攻击、探索、Boss 战均不是此版本实现能力。合成环境仅验证软件链路，不证明游戏学习效果或泛化能力。

## 文件与架构

| 文件 | 职责 |
|---|---|
| `training/toolkit_config.py` | 严格 PPO 参数、版本、单实例配置及兼容描述 |
| `training/records.py` | 流式 Episode/事件/有限轨迹/死亡证据记录，JSONL 完整性检测 |
| `training/session.py` | 单实例环境工厂、SB3 延迟导入、训练会话、优化后原子检查点、RNG |
| `training/train.py`、`training/resume.py` | 正式训练与恢复命令 |
| `training/preflight.py` | 新 CLI，保留旧预检查 API |
| `training/readiness.py` | 更新过时的依赖提示，旧配置入口保留 |
| `training/configs/{movement,ppo-offline,evaluation}.json` | 游戏、合成、评估配置 |
| `training/configs/paths.example.json` | 本机路径人工配置参考，无开发者路径 |
| `training/requirements.txt` | 可选训练依赖，保留基础依赖约束 |
| `evaluation/evaluate.py`、`evaluation/report.py` | 独立评估与多实验 JSON 汇总 |
| `training/tests/test_toolkit.py` | 新增自动测试及可选真实 SB3 smoke |
| `.gitignore`、`README.md`、`training/README.md`、本文 | 发布产物排除、快速开始、交付说明 |
| `.ai-handoff/P04-T01-status.md` | 唯一持续交接记录 |

没有删除文件，没有修改 `rl_agent`、C# 模组或游戏文件。PPO 使用原有 SyntheticMovementEnv / TerrariaEnv → RecordedEnv → SB3 单实例 DummyVecEnv。输入复用固定 3493 维策略归一化；无 VecNormalize；奖励标识 `finite-progress-1` 指向 P03 有限新进度奖励，未改变数学公式。

## 安装与首次运行

从仓库根目录运行 PowerShell。已有 `.venv` 时直接使用，避免覆盖。

```powershell
# 新克隆才执行创建；已有虚拟环境跳过这一行
py -3.13 -m venv .venv
.venv\Scripts\python.exe -m pip install -r rl_agent/requirements.txt
.venv\Scripts\python.exe -m training.preflight
```

此时可以通过离线检查，`framework_installed=false` 表示还不能训练。训练依赖需负责人自行按机器条件安装。CPU Torch 下载也可能达数百 MB，安装及依赖需要数 GB 可用磁盘；CUDA 包更大。本次未安装，具体体积由所选 wheel 决定。

```powershell
# CPU 首次验证，先查看解析方案；避免意外下载 CUDA 包
.venv\Scripts\python.exe -m pip install --dry-run torch --index-url https://download.pytorch.org/whl/cpu
.venv\Scripts\python.exe -m pip install torch --index-url https://download.pytorch.org/whl/cpu
.venv\Scripts\python.exe -m pip install --dry-run -r training/requirements.txt
.venv\Scripts\python.exe -m pip install -r training/requirements.txt
.venv\Scripts\python.exe -m pip check
.venv\Scripts\python.exe -m training.preflight
.venv\Scripts\python.exe -m unittest training.tests.test_toolkit -v
.venv\Scripts\python.exe -m training.train --config training/configs/ppo-offline.json
```

依据 [PyTorch 官方 Windows 安装说明](https://pytorch.org/get-started/locally/)，当前 Python 3.13 属于官方列出的 Windows Python 支持范围；这不等于本机实际 wheel/驱动组合已经验证。GPU 安装请用官方选择器生成命令，先验证 `torch.cuda.is_available()`，再把配置 `device` 改为 `cuda`。本版本默认 CPU。可选 SB3 范围是候选范围而非经实测锁定版本；基础依赖仍固定，若解析冲突应记录冲突，不自动放宽基础约束。成功完成 smoke 后再冻结确切版本用于发布。

本机游戏安装与源码 Junction 沿用已有安装，不由工具自动修改。新用户需安装对应 Terraria/tModLoader、将本仓库 `terraria_mod/TerrariaRLBridge` 源码配置为自己的 ModSources 来源，通过开发模组界面编译加载。路径示例只作安装参考，训练工具只连接本机 TCP，不读写游戏存档。

## 配置与命令

使用 JSON，避免新增 YAML 依赖。`experiment` 原样复用 P03 实验配置验证器：seed、TCP port/timeout/action_ticks、max_episode_steps、观测/准入/策略/质量/动作/控制版本和奖励参数均在该对象中。`model.version` 留空时按既有规则推导。改参数后不应保留失效旧模型指纹。

顶层支持 total_timesteps、learning_rate、n_steps、batch_size、n_epochs、gamma、gae_lambda、clip_range、ent_coef、device、checkpoint_interval、episode_log_interval、output_dir、name、scenario、数据级别等。n_steps 与 batch_size 均至少 2 且整除。未知键、NaN、非法范围和版本在建立游戏连接前拒绝。SB3 按完整 rollout 收集，实际时间步可能向上取整至 n_steps 的倍数。episode_log_interval 控制每增加多少完整回合后更新 TensorBoard 回合统计（在下一次优化完成时写入）；Episode JSONL 始终逐回合写入，不抽样。

```powershell
# 可选，只在人工准备好的游戏中执行：仅 reset 检查，不发移动动作
.venv\Scripts\python.exe -m training.preflight --config training/configs/movement.json --probe-game
# 负责人验收并另行授权正式训练后才执行
.venv\Scripts\python.exe -m training.train --config training/configs/movement.json
# 把 <run> 替换为命令输出的实际实验目录名
.venv\Scripts\python.exe -m training.resume --checkpoint runs/<run>/checkpoints/latest.json
.venv\Scripts\python.exe -m evaluation.evaluate --model runs/<run>/checkpoints/latest.json
.venv\Scripts\python.exe -m evaluation.report runs/<run> runs/<other-run>
.venv\Scripts\tensorboard.exe --logdir runs
```

恢复可加 `--config`，评估也可加 `--config training/configs/evaluation.json`。示例评估配置只匹配默认合成实验；游戏模型需使用同契约游戏配置。版本、奖励参数、环境参数、PPO 参数、backend、模型空间及依赖版本不兼容将拒绝；实验名、输出目录、场景标签和额外训练步预算可变。

评估输出平均完整回合奖励/有效步数、成功/死亡/截断/中断率和最远归一化目标进度。比例分母为所有尝试回合；无完整回合时均值为 null。故障停止评估，不自动重试，报告 requested/attempted。`scenario` 区分测试场景；不同装备/Buff/地形必须实际设置并记录，不能只改标签就宣称泛化完成。

## 授权、终态与恢复

仍由负责人在当前 TCP 会话使用 `/rlbridge enable`，安全门禁和失焦、暂停、急停均由原环境执行。同一有效连接的多个软重置不重新连接；软重置只清理 Python 计分，不恢复位置、速度、血量或世界。

新连接建立后，训练层默认等待最多 60 秒（authorization_timeout 可配置至 300 秒），只轮询现有状态，提示负责人执行 enable 并关闭聊天框。授权且上下文安全后才进入 reset；世界/服务身份改变、断线或超时直接中止，不自动重连或 enable。后续回合不进入此等待流程，异常即停止。`--probe-game` 的结果仅代表探测当时，探测关闭连接后需要重新授权，不是持久许可证。该启动时序仍需真实游戏验收。

`EpisodeInterrupted`、Ctrl+C 或训练异常直接终止会话；失败 step 不返回虚假五元组。未完成 rollout 和可能部分更新的内存模型不保存，不自动开始新回合。`SessionPPO.train()` 在 SB3 完整优化返回后保存；不使用优化前的 rollout_end 回调作为已优化检查点。初始模型也保存一个零步一致检查点。

SB3 DummyVecEnv 保留终态观测并区分 TimeLimit 截断。可信死亡写入事件；如果死亡后自动 reset 因人物仍死亡/未授权失败，则整个未完成 rollout 被丢弃，包括已记录但尚未进入 buffer 的死亡 transition。日志表示游戏中观察到的事实，并不表示这些步都已用于优化。需要人工复活/恢复上下文后从一致检查点重新启动。

检查点 ZIP 包含框架模型/优化器、配置、契约、依赖版本、计数、Python/NumPy/Torch/CUDA RNG；固定归一化没有额外运行统计。写入独立临时 ZIP 后原子替换为唯一文件，再原子更新 latest.json；旧检查点不覆盖。best-training-reward.json 仅按最近至多 100 个完整训练回合均值选取，不代表独立评估最优。每次恢复使用新目录与新 reset，加载权重、优化器和 RNG，但无法恢复真实世界、环境 RNG、跨回合轨迹或未完成 rollout，因此不承诺完整确定性恢复。total_timesteps 为额外预算。

## 数据结构与分析

`runs/<name>-<id>/` 内含 manifest.json、config.snapshot.json、status.json、metrics/episodes.jsonl、metrics/training.jsonl、events/deaths.jsonl、events/interruptions.jsonl、summaries/episode_summaries.jsonl、trajectories/sampled.jsonl、tensorboard/、checkpoints/。清单记录当前只读 Git 状态、依赖版本、配置指纹和父检查点。

每回合保存起止时间、有效步数、累计奖励、最大进度、终态/中断、完整性、任务/观测、配置指纹及当时最近检查点。死亡记录保留可信终态证据、有限窗口、动作计数、生命/运动/目标/投射物/地形危险及有效性。观测值明确标为 policy-normalization-1 编码，不伪装原始像素速度；死亡来源始终 unknown，行为计数是证据而非因果推断。无需 LLM/API，不直接修改策略。

- minimal：Episode 与事件（死亡有限窗口仍保留）。
- standard（默认）：再保存有限窗口回合总结。
- detailed：再按 trajectory_interval 保存前后完整策略观测和动作、奖励、终态；单实验轨迹文件达到 trajectory_max_bytes 后停止追加，不影响指标。

内存窗口有界、汇总流式读取；JSONL 逐条 flush，异常退出尽量保留此前记录，但强制杀进程/断电仍可能产生尾部损坏。读取时报告文件和行号，禁止当完整记录使用；恢复训练创建新目录，不追加旧日志。修复数据需先保留原文件，在副本中明确标记/隔离损坏尾部。轨迹预算不限制全部日志与检查点的磁盘增长，长期训练前需人工制定归档策略。

TensorBoard 仅记录框架实际提供的 policy_gradient_loss、value_loss、entropy_loss、explained_variance、learning_rate 等，以及真实 Episode 统计。不生成虚构指标。不装 TensorBoard 可用 report 汇总已有数据；训练依赖检查目前要求 TensorBoard 安装。

## 实际验证

| 验证 | 结果 |
|---|---|
| training unittest | 80 项：79 通过，1 跳过（缺可选依赖） |
| rl_agent 全部回归 | 151 项通过，含模拟 TCP、终态、授权/急停 |
| C# ActionControl.Tests | 39 项通过 |
| C# TcpBridge.Tests | 执行退出 0 |
| C# 全部 11 个测试工程 | 逐个 `dotnet run --project <csproj> --no-restore`，全部退出 0；合成输入/桩验证 |
| preflight | 离线通过；框架未安装；真实连接/授权未检查 |
| train 缺依赖路径 | 清楚报告缺失依赖，退出 2 |
| 合成记录器与汇总 | 两回合（固定右移/停止），成功 1、截断 1，均值奖励 0.5，均值步数 102；仅固定动作链路测试，非学习指标 |
| 真 SB3 参数更新/保存/恢复/评估 | 已编写可选 smoke，但未执行，不能宣称通过 |
| 游戏内编译加载/实际 PPO/人工验收/新克隆安装 | 未测试 |

初次测试受沙箱 Temp 写入和 localhost socket 权限影响；训练测试将 TEMP/TMP 指向 `.ai-scratch/test-temp` 后通过，TCP 模拟回归获工具权限批准后通过。未删改旧断言。虚拟环境在沙箱显示解释器定位警告，但实际 Python 测试可执行，未重装或改系统配置。

检查点失败保护使用假模型 ZIP 测试实际磁盘原子写入，发现并修复 Windows 只读句柄 fsync 错误；它不能代替真实 SB3 模型兼容性测试。静态 compileall、CLI help、git diff --check 和默认产物忽略检查通过。

## 人工验收与发布前事项

1. 安装可选依赖，执行可选 CPU 合成 PPO smoke：必须验证参数变化、模型重载、增加时间步、评估与中断路径。当前这一项阻止“完整训练系统已验证”的声明。
2. 审查配置、读写目录与三动作边界。负责人通过游戏开发模组界面编译加载并核验上一阶段。
3. 在可控测试世界/角色自行准备环境，核验当前连接 enable 的时序、失焦/急停停止、同会话软重置、死亡人工恢复与重连重新授权。不要使用训练脚本绕过授权。
4. 独立批准短时真实 smoke 后再运行；核验日志终态/中断、检查点和恢复。正式训练仍需额外授权。
5. 用新克隆和另一台机器走安装说明，解决依赖锁定、GPU 驱动以及 tModLoader 安装差异，再宣称开箱即用验证。
6. 人工验收后由负责人 GitHub Desktop 提交推送。建议 `feat: 增加PPO训练工具包与本地实验记录`。

参考实现语义：[SB3 PPO 官方 API](https://stable-baselines3.readthedocs.io/en/master/modules/ppo.html)。本交付的 SB3 集成未经当前机器真实运行，尤其保存/加载与训练钩子需按上述 smoke 核验。

## P04-T01-A 独立环境与真实离线验收（2026-11-16）

**P04-T01-A 离线验证通过；等待负责人验收。** 未启动 Terraria、未建立真实游戏 TCP、未进行游戏内验收或正式训练，未进入 P04-T02。合成结果仅证明软件链路，不能作为 Terraria 游戏能力。

### 基线、隔离与依赖

- 执行前后分支均为 `main`，HEAD 均为 `cfd023eade317a00044d1509fa1b5abcf6882cc2`。未 Commit / Push / Tag。
- 开始时已有修改：`.gitignore`、`README.md`、`training/README.md`、`training/preflight.py`、`training/readiness.py`。已有未追踪文件：`.ai-handoff/`、本文、`evaluation/`、`training/configs/{evaluation,movement,paths.example,ppo-offline}.json`、`training/{records,requirements,resume,session,toolkit_config,train}` 对应文件及 `training/tests/test_toolkit.py`。全部保留，未清理或回退。
- 安装前原解释器：`D:\Terraria-RL-Agent\.venv\Scripts\python.exe`；Python 3.13.17、pip 26.2.2。原包：cloudpickle 3.1.2、Farama-Notifications 0.0.6、gymnasium 1.4.0、numpy 2.5.5、pip 26.2.2、typing_extensions 4.16.0。安装结束后依赖快照及原 `.venv` 全文件 SHA256 清单完全一致。
- 新解释器：`D:\Terraria-RL-Agent\.venv-train\Scripts\python.exe`；Python 3.13.17、pip 26.2.2；`include-system-site-packages=false`，sys.prefix 为独立目录。未执行全局 pip 安装，未改 PATH、Python 安装或 GPU/CUDA。
- 实际版本：torch **2.10.0+cpu**、stable-baselines3 **2.9.2**、gymnasium **1.4.0**、numpy **2.5.5**、tensorboard **2.21.0**。
- 官方兼容依据：[PyTorch Windows 安装说明](https://pytorch.org/get-started/locally/)、[SB3 安装说明](https://stable-baselines3.readthedocs.io/en/master/guide/install.html)，加本次实际 wheel metadata 与 pip resolver。SB3 2.9.2 声明 Python >=3.10、Torch >=2.8,<3、Gymnasium >=0.29.1,<2、NumPy >=1.20,<3，覆盖所选组合。
- dry-run 完整解析成功：24 个 wheel，HTTP Content-Length 合计 **156,901,957 bytes**，Torch 官方 CPU wheel **113,670,411 bytes**；无 CUDA 依赖。使用解析结果生成临时 constraints 后安装成功。项目 requirements 未修改，未放宽任何锁定版本。
- D 盘安装前可用约 532.81 GiB，结束时 571,289,083,904 bytes（约 532.06 GiB）；独立环境文件合计 690,318,855 bytes，保留验收运行产物 56,894,549 bytes。
- 初次 venv 的 ensurepip 失败；仅将进程 TEMP/TMP 指向仓库 `.ai-scratch/p04-t01-a/temp` 后 ensurepip 成功。首次联网受沙箱代理 socket 权限阻止，经工具权限流程重试成功。两者属于执行环境问题，非依赖冲突。解释器定位警告仍出现，但实际导入、测试和训练成功；未重装系统组件。

### 实际验证结果

| 验证 | 结果与证据 |
|---|---|
| pip check | 通过，No broken requirements found |
| 五包导入与 CPU 运算 | 通过；2×2 全一矩阵乘积为全 2；CUDA available=false、torch.version.cuda=null |
| 默认 training.preflight | 通过，offline.ok=true、framework_installed=true；game/auth=not_checked |
| training.tests.test_toolkit | **15 通过、0 失败、0 跳过**，7.072 秒；真实 smoke 未跳过 |
| 实际 train/resume CLI | 16 步（两个 8 步 rollout），恢复额外 16 步达到 32；均 completed |
| 真实参数更新 | 初始→16 步：99,460 分量变化，L2=0.1538135111，最大绝对差=0.00113245845；16→32 步：99,460 分量变化，L2=0.1286262870，最大绝对差=0.00110751134；差值均有限且非零 |
| loss 与 TensorBoard | 第 8/16/24/32 步 loss 分别 0.7508347631、0.0385840498、-0.0024639042、0.0110288784；训练 JSONL 数值及实际 TensorBoard 全部 scalar 有限，含 train/loss |
| 检查点 | 初始零步和优化后 ZIP 可用真实 PPO.load 加载；ZIP CRC 正常，含 policy.pth、policy.optimizer.pth、toolkit.json、rng.json；latest 指向存在 ZIP，无残留 tmp 被发布 |
| 优化器恢复 | ZIP optimizer state 与加载模型逐项相等；恢复目录第 16 步初始快照的参数与 optimizer state 与父模型完全相等，继续训练后参数变化 |
| 实验隔离 | 恢复创建独立目录，manifest.parent_checkpoint 正确，父目录所有文件 SHA256 前后不变 |
| 兼容性拒绝 | 真实检查点在 gamma 或 backend 不匹配时拒绝；注入不一致依赖版本时拒绝；没有连接游戏 |
| 独立 evaluate/report CLI | 实际第 32 步模型完成 1 个 synthetic-flat 回合，4 步、奖励 1、最大归一化进度 1；成功率 1，死亡/截断/中断率 0；report 与实际 episodes JSONL 汇总完全一致 |
| 中断保护 | 在真实 PPO+SyntheticMovementEnv 的第 10 次 step 注入 KeyboardInterrupt、RuntimeError，各保留第 8 步已优化检查点；只有 1 条优化记录，状态 interrupted，失败 step 不计数（有效 9 步）；无第 9/10 步伪成功检查点 |
| JSONL 与终态 | 运行目录 22 条 JSONL 均可完整解析；15 项测试另验证成功、截断、死亡 fixture、reset 死亡中断、尾部截断/非法 JSON 拒绝、保存失败保护和目录隔离 |
| 源码与 Git 排除 | training/evaluation/rl_agent/C# 代码及配置哈希未变化；.venv-train、runs、.ai-scratch 均被忽略且 git ls-files 无输出；git diff --check 通过 |

训练预算结束时未结束的合成回合记录为 `session_closed, complete=false`，训练会话可同时为 completed：前者表示回合未完，后者表示优化预算完成。比例分母为全部尝试回合；均值奖励/步数仅对完整回合计算；进度取已观察最大值。死亡测试使用明确 fixture，本次真实策略评估没有死亡样本。一次短合成成功不说明策略质量、稳定性或游戏泛化。

### 证据、复现和文件变更

本地证据目录：`.ai-scratch/p04-t01-a/`，包含原环境前后依赖/哈希、Git 基线、依赖解析/安装日志及 JSON、freeze、environment.json、preflight.json、toolkit-tests.log、verify.py、smoke.json、verification.json、compatibility.json 与各 CLI 日志。临时证据不入 Git，正式摘要保存在本文。

本次真实运行目录（均在 `runs/p04-t01-a/`）：

- 训练：`ppo-offline-bd27a535f0d5`。
- 恢复：`ppo-offline-99d4e4345efa`；最终检查点 `checkpoints/step-32-0c16bff2.zip`。
- 评估：`ppo-offline-eval-32f391a576f1`。
- Ctrl+C 注入：`ppo-offline-89196abf24c6`；异常注入：`ppo-offline-7518906c6fe5`。

安装和标准测试命令见 `training/README.md` 新增独立环境节。持久 CLI 验证使用 `.ai-scratch/p04-t01-a/smoke.json`（seed=7、CPU、total_timesteps=16、n_steps=8、batch_size=4、n_epochs=1、checkpoint_interval=8、evaluation_episodes=1），命令如下；将 `<checkpoint>` / `<eval-run>` 替换为真实路径：

```powershell
.venv-train\Scripts\python.exe -m training.train --config .ai-scratch/p04-t01-a/smoke.json
.venv-train\Scripts\python.exe -m training.resume --checkpoint <checkpoint> --config .ai-scratch/p04-t01-a/smoke.json
.venv-train\Scripts\python.exe -m evaluation.evaluate --model <checkpoint>
.venv-train\Scripts\python.exe -m evaluation.report <eval-run>
```

本任务只追加/修改 `.gitignore`（排除 .venv-train）、`training/README.md`（可复现命令）、本文（报告）、`.ai-handoff/P04-T01-status.md`（接力）。新增本地 `.venv-train`、本任务 scratch 证据和上述 runs 目录；没有删除文件，没有修改功能代码/游戏文件/已有数据。工作区原有其他改动保持不变。

### 限制与负责人后续验收

未做完整回归、新克隆/跨机器安装、C# 编译、实际游戏或人工验收；没有修复或新增功能。测试时注入 KeyboardInterrupt 等价覆盖 Python 异常处理分支，但未强杀进程/模拟断电。保存失败原子保护沿用既有假模型测试，实际 SB3 正常保存另已验证。恢复仅续权重、优化器和记录的 RNG，不能恢复真实世界、环境 RNG 或未完成 rollout。全依赖快照为本机证据，未改变项目发布锁定策略。

负责人后续操作（本次未执行）：

1. 审阅本报告与配置，在 tModLoader 开发模组界面自行编译加载并完成前阶段验收。
2. 自行准备测试角色/世界与安全地面；另行批准短时游戏 smoke 后使用 movement.json，保持 CPU 和小预算。初始应无自动控制；TCP 提示出现后执行 `/rlbridge enable`，关闭聊天框并保持焦点。
3. 核验仅停止/左/右三动作；失焦、暂停、NumPad3 急停、断线或死亡应安全停止，不自动重连/授权，不把故障记为成功训练。
4. 检查真实终态、日志与检查点；人工恢复人物和场景后从一致检查点恢复，预期创建新目录且需重新授权，世界位置/生命不会由模型恢复。
5. 人工确认后通过 GitHub Desktop 提交推送；建议 `docs: 记录独立CPU训练环境与真实SB3离线验收`。正式训练与后续阶段仍需独立授权。
