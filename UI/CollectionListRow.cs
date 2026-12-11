using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace SentinelHub.UI;

internal static class CollectionListRow
{
    public static bool Draw(string tableId, uint id, uint iconId, string name, string summary,
        Action<uint, Vector2>? drawIcon, Vector4? summaryColor = null, string buttonLabel = "View details")
    {
        var scale = ImGuiHelpers.GlobalScale;
        var iconSize = 28 * scale;
        var style = ImGui.GetStyle();
        var detailsWidth = ImGui.CalcTextSize(buttonLabel).X + 2 * style.FramePadding.X;
        var selected = false;
        var inline = ImGui.GetContentRegionAvail().X >= iconSize + detailsWidth + 100 * scale + 6 * style.CellPadding.X;

        ImGui.PushID((int)id);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(style.CellPadding.X, 2 * scale));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(style.ItemSpacing.X, 2 * scale));
        if (ImGui.BeginTable(tableId, inline ? 3 : 2, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableSetupColumn("Icon", ImGuiTableColumnFlags.WidthFixed, iconSize);
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            if (inline) ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthFixed, MathF.Ceiling(detailsWidth));

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (drawIcon is null) ImGui.Dummy(new(iconSize));
            else drawIcon(iconId, new(iconSize));

            ImGui.TableNextColumn();
            ImGui.TextWrapped(name);
            if (summaryColor is { } color) ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextWrapped(summary);
            if (summaryColor.HasValue) ImGui.PopStyleColor();

            if (inline)
            {
                ImGui.TableNextColumn();
                var textHeight = ImGui.GetTextLineHeight() * 2f + 2f * scale;
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, (Math.Max(iconSize, textHeight) - ImGui.GetFontSize()) / 2));
            }
            selected = ImGui.SmallButton(buttonLabel);
            ImGui.EndTable();
        }
        ImGui.Separator();
        ImGui.PopStyleVar(2);
        ImGui.PopID();
        return selected;
    }
}
