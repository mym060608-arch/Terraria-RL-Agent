using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Observation;

// 后续类型必须独立核验后加入注册表，不能把 aiStyle=7 当作已支持。
internal interface IHookStateAdapter
{
	int ItemType { get; }
	int ProjectileType { get; }
	bool TryReadState(Projectile projectile, out int state);
}

internal sealed class BasicHookAdapter : IHookStateAdapter
{
	public int ItemType => ItemID.GrapplingHook;
	public int ProjectileType => ProjectileID.Hook;
	public bool TryReadState(Projectile projectile, out int state)
	{
		state = -1;
		// 本机 2026.09.3.1 AI_007_GrapplingHooks 已核验，仅用于 Hook(13)。
		if (projectile.aiStyle != ProjAIStyleID.Hook || projectile.ai == null || projectile.ai.Length == 0) return false;
		float value = projectile.ai[0];
		if (value != 0 && value != 1 && value != 2) return false;
		state = (int)value;
		return true;
	}
}

public sealed class HookObservationSource
{
	public const int EquipmentSlot = 4;
	private static readonly IHookStateAdapter[] Adapters = { new BasicHookAdapter() };

	public HookObservationResult Capture()
	{
		int itemType = 0;
		try
		{
			if (Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length) return HookObservationResult.Invalid("player_missing");
			var player = Main.player[Main.myPlayer];
			if (player == null || !player.active) return HookObservationResult.Invalid("player_missing");
			if (player.dead || player.ghost) return HookObservationResult.Invalid("player_not_alive");
			if (player.gravDir != 1 || player.mount.Active) return HookObservationResult.Invalid("unsupported_player_state");
			foreach (var mod in ModLoader.Mods)
				if (mod.Name != "ModLoader" && mod.Name != "TerrariaRLBridge") return HookObservationResult.Invalid("unsupported_mod_context");
			if (player.miscEquips == null || player.miscEquips.Length <= EquipmentSlot || player.miscEquips[EquipmentSlot] == null)
				return HookObservationResult.Invalid("equipment_source_unavailable");
			var item = player.miscEquips[EquipmentSlot];
			itemType = item.type;
			bool equipped = itemType != 0 && item.stack > 0;
			if (itemType < 0 || item.stack < 0) return HookObservationResult.Invalid("invalid_equipment", itemType);
			IHookStateAdapter adapter = null;
			foreach (var candidate in Adapters) if (candidate.ItemType == itemType) adapter = candidate;
			if (equipped && (adapter == null || item.ModItem != null)) return HookObservationResult.Invalid("unsupported_hook_item", itemType);
			if (equipped && item.shoot != adapter.ProjectileType) return HookObservationResult.Invalid("hook_item_projectile_mismatch", itemType);
			var center = player.Center;
			if (!float.IsFinite(center.X) || !float.IsFinite(center.Y)) return HookObservationResult.Invalid("invalid_player_center", itemType);
			if (Main.projectile == null || Main.maxProjectiles < 0 || Main.maxProjectiles > Main.projectile.Length ||
				player.grappling == null || player.grapCount < 0 || player.grapCount > player.grappling.Length)
				return HookObservationResult.Invalid("invalid_scan_bounds", itemType);
			var listed = new HashSet<int>();
			for (int i = 0; i < player.grapCount; i++)
			{
				int slot = player.grappling[i];
				if (slot < 0 || slot >= Main.maxProjectiles || !listed.Add(slot)) return HookObservationResult.Invalid("invalid_grappling_list", itemType);
			}
			int active = 0, attached = 0, flying = 0, retracting = 0, bestIdentity = -1, bestSlot = -1;
			double bestDistance = double.PositiveInfinity;
			float bestX = 0, bestY = 0;
			for (int slot = 0; slot < Main.maxProjectiles; slot++)
			{
				var projectile = Main.projectile[slot];
				bool inList = listed.Contains(slot);
				if (projectile == null) return HookObservationResult.Invalid("projectile_read_missing", itemType);
				if (!projectile.active || projectile.owner != Main.myPlayer)
				{
					if (inList) return HookObservationResult.Invalid("grappling_entity_mismatch", itemType);
					continue;
				}
				IHookStateAdapter actual = null;
				foreach (var candidate in Adapters) if (candidate.ProjectileType == projectile.type) actual = candidate;
				if (actual == null)
				{
					if (projectile.aiStyle == ProjAIStyleID.Hook || inList) return HookObservationResult.Invalid("unsupported_hook_projectile", itemType);
					continue;
				}
				if (!equipped || actual != adapter) return HookObservationResult.Invalid("active_hook_source_mismatch", itemType);
				if (projectile.whoAmI != slot || projectile.identity < 0 || !actual.TryReadState(projectile, out int state))
					return HookObservationResult.Invalid("unresolved_hook_state", itemType);
				// grappling 存储槽号而非 identity；只检查 grapCount 的有效前缀。
				if ((state == 2) != inList) return HookObservationResult.Invalid("attachment_grappling_mismatch", itemType);
				float dx = projectile.Center.X - center.X, dy = projectile.Center.Y - center.Y;
				if (!float.IsFinite(dx) || !float.IsFinite(dy)) return HookObservationResult.Invalid("invalid_hook_position", itemType);
				active++;
				if (state == 0) flying++;
				if (state == 1) retracting++;
				if (state != 2) continue;
				attached++;
				double distance = (double)dx * dx + (double)dy * dy;
				if (distance < bestDistance || distance == bestDistance &&
					(projectile.identity < bestIdentity || projectile.identity == bestIdentity && slot < bestSlot))
				{
					bestDistance = distance; bestIdentity = projectile.identity; bestSlot = slot; bestX = dx; bestY = dy;
				}
			}
			// 输入不是发射成功事件：不推断“失败原因”，但绝不标成正常 idle。
			if (player.controlHook && active == 0) return HookObservationResult.Invalid("launch_requested_no_projectile_observed", itemType);
			string status = !equipped ? "no_hook" : active == 0 ? "idle_no_launch_evidence" :
				attached > 0 ? "attached" : flying > 0 && retracting > 0 ? "flying_and_retracting" : flying > 0 ? "flying" : "retracting";
			return new(new(equipped, active > 0, attached > 0, attached > 0, bestX, bestY), true, "", status,
				itemType, active, attached, bestIdentity, bestSlot);
		}
		catch (Exception e) { return HookObservationResult.Invalid("hook_read_failed:" + e.GetType().Name, itemType); }
	}
}
