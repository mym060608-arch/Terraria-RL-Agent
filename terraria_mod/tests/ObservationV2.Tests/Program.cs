using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Terraria;
using Terraria.ID;
using TerrariaRLBridge.Observation;

int passed = 0;
void Check(bool ok, string why = "") { if (!ok) throw new Exception("assertion: " + why); }
void Test(string name, Action action) { action(); passed++; Console.WriteLine("PASS " + name); }
void Near(float actual, float expected, string why = "") =>
    Check(Math.Abs(actual - expected) <= 0.000001f, (why.Length == 0 ? "" : why + ": ") + actual + " != " + expected);

// ---------------- synthetic fixtures (pure data, no game APIs except Buff source test) ----------------

WeaponV2Facts ValidWeapon(int category = WeaponV2Mapper.CategoryRangedGun,
    int mode = WeaponV2Mapper.AttackProjectile, int ammo = WeaponV2Mapper.AmmoAvailable, bool present = true)
{
    var known = new bool[10];
    var values = new float[10] { 20f, 20f, 3f, 4f, 12f, 2.5f, 8f, 600f, 0.15f, 8f };
    for (int i = 0; i < known.Length; i++) known[i] = true;
    return new WeaponV2Facts
    {
        ReadOk = true, MeasurementValid = true, MeasurementReasonCodes = Array.Empty<string>(),
        ProfileDifferences = Array.Empty<ProfileDifference>(), ProfileMatches = true, Present = present,
        Category = category, AttackMode = mode, AmmoStatus = ammo, SupportStatus = 0,
        ValueKnown = known, Values = values
    };
}

MovementV2Facts ValidMovement()
{
    var known = new bool[12];
    var values = new float[12] { 1f, 1f, 0f, 0f, 1f, 0.5f, 3f, 6f, 0.1f, 8f, 10f, 0f };
    for (int i = 0; i < known.Length; i++) known[i] = true;
    return new MovementV2Facts
    {
        ReadOk = true, SupportStatus = 0, ValueKnown = known, Values = values,
        UnsupportedSources = Array.Empty<string>(), ReasonCodes = Array.Empty<string>()
    };
}

MovementObservationResult MovementFixture(MovementV2Facts? facts = null) =>
    default(MovementObservationResult) with
    {
        Fields = new MovementObservationFields(true, true, false, 0, false, 0f, 3f, 6f, 0.1f, 8f, 10, false),
        Valid = true,
        InvalidReason = "",
        V2 = facts ?? ValidMovement(),
        EnabledJumps = "cloud_in_a_bottle"
    };

HookV2Facts ValidHook()
{
    var known = new bool[6];
    for (int i = 0; i < known.Length; i++) known[i] = true;
    return new HookV2Facts
    {
        ReadOk = true, SupportStatus = 0, Equipped = true, ValueKnown = known,
        Values = new float[6] { 1f, 1f, 0f, 0f, 5f, -3f }, ReasonCodes = Array.Empty<string>()
    };
}

HookObservationResult HookFixture(HookV2Facts? facts = null) =>
    new(new HookObservationFields(true, false, false, false, 0f, 0f), true, "", "idle", 84, 0, 0, -1, -1)
    { V2 = facts ?? ValidHook() };

TerrainObservationFields KnownTerrainFields()
{
    var fields = new TerrainObservationFields();
    for (int r = 0; r < 17; r++)
        for (int c = 0; c < 17; c++)
            fields.terrain_known[r, c] = true;
    fields.terrain_solid[5, 8] = true;
    fields.terrain_platform[3, 5] = true;
    fields.terrain_liquid[0, 2, 2] = 0.5f;
    fields.terrain_liquid[1, 4, 4] = 1f;
    fields.terrain_center_offset[0] = 1.5f;
    fields.terrain_center_offset[1] = -2f;
    for (int c = 0; c < 17; c++)
    {
        fields.terrain_support_found[c] = true;
        fields.terrain_support_known[c] = true;
        fields.terrain_support_drop[c] = c * 16f;
    }
    return fields;
}

TerrainObservationResult KnownTerrain() => new(KnownTerrainFields(), true, "", 10, 10)
{
    CellStatus = new TerrainCellStatus[17, 17] // Known = 0 为默认值
};

EnvironmentObservationFields KnownEnvironmentFields()
{
    var fields = new EnvironmentObservationFields();
    for (int r = 0; r < 17; r++)
        for (int c = 0; c < 17; c++)
            fields.environment_hazard_known[r, c] = true;
    fields.environment_breath_ratio = 0.5f;
    return fields;
}

EnvironmentObservationResult KnownEnvironment() => new(KnownEnvironmentFields(), true, "", 10, 9, 100f, 200f)
{
    CellStatus = new EnvironmentCellStatus[17, 17]
};

ProjectileObservationV2 V2Projectiles(int slots, int unsupported = 0, bool readOk = true, bool overflow = false)
{
    var items = new HazardSlot[slots];
    for (int i = 0; i < slots; i++)
        items[i] = new HazardSlot(174, i, false, 100d, 160d, 160d, 16f + i, -20f, 1f, 0f, 8f, 8f, 1f, 0f);
    return new ProjectileObservationV2(items, unsupported, readOk, overflow);
}

ProjectileObservationResult ProjectileFixture(int slots = 1, int unsupported = 0, bool readOk = true, bool overflow = false) =>
    new("", V2Projectiles(slots, unsupported, readOk, overflow));

BuffObservationResult BuffFixture(bool unknownEffect = false, int count = 1, int minRemaining = 120,
    float moveSpeed = 1.25f, float defense = 8f, float lifeMax = 120f, float endurance = 0.1f)
{
    var active = new bool[6];
    var known = new bool[6];
    if (count > 0) { active[0] = true; known[0] = true; }
    for (int k = 1; k < 6; k++) known[k] = !unknownEffect;
    return new(new BuffObservationFields(count, minRemaining, moveSpeed, defense, lifeMax, endurance, active, known, unknownEffect),
        true, "", Array.Empty<string>(), "fixture");
}

PlayerObservationSample Fixture() => new(1, 1, 100,
    PlayerObservationMapper.Map(new PlayerObservationInput(true, 16f, -64f, 75, 100, false, -1, 1f, 160f, 160f)),
    new TargetObservationResult(new TargetObservation(false, 0f, 0f, 0f, 0f, 0f), true, "", null),
    new AimWeaponResult(new AimObservation(1f, 0f, true, ""), new WeaponObservation(60, 240, true, ""), default,
        "synthetic-musket", true) { V2 = ValidWeapon() },
    HookFixture(),
    MovementFixture(),
    KnownTerrain(),
    KnownEnvironment(),
    ProjectileFixture(),
    new ObservationSampleContext(true, true, true),
    BuffFixture(),
    null);

ObservationV2Snapshot Vector(PlayerObservationSample sample) => ObservationV2Assembler.Assemble(sample);
ObservationQualityFacts Q(PlayerObservationSample sample) => ObservationQualityClassifier.Classify(sample);

void CheckGroupFlag(ObservationV2Snapshot snapshot, string name, ObservationReadStatus read,
    ObservationSupportStatus support, bool present)
{
    int group = -1;
    for (int i = 0; i < ObservationQualityGroups.Count; i++)
        if (ObservationQualityGroups.Names[i] == name) group = i;
    Check(group >= 0, "group name " + name);
    int b = group * 7;
    if (read == ObservationReadStatus.Ok) Near(snapshot[b], 1f, name + " read_ok");
    if (read == ObservationReadStatus.Missing) Near(snapshot[b + 1], 1f, name + " read_missing");
    if (read == ObservationReadStatus.Error) Near(snapshot[b + 2], 1f, name + " read_error");
    if (support == ObservationSupportStatus.Known) Near(snapshot[b + 3], 1f, name + " support_known");
    if (support == ObservationSupportStatus.Partial) Near(snapshot[b + 4], 1f, name + " support_partial");
    if (support == ObservationSupportStatus.Unknown) Near(snapshot[b + 5], 1f, name + " support_unknown");
    Near(snapshot[b + 6], present ? 1f : 0f, name + " present");
}

