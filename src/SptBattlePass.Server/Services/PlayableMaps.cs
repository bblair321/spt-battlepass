using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SptBattlePass.Server.Services;

internal static class PlayableMaps
{
    public static bool HasLocations(LocationTable? table)
    {
        return table?.GetDictionary()?.Count > 0;
    }

    public static bool IsPlayable(LocationTable? table, string? map)
    {
        if (string.IsNullOrWhiteSpace(map))
        {
            return true;
        }

        var locations = table?.GetDictionary();
        if (locations == null || locations.Count == 0)
        {
            return true;
        }

        string want = Normalize(map);
        foreach (var pair in locations)
        {
            LocationBase? basis = pair.Value?.Base;
            if (!IsRaidLocation(basis))
            {
                continue;
            }

            if (Normalize(pair.Key) == want || Normalize(basis!.Id) == want)
            {
                return true;
            }
        }

        return false;
    }

    public static List<string> Unavailable(LocationTable? table, IEnumerable<string?> maps)
    {
        var found = new List<string>();
        if (!HasLocations(table))
        {
            return found;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? map in maps)
        {
            if (string.IsNullOrWhiteSpace(map) || !seen.Add(Normalize(map)))
            {
                continue;
            }

            if (!IsPlayable(table, map))
            {
                found.Add(map.Trim());
            }
        }

        return found;
    }

    private static bool IsRaidLocation(LocationBase? basis)
    {
        return basis != null
               && basis.Enabled
               && !string.IsNullOrWhiteSpace(basis.Scene?.Path);
    }

    private static string Normalize(string? location)
    {
        string value = (location ?? "").Trim().ToLowerInvariant();
        if (value.StartsWith("factory4", StringComparison.Ordinal))
        {
            return "factory4";
        }

        if (value.StartsWith("sandbox", StringComparison.Ordinal))
        {
            return "sandbox";
        }

        return value;
    }
}
