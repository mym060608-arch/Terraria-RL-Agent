using System;
using System.Collections.Generic;

namespace TerrariaRLBridge.Observation;

// observation-v2-1 元数据；与 V1 metadata 平行，quality 为 observation-quality-1 事实。
// legacy_* 为旧 V1 规则派生值，仅兼容/诊断，不参与 V2 向量语义。
public sealed record ObservationV2Metadata(
	string SchemaVersion, ulong WorldSessionId, ulong SampleSequence, uint GameTick,
	ObservationPoint PlayerCenterWorld, string TargetIdentity, string ActiveProfileId,
	bool LegacySampleUsable, bool LegacyProfileMatches, bool LegacyCaptureFault,
	ObservationQualityFacts Quality);

// V2 向量由组装器独占创建；外部只能索引读取或取得副本，不暴露底层数组。
public sealed class ObservationV2Snapshot
{
	private readonly float[] values;
	public ObservationV2Metadata Metadata { get; }
	public IReadOnlyList<string> InvalidReasons { get; }
	public int Dimension => values.Length;
	public float this[int index] => values[index];
	public float[] CopyVector() => (float[])values.Clone();
	public void CopyTo(Span<float> destination) => values.AsSpan().CopyTo(destination);

	// internal 供同程序集（含源码 glob 的测试工程）构造合成快照；生产路径只用 Assembler。
	internal ObservationV2Snapshot(float[] ownedValues, string[] invalidReasons, ObservationV2Metadata metadata)
	{
		if (ownedValues == null || ownedValues.Length != ObservationV2Assembler.Dimension)
			throw new ArgumentException("invalid_v2_snapshot_dimension", nameof(ownedValues));
		if (metadata == null) throw new ArgumentNullException(nameof(metadata));
		string[] reasons = invalidReasons ?? new string[ObservationQualityGroups.Count];
		if (reasons.Length != ObservationQualityGroups.Count)
			throw new ArgumentException("invalid_v2_snapshot_reasons", nameof(invalidReasons));
		values = ownedValues;
		Metadata = metadata;
		// 身份元数据不可变；原因数组使用只读包装，防止发布后跨线程改写。
		var copy = new string[reasons.Length];
		for (int i = 0; i < reasons.Length; i++) copy[i] = reasons[i] ?? "";
		InvalidReasons = Array.AsReadOnly(copy);
	}
}

// 纯数据 V2 组装器：一次采样 -> 3487 维原始 float32 向量 + 质量元数据。
// 不访问游戏 API；可选组缺省时写 0 + mask 0（由 quality flags 表达 unknown/missing/error），绝不以“安全值”顶替未知。
public static class ObservationV2Assembler
{
	public const string SchemaVersion = "observation-v2-1";
	public const int Dimension = 3487;

	public const int QualityFlagsOffset = 0;
	public const int PlayerValuesOffset = 70;
	public const int PlayerMasksOffset = 76;
	public const int TargetValuesOffset = 82;
	public const int TargetMasksOffset = 87;
	public const int AimValuesOffset = 92;
	public const int AimMasksOffset = 94;
	public const int WeaponOnehotOffset = 96;
	public const int WeaponValuesOffset = 107;
	public const int WeaponAmmoOffset = 117;
	public const int WeaponMasksOffset = 121;
	public const int BuffValuesOffset = 131;
	public const int HookValuesOffset = 156;
	public const int HookMasksOffset = 162;
	public const int MovementValuesOffset = 168;
	public const int MovementMasksOffset = 180;
	public const int TerrainSolidOffset = 192;
	public const int TerrainPlatformOffset = 481;
	public const int TerrainLiquidOffset = 770;
	public const int TerrainGeometryKnownOffset = 1926;
	public const int TerrainGeometryErrorOffset = 2215;
	public const int TerrainCenterOffsetOffset = 2504;
	public const int TerrainCenterOffsetMaskOffset = 2506;
	public const int TerrainSupportDropOffset = 2508;
	public const int TerrainSupportFoundOffset = 2525;
	public const int TerrainSupportKnownOffset = 2542;
	public const int EnvironmentHazardOffset = 2559;
	public const int EnvironmentHazardKnownOffset = 2848;
	public const int EnvironmentHazardErrorOffset = 3137;
	public const int EnvironmentBreathRatioOffset = 3426;
	public const int EnvironmentBreathMaskOffset = 3427;
	public const int ProjectileSlotsOffset = 3428;
	public const int ProjectileSlotsPresentOffset = 3476;
	public const int ProjectileOverflowOffset = 3484;
	public const int ProjectileCoverageCompleteOffset = 3485;
	public const int ProjectileHazardUnknownOffset = 3486;

	public static IReadOnlyList<string> Groups { get; } = Array.AsReadOnly(new[]
	{
		"player", "target", "aim", "weapon", "buff", "hook", "movement", "terrain", "environment", "projectiles"
	});

