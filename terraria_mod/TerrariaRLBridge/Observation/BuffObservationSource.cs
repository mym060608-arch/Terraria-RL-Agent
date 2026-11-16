using System;
using System.Collections.Generic;
using System.Globalization;
using Terraria;
using Terraria.ID;

namespace TerrariaRLBridge.Observation;

// Buff 能力只读采集：读取生效中的 buffType/buffTime 与当前实际能力值。
// 不调用任何修改 buff/属性/免疫的 API，也不消耗或重算任何状态。
public sealed class BuffObservationSource
{
	public BuffObservationResult Capture()
	{
		try
		{
			if (Main.myPlayer < 0 || Main.myPlayer >= Main.player.Length)
				return Invalid("buff_player_missing", "buff_player_missing");
			Player player = Main.player[Main.myPlayer];
			if (player == null || !player.active)
				return Invalid("buff_player_missing", "buff_player_missing");

			// 长度以实际数组为准（不写死 22）；两数组必须同长且索引范围内。
			int[] buffType = player.buffType;
			int[] buffTime = player.buffTime;
			if (buffType == null || buffTime == null || buffType.Length != buffTime.Length)
				return Invalid("buff_state_unavailable", "buff_state_unavailable");

			// 当前实际生效的能力值；statDefense/statLifeMax2 为整数属性，先转换为 float 再校验。
			float moveSpeed = player.moveSpeed;
			float defense = player.statDefense;
			float lifeMax = player.statLifeMax2;
			float endurance = player.endurance;
			if (!float.IsFinite(moveSpeed) || moveSpeed < 0f ||
				!float.IsFinite(defense) || defense < 0f ||
				!float.IsFinite(lifeMax) || lifeMax < 0f ||
				!float.IsFinite(endurance) || endurance < 0f)
				return Invalid("buff_invalid_value", "buff_invalid_value");

			var active = new bool[BuffObservationCategories.Count];
			var known = new bool[BuffObservationCategories.Count];
			var codes = new List<string>(2);
			bool unknownEffect = false;
			int count = 0, minRemaining = int.MaxValue;
			for (int i = 0; i < buffType.Length; i++)
			{
				int type = buffType[i];
				if (type <= 0) continue; // 0 表示空槽，不是生效中的 Buff。
				int remaining = buffTime[i];
				if (remaining < 0) return Invalid("buff_invalid_value", "buff_invalid_value");
				count++;
				if (remaining < minRemaining) minRemaining = remaining;
				int category = Category(type);
				if (category < 0) unknownEffect = true; // 未核验 Buff 只标记未知，不猜测效果。
				else active[category] = true;
			}
			if (count == 0) minRemaining = 0;
			// 已知类别内部的状态可确定；存在未核验 Buff 时，未激活类别无法断言“一定没有效果”。
			for (int k = 0; k < known.Length; k++) known[k] = active[k] || !unknownEffect;
			if (unknownEffect) codes.Add("buff_effect_unknown");
			var fields = new BuffObservationFields(count, minRemaining, moveSpeed, defense, lifeMax, endurance,
				active, known, unknownEffect);
			return new(fields, true, "", codes.ToArray(), Describe(fields));
		}
		catch (Exception exception)
		{
			// 读取失败立即清零本组；不使用默认值伪装成“无 Buff”。
			return Invalid("buff_read_failed:" + exception.GetType().Name, "buff_read_failed");
		}
	}

	// 已核验分类；其余原版/模组 Buff 返回 -1 计入 UnknownEffect。
	private static int Category(int buffType) => buffType switch
	{
		BuffID.Swiftness or BuffID.SugarRush => BuffObservationCategories.MoveSpeed,
		BuffID.Ironskin or BuffID.Endurance or BuffID.Warmth => BuffObservationCategories.Defense,
		BuffID.Regeneration or BuffID.Honey or BuffID.Campfire or BuffID.HeartLamp => BuffObservationCategories.Regen,
		BuffID.Wrath or BuffID.Rage or BuffID.Archery or BuffID.MagicPower or BuffID.Sharpened
			or BuffID.Summoning or BuffID.Bewitched => BuffObservationCategories.Damage,
		BuffID.Lifeforce => BuffObservationCategories.LifeMax,
		BuffID.ObsidianSkin => BuffObservationCategories.HazardImmunity,
		_ => -1
	};

	private static BuffObservationResult Invalid(string reason, string code) => new(
		new BuffObservationFields(0, 0, 0f, 0f, 0f, 0f, null, null, false), false, reason,
		code == null ? Array.Empty<string>() : new[] { code }, "invalid");

	// 仅用于日志/变化检测的摘要，不进入向量。
	private static string Describe(in BuffObservationFields fields)
	{
		string effects = "-";
		if (fields.EffectActive != null)
		{
			var names = new List<string>(BuffObservationCategories.Count);
			for (int i = 0; i < fields.EffectActive.Length && i < BuffObservationCategories.Count; i++)
				if (fields.EffectActive[i]) names.Add(BuffObservationCategories.Names[i]);
			effects = names.Count == 0 ? "-" : string.Join("+", names);
		}
		return string.Create(CultureInfo.InvariantCulture,
			$"count={fields.Count};min_remaining_ticks={fields.MinRemainingTicks};unknown_effect={fields.UnknownEffect};effects={effects}");
	}
}
