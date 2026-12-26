namespace SentinelHub.Ecosystem;
public sealed record Component(string Id, string Name, string SettingsCommand, string Purpose, string? DiagnosticsCommand = null);
public sealed record Dependency(string Id, string Name, string[] Aliases, string Uses, string Purpose, string? Probe = null);
public static class Catalog
{
    // The signed-off local directory owns the allowlist even when a companion is absent.
    public static readonly Component[] Components = SentinelCore.Ipc.HubDirectory.Entries
        .Select(e => new Component(e.Id, e.Name, e.Command, e.Description)).ToArray();
    public static readonly Dependency[] Dependencies =
    [
        new("MappingTheRealm", "MappingTheRealm", ["MappingTheRealm"], "S Rank Sentinel, Sentinel Train, Sentinel Leves, Sentinel Workshop, Sentinel Azure, Sentinel Atlas, Sentinel Exchange", "Provides routes for Sentinel movement and optional Atlas previews. Exchange travels through Workshop.", "MappingTheRealm"),
        new("AutoDuty", "AutoDuty", ["AutoDuty"], "Sentinel Azure", "Optional dungeon traversal. AutoDuty 0.0.0.409 requires vnavmesh separately. This is an indirect dependency."),
        new("Lifestream", "Lifestream", ["Lifestream"], "S Rank Sentinel, Sentinel Workshop, Sentinel Azure", "Optional world and inn travel.", "Lifestream.IsBusy"),
        new("Questionable", "Questionable", ["Questionable"], "Sentinel Azure", "Optional Blue Mage quest support."),
        new("GatherBuddyReborn", "GatherBuddy Reborn", ["GatherBuddyReborn"], "Sentinel Workshop", "Optional gathering automation."),
        new("BossMod", "BossMod", ["BossMod","BossModReborn"], "S Rank Sentinel, Sentinel Train", "Movement and combat for selected modes."),
        new("WahTools", "WahTools", ["WahTools","Wah Tools"], "Sentinel Scheduler", "Optional fishing forecasts and fishing integration."),
        new("AutoPvPSeriesGrind", "Auto PvP Series Grind", ["AutoPvPSeriesGrind","AutoPvPSeriesGrinder"], "Sentinel Scheduler", "Optional PvP activity between fishing windows."),
        new("Penumbra", "Penumbra", ["Penumbra"], "Sentinel Prism", "Check for overlapping UI modifications in Prism."),
        new("Aetherment", "Aetherment", ["Aetherment"], "Sentinel Prism", "Check for overlapping UI modifications in Prism."),
        new("Artisan", "Artisan", ["Artisan"], "Sentinel Workshop", "Avoid running two crafting controllers."),
        new("Splatoon", "Splatoon", ["Splatoon"], "Sentinel HUD", "Optional visual danger integration; response does not prove geometry availability.", "Splatoon.IsLoaded"),
        new("HuntAlerts", "HuntAlerts", ["HuntAlerts"], "S Rank Sentinel", "Optional report provider. Current public SRank keeps direct Faloop dormant."),
        new("SonarPlugin", "Sonar", ["SonarPlugin", "Sonar"], "S Rank Sentinel, Sentinel Train", "Optional hunt report provider."),
    ];
    public static Component? Find(string id) => Components.FirstOrDefault(c => c.Id == id);
}
