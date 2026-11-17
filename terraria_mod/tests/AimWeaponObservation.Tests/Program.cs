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
    Check(Entry("musket") == expected with { ProfileId="P04-T05-musket-mobility-v4", WeaponType=96,
        BaseUseTicks=32, BaseAnimationTicks=32, EquipmentSignature="equipment-v1:755DD251C0EFD33A1A652FB19DCAA08EEF4FEE14F865A8F98AC68DAB5AA9B728" });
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
// 测试专用历史 oracle：逐句冻结 50684f4 的算法，不用于运行时诊断。
string LegacySignature(Player p, Item item) {
    float speed = p.GetAttackSpeed(item.DamageType);
    if (!float.IsFinite(speed) || speed <= 0 || !float.IsFinite(item.scale) || item.scale <= 0)
        throw new InvalidOperationException("non_finite_or_invalid_modifier");
    var data = new StringBuilder(FormattableString.Invariant($"equipment-v1|{p.width}|{p.height}|{item.scale:R}|{speed:R}|"));
    foreach(var equipment in p.armor) data.Append(equipment.type).Append(':').Append(equipment.prefix).Append(';');
    data.Append('|');
    foreach(var equipment in p.miscEquips) data.Append(equipment.type).Append(':').Append(equipment.prefix).Append(';');
    data.Append('|');
    foreach(int buff in p.buffType) data.Append(buff.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(';');
    return "equipment-v1:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
}
JsonDocument SignatureJson(string line) => JsonDocument.Parse(line["[P03-T04-SIGNATURE] ".Length..]);
Test("signature historical algorithm differential including all slots and modifiers", () => {
    var culture = System.Globalization.CultureInfo.CurrentCulture;
    try {
        foreach(string name in new[]{"en-US","fr-FR","zh-CN"}) {
            System.Globalization.CultureInfo.CurrentCulture = new(name);
            Setup(); Configure(); var source = new AimWeaponSource(); source.Load(system.Mod);
            var p = Main.player[0]; var random = new Random(42);
            for(int n=0;n<64;n++) {
                p.width=20+n; p.height=42+n; p.AttackSpeed=1+n*.01f; p.HeldItem.scale=1+n*.02f;
                p.armor=Enumerable.Range(0,n%21).Select(i=>new Item{type=random.Next(0,1000),prefix=random.Next(0,85)}).ToArray();
                p.miscEquips=Enumerable.Range(0,n%6).Select(i=>new Item{type=i,prefix=i}).ToArray();
                p.buffType=Enumerable.Range(0,n%23).Select(i=>i%3==0?0:i).ToArray();
                var r=source.Capture(out var raw);
                Check(raw.EquipmentSignature==LegacySignature(p,p.HeldItem));
                Check(n==0 ? r.Weapon.Valid && r.ProfileMatches :
                    r.Weapon.InvalidReason=="equipment_signature_mismatch" && !r.ProfileMatches);
            }
        }
    } finally {System.Globalization.CultureInfo.CurrentCulture=culture;}
});
Test("signature log uses exact hashed snapshot and cannot change validation", () => {
    Setup(); Configure(); var p=Main.player[0];
    p.armor=new[]{new Item{type=0,prefix=0},new Item{type=54,prefix=7}};
    p.miscEquips=new[]{new Item{type=84,prefix=0}}; p.buffType=new[]{0,26,0};
    p.HeldItem.scale=1.25f; p.AttackSpeed=1.5f;
    var source=new AimWeaponSource(); source.Load(system.Mod);
    var before=source.Capture(out var raw);
    using var doc=SignatureJson(source.SignatureMismatchLog(7,1,99)); var d=doc.RootElement;
    const string payload="equipment-v1|20|42|1.25|1.5|0:0;54:7;|84:0;|0;26;0;";
    Check(d.GetProperty("hash_input_utf8").GetString()==payload);
    Check(d.GetProperty("actual").GetString()==raw.EquipmentSignature);
    Check("equipment-v1:"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(payload)))==raw.EquipmentSignature);
    Check(d.GetProperty("armor_type_prefix_by_slot")[1].GetString()=="54:7");
    Check(d.GetProperty("buff_type_by_slot").GetArrayLength()==3 && d.GetProperty("buff_type_by_slot")[2].GetString()=="0");
    Check(d.GetProperty("width").GetString()=="20" && d.GetProperty("height").GetString()=="42");
    Check(d.GetProperty("item_scale").GetString()=="1.25" && d.GetProperty("attack_speed").GetString()=="1.5");
    var after=source.Capture(out var afterRaw); Check(before==after && raw==afterRaw);
    // 在 Capture 后改变游戏替身，日志必须仍是 Capture 时的输入，不能重读。
    p.armor[1].prefix=9; p.buffType[1]=3; p.HeldItem.scale=2;
    using var retained=SignatureJson(source.SignatureMismatchLog(7,301,399));
    Check(retained.RootElement.GetProperty("hash_input_utf8").GetString()==payload);
    Check(p.armor[1].prefix==9 && p.buffType[1]==3 && p.HeldItem.scale==2);
});
Test("signature mismatch only cadence cannot be bypassed by changing buff or recovery", () => {
    Setup(); Configure(); var p=Main.player[0]; var log=system.Mod.Logger.Lines; log.Clear();
    system.PostUpdateEverything(); Check(!log.Any(x=>x.StartsWith("[P03-T04-SIGNATURE]")));
    p.buffType=new[]{1}; system.PostUpdateEverything();
    var first=system.Latest.Value;
    Check(first.AimWeapon.Weapon.InvalidReason=="equipment_signature_mismatch");
    for(int n=0;n<299;n++) {
        p.buffType=n%2==0?Array.Empty<int>():new[]{n+2}; system.PostUpdateEverything();
    }
    Check(log.Count(x=>x.StartsWith("[P03-T04-SIGNATURE]"))==1);
    p.buffType=new[]{5}; system.PostUpdateEverything();
    Check(log.Count(x=>x.StartsWith("[P03-T04-SIGNATURE]"))==2);
    Check(!system.LatestV1.Metadata.SampleUsable && !system.Latest.Value.AimWeapon.ProfileMatches);
    p.buffType=Array.Empty<int>(); system.PostUpdateEverything();
    Check(system.Latest.Value.AimWeapon.Weapon.Valid);
    system.OnWorldLoad(); p.buffType=new[]{6}; system.PostUpdateEverything();
    Check(log.Count(x=>x.StartsWith("[P03-T04-SIGNATURE]"))==3);
});
Test("signature trace clears on matching missing and failed reads; slot ordering remains exact", () => {
    Setup(); Configure(); var source=new AimWeaponSource(); source.Load(system.Mod); var p=Main.player[0];
    p.buffType=new[]{1,0}; source.Capture(out var a);
    p.buffType=new[]{0,1}; source.Capture(out var b); Check(a.EquipmentSignature!=b.EquipmentSignature);
    p.buffType=new[]{0,1,0}; source.Capture(out var c); Check(b.EquipmentSignature!=c.EquipmentSignature);
    p.buffType=Array.Empty<int>(); source.Capture(out _); Check(source.SignatureMismatchLog(1,1,0)==null);
    p.buffType=new[]{1}; source.Capture(out _); p.HeldItem=null;
    source.Capture(out _); Check(source.SignatureMismatchLog(1,301,0)==null);
    p.HeldItem=new Item(); p.active=false; source.Capture(out _); Check(source.SignatureMismatchLog(1,601,0)==null);
});
// ---- P03-T04 §4.1 V2 weapon facts（纯映射器 + 真实 source 附加） ----
Test("v2 signature-only mismatch keeps measurement valid with one ordered difference", () => {
    var matched = WeaponV2Mapper.Map(input, profile, true, "");
    Check(matched.ReadOk && matched.MeasurementValid && matched.Present && matched.ProfileMatches);
    Check(matched.ProfileDifferences.Length == 0 && matched.SupportStatus == WeaponV2Mapper.SupportKnown);
    var changed = WeaponV2Mapper.Map(input with { EquipmentSignature = "equipment-v1:OTHER" }, profile, true, "");
    Check(changed.ReadOk && changed.MeasurementValid && !changed.ProfileMatches);
    Check(changed.ProfileDifferences.Length == 1);
    Check(changed.ProfileDifferences[0].Field == "equipment_signature");
    Check(changed.ProfileDifferences[0].Expected == "synthetic" && changed.ProfileDifferences[0].Actual == "equipment-v1:OTHER");
    Check(changed.SupportStatus == WeaponV2Mapper.SupportPartial);
    Check(changed.Category == WeaponV2Mapper.CategorySwingMelee && changed.AttackMode == WeaponV2Mapper.AttackSwing);
});
Test("v2 type prefix and base timing differences stay measurable in fixed order", () => {
    var facts = WeaponV2Mapper.Map(input with { Type = 2, Prefix = 1, UseTime = 21, UseAnimation = 22 }, profile, true, "");
    Check(facts.ReadOk && facts.MeasurementValid && !facts.ProfileMatches);
    string[] order = facts.ProfileDifferences.Select(d => d.Field).ToArray();
    Check(order.SequenceEqual(new[] { "weapon_type", "weapon_prefix", "base_use_ticks", "base_animation_ticks" }));
    Check(facts.ProfileDifferences[0].Expected == "1" && facts.ProfileDifferences[0].Actual == "2");
    Check(facts.ProfileDifferences[2].Expected == "20" && facts.ProfileDifferences[2].Actual == "21");
    // 非匹配类型的 profile 范围不可信，必须 mask=0。
    Check(!facts.ValueKnown[7]);
    Check(facts.SupportStatus == WeaponV2Mapper.SupportPartial);
});
Test("v2 negative timer invalidates measurement without losing identity differences", () => {
    var facts = WeaponV2Mapper.Map(input with { EquipmentSignature = "changed", Animation = -1, Timer = -2 }, profile, true, "");
    Check(facts.ReadOk && !facts.MeasurementValid);
    Check(facts.ProfileDifferences.Length == 1 && facts.ProfileDifferences[0].Field == "equipment_signature");
    Check(facts.MeasurementReasonCodes.Contains("weapon_negative_timer"));
    Check(!facts.ValueKnown[2] && !facts.ValueKnown[3] && facts.Values[2] == 0f && facts.Values[3] == 0f);
    Check(facts.ValueKnown[0] && facts.ValueKnown[1]);
});
Test("v2 read failure, profile and state codes are stable", () => {
    var failed = WeaponV2Mapper.Map(input, profile, true, "", readOk: false);
    Check(!failed.ReadOk && !failed.MeasurementValid);
    Check(failed.MeasurementReasonCodes.SequenceEqual(new[] { "weapon_read_failed" }));
    Check(failed.ValueKnown.Length == 10 && failed.SupportStatus == WeaponV2Mapper.SupportUnknown);
    var missing = WeaponV2Mapper.Map(input, null, true, "");
    Check(missing.ReadOk && !missing.MeasurementValid && missing.MeasurementReasonCodes.Contains("weapon_profile_missing"));
    Check(missing.ProfileDifferences.Length == 0);
    var invalid = WeaponV2Mapper.Map(input, profile, false, "profile_load_failed:FormatException");
    Check(invalid.MeasurementReasonCodes.Contains("weapon_profile_invalid"));
    var state = WeaponV2Mapper.Map(input with { AllowedState = false }, profile, true, "");
    Check(!state.MeasurementValid && state.MeasurementReasonCodes.Contains("weapon_state_unsupported"));
    var hybrid = WeaponV2Mapper.Map(input, profile with { AttackMode = "hybrid" }, true, "");
    Check(!hybrid.MeasurementValid && hybrid.MeasurementReasonCodes.Contains("weapon_hybrid_unsupported"));
    Check(hybrid.AttackMode == WeaponV2Mapper.AttackHybrid);
    var template = WeaponV2Mapper.Map(input with { Channel = true }, profile, true, "");
    Check(template.MeasurementReasonCodes.Contains("weapon_template_mismatch"));
    var nonFinite = WeaponV2Mapper.Map(input, profile with { RangeReachPx = float.NaN }, true, "");
    Check(nonFinite.MeasurementReasonCodes.Contains("weapon_non_finite"));
});
Test("v2 empty hand is a known absence and categories derive from actual fields", () => {
    var empty = WeaponV2Mapper.Map(input with { Type = 0 }, profile, true, "");
    Check(empty.ReadOk && !empty.Present && !empty.MeasurementValid);
    Check(empty.SupportStatus == WeaponV2Mapper.SupportKnown);
    Check(empty.Category == WeaponV2Mapper.CategoryEmpty && empty.AttackMode == WeaponV2Mapper.AttackUnknown);
    Check(empty.ProfileDifferences.Length == 0);
    Check(WeaponV2Mapper.CategoryOf(input with { UseStyle = 3 }) == WeaponV2Mapper.CategoryThrustMelee);
    Check(WeaponV2Mapper.CategoryOf(input with { UseStyle = 5, Shoot = 10, NoMelee = true, UseAmmo = 97 }) == WeaponV2Mapper.CategoryRangedGun);
    Check(WeaponV2Mapper.CategoryOf(input with { UseStyle = 5, Shoot = 10, NoMelee = true, UseAmmo = 0 }) == WeaponV2Mapper.CategoryMagicProjectile);
    Check(WeaponV2Mapper.CategoryOf(input with { UseStyle = 7, Shoot = 0, NoMelee = false }) == WeaponV2Mapper.CategoryOtherUnknown);
    Check(WeaponV2Mapper.AttackModeOf(null, WeaponV2Mapper.CategoryRangedGun) == WeaponV2Mapper.AttackProjectile);
});
Test("v2 value arrays are fixed length finite and unknown attributes stay masked", () => {
    var facts = WeaponV2Mapper.Map(input with { EquipmentSignature = "changed" }, profile, true, "");
    Check(facts.ValueKnown.Length == WeaponV2Mapper.ValueCount && facts.Values.Length == WeaponV2Mapper.ValueCount);
    Check(facts.Values.All(value => float.IsFinite(value)));
    Check(!facts.ValueKnown[4] && !facts.ValueKnown[5] && !facts.ValueKnown[6]);
    Check(facts.Values[4] == 0f && facts.Values[5] == 0f && facts.Values[6] == 0f);
    Check(facts.ValueKnown[7] && facts.Values[7] == 60f && facts.ValueKnown[8] && facts.ValueKnown[9]);
    Check(facts.AmmoStatus == WeaponV2Mapper.AmmoNotRequired);
    var ammo = WeaponV2Mapper.Map(input with { UseAmmo = 97, AmmoStatus = 3 }, profile, true, "");
    Check(ammo.AmmoStatus == WeaponV2Mapper.AmmoUnknown);
});
Test("v2 source attaches facts with read-only ammo query", () => {
    Setup(); Configure(); var p = Main.player[0];
    var source = new AimWeaponSource(); source.Load(system.Mod);
    var r = source.Capture(out var raw);
    Check(r.Weapon.Valid && r.V2.ReadOk && r.V2.MeasurementValid && r.V2.Present);
    Check(r.V2.ProfileMatches && r.V2.SupportStatus == WeaponV2Mapper.SupportKnown);
    Check(r.V2.Category == WeaponV2Mapper.CategoryRangedGun && r.V2.AttackMode == WeaponV2Mapper.AttackProjectile);
    Check(raw.UseAmmo == Terraria.ID.AmmoID.Bullet && raw.AmmoStatus == WeaponV2Mapper.AmmoEmpty);
    Check(r.V2.AmmoStatus == WeaponV2Mapper.AmmoEmpty);
    p.SelectedAmmo = new Item { type = Terraria.ID.ItemID.MusketBall, stack = 12, shoot = 14, damage = 7, shootSpeed = 4 };
    r = source.Capture(out raw);
    Check(raw.AmmoStatus == WeaponV2Mapper.AmmoAvailable && r.V2.AmmoStatus == WeaponV2Mapper.AmmoAvailable);
    Check(r.Weapon.Valid && p.SelectedAmmo.stack == 12);
    p.SelectedAmmo.type = 999; r = source.Capture(out raw);
    Check(raw.AmmoStatus == WeaponV2Mapper.AmmoUnknown && r.V2.AmmoStatus == WeaponV2Mapper.AmmoUnknown);
    Check(r.Diagnostics.AmmoStatus == "unsupported_ammo");
    p.SelectedAmmo = null; r = source.Capture(out raw);
    Check(raw.AmmoStatus == WeaponV2Mapper.AmmoEmpty && r.Diagnostics.AmmoStatus == "empty");
});
Test("v2 source read failure marks facts unavailable without changing v1 reason", () => {
    Setup(); Configure(); var p = Main.player[0]; var item = p.HeldItem; p.HeldItem = null;
    var source = new AimWeaponSource(); source.Load(system.Mod);
    var r = source.Capture(out _);
    Check(!r.Weapon.Valid && r.Weapon.InvalidReason == "weapon_read_failed:NullReferenceException");
    Check(!r.V2.ReadOk && !r.V2.MeasurementValid);
    Check(r.V2.MeasurementReasonCodes.SequenceEqual(new[] { "weapon_read_failed" }));
    p.HeldItem = item;
    r = source.Capture(out _);
    Check(r.Weapon.Valid && r.V2.ReadOk && r.V2.MeasurementValid);
});
Test("v2 source signature mismatch stays measurable while v1 is invalid", () => {
    Setup(); Configure(); var p = Main.player[0];
    p.armor = new[] { new Item { type = 0, prefix = 0 } };
    var source = new AimWeaponSource(); source.Load(system.Mod);
    var r = source.Capture(out _);
    Check(!r.Weapon.Valid && r.Weapon.InvalidReason == "equipment_signature_mismatch" && !r.ProfileMatches);
    Check(r.V2.ReadOk && r.V2.MeasurementValid && !r.V2.ProfileMatches);
    Check(r.V2.ProfileDifferences.Length == 1 && r.V2.ProfileDifferences[0].Field == "equipment_signature");
    Check(r.V2.SupportStatus == WeaponV2Mapper.SupportPartial);
    p.armor = Array.Empty<Item>(); r = source.Capture(out _);
    Check(r.Weapon.Valid && r.V2.ProfileMatches && r.V2.SupportStatus == WeaponV2Mapper.SupportKnown);
});
Test("v2 source hybrid profile keeps v1 reason and reports hybrid unsupported", () => {
    Setup(); var item = Main.player[0].HeldItem; item.type = Terraria.ID.ItemID.IceBlade;
    item.noMelee = false; item.useStyle = 1; item.shoot = 123;
    var source = new AimWeaponSource(); source.Load(system.Mod); source.Capture(out var raw);
    var ice = profile with { WeaponType = item.type, AttackMode = "hybrid", EquipmentSignature = raw.EquipmentSignature };
    system.Mod.ProfileJson = Encoding.UTF8.GetBytes("{\"ice_blade\":" + Encoding.UTF8.GetString(Json(ice)) + "}");
    system.OnWorldLoad(); source.Load(system.Mod);
    var r = source.Capture(out _);
    Check(r.Weapon.InvalidReason == "unsupported_hybrid_adapter" && !r.ProfileMatches);
    Check(r.V2.ReadOk && !r.V2.MeasurementValid && r.V2.MeasurementReasonCodes.Contains("weapon_hybrid_unsupported"));
    Check(r.V2.AttackMode == WeaponV2Mapper.AttackHybrid && r.V2.Category == WeaponV2Mapper.CategorySwingMelee);
});
Test("v2 facts feed quality classifier weapon facts without downgrading read status", () => {
    var player = PlayerObservationMapper.Map(new PlayerObservationInput(true, 0, 0, 100, 100, false, 1, 1, 100, 100));
    var matched = new AimWeaponResult(new AimObservation(1, 0, true, ""), new WeaponObservation(0, 0, true, ""),
        default, profile.ProfileId, true) { V2 = WeaponV2Mapper.Map(input, profile, true, "") };
    var matchedQuality = ObservationQualityClassifier.Classify(new PlayerObservationSample(1, 1, 0, player, AimWeapon: matched));
    Check(matchedQuality.Groups[ObservationQualityGroups.Weapon].ReadStatus == ObservationReadStatus.Ok);
    Check(matchedQuality.Groups[ObservationQualityGroups.Weapon].SupportStatus == ObservationSupportStatus.Known);
    Check(matchedQuality.Weapon.ReadOk && matchedQuality.Weapon.MeasurementValid && matchedQuality.Weapon.ProfileMatches);
    var changed = new AimWeaponResult(new AimObservation(1, 0, true, ""), new WeaponObservation(0, 0, false, "equipment_signature_mismatch"),
        default, profile.ProfileId, false) { V2 = WeaponV2Mapper.Map(input with { EquipmentSignature = "changed" }, profile, true, "") };
    var changedQuality = ObservationQualityClassifier.Classify(new PlayerObservationSample(1, 1, 0, player, AimWeapon: changed));
    Check(changedQuality.Groups[ObservationQualityGroups.Weapon].ReadStatus == ObservationReadStatus.Ok);
    Check(changedQuality.Groups[ObservationQualityGroups.Weapon].SupportStatus == ObservationSupportStatus.Partial);
    Check(changedQuality.Weapon.MeasurementValid && changedQuality.Weapon.ProfileDifferences.Count == 1);
    // 质量组必须记录字段级 profile 差异（Clean 可能保留或截断冒号后的 field 后缀，只要求前缀匹配）。
    Check(changedQuality.Groups[ObservationQualityGroups.Weapon].ReasonCodes.Any(code => code.StartsWith("weapon_profile_difference")));
    var unavailableQuality = ObservationQualityClassifier.Classify(new PlayerObservationSample(1, 1, 0, player));
    Check(unavailableQuality.Groups[ObservationQualityGroups.Weapon].ReadStatus == ObservationReadStatus.Error);
    Check(!unavailableQuality.Weapon.ReadOk && !unavailableQuality.Weapon.MeasurementValid);
});
Test("v2 known attributes fill weapon values 4 to 6 with raw values", () => {
    var attributes = new WeaponAttributes(true, 31f, 2.5f, 9f);
    var facts = WeaponV2Mapper.Map(input with { Attributes = attributes }, profile, true, "");
    Check(facts.ReadOk && facts.MeasurementValid);
    Check(facts.ValueKnown[4] && facts.ValueKnown[5] && facts.ValueKnown[6]);
    Check(facts.Values[4] == 31f && facts.Values[5] == 2.5f && facts.Values[6] == 9f);
    Check(facts.Values.All(float.IsFinite));
});
Test("v2 unknown or invalid attributes keep masks zero without fabricated values", () => {
    foreach (var attributes in new[] {
        WeaponAttributes.Unavailable,
        new WeaponAttributes(true, -1f, 2f, 8f),
        new WeaponAttributes(true, 20f, float.NaN, 8f),
        new WeaponAttributes(true, 20f, 2f, float.PositiveInfinity) }) {
        var facts = WeaponV2Mapper.Map(input with { Attributes = attributes }, profile, true, "");
        Check(facts.ReadOk && facts.MeasurementValid);
        Check(!facts.ValueKnown[4] && !facts.ValueKnown[5] && !facts.ValueKnown[6]);
        Check(facts.Values[4] == 0f && facts.Values[5] == 0f && facts.Values[6] == 0f);
        Check(facts.Values.All(float.IsFinite));
    }
    // 空手即便传入“已知”属性也不得写入战斗属性（present=0 时没有武器）。
    var empty = WeaponV2Mapper.Map(input with { Type = 0, Attributes = new WeaponAttributes(true, 20f, 2f, 8f) }, profile, true, "");
    Check(!empty.Present && !empty.ValueKnown[4] && !empty.ValueKnown[5] && !empty.ValueKnown[6]);
});
Test("v2 signature-only difference with known attributes keeps measurement valid", () => {
    var facts = WeaponV2Mapper.Map(input with { EquipmentSignature = "changed", Attributes = new WeaponAttributes(true, 40f, 3f, 12f) }, profile, true, "");
    Check(facts.ReadOk && facts.MeasurementValid && !facts.ProfileMatches);
    Check(facts.ProfileDifferences.Length == 1 && facts.ProfileDifferences[0].Field == "equipment_signature");
    Check(facts.ValueKnown[4] && facts.Values[4] == 40f);
    Check(facts.ValueKnown[5] && facts.Values[5] == 3f);
    Check(facts.ValueKnown[6] && facts.Values[6] == 12f);
});
Test("v2 source reads item attributes into facts read-only", () => {
    Setup(); Configure(); var p = Main.player[0];
    p.HeldItem.damage = 31; p.HeldItem.knockBack = 2.5f; p.HeldItem.shootSpeed = 9f;
    var source = new AimWeaponSource(); source.Load(system.Mod);
    var r = source.Capture(out var raw);
    Check(raw.Attributes.Known);
    Check(raw.Attributes.Damage == 31f && raw.Attributes.Knockback == 2.5f && raw.Attributes.ShootSpeed == 9f);
    Check(r.Weapon.Valid && r.V2.ReadOk && r.V2.MeasurementValid);
    Check(r.V2.ValueKnown[4] && r.V2.Values[4] == 31f);
    Check(r.V2.ValueKnown[5] && r.V2.Values[5] == 2.5f);
    Check(r.V2.ValueKnown[6] && r.V2.Values[6] == 9f);
    // 只读采集：不得改动游戏替身属性。
    Check(p.HeldItem.damage == 31 && p.HeldItem.knockBack == 2.5f && p.HeldItem.shootSpeed == 9f);
    // 非法读数不伪造；V1 诊断失败语义保持原样。
    p.HeldItem.shootSpeed = float.NaN;
    r = source.Capture(out raw);
    Check(!raw.Attributes.Known);
    Check(!r.V2.ValueKnown[4] && !r.V2.ValueKnown[5] && !r.V2.ValueKnown[6]);
    Check(r.V2.Values[4] == 0f && r.V2.Values[5] == 0f && r.V2.Values[6] == 0f);
    Check(r.Weapon.Valid && r.Diagnostics.AmmoStatus == "diagnostic_read_failed:InvalidOperationException");
    // 非武器物品（合法 damage=-1）不产生战斗属性。
    p.HeldItem = new Item { type = 8, damage = -1, knockBack = 0, shootSpeed = 0, shoot = 0, useStyle = 1 };
    r = source.Capture(out raw);
    Check(!raw.Attributes.Known && !r.V2.ValueKnown[4] && !r.V2.MeasurementValid);
});
Test("v4 musket loadout matches shipped profile but altered prefix and buff still fail", () => {
    Setup(); var p=Main.player[0]; p.width=20; p.height=42;
    p.HeldItem=new Item {type=96,prefix=0,useTime=32,useAnimation=32,useStyle=5,shoot=10,noMelee=true,useAmmo=97,scale=1};
    p.armor=new[]{92,83,79,54,159,2423,3097,857,0,0,0,0,0,0,0,0,0,0,0,0}.Select(t=>new Item{type=t,prefix=0}).ToArray();
    p.miscEquips=Enumerable.Range(0,5).Select(_=>new Item{type=0}).ToArray(); p.buffType=new int[44];
    system.Mod.ProfileJson=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"weapon-profile.json"));
    var s=new AimWeaponSource(); s.Load(system.Mod); var r=s.Capture(out _);
    Check(r.Weapon.Valid && r.ProfileMatches);
    p.armor[3].prefix=1; Check(!s.Capture(out _).ProfileMatches); p.armor[3].prefix=0;
    p.buffType[0]=1; Check(!s.Capture(out _).ProfileMatches);
});
Console.WriteLine($"Passed {passed} groups. Synthetic inputs/stubs, not game acceptance.");
