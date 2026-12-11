using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace SentinelHub.Readiness;

internal sealed class ReadinessInventory(IDataManager data, IGameInventory inventory, IUnlockState unlocks)
{
    private static readonly GameInventoryType[] Bags =
        [GameInventoryType.Inventory1, GameInventoryType.Inventory2, GameInventoryType.Inventory3, GameInventoryType.Inventory4];

    private static readonly (GameInventoryType Type, string Name)[] Armoury =
    [
        (GameInventoryType.ArmoryMainHand, "Main hand"), (GameInventoryType.ArmoryOffHand, "Off hand"),
        (GameInventoryType.ArmoryHead, "Head"), (GameInventoryType.ArmoryBody, "Body"),
        (GameInventoryType.ArmoryHands, "Hands"), (GameInventoryType.ArmoryLegs, "Legs"),
        (GameInventoryType.ArmoryFeets, "Feet"), (GameInventoryType.ArmoryEar, "Earrings"),
        (GameInventoryType.ArmoryNeck, "Necklaces"), (GameInventoryType.ArmoryWrist, "Bracelets"),
        (GameInventoryType.ArmoryRings, "Rings"), (GameInventoryType.ArmorySoulCrystal, "Soul crystals"),
    ];

    public void Sample(ReadinessSettings options, CheckReading[] destination)
    {
        if (options.Rule(ReadinessCheck.Repair).Enabled || options.Rule(ReadinessCheck.Materia).Enabled)
            Equipment(options, destination);
        if (options.Rule(ReadinessCheck.Inventory).Enabled)
        {
            var free = 0;
            foreach (var bag in Bags)
            {
                var available = FreeSlots(bag);
                if (available < 0) { free = -1; break; }
                free += available;
            }
            destination[(int)ReadinessCheck.Inventory] = free < 0 ? Unavailable(ReadinessCheck.Inventory) :
                new(ReadinessCheck.Inventory, ReadinessPolicy.Space(free, options.BagWarning),
                    free == 0 ? "Inventory is full" : $"{free} free slots", 60033, Reason: 1);
        }
        if (options.Rule(ReadinessCheck.Armoury).Enabled)
        {
            var nearlyFull = new List<string>();
            var severity = ReadinessSeverity.Ready;
            var unavailable = false;
            foreach (var (type, name) in Armoury)
            {
                var free = FreeSlots(type);
                if (free < 0) { unavailable = true; continue; }
                var condition = ReadinessPolicy.Space(free, options.ArmouryWarning);
                if (condition == ReadinessSeverity.Ready) continue;
                nearlyFull.Add(free == 0 ? $"{name} is full" : $"{name} has {free} free");
                if (condition > severity) severity = condition;
            }
            destination[(int)ReadinessCheck.Armoury] = nearlyFull.Count == 0 && unavailable
                ? Unavailable(ReadinessCheck.Armoury)
                : new(ReadinessCheck.Armoury, severity, nearlyFull.Count == 0 ? "Sufficient space" : $"{nearlyFull.Count} categories low on space",
                    60032, nearlyFull.Count == 0 ? null : string.Join("\n", nearlyFull), 1);
        }
    }

    private int FreeSlots(GameInventoryType type)
    {
        var items = inventory.GetInventoryItems(type);
        if (items.IsEmpty) return -1;
        var free = 0;
        foreach (var item in items)
            if (item.IsEmpty) free++;
        return free;
    }

    private void Equipment(ReadinessSettings options, CheckReading[] destination)
    {
        var equipped = inventory.GetInventoryItems(GameInventoryType.EquippedItems);
        destination[(int)ReadinessCheck.Repair] = Unavailable(ReadinessCheck.Repair);
        destination[(int)ReadinessCheck.Materia] = Unavailable(ReadinessCheck.Materia);
        if (equipped.IsEmpty) return;
        var repair = options.Rule(ReadinessCheck.Repair).Enabled;
        var materia = options.Rule(ReadinessCheck.Materia).Enabled;
        var extractionAction = materia ? data.GetExcelSheet<GeneralAction>().GetRowOrDefault(14) : null;
        var extraction = extractionAction is { } action && unlocks.IsGeneralActionUnlocked(action);
        var items = data.GetExcelSheet<Item>();
        var repairs = new List<string>();
        var extractable = new List<string>();
        var lowest = int.MaxValue;
        var lowestName = "";
        uint repairIcon = 0;
        foreach (var slot in equipped)
        {
            if (slot.IsEmpty || items.GetRowOrDefault(slot.BaseItemId) is not { } item) continue;
            if (repair && item.ClassJobRepair.RowId != 0)
            {
                // Game condition uses 300 units per percent. Reserve 0% for exactly broken gear.
                var percent = slot.Condition == 0 ? 0 : (int)Math.Clamp(slot.Condition / 300, 1u, 100u);
                if (percent <= options.RepairWarning) repairs.Add($"{item.Name} ({percent}%)");
                if (percent < lowest)
                {
                    lowest = percent;
                    lowestName = item.Name.ToString();
                    repairIcon = item.Icon;
                }
            }
            if (extraction && item.MaterializeType != 0 && !item.IsCollectable && slot.SpiritbondOrCollectability >= 10_000)
                extractable.Add(item.Name.ToString());
        }
        if (repair && lowest != int.MaxValue)
            destination[(int)ReadinessCheck.Repair] = new(ReadinessCheck.Repair,
                ReadinessPolicy.Repair(lowest, options.RepairWarning, options.RepairCritical),
                lowest == 0 ? $"{lowestName} is broken" : $"{lowest}% lowest condition · {lowestName}",
                repairIcon, repairs.Count == 0 ? null : string.Join("\n", repairs), lowest == 0 ? 2 : 1);
        if (materia)
            destination[(int)ReadinessCheck.Materia] = new(ReadinessCheck.Materia,
                extractable.Count > 0 ? ReadinessSeverity.Warning : ReadinessSeverity.Ready,
                extraction ? $"{extractable.Count} eligible equipment pieces" : "Materia extraction is locked",
                (uint)Math.Max(0, extractionAction?.Icon ?? 0), extractable.Count == 0 ? null : string.Join("\n", extractable), 1);
    }

    internal static CheckReading Unavailable(ReadinessCheck check) => new(check, ReadinessSeverity.Unavailable, "Unavailable");
}
