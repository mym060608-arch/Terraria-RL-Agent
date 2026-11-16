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
	private const int ValueCount = 6, SupportKnown = 0, SupportPartial = 1, SupportUnknown = 2;
	private static readonly IHookStateAdapter[] Adapters = { new BasicHookAdapter() };
	// 只读共享数组：V2 事实是纯数据视图，调用方不得改写。
	private static readonly bool[] AllKnown = { true, true, true, true, true, true };
	private static readonly bool[] EquippedOnlyKnown = { true, false, false, false, false, false };
	private static readonly bool[] NoneKnown = new bool[ValueCount];
	private static readonly float[] ZeroValues = new float[ValueCount];

	// 尚未读到装备槽时的 best-effort 只读探测：只让 V2 给出 equipped 事实，不影响 V1 字段/理由。
	private static bool TryReadEquipped(Player player, out bool equipped, out int itemType)
	{
		equipped = false;
		itemType = 0;
		try
		{
			if (player == null || player.miscEquips == null || player.miscEquips.Length <= EquipmentSlot) return false;
			var item = player.miscEquips[EquipmentSlot];
			if (item == null) return false;
			itemType = item.type;
			equipped = itemType != 0 && item.stack > 0;
			return true;
		}
		catch (Exception) { return false; }
	}

	private static HookV2Facts Facts(bool readOk, int support, bool equipped, bool[] known, float[] values, string[] codes) =>
		new() { ReadOk = readOk, SupportStatus = support, Equipped = equipped, ValueKnown = known, Values = values, ReasonCodes = codes };

	// 读取失败/身份变化：ReadOk=false，V2 为 error，V1 理由字符串保持原样。
	private static HookObservationResult Unreadable(string reason, int itemType, bool equipped, params string[] codes) =>
		new(default, false, reason, "invalid", itemType, 0, 0, -1, -1)
		{ V2 = Facts(false, SupportUnknown, equipped, NoneKnown, ZeroValues, codes) };

	// 已装备但来源为不支持物品/射弹/状态：ReadOk=true，仅 equipped 可信，其余 mask=0，support=partial/unknown。
	private static HookObservationResult Unsupported(string reason, int itemType, bool equipped, bool equippedKnown, int support, params string[] codes)
	{
		bool[] known = equippedKnown ? EquippedOnlyKnown : NoneKnown;
		// equipped 的 mask=1 时值必须与事实一致（1=已装备，0=已确认未装备）。
		float[] values = equippedKnown ? new[] { equipped ? 1f : 0f, 0f, 0f, 0f, 0f, 0f } : ZeroValues;
		return new(default, false, reason, "invalid", itemType, 0, 0, -1, -1)
		{ V2 = Facts(true, support, equipped, known, values, codes) };
	}

	public HookObservationResult Capture()
	{
		int itemType = 0;
		try
		{
			if (Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length)
				return Unreadable("player_missing", 0, false, "player_missing");
			var player = Main.player[Main.myPlayer];
			if (player == null || !player.active)
				return Unreadable("player_missing", 0, false, "player_missing");
			// 未支持的玩家状态仍只读探测装备槽，让 V2 能给出 equipped 事实；V1 理由保持不变。
			if (player.dead || player.ghost)
			{
				bool known = TryReadEquipped(player, out bool deadEquipped, out _);
				return Unsupported("player_not_alive", 0, deadEquipped, known, known ? SupportPartial : SupportUnknown, "player_not_alive");
			}
			if (player.gravDir != 1 || player.mount.Active)
			{
				bool known = TryReadEquipped(player, out bool stateEquipped, out _);
				return Unsupported("unsupported_player_state", 0, stateEquipped, known, known ? SupportPartial : SupportUnknown, "unsupported_player_state");
			}
			foreach (var mod in ModLoader.Mods)
				if (mod.Name != "ModLoader" && mod.Name != "TerrariaRLBridge")
				{
					bool known = TryReadEquipped(player, out bool modEquipped, out _);
					return Unsupported("unsupported_mod_context", 0, modEquipped, known, known ? SupportPartial : SupportUnknown, "unsupported_mod_context");
				}
			if (player.miscEquips == null || player.miscEquips.Length <= EquipmentSlot || player.miscEquips[EquipmentSlot] == null)
				return Unreadable("equipment_source_unavailable", 0, false, "equipment_source_unavailable");
			var item = player.miscEquips[EquipmentSlot];
			itemType = item.type;
			bool equipped = itemType != 0 && item.stack > 0;
			if (itemType < 0 || item.stack < 0)
				return Unsupported("invalid_equipment", itemType, equipped, true, SupportUnknown, "invalid_equipment");
			IHookStateAdapter adapter = null;
			foreach (var candidate in Adapters) if (candidate.ItemType == itemType) adapter = candidate;
			if (equipped && (adapter == null || item.ModItem != null))
				return Unsupported("unsupported_hook_item", itemType, true, true, SupportPartial, "unsupported_hook_item");
			if (equipped && item.shoot != adapter.ProjectileType)
				return Unsupported("hook_item_projectile_mismatch", itemType, true, true, SupportPartial, "hook_item_projectile_mismatch");
			var center = player.Center;
			if (!float.IsFinite(center.X) || !float.IsFinite(center.Y))
				return Unreadable("invalid_player_center", itemType, equipped, "invalid_player_center");
			if (Main.projectile == null || Main.maxProjectiles < 0 || Main.maxProjectiles > Main.projectile.Length ||
				player.grappling == null || player.grapCount < 0 || player.grapCount > player.grappling.Length)
				return Unreadable("invalid_scan_bounds", itemType, equipped, "invalid_scan_bounds");
			var listed = new HashSet<int>();
			for (int i = 0; i < player.grapCount; i++)
			{
				int slot = player.grappling[i];
				if (slot < 0 || slot >= Main.maxProjectiles || !listed.Add(slot))
					return Unreadable("invalid_grappling_list", itemType, equipped, "invalid_grappling_list");
			}
			int active = 0, attached = 0, flying = 0, retracting = 0, bestIdentity = -1, bestSlot = -1;
			double bestDistance = double.PositiveInfinity;
			float bestX = 0, bestY = 0;
			for (int slot = 0; slot < Main.maxProjectiles; slot++)
			{
				var projectile = Main.projectile[slot];
				bool inList = listed.Contains(slot);
				if (projectile == null) return Unreadable("projectile_read_missing", itemType, equipped, "projectile_read_missing");
				if (!projectile.active || projectile.owner != Main.myPlayer)
				{
					if (inList) return Unreadable("grappling_entity_mismatch", itemType, equipped, "grappling_entity_mismatch");
					continue;
				}
				IHookStateAdapter actual = null;
				foreach (var candidate in Adapters) if (candidate.ProjectileType == projectile.type) actual = candidate;
				if (actual == null)
				{
					if (projectile.aiStyle == ProjAIStyleID.Hook || inList)
						return Unsupported("unsupported_hook_projectile", itemType, equipped, true, SupportPartial, "unsupported_hook_projectile");
					continue;
				}
				if (!equipped || actual != adapter)
					return Unsupported("active_hook_source_mismatch", itemType, equipped, true, SupportPartial, "active_hook_source_mismatch");
				if (projectile.whoAmI != slot || projectile.identity < 0 || !actual.TryReadState(projectile, out int state))
					return Unreadable("unresolved_hook_state", itemType, equipped, "unresolved_hook_state");
				// grappling 存储槽号而非 identity；只检查 grapCount 的有效前缀。
				if ((state == 2) != inList) return Unreadable("attachment_grappling_mismatch", itemType, equipped, "attachment_grappling_mismatch");
				float dx = projectile.Center.X - center.X, dy = projectile.Center.Y - center.Y;
				if (!float.IsFinite(dx) || !float.IsFinite(dy)) return Unreadable("invalid_hook_position", itemType, equipped, "invalid_hook_position");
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
			if (player.controlHook && active == 0)
				return Unsupported("launch_requested_no_projectile_observed", itemType, equipped, true, SupportPartial, "launch_requested_no_projectile_observed");
			string status = !equipped ? "no_hook" : active == 0 ? "idle_no_launch_evidence" :
				attached > 0 ? "attached" : flying > 0 && retracting > 0 ? "flying_and_retracting" : flying > 0 ? "flying" : "retracting";
			var fields = new HookObservationFields(equipped, active > 0, attached > 0, attached > 0, bestX, bestY);
			// 完整读取：全部 mask=1；未装备时 active/attached/anchor 为真实 absent（mask=0 + 值 0）。
			var v2 = Facts(true, SupportKnown, equipped, equipped ? AllKnown : EquippedOnlyKnown,
				new[] { equipped ? 1f : 0f, active > 0 ? 1f : 0f, attached > 0 ? 1f : 0f, attached > 0 ? 1f : 0f, bestX, bestY },
				Array.Empty<string>());
			return new(fields, true, "", status, itemType, active, attached, bestIdentity, bestSlot) { V2 = v2 };
		}
		catch (Exception e) { return Unreadable("hook_read_failed:" + e.GetType().Name, itemType, false, "hook_read_failed:" + e.GetType().Name); }
	}
}
