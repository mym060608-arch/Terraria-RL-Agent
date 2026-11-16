using System;

namespace TerrariaRLBridge.Observation;

// 顺序对应契约 4.2；X/Y 是同一个 float32[2]，其余内容仅为有效性及诊断。
public readonly record struct HookObservationFields(bool Equipped, bool Active, bool Attached,
	bool AnchorValid, float AnchorRelativeX, float AnchorRelativeY);

// P03-T04 追加：与 V1 同一次扫描产出的容错 V2 事实，纯数据、不持有游戏对象。
// ValueKnown/Values 顺序固定 6 项：equipped,active,attached,anchor_valid,anchor_rel_x,anchor_rel_y。
public readonly record struct HookV2Facts
{
	public bool ReadOk { get; init; }
	public int SupportStatus { get; init; }   // 0 known,1 partial,2 unknown
	public bool Equipped { get; init; }
	public bool[] ValueKnown { get; init; }
	public float[] Values { get; init; }
	public string[] ReasonCodes { get; init; }
}

public readonly record struct HookObservationResult(HookObservationFields Fields, bool Valid,
	string InvalidReason, string State, int ItemType, int ActiveCount, int AttachedCount,
	int RepresentativeIdentity, int RepresentativeSlot)
{
	// P03-T04 追加：V2 事实。V1 字段/理由字符串/State 语义完全不变。
	public HookV2Facts V2 { get; init; }
	// 兼容入口：V2 只声明“读取失败”，数组保持长度 6，避免下游访空。
	public static HookObservationResult Invalid(string reason, int itemType = 0) =>
		new(default, false, reason, "invalid", itemType, 0, 0, -1, -1)
		{
			V2 = new HookV2Facts
			{
				SupportStatus = 2,
				ValueKnown = new bool[6],
				Values = new float[6],
				ReasonCodes = new[] { reason },
			},
		};

	// V2 每次采集都会新建数组；相等性仍按 V1 视图比较，以保持既有“两次采集一致/无写入”诊断断言的语义。
	public bool Equals(HookObservationResult other) =>
		Fields == other.Fields && Valid == other.Valid && InvalidReason == other.InvalidReason &&
		State == other.State && ItemType == other.ItemType && ActiveCount == other.ActiveCount &&
		AttachedCount == other.AttachedCount && RepresentativeIdentity == other.RepresentativeIdentity &&
		RepresentativeSlot == other.RepresentativeSlot;
	public override int GetHashCode() => HashCode.Combine(
		HashCode.Combine(Fields, Valid, InvalidReason, State),
		HashCode.Combine(ItemType, ActiveCount, AttachedCount, RepresentativeIdentity), RepresentativeSlot);
}
