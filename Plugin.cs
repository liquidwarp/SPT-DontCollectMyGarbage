using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using SPTushonka.Reflection.Patching;

namespace Liquidwarp.DontCollectMyGarbage;

[BepInPlugin(MyModInfo.MOD_GUID, MyModInfo.MOD_NAME, MyModInfo.MOD_VERSION)]
[BepInDependency("com.sptushonka.custom", MyModInfo.CLIENT_SPT_VERSION)]
public sealed class Plugin : BasePlugin
{
    public override void Load() => new PatchManager(this, autoPatch: true).EnablePatches();
}

internal sealed class RaidGcThresholdPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        typeof(InGameMemoryManagement).GetMethod(nameof(InGameMemoryManagement.EnterRaidMemoryMode), [typeof(bool)])!;

    [PatchPrefix]
    private static void Prefix()
    {
        var settings = InGameMemoryManagement.Settings;
        RemoveRamRequirement(ref settings);
        InGameMemoryManagement.Settings = settings;
    }

    internal static void RemoveRamRequirement(ref InGameMemoryManagement.MemoryManagementSettings settings) =>
        settings.GigabytesRequiredToDisableGCDuringRaid = 0;
}
