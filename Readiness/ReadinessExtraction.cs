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
    // General action 14 opens the list. Use it only to check availability.
    private const uint ExtractionMenu = 14;
    private const uint ExtractPermission = 133;
    // The slot command and the self-targeted action are both required for spiritbond extraction.
    // MaterializeEntryId.Retrieve removes a meld and must never be used for this operation.
    internal const int ExtractMateriaCommand = 437;
    internal const uint ExtractMateriaAction = 2469;
    private readonly ExtractionRecovery recovery = new();
    internal string? ExtractionWarning => options.AutoExtract ? recovery.Warning : null;
    internal bool ExtractionPaused => extractionPaused;
    private const uint SaddlebagCommand = 77;
    private readonly SaddleVisit saddle = new();
    private long saddleReadyAt;
    private static readonly InventoryType[] SaddleTypes =
        [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];
    internal readonly record struct Slot(InventoryType Bag, ushort Index);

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

    internal enum ExtractionStart { Blocked, SlotDeclined, ActionDeclined, Submitted }
    internal enum ExtractionResult { Waiting, Complete, Unconfirmed }

    internal sealed class ExtractionRecovery
    {
        private readonly Dictionary<Slot, long> delayed = new();
        private int consecutive;
        private long retryAt;
        public string? Warning { get; private set; }
        public bool Waiting(long now) => now < retryAt;
        public bool Deferred(Slot slot, long now) => delayed.TryGetValue(slot, out var until) && now < until;

        public void Failed(Slot slot, long now, string reason)
        {
            delayed[slot] = now + 60000;
            Warning = $"{slot.Bag}, slot {slot.Index + 1} — {reason}";
            if (++consecutive < 3) return;
            retryAt = now + 120000;
            consecutive = 0;
        }

        public void Confirmed()
        {
            consecutive = 0;
            retryAt = 0;
            Warning = null;
        }

        public void Reset()
        {
            delayed.Clear();
            Confirmed();
        }
    }

    internal sealed class Extraction(Slot slot, Gear gear, long deadline)
    {
        public readonly Slot Slot = slot;

        // Run the pair synchronously. A selection alone is not an extraction request, and an
        // accepted action still needs independent confirmation from the same inventory slot.
        internal static unsafe ExtractionStart Submit(ref Extraction? pending, long now, Slot source, Gear expected,
            InventoryItem* current, ulong self, Func<int, int, int, bool> select,
            Func<ActionType, uint, ulong, ActionManager.UseActionMode, bool> use)
        {
            if (pending != null || self is 0 or 0xE000_0000 || !SameFullPiece(source, expected, current))
                return ExtractionStart.Blocked;
            if (!select(ExtractMateriaCommand, (int)source.Bag, source.Index))
                return ExtractionStart.SlotDeclined;
            if (!use(ActionType.Action, ExtractMateriaAction, self, ActionManager.UseActionMode.Macro))
                return ExtractionStart.ActionDeclined;
            pending = new(source, expected, now + 12000);
            return ExtractionStart.Submitted;
        }

        public unsafe ExtractionResult Observe(long now, InventoryItem* current)
        {
            // A delayed inventory update, a different item, or a temporarily unloaded container
            // is never evidence of a successful extraction.
            if (gear.Matches(current) && current->Container == Slot.Bag && current->Slot == Slot.Index
                && current->SpiritbondOrCollectability < FullSpiritbond)
                return ExtractionResult.Complete;
            return now < deadline ? ExtractionResult.Waiting : ExtractionResult.Unconfirmed;
        }
    }

    private enum TransferStep { Withdrawing, Extracting, Returning, Verifying }
    private sealed class Transfer(Slot origin, Slot bag, Gear gear, long deadline)
    {
        public readonly Slot Origin = origin, Bag = bag;
        public readonly Gear Gear = gear;
        public long Deadline = deadline;
        public TransferStep Step;
        public bool Withdrawn;
    }

    internal bool InventoryActionPending => extraction != null || transfer != null;
    private Extraction? extraction;
    private Transfer? transfer;
    private string? extractionNote;
    private bool saddleWasOpen, extractionPaused;

    private void StopExtraction(string? reason)
    {
        extraction = null;
        transfer = null;
        extractionNote = reason;
        recovery.Reset();
        saddleWasOpen = extractionPaused = false;
        saddleReadyAt = 0;
    }

    private void AbortExtraction(long now, string reason)
    {
        // Storage needs explicit recovery after an ambiguous transfer. Ordinary pieces use a per-slot delay.
        extraction = null;
        extractionNote = reason;
        extractionPaused = true;
        if (transfer is not { } move) return;
        if (!move.Withdrawn || move.Step == TransferStep.Verifying)
        {
            transfer = null;
            extractionNote = "Transfer unconfirmed. Check inventory and saddlebag, then toggle Auto to retry.";
            return;
        }
        move.Step = TransferStep.Returning;
        move.Deadline = now + 30000;
        nextAction = now + 3000;
    }

    private unsafe bool StorageBusy()
    {
        var stage = AtkStage.Instance();
        return stage == null || stage->DragDropManager.IsDragging || stage->DragDropManager.ReclickToDrop
            || gui!.GetAddonByName("SelectYesno").IsVisible || gui.GetAddonByName("Repair").IsVisible
            || gui.GetAddonByName("ContextMenu").IsVisible || gui.GetAddonByName("InputNumeric").IsVisible;
    }

    private unsafe AtkUnitBase* SaddleWindow()
    {
        if (!options.ExtractSaddlebags || inDuty || gui == null) return null;
        var window = gui.GetAddonByName<AtkUnitBase>("InventoryBuddy");
        return window != null && window->IsVisible && window->IsReady ? window : null;
    }

    private unsafe void TryOpenSaddle(long now, int free)
    {
        if (!options.ExtractSaddlebags || !options.AutoOpenSaddlebag || inDuty || saddle.Checked || free < 2) return;
        var ui = UIModule.Instance();
        var map = AgentMap.Instance();
        var agents = AgentModule.Instance();
        if (ui == null || map == null || agents == null || conditions[ConditionFlag.InCombat]
            || !CanOpenSaddle(options, inDuty, map->IsPlayerMoving, ui->IsMainCommandUnlocked(SaddlebagCommand), free)) return;
        var agent = agents->GetAgentByInternalId(AgentId.InventoryBuddy);
        if (agent == null || agent->IsAgentActive() || gui!.GetAddonByName("InventoryBuddy").IsVisible
            || !CanActOnGear()) return;
        saddle.Requested(now);
        nextExtraction = now + 1500;
        extractionNote = "Checking saddlebags.";
        ui->ExecuteMainCommand(SaddlebagCommand);
    }

    private unsafe void FinishSaddleCheck()
    {
        var window = SaddleWindow();
        if (window == null || !saddle.Owns(window->Id)) return;
        saddle.Clear(newVisit: false);
        window->Close(true);
    }

    private static unsafe InventoryItem* Resolve(InventoryManager* inventory, Slot slot)
    {
        if (inventory == null) return null;
        var bag = inventory->GetInventoryContainer(slot.Bag);
        if (bag == null || !bag->IsLoaded || bag->Items == null || bag->Type != slot.Bag
            || bag->Size is <= 0 or > 140 || slot.Index >= bag->Size) return null;
        var item = bag->GetInventorySlot(slot.Index);
        if (item == null || item->IsSymbolic) return null;
        return item->ItemId == 0 || (item->Container == slot.Bag && item->Slot == slot.Index) ? item : null;
    }

    private unsafe bool Eligible(InventoryItem* item) => item != null && !item->IsSymbolic && item->ItemId != 0
        && item->Quantity == 1 && item->SpiritbondOrCollectability == FullSpiritbond
        && data.GetExcelSheet<Item>().GetRowOrDefault(item->ItemId) is { } row
        && Extractable(item->SpiritbondOrCollectability, item->IsCollectable() || row.IsCollectable,
            row.MaterializeType, row.EquipSlotCategory.RowId != 0);

    private unsafe Slot? FindSlot(InventoryManager* manager, InventoryType type, long now, bool empty = false)
    {
        var bag = manager->GetInventoryContainer(type);
        if (bag == null || !bag->IsLoaded || bag->Items == null || bag->Type != type || bag->Size is <= 0 or > 140) return null;
        for (ushort i = 0; i < bag->Size; i++)
        {
            var item = bag->GetInventorySlot(i);
            if (item == null || item->IsSymbolic) continue;
            if (empty ? item->ItemId != 0 : !Eligible(item)) continue;
            var slot = new Slot(type, i);
            if (!empty && recovery.Deferred(slot, now)) continue;
            return slot;
        }
        return null;
    }

    private unsafe void CheckExtraction(long now, ActionManager* actions)
    {
        nextSaddleCheck = now + 2500;
        var window = SaddleWindow();
        var open = window != null;
        saddle.Observe(open ? window->Id : (ushort)0, now);
        if (open && !saddleWasOpen)
        {
            // Wait for inventory data before deciding the bag is empty.
            saddleReadyAt = now + 1500;
            nextExtraction = saddleReadyAt;
        }
        saddleWasOpen = open;
        if (!open && saddle.Opening(now)) { nextExtraction = now + 1500; return; }
        if (open && now < saddleReadyAt) return;
        if (now < nextExtraction) return;
        if (recovery.Waiting(now))
        {
            extractionNote = "Three failed attempts. Retrying automatically after two minutes.";
            FinishSaddleCheck();
            return;
        }
        lastGearScan = now;
        nextExtraction = now + 15000;
        var manager = InventoryManager.Instance();
        if (manager == null || data.GetExcelSheet<GeneralAction>().GetRowOrDefault(ExtractionMenu) is not { } action
            || !unlocks.IsGeneralActionUnlocked(action))
        {
            extractionNote = "Waiting for Materia Extraction to unlock.";
            return;
        }
        var free = (int)manager->GetEmptySlotsInBag();
        if (free < 1)
        {
            extractionNote = "Free an inventory slot for materia.";
            FinishSaddleCheck();
            return;
        }
        extractionNote = null;
        Slot? candidate = FindSlot(manager, InventoryType.EquippedItems, now);
        foreach (var type in ReadinessInventory.Bags)
            candidate ??= FindSlot(manager, (InventoryType)type, now);
        foreach (var (type, _) in ReadinessInventory.Armoury)
            if (SupportedContainer((InventoryType)type)) candidate ??= FindSlot(manager, (InventoryType)type, now);
        if (candidate is { } slot)
        {
            var item = Resolve(manager, slot);
            if (!Eligible(item) || !BeginExtraction(now, actions, slot, Gear.Read(item))) nextExtraction = now + 4000;
            return;
        }
        if (recovery.Warning != null) extractionNote = "Waiting to recheck any remaining eligible gear.";
        if (!open)
        {
            if (options.ExtractSaddlebags && !options.AutoOpenSaddlebag && extractionNote == null)
                extractionNote = "Open the saddlebag to check stored gear.";
            else if (options.ExtractSaddlebags && !inDuty && free < 2)
                extractionNote = "Saddlebag extraction needs two free inventory slots.";
            else TryOpenSaddle(now, free);
            return;
        }
        var state = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        if (state == null || !state->IsLoaded) return;
        var loaded = true;
        foreach (var type in SaddleTypes)
        {
            if (!state->HasPremiumSaddlebag && type is InventoryType.PremiumSaddleBag1 or InventoryType.PremiumSaddleBag2)
                continue;
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded || container->Items == null || container->Size <= 0)
            { loaded = false; continue; }
            candidate ??= FindSlot(manager, type, now);
        }
        if (candidate is not { } stored)
        {
            if (!loaded && now < saddleReadyAt + 6000) { nextExtraction = now + 1500; return; }
            if (!loaded) extractionNote = "Some storage was unavailable. Reopen the saddlebag to check again.";
            FinishSaddleCheck();
            return;
        }
        Slot? destination = null;
        foreach (var bag in ReadinessInventory.Bags)
            destination ??= FindSlot(manager, (InventoryType)bag, now, empty: true);
        var source = Resolve(manager, stored);
        var target = destination.HasValue ? Resolve(manager, destination.Value) : null;
        if (destination is not { } bagSlot || !Eligible(source)
            || !CanTransfer(options, inDuty, SaddleWindow() != null, free, target != null && target->ItemId == 0))
        {
            extractionNote = "Saddlebag extraction needs two free inventory slots.";
            FinishSaddleCheck();
            return;
        }
        if (!ExtractionAvailable(actions) || !CanActOnGear())
        {
            extractionNote = "Materia Extraction is unavailable. Reopen the saddlebag to try again.";
            FinishSaddleCheck();
            return;
        }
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
        if (now >= move.Deadline)
        {
            // A verified withdrawal can still be returned if the extraction command was unavailable.
            // A late or unverified move must never start a new return attempt.
            if (move.Step != TransferStep.Withdrawing || !move.Withdrawn) transfer = null;
            AbortExtraction(now, "Transfer interrupted. Check inventory and saddlebag before toggling Auto to retry.");
            return;
        }
        if (SaddleWindow() == null)
        {
            saddle.Clear(newVisit: false);
            extractionNote = "Reopen the saddlebag to finish the transfer.";
            return;
        }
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
        if (!move.Gear.Matches(bag) || origin->ItemId != 0)
        {
            if (!move.Withdrawn) return;
            transfer = null;
            AbortExtraction(now, "Slots changed. Check both bags before toggling Auto to retry.");
            return;
        }
        if (move.Step == TransferStep.Withdrawing)
        {
            if (!Eligible(bag)) { AbortExtraction(now, "Item changed. Check both bags."); return; }
            move.Withdrawn = true;
            if (manager->GetEmptySlotsInBag() == 0)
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
        if (!CanReturn(move.Withdrawn && move.Step == TransferStep.Returning, move.Gear.Matches(bag), origin->ItemId == 0,
            extraction != null || gui!.GetAddonByName("MaterializeDialog").IsVisible, SaddleWindow() != null, inDuty)
            || !CanActOnGear()) return;
        if (manager->MoveItemSlot(move.Bag.Bag, move.Bag.Index, move.Origin.Bag, move.Origin.Index, true) != 0)
        {
            transfer = null;
            AbortExtraction(now, "Return declined. Gear is in inventory. Toggle Auto to retry.");
            return;
        }
        move.Step = TransferStep.Verifying;
        nextAction = now + 1000;
    }

    private bool CanActOnGear() => !InCombatNow() && !extractionInterrupted && !conditions[ConditionFlag.Occupied39]
        && objects.LocalPlayer is { IsCasting: false, IsDead: false } actor
        && ExtractionAreaClear(ReadRod(actor.ClassJob.RowId));

    private static unsafe bool ExtractionAvailable(ActionManager* actions)
    {
        var state = Conditions.Instance();
        return state != null && state->HasPermission(ExtractPermission)
            && actions->GetActionStatus(ActionType.GeneralAction, ExtractionMenu) == 0;
    }

    internal static bool SupportedContainer(InventoryType type) => type is
        InventoryType.EquippedItems or InventoryType.Inventory1 or InventoryType.Inventory2 or InventoryType.Inventory3
        or InventoryType.Inventory4 or InventoryType.ArmoryMainHand or InventoryType.ArmoryOffHand or InventoryType.ArmoryHead
        or InventoryType.ArmoryBody or InventoryType.ArmoryHands or InventoryType.ArmoryLegs or InventoryType.ArmoryFeets
        or InventoryType.ArmoryEar or InventoryType.ArmoryNeck or InventoryType.ArmoryWrist or InventoryType.ArmoryRings;

    internal static unsafe bool SameFullPiece(Slot slot, Gear gear, InventoryItem* current)
        => SupportedContainer(slot.Bag) && gear.Matches(current) && current->Container == slot.Bag
            && current->Slot == slot.Index && current->SpiritbondOrCollectability == FullSpiritbond;

    private unsafe bool BeginExtraction(long now, ActionManager* actions, Slot slot, Gear gear)
    {
        if (extraction != null || !CanActOnGear() || !ExtractionAvailable(actions))
        {
            extractionNote = "Waiting for the game to allow extraction.";
            return false;
        }
        var manager = InventoryManager.Instance();
        var current = Resolve(manager, slot);
        if (!Eligible(current) || manager->GetEmptySlotsInBag() < 1) return false;
        if (transfer is { } move)
        {
            var origin = Resolve(manager, move.Origin);
            if (!move.Withdrawn || move.Bag != slot || origin == null || origin->ItemId != 0 || SaddleWindow() == null)
                return false;
        }
        if (objects.LocalPlayer is not { } actor || InCombatNow() || extractionInterrupted
            || actions->AnimationLock > 0 || actions->ActionQueued) return false;
        var self = actor.GameObjectId;
        var start = Extraction.Submit(ref extraction, now, slot, gear, current, self,
            static (command, bag, index) => GameMain.ExecuteCommand(command, bag, index), UseExtractionAction);
        if (start != ExtractionStart.Blocked)
            ActionSubmitted?.Invoke(ReadinessCheck.Materia, start == ExtractionStart.Submitted);
        switch (start)
        {
            case ExtractionStart.Submitted:
                extractionNote = $"Extracting from {slot.Bag}, slot {slot.Index + 1}. Checking spiritbond.";
                return true;
            case ExtractionStart.SlotDeclined:
                FailedExtraction(now, slot, "The game declined the gear selection.");
                break;
            case ExtractionStart.ActionDeclined:
                var status = actions->GetActionStatus(ActionType.Action, ExtractMateriaAction, self);
                FailedExtraction(now, slot, $"Extraction action did not start (game status {status}).");
                break;
        }
        return false;
    }

    private unsafe bool UseExtractionAction(ActionType type, uint action, ulong self, ActionManager.UseActionMode mode)
    {
        // Never queue an action that could run after the player starts fishing or enters combat.
        var actions = ActionManager.Instance();
        return actions != null && actions->AnimationLock <= 0 && !actions->ActionQueued
            && objects.LocalPlayer?.GameObjectId == self && CanActOnGear()
            && actions->UseAction(type, action, self, mode: mode);
    }

    private void FailedExtraction(long now, Slot slot, string reason)
    {
        recovery.Failed(slot, now, reason);
        if (transfer != null)
        {
            AbortExtraction(now, "Stored gear extraction failed. Check both bags before toggling Auto to retry.");
            return;
        }
        extractionNote = recovery.Waiting(now)
            ? "Three failed attempts. Retrying automatically after two minutes."
            : "Skipping this slot for one minute. Checking other gear.";
    }

    private unsafe void ObserveExtraction(long now)
    {
        var pending = extraction!;
        var result = pending.Observe(now, Resolve(InventoryManager.Instance(), pending.Slot));
        if (result == ExtractionResult.Waiting) return;
        extraction = null;
        nextAction = nextExtraction = now + 1500;
        if (result == ExtractionResult.Unconfirmed)
        {
            FailedExtraction(now, pending.Slot, "No spiritbond reset confirmed within 12 seconds.");
            return;
        }
        recovery.Confirmed();
        extractionNote = "Spiritbond reset confirmed.";
        if (transfer is { } move)
        {
            move.Step = TransferStep.Returning;
            move.Deadline = now + 30000;
            extractionNote = "Returning extracted gear to the saddlebag.";
        }
    }
}
