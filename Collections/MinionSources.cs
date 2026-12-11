using System.Globalization;
using System.Text.Json;
using SentinelHub.Storage;

namespace SentinelHub.Collections;

public sealed record MinionSourceEntry(uint Id, string Name, string Patch, bool? Tradeable, bool ReleaseConfirmed, CollectionSource[] Sources);
public sealed record MinionSourceSnapshot(DateTimeOffset Fetched, MinionSourceEntry[] Entries);

public static class MinionSourceParser
{
    public static MinionSourceEntry[] Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 24 });
        var root = document.RootElement;
        if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array
            || results.GetArrayLength() is < 1 or > 2048)
            throw new InvalidDataException("Invalid minion catalogue response.");
        var entries = new Dictionary<uint, MinionSourceEntry>();
        foreach (var row in results.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("id", out var idElement)
                || idElement.ValueKind != JsonValueKind.Number || !idElement.TryGetUInt32(out var id) || id == 0)
                continue;
            var name = ReadText(row, "name", 160);
            var patch = ReadText(row, "patch", 12);
            if (name is null || !ValidPatch(patch)) continue;
            var sources = new List<CollectionSource>();
            if (row.TryGetProperty("sources", out var facts) && facts.ValueKind == JsonValueKind.Array)
                foreach (var fact in facts.EnumerateArray().Take(24))
                {
                    if (fact.ValueKind != JsonValueKind.Object) continue;
                    var type = ReadText(fact, "type", 64);
                    var text = ReadText(fact, "text", 500);
                    if (type is null || text is null) continue;
                    sources.Add(new(Category(type, text), text, "FFXIV Collect"));
                }
            bool? tradeable = row.TryGetProperty("tradeable", out var trade)
                && trade.ValueKind is JsonValueKind.True or JsonValueKind.False ? trade.GetBoolean() : null;
            // The provider publishes some future event rewards in advance. Only retain its public
            // aggregate as a release-evidence flag. Never store or use it as character ownership.
            var ownership = ReadText(row, "owned", 16);
            var released = ownership is not null && ownership.EndsWith('%')
                && double.TryParse(ownership.AsSpan(0, ownership.Length - 1), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var percent) && percent is > 0 and <= 100
                && !sources.Any(s => s.Category is "Unreleased" or "Unavailable" or "Unobtainable");
            if (!entries.TryAdd(id, new(id, name, patch!, tradeable, released, sources.Distinct().ToArray())))
                throw new InvalidDataException("Duplicate minion identity.");
        }
        if (entries.Count == 0) throw new InvalidDataException("Minion catalogue has no validated entries.");
        return entries.Values.ToArray();
    }

    private static string? ReadText(JsonElement row, string property, int limit)
    {
        if (!row.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var str = value.GetString()?.Trim();
        return str is { Length: > 0 } && str.Length <= limit && !str.Any(char.IsControl) ? str : null;
    }

    public static bool ValidPatch(string? patch)
    {
        if (patch is null) return false;
        var chunks = patch.Split('.');
        return chunks.Length == 2 && int.TryParse(chunks[0], out var major) && major is >= 2 and <= 20
            && chunks[1].TrimEnd('a', 'b') is { Length: > 0 and <= 2 } minor && minor.All(char.IsAsciiDigit);
    }

    private static string Category(string type, string text) => type switch
    {
        "Treasure Hunt" => "Treasure map",
        "Purchase" or "Exchange" => "Vendor",
        "Premium" when text.Contains("Online Store", StringComparison.OrdinalIgnoreCase) => "Online Store",
        "Premium" => "Promotion or premium",
        "Event" => "Seasonal or limited event",
        _ => type,
    };
}

internal sealed class MinionSources : IDisposable
{
    internal const string Endpoint = "https://ffxivcollect.com/api/minions?language=en";
    private const int ResponseLimit = 6 * 1024 * 1024;
    private readonly string path;
    private readonly CancellationTokenSource cancellation = new();
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = ResponseLimit,
    };
    private Task<(MinionSourceSnapshot? Snapshot, string State)>? work;
    private bool loaded;
    private bool attempted;
    private long retryAt;
    public MinionSourceSnapshot? Snapshot { get; private set; }
    public string State { get; private set; } = "Local game data";

    public MinionSources(string directory)
    {
        path = Path.Combine(directory, "minion-sources-v1.json");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SentinelHub/1.0 (public minion acquisition catalogue)");
    }

    public void Tick(bool online)
    {
        if (work is { IsCompletedSuccessfully: true })
        {
            var result = work.Result;
            work = null;
            loaded = true;
            Snapshot = result.Snapshot ?? Snapshot;
            State = result.State;
        }
        if (work is not null) return;
        if (!loaded)
        {
            State = "Checking local source cache";
            work = Task.Run(() =>
            {
                var cache = ReadCache();
                return (cache, cache is null ? "Local game data" : "FFXIV Collect cached sources");
            });
        }
        else if (online && !attempted && (Snapshot is null || DateTimeOffset.UtcNow - Snapshot.Fetched >= TimeSpan.FromDays(7)))
            Start();
    }

    public void Retry(bool online)
    {
        if (online && loaded && work is null && Environment.TickCount64 >= retryAt) Start();
    }

    private void Start()
    {
        attempted = true;
        retryAt = Environment.TickCount64 + 60_000;
        State = "Checking FFXIV Collect";
        work = Download(cancellation.Token);
    }

    private MinionSourceSnapshot? ReadCache()
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > ResponseLimit || (file.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            var snapshot = JsonSerializer.Deserialize<MinionSourceSnapshot>(File.ReadAllBytes(path));
            if (snapshot?.Entries is not { Length: > 0 and <= 2048 } || snapshot.Fetched > DateTimeOffset.UtcNow.AddDays(1)
                || snapshot.Entries.Any(e => e is null || e.Id == 0 || string.IsNullOrWhiteSpace(e.Name) || e.Name.Length > 160
                    || !MinionSourceParser.ValidPatch(e.Patch) || e.Sources is null || e.Sources.Length > 24
                    || e.Sources.Any(s => s is null || s.Text is null || s.Text.Length > 500 || s.Category is null || s.Category.Length > 64)))
                return null;
            return snapshot;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private async Task<(MinionSourceSnapshot?, string)> Download(CancellationToken token)
    {
        try
        {
            var json = await http.GetStringAsync(Endpoint, token).ConfigureAwait(false);
            var snapshot = new MinionSourceSnapshot(DateTimeOffset.UtcNow, MinionSourceParser.Parse(json));
            token.ThrowIfCancellationRequested();
            try { AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(snapshot)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return (snapshot, "FFXIV Collect sources loaded for this session"); }
            return (snapshot, "FFXIV Collect sources");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException
            or InvalidOperationException or InvalidDataException)
        {
            return (null, "FFXIV Collect unavailable · showing game data and any cached sources");
        }
    }

    public void Dispose()
    {
        cancellation.Cancel();
        http.Dispose();
        cancellation.Dispose();
    }
}
