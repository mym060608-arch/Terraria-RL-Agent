using System.Text;
using System.Text.Json;
using Terraria;
using Terraria.ModLoader;
using TerrariaRLBridge.Observation;

int passed = 0;
void Check(bool condition) { if (!condition) throw new Exception("assertion failed"); }
void Near(float a, float b) => Check(Math.Abs(a - b) < 0.00001);
void Test(string name, Action test) { test(); Console.WriteLine("PASS " + name); passed++; }
var profile = new WeaponProfile { ProfileId = "synthetic-v1", WeaponType = 1, WeaponPrefix = 0,
    AttackMode = "swing", AimMode = "facing", RangeShape = "sector", RangeReachPx = 60,
    RangeHalfAngleRad = 1, RangeWidthPx = 0, RangeVerified = false,
    BaseUseTicks = 20, BaseAnimationTicks = 20, EquipmentSignature = "synthetic" };
var input = new AimWeaponInput(true, false, false, true, 0, 0, 100, 0, 1, true,
    1, 0, 10, 8, 20, 20, 1, 0, false, false, "synthetic");
AimWeaponResult Map(AimWeaponInput? i = null, WeaponProfile p = null) => AimWeaponMapper.Map(i ?? input, p ?? profile);
void Invalid(WeaponObservation w) => Check(!w.Valid && w.AnimationTicks == 0 && w.UseTimerTicks == 0 && w.InvalidReason.Length > 0);
byte[] Json(WeaponProfile p) => JsonSerializer.SerializeToUtf8Bytes(p, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

Test("four cardinal directions, diagonals, center offset and large finite coordinates", () => {
    foreach (var (x, y) in new[] {(1f,0f),(0f,1f),(-1f,0f),(0f,-1f),(1f,1f),(-1f,-1f)}) {
        var a = Map(input with {CenterX=500, CenterY=300, MouseX=500+x*100, MouseY=300+y*100}).Aim;
        float length = MathF.Sqrt(x*x+y*y); Check(a.Valid); Near(a.X,x/length); Near(a.Y,y/length);
    }
    var huge = Map(input with {CenterX=-float.MaxValue, MouseX=float.MaxValue}).Aim;
    Check(huge.Valid); Near(huge.X, 1);
});
Test("zero, epsilon boundary, nonfinite and no stale direction", () => {
    foreach (var i in new[] {input with {MouseX=0}, input with {MouseX=0.000999f},
        input with {MouseX=float.NaN}, input with {CenterY=float.PositiveInfinity}}) {
        var a=Map(i).Aim; Check(!a.Valid && a.X==0 && a.Y==0);
    }
    Check(Map(input with {MouseX=0.001001f}).Aim.Valid);
});
Test("death ghost absent and input guards independent of weapon", () => {
    foreach (var i in new[] {input with {Present=false}, input with {Dead=true}, input with {Ghost=true}}) {
        Check(!Map(i).Aim.Valid); Invalid(Map(i).Weapon);
    }
    var r=Map(input with {InputAvailable=false}); Check(!r.Aim.Valid && r.Weapon.Valid);
});
Test("timers retain raw units including zero and values above normalization limit", () => {
    foreach(int n in new[] {0,1,120,121,int.MaxValue}) {
        var w=Map(input with {Animation=n,Timer=n}).Weapon; Check(w.Valid && w.AnimationTicks==n && w.UseTimerTicks==n);
    }
    Invalid(Map(input with {Animation=-1}).Weapon); Invalid(Map(input with {Timer=-1}).Weapon);
});
Test("type prefix equipment state and base timing mismatches", () => {
    foreach(var i in new[] {input with {Type=2}, input with {Prefix=1}, input with {EquipmentSignature="changed"},
        input with {AllowedState=false}, input with {UseTime=21},input with {UseAnimation=21}}) {
        var r=Map(i); Invalid(r.Weapon); Check(!r.ProfileMatches && r.Aim.Valid);
    }
});
Test("configuration parser fails closed for missing malformed unknown and invalid fields", () => {
    Check(WeaponProfile.Load(Encoding.UTF8.GetBytes("null"))==null);
    Check(WeaponProfile.Load(Json(profile)) == profile);
    foreach(string json in new[] {"{", "{}", Encoding.UTF8.GetString(Json(profile)).Replace("\"weapon_type\":1", "\"weapon_type\":0"),
        Encoding.UTF8.GetString(Json(profile)).Replace("\"profile_id\"", "\"typo\"")}) {
        bool failed=false; try { WeaponProfile.Load(Encoding.UTF8.GetBytes(json)); } catch { failed=true; } Check(failed);
    }
    Invalid(AimWeaponMapper.Map(input,null).Weapon);
    // 读取实际部署配置，不用测试中的临时签名替代负责人批准的固定配装。
    using var config = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "weapon-profile.json")));
    Check(config.RootElement.EnumerateObject().Count() == 3);
    WeaponProfile Entry(string name) => WeaponProfile.Load(Encoding.UTF8.GetBytes(config.RootElement.GetProperty(name).GetRawText()));
    const string signature = "equipment-v1:36394D787D27F423CCFDB7A3CC039E045211A12DF64D7D400E23AFDCA929D9F1";
    var expected = new WeaponProfile { ProfileId="P02-T04-undertaker-test1-v2", WeaponType=800, WeaponPrefix=0,
        AttackMode="projectile", AimMode="cursor_direction", RangeShape="none", RangeReachPx=0,
        RangeHalfAngleRad=0, RangeWidthPx=0, RangeVerified=false, BaseUseTicks=20, BaseAnimationTicks=20,
        EquipmentSignature=signature };
    var undertaker = Entry("undertaker");
    Check(undertaker == expected);
    const string unchangedSignature = "equipment-v1:26E42BFA2A1CB5C17DF5740C40D313CB2D62104EC770CDA596F44917F9740199";
    Check(Entry("musket") == expected with { ProfileId="P02-T04-musket-test1-v1", WeaponType=96,
        BaseUseTicks=32, BaseAnimationTicks=32, EquipmentSignature=unchangedSignature });
    Check(Entry("ice_blade") == expected with { ProfileId="P02-T04-ice-blade-test1-v1", WeaponType=724,
        AttackMode="hybrid", AimMode="facing", RangeShape="sector", BaseUseTicks=55, BaseAnimationTicks=19,
        EquipmentSignature=unchangedSignature });
    // 合成输入仅证明配置匹配规则；不声称从哈希重建了真实配装或 Buff。
    var matchedInput = input with { Type=800, Prefix=0, UseTime=20, UseAnimation=20,
        UseStyle=5, Shoot=10, NoMelee=true, EquipmentSignature=signature };
    var matched = AimWeaponMapper.Map(matchedInput, undertaker);
    Check(matched.Weapon.Valid && matched.ProfileMatches && matched.ProfileId==expected.ProfileId);
    foreach (var (changed, reason) in new[] {
        (matchedInput with { EquipmentSignature="equipment-v1:11F234486F04D35702795B6AABCF9232F80DED106495C3E10D0A86056A4CF775" }, "equipment_signature_mismatch"),
        (matchedInput with { Prefix=1 }, "weapon_prefix_profile_mismatch"),
        (matchedInput with { UseTime=21 }, "weapon_base_timing_mismatch"),
        (matchedInput with { UseAnimation=21 }, "weapon_base_timing_mismatch") }) {
        var rejected = AimWeaponMapper.Map(changed, undertaker);
        Check(!rejected.ProfileMatches && rejected.Weapon.InvalidReason==reason); Invalid(rejected.Weapon);
    }
});
Test("uncalibrated range excluded while timers valid; facing mirrored independently of mouse", () => {
    Check(Map().Weapon.Valid && !Map().Envelope.Valid);
    var verified=profile with {RangeVerified=true};
    var r=Map(input with {Facing=-1,MouseX=100},verified);
    Check(r.Envelope.Valid && r.Envelope.AxisX==-1 && r.Aim.X==1);
    Check(!Map(input with {Facing=0},verified).Envelope.Valid);
    var cursor=verified with {AimMode="cursor_direction"};
    Check(Map(input with {MouseX=0,MouseY=100},cursor).Envelope.AxisY==1);
    Check(!Map(input with {MouseX=0},cursor).Envelope.Valid);
});
Test("capsule reach and projectile none; unsupported templates cannot train", () => {
    var thrust=profile with {AttackMode="thrust",RangeShape="capsule",RangeWidthPx=20,RangeHalfAngleRad=0,RangeVerified=true};
    Check(Map(input with {UseStyle=3},thrust).Envelope.Valid);
    Check((thrust with {RangeReachPx=9}).Validate()!="");
    var projectile=profile with {AttackMode="projectile",AimMode="cursor_direction",RangeShape="none",RangeReachPx=0,RangeHalfAngleRad=0};
    var r=Map(input with {Shoot=1,NoMelee=true},projectile); Check(r.Weapon.Valid && !r.Envelope.Valid);
    foreach(string mode in new[] {"channel","hybrid","unsupported","unknown"}) Invalid(Map(p:profile with {AttackMode=mode}).Weapon);
    foreach(var i in new[] {input with {Channel=true},input with {Shoot=1},input with {NoMelee=true},input with {UseStyle=5}}) Invalid(Map(i).Weapon);
});
Test("illegal range and schema values rejected", () => {
    foreach(var p in new[] {profile with {RangeReachPx=float.NaN},profile with {RangeWidthPx=-1},
        profile with {RangeHalfAngleRad=4},profile with {AimMode="unknown"},profile with {RangeShape="none"},
        profile with {EquipmentSignature=""},profile with {BaseUseTicks=0}}) Check(p.Validate()!="");
});

