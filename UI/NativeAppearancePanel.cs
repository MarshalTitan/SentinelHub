using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    internal PrismBridge Prism { get; set; } = new(_ => null);
    internal bool NativeSection
    {
        get=>lookPage==LookPage.Native;
        set=>ChooseControls(value?LookPage.Native:LookPage.Themes);
    }
    private static readonly string[] NativeQuality = ["Performance", "Balanced", "High", "Ultra"];
    private int? opacityEdit;

    private void OpenNativeAppearance()
    {
        NativeSection = true;
        Navigate((int)HubPage.Appearance);
    }

    private bool DrawAppearanceTarget()
    {
        if (SelectControls()) return true;
        if (!NativeSection) return false;

        var state = Prism.State;
        if (state == null)
        {
            opacityEdit = null;
            ImGui.TextWrapped(Availability(PrismBridge.Id) switch
            {
                Presence.Missing => "Install Sentinel Prism from the Sentinel catalog to customize the game interface.",
                Presence.Disabled => "Enable Sentinel Prism in the Dalamud plugin installer.",
                Presence.Degraded => "Dalamud has restricted Sentinel Prism. Review its status in the installer.",
                Presence.Loaded => "Connecting to Sentinel Prism. If this continues, update both plugins or open /sprism.",
                _ => "Waiting for plugin discovery."
            });
            ImGui.TextWrapped("Sentinel plugin themes work independently.");
            return true;
        }

        ImGui.TextUnformatted(state.Enabled ? "Sentinel Prism · Enabled" : "Sentinel Prism · Disabled");
        ImGui.PushTextWrapPos(0);
        try
        {
            ImGui.TextUnformatted(state.Status);
            if (!string.IsNullOrWhiteSpace(state.Warning)) ImGui.TextUnformatted(state.Warning);
            if (!state.Enabled) ImGui.TextUnformatted("The first activation on a new build requires your confirmation in Prism.");
        }
        finally { ImGui.PopTextWrapPos(); }
        NativeAction(state.Enabled ? "Disable Prism" : "Enable Prism", state.Enabled ? "off" : "on");
        NativeAction("Restore original game UI", "restore");

        ImGui.Separator();
        var sync = state.Sync;
        if (ObsidianStyle.Checkbox("Follow Sentinel theme", ref sync))
            Prism.Queue(sync ? "sync:1" : "sync:0");
        ImGui.TextUnformatted("Native theme");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##NativeTheme", state.Theme))
        {
            try
            {
                foreach (var theme in state.Themes)
                    if (ImGui.Selectable(theme, theme == state.Theme)) Prism.Queue("theme:" + theme);
            }
            finally { ImGui.EndCombo(); }
        }
        NativeAction("Preview in Prism", "preview");
        ImGui.TextUnformatted("Visual quality");
        ImGui.SetNextItemWidth(-1);
        var quality = state.Quality;
        if (ImGui.Combo("##NativeQuality", ref quality, NativeQuality, NativeQuality.Length))
            Prism.Queue("quality:" + quality.ToString(CultureInfo.InvariantCulture));

        var opacity = opacityEdit ?? state.Opacity;
        ImGui.TextUnformatted("Panel opacity (%)");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderInt("##NativeOpacity", ref opacity, 40, 100))
            opacityEdit = Math.Clamp(opacity, 40, 100);
        if (!ImGui.IsItemActive() && opacityEdit is int value)
        {
            opacityEdit = null;
            if (value != state.Opacity) Prism.Queue("opacity:" + value.ToString(CultureInfo.InvariantCulture));
        }

        ImGui.Separator();
        if (state.Presets.Length != 0)
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##NativePreset", "Apply a native preset"))
            {
                try
                {
                    for (var i = 0; i < state.Presets.Length; i++)
                    {
                        var preset = state.Presets[i];
                        if (ImGui.Selectable(Masked ? "Preset " + (i + 1) : preset)) Prism.Queue("preset:" + preset);
                    }
                }
                finally { ImGui.EndCombo(); }
            }
        }
        NativeAction("Manage presets", "presets");
        DrawPrismOptions(Controls[LookOwner.Prism]);
        NativeAction("Advanced Prism settings", "settings");
        return true;
    }

    private void NativeAction(string label, string request)
    {
        if (ImGui.Button(label, new Vector2(-1, 0))) Prism.Queue(request);
    }
}
