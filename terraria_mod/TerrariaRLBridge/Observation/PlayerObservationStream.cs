namespace TerrariaRLBridge.Observation;

public readonly record struct PlayerObservationSample(
	ulong WorldSessionId, ulong SampleSequence, uint GameTick, PlayerObservationResult Player,
	TargetObservationResult Target = default, AimWeaponResult AimWeapon = default, HookObservationResult Hook = default,
	MovementObservationResult Movement = default, TerrainObservationResult Terrain = null, EnvironmentObservationResult Environment = null,
	ProjectileObservationResult Projectiles = null);

// 复用 T02 快照承载已实现的玩家、目标、瞄准及武器模块；不是完整 V1 聚合器。
public sealed class PlayerObservationStream
{
	private ulong worldSessionId;
	private ulong sequence;
	private bool worldActive;
	private string lastReason;
	private string lastTargetReason;
	private string lastAimReason;
	private string lastWeaponReason;
	private string lastAmmoStatus;
	private string lastIdentity;
	private string lastHookReason;
	private string lastHookState;
	private string lastMovementReason;
	private string lastMovementState;
	private string lastTerrainReason;
	private string lastEnvironmentReason;
	public ulong WorldSessionId => worldSessionId;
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

	public bool Publish(PlayerObservationResult player, uint gameTick, bool samplingAllowed,
		TargetObservationResult target = default, AimWeaponResult aimWeapon = default, HookObservationResult hook = default,
		MovementObservationResult movement = default, TerrainObservationResult terrain = null, EnvironmentObservationResult environment = null,
		ProjectileObservationResult projectiles = null)
	{
		if (!worldActive || !samplingAllowed)
		{
			ClearLatest();
			return false;
		}
		Latest = new(worldSessionId, ++sequence, gameTick, player, target, aimWeapon, hook, movement, terrain, environment, projectiles);
		// 首样本和诊断变化立即记录，其余每 60 次采样记录；不在每 Tick 格式化日志。
		bool log = sequence == 1 || sequence % 60 == 0 || player.InvalidReason != lastReason ||
			target.InvalidReason != lastTargetReason || aimWeapon.Aim.InvalidReason != lastAimReason ||
			aimWeapon.Weapon.InvalidReason != lastWeaponReason || aimWeapon.Diagnostics.AmmoStatus != lastAmmoStatus ||
			aimWeapon.Diagnostics.Identity != lastIdentity || hook.InvalidReason != lastHookReason || hook.State != lastHookState ||
			movement.InvalidReason != lastMovementReason || movement.State != lastMovementState || terrain?.InvalidReason != lastTerrainReason || environment?.InvalidReason != lastEnvironmentReason;
		lastReason = player.InvalidReason;
		lastTargetReason = target.InvalidReason;
		lastAimReason = aimWeapon.Aim.InvalidReason;
		lastWeaponReason = aimWeapon.Weapon.InvalidReason;
		lastAmmoStatus = aimWeapon.Diagnostics.AmmoStatus;
		lastIdentity = aimWeapon.Diagnostics.Identity;
		lastHookReason = hook.InvalidReason;
		lastHookState = hook.State;
		lastMovementReason = movement.InvalidReason;
		lastMovementState = movement.State;
		lastTerrainReason = terrain?.InvalidReason;
		lastEnvironmentReason = environment?.InvalidReason;
		return log;
	}
}
