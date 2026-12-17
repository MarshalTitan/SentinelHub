using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace SentinelHub.Readiness;

public sealed partial class ReadinessController : IDisposable
{
    private readonly ReadinessSettings options;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly ICondition conditions;
    private readonly IObjectTable objects;
    private readonly IPartyList party;
    private readonly IDutyState duties;
    private readonly IDataManager data;
    private readonly IUnlockState unlocks;
    private readonly ReadinessInventory inventory;
    private readonly NotificationManager notifications;
    private readonly PartyReadinessSession partyWindow;
    private readonly System.Action sampleFailed;
    private readonly CheckReading[] readings = ReadinessPolicy.Checks.Select(ReadinessInventory.Unavailable).ToArray();
    private readonly CheckSignal[] signals = new CheckSignal[ReadinessPolicy.Checks.Length];
    private long nextSample, nextInventory, dutyReadyAt, foodEventUntil;
    private ulong character;
    private uint territory, dutyRow, lastJob;
    private int scopeCounter, duty;
    private bool inDuty, dutyEntryPending, combat, readyCheck, countdown;
    private bool? lastStance;
    private bool disabled;
    private volatile bool sessionDirty, dutyDirty;

    public ReadinessController(ReadinessSettings options, IClientState client, IPlayerState player,
        ICondition conditions, IObjectTable objects, IPartyList party, IDutyState duties,
        IDataManager data, IUnlockState unlocks, IGameInventory inventory, System.Action? sampleFailed = null,
        IGameGui? gameGui = null)
    {
        this.options = options;
        this.client = client;
        this.player = player;
        this.conditions = conditions;
        this.objects = objects;
        this.party = party;
        this.duties = duties;
        this.data = data;
        this.unlocks = unlocks;
        this.inventory = new(data, inventory, unlocks);
        bags = inventory;
        gui = gameGui;
        ConfigureActions();
        this.sampleFailed = sampleFailed ?? (() => { });
        notifications = new(options);
        partyWindow = new(options.Party);
        client.Login += OnLogin;
        client.Logout += OnLogout;
        client.TerritoryChanged += OnTerritory;
        conditions.ConditionChange += OnCondition;
    }

    public IReadOnlyList<CheckReading> Readings => readings;
    public ActiveNotice[] Notices => notifications.Visible;
    public PartyFoodMember[] Party => partyWindow.Members;
    public bool PartyOpen => partyWindow.Open;
    public bool InDuty => duty != 0;
    public bool Preview { get; private set; }

    public void Configure()
    {
        nextSample = nextInventory = 0;
        ConfigureActions();
        if (!options.Party.Enabled) partyWindow.Reset();
        notifications.Refresh(Environment.TickCount64, combat);
    }

    public void Act(ReadinessCheck check, AlertAction action) =>
        notifications.Act(check, action, Environment.TickCount64, duty, combat);

    public void ShowPreview() => Preview = true;

    public void CloseAlerts()
    {
        if (Preview) { Preview = false; return; }
        foreach (var notice in notifications.Visible)
            Act(notice.Reading.Check, AlertAction.Dismiss);
    }

    public void OpenParty()
    {
        partyWindow.Show(Environment.TickCount64);
        nextSample = 0;
    }

    public void CloseParty() => partyWindow.Close();

    private void OnLogin() => sessionDirty = true;
    private void OnLogout(int _, int __) => sessionDirty = true;
    private void OnTerritory(uint _) => dutyDirty = true;
    private void OnCondition(ConditionFlag flag, bool value)
    {
        if (value && options.AutoExtract && flag is ConditionFlag.InCombat or ConditionFlag.Casting
            or ConditionFlag.Crafting or ConditionFlag.Gathering or ConditionFlag.ExecutingGatheringAction
            or ConditionFlag.Fishing or ConditionFlag.InDutyQueue or ConditionFlag.WaitingForDutyFinder
            or ConditionFlag.Mounted or ConditionFlag.Jumping or ConditionFlag.OccupiedInEvent)
            extractionInterrupted = true;
        if (!value && flag is ConditionFlag.BoundByDuty or ConditionFlag.BoundByDuty56 or ConditionFlag.BoundByDuty95
            && !conditions[ConditionFlag.BoundByDuty] && !conditions[ConditionFlag.BoundByDuty56]
            && !conditions[ConditionFlag.BoundByDuty95]) dutyDirty = true;
    }

