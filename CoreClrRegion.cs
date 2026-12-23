using System;
using System.Runtime;

namespace Liquidwarp.DontCollectMyGarbage;

internal static class CoreClrRegion
{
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

        _startCount = GC.CollectionCount(0);
        return true;
    }

    internal static void End()
    {
        if (_startCount is not int count) return;
        _startCount = null;

        // A collection ended our region. Another mod may already have opened its own.
        if (GC.CollectionCount(0) != count || GCSettings.LatencyMode != GCLatencyMode.NoGCRegion) return;
        try
        {
            GC.EndNoGCRegion();
        }
        catch (InvalidOperationException)
        {
            // A worker can exhaust the budget between the check and the call.
        }
    }
}
