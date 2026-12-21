namespace SentinelHub.DeathRecaps;

// One bounded history per observed actor. Unchanged samples allocate nothing.
public sealed class DeathLedger
{
    private sealed class Track
    {
        public readonly Queue<RecapEvent> Events = new();
        public Dictionary<uint, int>? Sources;
        public uint Hp, Max;
        public byte Shield;
        public bool Alive, Initialized, StatusKnown, Pending;
        public RecapStatus[] Statuses = [];
        public DateTimeOffset SampledAt, LastWritten;
    }
    private readonly Dictionary<uint, Track> tracks = new(8);
    private long order;
    public bool Truncated { get; private set; }
    public void Clear() { tracks.Clear(); Truncated = false; }
    public void RemoveAbsent(ReadOnlySpan<uint> ids)
    {
        if (tracks.Count == 0) return;
        Span<uint> remove = stackalloc uint[8]; var count = 0;
        foreach (var id in tracks.Keys) if (!ids.Contains(id) && count < remove.Length) remove[count++] = id;
        for (var i = 0; i < count; i++) tracks.Remove(remove[i]);
    }
    public bool Vitals(uint id, DateTimeOffset now, uint hp, uint maximum, byte shield, RecapStatus[] statuses, bool statusKnown = true)
    {
        if (!tracks.TryGetValue(id, out var t)) { if (tracks.Count >= 8) return false; tracks[id] = t = new(); }
        var died = t.Initialized && t.Alive && hp == 0;
        if (hp > 0 && t.Initialized && !t.Alive) {
            t.Events.Clear(); t.Sources?.Clear(); t.Pending = t.Initialized = t.StatusKnown = false;
        }
        var statusChange = statusKnown && (!t.StatusKnown || !t.Statuses.AsSpan().SequenceEqual(statuses));
        if (died && (t.LastWritten != t.SampledAt || t.StatusKnown && !HasCurrentFrame(t))) Previous(t, true);
        if (!t.Initialized || hp != t.Hp || maximum != t.Max || shield != t.Shield || statusChange || t.Pending || t.StatusKnown != statusKnown) {
            // Always carry last-known statuses on a death. An explicit empty frame distinguishes
            // a removal from an unrelated HP change. Older records have no StatusSample flag.
            var include = statusKnown && (statusChange || died);
            Add(t, new(now, ++order, statusChange && t.Initialized && hp == t.Hp ? RecapEventKind.Status : RecapEventKind.Vitals,
                "", 0, 0, "HP and shield sample", null, hp, maximum, shield, include ? statuses : [],
                "Sampled HP and barrier percentage.") { StatusSample = include, StatusDisabled = !statusKnown });
            t.LastWritten = now;
        }
        t.Hp = hp; t.Max = maximum; t.Shield = shield; t.Statuses = statuses; t.Alive = hp > 0; t.Initialized = true;
        t.StatusKnown = statusKnown; t.SampledAt = now; t.Pending = false;
        Prune(t, now); return died;
    }
    private static bool HasCurrentFrame(Track track)
    {
        foreach (var e in track.Events) if (e.StatusSample && e.At == track.SampledAt) return true;
        return false;
    }
    private void Previous(Track t, bool dying = false)
    {
        Add(t, new(t.SampledAt, ++order, RecapEventKind.Vitals, "", 0, 0, "HP and shield sample", null, t.Hp, t.Max, t.Shield,
            dying && t.StatusKnown ? t.Statuses : [], "Sample taken before the next observation.")
            { StatusSample = dying && t.StatusKnown, StatusDisabled = !t.StatusKnown });
        t.LastWritten = t.SampledAt;
    }
    public void Action(uint target, RecapEvent e, uint source = 0)
    {
        if (!tracks.TryGetValue(target, out var t) || !t.Alive) return;
        if (!t.Pending && t.SampledAt <= e.At && t.LastWritten != t.SampledAt) Previous(t);
        t.Pending = true;
        int token = e.SourceToken;
        if (source != 0 && source != 0xe0000000) {
            if (source == target) token = -1;
            else {
                t.Sources ??= new();
                if (!t.Sources.TryGetValue(source, out token) && t.Sources.Count < 2048)
                    t.Sources[source] = token = t.Sources.Count + 1;
            }
        }
        Add(t, e with { Order = ++order, SourceToken = token });
    }
    public RecapEvent[] Snapshot(uint id, DateTimeOffset now) => tracks.TryGetValue(id, out var t)
        ? t.Events.Where(e => e.At <= now && e.At >= now.AddSeconds(-60)).OrderBy(e => e.At).ThenBy(e => e.Order).ToArray() : [];
    private void Add(Track t, RecapEvent e)
    {
        while (t.Events.Count >= DeathPolicy.MaximumEvents) { t.Events.Dequeue(); Truncated = true; }
        t.Events.Enqueue(e); Prune(t, e.At);
    }
    private static void Prune(Track t, DateTimeOffset now) { while (t.Events.TryPeek(out var e) && now - e.At > TimeSpan.FromSeconds(60)) t.Events.Dequeue(); }
}
