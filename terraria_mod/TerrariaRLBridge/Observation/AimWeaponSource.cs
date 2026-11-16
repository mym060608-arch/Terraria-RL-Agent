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
	private string signatureMismatchPayload, signatureMismatchActual, signatureMismatchExpected;
	private ulong? lastSignatureLogSequence;

	public void Load(Mod mod)
	{
		lastSignatureLogSequence = null;
		signatureMismatchPayload = null;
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
		signatureMismatchPayload = null; // 不沿用上次失配的原始输入。
		input = default;
		profile = null;
		try
		{
			if (Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length) return Attach(AimWeaponMapper.Map(input, profile, configReason), in input);
			var p = Main.player[Main.myPlayer];
			if (p == null || !p.active) return Attach(AimWeaponMapper.Map(input, profile, configReason), in input);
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
				EquipmentSignature = EquipmentSignature(p, item, out var signaturePayload) };
			// V2 弹药状态来自既有只读 ChooseAmmo 查询；单独隔离异常，绝不影响 V1 理由。
			int useAmmo = item.useAmmo;
			int ammoStatus = identity is "musket" or "undertaker" ? ReadAmmoStatus(p, item, in input) : WeaponV2Mapper.AmmoNotRequired;
			input = input with { UseAmmo = useAmmo, AmmoStatus = ammoStatus };
			// 战斗属性只读采集：与 V1 理由/诊断完全隔离，非法或读取异常一律 Known=false。
			input = input with { Attributes = ReadWeaponAttributes(item) };
			string reason = configReason;
			if (reason == "" && identity is "empty" or "unsupported") reason = "unsupported_weapon";
			if (reason == "" && identity == "ice_blade" && profile != null) reason = "unsupported_hybrid_adapter";
			if (reason == "" && identity is "musket" or "undertaker" &&
				(item.useAmmo != AmmoID.Bullet || item.useStyle != ItemUseStyleID.Shoot || profile != null && profile.AttackMode != "projectile"))
				reason = "gun_template_mismatch";
			var result = Attach(AimWeaponMapper.Map(input, profile, reason), in input);
			if (result.Weapon.InvalidReason == "equipment_signature_mismatch")
			{
				signatureMismatchPayload = signaturePayload;
				signatureMismatchActual = input.EquipmentSignature;
				signatureMismatchExpected = profile.EquipmentSignature;
			}
			// 诊断读取失败独立报告，不能把默认值当作真实弹药或射弹数据。
			try { return result with { Diagnostics = ReadDiagnostics(p, item, identity, input.AllowedState, result) with {
				CalibrationStatus = profile == null ? "unconfigured" : profile.RangeShape == "none" ? "not_applicable" :
				profile.RangeVerified ? "declared_verified" : "uncalibrated" } }; }
			catch (Exception e) { return result with { Diagnostics = new(identity, "unknown", "unavailable", "diagnostic_read_failed:" + e.GetType().Name, item.prefix, 0, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, 0) }; }
		}
		catch (Exception e)
		{
			var failed = new AimWeaponResult(AimWeaponMapper.MapAim(input), new(0, 0, false, "weapon_read_failed:" + e.GetType().Name),
				default, profile?.ProfileId ?? "", false);
			return Attach(failed, in input, readOk: false);
		}
	}

	// 只追加 V2 视图：任何 V2 映射失败都不得改变 V1 结果或理由字符串。
	private AimWeaponResult Attach(AimWeaponResult result, in AimWeaponInput input, bool readOk = true)
	{
		WeaponV2Facts facts;
		try { facts = WeaponV2Mapper.Map(in input, profile, configReason == "", configReason, readOk); }
		catch { facts = WeaponV2Facts.Unavailable(new[] { "weapon_read_failed" }); }
		return result with { V2 = facts };
	}

	// 只读读取 item 的战斗属性原始值；不调用攻速/伤害/使用物品或随机接口，异常与非法值不伪造。
	private static WeaponAttributes ReadWeaponAttributes(Item item)
	{
		try
		{
			if (item == null || item.type == 0) return WeaponAttributes.Unavailable;
			int damage = item.damage;
			float knockback = item.knockBack;
			float shootSpeed = item.shootSpeed;
			if (damage < 0 || !float.IsFinite(knockback) || !float.IsFinite(shootSpeed))
				return WeaponAttributes.Unavailable;
			return new WeaponAttributes(true, damage, knockback, shootSpeed);
		}
		catch { return WeaponAttributes.Unavailable; }
	}

	// 只读查询当前弹药选择；异常一律视为未知，不影响 V1 武器有效性。
	private static int ReadAmmoStatus(Player p, Item item, in AimWeaponInput input)
	{
		try
		{
			if (!input.AllowedState || p.dead || p.ghost) return WeaponV2Mapper.AmmoUnknown;
			var ammo = p.ChooseAmmo(item);
			if (ammo == null) return WeaponV2Mapper.AmmoEmpty;
			return ammo.type == ItemID.MusketBall && ammo.stack > 0 ? WeaponV2Mapper.AmmoAvailable : WeaponV2Mapper.AmmoUnknown;
		}
		catch { return WeaponV2Mapper.AmmoUnknown; }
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

	// 仅消费本次实际哈希原文；不再次读取 Player/Item，不参与任何有效性判定。
	internal string SignatureMismatchLog(ulong session, ulong sequence, uint tick)
	{
		if (signatureMismatchPayload == null ||
			lastSignatureLogSequence is ulong last && sequence >= last && sequence - last < 300) return null;
		lastSignatureLogSequence = sequence;
		try
		{
			var parts = signatureMismatchPayload.Split('|');
			// 去掉结尾分号，保留每个空装备槽的 0:0 和 Buff 槽的 0；数组索引即槽号。
			static string[] Slots(string part) => part.Length == 0 ? Array.Empty<string>() : part[..^1].Split(';');
			return "[P03-T04-SIGNATURE] " + JsonSerializer.Serialize(new {
				session, sequence, tick, profile_id = profile.ProfileId,
				expected = signatureMismatchExpected, actual = signatureMismatchActual,
				hash_input_utf8 = signatureMismatchPayload,
				version = parts[0], width = parts[1], height = parts[2], item_scale = parts[3], attack_speed = parts[4],
				armor_type_prefix_by_slot = Slots(parts[5]), misc_equips_type_prefix_by_slot = Slots(parts[6]),
				buff_type_by_slot = Slots(parts[7]) });
		}
		catch (Exception e)
		{
			// 诊断失败不得改变哈希、观测结果或 sample_usable。
			return "[P03-T04-SIGNATURE] diagnostic_format_failed:" + e.GetType().Name;
		}
	}

	private static string EquipmentSignature(Player p, Item item, out string payload)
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
		payload = data.ToString();
		return "equipment-v1:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
	}
}
