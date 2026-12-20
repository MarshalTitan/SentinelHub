using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelCore.Diagnostics;
using SentinelHub.Activity;
using SentinelHub.Configuration;
using SentinelHub.Coordination;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.Readiness;
using SentinelHub.TreasureMaps;

internal static partial class ObsidianTests
{
    private static readonly string[] Companions = ["SentinelRewind", "SentinelDuo", "SentinelGoals", "SentinelInventory", "SentinelSpoils", "SentinelFarms", "SentinelReset", "SentinelAzure"];

    private static HubSnapshot LoadedCompanions() => StatusPolicy.Build(
        Companions.Select(id => new InstalledPlugin(id, true, "0.1.0.0")), true, _ => Response.Unknown);

    private static CompanionCards CompanionFixture() => new(key => key switch
    {
        "Sentinel.SentinelRewind.Summary.v1" => "2 warnings   ·   0 errors\nRecording   ·   30 min",
        "Sentinel.SentinelDuo.Summary.v1" => "Partner  ·  Available\nTreasure maps",
        "Sentinel.SentinelGoals.Summary.v1" => "S rank hunts  146/200  +3 today\nBattleleves  84/100  +4 today",
        "Sentinel.SentinelInventory.Summary.v1" => "24 free slots · 9 to review\n2 low supplies",
        "Sentinel.SentinelSpoils.Summary.v1" => "8 maps · 5 portals\n2 clears · 82,400 pooled gil",
        "Sentinel.SentinelFarms.Summary.v1" => "16 clears · 3 wipes\n2 drops seen · 0 won",
        "Sentinel.SentinelReset.Summary.v1" => "6 / 16 confirmed\nDaily in 19h 20m",
        "Sentinel.SentinelAzure.Summary.v1" => "43 spells learned\n3 nearby sources",
        "Sentinel.SentinelInventory.Readiness.v1" => "Low supplies · Grade 8 Dark Matter  5/20",
        _ => throw new Exception("Unexpected endpoint")
    }, () => throw new Exception("Unexpected capture"));

    internal static Action CaptureCompanions()
    {
        var settings = new HubSettings
        {
            Theme = Obsidian.Theme,
            Cards = ["SentinelSpoils", "SentinelFarms", "SentinelReset", "SentinelAzure", "quick-launch"],
            Shortcuts = ["SentinelSpoils", "SentinelFarms", "SentinelReset", "SentinelAzure", "treasure-maps"]
        };
        settings.Normalize();
        settings.RepairLayout();
        var window = Example(settings);
        var companions = window.Companions = CompanionFixture();
        foreach (var id in Companions) companions.Request(id);
        companions.RequestSupplies();
        companions.Tick(true, LoadedCompanions(), 0);
        return CaptureWindow(window);
    }

    private static void CompanionRegression()
    {
        void Require(bool condition) { if (!condition) throw new Exception("Companion card or timeline regression"); }
        var settings = new HubSettings { Theme = Obsidian.Theme };
        settings.Normalize();
        settings.RepairLayout();
        var draft = new DashboardDraft(settings);
        Require(Companions.All(id => !draft.Cards.Contains(id) && DashboardItem.CanPin(id) && DashboardItem.CanLaunch(id)));
        draft.Cards.Clear();
        draft.Shortcuts.Clear();
        draft.Cards.AddRange(Companions);
        draft.Shortcuts.AddRange(Companions);
        DashboardDraft.Move(draft.Cards, 3, 0);
        draft.Apply();
        settings = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(settings))!;
        settings.Normalize();
        settings.RepairLayout();
        Require(settings.Cards!.SequenceEqual([Companions[3], ..Companions.Take(3), ..Companions.Skip(4)]) && settings.Shortcuts!.SequenceEqual(Companions.Take(DashboardItem.MaxShortcuts)));
        foreach (var id in Companions)
        {
            var shortcut = new HubSettings { Shortcuts = [id] };
            shortcut.RepairLayout();
            Require(shortcut.Shortcuts!.Single() == id);
        }

        var loaded = LoadedCompanions();
        var opened = new List<string>();
        using (var home = new SentinelHub.UI.MainWindow(settings, () => loaded, new(), NoAction, NoAction,
            (id, _) => { opened.Add(id); return true; }, NoAction, () => true))
        {
            foreach (var id in Companions) home.OpenDashboardItem(DashboardItem.Get(id));
            home.EditDashboard();
            foreach (var id in Companions) home.OpenDashboardItem(DashboardItem.Get(id));
            Require(opened.SequenceEqual(Companions));
        }

        var draw = CaptureCompanions();
        for (int i = 0; i < 3; i++)
        {
            ImGui.NewFrame();
            draw();
            ImGui.Render();
            Require(ImGui.GetDrawData().TotalVtxCount > 0 && !ObsidianStyle.Active);
        }

        var events = new List<(SignalKind, int)>();
        var timeline = new HubTimeline((kind, value) => events.Add((kind, value)));
        timeline.InventoryBusy(true);
        timeline.InventoryBusy(true);
        timeline.ActionRequest(ReadinessCheck.Food, false);
        timeline.InventoryBusy(false);
        timeline.Map(MapChange.Added, 1);
        timeline.Map(MapChange.Removed, 0);
        timeline.Map(MapChange.Restored, 1);
        timeline.Recorded(ActivityCode.HealthUnavailable);
        timeline.Fault(FaultCode.ConfigurationSaveUnavailable);
        Require(events.Count == 0);
        timeline.Drain(2);
        Require(events.Count == 2);
        timeline.Drain();
        Require(events.SequenceEqual([(SignalKind.Busy, 0), (SignalKind.Food, 0), (SignalKind.Rejected, 0),
            (SignalKind.Idle, 0), (SignalKind.MapAdded, 0), (SignalKind.QueueCount, 1), (SignalKind.MapRemoved, 0),
            (SignalKind.QueueCount, 0), (SignalKind.QueueCount, 1), (SignalKind.DependencyLost, 0),
            (SignalKind.Error, (int)FaultCode.ConfigurationSaveUnavailable)]));
    }
}
