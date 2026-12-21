using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Readiness;

namespace SentinelHub.UI;

internal sealed class ReadinessWindow : Window, IDisposable
{
    private static readonly CheckReading[] PreviewCards =
    [
        new(ReadinessCheck.Repair, ReadinessSeverity.Critical, "8% lowest condition · Preview equipment", 60032),
        new(ReadinessCheck.Food, ReadinessSeverity.Warning, "Well Fed expires in 2:30", 1030),
    ];
    private readonly HubSettings config;
    private readonly ReadinessController controller;
    private readonly bool party;
    private readonly Action save;
    private readonly Action<uint, Vector2> icon;
    private readonly SentinelModernStyleScope style = new();
    internal ObsidianFonts? Fonts { get; set; }
    private ObsidianStyle.Scope obsidianScope;
    private bool pushed;
    private readonly Action<float> setOpacity;
    private readonly Action toggle, close;
    private readonly Action<ObsidianCanvas> content;
    private float? bodyHeight;
    private float Scale => ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale * Options.Scale;
    private ReadinessWindowOptions Options => party ? config.Readiness.Party.Window : config.Readiness.Window;

    public ReadinessWindow(HubSettings config, ReadinessController controller, bool party, Action save, Action<uint, Vector2> icon)
        : base(party ? "Party Readiness##SentinelHub-PartyReadiness" : "Readiness##SentinelHub-Notifications")
    {
        this.config = config;
        this.controller = controller;
        this.party = party;
        this.save = save;
        this.icon = icon;
        setOpacity = value => Options.BackgroundOpacity = value;
        toggle = () => { Options.Minimized = !Options.Minimized; save(); };
        close = () => IsOpen = false;
        content = _ =>
        {
            var start = ImGui.GetCursorPosY();
            if (party) DrawParty(); else DrawNotices();
            // Keep auto-fit as notices change, with an independent scroll viewport on small displays.
            bodyHeight = Math.Max(32, (ImGui.GetCursorPosY() - start) / Scale);
        };
        Position = new(Options.X, Options.Y);
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    public override void PreOpenCheck() =>
        IsOpen = party ? config.Readiness.Party.Enabled && controller.PartyOpen : controller.Preview || controller.Notices.Length > 0;

    public override void PreDraw()
    {
        var layout = Appearance.Resolve(config.Theme);
        var obsidian = layout == Obsidian.Theme;
        obsidianScope = obsidian ? ObsidianStyle.Push(config.Design, Fonts, Options.Scale) : default;
        var scale = Scale;
        var modern = layout is 1 or 2;
        if (modern) style.Push(scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, modern ? Vector2.Zero : new Vector2(8, 6) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(5, 5) * scale);
        pushed = true;
        BgAlpha = Options.BackgroundOpacity;
        ImGui.SetNextWindowBgAlpha(Options.BackgroundOpacity);
        AllowBackgroundBlur = false;
        Flags = modern
            ? SentinelModernWindowChrome.UseCustomHeader(ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoBackground)
            : ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse;
        if (modern) ImGui.SetNextWindowCollapsed(false, ImGuiCond.Always);
        if (Options.Locked) Flags |= ImGuiWindowFlags.NoMove;
        var width = Math.Max(160, Math.Min((party ? 335 : 345) * Options.Scale * (obsidian ? config.Design.TextScale : 1),
            (ImGui.GetIO().DisplaySize.X - 12) / ImGuiHelpers.GlobalScale));
        var height = Math.Max(100, (ImGui.GetIO().DisplaySize.Y - 20) / ImGuiHelpers.GlobalScale);
        if (modern)
        {
            var logical = SentinelFloating.HeaderHeight + (Options.Minimized ? 0 : 16 + (bodyHeight ?? (party ? 120 : 220)));
            var fit = new Vector2(width, MathF.Min(height, MathF.Ceiling(logical * scale) / ImGuiHelpers.GlobalScale));
            Size = fit;
            SizeCondition = ImGuiCond.Always;
            SizeConstraints = new() { MinimumSize = fit, MaximumSize = fit };
        }
        else
        {
            Size = null;
            SizeConstraints = new() { MinimumSize = new(width, 0), MaximumSize = new(width, height) };
        }
    }

    public override void PostDraw()
    {
        if (!pushed) return;
        ImGui.PopStyleVar(3);
        pushed = false;
        style.Pop();
        obsidianScope.Dispose();
        obsidianScope = default;
        if (!IsOpen) OnClose();
    }

    public override void OnClose()
    {
        if (party) controller.CloseParty();
        else controller.CloseAlerts();
    }

    public override void Draw()
    {
        ImGui.SetWindowFontScale(ObsidianStyle.Active ? 1 : Options.Scale);
        var opacity = new SentinelWindowOpacity(Options.BackgroundOpacity, setOpacity, save);
        if (Appearance.Resolve(config.Theme) is 1 or 2)
        {
            SentinelFloating.Draw(party ? "Party Readiness" : "Readiness", party ? ObsidianIcon.Shield : ObsidianIcon.Bell,
                Scale, opacity, Options.Minimized, toggle, close, content,
                ObsidianStyle.Active, Options.Locked, independentContent: true, padding: 8);
        }
        else
        {
            opacity.DrawClassic(Scale);
            if (party) DrawParty(); else DrawNotices();
        }
        if (!Options.Locked && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            var position = ImGui.GetWindowPos();
            if (Math.Abs(position.X - Options.X) > 1 || Math.Abs(position.Y - Options.Y) > 1)
            {
                Options.X = position.X;
                Options.Y = position.Y;
                save();
            }
        }
    }

    private void DrawNotices()
    {
        if (controller.Preview)
        {
            ImGui.TextUnformatted("Appearance preview");
            for (var i = 0; i < Math.Min(config.Readiness.MaxVisible, PreviewCards.Length); i++)
                DrawNotice(PreviewCards[i], true);
            if (config.Readiness.Window.Sound && ImGui.SmallButton("Preview sound")) ReadinessController.Sound(config.Readiness.Window.Tone);
            if (ImGui.SmallButton("Close preview")) controller.CloseAlerts();
            return;
        }
        foreach (var notice in controller.Notices) DrawNotice(notice.Reading, false);
    }

    private void DrawNotice(CheckReading reading, bool preview)
    {
        ImGui.PushID((int)reading.Check);
        var scale = ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale * Options.Scale;
        var tint = ReadinessPanel.ColourFor(reading.Severity, config.Readiness);
        var fill = (ObsidianStyle.Active || Appearance.Styled) && config.Readiness.CardColour == 0xFF26201A
            ? Obsidian.Color(Obsidian.Panel, config.Readiness.CardOpacity)
            : ImGui.ColorConvertU32ToFloat4(config.Readiness.CardColour) with { W = config.Readiness.CardOpacity };
        ImGui.PushStyleColor(ImGuiCol.ChildBg, fill);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 5 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(7 * scale));
        try
        {
            var width = ImGui.GetContentRegionAvail().X;
            // Fixed-width auto-resizing rows are measured from the same wrap width used to draw the text.
            var textWidth = Math.Max(1, width - 14 * scale);
            var height = 14 * scale + (ImGui.GetFrameHeightWithSpacing() * 2)
                + ImGui.CalcTextSize(reading.Text, false, textWidth).Y;
            if (ImGui.BeginChild("notice", new Vector2(width, height), false,
                ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            {
                if (config.Readiness.Icons && reading.Icon != 0)
                {
                    icon(reading.Icon, new(ImGui.GetTextLineHeight()));
                    ImGui.SameLine();
                }
                ImGui.PushStyleColor(ImGuiCol.Text, tint);
                ImGui.TextWrapped(ReadinessPolicy.Label(reading.Check));
                ImGui.PopStyleColor();
                ImGui.TextWrapped(reading.Text);
                if (preview) ImGui.TextDisabled("Options");
                else if (ImGui.SmallButton("Options")) ImGui.OpenPopup("actions");
                if (ImGui.BeginPopup("actions"))
                {
                    ActionItem("Dismiss until condition clears", AlertAction.Dismiss);
                    ActionItem("Snooze 5 minutes", AlertAction.Snooze5);
                    ActionItem("Snooze 15 minutes", AlertAction.Snooze15);
                    ActionItem("Snooze 30 minutes", AlertAction.Snooze30);
                    ActionItem("Snooze 1 hour", AlertAction.Snooze60);
                    ImGui.BeginDisabled(!controller.InDuty);
                    ActionItem("Ignore current duty", AlertAction.IgnoreDuty);
                    ImGui.EndDisabled();
                    ActionItem("Ignore until next login", AlertAction.IgnoreLogin);
                    ActionItem("Disable this notification", AlertAction.Disable);
                    ImGui.EndPopup();
                }
            }
            ImGui.EndChild();
        }
        finally
        {
            ImGui.PopStyleVar(2);
            ImGui.PopStyleColor();
            ImGui.PopID();
        }
        void ActionItem(string label, AlertAction action)
        {
            if (!ImGui.MenuItem(label)) return;
            controller.Act(reading.Check, action);
            if (action == AlertAction.Disable) { controller.Configure(); save(); }
        }
    }

    private void DrawParty()
    {
        var options = config.Readiness.Party;
        var members = controller.Party;
        var count = 0;
        var ready = 0;
        var unknown = 0;
        foreach (var member in members)
        {
            if (member.Local && !options.IncludeSelf) continue;
            count++;
            if (member.Food == FoodState.Active) ready++;
            if (member.Food == FoodState.Unknown) unknown++;
        }
        ImGui.TextWrapped(count == 0 ? "Party food unavailable"
            : $"Party Food · {ready}/{count} Ready" + (unknown > 0 ? $" · {unknown} unknown" : ""));
        foreach (var member in members)
        {
            if (member.Local && !options.IncludeSelf) continue;
            if (!options.IncludeExpiring && member.Food == FoodState.Expiring) continue;
            if (options.OnlyMissingRows && member.Food != FoodState.Missing &&
                !(options.IncludeExpiring && member.Food == FoodState.Expiring)) continue;
            ImGui.PushID(unchecked((int)member.Id));
            if (member.Job != 0)
            {
                icon(62100 + member.Job, new(ImGui.GetTextLineHeight()));
                ImGui.SameLine();
            }
            var (caption, severity) = member.Food switch
            {
                FoodState.Active => ("Active", ReadinessSeverity.Ready),
                FoodState.Expiring => ("Expiring", ReadinessSeverity.Warning),
                FoodState.Missing => ("Missing", ReadinessSeverity.Critical),
                _ => ("Unavailable", ReadinessSeverity.Unavailable),
            };
            if (options.ShowTime && member.Seconds is not null)
                caption += " · " + ReadinessController.Duration(member.Seconds);
            if (options.ShowStance && ReadinessPolicy.Stance(member.Job).Action != 0)
                caption += member.Stance switch { true => " · Stance on", false => " · Stance off", _ => " · Stance unknown" };
            var statusWidth = ImGui.CalcTextSize(caption).X;
            var available = ImGui.GetContentRegionAvail().X;
            var inline = ImGui.CalcTextSize(member.Name).X + ImGui.GetStyle().ItemSpacing.X + statusWidth <= available;
            var right = ImGui.GetCursorScreenPos().X + available;
            ImGui.TextWrapped(member.Name);
            if (inline)
            {
                ImGui.SameLine();
                ImGui.SetCursorScreenPos(new(right - statusWidth, ImGui.GetCursorScreenPos().Y));
            }
            ImGui.PushStyleColor(ImGuiCol.Text, ReadinessPanel.ColourFor(severity, config.Readiness));
            ImGui.TextWrapped(caption);
            ImGui.PopStyleColor();
            ImGui.PopID();
        }
    }

    public void Dispose()
    {
        PostDraw();
        style.Dispose();
    }
}
