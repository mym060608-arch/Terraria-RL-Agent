# P03-T02 — 最小远程动作通道与安全控制

日期：2026-11-16。**已实现，自动测试通过；游戏内测试和最终人工验收未测试，等待负责人反馈。** 不进入 P03-T03，不执行 Commit / Push / Tag。

## 1. 基线与范围

开始时 `main / 03b70e7`，工作区干净。已检查 AGENTS.md、README、P03-T01、Phase 02 验收报告、Phase 01 控制器、Transport 全部实现、Python 客户端及现有测试。

实测 Python 3.13.17、.NET SDK 8.0.427，本机 tModLoader.dll ProductVersion 为 `1.4.4.9+2026.09.3.1|2026.09|stable|Stable|4f072c7a2aaad0c35ef7455f5195c526f2a9066a|5250978667663313130`。只实现水平移动、跳跃、停止，不改坐标、速度、物理参数或 Observation。44 字段、2755 维、`observation-v1-proposal-3` 保持原样。没有实现 Gymnasium、奖励、reset/step、攻击、瞄准、钩爪或训练。

## 2. 逐文件变更

路径相对仓库根目录，无删除。

| 文件 | 变更及原因 |
|---|---|
| terraria_mod/TerrariaRLBridge/Transport/RemoteActions.cs | 新增；有界状态机、授权、世界身份、时限、跨线程互斥 |
| terraria_mod/TerrariaRLBridge/Transport/ActionProtocol.cs | 新增；严格 V2 JSON 解析与拒绝 |
| terraria_mod/TerrariaRLBridge/Transport/BridgeProtocol.cs | 修改；支持 V2 分帧，默认编码仍为 V1 |
| terraria_mod/TerrariaRLBridge/Transport/BridgeServer.cs | 修改；分离 V1/V2 路由，断线/关闭撤权 |
| terraria_mod/TerrariaRLBridge/Transport/BridgeSystem.cs | 修改；本地 enable/disable、主线程安全门、世界重置 |
| terraria_mod/TerrariaRLBridge/Players/RLControlPlayer.cs | 修改；SetControls 原生输入、释放与 Phase 01 互斥 |
| rl_agent/tcp_client.py | 修改；新增 action_status/action/stop_action，默认 V1 不变 |
| terraria_mod/tests/ActionControl.Tests/ActionControl.Tests.csproj | 新增；链接实际控制器和动作状态机源码 |
| terraria_mod/tests/ActionControl.Tests/GameStubs.cs | 新增；游戏输入和 ModLoader 最小替身 |
| terraria_mod/tests/ActionControl.Tests/Program.cs | 新增；39 项控制及状态机检查 |
| terraria_mod/tests/TcpBridge.Tests/Program.cs | 修改；增加合成本地主线程授权、安全和 Tick 命令 |
| rl_agent/tests/test_action_bridge.py | 新增；10 项 Python/V2 测试 |
| docs/phase-03-t02-action-control.md | 新增；本报告 |

未改依赖、原模组工程、Junction、安装配置、存档、本地化、.gitignore 或 Observation 源码。

## 3. 协议与兼容

仍为 IPv4 `127.0.0.1:7778`、单客户端串行处理、backlog=1。帧为 4 字节大端 body_length + version:uint8 + type:uint8 + request_id:uint32 大端 + payload，body 长度 6～65536。正式服务每次空闲/读写整体截止时间 5 秒。

V1 的类型及语义不变，V1 type=11 仍拒绝，不执行动作。V2 不承载 Observation；同一 socket 可交替发送 V1 观测与 V2 动作。V2 type<10 返回既有 V1 unsupported_version 错误并关闭；非法帧版本/长度也走既有 V1 错误关闭路径。V2 type>=10 的未知类型返回 V2 rejected。原有 11 项测试未改断言且全部通过。

| V2 type | 请求 payload | 响应 |
|---|---|---|
| 10 状态/身份 | 空 | type=140，UTF-8 JSON |
| 11 单次动作 | 五个字段，见下文 | type=140，received/rejected |
| 12 停止 | transport_instance_id、action_world_id | type=140，received/stop_requested 或 rejected |

动作字段：`transport_instance_id`、`action_world_id`、`move_x`（整数 -1/0/1）、`jump`（布尔）、`ticks`（整数 1～30）。重复键、多余/缺失键、错误类型、溢出、非法范围均拒绝。布尔不能冒充整数。

