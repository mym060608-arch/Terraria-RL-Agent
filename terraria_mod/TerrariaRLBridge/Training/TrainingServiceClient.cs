using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TerrariaRLBridge.Training;

public static class TrainingServiceClient
{
    // 请求超时只属于单次 TCP 操作；不取消独立的任务恢复/服务启动等待。
    public static Task<JsonElement> Request(object payload, int port = 7779, int? timeoutMs = null) => Task.Run(async () => {
        string command = JsonSerializer.SerializeToElement(payload).GetProperty("command").GetString();
        int limit = timeoutMs ?? (command is "archives" or "resume" or "branch" or "evaluate" or "statistics" or "export" ? 30000 : 2000);
        string stage = "connect";
        using var deadline = new CancellationTokenSource(limit);
        using var client = new TcpClient();
        try {
            await client.ConnectAsync("127.0.0.1", port, deadline.Token).ConfigureAwait(false);
            using var stream = client.GetStream();
            stage = "write";
            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload) + "\n");
            await stream.WriteAsync(bytes, deadline.Token).ConfigureAwait(false);
            stage = "read";
            using var reader = new StreamReader(stream);
            string line = await reader.ReadLineAsync(deadline.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(line ?? throw new IOException("service_closed"));
            return doc.RootElement.Clone();
        } catch (OperationCanceledException ex) when (deadline.IsCancellationRequested) {
            throw new TimeoutException($"服务请求超时 command={command} stage={stage} timeout_ms={limit}", ex);
        } catch (SocketException ex) {
            throw new IOException($"服务连接失败 command={command} stage={stage} socket={ex.SocketErrorCode} native={ex.NativeErrorCode}", ex);
        }
    });
}
