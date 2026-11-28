# Terraria-RL-Agent

**基于 PPO 的 Terraria 游戏智能体训练与实验管理框架**

*An end-to-end reinforcement learning framework for training agents in Terraria.*

Terraria-RL-Agent 将 Terraria 单人游戏接入强化学习训练闭环：C# tModLoader 模组负责游戏状态观测、动作执行与回合重置；Python 端通过本机 TCP 连接游戏，用 Gymnasium 封装环境、Stable-Baselines3 PPO 训练，并提供检查点恢复、训练档案管理和 Windows 后台服务。当前场景为史莱姆王自动战斗，重点验证真实游戏环境下的工程闭环，不宣称通用游戏 AI 或高胜率策略。

> **项目状态**：Phase 04 已完成，P04-T08 于 2026-11-18 通过游戏内人工验收；Phase 05 已开始，P05-T01 已人工验收并推送；P05-T02 实现待人工验收；Phase 06 规划中。当前训练主线仅覆盖单人史莱姆王场景，未提供胜率或泛化结论。

## 核心特点

- **真实游戏接入**：观测、动作、回合重置和 Boss 战都发生在 Terraria 进程内，Python 通过本机 TCP 参与训练；离线合成环境仅用于预检查与测试。
- **可恢复训练**：PPO 检查点保存策略、优化器与累计步数；支持暂停续训、从检查点分支和旧模型兼容校验。
- **实验管理**：每次训练生成独立档案，记录配置、模型、回合成绩和来源；游戏内面板支持筛选、排序、分页与中文输入。
- **安全边界**：控制租约、动作过期、断线释放输入、NumPad3 急停；普通模式失焦仍停止，只有授权训练世界允许后台推进。
- **可验证**：C# / Python 自动化测试与真实游戏人工验收分开记录，文档保留未覆盖范围。

## 功能概览

| 模块 | 已实现内容 |
|---|---|
| 游戏观测 | Observation V1（44 字段 / 2755 维）、Observation V2（36 字段 / 3487 维）、观测质量与任务准入、移动任务 3493 维策略观测；Boss 场景 12 维状态 |
| 动作控制 | 本机 TCP 动作通道、V2 远程动作、`MultiDiscrete([3,2,2,3,2])` Boss 动作、租约 / 断线 / 急停 |
| 训练环境 | Gymnasium 环境、软重置握手、终止 / 截断与 `terminal_observation`、任务准入失败中断语义 |
| PPO 训练 | Stable-Baselines3 PPO（CPU）、默认 30 秒回合、检查点、暂停 / 续训、分支、旧模型兼容 |
| 训练场 | 特殊种子 `rltraining-arena-v1` 平坦训练世界、史莱姆王竞技场、每轮装备 / 生命 / 魔力 / 弹药重置 |
| 游戏内 UI | P 面板、新建 / 档案 / 状态页、中文 IME 候选、自适应窗口、筛选 / 排序 / 分页 |
| 实验档案 | 毫秒时间戳 ID、中文安全目录、原子 JSON、同名隔离、重命名 / 收藏、CSV 回合统计 |
| 训练服务 | 一键初始化、Windows 登录自启、内容版本检测与安全更新、离线恢复、端口独占、冷待命及安全管理 |
| 离线工具 | `training.preflight` 离线检查、`evaluation.report` 移动实验汇总、JSONL / TensorBoard 记录 |

## 技术栈

| 层次 | 技术 |
|---|---|
| 游戏端 | Terraria 1.4.4.9、tModLoader 2026.x、C# 12、.NET 8 |
| 模组 UI | tModLoader UI、FNA/XNA、原生文本输入与 IME 接口 |
| 运行时补丁 | MonoMod.Cil / Mono.Cecil.Cil，两处最小 IL Hook |
| 进程通信 | TCP loopback、4 字节长度前缀二进制帧、JSON Lines 控制协议 |
| 强化学习 | Python 3.13、Gymnasium 1.4.0、Stable-Baselines3 2.9.2、PyTorch 2.10.0+cpu、NumPy 2.5.5、PPO |
| 实验与系统 | JSON / CSV、TensorBoard、unittest、PowerShell、Windows Task Scheduler、pythonw |
| 工程 | Git、Markdown |

