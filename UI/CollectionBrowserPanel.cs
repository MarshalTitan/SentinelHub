using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using SentinelCore.UI;
using SentinelHub.Collections;

namespace SentinelHub.UI;

internal sealed class CollectionBrowserPanel(CollectionPreferences settings, Func<CollectionView> view,
    Action refresh, Action save, Action<uint, Vector2>? icon)
{
    private const int PageSize = 20;
    private CollectionView? last;
    private CollectionEntry[] rows = [];
    private string[] expansions = ["All expansions"];
    private string[] categories = ["All acquisition categories"];
    private string search = "";
    private int expansion, category, page;
    private uint selected;
    private (int? Collected, int ConfirmedTotal, int? Remaining) progress;
    private int unconfirmed;
    private static readonly string[] Filters = ["All Minions", "Owned", "Missing", "Favourites"];
    private static readonly string[] Sorts = ["Name", "Expansion", "Acquisition category", "Ownership", "Favourites"];
    private static readonly string[] Markets = ["Any market status", "Tradeable", "Untradeable"];

    public void Draw()
    {
        var current = view();
        var changed = !ReferenceEquals(last, current);
        if (changed)
        {
            if (!ReferenceEquals(last?.Entries, current.Entries))
            {
                var oldExpansion = expansions[expansion];
                var oldCategory = categories[category];
                expansions = ["All expansions", .. current.Entries.Select(e => CollectionQuery.Expansion(e.Patch))
                    .Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
                categories = ["All acquisition categories", .. current.Entries.SelectMany(e => e.Sources).Select(s => s.Category)
                    .Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
                expansion = Math.Max(Array.IndexOf(expansions, oldExpansion), 0);
                category = Math.Max(Array.IndexOf(categories, oldCategory), 0);
            }
            progress = CollectionQuery.Progress(current);
            unconfirmed = current.Entries.Length - progress.ConfirmedTotal;
            last = current;
        }
        if (current.Status.Length > 0) ImGui.TextWrapped(current.Status);
        ImGui.TextWrapped(current.SourceStatus);
        if (ImGui.Button("Refresh minions")) refresh();
        var online = settings.OnlineSources;
        if (ImGui.Checkbox("Fetch FFXIV Collect source data", ref online))
        { settings.OnlineSources = online; save(); }
        if (progress.Collected is int collected)
        {
            var fraction = progress.ConfirmedTotal == 0 ? 0f : (float)collected / progress.ConfirmedTotal;
            ImGui.TextWrapped($"{collected} collected · {progress.ConfirmedTotal} confirmed released · {progress.Remaining} remaining");
            if (progress.ConfirmedTotal > 0)
                ImGui.ProgressBar(fraction, new(-1, 0), $"{fraction:P1} of confirmed entries");
        }
        else ImGui.TextWrapped($"{progress.ConfirmedTotal} confirmed released · character ownership unavailable");
        if (unconfirmed > 0) ImGui.TextWrapped($"{unconfirmed} local entries have unconfirmed release status and are excluded from totals.");

        if (selected != 0)
        {
            if (ImGui.Button("Back to minions")) selected = 0;
            else if (current.Entries.FirstOrDefault(e => e.Id == selected) is { } entry)
            {
                Details(entry, current);
                if (changed) Filter(current);
                return;
            }
            else selected = 0;
        }
        ImGui.TextWrapped("Search by name or acquisition source");
        ImGui.SetNextItemWidth(-1);
        var filterChanged = ImGui.InputText("##minion-search", ref search, 129);
        if (ImGui.CollapsingHeader("Filters and sorting", ImGuiTreeNodeFlags.DefaultOpen))
        {
            var ownership = (int)settings.Filter;
            var sort = (int)settings.Sort;
            var market = (int)settings.Market;
            var persistent = Combo("##minion-ownership", ref ownership, Filters);
            persistent |= Combo("##minion-market", ref market, Markets);
            filterChanged |= Combo("##minion-expansion", ref expansion, expansions);
            filterChanged |= Combo("##minion-category", ref category, categories);
            ImGui.TextUnformatted("Sort by");
            persistent |= Combo("##minion-sort", ref sort, Sorts);
            if (persistent)
            {
                settings.Filter = (CollectionFilter)ownership;
                settings.Sort = (CollectionSort)sort;
                settings.Market = (MarketFilter)market;
                save();
                filterChanged = true;
            }
        }
        if (filterChanged) page = 0;
        if (changed || filterChanged) Filter(current);
        var pages = Math.Max(1, (rows.Length + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 0, pages - 1);
        ImGui.TextWrapped($"{rows.Length} matching minions · page {page + 1}/{pages}");
        ImGui.BeginDisabled(page == 0);
        if (ImGui.SmallButton("Previous")) page--;
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(page + 1 >= pages);
        if (ImGui.SmallButton("Next")) page++;
        ImGui.EndDisabled();
        if (rows.Length == 0) ImGui.TextWrapped("No minions match these filters.");
        for (var i = page * PageSize; i < Math.Min((page + 1) * PageSize, rows.Length); i++)
            Row(rows[i], current);
    }

    private void Filter(CollectionView current) =>
        rows = CollectionQuery.Select(current, settings, search,
            expansion == 0 ? null : expansions[expansion], category == 0 ? null : categories[category]);

    private void Row(CollectionEntry entry, CollectionView current)
    {
        ImGui.PushID((int)entry.Id);
        if (ImGui.BeginTable("minion-row", 2, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableSetupColumn("Icon", ImGuiTableColumnFlags.WidthFixed, 36 * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Minion", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            DrawIcon(entry.Icon, 32);
            ImGui.TableNextColumn();
            ImGui.TextWrapped(entry.Name);
            Ownership(entry, current);
            ImGui.TextWrapped(entry.Sources.FirstOrDefault()?.Category ?? "Source unavailable");
            if (ImGui.SmallButton("View details")) selected = entry.Id;
            ImGui.EndTable();
        }
        ImGui.Separator();
        ImGui.PopID();
    }

    private void Details(CollectionEntry entry, CollectionView current)
    {
        DrawIcon(entry.Icon, 48);
        ImGui.SameLine();
        ImGui.TextWrapped(entry.Name);
        Ownership(entry, current);
        ImGui.TextWrapped(CollectionQuery.Expansion(entry.Patch) + (entry.Patch is null ? "" : $" · Patch {entry.Patch}"));
        ImGui.TextWrapped(entry.Tradeable switch
        {
            true => "Market-board tradeable", false => "Untradeable", _ => "Market status unavailable",
        });
        var favourite = settings.Favourites.Contains(entry.Id);
        if (ImGui.Button(favourite ? "Remove favourite" : "Add favourite"))
        {
            if (favourite) settings.Favourites.Remove(entry.Id);
            else settings.Favourites.Add(entry.Id);
            Filter(current);
            save();
        }
        ImGui.Separator();
        if (entry.Sources.Length == 0) ImGui.TextWrapped("Acquisition information unavailable.");
        foreach (var source in entry.Sources)
        {
            ImGui.TextWrapped($"{source.Category} · {source.Text}");
            ImGui.PushStyleColor(ImGuiCol.Text, SentinelModernPalette.Muted);
            ImGui.TextWrapped(source.Origin);
            ImGui.PopStyleColor();
        }
    }

    private static void Ownership(CollectionEntry entry, CollectionView current)
    {
        var label = current.Owned is null ? "Ownership unavailable" : current.Owned.Contains(entry.Id) ? "Owned"
            : entry.ReleaseConfirmed ? "Missing" : "Release unconfirmed";
        ImGui.PushStyleColor(ImGuiCol.Text, label == "Owned" ? SentinelModernPalette.Teal : SentinelModernPalette.Muted);
        ImGui.TextWrapped(label);
        ImGui.PopStyleColor();
    }

    private void DrawIcon(uint id, float pixels)
    {
        var size = new Vector2(pixels) * ImGuiHelpers.GlobalScale;
        if (icon is null) ImGui.Dummy(size);
        else icon(id, size);
    }

    private static bool Combo(string id, ref int selected, string[] options)
    {
        ImGui.SetNextItemWidth(-1);
        return ImGui.Combo(id, ref selected, options, options.Length);
    }
}