transport_instance_id 每次创建服务重新生成；action_world_id 是独立随机 GUID，在世界加载/卸载/ClearWorld 时更新。它不是 Observation.world_session_id，不改变观测契约。动作/停止均校验双身份，旧世界/旧服务返回 world_mismatch/instance_mismatch。身份不是秘密或身份认证：本机其他进程在负责人授权后也可能控制角色。

状态查询字段：transport_instance_id、action_world_id、enabled、safe、action_id、state、reason、applied_ticks。仅保留最后一条已接受动作记录；拒绝不覆盖它。action_id 在控制器生命周期内递增，客户端应核对 received.action_id，不能将新动作状态归给旧动作。客户端不自动重试、重连或授权。

## 4. 生命周期、安全与线程

1. 初始 idle/禁用。本地 enable 要求服务运行、角色未死亡且 Phase 01 未自动移动；关闭聊天并刷新安全上下文后才可接受动作。
2. 接收验证身份、授权、最近 250ms 内主线程安全心跳、参数和空闲槽位。返回 received 仅表示接收。已有 received/applied 时返回 busy，不替换、不续期、不排队。
3. 主线程 SetControls 每次消费一个 Tick，写 controlLeft/controlRight/controlJump。输入写入和状态发布在同一短锁内，完成写入才发布 applied/applied_ticks。网络线程不调用回调、不读写 Player/Main。
4. 第 N 次输入后，下次控制更新进入 completed 并释放。另有从接收开始计的 750ms 单调实时时限，超时 cancelled/timeout。不依赖下一请求；低帧率可能提前取消，不保证 N Tick 必达。
5. 暂停、死亡/ghost、失焦、聊天/背包、对话、文本输入、地图、菜单、编辑箱子/告示牌、blockInput、多人/非本地角色沿用 Phase 01 门禁，取消为 unsafe_context。恢复上下文不恢复旧动作；这些条件一般不撤销本地授权，需要新请求才能再次动作。
6. NumPad3 撤权并释放，优先于方向启动键。远程授权期间 NumPad1/2 不启动 Phase 01；Phase 01 已运行时 enable 被拒绝。远程仅覆盖三个控制位，未接管其他手动输入。
7. TCP EOF/截断/超时/关闭、服务停止撤权；世界重进、模组重载不恢复授权。网络取消后的释放发生在下一个主线程输入/控制钩子，不是后台直接清 Player。stop ACK 只确认取消登记，不证明游戏物理停止。
8. ReleaseRemote 只在曾写远程输入时清零一次，之后不持续阻断手动操作。切换边界可能抑制一次输入更新中的手动方向/跳跃，须人工核验手感；不清速度，惯性和空中运动仍按原游戏物理继续。

主线程完全停滞时后台不能强行清输入；恢复后先检查时限与安全门，不再次应用过期动作。不承诺硬实时停止或精确逐帧同步。

