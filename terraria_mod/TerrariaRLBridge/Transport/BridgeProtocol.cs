using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TerrariaRLBridge.Observation;

namespace TerrariaRLBridge.Transport;

public sealed class ProtocolException : Exception
{
    public ProtocolException(string code) : base(code) { }
}

public static class BridgeProtocol
{
    public const int MaxBody = 65536;
    public const byte Version = 1, GetObservation = 1, Goodbye = 2, GetObservationV2 = 3,
        Observation = 129, NoSnapshot = 130, GoodbyeAck = 131, ObservationV2 = 132, Error = 255;

    public static async Task<byte[]> ReadAsync(Stream stream, CancellationToken token)
    {
        // 帧边界上的 0 字节读取是对端正常关闭（训练进程退出），不是协议错误；
        // 只有帧头/帧体读到一半才抛异常，避免把正常断开记录成 EndOfStreamException。
        byte[] prefix = new byte[4];
        int read = await stream.ReadAsync(prefix.AsMemory(0, 4), token);
        if (read == 0) return null;
        while (read < 4)
        {
            int more = await stream.ReadAsync(prefix.AsMemory(read, 4 - read), token);
            if (more == 0) throw new EndOfStreamException("truncated_frame_header");
            read += more;
        }
        uint length = BinaryPrimitives.ReadUInt32BigEndian(prefix);
        if (length < 6 || length > MaxBody) throw new ProtocolException("invalid_length");
        byte[] body = new byte[(int)length];
        read = 0;
        while (read < body.Length)
        {
            int more = await stream.ReadAsync(body.AsMemory(read), token);
            if (more == 0) throw new EndOfStreamException("truncated_frame_body");
            read += more;
        }
        if (body[0] != Version && body[0] != 2) throw new ProtocolException("unsupported_version");
        return body;
    }

