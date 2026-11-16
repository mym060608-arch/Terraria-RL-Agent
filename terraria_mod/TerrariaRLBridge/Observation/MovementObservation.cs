using System;
using System.Collections.Generic;

namespace TerrariaRLBridge.Observation;

// 顺序对应契约 4.2 的十二个移动能力字段；本组无效时整组清零。
// 前六个为能力存在性/资源状态，后六个为当前实际生效的运动参数，当前速度仍由 T02 的 player_velocity 提供。
public readonly record struct MovementObservationFields(
	bool ExtraJumpEnabled, bool ExtraJumpAvailable, bool DashEnabled,
	int DashCooldownTicks, bool FlightEnabled, float FlightRemainingRatio,
	float NormalRunSpeedCap, float SprintSpeedCap, float RunAcceleration,
	float JumpLaunchSpeed, int JumpDurationTicks, bool AutoJumpEnabled);

// 纯值输入：只保存映射所需状态，使规则可脱离游戏运行测试。
// ExtraJumpStateReadable 为 P03-T04 追加的尾部可选参数：ExtraJumps 不可读时置 false。
public readonly record struct MovementObservationInput(
	bool Present, bool Dead, bool Ghost, float GravityDirection, bool Mounted, bool VanillaContext,
	bool SupportedJumpEnabled, bool SupportedJumpAvailable, bool BlockExtraJumps,
	int DashType, int DashDelay,
	int WingsLogic, int WingTimeMax, float WingTime, bool UnlimitedFlight,
	float NormalRunSpeedCap, float SprintSpeedCap, float RunAcceleration,
	float JumpLaunchSpeed, int JumpDurationTicks, bool AutoJumpEnabled,
	bool ExtraJumpStateReadable = true);

// 十二个字段以外的内容均为调试/有效性层，不进入模型向量，也不是完整 V1 的 sample_usable。
public readonly record struct MovementObservationResult(
	MovementObservationFields Fields, bool Valid, string InvalidReason, string State,
	string EnabledJumps, string UnsupportedSources, int DashType, int DashDelay,
	int WingsLogic, int WingTimeMax, float WingTime, bool BlockExtraJumps,
	bool DesertBoots, bool RunningOnSand, bool JumpBoost, bool FrogLegBoost, float JumpSpeedBoost)
{
	// P03-T04 §4.2：V2 逐字段能力事实。追加视图，不改变 V1 字段/理由/状态字符串。
	public MovementV2Facts V2 { get; init; }
}

