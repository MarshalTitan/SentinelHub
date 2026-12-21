using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.DeathRecaps;
namespace SentinelHub.UI;

public sealed class DeathRecapWindow : Window, IDisposable
{
    public const string WindowId = "Death Recap##SentinelHub-DeathRecap";
    private readonly HubSettings settings;
    private readonly Func<DeathView> view;
    private readonly DeathRecapsPanel panel;
    private readonly Action openFull, save, close, toggle;
    private readonly Action<float> setOpacity;
    private readonly Action<ObsidianCanvas> content;
    private readonly SentinelModernStyleScope style = new();
    internal ObsidianFonts? Fonts { get; set; }
    private ObsidianStyle.Scope obsidianScope;
    private bool restore;
    private bool resizing;
    private Vector2 lastSize;
    private float Scale => ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale;
    private long expires;
    private bool modern;
    public DeathRecapWindow(HubSettings settings, Func<DeathView> view, Action<string, Guid> request, Action changed,
        Action save, Action openFull, Func<bool> reducedMotion, Action<uint, Vector2>? icon = null, Func<ImFontPtr>? iconFont = null) : base(WindowId)
    {
        this.settings = settings; this.view = view; this.openFull = openFull; this.save = save;
        panel = new(settings.DeathRecaps, view, request, changed, save, icon);
        Size = new(settings.DeathRecaps.PopupWidth, settings.DeathRecaps.PopupHeight);
        SizeCondition = ImGuiCond.FirstUseEver;
        content = _ => Body();
        setOpacity = value => settings.DeathRecaps.PopupOpacity = value;
        toggle = ToggleMinimize;
        close = () => IsOpen = false;
    }
    private void ToggleMinimize()
    {
        var s = settings.DeathRecaps;
        if (!s.PopupMinimized) CaptureSize();
        s.PopupMinimized = !s.PopupMinimized;
        restore = !s.PopupMinimized;
        save();
    }
    private bool CaptureSize()
    {
        var size = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
        var s = settings.DeathRecaps;
        if (Math.Abs(size.X - s.PopupWidth) <= 1 && Math.Abs(size.Y - s.PopupHeight) <= 1) return false;
        s.PopupWidth = size.X;
        s.PopupHeight = size.Y;
        return true;
    }
    public void Show(DeathRecord r)
    {
        var s = settings.DeathRecaps;
        if (!r.Synthetic && (!s.Enabled || !r.Local || s.Popup == DeathPopupMode.Off || s.Popup == DeathPopupMode.PvE && r.PvP || s.Popup == DeathPopupMode.PvP && !r.PvP)) return;
        expires = Environment.TickCount64 + 30_000; IsOpen = true;
    }
    public void RefreshSettings()
    {
        var s = settings.DeathRecaps;
        if (!s.Enabled || s.Popup == DeathPopupMode.Off) { IsOpen = false; return; }
        if (IsOpen && view().Selected is { } r && !r.Synthetic && (s.Popup == DeathPopupMode.PvE && r.PvP || s.Popup == DeathPopupMode.PvP && !r.PvP)) IsOpen = false;
    }
    public override void PreOpenCheck()
    {
        if (IsOpen && !settings.DeathRecaps.KeepPopupOpen && Environment.TickCount64 >= expires) IsOpen = false;
    }
    public override void PreDraw()
    {
        style.Pop();
        var s = settings.DeathRecaps;
        var layout = Appearance.Resolve(settings.Theme);
        if (modern && layout == 0 && s.PopupMinimized) restore = true;
        modern = layout is 1 or 2;
        var minimized = modern && s.PopupMinimized;
        Flags = modern ? SentinelModernWindowChrome.UseCustomHeader(ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBackground) : ImGuiWindowFlags.NoFocusOnAppearing;
        obsidianScope = layout == Obsidian.Theme ? ObsidianStyle.Push(settings.Design, Fonts) : default;
        if (modern)
        {
            style.PushAppShell(Scale);
            ImGui.SetNextWindowCollapsed(false, ImGuiCond.Always);
        }
        AllowBackgroundBlur = false;
        BgAlpha = modern ? 0 : s.PopupOpacity;
        ImGui.SetNextWindowBgAlpha(modern ? 0 : s.PopupOpacity);
        var ratio = Scale / ImGuiHelpers.GlobalScale;
        var header = SentinelFloating.HeaderHeight * ratio;
        SizeConstraints = new()
        {
            MinimumSize = new(Math.Max(320, SentinelFloating.MinimumWidth * ratio), minimized ? header : 240),
            MaximumSize = new(1600, minimized ? header : 1600),
        };
        Size = new(s.PopupWidth, minimized ? header : s.PopupHeight);
        SizeCondition = restore ? ImGuiCond.Always : ImGuiCond.FirstUseEver;
        restore = false;
    }
    public override void PostDraw()
    {
        style.Pop();
        obsidianScope.Dispose();
        obsidianScope = default;
    }
    public override void Draw()
    {
        var s = settings.DeathRecaps;
        var minimized = modern && s.PopupMinimized;
        var opacity = new SentinelWindowOpacity(s.PopupOpacity, setOpacity, save);
        if (modern)
            SentinelFloating.Draw("Death Recap", ObsidianIcon.Skull, Scale, opacity, minimized,
                toggle, close, content, ObsidianStyle.Active, padding: 12);
        else { opacity.DrawClassic(Scale); Body(); }
        // ImGui retains position under the existing window ID. Never persist the collapsed height.
        if (resizing && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            resizing = false;
            if (!minimized && !s.PopupMinimized && CaptureSize()) save();
        }
        var size = ImGui.GetWindowSize();
        if (!minimized && lastSize != Vector2.Zero && lastSize != size && ImGui.IsMouseDown(ImGuiMouseButton.Left)) resizing = true;
        lastSize = size;
    }
    private void Body()
    {
        panel.Summary(view(), true);
        if (ImGui.Button("Open full recap")) openFull();
        if (ImGui.Button("Dismiss")) IsOpen = false;
    }
    public void Dispose() { style.Dispose(); }
}
