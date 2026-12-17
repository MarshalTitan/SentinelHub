using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;
using static SentinelHub.Readiness.ReadinessActionPolicy;

namespace SentinelHub.Readiness;

public sealed partial class ReadinessController
{
    private const uint ExtractAction = 14;
    private static readonly InventoryType[] SaddleTypes =
        [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];
    private readonly record struct Slot(InventoryType Bag, ushort Index);

    // Snapshot only identity fields. Spiritbond must change and container/slot can change during a transfer.
    internal readonly record struct Gear(uint Id, InventoryItem.ItemFlags Flags, ushort Condition, uint Glamour,
        ulong Maker, ushort Dyes, ulong Melds, ushort LastMeld, ulong Grades)
    {
        public static unsafe Gear Read(InventoryItem* item)
        {
            ulong melds = 0, grades = 0;
            for (var i = 0; i < 5; i++)
            {
                if (i < 4) melds |= (ulong)item->Materia[i] << (i * 16);
                grades |= (ulong)item->MateriaGrades[i] << (i * 8);
            }
            return new(item->ItemId, item->Flags, item->Condition, item->GlamourId, item->CrafterContentId,
                (ushort)(item->Stains[0] | item->Stains[1] << 8), melds, item->Materia[4], grades);
        }

        public unsafe bool Matches(InventoryItem* item) => item != null && !item->IsSymbolic
            && item->Quantity == 1 && item->ItemId == Id && this == Read(item);
    }

    private enum ExtractStep { Opening, Filtering, Confirming, Submitted }
    private sealed class Extraction(Slot slot, Gear gear, long deadline)
    {
        public readonly Slot Slot = slot;
        public readonly Gear Gear = gear;
        public readonly long Deadline = deadline;
        public ushort Window;
        public ExtractStep Step;
    }

    private enum TransferStep { Withdrawing, Extracting, Returning, Verifying }
    private sealed class Transfer(Slot origin, Slot bag, Gear gear, long deadline)
    {
        public readonly Slot Origin = origin, Bag = bag;
        public readonly Gear Gear = gear;
        public long Deadline = deadline;
        public TransferStep Step;
    }

    private Extraction? extraction;
    private Transfer? transfer;
    private string? extractionNote;
    private bool saddleWasOpen, extractionPaused;

    private void StopExtraction(string? reason)
    {
        extraction = null;
        transfer = null;
        extractionNote = reason;
        saddleWasOpen = extractionPaused = false;
    }

    private void AbortExtraction(long now, string reason)
    {
        // Never issue a second confirmation after an interruption. Give an in-flight change time to settle.
        extraction = null;
        extractionNote = reason;
        extractionPaused = true;
        if (transfer is { } move)
        {
            move.Step = TransferStep.Returning;
            move.Deadline = now + 30000;
            nextAction = now + 3000;
        }
    }

    private bool SaddleOpen() => options.ExtractSaddlebags && !inDuty && gui != null
        && (gui.GetAddonByName("InventoryBuddy").IsVisible || gui.GetAddonByName("InventoryBuddy2").IsVisible);

    private static unsafe InventoryItem* Resolve(InventoryManager* inventory, Slot slot)
    {
        if (inventory == null) return null;
        var bag = inventory->GetInventoryContainer(slot.Bag);
        if (bag == null || !bag->IsLoaded || bag->Type != slot.Bag || slot.Index >= bag->Size) return null;
        var item = bag->GetInventorySlot(slot.Index);
        if (item == null || item->IsSymbolic) return null;
        return item->ItemId == 0 || (item->Container == slot.Bag && item->Slot == slot.Index) ? item : null;
    }

    private unsafe bool Eligible(InventoryItem* item) => item != null && !item->IsSymbolic && item->ItemId != 0
        && item->Quantity == 1 && item->SpiritbondOrCollectability == FullSpiritbond
        && data.GetExcelSheet<Item>().GetRowOrDefault(item->ItemId) is { } row
        && Extractable(item->SpiritbondOrCollectability, item->IsCollectable() || row.IsCollectable,
            row.MaterializeType, row.EquipSlotCategory.RowId != 0);

    private unsafe Slot? FindSlot(InventoryManager* manager, InventoryType type, bool empty = false)
    {
        var bag = manager->GetInventoryContainer(type);
        if (bag == null || !bag->IsLoaded || bag->Size is <= 0 or > 140) return null;
        for (ushort i = 0; i < bag->Size; i++)
        {
            var item = bag->GetInventorySlot(i);
            if (item == null || item->IsSymbolic) continue;
            if (empty ? item->ItemId == 0 : Eligible(item)) return new Slot(type, i);
        }
        return null;
    }