	// 36 个粗粒度字段（顺序/偏移/长度必须与 layout-v2.json 完全一致）。
	public static IReadOnlyList<ObservationField> Fields { get; } = Array.AsReadOnly(new ObservationField[]
	{
		new("quality_flags", 0, 70),
		new("player_values", 70, 6), new("player_masks", 76, 6),
		new("target_values", 82, 5), new("target_masks", 87, 5),
		new("aim_values", 92, 2), new("aim_masks", 94, 2),
		new("weapon_onehot", 96, 11), new("weapon_values", 107, 10),
		new("weapon_ammo", 117, 4), new("weapon_masks", 121, 10),
		new("buff_values", 131, 25),
		new("hook_values", 156, 6), new("hook_masks", 162, 6),
		new("movement_values", 168, 12), new("movement_masks", 180, 12),
		new("terrain_solid", 192, 289), new("terrain_platform", 481, 289),
		new("terrain_liquid", 770, 1156),
		new("terrain_geometry_known", 1926, 289), new("terrain_geometry_error", 2215, 289),
		new("terrain_center_offset", 2504, 2), new("terrain_center_offset_mask", 2506, 2),
		new("terrain_support_drop", 2508, 17), new("terrain_support_found", 2525, 17),
		new("terrain_support_known", 2542, 17),
		new("environment_hazard", 2559, 289), new("environment_hazard_known", 2848, 289),
		new("environment_hazard_error", 3137, 289),
		new("environment_breath_ratio", 3426, 1), new("environment_breath_mask", 3427, 1),
		new("projectile_slots", 3428, 48), new("projectile_slots_present", 3476, 8),
		new("projectile_overflow", 3484, 1), new("projectile_coverage_complete", 3485, 1),
		new("projectile_hazard_unknown", 3486, 1)
	});

	// 每个质量组对应的向量区间 [start, end)；组 0 即 quality_flags 本身。
	private static readonly int[] GroupStarts = { 0, 70, 82, 92, 96, 131, 156, 168, 192, 2559, 3428, 3487 };

	public static ObservationV2Snapshot Assemble(in PlayerObservationSample sample)
	{
		ObservationQualityFacts quality = ResolveQuality(sample);
		var values = new float[Dimension];
		var reasons = BuildInvalidReasons(sample, quality);

		var readErrors = new bool[ObservationQualityGroups.Count];
		var degradedCodes = new string[ObservationQualityGroups.Count];
		for (int group = 0; group < ObservationQualityGroups.Count; group++)
		{
			GroupWriteResult result;
			try { result = WriteGroup(sample, group, values); }
			catch (Exception)
			{
				// 非预期异常：整组清零并置 error（与 V1 隔离思想一致），不泄露部分值。
				result = GroupWriteResult.Error("assembly_exception");
				Array.Clear(values, GroupStarts[group], GroupStarts[group + 1] - GroupStarts[group]);
			}
			if (result.ReadError)
			{
				readErrors[group] = true;
				if (degradedCodes[group] == null) degradedCodes[group] = result.Code;
			}
			else if (result.Code != null && degradedCodes[group] == null) degradedCodes[group] = result.Code;
		}
		// 质量事实被组装层修正后重写 quality flags，保证 flags 与最终数据一致。
		quality = ApplyGroupResults(quality, readErrors, degradedCodes, reasons);
		// 组装级修复不影响项目符号段的值；若整组被清零，危险覆盖必须是“未知”而不是“已完成”。
		if (readErrors[ObservationQualityGroups.Projectiles])
		{
			values[ProjectileCoverageCompleteOffset] = 0f;
			values[ProjectileHazardUnknownOffset] = 1f;
		}
		WriteQualityFlags(values, quality);

		LegacyFacts legacy = ComputeLegacy(sample);
		bool playerReadOk = GroupReadOk(quality, ObservationQualityGroups.Player);
		ObservationPoint center = playerReadOk && float.IsFinite(sample.Player.CenterX) && float.IsFinite(sample.Player.CenterY)
			? new ObservationPoint(sample.Player.CenterX, sample.Player.CenterY) : default;
		string targetIdentity = null;
		if (sample.Target.Valid && sample.Target.Fields.Present && sample.Target.Identity is TargetIdentity id)
			targetIdentity = FormattableString.Invariant($"{id.WorldSessionId}/{id.WhoAmI}/{id.SpawnSequence}");
		var metadata = new ObservationV2Metadata(SchemaVersion, sample.WorldSessionId, sample.SampleSequence,
			sample.GameTick, center, targetIdentity, sample.AimWeapon.ProfileId ?? "",
			legacy.SampleUsable, legacy.ProfileMatches, legacy.CaptureFault, quality);
		return new ObservationV2Snapshot(values, reasons, metadata);
	}

