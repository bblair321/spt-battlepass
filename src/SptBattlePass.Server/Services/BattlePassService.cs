using System.Collections.Concurrent;
using System.Threading;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Modding;
using SptBattlePass.Server.Models;

namespace SptBattlePass.Server.Services;

[Injectable(InjectionType.Singleton)]
public class BattlePassService(
    ISptLogger<BattlePassService> logger,
    ProfileDataService profileDataService,
    ChallengeCatalog catalog,
    ShopDelivery shopDelivery,
    WheelPool wheel,
    SaveServer saveServer,
    ProfileHelper profileHelper,
    SPTarkov.Server.Core.Helpers.Items.ItemHelper itemHelper,
    LocationTable locationTable)
{
    public const string ProfileModKey = "com.bblai.battlepass";
    private const int MaxTrackedRaidIds = 24;
    private const string RoubleTpl = "5449016a4bdc2d6f028b456f";
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _profileLocks = new();

    public Task<BattlePassStatus> GetStatusAsync(MongoId sessionId) =>
        WriteLocked(sessionId, () => LoadStatusAsync(sessionId));

    private async Task<BattlePassStatus> LoadStatusAsync(MongoId sessionId)
    {
        var state = await LoadAsync(sessionId);
        RolloverResult rollover = ApplyRollovers(state, sessionId);
        int freeBefore = state.TrackFreeClaimed;
        int premiumBefore = state.TrackPremiumClaimed;
        int cachesBefore = state.TrackCachesClaimed;
        int ticketsBefore = state.Tickets;
        bool mailed = GrantTrackRewards(sessionId, state) || GrantOverflowCaches(sessionId, state);
        bool progressChanged = rollover.Changed
            || mailed
            || state.TrackFreeClaimed != freeBefore
            || state.TrackPremiumClaimed != premiumBefore
            || state.TrackCachesClaimed != cachesBefore
            || state.Tickets != ticketsBefore;
        if (progressChanged)
        {
            await SaveAsync(sessionId, state);
        }

        if (rollover.MailedCrate || mailed)
        {
            await saveServer.SaveProfileAsync(sessionId);
            logger.Info($"[BattlePass] status catch-up mailed rewards session={sessionId} levelClaimed={state.TrackFreeClaimed}/{state.TrackPremiumClaimed} caches={state.TrackCachesClaimed} tickets={state.Tickets}");
        }

        return ToStatus(state);
    }

    public Task<RaidEndResult> ApplyRaidAsync(MongoId sessionId, RaidEndRequest raid) =>
        WriteLocked(sessionId, () => ApplyRaidCore(sessionId, raid));

    private async Task<RaidEndResult> ApplyRaidCore(MongoId sessionId, RaidEndRequest raid)
    {
        var state = await LoadAsync(sessionId);
        RolloverResult raidRollover = ApplyRollovers(state, sessionId);
        if (raidRollover.Changed)
        {
            await SaveAsync(sessionId, state);
        }

        if (raidRollover.MailedCrate)
        {
            await saveServer.SaveProfileAsync(sessionId);
        }

        string raidId = string.IsNullOrWhiteSpace(raid.RaidId)
            ? $"anon:{raid.Location}:{raid.IsScavRaid}:{raid.Survived}:{raid.ScavKills}:{raid.PmcKills}:{raid.BossKills}:{raid.RaiderKills}:{raid.RogueKills}:{raid.CultistKills}:{raid.Headshots}:{raid.PmcHeadshots}"
            : raid.RaidId;

        if (state.ProcessedRaidIds.Contains(raidId))
        {
            logger.Info($"[BattlePass] raid {raidId} already applied for {sessionId}");
            return ToRaidEndResult(state, duplicate: true);
        }

        var tally = new RaidTally
        {
            Scavs = Clamp(raid.ScavKills),
            Pmcs = Clamp(raid.PmcKills),
            Bosses = Clamp(raid.BossKills),
            Raiders = Clamp(raid.RaiderKills),
            Rogues = Clamp(raid.RogueKills),
            Cultists = Clamp(raid.CultistKills),
            Headshots = Clamp(raid.Headshots),
            PmcHeadshots = Clamp(raid.PmcHeadshots),
            Melee = Clamp(raid.MeleeKills),
            Grenades = Clamp(raid.GrenadeKills),
            Survived = raid.Survived,
            IsScavRaid = raid.IsScavRaid,
            IsNight = raid.IsNight,
            Location = raid.Location ?? "",
            WeaponKills = ClampDict(raid.WeaponKills),
            WeaponScavKills = ClampDict(raid.WeaponScavKills),
            WeaponPmcKills = ClampDict(raid.WeaponPmcKills),
            WeaponHeadshots = ClampDict(raid.WeaponHeadshots),
            FirItems = ClampDict(raid.FirItems),
            Extract = raid.Extract ?? "",
            BossesNamed = ClampDict(raid.BossKillsNamed)
        };

        Dictionary<string, ChallengeSnap> before = SnapshotChallenges(state);
        bool monthlyBonusAlreadyClaimed = state.MonthlyBonusClaimed;
        int ticketsBefore = state.Tickets;

        ApplyToBucket(state.Challenges.Daily, tally);
        ApplyToBucket(state.Challenges.Weekly, tally);
        ApplyToBucket(state.Challenges.Monthly, tally);
        ClaimReadyRewards(state);
        TryGrantMonthlyBonus(state);
        bool trackMailed = GrantTrackRewards(sessionId, state) || GrantOverflowCaches(sessionId, state);

        state.ProcessedRaidIds.Add(raidId);
        if (state.ProcessedRaidIds.Count > MaxTrackedRaidIds)
        {
            state.ProcessedRaidIds.RemoveRange(0, state.ProcessedRaidIds.Count - MaxTrackedRaidIds);
        }

        await SaveAsync(sessionId, state);
        if (trackMailed)
        {
            await saveServer.SaveProfileAsync(sessionId);
        }

        RaidEndResult result = ToRaidEndResult(
            state,
            duplicate: false,
            before,
            ticketsBefore,
            monthlyBonusAlreadyClaimed);
        if (result.XpEarned > 0)
        {
            try
            {
                profileHelper.AddExperienceToPmc(sessionId, result.XpEarned);
                await saveServer.SaveProfileAsync(sessionId);
                AddXp(state, result.XpEarned);
                await SaveAsync(sessionId, state);
                result.Status = ToStatus(state);
            }
            catch (Exception exception)
            {
                logger.Error($"[BattlePass] XP grant failed: {exception.Message}");
                result.XpEarned = 0;
                result.MonthlyBonusXp = 0;
                foreach (RaidChallengeUpdate update in result.Updates)
                {
                    update.XpEarned = 0;
                }
            }
        }

            logger.Info($"[BattlePass] raid applied session={sessionId} survived={tally.Survived} scavRaid={tally.IsScavRaid} night={tally.IsNight} loc={tally.Location} scav={tally.Scavs} pmc={tally.Pmcs} boss={tally.Bosses} raider={tally.Raiders} rogue={tally.Rogues} cultist={tally.Cultists} hs={tally.Headshots} pmcHs={tally.PmcHeadshots} melee={tally.Melee} nade={tally.Grenades} tickets={state.Tickets} xp={result.XpEarned}");
        return result;
    }

    public Task<BuyResult> BuyAsync(MongoId sessionId, string offerId, int requestedCount = 1) =>
        WriteLocked(sessionId, () => BuyCore(sessionId, offerId, requestedCount));

    private async Task<BuyResult> BuyCore(MongoId sessionId, string offerId, int requestedCount = 1)
    {
        var state = await LoadAsync(sessionId);
        RolloverResult buyRollover = ApplyRollovers(state, sessionId);
        if (buyRollover.Changed)
        {
            await SaveAsync(sessionId, state);
        }

        if (buyRollover.MailedCrate)
        {
            await saveServer.SaveProfileAsync(sessionId);
        }

        BattlePassShopOffer? offer = state.Shop.FirstOrDefault(item => item.Id == offerId);
        if (offer == null || string.IsNullOrWhiteSpace(offer.Tpl))
        {
            return Fail("unknown_offer", state);
        }

        if (offer.StockRemaining is <= 0)
        {
            return Fail("out_of_stock", state);
        }

        int quantity = Math.Clamp(requestedCount, 1, 10);
        if (offer.StockRemaining != null)
        {
            quantity = Math.Min(quantity, Math.Max(0, offer.StockRemaining.Value));
        }

        if (offer.Price > 0)
        {
            quantity = Math.Min(quantity, state.Tickets / offer.Price);
        }

        if (quantity < 1)
        {
            return Fail(offer.StockRemaining is <= 0 ? "out_of_stock" : "insufficient_tickets", state);
        }

        int totalPrice = offer.Price * quantity;
        var bundled = CloneOffer(offer);
        bundled.Count = Math.Max(1, offer.Count) * quantity;

        string delivery;
        try
        {
            delivery = shopDelivery.Deliver(sessionId, bundled);
        }
        catch (Exception exception)
        {
            logger.Error($"[BattlePass] buy failed for {offerId}: {exception.Message}");
            return Fail("invalid_item", state);
        }

        state.Tickets -= totalPrice;
        AddSpent(state, totalPrice);
        if (offer.StockRemaining != null)
        {
            offer.StockRemaining -= quantity;
        }

        await SaveAsync(sessionId, state);
        await saveServer.SaveProfileAsync(sessionId);
        logger.Info($"[BattlePass] bought {quantity}x {offerId} via {delivery} session={sessionId} tickets={state.Tickets}");
        return new BuyResult
        {
            Ok = true,
            Delivery = delivery,
            OfferName = offer.Name,
            Quantity = quantity,
            Status = ToStatus(state)
        };
    }

    public Task<SpinResult> SpinAsync(MongoId sessionId) =>
        WriteLocked(sessionId, () => SpinCore(sessionId));

    private async Task<SpinResult> SpinCore(MongoId sessionId)
    {
        var state = await LoadAsync(sessionId);
        RolloverResult rollover = ApplyRollovers(state, sessionId);
        if (rollover.Changed)
        {
            await SaveAsync(sessionId, state);
        }

        if (rollover.MailedCrate)
        {
            await saveServer.SaveProfileAsync(sessionId);
        }

        int cost = Math.Max(0, catalog.Config.SpinCost);
        if (state.Tickets < cost)
        {
            return SpinFail("insufficient_tickets", state);
        }

        string monthlyKey = string.IsNullOrEmpty(state.SeasonId) ? SeasonClock.MonthlyKey(SeasonClock.UtcNow) : state.SeasonId;
        string themeId = catalog.ThemeFor(monthlyKey).Id;
        WheelPrize? prize = wheel.Spin(themeId);
        if (prize == null || string.IsNullOrWhiteSpace(prize.Tpl))
        {
            return SpinFail("empty_pool", state);
        }

        string message = $"Battle Pass wheel: {prize.Name}. Collect this from Messages.";
        bool mailed;
        try
        {
            mailed = shopDelivery.DeliverMail(sessionId, message, [(prize.Tpl, Math.Max(1, prize.Count), prize.Preset)]);
        }
        catch (Exception exception)
        {
            logger.Error($"[BattlePass] spin mail failed: {exception.Message}");
            mailed = false;
        }

        if (!mailed)
        {
            return SpinFail("invalid_item", state);
        }

        state.Tickets -= cost;
        AddSpent(state, cost);
        await SaveAsync(sessionId, state);
        await saveServer.SaveProfileAsync(sessionId);
        logger.Info($"[BattlePass] spin {prize.Category} {prize.Count}x {prize.Tpl} session={sessionId} tickets={state.Tickets}");
        return new SpinResult
        {
            Ok = true,
            Category = prize.Category,
            Label = prize.Label,
            WedgeIndex = prize.WedgeIndex,
            Name = prize.Name,
            Tpl = prize.Tpl,
            Count = prize.Count,
            Preset = prize.Preset,
            Status = ToStatus(state)
        };
    }

    private SpinResult SpinFail(string error, BattlePassProfileState state)
    {
        return new SpinResult
        {
            Ok = false,
            Error = error,
            Status = ToStatus(state)
        };
    }

    public Task<GrantResult> GrantAsync(MongoId sessionId, bool debug) =>
        WriteLocked(sessionId, () => GrantCore(sessionId, debug));

    private async Task<GrantResult> GrantCore(MongoId sessionId, bool debug)
    {
        if (!debug && !catalog.Config.DebugGrants)
        {
            var state = await LoadAsync(sessionId);
            RolloverResult grantRollover = ApplyRollovers(state, sessionId);
            if (grantRollover.Changed)
            {
                await SaveAsync(sessionId, state);
            }

            return new GrantResult
            {
                Ok = false,
                Error = "disabled",
                Status = ToStatus(state)
            };
        }

        var profile = await LoadAsync(sessionId);
        ApplyRollovers(profile, sessionId);
        int amount = Math.Clamp(catalog.Config.GrantAmount, 1, 100);
        profile.Tickets += amount;
        await SaveAsync(sessionId, profile);
        logger.Info($"[BattlePass] debug grant +{amount} session={sessionId} tickets={profile.Tickets}");
        return new GrantResult
        {
            Ok = true,
            Amount = amount,
            Status = ToStatus(profile)
        };
    }

    public Task<RerollResult> RerollAsync(MongoId sessionId, string bucket) =>
        WriteLocked(sessionId, () => RerollCore(sessionId, bucket));

    private async Task<RerollResult> RerollCore(MongoId sessionId, string bucket)
    {
        var state = await LoadAsync(sessionId);
        RolloverResult rollover = ApplyRollovers(state, sessionId);
        if (rollover.Changed)
        {
            await SaveAsync(sessionId, state);
        }

        string kind = (bucket ?? "").Trim().ToLowerInvariant();
        DateTime now = SeasonClock.UtcNow;
        string profileId = sessionId.ToString();

        if (kind == "daily")
        {
            RerollResult? blocked = ValidateReroll(
                state.Challenges.Daily,
                state.Tickets,
                state.DailyRerolls,
                catalog.Config.DailyRerollCost,
                catalog.Config.DailyRerollMax);
            if (blocked != null)
            {
                blocked.Status = ToStatus(state);
                return blocked;
            }

            int cost = Math.Max(0, catalog.Config.DailyRerollCost);
            state.Tickets -= cost;
            AddSpent(state, cost);
            state.DailyRerolls++;
            state.Challenges.Daily = Roll(
                catalog.DailyFor(state.SeasonId),
                "daily",
                profileId,
                state.DailyKey,
                SeasonClock.DailyExpiryIso(now),
                sessionId,
                "|r" + state.DailyRerolls);
        }
        else if (kind == "weekly")
        {
            RerollResult? blocked = ValidateReroll(
                state.Challenges.Weekly,
                state.Tickets,
                state.WeeklyRerolls,
                catalog.Config.WeeklyRerollCost,
                catalog.Config.WeeklyRerollMax);
            if (blocked != null)
            {
                blocked.Status = ToStatus(state);
                return blocked;
            }

            int cost = Math.Max(0, catalog.Config.WeeklyRerollCost);
            state.Tickets -= cost;
            AddSpent(state, cost);
            state.WeeklyRerolls++;
            state.Challenges.Weekly = Roll(
                catalog.WeeklyFor(state.SeasonId),
                "weekly",
                profileId,
                state.WeeklyKey,
                SeasonClock.WeeklyExpiryIso(now),
                sessionId,
                "|r" + state.WeeklyRerolls);
        }
        else
        {
            return new RerollResult { Ok = false, Error = "unknown_bucket", Status = ToStatus(state) };
        }

        await SaveAsync(sessionId, state);
        logger.Info($"[BattlePass] reroll {kind} session={sessionId} tickets={state.Tickets}");
        return new RerollResult { Ok = true, Bucket = kind, Status = ToStatus(state) };
    }

    public Task<HandoverResult> HandoverAsync(MongoId sessionId, string instanceId) =>
        WriteLocked(sessionId, () => HandoverCore(sessionId, instanceId));

    private async Task<HandoverResult> HandoverCore(MongoId sessionId, string instanceId)
    {
        var state = await LoadAsync(sessionId);
        RolloverResult rollover = ApplyRollovers(state, sessionId);
        if (rollover.Changed)
        {
            await SaveAsync(sessionId, state);
        }

        BattlePassChallenge? challenge = AllChallenges(state)
            .FirstOrDefault(item => item.InstanceId == instanceId);
        if (challenge == null)
        {
            return new HandoverResult { Ok = false, Error = "unknown_challenge", Status = ToStatus(state) };
        }

        if (challenge.Type != "HandOver")
        {
            return new HandoverResult { Ok = false, Error = "wrong_type", Status = ToStatus(state) };
        }

        if (challenge.Completed || string.IsNullOrWhiteSpace(challenge.Tpl))
        {
            return new HandoverResult { Ok = false, Error = "already_complete", Status = ToStatus(state) };
        }

        int need = Math.Max(0, challenge.Target - challenge.Progress);
        var pmc = profileHelper.GetPmcProfile(sessionId);
        StashRemoval removal = RemoveFromStash(pmc, challenge.Tpl, need);
        int turnedIn = removal.Taken;
        if (turnedIn <= 0)
        {
            return new HandoverResult { Ok = false, Error = "insufficient_items", Status = ToStatus(state) };
        }

        Dictionary<string, ChallengeSnap> before = SnapshotChallenges(state);
        bool monthlyBonusAlreadyClaimed = state.MonthlyBonusClaimed;
        int ticketsBefore = state.Tickets;
        challenge.Progress = Math.Min(challenge.Target, challenge.Progress + turnedIn);
        if (challenge.Progress >= challenge.Target)
        {
            challenge.Completed = true;
        }

        challenge.State = ResolveState(challenge);
        ClaimReadyRewards(state);
        TryGrantMonthlyBonus(state);
        GrantTrackRewards(sessionId, state);
        await SaveAsync(sessionId, state);
        await saveServer.SaveProfileAsync(sessionId);

        RaidEndResult xp = ToRaidEndResult(state, duplicate: false, before, ticketsBefore, monthlyBonusAlreadyClaimed);
        if (xp.XpEarned > 0)
        {
            try
            {
                profileHelper.AddExperienceToPmc(sessionId, xp.XpEarned);
                await saveServer.SaveProfileAsync(sessionId);
                AddXp(state, xp.XpEarned);
                await SaveAsync(sessionId, state);
            }
            catch (Exception exception)
            {
                logger.Error($"[BattlePass] handover XP grant failed: {exception.Message}");
            }
        }

        logger.Info($"[BattlePass] handover {instanceId} turnedIn={turnedIn} session={sessionId} tickets={state.Tickets}");
        return new HandoverResult
        {
            Ok = true,
            TurnedIn = turnedIn,
            Status = ToStatus(state),
            StashChanges = removal.Changes
        };
    }

    public Task<PremiumResult> UnlockPremiumAsync(MongoId sessionId, bool debug) =>
        WriteLocked(sessionId, () => UnlockPremiumCore(sessionId, debug));

    private async Task<PremiumResult> UnlockPremiumCore(MongoId sessionId, bool debug)
    {
        var state = await LoadAsync(sessionId);
        RolloverResult rollover = ApplyRollovers(state, sessionId);
        if (rollover.Changed)
        {
            await SaveAsync(sessionId, state);
        }

        if (rollover.MailedCrate)
        {
            await saveServer.SaveProfileAsync(sessionId);
        }

        if (state.Premium)
        {
            return new PremiumResult { Ok = false, Error = "already_premium", Status = ToStatus(state) };
        }

        List<StashItemChange>? stashChanges = null;
        if (debug)
        {
            logger.Info($"[BattlePass] debug premium unlock session={sessionId}");
        }
        else
        {
            int cost = Math.Max(0, catalog.Config.PremiumCostRoubles);
            if (cost > 0)
            {
                var pmc = profileHelper.GetPmcProfile(sessionId);
                if (CountInStash(pmc, RoubleTpl) < cost)
                {
                    return new PremiumResult { Ok = false, Error = "insufficient_roubles", Status = ToStatus(state) };
                }

                StashRemoval removal = RemoveFromStash(pmc, RoubleTpl, cost);
                if (removal.Taken < cost)
                {
                    return new PremiumResult { Ok = false, Error = "insufficient_roubles", Status = ToStatus(state) };
                }

                stashChanges = removal.Changes;
            }
        }

        state.Premium = true;
        GrantTrackRewards(sessionId, state);
        await SaveAsync(sessionId, state);
        await saveServer.SaveProfileAsync(sessionId);
        logger.Info($"[BattlePass] premium unlocked session={sessionId} debug={debug} trackXp={state.TrackXp}");
        return new PremiumResult { Ok = true, Status = ToStatus(state), StashChanges = stashChanges };
    }

    private static RerollResult? ValidateReroll(
        List<BattlePassChallenge> challenges,
        int tickets,
        int used,
        int cost,
        int max)
    {
        if (cost <= 0 || max <= 0)
        {
            return new RerollResult { Ok = false, Error = "disabled" };
        }

        if (challenges.Any(challenge => challenge.Completed))
        {
            return new RerollResult { Ok = false, Error = "already_complete" };
        }

        if (used >= max)
        {
            return new RerollResult { Ok = false, Error = "max_rerolls" };
        }

        if (tickets < cost)
        {
            return new RerollResult { Ok = false, Error = "insufficient_tickets" };
        }

        return null;
    }

    private BuyResult Fail(string error, BattlePassProfileState state)
    {
        return new BuyResult
        {
            Ok = false,
            Error = error,
            Status = ToStatus(state)
        };
    }

    private async Task<T> WriteLocked<T>(MongoId sessionId, Func<Task<T>> action)
    {
        SemaphoreSlim gate = _profileLocks.GetOrAdd(sessionId.ToString(), static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            return await action();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<BattlePassProfileState> LoadAsync(MongoId sessionId)
    {
        return await profileDataService.GetProfileDataAsync<BattlePassProfileState>(sessionId, ProfileModKey)
               ?? new BattlePassProfileState();
    }

    private async Task SaveAsync(MongoId sessionId, BattlePassProfileState state)
    {
        state.Revision++;
        Directory.CreateDirectory(System.IO.Path.Combine("user", "profileData", sessionId.ToString()));
        await profileDataService.SaveProfileDataAsync(sessionId, ProfileModKey, state);
    }

    private sealed class RolloverResult
    {
        public bool Changed { get; init; }
        public bool MailedCrate { get; init; }
    }

    private RolloverResult ApplyRollovers(BattlePassProfileState state, MongoId sessionId)
    {
        DateTime now = SeasonClock.UtcNow;
        string profileId = sessionId.ToString();
        string dailyKey = SeasonClock.DailyKey(now);
        string weeklyKey = SeasonClock.WeeklyKey(now);
        string monthlyKey = SeasonClock.MonthlyKey(now);
        bool changed = false;
        bool mailedCrate = false;

        if (state.MonthlyKey != monthlyKey)
        {
            int leftover = state.Tickets;
            string previousSeason = state.MonthlyKey;
            if (leftover > 0 && !string.IsNullOrEmpty(previousSeason))
            {
                mailedCrate = SendConsolationCrate(sessionId, leftover, previousSeason);
                if (mailedCrate)
                {
                    state.LastCrateSeasonId = previousSeason;
                    state.LastCrateTickets = leftover;
                }
            }

            if (!string.IsNullOrEmpty(previousSeason))
            {
                state.LastSeasonId = previousSeason;
                state.LastSeasonTicketsEarned = state.TicketsEarnedSeason;
                state.LastSeasonChallengesCompleted = state.ChallengesCompletedSeason;
            }

            ResetSeasonStats(state);
            state.SeasonId = monthlyKey;
            state.Tickets = 0;
            state.Premium = false;
            state.TrackXp = 0;
            state.TrackFreeClaimed = 0;
            state.TrackPremiumClaimed = 0;
            state.TrackCachesClaimed = 0;
            state.MonthlyBonusClaimed = false;
            state.MonthlyKey = monthlyKey;
            state.Challenges.Monthly = Roll(catalog.MonthlyFor(monthlyKey), "monthly", profileId, monthlyKey, SeasonClock.MonthlyExpiryIso(now), sessionId);
            state.Shop = CloneShop(monthlyKey);
            state.CatalogVersion = catalog.Config.CatalogVersion;
            changed = true;
            logger.Info($"[BattlePass] monthly rollover {profileId} {previousSeason} -> {monthlyKey} leftover={leftover} crate={mailedCrate}");
        }

        if (string.IsNullOrEmpty(state.SeasonId))
        {
            state.SeasonId = monthlyKey;
            changed = true;
        }

        if (state.WeeklyKey != weeklyKey)
        {
            state.WeeklyKey = weeklyKey;
            state.WeeklyRerolls = 0;
            state.Challenges.Weekly = Roll(catalog.WeeklyFor(state.SeasonId), "weekly", profileId, weeklyKey, SeasonClock.WeeklyExpiryIso(now), sessionId);
            changed = true;
        }

        if (state.DailyKey != dailyKey)
        {
            state.DailyKey = dailyKey;
            state.DailyRerolls = 0;
            state.Challenges.Daily = Roll(catalog.DailyFor(state.SeasonId), "daily", profileId, dailyKey, SeasonClock.DailyExpiryIso(now), sessionId);
            changed = true;
        }

        if (SyncShopFromCatalog(state))
        {
            changed = true;
        }

        string themeSeason = state.SeasonId;
        if (ReplaceUnplayable(state.Challenges.Daily, catalog.DailyFor(themeSeason), "daily", profileId, state.DailyKey, SeasonClock.DailyExpiryIso(now), sessionId))
        {
            changed = true;
        }

        if (ReplaceUnplayable(state.Challenges.Weekly, catalog.WeeklyFor(themeSeason), "weekly", profileId, state.WeeklyKey, SeasonClock.WeeklyExpiryIso(now), sessionId))
        {
            changed = true;
        }

        if (ReplaceUnplayable(state.Challenges.Monthly, catalog.MonthlyFor(themeSeason), "monthly", profileId, state.MonthlyKey, SeasonClock.MonthlyExpiryIso(now), sessionId))
        {
            changed = true;
        }

        if (ApplyAccountProgress(state, sessionId))
        {
            changed = true;
        }

        int ticketsBefore = state.Tickets;
        int xpBefore = state.TrackXp;
        int cachesBefore = state.TrackCachesClaimed;
        int freeBefore = state.TrackFreeClaimed;
        int premiumBefore = state.TrackPremiumClaimed;
        bool bonusBefore = state.MonthlyBonusClaimed;
        ClaimReadyRewards(state);
        TryGrantMonthlyBonus(state);
        bool mailedRewards = GrantTrackRewards(sessionId, state);
        bool mailedCache = GrantOverflowCaches(sessionId, state);
        if (state.Tickets != ticketsBefore
            || state.TrackXp != xpBefore
            || state.TrackCachesClaimed != cachesBefore
            || state.TrackFreeClaimed != freeBefore
            || state.TrackPremiumClaimed != premiumBefore
            || state.MonthlyBonusClaimed != bonusBefore)
        {
            changed = true;
        }

        return new RolloverResult { Changed = changed, MailedCrate = mailedCrate || mailedRewards || mailedCache };
    }

    private bool SendConsolationCrate(MongoId sessionId, int leftoverTickets, string previousSeason)
    {
        List<(string Tpl, int Count, bool Preset)> contents = ConvertTicketsToCrate(leftoverTickets, catalog.CrateFor(previousSeason))
            .Select(line => (line.Tpl, line.Count, line.Preset))
            .ToList();
        if (contents.Count == 0)
        {
            logger.Warning($"[BattlePass] crate conversion produced nothing for {leftoverTickets} tickets");
            return false;
        }

        string seasonName = SeasonClock.SeasonName(ParseSeasonMonth(previousSeason, SeasonClock.UtcNow));
        string grade = CrateGradeName(leftoverTickets);
        return shopDelivery.DeliverMail(
            sessionId,
            $"Battle Pass {seasonName} ended. Your {leftoverTickets} unspent tickets were converted into a {grade}. Collect it from Messages.",
            contents);
    }

    private List<CratePackLine> ConvertTicketsToCrate(int tickets, IReadOnlyList<CrateOffer> crate)
    {
        int maxStacks = Math.Clamp(6 + tickets / 8, 6, 16);
        var contents = new List<CratePackLine>();
        int remaining = tickets;
        foreach (CrateOffer offer in crate
                     .Where(entry => entry.TicketValue > 0 && !string.IsNullOrWhiteSpace(entry.Tpl))
                     .Where(entry => tickets >= Math.Max(0, entry.MinTickets))
                     .OrderByDescending(entry => entry.TicketValue)
                     .ThenByDescending(entry => entry.MinTickets)
                     .ThenBy(entry => entry.Id))
        {
            if (contents.Count >= maxStacks)
            {
                break;
            }

            int taken = 0;
            int cap = Math.Max(1, offer.Max);
            while (remaining >= offer.TicketValue && taken < cap)
            {
                remaining -= offer.TicketValue;
                taken++;
            }

            if (taken > 0)
            {
                contents.Add(new CratePackLine(
                    string.IsNullOrWhiteSpace(offer.Name) ? offer.Tpl : offer.Name,
                    offer.Tpl,
                    Math.Max(1, offer.Count) * taken,
                    offer.Preset));
            }
        }

        logger.Info($"[BattlePass] crate packed leftover={tickets} grade={CrateGradeName(tickets)} stacks={contents.Count} unspent={remaining}");
        return contents;
    }

    private CratePreview BuildCratePreview(int tickets, string seasonId)
    {
        if (tickets <= 0)
        {
            return new CratePreview();
        }

        return new CratePreview
        {
            Grade = CrateGradeName(tickets),
            Tickets = tickets,
            Items = ConvertTicketsToCrate(tickets, catalog.CrateFor(seasonId))
                .Select(line => new CratePreviewItem
                {
                    Name = line.Name,
                    Tpl = line.Tpl,
                    Count = line.Count,
                    Preset = line.Preset
                })
                .ToList()
        };
    }

    private readonly record struct CratePackLine(string Name, string Tpl, int Count, bool Preset);

    internal static string CrateGradeName(int leftover) => leftover switch
    {
        >= 45 => "season cache",
        >= 25 => "stash crate",
        >= 8 => "supply crate",
        _ => "consolation kit"
    };

    private static DateTime ParseSeasonMonth(string monthlyKey, DateTime fallback)
    {
        return DateTime.TryParseExact(
            monthlyKey + "-01",
            "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
            out DateTime parsed)
            ? parsed
            : fallback;
    }

    private bool SyncShopFromCatalog(BattlePassProfileState state)
    {
        int version = catalog.Config.CatalogVersion;
        if (state.CatalogVersion == version && state.Shop.Count > 0)
        {
            return false;
        }

        state.Shop = CloneShop(state.SeasonId);
        state.CatalogVersion = version;
        logger.Info($"[BattlePass] shop restocked catalogVersion={version} theme={catalog.ThemeIdFor(state.SeasonId)} offers={state.Shop.Count}");
        return true;
    }

    private List<BattlePassShopOffer> CloneShop(string? seasonId = null)
    {
        string key = string.IsNullOrWhiteSpace(seasonId) ? SeasonClock.MonthlyKey(SeasonClock.UtcNow) : seasonId;
        return catalog.ShopFor(key).Select(CloneOffer).ToList();
    }

    private static BattlePassShopOffer CloneOffer(BattlePassShopOffer offer)
    {
        return new BattlePassShopOffer
        {
            Id = offer.Id,
            Name = offer.Name,
            Tpl = offer.Tpl,
            Count = offer.Count,
            Price = offer.Price,
            StockRemaining = offer.StockRemaining,
            Category = offer.Category,
            Preset = offer.Preset
        };
    }

    private List<BattlePassChallenge> Roll(
        IReadOnlyList<ChallengeTemplate> pool,
        string category,
        string profileId,
        string periodKey,
        string expiresAt,
        MongoId sessionId,
        string seedSuffix = "")
    {
        int count = Math.Clamp(catalog.Config.ChallengesPerBucket, 1, 6);
        var picked = PickMixed(PlayablePool(pool), count, profileId + "|" + periodKey + seedSuffix);
        var rolled = picked.Select(template => ToChallenge(template, category, periodKey, expiresAt, seedSuffix)).ToList();
        StampBaselines(rolled, sessionId);
        return rolled;
    }

    private List<ChallengeTemplate> PlayablePool(IReadOnlyList<ChallengeTemplate> pool)
    {
        return pool
            .Where(template => template != null && !string.IsNullOrEmpty(template.Id) && PlayableMaps.IsPlayable(locationTable, template.Map))
            .ToList();
    }

    private bool ReplaceUnplayable(
        List<BattlePassChallenge>? challenges,
        IReadOnlyList<ChallengeTemplate> pool,
        string category,
        string profileId,
        string periodKey,
        string expiresAt,
        MongoId sessionId)
    {
        if (challenges == null || challenges.Count == 0 || !PlayableMaps.HasLocations(locationTable))
        {
            return false;
        }

        bool changed = false;
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (BattlePassChallenge challenge in challenges)
        {
            if (!string.IsNullOrEmpty(challenge?.TemplateId))
            {
                used.Add(challenge.TemplateId);
            }
        }

        for (int i = challenges.Count - 1; i >= 0; i--)
        {
            BattlePassChallenge current = challenges[i];
            if (current == null || PlayableMaps.IsPlayable(locationTable, current.Map))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(current.TemplateId))
            {
                used.Remove(current.TemplateId);
            }

            string oldId = current.TemplateId ?? current.Name ?? i.ToString();
            ChallengeTemplate? replacement = PickPlayableReplacement(pool, used, profileId + "|" + periodKey + "|fix|" + oldId);
            if (replacement == null)
            {
                logger.Info($"[BattlePass] dropped unplayable challenge {oldId} map={current.Map}");
                challenges.RemoveAt(i);
                changed = true;
                continue;
            }

            used.Add(replacement.Id);
            string expires = string.IsNullOrEmpty(current.ExpiresAt) ? expiresAt : current.ExpiresAt;
            challenges[i] = ToChallenge(replacement, category, periodKey, expires, "|fix:" + oldId);
            StampBaselines([challenges[i]], sessionId);
            logger.Info($"[BattlePass] replaced unplayable {oldId} map={current.Map} with {replacement.Id}");
            changed = true;
        }

        return changed;
    }

    private ChallengeTemplate? PickPlayableReplacement(IReadOnlyList<ChallengeTemplate> pool, HashSet<string> used, string seed)
    {
        var list = PlayablePool(pool).Where(template => !used.Contains(template.Id)).ToList();
        if (list.Count == 0)
        {
            return null;
        }

        var rng = new Random(DeterministicSeed(seed));
        return list[rng.Next(list.Count)];
    }

    private static BattlePassChallenge ToChallenge(
        ChallengeTemplate template,
        string category,
        string periodKey,
        string expiresAt,
        string seedSuffix)
    {
        return new BattlePassChallenge
        {
            InstanceId = string.IsNullOrEmpty(seedSuffix)
                ? $"{periodKey}:{template.Id}"
                : $"{periodKey}{seedSuffix}:{template.Id}",
            TemplateId = template.Id,
            Name = template.Name,
            Description = template.Description,
            Category = category,
            Type = template.Type,
            Progress = 0,
            Target = Math.Max(1, template.Target),
            TicketReward = template.TicketReward,
            Completed = false,
            Claimed = false,
            State = "not_started",
            ExpiresAt = expiresAt,
            Map = template.Map,
            Weapon = template.Weapon,
            Tpl = template.Tpl,
            Parent = template.Parent,
            Boss = template.Boss,
            Extract = template.Extract,
            TimeOfDay = template.TimeOfDay
        };
    }

    private static List<ChallengeTemplate> PickMixed(IReadOnlyList<ChallengeTemplate> pool, int count, string seed)
    {
        var list = pool.Where(template => template != null && !string.IsNullOrEmpty(template.Id)).ToList();
        var rng = new Random(DeterministicSeed(seed));
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        int take = Math.Min(count, list.Count);
        var picked = new List<ChallengeTemplate>(take);
        var used = new HashSet<string>(StringComparer.Ordinal);
        bool reserveAccount = take > 1 && list.Exists(template => MixFamily(template.Type) == "account");
        int raidSlots = reserveAccount ? take - 1 : take;
        foreach (ChallengeTemplate template in list)
        {
            if (picked.Count >= raidSlots)
            {
                break;
            }

            if (MixFamily(template.Type) == "account")
            {
                continue;
            }

            if (used.Add(MixFamily(template.Type)))
            {
                picked.Add(template);
            }
        }

        if (reserveAccount && picked.Count < take)
        {
            ChallengeTemplate? account = list.Find(template => MixFamily(template.Type) == "account");
            if (account != null)
            {
                picked.Add(account);
            }
        }

        foreach (ChallengeTemplate template in list)
        {
            if (picked.Count >= take)
            {
                break;
            }

            if (picked.Exists(item => item.Id == template.Id) || MixFamily(template.Type) == "account")
            {
                continue;
            }

            picked.Add(template);
        }

        return picked;
    }

    private static string MixFamily(string type)
    {
        return type switch
        {
            "KillScavs" or "KillScavsMap" or "KillScavsWeapon" => "scav",
            "KillPmcs" or "KillPmcsMap" or "KillPmcsWeapon" or "HeadshotPmcs" => "pmc",
            "KillBosses" or "KillBoss" or "KillRaiders" or "KillRogues" or "KillCultists" => "special",
            "Headshots" or "HeadshotsMap" or "HeadshotWeapon" => "headshot",
            "KillWeapon" or "KillMelee" or "KillGrenade" => "weapon",
            "Survive" or "SurviveCount" or "SurvivePmc" or "SurviveScav" or "SurviveNight" or "SurviveDay" => "survive",
            "ExtractMap" or "ExtractNamed" => "extract",
            "FindInRaid" or "FindInRaidCategory" or "HandOver" => "loot",
            "HideoutUpgrade" or "QuestComplete" or "TraderSold" => "account",
            _ => string.IsNullOrEmpty(type) ? "other" : type
        };
    }

    private static int DeterministicSeed(string value)
    {
        unchecked
        {
            int hash = 5381;
            foreach (char c in value)
            {
                hash = (hash << 5) + hash + c;
            }

            return hash;
        }
    }

    private sealed class RaidTally
    {
        public int Scavs { get; init; }
        public int Pmcs { get; init; }
        public int Bosses { get; init; }
        public int Raiders { get; init; }
        public int Rogues { get; init; }
        public int Cultists { get; init; }
        public int Headshots { get; init; }
        public int PmcHeadshots { get; init; }
        public int Melee { get; init; }
        public int Grenades { get; init; }
        public bool Survived { get; init; }
        public bool IsScavRaid { get; init; }
        public bool IsNight { get; init; }
        public string Location { get; init; } = "";
        public Dictionary<string, int> WeaponKills { get; init; } = [];
        public Dictionary<string, int> WeaponScavKills { get; init; } = [];
        public Dictionary<string, int> WeaponPmcKills { get; init; } = [];
        public Dictionary<string, int> WeaponHeadshots { get; init; } = [];
        public Dictionary<string, int> FirItems { get; init; } = [];
        public string Extract { get; init; } = "";
        public Dictionary<string, int> BossesNamed { get; init; } = [];
    }

    private void ApplyToBucket(List<BattlePassChallenge> challenges, RaidTally raid)
    {
        foreach (BattlePassChallenge challenge in challenges)
        {
            if (challenge.Completed)
            {
                continue;
            }

            bool onMap = LocationMatches(raid.Location, challenge.Map);
            int amount = challenge.Type switch
            {
                "KillScavs" => raid.Scavs,
                "KillPmcs" => raid.Pmcs,
                "KillBosses" => raid.Bosses,
                "KillBoss" => NamedBossCount(raid.BossesNamed, challenge.Boss),
                "KillRaiders" => raid.Raiders,
                "KillRogues" => raid.Rogues,
                "KillCultists" => raid.Cultists,
                "Headshots" => raid.Headshots,
                "HeadshotPmcs" => raid.PmcHeadshots,
                "KillMelee" => raid.Melee,
                "KillGrenade" => raid.Grenades,
                "Survive" => raid.Survived ? 1 : 0,
                "SurviveCount" => raid.Survived ? 1 : 0,
                "SurvivePmc" => raid.Survived && !raid.IsScavRaid ? 1 : 0,
                "SurviveScav" => raid.Survived && raid.IsScavRaid ? 1 : 0,
                "SurviveNight" => raid.Survived && raid.IsNight ? 1 : 0,
                "SurviveDay" => raid.Survived && !raid.IsNight ? 1 : 0,
                "ExtractMap" => raid.Survived && onMap ? 1 : 0,
                "ExtractNamed" => raid.Survived && (string.IsNullOrWhiteSpace(challenge.Map) || onMap) && ItemParents.ExtractMatches(raid.Extract, challenge.Extract ?? "") ? 1 : 0,
                "KillScavsMap" => onMap ? raid.Scavs : 0,
                "KillPmcsMap" => onMap ? raid.Pmcs : 0,
                "HeadshotsMap" => onMap ? raid.Headshots : 0,
                "KillWeapon" => WeaponCount(raid.WeaponKills, challenge.Weapon),
                "KillScavsWeapon" => WeaponCount(raid.WeaponScavKills, challenge.Weapon),
                "KillPmcsWeapon" => WeaponCount(raid.WeaponPmcKills, challenge.Weapon),
                "HeadshotWeapon" => WeaponCount(raid.WeaponHeadshots, challenge.Weapon),
                "FindInRaid" => raid.Survived ? WeaponCount(raid.FirItems, challenge.Tpl) : 0,
                "FindInRaidCategory" => raid.Survived ? FirCategoryCount(raid.FirItems, challenge.Parent) : 0,
                _ => 0
            };

            if (!TimeOfDayMatches(raid.IsNight, challenge.TimeOfDay))
            {
                amount = 0;
            }

            if (amount <= 0)
            {
                continue;
            }

            challenge.Progress = Math.Min(challenge.Target, challenge.Progress + amount);
            if (challenge.Progress >= challenge.Target)
            {
                challenge.Completed = true;
            }

            challenge.State = ResolveState(challenge);
        }
    }

    private void ClaimReadyRewards(BattlePassProfileState state)
    {
        foreach (BattlePassChallenge challenge in AllChallenges(state))
        {
            if (!challenge.Completed && challenge.Target > 0 && challenge.Progress >= challenge.Target)
            {
                challenge.Completed = true;
            }

            if (challenge.Completed && !challenge.Claimed)
            {
                AddEarned(state, challenge.TicketReward);
                state.TrackXp += TrackXpForCategory(challenge.Category);
                state.ChallengesCompletedSeason++;
                state.LifetimeChallengesCompleted++;
                switch (challenge.Category)
                {
                    case "weekly":
                        state.WeeklyCompletedSeason++;
                        break;
                    case "monthly":
                        state.MonthlyCompletedSeason++;
                        break;
                    default:
                        state.DailyCompletedSeason++;
                        break;
                }

                challenge.Claimed = true;
            }

            challenge.State = ResolveState(challenge);
        }
    }

    private void TryGrantMonthlyBonus(BattlePassProfileState state)
    {
        if (state.MonthlyBonusClaimed || state.Challenges.Monthly.Count == 0)
        {
            return;
        }

        if (state.Challenges.Monthly.All(challenge => challenge.Completed))
        {
            AddEarned(state, catalog.Config.MonthlyBonus);
            state.TrackXp += Math.Max(0, catalog.Config.TrackXpMonthlyBonus);
            state.MonthlyBonusClaimed = true;
        }
    }

    private static void AddEarned(BattlePassProfileState state, int amount)
    {
        int add = Math.Max(0, amount);
        state.Tickets += add;
        if (add <= 0)
        {
            return;
        }

        state.TicketsEarnedSeason += add;
        state.LifetimeTicketsEarned += add;
    }

    private static void AddSpent(BattlePassProfileState state, int amount)
    {
        int spend = Math.Max(0, amount);
        if (spend <= 0)
        {
            return;
        }

        state.TicketsSpentSeason += spend;
        state.LifetimeTicketsSpent += spend;
    }

    private static void AddXp(BattlePassProfileState state, int amount)
    {
        int add = Math.Max(0, amount);
        if (add <= 0)
        {
            return;
        }

        state.XpEarnedSeason += add;
        state.LifetimeXpEarned += add;
    }

    private static void ResetSeasonStats(BattlePassProfileState state)
    {
        state.TicketsEarnedSeason = 0;
        state.TicketsSpentSeason = 0;
        state.ChallengesCompletedSeason = 0;
        state.DailyCompletedSeason = 0;
        state.WeeklyCompletedSeason = 0;
        state.MonthlyCompletedSeason = 0;
        state.XpEarnedSeason = 0;
    }

    private static IEnumerable<BattlePassChallenge> AllChallenges(BattlePassProfileState state)
    {
        return state.Challenges.Daily
            .Concat(state.Challenges.Weekly)
            .Concat(state.Challenges.Monthly);
    }

    private static int WeaponCount(Dictionary<string, int> counts, string? weapon)
    {
        if (counts == null || counts.Count == 0 || string.IsNullOrWhiteSpace(weapon))
        {
            return 0;
        }

        string key = weapon.Trim().ToLowerInvariant();
        foreach (KeyValuePair<string, int> pair in counts)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return Clamp(pair.Value);
            }
        }

        return 0;
    }

    private int FirCategoryCount(Dictionary<string, int> firItems, string? parent)
    {
        if (firItems == null || firItems.Count == 0 || string.IsNullOrWhiteSpace(parent))
        {
            return 0;
        }

        string want = ItemParents.Resolve(parent);
        int total = 0;
        foreach (KeyValuePair<string, int> pair in firItems)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
            {
                continue;
            }

            string have = ItemParents.Resolve(pair.Key);
            if (have.Equals(want, StringComparison.OrdinalIgnoreCase)
                || CatalogValidator.ItemMatchesParent(itemHelper, pair.Key, parent))
            {
                total += Clamp(pair.Value);
            }
        }

        return total;
    }

    private static int NamedBossCount(Dictionary<string, int> bosses, string? required)
    {
        if (bosses == null || bosses.Count == 0 || string.IsNullOrWhiteSpace(required))
        {
            return 0;
        }

        int total = 0;
        foreach (KeyValuePair<string, int> pair in bosses)
        {
            if (ItemParents.BossMatches(pair.Key, required))
            {
                total += Clamp(pair.Value);
            }
        }

        return total;
    }

    private IReadOnlyList<TrackTier> TrackFor(BattlePassProfileState state)
    {
        string key = string.IsNullOrWhiteSpace(state.SeasonId)
            ? SeasonClock.MonthlyKey(SeasonClock.UtcNow)
            : state.SeasonId;
        return catalog.TrackFor(key);
    }

    private static bool TimeOfDayMatches(bool raidIsNight, string? timeOfDay)
    {
        if (string.IsNullOrWhiteSpace(timeOfDay))
        {
            return true;
        }

        bool wantNight = timeOfDay.Equals("night", StringComparison.OrdinalIgnoreCase);
        return wantNight == raidIsNight;
    }

    private static Dictionary<string, int> ClampDict(Dictionary<string, int>? source)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (source == null)
        {
            return result;
        }

        foreach (KeyValuePair<string, int> pair in source)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
            {
                continue;
            }

            result[pair.Key.Trim()] = Clamp(pair.Value);
        }

        return result;
    }

    private int CountInStash(SPTarkov.Server.Core.Models.Eft.Common.PmcData? pmc, string tpl)
    {
        if (pmc?.Inventory?.Items == null || string.IsNullOrWhiteSpace(tpl))
        {
            return 0;
        }

        HashSet<MongoId> inStash = StashItemIds(pmc);
        string wanted = tpl.Trim();
        long total = 0;
        foreach (Item item in pmc.Inventory.Items)
        {
            if (item == null || !inStash.Contains(item.Id)
                || !item.Template.ToString().Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int stack = (int)(item.Upd?.StackObjectsCount ?? 1);
            if (stack <= 0)
            {
                stack = 1;
            }

            total += stack;
            if (total >= int.MaxValue)
            {
                return int.MaxValue;
            }
        }

        return (int)total;
    }

    private StashRemoval RemoveFromStash(SPTarkov.Server.Core.Models.Eft.Common.PmcData? pmc, string tpl, int need)
    {
        var result = new StashRemoval();
        if (pmc?.Inventory?.Items == null || need <= 0 || string.IsNullOrWhiteSpace(tpl))
        {
            return result;
        }

        HashSet<MongoId> inStash = StashItemIds(pmc);
        string wanted = tpl.Trim();
        List<Item> items = pmc.Inventory.Items as List<Item> ?? pmc.Inventory.Items.ToList();
        var matches = items
            .Where(item => item != null
                           && inStash.Contains(item.Id)
                           && item.Template.ToString().Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .ToList();

        int remaining = need;
        var removed = new HashSet<MongoId>();
        foreach (Item item in matches)
        {
            if (remaining <= 0 || removed.Contains(item.Id))
            {
                continue;
            }

            int stack = (int)(item.Upd?.StackObjectsCount ?? 1);
            if (stack <= 0)
            {
                stack = 1;
            }

            int take = Math.Min(stack, remaining);
            if (take >= stack)
            {
                result.Changes.Add(new StashItemChange { Id = item.Id.ToString(), Count = 0 });
                string itemId = item.Id.ToString();
                for (int index = items.Count - 1; index >= 0; index--)
                {
                    Item candidate = items[index];
                    if (candidate == null)
                    {
                        continue;
                    }

                    bool self = candidate.Id == item.Id;
                    bool child = !string.IsNullOrEmpty(candidate.ParentId)
                                 && candidate.ParentId.Equals(itemId, StringComparison.OrdinalIgnoreCase);
                    if (!self && !child)
                    {
                        continue;
                    }

                    removed.Add(candidate.Id);
                    items.RemoveAt(index);
                }
            }
            else
            {
                item.AddUpd();
                int left = stack - take;
                if (item.Upd != null)
                {
                    item.Upd.StackObjectsCount = left;
                }

                result.Changes.Add(new StashItemChange { Id = item.Id.ToString(), Count = left });
            }

            remaining -= take;
            result.Taken += take;
        }

        if (!ReferenceEquals(items, pmc.Inventory.Items))
        {
            pmc.Inventory.Items = items;
        }

        return result;
    }

    private sealed class StashRemoval
    {
        public int Taken { get; set; }
        public List<StashItemChange> Changes { get; } = new();
    }

    private static HashSet<MongoId> StashItemIds(SPTarkov.Server.Core.Models.Eft.Common.PmcData pmc)
    {
        var ids = new HashSet<MongoId>();
        if (pmc.Inventory?.Items == null || pmc.Inventory.Stash == null)
        {
            return ids;
        }

        var inTree = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            pmc.Inventory.Stash.ToString()
        };

        bool added = true;
        while (added)
        {
            added = false;
            foreach (Item item in pmc.Inventory.Items)
            {
                if (item == null || string.IsNullOrEmpty(item.ParentId) || !inTree.Contains(item.ParentId))
                {
                    continue;
                }

                if (!inTree.Add(item.Id.ToString()))
                {
                    continue;
                }

                ids.Add(item.Id);
                added = true;
            }
        }

        return ids;
    }

    private static bool LocationMatches(string raidLocation, string? requiredMap)
    {
        if (string.IsNullOrWhiteSpace(requiredMap))
        {
            return false;
        }

        return NormalizeLocation(raidLocation) == NormalizeLocation(requiredMap);
    }

    private static string NormalizeLocation(string location)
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

    private static int Clamp(int value) => Math.Clamp(value, 0, 200);

    private static string ResolveState(BattlePassChallenge challenge)
    {
        if (challenge.Completed || (challenge.Target > 0 && challenge.Progress >= challenge.Target))
        {
            return "complete";
        }

        return challenge.Progress > 0 ? "in_progress" : "not_started";
    }

    private BattlePassStatus ToStatus(BattlePassProfileState state)
    {
        DateTime now = SeasonClock.UtcNow;
        string monthlyKey = string.IsNullOrEmpty(state.SeasonId) ? SeasonClock.MonthlyKey(now) : state.SeasonId;
        DateTime seasonMonth = ParseSeasonMonth(monthlyKey, now);
        TrackProgress progress = ComputeTrackProgress(state);

        return new BattlePassStatus
        {
            SeasonId = monthlyKey,
            SeasonName = SeasonClock.SeasonName(seasonMonth),
            SeasonThemeId = catalog.ThemeFor(monthlyKey).Id,
            SeasonThemeName = catalog.ThemeFor(monthlyKey).Name,
            SeasonThemeBlurb = catalog.ThemeFor(monthlyKey).Blurb,
            DaysRemaining = SeasonClock.DaysRemainingInMonth(now),
            Tickets = state.Tickets,
            LastDailyReset = state.DailyKey,
            Revision = state.Revision,
            LastWeeklyReset = state.WeeklyKey,
            LastMonthlyReset = state.MonthlyKey,
            LastCrateSeasonId = state.LastCrateSeasonId,
            LastCrateTickets = state.LastCrateTickets,
            LastCrateGrade = CrateGradeName(state.LastCrateTickets),
            CratePreview = BuildCratePreview(state.Tickets, monthlyKey),
            Challenges = state.Challenges,
            Shop = state.Shop,
            Debug = catalog.Config.DebugGrants,
            GrantAmount = Math.Clamp(catalog.Config.GrantAmount, 1, 100),
            DailyRerollCost = Math.Max(0, catalog.Config.DailyRerollCost),
            DailyRerollsLeft = RerollsLeft(state.DailyRerolls, catalog.Config.DailyRerollCost, catalog.Config.DailyRerollMax),
            WeeklyRerollCost = Math.Max(0, catalog.Config.WeeklyRerollCost),
            WeeklyRerollsLeft = RerollsLeft(state.WeeklyRerolls, catalog.Config.WeeklyRerollCost, catalog.Config.WeeklyRerollMax),
            XpDaily = Math.Max(0, catalog.Config.XpDaily),
            XpWeekly = Math.Max(0, catalog.Config.XpWeekly),
            XpMonthly = Math.Max(0, catalog.Config.XpMonthly),
            TicketsEarnedSeason = state.TicketsEarnedSeason,
            TicketsSpentSeason = state.TicketsSpentSeason,
            ChallengesCompletedSeason = state.ChallengesCompletedSeason,
            DailyCompletedSeason = state.DailyCompletedSeason,
            WeeklyCompletedSeason = state.WeeklyCompletedSeason,
            MonthlyCompletedSeason = state.MonthlyCompletedSeason,
            XpEarnedSeason = state.XpEarnedSeason,
            LifetimeTicketsEarned = state.LifetimeTicketsEarned,
            LifetimeTicketsSpent = state.LifetimeTicketsSpent,
            LifetimeChallengesCompleted = state.LifetimeChallengesCompleted,
            LifetimeXpEarned = state.LifetimeXpEarned,
            LastSeasonId = state.LastSeasonId,
            LastSeasonName = string.IsNullOrEmpty(state.LastSeasonId)
                ? ""
                : SeasonClock.SeasonName(ParseSeasonMonth(state.LastSeasonId, now)),
            LastSeasonTicketsEarned = state.LastSeasonTicketsEarned,
            LastSeasonChallengesCompleted = state.LastSeasonChallengesCompleted,
            Premium = state.Premium,
            PremiumCost = Math.Max(0, catalog.Config.PremiumCostRoubles),
            TrackXp = Math.Max(0, state.TrackXp),
            TrackLevel = progress.Level,
            TrackMaxLevel = progress.Max,
            TrackXpIntoLevel = progress.Into,
            TrackXpForLevel = progress.Needed,
            Track = BuildTrackStatus(state, progress.Level),
            Cache = catalog.CacheFor(monthlyKey)
                .Select(item => new CratePreviewItem
                {
                    Name = item.Name,
                    Tpl = item.Tpl,
                    Count = Math.Max(1, item.Count),
                    Preset = item.Preset
                })
                .ToList(),
            SpinCost = Math.Max(0, catalog.Config.SpinCost),
            Wheel = wheel.Wedges(catalog.ThemeFor(monthlyKey).Id)
                .Select(item => new WheelWedgeStatus
                {
                    Id = item.Id,
                    Label = item.Label,
                    Weight = item.Weight
                })
                .ToList()
        };
    }

    private static int RerollsLeft(int used, int cost, int max)
    {
        if (cost <= 0 || max <= 0)
        {
            return 0;
        }

        return Math.Max(0, max - used);
    }

    private readonly record struct ChallengeSnap(
        int Progress,
        bool Completed,
        bool Claimed,
        string Name,
        string Category,
        int Target,
        int TicketReward);

    private static Dictionary<string, ChallengeSnap> SnapshotChallenges(BattlePassProfileState state)
    {
        var snapshot = new Dictionary<string, ChallengeSnap>(StringComparer.Ordinal);
        foreach (BattlePassChallenge challenge in AllChallenges(state))
        {
            if (string.IsNullOrEmpty(challenge.InstanceId) || snapshot.ContainsKey(challenge.InstanceId))
            {
                continue;
            }

            snapshot[challenge.InstanceId] = new ChallengeSnap(
                challenge.Progress,
                challenge.Completed,
                challenge.Claimed,
                challenge.Name,
                challenge.Category,
                challenge.Target,
                challenge.TicketReward);
        }

        return snapshot;
    }

    private RaidEndResult ToRaidEndResult(
        BattlePassProfileState state,
        bool duplicate,
        Dictionary<string, ChallengeSnap>? before = null,
        int ticketsBefore = 0,
        bool monthlyBonusAlreadyClaimed = true)
    {
        var updates = new List<RaidChallengeUpdate>();
        if (!duplicate && before != null)
        {
            foreach (BattlePassChallenge challenge in AllChallenges(state))
            {
                if (string.IsNullOrEmpty(challenge.InstanceId)
                    || !before.TryGetValue(challenge.InstanceId, out ChallengeSnap previous))
                {
                    continue;
                }

                bool progressed = challenge.Progress != previous.Progress;
                bool completedNow = challenge.Completed && !previous.Completed;
                bool claimedNow = challenge.Claimed && !previous.Claimed;
                if (!progressed && !completedNow && !claimedNow)
                {
                    continue;
                }

                updates.Add(new RaidChallengeUpdate
                {
                    InstanceId = challenge.InstanceId,
                    Name = challenge.Name,
                    Category = challenge.Category,
                    PreviousProgress = previous.Progress,
                    Progress = challenge.Progress,
                    Target = challenge.Target,
                    Completed = challenge.Completed,
                    TicketsEarned = claimedNow ? Math.Max(0, challenge.TicketReward) : 0,
                    XpEarned = claimedNow ? XpForCategory(challenge.Category) : 0
                });
            }
        }

        int monthlyBonus = 0;
        int monthlyBonusXp = 0;
        if (!duplicate && !monthlyBonusAlreadyClaimed && state.MonthlyBonusClaimed)
        {
            monthlyBonus = Math.Max(0, catalog.Config.MonthlyBonus);
            monthlyBonusXp = Math.Max(0, catalog.Config.XpMonthlyBonus);
        }

        return new RaidEndResult
        {
            Duplicate = duplicate,
            TicketsEarned = duplicate ? 0 : Math.Max(0, state.Tickets - ticketsBefore),
            MonthlyBonus = monthlyBonus,
            XpEarned = updates.Sum(update => update.XpEarned) + monthlyBonusXp,
            MonthlyBonusXp = monthlyBonusXp,
            Updates = updates,
            Status = ToStatus(state)
        };
    }

    private int TrackXpForCategory(string category)
    {
        return category switch
        {
            "daily" => Math.Max(0, catalog.Config.TrackXpDaily),
            "weekly" => Math.Max(0, catalog.Config.TrackXpWeekly),
            "monthly" => Math.Max(0, catalog.Config.TrackXpMonthly),
            _ => 0
        };
    }

    private bool GrantTrackRewards(MongoId sessionId, BattlePassProfileState state)
    {
        IReadOnlyList<TrackTier> tiers = TrackFor(state);
        if (tiers.Count == 0)
        {
            return false;
        }

        int reached = ComputeTrackProgress(state).Level;
        bool mailed = false;
        foreach (TrackTier tier in tiers)
        {
            if (tier.Level > reached)
            {
                break;
            }

            if (state.TrackFreeClaimed < tier.Level)
            {
                mailed |= DeliverTrackReward(sessionId, state, tier, premium: false);
                state.TrackFreeClaimed = tier.Level;
            }

            if (state.Premium && state.TrackPremiumClaimed < tier.Level)
            {
                mailed |= DeliverTrackReward(sessionId, state, tier, premium: true);
                state.TrackPremiumClaimed = tier.Level;
            }
        }

        return mailed;
    }

    private bool DeliverTrackReward(MongoId sessionId, BattlePassProfileState state, TrackTier tier, bool premium)
    {
        TrackReward? reward = premium ? tier.Premium : tier.Free;
        if (reward == null)
        {
            return false;
        }

        if (reward.Tickets > 0)
        {
            AddEarned(state, reward.Tickets);
        }

        if (string.IsNullOrWhiteSpace(reward.Tpl))
        {
            return false;
        }

        string lane = premium ? "premium" : "free";
        string name = RewardName(reward);
        try
        {
            shopDelivery.Deliver(
                sessionId,
                new BattlePassShopOffer
                {
                    Id = $"track-{tier.Level}-{lane}",
                    Name = name,
                    Tpl = reward.Tpl,
                    Count = Math.Max(1, reward.Count),
                    Preset = reward.Preset
                },
                $"Battle Pass track level {tier.Level} ({lane}): {name}. Collect this from Messages.");
            return true;
        }
        catch (Exception exception)
        {
            logger.Error($"[BattlePass] track reward failed level={tier.Level} {lane}: {exception.Message}");
            return false;
        }
    }

    private List<TrackTierStatus> BuildTrackStatus(BattlePassProfileState state, int reached)
    {
        var rows = new List<TrackTierStatus>();
        foreach (TrackTier tier in TrackFor(state))
        {
            rows.Add(new TrackTierStatus
            {
                Level = tier.Level,
                Xp = Math.Max(1, tier.Xp),
                Reached = reached >= tier.Level,
                Free = ToRewardStatus(tier.Free, claimed: state.TrackFreeClaimed >= tier.Level, locked: false),
                Premium = ToRewardStatus(tier.Premium, claimed: state.TrackPremiumClaimed >= tier.Level, locked: !state.Premium)
            });
        }

        return rows;
    }

    private static TrackRewardStatus? ToRewardStatus(TrackReward? reward, bool claimed, bool locked)
    {
        if (reward == null)
        {
            return null;
        }

        return new TrackRewardStatus
        {
            Name = RewardName(reward),
            Tpl = string.IsNullOrWhiteSpace(reward.Tpl) ? null : reward.Tpl,
            Count = Math.Max(0, reward.Count),
            Tickets = Math.Max(0, reward.Tickets),
            Preset = reward.Preset,
            Claimed = claimed,
            Locked = locked
        };
    }

    private static string RewardName(TrackReward reward)
    {
        if (!string.IsNullOrWhiteSpace(reward.Name))
        {
            return reward.Name;
        }

        if (reward.Tickets > 0)
        {
            return reward.Tickets == 1 ? "+1 ticket" : $"+{reward.Tickets} tickets";
        }

        return reward.Tpl ?? "Reward";
    }

    private TrackProgress ComputeTrackProgress(BattlePassProfileState state)
    {
        IReadOnlyList<TrackTier> tiers = TrackFor(state);
        int max = tiers.Count == 0 ? 0 : tiers[^1].Level;
        int remaining = Math.Max(0, state.TrackXp);
        int level = 0;
        foreach (TrackTier tier in tiers)
        {
            int gap = Math.Max(1, tier.Xp);
            if (remaining >= gap)
            {
                remaining -= gap;
                level = tier.Level;
            }
            else
            {
                return new TrackProgress(level, remaining, gap, max);
            }
        }

        int cacheXp = Math.Max(0, catalog.Config.TrackCacheXp);
        if (level >= max && max > 0 && cacheXp > 0)
        {
            return new TrackProgress(level, remaining % cacheXp, cacheXp, max);
        }

        return new TrackProgress(level, 0, 0, max);
    }

    private bool GrantOverflowCaches(MongoId sessionId, BattlePassProfileState state)
    {
        int cacheXp = Math.Max(0, catalog.Config.TrackCacheXp);
        if (cacheXp <= 0)
        {
            return false;
        }

        int overflow = OverflowAfterTrack(state);
        int pending = (overflow / cacheXp) - Math.Max(0, state.TrackCachesClaimed);
        if (pending <= 0)
        {
            return false;
        }

        List<(string Tpl, int Count, bool Preset)> contents = catalog.CacheFor(state.SeasonId)
            .Where(item => !string.IsNullOrWhiteSpace(item.Tpl))
            .Select(item => (item.Tpl, Math.Max(1, item.Count), item.Preset))
            .ToList();
        if (contents.Count == 0)
        {
            return false;
        }

        int send = Math.Min(pending, 4);
        bool mailed = false;
        for (int i = 0; i < send; i++)
        {
            int number = state.TrackCachesClaimed + 1;
            if (!shopDelivery.DeliverMail(
                    sessionId,
                    $"Battle Pass cache {number}. Extra pass XP after the track mailed this kit. Collect it from Messages.",
                    contents))
            {
                break;
            }

            state.TrackCachesClaimed = number;
            mailed = true;
        }

        return mailed;
    }

    private int OverflowAfterTrack(BattlePassProfileState state)
    {
        int remaining = Math.Max(0, state.TrackXp);
        foreach (TrackTier tier in TrackFor(state))
        {
            int gap = Math.Max(1, tier.Xp);
            if (remaining < gap)
            {
                return 0;
            }

            remaining -= gap;
        }

        return remaining;
    }

    private void StampBaselines(IEnumerable<BattlePassChallenge> challenges, MongoId sessionId)
    {
        AccountSnapshot? snapshot = null;
        foreach (BattlePassChallenge challenge in challenges)
        {
            if (challenge == null || !IsAccountChallenge(challenge.Type))
            {
                continue;
            }

            snapshot ??= ReadAccount(sessionId);
            challenge.Baseline = BaselineFor(challenge.Type, snapshot.Value);
        }
    }

    private bool ApplyAccountProgress(BattlePassProfileState state, MongoId sessionId)
    {
        if (!AllChallenges(state).Any(challenge => challenge != null && !challenge.Completed && IsAccountChallenge(challenge.Type)))
        {
            return false;
        }

        AccountSnapshot snapshot = ReadAccount(sessionId);
        bool changed = false;
        foreach (BattlePassChallenge challenge in AllChallenges(state))
        {
            if (challenge == null || challenge.Completed || !IsAccountChallenge(challenge.Type))
            {
                continue;
            }

            int next = Math.Min(challenge.Target, Math.Max(0, BaselineFor(challenge.Type, snapshot) - challenge.Baseline));
            bool complete = next >= challenge.Target;
            if (challenge.Progress == next && challenge.Completed == complete)
            {
                continue;
            }

            challenge.Progress = next;
            challenge.Completed = complete;
            challenge.State = ResolveState(challenge);
            changed = true;
        }

        return changed;
    }

    private AccountSnapshot ReadAccount(MongoId sessionId)
    {
        var pmc = profileHelper.GetPmcProfile(sessionId);
        if (pmc == null)
        {
            return default;
        }

        int hideout = 0;
        if (pmc.Hideout?.Areas != null)
        {
            foreach (var area in pmc.Hideout.Areas)
            {
                if (area != null)
                {
                    hideout += Math.Max(0, area.Level ?? 0);
                }
            }
        }

        int quests = 0;
        if (pmc.Quests != null)
        {
            foreach (var quest in pmc.Quests)
            {
                if (quest != null && quest.Status == QuestStatusEnum.Success)
                {
                    quests++;
                }
            }
        }

        long sales = 0;
        if (pmc.TradersInfo != null)
        {
            foreach (var info in pmc.TradersInfo.Values)
            {
                if (info == null)
                {
                    continue;
                }

                sales += Convert.ToInt64(info.SalesSum);
            }
        }

        return new AccountSnapshot(hideout, quests, sales);
    }

    private static int BaselineFor(string type, AccountSnapshot snapshot)
    {
        long value = type switch
        {
            "HideoutUpgrade" => snapshot.HideoutLevels,
            "QuestComplete" => snapshot.QuestsTurnedIn,
            "TraderSold" => snapshot.TraderSales,
            _ => 0
        };

        return (int)Math.Clamp(value, 0, int.MaxValue);
    }

    private static bool IsAccountChallenge(string? type)
    {
        return type is "HideoutUpgrade" or "QuestComplete" or "TraderSold";
    }

    private readonly record struct AccountSnapshot(int HideoutLevels, int QuestsTurnedIn, long TraderSales);

    private readonly record struct TrackProgress(int Level, int Into, int Needed, int Max);

    private int XpForCategory(string category)
    {
        return category switch
        {
            "daily" => Math.Max(0, catalog.Config.XpDaily),
            "weekly" => Math.Max(0, catalog.Config.XpWeekly),
            "monthly" => Math.Max(0, catalog.Config.XpMonthly),
            _ => 0
        };
    }
}
