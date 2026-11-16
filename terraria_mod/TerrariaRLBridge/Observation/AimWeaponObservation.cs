using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TerrariaRLBridge.Observation;

public readonly record struct AimObservation(float X, float Y, bool Valid, string InvalidReason);
public readonly record struct WeaponObservation(int AnimationTicks, int UseTimerTicks, bool Valid, string InvalidReason);
// 范围和配置属于诊断/配置层，不是新增模型字段，也不是瞬时命中框。
public readonly record struct WeaponEnvelope(string Shape, float AxisX, float AxisY,
	float Reach, float HalfAngle, float Width, bool Valid);
public readonly record struct AimWeaponResult(AimObservation Aim, WeaponObservation Weapon,
	WeaponEnvelope Envelope, string ProfileId, bool ProfileMatches, WeaponDiagnostics Diagnostics = default)
{
	// P03-T04 §4.1：V2 能力事实。追加视图，不参与旧 V1 判定，也不改变既有理由字符串。
	public WeaponV2Facts V2 { get; init; }
}

// 仅供人工核对，禁止拼入既定模型向量。投射物是当前活动实体，不推断本次发射。
public readonly record struct WeaponDiagnostics(string Identity, string Template, string RangeStatus,
	string AmmoStatus, int Prefix, int Damage, float Knockback, float ItemShootSpeed,
	int AmmoType, int AmmoStack, int AmmoDamage, float AmmoShootSpeed, int AmmoProjectileType,
	int ActiveProjectileCount, int ProjectileSlot, float ProjectileVelocityX, float ProjectileVelocityY,
	string CalibrationStatus = "unavailable");

// P03-T04 补充：武器可测量的战斗属性原始值；Known=false 表示读取失败或非法，禁止伪造。
public readonly record struct WeaponAttributes(bool Known, float Damage, float Knockback, float ShootSpeed)
{
	public static WeaponAttributes Unavailable => default;
}

// 尾部可选参数为 P03-T04 追加：既有位置构造与 with 表达式保持不变。
public readonly record struct AimWeaponInput(bool Present, bool Dead, bool Ghost, bool InputAvailable,
	float CenterX, float CenterY, float MouseX, float MouseY, int Facing, bool AllowedState,
	int Type, int Prefix, int Animation, int Timer, int UseTime, int UseAnimation,
	int UseStyle, int Shoot, bool Channel, bool NoMelee, string EquipmentSignature,
	int UseAmmo = 0, int AmmoStatus = 0, WeaponAttributes Attributes = default);

// JSON 使用契约中的 snake_case；单个配置在加载/选择时校验，禁止逐 Tick 读取文件。
public sealed record WeaponProfile
{
	public required string ProfileId { get; init; }
	public required int WeaponType { get; init; }
	public required int WeaponPrefix { get; init; }
	public required string AttackMode { get; init; }
	public required string AimMode { get; init; }
	public required string RangeShape { get; init; }
	public required float RangeReachPx { get; init; }
	public required float RangeHalfAngleRad { get; init; }
	public required float RangeWidthPx { get; init; }
	public required bool RangeVerified { get; init; }
	public required int BaseUseTicks { get; init; }
	public required int BaseAnimationTicks { get; init; }
	public required string EquipmentSignature { get; init; }

	public string Validate()
	{
		if (string.IsNullOrWhiteSpace(ProfileId) || string.IsNullOrWhiteSpace(EquipmentSignature) ||
			WeaponType <= 0 || WeaponPrefix < 0 || BaseUseTicks <= 0 || BaseAnimationTicks <= 0)
			return "profile_invalid_identity_or_timing";
		if (AimMode is not ("facing" or "cursor_direction")) return "profile_invalid_aim_mode";
		if (AttackMode is not ("swing" or "thrust" or "projectile" or "hybrid")) return "unsupported_template";
		if (!float.IsFinite(RangeReachPx) || !float.IsFinite(RangeHalfAngleRad) || !float.IsFinite(RangeWidthPx) ||
			RangeReachPx < 0 || RangeWidthPx < 0 || RangeHalfAngleRad < 0 || RangeHalfAngleRad > MathF.PI)
			return "profile_invalid_range";
		bool shape = AttackMode switch
		{
			"swing" or "hybrid" => RangeShape == "sector" && RangeWidthPx == 0,
			"thrust" => RangeShape == "capsule" && RangeHalfAngleRad == 0 && RangeReachPx >= RangeWidthPx / 2,
			_ => RangeShape == "none" && RangeReachPx == 0 && RangeHalfAngleRad == 0 && RangeWidthPx == 0
		};
		return shape ? "" : "profile_template_shape_mismatch";
	}