	private static ObservationQualityFacts ResolveQuality(in PlayerObservationSample sample)
	{
		ObservationQualityFacts quality = sample.Quality;
		if (quality != null && quality.Groups != null && quality.Groups.Count == ObservationQualityGroups.Count) return quality;
		// 草稿样本可在发布前为 null：内部调用纯分类器，绝不抛异常。
		ObservationQualityFacts classified = ObservationQualityClassifier.Classify(sample);
		// 保留调用方已盖章的指纹（分类器本身不持有配装签名）。
		if (quality != null)
			classified = classified with
			{
				FingerprintVersion = quality.FingerprintVersion ?? classified.FingerprintVersion,
				FingerprintValue = quality.FingerprintValue ?? classified.FingerprintValue
			};
		return classified;
	}

	private static string[] BuildInvalidReasons(in PlayerObservationSample sample, ObservationQualityFacts quality)
	{
		var reasons = new string[ObservationQualityGroups.Count];
		bool fromQuality = quality.InvalidGroupReasons != null && quality.InvalidGroupReasons.Length == ObservationQualityGroups.Count;
		for (int i = 0; i < reasons.Length; i++)
		{
			string reason = fromQuality ? quality.InvalidGroupReasons[i] : null;
			if (reason != null) { reasons[i] = reason; continue; }
			reasons[i] = i switch
			{
				ObservationQualityGroups.Player => sample.Player.InvalidReason,
				ObservationQualityGroups.Target => sample.Target.InvalidReason,
				ObservationQualityGroups.Aim => sample.AimWeapon.Aim.InvalidReason,
				ObservationQualityGroups.Weapon => sample.AimWeapon.Weapon.InvalidReason,
				ObservationQualityGroups.Buff => sample.Buff.InvalidReason,
				ObservationQualityGroups.Hook => sample.Hook.InvalidReason,
				ObservationQualityGroups.Movement => sample.Movement.InvalidReason,
				ObservationQualityGroups.Terrain => sample.Terrain?.InvalidReason,
				ObservationQualityGroups.Environment => sample.Environment?.InvalidReason,
				_ => sample.Projectiles?.InvalidReason
			} ?? "";
		}
		return reasons;
	}

	private static void WriteQualityFlags(float[] values, ObservationQualityFacts quality)
	{
		var groups = quality.Groups;
		for (int group = 0; group < ObservationQualityGroups.Count; group++)
		{
			ObservationGroupFacts facts = groups != null && group < groups.Count ? groups[group] : null;
			ObservationReadStatus read = facts?.ReadStatus ?? ObservationReadStatus.Error;
			ObservationSupportStatus support = facts?.SupportStatus ?? ObservationSupportStatus.Unknown;
			int start = group * 7;
			values[start + 0] = read == ObservationReadStatus.Ok ? 1f : 0f;
			values[start + 1] = read == ObservationReadStatus.Missing ? 1f : 0f;
			values[start + 2] = read == ObservationReadStatus.Error ? 1f : 0f;
			values[start + 3] = support == ObservationSupportStatus.Known ? 1f : 0f;
			values[start + 4] = support == ObservationSupportStatus.Partial ? 1f : 0f;
			values[start + 5] = support == ObservationSupportStatus.Unknown ? 1f : 0f;
			values[start + 6] = facts?.Present == true ? 1f : 0f;
		}
	}

	private static ObservationQualityFacts ApplyGroupResults(ObservationQualityFacts quality, bool[] readErrors,
		string[] degradedCodes, string[] reasons)
	{
		bool changed = false;
		for (int group = 0; group < ObservationQualityGroups.Count; group++)
			if (readErrors[group] || degradedCodes[group] != null) { changed = true; break; }
		if (!changed) return quality;

		bool captureFault = quality.CaptureFault;
		string[] faultCodes = quality.CaptureFaultCodes == null ? Array.Empty<string>() : CopyStrings(quality.CaptureFaultCodes);
		var groups = new ObservationGroupFacts[ObservationQualityGroups.Count];
		for (int group = 0; group < groups.Length; group++)
		{
			ObservationGroupFacts facts = quality.Groups[group] ?? new ObservationGroupFacts();
			string name = ObservationQualityGroups.Names[group];
			if (readErrors[group])
			{
				// 组装层发现非有限/结构异常：该组 read=error，保留 present 但 support 未知，不写部分可信值。
				facts = facts with
				{
					ReadStatus = ObservationReadStatus.Error,
					SupportStatus = ObservationSupportStatus.Unknown,
					ReasonCodes = ObservationQualityCodes.Clean(AppendCode(facts.ReasonCodes, "assembly_invalid:" + name))
				};
				reasons[group] = "assembly_invalid:" + name;
				captureFault = true;
				faultCodes = AppendCode(faultCodes, "assembly_invalid:" + name);
			}
			else if (degradedCodes[group] != null)
			{
				facts = facts with
				{
					SupportStatus = facts.SupportStatus == ObservationSupportStatus.Known
						? ObservationSupportStatus.Partial : facts.SupportStatus,
					ReasonCodes = ObservationQualityCodes.Clean(AppendCode(facts.ReasonCodes, degradedCodes[group]))
				};
			}
			groups[group] = facts;
		}
		return quality with
		{
			Groups = Array.AsReadOnly(groups),
			CaptureFault = captureFault,
			CaptureFaultCodes = Array.AsReadOnly(faultCodes),
			InvalidGroupReasons = reasons
		};
	}

