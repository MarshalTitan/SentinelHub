namespace SentinelHub.Collections;

public enum CollectionFilter { All, Owned, Missing, Favourites }
public enum CollectionSort { Name, Expansion, Source, Ownership, Favourites }
public enum MarketFilter { Any, Tradeable, Untradeable }

public sealed class CollectionPreferences
{
    public HashSet<uint> Favourites { get; set; } = [];
    public bool OnlineSources { get; set; } = true;
    public CollectionFilter Filter { get; set; }
    public CollectionSort Sort { get; set; }
    public MarketFilter Market { get; set; }

    public void Normalize()
    {
        Favourites ??= [];
        Favourites.Remove(0);
        if (!Enum.IsDefined(Filter)) Filter = CollectionFilter.All;
        if (!Enum.IsDefined(Sort)) Sort = CollectionSort.Name;
        if (!Enum.IsDefined(Market)) Market = MarketFilter.Any;
    }
}

public sealed record CollectionSource(string Category, string Text, string Origin);
public sealed record CollectionEntry(uint Id, string Name, string EnglishName, uint Icon, bool? Tradeable,
    string? Patch, bool ReleaseConfirmed, CollectionSource[] Sources);
public sealed record CollectionView(CollectionEntry[] Entries, IReadOnlySet<uint>? Owned, string Status, string SourceStatus)
{
    public static readonly CollectionView Empty = new([], null, "Loading local collection data", "");
}

public static class CollectionQuery
{
    public static string Expansion(string? patch)
    {
        if (patch is null || !int.TryParse(patch.Split('.')[0], out var major)) return "Unknown";
        return major switch
        {
            2 => "A Realm Reborn", 3 => "Heavensward", 4 => "Stormblood", 5 => "Shadowbringers",
            6 => "Endwalker", 7 => "Dawntrail", _ => $"Expansion {major - 2}",
        };
    }

    public static CollectionEntry[] Select(CollectionView view, CollectionPreferences settings, string query,
        string? expansion, string? category)
    {
        query = query.Trim();
        var owned = view.Owned;
        var entries = view.Entries.Where(e =>
            (settings.Filter switch
            {
                CollectionFilter.Owned => owned?.Contains(e.Id) == true,
                CollectionFilter.Missing => owned is not null && e.ReleaseConfirmed && !owned.Contains(e.Id),
                CollectionFilter.Favourites => settings.Favourites.Contains(e.Id),
                _ => true,
            })
            && (settings.Market == MarketFilter.Any || e.Tradeable == (settings.Market == MarketFilter.Tradeable))
            && (expansion is null || Expansion(e.Patch) == expansion)
            && (category is null || e.Sources.Any(s => s.Category == category))
            && (query.Length == 0 || e.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || e.Sources.Any(s => s.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || s.Category.Contains(query, StringComparison.OrdinalIgnoreCase))));

        var ordered = settings.Sort switch
        {
            CollectionSort.Expansion => entries.OrderBy(e => PatchMajor(e.Patch)),
            CollectionSort.Source => entries.OrderBy(e => e.Sources.FirstOrDefault()?.Category ?? "Unknown", StringComparer.CurrentCultureIgnoreCase),
            CollectionSort.Ownership => entries.OrderByDescending(e => owned?.Contains(e.Id) == true),
            CollectionSort.Favourites => entries.OrderByDescending(e => settings.Favourites.Contains(e.Id)),
            _ => entries.OrderBy(e => 0),
        };
        return ordered.ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Id).ToArray();
    }

    private static int PatchMajor(string? patch) =>
        int.TryParse(patch?.Split('.')[0], out var major) ? major : int.MaxValue;

    public static (int? Collected, int ConfirmedTotal, int? Remaining) Progress(CollectionView view)
    {
        var total = 0;
        var collected = 0;
        foreach (var entry in view.Entries)
        {
            var owned = view.Owned?.Contains(entry.Id) == true;
            if (owned) collected++;
            if (owned || entry.ReleaseConfirmed) total++;
        }
        return view.Owned is null ? (null, total, null) : (collected, total, total - collected);
    }
}
