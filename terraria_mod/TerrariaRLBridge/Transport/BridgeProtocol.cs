using System;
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
    public const byte Version = 1, GetObservation = 1, Goodbye = 2,
        Observation = 129, NoSnapshot = 130, GoodbyeAck = 131, Error = 255;

    public static async Task<byte[]> ReadAsync(Stream stream, CancellationToken token)
    {
        byte[] prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, token);
        uint length = BinaryPrimitives.ReadUInt32BigEndian(prefix);
        if (length < 6 || length > MaxBody) throw new ProtocolException("invalid_length");
        byte[] body = new byte[(int)length];
        await stream.ReadExactlyAsync(body, token);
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
}
