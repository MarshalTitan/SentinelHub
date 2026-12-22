using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;

internal static partial class Program
{
    private static void DashboardEditorTests(ImFontPtr font)
    {
        var basis = new HubSettings { Cards=["treasure-maps","SentinelLeves"], Shortcuts=["SentinelScheduler"] };
        basis.RepairLayout();
        var custom = new DashboardDraft(basis);
        custom.Switch("Crafting");
        Check(custom.Cards.Contains("SentinelWorkshop") && custom.Cards.Contains("SentinelExchange"),"Crafting preset");
        custom.NewName = "Craft routes";
        Check(custom.Duplicate(),"New named layout");
        custom.Sizes["SentinelWorkshop"] = CardSize.Large;
        DashboardDraft.Move(custom.Cards,0,3);
        custom.Switch("Fishing");
        Check(custom.Cards.Contains("SentinelScheduler"),"Fishing preset");
        custom.Switch("Hunting");
        Check(custom.Cards.Contains("SRankSentinel"),"Hunting preset");
        custom.Switch("Daily Tasks");
        Check(custom.Cards.Contains("SentinelReset"),"Daily tasks preset");
        custom.Switch("Home");
        Check(custom.Cards.SequenceEqual(basis.Cards!) && custom.Shortcuts.SequenceEqual(basis.Shortcuts!),"Upgrade keeps custom layout");
        custom.Switch("Craft routes");
        Check(basis.Layouts.Count==0,"Draft mutated settings before Save");
        custom.Apply();
        basis=JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(basis))!;
        basis.RepairLayout();
        Check(basis.ActiveLayout=="Craft routes" && basis.Cards![3]=="SentinelWorkshop" &&
            basis.CardSizes["SentinelWorkshop"] == CardSize.Large, "Order and size survive reload");
        var rename=new DashboardDraft(basis) { NewName="Night shift", Automatic=true };
        rename.Content["SentinelWorkshop"]=CardContent.Workflow;
        Check(rename.Rename() && !rename.Saved.ContainsKey("Craft routes"),"Rename removes old preset key");
        rename.Apply();
        basis=JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(basis))!;
        basis.RepairLayout();
        Check(basis.FollowActivity && basis.ActiveLayout=="Night shift" &&
            basis.CardContents["SentinelWorkshop"]==CardContent.Workflow,"Per-card selection survives reload");
        var changed=new DashboardDraft(basis);
        changed.Delete();changed.Apply();
        Check(!basis.Layouts.ContainsKey("Night shift") && basis.ActiveLayout=="Home","Layout removal");
        foreach(var e in SentinelCore.Ipc.HubDirectory.Entries)
            Check(DashboardItem.CanLaunch(e.Id) && DashboardItem.CanPin(e.Id) && Catalog.Find(e.Id)?.SettingsCommand==e.Command,"Directory mismatch for "+e.Id);
        Console.WriteLine("PASS Hub directory, activity layouts, migration, draft isolation, custom size, reorder and reload");
        var io = ImGui.GetIO();
        var display = io.DisplaySize;
        var scale = io.FontGlobalScale;
        var config = new HubSettings { Theme = Obsidian.Theme, HiddenWidgets = [HubWidget.Activity] };
        config.RepairLayout();
        var draft = new DashboardDraft(config);
        draft.Cards.InsertRange(0, ["treasure-maps", "profiles"]);
        draft.Apply();
        config = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(config))!;
        int saves = 0;
        void Unexpected() => throw new InvalidOperationException("Unexpected dashboard action");
        var loaded = StatusPolicy.Build(Catalog.Components.Select(c => new InstalledPlugin(c.Id, true, "1.0")), true, _ => Response.Ready);
        var commands = new List<string>();
        var captures = 0;
        using var w = new MainWindow(config, () => loaded, new(), () => saves++,
            Unexpected, (id, _) => { commands.Add(id); return true; }, Unexpected, () => true, () => font);
        w.Companions = new CompanionCards(key => key.EndsWith(".Readiness.v1") ? "Low supplies · Bait 2/10" : "Summary\nDetail",
            () => { captures++; return true; });
        w.Workflows=new WorkflowBoard(id=>id=="SentinelWorkshop" ?
            new SentinelCore.Ipc.WorkflowState("Running","Demo order","Checking materials",1,4,10,30,CanPause:true,CanStop:true) : null,
            (_,_)=>false,_=>false,_=>false);
        w.Workflows.Tick(true,loaded,1,1);
        var size = new Vector2(1506, 974);
        void Render() => Frame(w, size, io.FontGlobalScale);
        void Click(Vector2 p)
        {
            io.AddMousePosEvent(p.X, p.Y);
            Render();
            io.AddMouseButtonEvent(0, true);
            Render();
            io.AddMouseButtonEvent(0, false);
            Render();
            io.AddMousePosEvent(-100, -100);
            Render();
        }
        int cases = 0;
        try
        {
            io.FontGlobalScale = 1;
            io.DisplaySize = new(1920, 1080);
            io.AddMousePosEvent(-100, -100);
            config.Page=HubPage.Workflows; Render();
            config.Page=HubPage.Dashboard; Render(); Render(); Render();
            var origin = Find(MainWindow.WindowId, "##ObsidianContent").Pos;
            Click(origin + new Vector2(100, 390));
            Check(config.Page == HubPage.TreasureMaps && saves == 1, "Maps pin did not open the full page");
            config.Page = HubPage.Dashboard;
            Render(); Render();
            Click(origin + new Vector2(730, 390));
            Check(config.Page == HubPage.Profiles && saves == 2, "Profiles pin did not open the full page");
            config.Page = HubPage.Dashboard;
            Render(); Render();
            var handles = new Dictionary<string,Vector2>();
            w.CardHandleMeasured = (key,center) => handles[key]=center;
            var before = JsonSerializer.Serialize(config);
            Click(origin + new Vector2(1060, 40)); // Customize
            Render(); Render();
            var start = handles["treasure-maps"];
            var finish = handles["profiles"];
            io.AddMousePosEvent(start.X,start.Y); Render();
            io.AddMouseButtonEvent(0,true); Render();
            io.AddMousePosEvent(finish.X,finish.Y); Render(); Render();
            io.AddMouseButtonEvent(0,false); Render(); Render();
            io.AddMousePosEvent(-100,-100); Render();
            Check(handles["profiles"].Y < handles["treasure-maps"].Y && before == JsonSerializer.Serialize(config),
                "Native drag did not reorder the draft independently of saved cards");
            w.CardHandleMeasured = null;
            Console.WriteLine("PASS Mouse-driven card drag and drop");
            Click(origin + new Vector2(140, 40));  // Preview
            Click(origin + new Vector2(100, 390)); // No navigation in preview
            Check(config.Page == HubPage.Dashboard && saves == 2, "Preview dispatched a card");
            Click(origin + new Vector2(580, 40));  // Cancel
            Check(before == JsonSerializer.Serialize(config), "Cancel replaced the saved dashboard");

            // Actual native click targets. A capture action only queues a preview and
            // must never fall through to the wider card or dispatch while customizing.
            config.Cards = ["SentinelRewind", "quick-launch", "readiness", "SentinelInventory"];
            config.Shortcuts = ["SentinelDuo"];
            Render(); Render();
            w.Companions.Tick(true, loaded, Environment.TickCount64);
            Click(origin + new Vector2(100, 540));
            Check(captures == 0 && commands.Count == 0, "Capture performed work in Draw");
            w.Companions.Tick(true, loaded, Environment.TickCount64);
            Check(captures == 1, "The Capture Issue button did not queue one preview");
            Click(origin + new Vector2(100, 390));
            Click(origin + new Vector2(860, 460));
            Check(commands.SequenceEqual(["SentinelRewind", "SentinelDuo"]), "Companion card or shortcut dispatched incorrectly");
            Click(origin + new Vector2(1060, 40));
            Click(origin + new Vector2(140, 40));
            Click(origin + new Vector2(100, 540));
            Click(origin + new Vector2(860, 460));
            w.Companions.Tick(true, loaded, Environment.TickCount64);
            Check(commands.Count == 2 && captures == 1, "Preview launched a companion or captured an issue");
            Click(origin + new Vector2(580, 40));
            Console.WriteLine("PASS companion card, quick launch, deferred Capture Issue and read-only preview clicks.");

            commands.Clear();
            foreach (var id in Catalog.Components.Where(x => x.Id != "SentinelHub").Select(x => x.Id))
            {
                config.Cards = [id, "quick-launch"];
                config.Shortcuts = [id];
                Render(); Render();
                Click(origin + new Vector2(100, 390));
                Click(origin + new Vector2(860, 460));
                Check(commands.SequenceEqual([id, id]), $"Incorrect dispatch for {id} card or shortcut");
                commands.Clear();
            }
            Console.WriteLine($"PASS All {Catalog.Components.Count(x => x.Id != "SentinelHub")} peer plugins have native dashboard card and shortcut dispatch.");

            // Reuse a live instance across theme changes. Also exercise the empty layout and
            // an editor long enough to scroll, at opposite ends of the persistent text scale.
            foreach (var resolution in new[] { new Vector2(1920, 1080), new Vector2(2560, 1440), new Vector2(3840, 2160) })
            foreach (var ui in new[] { 1f, 1.25f, 1.5f, 2f })
            foreach (var text in new[] { .85f, 1f, 1.35f })
            {
                io.DisplaySize = resolution;
                io.FontGlobalScale = ui;
                config.Design.TextScale = text;
                config.Cards = text < 1 ? [] : DashboardItem.Items.Where(i => DashboardItem.CanPin(i.Id)).Select(i => i.Id).ToArray();
                size = new(480, 500);
                foreach (var theme in new[] { 1, 2, 0, 2 })
                {
                    config.Theme = theme;
                    Render(); Render();
                    Check(!ObsidianStyle.Active, "Theme scope leaked into next frame");
                }
                w.EditDashboard();
                Render(); Render(); Render();
                var editor = Find(MainWindow.WindowId, "##ObsidianContent");
                Check(editor.ContentSize.X <= editor.Size.X + 1 && !editor.ScrollbarX,
                    $"Editor overflow at {resolution} / {ui} / {text} ({editor.ContentSize} in {editor.Size})");
                w.OpenAndExpand();
                Check(saves == 2 && !ObsidianStyle.Active, "Editor mutated preferences or leaked a theme");
                cases++;
            }
            Console.WriteLine($"PASS {cases} Obsidian dashboard editor and theme-switch combinations, preview, cancel, live pin navigation and no dispatch.");
        }
        finally
        {
            io.DisplaySize = display;
            io.FontGlobalScale = scale;
            io.AddMousePosEvent(-100, -100);
        }
    }
}
