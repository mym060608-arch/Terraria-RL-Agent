using System;

namespace TerrariaRLBridge.Observation;

// 值类型输入隔离游戏对象；映射只读取这一份采样，不持有 Player 引用。
public readonly record struct PlayerObservationInput(
	bool Present, float VelocityX, float VelocityY, int Life, int LifeMax,
	bool Dead, int Facing, float GravityDirection, float CenterX, float CenterY);

public readonly record struct PlayerObservation(
	float VelocityX, float VelocityY, float HealthRatio, bool Dead,
	sbyte Facing, sbyte GravityDirection);

// Valid 仅对应玩家组，不是完整 V1 的 validity 或 sample_usable。
public readonly record struct PlayerObservationResult(
	PlayerObservation Fields, bool Valid, string InvalidReason, float CenterX, float CenterY);

public static class PlayerObservationMapper
{
	public static PlayerObservationResult Invalid(string reason) => new(default, false, reason, 0, 0);

	public static PlayerObservationResult Map(in PlayerObservationInput input)
	{
		if (!input.Present)
			return Invalid("player_missing_or_inactive");
		if (!float.IsFinite(input.VelocityX) || !float.IsFinite(input.VelocityY) ||
			!float.IsFinite(input.CenterX) || !float.IsFinite(input.CenterY))
			return Invalid("player_non_finite");
		if (input.LifeMax <= 0 || input.Life < 0 || input.Life > input.LifeMax)
			return Invalid("player_health_out_of_range");
		if (input.Facing != -1 && input.Facing != 1)
			return Invalid("player_facing_out_of_range");
		if (input.GravityDirection != -1f && input.GravityDirection != 1f)
			return Invalid("player_gravity_out_of_range");

		// 保留原始 px/Tick；归一化和完整向量拼接由后续模型适配层负责。
		return new(new(input.VelocityX, input.VelocityY,
			input.Dead ? 0f : (float)input.Life / input.LifeMax, input.Dead,
			(sbyte)input.Facing, (sbyte)input.GravityDirection), true, "", input.CenterX, input.CenterY);
	}
}