	public static WeaponProfile Load(byte[] json)
	{
		var profile = JsonSerializer.Deserialize<WeaponProfile>(json, new JsonSerializerOptions
		{
			PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
			UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
		});
		if (profile == null) return null; // 明确的未配置状态。
		string reason = profile.Validate();
		if (reason != "") throw new FormatException(reason);
		return profile;
	}
}

// P03-T04 §4.1：纯数据武器能力事实。未知值一律 mask=0，不写 NaN/Infinity，不持有游戏对象。
public readonly record struct WeaponV2Facts
{
	public bool ReadOk { get; init; }
	public bool MeasurementValid { get; init; }
	public string[] MeasurementReasonCodes { get; init; }
	public ProfileDifference[] ProfileDifferences { get; init; }
	public bool ProfileMatches { get; init; }
	public bool Present { get; init; }
	public int Category { get; init; }
	public int AttackMode { get; init; }
	public int AmmoStatus { get; init; }
	public int SupportStatus { get; init; }
	public bool[] ValueKnown { get; init; }
	public float[] Values { get; init; }

	public static WeaponV2Facts Unavailable(string[] codes) => new()
	{
		ReadOk = false,
		MeasurementValid = false,
		MeasurementReasonCodes = codes ?? Array.Empty<string>(),
		ProfileDifferences = Array.Empty<ProfileDifference>(),
		ProfileMatches = false,
		Present = false,
		Category = WeaponV2Mapper.CategoryEmpty,
		AttackMode = WeaponV2Mapper.AttackUnknown,
		AmmoStatus = WeaponV2Mapper.AmmoUnknown,
		SupportStatus = WeaponV2Mapper.SupportUnknown,
		ValueKnown = new bool[WeaponV2Mapper.ValueCount],
		Values = new float[WeaponV2Mapper.ValueCount]
	};

	// 数组字段按内容比较：既有“同状态两次采集结果相等”的断言依赖值语义，而不是数组引用。
	public bool Equals(WeaponV2Facts other) =>
		ReadOk == other.ReadOk && MeasurementValid == other.MeasurementValid &&
		ProfileMatches == other.ProfileMatches && Present == other.Present &&
		Category == other.Category && AttackMode == other.AttackMode &&
		AmmoStatus == other.AmmoStatus && SupportStatus == other.SupportStatus &&
		Same(MeasurementReasonCodes, other.MeasurementReasonCodes) &&
		Same(ProfileDifferences, other.ProfileDifferences) &&
		Same(ValueKnown, other.ValueKnown) && Same(Values, other.Values);

	public override int GetHashCode()
	{
		var hash = new HashCode();
		hash.Add(ReadOk);
		hash.Add(MeasurementValid);
		hash.Add(ProfileMatches);
		hash.Add(Present);
		hash.Add(Category);
		hash.Add(AttackMode);
		hash.Add(AmmoStatus);
		hash.Add(SupportStatus);
		if (MeasurementReasonCodes != null) foreach (string value in MeasurementReasonCodes) hash.Add(value ?? "");
		if (ProfileDifferences != null) foreach (var value in ProfileDifferences) hash.Add(value);
		if (ValueKnown != null) foreach (bool value in ValueKnown) hash.Add(value);
		if (Values != null) foreach (float value in Values) hash.Add(value);
		return hash.ToHashCode();
	}

	private static bool Same<T>(T[] left, T[] right)
	{
		if (ReferenceEquals(left, right)) return true;
		if (left == null || right == null || left.Length != right.Length) return false;
		for (int i = 0; i < left.Length; i++)
			if (!EqualityComparer<T>.Default.Equals(left[i], right[i])) return false;
		return true;
	}
}

