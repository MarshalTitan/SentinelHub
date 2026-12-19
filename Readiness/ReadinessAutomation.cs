using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.Inventory;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using TerritoryInfo = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;
using static SentinelHub.Readiness.ReadinessActionPolicy;

namespace SentinelHub.Readiness;

internal readonly record struct MealChoice(uint Id, bool Hq, string Label);

public sealed partial class ReadinessController
{
    internal event System.Action<ReadinessCheck, bool>? ActionSubmitted;
    private readonly IGameInventory bags;
    private readonly IGameGui? gui;
    private readonly ReadinessActionGate stanceGate = new(), foodGate = new(), repairGate = new();
    private readonly MealReceipt mealReceipt = new();
    private uint selectedMeal;
    private readonly ExtractionIdle extractionIdle = new();
    private volatile bool extractionInterrupted;
    private string? idleNote;
    private bool watchingBags;
    private volatile bool inventoryChanged;
    private long nextAction, nextRepair, nextFishingScan, nextExtraction, nextMealCheck, lastGearScan, nextSaddleCheck;
    private string? repairNote, mealNote, stanceNote;
    private MealChoice[] meals = [];
    private long mealsExpire;
    private uint mealLabelId;
    private string mealLabel = "";

    internal string? ActionNote(ReadinessCheck check) => check switch
    {
        ReadinessCheck.Repair when options.AutoRepair => repairNote,
        ReadinessCheck.Food when options.AutoFood => mealNote,
        ReadinessCheck.Stance when MainTank(options) => stanceNote,
        ReadinessCheck.Materia when options.AutoExtract => extractionPaused || extraction != null || transfer != null
            ? extractionNote : idleNote ?? extractionNote,
        _ => null,
    };

    private void ConfigureActions()
    {
        var watch = !disabled && bags != null && NeedsInventory(options);
        if (watch != watchingBags)
        {
            if (watch) bags!.InventoryChangedRaw += OnBagChange;
            else bags!.InventoryChangedRaw -= OnBagChange;
            watchingBags = watch;
        }
        if (!options.AutoExtract || disabled || (!options.ExtractSaddlebags && transfer != null))
            StopExtraction(null);
        if (!options.AutoExtract || disabled) { extractionIdle.Reset(); idleNote = null; }
        if (!options.AutoExtract || !options.ExtractSaddlebags || !options.AutoOpenSaddlebag || disabled)
            saddle.Clear(newVisit: true);
        if (!options.AutoRepair) { repairGate.Reset(); repairNote = null; }
        if (selectedMeal != FoodId(options) || disabled)
        {
            selectedMeal = FoodId(options);
            mealReceipt.Clear();
            foodGate.Reset();
            nextMealCheck = mealsExpire = 0;
            mealNote = null;
        }
        if (!MainTank(options)) { stanceGate.Reset(); stanceNote = null; }
        inventoryChanged = true;
    }

    private void OnBagChange(IReadOnlyCollection<InventoryEventArgs> _) => inventoryChanged = true;

    private void ResetActions(bool newSession = false)
    {
        // A regular request has no item to return. Resume from a fresh scan after zoning.
        // Storage transfers must never replay slot operations after a transition.
        if (!newSession && transfer != null)
        {
            StopExtraction("Storage interrupted. Check inventory and saddlebag, then toggle Auto to retry.");
            extractionPaused = true;
        }
        else if (newSession || !extractionPaused) StopExtraction(null);
        extractionIdle.Reset();
        extractionInterrupted = false;
        idleNote = null;
        saddle.Clear(newSession);
        if (newSession) mealReceipt.Clear();
        repairGate.Reset();
        foodGate.Reset();
        stanceGate.Reset();
        nextAction = nextRepair = nextFishingScan = nextExtraction = nextMealCheck = lastGearScan = mealsExpire = nextSaddleCheck = 0;
        meals = [];
        repairNote = mealNote = stanceNote = null;
    }

    internal static RodActivity ClassifyRod(FishingState state, bool gathering, bool executing, bool changing, bool mooch)
    {
        if (executing || changing) return RodActivity.Busy;
        return state switch
        {
            FishingState.None when !gathering => RodActivity.Clear,
            FishingState.PoleReady when !mooch => RodActivity.BetweenCasts,
            _ => RodActivity.Busy,
        };
    }

