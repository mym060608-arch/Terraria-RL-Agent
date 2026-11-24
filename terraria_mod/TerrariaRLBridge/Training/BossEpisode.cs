namespace TerrariaRLBridge.Training;

// 纯回合状态：终态只结算一次；消失不等于击败，安全停止不记作胜负。
public sealed class BossEpisode
{
    public static int InitialLife(int maximum, int percent)
    {
        if (maximum < 1 || percent < 1 || percent > 100) throw new System.ArgumentOutOfRangeException();
        return System.Math.Max(1, (int)((long)maximum * percent / 100));
    }
    public string Phase { get; private set; } = "stopped";
    public string Result { get; private set; } = "none";
    public int Round { get; private set; }
    public int Wins { get; private set; }
    public int Losses { get; private set; }
    public int Timeouts { get; private set; }
    public int Ticks { get; private set; }
    public int Limit { get; private set; }
    public float Reward { get; private set; }
    public float TotalReward { get; private set; }
    public bool Active => Phase != "stopped";
    public void Arm(int limit) { Limit = limit; Phase = "armed"; }
    public void Begin() { if (!Active || Phase == "running") return; Round++; Ticks = 0; Phase = "running"; }
    public bool Advance(bool dead, bool killed, bool present)
    {
        if (Phase != "running") return false;
        Ticks++;
        string result = dead ? "death" : killed ? "victory" : !present ? "despawn" : Ticks >= Limit ? "timeout" : null;
        if (result == null) return false;
        Result = result;
        Reward = result == "victory" ? 1 : -1;
        TotalReward += Reward;
        if (result == "victory") Wins++; else Losses++;
        if (result == "timeout") Timeouts++;
        Phase = "waiting";
        return true;
    }
    public void Stop(string reason) { Phase = "stopped"; Result = reason; }
}
