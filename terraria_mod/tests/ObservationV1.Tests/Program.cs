using System.Diagnostics;
using System.Text.Json;
using Terraria;
using Terraria.ID;
using TerrariaRLBridge.Observation;

int passed = 0;
void Check(bool ok, string why = "") { if (!ok) throw new Exception("assertion: " + why); }
void Test(string name, Action action) { action(); passed++; Console.WriteLine("PASS " + name); }
void Near(float a, float b) => Check(Math.Abs(a-b)<0.000001f,$"{a} != {b}");
PlayerObservationSample Fixture()
{
    var terrain = new TerrainObservationFields(); var environment = new EnvironmentObservationFields();
    for(int r=0;r<17;r++) for(int c=0;c<17;c++) { terrain.terrain_known[r,c]=true; environment.environment_hazard_known[r,c]=true; }
    environment.environment_breath_ratio=1;
    return new(1,1,123, PlayerObservationMapper.Map(new(true,16,-64,75,100,false,-1,1,160,160)),
        new(default,true,"",null), new(new(1,0,true,""),new(60,240,true,""),default,"synthetic-musket",true),
        new(new(true,false,false,false,0,0),true,"","idle",84,0,0,-1,-1),
        default(MovementObservationResult) with { Valid=true, InvalidReason="", Fields=new(false,false,false,0,false,0,3,6,.1f,8,10,false) },
        new(terrain,true,"",10,10),new(environment,true,"",10,10,200,200),new ProjectileObservationResult(""),new(true,true,true));
}
ObservationV1Snapshot A(PlayerObservationSample s) => ObservationV1Assembler.Assemble(s);
Test("44 names, every offset and length match independent contract", () => {
    string[] names = "player_velocity player_health_ratio player_dead player_facing player_gravity_direction target_present target_relative_position target_relative_velocity target_health_ratio aim_direction weapon_animation_ticks weapon_use_timer_ticks hook_equipped hook_active hook_attached hook_anchor_valid hook_anchor_relative extra_jump_enabled extra_jump_available dash_enabled dash_cooldown_ticks flight_enabled flight_remaining_ratio normal_run_speed_cap sprint_speed_cap run_acceleration jump_launch_speed jump_duration_ticks auto_jump_enabled terrain_solid terrain_platform terrain_liquid terrain_known terrain_center_offset terrain_support_drop terrain_support_found terrain_support_known environment_contact_hazard environment_hazard_known environment_breath_ratio hazard_projectiles hazard_projectile_present hazard_projectile_overflow validity".Split();
    int[] offsets={0,2,3,4,5,6,7,9,11,12,14,15,16,17,18,19,20,22,23,24,25,26,27,28,29,30,31,32,33,34,323,612,1768,2057,2059,2076,2093,2110,2399,2688,2689,2737,2745,2746,2755};
    Check(ObservationV1Assembler.Fields.Count==44);
    for(int i=0;i<44;i++) Check(ObservationV1Assembler.Fields[i]==new ObservationField(names[i],offsets[i],offsets[i+1]-offsets[i]));
    Check(A(Fixture()).Dimension==2755);
});
Test("baseline normalization all scalar factors and idle hook", () => {
    var v=A(Fixture());
    float[] expected={.5f,-1,.75f,0,-1,1,0,0,0,0,0,0,1,0,.5f,1,1,0,0,0,0,0,0,0,0,0,0,0,.25f,.5f,.5f,.5f,.5f,0};
    for(int i=0;i<34;i++) Near(v[i],expected[i]);
    Check(v.ValiditySummary=="111111111" && v.Metadata.SampleUsable);
});
Test("all multidimensional flattening and support arrays", () => {
    var s=Fixture(); var f=s.Terrain.Fields; var e=s.Environment.Fields; var q=s.Projectiles.Fields;
    for(int r=0;r<17;r++) for(int c=0;c<17;c++) {
        f.terrain_solid[r,c]=(r*17+c)%3==0; f.terrain_platform[r,c]=(r*17+c)%5==0;
        f.terrain_known[r,c]=(r*17+c)%7!=0; e.environment_contact_hazard[r,c]=(r*17+c)%11==0; e.environment_hazard_known[r,c]=(r*17+c)%13!=0;
        for(int k=0;k<4;k++) f.terrain_liquid[k,r,c]=(k*289+r*17+c)/1156f;
    }
    for(int i=0;i<17;i++) { f.terrain_support_drop[i]=i*16; f.terrain_support_found[i]=i%2==0; f.terrain_support_known[i]=i%3==0; }
    f.terrain_center_offset[0]=-8; f.terrain_center_offset[1]=4;
    for(int i=0;i<8;i++) {q.hazard_projectile_present[i]=true; for(int j=0;j<6;j++) q.hazard_projectiles[i,j]=i*6+j;}
    q.hazard_projectile_overflow=true;
    var v=A(s);
    for(int r=0;r<17;r++) for(int c=0;c<17;c++) { int j=r*17+c;
        Near(v[34+j],f.terrain_solid[r,c]?1:0); Near(v[323+j],f.terrain_platform[r,c]?1:0); Near(v[1768+j],f.terrain_known[r,c]?1:0);
        Near(v[2110+j],e.environment_contact_hazard[r,c]?1:0); Near(v[2399+j],e.environment_hazard_known[r,c]?1:0);
        for(int k=0;k<4;k++) Near(v[612+k*289+j],f.terrain_liquid[k,r,c]);
    }
    for(int i=0;i<17;i++) {Near(v[2059+i],i*16/272f); Near(v[2076+i],i%2==0?1:0); Near(v[2093+i],i%3==0?1:0);}
    Near(v[2057],-1); Near(v[2058],.5f);
    for(int i=0;i<8;i++) for(int j=0;j<6;j++) Near(v[2689+i*6+j],Math.Min(1,(i*6+j)/(j is 2 or 3?32f:640f)));
    Check(v[2745]==1 && Enumerable.Range(2737,8).All(i=>v[i]==1));
});
Test("target hook and projectile normalization clipping", () => {
    var s=Fixture(); s=s with {Target=new(new(true,2400,-600,64,-16,.3f),true,"",new(1,4,5)),Hook=s.Hook with {Fields=new(true,true,true,true,600,-2400)}};
    var v=A(s); Near(v[7],1); Near(v[8],-.5f); Near(v[9],1); Near(v[10],-.5f); Near(v[11],.3f); Near(v[20],.5f); Near(v[21],-1);
    Check(v.Metadata.TargetIdentity=="1/4/5" && s.Target.Fields.RelativePositionX==2400);
});
for(int group=0;group<9;group++) { int g=group; Test("independent invalid group "+g,()=>{
    var s=Fixture(); s=g switch {
        0=>s with {Player=s.Player with {Valid=false}},1=>s with {Target=s.Target with {Valid=false}},
        2=>s with {AimWeapon=s.AimWeapon with {Aim=new(1,0,false,"test")}},3=>s with {AimWeapon=s.AimWeapon with {Weapon=new(80,80,false,"test")}},
        4=>s with {Hook=s.Hook with {Valid=false}},5=>s with {Movement=s.Movement with {Valid=false}},
        6=>s with {Terrain=s.Terrain with {Valid=false}},7=>s with {Environment=s.Environment with {Valid=false}},_=>s with {Projectiles=new("test")}};
    var v=A(s); Check(!v.Metadata.SampleUsable);
    for(int i=0;i<9;i++) Check(v[2746+i]==(i==g?0:1));
    for(int i=ObservationV1Assembler.GroupStarts[g];i<ObservationV1Assembler.GroupStarts[g+1];i++) Check(v[i]==0);
}); }
Test("unknown local cells retained only in raw diagnostics",()=>{
    var s=Fixture(); s.Terrain.Fields.terrain_solid[0,0]=true;
    s=s with {Terrain=s.Terrain with {Valid=false,InvalidReason="terrain_cell_unknown"},Environment=s.Environment with {Valid=false,InvalidReason="environment_cell_unknown"}};
    var v=A(s); Check(s.Terrain.Fields.terrain_solid[0,0] && v[34]==0 && v[2399]==0 && v[2754]==1);
});
Test("absent target, projectiles and abilities are valid",()=>{var v=A(Fixture()); Check(v[6]==0 && v[2737]==0 && v[22]==0 && v.Metadata.SampleUsable && v.Metadata.TargetIdentity==null);});
Test("sample usability context, profile, death and identity gates",()=>{
    var s=Fixture(); foreach(var context in new[]{new ObservationSampleContext(false,true,true),new(true,false,true),new(true,true,false),default}) Check(!A(s with {Context=context}).Metadata.SampleUsable);
    Check(!A(s with {AimWeapon=s.AimWeapon with {ProfileMatches=false}}).Metadata.SampleUsable);
    Check(!A(s with {AimWeapon=s.AimWeapon with {ProfileId=""}}).Metadata.SampleUsable);
    var dead=A(s with {Player=s.Player with {Fields=s.Player.Fields with {Dead=true,HealthRatio=0}}}); Check(dead[3]==1 && !dead.Metadata.SampleUsable);
    Check(!A(s with {WorldSessionId=0}).Metadata.SampleUsable && !A(s with {SampleSequence=0}).Metadata.SampleUsable);
});
Test("NaN infinity and bad ratios isolate affected groups",()=>{
    foreach(float x in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity}) {
        var s=Fixture(); s.Terrain.Fields.terrain_liquid[3,16,16]=x;
        var v=A(s); Check(v[2752]==0 && v[2753]==1 && v.CopyVector().All(float.IsFinite));
        v=A(Fixture() with {Player=Fixture().Player with {Fields=Fixture().Player.Fields with {VelocityX=x}}}); Check(v[2746]==0 && v[2747]==1);
    }
    var q=Fixture(); q.Environment.Fields.environment_breath_ratio=1.1f; Check(A(q)[2753]==0);
});
Test("null group fields isolate exception and malformed dimensions rejected",()=>{
    var s=Fixture(); var v=A(s with {Terrain=s.Terrain with {Fields=null}}); Check(v[2752]==0 && v[2753]==1);
    // 生产数组为只读固定尺寸；直接测试同一个尺寸验证器，无需反射破坏 readonly 后备字段。
    foreach(Array a in new Array[]{new float[17,16],new float[289],new float[17,17,1]}) {
        bool threw=false; try{ObservationV1Assembler.Shape(a,17,17);}catch(ArgumentException){threw=true;} Check(threw);
    }
});
Test("snapshot immutable after copies and future raw mutation",()=>{
    var s=Fixture(); var v=A(s); var copy=v.CopyVector(); copy[0]=999; s.Terrain.Fields.terrain_known[0,0]=false;
    Check(v[0]==.5f && v[1768]==1); var dest=new float[2755];v.CopyTo(dest); dest[1]=999; Check(v[1]==-1);
    bool rejected=false;try{((IList<string>)v.InvalidReasons)[0]="bad";}catch(NotSupportedException){rejected=true;}Check(rejected);
});
Test("ice blade unsupported and supported configured gun through mapper",()=>{
    var profile=new WeaponProfile {ProfileId="synthetic-gun",WeaponType=96,WeaponPrefix=0,AttackMode="projectile",AimMode="cursor_direction",RangeShape="none",RangeReachPx=0,RangeHalfAngleRad=0,RangeWidthPx=0,RangeVerified=false,BaseUseTicks=32,BaseAnimationTicks=32,EquipmentSignature="fixture"};
    var i=new AimWeaponInput(true,false,false,true,0,0,10,0,1,true,96,0,0,0,32,32,5,10,false,true,"fixture");
    Check(A(Fixture() with {AimWeapon=AimWeaponMapper.Map(i,profile)}).Metadata.SampleUsable);
    var hybrid=profile with {WeaponType=724,AttackMode="hybrid",RangeShape="sector"};
    var bad=A(Fixture() with {AimWeapon=AimWeaponMapper.Map(i with {Type=724},hybrid)});
    Check(bad[2749]==0 && bad.InvalidReasons[3]=="unsupported_hybrid_adapter" && bad[2748]==1);
});
PlayerObservationSystem SystemFixture()
{
    Main.gameMenu=Main.gamePaused=Main.dedServ=false;Main.netMode=0;Main.myPlayer=0; Main.hasFocus=true;
    Main.projectile=Array.Empty<Projectile>();Main.maxProjectiles=0;Main.npc=Array.Empty<NPC>();Main.maxNPCs=0;
    Main.tile.Cells=new Tile[100,100];
    var p=new Player {Center=new(160,160),maxRunSpeed=3,accRunSpeed=3,runAcceleration=.08f,
        miscEquips=Enumerable.Range(0,5).Select(_=>new Item {type=0,stack=0}).ToArray(),controlLeft=true};
    p.miscEquips[4]=new Item {type=84,shoot=13};
    Player.jumpSpeed=5;Player.jumpHeight=15;Main.player=new[]{p};Main.MouseWorld=new(200,160);
    new AimWeaponSource().Capture(out var rawWeapon);
    var profile=new WeaponProfile {ProfileId="synthetic-gun",WeaponType=96,WeaponPrefix=0,AttackMode="projectile",AimMode="cursor_direction",RangeShape="none",RangeReachPx=0,RangeHalfAngleRad=0,RangeWidthPx=0,RangeVerified=false,BaseUseTicks=20,BaseAnimationTicks=20,EquipmentSignature=rawWeapon.EquipmentSignature};
    var system=new PlayerObservationSystem();
    system.Mod.ProfileJson=JsonSerializer.SerializeToUtf8Bytes(new {musket=profile},new JsonSerializerOptions {PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower});
    system.OnWorldLoad();return system;
}
Test("system same-sample integration, pause, focus, unload and reentry",()=>{
    var sys=SystemFixture(); void Step(){Main.GameUpdateCount++;sys.PostUpdateEverything();}
    Step(); var old=sys.LatestV1; Check(old.Metadata.SampleUsable && old[16]==1 && old[17]==0,old.InvalidGroups);
    Check(old.Metadata.SampleSequence==sys.Latest.Value.SampleSequence && old.Metadata.GameTick==sys.Latest.Value.GameTick);
    var p=Main.player[0]; var center=p.Center;var velocity=p.velocity;var tiles=(Tile[,])Main.tile.Cells.Clone();
    Main.gamePaused=true;Check(sys.LatestV1==null);Step();Main.gamePaused=false;Step();Check(sys.LatestV1.Metadata.SampleSequence==2);
    Main.hasFocus=false;Step();Check(!sys.LatestV1.Metadata.SampleUsable && sys.LatestV1[2746]==1 && sys.LatestV1[2748]==0);Main.hasFocus=true;
    sys.OnWorldUnload();Check(sys.LatestV1==null);Step();Check(sys.LatestV1==null);
    sys.OnWorldLoad();Step();Check(sys.LatestV1.Metadata.WorldSessionId==2 && sys.LatestV1.Metadata.SampleSequence==1);
    Check(old.Metadata.WorldSessionId==1 && old.Metadata.SampleUsable);
    Check(p.controlLeft && !p.controlRight && center==p.Center && velocity==p.velocity && tiles.Cast<Tile>().SequenceEqual(Main.tile.Cells.Cast<Tile>()));
    Check(sys.Mod.Logger.Lines.Any(l=>l.Contains("interrupted_world_unload")));
});
Test("bounded performance counters, faults versus unsupported and sessions",()=>{
    var perf=new ObservationV1Performance(1);var s=Fixture();
    perf.Record(A(s),1,2,100);perf.Record(A(s with {SampleSequence=2,Projectiles=new("unsupported_damage_shape:type=999")}),3,4,200);
    perf.Record(A(s with {SampleSequence=3,Projectiles=new("projectile_read_failed:Test")}),5,6,300);
    perf.Record(A(s with {WorldSessionId=2,SampleSequence=4}),9,9,900);
    string log=perf.Summary("test");Check(perf.Count==3 && log.Contains("fault_free=2/3") && log.Contains("all_valid=1/3") && log.Contains("unsupported_samples=1") && log.Contains("allocated_bytes=600"));
    for(ulong i=4;i<=10001;i++)perf.Record(A(s with {SampleSequence=i}),1,1,1);
    Check(perf.Count==10000 && perf.Complete && perf.Summary("complete").Contains("p99="));
});
Test("later tile exception cannot hide behind first unsupported reason",()=>{
    var s=Fixture();
    s=s with {Terrain=s.Terrain with {Valid=false,InvalidReason="terrain_cell_unknown",UnknownCells=new[]{new TerrainUnknownCell(0,0,1,1,"read_exception:Test",null)}}};
    var v=A(s);Check(v.CaptureFault);
    var perf=new ObservationV1Performance(1);perf.Record(v,1,1,0);Check(perf.Summary("test").Contains("fault_free=0/1"));
});
Test("production 10000 count excludes unfocused and paused updates, capped summary",()=>{
    var sys=SystemFixture();
    for(int i=0;i<10000;i++) {
        if(i==10) {Main.hasFocus=false;sys.PostUpdateEverything();Main.hasFocus=true;Main.gamePaused=true;sys.PostUpdateEverything();Main.gamePaused=false;}
        Main.GameUpdateCount++;sys.PostUpdateEverything();
    }
    var lines=sys.Mod.Logger.Lines.Where(l=>l.StartsWith("[P02-T07-V1-PERF]")).ToArray();
    Check(lines.Length==10 && lines[^1].Contains("status=complete count=10000/10000") && lines[^1].Contains("last_seq=10001"));
    Check(lines[^1].Contains("all_valid=10000/10000") && lines[^1].Contains("sample_usable=10000/10000"));
    sys.PostUpdateEverything();sys.OnWorldUnload();Check(sys.Mod.Logger.Lines.Count(l=>l.StartsWith("[P02-T07-V1-PERF]"))==10);
});
Test("10000 deterministic synthetic conversions stress",()=>{
    var s=Fixture(); var expected=A(s).CopyVector(); var destination=new float[2755];
    for(int i=0;i<200;i++) A(s).CopyTo(destination);
    long bytes=GC.GetAllocatedBytesForCurrentThread();int g0=GC.CollectionCount(0),g1=GC.CollectionCount(1),g2=GC.CollectionCount(2);
    var watch=Stopwatch.StartNew();
    for(int i=0;i<10000;i++) {var v=A(s);v.CopyTo(destination);Check(v.Dimension==2755 && v.Metadata.SampleUsable);for(int j=0;j<2755;j++)Check(float.IsFinite(destination[j]) && destination[j]==expected[j]);}
    watch.Stop();bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
    Console.WriteLine($"STRESS count=10000 elapsed_ms={watch.Elapsed.TotalMilliseconds:F3} allocated_bytes={bytes} bytes_per_conversion={bytes/10000d:F1} gc_delta={GC.CollectionCount(0)-g0},{GC.CollectionCount(1)-g1},{GC.CollectionCount(2)-g2}");
});
Console.WriteLine($"{passed}/{passed} V1 test groups passed (synthetic only).");

