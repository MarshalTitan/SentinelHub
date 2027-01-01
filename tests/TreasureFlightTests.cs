using System.Numerics;
using SentinelHub.TreasureMaps;

internal static class TreasureFlightTests
{
    private static readonly TreasureLocation Flag = TreasureTests.Location(-215125) with { RawY = 89250 };
    private static readonly Vector3 Ground = new(-215.125f, 56, 89.25f);
    private static readonly Vector3 Overhead = Ground + Vector3.UnitY * 7;
    private static readonly FlightState Ready = new(Flag.TerritoryId, Flag.MapId, Vector3.Zero,
        Loading: false, Busy: false, Ready: true, CanFly: true, Mounted: false, Airborne: false,
        Routing: false, Land: true);

    // Dispatch deliberately does not modify the actor. Every advance must use an observed change.
    private sealed class Pilot : ITreasurePilot
    {
        public FlightState State = Ready;
        public bool Available = true, Safe = true, Accept = true;
        public Vector3? Surface = Ground, Probe;
        public int Reservations, Releases, Halts;
        public readonly List<FlightAction> Actions = [];
        public readonly List<Vector3> Routes = [], Descents = [];
        public string? Check(TreasureLocation flag) => State.Blocked;
        public bool Reserve() { Reservations++; return Available; }
        public void Release() => Releases++;
        public FlightState Read() => State;
        public Vector3? Floor(Vector3 above) { Probe = above; return Surface; }
        public bool Landable(Vector3 point) => Safe && point == Surface;
        public void Request(FlightAction action) => Actions.Add(action);
        public bool Approach(Vector3 above) { Routes.Add(above); return Accept; }
        public bool Descend(Vector3 ground) { Descents.Add(ground); return Accept; }
        public void Halt() => Halts++;
        public bool Idle => Actions.Count == 0 && Routes.Count == 0 && Descents.Count == 0;
    }

