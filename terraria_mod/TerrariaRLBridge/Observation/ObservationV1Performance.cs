using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TerrariaRLBridge.Observation;

// 每世界最多10000个测量值；排序仅在1000次进度或结束时进行，不逐 Tick 分配统计容器。
internal sealed class ObservationV1Performance
{
    public const int Capacity = 10000;
    private readonly double[] capture = new double[Capacity], assembly = new double[Capacity];
    private readonly long[] valid = new long[9];
    private readonly Dictionary<string, int> reasons = new();
    private readonly int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
    private readonly ulong session;
    private long bytes;
    private int allValid, usable, faultFree, unsupportedSamples, otherInvalid;
    private ulong firstSequence, lastSequence;
    public ulong FirstUsableSequence { get; private set; }
    public int Count { get; private set; }
    public bool Complete => Count == Capacity;
    public ObservationV1Performance(ulong session) => this.session = session;
    public bool Record(ObservationV1Snapshot s, double captureUs, double assemblyUs, long allocated)
    {
        if (Complete || s.Metadata.WorldSessionId != session) return false;
        if (Count > 0 && s.Metadata.SampleSequence <= lastSequence) return false;
        if (Count == 0) firstSequence = s.Metadata.SampleSequence;
        lastSequence = s.Metadata.SampleSequence;
        capture[Count] = captureUs; assembly[Count] = assemblyUs; bytes += allocated;
        bool all = true, fault = s.CaptureFault, unsupported = false, other = false;
        for (int i = 0; i < 9; i++)
        {
            if (s[ObservationV1Assembler.ValidityOffset + i] == 1) { valid[i]++; continue; }
            all = false;
            string reason = s.InvalidReasons[i];
            // 未知/不支持是场景限制；其他未分类无效单列，绝不把无故障冒充全有效。
            bool f = reason.Contains("failed", StringComparison.Ordinal) || reason.Contains("exception", StringComparison.Ordinal)
                || reason.StartsWith("assembly_invalid", StringComparison.Ordinal);
            bool u = reason.Contains("unsupported", StringComparison.Ordinal) || reason.EndsWith("cell_unknown", StringComparison.Ordinal);
            fault |= f; unsupported |= u; other |= !f && !u;
            string key = ObservationV1Assembler.Groups[i] + ":" + (reason.IndexOf(':') is int colon && colon >= 0 ? reason[..colon] : reason);
            if (reasons.TryGetValue(key, out int n)) reasons[key] = n + 1;
            else if (reasons.Count < 32) reasons[key] = 1;
            else { reasons.TryGetValue("other_reasons", out n); reasons["other_reasons"] = n + 1; }
        }
        if (all) allValid++;
        if (!fault) faultFree++;
        if (unsupported) unsupportedSamples++;
        if (other) otherInvalid++;
        if (s.Metadata.SampleUsable) { usable++; if (FirstUsableSequence == 0) FirstUsableSequence = lastSequence; }
        Count++;
        return Count % 1000 == 0;
    }
    private string Stats(double[] source)
    {
        if (Count == 0) return "unmeasured";
        var sorted = source.AsSpan(0, Count).ToArray(); Array.Sort(sorted);
        double P(double p) => sorted[Math.Max(0, (int)Math.Ceiling(Count * p) - 1)];
        return FormattableString.Invariant($"count={Count},mean={sorted.Average():F3},p50={P(.5):F3},p95={P(.95):F3},p99={P(.99):F3},max={sorted[^1]:F3}");
    }
    public string Summary(string status) => string.Create(CultureInfo.InvariantCulture,
        $"[P02-T07-V1-PERF] session={session} status={status} count={Count}/{Capacity} first_seq={firstSequence} last_seq={lastSequence} capture_us=({Stats(capture)}) assembly_us=({Stats(assembly)}) allocated_bytes={bytes} bytes_per_sample={(Count == 0 ? 0 : (double)bytes / Count):F1} gc_delta=({GC.CollectionCount(0)-gc0},{GC.CollectionCount(1)-gc1},{GC.CollectionCount(2)-gc2}) fault_free={faultFree}/{Count} all_valid={allValid}/{Count} sample_usable={usable}/{Count} usable_ratio={(Count==0?0:(double)usable/Count):F4} all_valid_ratio={(Count==0?0:(double)allValid/Count):F4} fault_free_ratio={(Count==0?0:(double)faultFree/Count):F4} valid_counts=[{string.Join(",",valid)}] valid_ratios=[{string.Join(",",valid.Select(n => (Count==0?0:(double)n/Count).ToString("F4",CultureInfo.InvariantCulture)))}] unsupported_samples={unsupportedSamples} other_invalid_samples={otherInvalid} first_usable_seq={FirstUsableSequence} reasons=[{string.Join(";",reasons.Select(p=>$"{p.Key}={p.Value}"))}]");
}
