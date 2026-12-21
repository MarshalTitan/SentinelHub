using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Readiness;

namespace SentinelHub.UI;

internal sealed class ReadinessPanel(ReadinessSettings settings, ReadinessController? controller, Action save)
{
    private static readonly (ReadinessContent Content, string Label)[] Contents =
    [
        (ReadinessContent.OpenWorld, "Open world encounters"), (ReadinessContent.Dungeon, "Dungeons"),
        (ReadinessContent.Trial, "Trials"), (ReadinessContent.NormalRaid, "Normal raids"),
        (ReadinessContent.Alliance, "Alliance raids"), (ReadinessContent.Extreme, "Extreme trials"),
        (ReadinessContent.Savage, "Savage raids"), (ReadinessContent.Ultimate, "Ultimate raids"),
        (ReadinessContent.DeepDungeon, "Deep dungeons"), (ReadinessContent.Other, "Other battle content"),
    ];

    public void Draw()
    {
        if (ImGui.CollapsingHeader("Character checks", ImGuiTreeNodeFlags.DefaultOpen))
        {
            foreach (var check in ReadinessPolicy.Checks)
            {
                ImGui.PushID((int)check);
                var rule = settings.Rule(check);
                var label = ReadinessPolicy.Label(check);
                if (ImGui.TreeNode(label))
                {
                    DrawActions(check);
                    if (Toggle("Enable reminder", rule.Enabled, out var enabled)) { rule.Enabled = enabled; Changed(); }
                    if (Toggle("Suppress notifications during combat", rule.QuietInCombat, out var quiet))
                    { rule.QuietInCombat = quiet; Changed(); }
                    if (rule.Enabled) DrawReading(check);
                    DrawCheckSettings(check);
                    ImGui.TreePop();
                }
                else if (rule.Enabled) DrawReading(check);
                ImGui.PopID();
            }
        }
        if (ImGui.CollapsingHeader("Notifications"))
        {
            if (ImGui.Button("Preview notifications")) controller?.ShowPreview();
            WindowOptions(settings.Window, "Notification window");
            SetFloat("Notification opacity", settings.CardOpacity, .2f, 1, v => settings.CardOpacity = v);
            SetInt("Maximum visible", settings.MaxVisible, 1, 7, v => settings.MaxVisible = v);
            SetInt("Duration (seconds)", settings.AlertSeconds, 3, 120, v => settings.AlertSeconds = v);
            if (Toggle("Show icons", settings.Icons, out var icons)) { settings.Icons = icons; Changed(); }
            Colour("Notification colour", settings.CardColour, v => settings.CardColour = v);
            Colour("Warning colour", settings.WarningColour, v => settings.WarningColour = v);
            Colour("Critical colour", settings.CriticalColour, v => settings.CriticalColour = v);
            ImGui.TextWrapped("Sound follows your system notification volume.");
        }
        if (ImGui.CollapsingHeader("Party Readiness", ImGuiTreeNodeFlags.DefaultOpen)) DrawParty();
    }

