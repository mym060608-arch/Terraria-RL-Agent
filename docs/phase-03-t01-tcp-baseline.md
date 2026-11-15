# P03-T01 — TCP 通信协议与接入基线交付报告

日期：2026-11-15。状态：**已实现，负责人已确认在 P03-T01 当前任务范围内通过人工验收**。本次完成验收文档收尾，Git 提交仍由负责人执行；不代表 Phase 03 完成。

## 1. 前置核查与范围

已阅读 AGENTS.md、README、Phase 02 验收报告、Observation 契约和更新任务卡，并检查控制器、LatestV1 和 Python 目录。开始时 `main / f95a7ea`，工作区干净，Python 目录无正式代码，未找到 Phase 03 正式任务卡。负责人本次确认 Phase 02 人工验收通过且 P02-T08 已推送；未联网复核远端。本任务卡是本次进入 P03-T01 的授权，历史文档的“等待下一任务授权”不构成冲突。

兼容基线为 `observation-v1-proposal-3`、44 个命名字段、2755 个 float32 分量。未修改 Observation 源码、schema_version、布局、归一化、采集器及 Phase 01 控制器。未实现动作、Gymnasium、奖励、Reset、PPO、训练或 Tick 步进。没有新增第三方依赖。

实际 Python 为 3.13.17，.NET SDK 为 8.0.427。本机 tModLoader.dll 的 ProductVersion 为 `1.4.4.9+2026.09.3.1|2026.09|stable`（后附构建标识），与初始化记录 v2026.8.3.0 有漂移；本次按当前安装程序集编译验证，不推断旧版本兼容。

## 2. 协议 V1

只绑定 IPv4 `127.0.0.1:7778`，默认关闭。单客户端串行处理，每次一问一答；监听 backlog=1，不承诺多客户端公平性。使用 TCP，无 TLS/身份认证；同机其他进程可以读取观测。本任务不提供外部地址配置或任何写游戏状态的操作。

### 2.1 帧

所有整数及浮点二进制数据采用大端字节序。帧结构：

| 字段 | 字节数 | 内容 |
|---|---:|---|
| body_length | 4 | uint32，后续 body 字节数，不含本字段；合法范围 6～65536 |
| protocol_version | 1 | uint8，必须为 1；与 Observation schema 独立 |
| message_type | 1 | uint8，见下表 |
| request_id | 4 | uint32，响应原样回传；Python 使用 1～2^32−1 循环 |
| payload | body_length−6 | 按消息类型解释 |

接收端先完整读 4 字节，验证长度后才分配 body，再精确读取 body。因此 TCP 拆包、粘包不改变消息含义。不存在换行边界、压缩、原生结构体内存布局或 pickle。

| 类型 | 方向 | payload / 行为 |
|---|---|---|
| 1 GET_OBSERVATION | Python → C# | 必须为空；读取当前邮箱一次 |
| 2 GOODBYE | Python → C# | 必须为空；回 ACK 后关闭该连接 |
| 129 OBSERVATION | C# → Python | 下述快照；包含可用或不可用样本 |
| 130 NO_SNAPSHOT | C# → Python | 空；没有快照、暂停/菜单清空或邮箱已过期 |
| 131 GOODBYE_ACK | C# → Python | 空 |
| 255 ERROR | C# → Python | UTF-8 错误码，回包后断开；帧头不能可信解析时 request_id=0 |

错误码：`invalid_length`、`unsupported_version`、`unexpected_payload`、`unsupported_type`、`invalid_snapshot`。EOF、截断、超时属于连接层错误，不能可靠发送错误回包时直接断开。请求类型 3～127 留给后续版本设计，当前全部拒绝；收到响应类型作为请求也拒绝，没有远程自动控制入口。

### 2.2 Observation payload

`uint32 metadata_length + metadata_length 字节 UTF-8 JSON + 11020 字节 float32 向量`。

