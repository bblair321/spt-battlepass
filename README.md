# SPT Battle Pass

Combination mod for **SPT 4.1.x**: daily / weekly / monthly challenges → paper tickets → a prize wheel, shown on a Character / inventory tab (not a trader).

## Install

Requires **SPT 4.1.x** (built against 4.1.4).

1. Download `SPT-BattlePass-0.6.0.zip` from [Releases](https://github.com/bblair321/spt-battlepass/releases).
2. Extract into your SPT folder so you get:
   - `SPT_Runtime/user/mods/com.bblai.battlepass/`
   - `BepInEx/plugins/com.bblai.battlepass/`
3. Restart **SPT.Server** and the game.

Fika: put the **server** mod on the host and the **client** plugin on every player (including headless).

## Loop

- 3 dailies, 3 weeklies, 3 monthlies rolled per period (UTC day / ISO week / calendar month).
- Completing challenges also fills a **30-level track**, about one level a day. Each UTC month can load a different **season theme** (early / mid / late wipe kits). Free rewards always pay; premium rewards unlock after a **750,000 ₽** stash purchase (once per month). The three dailies are 30 pass XP, and each level costs 25, so a normal day clears one level. A weekly (25) or monthly (60) cleared the same day clears another. Pass XP after level 30 mails a season cache every 200 XP.
- Tickets live on the profile, not in stash.
- The **wheel** spends tickets on one spin (default 5). The server picks a category, then one item from the live item database, including modded items, and mails it to **Messages → SYSTEM**. Landing on a prize plays a short fanfare and fireworks behind the panel.
- Unspent tickets at month rollover convert to a leftover crate mailed to SYSTEM. More leftover tickets unlock a better crate (consolation kit → supply crate → stash crate → season cache). The Season tab previews what your current tickets would convert to if the month ended now.
- Challenges never appear in vanilla Tasks.

## Layout

```
src/SptBattlePass.Server   SPT user/mods DLL + db JSON
src/SptBattlePass.Client   BepInEx plugin
```

## Requirements

- SPT 4.1.4 (or another 4.1.x)
- .NET 10 SDK
- Game install at `D:\SPT` (override with `/p:SptInstallPath=...`)

## Build

```powershell
dotnet build SptBattlePass.sln -c Release
```

Release builds copy:

- Server → `D:\SPT\SPT_Runtime\user\mods\com.bblai.battlepass\`
- Client → `D:\SPT\BepInEx\plugins\com.bblai.battlepass\`

Restart **both** the SPT server and the game after a build. Copy fails if `SPT.Server` is still running.

## In game

- Open **Character** (Gear / Health / Skills / Tasks). **BATTLE PASS** is the extra tab on the right, with a punched-ticket icon (not the Weekend Drops crate). Ticket count is in the panel header.
- **Challenges**, **Track**, **Wheel**, **Season**, and **Settings** are the five views. Esc, Close, or a click on the dim backdrop dismisses the panel. Each view keeps its own scroll position. Challenges lists in-progress first and dims completed cards.
- **Track** is a free/premium reward ladder. Pass XP is separate from PMC XP. Buying premium mid-month mails premium rewards for levels you already reached. Item rewards go to **Messages → SYSTEM**.
- **Wheel** costs `spinCost` tickets (default 5, about one day of dailies). The ring animates to the category the server already chose. Weapons arrive as the default preset. Ammo arrives as a stack. Quest items, money, dogtags, magazines, weapon mods, and secure containers stay off the wheel. Hover the prize icon for a quick inspect.
- **Season** tracks this month’s completions, tickets earned/spent, leftover-crate mail, and lifetime totals. The header bar is monthly-challenge progress (`1 / 3`).
- After a raid, a left-side card on the results screen lists what moved and tickets earned.
- In raid, a top-right widget shows live progress. **F8** toggles it. **F6** opens the panel from the hideout or menus. Both keys rebind under **Settings**. Finishing a challenge pops a toast. **PIN** a challenge on the Challenges tab to keep it at the top of the widget even on the wrong map. Turn the widget, toasts, raid-results card, and UI sounds on or off under **Settings**.

## Catalog

Edit JSON under `db/` (copied next to the server DLL):

- `daily.json` / `weekly.json` / `monthly.json` — challenge pools
- `crate.json` — season-end crate. Crate rows can set `"minTickets"` so that item only appears when leftover tickets reach that band. The prize wheel does not read `shop.json`; it uses the live item database. `shop.json` remains in the catalog and is unused by the wheel.
- `db/themes/<id>/` — optional monthly kits (`shop.json`, `track.json`, `crate.json`, `theme.json`, plus `daily.json` / `weekly.json` / `monthly.json` and `cache.json`). `config.json` `seasonThemes` maps `yyyy-MM` to a theme id (`2026-11` → `mid-wipe`). A month with no mapping cycles early-wipe, mid-wipe, and late-wipe by calendar month. A theme with no challenge file uses the root pool. `cache.json` is the kit mailed for extra pass XP after the last level.
- `track.json` — 30-level free/premium rewards, one level for each day of the month. `"xp"` is the pass XP needed for that level (25). A reward is `"tickets": N` and/or an item `{ "name", "tpl", "count", "preset?" }`. Further pass XP fills the next cache (`trackCacheXp`, default 200).
- `config.json` — `debugGrants`, `grantAmount`, `catalogVersion`, `spinCost` (tickets per wheel spin, default 5), reroll costs/limits, challenges per set, monthly bonus, XP per completed daily/weekly/monthly (`xpDaily` / `xpWeekly` / `xpMonthly`) plus `xpMonthlyBonus` when every monthly is done. Pass-track XP is `trackXpDaily` (10) / `trackXpWeekly` / `trackXpMonthly` / `trackXpMonthlyBonus`. `trackCacheXp` is the overflow XP that mails one cache. Premium costs `premiumCostRoubles` (stash roubles). Set any XP field to `0` to disable it. Bump `catalogVersion` when you change the shop so live profiles restock instead of merging old offers. The server logs unknown item tpls on load. Early-wipe spins lean toward ammo, meds, and hideout items. Late-wipe spins lean toward weapons, armor, and rare barter.

Completing a challenge grants **PMC XP** immediately at raid end (not mail). In-raid toasts preview that XP; the raid-results card shows the confirmed amount. Vanilla Tarkov UI sounds play on panel open/close, buys, rerolls, toasts, and raid feedback.

Daily reroll costs **1 ticket** (3 max per day). Weekly reroll costs **2** (1 max per week). You can't reroll a set after any challenge in that set is complete. **Debug → Enabled** in the BepInEx config menu shows **TEST TASK**, **GRANT**, and **UNLOCK (DEBUG)** on the pass. Leave it off for normal play. `debugGrants` in `config.json` still turns those tools on without the BepInEx switch.

## Notes

- Ticket edits in `user/profileData/<id>/com.bblai.battlepass.json` need a **server restart** (profile data is cached). Prefer the GRANT button.
- New challenge rows appear on the next daily / weekly / monthly reset, or when you reroll that set. A set already rolled keeps its pool until then. Each rolled set prefers mixed types (kill / extract / loot). Weekly and monthly sets can also include one account objective. Weapon-class challenges (`KillWeapon`, `KillScavsWeapon`, `KillPmcsWeapon`, `HeadshotWeapon`) use Tarkov `WeapClass` values like `pistol`, `smg`, `shotgun`, `assaultRifle`, `assaultCarbine`, `sniperRifle`.
- `HideoutUpgrade`, `QuestComplete`, and `TraderSold` measure hideout levels, quests turned in, and roubles sold to traders. Progress starts when the challenge is rolled, and it updates when the pass is opened or a raid is reported. These do not appear on dailies.
- `KillMelee` / `KillGrenade` count lethal melee and grenade/explosion kills.
- `SurviveNight` / `SurviveDay` use the raid's time of day. Any challenge can also set `"timeOfDay": "night"` or `"day"`.
- `FindInRaid` counts FIR items of `"tpl"` you extract with (you keep them). `FindInRaidCategory` counts FIR items under a parent (`"parent": "medkit"` / `electronics` / `barter` / `meds` / `drugs` / `building` / `info`, or a raw parent tpl). `HandOver` is a **TURN IN** on the challenge card and removes items from stash.
- `KillBoss` uses `"boss": "killa"` (also `tagilla`, `bully` for Reshala, or a full `bossKilla` role).
- `ExtractNamed` uses `"extract": "Dorms V-Ex"` (or `ZB-1011`, etc.) and, when `"map"` is set, only counts on that map. The exit name is the extract point you leave through. A map challenge only rolls when that location is enabled and has a scene, so unfinished maps such as Terminal and Labyrinth are skipped. A challenge already rolled on an unavailable map is replaced the next time the server builds your pass.

## Fika / coop

The pass is per player, not per squad. Your kills and extracts go to **your** tickets.

- Install the **server** mod on the SPT host (the machine running `SPT.Server`).
- Install the **client** plugin on every player, including a Fika headless client.
- Headless does not show the tab or report raids for the dedicated profile.
- Teammate kills do not count as PMC / scav challenge kills.
- Settings → **COOP** shows whether this instance is solo, Fika host, Fika client, or headless.

Joiners talk to the host SPT over the same `/client/battlepass/*` routes as solo. If a teammate is missing the client plugin, they will not see the tab and their raids will not count.
