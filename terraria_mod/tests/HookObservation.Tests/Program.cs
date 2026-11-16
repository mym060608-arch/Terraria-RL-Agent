using Terraria;
using Terraria.ID;
using TerrariaRLBridge.Observation;

int passed = 0;
var source = new HookObservationSource();
Player P() => Main.player[0];
void Check(bool value) { if (!value) throw new Exception("assertion failed"); }
void Reset()
{
    Main.player = new[] { new Player { Center = new(100, 200),
        miscEquips = Enumerable.Range(0, 5).Select(_ => new Item { type = 0, stack = 0 }).ToArray() } };
    Main.myPlayer = 0; Main.maxProjectiles = 0; Main.projectile = Array.Empty<Projectile>();
    Main.gameMenu = Main.gamePaused = Main.dedServ = false; Main.netMode = 0;
    Terraria.ModLoader.ModLoader.Mods = new[] { new Terraria.ModLoader.Mod() };
}
void Equip() => P().miscEquips[4] = new Item { type = ItemID.GrapplingHook, shoot = ProjectileID.Hook };
Projectile Hook(int slot, int state, float x = 130, float y = 160, int identity = 9) =>
    new() { active = true, owner = 0, type = ProjectileID.Hook, aiStyle = ProjAIStyleID.Hook,
        whoAmI = slot, identity = identity, ai = new float[] {state, 0, 0}, Center = new(x,y) };
void Entities(params Projectile[] projectiles)
{
    Main.projectile = projectiles; Main.maxProjectiles = projectiles.Length;
    var slots = projectiles.Where(p => p.active && p.owner == 0 && p.type == ProjectileID.Hook && p.ai[0] == 2).Select(p => p.whoAmI).ToArray();
    P().grapCount = slots.Length; P().grappling = slots.Concat(new[] {-1, -1}).ToArray();
}
void Invalid(string reason)
{
    var r = source.Capture(); Check(!r.Valid && r.InvalidReason == reason && r.Fields == default);
    Check(r.RepresentativeSlot == -1 && r.RepresentativeIdentity == -1);
}
void Test(string name, Action action) { Reset(); action(); Console.WriteLine("PASS " + name); passed++; }