以上版本为本机实测组合；新环境以 `training/requirements.txt`、`rl_agent/requirements.txt` 和实际安装结果为准。tModLoader 的配置版本标签与实际安装程序集可能不同，运行前以本机游戏内版本为准。

## 系统架构

```text
┌─────────────────────────────────────────────────────────────┐
│ Terraria + tModLoader                                       │
│  └─ TerrariaRLBridge (C#)                                   │
│      ├─ Observation V1/V2  →  最新快照 mailbox              │
│      ├─ RemoteActions      →  主线程应用移动 / 跳跃 / 射击  │
│      ├─ BossArenaSystem    →  回合重置、Boss 生成与清理     │
│      └─ TrainingPanel      →  原生 UI、中文 IME、档案浏览   │
└───────────────┬──────────────────────────────┬──────────────┘
                │ TCP 127.0.0.1:7778           │ TCP 127.0.0.1:7779
                │ 二进制帧：观测 / 动作 / 回执  │ JSON Lines：控制 / 状态
                ▼                              ▼
┌─────────────────────────────────────────────────────────────┐
│ training.service (pythonw，Windows 登录任务)                │
│  ├─ 控制服务：独占端口，接收面板命令                        │
│  └─ 训练工作线程                                            │
│       └─ BossEnv (Gymnasium)                                │
│            └─ Stable-Baselines3 PPO (CPU)                   │
│                 └─ runs/boss-.../last.zip + episodes.csv    │
└─────────────────────────────────────────────────────────────┘
```

- 游戏端只监听回环地址，同一时间只接受一个动作客户端；新连接会先撤销旧授权并要求主线程释放输入。
- Steam 创意工坊 / ModSources 中的模组只是游戏端，不含训练代码、模型或训练服务；训练需要本机仓库与 Python 环境。
- Python 服务独占 `127.0.0.1:7779`，只接受结构化命令，不接受任意路径、脚本或 shell 命令。
- 训练产物只写入本机 `runs/`；模型、日志和虚拟环境默认被 Git 忽略。

## Quick Start

### 环境要求

| 项目 | 版本 / 说明 |
|---|---|
| 操作系统 | Windows 10 / 11（PowerShell） |
| Python | 3.13，推荐安装 `py` launcher |
| .NET SDK | 8.0（命令行编译与测试） |
| 游戏 | Steam 版 Terraria 1.4.4.x + tModLoader 2026.x |
| 磁盘 | CPU 版 PyTorch 与虚拟环境约 0.6–1 GB（本机 `.venv-train` 实测约 0.64 GB）；训练档案另计 |

### 1. 获取代码

```powershell
git clone https://github.com/mym060608-arch/Terraria-RL-Agent.git
cd Terraria-RL-Agent
```

### 2. 首次安装（一键入口）

先安装 Python 3.13（包含 `py` launcher），然后双击仓库内 **`training/install-service.cmd`**。也可在 PowerShell 运行：

```powershell
.\training\setup-service.ps1
```

输入 `YES` 后，脚本检查/创建仓库内 `.venv-train`，缺少 PyTorch 时从官方 CPU 源安装项目已有版本 `torch==2.10.0+cpu`，从 PyPI 安装 requirements，并检查依赖导入。最后注册/升级当前用户登录任务并启动服务；默认不需要管理员权限，不安装全局依赖或修改 PATH。若没有授权，脚本不安装、不注册。

- 已有环境会复用，不覆盖虚拟环境；使用 `-SkipDependencies` 可只检查已安装依赖并更新任务设置。
- `-EnableAutoStart` 表示显式授权，适合用户主动执行的无人值守安装；`-WhatIf` 仅预览。
- 安装时若发现训练或保存仍在进行、保存失败、端口归属不明或服务无响应，会停止安装；先在游戏完成停止保存后重试，不会强杀。
- 下载仅用于官方 PyPI/PyTorch 包；脚本不会执行 Git Pull、下载仓库代码或修改模型档案。网络/依赖错误会保留现有文件并输出原因。
- Python 缺失、目录无写权限或系统策略禁止创建任务时会明确失败，不自动提权。
- 可用 `.venv-train\Scripts\python.exe -m training.preflight` 做离线环境检查。

