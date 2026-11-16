using System;
using System.Collections.Generic;

namespace TerrariaRLBridge.Observation;

// Buff 组固定 6 个效果类别，顺序与 observation-v2-1 buff_values 的 effect 段一致。
// 本文件为纯 C#（不引用 Terraria API），供无游戏桩的测试工程编译。
public static class BuffObservationCategories
{
	public const int Count = 6;
	public const int MoveSpeed = 0, Defense = 1, Regen = 2, Damage = 3, LifeMax = 4, HazardImmunity = 5;
	public static IReadOnlyList<string> Names { get; } = Array.AsReadOnly(new[]
	{
		"move_speed", "defense", "regen", "damage", "life_max", "hazard_immunity"
	});
}

// 一次 Buff 采样的纯值结果：不含 Terraria 对象引用，数组不可变约定与长度由采集器保证。
// EffectActive/EffectKnown 长度固定 6，与 BuffObservationCategories 同序；失败时两者为 null。
public readonly record struct BuffObservationFields(
	int Count, int MinRemainingTicks, float MoveSpeedMultiplier, float StatDefense, float LifeMax, float Endurance,
	bool[] EffectActive, bool[] EffectKnown, bool UnknownEffect);

// Valid 只表示 Buff 组的读数可用，不代表整个观测可用；InvalidReason 保留稳定首因。
public readonly record struct BuffObservationResult(
	BuffObservationFields Fields, bool Valid, string InvalidReason, string[] ReasonCodes, string State);
