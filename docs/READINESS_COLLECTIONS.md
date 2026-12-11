# Readiness and Minions

## Readiness

Open Sentinel Hub and select **Readiness**. Each character reminder starts disabled. Expand a check to enable it and set its thresholds or trigger conditions. Its status remains visible in Hub when an alert is dismissed or snoozed.

| Check | What Hub observes |
| --- | --- |
| Equipment repair | Lowest condition and equipped repairable pieces at the warning threshold. Defaults are 25% warning and 10% critical. A raw condition of zero identifies broken gear. |
| Food | The local Well Fed status, its remaining duration when available, and selected duty, ready check, or countdown triggers. Open world alerts are scoped to encounters or preparation signals. |
| Tank stance | The current tank action and status, effective synced level, unlock state, duty context, and observed party tanks. With other-tank suppression enabled, incomplete multiple-tank observations suppress alerts conservatively. |
| Materia extraction | Equipped extraction-eligible items at 100% spiritbond after the local extraction action is unlocked. |
| Inventory | Free slots across the four main bags. |
| Armoury chest | Free slots by equipment category, using the configurable free-slot threshold for each category. |
| Job stone | An unlocked job for the character's current combat class in selected duty types with an effective level of at least 30. |

Alerts share a compact window. The **Options** menu can dismiss a condition until it clears, snooze it for 5, 15, 30, or 60 minutes, ignore the current duty instance, ignore the current login, or disable the reminder. Dismissal, snoozes, and scope ignores live in memory. Disabled reminders and appearance settings persist in the normal Hub configuration. The window supports drag positioning, locking, independent window and card opacity, scale, colours, icons, duration, and a visible-alert limit. Preview uses sample warnings. Optional tones follow the system notification mixer.

**Party Readiness** has independent visibility triggers and settings. The party roster is local to the current client. Hub reads food and stance from a matching loaded actor. An unloaded member, missing actor identity, or unavailable status list shows **Unavailable**. Expiring food is separate from active and missing food. Filters affect the displayed rows, and the summary still counts unknown observations. Manual opening permits inspection even with automatic missing-food filters enabled. The duration setting controls when the window hides.

The duty trigger uses the current bound duty, territory and duty data after a short load grace period. A new visit to the same duty uses a new scope. Ready check uses observed awaiting-response entries for the current party in the active ready check agent. Countdown uses the typed countdown agent's visible active state. These signals depend on what the local client observes. A brief or unavailable signal can be missed. Hub samples active status checks at 750 ms and inventory at four seconds. Disabled reminders and a disabled party window leave live readiness reads idle.

## Minions

Use the **Minions** tab alongside **Mounts**. Search by minion name or acquisition text. Filter by ownership, favourites, expansion, category and market eligibility. Details list game-sheet rewards, crafting, vendor and exchange records where available, and attributed community source facts where matched. Shop gates and event availability can change. Tradeability describes the unlock item and carries no market price information.

Ownership comes from the active character's local companion unlock state. Collection data loads in bounded batches when the tab is visible and refreshes after a local unlock or character change. The browser model and query support additional collection types. Minions use their own provider and preferences.

**FFXIV Collect**, by Sera Fae / Raelys and contributors, provides public non-commercial acquisition metadata. Hub requests the unauthenticated English minion catalogue when that tab is open and source fetching is enabled. The local cache is refreshed after seven days, with one automatic attempt per session and a one-minute minimum between manual attempts. Local game data and the last valid cache remain usable on a service failure. Hub sends no character, party or account identifiers. Only identity, patch, market eligibility, sourced acquisition facts and a release-evidence flag are cached. The public response can include future entries. Hub uses a positive public collection signal as release evidence after checking both the row ID and English name against the installed client. The aggregate percentage is discarded. Character ownership always comes from the game. Unconfirmed entries stay outside the progress denominator unless owned on the active character. Rare newly released entries can remain unconfirmed until evidence is available. Historical event rewards can count as released even if their event has ended.

- [FFXIV Collect developer API](https://ffxivcollect.com/api/docs)
- [FFXIV Collect minion endpoint](https://ffxivcollect.com/api/minions?language=en)
- [Source reuse and attribution](../THIRD_PARTY_NOTICES.md)

## Validation

Automated tests exercise thresholds, food and stance classification, duplicate suppression, the four snoozes, duty and login scopes, persistence, party visibility rules, unknown statuses, source parsing, future and unconfirmed entries, filters and progress. Native ImGui fixtures cover appearance preview, compact layout and existing Hub pages at multiple scales and both themes. The public FFXIV Collect endpoint returned the expected JSON schema during release preparation.

Supervised in-game checks are still needed for native observations.

1. Try low-condition and broken gear, then repair and confirm the warning can re-arm. Verify low armoury categories, nearly full bags and a fully spiritbonded item.
2. Enter and re-enter the same duty. Confirm food and repair entry warnings, duration thresholds and duty-only ignores. Run a ready check and a countdown from another client.
3. Test each tank job, a level sync below stance unlock, a duty with another tank's stance enabled and an intentional off-tank. Test a synced class with its job unlocked and a legitimate low-level class.
4. Compare Party Readiness with the in-game party list. Check out-of-range or other-zone members, food expiration, stance and automatic visibility. Confirm user settings after a restart.
5. Compare Minions with the active character's Minion Guide. Switch characters, acquire a minion, check a filtered source and load the page with source fetching offline.
