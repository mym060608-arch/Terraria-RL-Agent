using System;
using System.Collections.Generic;

namespace TerrariaRLBridge.Observation;

public readonly record struct TargetIdentity(ulong WorldSessionId, int WhoAmI, ulong SpawnSequence);
public readonly record struct TargetObservation(bool Present, float RelativePositionX, float RelativePositionY,
	float RelativeVelocityX, float RelativeVelocityY, float HealthRatio);
public readonly record struct TargetObservationResult(TargetObservation Fields, bool Valid, string InvalidReason,
	TargetIdentity? Identity);
public readonly record struct NpcObservationInput(int WhoAmI, bool Active, int Life, int LifeMax,
	bool Friendly, bool TownNpc, bool Chaseable, float CenterX, float CenterY, float VelocityX, float VelocityY,
	TargetIdentity Identity);

// 读取接口只提供值快照和身份复核，不提供控制或写回入口。
public interface INpcObservationSource
{
	int Count { get; }
	NpcObservationInput Read(int slot, ulong session);
	bool IsCurrent(TargetIdentity identity);
}

public sealed class NpcIdentityRegistry
{
	private readonly Dictionary<int, (object Token, ulong Sequence)> entries = new();
	private ulong sequence;
	public void Clear() { entries.Clear(); sequence = 0; }
	public ulong Spawn(int slot, object token)
	{
		ulong next = checked(++sequence);
		entries[slot] = (token, next);
		return next;
	}
	public ulong Observe(int slot, object token) =>
		entries.TryGetValue(slot, out var entry) && ReferenceEquals(entry.Token, token)
			? entry.Sequence : Spawn(slot, token);
	public bool Matches(int slot, object token, ulong spawn) =>
		entries.TryGetValue(slot, out var entry) && ReferenceEquals(entry.Token, token) && entry.Sequence == spawn;
}

public sealed class TargetObservationCollector
{
	public const float DefaultRadius = 1200f;
	private TargetIdentity? previous;
	public void Clear() => previous = null;
	public TargetObservationResult Invalid(string reason)
	{
		Clear();
		return new(default, false, reason, null);
	}

	public TargetObservationResult Capture(in PlayerObservationInput player, ulong session,
		INpcObservationSource source, float radius = DefaultRadius)
	{
		try
		{
			// NPC 组只依赖玩家存在、位置和速度，不依赖玩家生命/朝向等组内校验。
			if (!player.Present || !float.IsFinite(player.CenterX) || !float.IsFinite(player.CenterY) ||
				!float.IsFinite(player.VelocityX) || !float.IsFinite(player.VelocityY))
				return Invalid("target_player_reference_invalid");
			if (session == 0 || !float.IsFinite(radius) || radius <= 0)
				return Invalid("target_context_invalid");
			NpcObservationInput? nearest = null, old = null;
			double nearestDistance = double.PositiveInfinity, oldDistance = 0;
			int count = source.Count;
			if (count < 0) return Invalid("target_scan_invalid");
			for (int slot = 0; slot < count; slot++)
			{
				var npc = source.Read(slot, session);
				if (!npc.Active || npc.Life <= 0 || npc.LifeMax <= 0 || npc.Friendly || npc.TownNpc || !npc.Chaseable)
					continue;
				if (npc.WhoAmI != slot || npc.Identity.WhoAmI != slot || npc.Identity.WorldSessionId != session ||
					npc.Identity.SpawnSequence == 0 || !source.IsCurrent(npc.Identity))
					return Invalid("target_identity_changed");
				if (!float.IsFinite(npc.CenterX) || !float.IsFinite(npc.CenterY) ||
					!float.IsFinite(npc.VelocityX) || !float.IsFinite(npc.VelocityY) || npc.Life > npc.LifeMax)
					return Invalid("target_data_invalid");
				double dx = (double)npc.CenterX - player.CenterX, dy = (double)npc.CenterY - player.CenterY;
				double distance = dx * dx + dy * dy;
				if (distance > (double)radius * radius) continue;
				if (distance < nearestDistance || (distance == nearestDistance && slot < nearest.Value.WhoAmI))
				{ nearest = npc; nearestDistance = distance; }
				if (npc.Identity == previous) { old = npc; oldDistance = distance; }
			}
			if (!nearest.HasValue)
			{
				Clear();
				return new(default, true, "", null);
			}
			// 严格 0.8 距离阈值；等于阈值保留旧目标，零距离也不会并列切换。
			var chosen = old.HasValue && !(nearestDistance < .64d * oldDistance) ? old.Value : nearest.Value;
			if (!source.IsCurrent(chosen.Identity)) return Invalid("target_identity_changed");
			float rx = chosen.CenterX - player.CenterX, ry = chosen.CenterY - player.CenterY;
			float vx = chosen.VelocityX - player.VelocityX, vy = chosen.VelocityY - player.VelocityY;
			if (!float.IsFinite(rx) || !float.IsFinite(ry) || !float.IsFinite(vx) || !float.IsFinite(vy))
				return Invalid("target_relative_non_finite");
			previous = chosen.Identity;
			return new(new(true, rx, ry, vx, vy, (float)chosen.Life / chosen.LifeMax), true, "", previous);
		}
		catch (Exception exception)
		{
			return Invalid("target_read_failed:" + exception.GetType().Name);
		}
	}
}
