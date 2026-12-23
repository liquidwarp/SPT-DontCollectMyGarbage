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
    public void PatchManagerCanDiscoverRaidPrefix()
    {
        var type = typeof(RaidGcThresholdPatch);
        Assert.That(type.IsSubclassOf(typeof(ModulePatch)), Is.True);
        Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null);
        Assert.That(type.IsDefined(typeof(IgnoreAutoPatchAttribute)), Is.False);
        Assert.That(type.IsDefined(typeof(DebugPatchAttribute)), Is.False);

        const BindingFlags hooks = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var prefix = type.GetMethods(hooks).Single(m => m.IsDefined(typeof(PatchPrefixAttribute)));
        Assert.That(prefix.ReturnType, Is.EqualTo(typeof(void)), "EFT must still run the original raid entry.");
        Assert.That(prefix.GetParameters(), Is.Empty);
    }

    [Test]
    public void PatchTargetsRaidEntry()
    {
        var patch = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(RaidGcThresholdPatch));
        var lookup = typeof(RaidGcThresholdPatch).GetMethod("GetTargetMethod", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var target = (MethodInfo)lookup.Invoke(patch, null)!;
        Assert.That(target.DeclaringType, Is.EqualTo(typeof(InGameMemoryManagement)));
        Assert.That(target.Name, Is.EqualTo("EnterRaidMemoryMode"));
        Assert.That(target.IsStatic, Is.True);
        Assert.That(target.ReturnType, Is.EqualTo(typeof(void)));
        Assert.That(target.GetParameters().Select(p => p.ParameterType), Is.EqualTo(new[] { typeof(bool) }));
        Assert.That(Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(target), Is.Not.Null);
        Assert.That(target.IsDefined(typeof(InlinedIntoAttribute)), Is.False, "Check for raid callers that bypass the hook.");
        Assert.That(target.GetCustomAttribute<CallerCountAttribute>()?.Count, Is.GreaterThan(0));
    }

    [TestCase(int.MaxValue, false, false, false, true)]
    [TestCase(25, true, false, true, false)]
    [TestCase(48, false, true, true, false)]
    [TestCase(0, true, true, false, true)]
    public void RemovesAnyRamRequirementAndPreservesOtherSettings(int original,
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
        for (var raid = 1; raid <= 2; raid++)
        {
            RaidGcThresholdPatch.RemoveRamRequirement(ref settings);
            // Comparing the interop struct itself would initialize the native game in the test host.
            Assert.That(settings.GigabytesRequiredToDisableGCDuringRaid, Is.Zero);
            Assert.That(settings.HeapPreAllocationEnabled, Is.EqualTo(preallocate));
            Assert.That(settings.HeapPreAllocationMB, Is.EqualTo(256));
            Assert.That(settings.OverrideRamCleanerSettings, Is.EqualTo(overrideCleaner));
            Assert.That(settings.RamCleanerEnabled, Is.EqualTo(cleaner));
            Assert.That(settings.AggressiveGC, Is.EqualTo(aggressive));
        }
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
