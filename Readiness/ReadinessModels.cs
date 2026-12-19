namespace SentinelHub.Readiness;

public enum ReadinessCheck { Repair, Food, Stance, Materia, Inventory, Armoury, JobStone }
public enum ReadinessSeverity { Unavailable, Ready, Warning, Critical }
public enum FoodState { Unknown, Active, Expiring, Missing }
public enum ReadinessSound { Information, Warning, Critical }
public enum AlertAction { Dismiss, Snooze5, Snooze15, Snooze30, Snooze60, IgnoreDuty, IgnoreLogin, Disable }
[Flags]
public enum ReadinessContent
{
    None = 0, OpenWorld = 1, Dungeon = 2, Trial = 4, NormalRaid = 8, Alliance = 16,
    Extreme = 32, Savage = 64, Ultimate = 128, DeepDungeon = 256, Other = 512,
    Duties = Dungeon | Trial | NormalRaid | Alliance | Extreme | Savage | Ultimate | DeepDungeon | Other,
    All = Duties | OpenWorld,
}

public sealed class ReminderOptions
{
    public bool Enabled { get; set; }
    public bool QuietInCombat { get; set; }
}

public sealed class ReadinessWindowOptions
{
    public float X { get; set; } = 100;
    public float Y { get; set; } = 180;
    public float Scale { get; set; } = 1;
    public float BackgroundOpacity { get; set; } = .82f;
    public bool Locked { get; set; }
    public bool Minimized { get; set; }
    public bool Sound { get; set; }
    public ReadinessSound Tone { get; set; }

    public void Normalize()
    {
        X = float.IsFinite(X) ? Math.Clamp(X, -4000, 12000) : 100;
        Y = float.IsFinite(Y) ? Math.Clamp(Y, -4000, 12000) : 180;
        Scale = Clamp(Scale, .7f, 1.5f, 1);
        BackgroundOpacity = Clamp(BackgroundOpacity, .2f, 1, .82f);
        if (!Enum.IsDefined(Tone)) Tone = ReadinessSound.Information;
    }

