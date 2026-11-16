using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using TerrariaRLBridge.Observation;

int passed = 0;
var source = new ProjectileObservationSource();
var player = new PlayerObservationInput(true, 2, -3, 100, 100, false, 1, 1, 100, 200);
Projectile Spike(int index, int x = 100, int type = ProjectileID.IceSpike) => new()
{
    type = type, whoAmI = index, identity = index + 5, active = true, hostile = true, owner = 255,
    aiStyle = ProjAIStyleID.Arrow, width = 6, height = 6, position = new(x, 200), velocity = new(-4, 5)
};
void Set(params Projectile[] slots)
{
    Main.projectile = slots;
    Main.maxProjectiles = slots.Length;
}
ProjectileObservationResult Read() => source.Capture(player);
void Check(bool ok, string message = "") { if (!ok) throw new Exception("assertion failed " + message); }
void Test(string name, Action test)
{
    Set();
    test();
    passed++;
    Console.WriteLine("PASS " + name);
}
void Empty(ProjectileObservationResult p)
{
    Check(!p.Fields.hazard_projectile_overflow && p.PresentCount == 0);
    Check(p.Fields.hazard_projectiles.Cast<float>().All(v => v == 0));
    Check(p.Fields.hazard_projectile_present.All(v => !v));
}
void Invalid(ProjectileObservationResult p, string reason)
{
    Check(!p.Valid && p.InvalidReason.StartsWith(reason), p.InvalidReason);
    Empty(p);
}

