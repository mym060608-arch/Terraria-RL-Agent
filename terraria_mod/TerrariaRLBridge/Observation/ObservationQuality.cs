using System;
using System.Collections.Generic;
using System.Text.Json;

namespace TerrariaRLBridge.Observation;

// observation-quality-1：把同一次采样的有效性拆成组级 read/support/present 与稳定原因代码。
// 本文件为纯 C#（不引用 Terraria API），只解释 PlayerObservationSample 中的纯值事实。
public enum ObservationReadStatus { Ok = 0, Missing = 1, Error = 2 }
public enum ObservationSupportStatus { Known = 0, Partial = 1, Unknown = 2 }

// 单个观测组的质量事实；构造后不可变，可在网络线程安全序列化。
public sealed record ObservationGroupFacts
{
	public ObservationReadStatus ReadStatus { get; init; }
	public ObservationSupportStatus SupportStatus { get; init; }
	public bool Present { get; init; }
	public IReadOnlyList<string> ReasonCodes { get; init; } = Array.Empty<string>();

	public static ObservationGroupFacts Ok(bool present, ObservationSupportStatus support = ObservationSupportStatus.Known, params string[] codes) =>
		new() { ReadStatus = ObservationReadStatus.Ok, SupportStatus = support, Present = present, ReasonCodes = ObservationQualityCodes.Clean(codes) };

	public static ObservationGroupFacts Missing(params string[] codes) =>
		new() { ReadStatus = ObservationReadStatus.Missing, SupportStatus = ObservationSupportStatus.Unknown, Present = false, ReasonCodes = ObservationQualityCodes.Clean(codes) };

	public static ObservationGroupFacts Error(params string[] codes) =>
		new() { ReadStatus = ObservationReadStatus.Error, SupportStatus = ObservationSupportStatus.Unknown, Present = false, ReasonCodes = ObservationQualityCodes.Clean(codes) };
}

public static class ObservationQualityGroups
{
	public const int Count = 10;
	public const int Player = 0, Target = 1, Aim = 2, Weapon = 3, Buff = 4, Hook = 5, Movement = 6, Terrain = 7, Environment = 8, Projectiles = 9;
	public static IReadOnlyList<string> Names { get; } = Array.AsReadOnly(new[]
	{
		"player", "target", "aim", "weapon", "buff", "hook", "movement", "terrain", "environment", "projectiles"
	});
}

// 武器 profile 的字段级差异；Expected 取配置值，Actual 取实际读数（数字用 invariant 字符串）。
public readonly record struct ProfileDifference(string Field, string Expected, string Actual);

public sealed record WeaponQualityFacts
{
	public bool ReadOk { get; init; }
	public bool MeasurementValid { get; init; }
	public string[] MeasurementReasonCodes { get; init; } = Array.Empty<string>();
	public string ProfileId { get; init; } = "";
	public bool ProfileMatches { get; init; }
	public IReadOnlyList<ProfileDifference> ProfileDifferences { get; init; } = Array.Empty<ProfileDifference>();
}

public sealed record MovementQualityFacts
{
	public bool ReadOk { get; init; }
	public bool[] FieldKnown { get; init; } = Array.Empty<bool>();
	public string[] SupportedSources { get; init; } = Array.Empty<string>();
	public string[] UnsupportedSources { get; init; } = Array.Empty<string>();
	public string[] ReasonCodes { get; init; } = Array.Empty<string>();
}

// 网格质量计数：Known/Unknown/Error 之和恒为 Total（17*17=289）。
public readonly record struct CellQualitySummary(int Total, int Known, int Unknown, int Error);

public sealed record TargetQualityFacts
{
	public bool ReadOk { get; init; }
	public bool ScanComplete { get; init; }
	public bool Present { get; init; }
}

public sealed record ProjectileQualityFacts
{
	public bool ReadOk { get; init; }
	public bool CoverageComplete { get; init; }
	public int UnsupportedCount { get; init; }
	public bool Overflow { get; init; }
}

