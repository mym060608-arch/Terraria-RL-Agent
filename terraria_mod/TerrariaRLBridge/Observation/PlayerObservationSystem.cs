using System;
using System.Diagnostics;
using System.Threading;
using System.Globalization;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Observation;

public sealed class PlayerObservationSystem : ModSystem
{
	private readonly PlayerObservationStream stream = new();
	private ObservationV1Snapshot latestV1;
	private ObservationV1Performance performance;
	public ObservationV1Snapshot LatestV1 => SamplingAllowed ? Volatile.Read(ref latestV1) : null;
	private readonly TargetObservationCollector targets = new();
	private readonly AimWeaponSource aimWeapons = new();
	private readonly HookObservationSource hooks = new();
	private readonly MovementObservationSource movements = new();
	private readonly TerrainObservationSource terrains = new();
	private readonly EnvironmentObservationSource environments = new();
	private readonly ProjectileObservationSource projectiles = new();
	private ProjectileDiagnostics projectileDiagnostics = new();
	internal NpcIdentityRegistry NpcIdentities { get; } = new();
	private static bool SamplingAllowed => !Main.dedServ && Main.netMode == NetmodeID.SinglePlayer &&
		!Main.gameMenu && !Main.gamePaused;

	// 暂停时引擎可能不调用采样入口；读取端也必须拒绝把旧快照当成当前样本。
	public PlayerObservationSample? Latest => SamplingAllowed ? stream.Latest : null;

	public override void OnWorldLoad()
	{
		ClearObservation();
		stream.EnterWorld();
		performance = new(stream.WorldSessionId);
		aimWeapons.Load(Mod);
	}
	private void ClearObservation()
	{
		if (performance is { Count: > 0 } && !performance.Complete) Mod.Logger.Info(performance.Summary("interrupted_world_unload"));
		performance = null;
		Volatile.Write(ref latestV1, null);
		stream.LeaveWorld();
		projectileDiagnostics = new();
		targets.Clear();
		NpcIdentities.Clear();
	}
	public override void OnWorldUnload() => ClearObservation();
	public override void ClearWorld() => ClearObservation();
	public override void Unload() => ClearObservation();