JSON 无 BOM；对象键顺序不重要，重复键及 NaN/Infinity 被 Python 拒绝。传输以下内容：

- 原样保留九项元数据：schema_version、world_session_id、sample_sequence、game_tick、player_center_world、target_identity、active_profile_id、profile_matches、sample_usable。
- uint64 session/sequence、uint32 tick 用 JSON 整数表达，Python int 精确解析，包括 uint64 最大值。其他语言消费者不得经过会丢失 53 位以上整数精度的 Number 转换。
- player_center_world 为两个有限数，源为 C# float32；JSON 采用 System.Text.Json 数值序列化。target_identity 为字符串或 null，active_profile_id 为字符串，两个状态字段为 JSON bool。
- 调试信息 capture_fault（bool）、invalid_reasons（九个字符串，按既有九组顺序），不进入模型向量。
- dimension=2755、dtype=`float32-be`；fields 为 44 个 `{name, offset, length}` 对象，直接从既有 C# Fields 表导出。Python 与固定契约表逐项核对，拒绝顺序或维度变化。
- transport_instance_id：每次启动服务生成的 32 位小写十六进制 UUID。它是**传输元数据**，不是修改 world_session_id，也不计入 44 字段。

向量逐索引传输 IEEE 754 binary32，既有 bool 模型分量仍是 0/1 float32。多维展开完全复用既有向量顺序，不重排、不再次归一化。服务端检查长度和有限数；客户端检查完整负载长度、dtype、字段表、2755 个有限分量、九组 validity 的 0/1 及 sample_usable 的基本一致性。Python 返回不可变 tuple，元素是解码后的 Python float（精确表示 binary32 值），不是 NumPy 数组或 float32 对象。

未知协议版本/schema/dtype/布局均拒绝，不自动降级。额外 JSON 元数据键允许忽略；现有字段语义、长度、类型或消息语义变更必须重新评审并升级对应版本。未知消息类型不会被当作未来动作执行。

### 2.3 消费语义与超时

- `BridgeClient.observation()` 返回 None：无快照，不是全零模型样本。
- 返回 Observation 且 sample_usable=false：收到真实存在但不可用于正常决策的样本；仍保留向量、死亡标记、身份和原因。
- ConnectionError：拒绝连接、断连、EOF、截断或网络错误；BridgeTimeout 为其子类，单独表示超时。
- ProtocolError：长度、版本、结构、数据、响应关联或同会话序号回退错误。发生错误即关闭客户端 socket，避免下一次请求误读残留字节。
- C# 从等待下一帧开始到该响应写完，共用 5 秒截止时间，包含空闲等待、慢速拆包与写阻塞；Python 默认连接超时 3 秒、单次请求整体 3 秒。服务端停止通过 CancellationToken 取消 accept/read/write，主线程不等待。
- 同一客户端对象重连保留最后身份；同服务同世界相同序号标记 duplicate，大于旧序号标记 advanced，小于旧序号拒绝。世界变化标记 new_session；服务实例变化标记 new_server；首次为 first。允许采样跳号，TCP 请求不是“一步游戏”。None 不清除最后身份。重启 Python 创建新对象则重新建立比较基线。
- 原 world_session_id 只是内存计数，模组重载会重用数值，所以传输实例 ID 是跨服务比较边界。停止再启动同一模组服务也会建立新边界。

## 3. 线程与生命周期

`LatestV1` getter 内部读取 Main 状态，因此只在 BridgeSystem.PostUpdateInput 游戏主线程调用。网络端完全不调用 LatestV1、Main、Player、采集器或控制器。主线程仅将已经完成的不可变快照引用发布到 SnapshotMailbox，不序列化、不等待网络。邮箱以 Volatile 原子发布一个包含快照与单调时间戳的不可变 Entry；网络线程一次读取该 Entry，序列化同一份快照，避免跨样本拼接。

