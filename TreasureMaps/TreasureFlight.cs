using System.Numerics;

namespace SentinelHub.TreasureMaps;

internal interface ITreasureFlight
{
    string? Check(TreasureLocation flag);
    bool IsDive(TreasureLocation flag);
    string? Begin(TreasureLocation flag, bool teleport, long now);
    string? Tick(long now);
    string Status { get; }
    void Stop();
}

internal readonly record struct FlightState(uint Territory, uint Map, Vector3? Position,
    bool Loading, bool Busy, bool Ready, bool CanFly, bool Mounted, bool Airborne,
    bool Routing, bool Land, string? Blocked = null)
{
    internal bool Swimming { get; init; }
    internal bool Diving { get; init; }
    internal bool InWater => Swimming || Diving;
}

internal enum FlightAction { Mount, TakeOff, Dismount }

internal interface ITreasurePilot
{
    string? Check(TreasureLocation flag);
    bool Reserve();
    void Release();
    FlightState Read();
    Vector3? DiveTarget(TreasureLocation flag);
    bool Dive(Vector3 target, bool fly);
    Vector3? Floor(Vector3 above);
    bool Landable(Vector3 point);
    void Request(FlightAction action);
    bool Approach(Vector3 above);
    bool Descend(Vector3 ground);
    void Halt();
}

// A single click owns one trip. Only the controller may spend gil, and only
// before leaving the origin. No automatic replay after a failed leg or reload.
internal sealed class TreasureFlight(ITreasurePilot pilot) : ITreasureFlight
{
    private enum Stage { Transfer, Mesh, Launch, Approach, Descend, Dismount, Dive }
    private Stage stage;
    private TreasureLocation? destination;
    private uint origin;
    private Vector3 floor;
    private Vector3? portal;
    private long transitionUntil, stoppedUntil;
    private long since, next, readyAt;
    private int attempts;
    private bool sent;
    private FlightAction? lastAction;

    public string Status { get; private set; } = "";
    public string? Check(TreasureLocation flag) => pilot.Check(flag);
    public bool IsDive(TreasureLocation flag) => pilot.DiveTarget(flag).HasValue;

    public string? Begin(TreasureLocation flag, bool teleport, long now)
    {
        if (destination != null || !pilot.Reserve()) return "Another workflow is using navigation.";
        destination = flag;
        portal = pilot.DiveTarget(flag);
        transitionUntil = stoppedUntil = 0;
        var state = pilot.Read();
        if (state.Blocked != null) return state.Blocked;
        origin = state.Territory;
        if (origin == 0 || state.Busy || state.Loading || state.Position == null || state.Routing ||
            teleport != (origin != flag.TerritoryId))
            return "Travel state changed. Check your location and try again.";
        Enter(teleport ? Stage.Transfer : Stage.Mesh, now);
        return null;
    }

    public void Stop()
    {
        if (destination == null) return;
        destination = null;
        portal = null;
        Status = "";
        pilot.Release();
    }

    private void Enter(Stage value, long now)
    {
        stage = value;
        since = next = now;
        attempts = 0;
        lastAction = null;
        sent = false;
        readyAt = 0;
        Status = stage switch
        {
            Stage.Transfer => "Waiting for teleport",
            Stage.Mesh => portal.HasValue ? "Waiting for the underwater route" : "Waiting for the flight mesh",
            Stage.Dive => "Approaching the dive site",
            Stage.Launch => "Preparing for flight",
            Stage.Approach => "Flying to the flag",
            Stage.Descend => "Landing at the flag",
            _ => "Dismounting"
        };
    }

    private static float Horizontal(Vector3 a, Vector3 b) =>
        Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    private string? Ask(FlightAction action, long now, int limit, int delay)
    {
        if (lastAction != action) { lastAction = action; attempts = 0; next = now; }
        if (now < next) return null;
        if (++attempts > limit) return action switch
        {
            FlightAction.Mount => "Could not mount. Check your saved mount and current location.",
            FlightAction.TakeOff => "Could not take off. Check flight access and overhead clearance.",
            _ => "Arrived at the flag. Dismount manually."
        };
        next = now + delay;
        pilot.Request(action);
        return null;
    }

    private string? Dive(FlightState state, long now, TreasureLocation flag, Vector3 target)
    {
        if (now - since >= 300000) return "Underwater route timed out.";
        if (state.Territory != 0 && state.Territory != flag.TerritoryId)
            return "Area changed. Dive stopped.";
        // MTR owns a single continuous route through the surface transition.
        // A brief loading state must not issue a second movement command.
        if (state.Loading || state.Territory == 0 || state.Map == 0 || state.Position == null ||
            !state.Ready || state.Busy)
        {
            if (transitionUntil == 0) transitionUntil = now + 8000;
            return now < transitionUntil ? null : "Water entry interrupted. Check your position.";
        }
        transitionUntil = 0;
        if (state.Map != flag.MapId || !float.IsFinite(state.Position.Value.LengthSquared()))
            return "The underwater map or player position changed. Dive stopped.";
        if (state.Diving && Vector3.Distance(state.Position.Value, target) <= 3)
        {
            pilot.Halt();
            return "Arrived at the underwater treasure spot.";
        }
        Status = state.Diving ? "Swimming to the underwater treasure" :
            state.Swimming ? "Entering the water" : "Approaching the dive site";
        if (!sent)
        {
            if (state.Routing || !pilot.Dive(target, !state.InWater))
                return "MappingTheRealm could not start the underwater route.";
            sent = true;
        }
        else if (state.Routing) stoppedUntil = 0;
        else
        {
            // A movement task can finish just before the client reports depth.
            if (stoppedUntil == 0) stoppedUntil = now + 2500;
            if (now >= stoppedUntil)
                return "Dive stopped short of the treasure. Check diving access and the water route.";
        }
        return null;
    }