// observation-quality-1 的完整事实；所有成员在构造后保持不变（init + 只读数组副本）。
public sealed record ObservationQualityFacts
{
	public const string SchemaVersion = "observation-quality-1";
	public IReadOnlyList<ObservationGroupFacts> Groups { get; init; } = Array.Empty<ObservationGroupFacts>();
	public bool CaptureFault { get; init; }
	public IReadOnlyList<string> CaptureFaultCodes { get; init; } = Array.Empty<string>();
	public bool Alive { get; init; }
	public bool InputAvailable { get; init; }
	public bool LifecycleNormal { get; init; }
	public string FingerprintVersion { get; init; } = "equipment-v1";
	public string FingerprintValue { get; init; } = "";
	public WeaponQualityFacts Weapon { get; init; } = new();
	public MovementQualityFacts Movement { get; init; } = new();
	public CellQualitySummary Terrain { get; init; }
	public CellQualitySummary Environment { get; init; }
	public TargetQualityFacts Target { get; init; } = new();
	public ProjectileQualityFacts Projectiles { get; init; } = new();
	// 10 个 legacy 风格首因，仅诊断；不参与 V2 向量编码。
	public string[] InvalidGroupReasons { get; init; } = Array.Empty<string>();
}

// 稳定原因代码工具：去掉异常类型后缀，保留契约中固定的前缀。
internal static class ObservationQualityCodes
{
	public static string Stable(string reason, string fallback)
	{
		if (string.IsNullOrEmpty(reason)) return fallback;
		int colon = reason.IndexOf(':');
		return colon > 0 ? reason[..colon] : reason;
	}

	public static IReadOnlyList<string> Clean(string[] codes)
	{
		if (codes == null || codes.Length == 0) return Array.Empty<string>();
		var list = new List<string>(codes.Length);
		foreach (string code in codes)
		{
			// 原因代码已经是稳定形式（可能含 field 后缀），这里只过滤空值并去重，不截断。
			if (string.IsNullOrEmpty(code)) continue;
			if (!list.Contains(code)) list.Add(code);
		}
		return list.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(list.ToArray());
	}

	public static string[] StableArray(string[] codes, string fallback)
	{
		if (codes == null || codes.Length == 0) return new[] { fallback };
		var list = new List<string>(codes.Length);
		foreach (string code in codes)
		{
			if (string.IsNullOrEmpty(code)) continue;
			string stable = Stable(code, fallback);
			if (!list.Contains(stable)) list.Add(stable);
		}
		return list.Count == 0 ? new[] { fallback } : list.ToArray();
	}

	public static string[] AddOnce(string[] values, string code)
	{
		if (string.IsNullOrEmpty(code)) return values ?? Array.Empty<string>();
		var list = values == null ? new List<string>(1) : new List<string>(values);
		if (!list.Contains(code)) list.Add(code);
		return list.ToArray();
	}
}

