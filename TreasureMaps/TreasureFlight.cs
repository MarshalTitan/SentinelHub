using System.Numerics;

namespace SentinelHub.TreasureMaps;

internal interface ITreasureFlight
{
    string? Check(TreasureLocation flag);
    string? Begin(TreasureLocation flag, bool teleport, long now);
    string? Tick(long now);
    string Status { get; }
    void Stop();
}

internal readonly record struct FlightState(uint Territory, uint Map, Vector3? Position,
    bool Loading, bool Busy, bool Ready, bool CanFly, bool Mounted, bool Airborne,
    bool Routing, bool Land, string? Blocked = null);

internal enum FlightAction { Mount, TakeOff, Dismount }

internal interface ITreasurePilot
{
    string? Check(TreasureLocation flag);
    bool Reserve();
    void Release();
    FlightState Read();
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
    private enum Stage { Transfer, Mesh, Launch, Approach, Descend, Dismount }
    private Stage stage;
    private TreasureLocation? destination;
    private uint origin;
    private Vector3 floor;
    private long since, next, readyAt;
    private int attempts;
    private bool sent;
    private FlightAction? lastAction;

    public string Status { get; private set; } = "";
    public string? Check(TreasureLocation flag) => pilot.Check(flag);

    public string? Begin(TreasureLocation flag, bool teleport, long now)
    {
        if (destination != null || !pilot.Reserve()) return "Another workflow is using navigation.";
        destination = flag;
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
            Stage.Mesh => "Waiting for the flight mesh",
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

    public string? Tick(long now)
    {
        if (destination is not { } flag) return "Treasure flight stopped.";
        var s = pilot.Read();
        if (s.Blocked != null) return s.Blocked;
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
        if (!s.CanFly) return "Flight is unavailable here. Check zone unlocks and the flight mesh.";
        if (stage == Stage.Mesh)
        {
            // A map link has no elevation. Project down onto reachable terrain,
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
