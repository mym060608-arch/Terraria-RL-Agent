using System;
using System.Collections.Generic;
using System.Globalization;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace TerrariaRLBridge.Observation;

// 能力优先的最小只读采集：仅统计已核验的原版来源，不支持来源进入诊断而不是静默套用。
public sealed class MovementObservationSource
{
	// 每次采集重新读取静态注册项，避免模组重载后缓存到旧 ExtraJump 实例。
	private static (ExtraJump Jump, string Id, bool Supported)[] Catalog() => new[]
	{
		(ExtraJump.CloudInABottle, "cloud_in_a_bottle", true),
		(ExtraJump.BlizzardInABottle, "blizzard_in_a_bottle", true),
		(ExtraJump.SandstormInABottle, "sandstorm_in_a_bottle", true),
		(ExtraJump.FartInAJar, "fart_in_a_jar", true),
		(ExtraJump.TsunamiInABottle, "tsunami_in_a_bottle", true),
		(ExtraJump.Flipper, "flipper", false),
		(ExtraJump.UnicornMount, "unicorn_mount", false),
		(ExtraJump.GoatMount, "goat_mount", false),
		(ExtraJump.BasiliskMount, "basilisk_mount", false),
		(ExtraJump.SantankMount, "santank_mount", false)
	};

	public MovementObservationResult Capture() => Capture(out _);

	// P03-T04 §4.2：一次采集、两条视图。V1 结果字段与理由字符串完全不变，
	// 同时返回映射用的原始输入并附上 V2 事实。
	public MovementObservationResult Capture(out MovementObservationInput rawInput)
	{
		rawInput = default;
		RawMovement raw = default;
		try
		{
			if (Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length)
				return Failure("movement_player_missing", raw, rawInput);
			var player = Main.player[Main.myPlayer];
			if (player == null || !player.active) return Failure("movement_player_missing", raw, rawInput);
			if (player.mount == null) return Failure("mount_state_unavailable", raw, rawInput);
			bool vanillaOnly = true;
			foreach (var mod in ModLoader.Mods)
				if (mod.Name != "ModLoader" && mod.Name != "TerrariaRLBridge") vanillaOnly = false;
			// 先保存原始读数，之后任何一步失败都仍能给出诊断，但不会保留为有效观测。
			int dashType = player.dashType, dashDelay = player.dashDelay;
			int wingsLogic = player.wingsLogic, wingTimeMax = player.wingTimeMax;
			float wingTime = player.wingTime;
			bool blockExtraJumps = player.blockExtraJumps;
			// 水平运动参数为 Player.Update 内按当帧装备与状态计算后的实际生效值；
			// 沙丘行者靴的沙地加成也已在 Update 中依次写入 maxRunSpeed/accRunSpeed/runAcceleration。
			float normalRunSpeedCap = player.maxRunSpeed;
			float sprintSpeedCap = player.accRunSpeed;
			float runAcceleration = player.runAcceleration;
			// jumpSpeed/jumpHeight 在原版为静态字段，由 Player.UpdateJumpHeight() 按当前玩家重新计算。
			float jumpLaunchSpeed = Player.jumpSpeed;
			int jumpDurationTicks = Player.jumpHeight;
			bool autoJump = player.autoJump;
			raw = new RawMovement(dashType, dashDelay, wingsLogic, wingTimeMax, wingTime, blockExtraJumps,
				player.desertBoots, player.runningOnSand, player.jumpBoost, player.frogLegJumpBoost,
				player.jumpSpeedBoost);
			// ExtraJumps 尚未读取前，两个额外跳跃能力字段不可信；其余原始读数已可用。
			rawInput = new MovementObservationInput(true, player.dead, player.ghost, player.gravDir,
				player.mount.Active, vanillaOnly, false, false, blockExtraJumps,
				dashType, dashDelay, wingsLogic, wingTimeMax, wingTime, player.empressBrooch,
				normalRunSpeedCap, sprintSpeedCap, runAcceleration, jumpLaunchSpeed, jumpDurationTicks,
				autoJump, false);
			if (player.ExtraJumps.Length == 0) return Failure("extra_jump_state_unavailable", raw, rawInput);
			var enabled = new List<string>();
			var unsupported = new List<string>();
			bool jumpEnabled = false, jumpAvailable = false;
			foreach (var entry in Catalog())
			{
				var jump = entry.Jump;
				if (jump == null) return Failure("extra_jump_catalog_unavailable", raw, rawInput);
				if (jump.Type < 0 || jump.Type >= player.ExtraJumps.Length)
					return Failure("extra_jump_index_out_of_range", raw, rawInput);
				// 只读拷贝状态，不调用 Enable/Disable/Start/Stop/ResetEnabled 等会修改游戏状态的方法。
				ExtraJumpState jumpState = player.GetJumpState(jump);
				if (!jumpState.Enabled) continue;
				if (entry.Supported)
				{
					jumpEnabled = true;
					jumpAvailable |= jumpState.Available;
					enabled.Add(entry.Id);
				}
				else
				{
					// 不支持且已启用：只记录来源，绝不把它的可用性并入字段。
					unsupported.Add(entry.Id);
				}
			}
			// 火箭靴飞行与翅膀字段无关，但属于未支持能力，必须显式诊断。
			// rocketBoots > 0 才表示生效能力；rocketTime 是剩余资源，rocketTimeMax 无装备也默认为 7。
			if (player.rocketBoots > 0) unsupported.Add("rocket_boots");
			var input = rawInput with
			{
				SupportedJumpEnabled = jumpEnabled,
				SupportedJumpAvailable = jumpAvailable,
				ExtraJumpStateReadable = true
			};
			rawInput = input;
			var result = Apply(MovementObservationMapper.Map(input), raw);
			string dash = dashType == 0 ? "none" : dashDelay > 0 ? "cooldown" : dashDelay < 0 ? "dashing" : "ready";
			string flight = wingsLogic <= 0 ? "none" : wingTime <= 0f ? "wings_exhausted" : "wings";
			string jumps = enabled.Count == 0 ? "none" : string.Join("+", enabled);
			// 快跑以实际生效的上限差判断，不看装备 ID；sand_boost 使用原版沙地标志。
			string runToken = raw.DesertBoots && raw.RunningOnSand ? "fast_sand" :
				sprintSpeedCap > normalRunSpeedCap ? "fast" : "normal";
			string jumpToken = raw.JumpBoost && (raw.FrogLegBoost || autoJump) ? "balloon+frog" :
				raw.JumpBoost ? "balloon" : raw.FrogLegBoost || autoJump ? "frog" : "base";
			// 状态摘要只用于日志与诊断变化检测，不是新增模型字段。
			string state = result.Valid
				? string.Create(CultureInfo.InvariantCulture,
					$"jumps={jumps};available={result.Fields.ExtraJumpAvailable};dash={dash};flight={flight};" +
					$"run={runToken};jump={jumpToken};auto_jump={result.Fields.AutoJumpEnabled}")
				: "invalid";
			var v2 = MovementObservationMapper.MapV2(input);
			if (unsupported.Count > 0)
				v2 = v2 with { UnsupportedSources = unsupported.ToArray(), SupportStatus = MovementV2Facts.SupportPartial };
			return result with
			{
				State = state, EnabledJumps = Join(enabled), UnsupportedSources = Join(unsupported), V2 = v2
			};
		}
		catch (Exception e) { return Failure("movement_read_failed:" + e.GetType().Name, raw, rawInput); }
	}

