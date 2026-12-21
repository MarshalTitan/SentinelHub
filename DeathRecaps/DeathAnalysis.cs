namespace SentinelHub.DeathRecaps;

public enum RecapChange { Vitals, Damage, Healing, Shield, Present, Applied, Removed, Stacks }
public sealed record RecapLine(RecapEvent Event, RecapChange Change, RecapStatus? Status,
    uint? SampleBefore, uint? SampleAfter, byte? PreviousShield);
public sealed record DamageInterval(int Seconds, long? Amount);

// Constructed once when the selected recap or review duration changes. Game services
// are intentionally unavailable here. No attribution can be inferred from an HP delta.
public sealed class DeathAnalysis
{
    public RecapLine[] Lines { get; }
    public RecapEvent[] Samples { get; }
    public RecapEvent[] Effects { get; }
    public DamageInterval[] Damage { get; }
    public long? DamageTotal { get; }
    public long? HealingTotal { get; }
    public double? LastHealingSeconds { get; }
    public int Attackers { get; }
    public bool UnknownAttackers { get; }
    public RecapEvent? LastAlive { get; }
    public RecapStatus[]? Active { get; }
    public bool Limited { get; }
    public int LateEvents { get; }
    public int Seconds { get; }
    public const int MaxStatusChanges = 1024;
    private static bool Effect(RecapEvent e) => e.Kind is RecapEventKind.Damage or RecapEventKind.Healing;
    private static long? Total(IEnumerable<RecapEvent> events, RecapEventKind kind)
    {
        long? total = null;
        foreach (var e in events) if (e.Kind == kind && e.Amount is {} amount)
            total = (total ?? 0) + amount;
        return total;
    }