Test("field contract and valid empty", () =>
{
    var p = Read();
    Check(p.Valid && p.CandidateCount == 0);
    Empty(p);
    Check(p.Fields.hazard_projectiles.GetLength(0) == 8 && p.Fields.hazard_projectiles.GetLength(1) == 6);
    Check(p.Fields.hazard_projectile_present.Length == 8);
    Check(typeof(ProjectileObservationFields).GetProperties().Select(f => f.Name).SequenceEqual(
        new[] { "hazard_projectiles", "hazard_projectile_present", "hazard_projectile_overflow" }));
});
Test("actual integer hitbox, fractional half sizes and relative velocity", () =>
{
    var spike = Spike(0);
    spike.position = new(115.75f, 196.9f);
    spike.width = 5;
    spike.height = 9;
    spike.friendly = true; // hostile 不能仅凭 friendly 或 owner 排除
    spike.owner = 0;
    Set(spike);
    var p = Read();
    Check(p.Valid && p.IceCount == 1 && p.Fields.hazard_projectile_present[0]);
    Check(p.Fields.hazard_projectiles.Cast<float>().Take(6).SequenceEqual(new[] {17.5f, 0.5f, -6, 8, 2.5f, 4.5f}));
    Check(p.Fields.hazard_projectiles.Cast<float>().Skip(6).All(v => v == 0));
    Check(p.Fields.hazard_projectile_present.Skip(1).All(v => !v));
});
Test("player bullet, friendly, hook, harmless effect and inactive hostile", () =>
{
    var own = new Projectile { active = true, type = 14, friendly = true, owner = 0 };
    var friendly = new Projectile { active = true, friendly = true, owner = 255 };
    var hook = new Projectile { active = true, type = ProjectileID.Hook, aiStyle = ProjAIStyleID.Hook };
    var effect = new Projectile { active = true };
    var inactive = Spike(4);
    inactive.active = false;
    Set(own, friendly, hook, effect, inactive);
    var p = Read();
    Check(p.Valid);
    Empty(p);
});
Test("closest point radius includes edge, diagonal Euclidean and ignores center distance", () =>
{
    var diagonal = Spike(2, 484);
    diagonal.position = new(484, 712); // 384² + 512² = 640²
    Set(Spike(0, 740), Spike(1, 741), diagonal, Spike(3, -546));
    var p = Read();
    Check(p.Valid && p.CandidateCount == 3);
    Check(p.DescribeSlot(0).Contains("whoAmI=0 ") && p.DescribeSlot(1).Contains("whoAmI=2 "));
    diagonal.position = new(484, 713);
    Check(Read().CandidateCount == 2);
});
foreach (int count in new[] { 2, 8, 9, 40 })
{
    Test($"stable top eight vs full sort for {count} candidates", () =>
    {
        var spikes = Enumerable.Range(0, count)
            .Select(i => Spike(i, 100 + ((count - i) % 7) * 6, i % 2 == 0 ? ProjectileID.IceSpike : ProjectileID.SpikedSlimeSpike)).ToArray();
        Set(spikes);
        var p = Read();
        Check(p.Valid && p.CandidateCount == count && p.PresentCount == Math.Min(count, 8));
        Check(p.IceCount == (count + 1) / 2 && p.SlimeCount == count / 2);
        Check(p.Fields.hazard_projectile_overflow == (count > 8));
        var sorted = spikes.OrderBy(s => s.position.X).ThenBy(s => s.whoAmI).Take(8).ToArray();
        for (int i = 0; i < sorted.Length; i++)
            Check(p.Fields.hazard_projectile_present[i] && p.DescribeSlot(i).Contains($"whoAmI={sorted[i].whoAmI} "));
    });
}
Test("unsupported far shape and custom collision invalidate partial results", () =>
{
    var other = Spike(1, 3000, 9999);
    Set(Spike(0), other);
    Invalid(Read(), "unsupported_damage_shape");
    other.type = ProjectileID.IceSpike;
    other.Globals = new GlobalProjectile[] { new CustomShape() };
    Invalid(Read(), "unsupported_damage_shape");
    other.Globals = new GlobalProjectile[] { new CustomMotion() };
    Invalid(Read(), "unsupported_velocity_unit");
    other.Globals = Array.Empty<GlobalProjectile>();
    other.aiStyle = 29;
    Invalid(Read(), "unsupported_damage_shape");
});
Test("extra updates rejected before distance", () =>
{
    var p = Spike(0, 5000);
    p.extraUpdates = 1;
    Set(p);
    Invalid(Read(), "unsupported_velocity_unit");
});
Test("nonfinite, unrepresentable positions and illegal dimensions", () =>
{
    var p = Spike(0);
    Set(p);
    foreach (float v in new[] { float.NaN, float.PositiveInfinity, float.MinValue })
    {
        p.position = new(0, v);
        Invalid(Read(), "invalid_projectile_position");
    }
    p.position = new(100, 200);
    foreach (int size in new[] { 0, -2 })
    {
        p.height = size;
        Invalid(Read(), "invalid_aabb");
    }
    p.height = 6;
    p.velocity = new(float.NegativeInfinity, 0);
    Invalid(Read(), "invalid_projectile_velocity");
    p.velocity = new(float.MaxValue, 0);
    Invalid(source.Capture(player with { VelocityX = -float.MaxValue }), "invalid_projectile_velocity");
});
Test("player state errors", () =>
{
    Invalid(source.Capture(default), "player_missing");
    Invalid(source.Capture(player with { CenterX = float.NaN }), "player_non_finite");
    Invalid(source.Capture(player with { VelocityY = float.PositiveInfinity }), "player_non_finite");
    Invalid(source.Capture(player with { CenterX = -1 }), "invalid_player_coordinates");
    Invalid(source.Capture(player with { CenterY = Main.maxTilesY * 16 }), "invalid_player_coordinates");
});
Test("read exception, recovery and independent fresh snapshots", () =>
{
    var p = Spike(1);
    Set(Spike(0), p);
    var first = Read();
    p.OnReadHitbox = () => throw new InvalidOperationException();
    Invalid(Read(), "projectile_read_failed:InvalidOperationException");
    p.OnReadHitbox = null;
    Set(Spike(0, 111));
    var next = Read();
    Check(first.PresentCount == 2 && first.Fields.hazard_projectiles[0,0] == 3);
    Check(next.Valid && next.PresentCount == 1 && next.Fields.hazard_projectiles[0,0] == 14);
    Check(!next.Fields.hazard_projectile_present[1] && next.Fields.hazard_projectiles[1,0] == 0);
    Set();
    Empty(Read());
});
Test("inconsistent identity and slot replacement", () =>
{
    var p = Spike(0);
    Set(p);
    p.OnReadHitbox = () => p.identity++;
    Invalid(Read(), "projectile_identity_changed");
    p.OnReadHitbox = () => Main.projectile[0] = Spike(0);
    Invalid(Read(), "projectile_identity_changed");
    Main.projectile[0].whoAmI = 1;
    Invalid(Read(), "projectile_identity_changed");
});
Test("scan source errors", () =>
{
    Main.maxProjectiles = 1;
    Invalid(Read(), "invalid_scan_bounds");
    Set(new Projectile[] { null });
    Invalid(Read(), "projectile_missing");
});
Test("system short-lived events, independent validity and lifecycle", () =>
{
    Main.player = new[] { new Player { Center = new(100,200), velocity = new(2,-3), controlLeft = true } };
    Main.tile.Cells[6,12] = new Tile { HasTile = true, TileType = 999 };
    var tiles = (Tile[,])Main.tile.Cells.Clone();
    var system = new PlayerObservationSystem();
    system.OnWorldLoad();
    void Step() { Main.GameUpdateCount++; system.PostUpdateEverything(); }
    bool Logged(int seq, string value) => system.Mod.Logger.Lines.Any(line =>
        line.Contains($"[P02-T07-PROJECTILES] session=1 seq={seq} tick={seq} ") && line.Contains(value));
    Step();
    var p = Spike(0);
    Set(p);
    Step();
    Check(system.Latest.Value.Projectiles.Valid && !system.Latest.Value.Environment.Valid && !system.Latest.Value.AimWeapon.Weapon.Valid);
    Check(Logged(2, "FirstIce") && Logged(2, "dvx=-6"));
    p.position = new(110,200);
    Step();
    Check(Logged(3, "dx=13") && Logged(3, "MotionSample"));
    Set(p, Spike(1, 100, ProjectileID.SpikedSlimeSpike));
    Step();
    Check(Logged(4, "FirstSlime") && Logged(4, "MultiStarted"));
    Set();
    Step();
    Check(Logged(5, "Cleared") && Logged(5, "present_count=0"));
    Empty(system.Latest.Value.Projectiles);
    Check(p.position == new Vector(110,200) && p.velocity == new Vector(-4,5) && p.active && p.identity == 5);
    Check(Main.player[0].controlLeft && !Main.player[0].controlRight && Main.player[0].Center == new Vector(100,200));
    Check(Main.player[0].velocity == new Vector(2,-3) && tiles.Cast<Tile>().SequenceEqual(Main.tile.Cells.Cast<Tile>()));
    int lines = system.Mod.Logger.Lines.Count;
    Main.gamePaused = true; Step(); Main.gamePaused = false;
    Main.gameMenu = true; Step(); Main.gameMenu = false;
    Main.netMode = 1; Step(); Main.netMode = 0;
    Main.dedServ = true; Step(); Main.dedServ = false;
    Check(system.Latest == null && lines == system.Mod.Logger.Lines.Count);
    Step();
    Check(system.Latest.Value.SampleSequence == 6);
    Set(p); Step();
    system.OnWorldUnload(); Check(system.Latest == null);
    Set(); system.OnWorldLoad(); Step();
    var fresh = system.Latest.Value;
    Check(fresh.WorldSessionId == 2 && fresh.SampleSequence == 1);
    Empty(fresh.Projectiles);
    Set(p); Step();
    Check(system.Mod.Logger.Lines.Any(s => s.Contains("session=2 seq=2 ") && s.Contains("FirstIce")));
});
Test("oscillating projectiles coalesced with overflow edges and periodic heartbeat", () =>
{
    var gate = new ProjectileDiagnostics();
    var empty = Read();
    Set(Enumerable.Range(0,9).Select(i => Spike(i)).ToArray());
    var burst = Read();
    int logs = 0;
    for (ulong seq = 1; seq <= 120; seq++)
    {
        bool log = gate.ShouldLog(seq, seq % 2 == 0 ? burst : empty, out var events);
        if (log) logs++;
        if (seq == 2) Check(log && events.HasFlag(ProjectileEvent.OverflowStarted));
        if (seq == 3) Check(log && events.HasFlag(ProjectileEvent.OverflowEnded));
        if (seq == 60 || seq == 120) Check(log && events.HasFlag(ProjectileEvent.Appeared));
    }
    Check(logs <= 12);
});
Test("v2 facts empty result and fixed shapes", () =>
{
    var p = Read(); var v = p.V2;
    Check(v != null && v.ReadOk && v.CoverageComplete && !v.HazardUnknown && !v.Overflow);
    Check(v.UnsupportedCount == 0 && v.KnownHazardCount == 0 && v.ReasonCodes.Length == 0);
    Check(v.Hazard.GetLength(0) == 8 && v.Hazard.GetLength(1) == 6 && v.Present.Length == 8);
    Check(v.Present.All(x => !x) && v.Hazard.Cast<float>().All(x => x == 0));
});
Test("v2 keeps known slots while v1 reports first unsupported type", () =>
{
    var spike = Spike(0);
    spike.position = new(115.75f, 196.9f);
    spike.width = 5;
    spike.height = 9;
    Set(spike, Spike(1, 3000, 9999));
    var p = Read(); var v = p.V2;
    Check(!p.Valid && p.InvalidReason.StartsWith("unsupported_damage_shape"));
    Empty(p);
    Check(v.ReadOk && !v.CoverageComplete && v.HazardUnknown && v.UnsupportedCount == 1);
    Check(v.KnownHazardCount == 1 && v.Present[0] && !v.Present[1]);
    Check(v.Hazard.Cast<float>().Take(6).SequenceEqual(new[] { 17.5f, 0.5f, -6, 8, 2.5f, 4.5f }));
    Check(v.ReasonCodes.SequenceEqual(new[] { "unsupported_hazard_types", "hazard_coverage_incomplete" }));
});
Test("v2 keeps known slots when unsupported entity precedes them", () =>
{
    Set(Spike(0, 3000, 9999), Spike(1, 100));
    var p = Read(); var v = p.V2;
    Check(!p.Valid && p.InvalidReason.StartsWith("unsupported_damage_shape"));
    Check(v.KnownHazardCount == 1 && v.Present[0] && v.UnsupportedCount == 1 && v.Hazard[0, 0] == 3f);
});
Test("v2 incomplete coverage for extra updates custom hooks and far shapes", () =>
{
    var extra = Spike(0, 5000); extra.extraUpdates = 1; Set(extra);
    var e = Read();
    Check(!e.Valid && e.InvalidReason.StartsWith("unsupported_velocity_unit"));
    Check(e.V2.UnsupportedCount == 1 && !e.V2.CoverageComplete && e.V2.ReasonCodes.Contains("unsupported_hazard_types"));
    var custom = Spike(0, 5000); custom.Globals = new GlobalProjectile[] { new CustomMotion() }; Set(custom);
    var g = Read();
    Check(!g.Valid && g.V2.UnsupportedCount == 1 && !g.V2.CoverageComplete);
    Set(Spike(0, 100), Spike(1, 5000, 9999));
    var f = Read();
    Check(!f.Valid && f.V2.UnsupportedCount == 1 && f.V2.KnownHazardCount == 1);
});
Test("v2 overflow kept with eight known slots", () =>
{
    Set(Enumerable.Range(0, 9).Select(i => Spike(i)).ToArray());
    var p = Read(); var v = p.V2;
    Check(p.Valid && p.Fields.hazard_projectile_overflow);
    Check(v.Overflow && v.CoverageComplete && !v.HazardUnknown && v.KnownHazardCount == 8);
    Check(v.Present.Count(x => x) == 8 && v.ReasonCodes.SequenceEqual(new[] { "projectile_overflow" }));
});
Test("v2 hazard matrix mirrors v1 supported slots", () =>
{
    Set(Spike(0, 100), Spike(1, 130, ProjectileID.SpikedSlimeSpike), Spike(2, 300));
    var p = Read(); var v = p.V2;
    Check(p.Valid && v.ReadOk && v.CoverageComplete && v.KnownHazardCount == 3);
    for (int i = 0; i < 3; i++)
    {
        Check(v.Present[i]);
        for (int k = 0; k < 6; k++) Check(v.Hazard[i, k] == p.Fields.hazard_projectiles[i, k]);
    }
});
Test("v2 read failure and player failure stay unreadable", () =>
{
    var p = Spike(1); Set(Spike(0), p);
    p.OnReadHitbox = () => throw new InvalidOperationException();
    var r = Read();
    Check(!r.Valid && r.InvalidReason.StartsWith("projectile_read_failed"));
    Check(!r.V2.ReadOk && !r.V2.CoverageComplete && r.V2.HazardUnknown);
    Check(r.V2.ReasonCodes.Contains("projectile_read_failed"));
    var missing = source.Capture(default);
    Check(!missing.Valid && !missing.V2.ReadOk && missing.V2.KnownHazardCount == 0 && missing.V2.HazardUnknown);
});
Console.WriteLine($"{passed}/{passed} projectile test groups passed (synthetic only).");

sealed class CustomShape : GlobalProjectile
{
    public override bool? Colliding(Projectile p, Box mine, Box target) => throw new Exception("must never call");
}

sealed class CustomMotion : GlobalProjectile
{
    public override void PostAI(Projectile p) => throw new Exception("must never call");
}
