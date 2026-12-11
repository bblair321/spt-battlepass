using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace SptBattlePass.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class WheelPool(ISptLogger<WheelPool> logger, ItemHelper itemHelper, PresetHelper presetHelper)
{
    private const int RareHandbookPrice = 100_000;
    private const string Ammo = "5485a8684bdc2da71d8b4567";
    private const string AmmoBox = "543be5cb4bdc2deb348b4568";
    private const string Meds = "543be5664bdc2dd4348b4569";
    private const string Food = "543be6674bdc2df1348b4569";
    private const string Key = "543be5e94bdc2df1348b4568";
    private const string Weapon = "5422acb9af1c889c16000029";
    private const string ThrowWeap = "543be6564bdc2df4348b4568";
    private const string Armor = "5448e54d4bdc2dcc718b4568";
    private const string Armored = "57bef4c42459772e8d35a53b";
    private const string Vest = "5448e5284bdc2dcb718b4567";
    private const string Headwear = "5a341c4086f77401f2541505";
    private const string Headphones = "5645bcb74bdc2ded0b8b4578";
    private const string Backpack = "5448e53e4bdc2d60728b4567";
    private const string SimpleContainer = "5795f317245977243854e041";
    private const string LockableContainer = "5671435f4bdc2d96058b4569";
    private const string Building = "57864ada245977548638de91";
    private const string Barter = "5448eb774bdc2d0a728b4567";
    private const string Info = "5448ecbe4bdc2d60728b4568";
    private const string Money = "543be5dd4bdc2deb348b4569";
    private const string Mod = "5448fe124bdc2da5018b4567";
    private const string Secure = "5448bf274bdc2dfc2f8b456a";
    private const string RandomLoot = "62f109593b54472778797866";

    private static readonly string[] Order =
    [
        "ammo", "medical", "provisions", "hideout", "barter", "weapons", "armor", "keys", "cases", "rare"
    ];

    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ammo"] = "AMMO",
        ["medical"] = "MEDICAL",
        ["provisions"] = "PROVISIONS",
        ["hideout"] = "HIDEOUT",
        ["barter"] = "BARTER",
        ["weapons"] = "WEAPONS",
        ["armor"] = "ARMOR",
        ["keys"] = "KEYS",
        ["cases"] = "CASES",
        ["rare"] = "RARE"
    };

    private static readonly Dictionary<string, int[]> Weights = new(StringComparer.OrdinalIgnoreCase)
    {
        ["early-wipe"] = [18, 16, 12, 14, 14, 8, 6, 6, 4, 2],
        ["mid-wipe"] = [14, 12, 8, 10, 12, 14, 10, 10, 6, 4],
        ["late-wipe"] = [10, 10, 6, 6, 10, 18, 14, 10, 8, 8]
    };

    private readonly object _gate = new();
    private Dictionary<string, List<WheelEntry>>? _pools;
    private bool _logged;

    public IReadOnlyList<WheelWedge> Wedges(string? themeId)
    {
        Dictionary<string, List<WheelEntry>> pools = Pools();
        int[] weights = WeightsFor(themeId);
        var wedges = new List<WheelWedge>();
        for (int i = 0; i < Order.Length; i++)
        {
            string id = Order[i];
            if (!pools.TryGetValue(id, out List<WheelEntry>? entries) || entries.Count == 0 || weights[i] <= 0)
            {
                continue;
            }

            wedges.Add(new WheelWedge
            {
                Id = id,
                Label = Labels[id],
                Weight = weights[i]
            });
        }

        return wedges;
    }

    public WheelPrize? Spin(string? themeId)
    {
        IReadOnlyList<WheelWedge> wedges = Wedges(themeId);
        int total = 0;
        foreach (WheelWedge wedge in wedges)
        {
            total += wedge.Weight;
        }

        if (total <= 0)
        {
            return null;
        }

        Dictionary<string, List<WheelEntry>> pools = Pools();
        int roll = Random.Shared.Next(total);
        int cursor = 0;
        int index = 0;
        for (int i = 0; i < wedges.Count; i++)
        {
            cursor += wedges[i].Weight;
            if (roll < cursor)
            {
                index = i;
                break;
            }
        }

        WheelWedge picked = wedges[index];
        List<WheelEntry> entries = pools[picked.Id];
        WheelEntry entry = entries[Random.Shared.Next(entries.Count)];
        return new WheelPrize
        {
            Category = picked.Id,
            Label = picked.Label,
            WedgeIndex = index,
            Name = entry.Name,
            Tpl = entry.Tpl,
            Count = entry.Count,
            Preset = entry.Preset
        };
    }

    private Dictionary<string, List<WheelEntry>> Pools()
    {
        if (_pools != null)
        {
            return _pools;
        }

        lock (_gate)
        {
            if (_pools != null)
            {
                return _pools;
            }

            Dictionary<string, List<WheelEntry>>? built = Build();
            if (built == null)
            {
                return EmptyPools();
            }

            _pools = built;
            return _pools;
        }
    }

    private Dictionary<string, List<WheelEntry>>? Build()
    {
        var pools = new Dictionary<string, List<WheelEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in Order)
        {
            pools[id] = [];
        }

        List<TemplateItem>? items;
        try
        {
            items = itemHelper.GetItemsClone();
        }
        catch (Exception exception)
        {
            logger.Error($"[BattlePass] wheel item table unavailable: {exception.Message}");
            return null;
        }

        if (items == null || items.Count == 0)
        {
            return null;
        }

        var parentOf = new Dictionary<string, string>(items.Count, StringComparer.OrdinalIgnoreCase);
        foreach (TemplateItem? template in items)
        {
            if (template == null)
            {
                continue;
            }

            string id = template.Id.ToString();
            string parent = template.Parent.ToString();
            if (id.Length == 24)
            {
                parentOf[id] = parent;
            }
        }

        foreach (TemplateItem? template in items)
        {
            if (template == null || !string.Equals(template.Type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            TemplateItemProperties? props = template.Properties;
            if (props == null || props.QuestItem == true || props.DogTagQualities == true)
            {
                continue;
            }

            int width = props.Width ?? 0;
            int height = props.Height ?? 0;
            if (width < 1 || height < 1 || width > 8 || height > 8)
            {
                continue;
            }

            string tpl = template.Id.ToString();
            if (tpl.Length != 24)
            {
                continue;
            }

            string technical = template.Name ?? "";
            if (technical.Contains("quest", StringComparison.OrdinalIgnoreCase)
                || technical.Contains("dogtag", StringComparison.OrdinalIgnoreCase)
                || technical.Contains("secured", StringComparison.OrdinalIgnoreCase)
                || technical.Contains("crate", StringComparison.OrdinalIgnoreCase)
                || technical.Contains("drops", StringComparison.OrdinalIgnoreCase)
                || technical.Contains("arena_", StringComparison.OrdinalIgnoreCase)
                || technical.Contains("_closed", StringComparison.OrdinalIgnoreCase)
                || technical.Contains("rand_loot", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Classified? classified = Classify(tpl, parentOf);
            if (classified == null)
            {
                continue;
            }

            bool preset = false;
            if (classified.Value.NeedsPreset)
            {
                try
                {
                    var built = presetHelper.GetDefaultPreset(template.Id);
                    preset = built?.Items != null && built.Items.Count > 0;
                }
                catch
                {
                    preset = false;
                }

                if (!preset)
                {
                    continue;
                }
            }

            string name;
            try
            {
                name = itemHelper.GetItemName(template.Id);
            }
            catch
            {
                name = technical;
            }

            if (string.IsNullOrWhiteSpace(name) || name.Contains("dogtag", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var entry = new WheelEntry
            {
                Name = name,
                Tpl = tpl,
                Count = CountFor(classified.Value.Category, classified.Value.AmmoBox, classified.Value.Throwable, props.StackMaxSize ?? 1),
                Preset = preset,
                Price = PriceOf(template.Id)
            };

            string category = classified.Value.Category;
            if (category == "barter" && entry.Price >= RareHandbookPrice)
            {
                category = "rare";
            }

            pools[category].Add(entry);
        }

        if (!_logged && pools.Values.Any(list => list.Count > 0))
        {
            _logged = true;
            string counts = string.Join(", ", Order.Select(id => $"{id}={pools[id].Count}"));
            logger.Info($"[BattlePass] wheel pool {counts}");
        }

        return pools;
    }

    private double PriceOf(MongoId tpl)
    {
        try
        {
            return itemHelper.GetStaticItemPrice(tpl);
        }
        catch
        {
            return 0;
        }
    }

    private static Classified? Classify(string tpl, Dictionary<string, string> parentOf)
    {
        if (!parentOf.TryGetValue(tpl, out string? current))
        {
            return null;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 14 && !string.IsNullOrWhiteSpace(current) && current != "0" && seen.Add(current); i++)
        {
            if (current.Equals(Money, StringComparison.OrdinalIgnoreCase)
                || current.Equals(Mod, StringComparison.OrdinalIgnoreCase)
                || current.Equals(Secure, StringComparison.OrdinalIgnoreCase)
                || current.Equals(RandomLoot, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (current.Equals(ThrowWeap, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("weapons", false, false, true);
            }

            if (current.Equals(Weapon, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("weapons", true, false, false);
            }

            if (current.Equals(AmmoBox, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("ammo", false, true, false);
            }

            if (current.Equals(Ammo, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("ammo", false, false, false);
            }

            if (current.Equals(Meds, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("medical", false, false, false);
            }

            if (current.Equals(Food, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("provisions", false, false, false);
            }

            if (current.Equals(Key, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("keys", false, false, false);
            }

            if (current.Equals(Armor, StringComparison.OrdinalIgnoreCase)
                || current.Equals(Armored, StringComparison.OrdinalIgnoreCase)
                || current.Equals(Vest, StringComparison.OrdinalIgnoreCase)
                || current.Equals(Headwear, StringComparison.OrdinalIgnoreCase)
                || current.Equals(Headphones, StringComparison.OrdinalIgnoreCase)
                || current.Equals(Backpack, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("armor", false, false, false);
            }

            if (current.Equals(SimpleContainer, StringComparison.OrdinalIgnoreCase)
                || current.Equals(LockableContainer, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("cases", false, false, false);
            }

            if (current.Equals(Building, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("hideout", false, false, false);
            }

            if (current.Equals(Barter, StringComparison.OrdinalIgnoreCase)
                || current.Equals(Info, StringComparison.OrdinalIgnoreCase))
            {
                return new Classified("barter", false, false, false);
            }

            if (!parentOf.TryGetValue(current, out current!))
            {
                break;
            }
        }

        return null;
    }

    private static int CountFor(string category, bool ammoBox, bool throwable, int stack)
    {
        stack = Math.Max(1, stack);
        if (category == "ammo")
        {
            return ammoBox ? 1 : Math.Min(stack, 60);
        }

        if (category == "medical")
        {
            return stack > 1 ? Math.Min(stack, 3) : 1;
        }

        if (category == "provisions")
        {
            return stack > 1 ? Math.Min(stack, 3) : 2;
        }

        if (category is "hideout" or "barter")
        {
            return stack > 1 ? Math.Min(stack, 5) : 1;
        }

        if (throwable)
        {
            return stack > 1 ? Math.Min(stack, 3) : 1;
        }

        return 1;
    }

    private static Dictionary<string, List<WheelEntry>> EmptyPools()
    {
        return new Dictionary<string, List<WheelEntry>>(StringComparer.OrdinalIgnoreCase);
    }

    private static int[] WeightsFor(string? themeId)
    {
        if (!string.IsNullOrWhiteSpace(themeId) && Weights.TryGetValue(themeId, out int[]? weights))
        {
            return weights;
        }

        return Weights["mid-wipe"];
    }

    private readonly record struct Classified(string Category, bool NeedsPreset, bool AmmoBox, bool Throwable);

    private sealed class WheelEntry
    {
        public string Name { get; init; } = "";
        public string Tpl { get; init; } = "";
        public int Count { get; init; } = 1;
        public bool Preset { get; init; }
        public double Price { get; init; }
    }
}

public sealed class WheelWedge
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public int Weight { get; init; }
}

public sealed class WheelPrize
{
    public string Category { get; init; } = "";
    public string Label { get; init; } = "";
    public int WedgeIndex { get; init; }
    public string Name { get; init; } = "";
    public string Tpl { get; init; } = "";
    public int Count { get; init; } = 1;
    public bool Preset { get; init; }
}
