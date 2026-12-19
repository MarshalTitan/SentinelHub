namespace SentinelHub.Ecosystem;

internal readonly record struct CardSummary(string Line, string Detail)
{
    internal static readonly CardSummary Unavailable = new("Summary unavailable", "Open the plugin for details");

    internal static CardSummary Parse(string? raw)
    {
        if (raw is not { Length: > 0 and <= 160 }) return Unavailable;
        var lines = raw.Replace("\r\n", "\n").Trim().Split('\n', StringSplitOptions.TrimEntries);
        if (lines.Length > 2 || lines[0].Length == 0 || lines.Any(s => s.Any(char.IsControl))) return Unavailable;
        return new(lines[0], lines.Length == 2 ? lines[1] : "");
    }
}

// The UI requests only visible data. IPC always runs on a subsequent framework update.
// Provider text stays in this bounded, per-session cache, never in diagnostics or settings.
internal sealed class CompanionCards(Func<string, string?> read, Func<bool> capturePreview, Func<int>? readWindow = null)
{
    internal const string Rewind = "SentinelRewind";
    internal const string Inventory = "SentinelInventory";
    internal const string CaptureChannel = "Sentinel.SentinelRewind.Capture.v1";
    internal const string WindowChannel = "Sentinel.SentinelScheduler.Window.v1";
    private const string Supplies = "Sentinel.SentinelInventory.Readiness.v1";

    private sealed class Slot(string owner, string channel)
    {
        internal readonly string Owner = owner, Channel = channel;
        internal bool Requested;
        internal long Next;
        internal CardSummary Text;
    }

    private readonly Dictionary<string, Slot> slots = new()
    {
        [Rewind] = new(Rewind, "Sentinel.SentinelRewind.Summary.v1"),
        ["SentinelDuo"] = new("SentinelDuo", "Sentinel.SentinelDuo.Summary.v1"),
        ["SentinelGoals"] = new("SentinelGoals", "Sentinel.SentinelGoals.Summary.v1"),
        [Inventory] = new(Inventory, "Sentinel.SentinelInventory.Summary.v1"),
        ["SentinelSpoils"] = new("SentinelSpoils", "Sentinel.SentinelSpoils.Summary.v1"),
        ["SentinelFarms"] = new("SentinelFarms", "Sentinel.SentinelFarms.Summary.v1"),
        ["SentinelReset"] = new("SentinelReset", "Sentinel.SentinelReset.Summary.v1"),
        [Supplies] = new(Inventory, Supplies),
        [WindowChannel] = new("SentinelScheduler", WindowChannel)
    };
    private bool pendingCapture, requested;
    private long captureUntil;
    private string? captureStatus;
    internal static bool Supports(string? id) => id is Rewind or "SentinelDuo" or "SentinelGoals" or Inventory
        or "SentinelSpoils" or "SentinelFarms" or "SentinelReset";

    internal CardSummary Request(string id)
    {
        var slot = slots[id];
        requested = slot.Requested = true;
        return slot.Text;
    }

    internal CardSummary RequestForecast(long now)
    {
        var result = Request(WindowChannel);
        // A previously scrolled-out card cannot show an old window on its first frame back.
        return now >= slots[WindowChannel].Next ? default : result;
    }

    internal string? RequestSupplies() => Request(Supplies).Line;
    internal string? CaptureStatus => Environment.TickCount64 < captureUntil ? captureStatus : null;
    internal void QueueCapture() => pendingCapture = true;

    internal void Reset()
    {
        foreach (var slot in slots.Values)
        {
            slot.Next = 0;
            slot.Text = default;
            slot.Requested = false;
        }
        requested = pendingCapture = false;
        captureStatus = null;
    }

    internal void Tick(bool visible, HubSnapshot snapshot, long now)
    {
        if (pendingCapture)
        {
            pendingCapture = false;
            var opened = false;
            // The action delegate also rechecks live inventory to handle unloads between frames.
            try { opened = Loaded(Rewind) && capturePreview(); } catch { }
            captureStatus = opened ? "Preview opened" : "Capture unavailable";
            captureUntil = now + 5000;
        }
        if (!requested) return;
        requested = false;
        foreach (var slot in slots.Values)
        {
            if (!slot.Requested) continue;
            slot.Requested = false;
            if (!visible || !Loaded(slot.Owner))
            {
                slot.Next = 0;
                slot.Text = default;
                continue;
            }
            if (now < slot.Next) continue;
            slot.Next = now + 2000;
            if (slot.Channel == WindowChannel)
            {
                int minutes = -1;
                try { minutes = readWindow?.Invoke() ?? -1; } catch { /* Optional provider may have unloaded. */ }
                slot.Text = minutes switch
                {
                    -2 => new("Busy", "Scheduler reports an active or reserved activity."),
                    0 => new("Open", "Scheduler reports an open Big Fish window."),
                    > 0 and <= 100000 => new($"{minutes} min", "Time until Scheduler's next Big Fish window, rounded up."),
                    _ => default
                };
                continue;
            }
            string? raw = null;
            try { raw = read(slot.Channel); } catch { /* An update or unload can remove an optional endpoint. */ }
            if (slot.Channel == Supplies)
                slot.Text = raw is { Length: > 0 and <= 220 } && !raw.Any(char.IsControl) && !string.IsNullOrWhiteSpace(raw)
                    ? new(raw.Trim(), "") : default;
            else slot.Text = CardSummary.Parse(raw);
        }

        bool Loaded(string id)
        {
            foreach (var row in snapshot.Plugins)
                if (row.Component.Id == id) return row.State == Presence.Loaded;
            return false;
        }
    }
}