void CheckQualityFlagsMirror(PlayerObservationSample sample)
{
    var v = Vector(sample);
    var q = Q(sample);
    Check(q.Groups.Count == ObservationQualityGroups.Count);
    for (int g = 0; g < ObservationQualityGroups.Count; g++)
    {
        var facts = q.Groups[g];
        int b = g * 7;
        Near(v[b + 0], facts.ReadStatus == ObservationReadStatus.Ok ? 1f : 0f, "read_ok " + g);
        Near(v[b + 1], facts.ReadStatus == ObservationReadStatus.Missing ? 1f : 0f, "read_missing " + g);
        Near(v[b + 2], facts.ReadStatus == ObservationReadStatus.Error ? 1f : 0f, "read_error " + g);
        Near(v[b + 3], facts.SupportStatus == ObservationSupportStatus.Known ? 1f : 0f, "support_known " + g);
        Near(v[b + 4], facts.SupportStatus == ObservationSupportStatus.Partial ? 1f : 0f, "support_partial " + g);
        Near(v[b + 5], facts.SupportStatus == ObservationSupportStatus.Unknown ? 1f : 0f, "support_unknown " + g);
        Near(v[b + 6], facts.Present ? 1f : 0f, "present " + g);
        Check(v[b] + v[b + 1] + v[b + 2] == 1f, "read flags exactly one " + g);
        Check(v[b + 3] + v[b + 4] + v[b + 5] == 1f, "support flags exactly one " + g);
    }
}

string QualityJson(ObservationQualityFacts quality)
{
    using var stream = new MemoryStream();
    using (var writer = new Utf8JsonWriter(stream)) ObservationQualityJson.WriteQuality(writer, quality);
    return Encoding.UTF8.GetString(stream.ToArray());
}

// ---------------- independent layout tables (written from layout-v2.json, not from C# constants) ----------------
string[] fieldNames =
    ("quality_flags player_values player_masks target_values target_masks aim_values aim_masks " +
     "weapon_onehot weapon_values weapon_ammo weapon_masks buff_values hook_values hook_masks " +
     "movement_values movement_masks terrain_solid terrain_platform terrain_liquid terrain_geometry_known " +
     "terrain_geometry_error terrain_center_offset terrain_center_offset_mask terrain_support_drop " +
     "terrain_support_found terrain_support_known environment_hazard environment_hazard_known " +
     "environment_hazard_error environment_breath_ratio environment_breath_mask projectile_slots " +
     "projectile_slots_present projectile_overflow projectile_coverage_complete projectile_hazard_unknown").Split();
int[] fieldOffsets =
{
    0, 70, 76, 82, 87, 92, 94, 96, 107, 117, 121, 131, 156, 162, 168, 180, 192, 481, 770, 1926,
    2215, 2504, 2506, 2508, 2525, 2542, 2559, 2848, 3137, 3426, 3427, 3428, 3476, 3484, 3485, 3486
};
int[] fieldLengths =
{
    70, 6, 6, 5, 5, 2, 2, 11, 10, 4, 10, 25, 6, 6, 12, 12, 289, 289, 1156, 289,
    289, 2, 2, 17, 17, 17, 289, 289, 289, 1, 1, 48, 8, 1, 1, 1
};
(int Offset, int Length)[] maskRanges =
{
    (0, 70), (76, 6), (87, 5), (94, 2), (96, 11), (117, 4), (121, 10),
    (132, 1), (133, 1), (134, 1), (135, 1), (136, 1), (137, 1), (138, 1), (139, 1),
    (140, 1), (141, 1), (142, 1), (143, 1), (144, 1), (145, 1), (147, 1), (149, 1),
    (151, 1), (153, 1), (155, 1), (162, 6), (180, 12), (192, 289), (481, 289),
    (1926, 289), (2215, 289), (2506, 2), (2525, 17), (2542, 17), (2559, 289),
    (2848, 289), (3137, 289), (3427, 1), (3476, 8), (3484, 1), (3485, 1), (3486, 1)
};

// ---------------- tests ----------------

Test("36 coarse fields names offsets lengths match independent layout-v2 table", () =>
{
    Check(ObservationV2Assembler.Fields.Count == 36, "field count");
    Check(fieldNames.Length == 36);
    int position = 0;
    for (int i = 0; i < 36; i++)
    {
        var field = ObservationV2Assembler.Fields[i];
        Check(field.Name == fieldNames[i], "name " + i + " " + field.Name);
        Check(field.Offset == fieldOffsets[i], "offset " + i);
        Check(field.Length == fieldLengths[i], "length " + i);
        Check(field.Offset == position, "contiguous " + i);
        position += field.Length;
    }
    Check(position == ObservationV2Assembler.Dimension, "sum of lengths");
    Check(ObservationV2Assembler.Dimension == 3487);
    Check(ObservationV2Assembler.SchemaVersion == "observation-v2-1");
    Check(Vector(Fixture()).Dimension == 3487);
    Check(ObservationV2Assembler.Groups.Count == 10 && ObservationV2Assembler.Groups[9] == "projectiles");
});

Test("quality_flags block mirrors classifier group facts", () =>
{
    CheckQualityFlagsMirror(Fixture());
    CheckQualityFlagsMirror(default(PlayerObservationSample));
    CheckQualityFlagsMirror(Fixture() with { Player = PlayerObservationMapper.Invalid("player_missing_or_inactive") });
    CheckQualityFlagsMirror(Fixture() with { Player = PlayerObservationMapper.Invalid("player_read_failed:Test") });
    CheckQualityFlagsMirror(Fixture() with { Terrain = null, Environment = null, Projectiles = null, Buff = default });
    CheckQualityFlagsMirror(Fixture() with { AimWeapon = Fixture().AimWeapon with { V2 = WeaponV2Facts.Unavailable(new[] { "weapon_read_failed" }) } });
    CheckQualityFlagsMirror(Fixture() with { Movement = MovementObservationMapper.Invalid("movement_player_missing") });
    var stamped = Fixture();
    var quality = Q(stamped) with { FingerprintValue = "equipment-v1:0123456789ABCDEF" };
    CheckQualityFlagsMirror(stamped with { Quality = quality });
    var v = Vector(stamped with { Quality = quality });
    Check(v.Metadata.Quality.FingerprintValue == "equipment-v1:0123456789ABCDEF");
    Check(v.Metadata.Quality.FingerprintVersion == "equipment-v1");
});

Test("all declared binary mask ranges contain only 0 or 1", () =>
{
    void CheckMasks(PlayerObservationSample sample)
    {
        var v = Vector(sample);
        var all = v.CopyVector();
        foreach (var (offset, length) in maskRanges)
            for (int i = 0; i < length; i++)
                Check(all[offset + i] == 0f || all[offset + i] == 1f,
                    $"mask value offset={offset} i={i} value={all[offset + i]}");
        foreach (float value in all) Check(float.IsFinite(value), "finite");
        // Python decode_v2_snapshot 的严格互斥校验：known 与 error 不能同时为 1。
        for (int i = 0; i < 289; i++)
        {
            Check(!(all[1926 + i] == 1f && all[2215 + i] == 1f), "terrain known/error exclusive " + i);
            Check(!(all[2848 + i] == 1f && all[3137 + i] == 1f), "environment known/error exclusive " + i);
        }
        // Python 严格 one-hot：6 类 + 5 模式与 4 弹药各段恰好一个 1。
        float category = 0f, mode = 0f, ammo = 0f;
        for (int i = 0; i < 6; i++) category += all[96 + i];
        for (int i = 0; i < 5; i++) mode += all[96 + 6 + i];
        for (int i = 0; i < 4; i++) ammo += all[117 + i];
        Check(category == 1f, "category exactly one hot");
        Check(mode == 1f, "mode exactly one hot");
        Check(ammo == 1f, "ammo exactly one hot");
    }
    CheckMasks(Fixture());
    CheckMasks(default(PlayerObservationSample));
    CheckMasks(Fixture() with { Terrain = null, Environment = null, Projectiles = null, Buff = default });
    var unknown = Fixture();
    var fields = KnownTerrainFields();
    var grid = new TerrainCellStatus[17, 17];
    grid[0, 0] = TerrainCellStatus.Unknown;
    grid[0, 1] = TerrainCellStatus.Error;
    fields.terrain_known[0, 0] = false;
    fields.terrain_known[0, 1] = false;
    CheckMasks(unknown with
    {
        Terrain = new TerrainObservationResult(fields, false, "terrain_cell_unknown", 10, 10)
        { CellStatus = grid }
    });
});

