using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using NUnit.Framework;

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
    public void InstalledCustomPluginSatisfiesDependency()
    {
        var custom = Metadata<SPTushonka.Custom.Plugin>();
        var dependency = typeof(Plugin).GetCustomAttribute<BepInDependency>()
            ?? throw new AssertionException("Missing SPT Custom dependency.");
        Assert.That(dependency.DependencyGUID, Is.EqualTo(custom.GUID));
        Assert.That(dependency.VersionRange.IsSatisfied(custom.Version), Is.True);
    }
}
