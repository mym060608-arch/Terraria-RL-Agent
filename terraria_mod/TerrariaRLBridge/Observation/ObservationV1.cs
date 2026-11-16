using System;
using System.Collections.Generic;
using System.Linq;

namespace TerrariaRLBridge.Observation;

public readonly record struct ObservationField(string Name, int Offset, int Length);
public readonly record struct ObservationPoint(float X, float Y);
// P03-T04：Quality 为独立的 observation-quality-1 扩展事实，不改变 V1 任意已有字段语义。
public sealed record ObservationV1Metadata(string SchemaVersion, ulong WorldSessionId, ulong SampleSequence,
    uint GameTick, ObservationPoint PlayerCenterWorld, string TargetIdentity, string ActiveProfileId,
    bool ProfileMatches, bool SampleUsable, ObservationQualityFacts Quality = null);

// 向量由转换器独占创建；外部只能索引读取或取得副本，不暴露底层数组。
public sealed class ObservationV1Snapshot
{
    private readonly float[] values;
    public ObservationV1Metadata Metadata { get; }
    public IReadOnlyList<string> InvalidReasons { get; }
    public bool CaptureFault { get; }
    public int Dimension => values.Length;
    public float this[int index] => values[index];
    public float[] CopyVector() => (float[])values.Clone();
    public void CopyTo(Span<float> destination) => values.AsSpan().CopyTo(destination);
    internal ObservationV1Snapshot(float[] ownedValues, string[] reasons, ObservationV1Metadata metadata, bool captureFault)
    { values = ownedValues; InvalidReasons = Array.AsReadOnly(reasons); Metadata = metadata; CaptureFault = captureFault; }
    public string ValiditySummary => string.Concat(Enumerable.Range(0, 9).Select(i => values[2746 + i] == 1 ? "1" : "0"));
    public string InvalidGroups => string.Join(";", Enumerable.Range(0, 9)
        .Where(i => values[2746 + i] == 0).Select(i => ObservationV1Assembler.Groups[i] + ":" + InvalidReasons[i]));
}

public static class ObservationV1Assembler
{
    public const string SchemaVersion = "observation-v1-proposal-3";
    public const int Dimension = 2755, ValidityOffset = 2746;
    public static IReadOnlyList<string> Groups { get; } = Array.AsReadOnly(new[]
        { "player", "target", "aim", "weapon", "hook", "movement", "terrain", "environment", "projectiles" });
    public static IReadOnlyList<ObservationField> Fields { get; } = Array.AsReadOnly(new ObservationField[]
    {
        new("player_velocity", 0, 2),
        new("player_health_ratio", 2, 1),
        new("player_dead", 3, 1),
        new("player_facing", 4, 1),
        new("player_gravity_direction", 5, 1),
        new("target_present", 6, 1),
        new("target_relative_position", 7, 2),
        new("target_relative_velocity", 9, 2),
        new("target_health_ratio", 11, 1),
        new("aim_direction", 12, 2),
        new("weapon_animation_ticks", 14, 1),
        new("weapon_use_timer_ticks", 15, 1),
        new("hook_equipped", 16, 1),
        new("hook_active", 17, 1),
        new("hook_attached", 18, 1),
        new("hook_anchor_valid", 19, 1),
        new("hook_anchor_relative", 20, 2),
        new("extra_jump_enabled", 22, 1),
        new("extra_jump_available", 23, 1),
        new("dash_enabled", 24, 1),
        new("dash_cooldown_ticks", 25, 1),
        new("flight_enabled", 26, 1),
        new("flight_remaining_ratio", 27, 1),
        new("normal_run_speed_cap", 28, 1),
        new("sprint_speed_cap", 29, 1),
        new("run_acceleration", 30, 1),
        new("jump_launch_speed", 31, 1),
        new("jump_duration_ticks", 32, 1),
        new("auto_jump_enabled", 33, 1),
        new("terrain_solid", 34, 289),
        new("terrain_platform", 323, 289),
        new("terrain_liquid", 612, 1156),
        new("terrain_known", 1768, 289),
        new("terrain_center_offset", 2057, 2),
        new("terrain_support_drop", 2059, 17),
        new("terrain_support_found", 2076, 17),
        new("terrain_support_known", 2093, 17),
        new("environment_contact_hazard", 2110, 289),
        new("environment_hazard_known", 2399, 289),
        new("environment_breath_ratio", 2688, 1),
        new("hazard_projectiles", 2689, 48),
        new("hazard_projectile_present", 2737, 8),
        new("hazard_projectile_overflow", 2745, 1),
        new("validity", 2746, 9),
    });
    internal static readonly int[] GroupStarts = { 0, 6, 12, 14, 16, 22, 34, 2110, 2689, 2746 };

