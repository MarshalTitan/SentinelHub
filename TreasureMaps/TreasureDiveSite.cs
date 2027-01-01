using System.Numerics;

namespace SentinelHub.TreasureMaps;

// Identify a site from the unrounded world coordinates. Party links have no
// rank or height and the party may have placed the pin by hand.
internal readonly record struct TreasureDiveSite(uint Territory, uint Map, Vector3 Position)
{
    internal static Vector3? Match(TreasureLocation flag, IReadOnlyList<TreasureDiveSite> sites)
    {
        if (!flag.Valid) return null;
        var pin = new Vector2(flag.RawX / 1000f, flag.RawY / 1000f);
        Vector3? match = null;
        for (int i = 0; i < sites.Count; i++)
        {
            var site = sites[i];
            var p = site.Position;
            if (site.Territory != flag.TerritoryId || site.Map != flag.MapId ||
                !float.IsFinite(p.LengthSquared()) ||
                Vector2.DistanceSquared(pin, new(p.X, p.Z)) > 6 * 6) continue;
            if (match.HasValue) return null;
            match = p;
        }
        return match;
    }
}
