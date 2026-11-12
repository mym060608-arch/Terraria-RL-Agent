using System;

namespace TerrariaRLBridge.Observation;

[Flags]
internal enum ProjectileEvent
{
	None = 0, Appeared = 1, Cleared = 2, MultiStarted = 4, MultiEnded = 8,
	OverflowStarted = 16, OverflowEnded = 32, FirstIce = 64, FirstSlime = 128,
	Invalid = 256, Recovered = 512, MotionSample = 1024
}

internal sealed class ProjectileDiagnostics
{
	private readonly ulong[] nextAllowed = new ulong[11];
	private int lastCount;
	private bool seenIce, seenSlime, followMotion;
	private string lastReason = "";
	private ProjectileEvent pending;

	// 每类边沿每30个样本最多立即输出一次；被合并的边沿留在下一条摘要中。
	public bool ShouldLog(ulong seq, ProjectileObservationResult p, out ProjectileEvent events)
	{
		var current = ProjectileEvent.None;
		int count = p.CandidateCount;
		if (!p.Valid)
		{
			if (lastReason != p.InvalidReason) current |= ProjectileEvent.Invalid;
		}
		else
		{
			if (lastReason.Length > 0) current |= ProjectileEvent.Recovered;
			if (count > 0 && lastCount == 0) current |= ProjectileEvent.Appeared;
			if (count == 0 && lastCount > 0) current |= ProjectileEvent.Cleared;
			if (count > 1 && lastCount <= 1) current |= ProjectileEvent.MultiStarted;
			if (count <= 1 && lastCount > 1) current |= ProjectileEvent.MultiEnded;
			if (count > 8 && lastCount <= 8) current |= ProjectileEvent.OverflowStarted;
			if (count <= 8 && lastCount > 8) current |= ProjectileEvent.OverflowEnded;
			if (p.IceCount > 0 && !seenIce) current |= ProjectileEvent.FirstIce;
			if (p.SlimeCount > 0 && !seenSlime) current |= ProjectileEvent.FirstSlime;
			if (followMotion && count > 0) current |= ProjectileEvent.MotionSample;
			seenIce |= p.IceCount > 0;
			seenSlime |= p.SlimeCount > 0;
			lastCount = count;
		}
		followMotion = (current & (ProjectileEvent.Appeared | ProjectileEvent.FirstIce | ProjectileEvent.FirstSlime)) != 0;
		lastReason = p.InvalidReason;
		pending |= current;
		bool log = seq == 1 || seq % 60 == 0;
		if (current != ProjectileEvent.None)
		{
			for (int i = 0; i < nextAllowed.Length; i++)
			{
				if (((int)current & (1 << i)) == 0 || seq < nextAllowed[i]) continue;
				nextAllowed[i] = seq + 30;
				log = true;
			}
		}
		events = pending;
		if (log) pending = ProjectileEvent.None;
		return log;
	}
}
