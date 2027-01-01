using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using SentinelCore.Navigation;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private sealed record NativeReport(int Schema,bool Enabled,int Detected,int FullyThemed,int Partial,
        int Unsupported,int ContrastRisks,int ResourceIssues,string LastIssue,string Theme);

    private MovementMeter meter=new();
    private NativeReport? nativeReport;
    private MtrStatus? meterRoute;
    private string observedOwner="",movementJson="",mountLabel="";
    private uint observedMount;
    private long nextMeter,readOwnerAt,readPrismAt,shareAt;
    private bool meterAvailable;
    private bool Automated=>meter.Current.Owner is {Length:>0};
    private float? Remaining=>meterRoute?.RemainingPath??meterRoute?.Distance;
    private string ActiveProvider=>meterRoute?.Mode=="External"?"External":meterRoute!=null?"MappingTheRealm":"None";
    private MovementPreferences MeterPreferences=>Applied.Overrides.GetValueOrDefault(observedOwner)??Applied.Movement;
    private static int LocalDay=>DateOnly.FromDateTime(DateTime.Now).DayNumber;

    private void BindMovement()
    {
        try
        {
            var channel=Plugin.Pi.GetIpcProvider<string>("SentinelHub.Movement.Live.v1");
            channel.RegisterFunc(()=>Plugin.Framework.IsInFrameworkUpdateThread && owner!=0 && !privateMode &&
                Plugin.Player.IsLoaded && Plugin.Player.ContentId==owner && MeterPreferences.RecordDiagnostics ? movementJson:"");
            deskCleanup.Push(channel.UnregisterFunc);
        }
        catch { /* Local measurement does not require IPC. */ }
    }
    private void ResetMovement()
    {
        meter=new();meterRoute=null;nativeReport=null;observedOwner=movementJson=mountLabel="";
        observedMount=0;nextMeter=readOwnerAt=readPrismAt=shareAt=0;
        placeMeter=true;refreshMetricsAt=nextMeterText=0;meterAvailable=false;meterDraft=null;movementScope=performanceScope=historyPeriod=0;
        pinSummaries.Clear();
    }
    private void PublishMovement()
    {
        sharedPreferences=JsonSerializer.Serialize(Applied);
        // Preserve unsaved edits to the older travel controls without permitting
        // the next Apply to roll back an optimization edit made on another page.
        if(travelDraft!=null)
        {
            var live=NavigationPolicy.Copy(Applied);
            travelDraft.Movement=live.Movement;travelDraft.Overrides=live.Overrides;
        }
        Touch();shareAt=0;movementJson="";
    }
    private void ReviewRoutes()
    {
        foreach(var r in routes)
        {
            var pref=Applied.Overrides.GetValueOrDefault(r.Plugin)??Applied.Movement;
            meter.Route(r,LocalDay,book.Mileage,pref.RecordStatistics && !readOnly);
        }
    }
    private void ReviewOwner(long now)
    {
        string controller=MtrLease.Owner;
        if(controller!=observedOwner)
        {
            observedOwner=controller.Length>0 && Catalog.Find(controller)!=null?controller:"";
            meterRoute=null;readOwnerAt=shareAt=0;nextNavigation=0;
        }
        if(observedOwner.Length==0 || now<readOwnerAt)return;
        readOwnerAt=now+300;
        var row=Local<MtrStatus>("Sentinel."+observedOwner+".Navigation.State.v1");
        meterRoute=row!=null && row.Plugin==observedOwner && row.Owns && !row.Paused &&
            row.Territory==Plugin.Client.TerritoryType?row:null;
    }
    private static MovementFlags Buff(uint id)=>id switch
    {
        50 or 481 or 1342 or 1548 or 1938 or 4520=>MovementFlags.Sprint,
        1199 or 1985=>MovementFlags.Peloton,4209=>MovementFlags.Jog,_=>0
    };
    private static readonly int[] MotionKeys=[0x57,0x41,0x53,0x44,0x51,0x45];
    private static bool DirectInput()
    {
        try
        {
            foreach(int key in MotionKeys)if(Plugin.Keys.IsVirtualKeyValid(key) && Plugin.Keys[key])return true;
            return Plugin.Pad.LeftStick.LengthSquared()>18*18;
        }
        catch { return false; }
    }
    private MovementSample ReadPosition(long now)
    {
        var c=Plugin.Condition;
        var territory=Plugin.Client.TerritoryType;
        var player=Plugin.Objects.LocalPlayer;
        var route=meterRoute;
        // A workflow with a reservation may be standing by. Only attribute
        // movement to an active movement path or an explicit external handoff.
        bool automatic=route!=null && !DirectInput() && (route.Navigating || route.Mode=="External" ||
            NavigationPolicy.AvoidingObstacle(route) ||
            route.Motion is "Recovering" or "Landing" or "Teleporting" or "Awaiting acknowledgement");
        var source=automatic?observedOwner:"";
        if(player==null || c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51])
            return new(now,territory,Vector3.Zero,MovementFlags.Loading,source);
        MovementFlags f=0;
        if(c[ConditionFlag.Mounted])f|=MovementFlags.Mounted;
        if(c[ConditionFlag.InFlight])f|=MovementFlags.Flight;
        if(c[ConditionFlag.Swimming])f|=MovementFlags.Swimming;
        if(c[ConditionFlag.Diving])f|=MovementFlags.Diving;
        if(c[ConditionFlag.BeingMoved] || c[ConditionFlag.UsingChocoboTaxi] || c[ConditionFlag.RidingPillion] ||
            c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.OccupiedInCutSceneEvent] || player.IsDead)
            f|=MovementFlags.Forced;
        if(c[ConditionFlag.Mounting] || c[ConditionFlag.Mounting71])f|=MovementFlags.Mounting;
        if(c[ConditionFlag.InFlight] && (c[ConditionFlag.MountOrOrnamentTransition] || route?.Motion=="Landing"))
            f|=MovementFlags.Landing;
        if(player.IsCasting || c[ConditionFlag.Occupied] || c[ConditionFlag.OccupiedInEvent] ||
            c[ConditionFlag.Crafting] || c[ConditionFlag.Gathering] || c[ConditionFlag.InCombat])
            f|=MovementFlags.Restricted;
        if(player.IsCasting && player.CastActionId==5)f|=MovementFlags.Teleport;
        var statuses=player.StatusList;
        if(statuses.Address!=0 && statuses.Length is >0 and <=100)
            for(int i=0;i<statuses.Length;i++)if(statuses[i] is {} effect)f|=Buff(effect.StatusId);
        uint mount=player.CurrentMount?.RowId??0;
        if(mount!=observedMount)
        {
            observedMount=mount;mountLabel=mount==0?"":"Mount #"+mount;
            if(mount!=0)
            {
                try
                {
                    string? title=Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Mount>().GetRowOrDefault(mount)?.Singular.ToString();
                    if(!string.IsNullOrWhiteSpace(title))mountLabel=title;
                }catch { /* ID remains useful until the sheet is available. */ }
            }
        }
        return new(now,territory,player.Position,f,source,route?.Navigating==true);
    }

    // Called even while all Hub windows are closed. Reading position requires
    // neither MappingTheRealm nor an activity lease. Nothing here initiates travel.
    internal void SampleMovement(bool expanded)
    {
        long now=Environment.TickCount64;
        if(now<nextMeter)return;
        nextMeter=now+100;
        try
        {
            if(expanded && config.Page is HubPage.Navigation or HubPage.Dashboard && now>=readPrismAt)
            {
                readPrismAt=now+1800;
                var report=Local<NativeReport>("Sentinel.SentinelPrism.NativeDiagnostics.v1");
                nativeReport=report is {Schema:1,Detected:>=0,Theme.Length:<=128,LastIssue.Length:<=256}?report:null;
            }
            if(!Plugin.Client.IsLoggedIn || owner==0 || !Plugin.Player.IsLoaded || Plugin.Player.ContentId!=owner)
            {meter.Break();meterAvailable=false;movementJson="";return;}
            ReviewOwner(now);
            var sample=ReadPosition(now);
            meter.Observe(sample,LocalDay,book.Mileage,MeterPreferences.RecordStatistics && !readOnly);
            meterAvailable=sample.Valid;
            if(!MeterPreferences.RecordDiagnostics || privateMode){movementJson="";return;}
            if(now>=shareAt)
            {
                shareAt=now+250;
                movementJson=JsonSerializer.Serialize(new
                {
                    Schema=1,Owner=observedOwner,State=meter.State,Provider=ActiveProvider,Buffs=meter.Buffs,
                    Speed=meter.HasReading?(double?)Math.Round(meter.Speed,2):null,Remaining,
                    IdleSeconds=meter.HasReading?(double?)Math.Round(meter.Idle,2):null,
                    Automated,Moving=meter.Moving,Mounted=sample.Has(MovementFlags.Mounted),
                    Flying=sample.Has(MovementFlags.Flight)
                });
            }
        }
        catch
        {
            meter.Break();meterAvailable=false;movementJson="";
            nextMeter=now+1000;
        }
    }
}
