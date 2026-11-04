using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text.Json;
using Terraria.ID;
using System.Security.Cryptography;
using System.Text;
using Terraria;
using Terraria.GameInput;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Observation;

public sealed class AimWeaponSource
{
	public const string ProfilePath = "Observation/weapon-profile.json";
	private WeaponProfile profile;
	private readonly Dictionary<string, WeaponProfile> profiles = new();
	private string configReason = "profile_missing";

	public void Load(Mod mod)
	{
		profile = null;
		profiles.Clear();
		try
		{
			using var document = JsonDocument.Parse(mod.GetFileBytes(ProfilePath));
			if (document.RootElement.ValueKind == JsonValueKind.Null) { configReason = ""; return; }
			foreach (var entry in document.RootElement.EnumerateObject())
			{
				if (entry.Name is not ("ice_blade" or "musket" or "undertaker") || profiles.ContainsKey(entry.Name))
					throw new FormatException("unknown_or_duplicate_profile_entry");
				var value = WeaponProfile.Load(Encoding.UTF8.GetBytes(entry.Value.GetRawText()));
				if (value != null && Identity(value.WeaponType) != entry.Name) throw new FormatException("profile_entry_type_mismatch");
				profiles.Add(entry.Name, value);
			}
			configReason = "";
		}
		catch (Exception e) { profiles.Clear(); configReason = "profile_load_failed:" + e.GetType().Name; }
	}

	public static string Identity(int type) => type switch
	{
		ItemID.IceBlade => "ice_blade",
		ItemID.Musket => "musket",
		ItemID.TheUndertaker => "undertaker",
		0 => "empty",
		_ => "unsupported"
	};

	public AimWeaponResult Capture(out AimWeaponInput input)
	{
		input = default;
		profile = null;
		try
		{
			if (Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length) return AimWeaponMapper.Map(input, profile, configReason);
			var p = Main.player[Main.myPlayer];
			if (p == null || !p.active) return AimWeaponMapper.Map(input, profile, configReason);
			var mouse = Main.MouseWorld;
			bool available = Main.hasFocus && !Main.ingameOptionsWindow && !Main.inFancyUI &&
				!Main.mapFullscreen && !Main.playerInventory && !Main.drawingPlayerChat &&
				!Main.editSign && !Main.editChest && !Main.blockInput && !PlayerInput.WritingText &&
				Main.CurrentInputTextTakerOverride == null && p.talkNPC < 0 && !p.mouseInterface;
			// 先保存瞄准上下文，武器读取异常不能污染独立瞄准组。
			input = new(true, p.dead, p.ghost, available, p.Center.X, p.Center.Y, mouse.X, mouse.Y,
				p.direction, false, 0, 0, 0, 0, 0, 0, 0, 0, false, false, "");
			var item = p.HeldItem;
			string identity = Identity(item.type);
			profiles.TryGetValue(identity, out profile);
			bool vanillaOnly = true;
			foreach (var mod in ModLoader.Mods)
				if (mod.Name != "ModLoader" && mod.Name != "TerrariaRLBridge") vanillaOnly = false;
			input = input with { AllowedState = p.gravDir == 1 && !p.mount.Active && vanillaOnly && item.ModItem == null,
				Type = item.type, Prefix = item.prefix, Animation = p.itemAnimation, Timer = p.itemTime,
				UseTime = item.useTime, UseAnimation = item.useAnimation, UseStyle = item.useStyle,
				Shoot = item.shoot, Channel = item.channel, NoMelee = item.noMelee,
				EquipmentSignature = EquipmentSignature(p, item) };
			string reason = configReason;
			if (reason == "" && identity is "empty" or "unsupported") reason = "unsupported_weapon";
			if (reason == "" && identity == "ice_blade" && profile != null) reason = "unsupported_hybrid_adapter";
			if (reason == "" && identity is "musket" or "undertaker" &&
				(item.useAmmo != AmmoID.Bullet || item.useStyle != ItemUseStyleID.Shoot || profile != null && profile.AttackMode != "projectile"))
				reason = "gun_template_mismatch";
			var result = AimWeaponMapper.Map(input, profile, reason);
			// 诊断读取失败独立报告，不能把默认值当作真实弹药或射弹数据。
			try { return result with { Diagnostics = ReadDiagnostics(p, item, identity, input.AllowedState, result) with {
				CalibrationStatus = profile == null ? "unconfigured" : profile.RangeShape == "none" ? "not_applicable" :
				profile.RangeVerified ? "declared_verified" : "uncalibrated" } }; }
			catch (Exception e) { return result with { Diagnostics = new(identity, "unknown", "unavailable", "diagnostic_read_failed:" + e.GetType().Name, item.prefix, 0, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, 0) }; }
		}
		catch (Exception e)
		{
			return new(AimWeaponMapper.MapAim(input), new(0, 0, false, "weapon_read_failed:" + e.GetType().Name),
				default, profile?.ProfileId ?? "", false);
		}
	}

