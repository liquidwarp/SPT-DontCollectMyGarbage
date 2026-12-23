using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Common;
using Il2CppInterop.Common.Attributes;
using NUnit.Framework;
using SPTushonka.Reflection.Patching;

namespace Liquidwarp.DontCollectMyGarbage.Tests;

public sealed class ClientCompatibilityTests
{
    private static BepInPlugin Metadata<T>() where T : BasePlugin =>
        typeof(T).GetCustomAttribute<BepInPlugin>()
        ?? throw new AssertionException($"Missing BepInPlugin on {typeof(T)}.");

    [Test]
    public void PluginHasStableIdentity()
    {
        var metadata = Metadata<Plugin>();
        Assert.That(metadata.GUID, Is.EqualTo("net.liquidwarp.dontcollectmygarbage"));
        Assert.That(metadata.Version, Is.Not.Null);
    }

    [Test]
    public void PatchManagerCanDiscoverPairedRaidHooks()
    {
        var type = typeof(RaidGcThresholdPatch);
        Assert.That(type.IsSubclassOf(typeof(ModulePatch)), Is.True);
        Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null);
        Assert.That(type.IsDefined(typeof(IgnoreAutoPatchAttribute)), Is.False);
        Assert.That(type.IsDefined(typeof(DebugPatchAttribute)), Is.False);

        const BindingFlags hooks = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var prefix = type.GetMethods(hooks).Single(m => m.IsDefined(typeof(PatchPrefixAttribute)));
        Assert.That(prefix.ReturnType, Is.EqualTo(typeof(void)), "EFT must still run the original raid entry.");
        var saved = prefix.GetParameters().Single();
        Assert.That(saved.Name, Is.EqualTo("__state"));
        Assert.That(saved.IsOut, Is.True);
        Assert.That(saved.ParameterType, Is.EqualTo(typeof(int?).MakeByRefType()));

        Assert.That(type.GetMethods(hooks).Any(m => m.IsDefined(typeof(PatchPostfixAttribute))), Is.False,
            "Starting CoreCLR suppression at raid memory entry lets asset cleanup interrupt it.");

