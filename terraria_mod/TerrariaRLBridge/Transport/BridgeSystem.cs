using System;
using System.Threading;
using System.Threading.Tasks;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using TerrariaRLBridge.Observation;
using TerrariaRLBridge.Players;

namespace TerrariaRLBridge.Transport;

public sealed class BridgeSystem : ModSystem
{
    public RemoteActions Actions { get; } = new();
    private readonly SnapshotMailbox mailbox = new();
    private BridgeServer server;
    private TaskCompletionSource<bool> pendingRelease;
    private Task ReleaseForConnection(CancellationToken token)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref pendingRelease, completion)?.TrySetCanceled();
        return completion.Task.WaitAsync(token);
    }
    public bool Running => server != null && !server.Completion.IsCompleted;
    public void StartServer()
    {
        if (Running) return;
        StopServer();
        var candidate = new BridgeServer(mailbox, message => Mod.Logger.Info(message), actions: Actions,
            releaseInput: ReleaseForConnection);
        try { candidate.Start(); server = candidate; }
        catch { candidate.Dispose(); throw; }
    }
    public void StopServer() { Actions.Disable("service_stopped"); Release(); server?.Dispose(); server = null; Interlocked.Exchange(ref pendingRelease, null)?.TrySetCanceled(); mailbox.Publish((SnapshotBundle)null); }
    // 此钩子在主线程执行，包括暂停时的输入更新；不触发重新采集。
    public override void PostUpdateInput()
    {
        // 网络线程只提出请求；游戏输入字段仍只在主线程修改。
        var release = Interlocked.Exchange(ref pendingRelease, null);
        if (release != null) { Release(); release.TrySetResult(true); }
        if (!Main.gameMenu && Main.LocalPlayer != null)
        {
            var control = Main.LocalPlayer.GetModPlayer<RLControlPlayer>();
            Actions.Safety(control.CanRemoteControl());
            if (TerrariaRLBridge.StopAutoMove?.JustPressed == true) Actions.Disable("emergency_stop");
            if (!Actions.Enabled || !control.CanRemoteControl()) control.ReleaseRemote();
        }
        else Actions.Disable("no_player");
        if (Running)
        {
            // V1/V2 来自同一 Tick 的同一原始采样，作为不可变 bundle 一次发布；为 null 时一并清空。
            var observation = ModContent.GetInstance<PlayerObservationSystem>();
            var v1 = observation.LatestV1;
            var v2 = observation.LatestV2;
            mailbox.Publish(v1 == null && v2 == null ? (SnapshotBundle)null : new SnapshotBundle(v1, v2));
        }
    }
    private void Release() { if (!Main.gameMenu && Main.LocalPlayer != null) Main.LocalPlayer.GetModPlayer<RLControlPlayer>().ReleaseRemote(); }
    private void ResetWorld() { Actions.NewWorld(); Release(); mailbox.Publish((SnapshotBundle)null); }
    public override void OnWorldLoad() => ResetWorld();
    public override void OnWorldUnload() => ResetWorld();
    public override void ClearWorld() => ResetWorld();
    public override void Unload() => StopServer();
}

public sealed class BridgeCommand : ModCommand
{
    public override string Command => "rlbridge";
    public override CommandType Type => CommandType.Chat;
    public override string Usage => "/rlbridge start|stop|status|enable|disable";
    public override string Description => "本机 TCP 服务与本地远程动作授权（默认关闭）";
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
                case "enable":
                    if (!system.Running || Main.LocalPlayer.dead || Main.LocalPlayer.GetModPlayer<RLControlPlayer>().AutoActive)
                    { caller.Reply("[P03-T02] enable_rejected: service/death/control_conflict"); return; }
                    system.Actions.Enable(); break;
                case "disable": system.Actions.Disable("local_disable"); Main.LocalPlayer.GetModPlayer<RLControlPlayer>().ReleaseRemote(); break;
                case "status": break;
                default: caller.Reply(Usage); return;
            }
            caller.Reply("[P03-T02] remote_enabled=" + system.Actions.Enabled);
            caller.Reply("[P03-T01] " + (system.Running ? "listening 127.0.0.1:7778" : "stopped"));
        }
        catch (Exception ex) { Mod.Logger.Warn("[P03-T01] start_failed", ex); caller.Reply("[P03-T01] start_failed " + ex.GetType().Name); }
    }
}
