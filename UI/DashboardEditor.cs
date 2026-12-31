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
    internal Action<string, Vector2>? CardHandleMeasured { get; set; }

    internal bool ProfilesPinned => !more && !overview && config.Page == HubPage.Dashboard
        && Appearance.Resolve(config.Theme) == Obsidian.Theme && (Array.IndexOf(config.Cards!, "profiles") >= 0 || Array.IndexOf(config.Cards!, "SentinelProfiles") >= 0);

    internal void EditDashboard() => draft = new(config);

    internal void OpenDashboardItem(DashboardItem item)
    {
        if (draft != null) return; // The preview is read-only, including plugin commands.
        if(item.Page==HubPage.Navigation)movementTab=MovementTarget(item.Id);
        if (item.Page==HubPage.Production) {OpenProduction(item.Id);return;}
        foreach(var route in ControlRoutes)
            if(item.Id==route.Key){OpenControls(route.Page);return;}
        if (item.Id == "SentinelHub") { Navigate((int)HubPage.Appearance); return; }
        if (item.PluginId is { } id)
        {
            if (Availability(id) != Presence.Loaded || !open(id, false)) Navigate((int)HubPage.Plugins);
            else Recent(id);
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
        LayoutSelector(edit);
        ImGui.TextWrapped("Preview your changes, then save to keep them. Cancel restores the previous layout.");
        DrawEditorList(edit.Cards, false);
        DrawEditorList(edit.Shortcuts, true);
        if (dragging != null && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            ImGui.SetTooltip("Move " + DashboardItem.Get(dragging).Title);
            var mouse = ImGui.GetMousePos().Y - ImGui.GetWindowPos().Y;
            var edge = ImGui.GetFrameHeight() * 2;
            if (mouse < edge || mouse > ImGui.GetWindowHeight() - edge)
                ImGui.SetScrollY(ImGui.GetScrollY() + (mouse < edge ? -1 : 1) * 420 * ImGui.GetIO().DeltaTime);
        }
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) dragging = null;
        return true;
    }

    private static readonly CardSize[] CardSizes = Enum.GetValues<CardSize>();
    private string? dragging;
    private bool draggingShortcuts;
    private static void LayoutSelector(DashboardDraft edit)
    {
        ImGui.TextColored(Color(Mint), "Active layout");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##layouts", edit.Name))
        {
            try
            {
                foreach (var name in edit.Names.ToArray())
                    if (ImGui.Selectable(name, edit.Name == name)) edit.Switch(name);
            }
            finally { ImGui.EndCombo(); }
        }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##newLayout", "Enter a name for a copy or rename", ref edit.NewName, 33);
        var next = edit.NewName.Trim();
        ImGui.BeginDisabled(next != DashboardLayout.Name(next) || edit.Names.Contains(next, StringComparer.OrdinalIgnoreCase) || edit.Saved.Count >= 64);
        if (ImGui.Button("Save as copy")) edit.Duplicate();
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Reset layout")) edit.Reset();
        if (!DashboardDraft.Presets.Contains(edit.Name))
        {
            if (ImGui.GetContentRegionAvail().X > 400) ImGui.SameLine();
            ImGui.BeginDisabled(next != DashboardLayout.Name(next) || edit.Names.Contains(next, StringComparer.OrdinalIgnoreCase));
            if (ImGui.Button("Rename")) edit.Rename();
            ImGui.EndDisabled(); ImGui.SameLine();
            if (ImGui.Button("Remove layout")) edit.Delete();
        }
        ObsidianStyle.Checkbox("Follow active workflows and PvP automatically",ref edit.Automatic);
        ImGui.TextWrapped("Drag a title to reorder. Wide spans both columns. Large also adds height.");
    }

    private void DrawEditorList(List<string> list, bool shortcuts)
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
            var actions = button * (shortcuts ? 3 : 4.75f) + gap * (shortcuts ? 2 : 3);
            var region = ImGui.GetContentRegionAvail().X;
            var inline = region >= actions + ImGui.CalcTextSize("Sentinel Workshop").X + gap * 2;
            var w = inline ? button : Math.Max(1, (region - (shortcuts ? 2 : 3)*gap) / (shortcuts ? 3 : 4.75f));
            var width = Math.Max(1,inline ? region-actions-gap : region);
            var line = ImGui.GetFrameHeight();
            for (int i = 0; i < list.Count; i++)
            {
                var item = DashboardItem.Get(list[i]);
                ImGui.PushID(item.Id);
                try
                {
                    var top = ImGui.GetCursorScreenPos();
                    ImGui.Selectable("=  " + item.Title + "##drag", dragging == item.Id && draggingShortcuts == shortcuts,
                        ImGuiSelectableFlags.None, new Vector2(width, line));
                    if (!shortcuts) CardHandleMeasured?.Invoke(item.Id, top + new Vector2(width / 2, line / 2));
                    if (ImGui.IsItemActivated() && ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    { dragging = item.Id; draggingShortcuts = shortcuts; }
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Drag to reorder " + item.Title);
                    if (inline) ImGui.SameLine();
                    if (!shortcuts)
                    {
                        var size = draft!.Sizes.GetValueOrDefault(item.Id);
                        ImGui.SetNextItemWidth(1.75f*w);
                        if (ImGui.BeginCombo("##size",size.ToString()))
                        {
                            try
                            {
                                foreach (var value in CardSizes)
                                    if (ImGui.Selectable(value.ToString(),value==size)) draft.Sizes[item.Id] = value;
                            }
                            finally { ImGui.EndCombo(); }
                        }
                        ImGui.SameLine();
                    }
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
                    if (!shortcuts && item.PluginId!=null)
                    {
                        var content=draft!.Content.GetValueOrDefault(item.Id);
                        ImGui.SetNextItemWidth(Math.Min(240,region*.55f));
                        if (ImGui.BeginCombo("Show on card",content.ToString()))
                        {
                            try
                            {
                                foreach (var choice in Enum.GetValues<CardContent>())
                                    if (ImGui.Selectable(choice.ToString(),choice==content)) draft.Content[item.Id]=choice;
                            }
                            finally { ImGui.EndCombo(); }
                        }
                    }
                    var end = top + new Vector2(region, ImGui.GetCursorScreenPos().Y-top.Y);
                    if (dragging != null && draggingShortcuts == shortcuts && ImGui.IsMouseHoveringRect(top, end))
                    {
                        var from = list.IndexOf(dragging);
                        if (from >= 0 && from != i)
                        {
                            var edge = from < i ? end.Y : top.Y;
                            ImGui.GetWindowDrawList().AddLine(new(top.X, edge),new(end.X, edge),ImGui.GetColorU32(Color(Mint)),2);
                            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left)) { DashboardDraft.Move(list,from,i); break; }
                        }
                    }
                }
                finally { ImGui.PopID(); }
            }
        }
        finally { ImGui.PopID(); }
    }

    private void DrawPin(ObsidianCanvas box, DashboardItem item)
    {
        if (item.Page==HubPage.Production) {DrawProductionPin(box,item);return;}
        if (item.PluginId is { } plugin)
        {
            DrawCompanion(box, item, plugin);
            return;
        }
        foreach(var route in ControlRoutes)
        {
            if(route.Key==item.Id && route.Page!=LookPage.Backups)
            {dashboardRequests|=MaskFor(route.Page);break;}
        }
        box.Card(item.Title, item.Icon, true);
        var now = Environment.TickCount64;
        if (!pinSummaries.TryGetValue(item.Id, out var text) || now >= text.Expires)
        {
            var (line, detail) = Summarize(item);
            pinSummaries[item.Id] = text = (now + (item.Id.StartsWith("move-",StringComparison.Ordinal)?250:1000), line, detail);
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
        foreach(var route in ControlRoutes)
            if(item.Id==route.Key)return StatusFor(route.Page);
        if (item.Id=="pvp-session")
            return (PvPActivity, $"{PvPCompleted} duties completed this login · {PvPDeaths} deaths observed");
        switch (item.Page)
        {
            case HubPage.Navigation:
                return MovementSummary(item.Id);
            case HubPage.Planning:
                return ($"{evidence.Count} current suggestions", "Daily overview, sessions and plans");
            case HubPage.Workflows:
                return ($"{Workflows?.ActiveCount??0} active or paused", "Supervise queues and stop automations");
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
                return (Appearance.Current.Name, config.Design.Artwork ? "Illustrations enabled" : "Illustrations off");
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