// 纯分类器：只读 PlayerObservationSample 的纯值字段，不访问游戏 API、不校验会话/序号（发布前草稿身份为 0）。
public static class ObservationQualityClassifier
{
	public static ObservationQualityFacts Classify(in PlayerObservationSample sample)
	{
		var groups = new ObservationGroupFacts[ObservationQualityGroups.Count];
		string[] captureFaultCodes = Array.Empty<string>();

		// player：唯一的组级故障会被提升为 V2 核心 capture_fault。
		bool playerOk = sample.Player.Valid;
		if (playerOk) groups[ObservationQualityGroups.Player] = ObservationGroupFacts.Ok(true);
		else if (sample.Player.InvalidReason == "player_missing_or_inactive")
			groups[ObservationQualityGroups.Player] = ObservationGroupFacts.Missing("player_missing");
		else groups[ObservationQualityGroups.Player] = ObservationGroupFacts.Error(
			ObservationQualityCodes.Stable(sample.Player.InvalidReason, "player_read_failed"));
		bool captureFault = !playerOk;
		if (captureFault) captureFaultCodes = new[] { "player_read_failed" };

		// target
		if (sample.Target.Valid) groups[ObservationQualityGroups.Target] = ObservationGroupFacts.Ok(sample.Target.Fields.Present);
		else if (sample.Target.InvalidReason is "target_player_reference_invalid" or "target_context_invalid")
			groups[ObservationQualityGroups.Target] = ObservationGroupFacts.Missing(
				ObservationQualityCodes.Stable(sample.Target.InvalidReason, "target_missing"));
		else groups[ObservationQualityGroups.Target] = ObservationGroupFacts.Error(
			ObservationQualityCodes.Stable(sample.Target.InvalidReason, "target_read_failed"));

		// aim
		if (sample.AimWeapon.Aim.Valid) groups[ObservationQualityGroups.Aim] = ObservationGroupFacts.Ok(true);
		else if (sample.AimWeapon.Aim.InvalidReason == "aim_input_unavailable")
			groups[ObservationQualityGroups.Aim] = ObservationGroupFacts.Missing("aim_input_unavailable");
		else if (sample.AimWeapon.Aim.InvalidReason != null &&
			sample.AimWeapon.Aim.InvalidReason.StartsWith("aim_player_unavailable", StringComparison.Ordinal))
			groups[ObservationQualityGroups.Aim] = ObservationGroupFacts.Missing(
				ObservationQualityCodes.Stable(sample.AimWeapon.Aim.InvalidReason, "aim_player_unavailable"));
		else groups[ObservationQualityGroups.Aim] = ObservationGroupFacts.Error(
			ObservationQualityCodes.Stable(sample.AimWeapon.Aim.InvalidReason, "aim_read_failed"));

		// weapon：由 WeaponV2Facts 决定，profile 差异只降 support 到 partial，不改变 read_ok。
		WeaponV2Facts weaponFactsV2 = sample.AimWeapon.V2;
		string[] weaponGroupCodes;
		if (!weaponFactsV2.ReadOk)
		{
			weaponGroupCodes = ObservationQualityCodes.StableArray(weaponFactsV2.MeasurementReasonCodes, "weapon_read_failed");
			groups[ObservationQualityGroups.Weapon] = ObservationGroupFacts.Error(weaponGroupCodes);
		}
		else
		{
			weaponGroupCodes = ObservationQualityCodes.AddOnce(weaponFactsV2.MeasurementReasonCodes, null);
			if (weaponFactsV2.ProfileDifferences != null)
				foreach (var difference in weaponFactsV2.ProfileDifferences)
					weaponGroupCodes = ObservationQualityCodes.AddOnce(weaponGroupCodes, "weapon_profile_difference:" + difference.Field);
			groups[ObservationQualityGroups.Weapon] = ObservationGroupFacts.Ok(weaponFactsV2.Present,
				MapSupport(weaponFactsV2.SupportStatus), weaponGroupCodes);
		}
		var weapon = new WeaponQualityFacts
		{
			ReadOk = weaponFactsV2.ReadOk,
			MeasurementValid = weaponFactsV2.MeasurementValid,
			MeasurementReasonCodes = Copy(weaponFactsV2.MeasurementReasonCodes),
			ProfileId = sample.AimWeapon.ProfileId ?? "",
			ProfileMatches = weaponFactsV2.ProfileMatches,
			ProfileDifferences = Copy(weaponFactsV2.ProfileDifferences)
		};

		// buff：UnknownEffect 只把 support 降为 partial（已知类别仍保留），present 表示有生效中的 Buff。
		BuffObservationResult buff = sample.Buff;
		if (buff.Valid)
		{
			string[] buffCodes = ObservationQualityCodes.AddOnce(buff.ReasonCodes, null);
			if (buff.Fields.UnknownEffect) buffCodes = ObservationQualityCodes.AddOnce(buffCodes, "buff_effect_unknown");
			groups[ObservationQualityGroups.Buff] = ObservationGroupFacts.Ok(buff.Fields.Count > 0,
				buff.Fields.UnknownEffect ? ObservationSupportStatus.Partial : ObservationSupportStatus.Known, buffCodes);
		}
		else if (buff.InvalidReason == "buff_player_missing")
			groups[ObservationQualityGroups.Buff] = ObservationGroupFacts.Missing("buff_player_missing");
		else groups[ObservationQualityGroups.Buff] = ObservationGroupFacts.Error(
			ObservationQualityCodes.Stable(buff.InvalidReason, "buff_read_failed"));

		// hook：读取失败时 present 仍取 Equipped（真实已知的装备状态）。
		HookV2Facts hookFactsV2 = sample.Hook.V2;
		if (!hookFactsV2.ReadOk)
			groups[ObservationQualityGroups.Hook] = new ObservationGroupFacts
			{
				ReadStatus = ObservationReadStatus.Error,
				SupportStatus = ObservationSupportStatus.Unknown,
				Present = hookFactsV2.Equipped,
				ReasonCodes = ObservationQualityCodes.Clean(
					ObservationQualityCodes.StableArray(hookFactsV2.ReasonCodes, "hook_read_failed"))
			};
		else groups[ObservationQualityGroups.Hook] = ObservationGroupFacts.Ok(hookFactsV2.Equipped,
			MapSupport(hookFactsV2.SupportStatus), ObservationQualityCodes.StableArray(hookFactsV2.ReasonCodes, null));

		// movement：movement 是泛化合同的核心组；读取失败时玩家仍存在，present=true。
		MovementV2Facts movementFactsV2 = sample.Movement.V2;
		if (!movementFactsV2.ReadOk)
			groups[ObservationQualityGroups.Movement] = new ObservationGroupFacts
			{
				ReadStatus = ObservationReadStatus.Error,
				SupportStatus = ObservationSupportStatus.Unknown,
				Present = true,
				ReasonCodes = ObservationQualityCodes.Clean(
					ObservationQualityCodes.StableArray(movementFactsV2.ReasonCodes, "movement_read_failed"))
			};
		else groups[ObservationQualityGroups.Movement] = ObservationGroupFacts.Ok(true,
			MapSupport(movementFactsV2.SupportStatus), ObservationQualityCodes.StableArray(movementFactsV2.ReasonCodes, null));

		var movement = new MovementQualityFacts
		{
			ReadOk = movementFactsV2.ReadOk,
			FieldKnown = new bool[12],
			SupportedSources = SplitSources(sample.Movement.EnabledJumps),
			UnsupportedSources = movementFactsV2.UnsupportedSources is { Length: > 0 }
				? Copy(movementFactsV2.UnsupportedSources)
				: SplitSources(sample.Movement.UnsupportedSources),
			ReasonCodes = Copy(movementFactsV2.ReasonCodes)
		};
		if (movementFactsV2.ValueKnown != null)
			for (int i = 0; i < movement.FieldKnown.Length && i < movementFactsV2.ValueKnown.Length; i++)
				movement.FieldKnown[i] = movementFactsV2.ValueKnown[i];

		// terrain：结构失败是 missing，单元格读取异常是 error，局部未知只降 support 为 partial。
		int terrainKnown = 0, terrainUnknown = 0, terrainError = 0;
		TerrainObservationResult terrain = sample.Terrain;
		if (terrain == null) groups[ObservationQualityGroups.Terrain] = ObservationGroupFacts.Missing("terrain_missing");
		else
		{
			string reason = terrain.InvalidReason ?? "";
			if (reason is "terrain_player_missing" or "terrain_world_unloaded" or "terrain_coordinates_invalid" or "terrain_feet_outside_window")
				groups[ObservationQualityGroups.Terrain] = ObservationGroupFacts.Missing(ObservationQualityCodes.Stable(reason, "terrain_missing"));
			else if (reason.StartsWith("terrain_read_failed", StringComparison.Ordinal))
				groups[ObservationQualityGroups.Terrain] = ObservationGroupFacts.Error(ObservationQualityCodes.Stable(reason, "terrain_read_failed"));
			else
			{
				CountTerrainCells(terrain, out terrainKnown, out terrainUnknown, out terrainError);
				string[] codes = CellCodes(terrainUnknown, terrainError, "terrain");
				groups[ObservationQualityGroups.Terrain] = new ObservationGroupFacts
				{
					ReadStatus = terrainError > 0 ? ObservationReadStatus.Error : ObservationReadStatus.Ok,
					SupportStatus = terrainError > 0 || terrainUnknown > 0
						? ObservationSupportStatus.Partial : ObservationSupportStatus.Known,
					Present = true,
					ReasonCodes = ObservationQualityCodes.Clean(codes)
				};
			}
		}

		// environment：breath 无效只置 error + 稳定代码，其余已知格仍保留。
		int environmentKnown = 0, environmentUnknown = 0, environmentError = 0;
		EnvironmentObservationResult environment = sample.Environment;
		if (environment == null) groups[ObservationQualityGroups.Environment] = ObservationGroupFacts.Missing("environment_missing");
		else
		{
			string reason = environment.InvalidReason ?? "";
			if (reason is "environment_player_missing" or "environment_world_unloaded" or "environment_coordinates_invalid")
				groups[ObservationQualityGroups.Environment] = ObservationGroupFacts.Missing(ObservationQualityCodes.Stable(reason, "environment_missing"));
			else if (reason.StartsWith("environment_read_failed", StringComparison.Ordinal))
				groups[ObservationQualityGroups.Environment] = ObservationGroupFacts.Error(ObservationQualityCodes.Stable(reason, "environment_read_failed"));
			else
			{
				CountEnvironmentCells(environment, out environmentKnown, out environmentUnknown, out environmentError);
				var codes = new List<string>(3);
				if (environmentUnknown > 0) codes.Add("environment_cells_unknown");
				if (environmentError > 0) codes.Add("environment_cells_error");
				bool breathInvalid = reason == "environment_breath_invalid";
				if (breathInvalid) codes.Add("environment_breath_invalid");
				groups[ObservationQualityGroups.Environment] = new ObservationGroupFacts
				{
					ReadStatus = breathInvalid || environmentError > 0 ? ObservationReadStatus.Error : ObservationReadStatus.Ok,
					SupportStatus = environmentError > 0 || environmentUnknown > 0
						? ObservationSupportStatus.Partial : ObservationSupportStatus.Known,
					Present = true,
					ReasonCodes = ObservationQualityCodes.Clean(codes.ToArray())
				};
			}
		}

		// projectiles：coverage 不完整只降 partial；读取失败不伪造“无危险”。
		ProjectileObservationResult projectileResult = sample.Projectiles;
		ProjectileObservationV2 projectilesFactsV2 = projectileResult?.V2;
		if (projectilesFactsV2 == null || !projectilesFactsV2.ReadOk)
		{
			string[] codes = projectilesFactsV2 == null
				? new[] { "projectile_read_failed" }
				: ObservationQualityCodes.StableArray(projectilesFactsV2.ReasonCodes, "projectile_read_failed");
			groups[ObservationQualityGroups.Projectiles] = new ObservationGroupFacts
			{
				ReadStatus = ObservationReadStatus.Error,
				SupportStatus = ObservationSupportStatus.Unknown,
				Present = false,
				ReasonCodes = ObservationQualityCodes.Clean(codes)
			};
		}
		else
		{
			var codes = new List<string>(4);
			if (projectilesFactsV2.ReasonCodes != null)
				foreach (string code in projectilesFactsV2.ReasonCodes) if (!string.IsNullOrEmpty(code)) codes.Add(code);
			if (!projectilesFactsV2.CoverageComplete && !codes.Contains("hazard_coverage_incomplete")) codes.Add("hazard_coverage_incomplete");
			if (projectilesFactsV2.Overflow && !codes.Contains("projectile_overflow")) codes.Add("projectile_overflow");
			if (projectilesFactsV2.UnsupportedCount > 0 && !codes.Contains("unsupported_hazard_types")) codes.Add("unsupported_hazard_types");
			bool present = false;
			if (projectilesFactsV2.Present != null)
				foreach (bool slot in projectilesFactsV2.Present) if (slot) { present = true; break; }
			groups[ObservationQualityGroups.Projectiles] = ObservationGroupFacts.Ok(present,
				projectilesFactsV2.CoverageComplete ? ObservationSupportStatus.Known : ObservationSupportStatus.Partial,
				codes.ToArray());
		}

		var target = new TargetQualityFacts
		{
			ReadOk = sample.Target.Valid,
			ScanComplete = sample.Target.Valid,
			Present = sample.Target.Valid && sample.Target.Fields.Present
		};
		var projectiles = new ProjectileQualityFacts
		{
			ReadOk = projectilesFactsV2?.ReadOk ?? false,
			CoverageComplete = projectilesFactsV2?.CoverageComplete ?? false,
			UnsupportedCount = projectilesFactsV2?.UnsupportedCount ?? 0,
			Overflow = projectilesFactsV2?.Overflow ?? false
		};

		var reasons = new string[ObservationQualityGroups.Count];
		reasons[ObservationQualityGroups.Player] = sample.Player.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Target] = sample.Target.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Aim] = sample.AimWeapon.Aim.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Weapon] = sample.AimWeapon.Weapon.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Buff] = buff.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Hook] = sample.Hook.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Movement] = sample.Movement.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Terrain] = terrain?.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Environment] = environment?.InvalidReason ?? "";
		reasons[ObservationQualityGroups.Projectiles] = projectileResult?.InvalidReason ?? "";

		return new ObservationQualityFacts
		{
			Groups = Array.AsReadOnly(groups),
			CaptureFault = captureFault,
			CaptureFaultCodes = captureFaultCodes,
			Alive = sample.Context.Alive,
			InputAvailable = sample.Context.InputAvailable,
			LifecycleNormal = sample.Context.LifecycleNormal,
			FingerprintVersion = "equipment-v1",
			FingerprintValue = "",
			Weapon = weapon,
			Movement = movement,
			Terrain = new CellQualitySummary(17 * 17, terrainKnown, terrainUnknown, terrainError),
			Environment = new CellQualitySummary(17 * 17, environmentKnown, environmentUnknown, environmentError),
			Target = target,
			Projectiles = projectiles,
			InvalidGroupReasons = reasons
		};
	}

	private static ObservationSupportStatus MapSupport(int status) => status switch
	{
		0 => ObservationSupportStatus.Known,
		1 => ObservationSupportStatus.Partial,
		_ => ObservationSupportStatus.Unknown
	};

	private static string[] Copy(string[] values) => values == null ? Array.Empty<string>() : (string[])values.Clone();

	private static IReadOnlyList<ProfileDifference> Copy(ProfileDifference[] values) =>
		values == null ? Array.Empty<ProfileDifference>() : Array.AsReadOnly((ProfileDifference[])values.Clone());

	private static string[] SplitSources(string value)
	{
		if (string.IsNullOrEmpty(value) || value == "-") return Array.Empty<string>();
		return value.Split(new[] { '+', ',' }, StringSplitOptions.RemoveEmptyEntries);
	}

	private static string[] CellCodes(int unknown, int error, string prefix)
	{
		var codes = new List<string>(2);
		if (unknown > 0) codes.Add(prefix + "_cells_unknown");
		if (error > 0) codes.Add(prefix + "_cells_error");
		return codes.ToArray();
	}

	// 单元格质量以 V2 CellStatus 为准；旧结构（CellStatus 缺省）按 V1 known 位与未知格列表保守推断。
	private static void CountTerrainCells(TerrainObservationResult terrain, out int known, out int unknown, out int error)
	{
		known = 0; unknown = 0; error = 0;
		TerrainCellStatus[,] status = terrain.CellStatus;
		if (status != null)
		{
			int rows = status.GetLength(0), columns = status.GetLength(1);
			for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++)
			{
				var cell = r < rows && c < columns ? status[r, c] : TerrainCellStatus.Unknown;
				if (cell == TerrainCellStatus.Known) known++;
				else if (cell == TerrainCellStatus.Error) error++;
				else unknown++;
			}
			return;
		}
		// CellStatus 缺失：整组格按 unknown 计，不从 V1 字段推断“已知安全”。
		unknown = 17 * 17;
	}

	private static void CountEnvironmentCells(EnvironmentObservationResult environment, out int known, out int unknown, out int error)
	{
		known = 0; unknown = 0; error = 0;
		EnvironmentCellStatus[,] status = environment.CellStatus;
		if (status != null)
		{
			int rows = status.GetLength(0), columns = status.GetLength(1);
			for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++)
			{
				var cell = r < rows && c < columns ? status[r, c] : EnvironmentCellStatus.Unknown;
				if (cell == EnvironmentCellStatus.Known) known++;
				else if (cell == EnvironmentCellStatus.Error) error++;
				else unknown++;
			}
			return;
		}
		// CellStatus 缺失：全部格按未知计（hazard_known=0），不从 V1 字段推断安全。
		unknown = 17 * 17;
	}
}

