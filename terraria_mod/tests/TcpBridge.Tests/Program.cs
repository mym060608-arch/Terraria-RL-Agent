using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TerrariaRLBridge.Observation;
using TerrariaRLBridge.Transport;

// 仅合成数据测试宿主，正式模组不包含此目录。stdin 可切换快照与停止服务。
// stdin 协议（既有行保持不变）："<session> <seq> <usable>" 发布 V1-only 快照；"none" 清空；
// "v2 <session> <seq> <usable>" 发布同一 Tick 的 V1+V2 bundle；"action:*" 保持动作控制。
// --protocol-eof：纯协议 EOF 回归；正常交互模式不改变。
if (args.Length > 0 && args[0] == "--protocol-eof")
{
    int protocolChecks = 0;
    await using var empty = new MemoryStream();
    Check(ref protocolChecks, await BridgeProtocol.ReadAsync(empty, CancellationToken.None) == null, "clean EOF at frame boundary returns null");
    await using var truncated = new MemoryStream(new byte[] { 0, 0, 0, 6, 1 });
    try { await BridgeProtocol.ReadAsync(truncated, CancellationToken.None); Check(ref protocolChecks, false, "truncated header did not throw"); }
    catch (EndOfStreamException) { protocolChecks++; }
    await using var invalidLength = new MemoryStream(new byte[] { 0, 0, 0, 1 });
    try { await BridgeProtocol.ReadAsync(invalidLength, CancellationToken.None); Check(ref protocolChecks, false, "invalid length did not throw"); }
    catch (ProtocolException ex) when (ex.Message == "invalid_length") { protocolChecks++; }
    Console.WriteLine($"PASS protocol eof ({protocolChecks} checks)");
    return;
}

var mailbox = new SnapshotMailbox();
ObservationV1Snapshot currentV1 = null;
ObservationV2Snapshot currentV2 = null;
SnapshotBundle currentBundle = null;

ObservationV1Snapshot Make(ulong session, ulong seq, bool usable, ObservationQualityFacts quality = null)
{
    var values = Enumerable.Range(0, 2755).Select(i => i / 4096f).ToArray();
    for (int i = 2746; i < 2755; i++) values[i] = usable ? 1 : 0;
    return new(values, Enumerable.Repeat(usable ? "" : "synthetic_invalid", 9).ToArray(),
        new(ObservationV1Assembler.SchemaVersion, session, seq, 123, new(32, 48), null, "synthetic", usable, usable, quality), false);
}

// 合成 V2：内部构造函数与 Observation/*.cs 同程序集（csproj 通过 glob 编译），测试可直接构造。
// 向量自身满足 observation-v2-1 的 flag/one-hot/mask 自洽规则，Python 严格解码器也可校验。
ObservationV2Snapshot MakeV2(ulong session, ulong seq, uint tick, ObservationQualityFacts quality = null)
{
    quality ??= MakeQuality();
    var values = new float[ObservationV2Assembler.Dimension];
    // quality_flags：10 组 × 7 标志，read_ok/support_known/present 置 1，与 MakeQuality 的 Ok/known/present 一致。
    for (int group = 0; group < ObservationQualityGroups.Count; group++)
    {
        values[7 * group + 0] = 1f; // read_ok
        values[7 * group + 3] = 1f; // support_known
        values[7 * group + 6] = 1f; // present
    }
    values[70] = 1.5f; values[71] = -2.5f; values[72] = 0.75f; // player_values：非二值，验证 float32 大端
    values[96] = 1f;  // weapon_onehot: category empty
    values[106] = 1f; // weapon_onehot: mode unknown
    values[117] = 1f; // weapon_ammo: not_required
    return MakeV2Raw(values, MakeV2Metadata(session, seq, tick, ObservationV2Assembler.SchemaVersion, quality));
}

ObservationV2Snapshot MakeV2Raw(float[] values, ObservationV2Metadata metadata) =>
    new(values, Enumerable.Repeat("", ObservationV2Assembler.Groups.Count).ToArray(), metadata);

ObservationV2Metadata MakeV2Metadata(ulong session, ulong seq, uint tick, string schema = null, ObservationQualityFacts quality = null) =>
    new(schema ?? ObservationV2Assembler.SchemaVersion, session, seq, tick, new ObservationPoint(32, 48),
        null, "synthetic", true, true, false, quality ?? MakeQuality());

