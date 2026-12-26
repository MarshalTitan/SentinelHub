using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
using Lumina.Excel.Sheets;
using SentinelCore.UI;
using SentinelHub.Activity;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using SentinelHub.Health;
using SentinelHub.Readiness;
using static SentinelCore.UI.Obsidian;

namespace SentinelHub.UI;

internal sealed record HubOverview(uint Territory, string Zone, string? Region, string World, uint Job, string JobLabel,
    int? Condition, int? FoodSeconds, int? Free, int Capacity, string Ocean, string? Fish = null)
{
    public static readonly HubOverview Empty = new(0, "No character", null, "Waiting for login", 0, "", null, null, null, 0, "Unavailable");
    // Registration begins every two hours from midnight UTC and lasts fifteen minutes.
    public static string OceanWindow(DateTimeOffset now)
    {
        var seconds = now.ToUnixTimeSeconds() % 7200;
        return seconds < 900 ? "Boarding" : $"{(7200 - seconds + 59) / 60} min";
    }
}

public sealed partial class MainWindow
{
    private static readonly ObsidianPage[] ObsidianPages =
    [
        new((int)HubPage.Dashboard,"Dashboard",ObsidianIcon.Grid),
        new((int)HubPage.Plugins,"Plugins",ObsidianIcon.Puzzle),
        new((int)HubPage.Profiles,"Profiles",ObsidianIcon.Layers),
        new((int)HubPage.Readiness,"Readiness",ObsidianIcon.BagCheck),
        new((int)HubPage.TreasureMaps,"Treasure Maps",ObsidianIcon.Map),
        new((int)HubPage.Mounts,"Collections",ObsidianIcon.Book),
        new((int)HubPage.DeathRecaps,"Death Recaps",ObsidianIcon.Skull),
        new((int)HubPage.Diagnostics,"Diagnostics",ObsidianIcon.Pulse,true),
        new((int)HubPage.Appearance,"Appearance",ObsidianIcon.Brush),
        new(-1,"More",ObsidianIcon.More)
    ];
    private static readonly HubPage[] Extra =
        [HubPage.Planning, HubPage.Workflows, HubPage.Production, HubPage.Navigation, HubPage.Utilities, HubPage.Fashion, HubPage.PlayerInspector, HubPage.RecentActivity, HubPage.Dependencies, HubPage.About];
    private readonly Func<ActivityEntry[]> recentEntries;
    private bool obsidian, more, overview;
    private long nextDashboard, dashboardRetry;
    private readonly ObsidianSignal[] indicator = new ObsidianSignal[1];
    internal ObsidianArtwork Art { get; set; } = new(static () => default);
    internal HubOverview Dashboard { get; set; } = HubOverview.Empty;
    private HealthView? lastHealth;

