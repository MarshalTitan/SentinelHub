using System.Collections.Concurrent;
using Dalamud.Game.Chat;
using Dalamud.Game.Inventory;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin.Services;

namespace SentinelHub.TreasureMaps;

public sealed class TreasureController : IDisposable
{
    private enum WorkKind { Chat, Displayed, Added, Removed, Action }
    private sealed record Work(int Epoch, WorkKind Kind, byte[]? Sender = null, byte[]? Message = null, int Channel = 0,
        ushort Rank = 0, ushort Spot = 0, uint Item = 0, TreasureRequest Request = default, DateTimeOffset Received = default, int PvPEpoch = 0, bool RequestedInPvP = false,
        long RequestedAt = 0, uint FromTerritory = 0);
    private readonly TreasureSettings settings;
    private readonly IChatGui chat;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly IObjectTable objects;
    private readonly IFramework framework;
    private readonly IGameGui gui;
    private readonly IGameInventory inventory;
    private readonly Action save;
    private readonly Action<string> clipboard;
    private readonly TreasureGameData data;
    private readonly TreasureDetection detection;
    private readonly Func<uint, ushort, OwnTreasureMap?> resolveTreasure;
    private readonly Func<TreasureLocation, bool> validLocation;
    private readonly Func<long> clock;
    private readonly Func<TreasureLocation, TreasureShareResult> shareFlag;
    private readonly Func<uint, uint, int, int, byte[], TreasureLocation?> resolveChatLocation;
    private readonly Func<Dalamud.Game.Text.SeStringHandling.Payloads.PlayerPayload, TreasureOwner>? resolveChatOwner;
    private readonly TreasureQueue queue = new();
    internal event Action<MapChange, int> QueueChanged
    {
        add => queue.Changed += value;
        remove => queue.Changed -= value;
    }
    private readonly ConcurrentQueue<Work> incoming = new();
    private volatile bool sessionDirty = true, configureDirty = true, disposed;
    private int epoch, pending, dropped;
    private int pvpEpoch;
    private long shareAllowedAt, teleportAllowedAt;
    private TreasureTeleportHint? teleportHint;
    private TreasureQuote preview;
    private TreasureEntry? flyingTo;
    private TreasureFlightView? flightView;
    private int flightPvPEpoch, stopFlight;
    internal ITreasureFlight? Flight { get; set; }
    internal bool Flying => flyingTo != null;
    internal ITreasureTeleport? Travel { get; set; }
    internal Action<string>? TeleportError { get; set; }
    private volatile int activeEpoch;
    private string? characterKey;
    private ulong flightCharacter;
    private TreasureOwner? self;
    private long saveAt, undoUntil, addedUntil, shownAt, retryAt, retryUntil, viewDue;
    private OwnTreasureMap? pendingView;
    private uint addedItem;
    private bool decipherHandled;
    private string notice = "";
    public TreasureView View { get; private set; } = TreasureView.Empty;
    // Optional, read-only Spoils hint. Never supply owners, links, territory or coordinates.
    internal string QueueHint()
    {
        if (disposed || sessionDirty || configureDirty || !settings.Enabled || !framework.IsInFrameworkUpdateThread)
            return "";
        var view = View;
        return view.Available
            ? FormattableString.Invariant($"{view.Entries.Length}|{view.Current?.RankId ?? 0}")
            : "";
    }
    public TreasureController(TreasureSettings settings, IChatGui chat, IClientState client, IPlayerState player,
        IObjectTable objects, IFramework framework, IGameGui gui, IGameInventory inventory, IDataManager data,
        ISigScanner scanner, IGameInteropProvider interop, Action save, Action<string> clipboard,
        Func<uint, ushort, OwnTreasureMap?>? resolveTreasure = null,
        Func<TreasureLocation, bool>? validLocation = null, Func<long>? clock = null,
        Func<TreasureLocation, TreasureShareResult>? shareFlag = null,
        Func<uint, uint, int, int, byte[], TreasureLocation?>? resolveChatLocation = null,
        Func<Dalamud.Game.Text.SeStringHandling.Payloads.PlayerPayload, TreasureOwner>? resolveChatOwner = null)
    {
        this.settings = settings; this.chat = chat; this.client = client; this.player = player;
        this.objects = objects; this.framework = framework; this.gui = gui; this.inventory = inventory;
        this.save = save; this.clipboard = clipboard; this.data = new(data);
        this.resolveTreasure = resolveTreasure ?? this.data.ResolveTreasure;
        this.validLocation = validLocation ?? (location => this.data.Resolve(location.TerritoryId, location.MapId, location.RawX, location.RawY, location.Payload) is not null);
        this.clock = clock ?? (() => Environment.TickCount64);
        this.shareFlag = shareFlag ?? (_ => TreasureShareResult.Unavailable);
        this.resolveChatLocation = resolveChatLocation ?? this.data.Resolve;
        this.resolveChatOwner = resolveChatOwner;
        detection = new(scanner, interop, ObserveMapView);
        chat.ChatMessage += OnChat;
        inventory.ItemAddedExplicit += OnAdded;
        inventory.ItemRemovedExplicit += OnRemoved;
        client.Login += OnSession;
        client.Logout += OnLogout;
        client.EnterPvP += OnPvPBoundary;
        client.LeavePvP += OnPvPBoundary;
    }
    public void Configure() { configureDirty = true; }
    public void Request(TreasureAction action, Guid id = default) => Request(new(action, id));
    public void Request(TreasureRequest request)
    {
        var generation = Volatile.Read(ref pvpEpoch);
        // A click in PvP must never become a delayed send after leaving it.
        if (request.Action == TreasureAction.StopFlight)
        {
            // Cancellation must not compete with incoming chat for queue space.
            if (View.Flight?.EntryId == request.EntryId) Interlocked.Exchange(ref stopFlight, 1);
            return;
        }
        var travel = request.Action is TreasureAction.Teleport or TreasureAction.PreviewTeleport
            or TreasureAction.TeleportAndFly or TreasureAction.PreviewFlight;
        Publish(new(activeEpoch, WorkKind.Action, Request: request, PvPEpoch: generation,
            RequestedInPvP: (travel || request.Action == TreasureAction.Share) && client.IsPvP,
            RequestedAt: travel ? clock() : 0, FromTerritory: travel ? client.TerritoryType : 0));
    }
    private void OnPvPBoundary() => Interlocked.Increment(ref pvpEpoch);
    private void OnSession() { Interlocked.Increment(ref epoch); detection.SuspendObservation(); retryUntil = 0; sessionDirty = true; }
    private void OnLogout(int _, int __) => OnSession();
    private void OnAdded(InventoryItemAddedArgs args)
    {
        if (!disposed && settings.Enabled && settings.DetectDeciphered && args.Item.ContainerType == GameInventoryType.KeyItems)
            ObserveKeyAdded(args.Item.ItemId);
    }
    // Primitive ingress shared by native/inventory adapters. No game API is used here.
    internal void ObserveMapView(ushort rank, ushort spot) => Publish(new(activeEpoch, WorkKind.Displayed, Rank: rank, Spot: spot));
    internal void ObserveKeyAdded(uint item) => Publish(new(activeEpoch, WorkKind.Added, Item: item));
    private void OnRemoved(InventoryItemRemovedArgs args)
    {
        if (!disposed && settings.Enabled && args.Item.ContainerType == GameInventoryType.KeyItems)
            Publish(new(activeEpoch, WorkKind.Removed, Item: args.Item.ItemId));
    }
    private void OnChat(IHandleableChatMessage message)
    {
        if (disposed || characterKey is null) return;
        try
        {
            // IClientState.IsPvP is cached by Dalamud and includes every PvP zone.
            // Check before encoding, then recheck on Framework before decoding/recording.
            if (!TreasurePolicy.Capture((int)message.LogKind, settings.Enabled,
                settings.CaptureParty, settings.CaptureAlliance)) return;
            var generation = Volatile.Read(ref pvpEpoch);
            if (client.IsPvP) return;
            var session = activeEpoch;
            // Only copy primitive data during the callback; never retain the borrowed chat object.
            if (!message.Message.Payloads.Any(p => p is Dalamud.Game.Text.SeStringHandling.Payloads.MapLinkPayload)) return;
            var sender = message.Sender.Encode(); var text = message.Message.Encode();
            if (sender.Length <= 1024 && text.Length <= 8192)
                Publish(new(session, WorkKind.Chat, sender, text, (int)message.LogKind, Received: DateTimeOffset.UtcNow, PvPEpoch: generation));
        }
        catch { /* Malformed chat must not affect ordinary chat delivery. */ }
    }
    private void Publish(Work work)
    {
        if (disposed) return;
        if (Interlocked.Increment(ref pending) > 128) { Interlocked.Decrement(ref pending); Interlocked.Increment(ref dropped); return; }
        incoming.Enqueue(work);
    }
    public void Tick()
    {
        // Disabled and unchanged enabled sessions read no game state, clocks, metadata or inventory.
        if (disposed || !sessionDirty && !configureDirty && Volatile.Read(ref pending) == 0 && saveAt == 0 && undoUntil == 0 && retryUntil == 0 && viewDue == 0 && !Flying) return;
        if (!framework.IsInFrameworkUpdateThread) return;
        var now = clock();
        var changed = false;
        if (Interlocked.Exchange(ref dropped, 0) != 0) { notice = "Too many map events arrived at once. Relink any missing flags; saved maps were not removed."; changed = true; }
        if (retryUntil != 0 && now >= retryUntil) { retryUntil = 0; retryAt = 0; }
        else if (retryUntil != 0 && now >= retryAt) { sessionDirty = true; retryAt = now + 500; }
        if (sessionDirty)
        {
            EndFlight();
            sessionDirty = false; Flush(); queue.Detach(); characterKey = null; self = null; notice = "";
            addedItem = 0; addedUntil = 0; shownAt = 0; undoUntil = 0; decipherHandled = false; pendingView = null; viewDue = 0; shareAllowedAt = 0;
            teleportHint = null; teleportAllowedAt = 0; preview = default;
            if (client.IsLoggedIn && player.IsLoaded && player.ContentId != 0 && objects.LocalPlayer is { } local)
            {
                characterKey = player.ContentId.ToString("X16"); self = new(local.Name.TextValue, local.HomeWorld.RowId);
                if (!settings.Characters.TryGetValue(characterKey, out var state))
                    settings.Characters[characterKey] = state = new();
                queue.Bind(state);
                retryUntil = retryAt = 0;
                // A one-time login check validates only the saved current key item, not all inventories.
                if (queue.Current is { } current && CheckKey(current.EventItemId) == false) { queue.Current = null; Dirty(now); }
            }
            else if (client.IsLoggedIn && retryUntil == 0) { retryAt = now + 500; retryUntil = now + 10_000; }
            activeEpoch = epoch; configureDirty = true; changed = true;
        }
        if (configureDirty)
        {
            configureDirty = false;
            detection.SetEnabled(settings.Enabled && settings.DetectDeciphered && characterKey is not null);
            if (!settings.Enabled) { EndFlight(); Interlocked.Increment(ref epoch); activeEpoch = epoch; undoUntil = 0; teleportHint = null; queue.ClearTransient(); pendingView = null; viewDue = 0; }
            changed = true;
        }
        var processed = 0;
        while (processed++ < 32 && incoming.TryDequeue(out var work))
        {
            Interlocked.Decrement(ref pending);
            if (work.Epoch != epoch || characterKey is null || !settings.Enabled) continue;
            try { changed |= Process(work, now); }
            catch { notice = "Treasure-map action unavailable. Your saved queue has been retained."; changed = true; }
        }
        if (undoUntil != 0 && now >= undoUntil) { undoUntil = 0; changed |= queue.Expire(now); }
        if (viewDue != 0 && now >= viewDue)
        {
            var viewed = pendingView; pendingView = null; viewDue = 0;
            if (settings.Enabled && settings.DetectDeciphered && settings.OpenWhenViewed && viewed is not null)
            { try { Open(viewed.Location); } catch { notice = "The world map could not be opened right now."; } changed = true; }
        }
        if (Flying) changed |= AdvanceFlight(now);
        if (saveAt != 0 && now >= saveAt) Flush();
        if (changed) Rebuild(now);
    }
    private bool Process(Work work, long now)
    {
        switch (work.Kind)
        {
            case WorkKind.Chat:
                if (work.PvPEpoch != Volatile.Read(ref pvpEpoch) || !client.IsLoggedIn ||
                    !TreasurePolicy.Capture(work.Channel, settings.Enabled, settings.CaptureParty, settings.CaptureAlliance, client.IsPvP)) return false;
                var changed = false;
                foreach (var f in TreasureLinks.Capture(work.Channel,
                    Dalamud.Game.Text.SeStringHandling.SeString.Parse(work.Sender!),
                    Dalamud.Game.Text.SeStringHandling.SeString.Parse(work.Message!),
                    settings.Enabled, settings.CaptureParty, settings.CaptureAlliance, resolveChatOwner))
                {
                    var location = resolveChatLocation(f.TerritoryId, f.MapId, f.RawX, f.RawY, f.Payload);
                    if (location is null || queue.IsRepost(f.Owner, location, now)) continue;
                    if (queue.Add(f.Owner, location, work.Received, settings.MaximumEntries)) { Dirty(now); changed = true; }
                    else if (queue.Entries.Length >= settings.MaximumEntries) { notice = "Queue limit reached; no unfinished maps were removed."; changed = true; }
                }
                return changed;
            case WorkKind.Added:
                addedItem = work.Item; addedUntil = now + 5000;
                if (queue.Current is { } recent && recent.EventItemId == work.Item && now - shownAt < 5000)
                    return OnDeciphered(recent, now);
                return false;
            case WorkKind.Removed:
                if (queue.Current?.EventItemId != work.Item) return false;
                queue.Current = null; decipherHandled = false; pendingView = null; viewDue = 0; Dirty(now); return true;
            case WorkKind.Displayed:
                if (!settings.DetectDeciphered) return false;
                var own = resolveTreasure(work.Rank, work.Spot);
                if (own is null) { notice = "This treasure location could not be resolved from current game data."; return true; }
                var different = queue.Current is null || queue.Current.RankId != own.RankId || queue.Current.SpotId != own.SpotId;
                if (different) decipherHandled = false;
                queue.Current = own; shownAt = now; Dirty(now);
                if (addedItem == own.EventItemId && now < addedUntil) return OnDeciphered(own, now);
                // Briefly defer classification so an inventory notification arriving after the
                // native display call can still obey the independent decipher/open-view settings.
                pendingView = own; viewDue = now + 250;
                if (settings.AddOwnMap && self is not null) queue.Add(self, own.Location, DateTimeOffset.UtcNow, settings.MaximumEntries);
                return true;
            case WorkKind.Action:
                if (work.Request.Action is TreasureAction.Teleport or TreasureAction.PreviewTeleport
                    or TreasureAction.TeleportAndFly or TreasureAction.PreviewFlight)
                    return Teleport(work, now);
                if (work.Request.Action == TreasureAction.Share && (work.RequestedInPvP || work.PvPEpoch != Volatile.Read(ref pvpEpoch)))
                { notice = "Party flag sharing is unavailable during PvP or a PvP transition."; return true; }
                return Act(work.Request, now);
            default: return false;
        }
    }
    private bool OnDeciphered(OwnTreasureMap map, long now)
    {
        addedItem = 0; addedUntil = 0; pendingView = null; viewDue = 0;
        if (decipherHandled) return true;
        if (settings.OpenAfterDecipher) Open(map.Location);
        if (settings.AddOwnMap && self is not null)
            queue.Add(self, map.Location, DateTimeOffset.UtcNow, settings.MaximumEntries);
        decipherHandled = true; Dirty(now); return true;
    }
    private bool Act(TreasureRequest request, long now)
    {
        var entry = queue.Entries.FirstOrDefault(e => e.Id == request.EntryId);
        switch (request.Action)
        {
            case TreasureAction.Next:
                if (queue.Entries.FirstOrDefault() is { } first) Open(first.Location); break;
            case TreasureAction.Open: if (entry is not null) Open(entry.Location); break;
            case TreasureAction.Share:
                if (entry is not null && self is not null) Share(entry, now);
                break;
            case TreasureAction.Complete:
                if (queue.Remove(request.EntryId, true, now)) { undoUntil = now + 15_000; notice = "Map completed. Undo is available for 15 seconds."; Dirty(now); } break;
            case TreasureAction.Delete: if (queue.Remove(request.EntryId, false, now)) Dirty(now); break;
            case TreasureAction.Up: if (queue.Move(request.EntryId, -1)) Dirty(now); break;
            case TreasureAction.Down: if (queue.Move(request.EntryId, 1)) Dirty(now); break;
            case TreasureAction.MoveBefore:
            case TreasureAction.MoveAfter:
                if (!queue.MoveRelative(request.EntryId, request.TargetId, request.Action == TreasureAction.MoveAfter)) return false;
                Dirty(now); break;
            case TreasureAction.Undo:
                if (queue.Undo(now, settings.MaximumEntries)) { undoUntil = 0; Dirty(now); }
                else notice = "Undo expired or the queue is full."; break;
            case TreasureAction.Clear: queue.Clear(); undoUntil = 0; Dirty(now); break;
            case TreasureAction.OpenMine:
                if (queue.Current is { } current)
                {
                    var key = CheckKey(current.EventItemId);
                    if (key == true) Open(current.Location);
                    else if (key == false) { queue.Current = null; Dirty(now); notice = "The deciphered key item is no longer available. View a treasure map to detect it."; }
                    else notice = "Key items are not ready yet. View the treasure map again after loading.";
                }
                break;
            case TreasureAction.AddMine:
                if (queue.Current is { } mine && self is not null && queue.Add(self, mine.Location, DateTimeOffset.UtcNow, settings.MaximumEntries)) Dirty(now); break;
            case TreasureAction.AddCopy:
                if (entry is not null && queue.Add(entry.Owner, entry.Location, DateTimeOffset.UtcNow, settings.MaximumEntries, additional: true)) Dirty(now); break;
        }
        return true;
    }
    private bool Teleport(Work work, long now)
    {
        if (Flying) return false;
        bool fly = work.Request.Action is TreasureAction.TeleportAndFly or TreasureAction.PreviewFlight;
        bool click = work.Request.Action is TreasureAction.Teleport or TreasureAction.TeleportAndFly;
        var id = work.Request.EntryId;
        var entry = queue.Entries.FirstOrDefault(e => e.Id == id);
        if (entry == null || now < teleportAllowedAt) return false;
        if (!click && teleportHint is { } shown && shown.EntryId == id && shown.IsFlight == fly && shown.Until > now) return false;

        bool Feedback(string message, bool failed = true)
        {
            teleportHint = new(id, message, now + 5000, click, fly);
            if (click)
            {
                notice = message;
                if (failed) try { TeleportError?.Invoke(message); } catch { /* Full Hub retains the notice. */ }
            }
            return true;
        }

        if (work.RequestedInPvP || work.PvPEpoch != Volatile.Read(ref pvpEpoch) || client.IsPvP)
            return Feedback("Teleport is unavailable during PvP or a PvP transition.");
        if (!client.IsLoggedIn || !player.IsLoaded || player.ContentId == 0 ||
            characterKey != player.ContentId.ToString("X16") || client.IsGPosing ||
            work.FromTerritory != client.TerritoryType || now - work.RequestedAt is < 0 or > 1500)
            return Feedback("Travel state changed. Check your location and try again.");
        try
        {
            if (!entry.Location.Valid || !validLocation(entry.Location))
                return Feedback("This saved flag is unavailable in current game data.");
            if (Travel is not { } travel) return Feedback("Teleport services are not ready.");
            // Always re-read attunement, cost and permissions, even after a preview.
            bool local = fly && entry.Location.TerritoryId == work.FromTerritory;
            if (fly)
            {
                if (Flight == null) return Feedback("Treasure flight is unavailable.");
                if (Flight.Check(entry.Location) is { } reason) return Feedback(reason);
            }
            var dive = fly && Flight!.IsDive(entry.Location);
            var quote = local ? new TreasureQuote(0, 0, dive
                                  ? "Underwater treasure · Dive to the flag · No teleport cost"
                                  : "Fly directly to the flag · No teleport cost")
                              : travel.Quote(entry.Location);
            if (!click)
            {
                preview = quote;
                return Feedback(fly && !local && quote.Id != 0
                    ? quote.Text + (dive ? " · Then dive to the underwater treasure" : " · Then fly to the flag")
                    : quote.Text);
            }
            if (!local && quote.Id == 0) return Feedback(quote.Text);
            if (teleportHint is { IsResult: false } hint && hint.EntryId == id && hint.IsFlight == fly && hint.Until > now &&
                (preview.Id != quote.Id || preview.Fare < quote.Fare))
                return Feedback("Destination or fare changed. Check the new quote and click again. " + quote.Text);

            if (fly)
            {
                // Reserve the entire trip before spending any gil. A failed reservation
                // never degrades silently to a paid teleport.
                flyingTo = entry;
                flightCharacter = player.ContentId;
                flightPvPEpoch = work.PvPEpoch;
                if (Flight!.Begin(entry.Location, !local, now) is { } blocked)
                {
                    EndFlight();
                    return Feedback(blocked);
                }
            }
            teleportAllowedAt = now + 2000;
            if (!local && !travel.Send(quote.Id))
            {
                EndFlight();
                return Feedback("Teleport unavailable. Stand still and check that Teleport is ready.");
            }
            return Feedback(local ? quote.Text : "Teleport requested · " + quote.Text, false);
        }
        catch
        {
            EndFlight();
            return Feedback("Could not confirm travel. Check the game before trying again.");
        }
    }

