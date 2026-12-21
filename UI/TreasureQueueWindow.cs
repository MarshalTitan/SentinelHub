using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.TreasureMaps;
namespace SentinelHub.UI;

public sealed class TreasureQueueWindow : Window, IDisposable
{
    public const string WindowId = "Treasure Map Queue##SentinelHub-TreasureQueue";
    internal const float HeaderHeight = SentinelFloating.HeaderHeight;
    private readonly HubSettings settings;
    private readonly TreasureMapsPanel panel;
    private readonly Func<TreasureView> view;
    private readonly Action save, drawQueue, collapse, close;
    private readonly Action<ObsidianCanvas> drawFloating;
    private readonly Action<float> setOpacity;
    private float outerAlpha;
    private float HeaderScale => ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale;
    private readonly Func<bool> systemReducedMotion;
    private readonly Func<ImFontPtr> icons;
    private readonly Action<SentinelModernIconDrawContext> headerIcon;
    private static readonly Action<string> KeepQueue = _ => { };
    private static readonly string MapGlyph = FontAwesomeIcon.Map.ToIconString();
    private readonly SentinelModernStyleScope style = new();
    internal ObsidianFonts? Fonts { get; set; }
    private ObsidianStyle.Scope obsidianScope;
    private readonly SentinelModernAppShellState shell = new();
    private int windowOverrides;
    private bool modern;
    private Vector2 frameSize;
    private Vector2? pendingSize;
    public TreasureQueueWindow(HubSettings settings, Func<TreasureView> view, Action<TreasureRequest> request,
        Action changed, Action save, Func<ImFontPtr>? iconFont = null, Func<bool>? systemReducedMotion = null) : base(WindowId)
    {
        this.settings = settings; this.view = view; this.save = save;
        icons = iconFont ?? (() => UiBuilder.IconFont);
        this.systemReducedMotion = systemReducedMotion ?? (() => false);
        panel = new(settings.TreasureMaps, view, request, changed, save, icons);
        drawQueue = DrawQueue; collapse = ToggleCollapse; close = Close;
        drawFloating = _ => panel.Queue(view(), true);
        setOpacity = value => settings.TreasureMaps.FloatingOpacity = value;
        headerIcon = c => DrawIcon(c.DrawList, c.Minimum, c.Maximum, SentinelThemePalette.Text);
        var s = settings.TreasureMaps;
        Position = new(s.FloatingX, s.FloatingY); PositionCondition = ImGuiCond.FirstUseEver;
        Size = new(s.FloatingWidth, s.FloatingHeight); SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new() { MinimumSize = new(300, 220), MaximumSize = new(2000, 2000) };
    }
    public override void PreOpenCheck() => IsOpen = settings.TreasureMaps.Enabled && settings.TreasureMaps.FloatingOpen;
    public override void PreDraw()
    {
        PopWindowOverrides(); style.Pop();
        var layout = Appearance.Resolve(settings.Theme);
        if (modern && layout == 0 && settings.TreasureMaps.FloatingCollapsed)
            pendingSize = new(settings.TreasureMaps.FloatingWidth, settings.TreasureMaps.FloatingHeight);
        modern = layout is 1 or 2;
        obsidianScope = layout == Obsidian.Theme ? ObsidianStyle.Push(settings.Design, Fonts) : default;
        var scale = ImGuiHelpers.GlobalScale; var collapsed = modern && settings.TreasureMaps.FloatingCollapsed;
        Flags = modern ? SentinelModernWindowChrome.UseCustomHeader(ImGuiWindowFlags.None) : ImGuiWindowFlags.None;
        if (ObsidianStyle.Active) Flags |= ImGuiWindowFlags.NoBackground;
        var opacity = settings.TreasureMaps.FloatingOpacity;
        // The shared shell paints its own canvas; remove the native background beneath it
        // when translucent. Disable the optional native blur so gameplay remains visible.
        BgAlpha = opacity < 1f ? (modern ? 0f : opacity) : null;
        AllowBackgroundBlur = !ObsidianStyle.Active && opacity >= 1f;
        if (modern)
        {
            style.PushAppShell(scale);
            ImGui.SetNextWindowCollapsed(false, ImGuiCond.Always);
        }
        else
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12) * scale); windowOverrides++;
        }
        // Scope the border removal to this window; cards and popup borders stay intact.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f); windowOverrides++;
        if (BgAlpha is { } alpha) ImGui.SetNextWindowBgAlpha(alpha);
        // WindowHost scales Size and constraints itself; stored geometry remains native pixels.
        var ratio = HeaderScale / scale;
        SizeConstraints = new() { MinimumSize = new(Math.Max(300, 300 * ratio), collapsed ? HeaderHeight * ratio : 220),
            MaximumSize = new(2000, collapsed ? HeaderHeight * ratio : 2000) };
        if (pendingSize is { } next) { Size = next / scale; SizeCondition = ImGuiCond.Always; pendingSize = null; }
        else
        {
            Size = new(settings.TreasureMaps.FloatingWidth / scale, collapsed ? HeaderHeight * ratio : settings.TreasureMaps.FloatingHeight / scale);
            SizeCondition = ImGuiCond.FirstUseEver;
        }
    }
    public override void PostDraw()
    {
        PopWindowOverrides(); style.Pop();
        obsidianScope.Dispose();
        obsidianScope = default;
        // Persist either native Classic X or the Core close callback before the next open check.
        if (!IsOpen) OnClose();
    }
    private void PopWindowOverrides()
    {
        if (windowOverrides == 0) return;
        ImGui.PopStyleVar(windowOverrides); windowOverrides = 0;
    }
    private void Close() { IsOpen = false; OnClose(); }
    public override void OnClose()
    {
        if (!settings.TreasureMaps.FloatingOpen) return;
        settings.TreasureMaps.FloatingOpen = false; save();
    }
    public override void Draw()
    {
        frameSize = ImGui.GetWindowSize();
        var opacity = new SentinelWindowOpacity(settings.TreasureMaps.FloatingOpacity, setOpacity, save);
        if (ObsidianStyle.Active)
        {
            SentinelFloating.Draw("Treasure Maps", ObsidianIcon.Map, HeaderScale, opacity,
                settings.TreasureMaps.FloatingCollapsed, collapse, close, drawFloating, independentContent: true, padding: 12);
        }
        else if (modern)
        {
            outerAlpha = ImGui.GetStyle().Alpha;
            SentinelModernAppShell.Draw(new("SentinelHub.TreasureQueue.Modern", "Treasure Maps", "Queue")
            {
                ContextLabel = string.Empty,
                Scale = ImGuiHelpers.GlobalScale, DeltaTime = ImGui.GetIO().DeltaTime,
                Layout = SentinelModernAppLayoutOptions.Default with { HeaderHeight = HeaderHeight, HidePrimaryNavigation = true, ContentPadding = 12, MinimumContentWidth = 220, MinimumContentHeight = 160 },
                ReducedMotion = settings.ReducedMotion || systemReducedMotion(), EnableWindowDragging = true,
                CanvasOpacity = settings.TreasureMaps.FloatingOpacity, WindowOpacity = opacity,
                RequestCollapse = collapse, CollapseTooltip = settings.TreasureMaps.FloatingCollapsed ? "Expand" : "Minimize", IsCollapsed = settings.TreasureMaps.FloatingCollapsed,
                RequestClose = close, DrawPluginIcon = headerIcon,
            }, shell, Array.Empty<SentinelModernNavItem>(), KeepQueue, drawQueue);
        }
        else { opacity.DrawClassic(ImGuiHelpers.GlobalScale); panel.Queue(view(), true); }
        SaveGeometry();
    }
    private void DrawQueue()
    {
        // M2 normally fades its full page. Map cards have their own appearance setting.
        if (settings.TreasureMaps.FloatingCollapsed) return;
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, outerAlpha);
        try { panel.Queue(view(), true); }
        finally { ImGui.PopStyleVar(); }
    }
    private void ToggleCollapse()
    {
        var s = settings.TreasureMaps; var scale = ImGuiHelpers.GlobalScale;
        if (!s.FloatingCollapsed)
        {
            s.FloatingWidth = frameSize.X; s.FloatingHeight = frameSize.Y;
            s.FloatingCollapsed = true; pendingSize = new(frameSize.X, HeaderHeight * HeaderScale);
        }
        else
        {
            s.FloatingCollapsed = false;
            pendingSize = new(Math.Max(300 * scale, frameSize.X), Math.Max(220 * scale, s.FloatingHeight));
        }
        save();
    }
    private void SaveGeometry()
    {
        if (pendingSize is not null || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        var p = ImGui.GetWindowPos(); var size = ImGui.GetWindowSize(); var s = settings.TreasureMaps;
        var expanded = !modern || !s.FloatingCollapsed;
        if (Math.Abs(p.X - s.FloatingX) <= 1 && Math.Abs(p.Y - s.FloatingY) <= 1
            && Math.Abs(size.X - s.FloatingWidth) <= 1 && (!expanded || Math.Abs(size.Y - s.FloatingHeight) <= 1)) return;
        s.FloatingX = p.X; s.FloatingY = p.Y; s.FloatingWidth = size.X;
        if (expanded) s.FloatingHeight = size.Y;
        save();
    }
    private void DrawIcon(ImDrawListPtr draw, Vector2 min, Vector2 max, Vector4 colour)
    {
        ImGui.PushFont(icons());
        try { var size = ImGui.CalcTextSize(MapGlyph); draw.AddText(min + (max - min - size) / 2, ImGui.ColorConvertFloat4ToU32(colour), MapGlyph); }
        finally { ImGui.PopFont(); }
    }
    public void Dispose() { PopWindowOverrides(); style.Dispose(); shell.Dispose(); }
}