    private unsafe RodActivity ReadRod(uint job)
    {
        var active = conditions[ConditionFlag.Fishing] || conditions[ConditionFlag.Gathering];
        var executing = conditions[ConditionFlag.ExecutingGatheringAction];
        if (job != 18) return active || executing ? RodActivity.Busy : RodActivity.Clear;
        var framework = EventFramework.Instance();
        if (framework == null) return RodActivity.Busy;
        var rod = framework->EventHandlerModule.FishingEventHandler;
        if (rod == null) return active || executing ? RodActivity.Busy : RodActivity.Clear;
        return ClassifyRod(rod->State, active, executing, rod->ChangingPosition,
            rod->CanMoochPreviousCatch || rod->CanMooch2PreviousCatch);
    }

    private bool InCombatNow() => combat || conditions[ConditionFlag.InCombat] || client.IsPvP
        || objects.LocalPlayer is not { } actor || (actor.StatusFlags & StatusFlags.InCombat) != 0;

    private bool DutyQueued() => conditions[ConditionFlag.InDutyQueue] || conditions[ConditionFlag.WaitingForDuty]
        || conditions[ConditionFlag.WaitingForDutyFinder] || gui!.GetAddonByName("ContentsFinderConfirm").IsVisible;

    private unsafe bool ExtractionAreaClear(RodActivity rod)
    {
        var area = TerritoryInfo.Instance();
        var map = AgentMap.Instance();
        return CanExtractHere(options, combat || conditions[ConditionFlag.InCombat], client.IsPvP, inDuty,
            DutyQueued(), area != null && area->InSanctuary, map == null || map->IsPlayerMoving, rod);
    }

    private void InterruptIdle(string reason)
    {
        extractionIdle.Reset();
        idleNote = reason;
    }

    // Only the framework sample dispatches actions. Bag events merely schedule a fresh scan.
    internal string ProductionState() => System.Text.Json.JsonSerializer.Serialize(new SentinelCore.Ipc.Production.Readiness(
        options.AutoRepair && !disabled, options.RepairAtCritical ? options.RepairCritical : options.RepairWarning,
        InventoryActionPending || Environment.TickCount64 < nextAction, !options.AutoRepair || disabled ? "Auto repair disabled" : repairNote ?? "Monitoring equipment"));

