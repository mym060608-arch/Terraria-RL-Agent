using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Observation;

internal sealed class ProjectileObservationSource
{
	private readonly Dictionary<Type, string> hookReasons = new();

	// 只检查适用于该实体的扩展，不调用可能带副作用的碰撞或位置更新钩子。
	private string UnsupportedHook(Projectile p)
	{
		foreach (var global in p.Globals)
		{
			var type = global.GetType();
			if (!hookReasons.TryGetValue(type, out string reason))
			{
				bool Overrides(string name) => type.GetMethod(name)?.DeclaringType != typeof(GlobalProjectile);
				reason = "";
				if (Overrides(nameof(GlobalProjectile.Colliding)) || Overrides(nameof(GlobalProjectile.ModifyDamageHitbox)))
					reason = $"unsupported_damage_shape:global={type.FullName}";
				else if (Overrides(nameof(GlobalProjectile.ShouldUpdatePosition)) || Overrides(nameof(GlobalProjectile.PreAI)) ||
					Overrides(nameof(GlobalProjectile.AI)) || Overrides(nameof(GlobalProjectile.PostAI)))
					reason = $"unsupported_velocity_unit:global={type.FullName}";
				hookReasons.Add(type, reason);
			}
			if (reason.Length != 0) return reason;
		}
		return "";
	}

	// P03-T04：单次扫描同时产出 V1 视图与 V2 容错事实。
	// V1 仍按原规则在首个不支持/异常处返回首因；V2 遇到不支持的敌对实体会继续扫描并保留已支持白名单槽位。
	public ProjectileObservationResult Capture(in PlayerObservationInput player)
	{
		int index = -1;
		string v1Reason = "";
		int unsupportedCount = 0;
		void Fail(string reason) { if (v1Reason.Length == 0) v1Reason = reason; }

		try
		{
			if (!player.Present) return Unreadable("player_missing_or_inactive");
			if (!float.IsFinite(player.CenterX) || !float.IsFinite(player.CenterY) ||
				!float.IsFinite(player.VelocityX) || !float.IsFinite(player.VelocityY))
				return Unreadable("player_non_finite");
			if (player.CenterX < 0 || player.CenterY < 0 || player.CenterX >= 16d * Main.maxTilesX ||
				player.CenterY >= 16d * Main.maxTilesY) return Unreadable("invalid_player_coordinates");

			var projectiles = Main.projectile;
			int limit = Main.maxProjectiles;
			if (projectiles == null || limit < 0 || limit > projectiles.Length)
				return Unreadable("invalid_scan_bounds");

			Span<HazardSlot> nearest = stackalloc HazardSlot[8];
			int kept = 0, ice = 0, slime = 0;
			bool readOk = true;
			for (index = 0; index < limit; index++)
			{
				var p = projectiles[index];
				if (p == null) { Fail($"projectile_missing:slot={index}"); readOk = false; break; }
				if (!p.active || !p.hostile) continue;

				int type = p.type, identity = p.identity, owner = p.owner;
				if (type is not (ProjectileID.IceSpike or ProjectileID.SpikedSlimeSpike) ||
					p.aiStyle != ProjAIStyleID.Arrow || ProjectileID.Sets.IsAWhip[type] ||
					p.ModProjectile != null)
				{
					// V2 不中断：记为不支持类型覆盖，继续收集已支持的白名单槽位。
					Fail($"unsupported_damage_shape:type={type},slot={index}");
					unsupportedCount++;
					continue;
				}
				string hookReason = UnsupportedHook(p);
				if (hookReason.Length != 0)
				{
					Fail($"{hookReason},type={type},slot={index}");
					unsupportedCount++;
					continue;
				}
				if (p.extraUpdates != 0)
				{
					Fail($"unsupported_velocity_unit:type={type},extraUpdates={p.extraUpdates}");
					unsupportedCount++;
					continue;
				}
				var position = p.position;
				var velocity = p.velocity;
				if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) ||
					(double)position.X < int.MinValue || (double)position.X > int.MaxValue ||
					(double)position.Y < int.MinValue || (double)position.Y > int.MaxValue)
				{ Fail($"invalid_projectile_position:slot={index}"); readOk = false; break; }
				var box = p.Hitbox;
				if (box.Width <= 0 || box.Height <= 0) { Fail($"invalid_aabb:slot={index}"); readOk = false; break; }
				double halfWidth = box.Width * 0.5, halfHeight = box.Height * 0.5;
				double cx = box.X + halfWidth, cy = box.Y + halfHeight;
				double dx = cx - player.CenterX, dy = cy - player.CenterY;
				float dvx = velocity.X - player.VelocityX, dvy = velocity.Y - player.VelocityY;
				if (!float.IsFinite(dvx) || !float.IsFinite(dvy)) { Fail($"invalid_projectile_velocity:slot={index}"); readOk = false; break; }

				bool friendly = p.friendly;
				if (Main.projectile != projectiles || projectiles[index] != p || !p.active || !p.hostile ||
					p.whoAmI != index || identity < 0 || p.identity != identity || p.type != type || p.owner != owner)
				{ Fail($"projectile_identity_changed:slot={index}"); readOk = false; break; }

				double x = Math.Max(Math.Abs(dx) - halfWidth, 0);
				double y = Math.Max(Math.Abs(dy) - halfHeight, 0);
				double squared = x * x + y * y;
				if (squared > 640 * 640) continue;
				if (type == ProjectileID.IceSpike) ice++;
				else slime++;

				// 顺槽扫描，等距时已有槽号更小；最多搬移七行。
				int at = kept;
				while (at > 0 && nearest[at - 1].DistanceSquared > squared) at--;
				if (at == nearest.Length) continue;
				kept = Math.Min(kept + 1, nearest.Length);
				for (int j = kept - 1; j > at; j--) nearest[j] = nearest[j - 1];
				nearest[at] = new(type, index, friendly, squared, cx, cy, (float)dx, (float)dy, dvx, dvy,
					(float)halfWidth, (float)halfHeight, velocity.X, velocity.Y);
			}
			var v2 = new ProjectileObservationV2(nearest[..kept], unsupportedCount, readOk, ice + slime > 8);
			if (v1Reason.Length != 0) return new(v1Reason, v2);
			return new(nearest[..kept], ice, slime, v2);
		}
		catch (Exception e)
		{
			Fail($"projectile_read_failed:{e.GetType().Name},slot={index}");
			return new(v1Reason, ProjectileObservationV2.Unreadable(unsupportedCount));
		}

		ProjectileObservationResult Unreadable(string reason) => new(reason, ProjectileObservationV2.Unreadable());
	}
}