// P03-T04 §4.1：纯映射器，只读输入/配置，不调用任何游戏 API。
public static class WeaponV2Mapper
{
	public const int ValueCount = 10;
	public const int CategoryEmpty = 0;
	public const int CategorySwingMelee = 1;
	public const int CategoryThrustMelee = 2;
	public const int CategoryRangedGun = 3;
	public const int CategoryMagicProjectile = 4;
	public const int CategoryOtherUnknown = 5;
	public const int AttackSwing = 0;
	public const int AttackThrust = 1;
	public const int AttackProjectile = 2;
	public const int AttackHybrid = 3;
	public const int AttackUnknown = 4;
	public const int AmmoNotRequired = 0;
	public const int AmmoAvailable = 1;
	public const int AmmoEmpty = 2;
	public const int AmmoUnknown = 3;
	public const int SupportKnown = 0;
	public const int SupportPartial = 1;
	public const int SupportUnknown = 2;

	// 稳定代码；顺序与 §4.1 列表一致，便于跨语言诊断比较。
	private const string CodeReadFailed = "weapon_read_failed";
	private const string CodeProfileMissing = "weapon_profile_missing";
	private const string CodeProfileInvalid = "weapon_profile_invalid";
	private const string CodePlayerUnavailable = "weapon_player_unavailable";
	private const string CodeStateUnsupported = "weapon_state_unsupported";
	private const string CodeHybridUnsupported = "weapon_hybrid_unsupported";
	private const string CodeTemplateMismatch = "weapon_template_mismatch";
	private const string CodeNegativeTimer = "weapon_negative_timer";
	private const string CodeNonFinite = "weapon_non_finite";
	private const string CodeAttributesInvalid = "weapon_attributes_invalid";

	public static int CategoryOf(in AimWeaponInput input)
	{
		if (input.Type == 0) return CategoryEmpty;
		if (input.UseStyle == 1) return CategorySwingMelee;
		if (input.UseStyle == 3) return CategoryThrustMelee;
		if (input.Shoot > 0 && input.NoMelee && input.UseAmmo != 0) return CategoryRangedGun;
		if (input.Shoot > 0 && input.NoMelee) return CategoryMagicProjectile;
		return CategoryOtherUnknown;
	}

	public static int AttackModeOf(WeaponProfile profile, int category)
	{
		if (profile != null) return profile.AttackMode switch
		{
			"swing" => AttackSwing,
			"thrust" => AttackThrust,
			"projectile" => AttackProjectile,
			"hybrid" => AttackHybrid,
			_ => AttackUnknown
		};
		return category switch
		{
			CategorySwingMelee => AttackSwing,
			CategoryThrustMelee => AttackThrust,
			CategoryRangedGun or CategoryMagicProjectile => AttackProjectile,
			_ => AttackUnknown
		};
	}

	public static WeaponV2Facts Map(in AimWeaponInput input, WeaponProfile profile, bool profileConfigValid, string configReason) =>
		Map(in input, profile, profileConfigValid, configReason, true);

