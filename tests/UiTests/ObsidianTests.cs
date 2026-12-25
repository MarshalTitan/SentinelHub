using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.UI;
using SentinelHub.Health;
using SentinelHub.Ecosystem;
using SentinelHub.Configuration;
using SentinelHub.Activity;

internal static partial class ObsidianTests
{
    private static void NoAction() => throw new InvalidOperationException("Unexpected dispatch from presentation");

    internal static MainWindow Example(HubSettings config)
    {
        var all = StatusPolicy.Build(Catalog.Components.Select(p => new InstalledPlugin(p.Id, true, "1.0")), true, _ => Response.Ready);
        var health = new HealthView(DateTimeOffset.UtcNow, true,
            [new("SentinelHub", HealthState.Ready, "1.0", "1.0", false, "")], null, "");
        var now = DateTimeOffset.UtcNow;
        ActivityEntry Entry(int minutes, string id, ActivityCode code) => new(now.AddMinutes(-minutes), now.AddMinutes(-minutes), id, code, 1);
        ActivityEntry[] entries = [Entry(2,"SRankSentinel",ActivityCode.HuntCredited),Entry(8,"SentinelHub",ActivityCode.DiagnosticsSaved),
            Entry(12,"SentinelProfiles",ActivityCode.ProfileApplied)];
        return new MainWindow(config, () => all, new(), NoAction, NoAction, (_, _) => throw new Exception("launch"), NoAction,
            () => true, healthView: () => health, activityEntries: () => entries)
        {
            Dashboard = new(130, "Ul'dah", null, "Balmung  ·  Crystal", 31, "Lv. 100  Machinist", 94, 360, 24, 140, "46 min", "18 min"),
            Art = new(static () => new(42UL, 1536, 1024))
        };
    }

    internal static Action Capture(bool fallback)
    {
        var settings = new HubSettings { Theme = Obsidian.Theme };
        settings.Design.Artwork = !fallback;
        settings.Readiness.FoodMinutes = 10;
        return CaptureWindow(Example(settings));
    }

    private static Action CaptureWindow(MainWindow w)
    {
        return () =>
        {
            w.PreDraw();
            ImGui.SetNextWindowPos(new(15, 23), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new(1506, 974), ImGuiCond.Always);
            ImGui.Begin(MainWindow.WindowId, w.Flags);
            try { w.Draw(); } finally { ImGui.End(); w.PostDraw(); }
        };
    }

    private static void AppearanceCases()
    {
        var context = ImGui.GetCurrentContext();
        var io = ImGui.GetIO();
        float oldScale = io.FontGlobalScale;
        var original = Appearance.Current;
        int frames = 0;
        try
        {
            foreach (var theme in ThemeSpec.BuiltIns)
            {
                string before = theme.Export();
                using var parent = Appearance.Preview(theme);
                foreach (var scale in new[] { 1f, 2f })
                foreach (var width in new[] { 310f, 900f })
                for (int section = 0; section < 5; section++)
                {
                    var panel = new ThemeManagerPanel(section);
                    io.FontGlobalScale = scale;
                    for (int i = 0; i < 3; i++)
                    {
                        ImGui.NewFrame();
                        ImGui.SetNextWindowPos(new Vector2(32, 32), ImGuiCond.Always);
                        ImGui.SetNextWindowSize(new Vector2(width, 740) * scale, ImGuiCond.Always);
                        ImGui.Begin("Appearance##HubThemeTest");
                        try
                        {
                            var root = context.CurrentWindow;
                            int styles = context.StyleVarStack.Size, colours = context.ColorStack.Size, fonts = context.FontStack.Size;
                            panel.Draw(2);
                            if (styles != context.StyleVarStack.Size || colours != context.ColorStack.Size ||
                                fonts != context.FontStack.Size || Appearance.Current != theme ||
                                i == 2 && (root.ScrollbarX || root.ContentSize.X > root.Size.X + 1))
                                throw new Exception($"Appearance scope or layout mismatch in {theme.Name} section {section} at {width} × {scale}");
                        }
                        finally { ImGui.End(); }
                        ImGui.Render();
                        frames++;
                    }
                }
                if (theme.Export() != before) throw new Exception("A theme preview mutated its source.");
            }
        }
        finally { io.FontGlobalScale = oldScale; }
        if (Appearance.Current != original) throw new Exception("Theme preview leaked across windows.");
        Console.WriteLine($"PASS {frames} Hub Theme Manager preview frames, all built-ins, five sections, narrow and wide windows");
    }

