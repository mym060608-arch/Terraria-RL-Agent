using System;
using System.Linq;
using System.Text.Json;

namespace TerrariaRLBridge.Transport;

public static class ActionProtocol
{
    public static byte[] Handle(byte type, ReadOnlyMemory<byte> payload, RemoteActions actions, string instance)
    {
        object result;
        try
        {
            if (type == 10 && payload.Length == 0) result = actions.Info(instance);
            else if (type == 13 && payload.Length == 0) result = actions.ArenaInfo();
            else if (type == 11 || type == 12 || type == 14 || type == 15 || type == 14 || type == 15)
            {
                using var doc = JsonDocument.Parse(payload);
                var root = doc.RootElement;
                string[] keys = type == 14 ? new[] { "transport_instance_id", "action_world_id", "move_x", "jump", "ticks", "shoot", "aim", "dash" } : type == 15 ? new[] { "transport_instance_id", "action_world_id", "session_id", "round" } : type == 11 ? new[] { "transport_instance_id", "action_world_id", "move_x", "jump", "ticks" } : new[] { "transport_instance_id", "action_world_id" };
                var props = root.EnumerateObject().ToArray();
                if (props.Length != keys.Length || props.Select(p => p.Name).Distinct().Count() != keys.Length || props.Any(p => !keys.Contains(p.Name))) throw new FormatException();
                string target = root.GetProperty("transport_instance_id").GetString();
                string world = root.GetProperty("action_world_id").GetString();
                if (target != instance) result = new { state = "rejected", reason = "instance_mismatch" };
                else if (type == 15) result = actions.RequestRound(world, root.GetProperty("session_id").GetString(), root.GetProperty("round").GetInt32());
                else if (type == 14) result = actions.Submit(world, root.GetProperty("move_x").GetInt32(), root.GetProperty("jump").GetBoolean(), root.GetProperty("ticks").GetInt32(), true, root.GetProperty("shoot").GetBoolean(), root.GetProperty("aim").GetInt32(), root.GetProperty("dash").GetBoolean());
                else if (type == 15) result = actions.RequestRound(world, root.GetProperty("session_id").GetString(), root.GetProperty("round").GetInt32());
                else if (type == 14) result = actions.Submit(world, root.GetProperty("move_x").GetInt32(), root.GetProperty("jump").GetBoolean(), root.GetProperty("ticks").GetInt32(), true, root.GetProperty("shoot").GetBoolean(), root.GetProperty("aim").GetInt32(), root.GetProperty("dash").GetBoolean());
                else if (type == 12) result = actions.Stop(world);
                else result = actions.Submit(world, root.GetProperty("move_x").GetInt32(), root.GetProperty("jump").GetBoolean(), root.GetProperty("ticks").GetInt32());
            }
            else result = new { state = "rejected", reason = "unsupported_type_or_payload" };
        }
        catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException || ex is System.Collections.Generic.KeyNotFoundException)
        { result = new { state = "rejected", reason = "invalid_parameters" }; }
        return JsonSerializer.SerializeToUtf8Bytes(result);
    }
}