    public string? Tick(long now)
    {
        if (destination is not { } flag) return "Treasure flight stopped.";
        var s = pilot.Read();
        if (s.Blocked != null) return s.Blocked;
        if (stage == Stage.Dive && portal is { } dive) return Dive(s, now, flag, dive);
        if (s.InWater && !portal.HasValue) return "Land route interrupted by water.";
        if (stage == Stage.Transfer)
        {
            if (now - since >= 60000) return "Teleport did not finish. No flight started.";
            if (s.Loading || s.Territory == 0) return null;
            if (s.Territory == origin)
                return now - since > 20000 && !s.Busy ? "Teleport did not complete. No flight started." : null;
            if (s.Territory != flag.TerritoryId) return "Unexpected destination. No flight started.";
            Enter(Stage.Mesh, now);
        }
        if (s.Loading || s.Territory != flag.TerritoryId)
            return "Area changed. Treasure flight stopped.";
        if (stage == Stage.Mesh)
        {
            if (now - since >= 90000) return "Flight mesh unavailable. Check MappingTheRealm.";
            if (s.Position == null || s.Map == 0 || s.Busy || !s.Ready) { readyAt = 0; return null; }
            // Allow the actor, current map and native flight flags to settle after a load.
            if (readyAt == 0) readyAt = now + 800;
            if (now < readyAt) return null;
        }
        if (s.Map != flag.MapId) return "The flag is on a different map. Flight stopped.";
        if (s.Position is not { } p || !float.IsFinite(p.LengthSquared()) || !s.Ready)
            return "Position or navigation mesh unavailable. Flight stopped.";
        if (portal is { } swim && s.InWater)
        {
            Enter(Stage.Dive, now);
            return Dive(s, now, flag, swim);
        }
        if (!s.CanFly) return "Flight is unavailable here. Check zone unlocks and the flight mesh.";
        if (stage == Stage.Mesh && portal.HasValue) Enter(Stage.Launch, now);
        if (stage == Stage.Mesh)
        {
            // An ordinary map link has no elevation. Project down onto reachable terrain,
            // keeping the flag's original signed world coordinates.
            var probe = new Vector3(flag.RawX / 1000f, 1024f, flag.RawY / 1000f);
            if (pilot.Floor(probe) is not { } point || !float.IsFinite(point.LengthSquared()) ||
                Horizontal(probe, point) > 3 || !pilot.Landable(point))
                return "No safe landing point near this flag. Flight stopped.";
            floor = point;
            if (!s.Airborne && Vector3.Distance(p, floor) <= 3) return "Already at the treasure flag.";
            Enter(Stage.Launch, now);
        }
        if (stage == Stage.Launch)
        {
            if (now - since > 20000) return "Could not mount or take off. Flight stopped.";
            if (s.Busy) return null;
            if (!s.Mounted)
            {
                Status = "Mounting";
                return Ask(FlightAction.Mount, now, 2, 3500);
            }
            if (!s.Airborne)
            {
                Status = "Taking off";
                return Ask(FlightAction.TakeOff, now, 10, 450);
            }
            if (portal is { } underwater)
            {
                Enter(Stage.Dive, now);
                return Dive(s, now, flag, underwater);
            }
            Enter(Stage.Approach, now);
        }
        if (stage == Stage.Approach)
        {
            if (now - since > 300000) return "Treasure flight timed out.";
            if (s.Busy) return "Activity interrupted treasure flight.";
            if (!s.Airborne || (Horizontal(p, floor) <= 1.5f && p.Y >= floor.Y - .4f && p.Y <= floor.Y + 10))
            {
                pilot.Halt();
                if (!s.Land && s.Airborne) return "Arrived above the flag. Land and dismount is off.";
                Enter(s.Airborne ? Stage.Descend : Stage.Dismount, now);
                return null;
            }
            if (!sent)
            {
                if (!pilot.Approach(floor + Vector3.UnitY * 7)) return "MappingTheRealm declined the flight.";
                sent = true;
            }
            else if (!s.Routing) return "Flight ended short of the flag. Check the route.";
            return null;
        }
        if (stage == Stage.Descend)
        {
            if (now - since > 15000) return "Could not confirm landing at the flag.";
            if (s.Airborne)
            {
                if (!s.Land || Horizontal(p, floor) > 1.6f || p.Y > floor.Y + 10 || p.Y < floor.Y - .4f)
                    return "Landing cancelled. Check your position above the flag.";
                if (sent) return !s.Routing && now - next > 1500 ? "Touchdown unconfirmed. Land manually." : null;
                if (s.Routing || s.Busy) return null;
                if (!pilot.Landable(floor) || !pilot.Descend(floor)) return "No safe descent. Land manually.";
                next = now;
                sent = true;
                return null;
            }
            pilot.Halt();
            Enter(Stage.Dismount, now);
        }
        if (s.Airborne || Vector3.Distance(p, floor) > 3) return "Landing outside the flag area. Flight stopped.";
        if (!s.Mounted || !s.Land) return "Arrived at the treasure flag.";
        if (now - since >= 9000) return "Arrived at the flag. Dismount manually.";
        if (s.Routing || s.Busy) return null;
        return Ask(FlightAction.Dismount, now, 2, 1800);
    }
}
