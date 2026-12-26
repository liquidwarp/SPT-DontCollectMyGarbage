using System;
using System.Runtime;

namespace Liquidwarp.DontCollectMyGarbage;

internal static class CoreClrRegion
{
    internal enum Outcome { None, Completed, Interrupted }

    private static int? _startCount;

    internal static bool TryStart(int budgetMiB)
    {
        if (_startCount.HasValue || GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) return false;

        long bytes = (long)budgetMiB << 20;
        // Without an explicit split CoreCLR can reserve the full budget for each heap.
        try
        {
            if (!GC.TryStartNoGCRegion(bytes, lohSize: bytes / 16, disallowFullBlockingGC: true))
                return false;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or OutOfMemoryException)
        {
            return false;
        }

        // Starting a region can itself advance the count. Verify the mode after
        // taking our baseline in case another thread already forced a collection.
        int count = GC.CollectionCount(0);
        if (GCSettings.LatencyMode != GCLatencyMode.NoGCRegion) return false;
        _startCount = count;
        return true;
    }

    internal static Outcome End()
    {
        if (_startCount is not int count) return Outcome.None;
        _startCount = null;

        // A collection ended our region. Another mod may already have opened its own.
        if (GCSettings.LatencyMode != GCLatencyMode.NoGCRegion || GC.CollectionCount(0) != count)
            return Outcome.Interrupted;
        try
        {
            GC.EndNoGCRegion();
            return Outcome.Completed;
        }
        catch (InvalidOperationException)
        {
            // A worker can exhaust the budget between the check and the call.
            return Outcome.Interrupted;
        }
    }
}
