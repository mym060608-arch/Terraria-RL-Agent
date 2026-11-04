using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TerrariaRLBridge.Observation;

public readonly record struct AimObservation(float X, float Y, bool Valid, string InvalidReason);
public readonly record struct WeaponObservation(int AnimationTicks, int UseTimerTicks, bool Valid, string InvalidReason);
// 范围和配置属于诊断/配置层，不是新增模型字段，也不是瞬时命中框。
public readonly record struct WeaponEnvelope(string Shape, float AxisX, float AxisY,
	float Reach, float HalfAngle, float Width, bool Valid);
public readonly record struct AimWeaponResult(AimObservation Aim, WeaponObservation Weapon,
	WeaponEnvelope Envelope, string ProfileId, bool ProfileMatches, WeaponDiagnostics Diagnostics = default);

// 仅供人工核对，禁止拼入既定模型向量。投射物是当前活动实体，不推断本次发射。
public readonly record struct WeaponDiagnostics(string Identity, string Template, string RangeStatus,
	string AmmoStatus, int Prefix, int Damage, float Knockback, float ItemShootSpeed,
	int AmmoType, int AmmoStack, int AmmoDamage, float AmmoShootSpeed, int AmmoProjectileType,
	int ActiveProjectileCount, int ProjectileSlot, float ProjectileVelocityX, float ProjectileVelocityY,
	string CalibrationStatus = "unavailable");
public readonly record struct AimWeaponInput(bool Present, bool Dead, bool Ghost, bool InputAvailable,
	float CenterX, float CenterY, float MouseX, float MouseY, int Facing, bool AllowedState,
	int Type, int Prefix, int Animation, int Timer, int UseTime, int UseAnimation,
	int UseStyle, int Shoot, bool Channel, bool NoMelee, string EquipmentSignature);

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