Test("optional groups null or default never throw and never claim safe values", () =>
{
    var s = Fixture() with
    {
        Terrain = null,
        Environment = null,
        Projectiles = null,
        Buff = default,
        AimWeapon = Fixture().AimWeapon with { V2 = default },
        Hook = Fixture().Hook with { V2 = default },
        Movement = Fixture().Movement with { V2 = default }
    };
    var v = Vector(s);
    Check(v.Dimension == 3487);
    var all = v.CopyVector();
    Check(all.All(float.IsFinite));
    for (int i = 0; i < 289; i++)
    {
        Near(all[192 + i], 0f, "terrain solid unknown");
        Near(all[1926 + i], 0f, "terrain geometry_known unknown");
        Near(all[2215 + i], 0f, "terrain geometry_error unknown");
        Near(all[2848 + i], 0f, "environment hazard_known unknown");
        Near(all[3137 + i], 0f, "environment hazard_error unknown");
    }
    for (int i = 0; i < 1156; i++) Near(all[770 + i], 0f, "terrain liquid unknown");
    for (int i = 0; i < 25; i++) Near(all[131 + i], 0f, "buff block unknown");
    for (int i = 0; i < 10; i++) Near(all[121 + i], 0f, "weapon masks unknown");
    for (int i = 0; i < 6; i++) Near(all[162 + i], 0f, "hook masks unknown");
    for (int i = 0; i < 12; i++) Near(all[180 + i], 0f, "movement masks unknown");
    Check(all[96 + 5] == 1f && all[96 + 6 + 4] == 1f && all[117 + 3] == 1f, "weapon unknown one-hot buckets");
    Near(all[3485], 0f, "projectile coverage incomplete");
    Near(all[3486], 1f, "projectile hazard unknown");
    for (int slot = 0; slot < 8; slot++) Near(all[3476 + slot], 0f, "projectile slot absent");
    CheckGroupFlag(v, "terrain", ObservationReadStatus.Missing, ObservationSupportStatus.Unknown, false);
    CheckGroupFlag(v, "environment", ObservationReadStatus.Missing, ObservationSupportStatus.Unknown, false);
    CheckGroupFlag(v, "projectiles", ObservationReadStatus.Error, ObservationSupportStatus.Unknown, false);
    CheckGroupFlag(v, "buff", ObservationReadStatus.Error, ObservationSupportStatus.Unknown, false);
    CheckGroupFlag(v, "weapon", ObservationReadStatus.Error, ObservationSupportStatus.Unknown, false);
    CheckGroupFlag(v, "hook", ObservationReadStatus.Error, ObservationSupportStatus.Unknown, false);
    CheckGroupFlag(v, "movement", ObservationReadStatus.Error, ObservationSupportStatus.Unknown, true);
    var empty = ObservationV2Assembler.Assemble(default(PlayerObservationSample));
    Check(empty.Dimension == 3487 && empty.CopyVector().All(float.IsFinite));
    Check(empty.Metadata.Quality != null && empty.Metadata.Quality.Groups.Count == 10);
});

Test("terrain unknown and error cells keep known neighbours and separate masks", () =>
{
    var fields = KnownTerrainFields();
    var grid = new TerrainCellStatus[17, 17];
    grid[0, 1] = TerrainCellStatus.Unknown;
    grid[0, 2] = TerrainCellStatus.Error;
    fields.terrain_known[0, 1] = false;
    fields.terrain_known[0, 2] = false;
    fields.terrain_solid[0, 0] = true;
    var terrain = new TerrainObservationResult(fields, false, "terrain_cell_unknown", 10, 10)
    {
        CellStatus = grid,
        UnknownCells = new[]
        {
            new TerrainUnknownCell(0, 1, 1, 1, "out_of_bounds", null),
            new TerrainUnknownCell(0, 2, 2, 2, "read_exception:Test", null)
        }
    };
    var s = Fixture() with { Terrain = terrain };
    var v = Vector(s);
    int center = 5 * 17 + 8;
    Near(v[192 + center], 1f, "center solid retained");
    Near(v[481 + 3 * 17 + 5], 1f, "platform retained");
    Near(v[770 + 2 * 17 + 2], 0.5f, "liquid retained");
    Near(v[770 + 289 + 4 * 17 + 4], 1f, "lava retained");
    int unknown = 0 * 17 + 1;
    Near(v[1926 + unknown], 0f); Near(v[2215 + unknown], 0f); Near(v[192 + unknown], 0f);
    int error = 0 * 17 + 2;
    Near(v[1926 + error], 0f); Near(v[2215 + error], 1f);
    for (int i = 0; i < 289; i++)
        if (i != unknown && i != error) Near(v[1926 + i], 1f, "known cell retained " + i);
    var q = Q(s);
    Check(q.Terrain == new CellQualitySummary(289, 287, 1, 1), q.Terrain.ToString());
    Check(q.Groups[ObservationQualityGroups.Terrain].ReadStatus == ObservationReadStatus.Error);
    Check(q.Groups[ObservationQualityGroups.Terrain].SupportStatus == ObservationSupportStatus.Partial);
    CheckGroupFlag(v, "terrain", ObservationReadStatus.Error, ObservationSupportStatus.Partial, true);
});

Test("environment hazard unknown and error masks never encode safety", () =>
{
    var fields = KnownEnvironmentFields();
    var grid = new EnvironmentCellStatus[17, 17];
    grid[7, 8] = EnvironmentCellStatus.Unknown;
    grid[7, 9] = EnvironmentCellStatus.Error;
    fields.environment_hazard_known[7, 8] = false;
    fields.environment_hazard_known[7, 9] = false;
    fields.environment_contact_hazard[7, 10] = true; // 白名单外的合成危险位，验证原样编码
    var environment = new EnvironmentObservationResult(fields, false, "environment_cell_unknown", 10, 9, 100f, 200f)
    {
        CellStatus = grid,
        UnknownCells = new[]
        {
            "cell=[7,8] tile=(1,1) reason=unsupported",
            "cell=[7,9] tile=(2,1) reason=read_exception:Test"
        }
    };
    var s = Fixture() with { Environment = environment };
    var v = Vector(s);
    int unknown = 7 * 17 + 8;
    int error = 7 * 17 + 9;
    Near(v[2848 + unknown], 0f); Near(v[3137 + unknown], 0f);
    Near(v[2848 + error], 0f); Near(v[3137 + error], 1f); Near(v[2559 + error], 0f);
    Near(v[2559 + 7 * 17 + 10], 1f, "known hazard retained");
    Near(v[2848 + 7 * 17 + 10], 1f);
    Near(v[3426], 0.5f, "breath retained"); Near(v[3427], 1f);
    var q = Q(s);
    Check(q.Environment == new CellQualitySummary(289, 287, 1, 1), q.Environment.ToString());
    CheckGroupFlag(v, "environment", ObservationReadStatus.Error, ObservationSupportStatus.Partial, true);
});

Test("null CellStatus degrades every cell to unknown without safe values", () =>
{
    var terrain = new TerrainObservationResult(KnownTerrainFields(), true, "", 10, 10) { CellStatus = null };
    var environment = new EnvironmentObservationResult(KnownEnvironmentFields(), true, "", 10, 9, 100f, 200f) { CellStatus = null };
    var s = Fixture() with { Terrain = terrain, Environment = environment };
    var v = Vector(s);
    for (int i = 0; i < 289; i++)
    {
        Near(v[192 + i], 0f, "null status terrain solid " + i);
        Near(v[481 + i], 0f, "null status terrain platform " + i);
        Near(v[1926 + i], 0f, "null status geometry_known " + i);
        Near(v[2215 + i], 0f, "null status geometry_error " + i);
        Near(v[2559 + i], 0f, "null status environment hazard " + i);
        Near(v[2848 + i], 0f, "null status hazard_known " + i);
        Near(v[3137 + i], 0f, "null status hazard_error " + i);
    }
    for (int i = 0; i < 1156; i++) Near(v[770 + i], 0f, "null status liquid " + i);
    // 中心偏移/支撑/呼吸与逐格状态无关，仍按自身掩码表达。
    Near(v[2504], 1.5f); Near(v[2505], -2f); Near(v[2506], 1f); Near(v[2507], 1f);
    Near(v[3426], 0.5f); Near(v[3427], 1f);
    var q = Q(s);
    Check(q.Terrain == new CellQualitySummary(289, 0, 289, 0), q.Terrain.ToString());
    Check(q.Environment == new CellQualitySummary(289, 0, 289, 0), q.Environment.ToString());
    CheckGroupFlag(v, "terrain", ObservationReadStatus.Ok, ObservationSupportStatus.Partial, true);
    CheckGroupFlag(v, "environment", ObservationReadStatus.Ok, ObservationSupportStatus.Partial, true);
});