    internal void DrawActions(ReadinessCheck check)
    {
        switch (check)
        {
            case ReadinessCheck.Repair:
                Set("Auto Repair All · equipped gear", settings.AutoRepair, v => settings.AutoRepair = v);
                if (settings.AutoRepair)
                {
                    var trigger = settings.RepairAtCritical ? 1 : 0;
                    ImGui.TextWrapped("Repair when a piece reaches");
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.Combo("##RepairTrigger", ref trigger,
                        [$"Warning ({settings.RepairWarning}%)", $"Critical ({settings.RepairCritical}%)"], 2))
                    { settings.RepairAtCritical = trigger == 1; Changed(); }
                    ImGui.TextWrapped("Carry one Grade 8 Dark Matter per damaged piece you can repair. Out of combat only. Critical repairs can run between casts, outside sanctuaries too.");
                }
                break;
            case ReadinessCheck.Materia:
                Set("Auto Extract Materia", settings.AutoExtract, v => settings.AutoExtract = v);
                if (settings.AutoExtract)
                {
                    ImGui.TextWrapped("Extracts at 100% spiritbond without the extraction window. Waits through combat, duties, queues, fishing, gathering and crafting.");
                    Set("Sanctuaries only", settings.ExtractSanctuaryOnly, v => settings.ExtractSanctuaryOnly = v);
                    SetInt("Idle seconds before extraction", settings.ExtractIdleSeconds, 2, 120, v => settings.ExtractIdleSeconds = v);
                    Set("Include saddlebags", settings.ExtractSaddlebags, v => settings.ExtractSaddlebags = v);
                    if (settings.ExtractSaddlebags)
                    {
                        Set("Open saddlebag automatically", settings.AutoOpenSaddlebag, v => settings.AutoOpenSaddlebag = v);
                        ImGui.TextWrapped(settings.AutoOpenSaddlebag
                            ? "Checks storage once after login or enabling this option. Keep two slots free while gear moves out and back."
                            : "Checks storage when you open it. Leave it open with two free inventory slots until the gear returns.");
                    }
                }
                break;
            case ReadinessCheck.Food:
                Set("Auto Food", settings.AutoFood, v => settings.AutoFood = v);
                if (settings.AutoFood)
                {
                    ImGui.TextWrapped("Eat anywhere outside combat when Well Fed is missing or under two minutes.");
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.BeginCombo("##Meal", controller?.MealName() ?? "Choose food from inventory"))
                    {
                        if (ImGui.Selectable("None", settings.FoodItemId == 0))
                        { settings.FoodItemId = 0; Changed(); }
                        var meals = controller?.Meals() ?? [];
                        if (meals.Length == 0) ImGui.TextWrapped("No meals available.");
                        foreach (var meal in meals)
                            if (ImGui.Selectable(meal.Label, meal.Id == settings.FoodItemId && meal.Hq == settings.FoodHq))
                            { settings.FoodItemId = meal.Id; settings.FoodHq = meal.Hq; Changed(); }
                        ImGui.EndCombo();
                    }
                }
                break;
            case ReadinessCheck.Stance:
                Set("Auto Tank Stance", settings.AutoStance, v => settings.AutoStance = v);
                if (settings.AutoStance)
                {
                    Set("I am the main tank", settings.MainTank, v =>
                    {
                        settings.MainTank = v;
                        if (v) settings.StanceOffTank = false;
                    });
                    ImGui.TextWrapped(settings.MainTank
                        ? "Restores stance in the open world, after level sync and in combat. Content and other-tank filters apply only to reminders."
                        : "Paused until you select Main Tank.");
                }
                break;
            default: return;
        }
        if (check == ReadinessCheck.Materia && controller?.ExtractionWarning is { } warning)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ColourFor(ReadinessSeverity.Warning, settings));
            ImGui.TextWrapped(warning);
            ImGui.PopStyleColor();
        }
        if (controller?.ActionNote(check) is { } status)
        {
            var colour = check != ReadinessCheck.Materia ? SentinelThemePalette.Teal
                : controller.ExtractionPaused ? ColourFor(ReadinessSeverity.Warning, settings) : SentinelThemePalette.Muted;
            ImGui.PushStyleColor(ImGuiCol.Text, colour);
            ImGui.TextWrapped(status);
            ImGui.PopStyleColor();
        }
        ImGui.Separator();
    }

    private void DrawReading(ReadinessCheck check)
    {
        var reading = controller is null ? ReadinessInventory.Unavailable(check) : controller.Readings[(int)check];
        var summary = reading.Severity switch
        {
            ReadinessSeverity.Warning => "Warning · " + reading.Text,
            ReadinessSeverity.Critical => "Critical · " + reading.Text,
            _ => reading.Text,
        };
        ImGui.PushStyleColor(ImGuiCol.Text, ColourFor(reading.Severity, settings));
        ImGui.TextWrapped(summary);
        ImGui.PopStyleColor();
        if (reading.Detail is { Length: > 0 }) ImGui.TextWrapped(reading.Detail);
    }

    private void DrawCheckSettings(ReadinessCheck check)
    {
        switch (check)
        {
            case ReadinessCheck.Repair:
                SetInt("Warning condition percent", settings.RepairWarning, 1, 100, v => settings.RepairWarning = v);
                SetInt("Critical condition percent", settings.RepairCritical, 1, settings.RepairWarning, v => settings.RepairCritical = v);
                Set("Warn for broken equipment", settings.RepairBroken, v => settings.RepairBroken = v);
                Set("Warn when entering duties with low condition", settings.RepairOnDuty, v => settings.RepairOnDuty = v);
                Set("Warn when condition crosses a threshold", settings.RepairOnLow, v => settings.RepairOnLow = v);
                break;
            case ReadinessCheck.Food:
                Set("Warn when food is missing", settings.FoodMissing, v => settings.FoodMissing = v);
                Set("Warn as food expires", settings.FoodExpiring, v => settings.FoodExpiring = v);
                SetInt("Expiration warning (minutes)", settings.FoodMinutes, 1, 30, v => settings.FoodMinutes = v);
                Set("Warn on duty entry", settings.FoodOnDuty, v => settings.FoodOnDuty = v);
                Set("Warn on ready check", settings.FoodOnReadyCheck, v => settings.FoodOnReadyCheck = v);
                Set("Warn on countdown", settings.FoodOnCountdown, v => settings.FoodOnCountdown = v);
                Content(settings.FoodContent, v => settings.FoodContent = v);
                break;
            case ReadinessCheck.Stance:
                Set("Warn on duty entry", settings.StanceOnDuty, v => settings.StanceOnDuty = v);
                Set("Warn when stance is removed", settings.StanceRemoved, v => settings.StanceRemoved = v);
                Set("Warn on combat entry", settings.StanceOnCombat, v => settings.StanceOnCombat = v);
                Set("Suppress when another tank has stance", settings.StanceOtherTank, v => settings.StanceOtherTank = v);
                Set("I am intentionally off-tanking", settings.StanceOffTank, v => settings.StanceOffTank = v);
                Content(settings.StanceContent, v => settings.StanceContent = v);
                break;
            case ReadinessCheck.Inventory:
                SetInt("Free slots warning", settings.BagWarning, 1, 100, v => settings.BagWarning = v);
                break;
            case ReadinessCheck.Armoury:
                SetInt("Free slots warning per category", settings.ArmouryWarning, 1, 20, v => settings.ArmouryWarning = v);
                break;
        }
    }

    private void DrawParty()
    {
        var party = settings.Party;
        Set("Enable Party Readiness", party.Enabled, v => party.Enabled = v);
        ImGui.BeginDisabled(!party.Enabled);
        if (ImGui.Button("Open Party Readiness")) controller?.OpenParty();
        Set("Show on duty entry", party.OnDuty, v => party.OnDuty = v);
        Set("Show on ready check", party.OnReadyCheck, v => party.OnReadyCheck = v);
        Set("Show on countdown", party.OnCountdown, v => party.OnCountdown = v);
        Set("Show when a member loses food", party.OnFoodLost, v => party.OnFoodLost = v);
        Set("Auto-show only when someone is missing food", party.OnlyWhenMissing, v => party.OnlyWhenMissing = v);
        Set("Auto-hide when everyone is ready", party.HideWhenReady, v => party.HideWhenReady = v);
        Set("Auto-hide after a delay", party.AutoHide, v => party.AutoHide = v);
        if (party.AutoHide) SetInt("Auto-hide delay (seconds)", party.Seconds, 5, 180, v => party.Seconds = v);
        Set("Show only members needing food", party.OnlyMissingRows, v => party.OnlyMissingRows = v);
        Set("Include members with expiring food", party.IncludeExpiring, v => party.IncludeExpiring = v);
        Set("Show remaining duration", party.ShowTime, v => party.ShowTime = v);
        Set("Show tank stance", party.ShowStance, v => party.ShowStance = v);
        Set("Include yourself", party.IncludeSelf, v => party.IncludeSelf = v);
        WindowOptions(party.Window, "Party window");
        ImGui.EndDisabled();
    }

    private void Content(ReadinessContent current, Action<ReadinessContent> set)
    {
        if (!ImGui.TreeNode("Reminder content types")) return;
        foreach (var (flag, label) in Contents)
            if (Toggle(label, (current & flag) != 0, out var selected))
            {
                current = selected ? current | flag : current & ~flag;
                set(current);
                Changed();
            }
        ImGui.TreePop();
    }

    private void WindowOptions(ReadinessWindowOptions window, string key)
    {
        ImGui.PushID(key);
        SetFloat("Window scale", window.Scale, .7f, 1.5f, v => window.Scale = v);
        SetFloat("Background opacity", window.BackgroundOpacity, .2f, 1, v => window.BackgroundOpacity = v);
        Set("Lock window position", window.Locked, v => window.Locked = v);
        Set("Play notification sound", window.Sound, v => window.Sound = v);
        if (window.Sound)
        {
            var tone = (int)window.Tone;
            ImGui.TextUnformatted("Sound");
            ImGui.SetNextItemWidth(-1);
            if (ImGui.Combo("##Sound", ref tone, ["Information", "Warning", "Critical"], 3))
            { window.Tone = (ReadinessSound)tone; Changed(); }
        }
        ImGui.PopID();
    }

    private void Set(string label, bool value, Action<bool> set)
    {
        if (Toggle(label, value, out var changed)) { set(changed); Changed(); }
    }

    private static bool Toggle(string label, bool value, out bool result)
    {
        result = value;
        if (ObsidianStyle.Active) return ObsidianStyle.Checkbox(label, ref result);
        var changed = ImGui.Checkbox("##" + label, ref result);
        ImGui.SameLine();
        ImGui.TextWrapped(label);
        return changed;
    }

    private void SetInt(string label, int value, int min, int max, Action<int> set)
    {
        ImGui.TextWrapped(label);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderInt("##" + label, ref value, min, max)) set(value);
        if (ImGui.IsItemDeactivatedAfterEdit()) Changed();
    }

    private void SetFloat(string label, float value, float min, float max, Action<float> set)
    {
        ImGui.TextWrapped(label);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderFloat("##" + label, ref value, min, max, "%.2f")) set(value);
        if (ImGui.IsItemDeactivatedAfterEdit()) Changed();
    }

    private void Colour(string label, uint value, Action<uint> set)
    {
        var colour = ImGui.ColorConvertU32ToFloat4(value);
        var rgb = new Vector3(colour.X, colour.Y, colour.Z);
        if (ImGui.ColorEdit3(label, ref rgb, ImGuiColorEditFlags.NoInputs))
            set(ImGui.ColorConvertFloat4ToU32(new(rgb, 1)));
        if (ImGui.IsItemDeactivatedAfterEdit()) Changed();
    }

    private void Changed()
    {
        settings.Normalize();
        controller?.Configure();
        save();
    }

    internal static Vector4 ColourFor(ReadinessSeverity severity, ReadinessSettings settings) => severity switch
    {
        ReadinessSeverity.Critical when Appearance.Styled && settings.CriticalColour == 0xFF8282FF => Obsidian.Color(Obsidian.Danger),
        ReadinessSeverity.Critical => ImGui.ColorConvertU32ToFloat4(settings.CriticalColour),
        ReadinessSeverity.Warning when Appearance.Styled && settings.WarningColour == 0xFF63C8FF => Obsidian.Color(Obsidian.Gold),
        ReadinessSeverity.Warning => ImGui.ColorConvertU32ToFloat4(settings.WarningColour),
        ReadinessSeverity.Ready => SentinelThemePalette.Teal,
        _ => SentinelThemePalette.Muted,
    };
}
