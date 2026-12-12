using System;
using System.Collections.Generic;
using SptBattlePass.Client.Models;

namespace SptBattlePass.Client.Services;

internal static class DebugRaid
{
    public static bool TryBuild(BattlePassStatusDto status, out RaidResultDto raid, out string notice)
    {
        raid = null;
        BattlePassChallengeDto challenge = FirstSimulatable(status);
        if (challenge == null)
        {
            notice = "No raid task is open. Turn-ins and account tasks still need the real action.";
            return false;
        }

        raid = Build(challenge);
        notice = challenge.Name;
        return true;
    }

    private static BattlePassChallengeDto FirstSimulatable(BattlePassStatusDto status)
    {
        if (status?.Challenges == null)
        {
            return null;
        }

        return Pick(status.Challenges.Daily)
               ?? Pick(status.Challenges.Weekly)
               ?? Pick(status.Challenges.Monthly);
    }

    private static BattlePassChallengeDto Pick(List<BattlePassChallengeDto> challenges)
    {
        if (challenges == null)
        {
            return null;
        }

        BattlePassChallengeDto best = null;
        int bestRemaining = int.MaxValue;
        foreach (BattlePassChallengeDto challenge in challenges)
        {
            if (challenge == null || challenge.Completed || !CanSimulate(challenge.Type))
            {
                continue;
            }

            int remaining = Math.Max(1, challenge.Target - Math.Max(0, challenge.Progress));
            if (remaining < bestRemaining)
            {
                best = challenge;
                bestRemaining = remaining;
            }
        }

        return best;
    }

    private static bool CanSimulate(string type)
    {
        switch (type)
        {
            case "HandOver":
            case "HideoutUpgrade":
            case "QuestComplete":
            case "TraderSold":
                return false;
            default:
                return !string.IsNullOrEmpty(type);
        }
    }

    private static RaidResultDto Build(BattlePassChallengeDto challenge)
    {
        int need = Math.Max(1, challenge.Target - Math.Max(0, challenge.Progress));
        bool night = string.Equals(challenge.TimeOfDay, "night", StringComparison.OrdinalIgnoreCase);
        bool day = string.Equals(challenge.TimeOfDay, "day", StringComparison.OrdinalIgnoreCase);
        var raid = new RaidResultDto
        {
            RaidId = "debug-" + Guid.NewGuid().ToString("N"),
            Survived = true,
            Location = string.IsNullOrWhiteSpace(challenge.Map) ? "Woods" : challenge.Map,
            IsScavRaid = challenge.Type == "SurviveScav",
            IsNight = night || (!day && challenge.Type == "SurviveNight"),
            Extract = string.IsNullOrWhiteSpace(challenge.Extract) ? "Debug" : challenge.Extract,
            WeaponKills = new Dictionary<string, int>(),
            WeaponScavKills = new Dictionary<string, int>(),
            WeaponPmcKills = new Dictionary<string, int>(),
            WeaponHeadshots = new Dictionary<string, int>(),
            FirItems = new Dictionary<string, int>(),
            BossKillsNamed = new Dictionary<string, int>()
        };

        switch (challenge.Type)
        {
            case "KillScavs":
            case "KillScavsMap":
                raid.ScavKills = need;
                break;
            case "KillPmcs":
            case "KillPmcsMap":
                raid.PmcKills = need;
                break;
            case "KillBosses":
                raid.BossKills = need;
                break;
            case "KillBoss":
                raid.BossKills = need;
                if (!string.IsNullOrWhiteSpace(challenge.Boss))
                {
                    raid.BossKillsNamed[challenge.Boss] = need;
                }

                break;
            case "KillRaiders":
                raid.RaiderKills = need;
                break;
            case "KillRogues":
                raid.RogueKills = need;
                break;
            case "KillCultists":
                raid.CultistKills = need;
                break;
            case "Headshots":
            case "HeadshotsMap":
                raid.Headshots = need;
                break;
            case "HeadshotPmcs":
                raid.PmcKills = need;
                raid.Headshots = need;
                raid.PmcHeadshots = need;
                break;
            case "KillMelee":
                raid.MeleeKills = need;
                break;
            case "KillGrenade":
                raid.GrenadeKills = need;
                break;
            case "KillWeapon":
                AddWeapon(raid.WeaponKills, challenge.Weapon, need);
                break;
            case "KillScavsWeapon":
                raid.ScavKills = need;
                AddWeapon(raid.WeaponScavKills, challenge.Weapon, need);
                break;
            case "KillPmcsWeapon":
                raid.PmcKills = need;
                AddWeapon(raid.WeaponPmcKills, challenge.Weapon, need);
                break;
            case "HeadshotWeapon":
                raid.Headshots = need;
                AddWeapon(raid.WeaponHeadshots, challenge.Weapon, need);
                break;
            case "FindInRaid":
                if (!string.IsNullOrWhiteSpace(challenge.Tpl))
                {
                    raid.FirItems[challenge.Tpl] = need;
                }

                break;
            case "FindInRaidCategory":
                if (!string.IsNullOrWhiteSpace(challenge.Parent))
                {
                    raid.FirItems[CategoryTpl(challenge.Parent)] = need;
                }

                break;
        }

        return raid;
    }

    private static string CategoryTpl(string parent)
    {
        switch ((parent ?? "").Trim().ToLowerInvariant())
        {
            case "meds":
                return "543be5664bdc2dd4348b4569";
            case "medkit":
            case "medikit":
                return "5448f39d4bdc2d0a728b4568";
            case "drugs":
                return "5448f3a14bdc2d27728b4569";
            case "barter":
                return "5448eb774bdc2d0a728b4567";
            case "electronics":
                return "57864a66245977548f04a81f";
            case "building":
                return "57864ada245977548638de91";
            case "info":
                return "5448ecbe4bdc2d60728b4568";
            default:
                return parent;
        }
    }

    private static void AddWeapon(Dictionary<string, int> counts, string weapon, int need)
    {
        if (!string.IsNullOrWhiteSpace(weapon))
        {
            counts[weapon] = need;
        }
    }
}