Test("dead player mask semantics and player read failure", () =>
{
    var dead = PlayerObservationMapper.Map(new PlayerObservationInput(true, 0f, 0f, 75, 100, true, -1, 1f, 160f, 160f));
    Check(dead.Valid);
    var v = Vector(Fixture() with { Player = dead });
    Near(v[70 + 2], 0f, "dead health ratio");
    Near(v[70 + 3], 1f, "dead value");
    Near(v[76 + 3], 1f, "dead mask");
    for (int i = 0; i < 6; i++) Near(v[76 + i], 1f, "player mask " + i);
    Check(v.Metadata.Quality.Groups[0].ReadStatus == ObservationReadStatus.Ok);
    Check(!v.Metadata.Quality.CaptureFault);
    Check(!v.Metadata.LegacySampleUsable, "dead is not legacy usable");
    Check(v.Metadata.PlayerCenterWorld.X == 160f && v.Metadata.PlayerCenterWorld.Y == 160f);

    var failed = Vector(Fixture() with { Player = PlayerObservationMapper.Invalid("player_read_failed:Test") });
    for (int i = 0; i < 6; i++)
    {
        Near(failed[70 + i], 0f, "failed player value " + i);
        Near(failed[76 + i], 0f, "failed player mask " + i);
    }
    var failedQuality = failed.Metadata.Quality;
    Check(failedQuality.CaptureFault);
    Check(failedQuality.CaptureFaultCodes.Contains("player_read_failed"));
    Check(failedQuality.Groups[0].ReadStatus == ObservationReadStatus.Error);
    Check(failed.Metadata.PlayerCenterWorld.X == 0f && failed.Metadata.PlayerCenterWorld.Y == 0f);
    Check(!failed.Metadata.LegacySampleUsable);
    CheckGroupFlag(failed, "player", ObservationReadStatus.Error, ObservationSupportStatus.Unknown, false);

    var missing = Vector(Fixture() with { Player = PlayerObservationMapper.Invalid("player_missing_or_inactive") });
    Check(missing.Metadata.Quality.Groups[0].ReadStatus == ObservationReadStatus.Missing);
    Check(missing.Metadata.Quality.Groups[0].ReasonCodes.Contains("player_missing"));
    Check(missing.Metadata.Quality.CaptureFault);
    CheckGroupFlag(missing, "player", ObservationReadStatus.Missing, ObservationSupportStatus.Unknown, false);
});

Test("non-finite readings never enter vector and force group read error", () =>
{
    var cases = new List<(string Name, PlayerObservationSample Sample, int Group)>();
    cases.Add(("player", Fixture() with
    {
        Player = Fixture().Player with
        { Fields = new PlayerObservation(16f, float.NaN, 0.75f, false, (sbyte)-1, (sbyte)1) }
    }, ObservationQualityGroups.Player));
    cases.Add(("target", Fixture() with
    {
        Target = new TargetObservationResult(new TargetObservation(true, float.PositiveInfinity, 0f, 0f, 0f, 1f), true, "", null)
    }, ObservationQualityGroups.Target));
    cases.Add(("aim", Fixture() with { AimWeapon = Fixture().AimWeapon with { Aim = new AimObservation(float.NaN, 0f, true, "") } },
        ObservationQualityGroups.Aim));
    var weapon = ValidWeapon();
    var weaponValues = (float[])weapon.Values.Clone();
    weaponValues[3] = float.NaN;
    cases.Add(("weapon", Fixture() with
    {
        AimWeapon = Fixture().AimWeapon with { V2 = weapon with { Values = weaponValues } }
    }, ObservationQualityGroups.Weapon));
    var buff = BuffFixture();
    cases.Add(("buff", Fixture() with
    {
        Buff = buff with { Fields = buff.Fields with { MoveSpeedMultiplier = float.NaN } }
    }, ObservationQualityGroups.Buff));
    var hook = ValidHook();
    var hookValues = (float[])hook.Values.Clone();
    hookValues[4] = float.NaN;
    cases.Add(("hook", Fixture() with
    {
        Hook = Fixture().Hook with { V2 = hook with { Values = hookValues } }
    }, ObservationQualityGroups.Hook));
    var movement = ValidMovement();
    var movementValues = (float[])movement.Values.Clone();
    movementValues[5] = float.PositiveInfinity;
    cases.Add(("movement", Fixture() with
    {
        Movement = Fixture().Movement with { V2 = movement with { Values = movementValues } }
    }, ObservationQualityGroups.Movement));
    var terrainFields = KnownTerrainFields();
    terrainFields.terrain_liquid[0, 2, 2] = float.NaN;
    cases.Add(("terrain", Fixture() with
    {
        Terrain = new TerrainObservationResult(terrainFields, true, "", 10, 10) { CellStatus = new TerrainCellStatus[17, 17] }
    }, ObservationQualityGroups.Terrain));
    var environmentFields = KnownEnvironmentFields();
    environmentFields.environment_breath_ratio = float.NaN;
    cases.Add(("environment", Fixture() with
    {
        Environment = new EnvironmentObservationResult(environmentFields, true, "", 10, 9, 100f, 200f)
        { CellStatus = new EnvironmentCellStatus[17, 17] }
    }, ObservationQualityGroups.Environment));
    var projectileV2 = V2Projectiles(1);
    projectileV2.Hazard[0, 0] = float.NaN;
    cases.Add(("projectiles", Fixture() with
    {
        Projectiles = new ProjectileObservationResult("", projectileV2)
    }, ObservationQualityGroups.Projectiles));

    foreach (var (name, sample, group) in cases)
    {
        ObservationV2Snapshot v;
        try { v = Vector(sample); }
        catch (Exception exception) { throw new Exception("assembly threw for " + name + ": " + exception); }
        Check(v.CopyVector().All(float.IsFinite), name + " vector finite");
        var flags = v.Metadata.Quality.Groups[group];
        Check(flags.ReadStatus == ObservationReadStatus.Error, name + " group read error");
        int b = group * 7;
        Near(v[b + 2], 1f, name + " read_error flag");
        Near(v[b], 0f, name + " read_ok flag");
        Check(v[b] + v[b + 1] + v[b + 2] == 1f, name + " read flags exactly one");
        Check(v[b + 3] + v[b + 4] + v[b + 5] == 1f, name + " support flags exactly one");
        Check(v[b + 6] == 0f || v[b + 6] == 1f, name + " present binary");
        Check(v.Metadata.Quality.CaptureFault, name + " assembly failure raises capture fault");
        // 模拟 Python 交叉校验：向量 quality_flags 与 metadata.quality.groups 必须一致。
        using var qualityDocument = JsonDocument.Parse(QualityJson(v.Metadata.Quality));
        var jsonGroup = qualityDocument.RootElement.GetProperty("groups").GetProperty(ObservationQualityGroups.Names[group]);
        Check(jsonGroup.GetProperty("read_status").GetString() == "error", name + " JSON read_status error");
        Check(jsonGroup.GetProperty("present").GetBoolean() == (v[b + 6] == 1f), name + " JSON present matches flag");
    }

    var badPlayer = Vector(Fixture() with
    {
        Player = Fixture().Player with
        { Fields = new PlayerObservation(16f, float.NaN, 0.75f, false, (sbyte)-1, (sbyte)1) }
    });
    for (int i = 0; i < 6; i++) Near(badPlayer[76 + i], 0f, "player NaN mask " + i);

    var badWeapon = Vector(cases[3].Sample);
    Near(badWeapon[121 + 3], 0f, "weapon NaN mask");
    Near(badWeapon[121 + 0], 1f, "weapon other masks retained");
    Near(badWeapon[107 + 3], 0f, "weapon NaN value not written");

    var badTerrain = Vector(cases[7].Sample);
    int cell = 2 * 17 + 2;
    // Python V2 解码要求 geometry_known 与 geometry_error 互斥：异常格按 error 处理，不写安全值。
    Near(badTerrain[1926 + cell], 0f, "liquid-error cell geometry not claimed known");
    Near(badTerrain[2215 + cell], 1f, "liquid-error cell error flag");
    Near(badTerrain[770 + cell], 0f, "liquid NaN not written");
    Near(badTerrain[192 + cell], 0f, "liquid-error cell solid not claimed");
    Near(badTerrain[1926 + 5 * 17 + 8], 1f, "other terrain cells retained");

    var badEnvironment = Vector(cases[8].Sample);
    Near(badEnvironment[3427], 0f, "breath mask 0 on non-finite");
    for (int i = 0; i < 289; i++) Near(badEnvironment[2848 + i], 1f, "environment cells retained");

    var badProjectiles = Vector(cases[9].Sample);
    Near(badProjectiles[3476], 0f, "NaN slot present 0");
    Near(badProjectiles[3485], 0f, "NaN hazard coverage 0");
    Near(badProjectiles[3486], 1f, "NaN hazard unknown 1");
});

