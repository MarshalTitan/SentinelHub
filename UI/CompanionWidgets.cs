using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using static SentinelCore.UI.Obsidian;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    internal CompanionCards? Companions { get; set; }

    private void DrawCompanion(ObsidianCanvas box, DashboardItem item, string plugin)
    {
        var state = Availability(plugin);
        var loaded = state == Presence.Loaded;
        var summary = loaded ? Companions?.Request(plugin) ?? CardSummary.Unavailable
            : new CardSummary(StatusPolicy.PresenceText(state), "View plugins");
        var rewind = loaded && plugin == CompanionCards.Rewind;
        var action=loaded && Workflows!=null ? plugin switch
        {
            PrismBridge.Id => "Native appearance",
            "SentinelDuo" => "Party invites",
            "SentinelGoals" => "Sync achievements",
            _ when Workflows.Rows.ContainsKey(plugin) => "Workflows",
            _ => ""
        } : "";
        var mode=(draft??activityLayout)?.Content.GetValueOrDefault(plugin) ?? config.CardContents.GetValueOrDefault(plugin);
        if (loaded && Workflows?.Rows.TryGetValue(plugin,out var current)==true &&
            (mode==CardContent.Workflow || summary==CardSummary.Unavailable || string.IsNullOrEmpty(summary.Line)))
            summary=new(current.Task+" · "+current.Phase,current.Total>0 ? $"{current.Done}/{current.Total} · {current.Step}" : current.Step);
        if (mode==CardContent.Headline) summary=new(summary.Line,"");
        if (mode==CardContent.Availability) summary=new(StatusPolicy.PresenceText(state),
            snapshot().Plugins.FirstOrDefault(p=>p.Component.Id==plugin)?.Version??"");
        if(Masked && plugin is "SentinelDuo" or "SentinelRoster" or "SentinelRelay")summary=new("Private","Details hidden");
        var bodyBottom = box.Height - (rewind || action!="" ? 77 : 0);
        var mid = (61 + bodyBottom) / 2;
        box.Card(item.Title, item.Icon, true);
        var hasDetails = !string.IsNullOrEmpty(summary.Detail);
        var offset = hasDetails ? (bodyBottom - 61) * .22f : 0;
        var (first, second) = plugin switch
        {
            CompanionCards.Rewind => (ObsidianIcon.Bell, ObsidianIcon.Clock),
            "SentinelDuo" => (ObsidianIcon.Pulse, ObsidianIcon.Calendar),
            "SentinelGoals" => (ObsidianIcon.Target, ObsidianIcon.Target),
            "SentinelSpoils" => (ObsidianIcon.Bag, ObsidianIcon.Map),
            "SentinelFarms" => (ObsidianIcon.Target, ObsidianIcon.Star),
            "SentinelReset" => (ObsidianIcon.Calendar, ObsidianIcon.Clock),
            _ => (item.Icon, ObsidianIcon.Pulse)
        };
        if (draft==null && hasDetails && ImGui.IsWindowHovered() &&
            ImGui.IsMouseHoveringRect(box.Point(14,61),box.Point(box.Width-14,bodyBottom)))
            ImGui.SetTooltip(summary.Line+"\n"+summary.Detail);
        var ready = loaded && summary.Line != null && summary != CardSummary.Unavailable;
        box.Icon(ready ? first : ObsidianIcon.Plug, 44, mid - offset, 30, ready ? Mint : Muted);
        box.Text(summary.Line ?? "Reading summary…", 76, mid - offset, 24, box.Width - 98, bold: true);
        if (hasDetails)
        {
            var warning = ready && plugin == CompanionCards.Inventory ? SupplyWarning() : null;
            box.Line(75, mid, box.Width - 22, mid, Rule, 1, .65f);
            box.Icon(ready ? second : ObsidianIcon.Right, 44, mid + offset, 29, warning == null ? Silver : Gold);
            box.Text(summary.Detail, 76, mid + offset, 22, box.Width - 98, warning == null ? Silver : Gold);
            if (warning != null && ImGui.IsWindowHovered() &&
                ImGui.IsMouseHoveringRect(box.Point(18, mid), box.Point(box.Width - 18, bodyBottom)))
                ImGui.SetTooltip(warning);
        }
        if (draft == null && box.Hit("##Open", 0, 0, box.Width, bodyBottom))
            OpenDashboardItem(item);

        if (action!="" && draft==null && Workflows!=null)
        {
            if (box.Button("##Workflow",action,22,box.Height-63,Math.Min(272,box.Width-44),44,
                action=="Workflows"?ObsidianIcon.Play:ObsidianIcon.Right,Mint,Workflows.Feedback))
            {
                if (plugin == PrismBridge.Id) OpenNativeAppearance();
                else if (action=="Workflows") Navigate((int)HubPage.Workflows);
                else Workflows.Queue(plugin,plugin=="SentinelGoals"?"Sync":"Invite");
            }
        }
        if (!rewind) return;
        var width = Math.Min(205, box.Width - 44);
        var y = box.Height - 63;
        if (draft == null && Companions != null)
        {
            if (box.Button("##Capture", "Capture Issue", 22, y, width, 44, ObsidianIcon.Pulse, Mint,
                "Review a local timeline in Rewind. Nothing is exported here."))
                Companions.QueueCapture();
            if (Companions.CaptureStatus is { } status)
                box.Text(status, 38 + width, y + 22, 18, box.Width - width - 58, Silver);
        }
        else box.Pill("Capture Issue", 22, y, width, 44, Muted);
    }

    private string? SupplyWarning() => Availability(CompanionCards.Inventory) == Presence.Loaded
        ? Companions?.RequestSupplies() : null;

    private void DrawSupplyWarning()
    {
        if (SupplyWarning() is not { } warning) return;
        ImGui.PushStyleColor(ImGuiCol.Text, Color(Gold));
        ImGui.PushTextWrapPos(0);
        try { ImGui.TextUnformatted(warning); }
        finally { ImGui.PopTextWrapPos(); ImGui.PopStyleColor(); }
        if (ImGui.Button("Review supplies##Inventory"))
            OpenDashboardItem(DashboardItem.Get(CompanionCards.Inventory));
        ImGui.Separator();
    }
}
