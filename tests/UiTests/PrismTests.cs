using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.UI;

internal static partial class Program
{
    private static void LiquidCrystalTests(ImFontPtr font)
    {
        const string hub = "SentinelHub";
        const string custom = "SentinelHUD";
        var expected = ThemeSpec.LiquidCrystal;
        var dir = Directory.CreateTempSubdirectory("SentinelAppearance-");
        var writes = new Dictionary<string, string>();
        var pi = IdlePerformanceTests.Fake<IDalamudPluginInterface>((method, args) =>
        {
            if (method.Name == "GetPluginConfigDirectory") return dir.FullName;
            if (method.Name != "GetIpcSubscriber") return IdlePerformanceTests.Default(method.ReturnType);
            string channel = (string)args![0]!;
            return IdlePerformanceTests.Proxy(method.ReturnType, (call, payload) =>
            {
                if (call.Name == "get_HasFunction") return true;
                if (call.Name != "InvokeFunc") return IdlePerformanceTests.Default(call.ReturnType);
                writes[channel] = (string)payload![0]!;
                return true;
            });
        });
        var recipients = Catalog.Components.Where(p => p.Id != hub).ToArray();
        void CheckDistribution(bool keepOverride)
        {
            Check(writes.Count == recipients.Length, "Theme sent outside the catalog or skipped a plugin");
            foreach (var target in recipients)
            {
                var look = keepOverride && target.Id == custom ? ThemeSpec.BuiltIns[1] : expected;
                Check(writes.TryGetValue($"Sentinel.{target.Id}.Appearance.Apply.v1", out var payload) &&
                    ThemeSpec.TryImport(payload, out var theme) && theme == look, "Incorrect theme for " + target.Id);
            }
            writes.Clear();
        }
        try
        {
            using (Appearance.Attach(pi, hub, true))
            {
                var config = new HubSettings { Theme = 1, Page = HubPage.Dashboard };
                var snapshot = StatusPolicy.Build([], true, _ => Response.Unknown);
                using var win = new MainWindow(config, () => snapshot, new FaultJournal(), () => {}, () => {},
                    (_,_) => false, () => {}, () => true, () => font) { NativeSection = true };
                win.PreviewLiquidCrystal();
                for (int i = 0; i < 3; i++) Frame(win, new(980, 780), 1);
                Check(config.Page == HubPage.Appearance && !win.NativeSection && config.Theme == 1 &&
                    !Appearance.Managed && writes.Count == 0 && !dir.GetFiles().Any(),
                    "Preview must leave active themes, IPC and stored preferences untouched");
                Check(Appearance.Assign(ThemeSpec.BuiltIns[1], [custom]), "Could not prepare a plugin override");
                writes.Clear();
                win.ThemeManager.Apply(config.Theme, false);
                Check(Appearance.Global == expected && Appearance.Overrides.ContainsKey(custom), "Apply lost an override");
                CheckDistribution(true);
                win.ThemeManager.Apply(config.Theme, true);
                Check(Appearance.Current == expected && Appearance.Overrides.Count == 0, "Apply to All retained an override");
                CheckDistribution(false);
            }
            using (Appearance.Attach(pi, hub, true))
            {
                Check(Appearance.Current == expected, "Hub reload lost Liquid Crystal");
                CheckDistribution(false);
            }
        }
        finally { dir.Delete(true); }
        Console.WriteLine($"PASS Liquid Crystal preview, override retention, application and reload for Hub and {recipients.Length} simulated clients");
    }

    private static void PrismTests(ImFontPtr font)
    {
        LiquidCrystalTests(font);
        AppearanceControlTests(font);
        var io = ImGui.GetIO();
        var originalScale = io.FontGlobalScale;
        var loaded = StatusPolicy.Build([new(PrismBridge.Id, true, "0.1.0.0")], true, _ => Response.Unknown);
        var missing = StatusPolicy.Build([], true, _ => Response.Unknown);
        var calls = new List<string>();
        var reply = JsonSerializer.Serialize(new SentinelCore.Ipc.NativeAppearance(1, true, "Crystal",
            ["Crystal","Pearl"], ["Dawn"], 2, 65, true, "Active on 3 panels", "Preview at 65% opacity", 3));
        var renders = 0;
        try
        {
            foreach (var style in ThemeSpec.BuiltIns.Append(ThemeSpec.BuiltIns[2] with { Name = "Personal", ReducedMotion = true }))
            foreach (var scale in new[] { 1f, 1.5f, 2f })
            foreach (var width in new[] { 480f, 980f })
            {
                using var active = Appearance.Preview(style);
                var config = new HubSettings { Theme = Math.Clamp((int)style.Kind, 0, 2), Page = HubPage.Appearance };
                var snapshot = loaded;
                using var win = new MainWindow(config, () => snapshot, new FaultJournal(), () => {}, () => {},
                    (_,_) => false, () => {}, () => true, () => font)
                {
                    NativeSection = true,
                    Prism = new(command => { calls.Add(command); return reply; })
                };
                io.FontGlobalScale = scale;
                foreach (var current in new[] { loaded, missing })
                {
                    snapshot = current;
                    win.Prism.Tick(true, current, 1);
                    var before = calls.Count;
                    for (int i = 0; i < 3; i++) Frame(win, new(width, 780), scale);
                    Check(calls.Count == before && config.Page == HubPage.Appearance && ImGui.GetDrawData().TotalVtxCount > 0,
                        "Prism page failed to render or called the provider in Draw");
                    renders++;
                }
            }
            Check(calls.Count * 2 == renders && calls.All(c => c == "status"), "Unexpected Prism action");
        }
        finally { io.FontGlobalScale = originalScale; }
        Console.WriteLine($"PASS {renders} Prism appearance combinations across themes, widths, scales and availability");
    }
}