    public static byte[] Frame(byte type, uint id, byte[] payload, byte version = Version)
    {
        int length = checked(6 + payload.Length);
        if (length > MaxBody) throw new ProtocolException("invalid_length");
        byte[] result = new byte[4 + length];
        BinaryPrimitives.WriteUInt32BigEndian(result, (uint)length);
        result[4] = version; result[5] = type;
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(6), id);
        payload.CopyTo(result, 10);
        return result;
    }

    public static byte[] EncodeSnapshot(ObservationV1Snapshot snapshot, string transportInstanceId)
    {
        var m = snapshot.Metadata;
        if (m.SchemaVersion != ObservationV1Assembler.SchemaVersion || snapshot.Dimension != 2755)
            throw new ProtocolException("invalid_snapshot");
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(new
        {
            transport_instance_id = transportInstanceId,
            schema_version = m.SchemaVersion, world_session_id = m.WorldSessionId,
            sample_sequence = m.SampleSequence, game_tick = m.GameTick,
            player_center_world = new[] { m.PlayerCenterWorld.X, m.PlayerCenterWorld.Y },
            target_identity = m.TargetIdentity, active_profile_id = m.ActiveProfileId,
            profile_matches = m.ProfileMatches, sample_usable = m.SampleUsable,
            capture_fault = snapshot.CaptureFault, invalid_reasons = snapshot.InvalidReasons,
            dtype = "float32-be", dimension = snapshot.Dimension,
            fields = ObservationV1Assembler.Fields.Select(f => new { name = f.Name, offset = f.Offset, length = f.Length })
        });
        // P03-T04：只在既有键之后追加两个扩展键，旧键名/类型/顺序不变；无质量事实时整段省略。
        if (m.Quality != null) metadata = AppendQualityExtension(metadata, m.Quality);
        byte[] payload = new byte[4 + metadata.Length + snapshot.Dimension * 4];
        BinaryPrimitives.WriteUInt32BigEndian(payload, (uint)metadata.Length);
        metadata.CopyTo(payload, 4);
        for (int i = 0; i < snapshot.Dimension; i++)
        {
            float value = snapshot[i];
            if (!float.IsFinite(value)) throw new ProtocolException("invalid_snapshot");
            BinaryPrimitives.WriteSingleBigEndian(payload.AsSpan(4 + metadata.Length + 4 * i), value);
        }
        return payload;
    }

    // P03-T04-B §6.2：4 字节大端 JSON 长度 + JSON UTF-8 + 3487 个 float32 大端。
    public static byte[] EncodeV2Snapshot(ObservationV2Snapshot snapshot, string transportInstanceId)
    {
        if (snapshot == null) throw new ProtocolException("invalid_snapshot");
        var m = snapshot.Metadata;
        if (m == null || m.SchemaVersion != ObservationV2Assembler.SchemaVersion || snapshot.Dimension != ObservationV2Assembler.Dimension)
            throw new ProtocolException("invalid_snapshot");
        // V2 元数据必须携带 observation-quality-1，否则 Python 端无法判定可信度。
        if (m.Quality == null) throw new ProtocolException("invalid_snapshot");
        if (!float.IsFinite(m.PlayerCenterWorld.X) || !float.IsFinite(m.PlayerCenterWorld.Y))
            throw new ProtocolException("invalid_snapshot");
        var invalidReasons = snapshot.InvalidReasons;
        if (invalidReasons == null || invalidReasons.Count != ObservationV2Assembler.Groups.Count)
            throw new ProtocolException("invalid_snapshot");
        var buffer = new ArrayBufferWriter<byte>(8192);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("transport_instance_id", transportInstanceId);
            writer.WriteString("schema_version", m.SchemaVersion);
            writer.WriteString("dtype", "float32-be");
            writer.WriteNumber("dimension", snapshot.Dimension);
            writer.WriteStartArray("fields");
            foreach (var f in ObservationV2Assembler.Fields)
            {
                writer.WriteStartObject();
                writer.WriteString("name", f.Name);
                writer.WriteNumber("offset", f.Offset);
                writer.WriteNumber("length", f.Length);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteNumber("world_session_id", m.WorldSessionId);
            writer.WriteNumber("sample_sequence", m.SampleSequence);
            writer.WriteNumber("game_tick", m.GameTick);
            writer.WriteStartArray("player_center_world");
            writer.WriteNumberValue(m.PlayerCenterWorld.X);
            writer.WriteNumberValue(m.PlayerCenterWorld.Y);
            writer.WriteEndArray();
            if (m.TargetIdentity == null) writer.WriteNull("target_identity");
            else writer.WriteString("target_identity", m.TargetIdentity);
            writer.WriteString("active_profile_id", m.ActiveProfileId ?? "");
            writer.WriteBoolean("legacy_sample_usable", m.LegacySampleUsable);
            writer.WriteBoolean("legacy_profile_matches", m.LegacyProfileMatches);
            writer.WriteBoolean("legacy_capture_fault", m.LegacyCaptureFault);
            writer.WriteStartArray("invalid_reasons");
            foreach (var reason in invalidReasons) writer.WriteStringValue(reason ?? "");
            writer.WriteEndArray();
            ObservationQualityJson.WriteExtension(writer, m.Quality);
            writer.WriteEndObject();
        }
        byte[] metadata = buffer.WrittenSpan.ToArray();
        byte[] payload = new byte[4 + metadata.Length + snapshot.Dimension * 4];
        BinaryPrimitives.WriteUInt32BigEndian(payload, (uint)metadata.Length);
        metadata.CopyTo(payload, 4);
        int offset = 4 + metadata.Length;
        for (int i = 0; i < snapshot.Dimension; i++)
        {
            float value = snapshot[i];
            if (!float.IsFinite(value)) throw new ProtocolException("invalid_snapshot");
            BinaryPrimitives.WriteSingleBigEndian(payload.AsSpan(offset + 4 * i), value);
        }
        return payload;
    }

    // 把 {"quality_schema":...,"quality":{...}} 拆为键值对，拼到既有对象末尾。
    private static byte[] AppendQualityExtension(byte[] json, ObservationQualityFacts quality)
    {
        var buffer = new ArrayBufferWriter<byte>(4096);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            ObservationQualityJson.WriteExtension(writer, quality);
            writer.WriteEndObject();
        }
        var written = buffer.WrittenSpan;
        if (written.Length < 2 || written[0] != (byte)'{' || written[^1] != (byte)'}')
            throw new ProtocolException("invalid_quality_extension");
        var extension = written[1..^1];
        byte[] result = new byte[json.Length + 1 + extension.Length];
        json.AsSpan(0, json.Length - 1).CopyTo(result);
        result[json.Length - 1] = (byte)',';
        extension.CopyTo(result.AsSpan(json.Length));
        result[^1] = (byte)'}';
        return result;
    }
}
