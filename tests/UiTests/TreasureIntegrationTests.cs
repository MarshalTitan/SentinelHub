using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelHub.Coordination;
using SentinelHub.TreasureMaps;

internal static class TreasureIntegrationTests
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    public static void Run()
    {
        var owner = new TreasureOwner("Queue Owner", 42);
        var link = new MapLinkPayload(100, 401, -123456, 987654);
        var message = new SeString(new List<Payload> { new TextPayload("Map "), link, new TextPayload(" here") });
        var decoded = SeString.Parse(message.Encode());
        var flags = TreasureLinks.Extract(owner, decoded);
        Check(flags.Count == 1 && flags[0].MapId == 401 && flags[0].TerritoryId == 100
            && flags[0].RawX == -123456 && flags[0].RawY == 987654, "Structured map-link raw identity lost");
        var location = new TreasureLocation(flags[0].TerritoryId, flags[0].MapId, flags[0].RawX, flags[0].RawY,
            "Fixture", 24.2f, 18.5f, flags[0].Payload);
        var restored = TreasureLinks.Restore(location);
        Check(restored.DataString == link.DataString && restored.Encode().SequenceEqual(flags[0].Payload), "Saved link did not round-trip exactly");
        Check(TreasureLinks.Extract(owner, new SeString(new List<Payload> { new TextPayload("Zone (24.2, 18.5)") })).Count == 0,
            "Coordinate-looking text was treated as a map payload");
        Check(TreasureLinks.Capture(10, new SeString(), decoded, true, true, true).Count == 0,
            "Unrelated chat channel captured");
        Check(TreasureLinks.Capture(14, new SeString(), decoded, true, true, false).Count == 0,
            "A non-player label was invented as an owner");
        Lifecycle();
        HintLifecycle();
        DisplaySettings();
        QueueOrderAndRecovery();
        CaptureAndShare();
        TeleportActions();
        FlightActions();
        Console.WriteLine("PASS Treasure structured payload round-trip, text/channel rejection, shared controller queue, lifecycle cleanup and zero-allocation dormant ticks.");
    }
    private static void HintLifecycle()
    {
        Func<string>? request = null;
        var calls = 0;
        var unregisters = 0;
        var pi = IdlePerformanceTests.Fake<IDalamudPluginInterface>((method, args) =>
        {
            if (method.Name != "GetIpcProvider" || (string)args![0]! != "Sentinel.SentinelHub.Treasure.v1")
                return IdlePerformanceTests.Default(method.ReturnType);
            return IdlePerformanceTests.Proxy(method.ReturnType, (call, values) =>
            {
                if (call.Name == "RegisterFunc") request = (Func<string>)values![0]!;
                if (call.Name == "UnregisterFunc") unregisters++;
                return IdlePerformanceTests.Default(call.ReturnType);
            });
        });
        using var ipc = new HubOperationsIpc(pi, IdlePerformanceTests.Fake<IFramework>(), new(), new());
        ipc.BindTreasure(pi, () => { calls++; return "3|4"; }, new());
        Check(calls == 0 && request != null && request() == "3|4" && calls == 1, "Hint was polled or not exposed");
        ipc.Dispose();
        Check(unregisters == 1 && request!() == "" && calls == 1, "Disposed provider exposed a stale map");
        Console.WriteLine("PASS Spoils hint registration, on-demand reads and disposal.");
    }
    private static void DisplaySettings()
    {
        foreach (var after in new[] { false, true }) foreach (var viewed in new[] { false, true })
        foreach (var order in new[] { 0, 1, 2 }) // added first, displayed first, existing-map view only
        {
            long now = 100; var opened = 0; var copied = new List<string>(); var posted = 0;
            var local = IdlePerformanceTests.Fake<IPlayerCharacter>((m, _) => m.Name == "get_Name" ? new SeString(new List<Payload> { new TextPayload("Own Map") }) : IdlePerformanceTests.Default(m.ReturnType));
            var client = IdlePerformanceTests.Fake<IClientState>((m, _) => m.Name == "get_IsLoggedIn" ? true : IdlePerformanceTests.Default(m.ReturnType));
            var player = IdlePerformanceTests.Fake<IPlayerState>((m, _) => m.Name == "get_IsLoaded" ? true : m.Name == "get_ContentId" ? 789UL : IdlePerformanceTests.Default(m.ReturnType));
            var objects = IdlePerformanceTests.Fake<IObjectTable>((m, _) => m.Name == "get_LocalPlayer" ? local : IdlePerformanceTests.Default(m.ReturnType));
            var framework = IdlePerformanceTests.Fake<IFramework>((m, _) => m.Name == "get_IsInFrameworkUpdateThread" ? true : IdlePerformanceTests.Default(m.ReturnType));
            var gui = IdlePerformanceTests.Fake<IGameGui>((m, args) => {
                if (m.Name == "OpenMapWithMapLink") { opened++; Check(((MapLinkPayload)args![0]!).DataString == "m:100,401,-123456,987654", "Open changed the map variant or raw flag"); return true; }
                return IdlePerformanceTests.Default(m.ReturnType);
            });
            var chat = IdlePerformanceTests.Fake<IChatGui>((m, _) => { if (m.Name.StartsWith("Print")) posted++; return IdlePerformanceTests.Default(m.ReturnType); });
            var location = new TreasureLocation(100, 401, -123456, 987654, "Fixture", 24.2f, 18.5f, []);
            var settings = new TreasureSettings { Enabled = true, DetectDeciphered = true, OpenAfterDecipher = after, OpenWhenViewed = viewed };
            using var controller = new TreasureController(settings, chat, client, player, objects, framework, gui,
                IdlePerformanceTests.Fake<IGameInventory>(), IdlePerformanceTests.Fake<IDataManager>(),
                IdlePerformanceTests.Fake<ISigScanner>(), IdlePerformanceTests.Fake<IGameInteropProvider>(), () => { }, copied.Add,
                (rank, spot) => rank == 3 && spot == 0 ? new(3, 0, 2001000, location) : null,
                value => value.Valid, () => now,
                shareFlag: v => { Check(v == location, "Share changed the detected map"); posted++; return TreasureShareResult.Submitted; });
            Check(controller.QueueHint() == "", "Hint exposed a stale session before initialization");
            controller.Tick();
            Check(controller.QueueHint() == "0|0", "An empty queue fabricated a rank");
            if (order == 0) controller.ObserveKeyAdded(2001000);
            controller.ObserveMapView(3, 0);
            if (order == 1) controller.ObserveKeyAdded(2001000);
            controller.Tick(); now = 500; controller.Tick();
            Check(opened == (order == 2 ? viewed ? 1 : 0 : after ? 1 : 0), "Decipher/view settings changed with notification order");
            Check(controller.View.Entries.Length == 1 && controller.View.Current?.Location.MapId == 401, "Own map not retained/queued");
            Check(controller.QueueHint() == "1|3", "Hint must contain only count and rank");
            var before = opened; controller.Request(TreasureAction.Share, controller.View.Entries[0].Id); controller.Tick();
            Check(opened == before && copied.Count == 0 && posted == 1,
                "Share did not use its distinct confirmed-click submission path");
            settings.Enabled = false;
            Check(controller.QueueHint() == "", "Disabled maps continued serving old hints");
        }
        Console.WriteLine("PASS 12 decipher/view setting and inventory-event-order cases, exact map opening and separate explicit Share dispatch.");
    }
    private static void QueueOrderAndRecovery()
    {
        long now = 100; var opened = new List<string>(); string? savedJson = null;
        var local = IdlePerformanceTests.Fake<IPlayerCharacter>((m, _) => m.Name == "get_Name" ? new SeString(new List<Payload> { new TextPayload("Queue Owner") }) : IdlePerformanceTests.Default(m.ReturnType));
        var client = IdlePerformanceTests.Fake<IClientState>((m, _) => m.Name == "get_IsLoggedIn" ? true : IdlePerformanceTests.Default(m.ReturnType));
        var player = IdlePerformanceTests.Fake<IPlayerState>((m, _) => m.Name == "get_IsLoaded" ? true : m.Name == "get_ContentId" ? 789UL : IdlePerformanceTests.Default(m.ReturnType));
        var objects = IdlePerformanceTests.Fake<IObjectTable>((m, _) => m.Name == "get_LocalPlayer" ? local : IdlePerformanceTests.Default(m.ReturnType));
        var framework = IdlePerformanceTests.Fake<IFramework>((m, _) => m.Name == "get_IsInFrameworkUpdateThread" ? true : IdlePerformanceTests.Default(m.ReturnType));
        var gui = IdlePerformanceTests.Fake<IGameGui>((m, args) => {
            if (m.Name == "OpenMapWithMapLink") { opened.Add(((MapLinkPayload)args![0]!).DataString); return true; }
            return IdlePerformanceTests.Default(m.ReturnType);
        });
        var settings = new TreasureSettings { Enabled = true, DetectDeciphered = false };
        var state = new CharacterTreasureQueue(); var queue = new TreasureQueue(); queue.Bind(state);
        for (var i = 0; i < 3; i++) queue.Add(new("Queue Owner " + i, 42), new(100, 401, 123456 + i * 1000, -987654,
            "Fixture", 24.2f, 18.5f, []), DateTimeOffset.UtcNow, 50);
        settings.Characters[789UL.ToString("X16")] = state;
        using var controller = new TreasureController(settings, IdlePerformanceTests.Fake<IChatGui>(), client, player, objects,
            framework, gui, IdlePerformanceTests.Fake<IGameInventory>(), IdlePerformanceTests.Fake<IDataManager>(),
            IdlePerformanceTests.Fake<ISigScanner>(), IdlePerformanceTests.Fake<IGameInteropProvider>(),
            () => savedJson = System.Text.Json.JsonSerializer.Serialize(settings), _ => { }, validLocation: v => v.Valid, clock: () => now);
        controller.Tick(); var original = controller.View.Entries.ToArray();
        Func<TreasureView> hub = () => controller.View, floating = () => controller.View;
        controller.Request(TreasureAction.Up, original[2].Id); controller.Tick();
        controller.Request(TreasureAction.Up, original[2].Id); controller.Tick();
        Check(ReferenceEquals(hub(), floating()) && hub().Entries.Select(e => e.Id).SequenceEqual(new[] { original[2].Id, original[0].Id, original[1].Id }),
            "Full/floating views did not share the reordered queue");
        var snapshot = controller.View.Entries;
        controller.Request(TreasureAction.Up, original[2].Id); controller.Tick();
        Check(ReferenceEquals(snapshot, controller.View.Entries), "Boundary reorder rebuilt the queue snapshot");
        controller.Request(TreasureAction.Next); controller.Tick();
        Check(opened.Single() == "m:100,401,125456,-987654", "Next Map ignored the reordered first entry or changed its exact flag");
        now = 1000; controller.Tick();
        var restored = System.Text.Json.JsonSerializer.Deserialize<TreasureSettings>(savedJson!)!; restored.Normalize();
        var recovered = new TreasureQueue(); recovered.Bind(restored.Characters[789UL.ToString("X16")]);
        Check(recovered.Entries.Select(e => e.Id).SequenceEqual(snapshot.Select(e => e.Id)), "Saved queue order did not survive JSON recovery");
        controller.Request(TreasureAction.Down, original[0].Id); controller.Tick();
        var reordered = controller.View.Entries.ToArray();
        Check(reordered[1].Id == original[1].Id, "Down did not move an entry one position");
        controller.Request(TreasureAction.Complete, reordered[1].Id); controller.Tick();
        Check(controller.View.Entries.Length == 2 && controller.View.Entries[1].Id == reordered[2].Id, "Complete did not immediately promote remaining rows");
        controller.Request(TreasureAction.Undo); controller.Tick();
        Check(controller.View.Entries.SequenceEqual(reordered), "Undo did not restore the reordered index and entry");
        controller.Request(TreasureAction.Delete, reordered[2].Id); controller.Tick();
        Check(controller.View.Entries.Length == 2 && !controller.View.Entries.Any(e => e.Id == reordered[2].Id), "Delete did not remove the selected entry");
        var dragSource = controller.View.Entries[1]; var dragTarget = controller.View.Entries[0];
        controller.Request(new(TreasureAction.MoveBefore, dragSource.Id, dragTarget.Id)); controller.Tick();
        Check(ReferenceEquals(hub(), floating()) && hub().Entries[0] == dragSource, "Atomic drop did not update both views");
        var dragView = controller.View;
        controller.Request(new(TreasureAction.MoveBefore, dragSource.Id, dragTarget.Id)); controller.Tick();
        controller.Request(new(TreasureAction.MoveAfter, dragSource.Id, Guid.NewGuid())); controller.Tick();
        Check(ReferenceEquals(dragView, controller.View), "No-op or stale drop rebuilt the view");
        controller.Request(TreasureAction.Next); controller.Tick();
        Check(opened[^1] == TreasureLinks.Restore(dragSource.Location).DataString, "Next ignored a dragged first entry");
        now = 2000; controller.Tick();
        restored = System.Text.Json.JsonSerializer.Deserialize<TreasureSettings>(savedJson!)!; restored.Normalize();
        Check(restored.Characters[789UL.ToString("X16")].Entries.Select(e => e.Id).SequenceEqual(controller.View.Entries.Select(e => e.Id)), "Drag order did not persist");
        Console.WriteLine("PASS shared Hub/floating reorder state, no-op snapshot guard, exact reordered Next Map, persisted order, Complete/Undo and Delete.");
    }
    private sealed class FakeTravel : ITreasureTeleport
    {
        internal readonly List<uint> Sent = [];
        internal readonly List<TreasureLocation> Priced = [];
        internal TreasureQuote Next = new(44, 700, "Destination · 700 gil");
        internal bool Accept = true;
        internal Action? Sending;
        public TreasureQuote Quote(TreasureLocation flag) { Priced.Add(flag); return Next; }
        public bool Send(uint id) { Sending?.Invoke(); Sent.Add(id); return Accept; }
    }

    private static void TeleportActions()
    {
        long now = 100;
        bool pvp = false, loggedIn = true, onThread = true, valid = true;
        uint territory = 50;
        ulong character = 789;
        Action? enter = null;
        var client = IdlePerformanceTests.Fake<IClientState>((m, a) => {
            if (m.Name == "add_EnterPvP") enter = (Action)a![0]!;
            return m.Name switch {
                "get_IsPvP" => pvp, "get_IsLoggedIn" => loggedIn,
                "get_TerritoryType" => Convert.ChangeType(territory, m.ReturnType),
                _ => IdlePerformanceTests.Default(m.ReturnType)
            };
        });
        var player = IdlePerformanceTests.Fake<IPlayerState>((m, _) => m.Name == "get_IsLoaded" ? true :
            m.Name == "get_ContentId" ? character : IdlePerformanceTests.Default(m.ReturnType));
        var local = IdlePerformanceTests.Fake<IPlayerCharacter>((m, _) => m.Name == "get_Name" ?
            new SeString(new List<Payload> { new TextPayload("Fixture") }) : IdlePerformanceTests.Default(m.ReturnType));
        var objects = IdlePerformanceTests.Fake<IObjectTable>((m, _) => m.Name == "get_LocalPlayer" ? local : IdlePerformanceTests.Default(m.ReturnType));
        var framework = IdlePerformanceTests.Fake<IFramework>((m, _) => m.Name == "get_IsInFrameworkUpdateThread" ? onThread : IdlePerformanceTests.Default(m.ReturnType));
        var opened = 0;
        var gui = IdlePerformanceTests.Fake<IGameGui>((m, _) => {
            if (m.Name == "OpenMapWithMapLink") { opened++; return true; }
            return IdlePerformanceTests.Default(m.ReturnType);
        });
        var first = new TreasureEntry(Guid.NewGuid(), new("First", 1), new(100, 400, 10000, 20000, "A", 10, 20, []), DateTimeOffset.UtcNow);
        var selected = first with { Id = Guid.NewGuid(), Location = new(100, 401, -123456, 987654, "B", 25, 13, []) };
        var settings = new TreasureSettings { Enabled = true, DetectDeciphered = false };
        settings.Characters[character.ToString("X16")] = new() { Entries = [first, selected] };
        var travel = new FakeTravel();
        var errors = new List<string>();
        int changes = 0;
        using var c = new TreasureController(settings, IdlePerformanceTests.Fake<IChatGui>(), client, player, objects,
            framework, gui, IdlePerformanceTests.Fake<IGameInventory>(), IdlePerformanceTests.Fake<IDataManager>(),
            IdlePerformanceTests.Fake<ISigScanner>(), IdlePerformanceTests.Fake<IGameInteropProvider>(),
            () => changes++, _ => changes++, validLocation: _ => valid, clock: () => now,
            shareFlag: _ => { changes++; return TreasureShareResult.Submitted; }) { Travel = travel, TeleportError = errors.Add };
        c.Tick();
        var original = c.View.Entries;
        Check(travel.Priced.Count == 0, "Initialization performed a travel lookup");
        void Click() => c.Request(TreasureAction.Teleport, selected.Id);
        c.Request(TreasureAction.PreviewTeleport, selected.Id); c.Tick();
        Check(travel.Priced.SequenceEqual(new[] { selected.Location }) && travel.Sent.Count == 0 &&
            c.View.TeleportHint is { IsResult: false } h && h.EntryId == selected.Id, "Hover moved or priced the wrong map");
        travel.Next = new(44, 850, "Updated price");
        Click(); c.Tick();
        Check(travel.Sent.Count == 0 && errors.Count == 1, "Higher live price bypassed the preview");
        Click(); Click(); c.Tick();
        Check(travel.Sent.SequenceEqual(new uint[] {44}) && travel.Priced.Count == 3 &&
            c.View.TeleportHint is { IsResult: true }, "Duplicate travel, missing recheck or failed explicit click");
        Check(ReferenceEquals(original, c.View.Entries) && opened == 0 && changes == 0, "Travel altered the flag, queue, settings or party chat");
        now += 6000;
        Click(); enter!(); c.Tick();
        pvp = true; Click(); pvp = false; c.Tick();
        Click(); territory++; c.Tick();
        Click(); loggedIn = false; c.Tick(); loggedIn = true;
        Click(); character++; c.Tick(); character--;
        valid = false; Click(); c.Tick(); valid = true;
        c.Request(TreasureAction.Teleport, Guid.NewGuid()); c.Tick();
        onThread = false; Click(); c.Tick(); now += 2000; onThread = true; c.Tick();
        Check(travel.Sent.Count == 1 && travel.Priced.Count == 3, "Invalid flag, expired work or changed session reached travel services");
        travel.Next = TreasureQuote.Blocked("No destination");
        Click(); c.Tick();
        Check(c.View.Notice == "No destination" && travel.Sent.Count == 1, "Missing destination initiated movement");
        travel.Next = new(45, 100, "New destination"); travel.Accept = false;
        Click(); c.Tick(); now += 3000; c.Tick();
        Check(travel.Sent.Count == 2 && c.View.Notice.Contains("unavailable"), "Rejected teleport retried or reported success");
        c.Request(TreasureAction.Delete, selected.Id); Click(); c.Tick();
        Check(travel.Sent.Count == 2 && travel.Priced.Count == 5, "Deleted map teleported");
        Console.WriteLine("PASS Treasure teleport preview, exact entry, fare changes, one dispatch, stale work, blocked travel and rejection.");
    }

    private sealed class FakeFlight : ITreasureFlight
    {
        internal readonly List<(TreasureLocation Flag, bool Teleport)> Starts = [];
        internal string? Blocked, ReservationError, Result;
        internal bool Held, Underwater;
        public bool IsDive(TreasureLocation flag) => Underwater;
        internal int Releases, Ticks;
        public string Status { get; set; } = "Preparing";
        public string? Check(TreasureLocation flag) => Blocked;
        public string? Begin(TreasureLocation flag, bool teleport, long now)
        {
            if (ReservationError != null) return ReservationError;
            Starts.Add((flag, teleport));
            Held = true;
            return null;
        }
        public string? Tick(long now) { Ticks++; return Result; }
        public void Stop() { if (Held) Releases++; Held = false; }
    }

    private static void FlightActions()
    {
        var existing = System.Text.Json.JsonSerializer.Deserialize<TreasureSettings>("{\"Enabled\":true}")!;
        existing.Normalize();
        Check(!existing.FlyAfterTeleport, "An existing queue automatically opted into flight");
        existing.FlyAfterTeleport = true;
        var restored = System.Text.Json.JsonSerializer.Deserialize<TreasureSettings>(System.Text.Json.JsonSerializer.Serialize(existing))!;
        restored.Normalize();
        Check(restored.FlyAfterTeleport, "Saved treasure flight preference was lost");

        var first = new TreasureEntry(Guid.NewGuid(), new("First", 1), new(100, 400, 10000, 20000, "A", 10, 20, []), DateTimeOffset.UtcNow);
        var target = first with { Id = Guid.NewGuid(), Location = new(100, 401, -123456, 987654, "B", 25, 13, []) };
        var player = IdlePerformanceTests.Fake<IPlayerState>((m, _) => m.Name == "get_IsLoaded" ? true :
            m.Name == "get_ContentId" ? 789UL : IdlePerformanceTests.Default(m.ReturnType));
        var local = IdlePerformanceTests.Fake<IPlayerCharacter>((m, _) => m.Name == "get_Name" ?
            new SeString(new List<Payload> { new TextPayload("Fixture") }) : IdlePerformanceTests.Default(m.ReturnType));
        var objects = IdlePerformanceTests.Fake<IObjectTable>((m, _) => m.Name == "get_LocalPlayer" ? local : IdlePerformanceTests.Default(m.ReturnType));
        var framework = IdlePerformanceTests.Fake<IFramework>((m, _) => m.Name == "get_IsInFrameworkUpdateThread" ? true : IdlePerformanceTests.Default(m.ReturnType));
        foreach (var scenario in new[] { "cross-zone", "same-zone", "dive local", "dive far", "dive locked", "provider", "reserve", "fare", "reject", "price change",
            "stop", "delete", "complete", "clear", "disable", "PvP", "logout", "dispose" })
        {
            long now = 100;
            var loggedIn = true;
            var pvp = false;
            Delegate? logout = null;
            Action? enter = null;
            var localTrip = scenario is "same-zone" or "dive local";
            uint zone = localTrip ? target.Location.TerritoryId : 50u;
            var client = IdlePerformanceTests.Fake<IClientState>((m, args) => {
                if (m.Name == "add_Logout") logout = (Delegate)args![0]!;
                if (m.Name == "add_EnterPvP") enter = (Action)args![0]!;
                return m.Name switch {
                    "get_IsPvP" => pvp, "get_IsLoggedIn" => loggedIn,
                    "get_TerritoryType" => Convert.ChangeType(zone, m.ReturnType),
                    _ => IdlePerformanceTests.Default(m.ReturnType)
                };
            });
            var settings = new TreasureSettings { Enabled = true, DetectDeciphered = false, FlyAfterTeleport = localTrip };
            var saved = new CharacterTreasureQueue { Entries = [first, target] };
            settings.Characters[789UL.ToString("X16")] = saved;
            var flight = new FakeFlight { Underwater = scenario.StartsWith("dive") };
            if (scenario == "dive locked") flight.Blocked = "Unlock diving before travelling.";
            bool paidWithoutReservation = false;
            var travel = new FakeTravel { Sending = () => paidWithoutReservation |= !flight.Held };
            if (scenario == "reserve") flight.ReservationError = "Navigation busy";
            if (scenario == "fare" || localTrip) travel.Next = TreasureQuote.Blocked("Insufficient gil");
            if (scenario == "reject") travel.Accept = false;
            using var c = new TreasureController(settings, IdlePerformanceTests.Fake<IChatGui>(), client, player, objects,
                framework, IdlePerformanceTests.Fake<IGameGui>(), IdlePerformanceTests.Fake<IGameInventory>(),
                IdlePerformanceTests.Fake<IDataManager>(), IdlePerformanceTests.Fake<ISigScanner>(),
                IdlePerformanceTests.Fake<IGameInteropProvider>(), () => { }, _ => { }, validLocation: f => f.Valid, clock: () => now)
                { Travel = travel, Flight = flight };
            c.Tick();
            c.Request(TreasureAction.PreviewFlight, target.Id); c.Tick();
            Check(c.View.TeleportHint is { IsFlight: true, IsResult: false } && flight.Starts.Count == 0 &&
                travel.Sent.Count == 0 && c.View.Flight == null, "A flight preview was missing or began travel");
            if (scenario is "dive far" or "dive local")
            {
                var text = c.View.TeleportHint!.Text;
                Check(text.Contains("underwater", StringComparison.OrdinalIgnoreCase) &&
                    text.Contains(localTrip ? "No teleport cost" : "700 gil"), "Missing dive warning or incorrect fare preview");
            }
            if (scenario == "dive locked") Check(travel.Priced.Count == 0, "Locked dive reached fare lookup");
            if (scenario == "provider") flight.Blocked = "MappingTheRealm unavailable";
            if (scenario == "price change") travel.Next = new(44, 800, "Higher fare");
            c.Request(TreasureAction.TeleportAndFly, target.Id);
            if (scenario == "cross-zone") c.Request(TreasureAction.TeleportAndFly, target.Id);
            c.Tick();
            Check(!paidWithoutReservation, "Teleport sent before reserving the route");
            if (scenario is "dive locked" or "provider" or "reserve" or "fare" or "price change" or "reject")
            {
                now += 6000; c.Tick();
                Check(!flight.Held && c.View.Flight == null && flight.Ticks == 0 &&
                    travel.Sent.Count == (scenario == "reject" ? 1 : 0) &&
                    saved.Entries.SequenceEqual(new[] { first, target }), $"Flight continued or changed the queue after {scenario}");
                continue;
            }
            Check(flight.Starts.Single() == (target.Location, !localTrip) && flight.Held &&
                c.View.Flight?.EntryId == target.Id, $"Wrong destination or flight type for {scenario}");
            Check(localTrip ? travel.Priced.Count == 0 && travel.Sent.Count == 0 :
                travel.Sent.SequenceEqual(new uint[] { 44 }) && travel.Priced.All(f => f == target.Location),
                $"Unexpected teleport or wrong flag for {scenario}");
            zone = target.Location.TerritoryId;
            now += 6000;
            flight.Status = "In flight";
            c.Request(TreasureAction.Teleport, first.Id);
            c.Request(TreasureAction.TeleportAndFly, first.Id);
            c.Tick();
            Check(flight.Ticks > 0 && c.View.Flight?.Status == flight.Status && flight.Starts.Count == 1 &&
                travel.Sent.Count == (localTrip ? 0 : 1), "Active flight was replaced or stopped updating");
            switch (scenario)
            {
                case "stop":
                    // Stop must not wait behind map events, even when the ingress queue is full.
                    for (int i = 0; i < 130; ++i) c.Request(TreasureAction.PreviewFlight, first.Id);
                    c.Request(TreasureAction.StopFlight, target.Id);
                    break;
                case "delete": c.Request(TreasureAction.Delete, target.Id); break;
                case "complete": c.Request(TreasureAction.Complete, target.Id); break;
                case "clear": c.Request(TreasureAction.Clear); break;
                case "disable": settings.Enabled = false; c.Configure(); break;
                case "PvP": pvp = true; enter!(); break;
                case "logout": loggedIn = false; logout!.DynamicInvoke(0, 0); break;
                case "dispose": c.Dispose(); break;
                default: flight.Result = "Arrived"; break;
            }
            now += 1000; c.Tick();
            var ticks = flight.Ticks;
            now += 6000; c.Tick();
            Check(!flight.Held && flight.Releases == 1 && c.View.Flight == null && ticks == flight.Ticks,
                $"Flight did not stop and release ownership for {scenario}");
            TreasureEntry[] expected = scenario switch { "delete" or "complete" => [first], "clear" => [], _ => [first, target] };
            Check(saved.Entries.SequenceEqual(expected), $"Travel changed the queue unexpectedly for {scenario}");
        }
        Console.WriteLine("PASS Treasure flight controller, underwater previews, diving unlock, same-zone free route, single reserved teleport, fare and provider rejection, cancellation and queue isolation.");
    }

    private static void CaptureAndShare()
    {
        Check((int)XivChatType.Party == 14 && (int)XivChatType.Alliance == 15 && (int)XivChatType.CrossParty == 32
            && (int)XivChatType.PvPTeam == 36, "Dalamud chat classifications changed");
        long now = 100; var pvp = false; var loggedIn = true; var loading = false;
        var resolutions = 0; var payloadReads = 0; var copies = new List<string>(); var opens = new List<string>();
        var submitted = new List<TreasureLocation>(); var result = TreasureShareResult.Submitted;
        IChatGui.OnHandleableChatMessageDelegate? receive = null;
        Action? enter = null, leave = null;
        var client = IdlePerformanceTests.Fake<IClientState>((m, a) => {
            if (m.Name == "add_EnterPvP") enter = (Action)a![0]!;
            if (m.Name == "add_LeavePvP") leave = (Action)a![0]!;
            return m.Name switch { "get_IsPvP" => pvp, "get_IsLoggedIn" => loggedIn, _ => IdlePerformanceTests.Default(m.ReturnType) };
        });
        var player = IdlePerformanceTests.Fake<IPlayerState>((m, _) => m.Name == "get_IsLoaded" ? !loading : m.Name == "get_ContentId" ? 789UL : IdlePerformanceTests.Default(m.ReturnType));
        var local = IdlePerformanceTests.Fake<IPlayerCharacter>((m, _) => m.Name == "get_Name" ? new SeString(new List<Payload> { new TextPayload("Self Fixture") }) : IdlePerformanceTests.Default(m.ReturnType));
        var objects = IdlePerformanceTests.Fake<IObjectTable>((m, _) => m.Name == "get_LocalPlayer" ? local : IdlePerformanceTests.Default(m.ReturnType));
        var framework = IdlePerformanceTests.Fake<IFramework>((m, _) => m.Name == "get_IsInFrameworkUpdateThread" ? true : IdlePerformanceTests.Default(m.ReturnType));
        var chat = IdlePerformanceTests.Fake<IChatGui>((m, a) => {
            if (m.Name == "add_ChatMessage") receive = (IChatGui.OnHandleableChatMessageDelegate)a![0]!;
            Check(!m.Name.StartsWith("Print"), "Share used local chat printing");
            return IdlePerformanceTests.Default(m.ReturnType);
        });
        var gui = IdlePerformanceTests.Fake<IGameGui>((m, a) => {
            if (m.Name == "OpenMapWithMapLink") { opens.Add(((MapLinkPayload)a![0]!).DataString); return true; }
            return IdlePerformanceTests.Default(m.ReturnType);
        });
        var settings = new TreasureSettings { Enabled = true, DetectDeciphered = false };
        TreasureLocation Resolve(uint t, uint m, int x, int y, byte[] bytes)
        { resolutions++; return new(t, m, x, y, "Fixture zone", 24.2f, 18.5f, bytes); }
        void Message(int channel, string owner, int x, uint map = 401)
        {
            var sender = new SeString(new List<Payload> { new PlayerPayload(owner, 42) });
            var msg = new SeString(new List<Payload> { new MapLinkPayload(100, map, x, -987654) });
            receive!(IdlePerformanceTests.Fake<IHandleableChatMessage>((m, _) => m.Name switch {
                "get_LogKind" => (XivChatType)channel,
                "get_Sender" => sender,
                "get_Message" => ReadMessage(),
                _ => IdlePerformanceTests.Default(m.ReturnType)
            }));
            SeString ReadMessage() { payloadReads++; return msg; }
        }
        using var c = new TreasureController(settings, chat, client, player, objects, framework, gui,
            IdlePerformanceTests.Fake<IGameInventory>(), IdlePerformanceTests.Fake<IDataManager>(),
            IdlePerformanceTests.Fake<ISigScanner>(), IdlePerformanceTests.Fake<IGameInteropProvider>(), () => { }, copies.Add,
            validLocation: l => l.Valid, clock: () => now,
            shareFlag: l => { submitted.Add(l); return result; }, resolveChatLocation: Resolve,
            resolveChatOwner: p => new(p.PlayerName, p.PlayerName == "Self Fixture" ? 0u : 42u));
        c.Tick();
        Message(14, "Party Fixture", -123456); c.Tick();
        Check(c.View.Entries.Length == 1 && resolutions == 1, "Party capture failed outside PvP");
        var original = c.View.Entries[0]; var reads = payloadReads;
        Message(15, "Alliance Fixture", 10000); Message(36, "Team Fixture", 10001); Message(10, "Say Fixture", 10002); c.Tick();
        Check(c.View.Entries.Length == 1 && payloadReads == reads, "Disabled Alliance/unrelated channels read payloads");
        settings.CaptureAlliance = true; Message(15, "Alliance Fixture", 10000); Message(32, "Cross-party Fixture", 10001); c.Tick();
        Check(c.View.Entries.Length == 3, "Enabled Alliance or CrossParty failed outside PvP");
        var preserved = c.View.Entries; reads = payloadReads;
        // All recognized PvP zones use the same IsPvP gate, independently of the channel.
        foreach (var mode in new[] { "Frontline", "Crystalline Conflict", "Rival Wings", "Other PvP" })
        {
            pvp = true; enter!();
            foreach (var channel in new[] { 14, 15, 32, 36, 10 }) Message(channel, mode + " Fixture", 20000);
            c.Tick(); Check(ReferenceEquals(preserved, c.View.Entries), mode + " modified the saved queue");
            pvp = false; leave!(); c.Tick();
        }
        Check(payloadReads == reads && c.View.Entries.Length == 3, "PvP capture accessed payloads or recorded links");
        // An already queued link also cannot cross a PvP boundary; direct state protects missed events.
        Message(14, "Transition Fixture", 30000); pvp = true; enter!(); pvp = false; leave!(); c.Tick();
        Check(ReferenceEquals(preserved, c.View.Entries), "Queued chat crossed a PvP transition");
        Message(14, "Transition Fixture", 30001); pvp = true; c.Tick(); pvp = false;
        Check(ReferenceEquals(preserved, c.View.Entries), "Framework recheck did not block PvP");
        Message(14, "New Party Fixture", 30002); c.Tick();
        Check(c.View.Entries.Length == 4, "Capture did not resume after leaving PvP");

        c.Request(TreasureAction.Open, original.Id); c.Tick();
        Check(opens.Single() == "m:100,401,-123456,-987654" && submitted.Count == 0, "Open Flag submitted chat or changed exact coordinates");
        var before = c.View.Entries; c.Request(TreasureAction.Share, original.Id); c.Request(TreasureAction.Share, original.Id); c.Tick();
        Check(submitted.Count == 1 && submitted[0] == original.Location && opens.Count == 1 && copies.Count == 0
            && ReferenceEquals(before, c.View.Entries), "Share changed flags, opened map, removed entry or double-posted");
        now += 1500; var second = before[1]; c.Request(TreasureAction.Share, second.Id); c.Tick();
        Check(submitted.Count == 2 && submitted[1] == second.Location, "Share did not select second entry");
        Message(14, "Self Fixture", original.Location.RawX); Message(14, "Self Fixture", second.Location.RawX); c.Tick();
        Check(ReferenceEquals(before, c.View.Entries), "Delayed local echoes created duplicates");
        Message(14, "Independent Fixture", original.Location.RawX); c.Tick();
        Check(c.View.Entries.Length == before.Length + 1, "An independent owner's matching flag was suppressed");
        result = TreasureShareResult.Prepared; now += 1500; c.Request(TreasureAction.Share, original.Id); c.Tick();
        Check(copies.SequenceEqual(new[] { "/p <flag>" }) && opens.Count == 1 && c.View.Notice.Contains("Paste"), "Manual fallback opened the map or failed to prepare a party command");
        foreach (var outcome in new[] { TreasureShareResult.NoParty, TreasureShareResult.Unavailable, TreasureShareResult.FlagUnavailable, TreasureShareResult.Unconfirmed })
        {
            result = outcome; now += 1500; c.Request(TreasureAction.Share, original.Id); c.Tick();
            Check(!c.View.Notice.Contains("submitted to the game") && copies.Count == 1 && opens.Count == 1, "Failed share claimed success or opened/copied unexpectedly");
        }
        var attempts = submitted.Count; now += 1500; pvp = true; enter!();
        c.Request(TreasureAction.Share, original.Id); pvp = false; leave!(); c.Tick();
        Check(submitted.Count == attempts, "PvP click became a delayed party send");
        c.Request(TreasureAction.Share, original.Id); loggedIn = false; c.Tick(); loggedIn = true;
        Check(submitted.Count == attempts, "Share ran while logged out");
        loading = true; c.Request(TreasureAction.Share, original.Id); c.Tick(); loading = false;
        Check(submitted.Count == attempts, "Share ran while loading");

        var marker = new FFXIVClientStructs.FFXIV.Client.UI.Agent.FlagMapMarker { TerritoryId = 100, MapId = 401, XFloat = -123.456f, YFloat = -987.654f };
        Check(TreasurePartyShare.Matches(original.Location, marker), "Native flag readback rejected correct raw coordinates");
        marker.MapId = 400; Check(!TreasurePartyShare.Matches(original.Location, marker), "Wrong map variant accepted");
        marker.MapId = 401; marker.XFloat = -123.454f; Check(!TreasurePartyShare.Matches(original.Location, marker), "Different raw coordinates accepted");
        Check(!TreasurePartyShare.TryWorld(99_999_999, out _), "Unrepresentable float coordinate accepted");
        var native = new TreasurePartyShare(client, player, IdlePerformanceTests.Fake<IPartyList>(), IdlePerformanceTests.Fake<ICondition>(),
            framework, IdlePerformanceTests.Fake<ISigScanner>());
        Check(native.Share(original.Location) == TreasureShareResult.NoParty, "Native adapter did not reject missing party before native access");
        pvp = true; Check(native.Share(original.Location) == TreasureShareResult.Unavailable, "Native adapter did not reject PvP before native access");
        Console.WriteLine("PASS PvP ingress/transition/drain gating, Party/Alliance/CrossParty filters, preserved queue, distinct one-click Share dispatch, exact flag identity, cooldown, delayed echoes, fallback and unavailable-party/chat/session handling.");
    }
    // Isolate the idle measurement from OSR and from the reflection proxies used
    // by the lifecycle test. No warm-up ticks or allocation tolerance.
    [System.Runtime.CompilerServices.MethodImpl(
        System.Runtime.CompilerServices.MethodImplOptions.NoInlining |
        System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private static long MeasureIdleTicks(TreasureController controller)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10000; i++) controller.Tick();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static void Lifecycle()
    {
        var subscriptions = 0; var removals = 0; var reads = 0; var saved = 0; var loggedIn = true;
        var cid = 123UL; var frameworkThread = true; Delegate? logout = null; Delegate? login = null;
        var local = IdlePerformanceTests.Fake<IPlayerCharacter>((m, _) => m.Name == "get_Name" ? new SeString(new List<Payload> { new TextPayload("Queue Owner") }) : IdlePerformanceTests.Default(m.ReturnType));
        var client = IdlePerformanceTests.Fake<IClientState>((m, args) => {
            if (m.Name.StartsWith("add_")) { subscriptions++; if (m.Name == "add_Logout") logout = (Delegate)args![0]!; if (m.Name == "add_Login") login = (Delegate)args![0]!; }
            if (m.Name.StartsWith("remove_")) removals++;
            if (m.Name == "get_IsLoggedIn") { reads++; return loggedIn; }
            return IdlePerformanceTests.Default(m.ReturnType);
        });
        var player = IdlePerformanceTests.Fake<IPlayerState>((m, _) => { reads++; return m.Name == "get_IsLoaded" ? true : m.Name == "get_ContentId" ? cid : IdlePerformanceTests.Default(m.ReturnType); });
        var objects = IdlePerformanceTests.Fake<IObjectTable>((m, _) => { reads++; return m.Name == "get_LocalPlayer" ? local : IdlePerformanceTests.Default(m.ReturnType); });
        var framework = IdlePerformanceTests.Fake<IFramework>((m, _) => { reads++; return m.Name == "get_IsInFrameworkUpdateThread" ? frameworkThread : IdlePerformanceTests.Default(m.ReturnType); });
        object? Events(System.Reflection.MethodInfo m, object?[]? _) {
            if (m.Name.StartsWith("add_")) subscriptions++;
            if (m.Name.StartsWith("remove_")) removals++;
            return IdlePerformanceTests.Default(m.ReturnType);
        }
        var chat = IdlePerformanceTests.Fake<IChatGui>(Events);
        var inventory = IdlePerformanceTests.Fake<IGameInventory>(Events);
        var settings = new TreasureSettings { Enabled = true, DetectDeciphered = false };
        var first = new CharacterTreasureQueue(); var q = new TreasureQueue(); q.Bind(first);
        q.Add(new("Queue Owner", 42), new(100, 401, 123, 456, "Fixture", 24.2f, 18.5f, []), DateTimeOffset.UtcNow, 50);
        settings.Characters[cid.ToString("X16")] = first;
        using var controller = new TreasureController(settings, chat, client, player, objects, framework,
            IdlePerformanceTests.Fake<IGameGui>(), inventory, IdlePerformanceTests.Fake<IDataManager>(),
            IdlePerformanceTests.Fake<ISigScanner>(), IdlePerformanceTests.Fake<IGameInteropProvider>(), () => saved++, _ => throw new Exception("Unexpected clipboard action"));
        controller.Tick(); Check(controller.View.Available && controller.View.Entries.Length == 1, "Saved queue not restored");
        reads = 0;
        var bytes = MeasureIdleTicks(controller);
        Check(reads == 0 && bytes == 0, $"Enabled idle Treasure Maps performed {reads} reads and allocated {bytes} bytes over 10,000 ticks");
        IdlePerformanceTests.Measure("treasure-enabled-idle", controller.Tick);
        var original = controller.View.Entries[0].Id;
        frameworkThread = false; controller.Request(TreasureAction.Complete, original); controller.Tick();
        Check(controller.View.Entries.Length == 1, "Queue actions ran off the framework thread");
        frameworkThread = true; controller.Tick();
        Check(controller.View.Entries.Length == 0 && controller.View.CanUndo && controller.View.Notice.Contains("Undo"), "Complete did not remove from shared view or expose Undo feedback");
        controller.Request(TreasureAction.Undo); controller.Tick();
        Check(controller.View.Entries.Single().Id == original, "Undo did not restore identity");
        controller.Request(TreasureAction.Delete, original); // queued against the previous session
        loggedIn = false; logout!.DynamicInvoke(0, 0); controller.Tick();
        Check(!controller.View.Available && controller.View.Entries.Length == 0 && controller.View.Notice.Length == 0 && first.Entries.Count == 1,
            "Logout lost saved maps or accepted a stale queued action");
        cid = 456; loggedIn = true; login!.DynamicInvoke(); controller.Tick();
        Check(controller.View.Available && controller.View.Entries.Length == 0, "Character queues mixed");
        settings.Enabled = false; controller.Configure(); controller.Tick();
        reads = 0;
        bytes = MeasureIdleTicks(controller);
        Check(reads == 0 && bytes == 0, $"Disabled idle Treasure Maps performed {reads} reads and allocated {bytes} bytes over 10,000 ticks");
        Console.WriteLine("PASS Enabled and disabled Treasure Maps each performed zero reads and allocated zero bytes over 10,000 idle ticks.");
        controller.Dispose(); controller.Tick();
        Check(subscriptions == removals && saved > 0, "Subscriptions leaked or pending persistence was not flushed");
    }
}