Test("weapon one-hot categories modes and ammo encoding", () =>
{
    var v = Vector(Fixture());
    for (int i = 0; i < 6; i++) Near(v[96 + i], i == WeaponV2Mapper.CategoryRangedGun ? 1f : 0f, "category " + i);
    for (int i = 0; i < 5; i++) Near(v[96 + 6 + i], i == WeaponV2Mapper.AttackProjectile ? 1f : 0f, "mode " + i);
    for (int i = 0; i < 4; i++) Near(v[117 + i], i == WeaponV2Mapper.AmmoAvailable ? 1f : 0f, "ammo " + i);
    for (int category = 0; category < 6; category++)
    {
        var sample = Fixture() with
        {
            AimWeapon = Fixture().AimWeapon with { V2 = ValidWeapon(category, category % 5, category % 4) }
        };
        var w = Vector(sample);
        int ones = 0;
        for (int i = 0; i < 11; i++) if (w[96 + i] == 1f) ones++;
        Check(ones == 2, "exactly one category + one mode, category " + category);
        int ammoOnes = 0;
        for (int i = 0; i < 4; i++) if (w[117 + i] == 1f) ammoOnes++;
        Check(ammoOnes == 1);
    }
    var unknown = Vector(Fixture() with { AimWeapon = Fixture().AimWeapon with { V2 = default } });
    Near(unknown[96 + WeaponV2Mapper.CategoryOtherUnknown], 1f, "unknown category");
    Near(unknown[96 + 6 + WeaponV2Mapper.AttackUnknown], 1f, "unknown mode");
    Near(unknown[117 + WeaponV2Mapper.AmmoUnknown], 1f, "unknown ammo");
    for (int i = 0; i < 10; i++) Near(unknown[121 + i], 0f, "unknown weapon mask " + i);
    var empty = Vector(Fixture() with
    {
        AimWeapon = Fixture().AimWeapon with
        { V2 = ValidWeapon(WeaponV2Mapper.CategoryEmpty, WeaponV2Mapper.AttackUnknown, WeaponV2Mapper.AmmoNotRequired, false) }
    });
    Near(empty[96 + WeaponV2Mapper.CategoryEmpty], 1f);
    Check(!empty.Metadata.Quality.Groups[ObservationQualityGroups.Weapon].Present);
    Check(empty.Metadata.Quality.Groups[ObservationQualityGroups.Weapon].SupportStatus == ObservationSupportStatus.Known);
});

Test("weapon values and masks follow per-field facts", () =>
{
    var v = Vector(Fixture());
    var weapon = ValidWeapon();
    for (int i = 0; i < 10; i++)
    {
        Near(v[121 + i], 1f, "weapon mask " + i);
        Near(v[107 + i], weapon.Values[i], "weapon value " + i);
    }
    var known = (bool[])weapon.ValueKnown.Clone();
    known[5] = false;
    var partial = Vector(Fixture() with
    {
        AimWeapon = Fixture().AimWeapon with { V2 = weapon with { ValueKnown = known } }
    });
    Near(partial[121 + 5], 0f);
    Near(partial[107 + 5], 0f);
    Near(partial[121 + 4], 1f);
    Check(partial.Metadata.Quality.Groups[ObservationQualityGroups.Weapon].ReadStatus == ObservationReadStatus.Ok);
});

Test("hook and movement masks follow per-field facts", () =>
{
    var v = Vector(Fixture());
    var hook = ValidHook();
    for (int i = 0; i < 6; i++)
    {
        Near(v[162 + i], 1f, "hook mask " + i);
        Near(v[156 + i], hook.Values[i], "hook value " + i);
    }
    var hookKnown = (bool[])hook.ValueKnown.Clone();
    hookKnown[1] = false;
    var hv = Vector(Fixture() with { Hook = Fixture().Hook with { V2 = hook with { ValueKnown = hookKnown } } });
    Near(hv[162 + 1], 0f); Near(hv[156 + 1], 0f); Near(hv[162 + 0], 1f);
    Near(hv[162 + 2], 1f);

    var movement = ValidMovement();
    for (int i = 0; i < 12; i++)
    {
        Near(v[180 + i], 1f, "movement mask " + i);
        Near(v[168 + i], movement.Values[i], "movement value " + i);
    }
    var movementKnown = (bool[])movement.ValueKnown.Clone();
    movementKnown[5] = false;
    var mv = Vector(Fixture() with
    {
        Movement = Fixture().Movement with { V2 = movement with { ValueKnown = movementKnown } }
    });
    Near(mv[180 + 5], 0f); Near(mv[168 + 5], 0f); Near(mv[180 + 6], 1f);
});

Test("buff block categories unknown effect and invalid state", () =>
{
    var v = Vector(Fixture());
    Near(v[131], 1f, "buff count"); Near(v[132], 1f, "buff count mask");
    Near(v[131 + 2 + 0], 1f, "move_speed active");
    Near(v[131 + 8 + 0], 1f, "move_speed known");
    Near(v[131 + 14], 0f, "unknown effect false");
    Near(v[131 + 15], 120f, "min remaining");
    Near(v[131 + 16], 1f, "min remaining mask");
    Near(v[131 + 17], 1.25f, "move speed multiplier");
    Near(v[131 + 18], 1f);
    Near(v[131 + 19], 8f, "stat defense");
    Near(v[131 + 20], 1f);
    Near(v[131 + 21], 120f, "life max");
    Near(v[131 + 22], 1f);
    Near(v[131 + 23], 0.1f, "endurance");
    Near(v[131 + 24], 1f);

    var unknownSample = Fixture() with { Buff = BuffFixture(unknownEffect: true) };
    var uv = Vector(unknownSample);
    Near(uv[131 + 14], 1f, "unknown effect present");
    for (int k = 0; k < 6; k++) Near(uv[131 + 8 + k], k == 0 ? 1f : 0f, "effect known " + k);
    Check(uv.Metadata.Quality.Groups[ObservationQualityGroups.Buff].SupportStatus == ObservationSupportStatus.Partial);
    Check(uv.Metadata.Quality.Groups[ObservationQualityGroups.Buff].ReasonCodes.Contains("buff_effect_unknown"));
    CheckGroupFlag(uv, "buff", ObservationReadStatus.Ok, ObservationSupportStatus.Partial, true);

    var invalid = Vector(Fixture() with { Buff = default });
    for (int i = 0; i < 25; i++) Near(invalid[131 + i], 0f, "invalid buff block " + i);
    Check(invalid.Metadata.Quality.Groups[ObservationQualityGroups.Buff].ReadStatus == ObservationReadStatus.Error);

    var broken = new BuffObservationResult(
        new BuffObservationFields(1, 1, 1f, 1f, 1f, 1f, null, null, false), true, "", Array.Empty<string>(), "broken");
    var brokenVector = Vector(Fixture() with { Buff = broken });
    Check(brokenVector.CopyVector().All(float.IsFinite));
    Near(brokenVector[131 + 1], 0f, "inconsistent buff count mask");
    Check(brokenVector.Metadata.Quality.Groups[ObservationQualityGroups.Buff].ReasonCodes.Contains("buff_unknown"));
    Check(brokenVector.Metadata.Quality.Groups[ObservationQualityGroups.Buff].SupportStatus == ObservationSupportStatus.Partial);
});

