namespace TerrariaRLBridge.Observation;

public readonly record struct ObservationSampleContext(bool Alive, bool InputAvailable, bool LifecycleNormal);

// 原始采样：一次主线程采集产出的不可变值集合。V1/V2 组装、质量事实分类都只读本结构。
// Buff 与 Quality 为 P03-T04 追加的尾部可选参数，既有位置构造保持兼容。
public readonly record struct PlayerObservationSample(
	ulong WorldSessionId, ulong SampleSequence, uint GameTick, PlayerObservationResult Player,
	TargetObservationResult Target = default, AimWeaponResult AimWeapon = default, HookObservationResult Hook = default,
	MovementObservationResult Movement = default, TerrainObservationResult Terrain = null, EnvironmentObservationResult Environment = null,
	ProjectileObservationResult Projectiles = null, ObservationSampleContext Context = default,
	BuffObservationResult Buff = default, ObservationQualityFacts Quality = null);

// 原始采样身份由本流唯一维护；V1/V2 在发布后同步转换。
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
	private string lastBuffReason;
	private string lastBuffState;
	private bool lastCaptureFault;
	private string lastFingerprint;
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
		ProjectileObservationResult projectiles = null, ObservationSampleContext context = default,
		BuffObservationResult buff = default, ObservationQualityFacts quality = null) =>
		Publish(new PlayerObservationSample(0, 0, gameTick, player, target, aimWeapon, hook, movement, terrain, environment,
			projectiles, context, buff, quality), samplingAllowed);

	// 完整采样入口：由系统先构建草稿（可含质量事实），本流统一盖章会话/序号，保证同次发布不可变。
	public bool Publish(PlayerObservationSample draft, bool samplingAllowed)
	{
		if (!worldActive || !samplingAllowed)
		{
			ClearLatest();
			return false;
		}
		var sample = draft with { WorldSessionId = worldSessionId, SampleSequence = ++sequence };
		Latest = sample;
		var player = sample.Player; var target = sample.Target; var aimWeapon = sample.AimWeapon;
		var hook = sample.Hook; var movement = sample.Movement; var terrain = sample.Terrain;
		var environment = sample.Environment; var buff = sample.Buff; var quality = sample.Quality;
		// 首样本和诊断变化立即记录，其余每 60 次采样记录；不在每 Tick 格式化日志。
		string buffReason = buff.InvalidReason ?? "", buffState = buff.State ?? "";
		bool captureFault = quality?.CaptureFault ?? false;
		string fingerprint = quality?.FingerprintValue ?? "";
		bool log = sequence == 1 || sequence % 60 == 0 || player.InvalidReason != lastReason ||
			target.InvalidReason != lastTargetReason || aimWeapon.Aim.InvalidReason != lastAimReason ||
			aimWeapon.Weapon.InvalidReason != lastWeaponReason || aimWeapon.Diagnostics.AmmoStatus != lastAmmoStatus ||
			aimWeapon.Diagnostics.Identity != lastIdentity || hook.InvalidReason != lastHookReason || hook.State != lastHookState ||
			movement.InvalidReason != lastMovementReason || movement.State != lastMovementState || terrain?.InvalidReason != lastTerrainReason || environment?.InvalidReason != lastEnvironmentReason ||
			buffReason != lastBuffReason || buffState != lastBuffState || captureFault != lastCaptureFault || fingerprint != lastFingerprint;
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
		lastBuffReason = buffReason;
		lastBuffState = buffState;
		lastCaptureFault = captureFault;
		lastFingerprint = fingerprint;
		return log;
	}
}