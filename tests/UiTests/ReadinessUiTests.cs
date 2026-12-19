using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using SentinelHub.Collections;
using SentinelHub.Configuration;
using SentinelHub.Readiness;
using SentinelHub.UI;
using Extraction = SentinelHub.Readiness.ReadinessController.Extraction;
using Start = SentinelHub.Readiness.ReadinessController.ExtractionStart;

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
            foreach (var theme in new[] { 0, 1, 2 })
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
                Vector2 closePoint = default, minPoint = default, sliderPoint = default;
                float frameHeight = 0;
                var expectedOpacity = .46f;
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
                        Check(window.Flags.HasFlag(ImGuiWindowFlags.NoMove) && window.BgAlpha == expectedOpacity, "Preview ignored window options.");
                        ImGui.SetNextWindowPos(new(50, 50), ImGuiCond.Always);
                        var constraints = window.SizeConstraints!.Value;
                        var uiScale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
                        ImGui.SetNextWindowSizeConstraints(constraints.MinimumSize * uiScale, constraints.MaximumSize * uiScale);
                        if (ImGui.Begin(window.WindowName, window.Flags))
                        {
                            window.Draw();
                            closePoint = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
                            var root = context.CurrentWindow;
                            frameHeight = root.Size.Y;
                            if (theme is 1 or 2)
                            {
                                float unit = uiScale * scale;
                                closePoint = root.Pos + new Vector2(root.Size.X - 23 * unit, 21 * unit);
                                minPoint = root.Pos + new Vector2(root.Size.X - 60 * unit, 21 * unit);
                                sliderPoint = root.Pos + new Vector2(root.Size.X - 110 * unit, 21 * unit);
                            }
                            expectedOpacity = config.Readiness.Window.BackgroundOpacity;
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
                void Click(Vector2 position)
                {
                    io.AddMousePosEvent(position.X, position.Y); Frame();
                    io.AddMouseButtonEvent(0, true); Frame();
                    io.AddMouseButtonEvent(0, false); Frame(); Frame();
                    io.AddMousePosEvent(-100,-100); Frame();
                }
                if (theme is 1 or 2)
                {
                    Click(sliderPoint);
                    Check(expectedOpacity > .55f && config.Readiness.Party.Window.BackgroundOpacity == .82f,
                        "Notification title bar did not change just its own opacity.");
                    Click(minPoint);
                    Check(config.Readiness.Window.Minimized && controller.Preview && frameHeight < 80 * scale,
                        "Minimized notification retained its full height or closed preview.");
                    var recovered = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(config))!;
                    recovered.Normalize();
                    Check(recovered.Readiness.Window.BackgroundOpacity == expectedOpacity &&
                        recovered.Readiness.Window.Minimized && !recovered.Readiness.Party.Window.Minimized,
                        "Notification title settings were lost or affected the party tracker.");
                    Click(minPoint);
                    Check(!config.Readiness.Window.Minimized && frameHeight > 80 * scale, "Notification failed to expand.");
                }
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
        Check(ReadinessController.ExtractMateriaCommand == 437, "Wrong extraction command.");
        Check(ReadinessController.SupportedContainer(InventoryType.EquippedItems), "Equipped gear.");
        foreach (var type in ReadinessInventory.Bags)
            Check(ReadinessController.SupportedContainer((InventoryType)type), "Inventory filter.");
        foreach (var (type, _) in ReadinessInventory.Armoury)
            Check(ReadinessController.SupportedContainer((InventoryType)type) == ((InventoryType)type != InventoryType.ArmorySoulCrystal), "Armoury filter.");
        Check(!ReadinessController.SupportedContainer(InventoryType.SaddleBag1), "No direct extraction from storage.");
        Check(!ReadinessController.SupportedContainer(InventoryType.PremiumSaddleBag2), "No direct premium extraction.");
        foreach (var state in Enum.GetValues<FishingState>())
        {
            var expected = state == FishingState.PoleReady ? RodActivity.BetweenCasts : RodActivity.Busy;
            Check(ReadinessController.ClassifyRod(state, true, false, false, false) == expected, $"Unsafe fishing phase {state}.");
        }
        Check(ReadinessController.ClassifyRod(FishingState.None, false, false, false, false) == RodActivity.Clear, "Idle fisher blocked.");
        for (var i = 0; i < 3; i++)
            Check(ReadinessController.ClassifyRod(FishingState.PoleReady, true, i == 0, i == 1, i == 2) == RodActivity.Busy, "Busy rod accepted.");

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
        // Exercise the production dispatcher as well as its receipt check. Command 437 alone does
        // not start an extraction. The slot must be followed by one self-targeted action 2469.
        const ulong self = 0x10123456;
        var selections = 0;
        var actions = 0;
        var allowSelection = true;
        var allowAction = true;
        var location = new ReadinessController.Slot(InventoryType.EquippedItems, 11);
        bool Select(int command, int bag, int slot)
        {
            Check(command == 437 && bag == (int)location.Bag && slot == location.Index, "Wrong extraction source.");
            selections++;
            return allowSelection;
        }
        bool Use(ActionType type, uint id, ulong target, ActionManager.UseActionMode mode)
        {
            Check(selections == actions + 1 && type == ActionType.Action && id == 2469 && target == self
                && mode == ActionManager.UseActionMode.Macro, "Missing selection, wrong action or queued extraction.");
            actions++;
            return allowAction;
        }
        Extraction? request = null;
        var sources = new[] { InventoryType.EquippedItems, InventoryType.EquippedItems, InventoryType.Inventory2,
            InventoryType.Inventory4, InventoryType.ArmoryRings, InventoryType.ArmoryHead };
        for (ushort i = 0; i < sources.Length; i++)
        {
            location = new(sources[i], (ushort)(i < 2 ? 11 + i : i));
            gear.Container = location.Bag;
            gear.Slot = (short)location.Index;
            gear.SpiritbondOrCollectability = 10000;
            Check(ReadinessController.SameFullPiece(location, snapshot, &gear), "Wrong piece before command.");
            Check(Extraction.Submit(ref request, 0, location, snapshot, &gear, self, Select, Use) == Start.Submitted,
                "Valid gear did not start.");
            var pending = request ?? throw new Exception("Missing receipt after accepted action.");
            Check(Extraction.Submit(ref request, 100, location, snapshot, &gear, self, Select, Use) == Start.Blocked,
                "Duplicate request while waiting.");
            Check(selections == i + 1 && actions == i + 1, "Missing or repeated step.");
            Check(pending.Observe(1000, &gear) == ReadinessController.ExtractionResult.Waiting, "Premature completion.");
            Check(pending.Observe(2000, null) == ReadinessController.ExtractionResult.Waiting, "Unloaded slot considered complete.");
            other = gear;
            other.Slot++;
            other.SpiritbondOrCollectability = 100;
            Check(pending.Observe(3000, &other) == ReadinessController.ExtractionResult.Waiting, "Another slot confirmed.");
            gear.SpiritbondOrCollectability = 100;
            Check(!ReadinessController.SameFullPiece(location, snapshot, &gear), "Double extraction accepted.");
            Check(pending.Observe(4000, &gear) == ReadinessController.ExtractionResult.Complete, "Spiritbond reset missed.");
            request = null;
        }
        Check(Extraction.Submit(ref request, 0, location, snapshot, &gear, self, Select, Use) == Start.Blocked,
            "Extracted gear was selected again.");
        gear.SpiritbondOrCollectability = 10000;
        Check(Extraction.Submit(ref request, 0, location, snapshot, &gear, 0, Select, Use) == Start.Blocked,
            "No valid player.");
        Check(Extraction.Submit(ref request, 0, location, snapshot, &other, self, Select, Use) == Start.Blocked,
            "Wrong piece selected.");
        Check(selections == 6 && actions == 6 && request == null, "Invalid request reached the game.");
        allowAction = false;
        Check(Extraction.Submit(ref request, 0, location, snapshot, &gear, self, Select, Use) == Start.ActionDeclined
            && request == null && actions == 7, "Failed action started a false wait.");
        allowAction = true;
        Check(Extraction.Submit(ref request, 0, location, snapshot, &gear, self, Select, Use) == Start.Submitted,
            "Retry did not run both steps.");
        var timeout = request ?? throw new Exception("Missing timeout fixture.");
        Check(timeout.Observe(11999, &gear) == ReadinessController.ExtractionResult.Waiting, "Early timeout.");
        Check(timeout.Observe(12000, &gear) == ReadinessController.ExtractionResult.Unconfirmed, "Unchanged bond at timeout.");
        Check(timeout.Observe(12000, &other) == ReadinessController.ExtractionResult.Unconfirmed, "Wrong slot at timeout.");
        request = null;
        allowSelection = false;
        Check(Extraction.Submit(ref request, 0, location, snapshot, &gear, self, Select, Use) == Start.SlotDeclined
            && selections == 9 && actions == 8 && request == null, "Acted on a rejected selection.");

        var retry = new ReadinessController.ExtractionRecovery();
        var second = new ReadinessController.Slot(InventoryType.Inventory1, 12);
        retry.Failed(location, 100, "Selection declined.");
        Check(retry.Deferred(location, 60099) && !retry.Deferred(second, 60099) && !retry.Deferred(location, 60100),
            "One failure must defer only the affected slot for one minute.");
        retry.Failed(second, 61000, "Action declined.");
        Check(!retry.Waiting(62000), "Retry pause started too early.");
        retry.Failed(location, 63000, "Timed out.");
        Check(retry.Waiting(182999) && !retry.Waiting(183000) && retry.Warning?.Contains("Timed out.") == true,
            "Three failed attempts must leave a warning and wait two minutes.");
        retry.Confirmed();
        Check(retry.Warning == null, "Warning persisted after a confirmed extraction.");
        retry.Failed(second, 190000, "Delayed.");
        retry.Reset();
        Check(!retry.Deferred(second, 190001) && retry.Warning == null, "Disabled extraction retained a failed request.");
        Console.WriteLine("PASS six full slot and action dispatches, verified spiritbond resets, rejections, timeouts and retry limits.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