Test("buff source classifies vanilla buffs and rejects invalid state", () =>
{
    var savedPlayer = Main.player;
    int savedMyPlayer = Main.myPlayer;
    try
    {
        var player = new Player { Center = new Vector(160f, 160f) };
        player.buffType = new[] { BuffID.Swiftness, BuffID.ObsidianSkin, 0 };
        player.buffTime = new[] { 100, 50, 0 };
        player.moveSpeed = 1.25f;
        player.statDefense = 8;
        player.statLifeMax2 = 120;
        player.endurance = 0.1f;
        Main.player = new[] { player };
        Main.myPlayer = 0;
        var source = new BuffObservationSource();

        var result = source.Capture();
        Check(result.Valid, result.InvalidReason);
        Check(result.Fields.Count == 2);
        Check(result.Fields.MinRemainingTicks == 50);
        Check(result.Fields.EffectActive[BuffObservationCategories.MoveSpeed]);
        Check(result.Fields.EffectActive[BuffObservationCategories.HazardImmunity]);
        Check(!result.Fields.EffectActive[BuffObservationCategories.Defense]);
        Check(!result.Fields.UnknownEffect);
        Check(result.Fields.EffectKnown.All(known => known));
        Check(result.Fields.EffectActive.Length == BuffObservationCategories.Count);
        Check(result.Fields.EffectKnown.Length == BuffObservationCategories.Count);
        Near(result.Fields.MoveSpeedMultiplier, 1.25f);
        Near(result.Fields.StatDefense, 8f);
        Near(result.Fields.LifeMax, 120f);
        Near(result.Fields.Endurance, 0.1f);

        player.buffType = new[] { BuffID.Featherfall };
        player.buffTime = new[] { 100 };
        var unknown = source.Capture();
        Check(unknown.Valid && unknown.Fields.UnknownEffect);
        Check(unknown.ReasonCodes.Contains("buff_effect_unknown"));
        Check(unknown.Fields.EffectActive.All(active => !active));
        Check(unknown.Fields.EffectKnown.All(known => !known));

        player.buffType = Array.Empty<int>();
        player.buffTime = Array.Empty<int>();
        var none = source.Capture();
        Check(none.Valid && none.Fields.Count == 0 && none.Fields.MinRemainingTicks == 0);
        Check(!none.Fields.UnknownEffect);
        Check(none.Fields.EffectKnown.All(known => known));

        player.buffType = new[] { BuffID.Swiftness };
        player.buffTime = Array.Empty<int>();
        var mismatch = source.Capture();
        Check(!mismatch.Valid && mismatch.InvalidReason == "buff_state_unavailable");

        player.buffType = Array.Empty<int>();
        player.buffTime = Array.Empty<int>();
        player.moveSpeed = -1f;
        var invalid = source.Capture();
        Check(!invalid.Valid && invalid.InvalidReason == "buff_invalid_value");

        player.moveSpeed = 1f;
        player.buffType = new[] { BuffID.Regeneration };
        player.buffTime = new[] { 200 };
        var regen = source.Capture();
        Check(regen.Valid);
        var assembled = Vector(Fixture() with { Buff = regen });
        Near(assembled[131], 1f); Near(assembled[131 + 1], 1f);
        Near(assembled[131 + 2 + BuffObservationCategories.Regen], 1f, "regen active");
        Near(assembled[131 + 8 + BuffObservationCategories.Regen], 1f, "regen known");

        Main.myPlayer = -1;
        var missing = source.Capture();
        Check(!missing.Valid && missing.InvalidReason == "buff_player_missing");
    }
    finally
    {
        Main.player = savedPlayer;
        Main.myPlayer = savedMyPlayer;
    }
});

Test("quality classifier rules missing error support and present", () =>
{
    var full = Fixture();
    var q = Q(full);
    for (int g = 0; g < ObservationQualityGroups.Count; g++)
    {
        Check(q.Groups[g].ReadStatus == ObservationReadStatus.Ok, "full read ok " + g);
        Check(q.Groups[g].SupportStatus == ObservationSupportStatus.Known, "full support known " + g);
    }
    Check(q.Groups[ObservationQualityGroups.Player].Present);
    Check(!q.Groups[ObservationQualityGroups.Target].Present);
    Check(q.Groups[ObservationQualityGroups.Weapon].Present);
    Check(q.Groups[ObservationQualityGroups.Buff].Present);
    Check(q.Groups[ObservationQualityGroups.Terrain].Present);
    Check(q.Groups[ObservationQualityGroups.Projectiles].Present);
    Check(!q.CaptureFault && q.Alive && q.InputAvailable && q.LifecycleNormal);
    Check(q.InvalidGroupReasons.Length == 10);
    Check(q.Terrain == new CellQualitySummary(289, 289, 0, 0));
    Check(q.Environment == new CellQualitySummary(289, 289, 0, 0));

    var targetMissing = Q(full with
    {
        Target = new TargetObservationResult(default, false, "target_context_invalid", null)
    });
    Check(targetMissing.Groups[ObservationQualityGroups.Target].ReadStatus == ObservationReadStatus.Missing);
    Check(targetMissing.Groups[ObservationQualityGroups.Target].ReasonCodes.Contains("target_context_invalid"));
    Check(!targetMissing.CaptureFault);

    var aimMissing = Q(full with { AimWeapon = full.AimWeapon with { Aim = new AimObservation(0f, 0f, false, "aim_input_unavailable") } });
    Check(aimMissing.Groups[ObservationQualityGroups.Aim].ReadStatus == ObservationReadStatus.Missing);
    var aimPlayer = Q(full with { AimWeapon = full.AimWeapon with { Aim = new AimObservation(0f, 0f, false, "aim_player_unavailable") } });
    Check(aimPlayer.Groups[ObservationQualityGroups.Aim].ReadStatus == ObservationReadStatus.Missing);

    var buffMissing = Q(full with
    {
        Buff = new BuffObservationResult(default, false, "buff_player_missing", new[] { "buff_player_missing" }, "invalid")
    });
    Check(buffMissing.Groups[ObservationQualityGroups.Buff].ReadStatus == ObservationReadStatus.Missing);
    Check(buffMissing.Groups[ObservationQualityGroups.Buff].ReasonCodes.Contains("buff_player_missing"));

    var terrainMissing = Q(full with
    {
        Terrain = new TerrainObservationResult(new TerrainObservationFields(), false, "terrain_player_missing", 0, 0)
    });
    Check(terrainMissing.Groups[ObservationQualityGroups.Terrain].ReadStatus == ObservationReadStatus.Missing);
    var terrainError = Q(full with
    {
        Terrain = new TerrainObservationResult(new TerrainObservationFields(), false, "terrain_read_failed:Test", 0, 0)
    });
    Check(terrainError.Groups[ObservationQualityGroups.Terrain].ReadStatus == ObservationReadStatus.Error);

    var environmentFields = KnownEnvironmentFields();
    environmentFields.environment_breath_ratio = 0f;
    var breathInvalid = Q(full with
    {
        Environment = new EnvironmentObservationResult(environmentFields, false, "environment_breath_invalid", 10, 9, 0f, 0f)
        { CellStatus = new EnvironmentCellStatus[17, 17] }
    });
    Check(breathInvalid.Groups[ObservationQualityGroups.Environment].ReadStatus == ObservationReadStatus.Error);
    Check(breathInvalid.Groups[ObservationQualityGroups.Environment].ReasonCodes.Contains("environment_breath_invalid"));
    Check(breathInvalid.Environment == new CellQualitySummary(289, 289, 0, 0), "breath error keeps cells");

    Check(Q(full with { AimWeapon = full.AimWeapon with { V2 = ValidWeapon() with { SupportStatus = 1 } } })
        .Groups[ObservationQualityGroups.Weapon].SupportStatus == ObservationSupportStatus.Partial);
    Check(Q(full with
    {
        AimWeapon = full.AimWeapon with { V2 = WeaponV2Facts.Unavailable(new[] { "weapon_read_failed" }) }
    }).Groups[ObservationQualityGroups.Weapon].ReadStatus == ObservationReadStatus.Error);

    var hook = ValidHook() with { ReadOk = false, ReasonCodes = new[] { "unsupported_hook_item" } };
    var hookQuality = Q(full with { Hook = full.Hook with { V2 = hook } });
    Check(hookQuality.Groups[ObservationQualityGroups.Hook].ReadStatus == ObservationReadStatus.Error);
    Check(hookQuality.Groups[ObservationQualityGroups.Hook].Present, "hook equipped still known");
    Check(hookQuality.Groups[ObservationQualityGroups.Hook].ReasonCodes.Contains("unsupported_hook_item"));

    var movementQuality = Q(full with { Movement = full.Movement with { V2 = MovementV2Facts.Unavailable("movement_player_missing") } });
    Check(movementQuality.Groups[ObservationQualityGroups.Movement].ReadStatus == ObservationReadStatus.Error);
    Check(movementQuality.Groups[ObservationQualityGroups.Movement].Present);

    var partialProjectiles = Q(full with { Projectiles = new ProjectileObservationResult("", V2Projectiles(1, unsupported: 2)) });
    Check(partialProjectiles.Groups[ObservationQualityGroups.Projectiles].ReadStatus == ObservationReadStatus.Ok);
    Check(partialProjectiles.Groups[ObservationQualityGroups.Projectiles].SupportStatus == ObservationSupportStatus.Partial);
    Check(partialProjectiles.Groups[ObservationQualityGroups.Projectiles].ReasonCodes.Contains("hazard_coverage_incomplete"));
    Check(partialProjectiles.Groups[ObservationQualityGroups.Projectiles].ReasonCodes.Contains("unsupported_hazard_types"));
    Check(!partialProjectiles.Projectiles.CoverageComplete && partialProjectiles.Projectiles.UnsupportedCount == 2);

    var draft = full with { WorldSessionId = 0, SampleSequence = 0 };
    Check(!Q(draft).CaptureFault, "draft identity must not raise capture fault");

    var defaultQuality = Q(default(PlayerObservationSample));
    Check(defaultQuality.CaptureFault);
    Check(defaultQuality.Groups[ObservationQualityGroups.Player].ReadStatus == ObservationReadStatus.Error);
    Check(defaultQuality.Groups[ObservationQualityGroups.Player].ReasonCodes.Contains("player_read_failed"));
    Check(defaultQuality.Groups[ObservationQualityGroups.Terrain].ReadStatus == ObservationReadStatus.Missing);
});

