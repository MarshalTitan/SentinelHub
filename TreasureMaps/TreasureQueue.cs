namespace SentinelHub.TreasureMaps;

internal enum MapChange { Added, Removed, Restored, Cleared }

// One character at a time. Undo is a single short-lived RAM-only slot, not a history.
public sealed class TreasureQueue
{
    private CharacterTreasureQueue state = new();
    private TreasureEntry[] snapshot = [];
    private (TreasureEntry Entry, int Index, long Expires)? undo;
    // Bounded RAM-only tickets for several distinct shares awaiting local chat echoes.
    private readonly List<(TreasureLocation Location, TreasureOwner Self, long Expires)> reposts = new(24);
    internal event Action<MapChange, int>? Changed;
    public TreasureEntry[] Entries => snapshot;
    public OwnTreasureMap? Current { get => state.Current; set => state.Current = value; }
    public bool CanUndo(long now) => undo is { } u && now < u.Expires;
    public void Bind(CharacterTreasureQueue value) { state = value; undo = null; reposts.Clear(); Rebuild(); }
    public void Detach() { state = new(); snapshot = []; undo = null; reposts.Clear(); }
    public bool Add(TreasureOwner owner, TreasureLocation location, DateTimeOffset received, int maximum, bool additional = false)
    {
        if (!owner.Valid || !location.Valid || state.Entries.Count >= maximum) return false;
        if (!additional && state.Entries.Any(e => e.Owner.Key == owner.Key && e.Location.SameFlag(location))) return false;
        state.Entries.Add(new(Guid.NewGuid(), owner, location, received));
        Rebuild(); Changed?.Invoke(MapChange.Added, snapshot.Length); return true;
    }
    public bool Remove(Guid id, bool complete, long now)
    {
        var index = state.Entries.FindIndex(e => e.Id == id); if (index < 0) return false;
        var value = state.Entries[index]; state.Entries.RemoveAt(index);
        if (complete) undo = (value, index, now + 15_000);
        else if (undo?.Entry.Id == id) undo = null;
        Rebuild(); Changed?.Invoke(MapChange.Removed, snapshot.Length); return true;
    }
    public bool Undo(long now, int maximum)
    {
        if (!CanUndo(now) || state.Entries.Count >= maximum) return false;
        var u = undo!.Value; undo = null;
        if (state.Entries.Any(e => e.Id == u.Entry.Id)) return false;
        state.Entries.Insert(Math.Clamp(u.Index, 0, state.Entries.Count), u.Entry);
        Rebuild(); Changed?.Invoke(MapChange.Restored, snapshot.Length); return true;
    }
    public bool Move(Guid id, int delta)
    {
        var from = state.Entries.FindIndex(e => e.Id == id); var to = from + delta;
        if (from < 0 || to < 0 || to >= state.Entries.Count || Math.Abs(delta) != 1) return false;
        (state.Entries[from], state.Entries[to]) = (state.Entries[to], state.Entries[from]); Rebuild(); return true;
    }
    public void Clear()
    {
        var count = state.Entries.Count;
        state.Entries.Clear(); undo = null; reposts.Clear(); Rebuild();
        if (count > 0) Changed?.Invoke(MapChange.Cleared, 0);
    }
    public bool MoveRelative(Guid id, Guid targetId, bool after)
    {
        var from = state.Entries.FindIndex(e => e.Id == id);
        var target = state.Entries.FindIndex(e => e.Id == targetId);
        if (from < 0 || target < 0 || from == target) return false;
        var to = target + (after ? 1 : 0);
        if (from < to) to--;
        if (from == to) return false;
        var entry = state.Entries[from]; state.Entries.RemoveAt(from); state.Entries.Insert(to, entry);
        Rebuild(); return true;
    }
    public void ClearTransient() { undo = null; reposts.Clear(); }
    public void Shared(TreasureLocation location, TreasureOwner self, long now)
    {
        reposts.RemoveAll(r => now >= r.Expires || r.Self.Key == self.Key && r.Location.SameFlag(location));
        if (reposts.Count == 24) reposts.RemoveAt(0);
        reposts.Add((location, self, now + 30_000));
    }
    public bool IsRepost(TreasureOwner owner, TreasureLocation location, long now)
    {
        foreach (var r in reposts)
            if (now < r.Expires && location.SameFlag(r.Location) && owner.Key == r.Self.Key) return true;
        return false;
    }
    public bool Expire(long now)
    {
        var changed = undo is { } u && now >= u.Expires;
        if (changed) undo = null;
        reposts.RemoveAll(r => now >= r.Expires);
        return changed;
    }
    private void Rebuild() => snapshot = state.Entries.ToArray();
}

public static class TreasurePolicy
{
    // Dalamud XivChatType: Party 14, Alliance 15, CrossParty 32. PvPTeam 36 is never admitted.
    public static bool Capture(int channel, bool enabled, bool party, bool alliance, bool inPvP = false)
        => enabled && !inPvP && ((channel == 14 || channel == 32) && party || channel == 15 && alliance);
    public static int Raw(float world) => checked((int)(world * 1000f));
    public static float Display(int raw, ushort size, short offset)
    {
        if (size == 0) throw new ArgumentOutOfRangeException(nameof(size));
        var scale = size / 100f;
        return 1 + 41f / scale * (((raw / 1000f + offset) * scale + 1024f) / 2048f);
    }
}

public static class TreasureNativeBoundary
{
    public static T Forward<T>(Func<T> original, Action observe)
    {
        var result = original(); // Exactly once, before any observation, including on failure.
        try { observe(); } catch { }
        return result;
    }
}
