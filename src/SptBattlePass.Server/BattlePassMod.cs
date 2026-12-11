using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SptBattlePass.Server.Services;

namespace SptBattlePass.Server;

[Injectable(TypePriority = OnLoadOrder.PostLoad)]
public class BattlePassMod(
    ISptLogger<BattlePassMod> logger,
    ChallengeCatalog catalog,
    ItemHelper itemHelper,
    LocationTable locationTable,
    ShopDelivery shopDelivery,
    SaveServer saveServer) : IOnLoad
{
    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        CatalogValidator.Run(catalog, itemHelper, logger);
        foreach (var profile in saveServer.GetProfiles())
        {
            if (shopDelivery.ArrangePendingRewards(profile.Key) > 0)
            {
                await saveServer.SaveProfileAsync(profile.Key, cancellationToken);
            }
        }
        var maps = catalog.Daily.Select(template => template.Map)
            .Concat(catalog.Weekly.Select(template => template.Map))
            .Concat(catalog.Monthly.Select(template => template.Map));
        List<string> unavailable = PlayableMaps.Unavailable(locationTable, maps);
        if (unavailable.Count > 0)
        {
            logger.Info("[BattlePass] challenges on unavailable maps will not roll: " + string.Join(", ", unavailable));
        }
        logger.Info("[BattlePass] loaded. Routes: /client/battlepass/status, /client/battlepass/raidend, /client/battlepass/buy, /client/battlepass/grant, /client/battlepass/reroll, /client/battlepass/handover, /client/battlepass/premium");
        logger.Info("[BattlePass] Fika: each player's session keeps its own tickets. Host this server mod; every player needs the client plugin.");
    }
}
