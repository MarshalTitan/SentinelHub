using Dalamud.Bindings.ImGui;
using SentinelCore.Navigation;
using SentinelCore.UI;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private static readonly string[] MovementPages=["Navigation and ownership","Movement Optimization","Live Movement Speed",
        "Movement Performance","Native UI Diagnostics"];
    private static readonly string[] MovementIds=["SentinelTrain","SRankSentinel","SentinelWorkshop","SentinelAzure",
        "SentinelLeves","SentinelSpoils","SentinelExchange","SentinelDuo","SentinelScheduler","SentinelAtlas"];
    private static readonly string[] MovementLabels=["Character defaults",..MovementIds.Select(id=>Catalog.Find(id)?.Name??id)];
    private static readonly string[] PeriodLabels=["Current session","Today","Last 7 days","Last 30 days","All time"];
    private static readonly string[] FilterLabels=["All activity","Manual / no route","Automated",..Catalog.Components.Select(c=>c.Name)];
    private int movementScope,movementTab,historyPeriod,performanceScope;
    private long refreshMetricsAt;
    private MovementTotals recentMetrics=new(),priorMetrics=new();

    internal static int MovementTarget(string id)=>id switch
    {
        "move-options" or "move-buffs"=>1,"move-speed" or "move-manual" or "move-eta" or "move-destination"=>2,
        "move-performance"=>3,"move-diagnostics" or "move-theme"=>4,_=>0
    };

    private string SpeedText=>meter.HasReading?$"{meter.Speed:0.0} y/s":"— y/s";
    private string TravelState=>meter.Current.Has(MovementFlags.Flight) && !meter.Moving?"Flying · hover":
        meter.Current.Has(MovementFlags.Mounted) && !meter.Moving?"Mounted · still":meter.State;
    private string ModeLabel=>Automated?"Automated":observedOwner!=""?"Manual or reserved":"Manual / no Sentinel route";
    private string OwnerLabel=>observedOwner==""?"No Sentinel owner":Catalog.Find(observedOwner)?.Name??"Unknown";
    private string DestinationText=>privateMode?"Private":meterRoute?.Destination is {Length:>0 and <=96} text?text:"No destination";
    private string DistanceText=>Remaining is {} d && float.IsFinite(d) && d>=0?$"{d:0} y":"Unknown distance";
    private string ArrivalText=>meterRoute?.EtaSeconds is {} sec && float.IsFinite(sec) && sec>=0?"~"+Elapsed(sec):
        Remaining is {} d && meter.Speed>0?"~"+Elapsed(d/meter.Speed):"ETA unavailable";

    private static string Elapsed(double seconds)
    {
        if(!double.IsFinite(seconds) || seconds<0 || seconds>1e10)return "—";
        return seconds<60?$"{seconds:0.0}s":seconds<3600?$"{(int)(seconds/60)}m {(int)seconds%60}s":
            $"{(int)(seconds/3600)}h {(int)(seconds/60)%60}m";
    }
    private static string Per(double amount,double units,string unit)=>units>0?$"{amount/units:0.0} {unit}":"—";
    private static void Highlight(string text)
    {
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(TreasureQueuePalette.Accent,text);
        ImGui.PopTextWrapPos();
    }

    private (string Line,string Detail) MovementSummary(string key)
    {
        var stats=meter.All;
        var report=nativeReport;
        return key switch
        {
            "move-speed"=>(SpeedText,TravelState),
            "move-manual"=>(ModeLabel,$"{TravelState} · {Elapsed(stats.Moving-stats.Automated)} manual"),
            "move-active"=>(meterRoute==null?"No active route":NavigationPolicy.MotionLabel(meterRoute),OwnerLabel),
            "move-performance"=>($"{stats.Distance:0} y",$"{Elapsed(stats.Moving)} moving · {stats.Average:0.0} y/s"),
            "move-destination"=>(DestinationText,DistanceText),
            "move-eta"=>(ArrivalText,DistanceText),
            "move-recovery"=>NavigationPolicy.AvoidingObstacle(meterRoute)
                ?("Recovering from an obstacle",OwnerLabel)
                :($"{stats.Recovered} recoveries",$"{stats.Failed} failure signals"),
            "move-provider"=>("MappingTheRealm",NavigationStatus),
            "move-owner"=>(OwnerLabel,ModeLabel),
            "move-buffs"=>(meter.Buffs,TravelState),
            "move-options"=>(Applied.Movement.Enabled?"Enabled":"Off",$"{Applied.Overrides.Count} plugin overrides"),
            "move-diagnostics"=>report==null?("Prism unavailable","Open Navigation to check"):
                ($"{report.Detected} windows",$"{report.ContrastRisks} contrast risks · {report.ResourceIssues} resource issues"),
            "move-theme"=>report==null?("Prism unavailable","Check Prism version"):
                (report.Enabled?report.Theme:"Prism disabled",$"{report.FullyThemed} themed · {report.Partial} partial"),
            _=>NavigationSummary()
        };
    }

    private void DrawMovementTabs()
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.Combo("##movement-page",ref movementTab,MovementPages,MovementPages.Length);
        Highlight($"{SpeedText}  ·  {TravelState}");
        if(movementTab==0)
        {
            if(ImGui.SmallButton("Movement Optimization"))movementTab=1;
            if(ImGui.GetContentRegionAvail().X>ImGui.GetFontSize()*24)ImGui.SameLine();
            if(ImGui.SmallButton("Live speed"))movementTab=2;
            if(ImGui.SmallButton("Movement Performance"))movementTab=3;
        }
        ImGui.Separator();
        if(movementTab==4){DrawUiStatus();return;}
        if(movementTab==0)return;
        if(owner==0){SafeText("Sign in to load movement settings and session statistics.");return;}
        if(readOnly)SafeText("Character storage is read-only. Existing history is protected.");
        if(movementTab==1)DrawMovementOptions();
        if(movementTab==2)DrawMovementMonitor();
        if(movementTab==3)DrawMovementPerformance();
    }

    private void DrawUiStatus()
    {
        if(nativeReport is {} report)
        {
            Highlight(report.Enabled?report.Theme:"Prism is disabled");
            SafeText($"{report.Detected} detected · {report.FullyThemed} themed · {report.Partial} partial · {report.Unsupported} unsupported");
            SafeText($"{report.ContrastRisks} contrast risks · {report.ResourceIssues} resource issues");
            if(!privateMode && !string.IsNullOrEmpty(report.LastIssue))SafeText(report.LastIssue);
            if(ImGui.Button("Open Prism diagnostics"))Later(()=>Plugin.Commands.ProcessCommand("/sprism diagnostics"));
        }
        else SafeText("Enable a compatible Sentinel Prism release to see native window coverage and contrast diagnostics.");
        if(ImGui.Button("Hub appearance settings"))OpenControls(LookPage.Coverage);
    }

    private static bool MoveSwitch(string label,bool value,string reason,ref bool edited)
    {
        if(ObsidianStyle.Checkbox(label,ref value))edited=true;
        if(ImGui.IsItemHovered())ImGui.SetTooltip(reason);
        return value;
    }
    private static int MoveRange(string label,int value,ref bool edited)
    {
        SafeText(label);
        ImGui.SetNextItemWidth(-1);
        if(ImGui.SliderInt("##"+label,ref value,3,500,"%d y",ImGuiSliderFlags.AlwaysClamp))edited=true;
        return value;
    }
    private static string ScopeGuidance(string id)=>id switch
    {
        "SentinelSpoils"=>"Map guidance checks the queue and inventory. There is no verified dig location to route to.",
        "SentinelDuo"=>"Shared party activity does not own a movement route. Set travel options on the plugin performing the trip.",
        "SentinelScheduler"=>"Set travel estimates in Scheduler → Priorities. Each scheduled plugin uses its own movement preferences.",
        "SentinelAtlas"=>"Atlas provides route previews. Set travel options on the plugin performing the trip.",
        "SentinelExchange"=>"The monitor can follow a confirmed vendor teleport. Configure automatic shopping travel under Workshop.",
        "SRankSentinel"=>"Hunt profiles manage mounts, pull distance and specialized route recovery.",
        "SentinelTrain"=>"Train validates links, flight, landing and travel costs before switching routes.",
        "SentinelAzure"=>"Teaching and encounter rules take priority. Stationary casts and duty movement retain their safeguards.",
        "SentinelWorkshop"=>"Recovery can retry eligible paths. Timed gathering and approved spending still take priority.",
        "SentinelLeves"=>"The job and objective determine approach range. Bait and combat steps retain their safeguards.",
        _=>"Character settings apply where supported. Select a plugin to see its available overrides."
    };

    private void DrawMovementOptions()
    {
        var active=Applied;
        bool edited=false;
        ImGui.BeginDisabled(readOnly);
        ImGui.SetNextItemWidth(-1);
        ImGui.Combo("##movement-scope",ref movementScope,MovementLabels,MovementLabels.Length);
        string id=movementScope==0?"":MovementIds[movementScope-1];
        SafeText(ScopeGuidance(id));
        if(id is "SentinelSpoils" or "SentinelDuo" or "SentinelScheduler" or "SentinelAtlas")
        {
            ImGui.EndDisabled();
            if(ImGui.Button("Monitor options"))movementTab=2;
            return;
        }
        bool inherit=false;
        if(id!="")
        {
            bool own=active.Overrides.ContainsKey(id);
            if(ObsidianStyle.Checkbox("Use independent settings",ref own))
            {
                if(own)active.Overrides[id]=active.Movement with {};
                else active.Overrides.Remove(id);
                edited=true;
            }
            inherit=!own;
            SafeText(own?"Independent copy for this plugin. Turn off to inherit current character defaults.":"Following character defaults.");
        }
        var p=active.Overrides.GetValueOrDefault(id)??active.Movement;
        ImGui.BeginDisabled(inherit);
        if(id!="SentinelExchange")
        {
            p.Enabled=MoveSwitch("Enable Movement Optimization",p.Enabled,"Participating routes retain native movement speeds and existing safeguards.",ref edited);
            p.RespectManual=MoveSwitch("Respect manual movement",p.RespectManual,"Yield supported paths when direct movement input is detected.",ref edited);
            if(ImGui.CollapsingHeader("Sprint, Jog and Peloton",ImGuiTreeNodeFlags.DefaultOpen))
            {
                p.AutomaticSprint=MoveSwitch("Automatic Sprint",p.AutomaticSprint,"For eligible owned paths on foot outside combat.",ref edited);
                p.MaintainJog=MoveSwitch("Maintain Jog when available",p.MaintainJog,"Allow Jog to continue on short journeys after Sprint expires.",ref edited);
                p.AutomaticPeloton=MoveSwitch("Automatic Peloton",p.AutomaticPeloton,"Use on eligible jobs when beneficial.",ref edited);
                p.ReserveSprint=MoveSwitch("Reserve Sprint",p.ReserveSprint,"Keep Sprint available for mechanics.",ref edited);
                p.SprintDistance=MoveRange("Minimum Sprint distance",p.SprintDistance,ref edited);
                p.PelotonDistance=MoveRange("Minimum Peloton distance",p.PelotonDistance,ref edited);
            }
            if(ImGui.CollapsingHeader("Mount, flight and landing"))
            {
                if(id!="SRankSentinel")
                    p.FastMounting=MoveSwitch("Fast mounting",p.FastMounting,"Avoid mounting for short approaches.",ref edited);
                if(id!="SRankSentinel")
                    p.MountDistance=MoveRange("Minimum mount distance",p.MountDistance,ref edited);
                if(id is "" or "SentinelTrain" or "SRankSentinel")
                    p.ImmediateTakeoff=MoveSwitch("Immediate takeoff when available",p.ImmediateTakeoff,"Wait for a confirmed mount and unlocked flight.",ref edited);
                p.PreferFlight=MoveSwitch("Prefer flying over ground travel",p.PreferFlight,"Only on eligible routes. Turning this off also prevents obstacle flights while optimization is enabled.",ref edited);
                if(id is "" or "SRankSentinel" or "SentinelLeves")
                    p.OptimizedLanding=MoveSwitch("Optimized landing",p.OptimizedLanding,"Keep route-specific altitude and interaction checks.",ref edited);
                if(id!="SentinelAzure")
                    p.FastDismount=MoveSwitch("Fast dismount",p.FastDismount,"Dismount only on a usable approach.",ref edited);
                if(id is "" or "SentinelLeves" or "SentinelAzure" or "SentinelWorkshop")
                    p.RemainMounted=MoveSwitch("Remain mounted between stops",p.RemainMounted,"Allows compatible destinations to share travel.",ref edited);
                if(id!="SRankSentinel")
                    p.ResumeAfterTeleport=MoveSwitch("Resume travel after teleportation",p.ResumeAfterTeleport,"Recheck the route after a zone change.",ref edited);
                if(id is "" or "SentinelWorkshop")
                    p.ResumeAfterInteraction=MoveSwitch("Resume travel after interaction",p.ResumeAfterInteraction,"Wait until the game permits travel again.",ref edited);
                SafeText("Select a mount ID or Mount Roulette under Navigation and ownership → Travel preferences. Specialist mount rules take priority.");
            }
            if(ImGui.CollapsingHeader("Routes and recovery",ImGuiTreeNodeFlags.DefaultOpen))
            {
                if(id is "" or "SentinelTrain")
                    p.IntelligentTeleport=MoveSwitch("Intelligent teleport selection",p.IntelligentTeleport,"Compare permitted routes without granting new spending permission.",ref edited);
                if(id is "" or "SentinelTrain")
                    p.DirectFlight=MoveSwitch("Direct flight optimization",p.DirectFlight,"Prefer an existing flight when the checked route is faster.",ref edited);
                p.AdaptiveUpdates=MoveSwitch("Adaptive navigation updates",p.AdaptiveUpdates,"Adjust checks when approaching the endpoint.",ref edited);
                p.PathRecovery=MoveSwitch("Automatic path recovery",p.PathRecovery,"Allow the route owner to retry eligible paths within your recovery limits.",ref edited);
                p.StuckRecovery=MoveSwitch("Automatic stuck recovery",p.StuckRecovery,"Check alternate ground paths around obstacles on eligible routes.",ref edited);
                p.FlyOverObstacles=MoveSwitch("Fly over blocked routes",p.FlyOverObstacles,"Allow a flight after ground recovery fails, where the route allows it and a landing is available.",ref edited);
                SafeText(NavigationPolicy.ObstacleGuidance(active,p));
                p.Prediction=MoveSwitch("Movement prediction",p.Prediction,"Use available observations to refine travel estimates.",ref edited);
                if(id is "" or "SentinelTrain" or "SentinelAzure")
                    p.ChainDestinations=MoveSwitch("Optimize consecutive destinations",p.ChainDestinations,"Allow applicable plugins to group nearby objectives.",ref edited);
            }
        }
        p.RecordStatistics=MoveSwitch("Record movement statistics",p.RecordStatistics,"Store distance and time summaries for this character. Live speed remains available when off.",ref edited);
        p.RecordDiagnostics=MoveSwitch("Record movement diagnostics",p.RecordDiagnostics,"Enable local diagnostic observations for participating integrations.",ref edited);
        p.ShowMonitor=MoveSwitch("Display live movement speed",p.ShowMonitor,"Show a floating window during manual or automated travel.",ref edited);
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        if(edited)PublishMovement();
        if(ImGui.Button("Monitor options"))movementTab=2;
        SafeText("Applies to supported movement decisions. Existing flight, recovery and fare restrictions still apply. Save a profile copy under Navigation and ownership → Backups and Profiles.");
        if(!sharingPreferences)SafeText("Preference sharing is currently unavailable.");
    }

    private void DrawMovementMonitor()
    {
        var m=book.Meter;var t=meter.All;
        SafeText($"{ModeLabel} · {OwnerLabel}");
        SafeText($"{ActiveProvider} · {(meterRoute==null?"No active path":NavigationPolicy.MotionLabel(meterRoute))}");
        SafeText($"Buffs · {meter.Buffs}    Mount · {(mountLabel==""?"None":mountLabel)}");
        SafeText($"{DestinationText} · {DistanceText} · {ArrivalText}");
        SafeText($"Session · {t.Distance:0.0} y · {t.Average:0.0} y/s while moving · {t.Peak:0.0} y/s peak");
        SafeText($"{Elapsed(t.Moving)} moving · {Elapsed(t.Still)} stationary · {Elapsed(t.Restricted)} restricted · {Elapsed(t.Loading)} loading");
        SafeText("Manual includes unreported movement. Route ownership alone cannot identify who pressed a button.");
        bool edited=false;
        ImGui.BeginDisabled(readOnly);
        Applied.Movement.ShowMonitor=MoveSwitch("Display live movement speed",Applied.Movement.ShowMonitor,"The floating monitor works with Hub closed.",ref edited);
        if(observedOwner!="" && Applied.Overrides.ContainsKey(observedOwner))SafeText("This route uses its own monitor setting.");
        bool compact=m.Compact;
        m.Compact=MoveSwitch("Minimal display",m.Compact,"Only current speed and movement type.",ref edited);
        if(m.Compact!=compact)placeMeter=true;
        m.Locked=MoveSwitch("Lock position and size",m.Locked,"Unlock to move or resize the monitor.",ref edited);
        if(!m.Locked)m.ClickThrough=false;
        m.ClickThrough=MoveSwitch("Click through",m.ClickThrough,"Pass mouse input to the game and lock the monitor.",ref edited);
        m.MovingOnly=MoveSwitch("Hide while stationary",m.MovingOnly,"Display only when position changes.",ref edited);
        m.AutomatedOnly=MoveSwitch("Only during automated travel",m.AutomatedOnly,"Requires a reported active route.",ref edited);
        if(!m.AutomatedOnly)m.ShowManual=MoveSwitch("Show during manual movement",m.ShowManual,"Include ordinary keyboard, controller and autorun travel.",ref edited);
        SafeText("Background opacity");
        ImGui.SetNextItemWidth(-1);
        if(ImGui.SliderInt("##meter-alpha",ref m.Opacity,0,100,"%d%%",ImGuiSliderFlags.AlwaysClamp))edited=true;
        if(!m.Compact && ImGui.CollapsingHeader("Displayed information"))
        {
            edited|=ObsidianStyle.Checkbox("Average, peak and distance",ref m.ShowSpeedStats);
            edited|=ObsidianStyle.Checkbox("Moving, stationary and blocked",ref m.ShowTimes);
            edited|=ObsidianStyle.Checkbox("Owner and provider",ref m.ShowOwner);
            edited|=ObsidianStyle.Checkbox("Destination, distance and ETA",ref m.ShowRoute);
            edited|=ObsidianStyle.Checkbox("Buffs and mount",ref m.ShowBuffs);
        }
        if(ImGui.Button("Reset monitor position and size"))
        {
            m.X=32;m.Y=120;m.Width=330;m.Height=218;placeMeter=true;edited=true;
        }
        if(edited){m.Normalize();PublishMovement();}
        ImGui.EndDisabled();
    }
}
