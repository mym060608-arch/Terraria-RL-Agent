using System;

namespace TerrariaRLBridge.Observation;

// 顺序对应契约 4.2 的十二个移动能力字段；本组无效时整组清零。
// 前六个为能力存在性/资源状态，后六个为当前实际生效的运动参数，当前速度仍由 T02 的 player_velocity 提供。
public readonly record struct MovementObservationFields(
	bool ExtraJumpEnabled, bool ExtraJumpAvailable, bool DashEnabled,
	int DashCooldownTicks, bool FlightEnabled, float FlightRemainingRatio,
	float NormalRunSpeedCap, float SprintSpeedCap, float RunAcceleration,
	float JumpLaunchSpeed, int JumpDurationTicks, bool AutoJumpEnabled);

// 纯值输入：只保存映射所需状态，使规则可脱离游戏运行测试。
public readonly record struct MovementObservationInput(
	bool Present, bool Dead, bool Ghost, float GravityDirection, bool Mounted, bool VanillaContext,
	bool SupportedJumpEnabled, bool SupportedJumpAvailable, bool BlockExtraJumps,
	int DashType, int DashDelay,
	int WingsLogic, int WingTimeMax, float WingTime, bool UnlimitedFlight,
	float NormalRunSpeedCap, float SprintSpeedCap, float RunAcceleration,
	float JumpLaunchSpeed, int JumpDurationTicks, bool AutoJumpEnabled);

// 十二个字段以外的内容均为调试/有效性层，不进入模型向量，也不是完整 V1 的 sample_usable。
public readonly record struct MovementObservationResult(
	MovementObservationFields Fields, bool Valid, string InvalidReason, string State,
	string EnabledJumps, string UnsupportedSources, int DashType, int DashDelay,
	int WingsLogic, int WingTimeMax, float WingTime, bool BlockExtraJumps,
	bool DesertBoots, bool RunningOnSand, bool JumpBoost, bool FrogLegBoost, float JumpSpeedBoost);

public static class MovementObservationMapper
{
	public static MovementObservationResult Invalid(string reason) =>
		new(default, false, reason, "invalid", "", "", 0, 0, 0, 0, 0, false,
			false, false, false, false, 0f);

	public static MovementObservationResult Map(in MovementObservationInput input)
	{
		string reason = Validate(input);
		if (reason != "") return Invalid(reason);
		bool dash = input.DashType != 0;
		bool flight = input.WingsLogic > 0;
		// 冲刺负值不是冷却：本机 2026.09.3.1 的 DashMovement 用 -1 表示冲刺进行中，
		// 冷却只在 >0 时逐 Tick 递减，因此负值按核验后的语义映射为 0。
		int cooldown = dash ? Math.Max(0, input.DashDelay) : 0;
		// Available 已包含 Enabled，这里仍显式与 Enabled、blockExtraJumps 组合。
		bool jumpAvailable = input.SupportedJumpEnabled && input.SupportedJumpAvailable && !input.BlockExtraJumps;
		// 只保留原始比例，模型侧归一化留给后续适配层。
		float ratio = flight ? input.WingTime / input.WingTimeMax : 0f;
		return new(new(input.SupportedJumpEnabled, jumpAvailable, dash, cooldown, flight, ratio,
			input.NormalRunSpeedCap, input.SprintSpeedCap, input.RunAcceleration,
			input.JumpLaunchSpeed, input.JumpDurationTicks, input.AutoJumpEnabled), true, "", "",
			"", "", input.DashType, input.DashDelay, input.WingsLogic, input.WingTimeMax, input.WingTime,
			input.BlockExtraJumps, false, false, false, false, 0f);
	}

	private static string Validate(in MovementObservationInput input)
	{
		if (!input.Present) return "movement_player_missing";
		if (input.Dead || input.Ghost) return "movement_player_not_alive";
		// 反重力与坐骑会改变能力集合，固定配装不支持，按不允许的玩家状态处理。
		if (input.GravityDirection != 1f || input.Mounted) return "unsupported_player_state";
		if (!input.VanillaContext) return "unsupported_mod_context";
		// 1=Tabi/MasterNinjaGear，2=ShieldOfCthulhu，3=SolarFlare，5=CrystalNinja；
		// 其他取值无已核验来源，不能当成某一种冲刺。
		if (input.DashType is not (0 or 1 or 2 or 3 or 5)) return "unsupported_dash_type";
		if (input.DashDelay < -1) return "invalid_dash_delay";
		if (input.WingsLogic < 0) return "invalid_wing_logic";
		// 有翅膀却读到非正的分母属于读取无效，而不是“资源已用尽”。
		if (input.WingTimeMax < 0 || input.WingsLogic > 0 && input.WingTimeMax == 0)
			return "invalid_wing_time_max";
		// Soaring Insignia 等无限飞行不套用有限时长翅膀语义。
		if (input.WingsLogic > 0 && input.UnlimitedFlight) return "unsupported_unlimited_flight";
		if (input.WingsLogic > 0 && (!float.IsFinite(input.WingTime) || input.WingTime < 0f ||
			input.WingTime > input.WingTimeMax)) return "invalid_wing_time";
		// 运动参数必须是当前实际生效的有限值；读不到时不得用固定装备常量顶替。
		if (!float.IsFinite(input.NormalRunSpeedCap) || input.NormalRunSpeedCap <= 0f ||
			!float.IsFinite(input.SprintSpeedCap) || input.SprintSpeedCap <= 0f ||
			!float.IsFinite(input.RunAcceleration) || input.RunAcceleration < 0f)
			return "invalid_run_parameters";
		if (!float.IsFinite(input.JumpLaunchSpeed) || input.JumpLaunchSpeed < 0f ||
			input.JumpDurationTicks < 0) return "invalid_jump_parameters";
		return "";
	}
}
