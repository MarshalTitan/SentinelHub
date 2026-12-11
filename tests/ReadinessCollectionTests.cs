using System.Text.Json;
using SentinelHub.Collections;
using SentinelHub.Configuration;
using SentinelHub.Readiness;

internal static class ReadinessCollectionTests
{
    public static void Run(Action<string, Action> test)
    {
        test("Readiness thresholds, unknown food, content classification and level-synced tank stance", () =>
        {
            Check(ReadinessPolicy.Repair(26, 25, 10) == ReadinessSeverity.Ready);
            Check(ReadinessPolicy.Repair(25, 25, 10) == ReadinessSeverity.Warning);
            Check(ReadinessPolicy.Repair(10, 25, 10) == ReadinessSeverity.Critical);
            Check(ReadinessPolicy.Repair(0, 25, 10) == ReadinessSeverity.Critical);
            Check(ReadinessPolicy.Space(10, 10) == ReadinessSeverity.Ready);
            Check(ReadinessPolicy.Space(9, 10) == ReadinessSeverity.Warning);
            Check(ReadinessPolicy.Space(0, 10) == ReadinessSeverity.Critical);
            Check(ReadinessPolicy.Food(false, false, null, 300) == FoodState.Unknown);
            Check(ReadinessPolicy.Food(true, false, null, 300) == FoodState.Missing);
            Check(ReadinessPolicy.Food(true, true, 301, 300) == FoodState.Active);
            Check(ReadinessPolicy.Food(true, true, 300, 300) == FoodState.Expiring);
            Check(ReadinessPolicy.Food(true, true, null, 300) == FoodState.Active);
            Check(ReadinessPolicy.Classify(2, false, 1) == ReadinessContent.Dungeon);
            Check(ReadinessPolicy.Classify(4, true, 1) == ReadinessContent.Extreme);
            Check(ReadinessPolicy.Classify(5, true, 1) == ReadinessContent.Savage);
            Check(ReadinessPolicy.Classify(5, false, 3) == ReadinessContent.Alliance);
            Check(ReadinessPolicy.Classify(28, true, 1) == ReadinessContent.Ultimate);
            Check(ReadinessPolicy.Classify(21, false, 1) == ReadinessContent.DeepDungeon);
            Check(ReadinessPolicy.Classify(6, false, 3) == ReadinessContent.None);
            Check(ReadinessPolicy.Stance(19) == (28u, 79u) && ReadinessPolicy.Stance(21) == (48u, 91u)
                && ReadinessPolicy.Stance(32) == (3629u, 743u) && ReadinessPolicy.Stance(37) == (16142u, 1833u));
            Check(!ReadinessPolicy.StanceEligible(false, 90, 10, false, true, 0, false, false, false));
            Check(!ReadinessPolicy.StanceEligible(true, 9, 10, false, true, 0, false, false, false));
            Check(!ReadinessPolicy.StanceEligible(true, 90, 10, true, true, 0, false, false, false));
            Check(!ReadinessPolicy.StanceEligible(true, 90, 10, false, true, 1, true, false, true));
            Check(!ReadinessPolicy.StanceEligible(true, 90, 10, false, true, 1, false, true, true));
            Check(ReadinessPolicy.StanceEligible(true, 90, 10, false, true, 1, false, false, true));
        });
        test("Notifications announce once per condition and escalate without repeated sounds", () =>
        {
            var settings = Settings();
            var manager = new NotificationManager(settings);
            Check(manager.Observe([Signal()], 1000, 1, false));
            Check(manager.Visible.Length == 1);
            for (var i = 0; i < 20; i++) Check(!manager.Observe([Signal()], 2000 + 1000 * i, 1, false));
            Check(manager.Visible.Length == 0);
            Check(manager.Observe([Signal(ReadinessSeverity.Critical)], 25_000, 1, false));
            Check(manager.Visible[0].Reading.Severity == ReadinessSeverity.Critical);
            manager.Act(ReadinessCheck.Repair, AlertAction.Dismiss, 26_000, 1, false);
            Check(!manager.Observe([Signal(ReadinessSeverity.Unavailable)], 27_000, 1, false));
            Check(!manager.Observe([Signal(ReadinessSeverity.Critical)], 29_000, 1, false));
            Check(!manager.Observe([Signal(ReadinessSeverity.Ready)], 30_000, 1, false));
            Check(manager.Observe([Signal()], 31_000, 1, false));
            settings.MaxVisible = 1;
            settings.Rule(ReadinessCheck.Inventory).Enabled = true;
            Check(manager.Observe([Signal(), Signal(ReadinessSeverity.Critical, ReadinessCheck.Inventory)], 32_000, 1, false));
            Check(manager.Visible.Length == 1 && manager.Visible[0].Reading.Check == ReadinessCheck.Inventory);
        });
        test("Snooze durations retry the specific condition once and combat defers announcements", () =>
        {
            foreach (var (action, minutes) in new[] { (AlertAction.Snooze5, 5), (AlertAction.Snooze15, 15),
                (AlertAction.Snooze30, 30), (AlertAction.Snooze60, 60) })
            {
                var manager = new NotificationManager(Settings());
                Check(manager.Observe([Signal()], 1000, 1, false));
                manager.Act(ReadinessCheck.Repair, action, 2000, 1, false);
                var expiry = 2000 + minutes * 60_000L;
                Check(!manager.Observe([Signal()], expiry - 1, 1, false) && manager.Visible.Length == 0);
                Check(manager.Observe([Signal()], expiry, 1, false) && manager.Visible.Length == 1);
                Check(!manager.Observe([Signal()], expiry + 1, 1, false));
            }
            var settings = Settings();
            settings.Rule(ReadinessCheck.Repair).QuietInCombat = true;
            var quiet = new NotificationManager(settings);
            Check(!quiet.Observe([Signal()], 1000, 1, true) && quiet.Visible.Length == 0);
            Check(quiet.Observe([Signal()], 2000, 1, false) && quiet.Visible.Length == 1);
        });
        test("Duty epochs, login reset and permanent disable are independent", () =>
        {
            var settings = Settings();
            var manager = new NotificationManager(settings);
            Check(manager.Observe([Signal()], 1000, 1, false));
            manager.Act(ReadinessCheck.Repair, AlertAction.IgnoreDuty, 2000, 1, false);
            Check(!manager.Observe([Signal(ReadinessSeverity.Critical)], 3000, 1, false));
            Check(manager.Observe([Signal(ReadinessSeverity.Critical)], 4000, 2, false));
            manager.Act(ReadinessCheck.Repair, AlertAction.IgnoreLogin, 5000, 2, false);
            Check(!manager.Observe([Signal(ReadinessSeverity.Critical)], 6000, 3, false));
            manager.Reset();
            Check(manager.Observe([Signal()], 7000, 3, false));
            manager.Act(ReadinessCheck.Repair, AlertAction.Disable, 8000, 3, false);
            manager.Reset();
            Check(!settings.Rule(ReadinessCheck.Repair).Enabled && !manager.Observe([Signal()], 9000, 3, false));
        });
        test("Party unknowns never count as missing and loss, triggers and visibility respect preferences", () =>
        {
            var settings = new PartyReadinessOptions { Enabled = true, OnlyWhenMissing = true, OnFoodLost = true, Seconds = 5 };
            var party = new PartyReadinessSession(settings);
            PartyFoodMember own = new(1, "Local", 19, true, FoodState.Active, 700, true);
            PartyFoodMember other = new(2, "Member", 20, false, FoodState.Unknown, null, null);
            Check(!party.Observe([own, other], 1000, true, true, true) && !party.Open);
            Check(!party.Observe([own, other with { Food = FoodState.Missing }], 2000, false, false, false));
            Check(party.Observe([own, other with { Food = FoodState.Missing }], 3000, false, true, false));
            Check(!party.Observe([own, other with { Food = FoodState.Missing }], 8000, false, false, false) && !party.Open);
            Check(!party.Observe([own, other with { Food = FoodState.Active }], 9000, false, false, false));
            Check(party.Observe([own, other with { Food = FoodState.Missing }], 10000, false, false, false));
            Check(!party.Observe([own, other], 11000, false, false, false) && !party.Open);
            party.Show(12000);
            Check(party.Open && party.Manual);
            party.Observe([own, other], 13000, false, false, false);
            Check(party.Open);
            party.Reset();
            Check(!party.Open && party.Members.Length == 0);
        });
        test("Additive Readiness, window and Minions settings persist without changing legacy preferences", () =>
        {
            var old = JsonSerializer.Deserialize<HubSettings>("""{"Theme":0,"Page":16,"TreasureMaps":{"FloatingOpen":true}}""")!;
            old.Normalize();
            Check(old.Theme == 0 && old.Page == HubPage.TreasureMaps && old.TreasureMaps.FloatingOpen);
            Check(ReadinessPolicy.Checks.All(check => !old.Readiness.Rule(check).Enabled) && !old.Readiness.Party.Enabled);
            old.Readiness.Rule(ReadinessCheck.Food).Enabled = true;
            old.Readiness.Party.Enabled = true;
            old.Readiness.Window.Scale = 1.3f;
            old.Readiness.Party.Window.X = 763;
            old.Readiness.Party.Window.Locked = true;
            old.Readiness.RepairWarning = 22;
            old.Readiness.RepairCritical = 30;
            old.Minions.Favourites.Add(7);
            var restored = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(old))!;
            restored.Normalize();
            Check(restored.Readiness.Rule(ReadinessCheck.Food).Enabled && restored.Readiness.Party.Enabled);
            Check(restored.Readiness.Window.Scale == 1.3f && restored.Readiness.Party.Window.X == 763 && restored.Readiness.Party.Window.Locked);
            Check(restored.Readiness.RepairCritical == 22 && restored.Minions.Favourites.SetEquals([7u]));
        });
        test("Minion source validation, ownership, unknown tradeability, filters and confirmed totals", () =>
        {
            var records = MinionSourceParser.Parse("""
                {"results":[{"id":1,"name":"Example Pup","patch":"6.5","tradeable":false,"owned":"1.3%",
                "sources":[{"type":"Treasure Hunt","text":"Sample map drop"}]},
                {"id":2,"name":"Data Placeholder","patch":null,"sources":[]},
                {"id":3,"name":"Future Reward","patch":"7.58","owned":"0%","sources":[{"type":"Event","text":"Future Festival"}]}]}
                """);
            Check(records.Length == 2 && records[0].ReleaseConfirmed && records[0].Sources[0].Category == "Treasure map");
            Check(records[1].Id == 3 && !records[1].ReleaseConfirmed);
            try
            {
                MinionSourceParser.Parse("""{"results":[{"id":1,"name":"Duplicate","patch":"6.5"},{"id":1,"name":"Other","patch":"7.0"}]}""");
                throw new Exception("Duplicate accepted");
            }
            catch (InvalidDataException) { }
            var v = new CollectionView([
                new(1, "Example Pup", "Example Pup", 10, false, "6.5", true, records[0].Sources),
                new(2, "Example Kitten", "Example Kitten", 11, true, "7.0", true, [new("Vendor", "Sample shop", "Game data")]),
                new(3, "Local Only", "Local Only", 12, null, null, false, []),
            ], new HashSet<uint> { 1 }, "", "");
            var settings = new CollectionPreferences();
            Check(CollectionQuery.Progress(v) == (1, 2, 1));
            Check(CollectionQuery.Progress(v with { Owned = null }) == (null, 2, null));
            Check(CollectionQuery.Select(v, settings, "MAP DROP", "Endwalker", "Treasure map").Single().Id == 1);
            settings.Filter = CollectionFilter.Missing;
            Check(CollectionQuery.Select(v, settings, "", null, null).Single().Id == 2);
            Check(CollectionQuery.Select(v with { Owned = null }, settings, "", null, null).Length == 0);
            settings.Filter = CollectionFilter.Favourites;
            settings.Favourites.Add(2);
            Check(CollectionQuery.Select(v, settings, "", null, null).Single().Id == 2);
            settings.Filter = CollectionFilter.All;
            settings.Sort = CollectionSort.Favourites;
            Check(CollectionQuery.Select(v, settings, "", null, null)[0].Id == 2);
            settings.Market = MarketFilter.Untradeable;
            Check(CollectionQuery.Select(v, settings, "", null, null).Single().Id == 1);
            var fallback = v with { Entries = v.Entries.Select(e => e with { ReleaseConfirmed = false, Patch = null }).ToArray() };
            Check(CollectionQuery.Progress(fallback) == (1, 1, 0));
        });
    }

    private static ReadinessSettings Settings()
    {
        var settings = new ReadinessSettings();
        settings.Normalize();
        settings.Rule(ReadinessCheck.Repair).Enabled = true;
        return settings;
    }

    private static CheckSignal Signal(ReadinessSeverity severity = ReadinessSeverity.Warning, ReadinessCheck check = ReadinessCheck.Repair)
        => new(new(check, severity, "Fixture", Reason: 1), true, true, false);

    private static void Check(bool result)
    {
        if (!result) throw new Exception("Readiness or collection assertion failed.");
    }
}
