using SentinelCore.Ipc;

namespace SentinelHub.Ecosystem;

/// <summary>Visible-only reads, and at most one explicitly requested change per framework tick.</summary>
internal sealed class PrismBridge(Func<string, string?> exchange)
{
    internal const string Id = "SentinelPrism";
    internal NativeAppearance? State { get; private set; }
    private string? request;
    private long refreshAt;

    internal void Reset()
    {
        State = null;
        request = null;
        refreshAt = 0;
    }

    internal bool Queue(string command)
    {
        if (request != null || State?.Allows(command) != true) return false;
        request = command;
        return true;
    }

    internal void Tick(bool visible, HubSnapshot inventory, long now)
    {
        if (!visible || !inventory.DiscoveryAvailable ||
            inventory.Plugins.FirstOrDefault(p => p.Component.Id == Id)?.State != Presence.Loaded)
        {
            Reset();
            return;
        }
        if (request == null && now < refreshAt) return;
        var command = request ?? "status";
        request = null;
        refreshAt = now + 1000;
        try { State = NativeAppearance.Decode(exchange(command)); }
        catch { State = null; } // Never replay a write after an unload or an uncertain response.
    }
}
