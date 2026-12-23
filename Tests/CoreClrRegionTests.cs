using System.Runtime;
using NUnit.Framework;

namespace Liquidwarp.DontCollectMyGarbage.Tests;

// The no-GC region belongs to the whole test process. Keep the test budget small.
[NonParallelizable]
public sealed class CoreClrRegionTests
{
    private const int BudgetMiB = 32;
    private static bool Active => GCSettings.LatencyMode == GCLatencyMode.NoGCRegion;

    [TearDown]
    public void CleanUp() => CoreClrRegion.End();

    [Test]
    public void ConsecutiveRaidsRestoreThePreviousMode()
    {
        var mode = GCSettings.LatencyMode;
        for (int i = 0; i < 2; i++)
        {
            Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
            Assert.That(Active, Is.True);
            Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.False);
            CoreClrRegion.End();
            Assert.That(GCSettings.LatencyMode, Is.EqualTo(mode));
        }
    }

    [Test]
    public void UnloadEndsAnActiveRegionWhenDisposalWasMissed()
    {
        var mode = GCSettings.LatencyMode;
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
        RaidGcUnloadPatch.Prefix();
        Assert.That(GCSettings.LatencyMode, Is.EqualTo(mode));
        CoreClrRegion.End(); // A late disposal is harmless.
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
    }

    [Test]
    public void UnloadClearsStaleOwnershipAfterAForcedCollection()
    {
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
        GC.Collect();
        Assert.That(Active, Is.False);
        RaidGcUnloadPatch.Prefix();
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
    }

    [Test]
    public void ExhaustedBudgetDoesNotRestartBeforeDisposal()
    {
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
        for (var i = 0; i < 4096 && Active; i++)
            GC.KeepAlive(new byte[16 * 1024]);

        Assert.That(Active, Is.False);
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.False);
        CoreClrRegion.End();
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LeavesAnotherOwnersRegionAlone(bool interrupted)
    {
        if (interrupted)
        {
            Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
            GC.Collect();
            Assert.That(Active, Is.False);
        }

        Assert.That(GC.TryStartNoGCRegion(32L << 20, 2L << 20, disallowFullBlockingGC: true), Is.True);
        try
        {
            Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.False);
            RaidGcUnloadPatch.Prefix();
            CoreClrRegion.End();
            Assert.That(Active, Is.True);
        }
        finally
        {
            if (Active) GC.EndNoGCRegion();
        }
    }
}
