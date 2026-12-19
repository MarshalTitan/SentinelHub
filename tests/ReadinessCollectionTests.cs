using System.Text.Json;
using SentinelHub.Collections;
using SentinelHub.Configuration;
using SentinelHub.Readiness;
using static SentinelHub.Readiness.ReadinessActionPolicy;

internal static class ReadinessCollectionTests
{
    public static void Run(Action<string, Action> test)
    {
        test("Repair honors Workshop reserves and rejects missing or overflowing counts", () =>
        {
            if (!EnoughDarkMatter(4,4) || !EnoughDarkMatter(14,4,10) || EnoughDarkMatter(13,4,10) ||
                EnoughDarkMatter(14,4,-1) || EnoughDarkMatter(int.MaxValue,4,int.MaxValue) || EnoughDarkMatter(4,0,1))
                throw new Exception("Repair material floor");
        });
        test("Automatic actions are opt-in and persist independently of reminders", () =>
        {
            var s = JsonSerializer.Deserialize<ReadinessSettings>("{\"RepairWarning\":32}")!;
            s.Normalize();
            Check(!Enabled(s) && s.RepairWarning == 32 && !s.ExtractSaddlebags);
            s.MainTank = s.AutoStance = s.AutoFood = s.AutoRepair = s.AutoExtract = true;
            s.ExtractSaddlebags = s.RepairAtCritical = s.FoodHq = true;
            s.FoodItemId = 123;
            var saved = JsonSerializer.Deserialize<ReadinessSettings>(JsonSerializer.Serialize(s))!;
            saved.Normalize();
            Check(Enabled(saved) && MainTank(saved) && saved.AutoRepair && saved.AutoExtract && saved.ExtractSaddlebags);
            Check(FoodId(saved) == 1000123 && saved.RepairAtCritical && !saved.Reminders.Values.Any(x => x.Enabled));
            saved.StanceOffTank = true;
            saved.FoodItemId = 1000123;
            saved.Normalize();
            Check(!saved.MainTank && FoodId(saved) == 0 && !saved.FoodHq);
        });
        test("Self-repair uses selected condition, crafter level and enough Grade 8 Dark Matter", () =>
        {
            var s = new ReadinessSettings();
            Check(!RequiresRepair(s, 0) && GradeEight == 33916);
            s.AutoRepair = true;
            Check(!RequiresRepair(s, 7800) && RequiresRepair(s, 7500));
            s.RepairAtCritical = true;
            Check(!RequiresRepair(s, 3300) && RequiresRepair(s, 3000) && RequiresRepair(s, 0));
            s.RepairCritical = 100;
            Check(!RequiresRepair(s, 30000) && !RequiresRepair(s, 40500));
            Check(CanSelfRepair(90, 100) && !CanSelfRepair(89, 100) && !CanSelfRepair(0, 1));
            Check(!EnoughDarkMatter(0, 1) && !EnoughDarkMatter(1, 2) && EnoughDarkMatter(2, 2));
        });
        test("Meal quality, missing buff, strict two-minute boundary, combat and unknown data", () =>
        {
            var s = new ReadinessSettings { AutoFood = true };
            var local = new PartyFoodMember(1, "", 19, true, FoodState.Missing, null, false);
            Check(!NeedsMeal(s, local, false));
            s.FoodItemId = 92;
            Check(FoodId(s) == 92 && NeedsMeal(s, local, false) && !NeedsMeal(s, local, true));
            s.FoodHq = true;
            Check(FoodId(s) == 1000092 && !NeedsMeal(s, local with { Local = false }, false));
            Check(!NeedsMeal(s, local with { Food = FoodState.Unknown }, false));
            Check(!NeedsMeal(s, local with { Food = FoodState.Active }, false));
            local = local with { Food = FoodState.Expiring, Seconds = 120 };
            Check(!NeedsMeal(s, local, false));
            local = local with { Seconds = 119, Food = FoodState.Active };
            Check(NeedsMeal(s, local, false) && !NeedsMeal(s, local, true));
        });
        test("Food selection watches inventory only with a meal and prevents repeat consumption while status lags", () =>
        {
            var s = new ReadinessSettings { AutoFood = true };
            Check(!NeedsInventory(s) && !Enabled(s));
            s.FoodItemId = 123;
            Check(NeedsInventory(s) && Enabled(s));
            var receipt = new MealReceipt();
            Check(!receipt.AwaitingBuff(123, 0) && !receipt.AwaitingBuff(123, 4));
            receipt.Submitted(123, 4);
            Check(!receipt.AwaitingBuff(123, 4));
            Check(receipt.AwaitingBuff(123, 3) && receipt.AwaitingBuff(123, 5));
            Check(!receipt.AwaitingBuff(1000123, 7));
            receipt.Clear();
            Check(!receipt.AwaitingBuff(123, 3));
            receipt.Submitted(1000123, 1);
            Check(receipt.AwaitingBuff(1000123, 0));
            receipt.Clear();
            Check(!receipt.AwaitingBuff(1000123, 10));
            s.AutoFood = false;
            s.AutoStance = s.MainTank = true;
            Check(Enabled(s) && !NeedsInventory(s));
        });
        test("Auto stance requires Main Tank, positive sync and unlock, never uses release stance", () =>
        {
            var s = new ReadinessSettings { AutoStance = true };
            foreach (var (job, action) in new[] { (19u, 28u), (21u, 48u), (32u, 3629u), (37u, 16142u) })
            {
                var local = new PartyFoodMember(1, "", job, true, FoodState.Missing, null, false);
                s.MainTank = false;
                Check(!CanEnableStance(s, local, 10, 10, true, action));
                s.MainTank = true;
                Check(CanEnableStance(s, local, 10, 10, true, action));
                Check(!CanEnableStance(s, local, 9, 10, true, action));
                Check(!CanEnableStance(s, local, 10, 10, false, action));
                Check(!CanEnableStance(s, local, 10, 10, true, action + 1));
                Check(!CanEnableStance(s, local with { Stance = true }, 10, 10, true, action));
                Check(!CanEnableStance(s, local with { Stance = null }, 10, 10, true, action));
            }
            s.StanceOffTank = true;
            Check(!MainTank(s));
        });
        test("Open world tank stances accept level grants but never press the release action", () =>
        {
            var s = new ReadinessSettings { AutoStance = true, MainTank = true, StanceContent = ReadinessContent.Dungeon };
            Check(StanceUnlocked(0, false) && !StanceUnlocked(17, false) && StanceUnlocked(17, true));
            foreach (var job in new uint[] { 1, 3, 19, 21, 32, 37 })
            {
                var local = new PartyFoodMember(1, "", job, true, FoodState.Unknown, null, false);
                var action = ReadinessPolicy.Stance(job).Action;
                Check(CanEnableStance(s, local, 10, 10, StanceUnlocked(0, false), action));
                Check(!CanEnableStance(s, local, 9, 10, StanceUnlocked(0, false), action));
                Check(!CanEnableStance(s, local, 100, 10, true, action + 1));
                Check(!CanEnableStance(s, local with { Stance = true }, 100, 10, true, action));
            }
            var gate = new ReadinessActionGate();
            Check(!gate.Ready(28, 0, true));
            for (var i = 1; i <= 3; i++) { Check(gate.Ready(28, i * 6000, true)); gate.Submitted(i * 6000, 6000); }
            Check(gate.Paused && !gate.Ready(28, 53000, true));
            Check(!gate.Ready(28, 54000, true) && gate.Ready(28, 54750, true));
        });
        test("Idle extraction waits for a safe location and yields to combat, duties and fishing", () =>
        {
            var s = JsonSerializer.Deserialize<ReadinessSettings>("{\"AutoExtract\":true}")!;
            Check(s.ExtractSanctuaryOnly && s.ExtractIdleSeconds == 10 && !s.AutoOpenSaddlebag);
            Check(CanExtractHere(s, false, false, false, false, true, false, RodActivity.Clear));
            for (int i = 0; i < 7; i++)
                Check(!CanExtractHere(s, i == 0, i == 1, i == 2, i == 3, i != 4, i == 5,
                    i == 6 ? RodActivity.BetweenCasts : RodActivity.Clear));
            s.ExtractSanctuaryOnly = false;
            Check(CanExtractHere(s, false, false, false, false, false, false, RodActivity.Clear));
            Check(!CanExtractHere(s, false, false, false, false, false, false, RodActivity.Busy));
            Check(!CanExtractHere(s, true, false, false, false, false, false, RodActivity.Clear));
            s.AutoExtract = false;
            Check(!CanExtractHere(s, false, false, false, false, true, false, RodActivity.Clear));
            s.ExtractIdleSeconds = -1; s.Normalize(); Check(s.ExtractIdleSeconds == 2);
            s.ExtractIdleSeconds = 900; s.Normalize(); Check(s.ExtractIdleSeconds == 120);
            var clock = new ExtractionIdle();
            for (int i = 0; i < 10; i++) Check(!clock.Ready(i * 1000, 10));
            Check(clock.Ready(10000, 10));
            for (int i = 11; i <= 16; i++) clock.KeepBatch(i * 1000);
            Check(clock.Ready(17500, 10));
            clock.Reset();
            Check(!clock.Ready(18500, 10));
            Check(!clock.Ready(30000, 10));
        });
        test("Critical gear observed during a cast can use a brief safe gap after revalidation", () =>
        {
            var gate = new ReadinessActionGate();
            Check(!gate.Ready(72, 0));
            Check(gate.Ready(72, 4000) && !RepairAllowed(false, RodActivity.Busy, true));
            Check(gate.Ready(72, 4750) && RepairAllowed(false, RodActivity.BetweenCasts, true));
            gate.Submitted(4750, 15000);
            Check(!gate.Ready(72, 5500) && !gate.Ready(0, 6250));
            Check(!gate.Ready(72, 13000) && !gate.Ready(73, 13750));
        });
        test("Only critical repairs may run between casts and never during combat or a catch", () =>
        {
            var s = new ReadinessSettings { AutoRepair = true, RepairWarning = 25, RepairCritical = 10 };
            Check(RequiresRepair(s, 7500) && !RequiresRepair(s, 7500, true));
            Check(RequiresRepair(s, 3000, true) && RequiresRepair(s, 0, true));
            Check(RepairAllowed(false, RodActivity.Clear, false) && RepairAllowed(false, RodActivity.BetweenCasts, true));
            Check(!RepairAllowed(false, RodActivity.BetweenCasts, false) && !RepairAllowed(false, RodActivity.Busy, true));
            foreach (var state in Enum.GetValues<RodActivity>()) Check(!RepairAllowed(true, state, true));
            s.AutoRepair = false;
            Check(!RequiresRepair(s, 0, true));
        });
        test("Extraction needs eligible gear, room and verified saddlebag slots", () =>
        {
            Check(Extractable(10000, false, 1, true) && !Extractable(9999, false, 1, true));
            Check(!Extractable(10000, true, 1, true) && !Extractable(10000, false, 0, true));
            Check(!Extractable(10000, false, 1, false));
            var s = new ReadinessSettings { AutoExtract = true };
            Check(!CanTransfer(s, false, true, 2, true));
            s.ExtractSaddlebags = true;
            Check(CanTransfer(s, false, true, 2, true) && !CanTransfer(s, true, true, 2, true));
            Check(!CanTransfer(s, false, false, 2, true) && !CanTransfer(s, false, true, 1, true));
            Check(!CanTransfer(s, false, true, 2, false));
            Check(CanReturn(true, true, true, false, true, false));
            for (var i = 0; i < 6; i++)
                Check(!CanReturn(i != 0, i != 1, i != 2, i == 3, i != 4, i == 5));
        });
        test("Saddlebag checks respect opt-in, storage access, movement, free slots and window ownership", () =>
        {
            var s = new ReadinessSettings { AutoExtract = true };
            Check(!CanOpenSaddle(s, false, false, true, 2));
            s.ExtractSaddlebags = true;
            Check(!CanOpenSaddle(s, false, false, true, 2));
            s.AutoOpenSaddlebag = true;
            Check(CanOpenSaddle(s, false, false, true, 2));
            Check(!CanOpenSaddle(s, true, false, true, 2) && !CanOpenSaddle(s, false, true, true, 2));
            Check(!CanOpenSaddle(s, false, false, false, 2) && !CanOpenSaddle(s, false, false, true, 1));
            s.AutoExtract = false;
            Check(!CanOpenSaddle(s, false, false, true, 2));
            var visit = new SaddleVisit();
            Check(!visit.Checked && !visit.Owns(0));
            visit.Observe(70, 100);
            Check(visit.Checked && !visit.Owns(70));
            visit.Clear(newVisit: true);
            visit.Requested(1000);
            visit.Observe(0, 1500);
            Check(visit.Checked && visit.Opening(1500));
            visit.Observe(42, 2500);
            Check(visit.Owns(42) && !visit.Opening(2500));
            visit.Observe(0, 3000);
            visit.Observe(42, 3500);
            Check(visit.Checked && !visit.Owns(42));
            visit.Clear(newVisit: false);
            Check(visit.Checked);
            visit.Clear(newVisit: true);
            Check(!visit.Checked);
            visit.Requested(5000);
            visit.Observe(11, 12000);
            Check(visit.Checked && !visit.Owns(11));
        });
        test("Automatic actions wait for stable observations, back off and re-arm when resolved", () =>
        {
            var gate = new ReadinessActionGate();
            Check(!gate.Ready(48, 0) && !gate.Ready(48, 10) && gate.Ready(48, 750));
            gate.Submitted(750, 6000);
            Check(!gate.Ready(48, 1500) && gate.Ready(48, 6750));
            gate.Submitted(6750, 6000);
            Check(gate.Ready(48, 12750));
            gate.Submitted(12750, 6000);
            Check(!gate.Ready(48, 50000) && gate.Paused);
            Check(!gate.Ready(0, 51000) && !gate.Ready(48, 51750) && gate.Ready(48, 52500));
            gate.Reset();
            Check(!gate.Ready(48, 54000) && !gate.Ready(28, 54750) && gate.Ready(28, 55500));
        });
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