    internal static void Run()
    {
        void Require(bool condition) { if (!condition) throw new Exception("Dashboard regression"); }
        CompanionRegression();
        AppearanceCases();
        var start = DateTimeOffset.FromUnixTimeSeconds(0);
        Require(HubOverview.OceanWindow(start) == "Boarding" && HubOverview.OceanWindow(start.AddMinutes(15)) == "105 min"
            && HubOverview.OceanWindow(start.AddSeconds(7199)) == "1 min");
        var config = new HubSettings
        {
            Theme = Obsidian.Theme,
            WidgetOrder = [HubWidget.Launch, HubWidget.Launch],
            HiddenWidgets = [HubWidget.Activity]
        };
        config.RepairLayout();
        config = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(config))!;
        config.Normalize();
        Require(config.Theme == 2 && config.WidgetOrder.Length == 4 && config.WidgetOrder[0] == HubWidget.Launch && config.HiddenWidgets.Contains(HubWidget.Activity));
        config.RepairLayout();
        Require(config.Cards!.SequenceEqual(["quick-launch", "readiness", "up-next"]));
        var edit = new DashboardDraft(config);
        edit.Cards.AddRange(["treasure-maps", "profiles", "death-recaps", "treasure-maps", "unknown", null!]);
        DashboardDraft.Move(edit.Cards, 3, 0);
        DashboardDraft.Move(edit.Cards, 4, 1);
        edit.Shortcuts.Clear();
        edit.Shortcuts.AddRange(["SentinelRelay", "profiles", "SentinelRelay", "not-a-plugin"]);
        Require(config.Cards!.Length == 3); // Preview must not touch saved preferences.
        edit.Apply();
        config.Design.TextScale = 1.15f;
        config = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(config))!;
        config.RepairLayout();
        Require(config.Design.TextScale == 1.15f);
        Require(config.Cards!.SequenceEqual(["treasure-maps", "profiles", "quick-launch", "readiness", "up-next", "death-recaps"]));
        Require(config.Shortcuts!.SequenceEqual(["SentinelRelay", "profiles"]));
        Require(DashboardItem.CanPin("navigation") && DashboardItem.CanLaunch("navigation") && DashboardItem.Get("navigation").Page == HubPage.Navigation);
        Require(Enum.GetValues<HubPage>().All(page => page == HubPage.Dashboard || DashboardItem.Items.Any(i => i.Page == page)));
        Require(Catalog.Components.All(plugin => plugin.Id == "SentinelHub" || DashboardItem.CanLaunch(plugin.Id)));
        int saves = 0;
        using (var home = new MainWindow(config, () => HubSnapshot.Unknown, new(), () => saves++, NoAction,
            (_, _) => throw new Exception("Unexpected plugin command from dashboard"), NoAction, () => true))
        {
            foreach (var id in config.Cards!.Take(2))
            {
                config.Page = HubPage.Dashboard;
                home.OpenDashboardItem(DashboardItem.Get(id));
                Require(config.Page == (id == "treasure-maps" ? HubPage.TreasureMaps : HubPage.Profiles));
            }
        }
        Require(saves == 2);
        config.Page = HubPage.Dashboard;
        using var w = Example(config);
        foreach (var scale in new[] { 1, 1.5f, 2 })
            foreach (var size in new[] { new Vector2(1084, 702), new Vector2(480, 500), new Vector2(1506, 974) })
                foreach (var art in new[] { true, false })
                {
                    config.Design.Artwork = art;
                    config.Design.Compact = !art;
                    config.WindowOpacity = art ? 1 : .3f;
                    var io = ImGui.GetIO();
                    io.FontGlobalScale = scale;
                    for (int i = 0; i < 4; i++)
                    {
                        ImGui.NewFrame();
                        w.PreDraw();
                        ImGui.SetNextWindowSize(size * scale, ImGuiCond.Always);
                        ImGui.Begin(MainWindow.WindowId, w.Flags);
                        w.Draw();
                        ImGui.End();
                        w.PostDraw();
                        ImGui.Render();
                        Require(ImGui.GetDrawData().TotalVtxCount > 0 && !ObsidianStyle.Active);
                    }
                }
        edit = new DashboardDraft(config);
        edit.Cards.Clear();
        edit.Shortcuts.Clear();
        edit.Apply();
        config.RepairLayout();
        Require(config.Cards!.Length == 0 && config.Shortcuts!.Length == 0);
        edit.Reset();
        edit.Apply();
        Require(config.Cards.SequenceEqual(DashboardItem.DefaultCards) && config.Shortcuts!.SequenceEqual(DashboardItem.DefaultShortcuts));
        ImGui.GetIO().FontGlobalScale = 1;
        Console.WriteLine("PASS Modern 3 Hub native layouts, persistence, time boundaries and no dispatch");
    }
}
