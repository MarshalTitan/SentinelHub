using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.UI;
using SentinelHub.Health;
using SentinelHub.Ecosystem;
using SentinelHub.Configuration;
using SentinelHub.Activity;

internal static class ObsidianTests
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
        var w = Example(settings);
        return () =>
        {
            w.PreDraw();
            ImGui.SetNextWindowPos(new(15, 23), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new(1506, 974), ImGuiCond.Always);
            ImGui.Begin(MainWindow.WindowId, w.Flags);
            try { w.Draw(); } finally { ImGui.End(); w.PostDraw(); }
        };
    }

    internal static void Run()
    {
        void Require(bool condition) { if (!condition) throw new Exception("Dashboard regression"); }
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
                        Require(ImGui.GetDrawData().TotalVtxCount > 0);
                    }
                }
        ImGui.GetIO().FontGlobalScale = 1;
        Console.WriteLine("PASS Modern 3 Hub native layouts, persistence, time boundaries and no dispatch");
    }
}