Test("quality JSON shape matches observation-quality-1 contract", () =>
{
    var quality = Q(Fixture()) with { FingerprintValue = "equipment-v1:0123456789ABCDEF" };
    using var document = JsonDocument.Parse(QualityJson(quality));
    var root = document.RootElement;
    string[] expectedKeys =
    {
        "capture_fault", "capture_fault_codes", "context", "fingerprint", "groups",
        "weapon", "movement", "terrain", "environment", "target", "projectiles"
    };
    var actualKeys = root.EnumerateObject().Select(property => property.Name).ToArray();
    Check(actualKeys.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(expectedKeys.OrderBy(name => name, StringComparer.Ordinal)),
        string.Join(",", actualKeys));
    Check(root.GetProperty("capture_fault").GetBoolean() == false);
    Check(root.GetProperty("capture_fault_codes").GetArrayLength() == 0);
    var context = root.GetProperty("context");
    Check(context.GetProperty("alive").GetBoolean());
    Check(context.GetProperty("input_available").GetBoolean());
    Check(context.GetProperty("lifecycle_normal").GetBoolean());
    var fingerprint = root.GetProperty("fingerprint");
    Check(fingerprint.GetProperty("version").GetString() == "equipment-v1");
    Check(fingerprint.GetProperty("value").GetString() == "equipment-v1:0123456789ABCDEF");
    var groups = root.GetProperty("groups");
    var groupNames = groups.EnumerateObject().Select(property => property.Name).ToArray();
    Check(groupNames.SequenceEqual(ObservationQualityGroups.Names), string.Join(",", groupNames));
    foreach (var group in groups.EnumerateObject())
    {
        var value = group.Value;
        Check(value.GetProperty("read_status").GetString() is "ok" or "missing" or "error");
        Check(value.GetProperty("support_status").GetString() is "known" or "partial" or "unknown");
        Check(value.GetProperty("present").ValueKind is JsonValueKind.True or JsonValueKind.False);
        Check(value.GetProperty("reason_codes").ValueKind == JsonValueKind.Array);
    }
    Check(root.GetProperty("weapon").GetProperty("profile_id").GetString() == "synthetic-musket");
    Check(root.GetProperty("weapon").GetProperty("measurement_reason_codes").ValueKind == JsonValueKind.Array);
    Check(root.GetProperty("weapon").GetProperty("profile_differences").ValueKind == JsonValueKind.Array);
    Check(root.GetProperty("movement").GetProperty("field_known").GetArrayLength() == 12);
    Check(root.GetProperty("movement").GetProperty("supported_sources").GetArrayLength() == 1);
    Check(root.GetProperty("movement").GetProperty("unsupported_sources").GetArrayLength() == 0);
    Check(root.GetProperty("terrain").GetProperty("cells_total").GetInt32() == 289);
    Check(root.GetProperty("terrain").GetProperty("cells_known").GetInt32() == 289);
    Check(root.GetProperty("environment").GetProperty("cells_total").GetInt32() == 289);
    Check(root.GetProperty("target").GetProperty("present").GetBoolean() == false);
    Check(root.GetProperty("projectiles").GetProperty("coverage_complete").GetBoolean());

    var difference = new ProfileDifference("equipment_signature", "expected", "actual");
    var withDiff = Q(Fixture() with
    {
        AimWeapon = Fixture().AimWeapon with
        {
            V2 = ValidWeapon() with
            {
                SupportStatus = 1,
                ProfileDifferences = new[] { difference },
                ProfileMatches = false
            }
        }
    });
    using var diffDocument = JsonDocument.Parse(QualityJson(withDiff));
    var differences = diffDocument.RootElement.GetProperty("weapon").GetProperty("profile_differences");
    Check(differences.GetArrayLength() == 1);
    Check(differences[0].GetProperty("field").GetString() == "equipment_signature");
    Check(differences[0].GetProperty("expected").GetString() == "expected");
    Check(differences[0].GetProperty("actual").GetString() == "actual");
    Check(withDiff.Groups[ObservationQualityGroups.Weapon].ReasonCodes.Contains("weapon_profile_difference:equipment_signature"));

    using var stream = new MemoryStream();
    using (var writer = new Utf8JsonWriter(stream))
    {
        // WriteExtension 写入当前 JSON 对象（V1/V2 元数据对象内追加），不是独立文档。
        writer.WriteStartObject();
        ObservationQualityJson.WriteExtension(writer, quality);
        writer.WriteEndObject();
    }
    using var extension = JsonDocument.Parse(stream.ToArray());
    Check(extension.RootElement.GetProperty("quality_schema").GetString() == "observation-quality-1");
    Check(extension.RootElement.TryGetProperty("quality", out _));
});

Test("legacy metadata mirrors V1 assembler for a fixture matrix", () =>
{
    var samples = new List<PlayerObservationSample>
    {
        Fixture(),
        Fixture() with { Player = PlayerObservationMapper.Invalid("player_missing_or_inactive") },
        Fixture() with { Target = new TargetObservationResult(default, false, "target_player_reference_invalid", null) },
        Fixture() with { AimWeapon = Fixture().AimWeapon with { Aim = new AimObservation(0f, 0f, false, "aim_non_finite") } },
        Fixture() with { AimWeapon = Fixture().AimWeapon with { Weapon = new WeaponObservation(0, 0, false, "weapon_read_failed:Test") } },
        Fixture() with { Hook = HookObservationResult.Invalid("hook_read_failed:Test") },
        Fixture() with { Movement = MovementObservationMapper.Invalid("movement_player_missing") },
        Fixture() with
        {
            Terrain = new TerrainObservationResult(new TerrainObservationFields(), false, "terrain_cell_unknown", 10, 10)
            { UnknownCells = new[] { new TerrainUnknownCell(0, 0, 1, 1, "out_of_bounds", null) } }
        },
        Fixture() with { Environment = EnvironmentObservationResult.Invalid("environment_cell_unknown") },
        Fixture() with { Projectiles = new ProjectileObservationResult("unsupported_damage_shape:type=999") },
        Fixture() with { Context = new ObservationSampleContext(false, true, true) },
        Fixture() with { Context = new ObservationSampleContext(true, false, true) },
        Fixture() with { Context = new ObservationSampleContext(true, true, false) },
        Fixture() with { WorldSessionId = 0 },
        Fixture() with { SampleSequence = 0 },
        Fixture() with
        { Player = PlayerObservationMapper.Map(new PlayerObservationInput(true, 0f, 0f, 75, 100, true, -1, 1f, 160f, 160f)) },
        Fixture() with { AimWeapon = Fixture().AimWeapon with { ProfileMatches = false } },
        Fixture() with { AimWeapon = Fixture().AimWeapon with { ProfileId = "" } }
    };
    for (int index = 0; index < samples.Count; index++)
    {
        var sample = samples[index];
        var v1 = ObservationV1Assembler.Assemble(sample);
        var v2 = ObservationV2Assembler.Assemble(sample);
        Check(v2.Metadata.LegacySampleUsable == v1.Metadata.SampleUsable,
            $"legacy usable index={index} v2={v2.Metadata.LegacySampleUsable} v1={v1.Metadata.SampleUsable} v1groups={v1.ValiditySummary}");
        Check(v2.Metadata.LegacyProfileMatches == v1.Metadata.ProfileMatches, "legacy profile matches index=" + index);
        Check(v2.Metadata.LegacyCaptureFault == v1.CaptureFault, "legacy capture fault index=" + index);
        Check(v2.Metadata.WorldSessionId == v1.Metadata.WorldSessionId);
        Check(v2.Metadata.SampleSequence == v1.Metadata.SampleSequence);
        Check(v2.Metadata.GameTick == v1.Metadata.GameTick);
        Check((v2.Metadata.TargetIdentity ?? "") == (v1.Metadata.TargetIdentity ?? ""));
        Check(v2.Metadata.ActiveProfileId == v1.Metadata.ActiveProfileId);
        Check(v2.Metadata.PlayerCenterWorld.X == v1.Metadata.PlayerCenterWorld.X);
        Check(v2.Metadata.PlayerCenterWorld.Y == v1.Metadata.PlayerCenterWorld.Y);
        Check(v2.InvalidReasons.Count == 10);
    }
});

