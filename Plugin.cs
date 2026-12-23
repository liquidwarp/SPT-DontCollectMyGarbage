using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using EFT;
using SPTushonka.Reflection.Patching;

namespace Liquidwarp.DontCollectMyGarbage;

[BepInPlugin(MyModInfo.MOD_GUID, MyModInfo.MOD_NAME, MyModInfo.MOD_VERSION)]
[BepInDependency("com.sptushonka.custom", MyModInfo.CLIENT_SPT_VERSION)]
public sealed class Plugin : BasePlugin
{
    internal static ConfigEntry<bool> DisableUnityGC = null!;
    internal static ConfigEntry<bool> DisableCoreClrGC = null!;
    internal static ConfigEntry<int> CoreClrBudgetMiB = null!;

    public override void Load()
    {
        DisableUnityGC = Config.Bind("General", "Disable Unity GC during raids", true,
            "Applies at the start of the next raid.");
        DisableCoreClrGC = Config.Bind("General", "Disable CoreCLR GC during raids", false,
            "CoreCLR reserves memory up front at raid start to prevent .NET garbage collection until the budget runs out " +
            "or the raid ends. If allocation fails, GC resumes.");
        CoreClrBudgetMiB = Config.Bind("General", "CoreCLR GC budget (MiB)", 8192, new ConfigDescription(
            "Memory to pre-allocate for .NET client mods next raid. 8192 MiB = 8 GiB. " +
            "Only used when CoreCLR GC suppression is enabled.",
            new AcceptableValueRange<int>(256, 16384)));
        new PatchManager(this, autoPatch: true).EnablePatches();
    }
}

internal sealed class RaidGcThresholdPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(InGameMemoryManagement).GetMethod(nameof(InGameMemoryManagement.EnterRaidMemoryMode), [typeof(bool)])!;

    [PatchPrefix]
    private static void Prefix(out int? __state)
    {
        // An interrupted raid may have skipped both disposal and unloading.
        CoreClrRegion.End();
        var settings = InGameMemoryManagement.Settings;
        __state = OverrideThreshold(ref settings, Plugin.DisableUnityGC.Value);
        if (__state.HasValue)
            InGameMemoryManagement.Settings = settings;
    }

    // EFT has already chosen the GC mode. Don't leave a zero threshold behind for the next raid.
    [PatchFinalizer]
    private static void Finalizer(int? __state)
    {
        if (__state is not int original) return;
        var settings = InGameMemoryManagement.Settings;
        if (RestoreThreshold(ref settings, original))
            InGameMemoryManagement.Settings = settings;
    }

    internal static int? OverrideThreshold(ref InGameMemoryManagement.MemoryManagementSettings settings, bool disable)
    {
        var original = settings.GigabytesRequiredToDisableGCDuringRaid;
        if (!disable || original == 0) return null;
        settings.GigabytesRequiredToDisableGCDuringRaid = 0;
        return original;
    }

    internal static bool RestoreThreshold(ref InGameMemoryManagement.MemoryManagementSettings settings, int original)
    {
        if (settings.GigabytesRequiredToDisableGCDuringRaid != 0) return false;
        settings.GigabytesRequiredToDisableGCDuringRaid = original;
        return true;
    }
}

// Il2CppInterop forces a CoreCLR collection during asset cleanup after EnterRaidMemoryMode.
// Wait until the game starts so that cleanup cannot end the region before deployment.
internal sealed class RaidCoreClrStartPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(GameWorld).GetMethod(nameof(GameWorld.OnGameStarted), System.Type.EmptyTypes)!;

    [PatchPostfix]
    private static void Postfix()
    {
        if (!Plugin.DisableCoreClrGC.Value) return;

        // EFT clears this event when disposing the world. Register cleanup before reserving memory.
        GameWorld.OnDispose += CoreClrRegion.End;
        var budget = Plugin.CoreClrBudgetMiB.Value;
        if (CoreClrRegion.TryStart(budget))
            Logger.LogInfo($"DontCollectMyGarbage started a CoreCLR no-GC region with a {budget} MiB budget.");
        else
            Logger.LogWarning($"DontCollectMyGarbage could not start a {budget} MiB CoreCLR no-GC region. Continuing without it.");
    }
}

// LeaveRaidMemoryMode is inlined. Clean up before unloading can fail or skip GameWorld.OnDispose.
internal sealed class RaidGcUnloadPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(TarkovApplication).GetMethod(nameof(TarkovApplication.TryUnloadGame), System.Type.EmptyTypes)!;

    [PatchPrefix]
    internal static void Prefix() => CoreClrRegion.End();
}
