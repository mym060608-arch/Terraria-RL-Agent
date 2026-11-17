using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using TerrariaRLBridge.Observation;

int passed = 0;
var source = new MovementObservationSource();
Player P() => Main.player[0];
void Check(bool value) { if (!value) throw new Exception("assertion failed"); }
void Reset()
{
    Main.player = new[] { new Player { Center = new(100, 200),
        miscEquips = Enumerable.Range(0, 5).Select(_ => new Item { type = 0, stack = 0 }).ToArray(),
        // 与 Player.Update 每帧写入的默认值一致，代表“无移动饰品”的基线。
        maxRunSpeed = 3f, accRunSpeed = 3f, runAcceleration = 0.08f } };
    Player.jumpSpeed = 5.01f; Player.jumpHeight = 15;
    Main.myPlayer = 0; Main.maxProjectiles = 0; Main.projectile = Array.Empty<Projectile>();
    Main.gameMenu = Main.gamePaused = Main.dedServ = false; Main.netMode = 0;
    ModLoader.Mods = new[] { new Mod() };
    // 恢复支持/不支持的静态注册项，避免上一组测试修改后被沿用。
    ExtraJump.Flipper = new ExtraJump { Type = 0 };
    ExtraJump.BasiliskMount = new ExtraJump { Type = 1 };
    ExtraJump.GoatMount = new ExtraJump { Type = 2 };
    ExtraJump.SantankMount = new ExtraJump { Type = 3 };
    ExtraJump.UnicornMount = new ExtraJump { Type = 4 };
    ExtraJump.SandstormInABottle = new ExtraJump { Type = 5 };
    ExtraJump.BlizzardInABottle = new ExtraJump { Type = 6 };
    ExtraJump.FartInAJar = new ExtraJump { Type = 7 };
    ExtraJump.TsunamiInABottle = new ExtraJump { Type = 8 };
    ExtraJump.CloudInABottle = new ExtraJump { Type = 9 };
}
void Invalid(string reason)
{
    var result = source.Capture();
    Check(!result.Valid && result.InvalidReason == reason && result.Fields == default && result.State == "invalid");
}
void Test(string name, Action action) { Reset(); action(); Console.WriteLine("PASS " + name); passed++; }