Test("dimension stays fixed when equipment and buff facts change", () =>
{
    var variants = new List<PlayerObservationSample>
    {
        Fixture(),
        Fixture() with
        {
            AimWeapon = Fixture().AimWeapon with { V2 = ValidWeapon(WeaponV2Mapper.CategoryEmpty, WeaponV2Mapper.AttackUnknown, WeaponV2Mapper.AmmoNotRequired, false) }
        },
        Fixture() with { AimWeapon = Fixture().AimWeapon with { V2 = ValidWeapon(WeaponV2Mapper.CategorySwingMelee, WeaponV2Mapper.AttackSwing) } },
        Fixture() with { AimWeapon = Fixture().AimWeapon with { V2 = ValidWeapon(WeaponV2Mapper.CategoryMagicProjectile, WeaponV2Mapper.AttackProjectile) } },
        Fixture() with { AimWeapon = Fixture().AimWeapon with { V2 = ValidWeapon() with { ValueKnown = new bool[10], Values = new float[10] } } },
        Fixture() with { Buff = BuffFixture(unknownEffect: true) },
        Fixture() with { Buff = default },
        Fixture() with
        {
            Buff = new BuffObservationResult(
                new BuffObservationFields(3, 10, 2f, 20f, 200f, 0.5f,
                    new[] { true, true, true, true, true, true }, new[] { true, true, true, true, true, true }, false),
                true, "", Array.Empty<string>(), "giant")
        }
    };
    int dimension = Vector(Fixture()).Dimension;
    foreach (var sample in variants)
    {
        var v = Vector(sample);
        Check(v.Dimension == dimension, "fixed dimension");
        Check(v.Dimension == 3487);
        Check(v.CopyVector().All(float.IsFinite));
        for (int i = 0; i < ObservationV2Assembler.Fields.Count; i++)
        {
            Check(ObservationV2Assembler.Fields[i].Offset == fieldOffsets[i]);
            Check(ObservationV2Assembler.Fields[i].Length == fieldLengths[i]);
        }
    }
    var onehot = Vector(variants[2]);
    Near(onehot[96 + WeaponV2Mapper.CategorySwingMelee], 1f);
    var fullBuff = Vector(variants[7]);
    Near(fullBuff[131 + 0], 3f, "buff count 3");
    Near(fullBuff[131 + 14], 0f);
    for (int k = 0; k < 6; k++) Near(fullBuff[131 + 8 + k], 1f);
});

Test("projectile masks preserve slots overflow and unknown coverage", () =>
{
    var v = Vector(Fixture());
    Near(v[3476], 1f); Near(v[3476 + 1], 0f);
    for (int attribute = 0; attribute < 6; attribute++)
        Near(v[3428 + attribute], new float[] { 16f, -20f, 1f, 0f, 8f, 8f }[attribute], "slot attribute " + attribute);
    Near(v[3484], 0f); Near(v[3485], 1f); Near(v[3486], 0f);

    var overflow = Vector(Fixture() with { Projectiles = ProjectileFixture(8, 0, true, true) });
    Near(overflow[3484], 1f); Near(overflow[3485], 1f); Near(overflow[3486], 0f);
    for (int slot = 0; slot < 8; slot++) Near(overflow[3476 + slot], 1f, "overflow slot " + slot);

    var incomplete = Vector(Fixture() with { Projectiles = ProjectileFixture(1, unsupported: 2) });
    Near(incomplete[3485], 0f); Near(incomplete[3486], 1f); Near(incomplete[3476], 1f);
    Near(incomplete[3476 + 1], 0f);
    Check(incomplete.Metadata.Quality.Groups[ObservationQualityGroups.Projectiles].SupportStatus == ObservationSupportStatus.Partial);

    var unreadable = Vector(Fixture() with { Projectiles = new ProjectileObservationResult("projectile_read_failed:Test") });
    Near(unreadable[3485], 0f); Near(unreadable[3486], 1f);
    for (int i = 0; i < 48; i++) Near(unreadable[3428 + i], 0f);
    for (int slot = 0; slot < 8; slot++) Near(unreadable[3476 + slot], 0f);
    Check(unreadable.Metadata.Quality.Groups[ObservationQualityGroups.Projectiles].ReadStatus == ObservationReadStatus.Error);
    CheckGroupFlag(unreadable, "projectiles", ObservationReadStatus.Error, ObservationSupportStatus.Unknown, false);
});

Test("quality summaries and read_missing versus read_error stay separated", () =>
{
    Check(Q(Fixture()).Groups.Count == 10);
    var terrainNull = Q(Fixture() with { Terrain = null });
    Check(terrainNull.Groups[ObservationQualityGroups.Terrain].ReadStatus == ObservationReadStatus.Missing);
    Check(!terrainNull.Groups[ObservationQualityGroups.Terrain].ReasonCodes.Contains("terrain_read_failed"));
    Check(terrainNull.Terrain == new CellQualitySummary(289, 0, 0, 0));

    var terrainMissing = Q(Fixture() with
    {
        Terrain = new TerrainObservationResult(new TerrainObservationFields(), false, "terrain_world_unloaded", 0, 0)
    });
    Check(terrainMissing.Groups[ObservationQualityGroups.Terrain].ReadStatus == ObservationReadStatus.Missing);

    var environmentNull = Q(Fixture() with { Environment = null });
    Check(environmentNull.Groups[ObservationQualityGroups.Environment].ReadStatus == ObservationReadStatus.Missing);

    var projectilesNull = Q(Fixture() with { Projectiles = null });
    Check(projectilesNull.Groups[ObservationQualityGroups.Projectiles].ReadStatus == ObservationReadStatus.Error);
    Check(projectilesNull.Projectiles.ReadOk == false);

    var hookDefault = Q(Fixture() with { Hook = Fixture().Hook with { V2 = default } });
    Check(hookDefault.Groups[ObservationQualityGroups.Hook].ReadStatus == ObservationReadStatus.Error);
    Check(!hookDefault.Groups[ObservationQualityGroups.Hook].Present);

    var playerMissing = Q(Fixture() with { Player = PlayerObservationMapper.Invalid("player_missing_or_inactive") });
    Check(playerMissing.CaptureFault);
    var captureCodes = playerMissing.CaptureFaultCodes;
    Check(captureCodes.Contains("player_read_failed"));
    Check(playerMissing.Target.ReadOk);
    Check(playerMissing.Weapon.ReadOk && playerMissing.Weapon.MeasurementValid);
    Check(playerMissing.Movement.ReadOk && playerMissing.Movement.FieldKnown.Length == 12);
    Check(playerMissing.Movement.FieldKnown.All(known => known));
});

Test("snapshot vector and invalid reasons are immutable copies", () =>
{
    var sample = Fixture();
    var v = Vector(sample);
    Check(v.Dimension == ObservationV2Assembler.Dimension);
    var copy = v.CopyVector();
    copy[0] = 999f;
    Check(v[0] != 999f, "copy isolated");
    var destination = new float[ObservationV2Assembler.Dimension];
    v.CopyTo(destination);
    destination[1] = 999f;
    Check(v[1] != 999f, "CopyTo isolated");
    bool rejected = false;
    try { ((IList<string>)v.InvalidReasons)[0] = "bad"; }
    catch (NotSupportedException) { rejected = true; }
    Check(rejected, "invalid reasons read-only");
    Check(v.InvalidReasons.Count == 10);
    Check(v.Metadata.SchemaVersion == ObservationV2Assembler.SchemaVersion);
    Check(v.Metadata.Quality != null);
});

Console.WriteLine($"{passed}/{passed} V2 observation test groups passed (synthetic only).");