    public void Tick()
    {
        if (disabled) return;
        if (sessionDirty)
        {
            sessionDirty = false;
            ResetSession();
        }
        var now = Environment.TickCount64;
        if (now < nextSample) return;
        nextSample = now + 750;
        var enabled = false;
        foreach (var check in ReadinessPolicy.Checks) enabled |= options.Rule(check).Enabled;
        if (!enabled && !options.Party.Enabled && !ReadinessActionPolicy.Enabled(options))
        {
            notifications.Refresh(now, false);
            return;
        }
        try { Sample(now); }
        catch
        {
            Unavailable(now);
            nextSample = now + 3000;
            sampleFailed();
        }
    }

    private void Sample(long now)
    {
        if (!client.IsLoggedIn || !player.IsLoaded || player.ContentId == 0)
        {
            if (character != 0) ResetSession();
            return;
        }
        if (character != player.ContentId)
        {
            ResetSession();
            character = player.ContentId;
        }
        if (conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51]
            || objects.LocalPlayer is not { } local || client.IsPvP)
        {
            Unavailable(now);
            return;
        }

        var bound = conditions[ConditionFlag.BoundByDuty] || conditions[ConditionFlag.BoundByDuty56]
            || conditions[ConditionFlag.BoundByDuty95];
        var condition = bound && duties.ContentFinderCondition.IsValid ? duties.ContentFinderCondition.Value : (ContentFinderCondition?)null;
        var partyCount = condition?.ContentMemberType.IsValid == true ? condition.Value.ContentMemberType.Value.PartyCount : 0;
        var content = condition is { } c ? ReadinessPolicy.Classify(c.ContentType.RowId, c.HighEndDuty, partyCount)
            : bound ? ReadinessContent.None : ReadinessContent.OpenWorld;
        if (dutyDirty || bound != inDuty || client.TerritoryType != territory || (condition?.RowId ?? 0) != dutyRow)
        {
            dutyDirty = false;
            inDuty = bound;
            territory = client.TerritoryType;
            dutyRow = condition?.RowId ?? 0;
            duty = bound ? ++scopeCounter : 0;
            dutyEntryPending = bound;
            dutyReadyAt = now + 1500;
            readyCheck = countdown = false;
            foodEventUntil = 0;
            lastStance = null;
            ResetActions();
            partyWindow.Reset(preserveManual: true);
            nextInventory = 0;
        }
        var entered = dutyEntryPending && now >= dutyReadyAt && condition is not null;
        if (entered) dutyEntryPending = false;
        var fighting = conditions[ConditionFlag.InCombat];
        var combatStarted = fighting && !combat;
        combat = fighting;

        var monitorSignals = (options.Party.Enabled && (options.Party.OnReadyCheck || options.Party.OnCountdown))
            || (options.Rule(ReadinessCheck.Food).Enabled && (options.FoodOnReadyCheck || options.FoodOnCountdown));
        var nextReady = monitorSignals && ReadyCheckActive();
        var nextCountdown = monitorSignals && CountdownActive();
        var readyStarted = nextReady && !readyCheck;
        var countdownStarted = nextCountdown && !countdown;
        readyCheck = nextReady;
        countdown = nextCountdown;
        var prePullFood = readyStarted && options.FoodOnReadyCheck || countdownStarted && options.FoodOnCountdown;
        if (prePullFood) foodEventUntil = now + options.AlertSeconds * 1000L;

