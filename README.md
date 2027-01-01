# Sentinel Hub

## Obstacle recovery · 0.24.0.2

Open `/shub movement` and expand **Routes and recovery**. Choose **Character defaults** or select S Rank, Train, Workshop, Azure or Leves and turn on **Use independent settings**. The updated movement plugins can check alternative ground paths around a blockage. **Fly over blocked routes** starts enabled. Turn it off to keep recovery on the ground. Turning off independent settings restores inheritance.

Under `/shub navigation` → **Travel preferences**, keep **Automatic recovery** enabled and allow at least one retry. With optimization enabled, check **Automatic path recovery**, **Automatic stuck recovery** and **Prefer flying over ground travel**. An explicit restriction on mounts, flight or landing still applies. Each route owner checks its own movement permissions. Flight requires a suitable outdoor route, unlocked flight, a landing point and being out of combat. Leves also has its own **Fly over blocked routes** switch.

The navigation screen, movement dashboard and live monitor show **Recovering from an obstacle** when the owner reports that state. Pause or cancel through the navigation screen. Save and restore settings with **Backups and Profiles**. Hub observes movement and forwards controls to the plugin running the route.

## Movement and diagnostics · 0.24.0.1

The scope selector shows the options each route actually uses. Guidance, preview and scheduling clients explain which plugin controls travel. Exchange supports monitoring its approved external teleport. Inactive override values are preserved.

Movement Performance compares observed route duration, retry counts and broad failure categories. Timing requires a matched start and confirmed arrival for the same route. A missed sample, route change or pause can prevent a timing observation.

Open Navigation and choose a section using the selector at the top. The original owner controls and MappingTheRealm dependency checks remain on **Navigation and ownership**.

| Command | Use |
| --- | --- |
| `/shub movement` | Set character defaults or an independent copy for a particular movement client. Turn off the override to inherit defaults again. |
| `/shub speed` | View live speed and activate the floating monitor. Adjust the background, compact mode, lock, click-through, displayed rows and filters. Unlock to move and resize. |
| `/shub mileage` | Compare manual and automated distance, moving speed, captured delays, arrivals and recovery signals by client and period. |
| `/shub navigation` | Review ownership and movement status. Test MTR, pause the owning route, stop participating clients, edit travel limits or save a profile copy. |

The observer samples local character positions roughly ten times a second using actual elapsed time. It continues with Hub closed. No movement provider, automation or lease is required. Current speed is in 3D yalms per second. Moving averages use distance divided by moving time. Loading, zone changes, elapsed gaps over 1.25 seconds, native forced-movement conditions and implausible position jumps reset the baseline. Small unflagged displacements can look like ordinary motion. Walking is an estimate based on speed. Manual includes keyboard, controller, autorun and unreported movement. An active Sentinel path or external handoff identifies automated travel. A reserved lease alone does not establish that a player action came from automation.

The optional floating monitor starts off. Its settings and position are saved per character. Existing installations inherit the previous navigation configuration on the first visit for each character. Under **Backups and Profiles**, use a local slot or associate a copy with a selected Sentinel Profiles entry. Loading for review changes the draft. Review and apply under **Travel preferences**. A profile copy does not start a route. Enabling a setting only affects clients that implement that decision. Navigator constraints, manual input checks, job requirements, mount preferences, duty and spending policies remain in effect.

**Movement Performance** keeps session totals, 62 daily buckets per active character and lifetime aggregates locally. The active character selects the journal. Previous periods are compared when enough history is available. Session-only totals restart on login or reload. Disable recording to retain the live reading without new totals. Data includes distance, moving and idle time, movement mode averages, known gate and load time, reported arrival and failure changes, recovery counts and observed mount transitions. Time from mounting to flight only includes a takeoff within six seconds. Teleports require a sampled teleport cast followed by travel. Missing samples and unavailable metrics are not inferred from a gil change or a kill. Brief transitions between samples may be missed. Exact travel savings, gil spent, interaction delays and failure coordinates are not recorded.

**Dashboard** offers the Movement preset plus individual cards and Quick Launch actions. Navigation's **Native UI Diagnostics** panel reads the installed Prism summary on demand. Private mode hides destination and issue text. The local `SentinelHub.Movement.Live.v1` reading is available to compatible clients while diagnostics are enabled and privacy is off. This feed includes status, owner, provider, buffs, measured speed, remaining distance and stationary time without coordinates, actor names or identifiers. Position samples stay in memory.