### 3. 加载 C# 模组

把仓库中的模组源码链接到 tModLoader 的 ModSources。路径以本机实际安装为准；OneDrive 重定向 `Documents` 时需要相应调整：

```powershell
$modSources = Join-Path $env:USERPROFILE "Documents\My Games\Terraria\tModLoader\ModSources"
New-Item -ItemType Directory -Force $modSources | Out-Null
New-Item -ItemType Junction -Path (Join-Path $modSources "TerrariaRLBridge") `
  -Target (Join-Path $PWD "terraria_mod\TerrariaRLBridge")
```

若目标已存在，先在 tModLoader 中确认它不是有效链接再处理，不要直接删除源码。随后启动 tModLoader → 开发模组 → `TerrariaRLBridge` → **构建 + 重载**。

可选的命令行编译检查（不加载模组，不能代替游戏内构建）：

```powershell
dotnet build terraria_mod\TerrariaRLBridge\TerrariaRLBridge.csproj -c Release `
  -p:BuildMod=false -p:TargetFramework=net8.0 -p:LangVersion=12.0 --no-restore
```

若本机尚未执行过一次还原，去掉 `--no-restore`。

### 4. 日常使用、自动恢复与版本更新

训练服务仍由当前用户登录任务 `TerrariaRLBridge-TrainingService` 运行（`pythonw -m training.service`），冷启动待命不加载训练栈，也不自动恢复历史训练。完成首次初始化后，日常直接进入游戏打开 P 面板即可。

- 服务异常退出后，登录任务按一分钟间隔最多重试三次。面板打开且离线时，只尝试启动已注册、属于当前用户且路径匹配的任务；不重复启动运行中的任务、不替用户安装环境。面板恢复每分钟最多一次，连续三次后停止，稳定在线一分钟后重置预算。
- 独占绑定 `127.0.0.1:7779` 防止第二实例取得端口；失败实例直接退出。面板显示协议版本、代码哈希短码、等待更新或不兼容原因。
- 运行中的服务每 30 秒检查 `training/`、`rl_agent/` 运行代码的内容哈希（排除测试），不依赖时间戳。代码改变后至少确认稳定 30 秒；空闲至少 10 秒且保存成功才以更新退出码 75 结束，由登录任务延时恢复，通常约 1–2 分钟。
- 训练、等待游戏和保存期间绝不因更新而停止。更新待处理时禁止发起新训练，已在运行的任务继续；用户可自行保存并结束。保存失败时不自动重启，保留错误状态与日志供检查，最近有效检查点不会被覆盖。
- 依赖清单变化或本地代码不完整/有语法错误时不会盲目重启。面板会提示先完成本地仓库更新，或停止保存后再次运行一键安装入口。
- 协议不兼容时禁止新训练：服务过旧请更新本地仓库，Mod 过旧请构建/重载对应 Mod。暂停、结束和急停仍可使用。

**从旧版升级一次**：旧进程尚无自动更新逻辑。先在游戏完成停止保存，再运行 `training/install-service.cmd`；已有依赖齐全时可执行 `setup-service.ps1 -EnableAutoStart -SkipDependencies`。脚本安全退出旧服务并为现有任务添加延时恢复设置，无需打开任务计划程序。以后普通 Python 代码更新可自动加载；依赖变更仍需运行安装入口。仓库代码更新由用户自行执行，Mod 代码变更仍需在 tModLoader 构建 + 重载。

可选管理命令：

```powershell
.\training\manage-service.ps1 Status
.\training\manage-service.ps1 Ensure   # 仅恢复已有任务，不停止运行中的训练
.\training\manage-service.ps1 Start
.\training\manage-service.ps1 Stop
.\training\manage-service.ps1 Restart
.\training\remove-service.ps1          # 输入 REMOVE，安全停止保存并卸载
```

显式 Stop / Restart / 卸载会先请求停止并等待保存；保存失败或超时不强杀。Stop 保留初始化和登录自启配置，之后打开游戏面板仍可恢复服务；要取消自动恢复请使用卸载入口，环境和档案保留。

