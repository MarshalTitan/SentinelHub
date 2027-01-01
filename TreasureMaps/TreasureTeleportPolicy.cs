using SentinelCore.Navigation;

namespace SentinelHub.TreasureMaps;

internal readonly record struct TreasureDestination(uint Id, uint Territory, uint Map, double X, double Z,
    uint Fare, string Name);
internal readonly record struct TreasureQuote(uint Id, uint Fare, string Text)
{
    internal static TreasureQuote Blocked(string reason) => new(0, 0, reason);
}

internal static class TreasureTeleportPolicy
{
    // The link stores thousandths of world units. MapMarker stores map pixels.
    internal static double World(double pixel, ushort size, short offset) =>
        size == 0 ? double.NaN : (pixel - 1024) * 100 / size - offset;

    internal static TreasureQuote Choose(TreasureLocation flag, IEnumerable<TreasureDestination> destinations,
        MtrPreferences preferences, long gil)
    {
        if (!flag.Valid) return TreasureQuote.Blocked("This map flag is invalid.");
        if (preferences.UseAetherytes == false)
            return TreasureQuote.Blocked("Aetherytes are disabled in Hub travel preferences.");

        TreasureDestination best = default;
        double shortest = double.PositiveInfinity;
        foreach (var d in destinations)
        {
            if (d.Id == 0 || d.Map != flag.MapId || d.Territory != flag.TerritoryId ||
                preferences.ExcludedAetheryteIds.Contains(d.Id)) continue;
            double dx = d.X - flag.RawX / 1000d, dz = d.Z - flag.RawY / 1000d;
            double squared = dx * dx + dz * dz;
            if (!double.IsFinite(squared) || squared > shortest ||
                squared == shortest && (d.Fare > best.Fare || d.Fare == best.Fare && d.Id >= best.Id)) continue;
            best = d;
            shortest = squared;
        }
        if (best.Id == 0)
            return TreasureQuote.Blocked("No eligible attuned aetheryte found on this map. Check attunement and Hub exclusions.");
        var fare = $"{best.Name} · {best.Fare:N0} gil";
        if (preferences.MaximumCost >= 0 && best.Fare > preferences.MaximumCost)
            return TreasureQuote.Blocked(fare + " exceeds your Hub travel limit.");
        if (gil < best.Fare)
            return TreasureQuote.Blocked(fare + " exceeds your current balance.");
        if (best.Fare > 0 && gil - best.Fare < preferences.MinimumGilReserve)
            return TreasureQuote.Blocked(fare + " would use your gil reserve.");
        return new(best.Id, best.Fare, fare);
    }
}