    public static ObservationV1Snapshot Assemble(in PlayerObservationSample s)
    {
        var v = new float[Dimension];
        string[] reasons = { s.Player.InvalidReason, s.Target.InvalidReason, s.AimWeapon.Aim.InvalidReason,
            s.AimWeapon.Weapon.InvalidReason, s.Hook.InvalidReason, s.Movement.InvalidReason,
            s.Terrain?.InvalidReason, s.Environment?.InvalidReason, s.Projectiles?.InvalidReason };
        Span<bool> valid = stackalloc bool[] { s.Player.Valid, s.Target.Valid, s.AimWeapon.Aim.Valid,
            s.AimWeapon.Weapon.Valid, s.Hook.Valid, s.Movement.Valid, s.Terrain?.Valid == true,
            s.Environment?.Valid == true, s.Projectiles?.Valid == true };
        for (int g = 0; g < 9; g++)
        {
            if (valid[g])
            {
                try { WriteGroup(s, g, v); reasons[g] = ""; }
                catch (Exception ex)
                {
                    // 单组异常隔离，绝不复用上一 Tick，也不让已写入的部分值流入模型。
                    valid[g] = false;
                    Array.Clear(v, GroupStarts[g], GroupStarts[g + 1] - GroupStarts[g]);
                    reasons[g] = "assembly_invalid:" + ex.GetType().Name;
                }
            }
            else reasons[g] = string.IsNullOrEmpty(reasons[g]) ? "missing_or_invalid" : reasons[g];
            v[ValidityOffset + g] = valid[g] ? 1 : 0;
        }
        bool all = true;
        for (int i = 0; i < 9; i++) all &= valid[i];
        // 非幽灵、输入和允许状态由同次采样的上下文明确提供，不重新访问游戏。
        bool matches = s.AimWeapon.ProfileMatches && !string.IsNullOrWhiteSpace(s.AimWeapon.ProfileId)
            && s.Hook.Valid && s.Movement.Valid;
        bool usable = all && matches && s.Context.Alive && s.Context.InputAvailable && s.Context.LifecycleNormal
            && !s.Player.Fields.Dead && s.WorldSessionId > 0 && s.SampleSequence > 0;
        string identity = valid[1] && s.Target.Fields.Present && s.Target.Identity is TargetIdentity id
            ? FormattableString.Invariant($"{id.WorldSessionId}/{id.WhoAmI}/{id.SpawnSequence}") : null;
        return new(v, reasons, new(SchemaVersion, s.WorldSessionId, s.SampleSequence, s.GameTick,
            valid[0] ? new(s.Player.CenterX, s.Player.CenterY) : default, identity,
            s.AimWeapon.ProfileId ?? "", matches, usable, s.Quality), HasCaptureFault(s, reasons));
    }

    private static bool HasCaptureFault(in PlayerObservationSample s, string[] reasons)
    {
        foreach (string reason in reasons) if (IsFault(reason)) return true;
        // 采集器的主原因仅保留第一项；未知格之后发生的读取异常不能被遮住。
        if (s.Terrain != null) foreach (var cell in s.Terrain.UnknownCells) if (IsFault(cell.Reason)) return true;
        if (s.Environment != null) foreach (string cell in s.Environment.UnknownCells) if (IsFault(cell)) return true;
        return false;
    }
    private static bool IsFault(string reason) => reason != null &&
        (reason.Contains("failed", StringComparison.Ordinal) || reason.Contains("exception", StringComparison.Ordinal)
        || reason.StartsWith("assembly_invalid", StringComparison.Ordinal)
        || reason.Contains("non_finite", StringComparison.Ordinal) || reason.Contains("out_of_range", StringComparison.Ordinal)
        || reason.Contains("invalid", StringComparison.Ordinal) && !reason.Contains("missing_or_invalid", StringComparison.Ordinal));

