namespace SentinelHub.Readiness;

public sealed class NotificationManager(ReadinessSettings options)
{
    private sealed class Slot
    {
        public CheckReading Reading;
        public int LastReason, Duty, ObservedDuty;
        public ReadinessSeverity LastSeverity;
        public long SnoozeUntil, ShownAt, ExpiresAt;
        public bool Dismissed, IgnoreLogin, Pending;
    }

    private readonly Slot[] slots = ReadinessPolicy.Checks.Select(_ => new Slot()).ToArray();
    public ActiveNotice[] Visible { get; private set; } = [];

    public void Reset()
    {
        foreach (var slot in slots)
        {
            slot.Reading = default;
            slot.LastReason = slot.Duty = slot.ObservedDuty = 0;
            slot.LastSeverity = ReadinessSeverity.Unavailable;
            slot.SnoozeUntil = slot.ShownAt = slot.ExpiresAt = 0;
            slot.Dismissed = slot.IgnoreLogin = slot.Pending = false;
        }
        Visible = [];
    }

    public bool Observe(ReadOnlySpan<CheckSignal> signals, long now, int duty, bool combat)
    {
        var announced = false;
        foreach (var signal in signals)
        {
            var reading = signal.Reading;
            var slot = slots[(int)reading.Check];
            var rule = options.Rule(reading.Check);
            slot.Reading = reading;
            if (slot.ObservedDuty != duty)
            {
                slot.ObservedDuty = duty;
                slot.ShownAt = slot.ExpiresAt = 0;
            }
            if (slot.Duty != 0 && slot.Duty != duty)
            {
                slot.Duty = 0;
                slot.ShownAt = 0;
                slot.LastReason = 0;
                slot.LastSeverity = ReadinessSeverity.Unavailable;
            }
            if (!rule.Enabled || reading.Severity == ReadinessSeverity.Ready)
            {
                slot.LastReason = 0;
                slot.LastSeverity = ReadinessSeverity.Unavailable;
                slot.Pending = slot.Dismissed = false;
                slot.ExpiresAt = 0;
                continue;
            }
            if (!reading.Problem || !signal.Eligible)
            {
                slot.ExpiresAt = 0;
                continue;
            }
            if (signal.ConditionTrigger && (slot.LastReason != reading.Reason || reading.Severity > slot.LastSeverity))
                slot.Pending = true;
            if (signal.EventTrigger && (slot.ShownAt == 0 || now - slot.ShownAt >= 12_000))
                slot.Pending = true;
            if (slot.Dismissed || slot.IgnoreLogin || slot.Duty != 0 || now < slot.SnoozeUntil)
            {
                slot.ExpiresAt = 0;
                continue;
            }
            if (combat && rule.QuietInCombat) continue;
            if (!slot.Pending) continue;
            slot.Pending = false;
            slot.LastReason = reading.Reason;
            slot.LastSeverity = reading.Severity;
            slot.ShownAt = now;
            slot.ExpiresAt = now + options.AlertSeconds * 1000L;
            announced = true;
        }
        Refresh(now, combat);
        return announced;
    }

    public void Act(ReadinessCheck check, AlertAction action, long now, int duty, bool combat)
    {
        var slot = slots[(int)check];
        switch (action)
        {
            case AlertAction.Dismiss: slot.Dismissed = true; slot.Pending = false; break;
            case AlertAction.IgnoreDuty when duty != 0: slot.Duty = duty; slot.Pending = false; break;
            case AlertAction.IgnoreDuty: return;
            case AlertAction.IgnoreLogin: slot.IgnoreLogin = true; slot.Pending = false; break;
            case AlertAction.Disable: options.Rule(check).Enabled = false; slot.Pending = false; break;
            default:
                slot.SnoozeUntil = now + 60_000L * (action switch
                {
                    AlertAction.Snooze5 => 5, AlertAction.Snooze15 => 15,
                    AlertAction.Snooze30 => 30, AlertAction.Snooze60 => 60, _ => 0,
                });
                slot.Pending = true;
                break;
        }
        slot.ExpiresAt = 0;
        Refresh(now, combat);
    }

    public void Refresh(long now, bool combat)
    {
        // The caller samples on a bounded cadence. Avoid rebuilding unchanged visible payloads.
        Span<int> selected = stackalloc int[slots.Length];
        var count = 0;
        for (var i = 0; i < slots.Length; i++)
        {
            var candidate = slots[i];
            if (candidate.ExpiresAt <= now || !candidate.Reading.Problem) continue;
            var rule = options.Rule(candidate.Reading.Check);
            if (!rule.Enabled || (combat && rule.QuietInCombat)) continue;
            var at = count;
            while (at > 0)
            {
                var previous = slots[selected[at - 1]];
                if (previous.Reading.Severity > candidate.Reading.Severity
                    || (previous.Reading.Severity == candidate.Reading.Severity && previous.ShownAt >= candidate.ShownAt)) break;
                selected[at] = selected[at - 1];
                at--;
            }
            selected[at] = i;
            count++;
        }
        count = Math.Min(count, options.MaxVisible);
        var same = count == Visible.Length;
        for (var i = 0; same && i < count; i++)
        {
            var slot = slots[selected[i]];
            same = Visible[i] == new ActiveNotice(slot.Reading, slot.ShownAt, slot.ExpiresAt);
        }
        if (same) return;
        var next = new ActiveNotice[count];
        for (var i = 0; i < count; i++)
        {
            var slot = slots[selected[i]];
            next[i] = new(slot.Reading, slot.ShownAt, slot.ExpiresAt);
        }
        Visible = next;
    }
}
