using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TerrariaRLBridge.Training;

int passed = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); passed++; }
ProcessStartInfo Helper(string script) {
    var info = new ProcessStartInfo("powershell.exe") { UseShellExecute=false, CreateNoWindow=true,
        RedirectStandardOutput=true, RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8 };
    info.ArgumentList.Add("-NoProfile"); info.ArgumentList.Add("-NonInteractive"); info.ArgumentList.Add("-EncodedCommand");
    info.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
    return info;
}
// 模拟游戏上下文不泵消息：网络与辅助进程仍必须完成，不能等待主线程 continuation。
var context = new NoPumpContext();
SynchronizationContext.SetSynchronizationContext(context);
var watch = Stopwatch.StartNew();
var helper = TrainingServiceRecovery.RunHelper(Helper("Start-Sleep -Milliseconds 200; Write-Output 'started'"));
Check(watch.ElapsedMilliseconds < 150, "helper launch does not block caller");
SynchronizationContext.SetSynchronizationContext(null);
var result = await helper.WaitAsync(TimeSpan.FromSeconds(10));
Check(result.WaitingForService && result.Details.Contains("exit=0") && context.Posts==0, "helper completes without game context pumping");
var failure = await TrainingServiceRecovery.RunHelper(Helper("[Console]::Error.WriteLine('access denied probe'); exit 7"));
Check(!failure.WaitingForService && failure.Details.Contains("exit=7") && failure.Details.Contains("access denied probe"), "helper preserves exit code and stderr");
var timeout = await TrainingServiceRecovery.RunHelper(Helper("Start-Sleep -Seconds 10"), 200);
Check(!timeout.WaitingForService && timeout.Details.Contains("timeout=True"), "helper timeout remains distinct from TCP timeout");

var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
int port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
try { await TrainingServiceClient.Request(new { command="status" }, port, 5000); throw new Exception("expected refused"); }
catch (IOException ex) { Check(ex.Message.Contains("ConnectionRefused") && ex.Message.Contains("stage=connect"), "startup connection refusal has a precise cause"); }
var waiting = new ServiceStartupWait(); var now = DateTime.UtcNow; waiting.Begin(now);
Check(waiting.Waiting(now.AddSeconds(59)) && !waiting.Expire(now.AddSeconds(59)), "refused probes and UI refresh leave sixty-second wait intact");
listener = new TcpListener(IPAddress.Loopback, port); listener.Start();
var slowServer = Task.Run(async () => {
    using var socket = await listener.AcceptTcpClientAsync();
    using var stream = socket.GetStream(); using var reader = new StreamReader(stream);
    await reader.ReadLineAsync(); await Task.Delay(600);
});
try { await TrainingServiceClient.Request(new { command="status" }, port, 150); throw new Exception("expected timeout"); }
catch (TimeoutException ex) { Check(ex.Message.Contains("stage=read") && ex.Message.Contains("timeout_ms=150"), "TCP deadline reports read stage instead of generic cancellation"); }
await slowServer;
var server = Task.Run(async () => {
    using var socket = await listener.AcceptTcpClientAsync();
    using var stream = socket.GetStream(); using var reader = new StreamReader(stream);
    await reader.ReadLineAsync(); await Task.Delay(50);
    await stream.WriteAsync(Encoding.UTF8.GetBytes("{\"state\":\"idle\",\"service_version\":5}\n"));
});
SynchronizationContext.SetSynchronizationContext(context);
var reconnect = TrainingServiceClient.Request(new { command="status" }, port, 2000);
SynchronizationContext.SetSynchronizationContext(null);
var reply = await reconnect.WaitAsync(TimeSpan.FromSeconds(5)); await server; listener.Stop();
Check(reply.GetProperty("state").GetString()=="idle" && context.Posts==0, "service reconnects after refusal and timeout without UI continuations");
waiting.Connected(); Check(!waiting.Waiting(DateTime.UtcNow), "successful response clears startup wait");
waiting.Begin(now); Check(waiting.Expire(now.AddSeconds(60)) && !waiting.Expire(now.AddSeconds(61)), "startup expiry is reported once");
Check(TrainingPanelLogic.ServiceBlock(reply.GetProperty("service_version").GetInt32(),"current")==null &&
      TrainingPanelLogic.ServiceBlock(4,"current")!=null, "reconnect still enforces service version");
Console.WriteLine($"TOTAL {passed} passed");

sealed class NoPumpContext : SynchronizationContext {
    public int Posts;
    public override void Post(SendOrPostCallback d, object state) { Interlocked.Increment(ref Posts); }
}