        var stanceEnabled = options.Rule(ReadinessCheck.Stance).Enabled;
        var foodEnabled = options.Rule(ReadinessCheck.Food).Enabled;
        var partyOptions = options.Party;
        var showParty = partyOptions.Enabled && (partyWindow.Open || partyOptions.OnFoodLost
            || (entered && partyOptions.OnDuty) || (readyStarted && partyOptions.OnReadyCheck)
            || (countdownStarted && partyOptions.OnCountdown));
        var localStatus = foodEnabled || stanceEnabled || showParty || ReadinessActionPolicy.NeedsStatus(options)
            ? ReadMember(player.ContentId, local, showParty ? local.Name.TextValue : "", local.ClassJob.RowId, true)
            : default;
        var others = showParty || (stanceEnabled && options.StanceOtherTank && ReadinessPolicy.Stance(localStatus.Job).Action != 0)
            ? PartySnapshot(localStatus) : [];
        var playPartySound = false;
        if (showParty)
            playPartySound = partyWindow.Observe(others, now, entered, readyStarted, countdownStarted) && partyOptions.Window.Sound;
        else if (Party.Length != 0) partyWindow.Reset();

        if (now >= nextInventory)
        {
            nextInventory = now + 4000;
            inventory.Sample(options, readings);
        }
        var food = localStatus.Food;
        if (foodEnabled)
            readings[(int)ReadinessCheck.Food] = FoodReading(food, localStatus.Seconds);
        if (stanceEnabled)
        {
            var stance = StanceReading(localStatus, others, condition, out var eligible);
            readings[(int)ReadinessCheck.Stance] = stance;
            var removed = lastJob == localStatus.Job && lastStance == true && localStatus.Stance == false;
            signals[(int)ReadinessCheck.Stance] = new(stance,
                eligible && (content & options.StanceContent) != 0 && (bound || combat) && now >= dutyReadyAt,
                false, (entered && options.StanceOnDuty) || (removed && options.StanceRemoved) || (combatStarted && options.StanceOnCombat));
            lastStance = localStatus.Stance;
            lastJob = localStatus.Job;
        }
        if (options.Rule(ReadinessCheck.JobStone).Enabled)
            readings[(int)ReadinessCheck.JobStone] = JobStone(local.ClassJob.RowId, content);