// observation-quality-1 的 JSON 序列化（BridgeProtocol 使用）；键集合/snake_case 固定，不做未知字段扩展。
public static class ObservationQualityJson
{
	public static void WriteExtension(Utf8JsonWriter writer, ObservationQualityFacts facts)
	{
		if (writer == null) throw new ArgumentNullException(nameof(writer));
		if (facts == null) throw new ArgumentNullException(nameof(facts));
		writer.WriteString("quality_schema", ObservationQualityFacts.SchemaVersion);
		writer.WritePropertyName("quality");
		WriteQuality(writer, facts);
	}

	public static void WriteQuality(Utf8JsonWriter writer, ObservationQualityFacts facts)
	{
		if (writer == null) throw new ArgumentNullException(nameof(writer));
		if (facts == null) throw new ArgumentNullException(nameof(facts));
		writer.WriteStartObject();
		writer.WriteBoolean("capture_fault", facts.CaptureFault);
		WriteStrings(writer, "capture_fault_codes", facts.CaptureFaultCodes);
		writer.WriteStartObject("context");
		writer.WriteBoolean("alive", facts.Alive);
		writer.WriteBoolean("input_available", facts.InputAvailable);
		writer.WriteBoolean("lifecycle_normal", facts.LifecycleNormal);
		writer.WriteEndObject();
		writer.WriteStartObject("fingerprint");
		writer.WriteString("version", facts.FingerprintVersion ?? "");
		writer.WriteString("value", facts.FingerprintValue ?? "");
		writer.WriteEndObject();
		writer.WriteStartObject("groups");
		for (int g = 0; g < ObservationQualityGroups.Count; g++)
		{
			ObservationGroupFacts group = facts.Groups != null && g < facts.Groups.Count ? facts.Groups[g] : null;
			writer.WriteStartObject(ObservationQualityGroups.Names[g]);
			writer.WriteString("read_status", ReadStatusName(group?.ReadStatus ?? ObservationReadStatus.Error));
			writer.WriteString("support_status", SupportStatusName(group?.SupportStatus ?? ObservationSupportStatus.Unknown));
			writer.WriteBoolean("present", group?.Present ?? false);
			WriteStrings(writer, "reason_codes", group?.ReasonCodes);
			writer.WriteEndObject();
		}
		writer.WriteEndObject();
		WriteWeapon(writer, facts.Weapon);
		WriteMovement(writer, facts.Movement);
		WriteCellSummary(writer, "terrain", facts.Terrain);
		WriteCellSummary(writer, "environment", facts.Environment);
		WriteTarget(writer, facts.Target);
		WriteProjectiles(writer, facts.Projectiles);
		writer.WriteEndObject();
	}