Test("no hook and equipped idle", () => {
    var r = source.Capture(); Check(r.Valid && r.Fields == default && r.State == "no_hook");
    Equip(); r = source.Capture(); Check(r.Valid && r.Fields.Equipped && !r.Fields.Active && r.State == "idle_no_launch_evidence");
});
Test("flying is active but never attached", () => {
    Equip(); Entities(Hook(0,0)); var r=source.Capture(); Check(r.Valid && r.Fields.Active && !r.Fields.Attached && !r.Fields.AnchorValid && r.Fields.AnchorRelativeX==0 && r.State=="flying");
});
Test("attachment and pulling use current centers and world axes", () => {
    Equip(); Entities(Hook(0,2)); var r=source.Capture(); Check(r.Valid && r.Fields.Attached && r.Fields.AnchorValid && r.Fields.AnchorRelativeX==30 && r.Fields.AnchorRelativeY==-40);
    P().Center=new(110,180); r=source.Capture(); Check(r.Valid && r.Fields.AnchorRelativeX==20 && r.Fields.AnchorRelativeY==-20);
});
Test("retract disappear relaunch and unequip clear previous anchors", () => {
    Equip(); Entities(Hook(0,2)); Check(source.Capture().Fields.AnchorValid);
    Entities(Hook(0,1)); var r=source.Capture(); Check(r.Valid && r.State=="retracting" && r.Fields.Active && !r.Fields.AnchorValid && r.Fields.AnchorRelativeY==0);
    Entities(); Check(!source.Capture().Fields.Active);
    Entities(Hook(0,0,200,300)); Check(!source.Capture().Fields.AnchorValid);
    P().miscEquips[4]=new Item {type=0,stack=0}; Invalid("active_hook_source_mismatch");
    Entities(); Check(source.Capture().Valid && !source.Capture().Fields.Equipped);
});
Test("launch request with no entity fails explicitly then recovers", () => {
    Equip(); P().controlHook=true; Invalid("launch_requested_no_projectile_observed");
    Entities(Hook(0,0)); Check(source.Capture().Valid);
    Entities(Hook(0,1)); Check(source.Capture().State=="retracting");
    Entities(); P().controlHook=false; Check(source.Capture().State=="idle_no_launch_evidence");
});
Test("unknown equipment projectile and invalid adapter state", () => {
    Equip(); P().miscEquips[4].type=123; Invalid("unsupported_hook_item");
    Equip(); var h=Hook(0,0); h.type=123; Entities(h); Invalid("unsupported_hook_projectile");
    foreach(float state in new[] {3f,-1f,0.5f,float.NaN,float.PositiveInfinity}) {
        h=Hook(0,0); Entities(h); h.ai[0]=state; Invalid("unresolved_hook_state");
    }
    Entities(Hook(0,0)); Main.projectile[0].aiStyle=0; Invalid("unresolved_hook_state");
});
Test("owner filter ignores other players even unsupported hooks", () => {
    Equip(); var other=Hook(0,2); other.owner=1; other.type=123; Entities(other);
    var r=source.Capture(); Check(r.Valid && !r.Fields.Active);
    Entities(other,Hook(1,2)); r=source.Capture(); Check(r.Valid && r.ActiveCount==1 && r.RepresentativeSlot==1);
});
Test("representative sorts distance then identity then slot", () => {
    Equip(); Entities(Hook(0,2,110,200,20),Hook(1,2,90,200,10),Hook(2,2,100,210,10));
    var r=source.Capture(); Check(r.Valid && r.AttachedCount==3 && r.RepresentativeSlot==1);
    Main.projectile[2].Center=new(100,205); r=source.Capture(); Check(r.Valid && r.RepresentativeSlot==2);
    P().grappling=new[] {2,1,0}; Check(source.Capture().RepresentativeSlot==2);
});
Test("grappling uses slots not identity and rejects mismatches", () => {
    Equip(); Entities(Hook(0,2,identity:500)); Check(source.Capture().Valid);
    P().grapCount=0; Invalid("attachment_grappling_mismatch");
    P().grapCount=1; P().grappling=new[] {500}; Invalid("invalid_grappling_list");
    P().grappling=new[] {0}; Main.projectile[0].ai[0]=0; Invalid("attachment_grappling_mismatch");
    Main.projectile[0].active=false; Invalid("grappling_entity_mismatch");
});
Test("death ghost and revival", () => {
    Equip(); Entities(Hook(0,2)); Check(source.Capture().Fields.AnchorValid);
    P().dead=true; Invalid("player_not_alive"); P().dead=false; P().ghost=true; Invalid("player_not_alive");
    P().ghost=false; Entities(); Check(source.Capture().Valid && !source.Capture().Fields.AnchorValid);
});
Test("bad data failures and recovery", () => {
    Equip(); Entities(Hook(0,2)); Main.projectile[0].Center=new(float.NaN,0); Invalid("invalid_hook_position");
    Entities(Hook(0,0)); Main.projectile[0].ai=null; Invalid("unresolved_hook_state");
    Main.maxProjectiles=2; Invalid("invalid_scan_bounds"); Main.maxProjectiles=1;
    Main.projectile[0]=null; Invalid("projectile_read_missing");
    Entities(); P().miscEquips=null; Invalid("equipment_source_unavailable");
    Reset(); Equip(); Check(source.Capture().Valid);
    Main.player=null; Invalid("hook_read_failed:NullReferenceException");
});
Test("unsupported context and item mapping fail closed", () => {
    Equip(); P().miscEquips[4].shoot=99; Invalid("hook_item_projectile_mismatch");
    Equip(); P().mount.Active=true; Invalid("unsupported_player_state");
    P().mount.Active=false; P().gravDir=-1; Invalid("unsupported_player_state");
    P().gravDir=1; Terraria.ModLoader.ModLoader.Mods=new[] {new Terraria.ModLoader.Mod {Name="Other"}}; Invalid("unsupported_mod_context");
});
Test("production lifecycle session sequence pause menu multiplayer death", () => {
    Equip(); Entities(Hook(0,2)); var system=new PlayerObservationSystem(); system.OnWorldLoad(); system.PostUpdateEverything();
    var first=system.Latest.Value; Check(first.Hook.Fields.AnchorValid && first.SampleSequence==1);
    P().dead=true; system.PostUpdateEverything(); Check(!system.Latest.Value.Hook.Valid && system.Latest.Value.SampleSequence==2);
    Main.gamePaused=true; Check(system.Latest==null); system.PostUpdateEverything(); Main.gamePaused=false;
    Main.gameMenu=true; Check(system.Latest==null); Main.gameMenu=false;
    Main.netMode=1; system.PostUpdateEverything(); Check(system.Latest==null); Main.netMode=0;
    system.OnWorldUnload(); Check(system.Latest==null); Reset(); Equip(); system.OnWorldLoad(); system.PostUpdateEverything();
    Check(system.Latest.Value.WorldSessionId==first.WorldSessionId+1 && system.Latest.Value.SampleSequence==1 && !system.Latest.Value.Hook.Fields.AnchorValid);
    system.Unload(); Check(system.Latest==null);
});
Test("shared logging throttle with hook reason and state transitions", () => {
    Equip(); var stream=new PlayerObservationStream(); stream.EnterWorld();
    bool Publish()=>stream.Publish(default,0,true,hook:source.Capture());
    Check(Publish()); for(int i=2;i<60;i++) Check(!Publish()); Check(Publish());
    Entities(Hook(0,0)); Check(Publish()); Check(!Publish());
    Entities(Hook(0,2)); Check(Publish()); P().Center=new(101,200); Check(!Publish());
    Main.projectile[0].ai[0]=99; Check(Publish()); Check(!Publish());
});
Test("capture has no writes to live input equipment entities or lists", () => {
    Equip(); Entities(Hook(0,2)); P().controlHook=true; P().controlLeft=true;
    var p=P(); var h=Main.projectile[0]; var list=p.grappling.ToArray(); var item=p.miscEquips[4];
    var before=source.Capture(); var after=source.Capture(); Check(before==after && p.Center==new Vector(100,200) && p.controlHook && p.controlLeft);
    Check(h.active && h.ai[0]==2 && h.Center==new Vector(130,160) && list.SequenceEqual(p.grappling) && ReferenceEquals(item,p.miscEquips[4]));
});
Test("v2 facts no hook and equipped idle", () => {
    var r=source.Capture(); var v=r.V2;
    Check(r.Valid && v.ReadOk && v.SupportStatus==0 && !v.Equipped);
    Check(v.ValueKnown.Length==6 && v.Values.Length==6 && v.ValueKnown[0]);
    Check(!v.ValueKnown.Skip(1).Any(x=>x) && v.Values.All(x=>x==0) && v.ReasonCodes.Length==0);
    Equip(); var i=source.Capture().V2;
    Check(i.ReadOk && i.SupportStatus==0 && i.Equipped && i.ValueKnown.All(x=>x) && i.ReasonCodes.Length==0);
    Check(i.Values.SequenceEqual(new[]{1f,0f,0f,0f,0f,0f}));
});
Test("v2 facts attached and flying match v1 fields", () => {
    Equip(); Entities(Hook(0,2)); var r=source.Capture(); var a=r.V2;
    Check(r.Valid && a.ReadOk && a.SupportStatus==0 && a.Equipped && a.ValueKnown.All(x=>x));
    Check(a.Values.SequenceEqual(new[]{1f,1f,1f,1f,30f,-40f}));
    Check(a.Values[4]==r.Fields.AnchorRelativeX && a.Values[5]==r.Fields.AnchorRelativeY);
    Entities(Hook(0,1)); var f=source.Capture().V2;
    Check(f.ReadOk && f.SupportStatus==0 && f.Equipped && f.ValueKnown.All(x=>x));
    Check(f.Values.SequenceEqual(new[]{1f,1f,0f,0f,0f,0f}));
});
Test("v2 facts unsupported item projectile and state stay partial", () => {
    Equip(); P().miscEquips[4].type=123; var u=source.Capture();
    Check(!u.Valid && u.InvalidReason=="unsupported_hook_item");
    Check(u.V2.ReadOk && u.V2.SupportStatus==1 && u.V2.Equipped && u.V2.ValueKnown[0] && u.V2.Values[0]==1f);
    Check(!u.V2.ValueKnown[1] && u.V2.ReasonCodes.Contains("unsupported_hook_item"));
    Equip(); P().miscEquips[4].shoot=99; var m=source.Capture();
    Check(!m.Valid && m.V2.ReadOk && m.V2.SupportStatus==1 && m.V2.Equipped);
    Check(m.V2.ReasonCodes.Contains("hook_item_projectile_mismatch"));
    Equip(); Entities(Hook(0,0)); Main.projectile[0].aiStyle=0; var s=source.Capture();
    Check(!s.Valid && s.InvalidReason=="unresolved_hook_state");
    Check(!s.V2.ReadOk && s.V2.SupportStatus==2 && s.V2.ReasonCodes.Contains("unresolved_hook_state"));
});
Test("v2 facts unreadable read and unsupported player state", () => {
    Equip(); P().dead=true; var d=source.Capture();
    Check(!d.Valid && d.InvalidReason=="player_not_alive");
    Check(d.V2.ReadOk && d.V2.SupportStatus==1 && d.V2.Equipped && d.V2.ValueKnown[0]);
    Check(d.V2.ReasonCodes.Contains("player_not_alive"));
    P().dead=false; P().mount.Active=true; var m=source.Capture();
    Check(!m.Valid && m.InvalidReason=="unsupported_player_state");
    Check(m.V2.ReadOk && m.V2.SupportStatus==1 && m.V2.Equipped && m.V2.ReasonCodes.Contains("unsupported_player_state"));
    P().mount.Active=false; Main.player=null; var n=source.Capture();
    Check(!n.Valid && n.InvalidReason.StartsWith("hook_read_failed"));
    Check(!n.V2.ReadOk && n.V2.SupportStatus==2);
    Check(n.V2.ValueKnown.Length==6 && n.V2.Values.Length==6);
});
Console.WriteLine($"{passed}/{passed} hook observation tests passed (synthetic game stubs, not in-game validation).");
