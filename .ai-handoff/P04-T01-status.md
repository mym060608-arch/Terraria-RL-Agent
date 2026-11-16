# P04-T01 接力记录

- 基线 HEAD：cfd023eade317a00044d1509fa1b5abcf6882cc2；main；开始时工作区干净。
- 已读取任务卡、AGENTS、README、P03-T04 契约、环境和训练准备代码。
- 当前：实现独立 PPO 配置、记录器、会话、检查点、评估及 CLI；不修改 C# 与既有环境契约。
- 依赖：现有 gymnasium 1.4.0、numpy 2.5.5；torch/SB3/TensorBoard 未安装。未下载大型包。
- 方案：仅在完整 PPO 优化结束后发布检查点；异常传播并终止会话，不把失败 step 写入 buffer；恢复至新实验目录，重新 reset/授权。
- 待完成：实现、离线测试、旧回归、文档；真实 SB3 smoke 取决于可选依赖。真实游戏测试和正式训练均不执行。
- Git：不 Commit/Push/Tag。所有改动保留待人工验收。

## 实现单元更新

- 已新增 toolkit_config、records、session、train/resume、evaluation/evaluate/report；preflight 增加 CLI（旧函数保留）。
- 已生成 movement / ppo-offline / evaluation JSON 示例，增加可选依赖、路径示例和产物忽略规则。
- 配置实例化已实际通过；尚未测试会话。下一步：新增针对中断、死亡、尾部损坏、兼容拒绝和可选 SB3 的自动测试，执行旧回归。
- 一致检查点使用原子 ZIP + latest.json 指针；检查点带配置、契约、版本及 RNG。恢复只续优化，不恢复物理世界或 rollout。

## 自动验证更新

- training: `python -m unittest discover -s training/tests -q`，77 项：76 通过 / 1 跳过（真实 SB3 smoke 缺依赖）。临时目录使用仓库 `.ai-scratch/test-temp`；初次沙箱临时目录权限失败，未修改旧断言。
- rl_agent: `python -m unittest discover -s rl_agent/tests -q`，151 项全部通过；首次沙箱 localhost socket 拒绝，获得工具提权批准后正常跑模拟服务器。
- C# `dotnet run --project terraria_mod/tests/ActionControl.Tests/ActionControl.Tests.csproj --no-restore`：39 项通过；TcpBridge.Tests 同类命令退出 0。
- preflight 离线通过，framework_installed=false、game/auth=not_checked；train CLI 清楚报告缺失 torch/SB3/TensorBoard 并退出 2。
- 发现并修复新增测试脚本故障序号（合成环境按已完成步计数）；既有环境未修改。
- 依赖无变化，未运行真实 PPO、真实游戏或正式训练。当前重点：文档、差异检查、可选依赖 smoke 的待验收说明。

## 最终交接（代码交付，部分验证；等待人工验收）

- 当前 HEAD 仍为 cfd023eade317a00044d1509fa1b5abcf6882cc2。未提交改动包括 `.gitignore`、README、training README/preflight/readiness，新增 toolkit_config/records/session/train/resume、3 个训练配置及 paths.example、requirements、test_toolkit、evaluation 两个入口、正式交付文档和本记录。没有删除文件，没有改 rl_agent 或 C# 源码。
- 补充首次 TCP 连接等待人工 enable（默认 60 秒），只轮询，不发动作或自动重连；世界身份变化即拒绝。模拟等待授权/身份变化测试通过；真实游戏时序未测试。
- 最终 training 共 80 项：79 通过、1 跳过；rl_agent 151 全部通过；C# 11 个测试工程全部退出 0。
- 检查点失败保护测试发现 Windows rb 句柄 fsync 错误，已改 rb+ 并验证原子指针保护。测试使用假模型 ZIP，不能视为真实 SB3 已保存成功。
- 实际记录器演示在忽略的 runs/toolkit-offline-verification-e83f2ce6 下：2 个固定动作合成回合，一次成功一次截断；非 PPO 学习结果。compileall、CLI help 和忽略规则检查通过。
- 文档：docs/phase-04-t01-training-toolkit.md 给出安装、训练/恢复/评估、授权、数据目录、恢复边界、真实测试结果及验收步骤；README 已链接。
- 尚未完成验证：缺 torch/SB3/TensorBoard，未运行真实 PPO 参数更新、保存加载、恢复及评估 smoke；未锁定经实测依赖组合；未做新克隆或真实游戏验收。
- 下一步：负责人按文档选择 CPU Torch 安装方案（下载数百 MB/安装数 GB 级，未代为下载），安装可选依赖后运行 `python -m unittest training.tests.test_toolkit -v`，核验未跳过的真实 SB3 smoke，再按文档执行人工验收。不要把合成测试通过等同正式训练授权。
- 没有后台训练、没有 Git Commit/Push/Tag、没有下载模型或修改游戏存档。后续接手先检查真实 diff 并保留这些未提交改动。

## P04-T01-A 执行记录（2026-11-16）

- **离线验证通过，等待负责人验收**。main / HEAD cfd023eade317a00044d1509fa1b5abcf6882cc2 不变，原有未提交工作全部保留。
- 独立 .venv-train：Python 3.13.17、pip 26.2.2、Torch 2.10.0+cpu、SB3 2.9.2、Gymnasium 1.4.0、NumPy 2.5.5、TensorBoard 2.21.0。dry-run、安装、pip check、CPU 运算及默认 preflight 通过；CUDA=false，无 CUDA 依赖。官方 wheel 总下载约 157 MB。
- 原 .venv 全部文件哈希及依赖快照前后一致。没有全局安装、系统配置修改或项目依赖约束修改。
- 工具包测试 15/15 通过，0 失败、0 跳过，包含真实 SB3 smoke。另行持久 CLI 验证训练 16 步、恢复至 32 步；两段均有 99,460 个参数分量发生有限非零变化，保存加载/优化器保持/父目录隔离/独立合成评估均通过。
- 真实 PPO 中注入 KeyboardInterrupt 和 RuntimeError：第 10 次 step 失败，latest 仍为第 8 步，状态 interrupted；JSONL、TensorBoard 数值及兼容拒绝核验通过。合成成功不代表 Terraria 能力。
- 安装初次 ensurepip 与 sandbox 网络失败已通过进程临时目录及工具权限流程解决；解释器定位警告仍存在但不影响实测。未改功能源码。
- 本次变更仅 .gitignore、training/README.md、docs/phase-04-t01-training-toolkit.md、本记录。没有删除。证据在 .ai-scratch/p04-t01-a，真实模型/日志在 runs/p04-t01-a，全部忽略且未被 Git 跟踪。完整版本、运行路径、指标、局限及人工步骤见正式交付文档文末 P04-T01-A 节。
- 未启动游戏/TCP、未进行正式训练/游戏内验收，未 Commit/Push/Tag，未进入 P04-T02。任务完成后停止，交由负责人验收。
