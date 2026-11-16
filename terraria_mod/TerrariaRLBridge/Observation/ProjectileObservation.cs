using System;
using System.Collections.Generic;
using System.Globalization;

namespace TerrariaRLBridge.Observation;

public sealed class ProjectileObservationFields
{
	public float[,] hazard_projectiles { get; } = new float[8, 6];
	public bool[] hazard_projectile_present { get; } = new bool[8];
	public bool hazard_projectile_overflow { get; internal set; }
}

internal readonly record struct HazardSlot(int Type, int WhoAmI, bool Friendly, double DistanceSquared,
	double CenterX, double CenterY, float Dx, float Dy, float Dvx, float Dvy,
	float HalfWidth, float HalfHeight, float VelocityX, float VelocityY);

// P03-T04 追加：与 V1 同一次扫描产出的容错事实。遇到不支持的危险类型不会丢弃已支持的槽位。
// Hazard 与 V1 hazard_projectiles 同序（8 槽 x 6 字段：rel_x,rel_y,rel_vx,rel_vy,half_width,half_height）。
public sealed class ProjectileObservationV2
{
	public float[,] Hazard { get; } = new float[8, 6];
	public bool[] Present { get; } = new bool[8];
	public bool Overflow { get; }
	public bool CoverageComplete { get; }
	public bool HazardUnknown => !CoverageComplete;
	public int UnsupportedCount { get; }
	public bool ReadOk { get; }
	public string[] ReasonCodes { get; }
	public int KnownHazardCount { get; }

	internal ProjectileObservationV2(ReadOnlySpan<HazardSlot> nearest, int unsupportedCount, bool readOk, bool overflow)
	{
		int slots = Math.Min(nearest.Length, 8);
		for (int i = 0; i < slots; i++)
		{
			Present[i] = true;
			var p = nearest[i];
			Hazard[i, 0] = p.Dx;
			Hazard[i, 1] = p.Dy;
			Hazard[i, 2] = p.Dvx;
			Hazard[i, 3] = p.Dvy;
			Hazard[i, 4] = p.HalfWidth;
			Hazard[i, 5] = p.HalfHeight;
		}
		KnownHazardCount = slots;
		UnsupportedCount = unsupportedCount;
		ReadOk = readOk;
		Overflow = overflow;
		// 覆盖完整性只取决于“危险类型/读数是否全部可解释”；overflow 单独保留，不表示类型未知。
		CoverageComplete = readOk && unsupportedCount == 0;
		var codes = new List<string>(4);
		if (unsupportedCount > 0) codes.Add("unsupported_hazard_types");
		if (!CoverageComplete) codes.Add("hazard_coverage_incomplete");
		if (overflow) codes.Add("projectile_overflow");
		if (!readOk) codes.Add("projectile_read_failed");
		ReasonCodes = codes.Count == 0 ? Array.Empty<string>() : codes.ToArray();
	}

	// 读取失败/异常兜底：不伪造任何已支持槽位。
	internal static ProjectileObservationV2 Unreadable(int unsupportedCount = 0) =>
		new(ReadOnlySpan<HazardSlot>.Empty, unsupportedCount, false, false);
}

public sealed class ProjectileObservationResult
{
	public ProjectileObservationFields Fields { get; } = new();
	public string InvalidReason { get; }
	public bool Valid => InvalidReason.Length == 0;
	public int IceCount { get; }
	public int SlimeCount { get; }
	public int CandidateCount => IceCount + SlimeCount;
	public int PresentCount => Math.Min(CandidateCount, 8);
	// P03-T04 追加：同一次扫描的 V2 事实；恒由采集器填充，未提供时兜底为读取失败。
	public ProjectileObservationV2 V2 { get; }
	private readonly HazardSlot[] slots;

	internal ProjectileObservationResult(string reason, ProjectileObservationV2 v2 = null)
	{
		InvalidReason = reason;
		V2 = v2 ?? ProjectileObservationV2.Unreadable();
	}

	internal ProjectileObservationResult(ReadOnlySpan<HazardSlot> nearest, int ice, int slime, ProjectileObservationV2 v2) : this("", v2)
	{
		IceCount = ice;
		SlimeCount = slime;
		slots = nearest.ToArray();
		Fields.hazard_projectile_overflow = CandidateCount > 8;
		for (int i = 0; i < slots.Length; i++)
		{
			var p = slots[i];
			Fields.hazard_projectile_present[i] = true;
			var rows = Fields.hazard_projectiles;
			rows[i, 0] = p.Dx;
			rows[i, 1] = p.Dy;
			rows[i, 2] = p.Dvx;
			rows[i, 3] = p.Dvy;
			rows[i, 4] = p.HalfWidth;
			rows[i, 5] = p.HalfHeight;
		}
	}

	internal string DescribeSlot(int i)
	{
		var p = slots[i];
		return string.Create(CultureInfo.InvariantCulture,
			$"slot={i} type={p.Type} whoAmI={p.WhoAmI} active=True hostile=True friendly={p.Friendly} center=({p.CenterX:R},{p.CenterY:R}) dx={p.Dx:R} dy={p.Dy:R} dvx={p.Dvx:R} dvy={p.Dvy:R} half_width={p.HalfWidth:R} half_height={p.HalfHeight:R} velocity=({p.VelocityX:R},{p.VelocityY:R}) extraUpdates=0 distance_squared={p.DistanceSquared:R}");
	}
}
