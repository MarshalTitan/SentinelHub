using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace SentinelHub.UI;

internal static class CollectionListRow
{
    private const string DetailsLabel = "View details";

    public static bool Draw(string tableId, uint id, uint iconId, string name, string summary,
        Action<uint, Vector2>? drawIcon, Vector4? summaryColor = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var iconSize = 28 * scale;
        var style = ImGui.GetStyle();
        var detailsWidth = ImGui.CalcTextSize(DetailsLabel).X + 2 * style.FramePadding.X;
        var selected = false;

        ImGui.PushID((int)id);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(style.CellPadding.X, 2 * scale));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(style.ItemSpacing.X, 2 * scale));
        if (ImGui.BeginTable(tableId, 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableSetupColumn("Icon", ImGuiTableColumnFlags.WidthFixed, iconSize);
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthFixed, MathF.Ceiling(detailsWidth));

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (drawIcon is null) ImGui.Dummy(new(iconSize));
            else drawIcon(iconId, new(iconSize));

            ImGui.TableNextColumn();
            ImGui.TextWrapped(name);
            if (summaryColor is { } color) ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextWrapped(summary);
            if (summaryColor.HasValue) ImGui.PopStyleColor();

            ImGui.TableNextColumn();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, (iconSize - ImGui.GetFontSize()) / 2));
            selected = ImGui.SmallButton(DetailsLabel);
            ImGui.EndTable();
        }
        ImGui.Separator();
        ImGui.PopStyleVar(2);
        ImGui.PopID();
        return selected;
    }
}
