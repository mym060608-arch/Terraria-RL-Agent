using System;
using System.Diagnostics;

namespace TerrariaRLBridge.Transport;

// 不引用 Terraria；锁内只有常量规模的状态操作，无网络等待或日志；主线程回调只写三个输入布尔值。
public sealed class RemoteActions
{
    private readonly object gate = new();
    private readonly Func<double> clock;
    private string world = Guid.NewGuid().ToString("N");
    private bool enabled, safe;
    private long nextId, id;
    private long revocation;
    private string disableReason = "default_disabled";
    public long Revocation { get { lock (gate) return revocation; } }
    private object arenaStatus = new { schema = "boss-arena-1", phase = "stopped" };
    public void PublishArena(object status) { lock (gate) arenaStatus = status; }
    public object ArenaInfo() { lock (gate) return new { state = "idle", arena = arenaStatus }; }
    public void CancelPending(string why) { lock (gate) Cancel(why); }
    private int move, remaining, applied;
    private bool jump;
    private bool combat, shoot, dash;
    private int aim;
    private string arenaSession = "";
    private int arenaRound;
    private bool roundAllowed, resetRequested;
    public void ConfigureRound(string session, int round, bool allowed)
    { lock (gate) { arenaSession = session; arenaRound = round; roundAllowed = allowed; if (!allowed) resetRequested = false; } }
    public object RequestRound(string targetWorld, string session, int round)
    {
        lock (gate) {
            if (targetWorld != world || !enabled || session != arenaSession || round != arenaRound || !roundAllowed)
                return new { state = "rejected", reason = "round_not_ready" };
            resetRequested = true; return new { state = "received" };
        }
    }
    public bool ConsumeReset() { lock (gate) { bool result = resetRequested; resetRequested = false; return result; } }
    public bool CombatTick(out bool fire, out int offset, out bool sprint, out int tick)
    { lock (gate) { fire = shoot; offset = aim; sprint = dash; tick = applied; return combat && enabled && safe && state == "applied"; } }
    private double deadline, heartbeat;
    private string state = "idle", reason = "";
    public RemoteActions(Func<double> clock = null) => this.clock = clock ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
    public bool Enabled { get { lock (gate) return enabled; } }
    private bool Busy => state == "received" || state == "applied";
    private void Cancel(string why) { if (Busy) { state = "cancelled"; reason = why; remaining = 0; } }
    public void Disable(string why) { lock (gate) { if (enabled) disableReason = why; resetRequested = false; revocation++; enabled = false; safe = false; Cancel(why); } }
    public void NewWorld() { lock (gate) { Disable("world_changed"); world = Guid.NewGuid().ToString("N"); } }
    public void Enable() { lock (gate) { Cancel("reauthorized"); enabled = true; safe = false; disableReason = ""; } }
    public void Safety(bool canControl) { lock (gate) { safe = canControl; heartbeat = clock(); if (!safe) Cancel("unsafe_context"); Expire(); } }
    private void Expire() { if (Busy && clock() >= deadline) Cancel("timeout"); }
    public object Info(string instance) { lock (gate) { Expire(); return new { transport_instance_id = instance, action_world_id = world, enabled, safe, action_id = id, state, reason, applied_ticks = applied, main_thread_age_ms = Math.Max(0, clock() - heartbeat), disable_reason = disableReason }; } }
    public object Submit(string targetWorld, int x, bool j, int ticks, bool combat = false, bool shoot = false, int aim = 0, bool dash = false)
    {
        lock (gate)
        {
            Expire();
            string rejection = targetWorld != world ? "world_mismatch" : !enabled ? "unauthorized" : !safe || clock() - heartbeat > 250 ? "unsafe_context" : aim < -1 || aim > 1 || x < -1 || x > 1 || ticks < 1 || ticks > 30 ? "invalid_parameters" : Busy ? "busy" : "";
            if (rejection != "") return new { state = "rejected", reason = rejection };
            this.combat = combat; this.shoot = shoot; this.aim = aim; this.dash = dash;
            id = ++nextId; move = x; jump = j; remaining = ticks; applied = 0;
            deadline = clock() + 750; state = "received"; reason = "";
            return new { state, action_id = id };
        }
    }
    public object Stop(string targetWorld)
    {
        lock (gate)
        {
            if (targetWorld != world) return new { state = "rejected", reason = "world_mismatch" };
            Disable("remote_stop");
            return new { state = "received", reason = "stop_requested" };
        }
    }
    // 仅由主线程 SetControls 消费一次；返回值只代表本 Tick 的输入。
    public bool Tick(out int x, out bool j, Action<int, bool> apply = null)
    {
        lock (gate)
        {
            x = 0; j = false; Expire();
            if (!enabled || !safe || !Busy) return false;
            if (remaining == 0) { state = "completed"; return false; }
            x = move; j = jump;
            apply?.Invoke(x, j); // 写入完成后才发布 applied，取消操作与本次写入互斥。
            remaining--; applied++; state = "applied"; return true;
        }
    }
}