Test("no abilities yields valid base parameters", () => {
    var r = source.Capture();
    Check(r.Valid && r.EnabledJumps == "-" && r.UnsupportedSources == "-");
    Check(!r.Fields.ExtraJumpEnabled && !r.Fields.ExtraJumpAvailable && !r.Fields.DashEnabled);
    Check(r.Fields.DashCooldownTicks == 0 && !r.Fields.FlightEnabled && r.Fields.FlightRemainingRatio == 0f);
    // 无装备时运动参数是原版基线值，而不是 0 或缺失。
    Check(r.Fields.NormalRunSpeedCap == 3f && r.Fields.SprintSpeedCap == 3f);
    Check(r.Fields.RunAcceleration == 0.08f && r.Fields.JumpLaunchSpeed == 5.01f);
    Check(r.Fields.JumpDurationTicks == 15 && !r.Fields.AutoJumpEnabled);
    Check(r.State == "jumps=none;available=False;dash=none;flight=none;run=normal;jump=base;auto_jump=False");
});
Test("extra jump enabled then available then consumed", () => {
    P().extraJumps[ExtraJump.CloudInABottle.Type].Enable();
    var r = source.Capture();
    Check(r.Valid && r.Fields.ExtraJumpEnabled && !r.Fields.ExtraJumpAvailable);
    Check(r.EnabledJumps == "cloud_in_a_bottle" && r.State.Contains("jumps=cloud_in_a_bottle;available=False"));
    P().extraJumps[ExtraJump.CloudInABottle.Type].Available = true;
    r = source.Capture();
    Check(r.Fields.ExtraJumpEnabled && r.Fields.ExtraJumpAvailable && r.State.Contains("available=True"));
    P().extraJumps[ExtraJump.CloudInABottle.Type].Start();
    r = source.Capture();
    Check(r.Fields.ExtraJumpEnabled && !r.Fields.ExtraJumpAvailable && r.State.Contains("available=False"));
});
Test("global blockExtraJumps suppresses availability and recovers", () => {
    P().extraJumps[ExtraJump.FartInAJar.Type].Enable();
    P().extraJumps[ExtraJump.FartInAJar.Type].Available = true;
    Check(source.Capture().Fields.ExtraJumpAvailable);
    P().blockExtraJumps = true;
    var r = source.Capture();
    Check(r.Valid && r.Fields.ExtraJumpEnabled && !r.Fields.ExtraJumpAvailable && r.BlockExtraJumps);
    P().blockExtraJumps = false;
    Check(source.Capture().Fields.ExtraJumpAvailable);
});
Test("unsupported extra jump is diagnosed but never counted", () => {
    P().extraJumps[ExtraJump.Flipper.Type].Enable();
    P().extraJumps[ExtraJump.Flipper.Type].Available = true;
    var r = source.Capture();
    Check(r.Valid && !r.Fields.ExtraJumpEnabled && !r.Fields.ExtraJumpAvailable);
    Check(r.EnabledJumps == "-" && r.UnsupportedSources == "flipper");
    P().extraJumps[ExtraJump.UnicornMount.Type].Enable();
    Check(source.Capture().UnsupportedSources == "flipper,unicorn_mount");
});
Test("dash ready, cooldown, dashing and recovery", () => {
    P().dashType = 1;
    var r = source.Capture();
    Check(r.Valid && r.Fields.DashEnabled && r.Fields.DashCooldownTicks == 0 && r.State.Contains("dash=ready"));
    P().dashDelay = 20;
    r = source.Capture();
    Check(r.Fields.DashEnabled && r.Fields.DashCooldownTicks == 20 && r.State.Contains("dash=cooldown"));
    for (int tick = 19; tick >= 0; tick--) {
        P().dashDelay = tick;
        Check(source.Capture().Fields.DashCooldownTicks == tick);
    }
    // 本机 DashMovement 用 -1 表示冲刺进行中，不是冷却，按核验语义映射为 0。
    P().dashDelay = -1;
    r = source.Capture();
    Check(r.Valid && r.Fields.DashEnabled && r.Fields.DashCooldownTicks == 0 && r.State.Contains("dash=dashing"));
});
Test("unsupported dash types and unverified negative cooldown fail closed", () => {
    foreach (int type in new[] { -1, 4, 6, 99 }) {
        P().dashType = type;
        Invalid("unsupported_dash_type");
    }
    P().dashType = 3; P().dashDelay = -2;
    Invalid("invalid_dash_delay");
    P().dashType = 0; P().dashDelay = 5;
    var r = source.Capture();
    Check(r.Valid && !r.Fields.DashEnabled && r.Fields.DashCooldownTicks == 0 && r.DashDelay == 5);
});
Test("wings full, partial, exhausted and recovered", () => {
    P().wingsLogic = 7; P().wings = 7; P().wingTimeMax = 180; P().wingTime = 180f;
    var r = source.Capture();
    Check(r.Valid && r.Fields.FlightEnabled && r.Fields.FlightRemainingRatio == 1f && r.State.Contains("flight=wings"));
    P().wingTime = 90f;
    Check(source.Capture().Fields.FlightRemainingRatio == 0.5f);
    P().wingTime = 0f;
    r = source.Capture();
    Check(r.Valid && r.Fields.FlightEnabled && r.Fields.FlightRemainingRatio == 0f && r.State.Contains("flight=wings_exhausted"));
    P().wingTime = 180f;
    Check(source.Capture().Fields.FlightRemainingRatio == 1f);
});
Test("invalid flight denominator is distinct from exhaustion", () => {
    P().wingsLogic = 7; P().wingTimeMax = 0; P().wingTime = 0f;
    Invalid("invalid_wing_time_max");
    P().wingTimeMax = -1;
    Invalid("invalid_wing_time_max");
    P().wingsLogic = 0; P().wingTimeMax = 0; P().wingTime = 0f;
    Check(source.Capture().Valid && !source.Capture().Fields.FlightEnabled);
});
Test("non finite and out of range wing resource is invalid", () => {
    P().wingsLogic = 7; P().wingTimeMax = 180;
    foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, 181f }) {
        P().wingTime = value;
        Invalid("invalid_wing_time");
    }
    P().wingTime = 180f;
    Check(source.Capture().Valid);
});
Test("unlimited flight is not mapped to limited wings", () => {
    P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 180f; P().empressBrooch = true;
    Invalid("unsupported_unlimited_flight");
    P().wingsLogic = 0; P().wingTimeMax = 0; P().wingTime = 0f;
    Check(source.Capture().Valid && !source.Capture().Fields.FlightEnabled);
});
Test("unequipped rocket resource never implies an ability", () => {
    var baseline = new MovementObservationFields(false, false, false, 0, false, 0f,
        3f, 3f, 0.08f, 5.01f, 15, false);
    Check(P().rocketBoots == 0 && P().rocketTimeMax == 7);
    // 新建玩家与刷新资源后的无装备玩家都不得误报。
    foreach (int remaining in new[] { 0, 7 }) {
        P().rocketTime = remaining;
        var r = source.Capture();
        Check(r.Valid && r.UnsupportedSources == "-" && r.Fields == baseline);
        Check(P().rocketTime == remaining && P().rocketTimeMax == 7);
    }
});
Test("functional rocket boots remain diagnosed even when exhausted", () => {
    var baseline = source.Capture().Fields;
    // 合成真实装备生效后的状态：本机 ApplyEquipFunctional(Item 128) 写入 rocketBoots=1。
    // 此处执行正式 Capture，不模拟或调用游戏的装备处理流程。
    P().rocketBoots = 1;
    foreach (int remaining in new[] { 7, 3, 0 }) {
        P().rocketTime = remaining;
        var r = source.Capture();
        Check(r.Valid && r.UnsupportedSources == "rocket_boots" && r.Fields == baseline);
        Check(P().rocketBoots == 1 && P().rocketTime == remaining && P().rocketTimeMax == 7);
    }
});
Test("unequipping rocket boots clears diagnosis with resource retained", () => {
    var baseline = source.Capture();
    P().rocketBoots = 1; P().rocketTime = 7;
    Check(source.Capture().UnsupportedSources == "rocket_boots");
    // 同一个玩家、同一个采集器：卸装后 ResetEffects 清除能力，资源上限仍为 7。
    P().rocketBoots = 0;
    foreach (int remaining in new[] { 7, 0, 7 }) {
        P().rocketTime = remaining;
        var r = source.Capture();
        Check(r.Valid && r.UnsupportedSources == "-" && r.Fields == baseline.Fields);
        Check(r.State == baseline.State && P().rocketTime == remaining && P().rocketTimeMax == 7);
    }
    P().rocketBoots = 1;
    Check(source.Capture().UnsupportedSources == "rocket_boots");
});
Test("rocket boots are diagnosed without corrupting wing fields", () => {
    P().rocketBoots = 1;
    var r = source.Capture();
    Check(r.Valid && !r.Fields.FlightEnabled && r.UnsupportedSources == "rocket_boots");
    P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 45f;
    r = source.Capture();
    Check(r.Valid && r.Fields.FlightEnabled && r.Fields.FlightRemainingRatio == 0.25f);
    Check(r.UnsupportedSources == "rocket_boots");
});
Test("death, ghost and missing player", () => {
    P().dashType = 1; P().wingsLogic = 7; P().wingTimeMax = 60; P().wingTime = 60f;
    Check(source.Capture().Valid);
    P().dead = true; Invalid("movement_player_not_alive");
    P().dead = false; P().ghost = true; Invalid("movement_player_not_alive");
    P().ghost = false; Check(source.Capture().Valid);
    Main.myPlayer = 3; Invalid("movement_player_missing");
    Main.myPlayer = -1; Invalid("movement_player_missing");
});
Test("unsupported player state and mod context", () => {
    P().gravDir = -1; Invalid("unsupported_player_state");
    P().gravDir = float.NaN; Invalid("unsupported_player_state");
    P().gravDir = 1; P().mount.Active = true; Invalid("unsupported_player_state");
    P().mount.Active = false; P().mount = null; Invalid("mount_state_unavailable");
    Reset(); ModLoader.Mods = new[] { new Mod(), new Mod { Name = "Other" } }; Invalid("unsupported_mod_context");
    Reset(); P().active = false; Invalid("movement_player_missing");
});
Test("extra jump state read failures", () => {
    P().extraJumps = Array.Empty<ExtraJumpState>();
    Invalid("extra_jump_state_unavailable");
    Reset(); P().extraJumps = new ExtraJumpState[5];
    Invalid("extra_jump_index_out_of_range");
    Reset(); ExtraJump.CloudInABottle = null;
    Invalid("extra_jump_catalog_unavailable");
});
Test("read failure clears the group then recovers", () => {
    P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 180f;
    Check(source.Capture().Fields.FlightEnabled);
    Main.player = null;
    var r = source.Capture();
    Check(!r.Valid && r.InvalidReason == "movement_read_failed:NullReferenceException" && r.Fields == default);
    Reset(); P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 180f;
    Check(source.Capture().Valid && source.Capture().Fields.FlightEnabled);
});
Test("one broken component isolates the whole six field group", () => {
    P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 90f;
    P().extraJumps[ExtraJump.CloudInABottle.Type].Enable();
    Check(source.Capture().Fields.FlightEnabled);
    P().dashType = 4;
    var r = source.Capture();
    Check(!r.Valid && r.Fields == default && r.Fields.FlightRemainingRatio == 0f && !r.Fields.ExtraJumpEnabled);
    // 原始值仍保留在诊断层，供日志定位，但不成为模型字段。
    Check(r.WingsLogic == 7 && r.WingTimeMax == 180 && r.WingTime == 90f);
    P().dashType = 0;
    Check(source.Capture().Fields.FlightEnabled);
});
Test("mapper rules are testable without game objects", () => {
    var b = new MovementObservationInput(true, false, false, 1f, false, true, false, false, false, 0, 0, 0, 0, 0f, false,
        3f, 3f, 0.08f, 5.01f, 15, false);
    Check(MovementObservationMapper.Map(b).Valid);
    var mapped = MovementObservationMapper.Map(b).Fields;
    Check(mapped == new MovementObservationFields(false, false, false, 0, false, 0f, 3f, 3f, 0.08f, 5.01f, 15, false));
    var jump = MovementObservationMapper.Map(b with { SupportedJumpEnabled = true, SupportedJumpAvailable = true });
    Check(jump.Fields.ExtraJumpEnabled && jump.Fields.ExtraJumpAvailable);
    Check(!MovementObservationMapper.Map(b with { SupportedJumpEnabled = true, SupportedJumpAvailable = true, BlockExtraJumps = true }).Fields.ExtraJumpAvailable);
    Check(!MovementObservationMapper.Map(b with { SupportedJumpAvailable = true }).Fields.ExtraJumpAvailable);
    Check(MovementObservationMapper.Map(b with { DashType = 2, DashDelay = 30 }).Fields.DashCooldownTicks == 30);
    Check(MovementObservationMapper.Map(b with { DashType = 2, DashDelay = -1 }).Fields.DashCooldownTicks == 0);
    var wings = MovementObservationMapper.Map(b with { WingsLogic = 3, WingTimeMax = 100, WingTime = 25f });
    Check(wings.Fields.FlightEnabled && wings.Fields.FlightRemainingRatio == 0.25f);
    Check(MovementObservationMapper.Map(b with { WingsLogic = 3, WingTimeMax = 100, WingTime = 0f }).Fields.FlightRemainingRatio == 0f);
    Check(MovementObservationMapper.Map(b with { WingTimeMax = 100, WingTime = 25f }).Fields.FlightRemainingRatio == 0f);
    foreach (var bad in new[] {
        b with { Present = false }, b with { Dead = true }, b with { GravityDirection = -1f },
        b with { Mounted = true }, b with { VanillaContext = false }, b with { DashType = 4 },
        b with { DashDelay = -5 }, b with { WingsLogic = -1 }, b with { WingsLogic = 1 },
        b with { WingsLogic = 1, WingTimeMax = 10, WingTime = float.NaN },
        b with { WingsLogic = 1, WingTimeMax = 10, WingTime = 11f },
        b with { WingsLogic = 1, WingTimeMax = 10, WingTime = 10f, UnlimitedFlight = true },
        b with { NormalRunSpeedCap = 0f }, b with { SprintSpeedCap = -1f },
        b with { RunAcceleration = float.NaN }, b with { RunAcceleration = -0.1f },
        b with { JumpLaunchSpeed = float.PositiveInfinity }, b with { JumpLaunchSpeed = -1f },
        b with { JumpDurationTicks = -1 } })
        Check(!MovementObservationMapper.Map(bad).Valid && MovementObservationMapper.Map(bad).Fields == default);
    // 参数无效与能力无效分别给出专门 reason，便于定位是读取失败还是不支持状态。
    Check(MovementObservationMapper.Map(b with { NormalRunSpeedCap = 0f }).InvalidReason == "invalid_run_parameters");
    Check(MovementObservationMapper.Map(b with { JumpDurationTicks = -1 }).InvalidReason == "invalid_jump_parameters");
    var input = b with { DashType = 1, DashDelay = 4, WingsLogic = 2, WingTimeMax = 8, WingTime = 2f };
    var copy = input;
    MovementObservationMapper.Map(in input);
    Check(input == copy);
});
Test("four basic boots raise only the sprint cap", () => {
    // 四种鞋在原版 ApplyEquipFunctional 中都会把 accRunSpeed 写为 6，且都不是冲刺饰品。
    foreach (string boot in new[] { "hermes", "flurry", "sailfish", "dunerider" }) {
        P().accRunSpeed = 6f;
        if (boot == "dunerider") P().desertBoots = true;
        var r = source.Capture();
        Check(r.Valid && r.Fields.NormalRunSpeedCap == 3f && r.Fields.SprintSpeedCap == 6f);
        Check(!r.Fields.DashEnabled && r.Fields.DashCooldownTicks == 0);
        Check(r.State.Contains("run=fast"));
    }
});
Test("dunerider sand boost uses effective values and restores", () => {
    P().desertBoots = true; P().runningOnSand = true;
    // Player.Update 在沙地上把 maxRunSpeed/accRunSpeed/runAcceleration 各乘 1.75。
    P().maxRunSpeed = 5.25f; P().accRunSpeed = 10.5f; P().runAcceleration = 0.14f;
    var r = source.Capture();
    Check(r.Valid && r.Fields.NormalRunSpeedCap == 5.25f && r.Fields.SprintSpeedCap == 10.5f);
    Check(r.Fields.RunAcceleration == 0.14f && r.State.Contains("run=fast_sand"));
    // 离开沙地后同一帧基线上限恢复，不保留沙地加成。
    P().runningOnSand = false;
    P().maxRunSpeed = 3f; P().accRunSpeed = 6f; P().runAcceleration = 0.08f;
    r = source.Capture();
    Check(r.Fields.NormalRunSpeedCap == 3f && r.Fields.SprintSpeedCap == 6f);
    Check(r.Fields.RunAcceleration == 0.08f && r.State.Contains("run=fast"));
    // 沙地但未穿沙丘行者靴：不出现 fast_sand。
    P().runningOnSand = true; P().desertBoots = false;
    Check(source.Capture().State.Contains("run=fast"));
});
Test("multiple boots do not stack", () => {
    // 同时装备两双快跑鞋时原版仍只写一次 accRunSpeed=6，采集只反映生效值。
    P().accRunSpeed = 6f;
    Check(source.Capture().Fields.SprintSpeedCap == 6f);
});
Test("boots and shield keep both mechanisms", () => {
    P().accRunSpeed = 6f; P().dashType = 2; P().dashDelay = 0;
    var r = source.Capture();
    Check(r.Valid && r.Fields.SprintSpeedCap == 6f && r.Fields.DashEnabled && r.Fields.DashCooldownTicks == 0);
    P().dashDelay = 30;
    r = source.Capture();
    Check(r.Fields.SprintSpeedCap == 6f && r.Fields.DashCooldownTicks == 30);
});
Test("shiny red balloon raises launch speed and duration", () => {
    P().jumpBoost = true; Player.jumpSpeed = 6.51f; Player.jumpHeight = 20;
    var r = source.Capture();
    Check(r.Valid && r.Fields.JumpLaunchSpeed == 6.51f && r.Fields.JumpDurationTicks == 20);
    Check(!r.Fields.AutoJumpEnabled && r.State.Contains("jump=balloon"));
    Check(r.JumpBoost && !r.FrogLegBoost);
});
Test("frog leg raises launch speed and enables auto jump", () => {
    // 原版青蛙腿：autoJump=true、jumpSpeedBoost+=1.6、extraFall+=10；frogLegJumpBoost 留给模组。
    P().autoJump = true; P().jumpSpeedBoost = 1.6f;
    Player.jumpSpeed = 6.61f;
    var r = source.Capture();
    Check(r.Valid && r.Fields.JumpLaunchSpeed == 6.61f && r.Fields.JumpDurationTicks == 15);
    Check(r.Fields.AutoJumpEnabled && r.State.Contains("jump=frog") && r.State.Contains("auto_jump=True"));
    Check(!r.JumpBoost && r.JumpSpeedBoost == 1.6f);
});
Test("extra jump and jump accessories combine without confusing semantics", () => {
    void Set(string scenario, bool cloud, bool balloon, bool frog) {
        Reset();
        if (cloud) { P().extraJumps[ExtraJump.CloudInABottle.Type].Enable(); P().extraJumps[ExtraJump.CloudInABottle.Type].Available = true; }
        P().jumpBoost = balloon; P().autoJump = frog;
        Player.jumpHeight = balloon ? 20 : 15;
        Player.jumpSpeed = 5.01f + (balloon ? 1.5f : 0f) + (frog ? 1.6f : 0f);
        var r = source.Capture();
        Check(r.Valid && r.Fields.ExtraJumpEnabled == cloud && r.Fields.ExtraJumpAvailable == cloud);
        Check(r.Fields.AutoJumpEnabled == frog && r.Fields.JumpDurationTicks == (balloon ? 20 : 15));
        Check(r.Fields.JumpLaunchSpeed == Player.jumpSpeed);
        if (cloud) Check(r.EnabledJumps == "cloud_in_a_bottle");
    }
    Set("none", false, false, false); Set("cloud", true, false, false);
    Set("balloon", false, true, false); Set("frog", false, false, true);
    Set("cloud+balloon", true, true, false); Set("cloud+frog", true, false, true);
    Set("balloon+frog", false, true, true);
    // 只增加跳跃高度/速度不等于增加额外跳跃次数。
    Reset(); P().jumpBoost = true; Player.jumpHeight = 20;
    var r = source.Capture();
    Check(!r.Fields.ExtraJumpEnabled && r.Fields.JumpDurationTicks == 20);
});
Test("fledgling wings flight resource and exhaustion", () => {
    P().wingsLogic = 1; P().wings = 1; P().wingTimeMax = 45; P().wingTime = 45f;
    var r = source.Capture();
    Check(r.Valid && r.Fields.FlightEnabled && r.Fields.FlightRemainingRatio == 1f);
    P().wingTime = 20f; Check(source.Capture().Fields.FlightRemainingRatio == 20f / 45f);
    P().wingTime = 0f;
    r = source.Capture();
    Check(r.Valid && r.Fields.FlightRemainingRatio == 0f && r.State.Contains("flight=wings_exhausted"));
    P().wingTime = 45f; Check(source.Capture().Fields.FlightRemainingRatio == 1f);
});
Test("invalid run and jump parameters clear the whole group", () => {
    P().accRunSpeed = 6f; P().jumpBoost = true; Player.jumpHeight = 20;
    Check(source.Capture().Valid);
    foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        P().maxRunSpeed = bad; Invalid("invalid_run_parameters"); P().maxRunSpeed = 3f;
        P().accRunSpeed = bad; Invalid("invalid_run_parameters"); P().accRunSpeed = 6f;
        P().runAcceleration = bad; Invalid("invalid_run_parameters"); P().runAcceleration = 0.08f;
        Player.jumpSpeed = bad; Invalid("invalid_jump_parameters"); Player.jumpSpeed = 5.01f;
    }
    P().maxRunSpeed = 0f; Invalid("invalid_run_parameters"); P().maxRunSpeed = 3f;
    P().runAcceleration = -0.1f; Invalid("invalid_run_parameters"); P().runAcceleration = 0.08f;
    Player.jumpHeight = -1; Invalid("invalid_jump_parameters"); Player.jumpHeight = 20;
    var recovered = source.Capture();
    Check(recovered.Valid && recovered.Fields.SprintSpeedCap == 6f && recovered.Fields.JumpDurationTicks == 20);
});
Test("equipment switches leave no stale parameters", () => {
    P().accRunSpeed = 6f; P().jumpBoost = true; Player.jumpSpeed = 6.51f; Player.jumpHeight = 20;
    Check(source.Capture().Fields.SprintSpeedCap == 6f);
    P().accRunSpeed = 3f; P().jumpBoost = false; Player.jumpSpeed = 5.01f; Player.jumpHeight = 15;
    var r = source.Capture();
    Check(r.Fields.SprintSpeedCap == 3f && r.Fields.JumpLaunchSpeed == 5.01f && r.Fields.JumpDurationTicks == 15);
    Check(r.State.Contains("run=normal") && r.State.Contains("jump=base"));
});
Test("system publishes movement in the shared snapshot", () => {
    P().dashType = 2; P().dashDelay = 10;
    P().extraJumps[ExtraJump.BlizzardInABottle.Type].Enable();
    P().extraJumps[ExtraJump.BlizzardInABottle.Type].Available = true;
    P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 135f;
    var system = new PlayerObservationSystem();
    system.OnWorldLoad();
    system.PostUpdateEverything();
    var sample = system.Latest.Value;
    Check(sample.Movement.Valid && sample.SampleSequence == 1 && sample.WorldSessionId > 0);
    Check(sample.Movement.Fields.ExtraJumpEnabled && sample.Movement.Fields.ExtraJumpAvailable);
    Check(sample.Movement.Fields.DashCooldownTicks == 10 && sample.Movement.Fields.FlightRemainingRatio == 0.75f);
    P().dead = true;
    system.PostUpdateEverything();
    Check(!system.Latest.Value.Movement.Valid && system.Latest.Value.Movement.Fields == default);
    Check(system.Latest.Value.SampleSequence == 2);
    P().dead = false;
    Main.gamePaused = true;
    system.PostUpdateEverything();
    Check(system.Latest == null);
    Main.gamePaused = false;
    Main.netMode = 1;
    system.PostUpdateEverything();
    Check(system.Latest == null);
    Main.netMode = 0;
    system.OnWorldUnload();
    Check(system.Latest == null);
    var previousSession = sample.WorldSessionId;
    system.OnWorldLoad();
    system.PostUpdateEverything();
    Check(system.Latest.Value.WorldSessionId == previousSession + 1 && system.Latest.Value.SampleSequence == 1);
    system.Unload();
    Check(system.Latest == null);
});
Test("shared logging throttle reacts to movement reason and state", () => {
    var stream = new PlayerObservationStream();
    stream.EnterWorld();
    bool Publish() => stream.Publish(default, 0, true, movement: source.Capture());
    Check(Publish());
    for (int i = 2; i < 60; i++) Check(!Publish());
    Check(Publish());
    Check(!Publish());
    P().dashType = 1;
    Check(Publish());
    Check(!Publish());
    P().dashDelay = 20;
    Check(Publish());
    Check(!Publish());
    P().extraJumps[ExtraJump.CloudInABottle.Type].Enable();
    Check(Publish());
    Check(!Publish());
    P().dead = true;
    Check(Publish());
    Check(!Publish());
    P().dead = false;
    Check(Publish());
    P().accRunSpeed = 6f;
    Check(Publish());          // 穿上快跑鞋：run=fast 变化立即记录
    Check(!Publish());         // 参数未再变化不再刷屏
    P().maxRunSpeed = 5.25f; P().accRunSpeed = 10.5f; P().desertBoots = true; P().runningOnSand = true;
    Check(Publish());          // 沙地加成切换立即记录
    Check(!Publish());
    P().jumpBoost = true; Player.jumpSpeed = 6.51f; Player.jumpHeight = 20;
    Check(Publish());
});
Test("capture is read-only and repeatable", () => {
    P().dashType = 1; P().dashDelay = 7; P().wingsLogic = 7; P().wings = 7;
    P().wingTimeMax = 180; P().wingTime = 90f; P().rocketBoots = 0;
    P().extraJumps[ExtraJump.CloudInABottle.Type].Enable();
    P().extraJumps[ExtraJump.CloudInABottle.Type].Available = true;
    P().accRunSpeed = 6f; P().jumpBoost = true; P().autoJump = true;
    Player.jumpSpeed = 6.51f; Player.jumpHeight = 20;
    var player = P();
    var first = source.Capture();
    var second = source.Capture();
    Check(first == second);
    Check(player.dashType == 1 && player.dashDelay == 7 && player.wingTime == 90f && player.wingTimeMax == 180);
    Check(!player.blockExtraJumps && !player.dead && player.gravDir == 1f);
    Check(player.extraJumps[ExtraJump.CloudInABottle.Type].Enabled);
    Check(player.extraJumps[ExtraJump.CloudInABottle.Type].Available);
    Check(!player.extraJumps[ExtraJump.CloudInABottle.Type].Active);
    // 采集不修改运动参数、静态跳跃参数或饰品状态标志。
    Check(player.maxRunSpeed == 3f && player.accRunSpeed == 6f && player.runAcceleration == 0.08f);
    Check(player.autoJump && player.jumpBoost && !player.desertBoots && !player.runningOnSand);
    Check(Player.jumpSpeed == 6.51f && Player.jumpHeight == 20);
});
// 初步只读/性能检查：仅统计合成替身下的采集开销，用于发现明显退化，不代表游戏内性能。
Reset();
P().dashType = 2; P().extraJumps[ExtraJump.CloudInABottle.Type].Enable();
P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 120f; P().accRunSpeed = 6f;
const int iterations = 20000;
var stopwatch = System.Diagnostics.Stopwatch.StartNew();
for (int i = 0; i < iterations; i++) source.Capture();
stopwatch.Stop();
Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
    $"capture overhead (stub): {stopwatch.Elapsed.TotalMilliseconds / iterations:F4} ms/call over {iterations} calls; synthetic, not an engine measurement."));