    internal void SampleDashboard(ReadinessController controller, bool force)
    {
        var now = Environment.TickCount64;
        if (more || overview || (!force && now < dashboardRetry)) return;
        try
        {
            if (!Plugin.Client.IsLoggedIn || !Plugin.Player.IsLoaded || Plugin.Objects.LocalPlayer is not { } local ||
                Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
            {
                Dashboard = HubOverview.Empty;
                nextDashboard = 0;
                return;
            }
            var id = Plugin.Client.TerritoryType;
            if (!force && now < nextDashboard && Dashboard.Territory == id && Dashboard.Job == local.ClassJob.RowId) return;
            nextDashboard = now + 1000;
            var zone = Plugin.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(id);
            var world = local.CurrentWorld.Value;
            var job = local.ClassJob.Value;
            var name = job.Name.ExtractText();
            if (name.Length > 0) name = char.ToUpperInvariant(name[0]) + name[1..];
            var location = zone?.PlaceName.Value.Name.ExtractText();
            var m = controller.DashboardReadings();
            Dashboard = new(id, string.IsNullOrEmpty(location) ? $"Territory {id}" : location,
                zone?.LoadingImage.Value.FileName.ExtractText(), $"{world.Name.ExtractText()}  ·  {world.DataCenter.Value.Name.ExtractText()}",
                local.ClassJob.RowId, $"Lv. {local.Level}  {name}", m.Condition, m.FoodSeconds, m.Free, m.Capacity, HubOverview.OceanWindow(DateTimeOffset.UtcNow));
        }
        catch (Exception)
        {
            Dashboard = HubOverview.Empty;
            dashboardRetry = now + 1000;
        }
    }

    private void Navigate(int id)
    {
        draft = null;
        more = id < 0;
        overview = false;
        if (more) return;
        config.Page = (HubPage)id;
        save();
    }

    private void DrawObsidian()
    {
        shell.Motion.BeginFrame(ImGui.GetIO().DeltaTime, config.ReducedMotion || systemReducedMotion());
        var view = healthView();
        if (!ReferenceEquals(view, lastHealth))
        {
            lastHealth = view;
            var states = view.Checks.Where(x => Catalog.Find(x.Id) != null && x.State != HealthState.Missing).ToArray();
            indicator[0] = !view.Available || states.Length == 0 ? new("Health unknown", Muted) :
                states.Any(x => x.State is HealthState.Degraded or HealthState.DependencyMissing or HealthState.DependencyDisabled or HealthState.VersionMismatch)
                || view.Checks.Any(x => x.State == HealthState.Degraded)
                    ? new("Check health", Gold, "Open More / Health for details") :
                states.All(x => x.State == HealthState.Ready) ? new("All systems ready", Mint, "Reporting plugins are ready") :
                new("Partial status", Silver, "Some plugins are disabled or do not report readiness");
        }
        ObsidianWindow.Draw("Sentinel Hub", ImGuiHelpers.GlobalScale, config.Design, Opacity, config.Collapsed,
            ToggleCollapse, () => IsOpen = false, indicator[0].Label, ObsidianPages, more || Extra.Contains(config.Page) ? -1 : (int)NavigationPage,
            Navigate, indicator, DrawObsidianContent);
    }

    private void DrawObsidianContent(ObsidianCanvas c)
    {
        dashboardRequests=0;
        if (more)
        {
            c.Text("More", 6, 43, 34, c.Width - 12, bold: true);
            c.Cursor(6, 83);
            if (ImGui.Button("Ecosystem overview")) { more = false; overview = true; }
            foreach (var page in Extra)
                if (ImGui.Button(PageTitle(page))) Navigate((int)page);
            return;
        }
        if (overview || config.Page != HubPage.Dashboard)
        {
            c.Text(overview ? "Ecosystem overview" : PageTitle(config.Page), 6, 43, 34, c.Width - 12, bold: true);
            c.Cursor(2, 82);
            if (overview) DrawDashboard(); else DrawPage();
            return;
        }
        if (draft != null)
        {
            if (DrawLayoutEditor(c)) return;
        }
        else
        {
            c.Text(activityLayout?.Name??"Dashboard", 6, 43, 35, c.Width - 450, bold: true);
            if (c.Button("##Workflows", "Workflows", c.Width - 422, 21, 204, 48, ObsidianIcon.Play))
                Navigate((int)HubPage.Workflows);
            if (c.Button("##Customize", "Customize", c.Width - 206, 21, 205, 48, ObsidianIcon.Tune))
                EditDashboard();
        }
        var layout = new ObsidianDashboard(c, config.Design.Compact, true);
        var b = layout.Banner;
        var model = Dashboard;
        Art.Banner(b, config.Design, new(model.Territory), model.Region);
        float mid = b.Height / 2, gap = config.Design.Compact ? 42 : 48, textWidth = Math.Min(690, b.Width - 48);
        b.Text(model.Zone, 26, mid - gap * .84f, config.Design.Compact ? 36 : 45, textWidth, bold: true);
        b.Text(Masked?"Private session":model.World, 28, mid + 3, 23, textWidth, Silver);
        if (model.Job != 0)
        {
            Art.Job(b.At(28, mid + gap - 15, 40, 40), model.Job);
            b.Text(model.JobLabel, 91, mid + gap + 5, 24, textWidth - 70);
        }
        IReadOnlyList<string> cards = (draft ?? activityLayout) is {} selected ? selected.Cards : config.Cards!;
        var sizes = (draft ?? activityLayout)?.Sizes ?? config.CardSizes;
        int shortcutCount = (draft ?? activityLayout)?.Shortcuts.Count ?? config.Shortcuts!.Length;
        float deskHeight=draft==null && deskAttached?122:0;
        if(deskHeight>0)
        {
            float y=layout.BannerHeight+90,w=(c.Width-12)/2;
            if(c.Button("##advice","What should I do next?",0,y,w,49,ObsidianIcon.Rocket))OpenDesk("plan");
            if(c.Button("##today","Daily overview",w+12,y,w,49,ObsidianIcon.Calendar))OpenDesk("today");
            if(c.Button("##find","Search Sentinel",0,y+57,w,46,ObsidianIcon.Book))OpenDesk("search");
            if(c.Button("##feed",$"Notifications · {book.History.Count(x=>!x.Read)}",w+12,y+57,w,46,ObsidianIcon.Bell))OpenDesk("alerts");
        }
        float yCard = layout.BannerHeight + 100 + deskHeight, xCard = 0, rowHeight = 0;
        float splitWidth = (c.Width - 18) / 2;
        for (int i = 0; i < cards.Count; i++)
        {
            bool Wide(string key) => layout.Columns == 1 || sizes.GetValueOrDefault(key) is CardSize.Wide or CardSize.Large;
            bool last = i + 1 == cards.Count;
            bool wide = xCard == 0 && (last || Wide(cards[i]) || Wide(cards[i+1]));
            var h = sizes.GetValueOrDefault(cards[i]) is CardSize.Large or CardSize.Tall ? 342f :
                yCard == layout.BannerHeight + 100 + deskHeight ? 242f : 265f;
            if (cards[i] == "quick-launch") h += Math.Max(0,(shortcutCount-1)/4)*158;
            rowHeight = Math.Max(rowHeight,h);
            var box = c.At(xCard, yCard, wide ? c.Width : splitWidth, h);
            if (wide || xCard > 0) { yCard += rowHeight + 17; xCard = 0; rowHeight = 0; }
            else xCard = splitWidth + 18;
            if (!ImGui.IsRectVisible(box.Origin, box.Point(box.Width, box.Height))) continue;
            var id = cards[i];
            ImGui.PushID(id);
            try
            {
                switch (id)
                {
                    case "readiness": ReadinessCard(box, model); break;
                    case "up-next": Upcoming(box, model); break;
                    case "quick-launch": Shortcuts(box); break;
                    case "activity": ActivityCard(box); break;
                    default: DrawPin(box, DashboardItem.Get(id)); break;
                }
            }
            finally { ImGui.PopID(); }
        }
        c.At(0, 0, c.Width, yCard + rowHeight + (cards.Count == 0 ? 10 : -7)).Finish();
        if (cards.Count == 0) ImGui.TextWrapped("Use Customize to add dashboard cards.");
        if (Notice.Length > 0) ImGui.TextWrapped(Notice);
    }

    private void ReadinessCard(ObsidianCanvas b, HubOverview m)
    {
        var warning = SupplyWarning();
        b.Card("Readiness", ObsidianIcon.BagCheck, true, warning == null ? 0 : 144);
        if (warning != null)
        {
            b.Pill("Supplies", b.Width - 190, 13, 128, 36, Gold, true);
            if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(b.Point(b.Width - 190, 13), b.Point(b.Width - 62, 49)))
                ImGui.SetTooltip(warning);
        }
        if (draft == null && b.Hit("##OpenReadiness", 0, 0, b.Width, 61)) Navigate((int)HubPage.Readiness);
        var prefs = config.Readiness;
        var repair = m.Condition is { } p ? ReadinessPolicy.Repair(p, prefs.RepairWarning, prefs.RepairCritical) : ReadinessSeverity.Unavailable;
        Row(0, "Equipment", ObsidianIcon.Shield, m.Condition is { } hp ? $"{hp}%" : "—", (m.Condition ?? 0) / 100f,
            repair == ReadinessSeverity.Critical ? Danger : repair == ReadinessSeverity.Warning ? Gold : Mint);
        Row(1, "Food", ObsidianIcon.Fork, m.FoodSeconds switch { null => "—", 0 => "Missing", < 60 => $"{m.FoodSeconds}s", var t => $"{(t + 59) / 60} min" },
            (m.FoodSeconds ?? 0) / 1800f, m.FoodSeconds <= prefs.FoodMinutes * 60 ? Gold : Mint);
        Row(2, "Free slots", ObsidianIcon.Bag, m.Free is { } f ? $"{f} / {m.Capacity}" : "—", (m.Free ?? 0) / (float)Math.Max(m.Capacity, 1),
            m.Free is { } free && ReadinessPolicy.Space(free, prefs.BagWarning) != ReadinessSeverity.Ready ? Gold : Silver);

        void Row(int i, string name, ObsidianIcon icon, string value, float fraction, uint color)
        {
            float step = (b.Height - 81) / 3, mid = 72 + (i + .5f) * step;
            if (i > 0) b.Line(72, mid - step / 2, b.Width - 22, mid - step / 2, Rule, 1, .67f);
            b.Icon(icon, 41, mid, 27);
            b.Text(name, 74, mid, 22, 138);
            b.Meter(221, mid, b.Width - 330, fraction, color);
            b.Text(value, b.Width - 107, mid, 20, 85, color == Mint ? Ink : color, align: 1);
        }
    }

