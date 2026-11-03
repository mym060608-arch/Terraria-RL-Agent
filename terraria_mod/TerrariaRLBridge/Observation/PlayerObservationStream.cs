namespace TerrariaRLBridge.Observation;

public readonly record struct PlayerObservationSample(
	ulong WorldSessionId, ulong SampleSequence, uint GameTick, PlayerObservationResult Player);

// 仅管理玩家模块快照，不预建完整 Observation V1 聚合器。
public sealed class PlayerObservationStream
{
	private ulong worldSessionId;
	private ulong sequence;
	private bool worldActive;
	private string lastReason;
	public PlayerObservationSample? Latest { get; private set; }

	public void EnterWorld()
	{
		worldSessionId++;
		sequence = 0;
		worldActive = true;
		ClearLatest();
	}

	public void LeaveWorld()
	{
		worldActive = false;
		ClearLatest();
	}

	public void ClearLatest() => Latest = null;

	public bool Publish(PlayerObservationResult player, uint gameTick, bool samplingAllowed)
	{
		if (!worldActive || !samplingAllowed)
		{
			ClearLatest();
			return false;
		}
		Latest = new(worldSessionId, ++sequence, gameTick, player);
		// 首样本和诊断变化立即记录，其余每 60 次采样记录；不在每 Tick 格式化日志。
		bool log = sequence == 1 || sequence % 60 == 0 || player.InvalidReason != lastReason;
		lastReason = player.InvalidReason;
		return log;
	}
}