同一对象重复发布不刷新时间戳，500 ms 没有新快照即视为无样本。世界加载/卸载、ClearWorld、停止/卸载模组清空邮箱。暂停/菜单时 LatestV1 返回 null，经输入钩子清空；输入回调停滞则由 500 ms 到期保护兜底。该上限是网络消费保护，不改变 Observation 字段，也不是严格采样年龄或 Tick 同步保证。

后台已取得的快照可能在清空发生前开始序列化并随后抵达客户端；它仍是完整的旧身份样本，不能声称暂停瞬间不存在在途响应。消费者必须按身份判断，不把接收时间当采样时间。正常输入钩子读取前一个已完成更新的快照，可能落后一帧；暂停、失焦和世界切换行为已获负责人确认通过，但不据此宣称精确逐帧时序已经测量。

服务启停独立于世界生命周期：退出世界保留本机监听并返回无样本，进入新世界后恢复；卸载模组必停。多人/专用服务器不提供有效样本，启动命令限单人。默认没有自动控制，连接断开也没有网络动作需要撤销；不会取消或改写用户先前主动启用的 Phase 01 键盘控制，停止仍使用 NumPad3。

## 4. 逐文件变更

| 文件 | 操作与职责 |
|---|---|
| terraria_mod/TerrariaRLBridge/Transport/BridgeProtocol.cs | 新增；分帧、版本/长度约束与快照编码 |
| terraria_mod/TerrariaRLBridge/Transport/SnapshotMailbox.cs | 新增；不可变快照跨线程发布与过期 |
| terraria_mod/TerrariaRLBridge/Transport/BridgeServer.cs | 新增；本机异步 TCP、截止时间、错误与生命周期 |
| terraria_mod/TerrariaRLBridge/Transport/BridgeSystem.cs | 新增；主线程只读接入及 `/rlbridge` 本地命令 |
| rl_agent/observation_layout.py | 新增；固定 44 字段布局与版本常量 |
| rl_agent/tcp_client.py | 新增；协议解码、同步请求、分类错误、序号与命令行工具 |
| rl_agent/tests/test_tcp_bridge.py | 新增；11 项真实 TCP/合成快照自动测试，部分测试包含多个畸形案例 |
| terraria_mod/tests/TcpBridge.Tests/TcpBridge.Tests.csproj | 新增；无外部测试包的独立合成宿主工程 |
| terraria_mod/tests/TcpBridge.Tests/Program.cs | 新增；C# 服务测试宿主、邮箱并发/副本/过期/清空检查 |
| docs/phase-03-t01-tcp-baseline.md | 新增；本报告与验收操作 |
| README.md | 修改；准确反映 TCP 已通过有限范围人工验收、保留风险及后续未实现项 |

无删除；没有修改 csproj 原工程、游戏安装文件、存档、Junction、本地化、.gitignore 或历史阶段报告。

## 5. 自动测试与编译证据

在仓库根目录 PowerShell 执行：

```powershell
dotnet build terraria_mod/tests/TcpBridge.Tests -v quiet
dotnet run --project terraria_mod/tests/TcpBridge.Tests --no-build -- --self-test
.\.venv\Scripts\python.exe -m unittest discover -s rl_agent/tests -v
dotnet msbuild terraria_mod/TerrariaRLBridge/TerrariaRLBridge.csproj /t:Build /p:BuildMod=false /p:TargetFramework=net8.0 /v:minimal
git diff --check
```

