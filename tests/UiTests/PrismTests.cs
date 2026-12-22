using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.UI;

internal static partial class Program
{
    private static void PrismTests(ImFontPtr font)
    {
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