        var finalizer = type.GetMethods(hooks).Single(m => m.IsDefined(typeof(PatchFinalizerAttribute)));
        var restored = finalizer.GetParameters().Single();
        Assert.That(restored.Name, Is.EqualTo("__state"));
        Assert.That(restored.ParameterType, Is.EqualTo(typeof(int?)));
    }

    [Test]
    public void PatchTargetsRaidEntry()
    {
        var target = ResolveTarget<RaidGcThresholdPatch>();
        Assert.That(target.DeclaringType, Is.EqualTo(typeof(InGameMemoryManagement)));
        Assert.That(target.Name, Is.EqualTo("EnterRaidMemoryMode"));
        Assert.That(target.IsStatic, Is.True);
        Assert.That(target.GetCustomAttribute<CallerCountAttribute>()?.Count, Is.GreaterThan(0));
        Assert.That(target.GetParameters().Select(p => p.ParameterType), Is.EqualTo(new[] { typeof(bool) }));
    }

    [Test]
    public void CoreClrReservationRunsAfterGameWorldStarts()
    {
        var target = ResolveTarget<RaidCoreClrStartPatch>();
        Assert.That(target.DeclaringType, Is.EqualTo(typeof(EFT.GameWorld)));
        Assert.That(target.Name, Is.EqualTo("OnGameStarted"));
        Assert.That(target.IsStatic, Is.False);
        // IL2CPP reports zero direct callers for this virtual hook. HitchScope confirms it runs at deployment.
        Assert.That(target.IsVirtual, Is.True);
        Assert.That(target.GetParameters(), Is.Empty);

        var type = typeof(RaidCoreClrStartPatch);
        Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null);
        Assert.That(type.IsDefined(typeof(IgnoreAutoPatchAttribute)), Is.False);
        Assert.That(type.IsDefined(typeof(DebugPatchAttribute)), Is.False);
        var postfix = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.NonPublic)
            .Single(m => m.IsDefined(typeof(PatchPostfixAttribute)));
        Assert.That(postfix.ReturnType, Is.EqualTo(typeof(void)));
        Assert.That(postfix.GetParameters(), Is.Empty);
    }

    [Test]
    public void CleanupRunsBeforeGameUnload()
    {
        var target = ResolveTarget<RaidGcUnloadPatch>();
        Assert.That(target.DeclaringType, Is.EqualTo(typeof(EFT.TarkovApplication)));
        Assert.That(target.Name, Is.EqualTo("TryUnloadGame"));
        Assert.That(target.IsStatic, Is.False);
        Assert.That(target.GetCustomAttribute<CallerCountAttribute>()?.Count, Is.GreaterThan(0));
        Assert.That(target.GetParameters(), Is.Empty);
        var prefix = typeof(RaidGcUnloadPatch).GetMethod(nameof(RaidGcUnloadPatch.Prefix), BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.That(prefix.IsDefined(typeof(PatchPrefixAttribute)), Is.True);
    }

    private static MethodInfo ResolveTarget<T>() where T : ModulePatch
    {
        var patch = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
        var lookup = typeof(T).GetMethod("GetTargetMethod", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var target = (MethodInfo)lookup.Invoke(patch, null)!;
        Assert.That(target.ReturnType, Is.EqualTo(typeof(void)));
        Assert.That(Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(target), Is.Not.Null);
        Assert.That(target.IsDefined(typeof(InlinedIntoAttribute)), Is.False, "Check for raid callers that bypass the hook.");
        return target;
    }

    [TestCase(int.MaxValue, false, false, false, true)]
    [TestCase(25, true, false, true, false)]
    [TestCase(48, false, true, true, false)]
    [TestCase(0, true, true, false, true)]
    public void RestoresRamRequirementBetweenRaids(int original,
        bool preallocate, bool overrideCleaner, bool cleaner, bool aggressive)
    {
        var settings = new InGameMemoryManagement.MemoryManagementSettings
        {
            GigabytesRequiredToDisableGCDuringRaid = original,
            HeapPreAllocationEnabled = preallocate,
            HeapPreAllocationMB = 256,
            OverrideRamCleanerSettings = overrideCleaner,
            RamCleanerEnabled = cleaner,
            AggressiveGC = aggressive
        };
        foreach (var disable in new[] { false, true, false })
        {
            var saved = RaidGcThresholdPatch.OverrideThreshold(ref settings, disable);
            Assert.That(saved.HasValue, Is.EqualTo(disable && original != 0));
            Assert.That(settings.GigabytesRequiredToDisableGCDuringRaid, Is.EqualTo(disable ? 0 : original));
            if (saved.HasValue)
            {
                Assert.That(saved.Value, Is.EqualTo(original));
                Assert.That(RaidGcThresholdPatch.RestoreThreshold(ref settings, saved.Value), Is.True);
            }

            // Comparing the interop struct itself would initialize the native game in the test host.
            Assert.That(settings.GigabytesRequiredToDisableGCDuringRaid, Is.EqualTo(original));
            Assert.That(settings.HeapPreAllocationEnabled, Is.EqualTo(preallocate));
            Assert.That(settings.HeapPreAllocationMB, Is.EqualTo(256));
            Assert.That(settings.OverrideRamCleanerSettings, Is.EqualTo(overrideCleaner));
            Assert.That(settings.RamCleanerEnabled, Is.EqualTo(cleaner));
            Assert.That(settings.AggressiveGC, Is.EqualTo(aggressive));
        }
    }

    [Test]
    public void RestorationLeavesAReplacementThresholdAlone()
    {
        var settings = new InGameMemoryManagement.MemoryManagementSettings
        {
            GigabytesRequiredToDisableGCDuringRaid = 32
        };
        Assert.That(RaidGcThresholdPatch.RestoreThreshold(ref settings, int.MaxValue), Is.False);
        Assert.That(settings.GigabytesRequiredToDisableGCDuringRaid, Is.EqualTo(32));
    }

    [Test]
    public void InstalledCustomPluginSatisfiesDependency()
    {
        var custom = Metadata<SPTushonka.Custom.Plugin>();
        var dependency = typeof(Plugin).GetCustomAttribute<BepInDependency>()
            ?? throw new AssertionException("Missing SPT Custom dependency.");
        Assert.That(dependency.DependencyGUID, Is.EqualTo(custom.GUID));
        Assert.That(dependency.VersionRange.IsSatisfied(custom.Version), Is.True);
    }
}