	// 入口重载：来源捕获抛异常时传 readOk=false，得到 ReadOk=false 的明确不可用事实。
	public static WeaponV2Facts Map(in AimWeaponInput input, WeaponProfile profile, bool profileConfigValid, string configReason, bool readOk)
	{
		bool present = input.Type != 0;
		int category = CategoryOf(in input);
		bool playerAvailable = input.Present && !input.Dead && !input.Ghost;
		string profileValidate = profile?.Validate() ?? "";
		bool profileOk = profileConfigValid && profile != null && profileValidate == "";
		var reasons = new List<string>(4);
		var known = new bool[ValueCount];
		var values = new float[ValueCount];
		if (!readOk) return WeaponV2Facts.Unavailable(new[] { CodeReadFailed });
		if (!playerAvailable) reasons.Add(CodePlayerUnavailable);
		if (input.Present && !input.AllowedState) reasons.Add(CodeStateUnsupported);
		if (present)
		{
			if (!profileConfigValid) reasons.Add(CodeProfileInvalid);
			else if (profile == null) reasons.Add(CodeProfileMissing);
			else if (profileValidate != "") reasons.Add(CodeProfileInvalid);
			if (profile != null && profile.AttackMode == "hybrid") reasons.Add(CodeHybridUnsupported);
			if (profileOk && profile.AttackMode != "hybrid" && (input.Channel || !TemplateMatches(profile.AttackMode, in input)))
				reasons.Add(CodeTemplateMismatch);
			if (input.Animation < 0 || input.Timer < 0) reasons.Add(CodeNegativeTimer);
			if (input.UseTime < 0 || input.UseAnimation < 0) reasons.Add(CodeAttributesInvalid);
			if (profile != null && (!float.IsFinite(profile.RangeReachPx) ||
				!float.IsFinite(profile.RangeHalfAngleRad) || !float.IsFinite(profile.RangeWidthPx)))
				reasons.Add(CodeNonFinite);
			// 可写值：计时/基础计时来自本次输入；damage/knockback/shoot_speed 不在纯输入中，
			// 保持 mask=0（不填 0 假装真实值）。范围仅在校验通过且武器类型一致时可信。
			if (input.UseTime >= 0) { known[0] = true; values[0] = input.UseTime; }
			if (input.UseAnimation >= 0) { known[1] = true; values[1] = input.UseAnimation; }
			if (input.Animation >= 0) { known[2] = true; values[2] = input.Animation; }
			if (input.Timer >= 0) { known[3] = true; values[3] = input.Timer; }
			// 战斗属性来自 source 的只读 item 读数；未知/非法一律 mask=0，绝不写入非有限值。
			if (input.Attributes.Known && input.Attributes.Damage >= 0 &&
				float.IsFinite(input.Attributes.Knockback) && float.IsFinite(input.Attributes.ShootSpeed))
			{
				known[4] = true;
				values[4] = input.Attributes.Damage;
				known[5] = true;
				values[5] = input.Attributes.Knockback;
				known[6] = true;
				values[6] = input.Attributes.ShootSpeed;
			}
			if (profileOk && profile.WeaponType == input.Type)
			{
				if (float.IsFinite(profile.RangeReachPx)) { known[7] = true; values[7] = profile.RangeReachPx; }
				if (float.IsFinite(profile.RangeHalfAngleRad)) { known[8] = true; values[8] = profile.RangeHalfAngleRad; }
				if (float.IsFinite(profile.RangeWidthPx)) { known[9] = true; values[9] = profile.RangeWidthPx; }
			}
		}
		// 空手没有可比身份，不构造 profile 差异；只有实际持有物品时才逐项比对。
		var differences = !present || profile == null ? Array.Empty<ProfileDifference>() : BuildDifferences(profile, in input);
		bool measurementValid = readOk && playerAvailable && present && reasons.Count == 0;
		int support;
		if (!playerAvailable) support = SupportUnknown;
		else if (!present) support = SupportKnown;
		else if (!profileOk) support = SupportUnknown;
		else if (measurementValid && differences.Length == 0 && category is not (CategoryEmpty or CategoryOtherUnknown)) support = SupportKnown;
		else if (measurementValid) support = SupportPartial;
		else support = SupportUnknown;
		int ammo = input.AmmoStatus is >= AmmoNotRequired and <= AmmoUnknown ? input.AmmoStatus : AmmoUnknown;
		return new WeaponV2Facts
		{
			ReadOk = true,
			MeasurementValid = measurementValid,
			MeasurementReasonCodes = reasons.ToArray(),
			ProfileDifferences = differences,
			ProfileMatches = profileOk && differences.Length == 0,
			Present = present,
			Category = category,
			// 空手没有攻击模式；只有实际持有物品时才映射配置/类别。
			AttackMode = present ? AttackModeOf(profile, category) : AttackUnknown,
			AmmoStatus = ammo,
			SupportStatus = support,
			ValueKnown = known,
			Values = values
		};
	}

	private static bool TemplateMatches(string attackMode, in AimWeaponInput input) => attackMode switch
	{
		"swing" => input.UseStyle == 1 && input.Shoot == 0 && !input.NoMelee,
		"thrust" => input.UseStyle == 3 && input.Shoot == 0 && !input.NoMelee,
		"projectile" => input.Shoot > 0 && input.NoMelee,
		_ => false
	};