	private static bool GroupReadOk(ObservationQualityFacts quality, int group)
	{
		if (quality.Groups == null || group >= quality.Groups.Count || quality.Groups[group] == null) return false;
		return quality.Groups[group].ReadStatus == ObservationReadStatus.Ok;
	}

	// ---- 各组写出。返回 read 错误或降级原因；可选来源缺省时写全 0（mask 0）不视为错误。 ----

	private readonly record struct GroupWriteResult(bool ReadError, string Code)
	{
		public static GroupWriteResult Ok => default;
		public static GroupWriteResult Error(string code) => new(true, code);
		public static GroupWriteResult Degraded(string code) => new(false, code);
	}

	private static GroupWriteResult WriteGroup(in PlayerObservationSample sample, int group, float[] values) => group switch
	{
		ObservationQualityGroups.Player => WritePlayer(sample, values),
		ObservationQualityGroups.Target => WriteTarget(sample, values),
		ObservationQualityGroups.Aim => WriteAim(sample, values),
		ObservationQualityGroups.Weapon => WriteWeapon(sample, values),
		ObservationQualityGroups.Buff => WriteBuff(sample, values),
		ObservationQualityGroups.Hook => WriteHook(sample, values),
		ObservationQualityGroups.Movement => WriteMovement(sample, values),
		ObservationQualityGroups.Terrain => WriteTerrain(sample, values),
		ObservationQualityGroups.Environment => WriteEnvironment(sample, values),
		_ => WriteProjectiles(sample, values)
	};

	private static GroupWriteResult WritePlayer(in PlayerObservationSample sample, float[] values)
	{
		if (!sample.Player.Valid) return GroupWriteResult.Ok;
		PlayerObservation fields = sample.Player.Fields;
		if (!float.IsFinite(fields.VelocityX) || !float.IsFinite(fields.VelocityY) || !float.IsFinite(fields.HealthRatio))
			return GroupWriteResult.Error("player_non_finite");
		values[PlayerValuesOffset + 0] = fields.VelocityX;
		values[PlayerValuesOffset + 1] = fields.VelocityY;
		values[PlayerValuesOffset + 2] = fields.HealthRatio;
		values[PlayerValuesOffset + 3] = fields.Dead ? 1f : 0f;
		values[PlayerValuesOffset + 4] = fields.Facing;
		values[PlayerValuesOffset + 5] = fields.GravityDirection;
		for (int i = 0; i < 6; i++) values[PlayerMasksOffset + i] = 1f;
		return GroupWriteResult.Ok;
	}

	private static GroupWriteResult WriteTarget(in PlayerObservationSample sample, float[] values)
	{
		if (!sample.Target.Valid || !sample.Target.Fields.Present) return GroupWriteResult.Ok;
		TargetObservation fields = sample.Target.Fields;
		if (!float.IsFinite(fields.RelativePositionX) || !float.IsFinite(fields.RelativePositionY) ||
			!float.IsFinite(fields.RelativeVelocityX) || !float.IsFinite(fields.RelativeVelocityY) ||
			!float.IsFinite(fields.HealthRatio))
			return GroupWriteResult.Error("target_non_finite");
		values[TargetValuesOffset + 0] = fields.RelativePositionX;
		values[TargetValuesOffset + 1] = fields.RelativePositionY;
		values[TargetValuesOffset + 2] = fields.RelativeVelocityX;
		values[TargetValuesOffset + 3] = fields.RelativeVelocityY;
		values[TargetValuesOffset + 4] = fields.HealthRatio;
		for (int i = 0; i < 5; i++) values[TargetMasksOffset + i] = 1f;
		return GroupWriteResult.Ok;
	}

	private static GroupWriteResult WriteAim(in PlayerObservationSample sample, float[] values)
	{
		if (!sample.AimWeapon.Aim.Valid) return GroupWriteResult.Ok;
		AimObservation aim = sample.AimWeapon.Aim;
		if (!float.IsFinite(aim.X) || !float.IsFinite(aim.Y)) return GroupWriteResult.Error("aim_non_finite");
		values[AimValuesOffset + 0] = aim.X;
		values[AimValuesOffset + 1] = aim.Y;
		values[AimMasksOffset + 0] = 1f;
		values[AimMasksOffset + 1] = 1f;
		return GroupWriteResult.Ok;
	}

