using TerrariaRLBridge.Observation;
using TerrariaRLBridge.Transport;

// 仅合成数据测试宿主，正式模组不包含此目录。stdin 可切换快照与停止服务。
var mailbox = new SnapshotMailbox();
ObservationV1Snapshot current = null;
ObservationV1Snapshot Make(ulong session, ulong seq, bool usable)
{
    var values = Enumerable.Range(0, 2755).Select(i => i / 4096f).ToArray();
    for (int i = 2746; i < 2755; i++) values[i] = usable ? 1 : 0;
    return new(values, Enumerable.Repeat(usable ? "" : "synthetic_invalid", 9).ToArray(),
        new(ObservationV1Assembler.SchemaVersion, session, seq, 123, new(32, 48), null, "synthetic", usable, usable), false);
}
if (args.Contains("--self-test"))
{
    var first = Make(1, 1, true);
    var second = Make(2, 2, false);
    mailbox.Publish(first);
    var copy = first.CopyVector(); copy[0] = 99;
    if (first[0] != 0) throw new Exception("snapshot alias");
    var writer = Task.Run(() => { for (int i = 0; i < 100000; i++) mailbox.Publish(i % 2 == 0 ? first : second); });
    for (int i = 0; i < 100000; i++)
    {
        var s = mailbox.Read();
        if (s != null && ((s.Metadata.WorldSessionId == 1) != (s[2746] == 1))) throw new Exception("torn snapshot");
    }
    await writer;
    mailbox.Publish(first); await Task.Delay(550);
    if (mailbox.Read() != null) throw new Exception("stale snapshot");
    mailbox.Publish(null);
    if (mailbox.Read() != null) throw new Exception("clear failed");
    Console.WriteLine("PASS mailbox concurrent publication, copy isolation, expiry, clear (4 checks)");
    return;
}
var actions = new RemoteActions();
using var server = new BridgeServer(mailbox, _ => { }, 0, 350, actions);
server.Start();
Console.WriteLine(server.Port);
using var cancellation = new CancellationTokenSource();
var publisher = Task.Run(async () =>
{
    while (!cancellation.IsCancellationRequested)
    {
        mailbox.Publish(Volatile.Read(ref current));
        await Task.Delay(10);
    }
});
string line;
while ((line = Console.ReadLine()) != null && line != "stop")
{
    if (line.StartsWith("action:"))
    {
        switch (line)
        {
            case "action:enable": actions.Enable(); actions.Safety(true); break;
            case "action:tick": actions.Safety(true); actions.Tick(out _, out _); break;
            case "action:unsafe": actions.Safety(false); break;
            case "action:emergency": actions.Disable("emergency_stop"); break;
            case "action:world": actions.NewWorld(); break;
            case "action:safe": actions.Safety(true); break;
        }
        Console.WriteLine("ready"); continue;
    }
    var parts = line.Split(' ');
    Volatile.Write(ref current, parts[0] == "none" ? null : Make(ulong.Parse(parts[0]), ulong.Parse(parts[1]), parts[2] == "true"));
    await Task.Delay(30);
    Console.WriteLine("ready");
}
cancellation.Cancel(); await publisher;
server.Dispose(); await server.Completion.WaitAsync(TimeSpan.FromSeconds(2));
