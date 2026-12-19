using SentinelCore.Ipc;
using SentinelHub.Health;
using SentinelHub.Ecosystem;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace SentinelHub;

public sealed partial class Plugin
{
    private bool RevealPlugin(string id)
    {
        if (id == "SentinelHub") { settings.Page = Configuration.HubPage.Appearance; window.OpenAndExpand(); Save(); return true; }
        if (HubDirectory.Find(id) is not { } entry) return false;
        var route = Pi.GetIpcSubscriber<bool>(entry.OpenSettings);
        return route.HasFunction && route.InvokeFunc();
    }

    // Read-only adapters preserve earlier releases. No live response can supply a command.
    private unsafe string? ReadCard(string channel)
    {
        if (channel == "Sentinel.SentinelInventory.Readiness.v1") return Text(channel);
        var registration = HubDirectory.Entries.FirstOrDefault(e => e.Summary == channel);
        if (registration == null) return null;
        var id = registration.Id;
        if (id == "SentinelHub")
        {
            var snapshot = discovery.Snapshot;
            return $"{snapshot.Plugins.Count(p=>p.State==Presence.Loaded)} loaded · {snapshot.Plugins.Length} registered\nOpen Hub appearance";
        }
        if (Text(channel) is { Length: > 0 } live) return live;
        if (registration.Adapter != "Bridge") return null;
        switch (id)
        {
            case "SRankSentinel":
                var key = OwnCharacterKey();
                var status = Pi.GetIpcSubscriber<string,string>("SRankSentinel.Remote.v1.Status");
                if (key != "" && status.HasFunction && SRankStatusProjection.Parse(status.InvokeFunc(key)) is {Available:true} hunt)
                    return $"{(hunt.Recovering ? "Recovering" : hunt.Health == 0 ? "Ready" : hunt.Health == 1 ? "Paused" : "Not ready")}\n{hunt.QueueCount} hunts queued";
                break;
            case "SentinelTrain":
                var busy = Pi.GetIpcSubscriber<bool>("SentinelTrain.Workflow.IsBusy");
                if (busy.HasFunction) return busy.InvokeFunc() ? "Train active\nView current ride" : "No active ride\nOpen train controls";
                break;
            case "SentinelScheduler":
                var next = Pi.GetIpcSubscriber<int>(CompanionCards.WindowChannel);
                if (next.HasFunction) return next.InvokeFunc() switch
                {
                    -2 => "Activity reserved\nOpen schedule", 0 => "Big Fish window open\nOpen schedule",
                    > 0 and <= 100000 and var m => $"Big Fish in {m} min\nOpen schedule",
                    _ => "Forecast unavailable\nOpen schedule"
                };
                break;
            case "SentinelLeves":
                if (Client.IsLoggedIn && Player.IsLoaded && QuestManager.Instance() != null)
                {
                    var available = QuestManager.Instance()->NumLeveAllowances;
                    if (available <= 100) return $"{available} / 100 allowances\nOpen battleleves";
                }
                break;
            case "SentinelProfiles":
                var view = profiles.View;
                if (view.Availability == Profiles.ProfilesAvailability.Ready)
                    return $"{view.Profiles.Length} profiles · {(view.Applying ? "Applying" : "Ready")}\nSelected · {view.Selected}";
                break;
            case "SentinelHUD":
                var preferences = Pi.GetIpcSubscriber<int>("SentinelHUD.Quest.ProtocolVersion");
                if (preferences.HasFunction) return $"Quest integration v{preferences.InvokeFunc()}\nOpen HUD elements";
                break;
            case "ClassySentinel":
                if (window.Dashboard.Job != 0) return window.Dashboard.JobLabel+"\nOpen gearsets";
                break;
        }
        var state = discovery.Snapshot.Plugins.FirstOrDefault(p => p.Component.Id == id);
        return state is {State:Presence.Loaded} ? $"Loaded · {state.Version}\nOpen {registration.ShortTitle} settings" : null;

        string? Text(string label)
        {
            var gate = Pi.GetIpcSubscriber<string>(label);
            return gate.HasFunction ? gate.InvokeFunc() : null;
        }
    }
}
