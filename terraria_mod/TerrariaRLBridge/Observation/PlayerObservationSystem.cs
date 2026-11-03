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
	internal NpcIdentityRegistry NpcIdentities { get; } = new();
	private static bool SamplingAllowed => !Main.dedServ && Main.netMode == NetmodeID.SinglePlayer &&
		!Main.gameMenu && !Main.gamePaused;

	// 暂停时引擎可能不调用采样入口；读取端也必须拒绝把旧快照当成当前样本。
	public PlayerObservationSample? Latest => SamplingAllowed ? stream.Latest : null;

	public override void OnWorldLoad()
	{
		ClearObservation();
		stream.EnterWorld();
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
		if (stream.Publish(result, Main.GameUpdateCount, true, target))
		{
			var sample = stream.Latest.Value;
			var fields = result.Fields;
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T02] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} player_valid={result.Valid} reason={result.InvalidReason} player_velocity=({fields.VelocityX:R},{fields.VelocityY:R}) player_health_ratio={fields.HealthRatio:R} player_dead={fields.Dead} player_facing={fields.Facing} player_gravity_direction={fields.GravityDirection} player_center_world=({result.CenterX:R},{result.CenterY:R}) raw_velocity=({input.VelocityX:R},{input.VelocityY:R}) raw_life={input.Life}/{input.LifeMax} raw_dead={input.Dead} raw_facing={input.Facing} raw_gravity={input.GravityDirection:R}"));
			var t = target.Fields;
			string identity = target.Identity is TargetIdentity id
				? FormattableString.Invariant($"{id.WorldSessionId}/{id.WhoAmI}/{id.SpawnSequence}") : "null";
			Mod.Logger.Info(string.Create(CultureInfo.InvariantCulture,
				$"[P02-T03] session={sample.WorldSessionId} seq={sample.SampleSequence} tick={sample.GameTick} target_valid={target.Valid} reason={target.InvalidReason} target_present={t.Present} target_relative_position=({t.RelativePositionX:R},{t.RelativePositionY:R}) target_relative_velocity=({t.RelativeVelocityX:R},{t.RelativeVelocityY:R}) target_health_ratio={t.HealthRatio:R} target_identity={identity} radius_px={TargetObservationCollector.DefaultRadius:R}"));
		}
	}
}