    private unsafe void CheckExtraction(long now, ActionManager* actions)
    {
        nextSaddleCheck = now + 2500;
        var open = SaddleOpen();
        if (open && !saddleWasOpen) nextExtraction = 0;
        saddleWasOpen = open;
        if (now < nextExtraction) return;
        lastGearScan = now;
        nextExtraction = now + 15000;
        var manager = InventoryManager.Instance();
        if (manager == null || data.GetExcelSheet<GeneralAction>().GetRowOrDefault(ExtractAction) is not { } action
            || !unlocks.IsGeneralActionUnlocked(action))
        {
            extractionNote = "Waiting for Materia Extraction to unlock.";
            return;
        }
        var free = (int)manager->GetEmptySlotsInBag();
        if (free < 1) { extractionNote = "Free an inventory slot for materia."; return; }
        extractionNote = null;
        Slot? candidate = FindSlot(manager, InventoryType.EquippedItems);
        foreach (var type in ReadinessInventory.Bags)
            candidate ??= FindSlot(manager, (InventoryType)type);
        foreach (var (type, _) in ReadinessInventory.Armoury)
            candidate ??= FindSlot(manager, (InventoryType)type);
        if (candidate is { } slot)
        {
            var item = Resolve(manager, slot);
            if (Eligible(item) && !BeginExtraction(now, actions, slot, Gear.Read(item))) nextExtraction = now + 4000;
            return;
        }
        if (!open) return;
        foreach (var type in SaddleTypes)
            candidate ??= FindSlot(manager, type);
        if (candidate is not { } stored) return;
        Slot? destination = null;
        foreach (var bag in ReadinessInventory.Bags)
            destination ??= FindSlot(manager, (InventoryType)bag, empty: true);
        var source = Resolve(manager, stored);
        var target = destination.HasValue ? Resolve(manager, destination.Value) : null;
        if (destination is not { } bagSlot || !Eligible(source)
            || !CanTransfer(options, inDuty, SaddleOpen(), free, target != null && target->ItemId == 0))
        {
            extractionNote = "Saddlebag extraction needs two free inventory slots.";
            return;
        }
        if (actions->GetActionStatus(ActionType.GeneralAction, ExtractAction) != 0) return;
        var move = new Transfer(stored, bagSlot, Gear.Read(source), now + 10000);
        if (manager->MoveItemSlot(stored.Bag, stored.Index, bagSlot.Bag, bagSlot.Index, true) != 0)
        {
            AbortExtraction(now, "Saddlebag transfer declined. Toggle Auto to retry.");
            return;
        }
        transfer = move;
        extractionNote = "Keep the saddlebag open while Hub extracts and returns this item.";
        nextAction = now + 1000;
    }

    private unsafe void AdvanceTransfer(long now, ActionManager* actions)
    {
        var move = transfer!;
        if (now >= move.Deadline && move.Step != TransferStep.Withdrawing)
        {
            transfer = null;
            AbortExtraction(now, "Transfer interrupted. Check inventory and saddlebag before toggling Auto to retry.");
            return;
        }
        if (now >= move.Deadline)
        {
            AbortExtraction(now, "Transfer interrupted. Check the item and toggle Auto to retry.");
            return;
        }
        if (!SaddleOpen()) { extractionNote = "Reopen the saddlebag to finish the transfer."; return; }
        var manager = InventoryManager.Instance();
        var origin = Resolve(manager, move.Origin);
        var bag = Resolve(manager, move.Bag);
        if (origin == null || bag == null) return;
        if (move.Step == TransferStep.Verifying)
        {
            if (move.Gear.Matches(origin) && bag->ItemId == 0)
            {
                transfer = null;
                if (!extractionPaused) extractionNote = null;
                nextExtraction = now + 1500;
            }
            return;
        }
        if (!move.Gear.Matches(bag) || origin->ItemId != 0) return;
        if (move.Step == TransferStep.Withdrawing)
        {
            if (!Eligible(bag) || manager->GetEmptySlotsInBag() == 0)
            {
                AbortExtraction(now, "Item or inventory changed. Toggle Auto to retry.");
                return;
            }
            if (BeginExtraction(now, actions, move.Bag, move.Gear))
            {
                move.Step = TransferStep.Extracting;
                move.Deadline = now + 45000;
            }
            return;
        }
        if (!CanReturn(move.Step == TransferStep.Returning, move.Gear.Matches(bag), origin->ItemId == 0,
            extraction != null || gui!.GetAddonByName("MaterializeDialog").IsVisible, SaddleOpen(), inDuty)) return;
        if (manager->MoveItemSlot(move.Bag.Bag, move.Bag.Index, move.Origin.Bag, move.Origin.Index, true) != 0)
        {
            transfer = null;
            AbortExtraction(now, "Return declined. Gear is in inventory. Toggle Auto to retry.");
            return;
        }
        move.Step = TransferStep.Verifying;
        nextAction = now + 1000;
    }

    private unsafe bool BeginExtraction(long now, ActionManager* actions, Slot slot, Gear gear)
    {
        if (gui!.GetAddonByName("Materialize").IsVisible || gui.GetAddonByName("MaterializeDialog").IsVisible
            || conditions[ConditionFlag.InCombat] || actions->GetActionStatus(ActionType.GeneralAction, ExtractAction) != 0
            || !actions->UseAction(ActionType.GeneralAction, ExtractAction)) return false;
        extraction = new(slot, gear, now + 18000);
        extractionNote = "Waiting for the game's extraction window.";
        return true;
    }