	public override void PostUpdateEverything()
	{
		if (!SamplingAllowed)
		{
			stream.ClearLatest();
			Volatile.Write(ref latestV1, null);
			return;
		}

		long started = Stopwatch.GetTimestamp();
		long allocated = GC.GetAllocatedBytesForCurrentThread();
		PlayerObservationInput input = default;
		PlayerObservationResult result;
		try
		{
			if (Main.myPlayer >= 0 && Main.myPlayer < Main.player.Length)
			{
				Player player = Main.player[Main.myPlayer];
				if (player != null && player.active)
				{
					var center = player.Center;
					input = new(true, player.velocity.X, player.velocity.Y, player.statLife,
						player.statLifeMax2, player.dead, player.direction, player.gravDir, center.X, center.Y);
				}
			}
			result = PlayerObservationMapper.Map(input);
		}
		catch (Exception exception)
		{
			// 读取失败清零当前组，不复用上一有效样本，也不接触控制器。
			result = PlayerObservationMapper.Invalid("player_read_failed:" + exception.GetType().Name);
			input = default;
		}

		var target = targets.Capture(input, stream.WorldSessionId, new NpcObservationSource(NpcIdentities));
		var aimWeapon = aimWeapons.Capture(out var weaponInput);
		var hook = hooks.Capture();
		var movement = movements.Capture();
		var terrain = terrains.Capture();
		var environment = environments.Capture();
		var projectile = projectiles.Capture(input);
		bool logGroups = stream.Publish(result, Main.GameUpdateCount, true, target, aimWeapon, hook, movement, terrain, environment, projectile,
			new(weaponInput.Present && !weaponInput.Dead && !weaponInput.Ghost, weaponInput.InputAvailable, true));
		long captured = Stopwatch.GetTimestamp();
		Volatile.Write(ref latestV1, null);
		if (stream.Latest is { } raw)
		{
			var model = ObservationV1Assembler.Assemble(raw);
			Volatile.Write(ref latestV1, model);
			long assembled = Stopwatch.GetTimestamp();
			double captureUs = (captured - started) * 1e6 / Stopwatch.Frequency;
			double assemblyUs = (assembled - captured) * 1e6 / Stopwatch.Frequency;
			if (performance != null && raw.Context.InputAvailable && performance.Record(model, captureUs, assemblyUs, GC.GetAllocatedBytesForCurrentThread() - allocated))
				Mod.Logger.Info(performance.Summary(performance.Complete ? "complete" : "progress"));
			// 固定心跳限制摘要成本，首个真正可用样本立即留证。
			if (raw.SampleSequence == 1 || raw.SampleSequence % 60 == 0 || performance?.FirstUsableSequence == raw.SampleSequence)
				Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
					$"[P02-T07-V1] schema_version={model.Metadata.SchemaVersion} session={raw.WorldSessionId} seq={raw.SampleSequence} tick={raw.GameTick} dimension={model.Dimension} validity={model.ValiditySummary} sample_usable={model.Metadata.SampleUsable} profile_matches={model.Metadata.ProfileMatches} active_profile_id={model.Metadata.ActiveProfileId} invalid_groups={model.InvalidGroups} capture_duration_us={captureUs:F3} assembly_duration_us={assemblyUs:F3}"));
		}
		if (stream.Latest is { } published && projectileDiagnostics.ShouldLog(published.SampleSequence, projectile, out var events))
		{
			string header = $"[P02-T07-PROJECTILES] session={published.WorldSessionId} seq={published.SampleSequence} tick={published.GameTick}";
			Mod.Logger.Info($"{header} projectile_valid={projectile.Valid} invalid_reason={projectile.InvalidReason} candidate_count={projectile.CandidateCount} present_count={projectile.PresentCount} overflow={projectile.Fields.hazard_projectile_overflow} IceSpike={projectile.IceCount} SpikedSlimeSpike={projectile.SlimeCount} events_since_log={events}");
			for (int i = 0; i < projectile.PresentCount; i++)
				Mod.Logger.Info($"{header} {projectile.DescribeSlot(i)}");
		}
		if (logGroups)
		{
			var sample = stream.Latest.Value;
			var tf = terrain.Fields;
			Mod.Logger.Info($"[P02-T07-ENVIRONMENT] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} environment_valid={environment.Valid} invalid_reason={environment.InvalidReason} {environment.Summary()} {environment.DescribeCell(6,8)}");
			Mod.Logger.Info($"[P02-T07-ENVIRONMENT-CELL] session={sample.WorldSessionId} seq={sample.SampleSequence} {environment.DescribeCell(7 + (int)((sample.SampleSequence / 60) % 10), 8)}");
			// 每次只轮换一个内部未知格；未知位置变化不额外触发日志。
			if (environment.UnknownCells.Count > 0)
				Mod.Logger.Info($"[P02-T07-ENVIRONMENT-UNKNOWN] session={sample.WorldSessionId} seq={sample.SampleSequence} internal_unknown={environment.UnknownCells.Count} {environment.UnknownCells[(int)((sample.SampleSequence / 60) % (ulong)environment.UnknownCells.Count)]}");
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T07-TERRAIN] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} terrain_valid={terrain.Valid} invalid_reason={terrain.InvalidReason} center_tile=({terrain.CenterTileX},{terrain.CenterTileY}) center_offset=({tf.terrain_center_offset[0]:R},{tf.terrain_center_offset[1]:R}) {terrain.Summary()} center_support_drop={tf.terrain_support_drop[8]:R} found={tf.terrain_support_found[8]} known={tf.terrain_support_known[8]} {terrain.DescribeCell(6,8)}"));
			// 中心列窗口下部每次只轮换一格，便于验收且不倾倒整个数组。
			Mod.Logger.Info($"[P02-T07-TERRAIN-CELL] session={sample.WorldSessionId} seq={sample.SampleSequence} {terrain.DescribeCell(7 + (int)((sample.SampleSequence / 60) % 10), 8)}");
			foreach (string diagnostic in terrain.DescribeUnknowns(sample.SampleSequence))
				Mod.Logger.Info($"[P02-T07-TERRAIN-UNKNOWN] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} {diagnostic}");
			var fields = result.Fields;
			var h = hook.Fields;
			var m = movement.Fields;
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T06] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} movement_valid={movement.Valid} reason={movement.InvalidReason} state={movement.State} extra_jump_enabled={m.ExtraJumpEnabled} extra_jump_available={m.ExtraJumpAvailable} dash_enabled={m.DashEnabled} dash_cooldown_ticks={m.DashCooldownTicks} flight_enabled={m.FlightEnabled} flight_remaining_ratio={m.FlightRemainingRatio:R} normal_run_speed_cap={m.NormalRunSpeedCap:R} sprint_speed_cap={m.SprintSpeedCap:R} run_acceleration={m.RunAcceleration:R} jump_launch_speed={m.JumpLaunchSpeed:R} jump_duration_ticks={m.JumpDurationTicks} auto_jump_enabled={m.AutoJumpEnabled} raw_dash_type={movement.DashType} raw_dash_delay={movement.DashDelay} raw_wings_logic={movement.WingsLogic} raw_wing_time={movement.WingTime:R} raw_wing_time_max={movement.WingTimeMax} raw_block_extra_jumps={movement.BlockExtraJumps} raw_desert_boots={movement.DesertBoots} raw_running_on_sand={movement.RunningOnSand} raw_jump_boost={movement.JumpBoost} raw_frog_leg_boost={movement.FrogLegBoost} raw_jump_speed_boost={movement.JumpSpeedBoost:R} enabled_jumps={movement.EnabledJumps} unsupported_sources={movement.UnsupportedSources}"));
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T05] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} hook_valid={hook.Valid} reason={hook.InvalidReason} state={hook.State} hook_equipped={h.Equipped} hook_active={h.Active} hook_attached={h.Attached} hook_anchor_valid={h.AnchorValid} hook_anchor_relative=({h.AnchorRelativeX:R},{h.AnchorRelativeY:R}) source=miscEquips[4] item_type={hook.ItemType} active_count={hook.ActiveCount} attached_count={hook.AttachedCount} representative_identity={hook.RepresentativeIdentity} representative_slot={hook.RepresentativeSlot}"));
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T02] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} player_valid={result.Valid} reason={result.InvalidReason} player_velocity=({fields.VelocityX:R},{fields.VelocityY:R}) player_health_ratio={fields.HealthRatio:R} player_dead={fields.Dead} player_facing={fields.Facing} player_gravity_direction={fields.GravityDirection} player_center_world=({result.CenterX:R},{result.CenterY:R}) raw_velocity=({input.VelocityX:R},{input.VelocityY:R}) raw_life={input.Life}/{input.LifeMax} raw_dead={input.Dead} raw_facing={input.Facing} raw_gravity={input.GravityDirection:R}"));
			var t = target.Fields;
			var d = aimWeapon.Diagnostics;
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T04-DETAIL] session={sample.WorldSessionId} seq={sample.SampleSequence} identity={d.Identity} template={d.Template} range_status={d.RangeStatus} calibration_status={d.CalibrationStatus} ammo_status={d.AmmoStatus} actual_prefix={d.Prefix} item_damage={d.Damage} item_knockback={d.Knockback:R} item_shoot_speed={d.ItemShootSpeed:R} ammo_type={d.AmmoType} selected_stack={d.AmmoStack} ammo_damage={d.AmmoDamage} ammo_shoot_speed={d.AmmoShootSpeed:R} projectile_type={d.AmmoProjectileType} active_same_type_count={d.ActiveProjectileCount} representative_slot={d.ProjectileSlot} projectile_velocity_raw=({d.ProjectileVelocityX:R},{d.ProjectileVelocityY:R}) attribution=current_owner_and_type_only"));
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T04] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} aim_valid={aimWeapon.Aim.Valid} aim_reason={aimWeapon.Aim.InvalidReason} aim_direction=({aimWeapon.Aim.X:R},{aimWeapon.Aim.Y:R}) mouse_world=({weaponInput.MouseX:R},{weaponInput.MouseY:R}) weapon_valid={aimWeapon.Weapon.Valid} weapon_reason={aimWeapon.Weapon.InvalidReason} weapon_animation_ticks={aimWeapon.Weapon.AnimationTicks} weapon_use_timer_ticks={aimWeapon.Weapon.UseTimerTicks} raw_animation={weaponInput.Animation} raw_timer={weaponInput.Timer} raw_type={weaponInput.Type} raw_prefix={weaponInput.Prefix} raw_use_time={weaponInput.UseTime} raw_use_animation={weaponInput.UseAnimation} raw_use_style={weaponInput.UseStyle} raw_shoot={weaponInput.Shoot} raw_channel={weaponInput.Channel} raw_no_melee={weaponInput.NoMelee} equipment_signature={weaponInput.EquipmentSignature} active_profile_id={aimWeapon.ProfileId} weapon_profile_matches={aimWeapon.ProfileMatches} range_valid={aimWeapon.Envelope.Valid} range_shape={aimWeapon.Envelope.Shape} range_axis=({aimWeapon.Envelope.AxisX:R},{aimWeapon.Envelope.AxisY:R}) range_reach_px={aimWeapon.Envelope.Reach:R} range_half_angle_rad={aimWeapon.Envelope.HalfAngle:R} range_width_px={aimWeapon.Envelope.Width:R}"));
			string identity = target.Identity is TargetIdentity id
				? FormattableString.Invariant($"{id.WorldSessionId}/{id.WhoAmI}/{id.SpawnSequence}") : "null";
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T03] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} target_valid={target.Valid} reason={target.InvalidReason} target_present={t.Present} target_relative_position=({t.RelativePositionX:R},{t.RelativePositionY:R}) target_relative_velocity=({t.RelativeVelocityX:R},{t.RelativeVelocityY:R}) target_health_ratio={t.HealthRatio:R} target_identity={identity} radius_px={TargetObservationCollector.DefaultRadius:R}"));
		}
	}
}
