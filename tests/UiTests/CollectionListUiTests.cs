using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelHub.UI;

internal static class CollectionListUiTests
{
    public static void Run()
    {
        var io = ImGui.GetIO();
        var previousScale = io.FontGlobalScale;
        try
        {
            foreach (var scale in new[] { 1f, 1.5f, 2f })
            foreach (var width in new[] { 300f, 560f })
            {
                io.FontGlobalScale = scale;
                Vector2 clickPoint = default;
                Vector2 iconCenter = default;
                var selected = 0;

                void DrawIcon(uint _, Vector2 size)
                {
                    iconCenter = ImGui.GetCursorScreenPos() + size / 2;
                    ImGui.Dummy(size);
                }

                void Frame(bool checkLayout = false)
                {
                    ImGui.NewFrame();
                    ImGui.SetNextWindowPos(new(20, 20), ImGuiCond.Always);
                    ImGui.SetNextWindowSize(new Vector2(width, 360) * scale, ImGuiCond.Always);
                    ImGui.Begin("Collection row fixture", ImGuiWindowFlags.NoTitleBar);
                    var top = ImGui.GetCursorScreenPos();
                    var right = top.X + ImGui.GetContentRegionAvail().X;
                    var style = ImGui.GetStyle();
                    var buttonWidth = ImGui.CalcTextSize("View details").X + 2 * style.FramePadding.X;
                    if (CollectionListRow.Draw("collection-row", 1, 1, "Test minion", "Owned · Raid", DrawIcon))
                        selected = 1;
                    var firstHeight = ImGui.GetCursorScreenPos().Y - top.Y;

                    var secondTop = ImGui.GetCursorScreenPos().Y;
                    if (CollectionListRow.Draw("collection-row", 2, 2,
                        "A long localized collection item name for testing line wrapping in a compact collection list",
                        "Ownership unavailable · Source category unavailable", DrawIcon))
                        selected = 2;
                    var secondHeight = ImGui.GetCursorScreenPos().Y - secondTop;
                    clickPoint = new(right - style.CellPadding.X - buttonWidth / 2, iconCenter.Y);

                    if (checkLayout)
                    {
                        var window = ImGui.GetCurrentContext().CurrentWindow;
                        Check(firstHeight <= 40 * scale, $"Collection row was {firstHeight} pixels at scale {scale}.");
                        Check(width > 300 || secondHeight > firstHeight, "Long collection text failed to wrap.");
                        Check(window.ContentSize.X <= window.Size.X + 1 && !window.ScrollbarX, "Collection row overflowed horizontally.");
                    }
                    ImGui.End();
                    ImGui.Render();
                }

                io.AddMousePosEvent(-100, -100);
                Frame();
                Frame();
                Frame(checkLayout: true);
                io.AddMousePosEvent(clickPoint.X, clickPoint.Y);
                Frame();
                io.AddMouseButtonEvent(0, true);
                Frame();
                io.AddMouseButtonEvent(0, false);
                Frame();
                Check(selected == 2, $"The right-side details button did not select row 2 at width {width}, scale {scale}.");
            }
        }
        finally
        {
            io.FontGlobalScale = previousScale;
            io.AddMousePosEvent(-100, -100);
        }
        Console.WriteLine("PASS compact collection rows, wrapped metadata and right-aligned details clicks across widths and scales.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
