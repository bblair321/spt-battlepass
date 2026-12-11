using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Services.Commerce;
using SptBattlePass.Server.Models;

namespace SptBattlePass.Server.Services;

[Injectable(InjectionType.Singleton)]
public class ShopDelivery(
    ISptLogger<ShopDelivery> logger,
    ItemHelper itemHelper,
    PresetHelper presetHelper,
    MailSendService mailSendService,
    DialogueHelper dialogueHelper)
{
    private const long MailStorageSeconds = 7 * 24 * 60 * 60;
    private const int GridWidth = 10;
    private const string SystemSenderId = "59e7125688a45068a6249071";

    /// <summary>
    /// Custom HTTP routes cannot push stash grid updates to the open inventory screen.
    /// System mail is the vanilla attach+notify path, so purchases are always mailed.
    /// </summary>
    public string Deliver(MongoId sessionId, BattlePassShopOffer offer)
    {
        return Deliver(sessionId, offer, $"Battle Pass exchange: {offer.Name}. Collect this from Messages.");
    }

    public string Deliver(MongoId sessionId, BattlePassShopOffer offer, string message)
    {
        List<Item> items = offer.Preset
            ? BuildPreset(offer.Tpl, offer.Count)
            : BuildItems(offer.Tpl, offer.Count);
        SendMail(sessionId, message, items);
        logger.Info($"[BattlePass] delivered '{offer.Name}' to mail for {sessionId} ({items.Count} stacks) preset={offer.Preset}");
        return "mail";
    }

    public bool DeliverMail(MongoId sessionId, string message, IReadOnlyList<(string Tpl, int Count, bool Preset)> contents)
    {
        var items = new List<Item>();
        foreach ((string tpl, int count, bool preset) in contents)
        {
            try
            {
                items.AddRange(preset ? BuildPreset(tpl, count) : BuildItems(tpl, count));
            }
            catch (Exception exception)
            {
                logger.Error($"[BattlePass] skipped crate tpl {tpl}: {exception.Message}");
            }
        }

        if (items.Count == 0)
        {
            return false;
        }

        SendMail(sessionId, message, items);
        logger.Info($"[BattlePass] mailed crate ({items.Count} stacks) to {sessionId}");
        return true;
    }

    private void SendMail(MongoId sessionId, string message, List<Item> items)
    {
        PlaceRoots(items, OccupiedCells(sessionId));
        mailSendService.SendSystemMessageToPlayer(sessionId, message, items, MailStorageSeconds, null);
    }

    /// <summary>
    /// The showcase draws every uncollected system attachment on one grid.
    /// Mail without a cell lands on top of everything else, so pending battle pass
    /// rewards get packed into the gaps the next time the server starts.
    /// </summary>
    public int ArrangePendingRewards(MongoId sessionId)
    {
        if (!TryGetSystemDialog(sessionId, out Dialogue? dialog) || dialog?.Messages == null)
        {
            return 0;
        }

        List<Item> pending = [];
        foreach (Message message in dialog.Messages)
        {
            if (message.RewardCollected == true || message.HasRewards != true || message.Items?.Data == null)
            {
                continue;
            }

            if (message.Text == null || !message.Text.Contains("Battle Pass"))
            {
                continue;
            }

            pending.AddRange(message.Items.Data);
        }

        int placed = PlaceRoots(pending, OccupiedCells(sessionId, pending));
        if (placed > 0)
        {
            logger.Info($"[BattlePass] arranged {placed} mailed rewards into the showcase grid for {sessionId}");
        }

        return placed;
    }

    private HashSet<(int X, int Y)> OccupiedCells(MongoId sessionId, IReadOnlyCollection<Item>? ignore = null)
    {
        var used = new HashSet<(int X, int Y)>();
        if (!TryGetSystemDialog(sessionId, out Dialogue? dialog) || dialog?.Messages == null)
        {
            return used;
        }

        var skip = ignore == null ? null : new HashSet<string>(ignore.Select(item => item.Id.ToString()));
        foreach (Message message in dialog.Messages)
        {
            if (message.RewardCollected == true || message.Items?.Data == null)
            {
                continue;
            }

            foreach (Item item in Roots(message.Items.Data))
            {
                if (skip != null && skip.Contains(item.Id.ToString()))
                {
                    continue;
                }

                ItemLocation? cell = item.GetParsedLocation();
                if (cell?.X is not int x || cell.Y is not int y)
                {
                    continue;
                }

                (int width, int height) = SizeOf(item, message.Items.Data);
                Mark(used, x, y, width, height);
            }
        }

        return used;
    }

    private int PlaceRoots(List<Item> items, HashSet<(int X, int Y)> used)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        List<Item> roots = Roots(items)
            .Where(item => item.GetParsedLocation()?.X is null)
            .OrderByDescending(item =>
            {
                (int width, int height) = SizeOf(item, items);
                return width * height;
            })
            .ToList();

        int placed = 0;
        foreach (Item root in roots)
        {
            (int width, int height) = SizeOf(root, items);
            (int x, int y) = FindSpot(used, width, height);
            Mark(used, x, y, width, height);
            // Slot "hideout" keeps SendSystemMessageToPlayer from wiping the cell.
            // The mail service then rewrites the slot to "main" and leaves the coordinates.
            root.SlotId = string.IsNullOrEmpty(root.SlotId) ? "hideout" : root.SlotId;
            root.Location = new ItemLocation
            {
                X = x,
                Y = y,
                R = ItemRotation.Horizontal,
                IsSearched = true
            };
            placed++;
        }

        return placed;
    }

    private bool TryGetSystemDialog(MongoId sessionId, out Dialogue? dialog)
    {
        dialog = null;
        try
        {
            var dialogs = dialogueHelper.GetDialogsForProfile(sessionId);
            return dialogs != null && dialogs.TryGetValue(SystemSenderId, out dialog);
        }
        catch (Exception exception)
        {
            logger.Error($"[BattlePass] could not read system mail for {sessionId}: {exception.Message}");
            return false;
        }
    }

    private static List<Item> Roots(IEnumerable<Item> items)
    {
        var ids = new HashSet<string>(items.Select(item => item.Id.ToString()));
        return items
            .Where(item => string.IsNullOrEmpty(item.ParentId) || !ids.Contains(item.ParentId) || item.SlotId == "main")
            .GroupBy(item => item.Id.ToString())
            .Select(group => group.First())
            .ToList();
    }

    private (int Width, int Height) SizeOf(Item root, IEnumerable<Item> family)
    {
        var size = itemHelper.GetItemSize(family.ToList(), root.Id);
        int width = Math.Max(1, size?.Width ?? 1);
        int height = Math.Max(1, size?.Height ?? 1);
        return (width, height);
    }

    private static (int X, int Y) FindSpot(HashSet<(int X, int Y)> used, int width, int height)
    {
        int span = Math.Max(1, width);
        int tall = Math.Max(1, height);
        int limit = Math.Max(1, GridWidth - span + 1);
        if (span > GridWidth)
        {
            limit = 1;
            span = GridWidth;
        }

        for (int y = 0; y < 80; y++)
        {
            for (int x = 0; x < limit; x++)
            {
                if (Free(used, x, y, span, tall))
                {
                    return (x, y);
                }
            }
        }

        return (0, 0);
    }

    private static bool Free(HashSet<(int X, int Y)> used, int x, int y, int width, int height)
    {
        for (int dy = 0; dy < height; dy++)
        {
            for (int dx = 0; dx < width; dx++)
            {
                if (used.Contains((x + dx, y + dy)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static void Mark(HashSet<(int X, int Y)> used, int x, int y, int width, int height)
    {
        for (int dy = 0; dy < height; dy++)
        {
            for (int dx = 0; dx < width; dx++)
            {
                used.Add((x + dx, y + dy));
            }
        }
    }

    private List<Item> BuildPreset(string tpl, int count)
    {
        var tplId = new MongoId(tpl);
        var preset = presetHelper.GetDefaultPreset(tplId);
        if (preset?.Items == null || preset.Items.Count == 0)
        {
            throw new InvalidOperationException($"No default preset for tpl {tpl}");
        }

        int copies = Math.Max(1, count);
        var items = new List<Item>();
        for (int i = 0; i < copies; i++)
        {
            List<Item> clone = preset.Items.ReplaceIDs().ToList();
            clone.RemapRootItemId();
            foreach (Item item in clone)
            {
                item.AddUpd();
                if (item.Upd != null)
                {
                    item.Upd.SpawnedInSession = false;
                }
            }

            items.AddRange(clone);
        }

        return items;
    }

    private List<Item> BuildItems(string tpl, int count)
    {
        var tplId = new MongoId(tpl);
        KeyValuePair<bool, TemplateItem?> dbItem = itemHelper.GetItem(tplId);
        if (!dbItem.Key || dbItem.Value == null)
        {
            throw new InvalidOperationException($"Unknown item tpl {tpl}");
        }

        int amount = Math.Max(1, count);
        if (itemHelper.IsItemTplStackable(tplId) == true)
        {
            return itemHelper.SplitStackIntoSeparateItems(CreateItem(tplId, dbItem.Value, amount))
                .SelectMany(bundle => bundle)
                .ToList();
        }

        var items = new List<Item>(amount);
        for (int i = 0; i < amount; i++)
        {
            items.Add(CreateItem(tplId, dbItem.Value, 1));
        }

        return items;
    }

    private Item CreateItem(MongoId tpl, TemplateItem template, int stack)
    {
        Upd upd = itemHelper.GenerateUpdForItem(template);
        upd.StackObjectsCount = stack;
        upd.SpawnedInSession = false;
        return new Item
        {
            Id = new MongoId(),
            Template = tpl,
            Upd = upd
        };
    }
}