面板恢复时会把任务账户（短名、完整名或 SID）解析为 SID 后核对当前用户。任务查询最多等待 60 秒，启动请求成功后另给服务 60 秒就绪时间；期间单次 TCP 连接拒绝或超时会继续重试，不取消恢复。游戏 `client.log` 中的 `[TrainingService]` 记录恢复开始、任务用户/SID、启动调用、辅助进程退出码及输出、TCP 请求阶段与重连结果。

日志位于 `logs/training-service.log` 与 `logs/training-service-console.log`。若服务进程仍在运行却无响应，面板不会强杀；检查日志后人工处理。任务恢复设置参考 [Microsoft ScheduledTasks 文档](https://learn.microsoft.com/powershell/module/scheduledtasks/new-scheduledtasksettingsset)。

### 5. 进入游戏开始训练

前置条件：已编译并加载模组、已完成服务初始化、单人模式；面板显示服务就绪后开始训练。

1. **新建专用训练世界**：tModLoader 标准“新建世界”界面，种子填 `rltraining-arena-v1`（世界名任意，小 / 中 / 大都可）。生成横贯地图的平坦灰砖地面，不需要自己搭平台。
2. **使用指定角色**：软核角色，名称必须是 `RLTraining`。训练会替换该角色的随身装备、弹药与生命 / 魔力属性，请勿用于正式存档。
3. **关闭自动暂停**：游戏设置中取消“自动暂停”，否则失焦训练会停住。
4. 进入世界，按 **P** 打开训练面板，选择“新建训练”：
   - 点击名称框输入档案名，支持中文输入法，Enter 确认 / Esc 取消；
   - 唯一可用 Boss 为史莱姆王；
   - 切换火枪 / 夺命枪，输入本次新增步数（1 至 10000000，可直接填 256，或点击 +1000、+10000、+50000）与回合时长（10 / 20 / 30 / 60 秒）；
   - 点击“创建并开始”。
5. 训练开始后可在“训练状态”页查看步数 / 回合 / 胜利 / 奖励，使用“暂停并保存”“停止并保存”或 **NumPad3 急停**。
6. 命令行兼容入口：`/rlarena train confirm 30`（专用训练世界）或 `/rlarena start confirm 30`（旧竞技场流程）。

双屏或切到其他窗口时训练会继续推进（已由项目负责人确认）；训练结束后面板显示 `focus=False` 属于正常状态。

## 训练工作流与实验管理

### 一次训练的生命周期

1. 游戏内面板向 `127.0.0.1:7779` 发送 `new` / `resume` / `branch` 请求，携带步数、回合时长、装备与档案名。
2. 服务创建或读取训练档案，启动单训练线程，并在 `runs/` 下准备 `config.json`、`archive.json` 与回合记录。
3. `BossEnv` 连接 `127.0.0.1:7778`，等待游戏端释放旧输入；面板完成授权后，竞技场进入回合。
4. 每个动作由 Python 发送到游戏端，游戏端在主线程应用并返回回执；`BossEnv` 读取 12 维状态和竞技场终态。
5. 回合以胜利、死亡、超时或消失结束；PPO 更新，回合成绩写入 CSV；训练结束或暂停时写入 `last.zip`。
6. 暂停 / 停止 / NumPad3 会取消采样，关闭环境，保存策略、优化器与累计步数；未完成 rollout 丢弃。

### 检查点、续训与分支

- 检查点包含策略、优化器状态和模型累计步数；恢复时使用 `PPO.load`，并保持 `reset_num_timesteps=False`。
- 保存采用 `pending.zip` → `last.zip` 的原子替换；写入失败时保留最近一次有效检查点。
- **续训**沿用所选档案的 Boss、装备、回合时长与 PPO 配置；本次新增步数使用新建页设置。
- **分支**把源档案的 `last.zip` 复制到新目录，继承模型步数；源档案不被修改。
- 旧 T06 / T07 模型按既有 12 维观测、5 分量动作和奖励契约解释；校验不通过时拒绝加载并给出原因。
- 暂停不是冻结 PPO 进程；它会安全结束采样并保存。续训新建环境和回合，正常完成时按输入的新增步数精确结束。

### 训练档案

```text
runs/
└─ boss-<YYYYMMDD-HHMMSS-fff>-<名称>/
   ├─ archive.json      # 稳定 ID、显示名、收藏、配置、来源、状态、时间
   ├─ config.json       # 训练配置副本
   ├─ last.zip          # 最新模型（策略 + 优化器）
   ├─ episodes.csv      # 回合成绩
   ├─ episodes-v2.csv   # 历史扩展记录（如有）
   └─ episodes-v3.csv   # 旧 CSV 缺奖励分项时的新增记录
```

- 目录格式为 `boss-<YYYYMMDD-HHMMSS-fff>-<安全中文名称>`；稳定 ID 为 `boss-<时间戳>`，同一毫秒冲突时追加 `-1`、`-2` 后缀。
- **重命名**只改显示名称，不改变 ID 与目录；**收藏**只影响筛选，不改变最近训练排序。
- 旧 UUID / 时间戳目录原样保留，不迁移；续训、分支、重命名、收藏和模型恢复都以 `archive.json` 的 `id` 为准。
- 档案列表只读取元数据、ZIP JSON 摘要和 CSV，不加载 PyTorch；开始续训或分支前才完整校验模型。
- 面板没有“删除档案”按钮；确需删除时先停止训练并保存，再手动移除对应目录。

### 离线检查与评估

```powershell
# 离线环境 / 合成环境检查，不连接游戏
.venv-train\Scripts\python.exe -m training.preflight

# 移动任务实验汇总（读取 metrics/episodes.jsonl 等记录）
.venv-train\Scripts\python.exe -m evaluation.report runs\<movement-run>

# T08 档案与服务相关测试
.venv-train\Scripts\python.exe -m unittest training.tests.test_archives training.tests.test_service training.tests.test_service_patch
```

- `training.preflight --probe-game` 会真实连接游戏并执行一次 reset，需要在游戏内授权；不要把它等同于正式训练。
- `evaluation.report` 面向移动任务的 JSONL 记录；Boss 档案的回合统计由游戏内档案页读取 `episodes.csv` / `episodes-v2.csv` / `episodes-v3.csv` 汇总。
- 训练曲线和回合奖励是训练过程记录，不是独立评估，也不能直接当作胜率结论。

## 项目结构

```text
Terraria-RL-Agent/
├─ terraria_mod/
│  ├─ TerrariaRLBridge/
│  │  ├─ Observation/      # V1/V2 观测、质量标记与数据来源
│  │  ├─ Transport/        # TCP 帧、快照 mailbox、远程动作
│  │  ├─ Training/         # 训练世界、竞技场、P 面板、IME
│  │  └─ Players/          # 远程控制与输入注入
│  └─ tests/               # C# 桩测试 / 逻辑测试
├─ rl_agent/               # Gymnasium 环境、TCP 客户端、观测布局与任务准入
├─ training/               # PPO 工具包、训练服务、档案、配置与测试
├─ evaluation/             # 离线实验报告
├─ docs/                   # 验收、契约、使用说明与简历描述
├─ runs/                   # 训练档案（Git 忽略）
├─ logs/                   # 运行日志（Git 忽略）
└─ models/                 # 本地模型（Git 忽略）
```

## 实现细节与技术挑战

### 1. 游戏进程与训练进程的双向通信

**问题**：训练进程需要低延迟读取游戏观测，同时把动作安全地交给游戏主线程；断线、重连和失焦都不能留下过期输入。

**实现**：动作通道使用 4 字节长度前缀的二进制帧，包含版本、消息类型与请求 ID；观测 V1 / V2 与动作回执走同一连接。`BridgeServer` 只接受一个客户端，新连接先执行 `Actions.Disable("new_connection")`，并等待主线程释放按键后才开始处理请求。Python 侧校验传输实例 ID、世界会话 ID、竞技场会话与回合号，身份变化立即失败，不把旧观测当新样本。

**结果**：动作、观测和回执有明确边界；帧边界读到 0 字节按正常断开处理，半帧才抛异常。控制通道使用 8 秒租约（游戏更新停顿时有界放宽到 35 秒），动作 750 ms 过期；超时后等待新游戏帧，不重放过期输入。通道只绑定回环地址，不开放外部访问。

### 2. 真实游戏中的 Episode Reset 与状态恢复

**问题**：Gymnasium 的 `reset()` 默认环境可以重建；Terraria 的世界、角色、Boss 和弹幕都运行在同一个存档进程里，不能简单“重建环境”。

**实现**：专用训练世界使用种子 `rltraining-arena-v1`，世界生成只保留原生 `Reset` 并追加平坦灰砖竞技场，生成后校验没有混入其他地形。竞技场坐标写入世界标记，载入时只校验标记，不重建地形。每轮开始时清理训练 NPC 与竞技场弹幕、复活并传送到固定起点、清空 Buff / 呼吸 / 岩浆时间 / 受伤冷却、重置控制状态、应用火枪或夺命枪配装，再生成史莱姆王；`GlobalNPC.PreKill` 抑制战利品和 Boss 进度事件。

**结果**：同一世界可以连续跑多轮，每轮起点、装备、Boss 生命和玩家状态一致。边界是“回合级重置”，不是完整世界快照；训练恢复也不恢复未完成回合或游戏世界。

### 3. 失焦后台训练与安全中断

**问题**：tModLoader 单人模式在窗口失焦时会在 `Main.DoUpdate` 中提前返回，关闭“自动暂停”并不足以让训练继续；同时不能伪造窗口焦点或让普通模式失去失焦暂停保护。

**实现**：使用两处最小 MonoMod IL Hook。第一处在 `Main.DoUpdate` 的 `hasFocus` 赋值之后放宽早退条件，仅在“专用训练世界 + 已授权 + 面板持有训练”时允许更新；第二处在 `Player.Update` 的 `ResetControls` 之后补调用模组的 `SetControls`，因为原生失焦路径会跳过该钩子。两处都不修改 `Main.hasFocus`，也不进入原生键鼠读取分支。Hook 安装失败时禁止启动训练；训练期间临时将 FNA `InactiveSleepTime` 设为零，结束后恢复。

**结果**：副屏失焦训练可以继续推进，普通模式失焦仍停止。NumPad3、离开世界、动作断线或控制撤权都会释放远程输入；这是“允许后台训练”，不是“让游戏永久后台运行”。

### 4. PPO 模型、优化器与累计步数的恢复

**问题**：只保存策略权重不足以继续训练；优化器状态、累计步数和 PPO 超参数不一致都会让“续训”变成一次新的训练。

**实现**：检查点由 SB3 保存策略、优化器和 `num_timesteps`；恢复时使用 `PPO.load` 并保持累计步数。保存先写 `pending.zip`，成功后原子替换 `last.zip`。档案层额外校验 ZIP 必要文件、观测 / 动作空间、优化器状态、PPO 参数、观测 / 动作 / 奖励版本和装备定义。分支把源检查点复制到新目录，记录继承步数与来源。

**结果**：暂停、重启服务或重载游戏后，可以从同一档案继续；分支不污染源档案。边界是未完成 rollout 会被丢弃，正常完成时按输入的新增步数精确结束，恢复的是模型状态而不是游戏世界。

### 5. 多训练档案的隔离、分支与版本兼容

**问题**：训练档案需要支持同名、重命名、收藏、续训和分支；如果目录名同时承担“显示名称”和“身份”两种职责，重命名或同名会直接导致选错档案。

**实现**：新档案使用毫秒时间戳生成稳定 ID，目录名只作为可读标签；名称经过 Windows 非法字符、保留名和长度过滤。`archive.json` 采用临时文件 + `fsync` + 原子替换。旧 UUID / 时间戳目录不迁移，身份以元数据 `id` 为准；旧 `episodes.csv` 缺少字段时，0.4.0 新回合写入 `episodes-stats.csv`，统计兼容读取三代 CSV。

**结果**：同名档案可以独立存在，重命名不移动目录，分支不影响源档案，旧模型按原契约识别。没有实现删除、云同步或数据库；大量 CSV 的首次浏览仍可能较慢。

### 6. 常驻训练服务与原生 UI

**问题**：训练服务需要登录自启、长期待命，但不能常驻占用 PyTorch 内存；游戏内面板还要处理中文输入法、窗口缩放和不同分辨率。

**实现**：服务由 `pythonw -m training.service` 运行，注册为当前用户登录任务；启动和冷待命阶段只导入标准库与档案模块，真正训练时才导入 SB3 / PyTorch。控制端口使用独占绑定防止重复实例，命令只接受状态、档案、训练和安全停止等结构化操作；停止时先等待保存，保存失败不强杀。面板拆分为系统控制、视图、纯逻辑、按钮和文本输入五部分；文本输入复用游戏原生输入队列与 IME 接口，候选列表由模组自绘并限制在窗口内，布局按 UI 坐标自适应。

**结果**：待命服务不加载训练栈，浏览档案只读 JSON / ZIP 摘要 / CSV；面板支持中文输入、窗口缩放和分页列表。边界是 Windows 系统输入法候选窗由操作系统绘制，模组无法移动；训练结束后 PyTorch 分配器仍可能驻留，需要释放时重启服务。

## P05-T01：奖励 V3 与血量课程配置

新建面板默认 V3，可切换 V1 / V2 / V3。Boss 初始 HP 支持 1–100 整数百分比，默认 100%，快捷选项 30 / 60 / 100%；仅修改训练生成的史莱姆王当前生命值，每轮重置重新应用，原版最大 HP、攻击、防御、AI 不变。低血量可能直接触发原版低血量行为。

V3 每步奖励为 `2 × 有效 Boss 损血 / 本回合初始 HP − 玩家实际损血 / 玩家最大 HP − 0.0002 + 终局奖励`。Boss 伤害奖励整局最多 +2；击败 +8、死亡 −4、超时 −2、消失 −2，按死亡、击败、消失、超时优先级仅结算一次。用户停止、急停及断线不记正常战斗失败。参数是初始实验方案，未经胜率优化验证。

续训固定沿用原奖励和血量；检查点分支默认继承并允许修改，可按 30% → 60% → 100% 建立独立档案，保留模型、优化器和累计步数。旧档案缺血量字段解释为 100%，保留原奖励版本。观测、动作和 PPO 参数不变。回合分项写入扩展 CSV，0.4.0 旧表缺列则写 `episodes-stats.csv`，历史表不改写。详见 [验收步骤与语义](docs/phase-05-t01-reward-health.md)。

## 当前状态与 Roadmap

| 阶段 | 状态 | 说明 |
|---|---|---|
| Phase 01 模组基础控制 | 已完成 | 早期控制能力与游戏内人工验收 |
| Phase 02 游戏状态观测与契约 | 已完成（2026-11-15） | V1 观测契约、字段 / 偏移核验与 193 项自动测试 |
| Phase 03 通信、环境与观测 V2 | 核心链路完成 | TCP / 远程动作已游戏内验收；Gymnasium 与 V2 接入通过自动测试，未单独安排游戏内验收 |
| Phase 04 训练与实验管理 | 已完成（2026-11-18） | 史莱姆王训练流程、游戏内面板、档案与服务闭环；P04-T08 游戏内验收通过 |
| Phase 05 评估与智能体优化 | 进行中 | P05-T01 已人工验收并推送；P05-T02 统计、独立评估与导出已实现，待游戏内人工验收 |
| Phase 06 演示与项目整理 | 计划中 | 未开始；补充演示材料、复现说明与作品集文档 |

Phase 04 的“完成”指训练、游戏内控制、档案与服务闭环收尾，不等于策略性能验收。P04-T04 的 256-step pilot 仅准备了验收手册，未单独执行；T06 的 Boss PPO 只完成自动验证，未进行真实游戏训练；T07 / T08 完成游戏内面板与档案流程验收，但没有形成可量化的胜率结论。

### 验证边界

| 验证层 | 当前证据 |
|---|---|
| 编译 | 模组以 `BuildMod=false` 编译 0 错误；T08 全量构建记录 1 项既有 `AimWeaponSource` 警告 |
| 自动测试 | C# 254 项 + TCP EOF 回归 3 项；Python 22 项（T08 复测） |
| 真实 PPO | 16-step 真实游戏 smoke（P04-T02，移动任务）；暂停 / 续训检查点测试（模拟环境）；P04-T08 游戏内验收 |
| 游戏内验收 | P04-T08 于 2026-11-18 通过；面板、档案、服务连接与双屏失焦由项目负责人确认 |
| 未覆盖 | 256-step pilot 未单独执行；无胜率 / 泛化结论；登录自启未在 CI 或自动测试中验证；桩测试不覆盖游戏物理 |

### Roadmap

- **Phase 05：评估与智能体优化**。固定配置与随机种子，记录训练曲线、回合结果和中断率；在现有契约内做奖励与超参数对比，只有真实数据支持时才报告结论。
- **Phase 06：演示与项目整理**。补充架构图、演示录屏、复现实验说明和作品集材料；不把训练检查点包装成“已击败 Boss”的成果。
- **工程改进（可选）**：为 C# / Python 测试增加 CI，扩展跨进程集成测试与配置校验；当前未实施。

## 已知限制

- **场景范围**：Boss 训练仅单人模式、史莱姆王、Windows；没有多 Boss、多人联机、Linux 支持或云端训练。
- **效果证据**：没有可量化的胜率提升、样本效率或泛化结论；`last.zip` 是训练检查点，不是“已学会击败 Boss”的证明。
- **重置范围**：只重置竞技场、角色和回合状态，不恢复完整世界；续训不恢复未完成 rollout 或上一回合的游戏世界。
- **测试范围**：C# 测试以桩 / 逻辑测试为主，Python 测试使用模拟环境与真实 CPU PPO；自动测试不等于完整游戏物理或生产环境验证。
- **服务与档案**：登录任务属于当前用户环境；断电或强杀可能丢失最后一次未保存模型；没有删除、云同步或数据库；大量 CSV 首次统计可能较慢。
- **旧数据**：旧档案缺少回合时长 / 装备定义时按文档默认值解释，无法还原未知历史设置；不兼容模型会被拒绝加载。
- **UI / IME**：模组自绘候选列表可自适应窗口，但 Windows 系统输入法候选窗由操作系统绘制，模组无法移动。

## 文档

| 文档 | 内容 |
|---|---|
| [docs/README.md](docs/README.md) | 文档索引、阶段状态与验证边界 |
| [docs/resume-project.md](docs/resume-project.md) | 简历项目描述、技术栈与面试介绍 |
| [Phase 04 训练档案与实验管理](docs/phase-04-t08-training-archives.md) | 当前使用说明、档案格式、验收步骤 |
| [Phase 04 服务补丁](docs/phase-04-t08-service-patch.md) | 登录自启、资源实测、中文档案目录与升级步骤 |
| [Phase 02 观测契约](docs/phase-02-observation-contract.md) | V1 观测字段、偏移与语义 |
| [Phase 03 V2 观测契约](docs/phase-03-t04-observation-v2-contract.md) | V2 布局、质量与策略观测 |
| [Phase 04 训练工具包](docs/phase-04-t01-training-toolkit.md) | 离线工具、配置、预检查与恢复 |
| [Phase 04 游戏内训练面板](docs/phase-04-t07-mod-training.md) | 面板、后台控制、暂停 / 停止保存 |
| [AGENTS.md](AGENTS.md) | 开发规范、目录职责、Git 与验收约束 |

更完整的验收报告、任务卡和历史记录见 [docs/README.md](docs/README.md)。

## 开发说明

本项目使用 Codex、DSH 等 AI Agent 辅助实现与文档整理；技术决策、代码审查、游戏内验收和 Git 操作由项目负责人完成。AI 不代替人工验收，也不自动提交、推送或改写 Git 历史。所有 Agent 遵循 [AGENTS.md](AGENTS.md)。

Phase 06 是最后一个正式开发阶段；完成后采用自由增量开发，不再新增 Phase 编号。

## P05-T02：统计与独立评估

Mod 0.4.1 / 服务协议 v8。在训练状态页查看实时统计，实时曲线按有效战斗回合序号展示单回合与近 10 回合平均奖励；档案详情进入统计子页切换奖励、胜率、伤害和耗时，选择原始 / 10 / 100 回合窗口。检查点可进行默认 20 回合的独立推理评估，训练与评估互斥。导出文件保存至 `logs/exports/`。详细口径与人工验收见 [P05-T02 说明](docs/phase-05-t02-statistics-evaluation.md)。

回合时限统一支持 **10–600 整数秒**：新建默认 30 秒；分支与独立评估默认来源时限，可自定义。普通续训始终沿用档案配置。详见 [回合时限增量修复](docs/phase-05-round-duration-fix.md)。
