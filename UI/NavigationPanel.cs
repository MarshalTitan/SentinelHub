using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelCore.Navigation;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using SentinelHub.Profiles;
using SentinelHub.TreasureMaps;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private MtrNavigation? provider;
    private MtrStatus? connection;
    internal MtrDependency NavigationInstall { get; set; }
    private bool HasCurrentConnection => NavigationInstall.Current && connection is { Enabled:true } &&
        connection.Version==NavigationInstall.Version?.ToString();
    internal string NavigationStatus => HasCurrentConnection ? ConnectionLabel(connection!) : NavigationInstall.Status;
    private MtrStatus[] routes=[];
    private readonly HashSet<string> failedRoutes=[];
    private long nextNavigation;
    private volatile string sharedPreferences="";
    private bool sharingPreferences;
    private string navigationResult="";
    private Action? requestNavigation;

    internal void BindNavigation(PluginDiscovery discovery, TreasureController treasures)
    {
        provider=new(Plugin.Pi,"SentinelHub",()=>Plugin.Client.TerritoryType,()=>Plugin.Objects.LocalPlayer?.Position)
            { AllowReplay=false };
        deskCleanup.Push(provider.Dispose);
        var pilot = new TreasureFlightPilot(provider, TreasureTravelPreferences, DirectInput);
        deskCleanup.Push(pilot.Dispose);
        treasures.Flight = new TreasureFlight(pilot);
        BindMovement();
        discovery.NavigationProbe=()=>connection is {} status ? ProbeNavigation(status) : Response.Unknown;
        sharedPreferences=JsonSerializer.Serialize(config.Navigation);
        try
        {
            var ipc=Plugin.Pi.GetIpcProvider<string>("SentinelHub.Navigation.Preferences.v1");
            ipc.RegisterFunc(()=>sharedPreferences);
            deskCleanup.Push(ipc.UnregisterFunc);
            sharingPreferences=true;
        }
        catch{sharingPreferences=false;}
    }

    private void ResetNavigationView()
    {
        ResetMovement();
        sharedPreferences=JsonSerializer.Serialize(config.Navigation);
        routes=[];failedRoutes.Clear();NavigationInstall=default;connection=null;requestNavigation=null;
        navigationResult="";nextNavigation=0;travelDraft=null;excludedIds=preferenceResult="";
    }

    private static Response ProbeNavigation(MtrStatus s)
    {
        if(Version.TryParse(s.Version,out var release) && release.Major<2)return Response.Incompatible;
        if(s.Status=="IPC unavailable")return Response.Unavailable;
        return StatusPolicy.NavigationState(s.Compatible,s.ApiVersion,s.IsReady,s.CanFly,s.Busy,
            s.Status.StartsWith("Loading",StringComparison.OrdinalIgnoreCase),
            s.Building,!string.IsNullOrEmpty(s.Error));
    }

    private static string ConnectionLabel(MtrStatus state)
    {
        if(!state.Installed)return "Not installed";
        if(!state.Enabled)return "Installed but disabled";
        var definition=Catalog.Dependencies.First(x=>x.Id=="MappingTheRealm");
        return StatusPolicy.DependencyText(new(definition,Presence.Loaded,state.Version,ProbeNavigation(state)));
    }

    // Poll on the framework thread, with no provider calls from a draw callback.
    internal void TickNavigation(bool visible,bool refreshRequested)
    {
        if(provider==null)return;
        if(provider.Owns)provider.Tick(); // Also drain an asynchronous stop with all windows closed.
        long now=Environment.TickCount64;
        var action=requestNavigation;requestNavigation=null;
        try
        {
            if(action==null && !refreshRequested && now<nextNavigation)return;
            nextNavigation=now+(visible?750:3500);
            // Inventory includes disabled installs. IPC, mesh and route state are independent.
            var inventory=MtrDependency.Inspect(Plugin.Pi);
            if(inventory!=NavigationInstall)pluginPresentations.Clear();
            NavigationInstall=inventory;
            if(refreshRequested)provider.Refresh();else provider.Tick();
            connection=provider.Snapshot;
            routes=Plugin.Client.IsLoggedIn?MtrNavigation.ReadAll(Plugin.Pi)
                .Where(r=>Catalog.Find(r.Plugin)!=null).DistinctBy(r=>r.Plugin)
                .OrderByDescending(r=>r.Owns).ThenByDescending(r=>r.Priority).ToArray():[];
            if(current!=null)ReviewRoutes();
            if(current!=null)
            {
                failedRoutes.RemoveWhere(id=>!routes.Any(r=>r.Plugin==id && !string.IsNullOrEmpty(r.Error)));
                foreach(var r in routes)
                    if(!NavigationPolicy.AvoidingObstacle(r) && !string.IsNullOrEmpty(r.Error) && failedRoutes.Add(r.Plugin))
                        Notify(FeedKind.Error,"Navigation",r.Plugin+" reported a navigation error. Review the route in Hub.");
            }
            if(action!=null){action();nextNavigation=0;}
        }
        catch{routes=[];connection=null;navigationResult="Navigation unavailable. Refresh after the provider finishes loading.";}
    }

    private (string Line,string Detail) NavigationSummary()
    {
        var status=NavigationStatus;
        var active=routes.FirstOrDefault(r=>r.Owns || r.Paused || r.Pending || !string.IsNullOrEmpty(r.Error));
        return (status,active==null?"No Sentinel route reported":NavigationPolicy.Summary(active));
    }

    private void NavigationShortcut(bool showCard)
    {
        var (line,detail)=NavigationSummary();
        if(ImGui.SmallButton("Navigation"))Navigate((int)HubPage.Navigation);
        if(showCard)DrawNavigationDependency();
        else SafeText("MappingTheRealm · "+line);
        SafeText(detail);
    }

    private void DrawNavigationDependency()
    {
        var state=NavigationInstall;
        var definition=Catalog.Dependencies.First(x=>x.Id=="MappingTheRealm");
        var description=definition.Purpose;
        if(state.Guidance.Length>0)description+=" "+state.Guidance;
        var status=NavigationStatus;
        if(state.Version!=null)status+=" · "+state.Version;
        SentinelCardAction? action=state.ActionLabel is {} label ? new(label,true,()=>
        {
            if(state.ShowRepository)MtrDependency.CopyRepository(Plugin.Pi);
            else requestNavigation=()=>
            {
                if(!MtrDependency.OpenSettings(Plugin.Pi))navigationResult="MappingTheRealm settings unavailable.";
            };
        }) : null;
        SentinelStatusCard.DrawPlugin(definition.Id,definition.Name,status,state.Current,false,
            ControlScale,description,primary:action);
    }

    private void SendNavigation(MtrStatus shown,string verb)
    {
        requestNavigation=()=>
        {
            var active=routes.FirstOrDefault(x=>x.Plugin==shown.Plugin);
            if(active==null || !NavigationPolicy.CanSend(shown,active,verb) ||
               Plugin.Client.TerritoryType!=active.Territory ||
               verb is "resume" or "retry" or "recalculate" && !CanBeginWorkflow())
            {
                navigationResult="Route or game state changed. Check the owner and current territory before trying again.";
                return;
            }
            navigationResult=MtrNavigation.Send(Plugin.Pi,active.Plugin,verb)
                ? active.Plugin+" accepted "+verb+"."
                : active.Plugin+" declined "+verb+". Review the workflow in that plugin.";
        };
    }

    private void StopSentinel()
    {
        // Every caller cancels using its own IPC context. Do not use MTR's global stop command.
        var active=routes.Where(r=>r.Plugin!="SentinelHub" && (r.Owns || r.Pending || r.Paused)).ToArray();
        // Hub may own the reservation before the first local flight leg is visible.
        bool own=provider?.Snapshot.Owns==true;
        int stopped=own && provider!.Control("stop") ? 1 : 0;
        foreach(var r in active)
        {
            try{if(MtrNavigation.Send(Plugin.Pi,r.Plugin,"stop"))stopped++;}
            catch{ /* Continue to the other owners even when one has unloaded. */ }
        }
        int total=active.Length+(own?1:0);
        navigationResult=total==0?"No Sentinel routes found.":$"Stop accepted by {stopped} of {total} Sentinel workflows.";
    }

    private void DrawNavigation()
    {
        DrawMovementTabs();
        if(movementTab!=0)return;
        DrawNavigationDependency();
        if(HasCurrentConnection && connection is {} s)
        {
            SafeText($"IPC {(s.ApiVersion>0?s.ApiVersion.ToString():"unavailable")} · "+
                (s.Compatible?"compatible":"compatibility unconfirmed")+$" · Territory #{s.Territory}");
            if(s.Building)SafeText($"Building navigation mesh · {Math.Clamp(s.Progress,0,1):P0}");
            SafeText($"Ground {(s.IsReady?"ready":"unavailable")} · Flight {(s.CanFly?"available":"unavailable")}");
            if(!string.IsNullOrEmpty(s.Error))SafeText(s.Error);
        }
        if(ImGui.Button("Test connection"))requestNavigation=()=>
        {
            provider!.Refresh();connection=provider.Snapshot;
            navigationResult="Connection test · "+NavigationStatus;
        };
        if(ImGui.Button("Refresh status")){refresh();nextNavigation=0;}
        if(ImGui.CollapsingHeader("Compatibility"))
        {
            SafeText("Atlas previews are optional. Exchange uses Workshop for travel. AutoDuty 0.0.0.410 checks for vnavmesh by name. Keep it enabled for that external dungeon integration.");
            if(NavigationInstall.ShowRepository && ImGui.Button("Open plugin installer"))requestNavigation=()=>Plugin.Commands.ProcessCommand("/xlplugins");
        }
        ImGui.Separator();
        if(navigationResult!="")SafeText(navigationResult);
        if(ImGui.Button("Stop Sentinel movement"))requestNavigation=StopSentinel;
        SafeText("Only participating Sentinel workflows receive stop requests. Other routes remain under their original owner.");
        if(routes.Select(x=>x.LastSuccess).Max() is {} last)
            SafeText("Most recent successful route · "+last.LocalDateTime.ToString("g"));
        if(routes.Length==0)SafeText("No navigation clients reporting.");
        else if(!routes.Any(x=>x.Owns))SafeText("No active Sentinel owner.");
        foreach(var route in routes)
        {
            ImGui.PushID(route.Plugin);
            try{DrawNavigationClient(route);}finally{ImGui.PopID();}
        }
        ImGui.Separator();
        if(ImGui.Button("Open Rewind"))requestNavigation=()=>
        {
            var id=routes.FirstOrDefault(r=>r.Owns || !string.IsNullOrEmpty(r.Error))?.Plugin??"";
            navigationResult=PlanningPort.Report(Plugin.Pi,id)?"Review the capture in Sentinel Rewind.":"Enable Sentinel Rewind for timed event diagnostics.";
        };
        if(ImGui.Button("Copy navigation report"))
        {
            string providerLine=connection is {} c
                ?$"MappingTheRealm {StatusPolicy.NumericVersion(c.Version)} · IPC {c.ApiVersion} · {ConnectionLabel(c)} · territory #{c.Territory}"
                :"MappingTheRealm status unavailable";
            ImGui.SetClipboardText(string.Join("\n",routes.Select(NavigationPolicy.Summary).Prepend(providerLine)));
            navigationResult="Copied sanitized status without locations or provider text.";
        }
        if(ImGui.CollapsingHeader("Travel preferences"))DrawTravelPreferences();
        if(ImGui.CollapsingHeader("Backups and Profiles"))DrawTravelBackups();
    }

    private void DrawNavigationClient(MtrStatus r)
    {
        bool active=r.Owns || r.Paused || r.Pending || !string.IsNullOrEmpty(r.Error);
        if(!active && !ImGui.CollapsingHeader(r.Plugin+" · idle"))return;
        var state=r.Owns?"Owner":r.Paused?"Paused":r.Pending?"Pending":"Idle";
        SafeText($"{state} · {r.Plugin} · priority {r.Priority} · {r.Mode}");
        if(!string.IsNullOrEmpty(r.Motion))SafeText($"{NavigationPolicy.MotionLabel(r)} · {r.Recoveries} recoveries · {r.StationarySeconds??0:0.0}s still");
        if(!privateMode && !string.IsNullOrEmpty(r.LastDecision))SafeText(r.LastDecision);
        SafeText(privateMode?"Private workflow":$"{r.Workflow} · {r.Status}");
        if(r.Mode=="External")SafeText("External travel is managed by this workflow. Its own pause and stop rules apply.");
        if(!privateMode && !string.IsNullOrEmpty(r.Destination))SafeText("Destination · "+r.Destination);
        if(r.Distance!=null || r.EtaSeconds!=null)
            SafeText($"Remaining {r.Distance?.ToString("0.0")??"?"}y · ETA {r.EtaSeconds?.ToString("0")??"?"}s");
        SafeText($"Recovery attempts {r.Retries} · Last success {r.LastSuccess?.LocalDateTime.ToString("g")??"unreported"}");
        if(!NavigationPolicy.AvoidingObstacle(r) && !string.IsNullOrEmpty(r.Error))SafeText(privateMode?"Navigation error · review the owning plugin.":r.Error);
        void ActionButton(string title,string verb)
        {
            if(NavigationPolicy.CanSend(r,r,verb) && ImGui.SmallButton(title))SendNavigation(r,verb);
        }
        ActionButton("Pause","pause");ActionButton("Resume","resume");ActionButton("Cancel route","cancel");
        ActionButton("Recalculate route","recalculate");ActionButton("Retry navigation","retry");ActionButton("Clear failure","clear");
        if(ImGui.SmallButton("Open workflow"))OpenDashboardItem(DashboardItem.Get(r.Plugin));
        ImGui.Separator();
    }
}
