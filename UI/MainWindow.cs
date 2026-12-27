using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.Utilities;
using SentinelHub.Utilities.Quest;
using SentinelHub.Mounts;
using SentinelHub.Fashion;
using SentinelHub.Identification;
using SentinelHub.Profiles;
using SentinelHub.TreasureMaps;
using SentinelHub.DeathRecaps;
using SentinelHub.Readiness;
using SentinelHub.Collections;
namespace SentinelHub.UI;
public sealed partial class MainWindow : Window, IDisposable
{
    public const string WindowId = "Sentinel Hub##SentinelHub-Main";
    public static readonly Vector2 Minimum = new(480, 500);
    private readonly HubSettings config;
    private readonly Func<HubSnapshot> snapshot;
    private readonly FaultJournal faults;
    private readonly Action save;
    private readonly Action refresh;
    private readonly Func<string, bool, bool> open;
    private readonly Action export;
    private readonly Func<bool> systemReducedMotion;
    private readonly Func<ImFontPtr> iconFont;
    private readonly Func<AntiAfkView> antiAfkView;
    private readonly Func<QuestConvenienceView> questView;
    private readonly Func<LatencyView> latencyView;
    private readonly MountCollectionPanel mounts;
    private readonly CollectionBrowserPanel minions;
    private readonly ReadinessPanel readiness;
    private readonly FashionAccessoriesPanel fashion;
    private readonly HealthPanel health;
    private readonly CompatibilityPanel compatibility;
    private readonly PlayerInspectorPanel inspector;
    private readonly RecentActivityPanel activity;
    private readonly TreasureMapsPanel treasures;
    private readonly DeathRecapsPanel deaths;
    private readonly Func<ProfilesView> profilesView;
    private readonly Action<string> openProfile;
    private readonly Action refreshProfiles;
    private readonly Func<string?> profilesNotice;
    private readonly Dictionary<(PluginStatus,bool),PluginPresentation> pluginPresentations=new();
    private HubSnapshot? presentationSnapshot;
    private SentinelHub.Health.HealthView? presentationHealth;
    private readonly Func<SentinelHub.Health.HealthView> healthView;
    private readonly SentinelPluginCrest? crest;
    private SentinelWindowOpacity.ForegroundScope classicOpacity;
    private SentinelWindowOpacity Opacity => new(config.WindowOpacity, value => config.WindowOpacity = value, save);
    private static float HeaderHeight => SentinelModernAppLayoutOptions.Compact.HeaderHeight;
    private PlayerIdentification? identification;
    private readonly SentinelModernStyleScope style = new();
    internal ObsidianFonts? Fonts { get; set; }
    private ObsidianStyle.Scope obsidianScope;
    private readonly SentinelModernAppShellState shell = new();
    private readonly SentinelModernNavItem[] navigation;
    private static readonly HubPage[] PageOrder = [HubPage.Dashboard, HubPage.Plugins, HubPage.Profiles,
        HubPage.Utilities, HubPage.TreasureMaps, HubPage.DeathRecaps, HubPage.Readiness, HubPage.Mounts, HubPage.Fashion, HubPage.PlayerInspector, HubPage.RecentActivity, HubPage.Dependencies, HubPage.Navigation, HubPage.Diagnostics, HubPage.Appearance, HubPage.About];
    private static readonly string[] PageNames=PageOrder.Select(PageTitle).ToArray();
    private Vector2 frameSize;
    private Vector2? pendingSize;
    private bool modern;
    private float ControlScale => obsidian ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale;
    public string Notice { get; set; } = "";
    public MainWindow(HubSettings config, Func<HubSnapshot> snapshot, FaultJournal faults,
        Action save, Action refresh, Func<string, bool, bool> open, Action export,
        Func<bool> systemReducedMotion, Func<ImFontPtr>? iconFont = null, Func<AntiAfkView>? antiAfkView = null, Func<QuestConvenienceView>? questView = null, Func<LatencyView>? latencyView = null, Func<MountCollectionView>? mountView = null,
        Action? refreshMounts = null, Action? retryMounts = null, Action<uint, Vector2>? mountIcon = null, Func<FashionView>? fashionView = null, Action? refreshFashion = null, Action? retryFashion = null,
        Func<SentinelHub.Health.HealthView>? healthView=null, Action? refreshHealth=null, Action? publicVersions=null,
        Func<SentinelHub.Compatibility.CompatibilityView>? compatibilityView=null,
        Func<SentinelHub.Inspection.InspectorView>? inspectorView=null,
        Func<SentinelHub.Activity.ActivityEntry[]>? activityEntries=null, Action? clearActivity=null,
        Func<ProfilesView>? profilesView=null,Action<string>? openProfile=null,Action? refreshProfiles=null,Func<string?>? profilesNotice=null,
        Action? dismissInspector=null, Func<TreasureView>? treasureView=null, Action<TreasureRequest>? treasureRequest=null, Action? treasureChanged=null,
        Func<DeathView>? deathView=null, Action<string, Guid>? deathRequest=null, Action? deathChanged=null,
        ReadinessController? readinessController = null, Func<CollectionView>? minionView = null, Action? refreshMinions = null,
        SentinelPluginCrest? crest = null) : base(WindowId)
    {
        this.antiAfkView = antiAfkView ?? (() => AntiAfkView.Off);
        this.questView = questView ?? (() => QuestConvenienceView.Off);
        this.latencyView = latencyView ?? (() => LatencyView.Off);
        this.profilesView=profilesView??(()=>ProfilesView.Unavailable);this.openProfile=openProfile??(_=>{});
        this.refreshProfiles=refreshProfiles??(()=>{});this.profilesNotice=profilesNotice??(()=>null);
        this.crest = crest;
        this.healthView = healthView ?? (() => SentinelHub.Health.HealthView.Empty);
        health = new(this.healthView, refreshHealth ?? (() => {}), publicVersions ?? (() => {}));
        recentEntries=activityEntries??(()=>[]);
        activity=new(activityEntries??(()=>[]),clearActivity??(()=>{}));
        mapsSummary = treasureView ?? (() => TreasureView.Empty);
        deathsSummary = deathView ?? (() => DeathView.Empty);
        minionSummary = minionView ?? (() => CollectionView.Empty);
        mountSummary = mountView ?? (() => MountCollectionView.Empty);
        fashionSummary = fashionView ?? (() => FashionView.Empty);
        treasures=new(config.TreasureMaps,mapsSummary,treasureRequest??(_=>{}),treasureChanged??(()=>{}),save,iconFont);
        deaths=new(config.DeathRecaps,deathsSummary,deathRequest??((_,_)=>{}),deathChanged??(()=>{}),save,mountIcon);
        compatibility=new(compatibilityView??(()=>SentinelHub.Compatibility.CompatibilityView.Empty));
        inspector=new(config,save,inspectorView??(()=>SentinelHub.Inspection.InspectorView.Empty),OpenMount,OpenFashion,mountIcon,dismissInspector);
        mounts = new(config, mountSummary, save,
            refreshMounts ?? (() => {}), retryMounts ?? (() => {}), mountIcon);
        minions = new(config.Minions, minionSummary, refreshMinions ?? (() => {}), save, mountIcon);
        readiness = new(config.Readiness, readinessController, save);
        fashion = new(config, fashionSummary, save, refreshFashion ?? (() => {}), retryFashion ?? (() => {}), mountIcon);
        config.RepairLayout();
        this.config = config; this.snapshot = snapshot; this.faults = faults;
        this.save = save; this.refresh = refresh; this.open = open; this.export = export;
        this.systemReducedMotion = systemReducedMotion;
        this.iconFont = iconFont ?? (() => UiBuilder.IconFont);
        navigation = PageOrder.Select(p => new SentinelModernNavItem(p.ToString(), null, PageTitle(p))
        {
            DrawIcon = context => DrawIcon(Icon(p), context.DrawList, context.Minimum, context.Maximum, context.Colour),
        }).ToArray();
        Size = new(config.ExpandedWidth, config.ExpandedHeight);
        SizeCondition = ImGuiCond.FirstUseEver;
    }
    private static FontAwesomeIcon Icon(HubPage p) => p switch
    {
        HubPage.Dashboard => FontAwesomeIcon.Home, HubPage.Workflows => FontAwesomeIcon.Play, HubPage.Plugins => FontAwesomeIcon.Cubes,
        HubPage.Profiles => FontAwesomeIcon.Users, HubPage.Dependencies => FontAwesomeIcon.Link, HubPage.PlayerInspector=>FontAwesomeIcon.Search, HubPage.RecentActivity=>FontAwesomeIcon.Bell,
        HubPage.Navigation => FontAwesomeIcon.Map, HubPage.Utilities => FontAwesomeIcon.Tools, HubPage.TreasureMaps => FontAwesomeIcon.Map, HubPage.DeathRecaps => FontAwesomeIcon.Heartbeat, HubPage.Diagnostics => FontAwesomeIcon.Heartbeat,
        HubPage.Appearance => FontAwesomeIcon.Palette, HubPage.Mounts => FontAwesomeIcon.Horse, HubPage.Fashion => FontAwesomeIcon.Umbrella,
        HubPage.Readiness => FontAwesomeIcon.Check, _ => FontAwesomeIcon.InfoCircle,
    };
    public static string PageTitle(HubPage p) => p==HubPage.Production ? "Leves and Workshop" : p==HubPage.Planning ? "Planning centre" : p==HubPage.Workflows ? "Active Workflows" : p == HubPage.DeathRecaps ? "Death Recaps" : p == HubPage.TreasureMaps ? "Treasure Maps" : p == HubPage.Mounts ? "Mounts / Minions" : p == HubPage.Fashion ? "Fashion Accessories" : p == HubPage.Dependencies ? "Health" : p==HubPage.PlayerInspector?"Player Inspector":p==HubPage.RecentActivity?"Recent Activity":p.ToString();
    public override void PreDraw()
    {
        style.Pop();
        var layout = Appearance.Resolve(config.Theme);
        modern = layout is 1 or 2;
        obsidian = layout == Obsidian.Theme;
        var scale = ImGuiHelpers.GlobalScale;
        Flags = modern ? SentinelModernWindowChrome.UseCustomHeader(ImGuiWindowFlags.None) : ImGuiWindowFlags.None;
        if (obsidian) Flags |= ImGuiWindowFlags.NoBackground;
        obsidianScope = obsidian ? ObsidianStyle.Push(config.Design, Fonts) : default;
        if (modern) style.PushAppShell(scale);
        SentinelWindowOpacity.Prepare(config.WindowOpacity, modern);
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(Minimum.X, modern && config.Collapsed ? HeaderHeight : Minimum.Y),
            MaximumSize = new(float.MaxValue, modern && config.Collapsed ? HeaderHeight : float.MaxValue),
        };
        if (modern) ImGui.SetNextWindowCollapsed(false, ImGuiCond.Always);
        if (pendingSize is { } next) { Size = next; SizeCondition = ImGuiCond.Always; pendingSize = null; }
        else SizeCondition = ImGuiCond.FirstUseEver;
        classicOpacity = modern ? default : SentinelWindowOpacity.PushForeground(config.WindowOpacity);
    }
    public override void PostDraw()
    {
        classicOpacity.Dispose();
        style.Pop();
        obsidianScope.Dispose();
        obsidianScope = default;
    }
    public override void Draw()
    {
        frameSize = ImGui.GetWindowSize();
        if (obsidian)
        {
            DrawObsidian();
            return;
        }
        if (modern)
        {
            SentinelModernAppShell.Draw(new("SentinelHub.Modern", "Sentinel Hub", NavigationPage.ToString())
            {
                Scale = ImGuiHelpers.GlobalScale, DeltaTime = ImGui.GetIO().DeltaTime,
                Layout = SentinelModernAppLayoutOptions.Compact with { RailButtonSize = Math.Clamp((frameSize.Y / ImGuiHelpers.GlobalScale - 108) / PageOrder.Length - 8,16,42) },
                ContextLabel = PageTitle(config.Page),
                ReducedMotion = config.ReducedMotion || systemReducedMotion(),
                EnableWindowDragging = true,
                RequestCollapse = ToggleCollapse, CollapseTooltip = config.Collapsed ? "Expand" : "Minimize", IsCollapsed = config.Collapsed,
                RequestClose = () => IsOpen = false,
                CanvasOpacity = SentinelWindowOpacity.Normalize(config.WindowOpacity),
                WindowOpacity = Opacity,
                DrawPluginIcon = DrawCrest,
            }, shell, navigation, id => { config.Page = Enum.Parse<HubPage>(id); save(); },
            () => { if (!config.Collapsed) DrawPage(); });
        }
        else
        {
            Opacity.DrawClassic(ImGuiHelpers.GlobalScale);
            ImGui.SetNextItemWidth(-1);
            var page = Array.IndexOf(PageOrder, NavigationPage);
            var names = PageNames;
            if (ImGui.Combo("##Page", ref page, names, names.Length)) { config.Page = PageOrder[page]; save(); }
            DrawPage();
        }
    }
    private void DrawCrest(SentinelModernIconDrawContext context)
    {
        if (crest is null) DrawDefaultCrest(context);
        else crest.Draw(context, DrawDefaultCrest);
    }

    private void DrawDefaultCrest(SentinelModernIconDrawContext context)
        => DrawIcon(FontAwesomeIcon.ShieldAlt, context.DrawList, context.Minimum, context.Maximum, SentinelThemePalette.Text);

    private HubPage NavigationPage => config.Page switch
    {
        HubPage.Minions => HubPage.Mounts,
        HubPage.Workflows or HubPage.Planning or HubPage.Production => HubPage.Dashboard,
        _ => config.Page
    };

    private void CollectionTab(string label, HubPage target)
    {
        var selected = config.Page == target;
        if (selected) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive]);
        if (ImGui.SmallButton(label) && !selected) { config.Page = target; save(); }
        if (selected) ImGui.PopStyleColor();
    }
    public void OpenMount(uint id)
    {
        config.Page = HubPage.Mounts; mounts.Select(id); OpenAndExpand(); save();
    }
    public void OpenFashion(uint? id)
    {
        config.Page = HubPage.Fashion; fashion.Select(id); OpenAndExpand(); save();
    }
    public void ClearIdentification() => identification = null;
    public void OpenPlayerInspector(){config.Page=HubPage.PlayerInspector;OpenAndExpand();save();}
    public void OpenIdentification(PlayerIdentification result)
    {
        identification = result;
        if (result.Fashion.State == IdentificationState.Found) OpenFashion(result.Fashion.Id);
        else if (result.Mount.State == IdentificationState.Found) OpenMount(result.Mount.Id);
        else if (config.FashionContextMenuEnabled) OpenFashion(null);
        else { config.Page=HubPage.Mounts; mounts.Select(null); OpenAndExpand(); save(); }
    }
    private void DrawIdentification()
    {
        if (identification is not {} result) return;
        ImGui.TextWrapped("Last player identification (snapshot at your click)");
        string Status(IdentificationPart part) => part.State switch {
            IdentificationState.None => "None active", IdentificationState.Off => "Lookup disabled",
            IdentificationState.Found => "Identified #" + part.Id, IdentificationState.UnknownId => "Unknown ornament #" + part.Id,
            _ => "Unavailable; identify a loaded player again",
        };
        ImGui.TextWrapped("Mount: " + Status(result.Mount));
        ImGui.TextWrapped("Fashion accessory: " + Status(result.Fashion));
        if (result.Mount.State == IdentificationState.Found && Button("View identified mount")) OpenMount(result.Mount.Id);
        if (result.Fashion.State == IdentificationState.Found && Button("View identified accessory")) OpenFashion(result.Fashion.Id);
        if (Button("Dismiss identification")) ClearIdentification();
        ImGui.Separator();
    }
    public void OpenAndExpand()
    {
        more = overview = false;
        draft = null;
        IsOpen = true;
        if (config.Collapsed) ToggleCollapse();
    }
    public void ToggleCollapse()
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (config.Collapsed)
        {
            config.Collapsed = false;
            var width = frameSize.X > 0 ? frameSize.X / scale : config.ExpandedWidth;
            pendingSize = new Vector2(Math.Max(Minimum.X, width), config.ExpandedHeight);
        }
        else
        {
            config.ExpandedWidth = Math.Max(Minimum.X, frameSize.X / scale);
            config.ExpandedHeight = Math.Max(Minimum.Y, frameSize.Y / scale);
            config.Collapsed = true;
            pendingSize = new(config.ExpandedWidth, HeaderHeight);
        }
        save();
    }
    private void DrawPage()
    {
        if (!modern)
        {
            ImGui.TextWrapped(PageTitle(config.Page));
            ImGui.Separator(); ImGui.Spacing();
        }
        if(config.Page is HubPage.Dashboard or HubPage.Workflows)
        {
            if(ImGui.Button("What should I do next?"))OpenDesk("plan");
            ImGui.SameLine();if(ImGui.Button("Search"))OpenDesk("search");
            if(ImGui.Button("Leves and Workshop"))OpenProduction("leve-queue");
            if(ImGui.Button("Daily overview"))OpenDesk("today");
            ImGui.SameLine();if(ImGui.Button("Notifications"))OpenDesk("alerts");
        }
        if (config.Page is HubPage.Dashboard or HubPage.Workflows)
        {
            if (ImGui.SmallButton(config.Page==HubPage.Workflows?"Back to dashboard":"Active Workflows"))
                Navigate((int)(config.Page==HubPage.Workflows ? HubPage.Dashboard : HubPage.Workflows));
        }
        if (config.Page is HubPage.Mounts or HubPage.Minions)
        {
            CollectionTab("Mounts", HubPage.Mounts);
            ImGui.SameLine();
            CollectionTab("Minions", HubPage.Minions);
            ImGui.Separator();
        }
        if (config.Page is HubPage.Mounts or HubPage.Fashion) DrawIdentification();
        if (config.Page is HubPage.Readiness or HubPage.TreasureMaps or HubPage.Plugins) DrawSupplyWarning();
        switch (config.Page)
        {
            case HubPage.Dashboard: DrawDashboard(); break;
            case HubPage.Workflows: DrawWorkflows(); break;
            case HubPage.Production: DrawProduction(); break;
            case HubPage.Navigation: DrawNavigation(); break;
            case HubPage.Planning: DrawDesk(); break;
            case HubPage.Plugins: DrawPlugins(); break;
            case HubPage.Profiles: DrawProfiles(); break;
            case HubPage.Dependencies:
                NavigationShortcut(true);
                var appearanceState=Controls[LookOwner.Prism];
                if(appearanceState.Ready)
                {
                    SafeText($"Prism · {appearanceState.Int("Conflicts")} compatibility conflicts · {appearanceState.Int("Outstanding")} outstanding elements");
                    if(ImGui.SmallButton("Check UI coverage"))OpenControls(LookPage.Coverage);
                }
                var hud=HudSummary();
                SafeText($"HUD · {hud.Line} · {hud.Detail}");
                if(ImGui.SmallButton("Review HUD rendering conflicts"))OpenControls(LookPage.HudElements);
                health.Draw();
                break;
            case HubPage.Utilities: DrawUtilities(); break;
            case HubPage.Diagnostics: DrawDiagnostics(); break;
            case HubPage.Appearance: DrawAppearance(); break;
            case HubPage.About: DrawAbout(); break;
            case HubPage.Mounts: mounts.Draw(); break;
            case HubPage.Minions: minions.Draw(); break;
            case HubPage.Readiness: readiness.Draw(); break;
            case HubPage.Fashion: fashion.Draw(); break;
            case HubPage.PlayerInspector: inspector.Draw(); break;
            case HubPage.RecentActivity: activity.Draw(); break;
            case HubPage.TreasureMaps: treasures.Draw(); break;
            case HubPage.DeathRecaps: deaths.Draw(); break;
        }
        if (Notice.Length > 0) { ImGui.Spacing(); ImGui.TextWrapped(Notice); }
    }
    private void DrawDashboard()
    {
        var s = snapshot();
        ImGui.TextWrapped("Optional ecosystem overview. Loaded means enabled in Dalamud; it does not prove gameplay readiness or an internal automation toggle.");
        ImGui.TextWrapped(s.DiscoveryAvailable ? "Inventory captured: " + s.CapturedAt.ToLocalTime().ToString("T") : "Inventory unavailable. Previous observations are not shown as current.");
        if (Button("Refresh inventory")) refresh();
        foreach (var p in s.Plugins) PluginCard(p, false);
    }
    private void DrawPlugins()
    {
        ImGui.TextWrapped("Detailed settings stay in their owning plugins. Settings commands may toggle an already-open window.");
        if(ImGui.Button("Versions and release notes"))OpenDesk("updates");
        NavigationShortcut(true);
        foreach (var p in snapshot().Plugins) PluginCard(p, true);
    }
    private void PluginCard(PluginStatus plugin, bool detailed)
    {
        var current = snapshot();
        var observedHealth = healthView();
        if (!ReferenceEquals(presentationSnapshot, current) || !ReferenceEquals(presentationHealth, observedHealth))
        {
            presentationSnapshot = current;
            presentationHealth = observedHealth;
            pluginPresentations.Clear();
        }

        if (!pluginPresentations.TryGetValue((plugin, detailed), out var presentation))
        {
            var details = new List<string> { StatusPolicy.PresenceText(plugin.State) };
            if (plugin.State is not (Presence.Missing or Presence.Unknown))
            {
                details.Add("Installed version: " + plugin.Version);
                details.Add(plugin.IsDev ? "Installation: development" : "Installation: live");
            }
            var links = StatusPolicy.IntegrationDetails(current, plugin.Component.Id, NavigationStatus).ToArray();
            if (links.Length > 0)
            {
                details.Add("Integrations depend on the features you enable");
                details.AddRange(links);
            }
            var check = observedHealth.Checks.FirstOrDefault(c => c.Id == plugin.Component.Id);
            if (observedHealth.Available && check is not null)
            {
                details.Add(check.Explanation);
                if (check.PublicVersion != "Unknown")
                    details.Add("Public catalog version: " + check.PublicVersion);
            }

            var status = plugin.State switch
            {
                Presence.Loaded => "LOADED",
                Presence.Disabled => "DISABLED",
                Presence.Missing => "NOT INSTALLED",
                Presence.Degraded => "RESTRICTED",
                _ => "UNKNOWN",
            };
            SentinelCardAction settings = new("Open settings", plugin.State == Presence.Loaded,
                () => Open(plugin.Component.Id, false));
            SentinelCardAction? diagnostics = detailed && plugin.Component.DiagnosticsCommand is not null
                ? new("Open diagnostics", plugin.State == Presence.Loaded, () => Open(plugin.Component.Id, true)) : null;
            if (plugin.Component.Id is LevesId or WorkshopId or ScheduleId && diagnostics==null)
                diagnostics=new SentinelCardAction("Manage",plugin.State==Presence.Loaded,()=>
                    OpenProduction(plugin.Component.Id switch {LevesId=>"leve-queue", WorkshopId=>"leve-production",_=>"leve-schedule"}));
            if (plugin.Component.Id is "SentinelExchange" or "SentinelGoals" && diagnostics==null)
                diagnostics=new SentinelCardAction("Manage",plugin.State==Presence.Loaded,()=>
                    OpenProduction(plugin.Component.Id=="SentinelGoals"?"counter-sync":"find-vendors"));
            if (plugin.Component.Id == PrismBridge.Id)
                diagnostics = new SentinelCardAction("Native appearance", true, OpenNativeAppearance);
            presentation = new(status, details.ToArray(), settings, diagnostics);
            pluginPresentations[(plugin, detailed)] = presentation;
        }

        // Each sibling is independently installable. Neither a missing plugin nor a paused
        // automation means the Hub itself is missing a required dependency.
        SentinelStatusCard.DrawPlugin(plugin.Component.Id, plugin.Component.Name, presentation.Status,
            plugin.State == Presence.Loaded, false, ControlScale, plugin.Component.Purpose, presentation.Details, presentation.Settings, presentation.Diagnostics);
    }

    private sealed record PluginPresentation(string Status, string[] Details,
        SentinelCardAction Settings, SentinelCardAction? Diagnostics);

    private void DrawProfiles()
    {
        if(ImGui.SmallButton("Leves profiles and settings"))OpenProduction("leve-settings");
        if(ImGui.SmallButton("Navigation profiles"))Navigate((int)HubPage.Navigation);
        var p = snapshot().Plugins.Single(x => x.Component.Id == "SentinelProfiles");
        PluginCard(p, false);
        var v=profilesView();
        if(v.Availability!=ProfilesAvailability.Ready)
        {
            var message=p.State==Presence.Missing?"Sentinel Profiles is not installed.":p.State==Presence.Disabled?"Enable Sentinel Profiles to view your saved profiles.":
                "Profiles status is unavailable. Update/enable a compatible Sentinel Profiles build (0.2.1.8+) or open its settings.";
            Card("profiles-contract","UNAVAILABLE",SentinelModernPillTone.Neutral,[message]);
            if(Button("Refresh Profiles"))refreshProfiles();
            return;
        }
        var currentTone = v.Applying ? SentinelCardTone.Neutral : v.Match switch
        {
            "Matched" when v.LastAppliedId is not null => SentinelCardTone.Enabled,
            "Drifted" => SentinelCardTone.Warning,
            _ => SentinelCardTone.Neutral,
        };
        var currentStatus = v.Applying ? "APPLYING" : v.Match == "NoProfileApplied" ? "NONE APPLIED" : v.Match.ToUpperInvariant();
        SentinelStatusCard.Draw("profiles-current", "Current Profile", currentStatus, currentTone, ControlScale,
            "Last applied: " + v.LastApplied, ["Selected: " + v.Selected, "Last applied: " + v.LastApplied, "Match / drift: " + currentStatus]);
        ImGui.TextWrapped("Available Profiles");
        if(Button("Refresh Profiles"))refreshProfiles();
        if(v.Profiles.Length==0)ImGui.TextWrapped("No profiles have been created. Open Sentinel Profiles to create one.");
        foreach(var profile in v.Profiles)
        {
            var selected = profile.Id == v.SelectedId;
            var lastApplied = profile.Id == v.LastAppliedId;
            var matching = !v.Applying && lastApplied && v.Match == "Matched";
            var drifted = !v.Applying && lastApplied && v.Match == "Drifted";
            var status = matching ? "MATCHED" : drifted ? "DRIFTED" : lastApplied ? "LAST APPLIED" : selected ? "SELECTED" : "SAVED";
            SentinelStatusCard.Draw("profile-" + profile.Id, profile.Name, status,
                matching ? SentinelCardTone.Enabled : drifted ? SentinelCardTone.Warning : SentinelCardTone.Neutral,
                ControlScale, details: [selected ? "Selected in Sentinel Profiles" : "Saved in Sentinel Profiles",
                    lastApplied ? "Last applied profile. Match: " + v.Match : "Previous application status is not tracked."],
                primary: new("Open in Profiles", !v.Applying, () => openProfile(profile.Id)));
        }
        if(profilesNotice() is {} notice)ImGui.TextWrapped(notice);
    }
    private void DrawUtilities()
    {
        compatibility.Draw();
        var view = antiAfkView();
        ImGui.TextWrapped("Prevent AFK Disconnect");
        var enabled = config.AntiAfkEnabled;
        var label = view.ControlLabel(enabled);
        var changed = modern
            ? SentinelModernSwitch.Draw("anti-afk-enable", label, ref enabled, shell.Motion, ControlScale)
            : ImGui.Checkbox(label + "###anti-afk-enable", ref enabled);
        if (changed) { config.AntiAfkEnabled = enabled; save(); }
        ImGui.Separator(); ImGui.Spacing();
        DrawQuestConvenience();
        ImGui.Separator(); ImGui.Spacing();
        DrawLatency();
        foreach (var p in UtilityRegistry.Planned)
            Card(p.Name, "PLANNED", SentinelModernPillTone.Neutral, [p.Name, p.Status, p.NextGate]);
    }
    private void DrawLatency()
    {
        var view = latencyView();
        ImGui.TextWrapped("Latency / Weaving");
        var mode = (int)config.LatencyMode;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##latency-mode", ref mode, new[] { "Off", "Measure only", "Compensate" }, 3))
        { config.LatencyMode = (LatencyMode)mode; save(); }
        ImGui.TextWrapped(view.Description);
        ImGui.TextWrapped("Reduces added response delay for your own instant spells, weaponskills and abilities. Fixed 40 ms response buffer and maximum 250 ms correction per action.");
        ImGui.TextWrapped("Measure only observes without adjusting. Cast-time actions and long/special locks are excluded. Keep other animation-lock tools disabled; detected NoClippy or XivAlexander blocks this module.");
        ImGui.TextWrapped("Samples / applied adjustments: " + view.Samples + " / " + view.Adjustments);
        ImGui.TextWrapped(view.Samples == 0 ? "No eligible action response measured yet." :
            $"Action response: {view.LastResponseMs:0} ms last / {view.AverageResponseMs:0} ms average");
        ImGui.TextWrapped($"Last calculated correction: {view.LastReductionMs:0} ms; applied total: {view.TotalReductionMs:0} ms");
        ImGui.TextWrapped("Measurements include server and frame delay; they are not network ping. Counts reset when an active mode restarts. Set Off before retrying a stopped module.");
    }
    private void DrawQuestConvenience()
    {
        var view = questView();
        ImGui.TextWrapped("Quest Convenience");
        var enabled = config.QuestConvenienceEnabled;
        if (QuestToggle("quest-enable", "Enable Quest Convenience", ref enabled)) { config.QuestConvenienceEnabled = enabled; save(); }
        ImGui.TextWrapped(view.Description);
        ImGui.TextUnformatted("Dialogue");
        var dialogue = config.QuestDialogue;
        if (QuestToggle("quest-dialogue", "Skip ordinary dialogue", ref dialogue)) { config.QuestDialogue = dialogue; save(); }
        ImGui.TextWrapped(view.Dialogue);
        ImGui.Spacing();

        ImGui.TextUnformatted("Standard Cutscene Skipping");
        var cutscenes = config.QuestCutscenes;
        if (QuestToggle("quest-cutscenes", "Request supported cutscene skips", ref cutscenes)) { config.QuestCutscenes = cutscenes; save(); }
        var autoConfirm = config.QuestAutoConfirmCutscenes;
        ImGui.BeginDisabled(!cutscenes);
        if (QuestToggle("quest-confirm-cutscenes", "Automatically confirm skip dialogs", ref autoConfirm))
        { config.QuestAutoConfirmCutscenes = autoConfirm; save(); }
        ImGui.EndDisabled();
        ImGui.TextWrapped(view.Cutscene);
        ImGui.TextWrapped("Forced MSQ Roulette cutscenes are outside standard skipping. See Compatibility for conflicts.");
        ImGui.Spacing();

        ImGui.TextWrapped("Reward selection");
        var reward = (int)config.QuestRewardMode;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##quest-reward-mode", ref reward,
            new[] { "Manual", "First reward", "Current job (otherwise first)", "Allagan piece (otherwise first)" }, 4))
        { config.QuestRewardMode = (QuestRewardSelectionMode)reward; save(); }
        ImGui.TextWrapped("Automatic reward modes select a choose-one reward and press Complete when ready. Guaranteed rewards are left unchanged.");
        ImGui.TextWrapped(view.Reward);
    }
    private bool QuestToggle(string id, string label, ref bool value) => modern
        ? SentinelModernSwitch.Draw(id, label, ref value, shell.Motion, ControlScale)
        : ImGui.Checkbox(label, ref value);
    private void DrawDiagnostics()
    {
        ImGui.TextWrapped("Optional troubleshooting. Live history stays in memory and clears when Hub unloads or the game closes.");
        ImGui.TextWrapped("Export saves one sentinel-diagnostics.zip, replacing the previous export. Nothing is saved here automatically.");
        ImGui.TextWrapped("The ZIP contains structured JSON and a readable summary: known Sentinel versions, health, dependency responses, bounded Hub faults and compatible provider counters.");
        ImGui.TextWrapped("Credentials, configuration contents, names, private IDs, chat, paths and arbitrary provider text are excluded. Unsupported provider/profile state stays unavailable.");
        if (Button("Export Sentinel Diagnostics")) export();
        if (Button("Refresh observations")) refresh();
        var entries = faults.Snapshot();
        if (entries.Length == 0) ImGui.TextWrapped("No recent Hub faults.");
        foreach (var e in entries.Reverse()) ImGui.TextWrapped(e.At.ToLocalTime().ToString("T") + "  " + e.Code);
        if (Button("Clear recent Hub faults")) faults.Clear();
    }
    private ThemeManagerPanel? themeManager;
    internal ThemeManagerPanel ThemeManager => themeManager ??= new();

    internal void PreviewLiquidCrystal()
    {
        NativeSection = false;
        opacityEdit = null;
        config.Page = HubPage.Appearance;
        ThemeManager.PreviewLiquidCrystal(config.Theme);
    }

    private void DrawAppearance()
    {
        if (DrawAppearanceTarget()) return;
        ThemeManager.Draw(config.Theme);
        if (ImGui.CollapsingHeader("Hub window settings"))
        {
            if (obsidian) config.Design.Draw(save, false);
            var reduced = config.ReducedMotion;
            if (ObsidianStyle.Checkbox("Reduce Hub motion", ref reduced))
            {
                config.ReducedMotion = reduced;
                save();
            }
            ImGui.TextWrapped("Hub respects Dalamud’s reduced motion preference.");
        }
    }
    private void DrawAbout()
    {
        Card("about", "MVP", SentinelModernPillTone.Accent,
            ["Sentinel Hub " + (typeof(MainWindow).Assembly.GetName().Version?.ToString(4) ?? "Unknown"), "Optional Sentinel ecosystem control center.",
             "SentinelCore UI is bundled with Hub.",
             "Other Sentinel plugins work normally when Hub is disabled or absent.",
             "Camera, HUD rendering, hunt policy, Frontline strategy, gear switching, Profiles and Relay remain owned by their existing plugins.",
             "Source: github.com/MarshalTitan/SentinelHub"]);
    }
    private void Open(string id, bool diagnostics)
    {
        Notice = open(id, diagnostics) ? "Settings command sent." : "Settings unavailable. Refresh inventory or use the owning plugin command.";
    }
    private static bool Button(string text) => ImGui.Button(text, new Vector2(-1, Math.Max(ImGui.GetFrameHeight(), 28 * ImGuiHelpers.GlobalScale)));
    private void Card(string id, string status, SentinelModernPillTone tone, IEnumerable<string> lines,
        IReadOnlyList<(string Label, bool Enabled, Action Click)>? actions = null, bool actionsOnRight = false)
    {
        var text = lines as string[] ?? lines.ToArray();
        var scale = ControlScale;
        var style = ImGui.GetStyle();
        var padding = modern ? new Vector2(14, 12) * scale : style.WindowPadding;
        var innerWidth = Math.Max(80, ImGui.GetContentRegionAvail().X - 2 * padding.X);
        var width = innerWidth - 16 * scale;
        var actionWidth = Math.Max(140 * scale, actions?.Max(a => ImGui.CalcTextSize(a.Label).X + 24 * scale) ?? 0);
        var sideBySide = actionsOnRight && actions is { Count: > 0 } && width >= actionWidth + 260 * scale + 16 * scale;
        var textWidth = sideBySide ? innerWidth - actionWidth - 4 * style.CellPadding.X : innerWidth;
        var spacing = style.ItemSpacing.Y;
        var textHeight = text.Sum(s => ImGui.CalcTextSize(s, false, textWidth).Y)
            + Math.Max(0, text.Length - 1) * 2 * spacing
            + (modern ? SentinelModernStatusPill.Measure(new(status, tone), scale).Y + (text.Length > 0 ? spacing : 0) : 0);
        var actionCount = actions?.Count ?? 0;
        var actionsHeight = actionCount * 28 * scale + Math.Max(0, actionCount - 1) * spacing;
        // Keep normal card padding, without counting trailing row gaps or spare wrap width.
        var height = MathF.Ceiling(2 * padding.Y + (sideBySide
            ? Math.Max(textHeight, actionsHeight) + 2 * style.CellPadding.Y
            : textHeight + (actionCount > 0 ? spacing + actionsHeight : 0))) + 1;
        if (modern)
        {
            using var card = SentinelModernGlassCard.Begin(id, new() { Size = new(0, height / scale) }, scale);
            if (card.IsVisible) Body();
        }
        else
        {
            using var card = SentinelModernCard.Begin(id, new(0, height));
            if (card.IsVisible) Body();
        }
        ImGui.Spacing();
        void Body()
        {
            if (sideBySide && ImGui.BeginTable("##PluginActions", 2, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.NoSavedSettings))
            {
                ImGui.TableSetupColumn("Information", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, actionWidth);
                ImGui.TableNextColumn(); Information();
                ImGui.TableNextColumn(); Actions();
                ImGui.EndTable();
            }
            else { Information(); Actions(); }
        }
        void Information()
        {
            if (modern) SentinelModernStatusPill.Draw(new(status, tone), shell.Motion, scale);
            for (var i = 0; i < text.Length; i++)
            {
                ImGui.TextWrapped(text[i]);
                if (i + 1 < text.Length) ImGui.Spacing();
            }
        }
        void Actions()
        {
            if (actions is not null) foreach (var a in actions)
            {
                ImGui.BeginDisabled(!a.Enabled);
                if (Button(a.Label)) a.Click();
                ImGui.EndDisabled();
            }
        }
    }
    private void DrawIcon(FontAwesomeIcon icon, ImDrawListPtr draw, Vector2 min, Vector2 max, Vector4 colour)
    {
        ImGui.PushFont(iconFont());
        try
        {
            var text = icon.ToIconString();
            var size = ImGui.CalcTextSize(text);
            draw.AddText(min + (max - min - size) / 2, ImGui.GetColorU32(colour), text);
        }
        finally { ImGui.PopFont(); }
    }
    public void Dispose() { style.Dispose(); shell.Dispose(); }
}