    internal static float Clamp(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

public sealed class PartyReadinessOptions
{
    public bool Enabled { get; set; }
    public bool OnDuty { get; set; } = true;
    public bool OnReadyCheck { get; set; } = true;
    public bool OnCountdown { get; set; } = true;
    public bool OnFoodLost { get; set; }
    public bool OnlyWhenMissing { get; set; }
    public bool HideWhenReady { get; set; }
    public bool AutoHide { get; set; } = true;
    public int Seconds { get; set; } = 20;
    public bool OnlyMissingRows { get; set; }
    public bool IncludeExpiring { get; set; } = true;
    public bool ShowTime { get; set; } = true;
    public bool ShowStance { get; set; }
    public bool IncludeSelf { get; set; } = true;
    public ReadinessWindowOptions Window { get; set; } = new() { X = 410 };

    public void Normalize()
    {
        Seconds = Math.Clamp(Seconds, 5, 180);
        Window ??= new() { X = 410 };
        Window.Normalize();
    }
}

public sealed class ReadinessSettings
{
    public Dictionary<ReadinessCheck, ReminderOptions> Reminders { get; set; } =
        ReadinessPolicy.Checks.ToDictionary(check => check, _ => new ReminderOptions());
    public int RepairWarning { get; set; } = 25;
    public int RepairCritical { get; set; } = 10;
    public bool RepairBroken { get; set; } = true;
    public bool RepairOnDuty { get; set; } = true;
    public bool RepairOnLow { get; set; } = true;
    public bool AutoRepair { get; set; }
    public bool RepairAtCritical { get; set; }
    public bool AutoExtract { get; set; }
    public bool ExtractSanctuaryOnly { get; set; } = true;
    public int ExtractIdleSeconds { get; set; } = 10;
    public bool ExtractSaddlebags { get; set; }
    public bool AutoOpenSaddlebag { get; set; }
    public bool AutoFood { get; set; }
    public uint FoodItemId { get; set; }
    public bool FoodHq { get; set; }
    public bool AutoStance { get; set; }
    public bool MainTank { get; set; }
    public int FoodMinutes { get; set; } = 5;
    public bool FoodMissing { get; set; } = true;
    public bool FoodExpiring { get; set; } = true;
    public bool FoodOnDuty { get; set; } = true;
    public bool FoodOnReadyCheck { get; set; } = true;
    public bool FoodOnCountdown { get; set; } = true;
    public ReadinessContent FoodContent { get; set; } = ReadinessContent.Extreme | ReadinessContent.Savage | ReadinessContent.Ultimate;
    public bool StanceOnDuty { get; set; } = true;
    public bool StanceRemoved { get; set; } = true;
    public bool StanceOnCombat { get; set; } = true;
    public bool StanceOtherTank { get; set; } = true;
    public bool StanceOffTank { get; set; }
    public ReadinessContent StanceContent { get; set; } = ReadinessContent.Dungeon;
    public int BagWarning { get; set; } = 10;
    public int ArmouryWarning { get; set; } = 3;
    public int MaxVisible { get; set; } = 3;
    public int AlertSeconds { get; set; } = 12;
    public bool Icons { get; set; } = true;
    public float CardOpacity { get; set; } = .88f;
    public uint WarningColour { get; set; } = 0xFF63C8FF;
    public uint CriticalColour { get; set; } = 0xFF8282FF;
    public uint CardColour { get; set; } = 0xFF26201A;
    public ReadinessWindowOptions Window { get; set; } = new();
    public PartyReadinessOptions Party { get; set; } = new();
    public ReminderOptions Rule(ReadinessCheck check)
    {
        if (!Reminders.TryGetValue(check, out var rule) || rule is null)
            Reminders[check] = rule = new();
        return rule;
    }

    public void Normalize()
    {
        Reminders ??= [];
        foreach (var check in Enum.GetValues<ReadinessCheck>()) Rule(check);
        foreach (var check in Reminders.Keys.Where(check => !Enum.IsDefined(check)).ToArray()) Reminders.Remove(check);
        RepairWarning = Math.Clamp(RepairWarning, 1, 100);
        RepairCritical = Math.Clamp(RepairCritical, 1, RepairWarning);
        ExtractIdleSeconds = Math.Clamp(ExtractIdleSeconds, 2, 120);
        if (StanceOffTank) MainTank = false;
        if (FoodItemId >= 500_000) FoodItemId = 0;
        if (FoodItemId == 0) FoodHq = false;
        FoodMinutes = Math.Clamp(FoodMinutes, 1, 30);
        FoodContent &= ReadinessContent.All;
        StanceContent &= ReadinessContent.All;
        BagWarning = Math.Clamp(BagWarning, 1, 100);
        ArmouryWarning = Math.Clamp(ArmouryWarning, 1, 20);
        AlertSeconds = Math.Clamp(AlertSeconds, 3, 120);
        MaxVisible = Math.Clamp(MaxVisible, 1, 7);
        CardOpacity = ReadinessWindowOptions.Clamp(CardOpacity, .2f, 1f, .88f);
        Window ??= new();
        Party ??= new();
        Window.Normalize();
        Party.Normalize();
    }
}

public readonly record struct CheckReading(ReadinessCheck Check, ReadinessSeverity Severity, string Text,
    uint Icon = 0, string? Detail = null, int Reason = 0)
{
    public bool Problem => Severity is ReadinessSeverity.Warning or ReadinessSeverity.Critical;
}

public readonly record struct CheckSignal(CheckReading Reading, bool Eligible, bool ConditionTrigger, bool EventTrigger);
public readonly record struct ActiveNotice(CheckReading Reading, long ShownAt, long ExpiresAt);
public readonly record struct PartyFoodMember(ulong Id, string Name, uint Job, bool Local, FoodState Food,
    int? Seconds, bool? Stance);

public sealed class PartyReadinessSession(PartyReadinessOptions settings)
{
    private long until;
    public bool Open { get; private set; }
    public bool Manual { get; private set; }
    public PartyFoodMember[] Members { get; private set; } = [];

    public void Show(long now)
    {
        if (!settings.Enabled) return;
        Open = Manual = true;
        until = now + settings.Seconds * 1000L;
    }

    public void Close()
    {
        Open = Manual = false;
        until = 0;
    }

    public void Reset(bool preserveManual = false)
    {
        Members = [];
        if (!preserveManual || !Manual) Close();
    }

    public bool Observe(PartyFoodMember[] members, long now, bool entered, bool readyStarted, bool countdownStarted)
    {
        if (!settings.Enabled) { Reset(); return false; }
        var foodLost = false;
        var missing = false;
        var allReady = true;
        var count = 0;
        foreach (var member in members)
        {
            if (member.Local && !settings.IncludeSelf) continue;
            count++;
            missing |= member.Food == FoodState.Missing;
            allReady &= member.Food == FoodState.Active;
            if (settings.OnFoodLost)
                foreach (var previous in Members)
                    if (ReadinessPolicy.FoodLost(previous, member)) { foodLost = true; break; }
        }
        Members = members;
        if (members.Length <= 1 && !Manual) Close();
        if (Open && ((settings.AutoHide && now >= until) || (!Manual
            && ((settings.HideWhenReady && count > 0 && allReady) || (settings.OnlyWhenMissing && !missing))))) Close();
        if (members.Length <= 1 || (settings.OnlyWhenMissing && !missing) || (settings.HideWhenReady && allReady)) return false;
        if (!(entered && settings.OnDuty || readyStarted && settings.OnReadyCheck ||
            countdownStarted && settings.OnCountdown || foodLost)) return false;
        var opened = !Open;
        Open = true;
        until = now + settings.Seconds * 1000L;
        return opened;
    }
}

public static class ReadinessPolicy
{
    public static readonly ReadinessCheck[] Checks = Enum.GetValues<ReadinessCheck>();
    public static string Label(ReadinessCheck check) => check switch
    {
        ReadinessCheck.Repair => "Equipment repair",
        ReadinessCheck.Food => "Food",
        ReadinessCheck.Stance => "Tank stance",
        ReadinessCheck.Materia => "Materia extraction",
        ReadinessCheck.Inventory => "Inventory",
        ReadinessCheck.Armoury => "Armoury chest",
        ReadinessCheck.JobStone => "Job stone",
        _ => "Readiness",
    };

    public static ReadinessContent Classify(uint type, bool highEnd, int parties) => type switch
    {
        2 => ReadinessContent.Dungeon,
        4 => highEnd ? ReadinessContent.Extreme : ReadinessContent.Trial,
        5 when parties >= 3 => ReadinessContent.Alliance,
        5 => highEnd ? ReadinessContent.Savage : ReadinessContent.NormalRaid,
        28 => ReadinessContent.Ultimate,
        21 => ReadinessContent.DeepDungeon,
        37 => ReadinessContent.Alliance,
        3 or 7 or 9 or 22 or 26 or 27 or 29 or 30 or 38 or 39 => ReadinessContent.Other,
        _ => ReadinessContent.None,
    };

    public static (uint Action, uint Status) Stance(uint job) => job switch
    {
        1 or 19 => (28, 79),
        3 or 21 => (48, 91),
        32 => (3629, 743),
        37 => (16142, 1833),
        _ => default,
    };

    public static bool StanceEligible(bool unlocked, int level, int required, bool offTank, bool suppressOther,
        int otherTanks, bool otherActive, bool otherUnknown, bool multipleTankDuty)
        => unlocked && level >= required && !offTank && !(suppressOther && (otherActive
            || (multipleTankDuty && (otherTanks == 0 || otherUnknown))));

    public static FoodState Food(bool readable, bool present, int? seconds, int warnSeconds) =>
        !readable ? FoodState.Unknown : !present ? FoodState.Missing :
        seconds is int remaining && remaining <= warnSeconds ? FoodState.Expiring : FoodState.Active;

    public static ReadinessSeverity Repair(int percent, int warning, int critical) =>
        percent <= critical ? ReadinessSeverity.Critical : percent <= warning ? ReadinessSeverity.Warning : ReadinessSeverity.Ready;

    public static ReadinessSeverity Space(int free, int threshold) =>
        free == 0 ? ReadinessSeverity.Critical : free < threshold ? ReadinessSeverity.Warning : ReadinessSeverity.Ready;

    public static bool FoodLost(PartyFoodMember previous, PartyFoodMember current) =>
        previous.Id != 0 && previous.Id == current.Id && previous.Food is FoodState.Active or FoodState.Expiring
        && current.Food == FoodState.Missing;
}