The Windows tests exercise simulated frame rates, discontinuities, route transitions, counting, settings restoration, dashboard actions, floating controls and independent native ImGui rendering. Verify actual travel in game before relying on movement timing or intervention reports. Test walking, Sprint into Jog, manual controller and autorun, a mount and flight, teleportation, pause and resume during a route, character switching and a saved overlay after reload.

## Sentinel Hub 0.23.1.1 · HUD visibility and contrast reports

Open **Appearance → HUD elements** to check the player, cast or XP component. Expand the HUD module editor to inspect live visibility and adjust global scale, opacity and native window priority with the updated HUD. Use **Appearance → UI Coverage → Text contrast risks** with Prism 0.2.3.1 to scan game layouts and generate a local report. These estimates can help find hard-to-read labels, even in windows that are closed.

## Appearance controls in 0.23.1.0

Open **Appearance → Class Swap** or `/shub swap` to edit the running Classy Sentinel panel, including its background opacity. Use **Appearance → Native FFXIV Appearance → Text contrast** for Prism readability. Each editor operates on the owning plugin. Shared HUD elements, plugin overrides and theme synchronization keep their existing controls.

Optional ecosystem control center for MarshalTitan Sentinel plugins. Open with `/shub`; export sanitized diagnostics with `/shub export`.

## Shared HUD appearance

Open **Appearance → HUD elements** or use `/shub hud`. You can also search for HUD elements, pin a dashboard card, or open the editor from **Health → Review HUD rendering conflicts**. The same editor is available in Prism and HUD.

1. Search for an element such as **Cast bar borders**, expand it and review the current renderer. Automatic prefers an active supported HUD replacement. Native FFXIV keeps the game’s original presentation. Prism styles native elements. Supported HUD replacements also offer Sentinel HUD and Combined.
2. Preview the colors, opacity and other supported settings. Choose whether this component follows the theme or keeps its own overrides. Turning off Prism styling leaves gameplay visibility preferences intact. HUD-specific layout tools require a running copy of Sentinel HUD.
3. Save a preset before a larger change. To include your choices in a profile, open **Profiles and backups**, select a profile, attach **HUD elements and rendering**, and review in Sentinel Profiles. Existing Prism and achievement tracker backups remain separate.

Shared settings belong to the current character. A renderer that is missing or disabled cannot draw a replacement. Check the status on the affected component and select an available mode or enable the corresponding plugin. Native write approval still belongs to Prism.

## Shared appearance and production controls · 0.22.0.0

In **Appearance → Synchronize settings**, choose **Preview 85% / compact / 80%** and check the override list. Choose **Apply fields to all** or select individual plugins under **Delivery and individual overrides**. Enable **Continuous sync** to keep the shared values through profile changes. Compact spacing and your theme are independent. Use **Native FFXIV Appearance** for global Prism options and **HUD elements** for component overrides.

| Open from Hub | What to check |
| --- | --- |
| `/shub sync` | Goals sync status, pending counters, automatic reading and retry controls |
| `/shub vendors` and `/shub shopping` | Exchange search results and shopping list |
| `/shub budgets` | Workshop material sources, purchase permissions, spending limits and travel for this character |
| `/shub workshop` and `/shub leveling` | Active queue, recovery, linked Leves orders and targets |

