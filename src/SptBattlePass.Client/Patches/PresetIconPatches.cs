using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using SPT.Reflection.Patching;
using SptBattlePass.Client.Services;
using UnityEngine;

namespace SptBattlePass.Client.Patches;

public sealed class PresetIconModelPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(ObjectsFactory)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == nameof(ObjectsFactory.CreateCleanLootPrefabAsync));
    }

    [PatchPostfix]
    private static void PatchPostfix(Item item, ref Task<GameObject> __result)
    {
        if (!BattlePassItemIcons.CaptureBuiltWeapon || __result == null)
        {
            return;
        }

        __result = BattlePassItemIcons.HideBakedIcon(__result, item);
    }
}

public sealed class PresetIconRestorePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(ItemViewFactory)
            .GetMethods(BindingFlags.Static | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == nameof(ItemViewFactory.GetItemSpriteAsync));
    }

    [PatchPostfix]
    private static void PatchPostfix(ref Task<Sprite> __result)
    {
        if (!BattlePassItemIcons.ClaimNextRender || __result == null)
        {
            return;
        }

        BattlePassItemIcons.ClaimNextRender = false;
        __result = BattlePassItemIcons.FinishBuiltIcon(__result);
    }
}
