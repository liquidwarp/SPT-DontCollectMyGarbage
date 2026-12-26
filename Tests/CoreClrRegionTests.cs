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
            Assert.That(CoreClrRegion.End(), Is.EqualTo(CoreClrRegion.Outcome.Completed));
            Assert.That(CoreClrRegion.End(), Is.EqualTo(CoreClrRegion.Outcome.None));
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
        Assert.That(CoreClrRegion.End(), Is.EqualTo(CoreClrRegion.Outcome.None));
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
    }

    [Test]
    public void UnloadClearsStaleOwnershipAfterAForcedCollection()
    {
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
        GC.Collect();
        Assert.That(Active, Is.False);
        RaidGcUnloadPatch.Prefix();
        Assert.That(CoreClrRegion.End(), Is.EqualTo(CoreClrRegion.Outcome.None));
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
    }

    [Test]
    public void ExternalEndWithoutCollectionIsReportedOnce()
    {
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
        GC.EndNoGCRegion();
        Assert.That(CoreClrRegion.End(), Is.EqualTo(CoreClrRegion.Outcome.Interrupted));
        Assert.That(CoreClrRegion.End(), Is.EqualTo(CoreClrRegion.Outcome.None));
    }

    [Test]
    public void ExhaustedBudgetDoesNotRestartBeforeDisposal()
    {
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.True);
        for (var i = 0; i < 4096 && Active; i++)
            GC.KeepAlive(new byte[16 * 1024]);

        Assert.That(Active, Is.False);
        Assert.That(CoreClrRegion.TryStart(BudgetMiB), Is.False);
        Assert.That(CoreClrRegion.End(), Is.EqualTo(CoreClrRegion.Outcome.Interrupted));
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
            var expected = interrupted ? CoreClrRegion.Outcome.Interrupted : CoreClrRegion.Outcome.None;
            Assert.That(CoreClrRegion.End(), Is.EqualTo(expected));
            RaidGcUnloadPatch.Prefix();
            Assert.That(Active, Is.True);
        }
        finally
        {
            if (Active) GC.EndNoGCRegion();
        }
    }
}