	private static string Join(List<string> values) => values.Count == 0 ? "-" : string.Join(",", values);

	// 原始读数只进入诊断层；失败时字段清零，但读数保留便于日志定位。
	private readonly record struct RawMovement(int DashType, int DashDelay, int WingsLogic, int WingTimeMax,
		float WingTime, bool BlockExtraJumps, bool DesertBoots, bool RunningOnSand, bool JumpBoost,
		bool FrogLegBoost, float JumpSpeedBoost);

	private static MovementObservationResult Apply(MovementObservationResult result, RawMovement raw) =>
		result with
		{
			DashType = raw.DashType, DashDelay = raw.DashDelay, WingsLogic = raw.WingsLogic,
			WingTimeMax = raw.WingTimeMax, WingTime = raw.WingTime, BlockExtraJumps = raw.BlockExtraJumps,
			DesertBoots = raw.DesertBoots, RunningOnSand = raw.RunningOnSand, JumpBoost = raw.JumpBoost,
			FrogLegBoost = raw.FrogLegBoost, JumpSpeedBoost = raw.JumpSpeedBoost
		};

	// V1 失败语义不变；V2 只作为同一输入的追加事实视图，玩家不可读时明确 ReadOk=false。
	private static MovementObservationResult Failure(string reason, RawMovement raw, MovementObservationInput input) =>
		Apply(MovementObservationMapper.Invalid(reason), raw) with
		{
			V2 = input.Present
				? MovementObservationMapper.MapV2(input)
				: MovementV2Facts.Unavailable("movement_player_missing")
		};
}