    public DeathAnalysis(DeathRecord record, int review)
    {
        Seconds = review is 10 or 30 or 60 ? review : 30;
        var until = record.At;
        var start = until.ToUniversalTime().UtcTicks < TimeSpan.FromSeconds(Seconds).Ticks
            ? DateTimeOffset.MinValue : until.ToUniversalTime().AddSeconds(-Seconds);
        var all = record.Events.Where(e => e.At <= until && until - e.At <= TimeSpan.FromSeconds(60))
            .OrderBy(e => e.At).ThenBy(e => e.Order).ToArray();
        LateEvents = record.Events.Count(e => e.At > until);
        var effects = all.Where(Effect).ToArray();
        Effects = effects.Where(e => e.At >= start).ToArray();
        Samples = all.Where(e => e.Hp.HasValue && !Effect(e) && e.At >= start).ToArray();
        DamageTotal = Total(Effects, RecapEventKind.Damage);
        HealingTotal = Total(Effects, RecapEventKind.Healing);
        Damage = new[] { 5, 10, 15, 30, 60 }.Select(s =>
            new DamageInterval(s, Total(effects.Where(e => (until - e.At).TotalSeconds <= s), RecapEventKind.Damage))).ToArray();
        if (effects.LastOrDefault(e => e.Kind == RecapEventKind.Healing && e.Amount > 0) is {} heal)
            LastHealingSeconds = (until - heal.At).TotalSeconds;
        var hits = effects.Where(e => e.Kind == RecapEventKind.Damage && e.Amount > 0).ToArray();
        Attackers = hits.Where(e => e.SourceToken > 0).Select(e => e.SourceToken).Distinct().Count();
        UnknownAttackers = hits.Any(e => e.SourceToken == 0);

        var rows = new List<RecapLine>(all.Length);
        RecapStatus[]? previous = null;
        RecapEvent? before = null;
        var changes = 0;
        // Pre-compute the next actual sample once. A pair can bracket more than one effect.
        var next = new RecapEvent?[all.Length];
        RecapEvent? after = null;
        for (int i = all.Length - 1; i >= 0; i--) {
            next[i] = after;
            if (all[i].Hp.HasValue && !Effect(all[i])) after = all[i];
        }
        for (int i = 0; i < all.Length; i++) {
            var e = all[i];
            if (Effect(e)) {
                if (e.At < start) continue;
                uint? pre = before != null && (e.At - before.At).TotalMilliseconds <= 500 ? before.Hp : null;
                uint? post = next[i] is {} sample && (sample.At - e.At).TotalMilliseconds <= 500 ? sample.Hp : null;
                rows.Add(new(e, e.Kind == RecapEventKind.Healing ? RecapChange.Healing : RecapChange.Damage,
                    null, pre, post, before?.ShieldPercent));
                continue;
            }
            bool visible = e.At >= start;
            if (visible && e.Hp != null && (before == null || before.Hp != e.Hp || before.MaxHp != e.MaxHp || e.Hp == 0))
                rows.Add(new(e, RecapChange.Vitals, null, before?.Hp, e.Hp, before?.ShieldPercent));
            if (visible && e.ShieldPercent is {} shield && (before is null ? shield > 0 : before.ShieldPercent != shield))
                rows.Add(new(e, RecapChange.Shield, null, before?.Hp, e.Hp, before?.ShieldPercent));

            // Legacy nonempty lists still describe a sample. An empty legacy HP row
            // carries no information about whether the previous statuses expired.
            if (e.StatusDisabled) previous = null;
            if (e.StatusSample || e.Statuses.Length > 0 || e.Kind == RecapEventKind.Status) {
                if (visible) {
                    void Add(RecapChange change, RecapStatus s)
                    {
                        if (++changes > MaxStatusChanges) return;
                        rows.Add(new(e, change, s, before?.Hp, e.Hp, before?.ShieldPercent));
                    }
                    // A status can be applied by multiple players. Consume each instance once.
                    var matched = new bool[previous?.Length ?? 0];
                    foreach (var s in e.Statuses) {
                        int found = -1;
                        for (int j = 0; j < matched.Length; j++) {
                            if (matched[j] || previous![j].Id != s.Id || previous[j].Origin != s.Origin) continue;
                            found = j;
                            if (previous[j].Stacks == s.Stacks) break;
                        }
                        if (found < 0) Add(previous is null ? RecapChange.Present : RecapChange.Applied, s);
                        else {
                            matched[found] = true;
                            if (previous![found].Stacks != s.Stacks) Add(RecapChange.Stacks, s);
                        }
                    }
                    for (int j = 0; j < matched.Length; j++)
                        if (!matched[j]) Add(RecapChange.Removed, previous![j]);
                }
                previous = e.Statuses;
            }
            if (e.Hp != null) {
                before = e;
                if (e.Hp > 0) { LastAlive = e; Active = previous; }
            }
        }
        Limited = changes > MaxStatusChanges;
        Lines = rows.ToArray();
    }

    public static StatusRole Classify(byte category, string name, string description)
    {
        bool Contains(string phrase) => description.Contains(phrase, StringComparison.OrdinalIgnoreCase);
        if (category == 2) {
            if (Contains("damage over time") || Contains("sustaining periodic damage")) return StatusRole.PeriodicDamage;
            if (Contains("damage taken is increased") || Contains("damage taken is significantly increased") ||
                name.EndsWith("Vulnerability Up", StringComparison.OrdinalIgnoreCase)) return StatusRole.Vulnerability;
            return StatusRole.Debuff;
        }
        if (category != 1) return StatusRole.Unknown;
        if (Contains("barrier") && (Contains("damage") || Contains("nullifying"))) return StatusRole.Shield;
        if (Contains("damage taken is reduced") || Contains("reducing damage taken") ||
            Contains("damage taken is significantly reduced") || Contains("impervious to most attacks"))
            return StatusRole.Mitigation;
        return StatusRole.Buff;
    }

    public static uint? Overkill(RecapFatal fatal) => fatal.Overkill ??
        (fatal.Amount is {} amount ? DeathPolicy.Overkill(amount, fatal.HpBefore, fatal.ShieldBefore) : null);
}