	// 固定顺序：weapon_type → weapon_prefix → equipment_signature → base_use_ticks → base_animation_ticks。
	private static ProfileDifference[] BuildDifferences(WeaponProfile profile, in AimWeaponInput input)
	{
		var differences = new List<ProfileDifference>(5);
		AddDifference(differences, "weapon_type", Number(profile.WeaponType), Number(input.Type));
		AddDifference(differences, "weapon_prefix", Number(profile.WeaponPrefix), Number(input.Prefix));
		AddDifference(differences, "equipment_signature", profile.EquipmentSignature ?? "", input.EquipmentSignature ?? "");
		AddDifference(differences, "base_use_ticks", Number(profile.BaseUseTicks), Number(input.UseTime));
		AddDifference(differences, "base_animation_ticks", Number(profile.BaseAnimationTicks), Number(input.UseAnimation));
		return differences.ToArray();
	}

	private static void AddDifference(List<ProfileDifference> differences, string field, string expected, string actual)
	{
		if (expected != actual) differences.Add(new ProfileDifference(field, expected, actual));
	}

	private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

public static class AimWeaponMapper
{
	public static AimObservation MapAim(in AimWeaponInput i)
	{
		if (!i.Present || i.Dead || i.Ghost) return new(0, 0, false, "aim_player_unavailable");
		if (!i.InputAvailable) return new(0, 0, false, "aim_input_unavailable");
		if (!float.IsFinite(i.CenterX) || !float.IsFinite(i.CenterY) ||
			!float.IsFinite(i.MouseX) || !float.IsFinite(i.MouseY)) return new(0, 0, false, "aim_non_finite");
		double x = (double)i.MouseX - i.CenterX, y = (double)i.MouseY - i.CenterY;
		double length = Math.Sqrt(x * x + y * y);
		if (length <= 0.001) return new(0, 0, false, "aim_zero_direction");
		return new((float)(x / length), (float)(y / length), true, "");
	}

	public static AimWeaponResult Map(in AimWeaponInput i, WeaponProfile profile, string configReason = "")
	{
		var aim = MapAim(i);
		string reason = configReason;
		if (reason == "") reason = profile == null ? "profile_missing" : profile.Validate();
		if (reason == "" && profile.AttackMode == "hybrid") reason = "unsupported_hybrid_adapter";
		if (reason == "" && (!i.Present || i.Dead || i.Ghost)) reason = "weapon_player_unavailable";
		if (reason == "" && !i.AllowedState) reason = "weapon_state_unsupported";
		if (reason == "" && i.Type != profile.WeaponType) reason = "weapon_type_mismatch";
		if (reason == "" && i.Prefix != profile.WeaponPrefix) reason = "weapon_prefix_profile_mismatch";
		if (reason == "" && i.EquipmentSignature != profile.EquipmentSignature) reason = "equipment_signature_mismatch";
		if (reason == "" && (i.UseTime != profile.BaseUseTicks || i.UseAnimation != profile.BaseAnimationTicks)) reason = "weapon_base_timing_mismatch";
		// 只接受配置声明且形态相符的简单模板；不能靠 useStyle 自动推断配置。
		if (reason == "" && (i.Channel || !(profile.AttackMode switch
		{
			"swing" => i.UseStyle == 1 && i.Shoot == 0 && !i.NoMelee,
			"thrust" => i.UseStyle == 3 && i.Shoot == 0 && !i.NoMelee,
			"projectile" => i.Shoot > 0 && i.NoMelee,
			_ => false
		}))) reason = "weapon_template_mismatch";
		bool matches = reason == "";
		if (matches && (i.Animation < 0 || i.Timer < 0)) reason = "weapon_negative_timer";
		var weapon = reason == "" ? new WeaponObservation(i.Animation, i.Timer, true, "") : new(0, 0, false, reason);
		WeaponEnvelope envelope = default;
		if (weapon.Valid && profile.RangeVerified && profile.RangeShape != "none")
		{
			bool facing = profile.AimMode == "facing";
			if ((facing && i.Facing is -1 or 1) || (!facing && aim.Valid))
				envelope = new(profile.RangeShape, facing ? i.Facing : aim.X, facing ? 0 : aim.Y,
					profile.RangeReachPx, profile.RangeHalfAngleRad, profile.RangeWidthPx, true);
		}
		return new(aim, weapon, envelope, profile?.ProfileId ?? "", matches);
	}
}
