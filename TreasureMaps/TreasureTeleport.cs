using Dalamud.Plugin.Services;
using ActionManager = FFXIVClientStructs.FFXIV.Client.Game.ActionManager;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;
using InventoryManager = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager;
using Telepo = FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo;
using UIState = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;
using Lumina.Excel.Sheets;
using SentinelCore;
using SentinelCore.Navigation;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelHub.TreasureMaps;

internal interface ITreasureTeleport
{
    TreasureQuote Quote(TreasureLocation flag);
    bool Send(uint id);
}

// Only called by TreasureController during a framework update. No native pointers
// or fares are kept between a hover and a click.
internal sealed unsafe class TreasureTeleport(IDataManager data, ICondition condition, IObjectTable objects,
    Func<MtrPreferences?> preferences) : ITreasureTeleport
{
    private static readonly Dalamud.Game.ClientState.Conditions.ConditionFlag[] Blockers =
    [
        InCombat, BetweenAreas, BetweenAreas51, BoundByDuty, BoundByDuty56, BoundByDuty95, LoggingOut,
        Occupied, OccupiedInEvent, OccupiedInQuestEvent, OccupiedInCutSceneEvent, WatchingCutscene,
        WatchingCutscene78, Unconscious, BeingMoved, Casting, Casting87, Mounting, Mounting71,
        MountOrOrnamentTransition, RidingPillion, UsingChocoboTaxi, Gathering, Crafting, Fishing,
        OccupiedSummoningBell, ExecutingCraftingAction, ExecutingGatheringAction
    ];

    public TreasureQuote Quote(TreasureLocation flag)
    {
        if (preferences() is not { } travel)
            return TreasureQuote.Blocked("Character travel settings are unavailable.");
        if (travel.UseAetherytes == false)
            return TreasureQuote.Blocked("Aetherytes are disabled in Hub travel preferences.");
        if (objects.LocalPlayer is not { IsDead: false, IsCasting: false } || condition.Any(Blockers))
            return TreasureQuote.Blocked("Teleport is unavailable in your current activity.");
        if (SentinelActivityLease.CurrentOwner.Length != 0 || MtrLease.Owner.Length != 0)
            return TreasureQuote.Blocked("Stop the active Sentinel workflow before teleporting.");

        var map = data.GetExcelSheet<Map>().GetRowOrDefault(flag.MapId);
        if (map is not { } m || m.TerritoryType.RowId != flag.TerritoryId || m.SizeFactor == 0)
            return TreasureQuote.Blocked("The saved map is unavailable in current game data.");
        var telepo = Telepo.Instance();
        var ui = UIState.Instance();
        var inventory = InventoryManager.Instance();
        if (telepo == null || ui == null || inventory == null)
            return TreasureQuote.Blocked("Teleport services are not ready.");
        var entries = telepo->UpdateAetheryteList();
        if (entries == null) return TreasureQuote.Blocked("Teleport destinations are not ready.");

        var crystals = data.GetExcelSheet<Aetheryte>();
        var candidates = new List<TreasureDestination>();
        foreach (ref var entry in *entries)
        {
            uint id = entry.AetheryteId;
            if (entry.TerritoryId != flag.TerritoryId || id == 0 || entry.SubIndex != 0 ||
                entry.Ward != 0 || entry.Plot != 0 || entry.IsSharedHouse || entry.IsApartment ||
                !ui->IsAetheryteUnlocked(id) || crystals.GetRowOrDefault(id) is not { } crystal ||
                !crystal.IsAetheryte || crystal.Invisible || crystal.Territory.RowId != flag.TerritoryId ||
                !TryPosition(crystal, m, out var x, out var z)) continue;
            string name = crystal.PlaceName.IsValid ? crystal.PlaceName.Value.Name.ToString() : $"Aetheryte #{id}";
            candidates.Add(new(id, entry.TerritoryId, m.RowId, x, z, entry.GilCost, name));
        }
        return TreasureTeleportPolicy.Choose(flag, candidates, travel, inventory->GetGil());
    }

    private bool TryPosition(Aetheryte crystal, Map map, out double x, out double z)
    {
        // Prefer the exact world position on the selected map floor. Some crystals
        // have no matching Level and only expose a marker on the local map.
        foreach (var reference in crystal.Level)
        {
            if (reference.RowId == 0 || !reference.IsValid) continue;
            var level = reference.Value;
            if (level.Territory.RowId != map.TerritoryType.RowId || level.Map.RowId != map.RowId ||
                !float.IsFinite(level.X) || !float.IsFinite(level.Z)) continue;
            x = level.X;
            z = level.Z;
            return true;
        }
        if (data.GetSubrowExcelSheet<MapMarker>().TryGetRow(map.MapMarkerRange, out var markers))
        {
            foreach (var marker in markers)
            {
                if (marker.DataType != 3 || marker.DataKey.RowId != crystal.RowId) continue;
                x = TreasureTeleportPolicy.World(marker.X, map.SizeFactor, map.OffsetX);
                z = TreasureTeleportPolicy.World(marker.Y, map.SizeFactor, map.OffsetY);
                return true;
            }
        }
        x = z = 0;
        return false;
    }

    public bool Send(uint id)
    {
        var telepo = Telepo.Instance();
        var actions = ActionManager.Instance();
        return id != 0 && telepo != null && actions != null && !actions->ActionQueued && actions->AnimationLock <= 0 &&
            actions->GetActionStatus(ActionType.Action, 5) == 0 && telepo->Teleport(id, 0);
    }
}
