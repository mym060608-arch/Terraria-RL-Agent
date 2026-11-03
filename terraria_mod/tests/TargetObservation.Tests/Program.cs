using TerrariaRLBridge.Observation;
using Terraria;
using Terraria.ModLoader;

int passed = 0;
void Check(bool condition) { if (!condition) throw new Exception("Assertion failed"); }
void Test(string name, Action action) { action(); Console.WriteLine("PASS " + name); passed++; }
var player = new PlayerObservationInput(true, 0, 0, 100, 100, false, 1, 1, 0, 0);
NpcObservationInput N(int slot, float x, float y = 0, ulong spawn = 1) =>
    new(slot, true, 50, 100, false, false, true, x, y, 0, 0, new(1, slot, spawn));
var source = new Source();
var collector = new TargetObservationCollector();
TargetObservationResult Read(params NpcObservationInput[] values) { source.Values = values; return collector.Capture(player, 1, source); }
void Invalid(TargetObservationResult r) => Check(!r.Valid && r.Fields == default && r.Identity == null);

Test("zero/single/multiple and radius inclusive", () => {
    Check(Read().Valid && Read().Fields == default && Read().Identity == null);
    Check(Read(N(0, 1200)).Fields.Present);
    Check(!Read(N(0, 1200.01f)).Fields.Present);
    Check(Read(N(0, 200), N(1, 100)).Identity.Value.WhoAmI == 1);
});
Test("equal distance first selection and old zero distance", () => {
    collector.Clear(); Check(Read(N(0, -100), N(1, 100)).Identity.Value.WhoAmI == 0);
    collector.Clear(); Read(N(0, 100), N(1, 0));
    Check(Read(N(0, 0), N(1, 0)).Identity.Value.WhoAmI == 1);
});
Test("100/90/80 strict boundary/79 hysteresis", () => {
    collector.Clear(); Read(N(0, 100));
    foreach (float x in new[] {90f, 80f, MathF.BitIncrement(80f)})
        Check(Read(N(0, 100), N(1, x)).Identity.Value.WhoAmI == 0);
    Check(Read(N(0, 100), N(1, MathF.BitDecrement(80f))).Identity.Value.WhoAmI == 1);
    collector.Clear(); Read(N(0, 100));
    Check(Read(N(0, 100), N(1, 79)).Identity.Value.WhoAmI == 1);
});
Test("dead inactive out of range friendly town unchaseable invalid max immediately reselect", () => {
    foreach (var bad in new[] {N(0, 100) with {Life = 0}, N(0, 100) with {Active = false}, N(0, 1201),
        N(0, 100) with {Friendly = true}, N(0, 100) with {TownNpc = true},
        N(0, 100) with {Chaseable = false}, N(0, 100) with {LifeMax = 0}}) {
        collector.Clear(); Read(N(0, 100));
        Check(Read(bad, N(1, 110)).Identity.Value.WhoAmI == 1);
    }
});
Test("relative position velocity health and raw values", () => {
    source.Values = new[] {N(0, -20, 80) with {VelocityX = -40, VelocityY = 10, Life = 25}};
    var r = collector.Capture(player with {CenterX = 10, CenterY = 20, VelocityX = 3, VelocityY = -2}, 1, source);
    Check(r.Fields == new TargetObservation(true, -30, 60, -43, 12, .25f));
});
Test("bad vectors health identity and radius", () => {
    foreach (float value in new[] {float.NaN, float.PositiveInfinity, float.NegativeInfinity}) {
        Invalid(Read(N(0, value))); Invalid(Read(N(0, 0) with {CenterY = value}));
        Invalid(Read(N(0, 0) with {VelocityX = value})); Invalid(Read(N(0, 0) with {VelocityY = value}));
        Invalid(collector.Capture(player with {CenterX = value}, 1, source));
        Invalid(collector.Capture(player, 1, source, value));
    }
    Invalid(Read(N(0, 0) with {Life = 101}));
    Invalid(Read(N(0, 0) with {Identity = new(2, 0, 1)}));
    Invalid(Read(N(0, 0, spawn: 0)));
    Invalid(Read(N(1, 0)));
    Invalid(collector.Capture(player, 1, source, 0));
    Invalid(collector.Capture(player, 1, source, -1));
    source.Values = new[] { N(0, 0) with {VelocityX = float.MaxValue} };
    Invalid(collector.Capture(player with {VelocityX = -float.MaxValue}, 1, source));
});
Test("scan exception after partial success clears and recovers", () => {
    Read(N(0, 100)); source.ThrowSlot = 1;
    Invalid(Read(N(0, 100), N(1, 90)));
    source.ThrowSlot = -1;
    Check(Read(N(0, 100), N(1, 90)).Identity.Value.WhoAmI == 1);
});
Test("identity changes after read and at final check", () => {
    source.Checks = 0; source.FailCheck = 1; Invalid(Read(N(0, 0)));
    source.Checks = 0; source.FailCheck = 2; Invalid(Read(N(0, 0)));
    source.FailCheck = 0; Check(Read(N(0, 0)).Valid);
});
Test("slot reuse removes old hysteresis", () => {
    collector.Clear(); Read(N(0, 100));
    Check(Read(N(0, 100, spawn: 2), N(1, 90)).Identity.Value.WhoAmI == 1);
});
Test("input unchanged and player group validity independent", () => {
    source.Values = new[] {N(0, 1)}; var copy = source.Values.ToArray();
    var p = player with {LifeMax = 0, Facing = 0}; var saved = p;
    Check(!PlayerObservationMapper.Map(p).Valid && collector.Capture(p, 1, source).Valid);
    Check(p == saved && source.Values.SequenceEqual(copy));
    Invalid(collector.Capture(player with {Present = false}, 1, source));
    Check(collector.Capture(player with {Dead = true}, 1, source).Valid);
});

