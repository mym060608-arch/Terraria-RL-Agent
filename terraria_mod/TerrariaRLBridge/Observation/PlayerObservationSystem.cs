using System;
using System.Globalization;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Observation;

public sealed class PlayerObservationSystem : ModSystem
{
	private readonly PlayerObservationStream stream = new();
	private readonly TargetObservationCollector targets = new();
	private readonly AimWeaponSource aimWeapons = new();
	private readonly HookObservationSource hooks = new();
	internal NpcIdentityRegistry NpcIdentities { get; } = new();
	private static bool SamplingAllowed => !Main.dedServ && Main.netMode == NetmodeID.SinglePlayer &&
		!Main.gameMenu && !Main.gamePaused;

	// 暂停时引擎可能不调用采样入口；读取端也必须拒绝把旧快照当成当前样本。
	public PlayerObservationSample? Latest => SamplingAllowed ? stream.Latest : null;

	public override void OnWorldLoad()
	{
		ClearObservation();
		stream.EnterWorld();
		aimWeapons.Load(Mod);
	}
	private void ClearObservation()
	{
		stream.LeaveWorld();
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
			return;
		}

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
		if (stream.Publish(result, Main.GameUpdateCount, true, target, aimWeapon, hook))
		{
			var sample = stream.Latest.Value;
			var fields = result.Fields;
			var h = hook.Fields;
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