    internal static int ExtractionCategory(InventoryType type) => type switch
    {
        InventoryType.EquippedItems => 0,
        InventoryType.ArmoryMainHand or InventoryType.ArmoryOffHand => 1,
        InventoryType.ArmoryHead or InventoryType.ArmoryBody or InventoryType.ArmoryHands => 2,
        InventoryType.ArmoryLegs or InventoryType.ArmoryFeets => 3,
        InventoryType.ArmoryEar or InventoryType.ArmoryNeck => 4,
        InventoryType.ArmoryWrist or InventoryType.ArmoryRings => 5,
        InventoryType.Inventory1 or InventoryType.Inventory2 or InventoryType.Inventory3 or InventoryType.Inventory4 => 6,
        _ => -1,
    };

    private static unsafe void SelectMaterialize(AtkUnitBase* window, int action, int index)
    {
        var args = stackalloc AtkValue[2];
        args[0] = new() { Type = AtkValueType.Int, Int = action };
        args[1] = action == 1 ? new() { Type = AtkValueType.Int, Int = index }
            : new() { Type = AtkValueType.UInt, UInt = (uint)index };
        window->FireCallback(2, args);
    }

    // Use the game's extraction list and its specific dialog. Materia retrieval removes melds and is never used.
    private unsafe void AdvanceExtraction(long now)
    {
        var run = extraction!;
        var manager = InventoryManager.Instance();
        var item = Resolve(manager, run.Slot);
        var window = gui!.GetAddonByName<AtkUnitBase>("Materialize");
        var dialog = gui.GetAddonByName<AddonMaterializeDialog>("MaterializeDialog");
        var visible = window != null && window->IsVisible && window->IsReady;
        var prompt = dialog != null && dialog->AtkUnitBase.IsVisible && dialog->AtkUnitBase.IsReady;
        if (!run.Gear.Matches(item) || (visible && run.Window != 0 && run.Window != window->Id))
        {
            AbortExtraction(now, "Gear or window changed. Toggle Auto to retry.");
            return;
        }
        if (run.Step == ExtractStep.Submitted)
        {
            if (item->SpiritbondOrCollectability >= FullSpiritbond || prompt || conditions[ConditionFlag.Occupied39]) return;
            var current = AgentMaterialize.Instance();
            if (visible && window->Id == run.Window && current != null && current->Category == ExtractionCategory(run.Slot.Bag))
                window->Close(true);
            extraction = null;
            nextAction = nextExtraction = now + 1500;
            extractionNote = null;
            if (transfer is { } move) move.Step = TransferStep.Returning;
            return;
        }
        if (!visible || conditions[ConditionFlag.Occupied39]) return;
        var category = ExtractionCategory(run.Slot.Bag);
        var agent = AgentMaterialize.Instance();
        if (agent == null || !agent->IsAgentActive() || category < 0 || !Eligible(item) || !options.AutoExtract
            || manager->GetEmptySlotsInBag() == 0 || conditions[ConditionFlag.InCombat]) return;
        if (run.Step == ExtractStep.Confirming)
        {
            if (!prompt || dialog->YesButton == null || !dialog->YesButton->IsEnabled) return;
            if (!CanConfirm(run.Window == window->Id && agent->Category == category, run.Gear.Matches(item),
                agent->SelectedItem == item, dialog->YesButton != null && dialog->YesButton->IsEnabled,
                Eligible(item), conditions[ConditionFlag.InCombat], manager->GetEmptySlotsInBag() > 0))
            {
                AbortExtraction(now, "Extraction selection changed. Check the dialog before retrying.");
                return;
            }
            run.Step = ExtractStep.Submitted;
            dialog->AtkUnitBase.FireCallbackInt(0);
            extractionNote = "Waiting for spiritbond to reset.";
            return;
        }
        if (prompt) { AbortExtraction(now, "Another extraction dialog is open. Toggle Auto to retry."); return; }
        if (run.Step == ExtractStep.Opening)
        {
            run.Window = window->Id;
            run.Step = ExtractStep.Filtering;
            if (agent->Category != category) { SelectMaterialize(window, 1, category); return; }
        }
        if (agent->Category != category) return;
        var index = ExtractionIndex(agent, item);
        if (index < 0) return;
        run.Step = ExtractStep.Confirming;
        SelectMaterialize(window, 2, index);
    }

    internal static unsafe int ExtractionIndex(AgentMaterialize* agent, InventoryItem* item)
    {
        if (item == null || agent == null || agent->ItemArray == null || agent->ItemArraySorted == null
            || agent->ItemCount is <= 0 or > 140) return -1;
        for (var i = 0; i < agent->ItemCount; i++)
        {
            var row = agent->ItemArraySorted[i];
            if (row < agent->ItemArray || row >= agent->ItemArray + 140
                || ((nuint)row - (nuint)agent->ItemArray) % (nuint)sizeof(AgentMaterialize.MaterializeEntry) != 0) continue;
            if (row->Item == item) return i;
        }
        return -1;
    }
}