    private unsafe void RunActions(long now, PartyFoodMember local)
    {
        if (character == 0 || territory == 0 || gui == null) return;
        // Finish an existing inventory transaction, but issue no new actions while production owns the client.
        if (!InventoryActionPending && SentinelCore.SentinelActivityLease.CurrentOwner.Length != 0) return;
        if (extractionInterrupted)
        {
            extractionInterrupted = false;
            extractionIdle.Reset();
        }
        if (inventoryChanged)
        {
            inventoryChanged = false;
            mealsExpire = nextMealCheck = 0;
            nextRepair = Math.Min(nextRepair, lastGearScan + 3000);
            nextExtraction = Math.Min(nextExtraction, lastGearScan + 3000);
        }

        // Observe the result even during a subsequent activity. This never issues an action.
        if (extraction != null)
        {
            if (objects.LocalPlayer is { } owner && ExtractionAreaClear(ReadRod(owner.ClassJob.RowId)))
                extractionIdle.KeepBatch(now);
            else extractionIdle.Reset();
            ObserveExtraction(now);
        }
        var needStance = MainTank(options) && local.Stance == false;
        if (!needStance)
        {
            stanceGate.Reset();
            stanceNote = local.Stance == true ? "Stance active."
                : ReadinessPolicy.Stance(local.Job).Action == 0 ? "Waiting for a tank job." : "Waiting for stance status.";
        }
        else if (now < dutyReadyAt) stanceNote = "Waiting for the area to load.";
        if (now < dutyReadyAt) return;

        var fighting = InCombatNow();
        var needMeal = NeedsMeal(options, local, fighting);
        if (local.Food is FoodState.Active or FoodState.Expiring && local.Seconds >= 120)
            mealReceipt.Clear();
        if (!needMeal && !fighting)
        {
            foodGate.Ready(0, now);
            mealNote = null;
        }
        if (fighting) InterruptIdle("Waiting for combat to end.");
        var repairDue = options.AutoRepair && now >= nextRepair;
        var checkIdle = options.AutoExtract && (!extractionPaused || transfer != null);
        if (!needStance && (fighting || (!checkIdle && !repairDue && (!needMeal || now < nextMealCheck)))) return;
        if (conditions[ConditionFlag.Unconscious] || conditions[ConditionFlag.BetweenAreas]
            || conditions[ConditionFlag.BetweenAreas51] || conditions[ConditionFlag.LoggingOut]
            || conditions[ConditionFlag.Mounted] || conditions[ConditionFlag.Mounting] || conditions[ConditionFlag.Jumping]
            || conditions[ConditionFlag.Casting] || conditions[ConditionFlag.Casting87] || conditions[ConditionFlag.Crafting]
            || conditions[ConditionFlag.Mounting71] || conditions[ConditionFlag.PreparingToCraft]
            || conditions[ConditionFlag.MeldingMateria] || conditions[ConditionFlag.Occupied] || conditions[ConditionFlag.OccupiedInEvent]
            || conditions[ConditionFlag.OccupiedInQuestEvent] || conditions[ConditionFlag.TradeOpen]
            || conditions[ConditionFlag.OccupiedInCutSceneEvent] || conditions[ConditionFlag.OccupiedSummoningBell]
            || conditions[ConditionFlag.WatchingCutscene] || conditions[ConditionFlag.WatchingCutscene78]
            || conditions[ConditionFlag.RolePlaying] || conditions[ConditionFlag.DutyRecorderPlayback]
            || objects.LocalPlayer is not { CurrentHp: > 0, IsCasting: false, IsDead: false } actor)
        {
            InterruptIdle("Waiting for the current activity to finish.");
            if (needStance) stanceNote = "Waiting for a living, unmounted player able to act.";
            return;
        }
        var rod = ReadRod(actor.ClassJob.RowId);
        var betweenCasts = rod == RodActivity.BetweenCasts;
        if (rod != RodActivity.Clear) InterruptIdle("Waiting for fishing or gathering to finish.");
        if (rod == RodActivity.Busy && repairDue && !fighting && actor.ClassJob.RowId == 18 && now >= nextFishingScan)
        {
            // Observe only while fishing. Recheck gear, materials and rod at the first usable gap.
            nextFishingScan = now + 4000;
            var observed = InspectRepairs(criticalOnly: true);
            repairGate.Ready(observed.Trigger, now);
            repairNote = observed.Critical ? "Critical gear. Waiting for a safe gap between casts." : null;
        }
        if (rod == RodActivity.Busy || (!conditions[ConditionFlag.NormalConditions] && !betweenCasts))
        {
            if (needStance) stanceNote = "Waiting for normal player control.";
            InterruptIdle("Waiting for fishing, gathering or another activity to finish.");
            return;
        }

        var actions = ActionManager.Instance();
        if (actions == null || actions->AnimationLock > 0 || actions->ActionQueued || conditions[ConditionFlag.Occupied39])
        {
            if (needStance) stanceNote = "Waiting for an action or animation to finish.";
            if (extraction == null) InterruptIdle("Waiting for an action or animation to finish.");
            return;
        }

        if (needStance && !betweenCasts && TryStance(now, local, actions, actor.GameObjectId)) return;
        if (fighting || now < nextAction || extraction != null) return;
        if (!needMeal && !repairDue && !checkIdle) return;
        if (betweenCasts && !repairDue) return;

        var blocked = StorageBusy() || gui.GetAddonByName("Materialize").IsVisible
            || gui.GetAddonByName("MaterializeDialog").IsVisible || gui.GetAddonByName("MateriaRetrieveDialog").IsVisible;
        if (blocked)
        {
            InterruptIdle("Waiting for an inventory action or dialog to finish.");
            return;
        }
        if (repairDue && TryRepair(now, betweenCasts)) { extractionIdle.Reset(); return; }
        if (betweenCasts) return;
        if (needMeal && now >= nextMealCheck && TryFood(now, actions)) { extractionIdle.Reset(); return; }
        if (!checkIdle) return;
        if (!ExtractionAreaClear(rod))
        {
            InterruptIdle(inDuty || DutyQueued() ? "Paused during duties and queues."
                : options.ExtractSanctuaryOnly ? "Stand still in a sanctuary to extract." : "Waiting for movement to stop.");
            return;
        }
        if (!extractionIdle.Ready(now, options.ExtractIdleSeconds))
        {
            idleNote = "Waiting for the idle delay.";
            return;
        }
        idleNote = null;
        if (transfer != null) { AdvanceTransfer(now, actions); return; }
        if (now >= nextExtraction || (options.ExtractSaddlebags && now >= nextSaddleCheck))
            CheckExtraction(now, actions);
    }