ObservationQualityFacts MakeQuality()
{
    var groups = new ObservationGroupFacts[ObservationQualityGroups.Count];
    for (int i = 0; i < groups.Length; i++) groups[i] = ObservationGroupFacts.Ok(true);
    return new ObservationQualityFacts
    {
        Groups = groups,
        CaptureFault = false,
        CaptureFaultCodes = Array.Empty<string>(),
        Alive = true,
        InputAvailable = true,
        LifecycleNormal = true,
        FingerprintVersion = "equipment-v1",
        FingerprintValue = "equipment-v1:0000",
        Weapon = new WeaponQualityFacts
        {
            ReadOk = true, MeasurementValid = true, MeasurementReasonCodes = Array.Empty<string>(),
            ProfileId = "synthetic", ProfileMatches = true, ProfileDifferences = Array.Empty<ProfileDifference>(),
        },
        Movement = new MovementQualityFacts
        {
            ReadOk = true, FieldKnown = Enumerable.Repeat(true, 12).ToArray(),
            SupportedSources = Array.Empty<string>(), UnsupportedSources = Array.Empty<string>(), ReasonCodes = Array.Empty<string>(),
        },
        Terrain = new CellQualitySummary(289, 289, 0, 0),
        Environment = new CellQualitySummary(289, 289, 0, 0),
        Target = new TargetQualityFacts { ReadOk = true, ScanComplete = true, Present = false },
        Projectiles = new ProjectileQualityFacts { ReadOk = true, CoverageComplete = true, UnsupportedCount = 0, Overflow = false },
        InvalidGroupReasons = new string[10],
    };
}

static void Check(ref int count, bool ok, string message)
{
    if (!ok) throw new Exception(message);
    count++;
}

static int JsonLength(byte[] payload) => (int)BinaryPrimitives.ReadUInt32BigEndian(payload);

static JsonElement ParseJson(byte[] payload, int jsonLength) =>
    JsonDocument.Parse(payload.AsMemory(4, jsonLength)).RootElement.Clone();

static void ExpectProtocolException(Action action, string expectedCode, string label)
{
    try { action(); }
    catch (ProtocolException ex) when (ex.Message == expectedCode) { return; }
    catch (Exception ex) { throw new Exception(label + " threw " + ex.GetType().Name + ": " + ex.Message); }
    throw new Exception(label + " did not throw");
}

static async Task<(byte Type, uint Id, byte[] Payload)> ReadResponseAsync(NetworkStream stream, int timeoutMs = 3000)
{
    using var cts = new CancellationTokenSource(timeoutMs);
    byte[] prefix = new byte[4];
    await stream.ReadExactlyAsync(prefix, cts.Token);
    int length = (int)BinaryPrimitives.ReadUInt32BigEndian(prefix);
    if (length < 6) throw new Exception("invalid response length " + length);
    byte[] body = new byte[length];
    await stream.ReadExactlyAsync(body, cts.Token);
    byte[] payload = new byte[length - 6];
    Array.Copy(body, 6, payload, 0, payload.Length);
    return (body[1], BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(2)), payload);
}