        foreach (var check in ReadinessPolicy.Checks)
        {
            var reading = readings[(int)check];
            if (check == ReadinessCheck.Stance && stanceEnabled) continue;
            var allowed = true;
            var whenCondition = true;
            var whenEvent = false;
            if (check == ReadinessCheck.Food)
            {
                allowed = (content & options.FoodContent) != 0 && (bound ? now >= dutyReadyAt : combat || now < foodEventUntil);
                whenCondition = food == FoodState.Missing ? options.FoodMissing : options.FoodExpiring;
                whenEvent = food == FoodState.Missing && (entered && options.FoodOnDuty
                    || prePullFood);
            }
            else if (check == ReadinessCheck.Repair)
            {
                whenCondition = reading.Reason == 2 ? options.RepairBroken : options.RepairOnLow;
                whenEvent = entered && options.RepairOnDuty && (reading.Reason != 2 || options.RepairBroken);
            }
            signals[(int)check] = new(reading, allowed, whenCondition, whenEvent);
        }
        if (notifications.Observe(signals, now, duty, combat) && options.Window.Sound) Sound(options.Window.Tone);
        else if (playPartySound) Sound(partyOptions.Window.Tone);
        if (ReadinessActionPolicy.Enabled(options))
            RunActions(now, localStatus);
    }

    private void Unavailable(long now)
    {
        ResetActions();
        foreach (var check in ReadinessPolicy.Checks) readings[(int)check] = ReadinessInventory.Unavailable(check);
        for (var i = 0; i < signals.Length; i++) signals[i] = new(readings[i], false, false, false);
        notifications.Observe(signals, now, duty, false);
        partyWindow.Reset(preserveManual: true);
        if (partyWindow.Manual) partyWindow.Observe([], now, false, false, false);
        nextInventory = 0;
    }

    private CheckReading FoodReading(FoodState state, int? seconds)
    {
        var icon = data.GetExcelSheet<Status>().GetRowOrDefault(48)?.Icon ?? 0;
        return state switch
        {
            FoodState.Missing => new(ReadinessCheck.Food, ReadinessSeverity.Warning, "Well Fed is missing", icon, Reason: 2),
            FoodState.Expiring => new(ReadinessCheck.Food, ReadinessSeverity.Warning, $"Food expires in {Duration(seconds)}", icon, Reason: 1),
            FoodState.Active => new(ReadinessCheck.Food, ReadinessSeverity.Ready, $"Active · {Duration(seconds)}", icon),
            _ => ReadinessInventory.Unavailable(ReadinessCheck.Food),
        };
    }

    public static string Duration(int? seconds) => seconds is int value ? $"{value / 60}:{value % 60:00}" : "time unavailable";

    private bool HasStanceUnlock(Lumina.Excel.Sheets.Action action)
    {
        var link = action.UnlockLink.RowId;
        return ReadinessActionPolicy.StanceUnlocked(link, link != 0 && unlocks.IsActionUnlocked(action));
    }

    private CheckReading StanceReading(PartyFoodMember local, PartyFoodMember[] members, ContentFinderCondition? condition, out bool eligible)
    {
        eligible = false;
        var stance = ReadinessPolicy.Stance(local.Job);
        if (stance.Action == 0) return new(ReadinessCheck.Stance, ReadinessSeverity.Ready, "Not a tank job");
        if (local.Stance is null || data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(stance.Action) is not { } action)
            return ReadinessInventory.Unavailable(ReadinessCheck.Stance);
        var name = action.Name.ToString();
        var level = player.EffectiveLevel;
        var unlocked = HasStanceUnlock(action);
        if (level <= 0) return ReadinessInventory.Unavailable(ReadinessCheck.Stance);
        if (!unlocked || level < action.ClassJobLevel)
            return new(ReadinessCheck.Stance, ReadinessSeverity.Ready, $"{name} unavailable at your current level or unlock state", action.Icon);
        var others = 0;
        var unknown = false;
        var active = false;
        foreach (var member in members)
        {
            if (member.Local || ReadinessPolicy.Stance(member.Job).Action == 0) continue;
            others++;
            unknown |= member.Stance is null;
            active |= member.Stance == true;
        }
        var multiTank = condition?.ContentMemberType.IsValid == true
            && (condition.Value.ContentMemberType.Value.TanksPerParty > 1 || condition.Value.ContentMemberType.Value.PartyCount > 1);
        eligible = ReadinessPolicy.StanceEligible(unlocked, level, action.ClassJobLevel, options.StanceOffTank,
            options.StanceOtherTank, others, active, unknown || condition?.ContentMemberType.IsValid == true
                && condition.Value.ContentMemberType.Value.PartyCount > 1, multiTank);
        if (local.Stance == true) return new(ReadinessCheck.Stance, ReadinessSeverity.Ready, $"{name} active", action.Icon);
        return new(ReadinessCheck.Stance, ReadinessSeverity.Warning, $"{name} inactive", action.Icon,
            eligible ? null : "Tank stance alerts are suppressed by your off-tank or other-tank preference.", 1);
    }

    private CheckReading JobStone(uint jobId, ReadinessContent content)
    {
        var sheet = data.GetExcelSheet<ClassJob>();
        if (sheet.GetRowOrDefault(jobId) is not { } current) return ReadinessInventory.Unavailable(ReadinessCheck.JobStone);
        if (current.JobIndex != 0 || current.Role == 0 || player.EffectiveLevel < 30
            || (content & (ReadinessContent.Dungeon | ReadinessContent.Trial | ReadinessContent.Extreme |
                ReadinessContent.NormalRaid | ReadinessContent.Savage | ReadinessContent.Alliance | ReadinessContent.Ultimate)) == 0)
            return new(ReadinessCheck.JobStone, ReadinessSeverity.Ready, "No missing job stone detected");
        foreach (var job in sheet)
            if (job.JobIndex != 0 && job.ClassJobParent.RowId == jobId && job.UnlockQuest.IsValid
                && unlocks.IsQuestCompleted(job.UnlockQuest.Value))
                return new(ReadinessCheck.JobStone, ReadinessSeverity.Warning, $"Playing {current.Name} with {job.Name} unlocked",
                    62000 + job.RowId, "Equip the appropriate gear set or soul crystal before the encounter.", 1);
        return new(ReadinessCheck.JobStone, ReadinessSeverity.Ready, "No unlocked job stone expected here");
    }

    private PartyFoodMember[] PartySnapshot(PartyFoodMember local)
    {
        var list = new List<PartyFoodMember>(8) { local };
        foreach (var member in party)
        {
            var id = unchecked((ulong)member.ContentId);
            if (id == 0 || id == local.Id || list.Count >= 8) continue;
            var actor = member.GameObject as IBattleChara;
            if (actor is not null && (actor.ObjectKind != ObjectKind.Pc || member.Territory.RowId != client.TerritoryType
                || actor.EntityId != member.EntityId)) actor = null;
            list.Add(ReadMember(id, actor, member.Name.TextValue, member.ClassJob.RowId, false));
        }
        return list.ToArray();
    }

    private PartyFoodMember ReadMember(ulong id, IBattleChara? actor, string name, uint job, bool local)
    {
        if (actor is null) return new(id, name, job, local, FoodState.Unknown, null, null);
        var statuses = actor.StatusList;
        var length = statuses.Address == 0 ? -1 : statuses.Length;
        var stanceId = ReadinessPolicy.Stance(job).Status;
        if (length is <= 0 or > 60)
        {
            // Zero slots on a loaded, unbuffed tank must not block checking stance. Retain unknown for food and peers.
            bool? active = null;
            if (local && length == 0 && stanceId != 0 && ReadinessActionPolicy.MainTank(options))
            {
                unsafe { active = ((FFXIVClientStructs.FFXIV.Client.Game.StatusManager*)statuses.Address)->HasStatus(stanceId); }
            }
            return new(id, name, job, local, FoodState.Unknown, null, active);
        }
        var food = false;
        var stance = false;
        int? seconds = null;
        for (var i = 0; i < length; i++)
        {
            var status = statuses[i];
            if (status is null) continue;
            if (status.StatusId == 48)
            {
                food = true;
                if (float.IsFinite(status.RemainingTime) && status.RemainingTime > 0)
                    seconds = (int)Math.Ceiling(status.RemainingTime);
            }
            if (stanceId != 0 && status.StatusId == stanceId) stance = true;
        }
        return new(id, name, job, local, ReadinessPolicy.Food(true, food, seconds, options.FoodMinutes * 60),
            seconds, stanceId == 0 ? null : stance);
    }

    private unsafe bool ReadyCheckActive()
    {
        if (party.Length <= 1) return false;
        var agent = AgentReadyCheck.Instance();
        if (agent == null || !agent->IsAgentActive()) return false;
        foreach (var entry in agent->ReadyCheckEntries)
            if (entry.ContentId != 0 && entry.Status == ReadyCheckStatus.AwaitingResponse)
                for (var i = 0; i < party.Length; i++)
                    if (party[i] is { } member && unchecked((ulong)member.ContentId) == entry.ContentId)
                        return true;
        return false;
    }

    private static unsafe bool CountdownActive()
    {
        var agent = AgentCountDownSettingDialog.Instance();
        return agent != null && agent->Active && agent->ShowingCountdown && agent->CountdownAddonId != 0;
    }

    private void ResetSession()
    {
        ResetActions(newSession: true);
        character = 0;
        duty = 0;
        inDuty = dutyEntryPending = combat = readyCheck = countdown = false;
        territory = dutyRow = lastJob = 0;
        lastStance = null;
        nextInventory = 0;
        foodEventUntil = 0;
        foreach (var check in ReadinessPolicy.Checks) readings[(int)check] = ReadinessInventory.Unavailable(check);
        notifications.Reset();
        partyWindow.Reset();
    }

    // Uses the OS notification sound category. Volume follows the OS mixer.
    public static void Sound(ReadinessSound tone)
    {
        if (OperatingSystem.IsWindows()) MessageBeep(tone switch
        {
            ReadinessSound.Warning => 0x30, ReadinessSound.Critical => 0x10, _ => 0x40,
        });
    }

    [LibraryImport("user32.dll", EntryPoint = "MessageBeep")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint type);

    public void Dispose()
    {
        disabled = true;
        ConfigureActions();
        client.Login -= OnLogin;
        client.Logout -= OnLogout;
        client.TerritoryChanged -= OnTerritory;
        conditions.ConditionChange -= OnCondition;
        ResetSession();
    }
}
