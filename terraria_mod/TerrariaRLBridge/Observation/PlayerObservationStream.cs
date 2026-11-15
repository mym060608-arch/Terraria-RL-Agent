namespace TerrariaRLBridge.Observation;

public readonly record struct ObservationSampleContext(bool Alive, bool InputAvailable, bool LifecycleNormal);

public readonly record struct PlayerObservationSample(
	ulong WorldSessionId, ulong SampleSequence, uint GameTick, PlayerObservationResult Player,
	TargetObservationResult Target = default, AimWeaponResult AimWeapon = default, HookObservationResult Hook = default,
	MovementObservationResult Movement = default, TerrainObservationResult Terrain = null, EnvironmentObservationResult Environment = null,
	ProjectileObservationResult Projectiles = null, ObservationSampleContext Context = default);

// 原始采样身份由本流唯一维护；V1 在发布后同步转换。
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
		ProjectileObservationResult projectiles = null, ObservationSampleContext context = default)
	{
		if (!worldActive || !samplingAllowed)
		{
			ClearLatest();
			return false;
		}
		Latest = new(worldSessionId, ++sequence, gameTick, player, target, aimWeapon, hook, movement, terrain, environment, projectiles, context);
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