| 检查 | 本次结果及界限 |
|---|---|
| 测试宿主编译 | 通过，0 warning / 0 error |
| 邮箱自测 | 4 项通过：10 万次并发发布/读取无撕裂、CopyVector 副本隔离、500 ms 到期、清空 |
| Python unittest | 11/11 通过；真实运行 C# BridgeServer，快照全部为合成数据 |
| 消息往返/主动关闭 | 通过，包括空快照和不可用快照 |
| 分帧及异常帧 | 通过：逐字节拆包、两帧粘包、零/过短/超长长度、非法版本/类型/额外负载 |
| 向量及元数据 | 通过：2755 分量逐索引值/类型核对、字段倒序、NaN/Infinity、截断/多余字节、非法 schema/dtype/维度/元数据类型、uint64 最大值 |
| 异常连接 | 通过：半帧主动中断、服务端空闲超时、客户端响应超时、服务端退出时正在读取半帧、响应 ID 错误 |
| 重连 | 通过：重复、跳号、新世界、同世界回退拒绝、服务重启身份边界 |
| 模组命令行程序集编译 | 通过，引用当前安装的真实 tModLoader 程序集；BuildMod=false 不启动游戏、不打包或安装模组 |
| 游戏内开发模组界面编译/加载 | **通过**，负责人两轮实测验收结论，见第 6.1 节 |
| 真实 Terraria TCP 快照 | **通过**，负责人确认真实观测传输及 2755 维兼容；精确主线程钩子时序未独立测量 |
| 游戏内运行与人工验收 | **P03-T01 当前任务范围内通过**；两项未解决风险保留，见第 6.2 节 |

首次沙箱内网络测试因 WinError 10013 失败；获得工具权限后在沙箱外只运行回环合成测试，最终通过。最初 `dotnet build` 的参数组合触发空 TargetFramework 错误；改用上列明确的 msbuild 命令成功，没有修改工程配置。没有运行完整 Phase 02 回归或长训练。

## 6. 真实游戏测试与人工验收

### 6.1 验收结论与证据来源

负责人于 2026-11-15 在本次对话明确确认：**“P03-T01 在当前任务范围内通过人工验收。”** 其依据为两轮游戏测试、TCP 输出、`client.log` 及“无异常”的运行反馈。下表忠实记录负责人提供的最终结果，不将原先的预期步骤当作逐项原始实测记录。

| 验收项目 | 负责人确认结果 |
|---|---|
| 游戏内编译、加载 | 通过 |
| TCP 连接与真实观测传输 | 通过 |
| 2755 维 Observation 兼容性 | 通过 |
| 暂停、失焦保护 | 通过 |
| 世界切换与会话识别 | 通过 |
| 断线重连、服务启停 | 通过 |
| NumPad1/2/3 原有控制 | 通过 |
| 游戏卡顿、冻结、崩溃 | 两轮测试中未发现 |

证据口径：以上是**负责人对真实游戏测试的明确验收记录**，与第 5 节 Codex 实际执行的合成自动测试分开。本次文档收尾没有重新操作游戏，也未独立复核两轮完整 TCP 输出和 `client.log` 原文。检查仓库及系统 Documents 默认日志目录后，未定位到本次原始证据附件；因此不补造两轮测试的具体起止时间、日志路径/行号、样本数量、session/seq、哈希或逐帧性能指标。原始附件位置尚未补录，不撤销负责人已作出的有限范围验收决定。

“未发现卡顿、冻结、崩溃”仅适用于已执行的两轮测试，不等于不存在缺陷、没有日志异常或长期无内存泄漏。下列两项保留事项不被“无异常”反馈覆盖；原验收步骤中未在上述结论里单独列明的细项（例如多人保护）也不自动追加通过结论。

### 6.2 保留事项与跟踪边界

| 保留事项 | 当前状态 | 本次处理与验收影响 |
|---|---|---|
| Ctrl+C 断连时的 `EndOfStreamException` | 根因核查尚未完成；未修复 | 记录为待跟踪风险，不擅自归因或断言为无害日志；负责人明确接受其不阻止本次有限范围验收 |
| 模组重载内存警告 | 仍存在；未修复 | 记录为待跟踪风险，不将警告等同于已确认内存泄漏，也不宣称已排除泄漏；负责人明确接受其不阻止本次有限范围验收 |

