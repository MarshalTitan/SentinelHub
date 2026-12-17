using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using SentinelHub.Collections;
using SentinelHub.Configuration;
using SentinelHub.Readiness;
using SentinelHub.UI;

internal static class ReadinessUiTests
{
    public static unsafe void Run()
    {
        ExtractionFixture();
        var io = ImGui.GetIO();
        var oldDisplay = io.DisplaySize;
        var oldScale = io.FontGlobalScale;
        var calls = 0;
        var client = (IClientState)IdlePerformanceTests.Proxy(typeof(IClientState), (method, _) =>
        {
            if (method.Name.StartsWith("get_", StringComparison.Ordinal)) calls++;
            return IdlePerformanceTests.Default(method.ReturnType);
        });
        var condition = (ICondition)IdlePerformanceTests.Proxy(typeof(ICondition));
        InventoryLifecycle(client, condition);
        try
        {
            io.DisplaySize = new(1900, 1100);
            io.AddMousePosEvent(-100, -100);
            foreach (var theme in new[] { 0, 1 })
            foreach (var scale in new[] { .7f, 1f, 1.5f })
            {
                io.FontGlobalScale = 1.25f;
                var config = new HubSettings { Theme = theme };
                config.Normalize();
                config.Readiness.Window.Scale = scale;
                config.Readiness.Window.Locked = true;
                config.Readiness.Window.BackgroundOpacity = .46f;
                using var controller = new ReadinessController(config.Readiness, client, null!, condition, null!, null!,
                    null!, null!, null!, null!);
                var before = calls;
                for (var i = 0; i < 10_000; i++) controller.Tick();
                Check(calls == before, "Disabled readiness read live services.");
                using var window = new ReadinessWindow(config, controller, false, () => { }, (_, size) => ImGui.Dummy(size));
                window.PreOpenCheck();
                Check(!window.IsOpen, "Disabled readiness opened a window.");
                controller.ShowPreview();
                Vector2 closePoint = default;
                void Frame(bool settled = false)
                {
                    ImGui.NewFrame();
                    var context = ImGui.GetCurrentContext();
                    var variables = context.StyleVarStack.Size;
                    var colours = context.ColorStack.Size;
                    window.PreOpenCheck();
                    if (window.IsOpen)
                    {
                        window.PreDraw();
                        Check(window.Flags.HasFlag(ImGuiWindowFlags.NoMove) && window.BgAlpha == .46f, "Preview ignored window options.");
                        ImGui.SetNextWindowPos(new(50, 50), ImGuiCond.Always);
                        var constraints = window.SizeConstraints!.Value;
                        var uiScale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
                        ImGui.SetNextWindowSizeConstraints(constraints.MinimumSize * uiScale, constraints.MaximumSize * uiScale);
                        if (ImGui.Begin(window.WindowName, window.Flags))
                        {
                            window.Draw();
                            closePoint = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
                            var root = context.CurrentWindow;
                            if (settled) Check(root.ContentSize.X <= root.Size.X + 1 && !root.ScrollbarX,
                                $"Readiness preview overflowed its compact width. Theme {theme}, scale {scale}, content {root.ContentSize}, size {root.Size}.");
                        }
                        ImGui.End();
                        window.PostDraw();
                    }
                    Check(context.StyleVarStack.Size == variables && context.ColorStack.Size == colours, "Readiness preview leaked ImGui styles.");
                    ImGui.Render();
                }
                Frame(); Frame(); Frame(true);
                Check(ImGui.GetDrawData().TotalVtxCount > 0 && controller.Notices.Length == 0, "Preview failed to render or created real alerts.");
                io.AddMousePosEvent(closePoint.X, closePoint.Y); Frame();
                io.AddMouseButtonEvent(0, true); Frame();
                io.AddMouseButtonEvent(0, false); Frame(); Frame();
                io.AddMousePosEvent(-100, -100);
                Check(!controller.Preview && !window.IsOpen, "Preview close did not return the notification window to idle.");
            }
            var auto = new ReadinessSettings
            {
                AutoRepair = true, AutoExtract = true, ExtractSaddlebags = true, AutoFood = true,
                AutoStance = true, MainTank = true,
            };
            var actions = new ReadinessPanel(auto, null, () => { });
            foreach (var scale in new[] { .85f, 1.35f })
            for (var i = 0; i < 3; i++)
            {
                io.FontGlobalScale = scale;
                ImGui.NewFrame();
                ImGui.SetNextWindowSize(new(340, 680), ImGuiCond.Always);
                ImGui.Begin("Readiness automation fixture");
                foreach (var check in ReadinessPolicy.Checks)
                {
                    ImGui.PushID((int)check);
                    actions.DrawActions(check);
                    ImGui.PopID();
                }
                var root = ImGui.GetCurrentContext().CurrentWindow;
                if (i == 2) Check(root.ContentSize.X <= root.Size.X + 1 && !root.ScrollbarX, "Readiness actions overflowed.");
                ImGui.End();
                ImGui.Render();
            }
            io.FontGlobalScale = 1.25f;
            var entries = new[]
            {
                new CollectionEntry(1, "A localized name that wraps on narrower windows", "Example", 20, true, "7.5", true,
                    [new("Dungeon", "A source that appears in the minion detail search", "Game data")]),
                new CollectionEntry(2, "Unconfirmed minion", "Unconfirmed", 21, null, null, false, []),
            };
            var view = new CollectionView(entries, new HashSet<uint> { 1 }, "", "Cached source data");
            var panel = new CollectionBrowserPanel(new(), () => view, () => { }, () => { }, (_, size) => ImGui.Dummy(size));
            for (var i = 0; i < 4; i++)
            {
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(20, 20), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new(360, 720), ImGuiCond.Always);
                ImGui.Begin("Minion fixture");
                panel.Draw();
                var root = ImGui.GetCurrentContext().CurrentWindow;
                Check(root.ContentSize.X <= root.Size.X + 1 && !root.ScrollbarX, "Populated minion list overflowed its width.");
                ImGui.End();
                ImGui.Render();
            }
        }
        finally
        {
            io.DisplaySize = oldDisplay;
            io.FontGlobalScale = oldScale;
        }
        Console.WriteLine("PASS readiness preview, lock, opacity, dormant service gate, automatic action controls, extraction selection and populated narrow minion browser.");
    }

    private static void InventoryLifecycle(IClientState client, ICondition condition)
    {
        var added = 0;
        var removed = 0;
        var inventory = IdlePerformanceTests.Fake<IGameInventory>((method, _) =>
        {
            if (method.Name == "add_InventoryChangedRaw") added++;
            else if (method.Name == "remove_InventoryChangedRaw") removed++;
            else throw new Exception($"Unexpected inventory call during configuration: {method.Name}");
            return null;
        });
        var settings = new ReadinessSettings();
        using (var controller = new ReadinessController(settings, client, null!, condition, null!, null!,
            null!, null!, null!, inventory))
        {
            settings.AutoStance = settings.MainTank = settings.AutoFood = true;
            controller.Configure();
            Check(added == 0, "Stance and empty meal selection must not watch inventory.");
            settings.FoodItemId = 123;
            controller.Configure();
            settings.AutoRepair = settings.AutoExtract = true;
            controller.Configure();
            controller.Configure();
            Check(added == 1 && removed == 0, "Repeated settings changes duplicated the inventory listener.");
            settings.FoodItemId = 0;
            settings.AutoRepair = false;
            controller.Configure();
            Check(removed == 0, "Extraction lost its inventory listener.");
            settings.AutoExtract = false;
            controller.Configure();
            Check(removed == 1, "Inventory listener remained active when only stance was enabled.");
            settings.AutoRepair = true;
            controller.Configure();
        }
        Check(added == 2 && removed == 2, "Controller disposal leaked the inventory listener.");
        Console.WriteLine("PASS readiness inventory listener opt-in, sharing, disable and disposal.");
    }

    private static unsafe void ExtractionFixture()
    {
        Check(ReadinessController.ExtractionCategory(InventoryType.EquippedItems) == 0, "Equipped filter.");
        Check(ReadinessController.ExtractionCategory(InventoryType.ArmoryMainHand) == 1, "Weapons filter.");
        Check(ReadinessController.ExtractionCategory(InventoryType.ArmoryHands) == 2, "Body filter.");
        Check(ReadinessController.ExtractionCategory(InventoryType.ArmoryLegs) == 3, "Legs filter.");
        Check(ReadinessController.ExtractionCategory(InventoryType.ArmoryNeck) == 4, "Neck filter.");
        Check(ReadinessController.ExtractionCategory(InventoryType.ArmoryRings) == 5, "Rings filter.");
        Check(ReadinessController.ExtractionCategory(InventoryType.Inventory4) == 6, "Inventory filter.");
        Check(ReadinessController.ExtractionCategory(InventoryType.SaddleBag1) < 0, "No direct extraction from storage.");

        var gear = new InventoryItem { ItemId = 72, Quantity = 1, SpiritbondOrCollectability = 10000 };
        gear.Materia[4] = 22;
        gear.Stains[1] = 14;
        var snapshot = ReadinessController.Gear.Read(&gear);
        gear.SpiritbondOrCollectability = 100;
        gear.Container = InventoryType.Inventory2;
        Check(snapshot.Matches(&gear), "Gear identity lost after transfer and extraction.");
        var other = gear;
        other.Materia[4]++;
        Check(!snapshot.Matches(&other), "Wrong melds accepted.");
        other = gear;
        other.Stains[1]++;
        Check(!snapshot.Matches(&other), "Wrong dye accepted.");
        var rows = stackalloc AgentMaterialize.MaterializeEntry[2];
        rows[0] = new() { Item = &gear };
        rows[1] = new() { Item = &other };
        var sorted = stackalloc AgentMaterialize.MaterializeEntry*[2];
        sorted[0] = rows + 1;
        sorted[1] = rows;
        var agent = new AgentMaterialize { ItemArray = rows, ItemArraySorted = sorted, ItemCount = 2 };
        Check(ReadinessController.ExtractionIndex(&agent, &gear) == 1, "Extraction ignored the display order.");
        sorted[1] = null;
        Check(ReadinessController.ExtractionIndex(&agent, &gear) == -1, "Selection fell back to another item.");
        agent.ItemCount = 141;
        Check(ReadinessController.ExtractionIndex(&agent, &other) == -1, "Out-of-bounds item count accepted.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
