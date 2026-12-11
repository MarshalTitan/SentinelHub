using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace SentinelHub.Collections;

internal sealed class MinionController : IDisposable
{
    private readonly IDataManager data;
    private readonly IUnlockState unlocks;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly IObjectTable objects;
    private readonly ICondition conditions;
    private readonly CollectionPreferences preferences;
    private readonly MinionSources sources;
    private readonly MinionCatalog catalog;
    private IEnumerator<int>? build;
    private CollectionEntry[] combined = [];
    private MinionSourceSnapshot? applied;
    private HashSet<uint>? owned, scanning;
    private ulong character;
    private int next;
    private volatile bool dirty = true;
    private bool wasVisible, built, failed, disposed;

    public CollectionView View { get; private set; } = CollectionView.Empty;

    public MinionController(IDataManager data, IUnlockState unlocks, IClientState client, IPlayerState player,
        IObjectTable objects, ICondition conditions, CollectionPreferences preferences, string configDirectory)
    {
        this.data = data;
        this.unlocks = unlocks;
        this.client = client;
        this.player = player;
        this.objects = objects;
        this.conditions = conditions;
        this.preferences = preferences;
        sources = new(configDirectory);
        catalog = new(data);
        unlocks.Unlock += OnUnlock;
    }

    private void OnUnlock(RowRef _) => dirty = true;

    public void Invalidate()
    {
        character = 0;
        owned = scanning = null;
        dirty = true;
        View = View with { Owned = null };
    }

    public void Refresh()
    {
        dirty = true;
        failed = false;
        sources.Retry(preferences.OnlineSources);
    }

    public void Tick(bool open)
    {
        if (disposed) return;
        if (!open) { wasVisible = false; return; }
        if (!wasVisible) dirty = true;
        wasVisible = true;
        sources.Tick(preferences.OnlineSources);
        try
        {
            if (!built && !failed)
            {
                build ??= catalog.Build().GetEnumerator();
                if (!build.MoveNext())
                {
                    build.Dispose();
                    build = null;
                    built = true;
                    Combine();
                }
            }
            if (built && !ReferenceEquals(applied, sources.Snapshot)) Combine();
            var key = client.IsLoggedIn && player.IsLoaded && objects.LocalPlayer is not null
                && !conditions[ConditionFlag.BetweenAreas] && !conditions[ConditionFlag.BetweenAreas51] ? player.ContentId : 0;
            if (character != key)
            {
                character = key;
                owned = scanning = null;
                dirty = true;
            }
            if (built && key != 0 && !failed) ObserveOwnership();
            var status = failed ? "Local minion data unavailable · use Refresh to retry" :
                !built ? "Loading local minion catalogue" :
                key == 0 ? "Log in to see character ownership" :
                owned is null ? "Reading active character ownership" : "";
            if (!ReferenceEquals(View.Entries, combined) || !ReferenceEquals(View.Owned, owned)
                || View.Status != status || View.SourceStatus != sources.State)
                View = new(combined, owned, status, sources.State);
        }
        catch
        {
            build?.Dispose();
            build = null;
            owned = scanning = null;
            failed = true;
            View = new(combined, null, "Minion data unavailable · use Refresh to retry", sources.State);
        }
    }

    private void Combine()
    {
        applied = sources.Snapshot;
        var byId = applied?.Entries.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        combined = catalog.Entries.Select(entry =>
        {
            if (byId is null || !byId.TryGetValue(entry.Id, out var source)
                || !Mounts.MountAcquisitionMetadata.IdentityMatches(entry.Id, entry.EnglishName, source.Id, source.Name))
                return entry;
            return entry with
            {
                Patch = source.Patch,
                Tradeable = entry.Tradeable ?? source.Tradeable,
                ReleaseConfirmed = source.ReleaseConfirmed,
                Sources = entry.Sources.Concat(source.Sources).Distinct().ToArray(),
            };
        }).ToArray();
    }

    private void ObserveOwnership()
    {
        if (dirty && scanning is null)
        {
            dirty = false;
            scanning = [];
            next = 0;
        }
        if (scanning is null) return;
        var sheet = data.GetExcelSheet<Companion>();
        var end = Math.Min(next + 96, combined.Length);
        for (; next < end; next++)
        {
            var entry = combined[next];
            if (sheet.GetRowOrDefault(entry.Id) is { } row && unlocks.IsCompanionUnlocked(row))
                scanning.Add(entry.Id);
        }
        if (next < combined.Length) return;
        if (owned is null || !owned.SetEquals(scanning)) owned = scanning;
        scanning = null;
    }

    public void Dispose()
    {
        disposed = true;
        unlocks.Unlock -= OnUnlock;
        build?.Dispose();
        sources.Dispose();
        Invalidate();
    }
}
