using Dalamud.Game.Inventory;
using Lumina.Excel.Sheets;

namespace SentinelHub.Readiness;

// A read-only sample for the visible dashboard. Reminder enablement and automation are independent.
public sealed partial class ReadinessController
{
    internal (int? Condition, int? FoodSeconds, int? Free, int Capacity) DashboardReadings()
    {
        if (client.IsPvP || objects.LocalPlayer is not { } local) return default;
        int? lowest = null;
        var items = data.GetExcelSheet<Item>();
        foreach (var slot in bags.GetInventoryItems(GameInventoryType.EquippedItems))
        {
            if (slot.IsEmpty || items.GetRowOrDefault(slot.BaseItemId) is not { } item || item.ClassJobRepair.RowId == 0) continue;
            lowest = Math.Min(lowest ?? 100, ReadinessActionPolicy.ConditionPercent(slot.Condition));
        }
        int free = 0, capacity = 0;
        var readable = true;
        foreach (var bag in ReadinessInventory.Bags)
        {
            var slots = bags.GetInventoryItems(bag);
            if (slots.IsEmpty) { readable = false; break; }
            capacity += slots.Length;
            foreach (var slot in slots) if (slot.IsEmpty) free++;
        }
        var member = ReadMember(player.ContentId, local, "", local.ClassJob.RowId, true);
        return (lowest, member.Food == FoodState.Missing ? 0 : member.Seconds, readable ? free : null, capacity);
    }
}