// ---- P03-T04 §4.2 V2 movement facts（纯映射器 + 真实 source 附加） ----
MovementObservationInput V2Input() => new(true, false, false, 1f, false, true, false, false, false, 0, 0,
    0, 0, 0f, false, 3f, 3f, 0.08f, 5.01f, 15, false);
Test("v2 mapper baseline is fully known finite and repeats equal", () => {
    var b = V2Input();
    var v2 = MovementObservationMapper.MapV2(b);
    Check(v2.ReadOk && v2.SupportStatus == MovementV2Facts.SupportKnown);
    Check(v2.ValueKnown.Length == MovementV2Facts.ValueCount && v2.Values.Length == MovementV2Facts.ValueCount);
    Check(v2.ValueKnown.All(x => x) && v2.Values.All(float.IsFinite));
    Check(v2.Values[0] == 0f && v2.Values[4] == 0f && v2.Values[6] == 3f && v2.Values[7] == 3f);
    Check(v2.Values[8] == 0.08f && v2.Values[9] == 5.01f && v2.Values[10] == 15f && v2.Values[11] == 0f);
    Check(v2.ReasonCodes.Length == 0 && v2.UnsupportedSources.Length == 0);
    var first = MovementObservationMapper.MapV2(b);
    var second = MovementObservationMapper.MapV2(b);
    Check(first == second && first.GetHashCode() == second.GetHashCode());
    var copy = b;
    MovementObservationMapper.MapV2(b);
    // 纯映射器不得修改输入。
    Check(b == copy);
});
Test("v2 unsupported dash masks only dash fields", () => {
    var v2 = MovementObservationMapper.MapV2(V2Input() with { DashType = 4 });
    Check(v2.ReadOk && v2.SupportStatus == MovementV2Facts.SupportPartial);
    Check(!v2.ValueKnown[2] && !v2.ValueKnown[3] && v2.Values[2] == 0f && v2.Values[3] == 0f);
    Check(v2.ValueKnown[0] && v2.ValueKnown[4] && v2.ValueKnown[6] && v2.ValueKnown[11]);
    Check(v2.ReasonCodes.Contains("unsupported_dash_type"));
    var dashing = MovementObservationMapper.MapV2(V2Input() with { DashType = 1, DashDelay = -1 });
    Check(dashing.ValueKnown[2] && dashing.Values[2] == 1f && dashing.ValueKnown[3] && dashing.Values[3] == 0f);
    var cooldown = MovementObservationMapper.MapV2(V2Input() with { DashType = 2, DashDelay = 10 });
    Check(cooldown.Values[3] == 10f);
});
Test("v2 unlimited flight and invalid denominators mask ratio only", () => {
    var unlimited = MovementObservationMapper.MapV2(V2Input() with { WingsLogic = 7, WingTimeMax = 180, WingTime = 180f, UnlimitedFlight = true });
    Check(unlimited.ReadOk && !unlimited.ValueKnown[5] && unlimited.Values[5] == 0f);
    Check(unlimited.ValueKnown[4] && unlimited.Values[4] == 1f);
    Check(unlimited.ReasonCodes.Contains("unsupported_unlimited_flight"));
    var zero = MovementObservationMapper.MapV2(V2Input() with { WingsLogic = 7, WingTimeMax = 0 });
    Check(zero.ValueKnown[4] && !zero.ValueKnown[5] && zero.ReasonCodes.Contains("invalid_wing_time_max"));
    var nonFinite = MovementObservationMapper.MapV2(V2Input() with { WingsLogic = 7, WingTimeMax = 180, WingTime = float.NaN });
    Check(!nonFinite.ValueKnown[5] && nonFinite.ValueKnown[4] && nonFinite.ReasonCodes.Contains("invalid_wing_time"));
    var partial = MovementObservationMapper.MapV2(V2Input() with { WingsLogic = 7, WingTimeMax = 180, WingTime = 135f });
    Check(partial.ValueKnown[5] && partial.Values[5] == 0.75f && partial.SupportStatus == MovementV2Facts.SupportKnown);
});
Test("v2 invalid run and jump readings mask only affected fields", () => {
    var run = MovementObservationMapper.MapV2(V2Input() with { NormalRunSpeedCap = 0f });
    Check(run.ReadOk && !run.ValueKnown[6] && run.ValueKnown[7] && run.ValueKnown[8]);
    Check(run.ReasonCodes.Count(x => x == "invalid_run_parameters") == 1);
    Check(run.SupportStatus == MovementV2Facts.SupportPartial && run.Values[6] == 0f);
    var accel = MovementObservationMapper.MapV2(V2Input() with { RunAcceleration = float.NaN });
    Check(!accel.ValueKnown[8] && accel.ValueKnown[6] && accel.ValueKnown[7] && accel.Values[8] == 0f);
    var jump = MovementObservationMapper.MapV2(V2Input() with { JumpLaunchSpeed = float.PositiveInfinity, JumpDurationTicks = -1 });
    Check(!jump.ValueKnown[9] && !jump.ValueKnown[10] && jump.Values[9] == 0f && jump.Values[10] == 0f);
    Check(jump.ReasonCodes.Count(x => x == "invalid_jump_parameters") == 1);
    Check(jump.Values.All(float.IsFinite));
});
Test("v2 unreadable extra jumps mask exactly two fields", () => {
    var v2 = MovementObservationMapper.MapV2(V2Input() with { ExtraJumpStateReadable = false, SupportedJumpEnabled = true });
    Check(v2.ReadOk && !v2.ValueKnown[0] && !v2.ValueKnown[1] && v2.ValueKnown[11]);
    Check(v2.Values[0] == 0f && v2.Values[1] == 0f);
    Check(v2.ReasonCodes.Contains("extra_jump_state_unavailable"));
});
Test("v2 absent player is an explicit read failure", () => {
    var v2 = MovementObservationMapper.MapV2(V2Input() with { Present = false });
    Check(!v2.ReadOk && v2.SupportStatus == MovementV2Facts.SupportUnknown);
    Check(v2.ValueKnown.Length == 12 && v2.Values.Length == 12 && v2.Values.All(value => value == 0f));
    Check(v2.ReasonCodes.Contains("movement_player_missing"));
    Check(!MovementObservationMapper.MapV2(V2Input() with { Present = false }).ValueKnown.Any(x => x));
});
Test("v2 source shares capture implementation and keeps v1 fields", () => {
    P().dashType = 2; P().dashDelay = 10;
    P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 135f;
    P().extraJumps[ExtraJump.BlizzardInABottle.Type].Enable();
    P().extraJumps[ExtraJump.BlizzardInABottle.Type].Available = true;
    var withRaw = source.Capture(out var raw);
    var plain = source.Capture();
    Check(withRaw == plain);
    Check(raw.Present && raw.ExtraJumpStateReadable && raw.DashType == 2 && raw.DashDelay == 10);
    Check(raw.WingsLogic == 7 && raw.WingTimeMax == 180 && raw.WingTime == 135f);
    Check(raw.SupportedJumpEnabled && raw.SupportedJumpAvailable);
    Check(plain.Valid && plain.Fields.DashCooldownTicks == 10 && plain.Fields.FlightRemainingRatio == 0.75f);
    Check(plain.V2.ReadOk && plain.V2.SupportStatus == MovementV2Facts.SupportKnown);
    Check(plain.V2.Values[2] == 1f && plain.V2.Values[3] == 10f && plain.V2.Values[5] == 0.75f);
    Check(plain.V2.UnsupportedSources.Length == 0);
});
Test("v2 source diagnoses unsupported sources as partial facts", () => {
    P().extraJumps[ExtraJump.Flipper.Type].Enable();
    P().rocketBoots = 1;
    var r = source.Capture(out _);
    Check(r.Valid && r.UnsupportedSources == "flipper,rocket_boots");
    Check(r.V2.ReadOk && r.V2.SupportStatus == MovementV2Facts.SupportPartial);
    Check(r.V2.UnsupportedSources.SequenceEqual(new[] { "flipper", "rocket_boots" }));
    Check(r.V2.ValueKnown.All(x => x));
});
Test("v2 source keeps v1 failure reasons while facts stay per-field", () => {
    P().dashType = 4;
    var dash = source.Capture(out var dashRaw);
    Check(!dash.Valid && dash.InvalidReason == "unsupported_dash_type" && dash.Fields == default && dash.State == "invalid");
    Check(dashRaw.DashType == 4 && dash.V2.ReadOk && dash.V2.SupportStatus == MovementV2Facts.SupportPartial);
    Check(!dash.V2.ValueKnown[2] && !dash.V2.ValueKnown[3] && dash.V2.ReasonCodes.Contains("unsupported_dash_type"));
    Reset();
    P().wingsLogic = 7; P().wingTimeMax = 180; P().wingTime = 180f; P().empressBrooch = true;
    var flight = source.Capture(out _);
    Check(!flight.Valid && flight.InvalidReason == "unsupported_unlimited_flight");
    Check(flight.V2.ReadOk && !flight.V2.ValueKnown[5] && flight.V2.ValueKnown[4]);
    Check(flight.V2.ReasonCodes.Contains("unsupported_unlimited_flight"));
    Reset();
    P().maxRunSpeed = float.NaN;
    var run = source.Capture(out _);
    Check(!run.Valid && run.InvalidReason == "invalid_run_parameters");
    Check(run.V2.ReadOk && !run.V2.ValueKnown[6] && run.V2.ValueKnown[7] && run.V2.ValueKnown[8]);
    Reset();
    P().dead = true;
    var dead = source.Capture(out var deadRaw);
    Check(!dead.Valid && dead.InvalidReason == "movement_player_not_alive" && deadRaw.Present && deadRaw.Dead);
    // V2 是容错视图：死亡不使整组 unknown，V1 仍 fail closed。
    Check(dead.V2.ReadOk && dead.V2.ValueKnown.All(x => x));
});
Test("v2 movement facts feed quality classifier field masks", () => {
    var input = V2Input();
    var player = PlayerObservationMapper.Map(new PlayerObservationInput(true, 0, 0, 100, 100, false, 1, 1, 100, 100));
    var known = MovementObservationMapper.Map(input) with { V2 = MovementObservationMapper.MapV2(input) };
    var knownQuality = ObservationQualityClassifier.Classify(new PlayerObservationSample(1, 1, 0, player, Movement: known));
    Check(knownQuality.Groups[ObservationQualityGroups.Movement].ReadStatus == ObservationReadStatus.Ok);
    Check(knownQuality.Groups[ObservationQualityGroups.Movement].SupportStatus == ObservationSupportStatus.Known);
    Check(knownQuality.Movement.ReadOk && knownQuality.Movement.FieldKnown.All(x => x));
    var partial = MovementObservationMapper.Map(input) with { V2 = MovementObservationMapper.MapV2(input with { NormalRunSpeedCap = 0f }) };
    var partialQuality = ObservationQualityClassifier.Classify(new PlayerObservationSample(1, 1, 0, player, Movement: partial));
    Check(partialQuality.Groups[ObservationQualityGroups.Movement].SupportStatus == ObservationSupportStatus.Partial);
    Check(!partialQuality.Movement.FieldKnown[6] && partialQuality.Movement.FieldKnown[7]);
    Check(partialQuality.Movement.ReasonCodes.Contains("invalid_run_parameters"));
    var absent = MovementObservationMapper.Map(input) with { V2 = MovementV2Facts.Unavailable("movement_player_missing") };
    var absentQuality = ObservationQualityClassifier.Classify(new PlayerObservationSample(1, 1, 0, player, Movement: absent));
    Check(absentQuality.Groups[ObservationQualityGroups.Movement].ReadStatus == ObservationReadStatus.Error);
    Check(!absentQuality.Movement.ReadOk);
});
Test("v4 five accessory capabilities combine without losing observations", () => {
    P().accRunSpeed=6f; P().jumpBoost=true; P().autoJump=true; P().dashType=2; P().dashDelay=0;
    Player.jumpSpeed=8.11f; Player.jumpHeight=20;
    P().extraJumps[ExtraJump.SandstormInABottle.Type].Enable();
    var r=source.Capture();
    Check(r.Valid && r.Fields.SprintSpeedCap>r.Fields.NormalRunSpeedCap && r.Fields.AutoJumpEnabled &&
        r.Fields.DashEnabled && r.Fields.ExtraJumpEnabled && r.EnabledJumps.Contains("sandstorm_in_a_bottle") &&
        r.State.Contains("jump=balloon+frog") && r.UnsupportedSources=="-");
});
Console.WriteLine($"{passed}/{passed} movement observation tests passed (synthetic game stubs, not in-game validation).");
