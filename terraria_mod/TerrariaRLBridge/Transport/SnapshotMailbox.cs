using System.Diagnostics;
using System.Threading;
using TerrariaRLBridge.Observation;

namespace TerrariaRLBridge.Transport;

// P03-T04：同一 Tick 的 V1 + V2 不可变 bundle；单一入口、单一 Stopwatch 时间戳、500ms 新鲜度。
public sealed record SnapshotBundle(ObservationV1Snapshot V1, ObservationV2Snapshot V2);

// 主线程仅发布不可变引用；网络线程不调用 LatestV1 或任何 Terraria API。
public sealed class SnapshotMailbox
{
    private sealed record Entry(SnapshotBundle Bundle, long Timestamp);
    private Entry latest;

    // 旧调用保持：V1-only bundle，V2 为 null。
    public void Publish(ObservationV1Snapshot snapshot) => Publish(new SnapshotBundle(snapshot, null));

    public void Publish(SnapshotBundle bundle)
    {
        // 重读同一 bundle 不延长寿命；采样停滞时也会到期。
        var entry = Volatile.Read(ref latest);
        if (entry != null && ReferenceEquals(entry.Bundle.V1, bundle?.V1) && ReferenceEquals(entry.Bundle.V2, bundle?.V2)) return;
        if (bundle == null || (bundle.V1 == null && bundle.V2 == null))
        {
            Volatile.Write(ref latest, null);
            return;
        }
        Volatile.Write(ref latest, new Entry(bundle, Stopwatch.GetTimestamp()));
    }

    public ObservationV1Snapshot Read() => FreshEntry()?.Bundle.V1;

    public ObservationV2Snapshot ReadV2() => FreshEntry()?.Bundle.V2;

    private Entry FreshEntry()
    {
        var entry = Volatile.Read(ref latest);
        return entry != null && Stopwatch.GetElapsedTime(entry.Timestamp).TotalMilliseconds <= 500 ? entry : null;
    }
}