// P03-T04 §4.2：纯数据移动能力事实。未知字段 mask=0，值全部有限。
public readonly record struct MovementV2Facts
{
	public const int SupportKnown = 0;
	public const int SupportPartial = 1;
	public const int SupportUnknown = 2;
	public const int ValueCount = 12;

	public bool ReadOk { get; init; }
	public int SupportStatus { get; init; }
	public bool[] ValueKnown { get; init; }
	public float[] Values { get; init; }
	public string[] UnsupportedSources { get; init; }
	public string[] ReasonCodes { get; init; }

	public static MovementV2Facts Unavailable(string reason) => new()
	{
		ReadOk = false,
		SupportStatus = SupportUnknown,
		ValueKnown = new bool[ValueCount],
		Values = new float[ValueCount],
		UnsupportedSources = Array.Empty<string>(),
		ReasonCodes = string.IsNullOrEmpty(reason) ? Array.Empty<string>() : new[] { reason }
	};

	// 数组字段按内容比较：既有“同状态两次采集结果相等”的断言依赖值语义。
	public bool Equals(MovementV2Facts other) =>
		ReadOk == other.ReadOk && SupportStatus == other.SupportStatus &&
		Same(ValueKnown, other.ValueKnown) && Same(Values, other.Values) &&
		Same(UnsupportedSources, other.UnsupportedSources) && Same(ReasonCodes, other.ReasonCodes);

	public override int GetHashCode()
	{
		var hash = new HashCode();
		hash.Add(ReadOk);
		hash.Add(SupportStatus);
		if (ValueKnown != null) foreach (bool value in ValueKnown) hash.Add(value);
		if (Values != null) foreach (float value in Values) hash.Add(value);
		if (UnsupportedSources != null) foreach (string value in UnsupportedSources) hash.Add(value ?? "");
		if (ReasonCodes != null) foreach (string value in ReasonCodes) hash.Add(value ?? "");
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

	// P03-T04 §4.2：有容错的逐字段映射。不得因 unsupported 玩家状态或未知来源把整组置 unknown。
	public static MovementV2Facts MapV2(in MovementObservationInput input)
	{
		if (!input.Present) return MovementV2Facts.Unavailable("movement_player_missing");
		var known = new bool[MovementV2Facts.ValueCount];
		var values = new float[MovementV2Facts.ValueCount];
		var reasons = new List<string>(4);
		// 额外跳跃：只有实际读到 ExtraJumps 才可信。
		if (input.ExtraJumpStateReadable)
		{
			known[0] = true;
			values[0] = input.SupportedJumpEnabled ? 1f : 0f;
			known[1] = true;
			values[1] = input.SupportedJumpEnabled && input.SupportedJumpAvailable && !input.BlockExtraJumps ? 1f : 0f;
		}
		else AddReason(reasons, "extra_jump_state_unavailable");
		// 冲刺：仅已核验类型可解释；负值按既有语义映射为 0。
		if (input.DashType is 0 or 1 or 2 or 3 or 5)
		{
			bool dash = input.DashType != 0;
			known[2] = true;
			values[2] = dash ? 1f : 0f;
			if (input.DashDelay >= -1)
			{
				known[3] = true;
				values[3] = dash ? Math.Max(0, input.DashDelay) : 0f;
			}
			else AddReason(reasons, "invalid_dash_delay");
		}
		else AddReason(reasons, "unsupported_dash_type");
		// 飞行：无限飞行只掩码剩余比例；无翅膀时 0 是已确认的“无飞行能力”。
		if (input.WingsLogic < 0) AddReason(reasons, "invalid_wing_logic");
		else
		{
			bool flight = input.WingsLogic > 0;
			known[4] = true;
			values[4] = flight ? 1f : 0f;
			if (!flight)
			{
				known[5] = true;
				values[5] = 0f;
			}
			else if (input.UnlimitedFlight) AddReason(reasons, "unsupported_unlimited_flight");
			else if (input.WingTimeMax == 0) AddReason(reasons, "invalid_wing_time_max");
			else if (!float.IsFinite(input.WingTime) || input.WingTime < 0f || input.WingTime > input.WingTimeMax)
				AddReason(reasons, "invalid_wing_time");
			else
			{
				known[5] = true;
				float ratio = input.WingTime / input.WingTimeMax;
				values[5] = float.IsFinite(ratio) ? Math.Clamp(ratio, 0f, 1f) : 0f;
				if (!float.IsFinite(ratio)) known[5] = false;
			}
		}
		// 运动参数逐字段掩码，不因单个读数异常整组 unknown。
		if (float.IsFinite(input.NormalRunSpeedCap) && input.NormalRunSpeedCap > 0f)
		{
			known[6] = true;
			values[6] = input.NormalRunSpeedCap;
		}
		else AddReason(reasons, "invalid_run_parameters");
		if (float.IsFinite(input.SprintSpeedCap) && input.SprintSpeedCap > 0f)
		{
			known[7] = true;
			values[7] = input.SprintSpeedCap;
		}
		else AddReason(reasons, "invalid_run_parameters");
		if (float.IsFinite(input.RunAcceleration) && input.RunAcceleration >= 0f)
		{
			known[8] = true;
			values[8] = input.RunAcceleration;
		}
		else AddReason(reasons, "invalid_run_parameters");
		if (float.IsFinite(input.JumpLaunchSpeed) && input.JumpLaunchSpeed >= 0f)
		{
			known[9] = true;
			values[9] = input.JumpLaunchSpeed;
		}
		else AddReason(reasons, "invalid_jump_parameters");
		if (input.JumpDurationTicks >= 0)
		{
			known[10] = true;
			values[10] = input.JumpDurationTicks;
		}
		else AddReason(reasons, "invalid_jump_parameters");
		known[11] = true;
		values[11] = input.AutoJumpEnabled ? 1f : 0f;
		bool allKnown = true;
		for (int i = 0; i < known.Length; i++) allKnown &= known[i];
		int support = allKnown && reasons.Count == 0 ? MovementV2Facts.SupportKnown : MovementV2Facts.SupportPartial;
		return new MovementV2Facts
		{
			ReadOk = true,
			SupportStatus = support,
			ValueKnown = known,
			Values = values,
			UnsupportedSources = Array.Empty<string>(),
			ReasonCodes = reasons.ToArray()
		};
	}

	private static void AddReason(List<string> reasons, string code)
	{
		if (!reasons.Contains(code)) reasons.Add(code);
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