    private bool AdvanceFlight(long now)
    {
        var entry = flyingTo!;
        string? result;
        try
        {
            if (Interlocked.Exchange(ref stopFlight, 0) != 0 || !queue.Entries.Contains(entry))
                result = "Treasure flight stopped.";
            else if (sessionDirty || !client.IsLoggedIn || client.IsPvP || client.IsGPosing ||
                Volatile.Read(ref pvpEpoch) != flightPvPEpoch ||
                player.IsLoaded && player.ContentId != 0 && flightCharacter != player.ContentId)
                result = "Treasure flight stopped because the game session changed.";
            else if ((result = Flight!.Tick(now)) == null)
            {
                var status = Flight.Status;
                if (flightView?.Status == status) return false;
                flightView = new(entry.Id, status);
                return true;
            }
        }
        catch { result = "Treasure flight interrupted. Check MappingTheRealm."; }
        EndFlight();
        notice = result;
        teleportHint = new(entry.Id, notice, now + 5000, true, true);
        try { TeleportError?.Invoke(notice); } catch { /* Visible on the Hub page. */ }
        return true;
    }

    private void EndFlight()
    {
        if (flyingTo == null) return;
        flyingTo = null;
        flightView = null;
        Interlocked.Exchange(ref stopFlight, 0);
        try { Flight?.Stop(); } catch { /* The navigation owner also stops on disposal. */ }
    }