var system = new PlayerObservationSystem();
void Setup() {
    Main.player=new[] {new Player()}; Main.myPlayer=0; Main.MouseWorld=new(100,0); Main.hasFocus=true;
    Main.gameMenu=Main.gamePaused=Main.dedServ=false; Main.netMode=0;
    Main.npc=Array.Empty<NPC>(); Main.maxNPCs=0; system.Mod.ProfileJson=Encoding.UTF8.GetBytes("null");
    system.OnWorldLoad();
}
void Configure() {
    var source=new AimWeaponSource(); source.Load(system.Mod); source.Capture(out var raw);
    var actual = profile with {EquipmentSignature=raw.EquipmentSignature, WeaponType=raw.Type, WeaponPrefix=raw.Prefix,
        BaseUseTicks=raw.UseTime,BaseAnimationTicks=raw.UseAnimation,AttackMode="projectile",AimMode="cursor_direction",
        RangeShape="none",RangeReachPx=0,RangeHalfAngleRad=0};
    system.Mod.ProfileJson=Encoding.UTF8.GetBytes("{\""+AimWeaponSource.Identity(raw.Type)+"\":"+Encoding.UTF8.GetString(Json(actual))+"}"); system.OnWorldLoad();
}
Test("real source config reload, mismatch and recovery without stale timer", () => {
    Setup(); system.PostUpdateEverything(); Invalid(system.Latest.Value.AimWeapon.Weapon);
    Configure(); Main.player[0].itemTime=7; system.PostUpdateEverything(); Check(system.Latest.Value.AimWeapon.Weapon.UseTimerTicks==7);
    Main.player[0].HeldItem.prefix=1; system.PostUpdateEverything(); Invalid(system.Latest.Value.AimWeapon.Weapon);
    Main.player[0].HeldItem.prefix=0; system.PostUpdateEverything(); Check(system.Latest.Value.AimWeapon.Weapon.Valid);
    system.Mod.ProfileJson=Encoding.UTF8.GetBytes("{}"); system.OnWorldLoad(); system.PostUpdateEverything(); Invalid(system.Latest.Value.AimWeapon.Weapon);
});
Test("read failure preserves aim and recovers; source does not write game input or state", () => {
    Setup(); Configure(); var p=Main.player[0]; p.controlLeft=true; p.velocity=new(2,3);
    var item=p.HeldItem; p.HeldItem=null; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Aim.Valid); Invalid(system.Latest.Value.AimWeapon.Weapon);
    p.HeldItem=item; system.PostUpdateEverything(); Check(system.Latest.Value.AimWeapon.Weapon.Valid);
    Check(p.controlLeft && !p.controlRight && p.velocity==new Vector(2,3) && p.HeldItem==item && p.itemTime==0);
});
Test("equipment buffs scale speed mount gravity and other mods invalidate", () => {
    Action<Player>[] changes={p=>p.armor=new[]{new Item()},p=>p.miscEquips=new[]{new Item()},p=>p.buffType=new[]{1},
        p=>p.HeldItem.scale=2,p=>p.AttackSpeed=2,p=>p.width=30,p=>p.mount.Active=true,p=>p.gravDir=-1};
    foreach(var change in changes) {Setup(); Configure(); change(Main.player[0]); system.PostUpdateEverything(); Invalid(system.Latest.Value.AimWeapon.Weapon);}
    Setup(); Configure(); Terraria.ModLoader.ModLoader.Mods=new[]{new Mod{Name="Other"}};
    system.PostUpdateEverything(); Invalid(system.Latest.Value.AimWeapon.Weapon); Terraria.ModLoader.ModLoader.Mods=new[]{new Mod()};
});
Test("UI focus guards do not erase weapon; world pause and multiplayer with no stale sample", () => {
    Setup(); Configure(); Main.hasFocus=false; system.PostUpdateEverything();
    Check(!system.Latest.Value.AimWeapon.Aim.Valid && system.Latest.Value.AimWeapon.Weapon.Valid); Main.hasFocus=true;
    Main.playerInventory=true; system.PostUpdateEverything(); Check(!system.Latest.Value.AimWeapon.Aim.Valid); Main.playerInventory=false;
    Main.player[0].mouseInterface=true; system.PostUpdateEverything(); Check(!system.Latest.Value.AimWeapon.Aim.Valid); Main.player[0].mouseInterface=false;
    Main.gamePaused=true; Check(system.Latest==null); system.PostUpdateEverything(); Main.gamePaused=false;
    system.PostUpdateEverything(); var old=system.Latest.Value;
    system.OnWorldUnload(); Check(system.Latest==null); system.OnWorldLoad(); system.PostUpdateEverything();
    Check(system.Latest.Value.WorldSessionId!=old.WorldSessionId && system.Latest.Value.SampleSequence==1);
    Main.netMode=1; system.PostUpdateEverything(); Check(system.Latest==null); Main.netMode=0;
});
Test("diagnostic cadence first sample every 60 and changed reason", () => {
    Setup(); var log=system.Mod.Logger.Lines; log.Clear();
    for(int n=0;n<120;n++)system.PostUpdateEverything(); Check(log.Count(x=>x.StartsWith("[P02-T04]"))==3);
    Main.hasFocus=false; system.PostUpdateEverything(); system.PostUpdateEverything();
    Check(log.Count(x=>x.StartsWith("[P02-T04]"))==4); Main.hasFocus=true;
});