	private static GroupWriteResult WriteWeapon(in PlayerObservationSample sample, float[] values)
	{
		WeaponV2Facts facts = sample.AimWeapon.V2;
		bool readOk = facts.ReadOk;
		// one-hot 是类别编码：未知归入 other_unknown / unknown，空手仍明确编码 empty。
		int category = readOk ? facts.Category : 5;
		int mode = readOk ? facts.AttackMode : 4;
		int ammo = readOk ? facts.AmmoStatus : 3;
		if (category is < 0 or > 5) category = 5;
		if (mode is < 0 or > 4) mode = 4;
		if (ammo is < 0 or > 3) ammo = 3;
		values[WeaponOnehotOffset + category] = 1f;
		values[WeaponOnehotOffset + 6 + mode] = 1f;
		values[WeaponAmmoOffset + ammo] = 1f;
		if (!readOk) return GroupWriteResult.Ok;

		bool[] known = facts.ValueKnown;
		float[] factValues = facts.Values;
		if (known == null || factValues == null || known.Length != 10 || factValues.Length != 10)
			return GroupWriteResult.Degraded("weapon_values_unavailable");
		bool readError = false;
		for (int i = 0; i < 10; i++)
		{
			if (!known[i]) continue;
			if (!float.IsFinite(factValues[i])) { readError = true; continue; } // 非有限读数不得写入向量
			values[WeaponValuesOffset + i] = factValues[i];
			values[WeaponMasksOffset + i] = 1f;
		}
		return readError ? GroupWriteResult.Error("weapon_non_finite") : GroupWriteResult.Ok;
	}

	private static GroupWriteResult WriteBuff(in PlayerObservationSample sample, float[] values)
	{
		BuffObservationResult buff = sample.Buff;
		if (!buff.Valid) return GroupWriteResult.Ok; // 全 0 + 掩码 0：未知，不伪装“无 Buff”
		BuffObservationFields fields = buff.Fields;
		if (fields.EffectActive == null || fields.EffectKnown == null ||
			fields.EffectActive.Length != BuffObservationCategories.Count ||
			fields.EffectKnown.Length != BuffObservationCategories.Count)
			return GroupWriteResult.Degraded("buff_unknown");
		bool readError = false;
		int count = fields.Count;
		if (count < 0) { count = 0; readError = true; }
		values[BuffValuesOffset + 0] = count;
		values[BuffValuesOffset + 1] = 1f;
		for (int k = 0; k < BuffObservationCategories.Count; k++)
		{
			values[BuffValuesOffset + 2 + k] = fields.EffectActive[k] ? 1f : 0f;
			values[BuffValuesOffset + 8 + k] = fields.EffectKnown[k] ? 1f : 0f;
		}
		values[BuffValuesOffset + 14] = fields.UnknownEffect ? 1f : 0f;
		int minRemaining = fields.MinRemainingTicks;
		if (minRemaining < 0) { minRemaining = 0; readError = true; }
		values[BuffValuesOffset + 15] = minRemaining;
		values[BuffValuesOffset + 16] = 1f;
		WriteStat(values, BuffValuesOffset + 17, fields.MoveSpeedMultiplier, ref readError);
		WriteStat(values, BuffValuesOffset + 19, fields.StatDefense, ref readError);
		WriteStat(values, BuffValuesOffset + 21, fields.LifeMax, ref readError);
		WriteStat(values, BuffValuesOffset + 23, fields.Endurance, ref readError);
		return readError ? GroupWriteResult.Error("buff_non_finite") : GroupWriteResult.Ok;
	}

	private static void WriteStat(float[] values, int offset, float value, ref bool readError)
	{
		if (!float.IsFinite(value) || value < 0f) { readError = true; return; }
		values[offset] = value;
		values[offset + 1] = 1f;
	}

	private static GroupWriteResult WriteHook(in PlayerObservationSample sample, float[] values)
	{
		HookV2Facts facts = sample.Hook.V2;
		if (!facts.ReadOk) return GroupWriteResult.Ok;
		bool[] known = facts.ValueKnown;
		float[] factValues = facts.Values;
		if (known == null || factValues == null || known.Length != 6 || factValues.Length != 6)
			return GroupWriteResult.Degraded("hook_values_unavailable");
		bool readError = false;
		for (int i = 0; i < 6; i++)
		{
			if (!known[i]) continue;
			if (!float.IsFinite(factValues[i])) { readError = true; continue; }
			values[HookValuesOffset + i] = factValues[i];
			values[HookMasksOffset + i] = 1f;
		}
		return readError ? GroupWriteResult.Error("hook_non_finite") : GroupWriteResult.Ok;
	}