if (args.Contains("--self-test"))
{
    // 真正的服务端 accept 路径：连接前授权及未完成动作均不能被新连接继承。
    var authority = new RemoteActions();
    authority.Enable(); authority.Safety(true);
    string authWorld = JsonSerializer.SerializeToElement(authority.Info("s")).GetProperty("action_world_id").GetString();
    authority.Submit(authWorld, 1, false, 30);
    var releaseRequested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var releaseComplete = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    using (var authServer = new BridgeServer(mailbox, _ => { }, 0, 3000, authority,
        token => { releaseRequested.TrySetResult(true); return releaseComplete.Task.WaitAsync(token); }))
    {
        authServer.Start();
        using var authClient = new TcpClient();
        await authClient.ConnectAsync(IPAddress.Loopback, authServer.Port);
        var authStream = authClient.GetStream();
        await authStream.WriteAsync(BridgeProtocol.Frame(10, 1, Array.Empty<byte>(), 2));
        await releaseRequested.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(20);
        if (authStream.DataAvailable) throw new Exception("request served before main-thread release");
        releaseComplete.TrySetResult(true);
        var authResponse = await ReadResponseAsync(authStream);
        var authStatus = JsonDocument.Parse(authResponse.Payload).RootElement;
        if (authStatus.GetProperty("enabled").GetBoolean() || authority.Tick(out _, out _)
            || authStatus.GetProperty("reason").GetString() != "new_connection")
            throw new Exception("new connection inherited authorization/input");
        authority.Enable(); authority.Safety(true);
        await authStream.WriteAsync(BridgeProtocol.Frame(10, 2, Array.Empty<byte>(), 2));
        authResponse = await ReadResponseAsync(authStream);
        if (!JsonDocument.Parse(authResponse.Payload).RootElement.GetProperty("enabled").GetBoolean())
            throw new Exception("post-connect manual enable failed");
        authServer.Dispose();
        await authServer.Completion.WaitAsync(TimeSpan.FromSeconds(3));
    }
    Console.WriteLine("PASS new connection revokes authority, waits for main-thread release, cancels pending input, accepts later manual enable (4 checks)");
    using (var stalledServer = new BridgeServer(mailbox, _ => { }, 0, 50, authority,
        token => Task.Delay(Timeout.Infinite, token)))
    {
        stalledServer.Start();
        using var stalledClient = new TcpClient();
        await stalledClient.ConnectAsync(IPAddress.Loopback, stalledServer.Port);
        using var deadline = new CancellationTokenSource(3000);
        byte[] probe = new byte[1];
        if (await stalledClient.GetStream().ReadAsync(probe, deadline.Token) != 0 || authority.Enabled)
            throw new Exception("release timeout did not close/revoke session");
        stalledServer.Dispose();
        await stalledServer.Completion.WaitAsync(TimeSpan.FromSeconds(3));
    }
    Console.WriteLine("PASS main-thread release timeout closes connection and revokes (1 check)");
    // ---- 既有 4 项 mailbox 检查保持 ----
    var first = Make(1, 1, true);
    var second = Make(2, 2, false);
    mailbox.Publish(first);
    var copy = first.CopyVector(); copy[0] = 99;
    if (first[0] != 0) throw new Exception("snapshot alias");
    var writer = Task.Run(() => { for (int i = 0; i < 100000; i++) mailbox.Publish(i % 2 == 0 ? first : second); });
    for (int i = 0; i < 100000; i++)
    {
        var s = mailbox.Read();
        if (s != null && ((s.Metadata.WorldSessionId == 1) != (s[2746] == 1))) throw new Exception("torn snapshot");
    }
    await writer;
    mailbox.Publish(first); await Task.Delay(550);
    if (mailbox.Read() != null) throw new Exception("stale snapshot");
    mailbox.Publish((ObservationV1Snapshot)null);
    if (mailbox.Read() != null) throw new Exception("clear failed");
    Console.WriteLine("PASS mailbox concurrent publication, copy isolation, expiry, clear (4 checks)");

    int checks = 0;
    var quality = MakeQuality();

    // ---- V1：quality 扩展键只追加、旧键字节不变 ----
    var v1Plain = Make(1, 1, true);
    var v1Extended = Make(1, 1, true, quality);
    byte[] v1PlainPayload = BridgeProtocol.EncodeSnapshot(v1Plain, "0123456789abcdef0123456789abcdef");
    byte[] v1ExtPayload = BridgeProtocol.EncodeSnapshot(v1Extended, "0123456789abcdef0123456789abcdef");
    int plainJson = JsonLength(v1PlainPayload), extJson = JsonLength(v1ExtPayload);
    Check(ref checks, v1PlainPayload.Length == 4 + plainJson + 2755 * 4, "v1 plain payload length");
    Check(ref checks, v1ExtPayload.Length == 4 + extJson + 2755 * 4, "v1 extended payload length");
    Check(ref checks, extJson > plainJson, "v1 extension adds keys");
    // 除旧对象收尾 '}' 与追加的扩展外，旧 JSON 字节完全一致（键名/顺序/类型/数值不变）。
    bool prefixSame = true;
    for (int i = 0; i < plainJson - 2; i++) if (v1PlainPayload[4 + i] != v1ExtPayload[4 + i]) { prefixSame = false; break; }
    Check(ref checks, prefixSame, "v1 legacy json bytes unchanged");
    Check(ref checks, v1ExtPayload[4 + plainJson - 2] != (byte)',' && v1ExtPayload[4 + plainJson - 1] == (byte)',', "v1 extension appended after legacy object");
    var v1Json = ParseJson(v1ExtPayload, extJson);
    string[] oldV1Keys =
    {
        "transport_instance_id", "schema_version", "world_session_id", "sample_sequence", "game_tick",
        "player_center_world", "target_identity", "active_profile_id", "profile_matches", "sample_usable",
        "capture_fault", "invalid_reasons", "dtype", "dimension", "fields",
    };
    var v1Names = v1Json.EnumerateObject().Select(p => p.Name).ToArray();
    Check(ref checks, v1Names.Length == oldV1Keys.Length + 2, "v1 json key count");
    Check(ref checks, v1Names.Take(oldV1Keys.Length).SequenceEqual(oldV1Keys), "v1 legacy key order");
    Check(ref checks, v1Names[^2] == "quality_schema" && v1Names[^1] == "quality", "v1 extension keys appended");
    Check(ref checks, v1Json.GetProperty("schema_version").GetString() == ObservationV1Assembler.SchemaVersion, "v1 schema");
    Check(ref checks, v1Json.GetProperty("dimension").GetInt32() == 2755, "v1 dimension");
    Check(ref checks, v1Json.GetProperty("dtype").GetString() == "float32-be", "v1 dtype");
    Check(ref checks, v1Json.GetProperty("fields").GetArrayLength() == ObservationV1Assembler.Fields.Count, "v1 fields count");
    Check(ref checks, v1Json.GetProperty("invalid_reasons").GetArrayLength() == 9, "v1 invalid_reasons length");
    Check(ref checks, v1Json.GetProperty("transport_instance_id").GetString() == "0123456789abcdef0123456789abcdef", "v1 transport id");
    Check(ref checks, v1Json.GetProperty("quality_schema").GetString() == "observation-quality-1", "v1 quality_schema");
    var v1Quality = v1Json.GetProperty("quality");
    string[] qualityKeys = { "capture_fault", "capture_fault_codes", "context", "fingerprint", "groups", "weapon", "movement", "terrain", "environment", "target", "projectiles" };
    Check(ref checks, v1Quality.EnumerateObject().Select(p => p.Name).SequenceEqual(qualityKeys), "quality key set/order");
    Check(ref checks, !v1Quality.GetProperty("capture_fault").GetBoolean(), "quality capture_fault");
    Check(ref checks, v1Quality.GetProperty("capture_fault_codes").GetArrayLength() == 0, "quality capture_fault_codes");
    var qContext = v1Quality.GetProperty("context");
    Check(ref checks, qContext.GetProperty("alive").GetBoolean() && qContext.GetProperty("input_available").GetBoolean() && qContext.GetProperty("lifecycle_normal").GetBoolean(), "quality context");
    var qFingerprint = v1Quality.GetProperty("fingerprint");
    Check(ref checks, qFingerprint.GetProperty("version").GetString() == "equipment-v1" && qFingerprint.GetProperty("value").GetString() == "equipment-v1:0000", "quality fingerprint");
    string[] groupNames = ObservationQualityGroups.Names.ToArray();
    var qGroups = v1Quality.GetProperty("groups");
    Check(ref checks, qGroups.EnumerateObject().Select(p => p.Name).SequenceEqual(groupNames), "quality groups order");
    bool groupShape = true;
    foreach (var g in qGroups.EnumerateObject())
    {
        var v = g.Value;
        if (v.GetProperty("read_status").GetString() != "ok" || v.GetProperty("support_status").GetString() != "known"
            || !v.GetProperty("present").GetBoolean() || v.GetProperty("reason_codes").GetArrayLength() != 0) groupShape = false;
    }
    Check(ref checks, groupShape, "quality group shape");
    var qWeapon = v1Quality.GetProperty("weapon");
    Check(ref checks, qWeapon.GetProperty("read_ok").GetBoolean() && qWeapon.GetProperty("measurement_valid").GetBoolean()
        && qWeapon.GetProperty("profile_id").GetString() == "synthetic" && qWeapon.GetProperty("profile_matches").GetBoolean()
        && qWeapon.GetProperty("measurement_reason_codes").GetArrayLength() == 0 && qWeapon.GetProperty("profile_differences").GetArrayLength() == 0, "quality weapon");
    var qMovement = v1Quality.GetProperty("movement");
    Check(ref checks, qMovement.GetProperty("read_ok").GetBoolean() && qMovement.GetProperty("field_known").GetArrayLength() == 12
        && qMovement.GetProperty("field_known").EnumerateArray().All(x => x.GetBoolean()), "quality movement");
    var qTerrain = v1Quality.GetProperty("terrain");
    Check(ref checks, qTerrain.GetProperty("cells_total").GetInt32() == 289 && qTerrain.GetProperty("cells_known").GetInt32() == 289
        && qTerrain.GetProperty("cells_unknown").GetInt32() == 0 && qTerrain.GetProperty("cells_error").GetInt32() == 0, "quality terrain");
    var qEnvironment = v1Quality.GetProperty("environment");
    Check(ref checks, qEnvironment.GetProperty("cells_total").GetInt32() == 289 && qEnvironment.GetProperty("cells_known").GetInt32() == 289, "quality environment");
    var qTarget = v1Quality.GetProperty("target");
    Check(ref checks, qTarget.GetProperty("read_ok").GetBoolean() && qTarget.GetProperty("scan_complete").GetBoolean() && !qTarget.GetProperty("present").GetBoolean(), "quality target");
    var qProjectiles = v1Quality.GetProperty("projectiles");
    Check(ref checks, qProjectiles.GetProperty("read_ok").GetBoolean() && qProjectiles.GetProperty("coverage_complete").GetBoolean()
        && qProjectiles.GetProperty("unsupported_count").GetInt32() == 0 && !qProjectiles.GetProperty("overflow").GetBoolean(), "quality projectiles");
    // 无质量事实快照：两个扩展键整段省略，旧 payload 结构不变。
    var v1PlainJson = ParseJson(v1PlainPayload, plainJson);
    Check(ref checks, !v1PlainJson.TryGetProperty("quality_schema", out _) && !v1PlainJson.TryGetProperty("quality", out _), "v1 extension omitted when null");
    var v1PlainNames = v1PlainJson.EnumerateObject().Select(p => p.Name).ToArray();
    Check(ref checks, v1PlainNames.SequenceEqual(oldV1Keys), "v1 plain keys exactly legacy");
    Console.WriteLine($"PASS V1 quality extension appended, legacy keys/types unchanged ({checks} checks)");

    // ---- V2：payload 布局 / 元数据 / 36 字段 / 3487 float32 大端 ----
    checks = 0;
    var v2 = MakeV2(7, 11, 123);
    const string instanceId = "0123456789abcdef0123456789abcdef";
    byte[] v2Payload = BridgeProtocol.EncodeV2Snapshot(v2, instanceId);
    int v2Json = JsonLength(v2Payload);
    Check(ref checks, v2Payload.Length == 4 + v2Json + ObservationV2Assembler.Dimension * 4, "v2 payload length 4+json+3487*4");
    Check(ref checks, ObservationV2Assembler.Dimension == 3487, "v2 dimension constant 3487");
    var v2JsonElement = ParseJson(v2Payload, v2Json);
    Check(ref checks, v2JsonElement.GetProperty("transport_instance_id").GetString() == instanceId, "v2 transport id");
    Check(ref checks, v2JsonElement.GetProperty("schema_version").GetString() == "observation-v2-1", "v2 schema");
    Check(ref checks, v2JsonElement.GetProperty("dtype").GetString() == "float32-be", "v2 dtype");
    Check(ref checks, v2JsonElement.GetProperty("dimension").GetInt32() == 3487, "v2 json dimension");
    Check(ref checks, v2JsonElement.GetProperty("world_session_id").GetUInt64() == 7, "v2 world_session_id");
    Check(ref checks, v2JsonElement.GetProperty("sample_sequence").GetUInt64() == 11, "v2 sample_sequence");
    Check(ref checks, v2JsonElement.GetProperty("game_tick").GetUInt32() == 123, "v2 game_tick");
    var center = v2JsonElement.GetProperty("player_center_world");
    Check(ref checks, center.GetArrayLength() == 2 && center[0].GetSingle() == 32 && center[1].GetSingle() == 48, "v2 player_center_world");
    Check(ref checks, v2JsonElement.GetProperty("target_identity").ValueKind == JsonValueKind.Null, "v2 target_identity null");
    Check(ref checks, v2JsonElement.GetProperty("active_profile_id").GetString() == "synthetic", "v2 active_profile_id");
    Check(ref checks, v2JsonElement.GetProperty("legacy_sample_usable").GetBoolean(), "v2 legacy_sample_usable");
    Check(ref checks, v2JsonElement.GetProperty("legacy_profile_matches").GetBoolean(), "v2 legacy_profile_matches");
    Check(ref checks, !v2JsonElement.GetProperty("legacy_capture_fault").GetBoolean(), "v2 legacy_capture_fault");
    Check(ref checks, v2JsonElement.GetProperty("invalid_reasons").GetArrayLength() == 10, "v2 invalid_reasons length 10");
    Check(ref checks, v2JsonElement.GetProperty("quality_schema").GetString() == "observation-quality-1", "v2 quality_schema");
    var v2Quality = v2JsonElement.GetProperty("quality");
    Check(ref checks, v2Quality.GetProperty("groups").EnumerateObject().Count() == 10, "v2 quality groups 10");
    // 36 个粗粒度字段可读性；精确 name/offset/length 见后续独立期望表。
    var fields = v2JsonElement.GetProperty("fields");
    Check(ref checks, fields.GetArrayLength() == 36, "v2 fields count 36");
    Check(ref checks, fields[0].GetProperty("name").GetString() == "quality_flags" && fields[0].GetProperty("offset").GetInt32() == 0 && fields[0].GetProperty("length").GetInt32() == 70, "v2 first field");
    var lastField = fields[35];
    Check(ref checks, lastField.GetProperty("name").GetString() == "projectile_hazard_unknown" && lastField.GetProperty("offset").GetInt32() == 3486 && lastField.GetProperty("length").GetInt32() == 1, "v2 last field");
    // 独立期望表（来自 .ai-scratch/p03-t04/spec/layout-v2.json，测试不读 C# 常量），逐一核对并验证连续覆盖。
    (string Name, int Offset, int Length)[] expectedFields =
    {
        ("quality_flags", 0, 70),
        ("player_values", 70, 6), ("player_masks", 76, 6),
        ("target_values", 82, 5), ("target_masks", 87, 5),
        ("aim_values", 92, 2), ("aim_masks", 94, 2),
        ("weapon_onehot", 96, 11), ("weapon_values", 107, 10), ("weapon_ammo", 117, 4), ("weapon_masks", 121, 10),
        ("buff_values", 131, 25),
        ("hook_values", 156, 6), ("hook_masks", 162, 6),
        ("movement_values", 168, 12), ("movement_masks", 180, 12),
        ("terrain_solid", 192, 289), ("terrain_platform", 481, 289), ("terrain_liquid", 770, 1156),
        ("terrain_geometry_known", 1926, 289), ("terrain_geometry_error", 2215, 289),
        ("terrain_center_offset", 2504, 2), ("terrain_center_offset_mask", 2506, 2),
        ("terrain_support_drop", 2508, 17), ("terrain_support_found", 2525, 17), ("terrain_support_known", 2542, 17),
        ("environment_hazard", 2559, 289), ("environment_hazard_known", 2848, 289), ("environment_hazard_error", 3137, 289),
        ("environment_breath_ratio", 3426, 1), ("environment_breath_mask", 3427, 1),
        ("projectile_slots", 3428, 48), ("projectile_slots_present", 3476, 8),
        ("projectile_overflow", 3484, 1), ("projectile_coverage_complete", 3485, 1), ("projectile_hazard_unknown", 3486, 1),
    };
    var jsonFields = fields.EnumerateArray().Select(f => (Name: f.GetProperty("name").GetString(), Offset: f.GetProperty("offset").GetInt32(), Length: f.GetProperty("length").GetInt32())).ToArray();
    Check(ref checks, jsonFields.SequenceEqual(expectedFields), "v2 fields exact name/offset/length vs layout-v2.json");
    int expectedNext = 0;
    bool contiguous = true;
    foreach (var f in expectedFields) { if (f.Offset != expectedNext) contiguous = false; expectedNext = f.Offset + f.Length; }
    Check(ref checks, contiguous && expectedNext == 3487, "v2 fields contiguous cover 3487");
    // 3487 个 float32 大端逐一解码；值与 CopyVector 一致（同时验证索引与字节序）。
    float[] decoded = new float[3487];
    for (int i = 0; i < decoded.Length; i++)
        decoded[i] = BinaryPrimitives.ReadSingleBigEndian(v2Payload.AsSpan(4 + v2Json + 4 * i));
    Check(ref checks, v2Payload.Length == 4 + v2Json + decoded.Length * 4, "v2 float section covers 3487 slots");
    Check(ref checks, decoded.SequenceEqual(v2.CopyVector()), "v2 3487 floats decode big-endian round-trip");
    Check(ref checks, decoded[70] == 1.5f && decoded[71] == -2.5f && decoded[72] == 0.75f
        && decoded[96] == 1f && decoded[106] == 1f && decoded[117] == 1f && decoded[3486] == 0f, "v2 float endianness and known values");
    bool flagsConsistent = true;
    for (int group = 0; group < 10; group++)
        if (decoded[7 * group] != 1f || decoded[7 * group + 3] != 1f || decoded[7 * group + 6] != 1f) flagsConsistent = false;
    Check(ref checks, flagsConsistent, "v2 quality_flags consistent with quality groups");
    Console.WriteLine($"PASS V2 payload metadata/36 fields/3487 float32-be ({checks} checks)");

    // ---- V2：非法快照实测拒绝 ----
    checks = 0;
    var badValues = MakeV2(1, 1, 0).CopyVector();
    badValues[17] = float.NaN;
    ExpectProtocolException(() => BridgeProtocol.EncodeV2Snapshot(MakeV2Raw(badValues, MakeV2Metadata(1, 1, 0)), instanceId), "invalid_snapshot", "v2 NaN");
    badValues[17] = float.PositiveInfinity;
    ExpectProtocolException(() => BridgeProtocol.EncodeV2Snapshot(MakeV2Raw(badValues, MakeV2Metadata(1, 1, 0)), instanceId), "invalid_snapshot", "v2 +Infinity");
    badValues[17] = float.NegativeInfinity;
    ExpectProtocolException(() => BridgeProtocol.EncodeV2Snapshot(MakeV2Raw(badValues, MakeV2Metadata(1, 1, 0)), instanceId), "invalid_snapshot", "v2 -Infinity");
    ExpectProtocolException(() => BridgeProtocol.EncodeV2Snapshot(MakeV2Raw(Enumerable.Repeat(0f, 3487).ToArray(), MakeV2Metadata(1, 1, 0, "observation-v2-0")), instanceId), "invalid_snapshot", "v2 schema mismatch");
    ExpectProtocolException(() => BridgeProtocol.EncodeV2Snapshot(MakeV2Raw(Enumerable.Repeat(0f, 3487).ToArray(), new ObservationV2Metadata(ObservationV2Assembler.SchemaVersion, 1, 1, 0, new ObservationPoint(0, 0), null, "", true, true, false, null)), instanceId), "invalid_snapshot", "v2 missing quality");
    checks = 5;
    Console.WriteLine($"PASS V2 non-finite/schema/quality rejected ({checks} checks)");

    // ---- mailbox：V1/V2 同 Tick bundle、legacy 重载、清空、500ms 新鲜度 ----
    checks = 0;
    var bundleV1 = Make(5, 5, true, quality);
    var bundleV2 = MakeV2(5, 5, 55);
    var bundle = new SnapshotBundle(bundleV1, bundleV2);
    mailbox.Publish(bundle);
    Check(ref checks, ReferenceEquals(mailbox.Read(), bundleV1), "bundle read v1 same-tick");
    Check(ref checks, ReferenceEquals(mailbox.ReadV2(), bundleV2), "bundle read v2 same-tick");
    mailbox.Publish(bundleV1); // 既有重载：V2 置 null
    Check(ref checks, ReferenceEquals(mailbox.Read(), bundleV1), "legacy overload publishes v1");
    Check(ref checks, mailbox.ReadV2() == null, "legacy overload clears v2");
    mailbox.Publish(bundle);
    await Task.Delay(320);
    mailbox.Publish(bundle); // 同一 bundle 重读不得延长寿命
    await Task.Delay(320);
    Check(ref checks, mailbox.Read() == null && mailbox.ReadV2() == null, "same bundle republish does not extend freshness");
    mailbox.Publish(bundle);
    await Task.Delay(550);
    Check(ref checks, mailbox.Read() == null && mailbox.ReadV2() == null, "bundle expires after 500ms");
    mailbox.Publish((SnapshotBundle)null);
    Check(ref checks, mailbox.Read() == null && mailbox.ReadV2() == null, "null bundle clears both");
    mailbox.Publish((ObservationV1Snapshot)null); // 既有 Publish(null) 语义
    Check(ref checks, mailbox.Read() == null && mailbox.ReadV2() == null, "legacy null clears both");
    Console.WriteLine($"PASS mailbox V1+V2 bundle publish/read/legacy/freshness ({checks} checks)");

    // ---- BridgeServer：type 3 -> 132，无快照 -> 130，V1 路径不变 ----
    checks = 0;
    using var server = new BridgeServer(mailbox, _ => { }, 0, 500, new RemoteActions());
    server.Start();
    mailbox.Publish(new SnapshotBundle(bundleV1, bundleV2));
    using (var client = new TcpClient())
    {
        await client.ConnectAsync(IPAddress.Loopback, server.Port);
        var stream = client.GetStream();
        await stream.WriteAsync(BridgeProtocol.Frame(BridgeProtocol.GetObservationV2, 3, Array.Empty<byte>()));
        var v2Response = await ReadResponseAsync(stream);
        Check(ref checks, v2Response.Type == 132, "type 3 response is 132");
        Check(ref checks, v2Response.Id == 3, "v2 response echoes request id");
        int respJson = JsonLength(v2Response.Payload);
        Check(ref checks, v2Response.Payload.Length == 4 + respJson + 3487 * 4, "v2 response payload length");
        var respV2 = ParseJson(v2Response.Payload, respJson);
        Check(ref checks, respV2.GetProperty("schema_version").GetString() == "observation-v2-1"
            && respV2.GetProperty("dimension").GetInt32() == 3487, "v2 response schema/dimension");
        string transportId = respV2.GetProperty("transport_instance_id").GetString();
        Check(ref checks, transportId?.Length == 32, "v2 response transport id 32 hex");
        float[] respVector = new float[3487];
        for (int i = 0; i < respVector.Length; i++)
            respVector[i] = BinaryPrimitives.ReadSingleBigEndian(v2Response.Payload.AsSpan(4 + respJson + 4 * i));
        Check(ref checks, respVector.SequenceEqual(bundleV2.CopyVector()), "v2 response 3487 floats match published bundle");

        // 同一 bundle 的 V1 路径：129 + quality 扩展键 + 旧键，float 段不变。
        await stream.WriteAsync(BridgeProtocol.Frame(BridgeProtocol.GetObservation, 4, Array.Empty<byte>()));
        var v1Response = await ReadResponseAsync(stream);
        Check(ref checks, v1Response.Type == 129, "type 1 response still 129");
        int v1RespJson = JsonLength(v1Response.Payload);
        Check(ref checks, v1Response.Payload.Length == 4 + v1RespJson + 2755 * 4, "v1 response payload length");
        var respV1 = ParseJson(v1Response.Payload, v1RespJson);
        Check(ref checks, respV1.GetProperty("schema_version").GetString() == ObservationV1Assembler.SchemaVersion, "v1 response schema unchanged");
        Check(ref checks, respV1.GetProperty("quality_schema").GetString() == "observation-quality-1", "v1 response has quality extension");
        Check(ref checks, respV1.GetProperty("transport_instance_id").GetString() == transportId, "v1/v2 same server instance id");
        Check(ref checks, BinaryPrimitives.ReadSingleBigEndian(v1Response.Payload.AsSpan(4 + v1RespJson)) == 0f, "v1 response float section decodes");

        // 无快照 -> 130（空 payload），V2/V1 均为既有 NoSnapshot 语义。
        mailbox.Publish((SnapshotBundle)null);
        await stream.WriteAsync(BridgeProtocol.Frame(BridgeProtocol.GetObservationV2, 5, Array.Empty<byte>()));
        var noneV2 = await ReadResponseAsync(stream);
        Check(ref checks, noneV2.Type == 130 && noneV2.Id == 5 && noneV2.Payload.Length == 0, "no snapshot -> 130 empty (v2)");
        await stream.WriteAsync(BridgeProtocol.Frame(BridgeProtocol.GetObservation, 6, Array.Empty<byte>()));
        var noneV1 = await ReadResponseAsync(stream);
        Check(ref checks, noneV1.Type == 130 && noneV1.Id == 6 && noneV1.Payload.Length == 0, "no snapshot -> 130 empty (v1)");

        // legacy V1-only 发布：V2 请求仍 130，V1 请求 129 且不带 quality 扩展。
        mailbox.Publish(Make(9, 9, true));
        await stream.WriteAsync(BridgeProtocol.Frame(BridgeProtocol.GetObservationV2, 7, Array.Empty<byte>()));
        Check(ref checks, (await ReadResponseAsync(stream)).Type == 130, "v1-only publish -> v2 130");
        await stream.WriteAsync(BridgeProtocol.Frame(BridgeProtocol.GetObservation, 8, Array.Empty<byte>()));
        var legacyV1 = await ReadResponseAsync(stream);
        Check(ref checks, legacyV1.Type == 129, "v1-only publish -> v1 129");
        var legacyJson = ParseJson(legacyV1.Payload, JsonLength(legacyV1.Payload));
        Check(ref checks, !legacyJson.TryGetProperty("quality_schema", out _), "v1-only publish omits quality extension");
    }
    server.Dispose();
    try { await server.Completion.WaitAsync(TimeSpan.FromSeconds(2)); } catch (TimeoutException) { }
    Console.WriteLine($"PASS TCP type3->132, none->130, v1 path unchanged ({checks} checks)");
    return;
}

