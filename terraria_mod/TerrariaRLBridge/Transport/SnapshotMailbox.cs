using System.Diagnostics;
using System.Threading;
using TerrariaRLBridge.Observation;

namespace TerrariaRLBridge.Transport;

// 主线程仅发布不可变引用；网络线程不调用 LatestV1 或任何 Terraria API。
public sealed class SnapshotMailbox
{
    private sealed record Entry(ObservationV1Snapshot Snapshot, long Timestamp);
    private Entry latest;
    public void Publish(ObservationV1Snapshot snapshot)
    {
        // 重读同一快照不延长寿命；采样停滞时也会到期。
        if (ReferenceEquals(Volatile.Read(ref latest)?.Snapshot, snapshot)) return;
        Volatile.Write(ref latest, snapshot == null ? null : new(snapshot, Stopwatch.GetTimestamp()));
    }
    public ObservationV1Snapshot Read()
    {
        var entry = Volatile.Read(ref latest);
        return entry != null && Stopwatch.GetElapsedTime(entry.Timestamp).TotalMilliseconds <= 500
            ? entry.Snapshot : null;
    }
}
