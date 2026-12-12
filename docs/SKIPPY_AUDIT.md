# Skippy source audit and Quest Convenience coverage

Reviewed [Skippy 2.3.0.0 source](https://github.com/BoxuChan/Skippy/tree/c93c5d79bb460b8ea4d53a6ebc80818763265038) and its [API 15 manifest in Hako](https://raw.githubusercontent.com/BoxuChan/Hako/main/repo.json) against Hub main at `fffb2ec73dc18dffb0ce4e42e49ba7f6f03014eb`. Puni.sh is the alternate distribution source. Repository and package metadata differ on licensing. The repository has an [MIT license](https://github.com/BoxuChan/Skippy/blob/c93c5d79bb460b8ea4d53a6ebc80818763265038/LICENSE), while the [project declares AGPL-3.0-or-later](https://github.com/BoxuChan/Skippy/blob/c93c5d79bb460b8ea4d53a6ebc80818763265038/Skippy/Skippy.csproj). Hub uses the audit as a reference and incorporates no Skippy code, assets, signatures, packages or IPC dependency. Skippy uses Dalamud.NET.Sdk 15 and ECommons. Hub adds no packages.

## How Skippy works

| Area | Source finding |
| --- | --- |
| Forced MSQ playback | `SigHooks.cs` and `Exemptions.cs` redirect a native ContentDirector script function. With a matching territory and enabled duty, the detour returns immediately. `Skippy.cs` resolves two addresses that `SigHooks.cs` patches as part of enabling skipping. The standard Hub dialog path cannot replicate this. |
| First views | The `UIState.IsCutsceneSeen` detour reports true in enabled MSQ territory, even when the original would report false. The additional global seen override has its own setting. A duty completion flag alone does not verify an individual scene was seen. |
| Duty matching | `Territory.cs` identifies Castrum Meridianum (1043), The Praetorium (1044) and The Porta Decumana (1048). `MSQRoulette.cs` lets users enable the category with exemptions or select individual duties. `ResolveManaged` uses territory and intended use to route hooks and leave Frontline and Rival Wings alone. |
| Premade detection | `Skippy.cs` checks the `CfPop` content row (15, 16 or 830 for direct entry, 0 treated as roulette) and local party length. A zero row is insufficient evidence of the specific roulette. `AllowUndersized` is a content capability and cannot establish the player's selected queue settings. The Auto-Party flow can rewrite and save the MSQ preference on entry and exit. |
| Lifecycle and compatibility | Initial setup and territory changes refresh hooks and patches. Disposal tears them down. Both writes use fixed restoration values, and the MSQ and Gold Saucer paths attempt independent hooks at the same signature. A signature match establishes an address, but cannot verify the call contract, the current bytes or ownership of a modified location on its own. |
| Networking | `Skippy.cs`, `SigHooks.cs` and Auto-Party use Google Apps Script services for party checks, tester/developer status and skip research. Reporting uses character-derived hashes, party tokens and activity data. `RepositoryClient` and About also fetch remote manifests and assets. `IPC.cs` is a separate local Dalamud interface exposing settings and categories. |

## Scope shipped in Hub

The standard service continues to use the game-provided skip callback and verifies the live prompt against the cutscene agent's addon ID. The new local confirmation setting preserves automatic confirmation for existing users. Turning it off leaves Hub-requested prompts for the player. Turning it off during a pending request releases confirmation. Re-enabling it applies to future requests.

Hub uses the existing plugin discovery cache to pause only its cutscene actions while Skippy is loaded. The TextAdvance, YesAlready and Sentinel HUD handoff paths keep their existing behaviour. The release adds no hook, patch, party detection, identifier, background task or network request. The CI privacy check scans the Quest Convenience source for common network APIs and endpoints. Hub installation and catalog updates remain separate.

## Validation before any advanced release

Forced MSQ cutscenes and four-player activation require a controlled game build and supervised duty runs. A future native implementation would need to establish the current function's calling convention and exact scene identity, verify original bytes and competing hooks before any change, preserve first views, and restore only state it owns. Premade activation needs a fresh entry matched to an eligible queue and four-player group, a local compatibility confirmation if requested, and temporary state that is cleared on cancellation, zone exit, logout or unload. Party compatibility cannot be inferred from roster size.

- In each of Castrum Meridianum, The Praetorium and The Porta Decumana, exercise a previously viewed forced scene, a protected first view and a disabled duty selection. Verify duty progression and normal barriers with a party member still watching.
- Check an eligible full premade via roulette and direct entry, an unrelated roulette, a cancelled queue, a changed party and a partial premade. Treat unrestricted entry as a distinct case. Confirm saved preferences survive each run.
- Verify runtime entry, exit, logout, reload, signature mismatch and conflict with Skippy on the current client. Check dormant overhead through Hub's existing instrumentation.
- For the standard release, exercise a supported skip in both confirmation modes, cancel it, switch confirmation off while a prompt is pending, and verify dialogue choices and reward selection. Checks in a real game client remain outstanding.

Other categories remain outside this release. Skippy routes world and quest scenes through a general script hook, NPC Custom Talk and submarine scenes through script hooks and workshop checks, Gold Saucer through intended-use and territory filters, and companion feeding through its own native hook. Cosmic Exploration and large-scale content share broad intended-use/script conditions. Inn, Ocean Fishing and Crystalline Conflict use separate or shared native detours with additional risks. Each needs independent scene identification, current-client validation and confirmation that progression and choices are preserved. Frontline, Rival Wings and other PvP modifications are outside this work.
