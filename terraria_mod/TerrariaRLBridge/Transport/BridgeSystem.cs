using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using TerrariaRLBridge.Observation;

namespace TerrariaRLBridge.Transport;

public sealed class BridgeSystem : ModSystem
{
    private readonly SnapshotMailbox mailbox = new();
    private BridgeServer server;
    public bool Running => server != null && !server.Completion.IsCompleted;
    public void StartServer()
    {
        if (Running) return;
        StopServer();
        var candidate = new BridgeServer(mailbox, message => Mod.Logger.Info(message));
        try { candidate.Start(); server = candidate; }
        catch { candidate.Dispose(); throw; }
    }
    public void StopServer() { server?.Dispose(); server = null; mailbox.Publish(null); }
    // 此钩子在主线程执行，包括暂停时的输入更新；不触发重新采集。
    public override void PostUpdateInput()
    {
        if (Running) mailbox.Publish(ModContent.GetInstance<PlayerObservationSystem>().LatestV1);
    }
    public override void OnWorldLoad() => mailbox.Publish(null);
    public override void OnWorldUnload() => mailbox.Publish(null);
    public override void ClearWorld() => mailbox.Publish(null);
    public override void Unload() => StopServer();
}

public sealed class BridgeCommand : ModCommand
{
    public override string Command => "rlbridge";
    public override CommandType Type => CommandType.Chat;
    public override string Usage => "/rlbridge start|stop|status";
    public override string Description => "本机只读 Observation TCP 服务（默认关闭）";
    public override void Action(CommandCaller caller, string input, string[] args)
    {
        if (Main.netMode != NetmodeID.SinglePlayer) { caller.Reply("[P03-T01] single_player_only"); return; }
        var system = ModContent.GetInstance<BridgeSystem>();
        if (args.Length != 1) { caller.Reply(Usage); return; }
        try
        {
            switch (args[0])
            {
                case "start": system.StartServer(); break;
                case "stop": system.StopServer(); break;
                case "status": break;
                default: caller.Reply(Usage); return;
            }
            caller.Reply("[P03-T01] " + (system.Running ? "listening 127.0.0.1:7778" : "stopped"));
        }
        catch (Exception ex) { Mod.Logger.Warn("[P03-T01] start_failed", ex); caller.Reply("[P03-T01] start_failed " + ex.GetType().Name); }
    }
}