Test("v2 identities ignore prefix and each gun reads its own effective properties", () => {
    foreach(int type in new[]{Terraria.ID.ItemID.IceBlade,Terraria.ID.ItemID.Musket,Terraria.ID.ItemID.TheUndertaker})
        foreach(int prefix in new[]{0,1,15}) {
            Setup(); var item=Main.player[0].HeldItem; item.type=type; item.prefix=prefix;
            item.useTime=type==Terraria.ID.ItemID.Musket?37:23; item.useAnimation=item.useTime;
            item.shootSpeed=type==Terraria.ID.ItemID.Musket?9:6; item.damage=31+prefix;
            Configure(); system.PostUpdateEverything(); var r=system.Latest.Value.AimWeapon;
            Check(r.Diagnostics.Identity==AimWeaponSource.Identity(type)); Check(r.Diagnostics.Prefix==prefix);
            Check(r.Diagnostics.Damage==31+prefix && r.Diagnostics.ItemShootSpeed==item.shootSpeed);
            if(type!=Terraria.ID.ItemID.IceBlade) Check(r.Weapon.Valid); else Invalid(r.Weapon);
        }
});
Test("v2 ice hybrid config preserves separate unsupported and uncalibrated diagnostics", () => {
    Setup(); var item=Main.player[0].HeldItem; item.type=Terraria.ID.ItemID.IceBlade;
    item.noMelee=false; item.useStyle=1; item.shoot=123;
    var source=new AimWeaponSource(); source.Load(system.Mod); source.Capture(out var raw);
    var ice=profile with {WeaponType=item.type,AttackMode="hybrid",EquipmentSignature=raw.EquipmentSignature};
    system.Mod.ProfileJson=Encoding.UTF8.GetBytes("{\"ice_blade\":"+Encoding.UTF8.GetString(Json(ice))+"}");
    system.OnWorldLoad(); system.PostUpdateEverything(); var r=system.Latest.Value.AimWeapon;
    Check(r.Diagnostics.Template=="swing+ice_projectile:unsupported_adapter" && r.Diagnostics.CalibrationStatus=="uncalibrated");
    Check(r.Weapon.InvalidReason=="unsupported_hybrid_adapter" && !r.Envelope.Valid);
});
Test("v2 ammo empty unsupported available changes do not falsify timer validity or consume ammo", () => {
    Setup(); Configure(); var p=Main.player[0]; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="empty" && system.Latest.Value.AimWeapon.Weapon.Valid);
    p.SelectedAmmo=new Item {type=Terraria.ID.ItemID.MusketBall,stack=12,shoot=14,damage=7,shootSpeed=4};
    system.PostUpdateEverything(); var r=system.Latest.Value.AimWeapon;
    Check(r.Diagnostics.AmmoStatus=="musket_ball_available" && r.Diagnostics.AmmoProjectileType==14 && r.Diagnostics.AmmoDamage==7);
    Check(p.SelectedAmmo.stack==12 && r.Weapon.Valid);
    p.SelectedAmmo.type=999; system.PostUpdateEverything(); Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="unsupported_ammo");
    p.SelectedAmmo=null; system.PostUpdateEverything(); Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStack==0);
});
Test("v2 switch empty unsupported and missing profile never retains gun observation", () => {
    Setup(); Configure(); Main.player[0].itemTime=7; system.PostUpdateEverything(); Check(system.Latest.Value.AimWeapon.Weapon.Valid);
    foreach(int type in new[]{0,999,Terraria.ID.ItemID.TheUndertaker,Terraria.ID.ItemID.IceBlade}) {
        Main.player[0].HeldItem.type=type; system.PostUpdateEverything(); var r=system.Latest.Value.AimWeapon;
        Invalid(r.Weapon); Check(r.ProfileId=="" && !r.Envelope.Valid && r.Diagnostics.Identity==AimWeaponSource.Identity(type));
    }
});
Test("v2 actual projectile diagnostics keep owner type and velocity separate from aim", () => {
    Setup(); Configure(); Main.player[0].SelectedAmmo=new Item {type=Terraria.ID.ItemID.MusketBall,shoot=14};
    Main.projectile=new[]{new Projectile {active=true,owner=0,type=14,velocity=new(-3,2)},
        new Projectile {active=true,owner=1,type=14},new Projectile {active=true,owner=0,type=123}};
    Main.maxProjectiles=3; system.PostUpdateEverything(); var r=system.Latest.Value.AimWeapon;
    Check(r.Aim.X==1 && r.Diagnostics.ActiveProjectileCount==1 && r.Diagnostics.ProjectileVelocityX==-3);
    Main.projectile=Array.Empty<Projectile>(); Main.maxProjectiles=0; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.ProjectileSlot==-1);
});
Test("non-weapon items with legal negative damage keep diagnostics readable", () => {
    // 原版火把 ItemID=8 与方块类物品 damage=-1 属合法状态；非支持物品只记录诊断。
    foreach(var (type,damage) in new[]{(8,-1),(2,-1),(Terraria.ID.ItemID.GrapplingHook,0),(0,0)}) {
        Setup(); var p=Main.player[0]; var item=p.HeldItem;
        item.type=type; item.damage=damage; item.knockBack=0; item.shootSpeed=0; item.shoot=0;
        item.useStyle=1; item.prefix=0; p.controlLeft=true;
        system.PostUpdateEverything(); var r=system.Latest.Value.AimWeapon;
        Check(r.Diagnostics.Identity==AimWeaponSource.Identity(type));
        Check(r.Diagnostics.Template=="unsupported" && r.Diagnostics.RangeStatus=="unsupported_weapon");
        Check(r.Diagnostics.AmmoStatus=="not_required" && r.Diagnostics.AmmoType==0 && r.Diagnostics.ProjectileSlot==-1);
        Check(r.Diagnostics.Prefix==0 && r.Diagnostics.Damage==damage && r.Diagnostics.Knockback==0 && r.Diagnostics.ItemShootSpeed==0);
        Check(r.Weapon.InvalidReason=="unsupported_weapon" && r.Aim.Valid && !r.Envelope.Valid && r.ProfileId=="");
        Check(item.damage==damage && p.controlLeft && !p.controlRight && p.HeldItem==item);
    }
});
Test("torch detail log reports unsupported weapon without diagnostic failure", () => {
    Setup(); var item=Main.player[0].HeldItem;
    item.type=8; item.damage=-1; item.knockBack=0; item.shootSpeed=0; item.shoot=0; item.useStyle=1;
    var log=system.Mod.Logger.Lines; log.Clear(); system.PostUpdateEverything();
    var detail=log.Single(x=>x.StartsWith("[P02-T04-DETAIL]"));
    Check(detail.Contains("identity=unsupported") && detail.Contains("template=unsupported"));
    Check(detail.Contains("range_status=unsupported_weapon") && detail.Contains("ammo_status=not_required"));
    Check(detail.Contains("item_damage=-1"));
    Check(!log.Any(x=>x.Contains("diagnostic_read_failed")));
});
Test("supported weapons keep strict attribute validation and real diagnostics", () => {
    Setup(); Configure(); system.PostUpdateEverything();
    var normal=system.Latest.Value.AimWeapon.Diagnostics;
    Check(normal.Identity=="musket" && normal.Template=="gun" && normal.AmmoStatus=="empty");
    Check(normal.Damage==20 && normal.Knockback==2 && normal.ItemShootSpeed==8);
    foreach(float bad in new[]{float.NaN,float.PositiveInfinity}) {
        Main.player[0].HeldItem.shootSpeed=bad; system.PostUpdateEverything();
        var d=system.Latest.Value.AimWeapon.Diagnostics;
        Check(d.Identity=="musket" && d.AmmoStatus=="diagnostic_read_failed:InvalidOperationException");
        Check(d.Template=="unknown" && d.Damage==0 && d.ItemShootSpeed==0);
        Check(system.Latest.Value.AimWeapon.Weapon.Valid && system.Latest.Value.AimWeapon.Aim.Valid);
    }
    Main.player[0].HeldItem.shootSpeed=8; Main.player[0].HeldItem.knockBack=float.NaN;
    system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="diagnostic_read_failed:InvalidOperationException");
    Main.player[0].HeldItem.knockBack=2; Main.player[0].HeldItem.damage=-1; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="diagnostic_read_failed:InvalidOperationException");
    Main.player[0].HeldItem.damage=20; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.Damage==20 && system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="empty");
    foreach(int type in new[]{Terraria.ID.ItemID.IceBlade,Terraria.ID.ItemID.TheUndertaker}) {
        Setup(); Main.player[0].HeldItem.type=type; Configure(); Main.player[0].HeldItem.damage=-1;
        system.PostUpdateEverything(); var d=system.Latest.Value.AimWeapon.Diagnostics;
        Check(d.Identity==AimWeaponSource.Identity(type) && d.AmmoStatus=="diagnostic_read_failed:InvalidOperationException");
    }
});
Test("diagnostic failure recovers when switching back to a normal weapon", () => {
    Setup(); Configure(); var p=Main.player[0];
    p.HeldItem.shootSpeed=float.NaN; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="diagnostic_read_failed:InvalidOperationException");
    p.HeldItem.type=8; p.HeldItem.damage=-1; p.HeldItem.knockBack=0; p.HeldItem.shootSpeed=0; p.HeldItem.shoot=0;
    system.PostUpdateEverything(); var torch=system.Latest.Value.AimWeapon;
    Check(torch.Diagnostics.AmmoStatus=="not_required" && torch.Diagnostics.Damage==-1);
    Check(torch.Weapon.InvalidReason=="unsupported_weapon" && torch.Aim.Valid);
    p.HeldItem=new Item(); system.PostUpdateEverything(); var back=system.Latest.Value.AimWeapon;
    Check(back.Weapon.Valid && back.Diagnostics.AmmoStatus=="empty");
    Check(back.Diagnostics.Damage==20 && back.Diagnostics.ItemShootSpeed==8 && back.Diagnostics.Identity=="musket");
});
Test("weapon diagnostic failure leaves aim weapon player target and hook groups intact", () => {
    Setup(); Configure(); var p=Main.player[0]; p.velocity=new(1.5f,-2); p.statLife=73;
    system.PostUpdateEverything(); var before=system.Latest.Value;
    Check(before.Player.Valid && before.AimWeapon.Weapon.Valid && before.AimWeapon.Aim.Valid);
    p.HeldItem.shootSpeed=float.NaN; system.PostUpdateEverything(); var after=system.Latest.Value;
    Check(after.SampleSequence==before.SampleSequence+1 && after.WorldSessionId==before.WorldSessionId);
    Check(after.Player==before.Player && after.Target==before.Target && after.Hook==before.Hook);
    Check(after.AimWeapon.Aim==before.AimWeapon.Aim && after.AimWeapon.Weapon==before.AimWeapon.Weapon);
    Check(after.AimWeapon.Diagnostics.AmmoStatus=="diagnostic_read_failed:InvalidOperationException");
    Check(after.AimWeapon.Diagnostics.Damage==0 && after.Player.InvalidReason=="");
    p.HeldItem.shootSpeed=8; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.Damage==20 && system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="empty");
});
Test("ammo and projectile anomalies stay independent diagnostics", () => {
    Setup(); Configure(); var p=Main.player[0];
    p.SelectedAmmo=new Item {type=Terraria.ID.ItemID.MusketBall,stack=12,shoot=14,damage=7,shootSpeed=4};
    system.PostUpdateEverything(); Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="musket_ball_available");
    p.SelectedAmmo.damage=-1; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="diagnostic_read_failed:InvalidOperationException");
    Check(system.Latest.Value.AimWeapon.Weapon.Valid && system.Latest.Value.AimWeapon.Aim.Valid);
    p.SelectedAmmo.damage=7;
    Main.projectile=new[]{new Projectile {active=true,owner=0,type=14,velocity=new(float.NaN,0)}};
    Main.maxProjectiles=1; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="diagnostic_read_failed:InvalidOperationException");
    Main.projectile=Array.Empty<Projectile>(); Main.maxProjectiles=0; system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Diagnostics.AmmoStatus=="musket_ball_available");
    Check(system.Latest.Value.AimWeapon.Diagnostics.ProjectileSlot==-1 && p.SelectedAmmo.stack==12);
});
Console.WriteLine($"Passed {passed} groups. Synthetic inputs/stubs, not game acceptance.");
