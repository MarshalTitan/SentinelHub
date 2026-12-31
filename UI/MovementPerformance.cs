using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private bool placeMeter=true;
    private float meterScale;
    private Vector2 meterExtent;
    private long nextMeterText;
    private string monitorTitle="",monitorNumbers="",monitorTimes="",monitorOwner="",monitorRoute="",monitorBuffs="";

    private void DrawMovementPerformance()
    {
        SafeText("Travel history for the signed-in character. Switch characters to change journals.");
        ImGui.SetNextItemWidth(-1);
        if(ImGui.Combo("##movement-period",ref historyPeriod,PeriodLabels,PeriodLabels.Length))refreshMetricsAt=0;
        ImGui.SetNextItemWidth(-1);
        if(ImGui.Combo("##movement-filter",ref performanceScope,FilterLabels,FilterLabels.Length))refreshMetricsAt=0;
        int days=historyPeriod switch {1=>1,2=>7,3=>30,_=>0};
        long now=Environment.TickCount64;
        if(now>=refreshMetricsAt)
        {
            refreshMetricsAt=now+1000;
            var key=performanceScope switch {0=>"*",1=>"",2=>"+",_=>Catalog.Components[performanceScope-3].Id};
            int through=LocalDay;
            recentMetrics=historyPeriod==0?meter.Totals(key):book.Mileage.Range(days==0?-1:through-days+1,through,key);
            priorMetrics=days!=0?book.Mileage.Range(through-2*days+1,through-days,key):new();
        }
        var t=recentMetrics;
        Highlight($"{t.Distance:0.0} yalms · {Elapsed(t.Moving)} moving");
        SafeText($"Average {Per(t.Distance,t.Moving,"y/s")} · Peak {t.Peak:0.0} y/s");
        SafeText($"Manual {Elapsed(t.Moving-t.Automated)} · Automated {Elapsed(t.Automated)}");
        SafeText($"Stationary {Elapsed(t.Still)} · Automated stationary {Elapsed(t.AutomatedStill)}");
        SafeText($"Restricted {Elapsed(t.Restricted)} · Loading {Elapsed(t.Loading)}");
        SafeText($"Unexplained stationary time on active paths · {Elapsed(t.Unexplained)}");
        if(days!=0 && priorMetrics.Moving>0)
            SafeText($"Previous {days} day period · {priorMetrics.Distance:0.0} y · {priorMetrics.Average:0.0} y/s moving");
        ImGui.Separator();
        Highlight("Travel methods");
        SafeText($"Walking {Per(t.WalkY,t.Walking,"y/s")} · Running {Per(t.RunY,t.Running,"y/s")}");
        SafeText($"Mounted {Per(t.RideY,t.Riding,"y/s")} · Flying {Per(t.FlyY,t.Flying,"y/s")}");
        SafeText($"Mount transition {Per(t.MountDelay,t.Mounts,"s")} · Mount to flight {Per(t.TakeoffDelay,t.Takeoffs,"s")}");
        SafeText($"Landing transition {Per(t.LandingDelay,t.Landings,"s")} · Observed teleports {t.Teleports}");
        Highlight("Route reports");
        SafeText($"{t.Arrived} arrivals · {t.Recovered} recovery attempts · {t.RetriedRoutes} observed route retries");
        SafeText($"Average travel time {Per(t.RouteSeconds,t.TimedRoutes,"s")} · {t.TimedRoutes} timed routes");
        if(days!=0 && priorMetrics.TimedRoutes>0)
            SafeText($"Previous {days} day period · {Per(priorMetrics.RouteSeconds,priorMetrics.TimedRoutes,"s")} per timed route");
        SafeText("Timing starts at the first observed active sample of a new route and ends at its confirmed arrival. Pauses, observation gaps and replaced routes are excluded.");
        SafeText($"{t.Failed} failure signals · {t.Stalled} stalled or no progress · {t.ArrivalMisses} outside arrival range");
        SafeText($"{t.ProviderErrors} provider errors · {t.Interrupted} interrupted · {t.OtherErrors} other causes");
        SafeText("Estimates use observed position changes. Unexplained time starts after three stationary seconds on a path outside known restrictions. Combat, crafting and loading are excluded. Missing samples are shown as a dash.");
        SafeText("Arrival and error counters reflect changes reported by navigation clients. They cannot prove a successful interaction. Manual includes movement without an active Sentinel path.");
        if(!Applied.Movement.RecordStatistics)SafeText("Statistics are off for inherited settings. Live speed remains available.");
    }

    private void CacheMeterText()
    {
        long now=Environment.TickCount64;
        if(now<nextMeterText)return;
        nextMeterText=now+100;
        var t=meter.All;
        monitorTitle=$"{SpeedText}   ·   {TravelState}";
        monitorNumbers=$"Avg {t.Average:0.0}  ·  Peak {t.Peak:0.0} y/s  ·  {t.Distance:0} y";
        monitorTimes=$"Move {Elapsed(t.Moving)}  ·  Still {Elapsed(t.Still)}  ·  Blocked {Elapsed(t.Restricted)}";
        monitorOwner=$"{OwnerLabel}  ·  {ActiveProvider}";
        monitorRoute=DestinationText+"  ·  "+DistanceText+"  ·  "+ArrivalText;
        monitorBuffs=mountLabel.Length==0?"Buffs · "+meter.Buffs:mountLabel+"  ·  "+meter.Buffs;
    }

    internal void DrawMovementOverlay()
    {
        var opt=book.Meter;
        if(!meterAvailable || owner==0 || !opt.Visible(MeterPreferences.ShowMonitor,meter.Moving,Automated))
        {placeMeter=true;return;}
        CacheMeterText();
        using var look=Appearance.Resolve(config.Theme)==Obsidian.Theme?ObsidianStyle.Push(config.Design,Fonts):default;
        var view=ImGui.GetMainViewport();
        Vector2 extent=view.Size;
        if(extent.X<=0 || extent.Y<=0)return;
        float scale=Math.Clamp(ImGui.GetFontSize()/16f,.65f,4);
        var min=Vector2.Min(extent,new Vector2(opt.Compact?204:165,opt.Compact?42:64)*scale);
        var max=opt.Compact?new Vector2(extent.X,min.Y):extent;
        var size=Vector2.Clamp(new Vector2(opt.Compact?225:opt.Width,opt.Height)*scale,min,max);
        if(placeMeter || meterExtent!=extent || meterScale!=scale)
        {
            ImGui.SetNextWindowSize(size,ImGuiCond.Always);
            ImGui.SetNextWindowPos(view.Pos+Vector2.Clamp(new(opt.X,opt.Y),Vector2.Zero,extent-size),ImGuiCond.Always);
            meterExtent=extent;meterScale=scale;placeMeter=false;
        }
        var flags=ImGuiWindowFlags.NoTitleBar|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoCollapse|
                  ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoNav;
        if(opt.Locked || opt.ClickThrough)flags|=ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoResize;
        if(opt.ClickThrough)flags|=ImGuiWindowFlags.NoInputs;
        if(opt.Compact)flags|=ImGuiWindowFlags.NoResize|ImGuiWindowFlags.NoScrollbar;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize,min);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,new Vector2(10,8)*scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding,8*scale);
        ImGui.PushStyleColor(ImGuiCol.WindowBg,TreasureQueuePalette.Card);
        ImGui.PushStyleColor(ImGuiCol.Border,TreasureQueuePalette.Border with {W=opt.Opacity/100f});
        ImGui.PushStyleColor(ImGuiCol.Text,TreasureQueuePalette.Text);
        ImGui.SetNextWindowSizeConstraints(min,max);
        ImGui.SetNextWindowBgAlpha(opt.Opacity/100f);
        bool show=ImGui.Begin("##SentinelHubMovement",flags);
        try
        {
            if(!show)return;
            Highlight(monitorTitle);
            if(!opt.Compact)
            {
                if(opt.ShowSpeedStats)SafeText(monitorNumbers);
                if(opt.ShowTimes)SafeText(monitorTimes);
                if(opt.ShowOwner)SafeText(monitorOwner);
                if(opt.ShowRoute)SafeText(privateMode?"Private":monitorRoute);
                if(opt.ShowBuffs)SafeText(monitorBuffs);
            }
            if(opt.Locked || readOnly)return;
            var pos=ImGui.GetWindowPos()-view.Pos;
            var actual=ImGui.GetWindowSize()/scale;
            if(Vector2.DistanceSquared(pos,new(opt.X,opt.Y))>1 ||
               !opt.Compact && Vector2.DistanceSquared(actual,new(opt.Width,opt.Height))>1)
            {
                opt.X=pos.X;opt.Y=pos.Y;
                if(!opt.Compact){opt.Width=actual.X;opt.Height=actual.Y;}
                Touch();
            }
        }
        finally {ImGui.End();ImGui.PopStyleColor(3);ImGui.PopStyleVar(3);}
    }
}