	private static void WriteWeapon(Utf8JsonWriter writer, WeaponQualityFacts weapon)
	{
		weapon ??= new WeaponQualityFacts();
		writer.WriteStartObject("weapon");
		writer.WriteBoolean("read_ok", weapon.ReadOk);
		writer.WriteBoolean("measurement_valid", weapon.MeasurementValid);
		WriteStrings(writer, "measurement_reason_codes", weapon.MeasurementReasonCodes);
		writer.WriteString("profile_id", weapon.ProfileId ?? "");
		writer.WriteBoolean("profile_matches", weapon.ProfileMatches);
		writer.WriteStartArray("profile_differences");
		if (weapon.ProfileDifferences != null)
			foreach (var difference in weapon.ProfileDifferences)
			{
				writer.WriteStartObject();
				writer.WriteString("field", difference.Field ?? "");
				writer.WriteString("expected", difference.Expected ?? "");
				writer.WriteString("actual", difference.Actual ?? "");
				writer.WriteEndObject();
			}
		writer.WriteEndArray();
		writer.WriteEndObject();
	}

	private static void WriteMovement(Utf8JsonWriter writer, MovementQualityFacts movement)
	{
		movement ??= new MovementQualityFacts();
		writer.WriteStartObject("movement");
		writer.WriteBoolean("read_ok", movement.ReadOk);
		writer.WriteStartArray("field_known");
		for (int i = 0; i < 12; i++)
			writer.WriteBooleanValue(movement.FieldKnown != null && i < movement.FieldKnown.Length && movement.FieldKnown[i]);
		writer.WriteEndArray();
		WriteStrings(writer, "supported_sources", movement.SupportedSources);
		WriteStrings(writer, "unsupported_sources", movement.UnsupportedSources);
		WriteStrings(writer, "reason_codes", movement.ReasonCodes);
		writer.WriteEndObject();
	}