    private unsafe bool TryStance(long now, PartyFoodMember local, ActionManager* actions, ulong self)
    {
        var (id, status) = ReadinessPolicy.Stance(local.Job);
        if (id == 0 || self == 0 || objects.LocalPlayer is not { } actor || actor.ClassJob.RowId != local.Job
            || data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(id) is not { } action)
        {
            stanceNote = "Waiting for the current tank job.";
            return false;
        }
        var level = player.EffectiveLevel;
        if (level <= 0 || level < action.ClassJobLevel)
        {
            stanceNote = $"Stance requires level {action.ClassJobLevel} after sync.";
            return false;
        }
        var unlocked = HasStanceUnlock(action);
        var adjusted = actions->GetAdjustedActionId(id);
        if (!CanEnableStance(options, local, level, action.ClassJobLevel, unlocked, adjusted))
        {
            stanceNote = !unlocked ? "Stance has not been unlocked." : "Waiting for the stance activation action.";
            return false;
        }
        if (!stanceGate.Ready(id, now, resume: true))
        {
            stanceNote = stanceGate.Paused ? "Stance not confirmed. Retrying after a short pause." : "Checking stance.";
            return false;
        }
        var result = actions->GetActionStatus(ActionType.Action, id, self);
        if (result != 0)
        {
            stanceNote = $"Waiting for stance availability (game status {result}).";
            return false;
        }
        // The adjusted action becomes the release action when stance is on. Check both live signals again.
        var statuses = (StatusManager*)actor.StatusList.Address;
        if (statuses == null || statuses->HasStatus(status) || actions->GetAdjustedActionId(id) != id) return false;
        stanceGate.Submitted(now, 6000);
        nextAction = now + 1500;
        var accepted = actions->UseAction(ActionType.Action, id, self, mode: ActionManager.UseActionMode.Macro);
        stanceNote = accepted ? "Waiting for stance." : "Stance action unavailable.";
        ActionSubmitted?.Invoke(ReadinessCheck.Stance, accepted);
        return true;
    }

    private static bool Meal(Item item) => item.ItemAction.RowId != 0
        && item.ItemAction.ValueNullable is { } action && action.Action.RowId is 844 or 845 && action.Data[0] == 48;

    internal string MealName()
    {
        var id = options.FoodItemId;
        if (id == 0) return "Choose food from inventory";
        if (mealLabelId != id)
        {
            mealLabelId = id;
            mealLabel = data?.GetExcelSheet<Item>().GetRowOrDefault(id)?.Name.ToString() ?? "Unavailable";
        }
        return options.FoodHq ? mealLabel + " (HQ)" : mealLabel;
    }