	private static GroupWriteResult WriteMovement(in PlayerObservationSample sample, float[] values)
	{
		MovementV2Facts facts = sample.Movement.V2;
		if (!facts.ReadOk) return GroupWriteResult.Ok;
		bool[] known = facts.ValueKnown;
		float[] factValues = facts.Values;
		if (known == null || factValues == null || known.Length != 12 || factValues.Length != 12)
			return GroupWriteResult.Degraded("movement_values_unavailable");
		bool readError = false;
		for (int i = 0; i < 12; i++)
		{
			if (!known[i]) continue;
			if (!float.IsFinite(factValues[i])) { readError = true; continue; }
			values[MovementValuesOffset + i] = factValues[i];
			values[MovementMasksOffset + i] = 1f;
		}
		return readError ? GroupWriteResult.Error("movement_non_finite") : GroupWriteResult.Ok;
	}

	private static GroupWriteResult WriteTerrain(in PlayerObservationSample sample, float[] values)
	{
		TerrainObservationResult terrain = sample.Terrain;
		if (terrain == null) return GroupWriteResult.Ok; // 全 0：geometry_known=0/error=0 表示 unknown，不是安全
		string reason = terrain.InvalidReason ?? "";
		if (IsTerrainStructuralFailure(reason)) return GroupWriteResult.Ok;
		TerrainObservationFields fields = terrain.Fields;
		if (fields == null) return GroupWriteResult.Degraded("terrain_fields_unavailable");
		if (!Shape(fields.terrain_solid, 17, 17) || !Shape(fields.terrain_platform, 17, 17) ||
			!Shape(fields.terrain_liquid, 4, 17, 17) || !Shape(fields.terrain_center_offset, 2) ||
			!Shape(fields.terrain_support_drop, 17) || !Shape(fields.terrain_support_found, 17) ||
			!Shape(fields.terrain_support_known, 17))
			return GroupWriteResult.Degraded("terrain_fields_unavailable");

		// CellStatus 缺失/形状异常时整组格保持 0（geometry_known=0/error=0 => unknown），
		// 绝不从 V1 字段推断 solid/platform 冒充“已知安全”。
		TerrainCellStatus[,] status = terrain.CellStatus;
		bool haveStatus = status != null && status.GetLength(0) == 17 && status.GetLength(1) == 17;
		bool readError = false;
		for (int r = 0; r < 17 && haveStatus; r++)
		{
			for (int c = 0; c < 17; c++)
			{
				int index = r * 17 + c;
				TerrainCellStatus state = status[r, c];
				if (state == TerrainCellStatus.Known)
				{
					// 先校验整格液体，再写 solid/platform：geometry_known 与 geometry_error 必须互斥
					//（Python V2 解码严格校验），异常格按 error 处理且不写任何“安全”值。
					bool liquidValid = true;
					for (int k = 0; k < 4; k++)
					{
						float liquid = fields.terrain_liquid[k, r, c];
						if (!float.IsFinite(liquid) || liquid < 0f || liquid > 1f) { liquidValid = false; break; }
					}
					if (!liquidValid)
					{
						readError = true;
						values[TerrainGeometryErrorOffset + index] = 1f;
						continue;
					}
					values[TerrainSolidOffset + index] = fields.terrain_solid[r, c] ? 1f : 0f;
					values[TerrainPlatformOffset + index] = fields.terrain_platform[r, c] ? 1f : 0f;
					for (int k = 0; k < 4; k++)
					{
						float liquid = fields.terrain_liquid[k, r, c];
						if (liquid > 0f) values[TerrainLiquidOffset + k * 289 + index] = liquid;
					}
					values[TerrainGeometryKnownOffset + index] = 1f;
				}
				else if (state == TerrainCellStatus.Error)
				{
					// 读取异常：几何未知，error 标记读取失败；solid 值无意义，保持 0。
					values[TerrainGeometryKnownOffset + index] = 0f;
					values[TerrainGeometryErrorOffset + index] = 1f;
				}
				// Unknown：known=0/error=0，solid/platform/liquid 保持 0（值无意义，必须配合掩码解读）。
			}
		}

		// 中心偏移只表达玩家与窗口锚点的关系，与单格读取异常无关。
		float offsetX = fields.terrain_center_offset[0];
		float offsetY = fields.terrain_center_offset[1];
		if (!float.IsFinite(offsetX) || !float.IsFinite(offsetY))
		{
			readError = true;
		}
		else
		{
			values[TerrainCenterOffsetOffset + 0] = offsetX;
			values[TerrainCenterOffsetOffset + 1] = offsetY;
			values[TerrainCenterOffsetMaskOffset + 0] = 1f;
			values[TerrainCenterOffsetMaskOffset + 1] = 1f;
		}

		bool[] found = fields.terrain_support_found;
		bool[] knownColumns = fields.terrain_support_known;
		for (int column = 0; column < 17; column++)
		{
			if (!knownColumns[column]) continue;
			float drop = fields.terrain_support_drop[column];
			if (!float.IsFinite(drop)) { readError = true; continue; }
			values[TerrainSupportDropOffset + column] = drop;
			values[TerrainSupportFoundOffset + column] = found[column] ? 1f : 0f;
			values[TerrainSupportKnownOffset + column] = 1f;
		}
		return readError ? GroupWriteResult.Error("terrain_non_finite") : GroupWriteResult.Ok;
	}

