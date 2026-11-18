using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TerrariaRLBridge.Observation;

namespace TerrariaRLBridge.Transport;

// 单客户端串行请求；所有等待均在后台且有整次请求的截止时间。
public sealed class BridgeServer : IDisposable
{
    private readonly SnapshotMailbox mailbox;
    private readonly RemoteActions actions;
    private readonly Action<string> log;
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stopping = new();
    private readonly int timeoutMs;
    private readonly Func<CancellationToken, Task> releaseInput;
    private readonly string instanceId = Guid.NewGuid().ToString("N");
    public Task Completion { get; private set; } = Task.CompletedTask;
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public BridgeServer(SnapshotMailbox mailbox, Action<string> log, int port = 7778, int timeoutMs = 5000, RemoteActions actions = null,
        Func<CancellationToken, Task> releaseInput = null)
    {
        this.releaseInput = releaseInput;
        this.actions = actions ?? new RemoteActions();
        this.mailbox = mailbox; this.log = log; this.timeoutMs = timeoutMs;
        listener = new TcpListener(IPAddress.Loopback, port);
        listener.Server.ExclusiveAddressUse = true;
    }
    public void Start()
    {
        listener.Start(1);
        log($"[P03-T01] listening 127.0.0.1:{Port}");
        Completion = Task.Run(RunAsync);
    }
    public void Dispose()
    {
        // 显式转型：Publish(ObservationV1Snapshot) 与 Publish(SnapshotBundle) 两个重载下裸 null 会歧义。
        actions.Disable("service_stopped"); stopping.Cancel(); listener.Stop(); mailbox.Publish((ObservationV1Snapshot)null);
        // 不在游戏线程等待网络任务退出。
    }
    private async Task RunAsync()
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(stopping.Token);
                // 新连接不能继承连接前授权；取消输入后由主线程既有释放路径清除按键。
                actions.Disable("new_connection");
                client.NoDelay = true;
                log("[P03-T01] connected");
                try
                {
                    // 游戏宿主在主线程确认按键释放；确认之前不处理任何客户端请求。
                    using var releaseDeadline = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                    releaseDeadline.CancelAfter(timeoutMs);
                    if (releaseInput != null) await releaseInput(releaseDeadline.Token);
                    await ServeAsync(client.GetStream());
                }
                catch (OperationCanceledException) { log("[P03-T01] timeout_or_stop"); }
                catch (EndOfStreamException) { log("[P03-T01] peer_disconnected"); }
                catch (IOException) { log("[P03-T01] peer_disconnected"); }
                catch (SocketException) { log("[P03-T01] connection_error"); }
                actions.Disable("disconnected");
                log("[P03-T01] disconnected");
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException ex) { if (!stopping.IsCancellationRequested) log("[P03-T01] listener_error " + ex.SocketErrorCode); }
        catch (Exception ex) { log("[P03-T01] server_error " + ex.GetType().Name); }
        finally { actions.Disable("service_stopped"); listener.Stop(); log("[P03-T01] stopped"); }
    }
    private async Task ServeAsync(NetworkStream stream)
    {
        while (!stopping.IsCancellationRequested)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
            deadline.CancelAfter(timeoutMs);
            uint id = 0;
            try
            {
                byte[] request = await BridgeProtocol.ReadAsync(stream, deadline.Token);
                if (request == null) return; // 对端正常关闭
                id = BinaryPrimitives.ReadUInt32BigEndian(request.AsSpan(2));
                if (request[0] == 2 && request[1] >= 10)
                {
                    byte[] payload = ActionProtocol.Handle(request[1], request.AsMemory(6), actions, instanceId);
                    await stream.WriteAsync(BridgeProtocol.Frame(140, id, payload, 2), deadline.Token);
                    continue;
                }
                if (request[0] != 1) throw new ProtocolException("unsupported_version");
                if (request.Length != 6) throw new ProtocolException("unexpected_payload");
                byte type = request[1];
                byte[] response;
                if (type == BridgeProtocol.Goodbye)
                    response = BridgeProtocol.Frame(BridgeProtocol.GoodbyeAck, id, Array.Empty<byte>());
                else if (type == BridgeProtocol.GetObservation)
                {
                    var snapshot = mailbox.Read();
                    response = snapshot == null
                        ? BridgeProtocol.Frame(BridgeProtocol.NoSnapshot, id, Array.Empty<byte>())
                        : BridgeProtocol.Frame(BridgeProtocol.Observation, id, BridgeProtocol.EncodeSnapshot(snapshot, instanceId));
                }
                else if (type == BridgeProtocol.GetObservationV2)
                {
                    // 与 V1 共用同一 bundle 时间戳；无快照（或无 V2）时仍用 NoSnapshot，不伪造空向量。
                    var snapshot = mailbox.ReadV2();
                    response = snapshot == null
                        ? BridgeProtocol.Frame(BridgeProtocol.NoSnapshot, id, Array.Empty<byte>())
                        : BridgeProtocol.Frame(BridgeProtocol.ObservationV2, id, BridgeProtocol.EncodeV2Snapshot(snapshot, instanceId));
                }
                else throw new ProtocolException("unsupported_type");
                await stream.WriteAsync(response, deadline.Token);
                if (type == BridgeProtocol.Goodbye) return;
            }
            catch (ProtocolException ex)
            {
                log("[P03-T01] protocol_error " + ex.Message);
                await stream.WriteAsync(BridgeProtocol.Frame(BridgeProtocol.Error, id, Encoding.UTF8.GetBytes(ex.Message)), deadline.Token);
                return;
            }
        }
    }
}