var system = ModContent.GetInstance<PlayerObservationSystem>();
NPC SpawnNpc(int slot, float x) => new() {whoAmI = slot, Center = new(x, 0)};
void Setup() {
    system.OnWorldLoad(); Main.gamePaused = Main.gameMenu = Main.dedServ = false; Main.netMode = 0;
    Main.player = new[] {new Player()}; Main.npc = new[] {SpawnNpc(0, 100)}; Main.maxNPCs = 1;
}
Test("real adapter hooks same object same slot same type respawn between samples", () => {
    Setup(); system.PostUpdateEverything(); var first = system.Latest.Value.Target.Identity;
    var npc = Main.npc[0]; var hook = npc.GetGlobalNPC<ObservationGlobalNpc>();
    Check(hook.InstancePerEntity); hook.OnSpawn(npc, null);
    system.PostUpdateEverything(); var second = system.Latest.Value.Target.Identity;
    Check(first != second && first.Value.WhoAmI == second.Value.WhoAmI);
    hook.SetDefaults(npc); system.PostUpdateEverything(); Check(second != system.Latest.Value.Target.Identity);
    Main.npc[0] = SpawnNpc(0, 100); system.PostUpdateEverything(); Check(second != system.Latest.Value.Target.Identity);
});
Test("world switch clears snapshot target and identity session", () => {
    Setup(); system.PostUpdateEverything(); var first = system.Latest.Value;
    system.OnWorldUnload(); Check(system.Latest == null);
    system.OnWorldLoad(); Check(system.Latest == null);
    system.PostUpdateEverything(); var next = system.Latest.Value;
    Check(next.WorldSessionId != first.WorldSessionId && next.SampleSequence == 1 && next.Target.Identity != first.Target.Identity);
    system.ClearWorld(); Check(system.Latest == null); system.Unload(); Check(system.Latest == null);
});
Test("adapter scan failure publishes invalid NPC only and recovery replaces it", () => {
    Setup(); system.PostUpdateEverything(); Main.npc[0] = null;
    system.PostUpdateEverything(); Check(system.Latest.Value.Player.Valid); Invalid(system.Latest.Value.Target);
    Main.npc[0] = SpawnNpc(0, 20); system.PostUpdateEverything(); Check(system.Latest.Value.Target.Valid);
    Main.player[0].direction = 0; system.PostUpdateEverything();
    Check(!system.Latest.Value.Player.Valid && system.Latest.Value.Target.Valid);
});
Test("shared cadence and NPC diagnostic transitions", () => {
    Setup(); var log = system.Mod.Logger.Lines; log.Clear();
    for (int i = 0; i < 120; i++) system.PostUpdateEverything();
    Check(log.Count(x => x.StartsWith("[P02-T03]")) == 3);
    Main.npc[0] = null; system.PostUpdateEverything(); system.PostUpdateEverything();
    Check(log.Count(x => x.StartsWith("[P02-T03]")) == 4);
    Main.npc[0] = SpawnNpc(0, 1); system.PostUpdateEverything();
    Check(log.Count(x => x.StartsWith("[P02-T03]")) == 5);
});
Test("pause menu multiplayer server and no control/entity writes", () => {
    Setup(); var p = Main.player[0]; p.controlLeft = true; p.velocity = new(3, -2);
    var npc = Main.npc[0]; var center = npc.Center; var velocity = npc.velocity;
    system.PostUpdateEverything(); ulong seq = system.Latest.Value.SampleSequence;
    Main.gamePaused = true; Check(system.Latest == null); system.PostUpdateEverything();
    Main.gamePaused = false; system.PostUpdateEverything(); Check(system.Latest.Value.SampleSequence == seq + 1);
    Main.gameMenu = true; Check(system.Latest == null); system.PostUpdateEverything(); Main.gameMenu = false;
    Main.netMode = 1; system.PostUpdateEverything(); Check(system.Latest == null); Main.netMode = 0;
    Main.dedServ = true; system.PostUpdateEverything(); Check(system.Latest == null); Main.dedServ = false;
    Check(p.controlLeft && !p.controlRight && p.velocity == new Vector(3, -2) && p.statLife == 100);
    Check(npc.Center == center && npc.velocity == velocity && npc.life == 50 && npc.active);
});
Console.WriteLine($"Passed {passed} groups. Synthetic game stubs; not game acceptance.");

sealed class Source : INpcObservationSource
{
    public NpcObservationInput[] Values = Array.Empty<NpcObservationInput>();
    public int ThrowSlot = -1, FailCheck, Checks;
    public int Count => Values.Length;
    public NpcObservationInput Read(int slot, ulong session) => slot == ThrowSlot ? throw new IOException() : Values[slot];
    public bool IsCurrent(TargetIdentity identity) => ++Checks != FailCheck;
}
