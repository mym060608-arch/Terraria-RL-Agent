# P04-T07：游戏内训练控制与后台运行

代码已实现；游戏加载、双屏训练和登录任务注册仍待人工验收。未启动游戏、未安装登录任务、未运行真实游戏训练，未 Commit/Push。

## 首次配置与日常使用

分发目标是 Workshop Mod + GitHub 仓库；本任务没有执行 Workshop 发布。当前开发版需要在 tModLoader 开发模组界面编译并重新加载。

在仓库根目录运行一次：

```powershell
powershell -NoProfile -File .\training\setup-service.ps1
```

脚本使用已有 `.venv-train`，没有时通过 `py -3.13` 创建；需要本机已安装 Python 3.13。按原 requirements 安装依赖，不修改全局 Python 或 PATH。需要联网，首次 PyTorch 下载可能较大。当前训练沿用 T06 的 CPU PPO。

输入 `YES` 才注册并请求启动当前用户的 `TerrariaRLBridge-TrainingService` 登录任务；也可显式传 `-EnableAutoStart` 表示授权。不使用管理员权限，执行 `.venv-train/Scripts/pythonw.exe -m training.service`，不安装额外启动器。注册失败会报错，不会改用管理员权限。已存在任务不覆盖；移动仓库前先卸载任务，再重新配置。日志在 `logs/training-service.log` 和 `logs/training-service-console.log`。

日常进入已标记的专用训练世界（T05 的 `rltraining-arena-v1`），使用可丢弃的软核 `RLTraining` 角色，关闭自动暂停、聊天和背包。按 **P** 打开面板（可在游戏按键设置修改），选择新训练或继续最近模型。面板明确提示训练会替换测试角色装备及属性。默认 10000 步、30 秒，可用按钮调整步数或选择 256 步短训，回合可选 10/20/30/60 秒。关闭面板不影响训练。

面板显示真实服务连接结果、累计模型步数、本次任务回合数/胜利次数/最近完整回合奖励。错误原因在面板显示（过长截断），完整异常见日志。服务不可用时不能宣称训练已启动。首次模型初始化可能需要几秒。新建保持旧模型文件；续训选 `runs/boss-*/last.zip` 中修改时间最新的模型。

卸载自动启动（先停止并保存）：

```powershell
powershell -NoProfile -File .\training\remove-service.ps1
```

输入 `REMOVE` 后停止并删除登录任务，保留虚拟环境、模型与日志。任务被外部强制结束、关机或断电时不能保证完成最后一次保存。

## 实现与边界

- PPO、12 维观测、动作与奖励沿用 T06。每轮角色/弹药/Boss/竞技场起点重置仍由原 `BossArenaSystem` 执行。
- 动作通道仍为 `127.0.0.1:7778`；面板控制通道为 `127.0.0.1:7779`，短连接 JSON 行协议。控制通道不接受脚本、任意路径或程序执行请求。服务独占端口并限制一个训练线程；Mod 从不启动 Python/PowerShell，也不发送系统键鼠输入。
- 服务先连接动作通道并确认游戏端释放旧输入，然后报告等待授权；只有发起本次训练的游戏面板才重新授权并启动回合。保留新连接撤销旧授权规则。
- 暂停是**安全停止采样、保存模型后续训**，不是冻结整个 PPO 算法。保存策略、优化器和累计步数，未完成 rollout 丢弃；续训新建环境与回合。停止/暂停完成前显示 saving，保存使用 pending.zip 后原子替换 last.zip，不覆盖其他运行目录。
- 面板控制连接正常采用 8 秒租约；仅动作通道仍反馈游戏更新停顿时，租约临时放宽至 35 秒。单次动作/更新恢复等待最多 30 秒，超时仍停止。动作断线、离开世界、NumPad3 急停及其他 UI 安全规则仍有效。异常也尝试保存；保存失败显示错误。模型最后保存成功不代表已学会击败 Boss。

本机 `tModLoader.dll` 的 `Main.DoUpdate` 检查证实：单人失焦时会在 `DoUpdate_HandleInput`（包含 ModSystem.PostUpdateInput）之前设 gamePaused 并 return。关闭 autoPause 不足以解除这个分支。经负责人明确授权，使用两处最小 MonoMod IL 补丁：首先修改 `hasFocus` 赋值后的早退条件，专用训练授权期间允许继续更新。其次在 Player.Update 的 ResetControls 后，仅失焦且专用训练时补调用本 Mod 的 SetControls，因为原生失焦路径会跳过该钩子；不进入原生键鼠读取分支。**不改 Main.hasFocus，不伪造窗口焦点**。Hook 匹配失败时禁止面板启动训练。训练期间将 FNA InactiveSleepTime 暂设为零，结束恢复；普通模式继续失焦停止。短暂保留训练更新权以处理断线清理，不让失焦早退阻挡停止钩子。

