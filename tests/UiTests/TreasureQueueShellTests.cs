using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.TreasureMaps;
using SentinelHub.UI;

internal static unsafe class TreasureQueueShellTests
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    public static void Run(ImFontPtr font)
    {
        var io = ImGui.GetIO(); var oldSize = io.DisplaySize; var oldScale = io.FontGlobalScale; var cases = 0;
        try
        {
            foreach (var theme in new[] { 1, 2 })
            foreach (var scale in new[] { 1f, 1.2f, 1.5f, 2f }) foreach (var reduced in new[] { false, true })
            {
                io.DisplaySize = new(2400, 1800); io.FontGlobalScale = scale; io.AddMousePosEvent(-100, -100);
                var settings = new HubSettings { Theme = theme };
                settings.TreasureMaps.Enabled = settings.TreasureMaps.FloatingOpen = true;
                var entries = Enumerable.Range(0, 12).Select(i => new TreasureEntry(Guid.NewGuid(), new("Map Owner " + i, 42),
                    new(100, 401, 123456, 987654, "Elpis", 24.2f, 18.5f, []), DateTimeOffset.UtcNow)).ToArray();
                var state = new CharacterTreasureQueue { Entries = entries.ToList() }; settings.TreasureMaps.Characters["0000000000000001"] = state;
                var v = new TreasureView(true, entries, null, false, "", "");
                var reads = 0; var actions = 0; var saves = 0; var motionReads = 0;
                TreasureView View() { reads++; return v; }
                using var window = new TreasureQueueWindow(settings, View, _ => actions++, () => { }, () => saves++, () => font,
                    () => { motionReads++; return reduced; });
                Vector2 minPoint = default, closePoint = default, rootSize = default;
                void Frame(TreasureQueueWindow? target = null, HubSettings? config = null)
                {
                    var active = target ?? window; var cfg = config ?? settings;
                    ImGui.NewFrame(); var context = ImGui.GetCurrentContext();
                    var styles = context.StyleVarStack.Size; var colours = context.ColorStack.Size; var fonts = context.FontStack.Size;
                    active.PreOpenCheck();
                    if (active.IsOpen)
                    {
                        active.PreDraw();
                        Check(ImGui.GetStyle().WindowBorderSize == 0, "Floating window retained its outer border");
                        if (cfg.Theme is 1 or 2)
                        {
                            Check(ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg] == SentinelThemePalette.Canvas, "Floating shell overrides Core Canvas");
                            Check(ImGui.GetStyle().WindowPadding == Vector2.Zero && SentinelModernWindowChrome.HasSingleCustomHeader(active.Flags), "Floating shell lost Core chrome policy");
                        }
                        else Check((active.Flags & ImGuiWindowFlags.NoTitleBar) == 0, "Classic lost its native title bar");
                        // Match WindowHost's single conversion from logical dimensions to native pixels.
                        var requested = active.SizeCondition == ImGuiCond.Always && active.Size is { } next ? next * scale : new Vector2(420, 520) * scale;
                        var constraints = active.SizeConstraints!.Value;
                        ImGui.SetNextWindowSizeConstraints(constraints.MinimumSize * scale, constraints.MaximumSize * scale);
                        ImGui.SetNextWindowPos(new(50, 50), ImGuiCond.Always); ImGui.SetNextWindowSize(requested, ImGuiCond.Always);
                        var open = active.IsOpen;
                        if (ImGui.Begin(TreasureQueueWindow.WindowId, ref open, active.Flags)) active.Draw();
                        rootSize = ImGui.GetWindowSize(); var pos = ImGui.GetWindowPos();
                        minPoint = pos + new Vector2(rootSize.X - 65 * scale, TreasureQueueWindow.HeaderHeight * scale / 2);
                        closePoint = pos + new Vector2(rootSize.X - 29 * scale, TreasureQueueWindow.HeaderHeight * scale / 2);
                        if (cfg.Theme is 1 or 2) Check(!context.CurrentWindow.ScrollbarY, "Core root acquired a scrollbar");
                        ImGui.End(); if (!open) active.IsOpen = false; active.PostDraw();
                    }
                    Check(context.StyleVarStack.Size == styles && context.ColorStack.Size == colours && context.FontStack.Size == fonts, "Core floating shell leaked style/font stacks");
                    ImGui.Render();
                }
                ImGuiWindowPtr Child(string token)
                {
                    var windows = ImGui.GetCurrentContext().Windows;
                    for (var i = 0; i < windows.Size; i++)
                    {
                        var w = windows[i]; var name = Marshal.PtrToStringUTF8((nint)w.Name)!;
                        if (w.Active && name.StartsWith(TreasureQueueWindow.WindowId + "/") && name.Contains(token)) return w;
                    }
                    throw new Exception("Core floating child missing: " + token);
                }
                void Click(Vector2 p, TreasureQueueWindow? target = null, HubSettings? config = null)
                {
                    io.AddMousePosEvent(p.X, p.Y); Frame(target, config); io.AddMouseButtonEvent(0, true); Frame(target, config);
                    io.AddMouseButtonEvent(0, false); Frame(target, config); io.AddMousePosEvent(-100, -100); Frame(target, config);
                }
                Frame(); Frame(); Frame();
                settings.TreasureMaps.FloatingOpacity = .45f;
                settings.TreasureMaps.FloatingCardOpacity = .65f;
                Frame();
                Check(window.BgAlpha == 0f && !window.AllowBackgroundBlur, "Modern transparency left a native opaque background or blur");
                var opacityRoundTrip = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(settings))!; opacityRoundTrip.Normalize();
                Check(opacityRoundTrip.TreasureMaps.FloatingOpacity == .45f, "Floating opacity did not persist");
                Check(opacityRoundTrip.TreasureMaps.FloatingCardOpacity == .65f, "Floating map card opacity did not persist");
                opacityRoundTrip.TreasureMaps.FloatingOpacity = float.NaN; opacityRoundTrip.Normalize();
                Check(opacityRoundTrip.TreasureMaps.FloatingOpacity == 1f, "Invalid opacity did not restore default");
                opacityRoundTrip.TreasureMaps.FloatingOpacity = -1f; opacityRoundTrip.Normalize();
                Check(opacityRoundTrip.TreasureMaps.FloatingOpacity == .2f, "Opacity fell below minimum");
                opacityRoundTrip.TreasureMaps.FloatingCardOpacity = float.NaN; opacityRoundTrip.Normalize();
                Check(opacityRoundTrip.TreasureMaps.FloatingCardOpacity == .85f, "Invalid card opacity did not restore default");
                opacityRoundTrip.TreasureMaps.FloatingCardOpacity = -1f; opacityRoundTrip.Normalize();
                Check(opacityRoundTrip.TreasureMaps.FloatingCardOpacity == .2f, "Card opacity fell below minimum");
                if (theme == 1)
                {
                    var header = Child("##Modern2Header");
                    Check((header.Flags & ImGuiWindowFlags.NoScrollbar) != 0, "Core header scrolls");
                    Check(Math.Abs(header.Size.Y - TreasureQueueWindow.HeaderHeight * scale) <= 1, "Floating header did not shrink");
                    Check(motionReads > 0, "Core shell omitted the system reduced-motion provider");
                }
                var inset = theme == 2 ? 12f * scale : 0;
                var page = Child(theme == 2 ? "##SentinelFloatingContent" : "##Modern2Page");
                if (theme == 2)
                {
                    Check(Math.Abs(page.Pos.Y - 50 - inset - TreasureQueueWindow.HeaderHeight * scale) <= 2,
                        "Obsidian title overlaps the scrolling page.");
                    var savesBefore = saves;
                    Click(new Vector2(50 + rootSize.X - 111 * scale, 50 + 21 * scale));
                    Check(settings.TreasureMaps.FloatingOpacity > .65f && settings.TreasureMaps.FloatingCardOpacity == .65f &&
                        settings.WindowOpacity == 1f && saves == savesBefore + 1, "Title slider failed to persist independent queue opacity.");
                    settings.TreasureMaps.FloatingOpacity = .45f;
                    Frame();
                }
                Check(page.ScrollMax.Y > 0 && !page.ScrollbarX, "Core queue page is not scrollable or overflows horizontally");
                Check(Math.Abs(page.Pos.X - 50 - inset) <= 1 && Math.Abs(page.Size.X + 2 * inset - rootSize.X) <= 1,
                    "Floating queue did not reclaim the full former navigation width");
                var activeWindows = ImGui.GetCurrentContext().Windows;
                for (var i = 0; i < activeWindows.Size; i++)
                {
                    var child = activeWindows[i];
                    var name = Marshal.PtrToStringUTF8((nint)child.Name)!;
                    Check(!(child.Active && name.StartsWith(TreasureQueueWindow.WindowId + "/") && name.Contains("##Modern2Rail")),
                        "Floating queue still created a navigation rail");
                }
                var fullHeight = settings.TreasureMaps.FloatingHeight;
                Click(minPoint);
                Check(settings.TreasureMaps.FloatingCollapsed && Math.Abs(rootSize.Y - TreasureQueueWindow.HeaderHeight * scale) < 1, "Core minimize did not produce a header-only window");
                var before = reads; Frame(); Frame();
                Check(reads == before && settings.TreasureMaps.FloatingHeight == fullHeight, "Minimized shell read queue state or overwrote expanded height");
                var recovered = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(settings))!; recovered.Normalize();
                Check(recovered.TreasureMaps.FloatingCollapsed && recovered.TreasureMaps.FloatingHeight == fullHeight
                    && recovered.TreasureMaps.Characters["0000000000000001"].Entries.Select(e => e.Id).SequenceEqual(entries.Select(e => e.Id)), "Collapse persistence damaged queue/geometry");
                Click(minPoint);
                Check(!settings.TreasureMaps.FloatingCollapsed && Math.Abs(rootSize.Y - fullHeight) < 1, "Core expand did not restore full height");
                var beforeClose = saves; Click(closePoint);
                Check(!window.IsOpen && !settings.TreasureMaps.FloatingOpen && saves == beforeClose + 1, "Core X close did not save exactly once");
                before = reads; Frame(); Frame(); Check(reads == before && actions == 0, "Closed Core shell rendered queue or sent map actions");
                window.OnClose(); Check(saves == beforeClose + 1, "Deferred close saved twice");
                settings.TreasureMaps.FloatingOpen = true; Frame();
                Check(window.IsOpen, "Core queue did not reopen from the shared preference");
                Click(minPoint); settings.Theme = 0; Frame(); Frame();
                Check(window.BgAlpha == .45f && !window.AllowBackgroundBlur, "Classic floating background ignored opacity");
                Check(Math.Abs(rootSize.Y - fullHeight) < 1 && settings.TreasureMaps.FloatingHeight == fullHeight, "Switching to Classic damaged expanded geometry");
                settings.Theme = theme; Frame(); Frame();
                Check(settings.TreasureMaps.FloatingCollapsed && Math.Abs(rootSize.Y - TreasureQueueWindow.HeaderHeight * scale) < 1, "Returning to Modern lost the minimized preference");
                recovered = JsonSerializer.Deserialize<HubSettings>(JsonSerializer.Serialize(settings))!; recovered.Normalize();
                using var reload = new TreasureQueueWindow(recovered, View, _ => actions++, () => { }, () => saves++, () => font);
                before = reads; Frame(reload, recovered); Frame(reload, recovered);
                Check(reads == before && Math.Abs(rootSize.Y - TreasureQueueWindow.HeaderHeight * scale) < 1 && recovered.TreasureMaps.FloatingHeight == fullHeight,
                    "Reloading a minimized shell drew queue data, rescaled the header twice or lost expanded height");
                Click(closePoint, reload, recovered);
                Check(!recovered.TreasureMaps.FloatingOpen && recovered.TreasureMaps.FloatingHeight == fullHeight, "Minimized X close damaged saved geometry");
                cases++;
            }
        }
        finally { io.DisplaySize = oldSize; io.FontGlobalScale = oldScale; io.AddMousePosEvent(-100, -100); }
        Console.WriteLine($"PASS {cases} Core rail-free queue shell full-width canvas/header/page, reduced-motion, native minimize/expand/X, persistence and dormant closed/minimized flows.");
        OpacityControl(font, false);
        OpacityControl(font, true);
    }
    private static void OpacityControl(ImFontPtr font, bool cards)
    {
        var io = ImGui.GetIO(); var oldSize = io.DisplaySize; var oldScale = io.FontGlobalScale;
        try
        {
            io.DisplaySize = new(1000, 760); io.FontGlobalScale = 1f;
            var settings = new TreasureSettings(); var saves = 0;
            var panel = new TreasureMapsPanel(settings, () => TreasureView.Empty, _ => throw new Exception("Opacity attempted a queue action"), () => { }, () => saves++, () => font);
            Vector2 min = default, max = default;
            void Frame()
            {
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(20, 20), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new(440, 240), ImGuiCond.Always);
                ImGui.Begin("Floating opacity control");
                if (cards) panel.DrawCardOpacity(); else panel.DrawOpacity();
                min = ImGui.GetItemRectMin(); max = ImGui.GetItemRectMax();
                ImGui.End(); ImGui.Render();
            }
            io.AddMousePosEvent(-100, -100); Frame(); Frame(); Frame();
            float Value() => cards ? settings.FloatingCardOpacity : settings.FloatingOpacity;
            Check(Value() == (cards ? .85f : 1f) && saves == 0, "Rendering altered default opacity");
            var point = new Vector2((min.X + max.X) / 2, (min.Y + max.Y) / 2);
            io.AddMousePosEvent(point.X, point.Y); Frame();
            io.AddMouseButtonEvent(0, true); Frame();
            Check(Value() is > .5f and < .7f, "Opacity slider did not update live");
            Check(cards ? settings.FloatingOpacity == 1f : settings.FloatingCardOpacity == .85f, "Opacity slider changed the other setting");
            io.AddMouseButtonEvent(0, false); Frame();
            Check(saves == 1, "Opacity slider did not persist after edit exactly once");
            Frame(); Frame(); Check(saves == 1, "Unchanged opacity kept saving");
        }
        finally { io.DisplaySize = oldSize; io.FontGlobalScale = oldScale; io.AddMousePosEvent(-100, -100); }
        Console.WriteLine($"PASS native {(cards ? "card" : "window")} opacity slider updates independently and persists once after editing.");
    }
}
