using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using SentinelCore;
using SentinelCore.Navigation;
using ActionManager = FFXIVClientStructs.FFXIV.Client.Game.ActionManager;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;
using UIState = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;
using PlayerState = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;
using static Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace SentinelHub.TreasureMaps;

// Framework thread only. The Hub owns this single MTR client and also ticks it
// while a caller-scoped StopAsync is draining after a trip has been cancelled.
internal sealed unsafe class TreasureFlightPilot(MtrNavigation nav, Func<MtrPreferences?> preferences,
    Func<bool> manual) : ITreasurePilot, IDisposable
{
    private readonly SentinelActivityLease activity = new("SentinelHub");
    private readonly TreasureGameData locations = new(Plugin.Data);
    private bool reserved, cancelled;
    private const uint DiveUnlockLink = 340;
    private static readonly ConditionFlag[] Blockers =
    [
        InCombat, BoundByDuty, BoundByDuty56, BoundByDuty95, LoggingOut, Unconscious, RidingPillion,
        UsingChocoboTaxi, WatchingCutscene, WatchingCutscene78, OccupiedInCutSceneEvent, Gathering,
        Crafting, ExecutingCraftingAction, ExecutingGatheringAction, Fishing, OccupiedSummoningBell,
        Stealthed, CarryingObject, Transformed
    ];

    private static readonly ConditionFlag[] BusyStates =
    [
        Casting, Casting87, Mounting, Mounting71, MountOrOrnamentTransition, BeingMoved, Occupied,
        OccupiedInEvent, OccupiedInQuestEvent
    ];

    private string? Restriction()
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !Plugin.Client.IsLoggedIn ||
            Plugin.Client.IsPvP || Plugin.Client.IsGPosing || Plugin.Condition.Any(Blockers))
            return "Treasure flight unavailable during this activity.";
        if (manual()) return "Manual movement detected. Treasure flight stopped.";
        if (preferences() is not { } p) return "Character travel preferences unavailable.";
        if (p.UseFlight == false || p.UseMount == false) return "Allow mounts and flight in Hub travel preferences.";
        return null;
    }

    public string? Check(TreasureLocation flag)
    {
        if (Restriction() is { } reason) return reason;
        if (Plugin.Condition[BetweenAreas] || Plugin.Condition[BetweenAreas51] || Plugin.Condition.Any(BusyStates) ||
            Plugin.Objects.LocalPlayer is not { IsDead: false, IsCasting: false })
            return "Finish the current activity before travelling.";
        var wet = Plugin.Condition[Swimming] || Plugin.Condition[Diving];
        var underwater = DiveTarget(flag) != null;
        if (underwater)
        {
            var ui = UIState.Instance();
            if (!Plugin.Condition[Diving] && (ui == null || !ui->IsUnlockLinkUnlockedOrQuestCompleted(DiveUnlockLink)))
                return "This Thief's Map requires diving. Unlock diving before travelling.";
        }
        else if (wet) return "Leave the water before starting a land route.";
        if (preferences() is { UseMountRoulette: false, MountId: null or 0 } &&
            (Plugin.Client.TerritoryType != flag.TerritoryId || !wet && !Plugin.Condition[Mounted]))
            return "Select a mount or allow Mount Roulette in Hub travel preferences.";
        if (SentinelActivityLease.CurrentOwner.Length > 0 || MtrLease.Owner.Length > 0)
            return "Stop the active Sentinel workflow before flying.";
        nav.Refresh();
        if (!nav.Compatible) return "Flight requires MappingTheRealm 2 with compatible navigation services.";
        if (nav.Busy) return "Navigation is busy. Finish the current route first.";
        if (Plugin.Client.TerritoryType == flag.TerritoryId && Plugin.Client.MapId != flag.MapId)
            return "This flag is on another map in the same territory.";
        return null;
    }

    public bool Reserve()
    {
        if (reserved || nav.Busy || !nav.Compatible || !activity.TryAcquire()) return false;
        try
        {
            nav.Reset();
            cancelled = false;
            nav.OnControl = command => { if (command is "stop" or "pause" or "cancel") cancelled = true; };
            return reserved = nav.Reserve("Treasure Maps");
        }
        finally
        {
            if (!reserved)
            {
                nav.OnControl = null;
                nav.Release();
                activity.Release();
            }
        }
    }

    public void Release()
    {
        if (!reserved) return;
        reserved = false;
        nav.OnControl = null;
        try { nav.Stop(); }
        finally
        {
            nav.Release();
            activity.Release();
        }
    }

    public void Dispose()
    {
        try { Release(); }
        finally { activity.Dispose(); }
    }

    public FlightState Read()
    {
        nav.Tick();
        var c = Plugin.Condition;
        var zone = Plugin.Client.TerritoryType;
        var loading = c[BetweenAreas] || c[BetweenAreas51] || zone == 0;
        FlightState Block(string reason) => default(FlightState) with { Blocked = reason };
        // Blocked also covers our own asynchronous Stop between approach and
        // descent. Keep the reservation and let Routing hold the next leg.
        if (cancelled || !reserved || !activity.IsHeld || nav.Paused || (nav.Blocked && !nav.Owns))
            return Block("Treasure flight stopped.");
        if (loading)
            return default(FlightState) with { Loading = true, Territory = zone };
        if (Restriction() is { } reason) return Block(reason);
        if (!nav.Compatible) return Block("MappingTheRealm disconnected. Flight stopped.");
        var actor = Plugin.Objects.LocalPlayer;
        if (actor is { IsDead: true }) return Block("Treasure flight interrupted.");
        var state = PlayerState.Instance();
        bool busy = actor == null || actor.IsCasting || c.Any(BusyStates);
        return new(zone, Plugin.Client.MapId, actor?.Position, false, busy, nav.IsReady,
            nav.CanFly && state != null && state->CanFly, c[Mounted], c[InFlight], nav.Busy,
            preferences()?.LandAndDismount != false) { Swimming = c[Swimming], Diving = c[Diving] };
    }

    public Vector3? DiveTarget(TreasureLocation flag) => locations.DiveTarget(flag);

    // MoveTo keeps MTR's water entry and dive waypoints. Passing a list of
    // positions to MoveAlongPath would lose those transitions. Aim just above
    // the portal to keep the endpoint in open water, never below the seabed.
    public bool Dive(Vector3 target, bool fly) => nav.MoveClose(target + Vector3.UnitY, fly, 1.25f);
    public Vector3? Floor(Vector3 above) => nav.Floor(above, false, 3);
    public bool Landable(Vector3 point) => nav.Landable(point) == true;
    public void Halt() => nav.Stop();
    public bool Approach(Vector3 above) => nav.MoveClose(above, true, 1);
    public bool Descend(Vector3 ground) => nav.Follow([ground - Vector3.UnitY * 1.2f], true);

    public void Request(FlightAction action)
    {
        var c = Plugin.Condition;
        if (!reserved || cancelled || !activity.IsHeld || nav.Busy || nav.Blocked ||
            Restriction() != null || preferences() is not { } p || c[InFlight] || c[Swimming] || c[Diving] ||
            c[BetweenAreas] || c[BetweenAreas51] || c.Any(BusyStates) ||
            (action == FlightAction.Mount ? c[Mounted] : !c[Mounted])) return;
        var manager = ActionManager.Instance();
        if (manager == null || manager->ActionQueued || manager->AnimationLock > 0) return;
        var type = ActionType.GeneralAction;
        uint id = action == FlightAction.Dismount ? 23u : 2u;
        if (action == FlightAction.Mount)
        {
            if (p.UseMountRoulette != true && p.MountId is uint mount && mount != 0)
            {
                type = ActionType.Mount;
                id = mount;
            }
            else if (p.UseMountRoulette != false) id = 9;
            else return;
        }
        if (manager->GetActionStatus(type, id) == 0) manager->UseAction(type, id);
    }
}
