using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Collections;
using SentinelHub.Configuration;
using SentinelHub.DeathRecaps;
using SentinelHub.Ecosystem;
using SentinelHub.Fashion;
using SentinelHub.Mounts;
using SentinelHub.Profiles;
using SentinelHub.TreasureMaps;
using static SentinelCore.UI.Obsidian;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private readonly Func<TreasureView> mapsSummary;
    private readonly Func<DeathView> deathsSummary;
    private readonly Func<CollectionView> minionSummary;
    private readonly Func<MountCollectionView> mountSummary;
    private readonly Func<FashionView> fashionSummary;
    private readonly Dictionary<string, (long Expires, string Line, string Detail)> pinSummaries = [];
    private DashboardDraft? draft;

    internal bool ProfilesPinned => !more && !overview && config.Page == HubPage.Dashboard
        && config.Theme == Obsidian.Theme && Array.IndexOf(config.Cards!, "profiles") >= 0;

    internal void EditDashboard() => draft = new(config);

    internal void OpenDashboardItem(DashboardItem item)
    {
        if (draft != null) return; // The preview is read-only, including plugin commands.
        if (item.PluginId is { } id)
        {
            if (Availability(id) != Presence.Loaded || !open(id, false)) Navigate((int)HubPage.Plugins);
        }
        else if (item.Page is { } page) Navigate((int)page);
        else if (item.Id == "overview") { more = false; overview = true; }
    }

    // The editor uses the same scrolling content area as the dashboard, so even a full
    // list remains editable in a narrow window without a floating popup over the game.
    private bool DrawLayoutEditor(ObsidianCanvas c)
    {
        var edit = draft!;
        var third = (c.Width - 24) / 3;
        if (c.Button("##Preview", edit.Preview ? "Edit" : "Preview", 0, 20, third, 48))
        {
            edit.Preview = !edit.Preview;
            ImGui.SetScrollY(0);
        }
        if (c.Button("##Cancel", "Cancel", third + 12, 20, third, 48))
        {
            draft = null;
            return false;
        }
        if (c.Button("##SaveLayout", "Save layout", 2 * (third + 12), 20, third, 48))
        {
            edit.Apply();
            draft = null;
            save();
            return false;
        }
        if (edit.Preview) return false;
        c.Cursor(0, 83);
        if (ImGui.Button("Reset layout")) edit.Reset();
        ImGui.TextWrapped("Preview your changes, then save to keep them. Cancel restores the previous layout.");
        DrawEditorList(edit.Cards, false);
        DrawEditorList(edit.Shortcuts, true);
        return true;
    }

    private static void DrawEditorList(List<string> list, bool shortcuts)
    {
        ImGui.PushID(shortcuts ? "shortcuts" : "cards");
        try
        {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(Color(Mint), shortcuts ? $"Quick launch   {list.Count} / {DashboardItem.MaxShortcuts}" : "Dashboard cards");
            var canAdd = shortcuts ? list.Count < DashboardItem.MaxShortcuts : list.Count < DashboardItem.Items.Count(i => DashboardItem.CanPin(i.Id));
            if (canAdd)
            {
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo("##Add", shortcuts ? "Add a shortcut" : "Add a card", ImGuiComboFlags.HeightRegular))
                {
                    try
                    {
                        foreach (var item in DashboardItem.Items)
                        {
                            if (list.Contains(item.Id) || !(shortcuts ? DashboardItem.CanLaunch(item.Id) : DashboardItem.CanPin(item.Id))) continue;
                            if (ImGui.Selectable(item.Title)) list.Add(item.Id);
                        }
                    }
                    finally { ImGui.EndCombo(); }
                }
            }
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var button = ImGui.CalcTextSize("Remove").X + 2 * ImGui.GetStyle().FramePadding.X;
            var actions = button * 3 + gap * 2;
            var region = ImGui.GetContentRegionAvail().X;
            var inline = region >= actions + ImGui.CalcTextSize("Ecosystem overview").X + gap;
            var w = inline ? button : Math.Max(1, (region - 2 * gap) / 3);
            for (int i = 0; i < list.Count; i++)
            {
                var item = DashboardItem.Get(list[i]);
                ImGui.PushID(item.Id);
                try
                {
                    ImGui.AlignTextToFramePadding();
                    if (inline)
                    {
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + region - actions - gap);
                        ImGui.TextUnformatted(item.Title);
                        ImGui.PopTextWrapPos();
                        ImGui.SameLine(ImGui.GetCursorPosX() + region - actions);
                    }
                    else ImGui.TextWrapped(item.Title);
                    ImGui.BeginDisabled(i == 0);
                    var up = ImGui.Button("Up", new Vector2(w, 0));
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    ImGui.BeginDisabled(i == list.Count - 1);
                    var down = ImGui.Button("Down", new Vector2(w, 0));
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    if (ImGui.Button("Remove", new Vector2(w, 0))) { list.RemoveAt(i); break; }
                    if (up || down) { DashboardDraft.Move(list, i, i + (up ? -1 : 1)); break; }
                }
                finally { ImGui.PopID(); }
            }
        }
        finally { ImGui.PopID(); }
    }

    private void DrawPin(ObsidianCanvas box, DashboardItem item)
    {
        if (item.PluginId is { } plugin)
        {
            DrawCompanion(box, item, plugin);
            return;
        }
        box.Card(item.Title, item.Icon, true);
        var now = Environment.TickCount64;
        if (!pinSummaries.TryGetValue(item.Id, out var text) || now >= text.Expires)
        {
            var (line, detail) = Summarize(item);
            pinSummaries[item.Id] = text = (now + 1000, line, detail);
        }
        box.Icon(item.Icon, 62, (box.Height + 61) / 2, 54, Mint);
        box.Text(text.Line, 116, box.Height / 2 + 9, 25, box.Width - 140, bold: true);
        box.Text(text.Detail, 116, box.Height / 2 + 53, 21, box.Width - 140, Silver);
        if (draft == null && box.Hit("##Open", 0, 0, box.Width, box.Height, "Open " + item.Title))
            OpenDashboardItem(item);
    }

    // Read cached views only. Collection loading, party actions and IPC dispatch stay out of Draw.
    private (string Line, string Detail) Summarize(DashboardItem item)
    {
        switch (item.Page)
        {
            case HubPage.TreasureMaps:
                var maps = mapsSummary();
                return (maps.Available ? $"{maps.Entries.Length} remaining" : "Queue unavailable",
                    maps.Entries.FirstOrDefault()?.Location.Label ?? maps.Detection);
            case HubPage.Profiles:
                var profiles = profilesView();
                return profiles.Availability == ProfilesAvailability.Ready
                    ? (profiles.Selected, $"Last applied · {profiles.LastApplied}")
                    : ($"Sentinel Profiles · {profiles.Availability}", "View profile settings");
            case HubPage.DeathRecaps:
                var deaths = deathsSummary();
                return ($"{deaths.History.Length} recorded", deaths.History.FirstOrDefault()?.Duty ?? deaths.Capture);
            case HubPage.Dependencies:
                return (indicator[0].Label, "Review health checks");
            case HubPage.Plugins:
            case null:
                var view = snapshot();
                return (view.DiscoveryAvailable ? $"{view.Plugins.Count(p => p.State == Presence.Loaded)} / {view.Plugins.Length} loaded"
                    : "Inventory unavailable", item.Page == null ? "Review plugin status" : "Open plugin settings");
            case HubPage.Diagnostics:
                return ($"{faults.Snapshot().Length} recent Hub faults", "Review and export diagnostics");
            case HubPage.Appearance:
                return ("Modern 3 / Obsidian", config.Design.Artwork ? "Illustrations enabled" : "Illustrations off");
            case HubPage.PlayerInspector:
                return (config.PlayerInspectorEnabled ? "Inspector enabled" : "Inspector off", "Open player inspection");
            case HubPage.Utilities:
                return ("Open utilities", $"Latency mode · {config.LatencyMode}");
            case HubPage.Mounts:
                var mounts = mountSummary();
                if (mounts.Character.Available) return ($"{mounts.Character.Unlocks.Values.Count(x => x)} unlocked", "Browse mounts");
                break;
            case HubPage.Minions:
                if (minionSummary().Owned is { } owned) return ($"{owned.Count} owned", "Browse minions");
                break;
            case HubPage.Fashion:
                var fashion = fashionSummary();
                if (fashion.Character.Available) return ($"{fashion.Character.Unlocks.Values.Count(x => x)} unlocked", "Browse accessories");
                break;
            case HubPage.About:
                return ("Sentinel Hub", typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "View details");
        }
        return ("Open " + item.Title, "View details");
    }
}