	private static WeaponDiagnostics ReadDiagnostics(Player p, Item item, string identity, bool allowed, AimWeaponResult result)
	{
		// 非支持物品（如原版火把 ItemID=8，合法 damage=-1）只做只读诊断记录，
		// 不套用武器属性严格校验，也不查询弹药或扫描射弹。
		if (!IsSupportedWeapon(identity))
			return new(identity, "unsupported", "unsupported_weapon", "not_required", item.prefix, item.damage,
				item.knockBack, item.shootSpeed, 0, 0, 0, 0, 0, 0, -1, 0, 0);
		string template = identity == "ice_blade" ? "swing+ice_projectile:unsupported_adapter" : "gun";
		string range = result.ProfileId == "" ? "unconfigured" : identity == "ice_blade" ? "unsupported_hybrid_adapter" :
			!result.Weapon.Valid ? "profile_invalid" : "not_applicable_projectile";
		string ammoStatus = "not_required";
		Item ammo = null;
		if (identity is "musket" or "undertaker")
		{
			if (!allowed || p.dead || p.ghost) ammoStatus = "unavailable_context";
			else
			{
				// ChooseAmmo 仅查询选择；不调用 PickAmmo/消耗/随机伤害计算。
				ammo = p.ChooseAmmo(item);
				ammoStatus = ammo == null ? "empty" : ammo.type == ItemID.MusketBall && ammo.stack > 0 ? "musket_ball_available" : "unsupported_ammo";
			}
		}
		// 此处仅剩受支持武器：严格属性校验保持原有强度；弹药属性校验独立保留。
		if (!float.IsFinite(item.shootSpeed) || !float.IsFinite(item.knockBack) || item.damage < 0 ||
			ammo != null && (!float.IsFinite(ammo.shootSpeed) || ammo.damage < 0 || ammo.stack <= 0))
			throw new InvalidOperationException("invalid_item_attributes");
		int projectileType = identity == "ice_blade" ? item.shoot : ammo?.shoot ?? 0;
		int count = 0, slot = -1; float vx = 0, vy = 0;
		// 当前本玩家、同类型投射物；不归因于刚切换后的武器，不预测射程。
		if (allowed && !p.dead && !p.ghost && projectileType > 0)
			for (int n = 0; n < Main.maxProjectiles; n++)
			{
				var projectile = Main.projectile[n];
				if (!projectile.active || projectile.owner != Main.myPlayer || projectile.type != projectileType) continue;
				if (!float.IsFinite(projectile.velocity.X) || !float.IsFinite(projectile.velocity.Y)) throw new InvalidOperationException("invalid_projectile");
				count++;
				if (slot < 0) { slot = n; vx = projectile.velocity.X; vy = projectile.velocity.Y; }
			}
		return new(identity, template, range, ammoStatus, item.prefix, item.damage, item.knockBack, item.shootSpeed,
			ammo?.type ?? 0, ammo?.stack ?? 0, ammo?.damage ?? 0, ammo?.shootSpeed ?? 0, projectileType, count, slot, vx, vy);
	}

	private static bool IsSupportedWeapon(string identity) => identity is "ice_blade" or "musket" or "undertaker";

	private static string EquipmentSignature(Player p, Item item)
	{
		// 保守的精确状态签名：Buff 剩余时间和弹药数量不属于配装，Buff 种类属于。
		// 仅读取 GetAttackSpeed 返回的修正值，不调用攻击、伤害或使用物品接口。
		float speed = p.GetAttackSpeed(item.DamageType);
		if (!float.IsFinite(speed) || speed <= 0 || !float.IsFinite(item.scale) || item.scale <= 0)
			throw new InvalidOperationException("non_finite_or_invalid_modifier");
		var data = new StringBuilder(FormattableString.Invariant($"equipment-v1|{p.width}|{p.height}|{item.scale:R}|{speed:R}|"));
		foreach (var equipment in p.armor) data.Append(equipment.type).Append(':').Append(equipment.prefix).Append(';');
		data.Append('|');
		foreach (var equipment in p.miscEquips) data.Append(equipment.type).Append(':').Append(equipment.prefix).Append(';');
		data.Append('|');
		foreach (int buff in p.buffType) data.Append(buff.ToString(CultureInfo.InvariantCulture)).Append(';');
		return "equipment-v1:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
	}
}