后续若另行授权诊断，应保留复现步骤、异常堆栈/重载警告原文及前后日志，再核查根因。本次仅封存已确认结论，不修改网络代码、异常处理或模组生命周期，不启动风险修复任务。

### 6.3 原验收操作清单（保留为复核方法）

以下为原交付时提供的操作步骤、预期日志和异常判据，不是两轮测试的逐步执行日志；当前实际验收结果以第 6.1 节为准，不要求仅因文档收尾重复测试。

所有命令在 `D:\Terraria-RL-Agent` 的 PowerShell 执行。保存 Python 终端输出和 tModLoader 日志中 `[P03-T01]`、相关 `[P02-T07-V1]` 行，记录操作时间、场景、session/seq、结论；预期日志不是实测证据。真实 client.log 通常在用户 Documents 下的 `My Games\Terraria\tModLoader\Logs`，若 Documents 被重定向，以本机实际路径为准。

| 步骤/负责人操作 | 应观察的日志与预期 | 异常判据 |
|---|---|---|
| 1. 打开 tModLoader → 开发模组 → 对已有 TerrariaRLBridge 编译并重新加载 | 编译成功、加载正常；检查本地化及工作区变化，不直接覆盖生成文件 | 编译错误、加载异常、游戏崩溃即停止验收 |
| 2. 进入单人世界，不启动服务，输入 `/rlbridge status`；运行下面的一次请求命令 | 游戏显示 stopped，Python ConnectionError；角色仍手动 | 默认监听已开启、角色自动移动或游戏卡顿 |
| 3. 输入 `/rlbridge start`，再 status；执行端口核查命令 | 聊天/日志 listening 127.0.0.1:7778；端口仅 127.0.0.1 | 监听 0.0.0.0/公网/IPv6 通配地址，或 start_failed；若端口被占用不要结束未知进程 |
| 4. 运行一次请求，关闭聊天/菜单后再进行连续请求 | connected → Python 样本 → disconnected；schema 正确、dimension=2755，序号合理。聊天/失焦时 sample_usable=false 可以是正常情况 | 格式/维度错误、ProtocolError、拿不到任何样本、连接导致控制改变 |
| 5. 运行连续请求后切回游戏，使用 Phase 02 已验收的装备和场景，正常移动/跳跃、瞄准 | Python 同世界 seq 前进，偶尔 duplicate 允许；恢复输入后 sample_usable 随既有条件变化；对照 V1 限频日志身份/维度/可用性，只有相同 session/seq 才能直接对比 | 同身份 seq 回退、字段错位、控制被网络触发、异常持续卡顿；不要求每个 TCP 样本都有 V1 限频日志 |
| 6. 打开聊天/背包、失焦，再恢复正常游戏；在可控场景观察已有无效条件（例如非配置装备） | 不可用样本保留 invalid_reasons 和身份，不能变成全零“正常可用”；恢复后按原逻辑恢复 | 不可用样本被标记可用、字段含非有限数或恢复失败 |
| 7. 明确启用游戏自动暂停并暂停，保持连续请求；再恢复 | 最迟邮箱到期后 no_snapshot，恢复后 seq 继续；若 UI 未真正暂停，可收到不可用样本。记录实际 gamePaused 场景 | 真正暂停/采样停滞超过 500 ms 后仍持续返回旧样本；短暂在途响应不直接判失败 |
| 8. 连续请求期间退出到主菜单并重新进入世界 | 菜单 no_snapshot；进入新世界 world_session_id 变化、seq 从新基线增长，sequence_state=new_session | 跨世界持续沿用旧身份/向量、死锁或崩溃 |
| 9. 请求期间 Ctrl+C 中断 Python，再重新运行；另执行下面的空闲超时脚本 | peer_disconnected 或 connection_error / disconnected；重新连接成功。空闲超过 5 秒日志 timeout_or_stop，recv 返回空或连接重置 | 新连接永久被占用、游戏冻结；Ctrl+C 的 Python KeyboardInterrupt traceback 本身不算协议失败 |
| 10. 连续请求期间输入 `/rlbridge stop`，再 start | Python ConnectionError，日志 stopped；停止后端口释放，重新启动可连接，传输实例更新 | 停止需要等待网络超时才恢复游戏、退出后仍监听、重新启动失败且不是外部占用 |
| 11. 服务开启时按原流程卸载/重载模组，再进入世界检查 status | 原连接断开、stopped；重载后默认关闭，需手动 start | 卸载后后台持续监听、重载后自动控制或崩溃 |
| 12. 分别在 TCP 连/断状态人工验证 NumPad1/2 左右、NumPad3 停止/手动恢复；检查聊天、背包、死亡、失焦保护 | 原有提示和停止行为保持一致；网络请求不启用控制 | 任何 Phase 01 行为退化；网络 stop 不承诺替代 NumPad3 |
| 13. 如验收多人保护，在多人中执行 start | single_player_only，不产生有效快照；不为测试修改存档或服务器配置 | 多人可以启用新服务/提供有效单人观测 |