接口依据：[ModPlayer.SetControls/ProcessTriggers](https://docs.tmodloader.net/docs/stable/class_mod_player.html)、[ModSystem.PostUpdateInput](https://docs.tmodloader.net/docs/stable/class_mod_system.html)。已查阅官方 stable 文档并通过真实程序集编译；替身测试不证明引擎调度顺序。

## 5. 实际执行的测试

仓库根目录 PowerShell，以下命令已实际执行，最终退出码均为 0：

```powershell
dotnet build terraria_mod/tests/ActionControl.Tests -v quiet
dotnet run --project terraria_mod/tests/ActionControl.Tests --no-build
dotnet build terraria_mod/tests/TcpBridge.Tests -v quiet
dotnet run --project terraria_mod/tests/TcpBridge.Tests --no-build -- --self-test
.venv/Scripts/python.exe -m unittest discover -s rl_agent/tests -v
dotnet msbuild terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj /t:Build /p:BuildMod=false /p:TargetFramework=net8.0 /v:minimal
dotnet msbuild terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj /t:Rebuild /p:BuildMod=false /p:TargetFramework=net8.0 /v:normal
git diff --check
```

| 套件 | 通过 | 失败 | 跳过 | 范围 |
|---|---:|---:|---:|---|
| ActionControl.Tests | 39 | 0 | 0 | 状态机、并发、实际控制器源码+替身，含 Phase 01 左右/停止/手动回归 |
| TcpBridge.Tests --self-test | 4 | 0 | 0 | 邮箱并发发布、副本隔离、过期、清空 |
| test_action_bridge.py | 10 | 0 | 0 | 1 项参数单元测试 + 9 项真实回环 TCP 测试 |
| 原 test_tcp_bridge.py | 11 | 0 | 0 | V1 回归，含 2 项 Python 假服务端测试 |
| Python 合计 | 21 | 0 | 0 | Ran 21 tests / OK |

两个测试工程分别为 0 warning / 0 error；模组真实程序集 Rebuild 为 **0 警告 / 0 错误**。BuildMod=false，不部署游戏。git diff --check 通过。

真实 TCP 使用仓库 BridgeServer 和合成状态，覆盖未授权/非法参数/双身份、生命周期、busy、时限、拆包粘包、V1 动作拒绝、断线和空闲撤权、紧急停止/不安全上下文取消、服务停止完成等待、重启身份和默认禁用。没有连接真实游戏。

未发现现成 Phase 01 控制自动测试工程，本次新增直接链接控制器源码的替身回归。没有运行无关的完整 Phase 02 193 项回归；Observation 源码未改，V1 通信回归已执行。

过程记录：首次编辑脚本默认 GBK 解码中文失败，改为显式 UTF-8。首次沙箱网络测试因 WinError 10013 失败（夹具重复发现时 37 项中 36 error、1 通过）；修正夹具复用以消除重复计数，并经工具权限审查执行本机回环，19 项通过；补充空闲断线和重启后最终 21 项通过。没有删除失败断言或跳过测试。沙箱 Python 启动器仍有历史 `Failed to find real location` 提示，但脚本实际运行；模组 Rebuild 有 CompilerServer 无法连接提示后编译完成，最终仍为 0 警告/0 错误。未修改环境配置。

游戏界面编译/加载、自动游戏冒烟、真实游戏输入、最终人工验收：**未测试**。当前没有已建立的可靠 GUI 自动化能力，未安装插件，未用 Work 替代验收。

## 6. 游戏内人工验收

所有下列现象均为预期，实际结果仍未测试。负责人记录时间、日志、Python JSON/action_id、实际现象及结论。异常时先 NumPad3，再 disable，必要时 stop。只使用现有安全场景，不修改/覆盖存档。

命令：`/rlbridge start` 启动但不授权；`/rlbridge enable` 明确授权；`/rlbridge disable` 撤权/释放但保留只读服务；`/rlbridge status` 显示授权和服务状态；`/rlbridge stop` 撤权并关服务。NumPad3 最高优先级停止。

### 单次安全动作

游戏内 start、enable，关闭聊天。PowerShell 在仓库根目录执行下面代码，5 秒内切回游戏。只发送一次 10 Tick 向右、不跳跃动作，不重试。测试左移将 1 改为 -1；跳跃用 move_x=0、jump=True、ticks=1。每轮断线后重新 enable。

```powershell
@'
import time
from rl_agent.tcp_client import BridgeClient
print("5 秒内切回游戏；NumPad3 随时停止", flush=True)
time.sleep(5)
c = BridgeClient()
try:
    c.connect()
    identity = c.action_status()
    print("identity", identity, flush=True)
    receipt = c.action(identity, move_x=1, jump=False, ticks=10)
    print("receipt", receipt, flush=True)
    if receipt["state"] == "received":
        for _ in range(30):
            status = c.action_status()
            print(status, flush=True)
            if status["action_id"] != receipt["action_id"]:
                raise RuntimeError("action identity changed")
            if status["state"] in ("completed", "cancelled"):
                break
            time.sleep(.05)
        print("stop receipt", c.stop_action(identity), flush=True)
    c.disconnect()
finally:
    c.close()
'@ | .venv/Scripts/python.exe -
```

动作可能在两次轮询间完成，未观察到 applied 不等于未应用；检查 completed.applied_ticks。received 不能视为执行成功。跳跃输入不保证实际起跳（空中或能力不可用等）。

| 步骤 | 操作、预期日志与现象 | 异常判据 | 实际 |
|---|---|---|---|
| 1 | 开发模组界面编译加载已有工程；检查本地化差异 | 编译/加载错误、覆盖未知文件 | 未测试 |
| 2 | 进入单人世界，status 为 remote_enabled=False、stopped，角色手动 | 默认授权/监听或移动 | 未测试 |
| 3 | start，日志 listening 127.0.0.1:7778；不 enable 运行脚本，rejected/unauthorized | 未授权执行、监听通配地址 | 未测试 |
| 4 | 原 `.venv/Scripts/python.exe -m rl_agent.tcp_client --count 5`，dimension=2755；只读不触发移动 | V1/维度变更、读请求改变输入 | 未测试 |
| 5 | enable 显示 remote_enabled=True；关闭聊天执行单次脚本，received→applied/completed，最多 10 次输入，然后手动 | ACK 被误判执行、无限保持、失焦仍应用 | 未测试 |
| 6 | 分别单次左/中立/跳跃；碰撞、惯性按原游戏规则 | 错方向、瞬移、输入粘住 | 未测试 |
| 7 | ticks=30，动作开始立即 NumPad3；cancelled/emergency_stop、enabled=False；与 NumPad1/2 同按停止优先 | 无法撤权、方向抢占停止 | 未测试 |
| 8 | disable 后 NumPad1/2 左右及 NumPad3 停止仍正常；远程授权时方向启动键无效 | 双控制源争用、停止后手动不可用 | 未测试 |
| 9 | 原自动移动时尝试 enable，应拒绝；若聊天安全门先取消自动移动，则允许授权但绝不共存 | 自动控制仍活动而授权成功 | 未测试 |
| 10 | 30 Tick 中分别打开聊天/背包/地图/暂停、失焦；cancelled/unsafe_context，恢复后旧动作不续行 | UI 占用仍输入、旧动作恢复 | 未测试 |
| 11 | 认可的现有场景验证死亡/ghost/NPC 对话；取消，恢复后需要新请求 | 死亡残留、复活自动续行 | 未测试 |
| 12 | 动作发出即 close 或 Ctrl+C；peer_disconnected/connection_error、disconnected；重连 enabled=False | 断线继续注入、授权恢复或无法重连 | 未测试 |
| 13 | 只发一次动作并轮询，应自然到期；另空闲超过 5 秒，timeout_or_stop/disconnected | 必须依赖下一动作才停 | 未测试 |
| 14 | 连发两动作，第二 busy；stop_action(identity) 为 received/stop_requested，随后取消/撤权 | 累积队列、stop 被 busy 阻止 | 未测试 |
| 15 | 退出世界重进；旧 identity 为 world_mismatch，enabled=False；重新查询/授权才能执行 | 旧世界动作生效、自动恢复授权 | 未测试 |
| 16 | stop/start，新 transport_instance_id、默认禁用，旧身份 instance_mismatch；重载默认服务关闭 | 端口不释放、旧身份生效、重载自动授权 | 未测试 |
| 17 | 重复 V1 和原 NumPad1/2/3 流程，检查流畅性与日志 | 回归、冻结、崩溃 | 未测试 |

30 Tick 约半秒，人工来不及时需提前安排并重复单次测试，不可把自然完成当作急停成功。可在脚本中动作接收后延迟 .05 秒就 close/stop_action，以稳定复现。服务日志仅连接生命周期，动作细节看 Python JSON，不期待不存在的逐 Tick 游戏日志。远程停止不一定显示原 Phase 01 的恢复手动文本，应核对 enabled 和实际操作。

## 7. 限制与交付结论

没有未解决的自动测试失败；真实引擎时序、切换边界手感、游戏资源释放、长期内存/性能仍未验证。短锁没有网络等待；未开展吞吐压力或长期泄漏测试。单个 BridgeClient 不支持并发调用，动作记录只有一个槽位。

历史 Ctrl+C EndOfStreamException：核对现有 IOException 捕获路径，合成 EOF/半帧/断线回归通过，但未取得原游戏异常堆栈或复现原日志，**不标记历史问题已修复**。模组重载内存警告未修改、未诊断，不声称已排除泄漏。

人工结论、实际日志附件、提交 SHA 待负责人填写。建议人工验收后由 GitHub Desktop 提交：`feat: 增加V2远程动作通道与安全控制`。Codex 停止开发，等待反馈。
