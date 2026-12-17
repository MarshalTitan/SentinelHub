using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory;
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
    private readonly IGameInventory bags;
    private readonly IGameGui? gui;
    private readonly ReadinessActionGate stanceGate = new(), foodGate = new(), repairGate = new();
    private bool watchingBags;
    private volatile bool inventoryChanged;
    private long nextAction, nextRepair, nextExtraction, nextMealCheck, lastGearScan, nextSaddleCheck;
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
        ReadinessCheck.Materia when options.AutoExtract => extractionNote,
        _ => null,
    };

    private void ConfigureActions()
    {
        var watch = !disabled && bags != null && (options.AutoRepair || options.AutoExtract || options.AutoFood);
        if (watch != watchingBags)
        {
            if (watch) bags!.InventoryChangedRaw += OnBagChange;
            else bags!.InventoryChangedRaw -= OnBagChange;
            watchingBags = watch;
        }
        if (!options.AutoExtract || disabled || (!options.ExtractSaddlebags && transfer != null))
            StopExtraction(null);
        if (!options.AutoRepair) { repairGate.Reset(); repairNote = null; }
        if (!options.AutoFood) { foodGate.Reset(); mealNote = null; }
        if (!MainTank(options)) { stanceGate.Reset(); stanceNote = null; }
        inventoryChanged = true;
    }

    private void OnBagChange(IReadOnlyCollection<InventoryEventArgs> _) => inventoryChanged = true;

    private void ResetActions()
    {
        StopExtraction(null);
        repairGate.Reset();
        foodGate.Reset();
        stanceGate.Reset();
        nextAction = nextRepair = nextExtraction = nextMealCheck = lastGearScan = mealsExpire = nextSaddleCheck = 0;
        meals = [];
        repairNote = mealNote = stanceNote = null;
    }

    // Only the Readiness framework sample dispatches actions. A bag event merely marks work due.
    private unsafe void RunActions(long now, PartyFoodMember local)
    {
        if (now < dutyReadyAt || now < nextAction || character == 0 || territory == 0 || gui == null) return;
        if (inventoryChanged)
        {
            inventoryChanged = false;
            mealsExpire = nextMealCheck = 0;
            nextRepair = Math.Min(nextRepair, lastGearScan + 3000);
            nextExtraction = Math.Min(nextExtraction, lastGearScan + 3000);
        }

        if (extraction != null && (combat || now >= extraction.Deadline))
            AbortExtraction(now, "Extraction interrupted. Check the item and toggle Auto to retry.");
        var repairDue = options.AutoRepair && now >= nextRepair;
        var extractionDue = options.AutoExtract && !extractionPaused && (now >= nextExtraction
            || (options.ExtractSaddlebags && !inDuty && now >= nextSaddleCheck));
        var needStance = MainTank(options) && local.Stance == false;
        var needMeal = NeedsMeal(options, local, combat);
        if (!needStance)
        {
            stanceGate.Ready(0, now);
            stanceNote = local.Stance == true ? "Stance active." : null;
        }
        if (!needMeal && !combat)
        {
            foodGate.Ready(0, now);
            mealNote = null;
        }
        if (extraction == null && !needStance && (combat || (transfer == null && !repairDue && !extractionDue
            && (!needMeal || now < nextMealCheck)))) return;
        if (!conditions[ConditionFlag.NormalConditions] || conditions[ConditionFlag.Unconscious]
            || conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51]
            || conditions[ConditionFlag.LoggingOut] || conditions[ConditionFlag.Mounted]
            || conditions[ConditionFlag.Mounting] || conditions[ConditionFlag.Jumping]
            || conditions[ConditionFlag.Casting] || conditions[ConditionFlag.Crafting]
            || conditions[ConditionFlag.Gathering] || conditions[ConditionFlag.MeldingMateria]
            || conditions[ConditionFlag.Occupied] || conditions[ConditionFlag.OccupiedInEvent]
            || conditions[ConditionFlag.OccupiedInQuestEvent] || conditions[ConditionFlag.TradeOpen]
            || conditions[ConditionFlag.OccupiedInCutSceneEvent] || conditions[ConditionFlag.OccupiedSummoningBell]
            || conditions[ConditionFlag.WatchingCutscene] || conditions[ConditionFlag.WatchingCutscene78]
            || conditions[ConditionFlag.RolePlaying] || conditions[ConditionFlag.DutyRecorderPlayback]
            || objects.LocalPlayer is not { CurrentHp: > 0, IsCasting: false } actor) return;

        var actions = ActionManager.Instance();
        if (actions == null || actions->AnimationLock > 0 || actions->ActionQueued) return;
        if (extraction != null) { AdvanceExtraction(now); return; }
        if (needStance && TryStance(now, local, actions)) return;
        if (combat || conditions[ConditionFlag.InCombat] || conditions[ConditionFlag.Occupied39]) return;
        if (transfer != null) { AdvanceTransfer(now, actions); return; }
        if (needMeal && now >= nextMealCheck && TryFood(now, actions)) return;
        if (!repairDue && !extractionDue) return;
        if (actor.IsDead || gui.GetAddonByName("SelectYesno").IsVisible || gui.GetAddonByName("Repair").IsVisible
            || gui.GetAddonByName("Materialize").IsVisible || gui.GetAddonByName("MaterializeDialog").IsVisible) return;
        if (repairDue && TryRepair(now)) return;
        if (extractionDue) CheckExtraction(now, actions);
    }

    private unsafe bool TryStance(long now, PartyFoodMember local, ActionManager* actions)
    {
        var id = ReadinessPolicy.Stance(local.Job).Action;
        if (!stanceGate.Ready(id, now))
        {
            if (stanceGate.Paused) stanceNote = "Stance not confirmed. Toggle Auto to retry.";
            return false;
        }
        if (data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(id) is not { } action
            || !CanEnableStance(options, local, player.EffectiveLevel, action.ClassJobLevel,
                unlocks.IsActionUnlocked(action), actions->GetAdjustedActionId(id))
            || actions->GetActionStatus(ActionType.Action, id) != 0)
        {
            stanceNote = "Waiting for stance to be available at this level.";
            return false;
        }
        // Base action only. Its adjusted replacement can be the action that turns stance OFF.
        stanceGate.Submitted(now, 6000);
        nextAction = now + 1500;
        stanceNote = actions->UseAction(ActionType.Action, id, mode: ActionManager.UseActionMode.Macro)
            ? "Waiting for stance." : "Stance action unavailable.";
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

    private bool HasSelectedMeal()
    {
        if (data.GetExcelSheet<Item>().GetRowOrDefault(options.FoodItemId) is not { } item || !Meal(item)) return false;
        foreach (var type in ReadinessInventory.Bags)
        foreach (var slot in bags.GetInventoryItems(type))
            if (!slot.IsEmpty && !slot.IsCollectable && slot.BaseItemId == options.FoodItemId
                && slot.IsHq == options.FoodHq && slot.Quantity > 0) return true;
        return false;
    }

    private unsafe bool TryFood(long now, ActionManager* actions)
    {
        var id = FoodId(options);
        if (!foodGate.Ready(id, now))
        {
            if (foodGate.Paused) mealNote = "Well Fed not confirmed. Toggle Auto to retry.";
            return false;
        }
        if (!HasSelectedMeal())
        {
            nextMealCheck = now + 15000;
            mealNote = "Selected meal or quality is unavailable in inventory.";
            return false;
        }
        if (actions->GetActionStatus(ActionType.Item, id) != 0 || conditions[ConditionFlag.InCombat])
        { nextMealCheck = now + 3000; return false; }
        foodGate.Submitted(now, 15000);
        nextAction = now + 2250;
        mealNote = actions->UseAction(ActionType.Item, id, 0xE000_0000, ushort.MaxValue, ActionManager.UseActionMode.Macro)
            ? "Waiting for Well Fed." : "Meal could not be used.";
        return true;
    }

    private unsafe bool TryRepair(long now)
    {
        nextRepair = now + 4000;
        lastGearScan = now;
        var damaged = 0;
        uint trigger = 0;
        var low = false;
        var sheet = data.GetExcelSheet<Item>();
        foreach (var slot in bags.GetInventoryItems(GameInventoryType.EquippedItems))
        {
            if (slot.IsEmpty || slot.Condition >= 30_000 || sheet.GetRowOrDefault(slot.BaseItemId) is not { } item
                || item.ClassJobRepair.RowId == 0) continue;
            var due = RequiresRepair(options, slot.Condition);
            low |= due;
            if (item.ItemRepair.RowId is 0 or > 8 || !item.ClassJobRepair.IsValid
                || !CanSelfRepair(player.GetClassJobLevel(item.ClassJobRepair.Value), item.LevelEquip)) continue;
            damaged++;
            if (due) trigger = slot.BaseItemId;
        }
        var ready = repairGate.Ready(trigger, now);
        if (trigger == 0)
        {
            repairNote = low ? "Check the required crafter levels and repair material." : null;
            return false;
        }
        var manager = InventoryManager.Instance();
        if (manager == null || !EnoughDarkMatter(manager->GetInventoryItemCount(GradeEight, false, false, false), damaged))
        {
            repairNote = "Need one Grade 8 Dark Matter per damaged, repairable piece in equipped gear.";
            return false;
        }
        if (!ready)
        {
            if (repairGate.Paused) repairNote = "Repair not confirmed. Toggle Auto to retry.";
            return false;
        }
        var repair = RepairManager.Instance();
        if (repair == null || conditions[ConditionFlag.InCombat]) return false;
        repairGate.Submitted(now, 15000);
        nextAction = now + 2250;
        repairNote = repair->RepairEquipped(false) ? "Waiting for equipment condition to update." : "Self-repair unavailable.";
        return true;
    }
}