    public static void Run(Action<string, Action> test, Action<bool> check)
    {
        TreasureFlight Start(Pilot pilot, bool transfer = false)
        {
            var trip = new TreasureFlight(pilot);
            check(trip.Begin(Flag, transfer, 100) == null);
            check(trip.Tick(100) == null && pilot.Idle);
            return trip;
        }
        TreasureFlight Fly(Pilot pilot)
        {
            pilot.State = Ready with { Mounted = true, Airborne = true };
            var trip = Start(pilot);
            check(trip.Tick(900) == null && pilot.Routes.SequenceEqual([Overhead]) && pilot.Actions.Count == 0);
            return trip;
        }
        void Finish(TreasureFlight trip, Pilot pilot)
        {
            // The controller releases the trip for both success and failure.
            trip.Stop(); trip.Stop();
            check(pilot.Releases == 1 && trip.Status.Length == 0);
        }

        test("Treasure flight waits for the destination and a stable mesh before mounting", () =>
        {
            var p = new Pilot { State = Ready with { Territory = 50, Map = 1 } };
            var t = Start(p, true);
            check(t.Tick(10000) == null && p.Idle && p.Probe == null);
            p.State = p.State with { Loading = true, Position = null, Territory = 0 };
            check(t.Tick(18000) == null && p.Idle);
            p.State = Ready with { Ready = false };
            check(t.Tick(19000) == null && p.Idle);
            p.State = Ready;
            check(t.Tick(20000) == null);
            p.State = Ready with { Busy = true };
            check(t.Tick(20900) == null && p.Probe == null);
            p.State = Ready;
            check(t.Tick(21000) == null && t.Tick(21799) == null && p.Idle);
            check(t.Tick(21800) == null && p.Probe == new Vector3(Ground.X, 1024, Ground.Z));
            check(p.Actions.SequenceEqual([FlightAction.Mount]));
            Finish(t, p);
        });
        test("Treasure flight confirms mount, takeoff, approach, descent and dismount in order", () =>
        {
            var p = new Pilot();
            var t = Start(p);
            check(t.Tick(900) == null && t.Tick(1200) == null && p.Actions.SequenceEqual([FlightAction.Mount]));
            p.State = Ready with { Mounted = true, Busy = true };
            check(t.Tick(1600) == null && p.Actions.Count == 1);
            p.State = p.State with { Busy = false };
            check(t.Tick(2000) == null && t.Tick(2300) == null && p.Routes.Count == 0);
            check(p.Actions.SequenceEqual([FlightAction.Mount, FlightAction.TakeOff]));
            p.State = p.State with { Airborne = true };
            check(t.Tick(2400) == null);
            p.State = p.State with { Routing = true };
            check(t.Tick(2500) == null && p.Routes.SequenceEqual([Overhead]));
            p.State = p.State with { Position = Overhead };
            check(t.Tick(4000) == null && p.Halts == 1);
            check(t.Tick(4100) == null && p.Descents.Count == 0);
            p.State = p.State with { Routing = false };
            check(t.Tick(4200) == null && p.Descents.SequenceEqual([Ground]));
            p.State = p.State with { Routing = true };
            check(t.Tick(5000) == null && p.Descents.Count == 1 && p.Actions.Count == 2);
            p.State = p.State with { Position = Ground, Airborne = false, Routing = false };
            check(t.Tick(5500) == null && p.Halts == 2);
            check(p.Actions.SequenceEqual([FlightAction.Mount, FlightAction.TakeOff, FlightAction.Dismount]));
            p.State = p.State with { Mounted = false };
            check(t.Tick(6000)?.Contains("Arrived") == true);
            Finish(t, p);
        });
        test("Treasure flight honors airborne arrival and skips travel when already at the flag", () =>
        {
            var p = new Pilot();
            var t = Fly(p);
            p.State = p.State with { Land = false, Position = Overhead };
            check(t.Tick(3000)?.Contains("Arrived") == true && p.Halts == 1 && p.Descents.Count == 0 && p.Actions.Count == 0);
            Finish(t, p);
            p = new Pilot { State = Ready with { Position = Ground } };
            t = Start(p);
            check(t.Tick(900) != null && p.Idle);
            Finish(t, p);
        });
        test("Treasure flight refuses concurrent owners, busy starts and stale origin zones", () =>
        {
            var denied = new Pilot { Available = false };
            var trip = new TreasureFlight(denied);
            check(trip.Begin(Flag, false, 100) != null);
            trip.Stop();
            check(denied.Idle && denied.Releases == 0);
            foreach (var state in new[] { Ready with { Routing = true }, Ready with { Busy = true },
                Ready with { Loading = true }, Ready with { Territory = 20 }, Ready with { Position = null } })
            {
                var p = new Pilot { State = state };
                var t = new TreasureFlight(p);
                check(t.Begin(Flag, false, 100) != null && p.Idle);
                Finish(t, p);
            }
            var active = new Pilot();
            trip = Start(active);
            check(trip.Begin(Flag, false, 200) != null && active.Reservations == 1);
            Finish(trip, active);
            check(trip.Tick(1000) != null && active.Idle);
        });
        test("Treasure flight rejects the wrong territory, floor variant, unlock or nonfinite position", () =>
        {
            var p = new Pilot { State = Ready with { Territory = 50 } };
            var t = Start(p, true);
            p.State = Ready with { Territory = 51 };
            check(t.Tick(8000) != null && p.Idle);
            Finish(t, p);
            foreach (var state in new[] { Ready with { Map = 401 }, Ready with { CanFly = false },
                Ready with { Position = new Vector3(float.NaN, 1, 1) } })
            {
                p = new Pilot { State = state };
                t = Start(p);
                check(t.Tick(900) != null && p.Probe == null && p.Idle);
                Finish(t, p);
            }
        });
        test("Treasure flight rejects missing, remote, invalid and unsafe floor projections", () =>
        {
            foreach (var p in new[] { new Pilot { Surface = null }, new Pilot { Surface = Ground + Vector3.UnitZ * 4 },
                new Pilot { Surface = new Vector3(1, float.PositiveInfinity, 1) }, new Pilot { Safe = false } })
            {
                var t = Start(p);
                check(t.Tick(900) != null && p.Idle);
                Finish(t, p);
            }
        });
        test("Treasure flight bounds teleport, mesh and mount waits without repeated action spam", () =>
        {
            var p = new Pilot { State = Ready with { Territory = 50 } };
            var t = Start(p, true);
            p.State = p.State with { Loading = true };
            check(t.Tick(60100) != null && p.Idle);
            Finish(t, p);
            p = new Pilot { State = Ready with { Ready = false } };
            t = Start(p);
            check(t.Tick(90100) != null && p.Idle);
            Finish(t, p);
            p = new Pilot();
            t = Start(p);
            check(t.Tick(900) == null && t.Tick(4399) == null && p.Actions.Count == 1);
            check(t.Tick(4400) == null && t.Tick(7900) != null && p.Actions.Count == 2 && p.Routes.Count == 0);
            Finish(t, p);
        });
        test("Treasure flight stops on activity changes, ownership loss, timeout or interrupted paths", () =>
        {
            var air = Ready with { Mounted = true, Airborne = true, Routing = true };
            foreach (var state in new[] { air with { Blocked = "Manual input" }, air with { Busy = true },
                air with { Loading = true }, air with { Ready = false }, air with { Routing = false },
                air with { Territory = 50 }, air with { Map = 401 } })
            {
                var p = new Pilot();
                var t = Fly(p);
                p.State = state;
                check(t.Tick(2000) != null && p.Routes.Count == 1 && p.Descents.Count == 0);
                Finish(t, p);
            }
            var timeout = new Pilot();
            var trip = Fly(timeout);
            timeout.State = air;
            check(trip.Tick(301000) != null && timeout.Descents.Count == 0);
            Finish(trip, timeout);
        });
        test("Treasure flight revalidates position and landability immediately before descent", () =>
        {
            foreach (var reason in new[] { "drift", "height", "terrain", "preference" })
            {
                var p = new Pilot();
                var t = Fly(p);
                p.State = p.State with { Position = Overhead };
                check(t.Tick(2000) == null);
                if (reason == "drift") p.State = p.State with { Position = Overhead + Vector3.UnitX * 2 };
                if (reason == "height") p.State = p.State with { Position = Overhead + Vector3.UnitY * 4 };
                if (reason == "terrain") p.Safe = false;
                if (reason == "preference") p.State = p.State with { Land = false };
                check(t.Tick(2100) != null && p.Descents.Count == 0 && p.Actions.Count == 0);
                Finish(t, p);
            }
        });
        test("Treasure flight never dismounts after failed descent or a landing away from the flag", () =>
        {
            foreach (var reason in new[] { "declined", "interrupted", "offset" })
            {
                var p = new Pilot();
                var t = Fly(p);
                p.State = p.State with { Position = Overhead };
                check(t.Tick(2000) == null);
                p.Accept = reason != "declined";
                var result = t.Tick(2100);
                if (reason == "offset") p.State = p.State with { Airborne = false, Position = Ground + Vector3.UnitX * 4 };
                if (reason != "declined") { check(result == null); result = t.Tick(4000); }
                check(result != null && p.Descents.Count == 1 && p.Actions.Count == 0);
                Finish(t, p);
            }
        });
    }
}