    private bool Open(TreasureLocation location)
    {
        if (!client.IsLoggedIn || !validLocation(location))
        { notice = "The saved map is unavailable in current game data."; return false; }
        var success = gui.OpenMapWithMapLink(TreasureLinks.Restore(location));
        notice = success ? "Map flag opened." : "The world map could not be opened right now."; return success;
    }
    private void Share(TreasureEntry entry, long now)
    {
        if (!client.IsLoggedIn || client.IsPvP || !player.IsLoaded)
        { notice = "Party flag sharing is unavailable during PvP or character loading."; return; }
        if (now < shareAllowedAt) { notice = "Please wait briefly before sharing another flag."; return; }
        if (!entry.Location.Valid || !validLocation(entry.Location)) { notice = "The saved map is unavailable in current game data."; return; }
        // One attempt per explicit click, with a shared cooldown across both windows.
        shareAllowedAt = now + 1500;
        var result = shareFlag(entry.Location);
        if (result is TreasureShareResult.Submitted or TreasureShareResult.Prepared or TreasureShareResult.Unconfirmed)
            queue.Shared(entry.Location, self!, now);
        switch (result)
        {
            case TreasureShareResult.Submitted:
                notice = "Party flag command submitted to the game. Check party chat for delivery.";
                break;
            case TreasureShareResult.Prepared:
                clipboard(TreasurePartyShare.Command);
                notice = "Flag prepared without opening the map. Paste /p <flag> into party chat and press Enter.";
                break;
            case TreasureShareResult.Unconfirmed:
                notice = "Party flag submission could not be confirmed. Check chat before trying again.";
                break;
            case TreasureShareResult.NoParty:
                notice = "Join a party before sharing a flag.";
                break;
            case TreasureShareResult.FlagUnavailable:
                notice = "The exact saved flag could not be restored. Nothing was sent.";
                break;
            default:
                notice = "Party chat is unavailable right now. Nothing was sent.";
                break;
        }
    }
    private bool? CheckKey(uint item)
    {
        try { var items = inventory.GetInventoryItems(GameInventoryType.KeyItems); if (items.Length == 0) return null;
            foreach (ref readonly var slot in items) if (slot.ItemId == item && slot.Quantity > 0) return true; }
        catch { return null; }
        return false;
    }
    private void Dirty(long now) { if (saveAt == 0) saveAt = now + 300; }
    private void Flush() { if (saveAt == 0) return; saveAt = 0; save(); }
    private void Rebuild(long now) => View = new(characterKey is not null && settings.Enabled, queue.Entries,
        queue.Current, queue.CanUndo(now), detection.Status, notice) { TeleportHint = teleportHint, Flight = flightView };
    public void Dispose()
    {
        if (disposed) return; disposed = true; Interlocked.Increment(ref epoch);
        chat.ChatMessage -= OnChat; inventory.ItemAddedExplicit -= OnAdded; inventory.ItemRemovedExplicit -= OnRemoved;
        client.Login -= OnSession; client.Logout -= OnLogout;
        client.EnterPvP -= OnPvPBoundary; client.LeavePvP -= OnPvPBoundary;
        EndFlight();
        detection.Dispose(); Flush(); while (incoming.TryDequeue(out _)) { } pending = 0;
        queue.Detach(); View = TreasureView.Empty;
    }
}
