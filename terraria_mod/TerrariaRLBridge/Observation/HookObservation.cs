namespace TerrariaRLBridge.Observation;

// 顺序对应契约 4.2；X/Y 是同一个 float32[2]，其余内容仅为有效性及诊断。
public readonly record struct HookObservationFields(bool Equipped, bool Active, bool Attached,
	bool AnchorValid, float AnchorRelativeX, float AnchorRelativeY);

public readonly record struct HookObservationResult(HookObservationFields Fields, bool Valid,
	string InvalidReason, string State, int ItemType, int ActiveCount, int AttachedCount,
	int RepresentativeIdentity, int RepresentativeSlot)
{
	public static HookObservationResult Invalid(string reason, int itemType = 0) =>
		new(default, false, reason, "invalid", itemType, 0, 0, -1, -1);
}