回合秒数按 60 游戏 tick 计算，实际耗时受后台帧率影响；没有承诺最小化运行。动作仍在 750ms 过期；短暂窗口停顿后等待主线程心跳恢复及新的竞技场 tick，读取实际部分执行的转移继续 PPO，不重放过期动作、不把旧观测当新样本。超过恢复窗口、身份变化或撤权仍停止。Codex 未进行双屏游戏内验收。

参考：[官方 ModSystem API](https://docs.tmodloader.net/docs/stable/class_mod_system.html)、[官方 Main 补丁](https://github.com/tModLoader/tModLoader/blob/stable/patches/tModLoader/Terraria/Main.cs.patch)。实现同时以本机程序集编译和指令检查为准；未修改安装文件。

## 人工验收

1. 开发模组界面编译/加载，确认 P 面板；首次配置后确认显示服务已连接。
2. 选择 256 步、30 秒并新建训练；窗口放副屏，主屏操作其他软件，观察步数/回合持续推进，其他软件不接收游戏动作。检查每轮角色与 Boss 重置。
3. 暂停，等待 paused；确认新的 `last.zip` 存在，再继续训练。停止后重新加载游戏/服务，从最近模型续训，检查累计步数继续增加。
4. 分别验证 NumPad3 急停、离开世界、服务断线均释放移动与射击。普通模式失焦仍停止。
5. 登录任务注册、重新登录后的无窗口启动和卸载需在真实用户会话验收；此处仅提供脚本，没有代替用户执行。

自动验证：正式模组通过本机 tModLoader 引用执行 `dotnet build -p:BuildMod=false -p:TargetFramework=net8.0`，0 错误、1 个既有 AimWeaponSource 警告。动作/安全桩测试 86 项、训练世界桩测试 90 项通过。Python 服务和 Boss 环境共 9 项测试通过（含暂停/停止后实际生成检查点），覆盖本机回环、重复实例拒绝、参数校验、真实 CPU PPO 在模拟回合中保存并续训至累计 256 步（优化器状态非空）。PowerShell 两个脚本通过语法解析；未执行依赖安装、任务注册或卸载。新增快捷键本地化为手工补充，未产生其他本地化变化。不把编译或桩测试等同于上述人工验收。

## 2026-11-18 人工反馈修复

- 根因证据：本机 client.log 的 `00:52:09.798 Device Reset` 显示 DISPLAY1→DISPLAY2，与动作连接退出同时；服务日志两次记录 `action cancelled: timeout`。原代码把一次动作过期直接当作致命错误。动作超时回放测试先失败，修复后通过。8 秒控制超时是较长拖动时的另一条风险路径，原日志不足以证明本次由它触发。
- 快捷键：本机 `KeyConfiguration.SetupKeys` 为 Mod 键创建空列表；注册默认 P 不等于当前配置已有 P。现在在输入配置加载后，每个配置对象仅补一次空绑定，保留现有非空自定义键。会话中主动清空不立即回填；下次重新加载时空绑定恢复默认 P。沿用 tML 的配置保存机制和原本地化键，不直接编辑用户配置文件。参考[官方 KeyConfiguration](https://github.com/tModLoader/tModLoader/blob/stable/patches/tModLoader/Terraria/GameInput/KeyConfiguration.cs.patch)。
- 新日志：服务记录带时间戳的 `game_update_wait/resumed`、`action_timeout_recovered`、`control_channel_timeout`、停止请求原因和最终状态；游戏 `[TrainingControl]` 记录窗口/适配器/焦点、输入更新间隔和两个 Hook 状态。撤权原因独立保留，后续自动停止不会覆盖首次原因。
- 本次验证：模组编译通过（既有警告 1 项），Python 14 项、动作/安全/默认键测试 91 项通过。PowerShell 两个脚本 SHA256 与修改前一致，UTF-8 BOM 保留。未修改安装文件或既有模型，未运行游戏内验收。
- 复测前：先停止保存，退出游戏或重载模组，并在 Windows 任务计划程序中结束再运行 `TerrariaRLBridge-TrainingService`（否则常驻服务仍执行旧代码）。随后验证首次 P、自定义为其他键后重启保留；训练中拖至副屏、失焦操作主屏，短停顿应恢复。再测试暂停/停止、NumPad3、离开世界、断线，核对面板原因与日志。
