using SentinelHub.Ecosystem;

internal static class CompanionTests
{
    internal static void Run(Action<string, Action> test, Action<bool> check)
    {
        string[] ids = ["SentinelRewind", "SentinelDuo", "SentinelGoals", "SentinelInventory", "SentinelSpoils", "SentinelFarms", "SentinelReset", "SentinelRoster", "SentinelWorkshop", "SentinelExchange", "SentinelGlamour", "SentinelAtlas", "SentinelAzure"];
        var installed = ids.Select(id => new InstalledPlugin(id, true, "0.1.0.0")).ToArray();
        var all = StatusPolicy.Build(installed, true, _ => Response.Unknown);
        test("All registered integrations map to a monitored plugin or dependency", () =>
        {
            foreach (var r in SentinelCore.Ipc.HubDirectory.Entries)
            {
                foreach (var id in r.Integrations)
                    check(Catalog.Find(id) != null || Catalog.Dependencies.Any(d=>d.Id==id));
                check(StatusPolicy.IntegrationDetails(HubSnapshot.Unknown,r.Id).All(x=>x.EndsWith("Unknown")));
            }
            var links = StatusPolicy.IntegrationDetails(all,"SentinelWorkshop").ToArray();
            check(links.Any(x=>x=="Sentinel Exchange · Loaded / readiness unknown") &&
                  links.Any(x=>x=="MappingTheRealm · Not installed"));
        });
        test("Azure reports optional integrations once and never assumes quest readiness", () =>
        {
            var missing = StatusPolicy.IntegrationDetails(all, "SentinelAzure").ToArray();
            check(StatusPolicy.IntegrationRows(all,"SentinelAzure").Count(row=>row.Id=="MappingTheRealm")==1);
            check(StatusPolicy.IntegrationDetails(all,"SentinelAzure","Building navigation mesh")
                .Single(x=>x.StartsWith("MappingTheRealm · "))=="MappingTheRealm · Building navigation mesh");
            foreach (var id in new[] { "MappingTheRealm", "Lifestream", "Questionable" })
            {
                check(Catalog.Dependencies.Single(d => d.Id == id).Uses.Split(", ").Contains("Sentinel Azure"));
                check(missing.Count(x => x == $"{id} · Not installed") == 1);
            }
            var snapshot = StatusPolicy.Build([new("Questionable", true, "1.0")], true,
                _ => throw new Exception("Questionable should use installed status only"));
            check(StatusPolicy.IntegrationDetails(snapshot, "SentinelAzure")
                .Single(x => x.StartsWith("Questionable · ")) == "Questionable · Loaded / readiness unknown");
        });
        test("All thirteen independent companion commands open from a fresh loaded snapshot", () =>
        {
            var calls = new List<string>();
            var router = new QuickOpen(() => installed, cmd => { calls.Add(cmd); return true; }, new());
            foreach (var id in ids)
                check(CompanionCards.Supports(id) && all.Plugins.Single(p => p.Component.Id == id).State == Presence.Loaded
                    && router.Open(id) && !router.Open(id, true));
            check(calls.SequenceEqual(["/srewind", "/sduo", "/sgoals", "/sinventory", "/sspoils", "/sfarms", "/sreset", "/sroster", "/sworkshop", "/sexchange", "/sglamour", "/satlas", "/sazure"]));
            check(!CompanionCards.Supports("SentinelAdventures") && !router.Open("SentinelAdventures"));
        });
        test("Visible cards share a bounded two-second cache and never call IPC during draw", () =>
        {
            var reads = new List<string>();
            var cards = new CompanionCards(key =>
            {
                reads.Add(key);
                return key.EndsWith(".Readiness.v1") ? "Low supplies · Bait 2/10" : "First line\r\nDetails";
            }, () => throw new Exception());
            cards.Tick(true, all, 0);
            foreach (var id in ids) cards.Request(id);
            cards.RequestSupplies();
            check(reads.Count == 0);
            cards.Tick(false, all, 5);
            check(reads.Count == 0);
            foreach (var id in ids) cards.Request(id);
            cards.RequestSupplies();
            cards.Tick(true, all, 100);
            foreach (var id in ids)
            {
                check(reads.Contains($"Sentinel.{id}.Summary.v1"));
                check(cards.Request(id) == new CardSummary("First line", "Details"));
            }
            check(cards.RequestSupplies() == "Low supplies · Bait 2/10" && reads.Count == ids.Length + 1);
            cards.Tick(true, all, 2099);
            check(reads.Count == ids.Length + 1);
            cards.RequestSupplies();
            cards.RequestSupplies();
            cards.Tick(true, all, 2100);
            check(reads.Count == ids.Length + 2 && reads[^1] == "Sentinel.SentinelInventory.Readiness.v1");
            cards.Reset();
            check(cards.RequestSupplies() == null && cards.Request(ids[0]) == default);
        });
        test("Unload, stale status, malformed and missing endpoints clear the previous summary", () =>
        {
            string? result = "Data";
            var reads = 0;
            var cards = new CompanionCards(_ => { reads++; return result ?? throw new Exception("private error"); }, () => false);
            cards.Request(ids[1]);
            cards.RequestSupplies();
            cards.Tick(true, all, 0);
            check(cards.Request(ids[1]).Line == "Data" && cards.RequestSupplies() == "Data");
            cards.Tick(true, HubSnapshot.Unknown, 1);
            check(cards.Request(ids[1]) == default && cards.RequestSupplies() == null && reads == 2);
            foreach (var bad in new string?[] { null, "invalid\0", new string('x', 221), "\t" })
            {
                result = bad;
                cards.Tick(true, all, 2100L * reads);
                check(cards.Request(ids[1]) == CardSummary.Unavailable && cards.RequestSupplies() == null);
            }
            check(CardSummary.Parse("a\nb\nc") == CardSummary.Unavailable);
            check(CardSummary.Parse(new string('x', 161)) == CardSummary.Unavailable);
        });
        test("Up next reads Scheduler outside Draw, expires stale values and handles all forecast states", () =>
        {
            var loaded = StatusPolicy.Build([new("SentinelScheduler", true, "0.1.1.3")], true, _ => Response.Unknown);
            var reads = 0;
            int? minutes = 42;
            var cards = new CompanionCards(_ => throw new Exception("Wrong endpoint"), () => false, () =>
            {
                reads++;
                return minutes ?? throw new Exception("Provider unavailable");
            });
            cards.Tick(true, loaded, 0);
            check(cards.RequestForecast(0) == default && reads == 0);
            cards.Tick(false, loaded, 1);
            cards.RequestForecast(2);
            cards.Tick(true, all, 2); // Scheduler missing
            check(reads == 0 && cards.RequestForecast(3) == default);
            cards.Tick(true, loaded, 100);
            check(cards.RequestForecast(100).Line == "42 min" && reads == 1);
            cards.Tick(true, loaded, 2099);
            check(reads == 1 && cards.RequestForecast(2100) == default);
            long now = 2100;
            foreach (var (value, label) in new (int?, string?)[]
                { (0, "Open"), (-2, "Busy"), (-1, null), (7, "7 min"), (-3, null), (100001, null), (null, null) })
            {
                minutes = value;
                cards.Tick(true, loaded, now);
                check(cards.RequestForecast(now).Line == label);
                now += 2000;
            }
            check(reads == 8);
            cards.Reset();
            check(cards.RequestForecast(now) == default);
        });
        test("Capture is explicit, coalesced and guarded against endpoint loss", () =>
        {
            var captures = 0;
            var cards = new CompanionCards(_ => "", () => ++captures == 1 ? true : throw new Exception("No provider"));
            cards.Request(ids[0]);
            cards.Tick(true, all, 100);
            check(captures == 0);
            cards.QueueCapture();
            cards.Tick(true, HubSnapshot.Unknown, 200);
            check(captures == 0);
            cards.QueueCapture();
            cards.QueueCapture();
            cards.Tick(true, all, Environment.TickCount64);
            check(captures == 1 && cards.CaptureStatus == "Preview opened");
            cards.QueueCapture();
            cards.Tick(true, all, Environment.TickCount64);
            check(captures == 2 && cards.CaptureStatus == "Capture unavailable");
        });
    }
}