    private Presence Availability(string? id)
    {
        if (id == null) return Presence.Loaded;
        foreach (var row in snapshot().Plugins) if (row.Component.Id == id) return row.State;
        return Presence.Unknown;
    }

    private void Upcoming(ObsidianCanvas b, HubOverview m)
    {
        b.Card("Up next", ObsidianIcon.Calendar, true);
        var state = Availability("SentinelScheduler");
        if (draft == null && b.Hit("##Events", 0, 0, b.Width, 61, state == Presence.Loaded ? "Open Scheduler" : "View plugins"))
        {
            if (state != Presence.Loaded || !open("SentinelScheduler", false)) Navigate((int)HubPage.Plugins);
        }
        var step = (b.Height - 78) / 2;
        b.Line(22, 70 + step, b.Width - 22, 70 + step);
        var forecast = state == Presence.Loaded ? Companions?.RequestForecast(Environment.TickCount64) ?? default : default;
        var fish = forecast.Line ?? m.Fish;
        Event(0, "Big Fish", ObsidianArt.Fish, fish ?? "Unavailable", fish is not (null or "Busy"),
            forecast.Detail ?? "No read-only Big Fish forecast is available. Check your selected fish in Scheduler.");
        Event(1, "Ocean Fishing", ObsidianArt.Ship, m.Ocean, m.Ocean == "Boarding",
            "Scheduled registration every two hours UTC. Does not check maintenance or your queue.");
        void Event(int i, string title, ObsidianArt art, string value, bool highlight, string hint)
        {
            var y = 70 + (i + .5f) * step;
            Art.Tile(b.At(22, y - 34, 87, 68), config.Design, art, ObsidianIcon.Calendar);
            float pill = Math.Max(99, b.Measure(value, 20) + 26);
            b.Text(title, 130, y, 24, b.Width - 168 - pill);
            b.Pill(value, b.Width - 20 - pill, y - 18, pill, 36, highlight ? Mint : Silver);
            if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(b.Point(22, y - 34), b.Point(b.Width - 20, y + 34))) ImGui.SetTooltip(hint);
        }
    }

    private void Shortcuts(ObsidianCanvas b)
    {
        b.Card("Quick launch", ObsidianIcon.Rocket, true);
        if (draft == null && b.Hit("##OpenPlugins", 0, 0, b.Width, 61)) Navigate((int)HubPage.Plugins);
        IReadOnlyList<string> entries = (draft ?? activityLayout) is {} selected ? selected.Shortcuts : config.Shortcuts!;
        if (entries.Count == 0)
        {
            b.Text("Choose shortcuts in Customize", 28, 111, 22, b.Width - 56, Muted);
            return;
        }
        var step = (b.Width - 26) / Math.Min(entries.Count, 4);
        int rows = (entries.Count+3)/4;
        var rowHeight = (b.Height - 90) / rows;
        var height = rowHeight - 69;
        for (int i = 0; i < entries.Count; i++)
        {
            var launch = DashboardItem.Get(entries[i]);
            var state = Availability(launch.PluginId);
            var ready = state == Presence.Loaded;
            var warning = ready && launch.Id is "treasure-maps" or "SentinelTrain" or "SentinelScheduler" ? SupplyWarning() : null;
            var x = 13 + step * (i % 4);
            var top = 90 + rowHeight * (i/4);
            b.Fill(x + 12, top, step - 24, height, 0x191b1d, 11);
            b.Edge(x + 12, top, step - 24, height, 0x73777a, 11);
            b.Icon(launch.Icon, x + step / 2, top + height / 2, Math.Min(64, height * .74f), ready ? Mint : Muted);
            if (warning != null) b.Icon(ObsidianIcon.Warning, x + step - 30, top+18, 23, Gold);
            b.Text(launch.ShortTitle ?? launch.Title, x, top + rowHeight - 47, 22, step, ready ? Ink : Silver, align: .5f);
            if (!ready) b.Text(state.ToString(), x, top + rowHeight - 20, 16, step, Muted, align: .5f);
            if (draft == null && b.Hit(launch.Id, x + 10, top - 3, step - 20, height + 5,
                warning ?? (ready ? "Open " + launch.Title : state + " · View plugins")))
                OpenDashboardItem(launch);
        }
    }

    private void ActivityCard(ObsidianCanvas b)
    {
        b.Card("Recent activity", ObsidianIcon.List, true);
        if (draft == null && b.Hit("##OpenRecent", 0, 0, b.Width, 61)) Navigate((int)HubPage.RecentActivity);
        var entries = recentEntries();
        var now = DateTimeOffset.UtcNow;
        if (entries.Length == 0) b.Text("No recent events", 28, 111, 22, b.Width - 56, Muted);
        for (int i = 0; i < Math.Min(entries.Length, 3); i++)
        {
            var e = entries[i];
            var elapsed = now - e.LastAt;
            var ago = elapsed.TotalMinutes < 1 ? "now" : elapsed.TotalHours < 1 ? $"{(int)elapsed.TotalMinutes}m ago" :
                elapsed.TotalDays < 1 ? $"{(int)elapsed.TotalHours}h ago" : $"{(int)elapsed.TotalDays}d ago";
            var label = e.Code switch
            {
                ActivityCode.HuntCredited => "S rank confirmed",
                ActivityCode.HuntTagged => "S rank tagged",
                ActivityCode.ProfileApplied => "Profile applied",
                ActivityCode.DiagnosticsSaved => "Diagnostics saved",
                _ => ActivityCatalog.Message(e)
            };
            var y = 68 + (i + .5f) * (b.Height - 96) / 3;
            if (i > 0) b.Line(61, y - (b.Height - 96) / 6, b.Width - 22, y - (b.Height - 96) / 6);
            b.Dot(35, y, 7, ActivityCatalog.Severity(e.Code) switch { ActivitySeverity.Warning => Gold, ActivitySeverity.Error => Danger, _ => Mint });
            b.Text(label, 63, y, 23, b.Width - 190);
            b.Text(ago, b.Width - 120, y, 20, 99, Silver, align: 1);
        }
    }
}