New orders use Automatic sourcing. Purchases start disabled. Use Workshop 0.4.0.1 or later for resumed Leves orders. Check unresolved receipts before trying another purchase. See the [release guide](https://github.com/MarshalTitan/Sentinel/blob/main/docs/PRODUCTION_AND_APPEARANCE.md) for supported shop types, routes and verification limits.

## Leves and production

Open **/shub production**, **/shub leveling**, **/shub batches** or **/shub workshop**. Hub displays the current character’s Leves, Workshop and Scheduler controls using the running plugins. Install or update the corresponding plugin if its controls are unavailable. Queuing selections adds them to Leves for review. It never starts a run. Each plugin retains its own settings and checks before any action.

**Customize** offers live allowance, target, delivery, inventory, production and schedule cards. Open a card to inspect or change its underlying settings. The **Leves and leveling** layout groups related shortcuts. Save a layout before applying a preset to preserve a custom selection. Unavailable readings clear when a provider unloads or a character changes.

## Navigation · 0.20.0.1

Open **/shub navigation**, **More → Navigation** in Obsidian, or search for MTR. **Customize** adds a Navigation dashboard card or Quick Launch shortcut. **Health**, **Plugins** and **Active Workflows** also link to Navigation.

1. If [MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm) is missing, use **Copy Puni.sh repository** in Health, Plugins or Navigation to add `https://love.puni.sh/ment.json` to Dalamud and install version 2.0 or later. Installed copies show **Open Settings** instead. Enable or update the provider in Dalamud if prompted.
2. Use **Test connection**. Release and IPC versions are checked separately. Allow the initial mesh build to complete, then check ground and flight readiness for the territory.
3. Review the reported owner, workflow, travel mode, pending requests, distance and recovery attempts. Only participating clients can respond to commands. Hub rechecks the route before dispatch. It asks each Sentinel owner to stop through its own caller context. No provider-wide stop is sent.
4. Edit **Travel preferences** and apply them. Participating plugins refresh defaults periodically in this game process. Shared MTR travel honors the chosen options for supported calls. Setting a maximum cost disables paid travel on those calls because MTR cannot enforce an exact per-trip cap. Leave -1 to inherit. Existing plugin-specific spending limits, hunt tolerances, flight choices, combat rules and Lifestream paths remain separate.
5. **Backups and Profiles** saves the applied defaults locally for this character or associates a separate backup with the selected Sentinel Profiles profile. Load the draft, review it and explicitly apply it to change the shared defaults. Restoring preferences does not start routes.
6. Review failures in Notifications or use **Open Rewind** to prepare a local capture. **Copy navigation report** omits raw destination and provider text. Rewind gives a longer history of sanitized transitions when recording is enabled.

Updated Sentinel clients use MTR directly. Atlas previews are optional. Exchange delegates travel to Workshop. Keep vnavmesh enabled when using [AutoDuty 0.0.0.409](https://github.com/erdelf/AutoDuty/blob/0.0.0.409/AutoDuty/IPC/IPCSubscriber.cs) for dungeon traversal. This external controller checks the plugin by name. Hub itself can run without MTR. Closing or unloading Hub does not cancel another plugin's route.

## Native FFXIV appearance

Use `/shub prism` or open **Appearance → Native FFXIV Appearance**. Install **Sentinel Prism** separately to enable its controls. The first activation after a new build requires confirmation in Prism. Check its compatibility message and preview the supported effects before enabling them. You can select a native theme, adjust opacity or quality, follow the Sentinel theme, manage presets and restore the original interface here. Choose **Advanced Prism settings** to manage individual surfaces.

**Appearance → Sentinel Plugin Appearance** (`/shub themes`) still edits the Sentinel windows. Prism owns global native settings and write approval. Hub edits shared HUD preferences through SentinelCore. Add Prism to a dashboard or Quick Launch under Customize. Its settings command is `/sprism`.

## Install or update

In **Dalamud Settings → Experimental → Custom Plugin Repositories**, add `https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json` if needed. Open `/xlplugins`, search for **Sentinel Hub** and install or update it. The package includes its SentinelCore libraries. Install the companions you want separately from the same catalog.

Start with `/shub plan` to choose a time budget and preferences. Use `/shub workflows` to check which plugins can start, pause, resume or stop a task. Review a plan before approving any action.

## Appearance and Theme Manager

Run `/shub liquid` to preview **Prism / Liquid Crystal** in Sentinel windows. You can also find it in **Appearance → Sentinel Plugin Appearance**. Choose **Apply** to keep individual plugin preferences, or choose **Apply to All Plugins** and **Confirm** for one matching look. To try it on just a few windows, check them under **Plugins** and choose **Apply to selected**.

The preset works without installing Prism. To match the game interface too, open `/shub prism` with Sentinel Prism installed and choose **Liquid Crystal**. The plugin preview leaves the game settings untouched. If you already enabled **Follow Sentinel theme**, applying a plugin theme also updates Prism’s palette.

Use `/shub themes`, `/shub appearance` or open **Appearance**. Choose a built-in or saved preset and try its controls in the preview. Editing the preview does not change any active window. **Apply** updates the global theme while keeping overrides. **Apply to All Plugins** clears individual overrides after confirmation. **Cancel** discards the draft and **Reset** previews Obsidian.

- **Plugins** lets you check one or more targets, including Hub. Use **Apply to selected** to give them their own appearance and **Restore selected to global** to make them follow Hub again. A named button beneath a plugin previews its override.
- **Presets** saves a copy. Choose an existing custom preset in the theme selector to update, rename, duplicate or delete it. Copy a cosmetic JSON export or import one from the clipboard for review. **Restore factory defaults** clears custom presets and overrides after confirmation.
- **Colours** shows contrast estimates. **Layout** controls visual quality, sizing, spacing, glass and opacity. **Motion** controls transitions and reduced motion. Choose Performance for solid surfaces and minimal effects. Frost diffusion uses lightweight layers without capturing the game frame.

Existing selections stay local until you apply a shared preference. Supported plugins retain their last applied appearance when Hub is unavailable. Install the updated version of each companion to use the shared controls.

### Supervised checks

Open Hub, Goals and a floating Treasure Maps queue together. Preview Crystal, cancel, then apply Imperial globally. Give Goals its own appearance and test Restore. Check the next login, a Hub reload and a session with Hub disabled. Check Party Readiness and a synthetic death recap, compact and large text, hover and minimized windows. Export and reimport a preset and compare all settings. Inspect frame time separately with multiple clients if available.

## Dashboard layouts

Choose Obsidian, Crystal, Liquid Crystal or Imperial in Appearance and open **Dashboard → Customize**. Your earlier cards and shortcuts become Home. Select Crafting, Hunting, Fishing or Daily Tasks to start from an activity preset. Enter a unique name and choose **Save as copy** to keep a custom preset.

Add a module or registered plugin, drag titles to change their order, or use Up and Down. Standard and Tall fit one column. Wide and Large span two. Narrow windows use a single column. Set up to twelve Quick Launch shortcuts for each layout. Preview leaves the saved layout untouched. **Save layout** applies the draft, including edited presets. Cancel drops it. Reset restores the selected preset.

Every registered plugin remains visible when missing or disabled. Review its optional integration states on Plugins. A click checks availability again before opening settings. Previews cannot dispatch actions. Each plugin keeps its own permissions and automation controls.

Add **Sentinel Azure** as a Blue Mage dashboard card or Quick Launch shortcut. When Azure is loaded, the shortcut opens `/sazure`. The Plugins page shows availability for MappingTheRealm, Lifestream and Questionable. Hub checks Questionable through the installed plugin list only.

Workshop can report a protected Grade 8 Dark Matter quantity. Automatic repairs require the normal Hub setting and enough additional material for every eligible damaged piece.

## Floating windows and plugin status

Use the title slider on Treasure Maps, Party Readiness, notifications or a death recap to
adjust that window independently. Ctrl+click enters a percentage. The same value appears in
the corresponding settings panel. Treasure map and notification card opacity stay separate.
Use minus to minimize and plus to restore. Background tracking continues while minimized.

The Plugins and Health pages show loaded plugins in emerald. Optional missing and disabled
plugins remain neutral. Check each status and explanation for paused automation, unsupported
health checks and version differences. The owning plugin determines which dependencies its
active mode requires.

## Companion cards in 0.15.0.0

Open **Dashboard → Customize** in Obsidian, Crystal or Imperial. Add any of the following cards or choose the same plugins as Quick launch shortcuts. Use **Up** and **Down** to reorder, **Remove** to hide, and **Save layout** to keep the change. Existing layouts and theme preferences carry over. **Reset layout** in the editor returns to the original four cards and shortcuts. Preview is read-only.

| Plugin | Command | Card |
| --- | --- | --- |
| Sentinel Rewind | `/srewind` | Recent warning and error counts, recording state and Capture Issue |
| Sentinel Duo | `/sduo` | Partner availability and suggested shared activity from the latest shared snapshot |
| Sentinel Goals | `/sgoals` | Up to two pinned goals, progress and today's gains |
| Sentinel Inventory | `/sinventory` | Free slots, cleanup candidates and low supply count |
| Sentinel Spoils | `/sspoils` | Maps opened, portals, clears and pooled gil |
| Sentinel Farms | `/sfarms` | Active farm clears, wipes and reviewed drops |
| Sentinel Reset | `/sreset` | Confirmed tasks and time until the daily reset |

With **Treasure Maps** enabled, Spoils can request the current queue size and the rank of your deciphered map. The read-only local endpoint `Sentinel.SentinelHub.Treasure.v1` returns `count|rank` with rank zero when there is no current map, or an empty string when the queue is unavailable. It excludes names, locations and chat. Party flags and map queue changes do not establish ownership, portal outcomes or loot. Confirm those details in Spoils.

Click a card to open its plugin. **Capture Issue** requests a local preview in Rewind. Review the capture there before exporting. In Duo, enable **Expose availability and suggested activity to local plugins** to show shared information. Availability reflects the imported snapshot and can expire. A plugin that is missing or disabled stays listed under **Plugins** without running its command.

Enable **Share warnings with Hub Readiness** in Inventory and configure supply limits. Hub shows low supplies in Readiness, Treasure Maps and Plugins. A gold marker on the Readiness card or a Maps, Scheduler or Train shortcut shows where to check before leaving. Hover for details. Warnings are advisory and never start an action.

**Up next** reads the Big Fish window from Sentinel Scheduler 0.1.1.3 or later. It shows minutes until opening, **Open** or **Busy**. Missing or stale forecasts show **Unavailable**. The card never starts a session.

Hub requests summaries from loaded plugins only while their cards are visible. It checks each requested channel at most once every two seconds and clears the session cache on a character or territory change. Summary text stays out of Hub settings and diagnostic exports. Optional local Core signals describe accepted queue changes, health transitions, faults, readiness requests and ongoing extraction or inventory transfers. Goals counts newly queued map entries, including accepted party flags. Restoring a removed entry grants no new progress. A removal alone cannot establish that a treasure hunt succeeded.

## Readiness and Minions

Under **Readiness**, configure character reminders, the Party Readiness overlay and optional automatic self-repair, materia extraction, meals and main-tank stance. Each action starts off. Browse native minion ownership and acquisition details from **Mount Collection → Minions**. See [settings, data sources and in-game checks](docs/READINESS_COLLECTIONS.md).

## Treasure Maps · 0.24.0.5

In Hub or the floating queue, click the location to open its flag. **Next Map** opens the first flag. Hover over **Teleport** for a destination and quoted fare. Clicking **Teleport** requests travel to the closest eligible attuned aetheryte on that map. Normal gil costs may apply. Hub checks your applied travel settings and leaves the entry queued. Teleport alone works independently of MappingTheRealm.

Choose **… → Teleport + Fly** on a map for one trip, or turn on **Treasure Maps → Queue settings → Fly after teleport** to make it the main button. With flight enabled, **… → Teleport only** still works. MappingTheRealm handles flight after arrival. In the same zone, Hub skips the teleport and flies directly. **Stop flight** ends the route, even while the destination is loading. Hub leaves digging and completion to you.

On **Thief's Maps**, hover over **Teleport + Fly** to check for an underwater destination. Hub uses the matching treasure spot's depth to request a dive. You can also start while swimming or diving. This requires diving unlocked and MappingTheRealm with underwater navigation. Hub stops at the spot and leaves portal entry to you.

Adds an optional Treasure Maps page and independent floating queue: deciphered-map location detection, Party/CrossParty flags (Alliance opt-in, automatic capture blocked in PvP), exact saved map variants, Open/Next, explicit one-click Party flag sharing, Complete with brief Undo, Delete/reorder and character-scoped unfinished queues. Enable the module in Treasure Maps; upgrades leave it Off. Share restores the selected flag without opening the world map and submits `/p <flag>` through the native chat box; if submission binding is unavailable after flag restoration, Hub prepares the command for manual sending. See [implementation, performance, API/license audit and live checks](docs/TREASURE_MAPS.md). Native detection and real chat/map behavior remain pending supervised validation; automated tests do not certify them.

The floating Modern 2 window uses its full body width for the queue, with a shorter header and no outer border or navigation rail. Both queue views place Next Map beside the heading and map links beside their owners when space permits, wrapping at narrow widths. Adjust floating background and map card opacity independently (20–100%) in Treasure Maps. Drag links or use More to reorder floating entries; routine action notices remain in Hub only. Saved geometry, Undo and existing actions are preserved.

HUD visuals and camera, SRankSentinel, ClassySentinel, SentinelProfiles and SentinelRelay work independently of Hub. Anti-AFK and Quest Convenience are owned by Hub after HUD 0.8.5.0. The quest utility does not enable plugins or apply profiles. Treasure travel requires a separate click. Retired projects are not listed or probed by Hub.

0.8.0.1 corrects the native treasure-display binding: the first release matched an unrelated UI helper, so deciphering did not identify or open the location. The corrected call and handler ABI were checked offline against game build 2026.10.16.0000.0000. Existing queues, settings and dormant performance behavior are preserved.

0.8.0.2 makes the floating queue's title-bar X close and remember the window state. Hub returns to Show Floating Queue, and the same button can reopen it. Queue contents and saved window geometry are preserved.

0.8.1.0 gives both queue views the same per-entry controls, visible Up/Down arrows and readable native More menus. The floating queue shows every unfinished entry in its scroll area. Reordering uses the existing shared, persisted queue; Next Map follows the first entry. Complete/Undo, decipher detection, sharing, X close and performance scheduling are preserved.

## Control center and utilities

Dashboard, Plugins, Health, Profiles, Utilities, Mount Collection, Fashion Accessories, Player Inspector, Recent Activity, Diagnostics, Appearance and About. Inventory comes from public Dalamud installed-plugin interfaces. Loaded means enabled in Dalamud, not gameplay-ready or automation-enabled. Verified read-only dependency IPC covers MappingTheRealm, Lifestream, RotationSolverReborn and Splatoon.

Consumer settings use a fixed source-verified command allowlist; some consumers toggle their windows. Disabled/missing/restricted components have unavailable actions. No consumer assembly dependency or private reflection.

Profiles selected/last-applied/drift and Relay runtime connectivity remain **unknown unless a compatible optional provider responds**. Public versions are a dated explicit catalog fetch in Hub 0.7. Consumers remain authoritative.

**0.2.0.0 adds default-OFF Anti-AFK.** Hub uses the existing HUD timer behavior: one synchronous check every 10 seconds, resetting finite inactivity timers above 30 seconds. It generates no input, movement or chat. Compatible loaded HUD 0.8.4.6+ must acknowledge ownership before Hub writes; installed legacy/unknown HUD blocks Hub. Optional versioned primitive IPC prevents duplicate owners and preserves HUD's original preference. Import copies that single preference only on explicit click. HUD 0.8.4.6/0.8.4.7 can resume their saved preferences when Hub stops; HUD 0.8.5.0 has no fallback engine and leaves actions off.

**0.3.0.0 adds default-OFF Quest Convenience**, with explicit import, preserved ordinary-dialogue/manual-choice behavior, contextual cutscene skipping and reward selection. Compatible loaded HUD 0.8.4.7+ must acknowledge ownership. HUD retains its original quest preferences. Its fallback engine was removed in 0.8.5.0 after scoped replacement acceptance. See [Quest acceptance](docs/QUEST_CONVENIENCE_MIGRATION.md).

**0.3.1.0** clarifies compatibility with HUD **0.8.5.0**: disabling Hub turns these utility actions off. Update Hub first, then HUD. Existing Hub opt-ins and native algorithms are unchanged. See [cleanup acceptance and rollback](docs/UTILITY_CLEANUP.md). Latency/Weaving follows as the default-OFF 0.4.0.0 module below.

## Live and development installations — 0.3.1.1

Dashboard and Plugins prefer the non-development installation when Dalamud exposes both copies of the same plugin, even if the live copy is disabled. Version and loaded/restricted state come from that same copy; version uses Dalamud's effective installed version. Open settings checks that chosen copy again. A development-only installation is labeled explicitly. Versions are not pinned to catalog values.

The user reported PASS for the Hub 0.3.1.0 / HUD 0.8.5.1 cleanup checklist, with this separate SRank inventory correction requested. Utility runtime/settings, HUD and SRank gameplay are unchanged. [Focused check](docs/LIVE_DEV_DISCOVERY.md).

## Latency / Weaving — 0.4.0.0

Default **Off**; optional **Measure only** and **Compensate** modes. Independently implemented, bounded correction of own instant-action response delay with a fixed 40 ms buffer and 250 ms maximum correction. Typed hooks forward original calls exactly once. Cast-time actions/long locks, packets, cooldowns and action selection are unchanged.

Known loaded NoClippy and XivAlexander runtime/loader detection blocks this module, including identifying exports in renamed proxies. Unknown native checks pause it. Off, logout, death, transition, mode/territory change or unload clears pending work and releases hooks. Native setup/contention faults require Off before retry. Only typed state and bounded numerical measurements are exported; no action/actor IDs, module paths or packet text.

[In-game proving procedure, limits and rollback](docs/LATENCY_WEAVING.md). Actual game-hook correctness and felt weaving improvement remain unverified until that gate passes. Other NoClippy features such as status prediction are outside this module.

## Dependencies and build

To rebuild an installed version, open the [release tags](https://github.com/MarshalTitan/SentinelHub/tags) and check out `v` followed by the four-part version shown in Dalamud. Use the dependency files and [validation workflow](.github/workflows/build.yml) from that tag.

Use Windows, .NET 10 and Dalamud API 15. The [dependency manifest](sentinelcore-packages.json) records the SentinelCore commit, package URLs and SHA-256 digests. ZIP validation checks bundled DLL bytes against these packages. Use Git and a fresh PowerShell 7.4+ session in a disposable Windows development environment. The preparation scripts download the current Dalamud developer files into the user’s XIVLauncher dev directory and replace existing files there. The sample below supplies the temporary paths normally set by Actions. Close the session after testing. For a historical build, check that the available Dalamud files still match the tagged SDK.

```powershell
$ErrorActionPreference = "Stop"
$env:RUNNER_TEMP = [System.IO.Directory]::CreateTempSubdirectory().FullName
$env:GITHUB_ENV = Join-Path $env:RUNNER_TEMP "github-env.txt"
./.github/scripts/Prepare.ps1
$env:DALAMUD_ICON_FONT = Join-Path $env:RUNNER_TEMP "FontAwesomeFreeSolid.otf"
./.github/scripts/Prepare-AntiAfk-Fixture.ps1
./.github/scripts/Prepare-Quest-Fixture.ps1
dotnet restore SentinelHub.csproj --locked-mode
dotnet run --project tests/SentinelHub.Tests.csproj -c Release
./.github/scripts/Test-QuestPrivacy.ps1
dotnet build SentinelHub.csproj -c Release --no-restore
dotnet run --project tests/UiTests/SentinelHub.UiTests.csproj -c Release
./.github/scripts/Validate-Package.ps1 -PackagePath bin/Release/SentinelHub/latest.zip
```

Cloud CI restores locked packages, runs policy tests and native ImGui rendering tests, builds the installable ZIP and checks its contents. See [architecture](docs/ARCHITECTURE.md) and [validation](docs/VALIDATION.md).

Publication is a main push containing `[publish-live]` after CI passes. Assets are immutable; source/tag/version and public ZIP are verified before shared distribution. Child workflows never write central repo.json.

## Mount Collection — 0.5.1.0

Independent passive local-game database with search/sort, current-character unlocks, names/icons/seats/actions/BGM, an attributed 356-mount acquisition snapshot, gil-shop prices/requirements, detailed exchange costs, official source/store links, market eligibility and six independently authored expansion trial/meta tracks. Release expansions use matched community introduction patches, with coverage/mismatched identities shown. Category filters distinguish Online Store, other paid/promotional sources and in-game methods. Current availability stays separately unverified; historical event text is retained. Totem progress uses simple verified exchanges and four loaded main bags only. Player context-menu lookup is an explicit default-OFF option; no target-info/tooltip hook or game actions.

[Data audit and provenance](docs/MOUNT_COLLECTION_METADATA.md) · [Acceptance and rollback](docs/MOUNT_COLLECTION.md). WhichMount was a behavioral README reference only; no code/CSV/resource dataset was copied. Existing utilities and Core pins are unchanged.

## Fashion Accessories — 0.6.0.0

Independent passive ornament catalog and own unlocks, with source/patch metadata, source/expansion/market/store/availability filters, explicit unknowns and retired Facewear handling. One opted-in player-identification action opens Mount or Fashion details; the current typed actor field is read on the framework thread without a hook. No API calls during collection browsing or character data persistence.

[Data/API/rights audit](docs/FASHION_ACCESSORIES_AUDIT.md) · [Supervised acceptance](docs/FASHION_ACCESSORIES.md). Current availability has separately dated evidence and remains Unknown for most entries. Existing utility/Core behavior and Mount preference remain intact.


## Coordinated operations — 0.7.0.0

This release adds Health/Dependency Doctor, sanitized diagnostics ZIPs, compatibility self-protection, Player Inspector with supported explicit loop-emote observation, and bounded Recent Activity. Barding, settings backup/restore and global pause were removed following supervised feedback. Existing Mount/Fashion page layouts/data and saved utility preferences remain intact. Core/UI stay 0.4.1.

The attributed identity-gated acquisition snapshot covers 201 unlockable emotes under the audited FFXIV Collect API reuse permission. Current availability stays Unknown. Emote identification requires matching live loop state, never arbitrary animations/poses. Plugins actions move right at roomy widths and stack below when narrow; the window remains resizable. Current HUD no longer needs utility handoff acknowledgments because it contains no native utility engines. Anti-AFK keeps lightweight 10-second timer checks, with ownership polling reduced to once per second.

See [audit and source boundaries](docs/OPERATIONS_EXPANSION.md), [supervised acceptance](docs/OPERATIONS_ACCEPTANCE.md) and [release PR](https://github.com/MarshalTitan/SentinelHub/pull/15). The focused native release gate passed on 2026-10-18 at 16:13 America/Toronto; publication and exact catalog reconciliation are tracked in the release PR.

Anti-AFK is kept to a heading and state-labeled switch, with no text/counter below it. Activity and live diagnostics are RAM-only, clear on Hub reload/game close and do not create automatic history files. Startup retires only the earlier candidate's exact recent-activity.json. Optional manual export atomically replaces one diagnostics/sentinel-diagnostics.zip; exported files intentionally survive game close. Earlier manually saved timestamp ZIPs are not deleted. Saved user preferences remain on disk normally. See the latest [scoped results and focused checks](docs/OPERATIONS_ACCEPTANCE.md).

Plugin cards on Dashboard, Plugins and Profiles now measure the real inner wrap width and omit trailing row gaps/extra height allowance. Standard Core card padding, responsive action placement and resize behavior are retained. Native regression checks bound unused bottom space and reject clipping in both themes at 1×/1.5×/2× scale, including narrow→wide→narrow resizing, action dispatch/disabled gating and the Profiles status card. This is layout-only; compact Anti-AFK and session-only activity/manual-export changes remain included.

## Published 0.7.0.0

[Immutable release](https://github.com/MarshalTitan/SentinelHub/releases/tag/v0.7.0.0) published from `8e449cd4e75001a277ffdce2ca45e725801f1293`. [Release pipeline](https://github.com/MarshalTitan/SentinelHub/actions/runs/39162571980) validates the package and compares the downloaded public ZIP against its tested CI artifact before distribution. GitHub asset metadata: SentinelHub.zip, 429065 bytes, SHA256 `7a7ded95f95e5d7fc581f7d64ca4736518c88c6e22fd7f6dfe26e0edc6e8367b` (metadata read; hash equality is checked by the pipeline). Exact child/central promotion evidence is recorded in the canonical Sentinel RELEASE_PROCESS.md and release PR.

For normal use, disable the isolated development copy, enable/update live Sentinel Hub through the existing custom repository and confirm 0.7.0.0. Saved preferences remain intact. The focused gate is closed; unreported scenarios retain their documented scope.


## 0.7.1.0 performance and Profiles

Shared inventory, dormant inactive modules, addon-driven Quest with bounded fallback, cached latency conflict checks and an authoritative Profiles overview are included in this live update. Requires Profiles 0.2.1.8 for the new overview; older builds show a clear compatibility message. Movement/camera and interaction validation remains pending. See [performance evidence and checklist](docs/PERFORMANCE_PROFILES.md).

0.8.1.1 adds icons beside More menu actions and draggable owner/location links in both queue views. Drop above or below another map to reorder, including between the two windows; the placement line previews the destination. Clicking a link opens its flag. Up/Down controls remain available. Saved queue order, Next Map, Complete/Undo and dormant processing are preserved.

0.8.2.0 refreshes both Treasure Map queues with dark rounded cards, teal accents, blue location links and icon action buttons. Wide cards place details beside actions; narrow cards stack and wrap their controls. The floating window has matching dark chrome. Presentation/layout text is cached until the queue, available width or font/style metrics change. Existing queue state, drag ordering, popups, X/Show/Hide and detection remain intact.

0.8.2.1 adopts the pinned Sentinel Core Modern 2 shell for the floating queue, matching Hub's existing header, navigation rail, midnight-navy canvas and blue/violet/teal ambient background. Dark rounded map cards, teal accents, blue links, icon buttons and responsive layouts are retained. Core minimize/expand remembers expanded geometry and the minimized preference; X and Hub Show/Hide remain synchronized. Existing Classic selection is preserved. Core/UI dependencies remain exactly 0.4.1.

## Death Recaps (0.9.0.0)

Hub's **Death Recaps** page adds local PvE review, Frontline targeter-job history through optional HUD 0.8.9.0, privacy, a compact popup and synthetic previews. Direct action details are experimental/off by default; unknown fatal attribution stays Unknown. [Evidence, settings and acceptance](docs/DEATH_RECAPS.md).

### Appearance controls

Open **Appearance** and choose a section. The plugin theme editor and Liquid Crystal preview work without Prism. Global native settings remain in Prism. Shared HUD appearance stays available through SentinelCore. The compact achievement tracker lives in Sentinel HUD, while Sentinel Goals controls its own larger window and the sharing preferences. See [the commands and backup workflow](docs/RELEASE_NOTES.md).

Hub requests settings on the framework thread while a page or dashboard card needs them. The optional endpoints are `SentinelPrism.Control.v1`, `SentinelHUD.GoalTracker.v1`, `SentinelGoals.Pins.v1` and `SentinelProfiles.Appearance.v1`. A change sends only the requested fields. If a provider stops responding, Hub will read its settings again without replaying the change.

The character backup page saves a separate, validated snapshot per component alongside the local character preferences. Restoring global settings may affect other characters. For multiple named configurations, attach each current setting group to a profile and use **Review in Profiles**. Report export writes to Prism's local directory. Goal titles, progress data, sharing consents, native write approval, scan output and character links stay out of the snapshots.

## 0.23.1.2 · Appearance

Appearance and embedded settings now pass the current window theme, scale, motion and opacity to participating controls, including nested HUD settings in Prism. Use Appearance → Synchronize to apply shared preferences or keep individual overrides.
