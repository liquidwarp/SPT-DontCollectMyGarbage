using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using SPTushonka.Reflection.Patching;

namespace Liquidwarp.DontCollectMyGarbage;

[BepInPlugin(MyModInfo.MOD_GUID, MyModInfo.MOD_NAME, MyModInfo.MOD_VERSION)]
[BepInDependency("com.sptushonka.custom", MyModInfo.CLIENT_SPT_VERSION)]
public sealed class Plugin : BasePlugin
{
    internal static ConfigEntry<bool> DisableUnityGC = null!;

    public override void Load()
    {
        DisableUnityGC = Config.Bind("General", "Disable Unity GC during raids", true,
            "Applies at the start of the next raid.");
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
