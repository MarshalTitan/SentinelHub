namespace SentinelHub.Ecosystem;
public sealed record Component(string Id, string Name, string SettingsCommand, string Purpose, string? DiagnosticsCommand = null);
public sealed record Dependency(string Id, string Name, string[] Aliases, string Uses, string Purpose, string? Probe = null);
public static class Catalog
{
    // Commands verified against consumer source; no free-form command input.
    public static readonly Component[] Components =
    [
        new("SRankSentinel", "S Rank Sentinel", "/sranksentinel", "S/SS hunts; detailed hunt policy stays here."),
        new("SentinelHUD", "Sentinel HUD", "/shud", "Visual HUD, awareness, camera and editor."),
        new("ClassySentinel", "Classy Sentinel", "/classysentinel config", "Gear-set launcher."),
        new("SentinelProfiles", "Sentinel Profiles", "/sprofiles", "Manual three-state plugin profiles."),
        new("SentinelRelay", "Sentinel Relay", "/srelay", "Discord/FFXIV chat bridge."),
        new("SentinelTrain", "Sentinel Train", "/strain config", "Hunt train riding and regional A-rank reports."),
        new("SentinelLeves", "Sentinel Leves", "/sentinelleves", "Selected kill-enemies battleleves."),
        new("SentinelScheduler", "Sentinel Scheduler", "/sscheduler", "Fishing forecasts and supervised sessions."),
        new("SentinelRewind", "Sentinel Rewind", "/srewind", "Local diagnostics timeline and issue capture."),
        new("SentinelDuo", "Sentinel Duo", "/sduo", "Partner availability and shared activities."),
        new("SentinelGoals", "Sentinel Goals", "/sgoals", "Pinned goals, progress and milestones."),
        new("SentinelInventory", "Sentinel Inventory", "/sinventory", "Item search, cleanup suggestions and low supplies."),
        new("SentinelSpoils", "Sentinel Spoils", "/sspoils", "Treasure chests, portals, loot and party splits."),
        new("SentinelFarms", "Sentinel Farms", "/sfarms", "Repeat runs, clear times, loot and token exchanges."),
        new("SentinelReset", "Sentinel Reset", "/sreset", "Daily and weekly checklists, timers and allowances."),
        new("SentinelHub", "Sentinel Hub", "/shub", "Optional ecosystem control center."),
    ];
    public static readonly Dependency[] Dependencies =
    [
        new("vnavmesh", "vnavmesh", ["vnavmesh"], "S Rank Sentinel, Sentinel Train, Sentinel Leves", "Movement for enabled automation; not globally required.", "vnavmesh.Nav.IsReady"),
        new("Lifestream", "Lifestream", ["Lifestream"], "S Rank Sentinel", "Optional SRank travel companion alongside native world travel.", "Lifestream.IsBusy"),
        new("Splatoon", "Splatoon", ["Splatoon"], "Sentinel HUD", "Optional visual danger integration; response does not prove geometry availability.", "Splatoon.IsLoaded"),
        new("HuntAlerts", "HuntAlerts", ["HuntAlerts"], "S Rank Sentinel", "Optional report provider. Current public SRank keeps direct Faloop dormant."),
        new("SonarPlugin", "Sonar", ["SonarPlugin", "Sonar"], "S Rank Sentinel, Sentinel Train", "Optional hunt report provider."),
    ];
    public static Component? Find(string id) => Components.FirstOrDefault(c => c.Id == id);
}