	private static void WriteCellSummary(Utf8JsonWriter writer, string name, CellQualitySummary cells)
	{
		writer.WriteStartObject(name);
		writer.WriteNumber("cells_total", cells.Total);
		writer.WriteNumber("cells_known", cells.Known);
		writer.WriteNumber("cells_unknown", cells.Unknown);
		writer.WriteNumber("cells_error", cells.Error);
		writer.WriteEndObject();
	}

	private static void WriteTarget(Utf8JsonWriter writer, TargetQualityFacts target)
	{
		target ??= new TargetQualityFacts();
		writer.WriteStartObject("target");
		writer.WriteBoolean("read_ok", target.ReadOk);
		writer.WriteBoolean("scan_complete", target.ScanComplete);
		writer.WriteBoolean("present", target.Present);
		writer.WriteEndObject();
	}

	private static void WriteProjectiles(Utf8JsonWriter writer, ProjectileQualityFacts projectiles)
	{
		projectiles ??= new ProjectileQualityFacts();
		writer.WriteStartObject("projectiles");
		writer.WriteBoolean("read_ok", projectiles.ReadOk);
		writer.WriteBoolean("coverage_complete", projectiles.CoverageComplete);
		writer.WriteNumber("unsupported_count", projectiles.UnsupportedCount);
		writer.WriteBoolean("overflow", projectiles.Overflow);
		writer.WriteEndObject();
	}

	private static void WriteStrings(Utf8JsonWriter writer, string name, IReadOnlyList<string> values)
	{
		writer.WriteStartArray(name);
		if (values != null) foreach (string value in values) writer.WriteStringValue(value ?? "");
		writer.WriteEndArray();
	}

	private static void WriteStrings(Utf8JsonWriter writer, string name, string[] values)
	{
		writer.WriteStartArray(name);
		if (values != null) foreach (string value in values) writer.WriteStringValue(value ?? "");
		writer.WriteEndArray();
	}

	private static string ReadStatusName(ObservationReadStatus status) => status switch
	{
		ObservationReadStatus.Ok => "ok",
		ObservationReadStatus.Missing => "missing",
		_ => "error"
	};

	private static string SupportStatusName(ObservationSupportStatus status) => status switch
	{
		ObservationSupportStatus.Known => "known",
		ObservationSupportStatus.Partial => "partial",
		_ => "unknown"
	};
}