    private static void WriteGroup(in PlayerObservationSample s, int group, float[] v)
    {
        var w = new Writer(v, GroupStarts[group]);
        var p = s.Player.Fields; var t = s.Target.Fields; var h = s.Hook.Fields; var m = s.Movement.Fields;
        switch (group)
        {
            case 0:
                Require(float.IsFinite(s.Player.CenterX) && float.IsFinite(s.Player.CenterY));
                w.Signed(p.VelocityX,32); w.Signed(p.VelocityY,32); w.Ratio(p.HealthRatio); w.Bool(p.Dead);
                Require(p.Facing is -1 or 1 && p.GravityDirection is -1 or 1);
                w.Raw(p.Facing); w.Raw(p.GravityDirection); break;
            case 1:
                if (t.Present) Require(s.Target.Identity is TargetIdentity id && id.WorldSessionId == s.WorldSessionId && id.SpawnSequence > 0);
                w.Bool(t.Present); w.Signed(t.RelativePositionX,1200); w.Signed(t.RelativePositionY,1200);
                w.Signed(t.RelativeVelocityX,32); w.Signed(t.RelativeVelocityY,32); w.Ratio(t.HealthRatio); break;
            case 2:
                w.Range(s.AimWeapon.Aim.X,-1,1); w.Range(s.AimWeapon.Aim.Y,-1,1); break;
            case 3:
                w.Positive(s.AimWeapon.Weapon.AnimationTicks,120); w.Positive(s.AimWeapon.Weapon.UseTimerTicks,120); break;
            case 4:
                w.Bool(h.Equipped); w.Bool(h.Active); w.Bool(h.Attached); w.Bool(h.AnchorValid);
                w.Signed(h.AnchorRelativeX,1200); w.Signed(h.AnchorRelativeY,1200); break;
            case 5:
                w.Bool(m.ExtraJumpEnabled); w.Bool(m.ExtraJumpAvailable); w.Bool(m.DashEnabled);
                w.Positive(m.DashCooldownTicks,120); w.Bool(m.FlightEnabled); w.Ratio(m.FlightRemainingRatio);
                Require(m.NormalRunSpeedCap > 0 && m.SprintSpeedCap > 0);
                w.Positive(m.NormalRunSpeedCap,12); w.Positive(m.SprintSpeedCap,12); w.Positive(m.RunAcceleration,0.2f);
                w.Positive(m.JumpLaunchSpeed,16); w.Positive(m.JumpDurationTicks,20); w.Bool(m.AutoJumpEnabled); break;
            case 6:
                var f = s.Terrain.Fields;
                w.Grid(f.terrain_solid); w.Grid(f.terrain_platform);
                Shape(f.terrain_liquid,4,17,17);
                for (int k=0;k<4;k++) for (int r=0;r<17;r++) for (int c=0;c<17;c++) w.Ratio(f.terrain_liquid[k,r,c]);
                w.Grid(f.terrain_known); Shape(f.terrain_center_offset,2);
                foreach (float x in f.terrain_center_offset) { Require(x < 8); w.Range(x/8,-1,1); }
                Shape(f.terrain_support_drop,17);
                foreach (float x in f.terrain_support_drop) w.Ratio(x/272);
                w.Bools(f.terrain_support_found,17); w.Bools(f.terrain_support_known,17); break;
            case 7:
                var e = s.Environment.Fields;
                w.Grid(e.environment_contact_hazard); w.Grid(e.environment_hazard_known); w.Ratio(e.environment_breath_ratio); break;
            case 8:
                var q = s.Projectiles.Fields; Shape(q.hazard_projectiles,8,6);
                for (int slot=0;slot<8;slot++) for (int a=0;a<6;a++)
                { float x=q.hazard_projectiles[slot,a]; if(a<4) w.Signed(x,a<2?640:32); else w.Positive(x,640); }
                w.Bools(q.hazard_projectile_present,8); w.Bool(q.hazard_projectile_overflow); break;
        }
        Require(w.Index == GroupStarts[group+1]);
    }
    internal static void Shape(Array a, int x) => Require(a != null && a.Rank == 1 && a.GetLength(0) == x);
    internal static void Shape(Array a, int x, int y) => Require(a != null && a.Rank == 2 && a.GetLength(0) == x && a.GetLength(1) == y);
    internal static void Shape(Array a, int x, int y, int z) => Require(a != null && a.Rank == 3 && a.GetLength(0) == x && a.GetLength(1) == y && a.GetLength(2) == z);
    private static void Require(bool ok) { if(!ok) throw new ArgumentException("invalid_observation_value_or_shape"); }
    private struct Writer
    {
        private readonly float[] values;
        public int Index;
        public Writer(float[] values,int index) { this.values=values; Index=index; }
        public void Raw(float x) { Require(float.IsFinite(x)); values[Index++]=x; }
        public void Bool(bool x) => Raw(x?1:0);
        public void Range(float x,float min,float max) { Require(x>=min && x<=max); Raw(x); }
        public void Ratio(float x) => Range(x,0,1);
        public void Signed(float x,float divisor) { Require(float.IsFinite(x)); Raw(Math.Clamp(x/divisor,-1,1)); }
        public void Positive(float x,float divisor) { Require(float.IsFinite(x) && x>=0); Raw(Math.Clamp(x/divisor,0,1)); }
        public void Grid(bool[,] a) { Shape(a,17,17); for(int r=0;r<17;r++) for(int c=0;c<17;c++) Bool(a[r,c]); }
        public void Bools(bool[] a,int count) { Shape(a,count); foreach(bool x in a) Bool(x); }
    }
}
