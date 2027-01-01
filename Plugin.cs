using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.Diagnostics;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.UI;
using SentinelHub.Utilities.AntiAfk;
using SentinelHub.Utilities.Quest;
using SentinelHub.Utilities.Latency;
using SentinelHub.Mounts;
using SentinelHub.Fashion;
using SentinelHub.Identification;
using SentinelHub.Health;
using SentinelHub.Compatibility;
using SentinelHub.Inspection;
using SentinelHub.Coordination;
using SentinelHub.Activity;
using SentinelHub.Profiles;
using SentinelHub.TreasureMaps;
using SentinelHub.DeathRecaps;
using SentinelHub.Readiness;
using SentinelHub.Collections;
using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace SentinelHub;
public sealed partial class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface Pi { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IClientState Client { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] internal static IPlayerState Player { get; private set; } = null!;
    [PluginService] internal static IUnlockState Unlocks { get; private set; } = null!;
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static ITargetManager Targets { get; private set; } = null!;
    [PluginService] internal static IGameInventory Inventory { get; private set; } = null!;
    [PluginService] internal static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] internal static IKeyState Keys { get; private set; } = null!;
    [PluginService] internal static IGamepadState Pad { get; private set; } = null!;
    [PluginService] internal static INotificationManager Notifications { get; private set; } = null!;
    [PluginService] internal static IPartyList Party { get; private set; } = null!;
    [PluginService] internal static IDutyState Duties { get; private set; } = null!;
    internal static SentinelCore.UI.GameIcons Icons { get; private set; } = null!;
    private readonly MountController mounts;
    private readonly PlayerIdentificationMenu identifyMenu;
    private readonly FashionController fashion;
    private readonly LatencyController latency;
    private readonly QuestConvenienceController quest;
    private readonly AntiAfkController antiAfk;
    private readonly WindowSystem windows = new("SentinelHub");
    private readonly Configuration.Configuration settings;
    private readonly SentinelCore.UI.ObsidianFonts fonts;
    private readonly IDisposable appearance;
    private readonly IDisposable hudStudio;
    private readonly FaultJournal faults = new();
    private readonly PluginDiscovery discovery;
    private readonly MainWindow window;
    private readonly QuickOpen quickOpen;
    private readonly PublicCatalog publicCatalog=new();
    private readonly HealthService health;
    private readonly CompatibilityScanner compatibility;
    private readonly PlayerInspector inspector;
    private readonly ActivityService activity;
    private readonly SentinelCore.UI.SentinelSignals signals;
    private readonly HubTimeline timeline;
    private readonly HubOperationsIpc operationsIpc;
    private readonly ProfilesIntegration profiles;
    private readonly TreasureController treasures;
    private readonly TreasureQueueWindow treasureWindow;
    private readonly DeathController deaths;
    private readonly DeathRecapWindow deathWindow;
    private readonly ReadinessController readiness;
    private readonly ReadinessWindow notificationWindow, partyReadinessWindow;
    private readonly MinionController minions;
    private readonly FrameworkProfiler performance=new();
    private volatile bool sessionInvalidated;
    private bool wasExpanded;
    private bool disposed;
    private volatile bool exportRequested;
    private volatile bool healthRefreshRequested;
    public Plugin()
    {
        settings = Pi.GetPluginConfig() as Configuration.Configuration ?? new() { Theme = SentinelCore.UI.Obsidian.Theme, ExpandedWidth = 1084, ExpandedHeight = 702 };
        settings.Normalize();
        Icons=new(Textures,Data);
        signals = new(Pi, SignalSource.Hub);
        timeline = new(signals.Emit);
        faults.Recorded += timeline.Fault;
        if(!LegacyActivityCleanup.TryRemove(Pi.GetPluginConfigDirectory()))faults.Record(FaultCode.ActivityHistoryCleanupUnavailable);
        activity=new();
        activity.Journal.Recorded += timeline.Recorded;
        operationsIpc=new(Pi,Framework,activity.Journal,faults);
        discovery = new(Pi, faults);
        discovery.Refresh(true);
        health=new(Pi,()=>discovery.Inventory,()=>discovery.Snapshot,publicCatalog,OwnCharacterKey);
        compatibility=new(Pi,()=>discovery.Inventory,()=>!discovery.PendingChange&&discovery.Available);
        compatibility.Tick(true);
        antiAfk = new(Pi, Client, settings, faults,ReadInventory);
        quest = new(Pi, Client, GameGui, Condition, Objects, Data, settings, faults,
            o=>compatibility.View.Effective(o),ReadInventory,AddonLifecycle,()=>compatibility.View);
        latency = new(Pi, Interop, Data, Client, Condition, Objects, settings, faults,()=>compatibility.View.Blocks(CompatibilityFeature.Latency),compatibility.LatencyReadiness);
        mounts = new(Data, Unlocks, Client, Player, Objects, Condition, faults);
        minions = new(Data, Unlocks, Client, Player, Objects, Condition, settings.Minions, Pi.GetPluginConfigDirectory());
        readiness = new(settings.Readiness, Client, Player, Condition, Objects, Party, Duties, Data, Unlocks, Inventory,
            () => faults.Record(FaultCode.ReadinessUnavailable), GameGui);
        readiness.WorkshopReserve = () =>
        {
            var gate = Pi.GetIpcSubscriber<int>("Sentinel.SentinelWorkshop.RepairReserve.v1");
            return gate.HasFunction ? gate.InvokeFunc() : 0;
        };
        notificationWindow = new(settings, readiness, false, Save, DrawCollectionIcon);
        partyReadinessWindow = new(settings, readiness, true, Save, DrawCollectionIcon);
        fashion = new(Data, Unlocks, Client, Player, Objects, Condition, faults);
        inspector=new(Objects,Player,Client,Framework,settings,()=>mounts.Ready&&fashion.Ready,
            new InspectionGameData(Data,Unlocks,()=>mounts.Ready&&fashion.Ready),()=>Targets.Target?.GameObjectId??0);
        profiles=new(Pi,()=>discovery.Inventory,()=>discovery.Available);
        var partyShare = new TreasurePartyShare(Client,Player,Party,Condition,Framework,SigScanner);
        treasures=new(settings.TreasureMaps,Chat,Client,Player,Objects,Framework,GameGui,Inventory,Data,SigScanner,Interop,Save,text=>ImGui.SetClipboardText(text),
            shareFlag:partyShare.Share);
        treasureWindow=new(settings,()=>treasures.View,treasures.Request,treasures.Configure,Save,
            systemReducedMotion:()=>Pi.UiBuilder.ShouldUseReducedMotion);
        quickOpen = new(discovery.Capture, Commands.ProcessCommand, faults, RevealPlugin);
        deaths=new(settings.DeathRecaps,Pi,Client,Condition,Objects,Party,Player,Data,Interop,SigScanner,()=>discovery.Inventory);
        window = new(settings, () => discovery.Snapshot, faults, Save, () => healthRefreshRequested=true,
            (id, diagnostics) => quickOpen.Open(id, diagnostics), Export,
            () => Pi.UiBuilder.ShouldUseReducedMotion, antiAfkView: () => antiAfk.View, questView: () => quest.View, latencyView: () => latency.View,
            mountView: () => mounts.View, refreshMounts: mounts.RequestRefresh, retryMounts: mounts.Retry, mountIcon: DrawCollectionIcon, fashionView: () => fashion.View, refreshFashion: fashion.RequestRefresh, retryFashion: fashion.Retry,
            healthView:()=>health.View,refreshHealth:()=>healthRefreshRequested=true,publicVersions:publicCatalog.Request,
            compatibilityView:()=>compatibility.View,inspectorView:()=>inspector.View,
            activityEntries:()=>activity.Journal.Snapshot(DateTimeOffset.UtcNow),clearActivity:activity.Journal.Clear,
            profilesView:()=>profiles.View,openProfile:profiles.RequestOpen,refreshProfiles:profiles.Refresh,profilesNotice:()=>profiles.Notice,
            dismissInspector:inspector.Clear,treasureView:()=>treasures.View,treasureRequest:treasures.Request,treasureChanged:treasures.Configure,
            deathView:()=>deaths.View,deathRequest:(action,id)=>deaths.Request(action,id),deathChanged:ConfigureDeaths,
            readinessController: readiness, minionView: () => minions.View, refreshMinions: minions.Refresh,
            crest: new SentinelCore.UI.SentinelPluginCrest(Textures, Path.Combine(Pi.AssemblyLocation?.DirectoryName ?? string.Empty, "assets", "icon.png")));
        treasures.Travel = new TreasureTeleport(Data, Condition, Objects, window.TreasureTravelPreferences);
        treasures.TeleportError = message => Notifications.AddNotification(new() { Title = "Treasure Maps", Content = message });
        window.Workflows = new(
            id=>SentinelCore.UI.WorkflowPort.Read(Pi,id),
            (id,action)=>(action is not ("Start" or "Resume") || MainWindow.CanBeginWorkflow()) &&
                SentinelCore.UI.WorkflowPort.Request(Pi,id,action),
            when=>Pi.GetIpcSubscriber<long,bool>("SentinelRewind.Focus.v1").InvokeFunc(when),
            channel=>Pi.GetIpcSubscriber<bool>(channel).InvokeFunc());
        window.Prism = new(request =>
        {
            if (!StatusPolicy.CanOpen(Catalog.Find(PrismBridge.Id), discovery.Capture(), true)) return null;
            var channel = Pi.GetIpcSubscriber<string, string>(SentinelCore.Ipc.NativeAppearance.Channel);
            return channel.HasFunction ? channel.InvokeFunc(request) : null;
        });
        window.Controls.Exchange=(channel,command)=>
        {
            var service=Pi.GetIpcSubscriber<string,string>(channel);
            return service.HasFunction?service.InvokeFunc(command):null;
        };
        window.DrawSwapSettings=()=>window.Controls.Exchange("Sentinel.ClassySentinel.SwapAppearance.v1","draw")=="ok";
        window.DrawContrastSettings=()=>
        {
            var channel=Pi.GetIpcSubscriber<string,bool>(SentinelCore.Ipc.Production.DrawHub("SentinelPrism"));
            return channel.HasFunction && channel.InvokeFunc("contrast");
        };
        window.Companions = new(channel =>
        {
            return ReadCard(channel);
        }, () => StatusPolicy.CanOpen(Catalog.Find(CompanionCards.Rewind), discovery.Capture(), true)
            && Pi.GetIpcSubscriber<bool>(CompanionCards.CaptureChannel).InvokeFunc(), () =>
        {
            var provider = Pi.GetIpcSubscriber<int>(CompanionCards.WindowChannel);
            return provider.HasFunction ? provider.InvokeFunc() : -1;
        });
        window.Art = new(Textures, Path.Combine(Pi.AssemblyLocation?.DirectoryName ?? string.Empty, "Assets", "Zones", "manifest.json"));
        deathWindow=new(settings,()=>deaths.View,(action,id)=>deaths.Request(action,id),ConfigureDeaths,Save,
            ()=>{settings.Page=Configuration.HubPage.DeathRecaps;window.OpenAndExpand();Save();},()=>Pi.UiBuilder.ShouldUseReducedMotion,DrawCollectionIcon);
        deaths.Recorded+=deathWindow.Show;
        identifyMenu = new(ContextMenu, Objects, Client, Player, Framework, Data, settings, () => mounts.Ready && fashion.Ready, window.OpenIdentification, ()=>{window.ClearIdentification();inspector.Clear();}, faults,
            ticket=>{inspector.Select(ticket);window.OpenPlayerInspector();});
        appearance = SentinelCore.UI.Appearance.Attach(Pi, "SentinelHub", true);
        hudStudio = SentinelCore.UI.HudStudio.Connect(Pi, "SentinelHub", Framework, Client, Player);
        fonts = new(Pi);
        window.Fonts = treasureWindow.Fonts = deathWindow.Fonts = notificationWindow.Fonts = partyReadinessWindow.Fonts = fonts;
        treasures.QueueChanged += timeline.Map;
        operationsIpc.BindProduction(Pi, () => Framework.IsInFrameworkUpdateThread ? readiness.ProductionState() : "", faults);
        operationsIpc.BindTreasure(Pi, treasures.QueueHint, faults);
        readiness.ActionSubmitted += timeline.ActionRequest;
        window.BindDesk();
        window.BindNavigation(discovery, treasures);
        windows.AddWindow(window);
        windows.AddWindow(treasureWindow);
        windows.AddWindow(deathWindow);
        windows.AddWindow(notificationWindow);
        windows.AddWindow(partyReadinessWindow);
        Commands.AddHandler("/shub", new CommandInfo(OnCommand) { HelpMessage = "Open Sentinel Hub. /shub production, leveling or workshop opens the embedded controls. /shub navigation opens MappingTheRealm controls. /shub movement, speed or mileage opens travel settings, live speed or history. /shub hud, prism, coverage, automatic, tracker or looks opens appearance controls. /shub liquid previews Liquid Crystal for plugins. /shub export saves a sanitized Sentinel diagnostics ZIP." });
        Pi.UiBuilder.Draw += Draw;
        Pi.UiBuilder.OpenConfigUi += Open;
        Pi.UiBuilder.OpenMainUi += Open;
        Framework.Update += Update;
        Duties.DutyCompleted+=TrackMatch;
        Client.Login+=InvalidateSession;
        Client.Logout+=OnLogout;
        Client.TerritoryChanged+=OnTerritory;
        Client.InstanceChanged+=OnTerritory;
        Condition.ConditionChange+=OnCondition;
        signals.Emit(SignalKind.Started);
    }
    private InstalledPlugin[] ReadInventory()=>discovery.Available?discovery.Inventory:throw new InvalidOperationException("Plugin inventory unavailable.");
    private void InvalidateSession()=>sessionInvalidated=true;
    private bool wasFallen;
    private long pollMatch;
    private void TrackMatch(Dalamud.Game.DutyState.IDutyStateEventArgs args)
    {
        window.FinishedDuty(Client.IsPvPExcludingDen);
        if (Client.IsPvPExcludingDen && args.TerritoryType.RowId==Client.TerritoryType)
            window.PvPCompleted++;
    }
    private void OnLogout(int _,int __)
    {
        window.EndDesk();
        window.PvPDeaths=window.PvPCompleted=0;
        window.PvPActivity="Outside PvP";
        wasFallen=false;
        InvalidateSession();
    }
    private void SampleMatch(long now)
    {
        if (now<pollMatch) return;
        pollMatch=now+500;
        try
        {
            if (!Client.IsPvPExcludingDen || Objects.LocalPlayer is not {} player)
            { wasFallen=false; window.PvPActivity="Outside PvP"; return; }
            if (!wasFallen && player.IsDead) window.PvPDeaths++;
            wasFallen=player.IsDead;
            var zone=Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(Client.TerritoryType)?.PlaceName.Value.Name.ExtractText();
            window.PvPActivity=(string.IsNullOrEmpty(zone)?"PvP":zone)+" · "+
                (wasFallen?"Defeated":Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]?"In combat":"In match");
        }
        catch { window.PvPActivity="Match data unavailable"; }
    }
    private void OnTerritory(uint _)=>InvalidateSession();
    private void OnCondition(Dalamud.Game.ClientState.Conditions.ConditionFlag flag,bool value)
    {
        if(value&&(flag is Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas or Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51))InvalidateSession();
    }
    private void ConfigureDeaths(){deaths.Configure();deathWindow.RefreshSettings();}
    private bool HasOpenWindow => window.IsOpen || treasureWindow.IsOpen || deathWindow.IsOpen
        || notificationWindow.IsOpen || partyReadinessWindow.IsOpen;
    private void Draw(){performance.Context(HasOpenWindow);using var timing=performance.Measure(HubService.Draw);windows.Draw();window.DrawMovementOverlay();}
    private void Update(IFramework _)
    {
        if(disposed)return;
        performance.Context(HasOpenWindow);using var updateTiming=performance.Measure(HubService.Update);
        if(sessionInvalidated){sessionInvalidated=false;window.Prism.Reset();window.ResetControls();window.Companions?.Reset();window.Workflows?.Reset();mounts.Invalidate();minions.Invalidate();fashion.Invalidate();identifyMenu.Invalidate();inspector.Clear();quest.Invalidate();}
        var expanded=window.IsOpen&&!settings.Collapsed;
        var forceHealth=healthRefreshRequested;healthRefreshRequested=false;
        var opened=expanded&&!wasExpanded;wasExpanded=expanded;
        window.TickNavigation(expanded,forceHealth||opened||discovery.PendingChange);
        using(performance.Measure(HubService.Discovery))discovery.Refresh(forceHealth||opened,expanded);
        window.DesktopTick(readiness,expanded);
        window.SampleMovement(expanded);
        window.Prism.Tick(expanded && settings.Page == Configuration.HubPage.Appearance && window.NativeSection,
            discovery.Snapshot, Environment.TickCount64);
        window.TickControls(expanded,discovery.Snapshot,Environment.TickCount64);
        window.Companions?.Tick(expanded, discovery.Snapshot, Environment.TickCount64);
        SampleMatch(Environment.TickCount64);
        window.Workflows?.Tick(expanded && settings.Page is Configuration.HubPage.Workflows or Configuration.HubPage.Dashboard or Configuration.HubPage.Planning or Configuration.HubPage.Production,
            discovery.Snapshot,Environment.TickCount64,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (expanded && settings.Page==Configuration.HubPage.Dashboard) window.UpdateActivityLayout();
        bool healthChanged,compatibilityChanged;
        using(performance.Measure(HubService.Health))healthChanged=health.Tick(forceHealth||opened,expanded);
        using(performance.Measure(HubService.Compatibility))compatibilityChanged=compatibility.Tick(forceHealth,settings.LatencyMode!=Utilities.LatencyMode.Off,settings.QuestConvenienceEnabled,expanded&&settings.Page==Configuration.HubPage.Utilities);
        using(performance.Measure(HubService.AntiAfk))antiAfk.Tick();
        using(performance.Measure(HubService.Quest))quest.Tick();
        using(performance.Measure(HubService.Latency))latency.Tick();
        if(healthChanged||compatibilityChanged)using(performance.Measure(HubService.Activity))activity.Observe(health.View,compatibility.View);
        using(performance.Measure(HubService.Mounts))mounts.Tick(expanded&&settings.Page==Configuration.HubPage.Mounts);
        using(performance.Measure(HubService.Minions))minions.Tick(expanded&&settings.Page==Configuration.HubPage.Minions);
        using(performance.Measure(HubService.Fashion))fashion.Tick(expanded&&settings.Page==Configuration.HubPage.Fashion);
        using(performance.Measure(HubService.Menu))identifyMenu.Tick();
        // The menu may have opened/restored Hub during this tick; evaluate visibility after consuming it.
        using(performance.Measure(HubService.Inspector))inspector.Tick(window.IsOpen&&!settings.Collapsed&&settings.Page==Configuration.HubPage.PlayerInspector);
        using(performance.Measure(HubService.Profiles))profiles.Tick(expanded && (settings.Page is Configuration.HubPage.Profiles or Configuration.HubPage.Navigation || window.ProfileControlsVisible || window.ProfilesPinned));
        using(performance.Measure(HubService.TreasureMaps))treasures.Tick();
        using(performance.Measure(HubService.DeathRecaps))deaths.Tick();
        using(performance.Measure(HubService.Readiness))readiness.Tick();
        if(expanded && SentinelCore.UI.Appearance.Resolve(settings.Theme) == SentinelCore.UI.Obsidian.Theme && settings.Page == Configuration.HubPage.Dashboard)
            window.SampleDashboard(readiness, opened);
        if(exportRequested){exportRequested=false;using(performance.Measure(HubService.Export))WriteExport();}
        timeline.InventoryBusy(readiness.InventoryActionPending);
        timeline.Drain();
    }
    private void DrawCollectionIcon(uint id, Vector2 size)
    {
        Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? wrap = null;
        try { if (Textures.TryGetFromGameIcon(id, out var texture)) texture.TryGetWrap(out wrap, out _); }
        catch { faults.Record(FaultCode.CollectionIconUnavailable); }
        if (wrap is not null) ImGui.Image(wrap.Handle, size);
        else ImGui.Dummy(size);
    }
    private void Open() => window.OpenAndExpand();
    private static string OwnCharacterKey()=>Player.IsLoaded&&Player.ContentId!=0?$"cid:{Player.ContentId:X16}":"";
    private void OnCommand(string _, string arguments)
    {
        var command=arguments.Trim();
        if(command.ToLowerInvariant() is "vendors" or "shopping" or "budgets" or "sync" or "production" or "leveling" or "workshop" or "batches")
        {
            Open();window.OpenProduction(command.ToLowerInvariant() switch {
                "vendors"=>"find-vendors","shopping"=>"vendor-list","budgets"=>"work-vendors","sync"=>"counter-sync",
                "leveling"=>"leve-target","workshop"=>"leve-production","batches"=>"leve-schedule",_=>"leve-queue"});return;
        }
        if(command.ToLowerInvariant() is "plan" or "today" or "search" or "sessions" or "alerts" or "backups" or "leves")
        {
            window.OpenDesk(command.ToLowerInvariant());Open();return;
        }
        if(command.ToLowerInvariant() is "movement" or "speed" or "mileage")
        {
            Open();window.OpenDashboardItem(Configuration.DashboardItem.Get(command.ToLowerInvariant() switch
            {"speed"=>"move-speed","mileage"=>"move-performance",_=>"move-options"}));return;
        }
        if(command.ToLowerInvariant() is "navigation" or "nav" or "mtr")
        {
            Open();window.OpenDashboardItem(Configuration.DashboardItem.Get("navigation"));return;
        }
        if (command.Equals("workflows", StringComparison.OrdinalIgnoreCase))
        {
            settings.Page=Configuration.HubPage.Workflows;
            Open(); Save(); return;
        }
        if (command.Equals("liquid", StringComparison.OrdinalIgnoreCase))
        {
            window.PreviewLiquidCrystal();
            Open();
            return;
        }
        if(window.OpenAppearanceCommand(command)){Open();Save();return;}
        var native = command.Equals("prism", StringComparison.OrdinalIgnoreCase);
        if (native || command.Equals("appearance", StringComparison.OrdinalIgnoreCase) ||
            command.Equals("themes", StringComparison.OrdinalIgnoreCase))
        {
            window.NativeSection = native;
            settings.Page = Configuration.HubPage.Appearance;
            Open();
            Save();
            return;
        }
        if(command.Equals("perf start",StringComparison.OrdinalIgnoreCase)){performance.Start();Chat.Print("[Sentinel Hub] Performance recording started (RAM only, ten-minute limit).");return;}
        if(command.Equals("perf report",StringComparison.OrdinalIgnoreCase)||command.Equals("perf stop",StringComparison.OrdinalIgnoreCase)){
            if(command.EndsWith("stop",StringComparison.OrdinalIgnoreCase))performance.Stop();
            foreach(var line in performance.Report())Chat.Print("[Sentinel Hub] "+line);return;
        }
        if (arguments.Trim().Equals("export", StringComparison.OrdinalIgnoreCase)) Export();
        else Open();
    }
    private void Save()
    {
        try { Pi.SavePluginConfig(window?.SharedConfig(settings)??settings); }
        catch { faults.Record(FaultCode.ConfigurationSaveUnavailable); }
    }
    private void Export(){exportRequested=true;window.Notice="Sentinel diagnostics export queued.";}
    private void WriteExport()
    {
        try
        {
            discovery.Refresh(true);
            var directory = Path.Combine(Pi.GetPluginConfigDirectory(), "diagnostics");
            health.Tick(true);
            var bundle = DiagnosticsBundle.Create(discovery.Snapshot,health.View,faults.Snapshot(),
                new ProviderDiagnosticsReader(Pi,OwnCharacterKey).Read(),settings.Version,Client.TerritoryType,Objects.LocalPlayer?.CurrentWorld.RowId??0,
                antiAfk.View,quest.View,latency.View,compatibility.View,activity.Journal.Snapshot(DateTimeOffset.UtcNow));
            DiagnosticsFile.Save(directory,bundle);
            activity.Add(ActivityCode.DiagnosticsSaved);
            window.Notice = "Saved " + DiagnosticsFile.FileName + " in Hub's diagnostics folder (replaces the previous export).";
            Chat.Print("[Sentinel Hub] " + window.Notice);
        }
        catch
        {
            faults.Record(FaultCode.ExportUnavailable);
            activity.Add(ActivityCode.DiagnosticsFailed);
            window.Notice = "Export could not be saved. Check configuration-folder access.";
        }
    }
    public void Dispose()
    {
        disposed = true;
        Framework.Update -= Update;
        faults.Recorded -= timeline.Fault;
        activity.Journal.Recorded -= timeline.Recorded;
        treasures.QueueChanged -= timeline.Map;
        readiness.ActionSubmitted -= timeline.ActionRequest;
        timeline.InventoryBusy(false);
        timeline.Drain(256);
        signals.Emit(SignalKind.Stopped);
        window.ShutdownDesk();
        signals.Dispose();
        Duties.DutyCompleted-=TrackMatch;
        Client.Login-=InvalidateSession;Client.Logout-=OnLogout;Client.TerritoryChanged-=OnTerritory;Client.InstanceChanged-=OnTerritory;
        Condition.ConditionChange-=OnCondition;
        performance.Stop();profiles.Dispose();
        deaths.Recorded-=deathWindow.Show;deaths.Dispose();deathWindow.Dispose();
        readiness.Dispose();notificationWindow.Dispose();partyReadinessWindow.Dispose();
        treasures.Dispose(); treasureWindow.Dispose();
        identifyMenu.Dispose();
        inspector.Clear();
        latency.Dispose();
        quest.Dispose();
        antiAfk.Dispose();
        operationsIpc.Dispose();
        publicCatalog.Dispose();
        fashion.Dispose();
        mounts.Dispose();
        minions.Dispose();
        Pi.UiBuilder.Draw -= Draw;
        Pi.UiBuilder.OpenConfigUi -= Open;
        Pi.UiBuilder.OpenMainUi -= Open;
        Commands.RemoveHandler("/shub");
        discovery.Dispose();
        windows.RemoveAllWindows();
        window.Dispose();
        fonts.Dispose();
        hudStudio.Dispose();
        appearance.Dispose();
    }
}