一次请求与连续请求：

```powershell
.\.venv\Scripts\python.exe -m rl_agent.tcp_client
.\.venv\Scripts\python.exe -m rl_agent.tcp_client --count 120 --interval 0.25
Get-NetTCPConnection -LocalPort 7778 -State Listen
```

空闲超时（先确保其他客户端已退出，服务已 start）：

```powershell
.\.venv\Scripts\python.exe -c "import socket,time; s=socket.create_connection(('127.0.0.1',7778)); time.sleep(6); s.settimeout(2); print(s.recv(1)); s.close()"
```

`Get-NetTCPConnection` 在无监听时可能报告未找到对象，符合 stopped 预期。查看连接不需要改变防火墙。一次请求通常因切换 PowerShell 导致游戏失焦，不能据此要求 sample_usable=true；连续请求后切回游戏才便于检查可用状态。首次无样本允许短暂存在，但持续无样本须结合日志检查。

验收批准已记录于第 6.1 节，接受的保留事项见第 6.2 节。原始日志和 TCP 输出附件位置尚待补录；最终提交 SHA 由负责人完成 Git 操作后记录。P03-T01 通过不等于 Phase 03 整体完成。

## 7. 限制与依据

- 暂停、失焦及世界切换保护已通过负责人游戏验收；精确 PostUpdateInput 时序、帧延迟、长时间资源开销和内存仍未独立测量，500 ms 门限可能在极慢帧下保守拒绝样本。
- Ctrl+C 断连的 EndOfStreamException 根因尚未核查完成，模组重载内存警告仍存在；两项均未修复，按第 6.2 节保留跟踪。
- 单客户端、无认证、无吞吐承诺；恶意同机程序可占用服务，截止时间只限制单次等待。读取大约 11 KB 向量及布局元数据每次重新编码，优先一致性与可测性。
- 当前完整 Observation 包括固定装备和有限危险识别等 Phase 02 已接受的限制，通信成功不会扩大观测能力，也不证明可训练。
- 官方 [ModSystem API](https://docs.tmodloader.net/docs/stable/class_mod_system.html) 说明 PostUpdateInput 在输入轮询后调用、运行于客户端；实现时核对本机 tModLoader.xml 的该接口并完成实际程序集编译。官方页面滚动更新，不能用 API 说明替代实际游戏测试或精确时序测量。

本次文档封存仅修改本报告和 README，保留工作区已有的 P03-T01 代码与测试文件，不修改代码或重跑游戏/自动化功能测试；执行文档一致性、空白及变更范围检查。人工验收已通过，建议负责人通过 GitHub Desktop 提交：`feat: 实现本机只读TCP观测通信基线`。本次未执行 Commit、Push、Tag，未启动下一任务。
