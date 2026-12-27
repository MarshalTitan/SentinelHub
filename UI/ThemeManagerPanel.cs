using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Ecosystem;
using static SentinelCore.UI.Obsidian;

namespace SentinelHub.UI;

/// <summary>Edits an isolated copy. Only explicit commands touch the appearance service.</summary>
internal sealed partial class ThemeManagerPanel
{
    private enum Confirm { None, All, Delete, Defaults, ClearSync }
    private static readonly string[] QualityNames = ["Performance", "Balanced", "Quality", "Ultra"];
    private static readonly string[] Sections = ["Plugins", "Presets", "Colours", "Layout", "Motion", "Synchronize"];
    private static readonly string[] PluginLabels = Appearance.Plugins.Select(id => Catalog.Find(id)?.Name ?? id).ToArray();
    private static readonly ThemeSpec LiquidCrystal = ThemeSpec.LiquidCrystal;
    private readonly HashSet<string> targets = new(StringComparer.Ordinal);
    private ThemeSpec? baseline;
    private ThemeSpec sample = null!;
    private string presetName = "", message = "";
    private string? saved;
    private int section;
    internal ThemeManagerPanel(int initialSection = 0) => section = Math.Clamp(initialSection, 0, Sections.Length - 1);
    private Confirm pending;
    private bool alerts = true;
    private int item = 2;
    private string? selectionSummary;
    private static float Width => Math.Max(1, ImGui.GetContentRegionAvail().X);

    private void Select(ThemeSpec value, string? savedName = null)
    {
        sample = value with { };
        saved = savedName;
        presetName = savedName ?? "";
        pending = Confirm.None;
        message = "";
    }

    private static ThemeSpec Applied(int local)
    {
        if (Appearance.Global is { } global) return global;
        if (Appearance.Managed) return Appearance.Current;
        foreach (var builtIn in ThemeSpec.BuiltIns)
            if ((int)builtIn.Kind == local) return builtIn;
        return ThemeSpec.BuiltIns[2];
    }

    internal void PreviewLiquidCrystal(int local)
    {
        baseline = Applied(local) with { };
        Select(LiquidCrystal);
        targets.Clear();
        selectionSummary = null;
    }

    internal void Draw(int local)
    {
        var current = Applied(local);
        if (baseline == null || baseline != current && sample == baseline)
        {
            baseline = current with { };
            Select(current);
        }
        ImGui.PushID("SentinelThemeManager");
        try
        {
            ImGui.TextUnformatted("Theme Manager");
            if(section!=5 && FullButton("Synchronize settings"))OpenSync();
            ImGui.Separator();
            if (baseline != current)
                ImGui.TextWrapped("Your active theme changed. Cancel to load it or continue editing this preview.");
            if (sample == LiquidCrystal)
                ImGui.TextWrapped("Liquid Crystal matches Prism’s blue glass and bright highlights. Plugin windows can use it without Prism.");
            else if (FullButton("Preview Liquid Crystal"))
                PreviewLiquidCrystal(local);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##Design", sample.Name))
            {
                try
                {
                    Choices(ThemeSpec.BuiltIns, false);
                    if (Appearance.Presets.Count > 0)
                    {
                        ImGui.Separator();
                        ImGui.TextDisabled("Custom presets");
                        Choices(Appearance.Presets, true);
                    }
                }
                finally { ImGui.EndCombo(); }
            }

            // Keep the preview visible beside the editor when horizontal space permits.
            bool split = Width >= 48 * ImGui.GetFontSize();
            if (split && ImGui.BeginTable("##Designer", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.NoSavedSettings))
            {
                try
                {
                    ImGui.TableNextColumn();
                    PreviewAndActions(local, current);
                    ImGui.TableNextColumn();
                    Designer();
                }
                finally { ImGui.EndTable(); }
            }
            else
            {
                PreviewAndActions(local, current);
                Designer();
            }
            ImGui.Separator();
        }
        finally { ImGui.PopID(); }
    }

    private void Choices(IReadOnlyList<ThemeSpec> choices, bool custom)
    {
        ImGui.PushID(custom ? 1 : 0);
        for (int i = 0; i < choices.Count; i++)
        {
            var value = choices[i];
            ImGui.PushID(i);
            if (ImGui.Selectable(value.Name, sample == value)) Select(value, custom ? value.Name : null);
            ImGui.PopID();
        }
        ImGui.PopID();
    }