    // Called only while the inventory picker is expanded. Recount even with automation off.
    internal MealChoice[] Meals()
    {
        var now = Environment.TickCount64;
        if (now < mealsExpire) return meals;
        mealsExpire = now + 3000;
        if (bags == null || !client.IsLoggedIn || !player.IsLoaded || conditions[ConditionFlag.BetweenAreas]
            || conditions[ConditionFlag.BetweenAreas51]) return meals = [];
        var sheet = data.GetExcelSheet<Item>();
        var counts = new Dictionary<(uint Id, bool Hq), int>();
        foreach (var type in ReadinessInventory.Bags)
        foreach (var slot in bags.GetInventoryItems(type))
        {
            if (slot.IsEmpty || slot.IsCollectable || sheet.GetRowOrDefault(slot.BaseItemId) is not { } item || !Meal(item)) continue;
            var key = (slot.BaseItemId, slot.IsHq);
            counts[key] = counts.GetValueOrDefault(key) + slot.Quantity;
        }
        return meals = counts.Select(x => new MealChoice(x.Key.Id, x.Key.Hq,
            $"{sheet.GetRow(x.Key.Id).Name}{(x.Key.Hq ? " (HQ)" : "")} ×{x.Value}"))
            .OrderBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private int SelectedMealCount()
    {
        if (data.GetExcelSheet<Item>().GetRowOrDefault(options.FoodItemId) is not { } item || !Meal(item)) return 0;
        var count = 0;
        foreach (var type in ReadinessInventory.Bags)
        {
            var items = bags.GetInventoryItems(type);
            if (items.IsEmpty) return -1;
            foreach (var slot in items)
                if (!slot.IsEmpty && !slot.IsCollectable && slot.BaseItemId == options.FoodItemId
                    && slot.IsHq == options.FoodHq && slot.Quantity > 0) count += slot.Quantity;
        }
        return count;
    }

    private unsafe bool TryFood(long now, ActionManager* actions)
    {
        var id = FoodId(options);
        if (!foodGate.Ready(id, now))
        {
            if (foodGate.Paused) mealNote = "Well Fed not confirmed. Toggle Auto to retry.";
            return false;
        }
        var count = SelectedMealCount();
        if (count < 0) { nextMealCheck = now + 3000; return false; }
        if (mealReceipt.AwaitingBuff(id, count))
        {
            nextMealCheck = now + 15000;
            mealNote = "Meal count dropped. Waiting for Well Fed. Toggle Auto to retry.";
            return false;
        }
        if (count == 0)
        {
            nextMealCheck = now + 15000;
            mealNote = "Selected meal or quality is unavailable in inventory.";
            return false;
        }
        if (actions->GetActionStatus(ActionType.Item, id) != 0 || InCombatNow())
        { nextMealCheck = now + 3000; return false; }
        foodGate.Submitted(now, 15000);
        nextAction = now + 2250;
        var accepted = actions->UseAction(ActionType.Item, id, 0xE000_0000, ushort.MaxValue, ActionManager.UseActionMode.Macro);
        if (accepted) mealReceipt.Submitted(id, count);
        ActionSubmitted?.Invoke(ReadinessCheck.Food, accepted);
        mealNote = accepted ? "Waiting for Well Fed." : "Meal could not be used.";
        return true;
    }

    private (uint Trigger, int Damaged, bool Low, bool Critical) InspectRepairs(bool criticalOnly)
    {
        var damaged = 0;
        uint trigger = 0;
        var low = false;
        var critical = false;
        var sheet = data.GetExcelSheet<Item>();
        foreach (var slot in bags.GetInventoryItems(GameInventoryType.EquippedItems))
        {
            if (slot.IsEmpty || slot.Condition >= 30_000 || sheet.GetRowOrDefault(slot.BaseItemId) is not { } item
                || item.ClassJobRepair.RowId == 0) continue;
            var due = RequiresRepair(options, slot.Condition, criticalOnly);
            low |= due;
            if (item.ItemRepair.RowId is 0 or > 8 || !item.ClassJobRepair.IsValid
                || !CanSelfRepair(player.GetClassJobLevel(item.ClassJobRepair.Value), item.LevelEquip)) continue;
            damaged++;
            if (due)
            {
                trigger = slot.BaseItemId;
                critical |= ConditionPercent(slot.Condition) <= options.RepairCritical;
            }
        }
        return (trigger, damaged, low, critical);
    }

    internal Func<int>? WorkshopReserve { get; set; }

    private unsafe bool TryRepair(long now, bool betweenCasts)
    {
        nextRepair = now + 4000;
        lastGearScan = now;
        var (trigger, damaged, low, critical) = InspectRepairs(betweenCasts);
        var ready = repairGate.Ready(trigger, now);
        if (trigger == 0)
        {
            repairNote = low ? "Check the required crafter levels and repair material." : null;
            return false;
        }
        int reserve;
        try { reserve = WorkshopReserve?.Invoke() ?? 0; }
        catch { reserve = -1; }
        if (reserve < 0)
        {
            repairNote = "Waiting for Workshop to confirm its Dark Matter reserve.";
            return false;
        }
        var manager = InventoryManager.Instance();
        if (manager == null || !EnoughDarkMatter(manager->GetInventoryItemCount(GradeEight, false, false, false), damaged, reserve))
        {
            repairNote = reserve > 0 ? $"Need {damaged} Grade 8 Dark Matter plus the Workshop reserve of {reserve}." :
                "Need one Grade 8 Dark Matter per damaged, repairable piece in equipped gear.";
            return false;
        }
        if (!ready)
        {
            if (repairGate.Paused) repairNote = "Repair not confirmed. Toggle Auto to retry.";
            else if (critical)
            {
                nextRepair = now + 650;
                repairNote = "Checking critical equipment.";
                return true;
            }
            return false;
        }
        var repair = RepairManager.Instance();
        if (repair == null || objects.LocalPlayer is not { IsCasting: false } actor
            || !RepairAllowed(InCombatNow(), ReadRod(actor.ClassJob.RowId), critical)) return false;
        repairGate.Submitted(now, 15000);
        nextAction = now + 2250;
        var accepted = repair->RepairEquipped(false);
        repairNote = accepted ? "Waiting for equipment condition to update." : "Self-repair unavailable.";
        ActionSubmitted?.Invoke(ReadinessCheck.Repair, accepted);
        return true;
    }
}
