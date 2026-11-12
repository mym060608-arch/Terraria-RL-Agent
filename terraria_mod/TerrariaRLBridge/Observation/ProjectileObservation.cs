using System;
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

public sealed class ProjectileObservationResult
{
	public ProjectileObservationFields Fields { get; } = new();
	public string InvalidReason { get; }
	public bool Valid => InvalidReason.Length == 0;
	public int IceCount { get; }
	public int SlimeCount { get; }
	public int CandidateCount => IceCount + SlimeCount;
	public int PresentCount => Math.Min(CandidateCount, 8);
	private readonly HazardSlot[] slots;

	internal ProjectileObservationResult(string reason)
	{
		InvalidReason = reason;
	}

	internal ProjectileObservationResult(ReadOnlySpan<HazardSlot> nearest, int ice, int slime) : this("")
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