	private static GroupWriteResult WriteEnvironment(in PlayerObservationSample sample, float[] values)
	{
		EnvironmentObservationResult environment = sample.Environment;
		if (environment == null) return GroupWriteResult.Ok; // 全 0：hazard_known=0 表示危险未知，不是安全
		string reason = environment.InvalidReason ?? "";
		if (reason is "environment_player_missing" or "environment_world_unloaded" or "environment_coordinates_invalid")
			return GroupWriteResult.Ok;
		EnvironmentObservationFields fields = environment.Fields;
		if (fields == null) return GroupWriteResult.Degraded("environment_fields_unavailable");
		if (!Shape(fields.environment_contact_hazard, 17, 17) || !Shape(fields.environment_hazard_known, 17, 17))
			return GroupWriteResult.Degraded("environment_fields_unavailable");

		// CellStatus 缺失/形状异常时全部格保持 0：hazard_known=0 表示危险未知，不是安全。
		EnvironmentCellStatus[,] status = environment.CellStatus;
		bool haveStatus = status != null && status.GetLength(0) == 17 && status.GetLength(1) == 17;
		bool readError = false;
		for (int r = 0; r < 17 && haveStatus; r++)
		{
			for (int c = 0; c < 17; c++)
			{
				int index = r * 17 + c;
				EnvironmentCellStatus state = status[r, c];
				if (state == EnvironmentCellStatus.Known)
				{
					values[EnvironmentHazardOffset + index] = fields.environment_contact_hazard[r, c] ? 1f : 0f;
					values[EnvironmentHazardKnownOffset + index] = 1f;
				}
				else if (state == EnvironmentCellStatus.Error)
				{
					values[EnvironmentHazardErrorOffset + index] = 1f;
				}
			}
		}

		bool breathValid = reason != "environment_breath_invalid";
		if (breathValid)
		{
			float breath = fields.environment_breath_ratio;
			if (!float.IsFinite(breath) || breath < 0f || breath > 1f) readError = true;
			else
			{
				values[EnvironmentBreathRatioOffset] = breath;
				values[EnvironmentBreathMaskOffset] = 1f;
			}
		}
		return readError ? GroupWriteResult.Error("environment_non_finite") : GroupWriteResult.Ok;
	}

	private static GroupWriteResult WriteProjectiles(in PlayerObservationSample sample, float[] values)
	{
		ProjectileObservationV2 facts = sample.Projectiles?.V2;
		if (facts == null || !facts.ReadOk)
		{
			// 读取失败：覆盖不完整且危险未知；绝不以 0 填充冒充“无实体”。
			values[ProjectileCoverageCompleteOffset] = 0f;
			values[ProjectileHazardUnknownOffset] = 1f;
			return GroupWriteResult.Ok;
		}
		float[,] hazard = facts.Hazard;
		bool[] present = facts.Present;
		values[ProjectileOverflowOffset] = facts.Overflow ? 1f : 0f;
		values[ProjectileCoverageCompleteOffset] = facts.CoverageComplete ? 1f : 0f;
		values[ProjectileHazardUnknownOffset] = facts.HazardUnknown || !facts.CoverageComplete ? 1f : 0f;
		if (hazard == null || present == null || present.Length != 8 ||
			hazard.GetLength(0) != 8 || hazard.GetLength(1) != 6)
		{
			values[ProjectileCoverageCompleteOffset] = 0f;
			values[ProjectileHazardUnknownOffset] = 1f;
			return GroupWriteResult.Degraded("projectile_facts_shape_invalid");
		}
		bool readError = false;
		for (int slot = 0; slot < 8; slot++)
		{
			if (!present[slot]) continue;
			bool slotValid = true;
			for (int attribute = 0; attribute < 6; attribute++)
				if (!float.IsFinite(hazard[slot, attribute])) { slotValid = false; readError = true; break; }
			if (!slotValid) continue; // 槽位不可信：present=0，值保持 0
			for (int attribute = 0; attribute < 6; attribute++)
				values[ProjectileSlotsOffset + slot * 6 + attribute] = hazard[slot, attribute];
			values[ProjectileSlotsPresentOffset + slot] = 1f;
		}
		return readError ? GroupWriteResult.Error("projectile_non_finite") : GroupWriteResult.Ok;
	}