    private void PreviewAndActions(int local, ThemeSpec current)
    {
        Preview();
        if (sample != baseline) ImGui.TextWrapped("Preview only. Apply to keep this appearance.");
        if (Appearance.Overrides.ContainsKey("SentinelHub"))
            ImGui.TextWrapped("Hub is using a plugin override. Restore it under Plugins to follow the global theme.");
        if (section==5)
        {
            ImGui.TextWrapped("Only checked fields will be applied. Choose plugins below for individual overrides.");
            if(FullButton("Cancel preview")) { baseline=current with {}; Select(current); }
            if(message.Length>0)ImGui.TextWrapped(message);
            return;
        }
        var width = (Width - ImGui.GetStyle().ItemSpacing.X * 2) / 3;
        if (ImGui.Button("Apply", new Vector2(width, 0))) Apply(local, false);
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(width, 0)))
        {
            baseline = current with { };
            Select(current);
            targets.Clear();
            selectionSummary = null;
        }
        ImGui.SameLine();
        if (ImGui.Button("Reset", new Vector2(width, 0))) Select(ThemeSpec.BuiltIns[2]);
        ImGui.TextWrapped("Apply updates the global theme and keeps plugin overrides. Reset previews Obsidian.");
        if (FullButton("Apply to All Plugins")) pending = Confirm.All;
        if (pending == Confirm.All && ConfirmAction("Replace themes and reset field sync? "+OverridesChanged(LookField.All,true)))
            Apply(local, true);
        if (message.Length > 0) ImGui.TextWrapped(message);
    }

    private static bool FullButton(string label) => ImGui.Button(label, new Vector2(-1, 0));

    private bool ConfirmAction(string prompt)
    {
        ImGui.TextWrapped(prompt);
        var width = (Width - ImGui.GetStyle().ItemSpacing.X) / 2;
        bool yes = ImGui.Button("Confirm", new Vector2(width, 0));
        ImGui.SameLine();
        if (ImGui.Button("Back", new Vector2(width, 0)) || yes) pending = Confirm.None;
        return yes;
    }

    internal void Apply(int local, bool all)
    {
        pending = Confirm.None;
        if (!Appearance.Apply(sample with { }, all)) { message = "Could not save this theme. Check your preset and try again."; return; }
        baseline = Applied(local) with { };
        sample = baseline with { };
        message = all ? "Applied to all plugins." : "Global theme applied. Individual overrides retained.";
    }

    private void Designer()
    {
        ImGui.TextUnformatted("Customize");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##Section", ref section, Sections, Sections.Length))
        {
            pending = Confirm.None;
            message = "";
        }
        switch (section)
        {
            case 0: Plugins(); break;
            case 1: Presets(); break;
            case 2: Colours(); break;
            case 3: Layout(); break;
            case 4: Motion(); break;
            case 5: SyncEditor(); break;
        }
    }

    private void Plugins()
    {
        ImGui.TextWrapped("Check one or more plugins to override their appearance or return them to the global theme.");
        selectionSummary ??= $"{targets.Count} selected";
        ImGui.TextUnformatted(selectionSummary);
        ImGui.BeginDisabled(targets.Count == 0);
        if (FullButton("Apply to selected"))
            message = Appearance.Assign(sample with { }, targets) ? "Applied to the selected plugins." : "Could not save overrides.";
        if (FullButton("Restore selected to global"))
            message = Appearance.Restore(targets) ? "Selected plugins now follow the global theme." : "Could not restore these plugins.";
        if (FullButton("Clear selection")) { targets.Clear(); selectionSummary = null; }
        ImGui.EndDisabled();
        ImGui.Separator();
        var ids = Appearance.Plugins;
        var overrides = Appearance.Overrides;
        for (int i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            bool selected = targets.Contains(id);
            ImGui.PushID(i);
            if (ObsidianStyle.Checkbox(PluginLabels[i], ref selected))
            {
                if (selected) targets.Add(id); else targets.Remove(id);
                selectionSummary = null;
            }
            if (overrides.TryGetValue(id, out var assigned))
            {
                if (FullButton(assigned.Name)) Select(assigned);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Preview this plugin override");
            }
            ImGui.PopID();
        }
    }

    private void Presets()
    {
        ImGui.TextWrapped("Use a unique name for a new preset. Select a saved preset above to edit, rename or delete it.");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##PresetName", "Preset name", ref presetName, 41)) pending = Confirm.None;
        if (FullButton("Save as new preset")) Save(false);
        if (FullButton("Duplicate"))
        {
            string stem = sample.Name[..Math.Min(sample.Name.Length, 27)].TrimEnd();
            for (int i = 1; i <= Appearance.Presets.Count + 1; i++)
            {
                presetName = stem + (i == 1 ? " copy" : $" copy {i}");
                if (!Used(presetName)) break;
            }
            Save(false);
        }
        if (saved != null)
        {
            if (FullButton("Update or rename")) Save(true);
            if (FullButton("Delete preset")) pending = Confirm.Delete;
            if (pending == Confirm.Delete && ConfirmAction("Delete this saved preset?"))
            {
                if (Appearance.DeletePreset(saved)) { Select(baseline!); message = "Preset deleted."; }
                else message = "Could not delete this preset.";
            }
        }
        ImGui.Separator();
        ImGui.TextWrapped("Share cosmetic settings only. Imported themes open as a preview.");
        if (FullButton("Copy theme JSON"))
        {
            try { ImGui.SetClipboardText(sample.Export()); message = "Theme copied."; }
            catch { message = "Could not copy this theme."; }
        }
        if (FullButton("Import from clipboard"))
        {
            try
            {
                if (ThemeSpec.TryImport(ImGui.GetClipboardText(), out var imported))
                {
                    Select(imported);
                    presetName = imported.Name;
                    message = "Preview loaded. Choose Save as new preset to keep it.";
                }
                else message = "Invalid theme. Copy a complete Sentinel theme export.";
            }
            catch { message = "Could not read the clipboard."; }
        }
        ImGui.Separator();
        if (FullButton("Restore factory defaults")) pending = Confirm.Defaults;
        if (pending == Confirm.Defaults && ConfirmAction("Clear all custom presets and overrides and return to Obsidian?"))
        {
            if (Appearance.FactoryReset())
            {
                baseline = null;
                targets.Clear();
                selectionSummary = null;
                Select(ThemeSpec.BuiltIns[2]);
            }
            else message = "Factory reset failed.";
        }
    }

    private static bool Used(string name) => ThemeSpec.BuiltIns.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ||
        Appearance.Presets.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private void Save(bool update)
    {
        var name = presetName.Trim();
        if (name.Length == 0 || name.Contains('#') || name.Any(char.IsControl) ||
            ((!update || !string.Equals(name, saved, StringComparison.OrdinalIgnoreCase)) && Used(name)))
        {
            message = "Choose a unique name without # or control characters.";
            return;
        }
        var copy = sample with { Name = name };
        if (Appearance.SavePreset(copy, update ? saved : null))
        {
            Select(copy, name);
            message = "Preset saved. Apply it when ready.";
        }
        else message = "Could not save this preset. Check the name and available space.";
    }

    private static uint Pick(string label, uint rgb)
    {
        var colour = new Vector3((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255) / 255f;
        if (!ImGui.ColorEdit3(label, ref colour, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoOptions)) return rgb;
        static uint Byte(float channel) => (uint)Math.Clamp((int)MathF.Round(channel * 255f), 0, 255);
        return Byte(colour.X) << 16 | Byte(colour.Y) << 8 | Byte(colour.Z);
    }

    private ThemeSpec? lastContrast;
    private string ratios = "";
    private bool lowContrast;
    private void Colours()
    {
        if (lastContrast != sample)
        {
            var card = ThemeSpec.Contrast(sample.Text, sample.Card);
            var canvas = ThemeSpec.Contrast(sample.Text, sample.Background);
            var muted = ThemeSpec.Contrast(sample.Subtext, sample.Card);
            var selected = ThemeSpec.Contrast(sample.Text, sample.Selected);
            var heading = ThemeSpec.Contrast(sample.Header, sample.Card);
            lowContrast = Math.Min(Math.Min(card, canvas), Math.Min(muted, selected)) < 4.5 || heading < 3;
            ratios = $"Contrast   ·   Card {card:F1}   ·   Background {canvas:F1}   ·   Secondary {muted:F1}   ·   Selection {selected:F1}   ·   Header {heading:F1}";
            lastContrast = sample with { };
        }
        ImGui.TextWrapped(ratios);
        if (lowContrast) ImGui.TextWrapped("Low contrast. Aim for 4.5 or more on body text and 3 or more on large headings.");
        ImGui.TextWrapped("Estimates use solid colours. Check readability over bright scenery too.");
        bool grid = Width >= 27 * ImGui.GetFontSize() &&
            ImGui.BeginTable("##Swatches", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.NoSavedSettings);
        try
        {
            uint Swatch(string label, uint colour)
            {
                if (grid) ImGui.TableNextColumn();
                return Pick(label, colour);
            }
            sample.Accent = Swatch("Primary accent", sample.Accent);
            sample.Secondary = Swatch("Secondary accent", sample.Secondary);
            sample.Background = Swatch("Window", sample.Background);
            sample.Card = Swatch("Cards", sample.Card);
            sample.Sidebar = Swatch("Sidebar", sample.Sidebar);
            sample.Header = Swatch("Headings", sample.Header);
            sample.Text = Swatch("Primary text", sample.Text);
            sample.Subtext = Swatch("Secondary text", sample.Subtext);
            sample.Border = Swatch("Borders", sample.Border);
            sample.Hover = Swatch("Hover", sample.Hover);
            sample.Selected = Swatch("Selection", sample.Selected);
            sample.Progress = Swatch("Progress", sample.Progress);
            sample.Toggle = Swatch("Toggles", sample.Toggle);
            sample.Success = Swatch("Success", sample.Success);
            sample.Warning = Swatch("Warning", sample.Warning);
            sample.Error = Swatch("Error", sample.Error);
        }
        finally { if (grid) ImGui.EndTable(); }
    }

    private static float Adjust(string label, float value, float min = 0, float max = 1)
    {
        ImGui.PushID(label);
        ImGui.TextUnformatted(label);
        ImGui.SetNextItemWidth(-1);
        ImGui.SliderFloat("##Value", ref value, min, max, "%.2f", ImGuiSliderFlags.AlwaysClamp);
        ImGui.PopID();
        return float.IsFinite(value) ? Math.Clamp(value, min, max) : min;
    }

    private static bool Toggle(string label, bool value)
    {
        ObsidianStyle.Checkbox(label, ref value);
        return value;
    }

    private void Layout()
    {
        ImGui.TextUnformatted("Visual quality");
        int quality = (int)sample.Quality;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##Quality", ref quality, QualityNames, QualityNames.Length)) sample.Quality = (ThemeQuality)quality;
        ImGui.TextWrapped(sample.Effects ? "Lightweight glass uses layered surfaces and highlights." :
            "Performance uses solid surfaces with minimal effects.");
        var backdrop=Percent("Background opacity",sample.BackgroundOpacity??1,20,100);
        if(backdrop!=(sample.BackgroundOpacity??1))sample.BackgroundOpacity=backdrop;
        var compact=Toggle("Compact navigation",sample.CompactNavigation??false);
        if(compact!=(sample.CompactNavigation??false))sample.CompactNavigation=compact;
        sample.InterfaceScale=Adjust("Interface scale",sample.InterfaceScale,.8f,1.3f);
        sample.WindowOpacity = Adjust("Window opacity", sample.WindowOpacity, .35f);
        sample.CardOpacity = Adjust("Card opacity", sample.CardOpacity, .35f);
        sample.Dimming = Adjust("Background dimming", sample.Dimming);
        sample.Glass = Adjust("Glass intensity", sample.Glass);
        sample.Blur = Adjust("Frost diffusion", sample.Blur);
        sample.Radius = Adjust("Corner rounding", sample.Radius, 0, 24);
        sample.BorderWidth = Adjust("Border thickness", sample.BorderWidth, .5f, 4);
        sample.Shadow = Adjust("Shadow strength", sample.Shadow);
        sample.Glow = Adjust("Glow intensity", sample.Glow);
        sample.IconScale = Adjust("Icon size", sample.IconScale, .8f, 1.3f);
        sample.TextScale = Adjust("Text size", sample.TextScale, .8f, 1.3f);
        sample.HeaderScale = Adjust("Header size", sample.HeaderScale, .8f, 1.3f);
        sample.SidebarScale = Adjust("Sidebar width", sample.SidebarScale, .8f, 1.3f);
        sample.Spacing = Adjust("Card spacing", sample.Spacing, .8f, 1.3f);
        sample.Compact = Toggle("Compact spacing", sample.Compact);
    }

    private void Motion()
    {
        sample.ReducedMotion = Toggle("Reduced motion", sample.ReducedMotion);
        sample.Animations = Toggle("Enable animations", sample.Animations);
        if (!sample.Motion) ImGui.TextWrapped("Animations are off for these settings.");
        sample.Speed = Adjust("Animation speed", sample.Speed, .25f, 3);
        sample.HoverMotion = Toggle("Hover transitions", sample.HoverMotion);
        sample.SidebarMotion = Toggle("Sidebar transitions", sample.SidebarMotion);
        sample.ToggleMotion = Toggle("Toggle animations", sample.ToggleMotion);
        sample.ProgressMotion = Toggle("Progress animations", sample.ProgressMotion);
    }

    private void Preview()
    {
        float width = Width;
        float unit = Math.Max(.05f, Math.Min(width / 520f, ImGui.GetFontSize() / 19));
        unit*=Math.Min(sample.InterfaceScale,1.05f);
        float w = width / unit;
        float rail = (sample.CompactNavigation==false ? 108 : 68) * sample.SidebarScale;
        float gap = (sample.Compact ? 10 : 16) * sample.Spacing;
        var c = new ObsidianCanvas(ImGui.GetCursorScreenPos(), unit, w, 279);
        // Reserve the entire preview before drawing any widgets. The inner hit
        // areas affect only this example, never the user's queue or equipment.
        ImGui.Dummy(new(width, c.Height * unit));
        if (!ImGui.IsItemVisible()) return;
        var after = ImGui.GetCursorScreenPos();
        using var preview = Appearance.Preview(sample);
        using var opacity = SentinelWindowOpacity.PushForeground(1f);
        ImGui.PushID("##ThemePreview");
        try
        {
            c.Fill(1, 1, w - 2, 277, 0x141618, 14, passive: true);
            c.Fill(2, 2, rail, 275, 0x0e0f11, 12, passive: true);
            c.Edge(1, 1, w - 2, 277);
            c.Icon(ObsidianIcon.Crest, rail / 2, 34, 40, Mint);
            c.Fill(7, 73, rail - 11, 50, 0x15442f, 9);
            c.Icon(ObsidianIcon.Grid, rail / 2, 98, 26, Mint);
            c.Icon(ObsidianIcon.Layers, rail / 2, 162, 26, Silver);
            c.Icon(ObsidianIcon.Gear, rail / 2, 236, 26, Silver);
            float left = rail + gap;
            float body = w - left - gap;
            c.Text("Dashboard", left, 30, 26, body - 140, bold: true);
            c.Text("PREVIEW", left + body - 135, 30, 16, 131, Silver, align: 1);
            var card = c.At(left, 58, body, 145);
            card.Card("Readiness", ObsidianIcon.Shield, reserve: 72, head: 52);
            card.Toggle(body - 67, 26, alerts);
            if (card.Hit("Alerts", body - 74, 2, 70, 46)) alerts = !alerts;
            card.Text("Equipment", 19, 81, 19, body - 192);
            card.Meter(20, 117, body - 206, item * .25f, Mint);
            if (card.Button("Next", "Refresh", body - 170, 75, 152, 49, ObsidianIcon.History, Mint))
                item = item % 4 + 1;
            var notice = c.At(left, 203 + gap, body, 60 - gap);
            notice.Fill(0, 0, notice.Width, notice.Height, Panel, 10, passive: true);
            notice.Edge(0, 0, notice.Width, notice.Height);
            notice.Icon(ObsidianIcon.Bell, 27, notice.Height / 2, 23, alerts ? Mint : Silver);
            notice.Text(alerts ? "Party ready" : "Alerts paused", 53, notice.Height / 2, 19, body - 63, alerts ? Ink : Silver);
        }
        finally
        {
            ImGui.PopID();
            ImGui.SetCursorScreenPos(after);
        }
    }
}
