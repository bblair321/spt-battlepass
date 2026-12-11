using System.Reflection;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.Interactive;
using SPT.Reflection.Patching;
using SptBattlePass.Client.Services;

namespace SptBattlePass.Client.Patches;

public sealed class ExtractStartPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(EndByExitTrigerScenario).GetMethod(
            "StartExtraction",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    }

    [PatchPostfix]
    private static void PatchPostfix(ExfiltrationPoint trigger, Player player)
    {
        if (!FikaCompat.ShouldRunClient || player == null || !player.IsYourPlayer)
        {
            return;
        }

        string name = trigger?.Settings?.Name;
        if (!string.IsNullOrWhiteSpace(name))
        {
            RaidProgress.SetExtract(name);
        }
    }
}

public sealed class ExtractCancelPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(EndByExitTrigerScenario).GetMethod(
            "CancelExtraction",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    }

    [PatchPostfix]
    private static void PatchPostfix(ExfiltrationPoint trigger, Player player)
    {
        if (!FikaCompat.ShouldRunClient || player == null || !player.IsYourPlayer)
        {
            return;
        }

        string name = trigger?.Settings?.Name ?? "";
        if (name.Length == 0
            || string.Equals(RaidProgress.ExtractName, name, System.StringComparison.OrdinalIgnoreCase))
        {
            RaidProgress.SetExtract("");
        }
    }
}