	private static bool Shape(Array array, params int[] dimensions)
	{
		if (array == null || array.Rank != dimensions.Length) return false;
		for (int i = 0; i < dimensions.Length; i++) if (array.GetLength(i) != dimensions[i]) return false;
		return true;
	}

	private static bool IsTerrainStructuralFailure(string reason) => reason is
		"terrain_player_missing" or "terrain_world_unloaded" or "terrain_coordinates_invalid" or "terrain_feet_outside_window" ||
		reason.StartsWith("terrain_read_failed", StringComparison.Ordinal);

	// V1 legacy 元数据（旧规则结果，仅兼容/诊断）：与 ObservationV1Assembler 的判定逐条一致。
	private readonly record struct LegacyFacts(bool SampleUsable, bool ProfileMatches, bool CaptureFault);

	private static LegacyFacts ComputeLegacy(in PlayerObservationSample sample)
	{
		bool playerValid = sample.Player.Valid;
		bool targetValid = sample.Target.Valid;
		bool aimValid = sample.AimWeapon.Aim.Valid;
		bool weaponValid = sample.AimWeapon.Weapon.Valid;
		bool hookValid = sample.Hook.Valid;
		bool movementValid = sample.Movement.Valid;
		bool terrainValid = sample.Terrain?.Valid == true;
		bool environmentValid = sample.Environment?.Valid == true;
		bool projectilesValid = sample.Projectiles?.Valid == true;
		bool all = playerValid && targetValid && aimValid && weaponValid && hookValid && movementValid &&
			terrainValid && environmentValid && projectilesValid;
		bool matches = sample.AimWeapon.ProfileMatches && !string.IsNullOrWhiteSpace(sample.AimWeapon.ProfileId) &&
			hookValid && movementValid;
		bool usable = all && matches && sample.Context.Alive && sample.Context.InputAvailable &&
			sample.Context.LifecycleNormal && !sample.Player.Fields.Dead &&
			sample.WorldSessionId > 0 && sample.SampleSequence > 0;
		string[] reasons =
		{
			sample.Player.InvalidReason, sample.Target.InvalidReason, sample.AimWeapon.Aim.InvalidReason,
			sample.AimWeapon.Weapon.InvalidReason, sample.Hook.InvalidReason, sample.Movement.InvalidReason,
			sample.Terrain?.InvalidReason, sample.Environment?.InvalidReason, sample.Projectiles?.InvalidReason
		};
		return new LegacyFacts(usable, matches, HasCaptureFault(sample, reasons));
	}

	private static bool HasCaptureFault(in PlayerObservationSample sample, string[] reasons)
	{
		foreach (string reason in reasons) if (IsFault(reason)) return true;
		// 采集器主原因只保留第一项；未知格之后发生的读取异常不能被遮住。
		if (sample.Terrain != null)
			foreach (TerrainUnknownCell cell in sample.Terrain.UnknownCells) if (IsFault(cell.Reason)) return true;
		if (sample.Environment != null)
			foreach (string cell in sample.Environment.UnknownCells) if (IsFault(cell)) return true;
		return false;
	}

	private static bool IsFault(string reason) => reason != null &&
		(reason.Contains("failed", StringComparison.Ordinal) || reason.Contains("exception", StringComparison.Ordinal) ||
		reason.StartsWith("assembly_invalid", StringComparison.Ordinal) || reason.Contains("non_finite", StringComparison.Ordinal) ||
		reason.Contains("out_of_range", StringComparison.Ordinal) ||
		reason.Contains("invalid", StringComparison.Ordinal) && !reason.Contains("missing_or_invalid", StringComparison.Ordinal));

	private static string[] AppendCode(IReadOnlyList<string> codes, string code)
	{
		var list = new List<string>();
		if (codes != null) foreach (string value in codes) if (!string.IsNullOrEmpty(value)) list.Add(value);
		if (!string.IsNullOrEmpty(code) && !list.Contains(code)) list.Add(code);
		return list.ToArray();
	}

	private static string[] AppendCode(string[] codes, string code)
	{
		var list = new List<string>();
		if (codes != null) foreach (string value in codes) if (!string.IsNullOrEmpty(value)) list.Add(value);
		if (!string.IsNullOrEmpty(code) && !list.Contains(code)) list.Add(code);
		return list.ToArray();
	}

	private static string[] CopyStrings(IReadOnlyList<string> values)
	{
		if (values == null) return Array.Empty<string>();
		var copy = new string[values.Count];
		for (int i = 0; i < copy.Length; i++) copy[i] = values[i];
		return copy;
	}
}
