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

        // Walking out of the zone calls this with the point idle again.
        // A finished countdown also calls it as the raid tears down, and clearing
        // the name there made every survived extract look unnamed.
        string status = "";
        try
        {
            status = trigger?.Status.ToString() ?? "";
        }
        catch
        {
            status = "";
        }

        bool walkedAway = status.IndexOf("NotPresent", System.StringComparison.OrdinalIgnoreCase) >= 0
                          || status.IndexOf("Uncomplete", System.StringComparison.OrdinalIgnoreCase) >= 0;
        if (!walkedAway)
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