var actions = new RemoteActions();
using var server2 = new BridgeServer(mailbox, _ => { }, 0, 350, actions);
server2.Start();
Console.WriteLine(server2.Port);
using var cancellation = new CancellationTokenSource();
var publisher = Task.Run(async () =>
{
    while (!cancellation.IsCancellationRequested)
    {
        mailbox.Publish(Volatile.Read(ref currentBundle));
        await Task.Delay(10);
    }
});
string line;
while ((line = Console.ReadLine()) != null && line != "stop")
{
    if (line.StartsWith("action:"))
    {
        switch (line)
        {
            case "action:enable": actions.Enable(); actions.Safety(true); break;
            case "action:tick": actions.Safety(true); actions.Tick(out _, out _); break;
            case "action:unsafe": actions.Safety(false); break;
            case "action:emergency": actions.Disable("emergency_stop"); break;
            case "action:world": actions.NewWorld(); break;
            case "action:safe": actions.Safety(true); break;
        }
        Console.WriteLine("ready"); continue;
    }
    var parts = line.Split(' ');
    ObservationV1Snapshot nextV1;
    ObservationV2Snapshot nextV2;
    if (parts[0] == "v2" && parts.Length >= 4)
    {
        // 新增命令：同一 Tick 发布 V1+V2 bundle。
        ulong session = ulong.Parse(parts[1]), seq = ulong.Parse(parts[2]);
        nextV1 = Make(session, seq, parts[3] == "true", MakeQuality());
        nextV2 = MakeV2(session, seq, 123);
    }
    else
    {
        nextV1 = parts[0] == "none" ? null : Make(ulong.Parse(parts[0]), ulong.Parse(parts[1]), parts[2] == "true");
        nextV2 = null;
    }
    currentV1 = nextV1; currentV2 = nextV2;
    Volatile.Write(ref currentBundle, nextV1 == null && nextV2 == null ? null : new SnapshotBundle(nextV1, nextV2));
    await Task.Delay(30);
    Console.WriteLine("ready");
}
cancellation.Cancel(); await publisher;
server2.Dispose(); await server2.Completion.WaitAsync(TimeSpan.FromSeconds(2));
