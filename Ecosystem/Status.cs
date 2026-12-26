namespace SentinelHub.Ecosystem;
public enum Presence { Unknown, Missing, Disabled, Loaded, Degraded }
public enum Response { Unknown, Responding, Ready, NotReady, Unavailable, Incompatible, Loading, Building, Ground, Flight, Busy, Failed }
public sealed record InstalledPlugin(string Id, bool Loaded, string? Version, bool Restricted = false, bool IsDev = false);
public sealed record PluginStatus(Component Component, Presence State, string Version, bool IsDev = false);
public sealed record DependencyStatus(Dependency Dependency, Presence State, string Version, Response Response);
public sealed record HubSnapshot(DateTimeOffset CapturedAt, bool DiscoveryAvailable, PluginStatus[] Plugins, DependencyStatus[] Dependencies)
{
    public static HubSnapshot Unknown => StatusPolicy.Build([], false, _ => Response.Unknown);
}
public static class StatusPolicy
{
    // The live installed copy owns its inventory row even when a development copy is loaded first.
    public static InstalledPlugin? SelectPlugin(IEnumerable<InstalledPlugin> installed, string id) =>
        installed.Where(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.IsDev).FirstOrDefault();
    public static Presence PresenceOf(InstalledPlugin? plugin, bool available) =>
        !available ? Presence.Unknown : plugin is null ? Presence.Missing :
        plugin.Restricted ? Presence.Degraded : plugin.Loaded ? Presence.Loaded : Presence.Disabled;
    public static HubSnapshot Build(IEnumerable<InstalledPlugin> installed, bool available, Func<Dependency, Response> probe)
    {
        var all = installed.ToArray();
        InstalledPlugin? Find(IEnumerable<string> ids) =>
            all.FirstOrDefault(p => ids.Contains(p.Id, StringComparer.OrdinalIgnoreCase));
        var plugins = Catalog.Components.Select(c =>
        {
            var p = SelectPlugin(all, c.Id);
            return new PluginStatus(c, PresenceOf(p, available), NumericVersion(p?.Version), p?.IsDev == true);
        }).ToArray();
        var deps = Catalog.Dependencies.Select(d =>
        {
            var p = Find(d.Aliases);
            var presence = PresenceOf(p, available);
            var response = presence == Presence.Loaded && d.Probe is not null ? probe(d) : Response.Unknown;
            return new DependencyStatus(d, presence, NumericVersion(p?.Version), response);
        }).ToArray();
        return new(DateTimeOffset.UtcNow, available, plugins, deps);
    }
    public static string NumericVersion(string? input) =>
        input is { Length: <= 40 } && System.Version.TryParse(input, out var version) ? version.ToString() : "Unknown";
    public static bool CanOpen(Component? component, IEnumerable<InstalledPlugin> current, bool available) =>
        available && component is not null && SelectPlugin(current, component.Id) is { Loaded: true, Restricted: false };
    public static IEnumerable<string> IntegrationDetails(HubSnapshot current, string id, string? navigationStatus=null)
        => IntegrationRows(current,id).Select(row => row.Id=="MappingTheRealm" && navigationStatus!=null
            ? $"MappingTheRealm · {navigationStatus}" : row.Text);

    public static IEnumerable<(string Id,string Text)> IntegrationRows(HubSnapshot current, string id)
    {
        var row = SentinelCore.Ipc.HubDirectory.Find(id);
        if (row == null) yield break;
        var ids = row.Integrations.Concat(Catalog.Dependencies.Where(d => d.Uses.Split(", ").Contains(row.Name))
            .Select(d => d.Id)).Distinct(StringComparer.Ordinal);
        foreach (var key in ids)
        {
            var plugin = current.Plugins.FirstOrDefault(x => x.Component.Id == key);
            if (plugin != null) yield return (key,$"{plugin.Component.Name} · {PresenceText(plugin.State)}");
            else if (current.Dependencies.FirstOrDefault(x => x.Dependency.Id == key) is { } d)
                yield return (key,$"{d.Dependency.Name} · {DependencyText(d)}");
            else yield return (key,$"{key} · Unknown");
        }
    }

    // Provider state and workflow state are independent. A first mesh build is not an incident.
    public static Response NavigationState(bool compatible, int api, bool ready, bool flight, bool busy,
        bool loading, bool building, bool failed)
    {
        if (loading) return Response.Loading;
        if (api<=0) return Response.Unavailable;
        if (!compatible) return Response.Incompatible;
        if (building) return Response.Building;
        if (failed) return Response.Failed;
        if (busy) return Response.Busy;
        if (!ready) return Response.NotReady;
        return flight ? Response.Flight : Response.Ground;
    }

    public static string DependencyText(DependencyStatus status) => status.State != Presence.Loaded ? PresenceText(status.State) : status.Response switch
    {
        Response.Ready => "Ready (mesh available)",
        Response.Incompatible => "Incompatible release or IPC version",
        Response.Loading => "Loading",
        Response.Building => "Building navigation mesh",
        Response.Ground => "Ground navigation ready",
        Response.Flight => "Ground and flight navigation ready",
        Response.Busy => "Busy",
        Response.Failed => "Navigation failed",
        Response.NotReady => "Responding / mesh not ready",
        Response.Responding => "Responding",
        Response.Unavailable => "Loaded / status unavailable",
        _ => "Loaded / readiness unknown",
    };
    public static string PresenceText(Presence state) => state switch
    {
        Presence.Missing => "Not installed", Presence.Disabled => "Installed / not loaded",
        Presence.Loaded => "Loaded / readiness unknown", Presence.Degraded => "Degraded / installer restriction", _ => "Unknown",
    };
}
