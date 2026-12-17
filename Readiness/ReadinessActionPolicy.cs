namespace SentinelHub.Readiness;

internal static class ReadinessActionPolicy
{
    public const uint GradeEight = 33916;
    public const int FullSpiritbond = 10_000;

    public static bool NeedsInventory(ReadinessSettings s) => s.AutoRepair || s.AutoExtract || FoodId(s) != 0;
    public static bool Enabled(ReadinessSettings s) => NeedsInventory(s) || MainTank(s);
    public static bool NeedsStatus(ReadinessSettings s) => FoodId(s) != 0 || MainTank(s);
    public static bool MainTank(ReadinessSettings s) => s.AutoStance && s.MainTank && !s.StanceOffTank;
    public static int ConditionPercent(uint raw) => raw == 0 ? 0 : (int)Math.Clamp(raw / 300, 1u, 100u);
    public static bool RequiresRepair(ReadinessSettings s, uint raw) => s.AutoRepair && raw < 30_000
        && ConditionPercent(raw) <= (s.RepairAtCritical ? s.RepairCritical : s.RepairWarning);
    public static bool CanSelfRepair(int level, int required) => level >= Math.Max(1, required - 10);
    public static bool EnoughDarkMatter(int count, int damaged) => damaged > 0 && count >= damaged;

    public static uint FoodId(ReadinessSettings s) => s.AutoFood && s.FoodItemId is > 0 and < 500_000
        ? s.FoodItemId + (s.FoodHq ? 1_000_000u : 0u) : 0;

    public static bool NeedsMeal(ReadinessSettings s, PartyFoodMember local, bool fighting)
        => FoodId(s) != 0 && !fighting && local.Local && (local.Food == FoodState.Missing
            || (local.Food is FoodState.Active or FoodState.Expiring && local.Seconds is > 0 and < 120));

    public static bool CanEnableStance(ReadinessSettings s, PartyFoodMember local, int level, int required,
        bool unlocked, uint adjustedAction) => MainTank(s) && local.Local && local.Stance == false
            && unlocked && level > 0 && level >= required && adjustedAction != 0
            && adjustedAction == ReadinessPolicy.Stance(local.Job).Action;

    public static bool Extractable(int bond, bool collectible, int materializeType, bool equipment)
        => bond == FullSpiritbond && !collectible && materializeType > 0 && equipment;

    public static bool CanTransfer(ReadinessSettings s, bool inDuty, bool open, int free, bool destinationEmpty)
        => s.AutoExtract && s.ExtractSaddlebags && !inDuty && open && free >= 2 && destinationEmpty;

    public static bool CanOpenSaddle(ReadinessSettings s, bool inDuty, bool moving, bool unlocked, int free)
        => s.AutoExtract && s.ExtractSaddlebags && !inDuty && !moving && unlocked && free >= 2;

    public static bool CanConfirm(bool ownWindow, bool sameItem, bool selected, bool yesEnabled, bool fullBond,
        bool fighting, bool bagSpace) => ownWindow && sameItem && selected && yesEnabled && fullBond && !fighting && bagSpace;

    public static bool CanReturn(bool confirmedMove, bool sameItem, bool destinationEmpty, bool extractionPending,
        bool open, bool inDuty) => confirmedMove && sameItem && destinationEmpty && !extractionPending && open && !inDuty;
}

// One automatic storage check per login or explicit opt-in. A manual open also satisfies it.
// Never close a pre-existing window, reclaim it after it disappears, or toggle a closed bag.
internal sealed class SaddleVisit
{
    private ushort owned;
    private long openingUntil;
    public bool Checked { get; private set; }
    public bool Opening(long now) => now < openingUntil;

    public void Requested(long now)
    {
        Checked = true;
        openingUntil = now + 6000;
    }

    public void Observe(ushort visibleId, long now)
    {
        if (visibleId == 0 || visibleId != owned) owned = 0;
        if (visibleId == 0) return;
        Checked = true;
        if (Opening(now)) owned = visibleId;
        openingUntil = 0;
    }

    public bool Owns(ushort id) => id != 0 && owned == id;

    public void Clear(bool newVisit)
    {
        owned = 0;
        openingUntil = 0;
        if (newVisit) Checked = false;
    }
}

// A consumed serving with a delayed status update must not cause a second use.
internal sealed class MealReceipt
{
    private uint pending;
    private int before;
    private bool consumed;

    public void Submitted(uint id, int count)
    {
        pending = id;
        before = count;
        consumed = false;
    }

    public bool AwaitingBuff(uint id, int count)
    {
        if (id == 0 || id != pending) return false;
        consumed |= count < before;
        return consumed;
    }

    public void Clear() => pending = 0;
}

// Require two consistent samples, and keep accepted requests quiet until a result or timeout.
// No game pointers or character identifiers survive a sample.
internal sealed class ReadinessActionGate
{
    private uint candidate;
    private long observedAt, retryAt;
    private int attempts;

    public bool Ready(uint id, long now)
    {
        if (id == 0 || id != candidate)
        {
            candidate = id;
            observedAt = now;
            attempts = 0;
            return false;
        }
        return now - observedAt >= 600 && now >= retryAt && attempts < 3;
    }

    public void Submitted(long now, int delay)
    {
        attempts++;
        retryAt = now + delay;
    }

    public bool Paused => attempts >= 3;

    public void Reset()
    {
        candidate = 0;
        observedAt = retryAt = attempts = 0;
    }
}
