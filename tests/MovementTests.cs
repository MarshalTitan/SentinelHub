using System.Text.Json;
using SentinelCore.Navigation;
using SentinelHub.Ecosystem;

internal static class MovementTests
{
    internal static void Run()
    {
        int passed=0;
        void Verify(bool ok,string issue)
        {
            if(!ok)throw new InvalidDataException("Movement · "+issue);
            passed++;
        }
        static bool Approx(double a,double b)=>Math.Abs(a-b)<.001;
        foreach(int fps in new[]{4,12,17,30,60,144})
        foreach(var (flags,speed,label) in new (MovementFlags,float,string)[]
        {
            (0,2.6f,"Walking"),(0,6,"Running"),(MovementFlags.Sprint,7.8f,"Sprinting"),
            (MovementFlags.Jog,6.6f,"Jogging"),(MovementFlags.Mounted,10,"Mounted"),
            (MovementFlags.Flight|MovementFlags.Mounted,20,"Flying"),(MovementFlags.Swimming,4,"Swimming"),
            (MovementFlags.Diving,12,"Diving")
        })
        {
            var m=new MovementMeter();var h=new MovementHistory();long next=0;
            // Simulate the framework's sampling gate with no UI or provider.
            for(int frame=0;frame<=fps*6;frame++)
            {
                long now=(long)Math.Round(1000d*frame/fps);
                if(now<next)continue;
                next=now+100;
                m.Observe(new(now,100,new(now*speed/1000,0,0),flags),9,h,true);
            }
            Verify(Approx(m.Speed,speed) && Approx(m.All.Average,speed),$"{fps} FPS {label} speed");
            Verify(m.State==label && Approx(m.All.Peak,speed),$"{fps} FPS {label} state");
            Verify(m.All.Automated==0 && Approx(m.Totals("").Moving,m.All.Moving),"unowned movement");
            Verify(Approx(m.All.Distance,h.Range(9,9,"").Distance),"history");
        }

        var meter=new MovementMeter();var history=new MovementHistory();
        const string Azure="SentinelAzure";
        void Step(long t,float pos,MovementFlags flags=0,string plugin="",uint zone=100,bool write=true)=>
            meter.Observe(new(t,zone,new(pos,0,0),flags,plugin,plugin!=""),30,history,write);
        Step(0,0);Step(100,0,MovementFlags.Teleport);Step(200,34,MovementFlags.Loading);Step(300,500,zone:101);
        Verify(meter.All.Distance==0 && meter.All.Teleports==1 && meter.All.Loading>0,"loading and teleport");
        Step(400,880,zone:101);Step(500,881,MovementFlags.Forced,zone:101);Step(600,882,zone:101);
        Verify(meter.All.Distance==0,"known and unannounced discontinuities");
        Step(800,0);Step(950,.9f);Step(1100,1.8f,0,Azure);Step(1250,2.7f);
        Verify(Approx(meter.All.Automated,.15) && Approx(history.Range(-1,0,"+").Moving,.15),"route release");
        Verify(Approx(meter.Totals(Azure).Distance,.9) && Approx(meter.Totals("").Distance,1.8),"manual and automated split");
        for(int i=1;i<7;i++)Step(1250+i*1000,2.7f,MovementFlags.Restricted,Azure);
        Verify(meter.Speed==0 && meter.All.Restricted>5 && meter.All.Unexplained==0,"legitimate wait");
        Step(8250,2.7f,0,Azure);
        Verify(meter.All.Unexplained>0,"unexplained stationary interval");
        double before=meter.All.Distance;
        Step(8450,3.7f,write:false);
        Verify(Approx(meter.Speed,5) && meter.All.Distance==before,"observation without recording");
        Step(11500,12.7f);Verify(!meter.HasReading,"resume after long gap");
        Step(11600,12.7f,MovementFlags.Mounting);Step(12600,12.7f,MovementFlags.Mounted);
        Step(12800,12.7f,MovementFlags.Mounted|MovementFlags.Flight);Step(13000,14,MovementFlags.Landing|MovementFlags.Flight);
        Step(13200,15,MovementFlags.Mounted);Step(13400,16,MovementFlags.Peloton);
        Verify(meter.All.Mounts==1 && meter.All.Takeoffs==1 && meter.All.Landings==1 && meter.Buffs=="Peloton","mounted transitions");
        meter.Break();Step(13600,17);Verify(!meter.HasReading,"break resets position");
        var status=new MtrStatus{Plugin=Azure,LastSuccess=DateTimeOffset.UnixEpoch};
        meter.Route(status,30,history,true);
        Verify(meter.All.Arrived==0,"no credit for pre-session events");
        status=status with {LastSuccess=DateTimeOffset.UnixEpoch.AddSeconds(9),Recoveries=2,Error="Unavailable"};
        meter.Route(status,30,history,true);meter.Route(status,30,history,true);
        Verify(meter.All.Arrived==1 && meter.All.Recovered==2 && meter.All.Failed==1,"deduplicate route changes");
        var tracker=new MovementMeter();var routes=new MovementHistory();
        var epoch=DateTimeOffset.UnixEpoch;
        var idle=new MtrStatus{Plugin=Azure};
        void Report(long ms,MtrStatus row,bool record=true)=>tracker.Route(row,44,routes,record,ms,epoch.AddMilliseconds(ms));
        Report(0,idle);
        var path=idle with{Sequence=1,Navigating=true,Owns=true};
        Report(100,path);Report(1350,path);
        var arrived=idle with{Sequence=1,LastSuccess=epoch.AddMilliseconds(2550)};
        Report(3300,arrived);Report(3350,arrived);
        Verify(tracker.All.TimedRoutes==1 && Approx(tracker.All.RouteSeconds,2.45),"measured route subtracts polling lag");
        var retry=arrived with{Sequence=2,Owns=true,Navigating=true,Retries=1,Recoveries=1};
        Report(3500,retry);Report(3750,retry);
        Verify(tracker.All.Recovered==1 && tracker.All.RetriedRoutes==1,"separate recovery attempts and observed retries");
        Report(4000,retry with{Paused=true,Navigating=false});
        Report(5000,retry);
        var afterPause=retry with{Navigating=false,Owns=false,LastSuccess=epoch.AddMilliseconds(5100)};
        Report(5300,afterPause);
        Verify(tracker.All.Arrived==2 && tracker.All.TimedRoutes==1,"pause excludes interrupted route duration");
        Report(5600,afterPause with{Sequence=3,Navigating=true,Owns=true,Retries=0});
        var replaced=afterPause with{Sequence=4,LastSuccess=epoch.AddMilliseconds(6000),Retries=0};
        Report(6300,replaced);
        Verify(tracker.All.Arrived==3 && tracker.All.TimedRoutes==1,"replacement cannot complete earlier route");
        Report(6400,replaced with{Error="Route stalled"});
        Report(6500,replaced with{Error="No progress towards destination"});
        Report(6600,replaced with{Error="Stopped outside arrival radius"});
        Report(6700,replaced with{Error="Provider rejected route"});
        Report(6800,replaced with{Error="Route interrupted"});
        Report(6900,replaced with{Error="private provider detail"});
        var summary=routes.Range(44,44,Azure);
        Verify(summary.Stalled==1 && summary.ArrivalMisses==1 && summary.ProviderErrors==1 &&
            summary.Interrupted==1 && summary.OtherErrors==1 && summary.Failed==5,"bounded failure categories");
        Verify(Approx(summary.RouteSeconds,2.45) && tracker.Totals("+").TimedRoutes==1 &&
            routes.Range(-1,0,Azure).RetriedRoutes==1,"route aggregation by period and automation");
        var serializer=new JsonSerializerOptions{IncludeFields=true};
        var serialized=JsonSerializer.Serialize(routes,serializer);
        Verify(!serialized.Contains("private provider detail") &&
            JsonSerializer.Deserialize<MovementHistory>(serialized,serializer)!.Range(-1,0,Azure).TimedRoutes==1,
            "history persists no raw failure strings");
        Report(7000,idle with{Error="Route interrupted"});
        Report(7100,idle);
        Verify(tracker.All.Arrived==3 && tracker.All.Failed==5 && tracker.All.Recovered==1,"reload resets baseline only");
        Report(7200,path);Report(7400,path,false);
        Report(9000,arrived with{LastSuccess=epoch.AddMilliseconds(8800)});
        Verify(tracker.All.Arrived==3 && tracker.All.TimedRoutes==1,"opt out discards pending route");
        Report(17100,replaced with{Error="Provider rejected route",Recoveries=4,LastSuccess=epoch.AddSeconds(16)});
        Verify(tracker.All.Failed==5 && tracker.All.Recovered==1,"no events inferred across gaps");
        tracker.Break();
        Report(17200,replaced with{Error="Route stalled",Recoveries=6,LastSuccess=epoch.AddSeconds(17)});
        Verify(tracker.All.Recovered==1 && tracker.All.Failed==5,"session break discards pending receipts");
        var unrecorded=new MovementMeter();var empty=new MovementHistory();
        unrecorded.Observe(new(10,10,new(0,0,0),MovementFlags.Teleport),1,empty,false);
        unrecorded.Observe(new(200,10,new(0,0,0),MovementFlags.Loading),1,empty,true);
        Verify(empty.Days.Count==0 && unrecorded.All.Teleports==0,"disabled samples do not leak across reactivation");
        unrecorded.Observe(new(500,10,new(0,0,0),MovementFlags.Mounting),1,empty,false);
        unrecorded.Observe(new(600,10,new(1,0,0),MovementFlags.Mounted),1,empty,true);
        Verify(unrecorded.Moving && unrecorded.All.Mounts==0 && unrecorded.All.Distance==0,"live speed survives opt out");
        for(int day=31;day<=132;day++)history.Day(day,Azure).Distance+=day;
        Verify(history.Days.Count==62 && history.Range(126,132,Azure).Distance==903,"bounded daily storage");
        var options=new MovementDisplay {Opacity=500,Locked=false,ClickThrough=true,MovingOnly=true};
        options.Normalize();
        Verify(options.Locked && options.Opacity==100 && !options.Visible(true,false,true) && options.Visible(true,true,false),"monitor");
        options.AutomatedOnly=true;
        Verify(!options.Visible(true,true,false) && !options.Visible(false,true,true) && options.Visible(true,true,true),"automated visibility");
        var travel=new MtrPreferences{UseFlight=false,Movement=new(){ShowMonitor=true},Overrides=new(){{Azure,new(){ReserveSprint=true}}}};
        var backup=NavigationPolicy.Copy(travel);
        travel.Overrides[Azure].ReserveSprint=false;travel.Movement.ShowMonitor=false;
        Verify(backup.Overrides[Azure].ReserveSprint && backup.Movement.ShowMonitor && backup.UseFlight==false,"independent copies");
        Verify(!NavigationPolicy.Valid(backup with{Movement=new(){SprintDistance=0}}),"distance limits");
        var format=new JsonSerializerOptions{IncludeFields=true};
        var state=new Daybook{Meter=options,Travel=backup,Mileage=history};
        var restored=JsonSerializer.Deserialize<Daybook>(JsonSerializer.Serialize(state,format),format)!;
        restored.Normalize();
        Verify(restored.Meter==options && restored.Travel!.Overrides[Azure].ReserveSprint && restored.Mileage.Days.Count==62,"saved movement");
        var legacy=JsonSerializer.Deserialize<Daybook>("""{"TravelBackups":{"local":{"UseMount":false}}}""",format)!;
        legacy.Normalize();
        Verify(legacy.TravelBackups["local"].UseMount==false && legacy.TravelBackups["local"].Movement.AutomaticSprint &&
            !legacy.TravelBackups["local"].Movement.ShowMonitor,"upgrade");
        Verify(legacy.TravelBackups["local"].Movement.FlyOverObstacles &&
            NavigationPolicy.ObstacleGuidance(legacy.TravelBackups["local"],legacy.TravelBackups["local"].Movement)
                .Contains("Travel preferences"),"legacy mount veto survives obstacle flight default");
        var obstacle=new MtrPreferences();
        foreach(string plugin in new[]{"SentinelTrain","SRankSentinel","SentinelLeves","SentinelWorkshop",Azure})
        {
            Verify(obstacle.Effective(plugin).FlyOverObstacles,"inherited obstacle flight "+plugin);
            obstacle.Overrides[plugin]=obstacle.Movement with { FlyOverObstacles=false };
            Verify(!obstacle.Effective(plugin).FlyOverObstacles && obstacle.Movement.FlyOverObstacles,"isolated veto "+plugin);
            var snapshot=NavigationPolicy.Copy(obstacle);
            obstacle.Overrides.Remove(plugin);
            var loaded=JsonSerializer.Deserialize<MtrPreferences>(JsonSerializer.Serialize(snapshot))!;
            Verify(!loaded.Effective(plugin).FlyOverObstacles && loaded.Effective(plugin).StuckRecovery &&
                obstacle.Effective(plugin).FlyOverObstacles,"backup, IPC roundtrip and inheritance "+plugin);
        }
        var enabled=obstacle.Movement;
        Verify(NavigationPolicy.ObstacleGuidance(obstacle with {MaxRetries=0},enabled).Contains("off") &&
            NavigationPolicy.ObstacleGuidance(obstacle with {AutomaticRecovery=false},enabled).Contains("off"),"travel veto guidance");
        Verify(NavigationPolicy.ObstacleGuidance(obstacle,enabled with {PathRecovery=false}).Contains("both") &&
            NavigationPolicy.ObstacleGuidance(obstacle,enabled with {StuckRecovery=false}).Contains("both"),"detour guidance");
        Verify(NavigationPolicy.ObstacleGuidance(obstacle,enabled with {FlyOverObstacles=false}).Contains("flight is off") &&
            NavigationPolicy.ObstacleGuidance(obstacle,enabled with {PreferFlight=false}).Contains("Prefer flying"),"ground-only guidance");
        var avoiding=path with{Motion="RecoveringObstacle",Mode="Ground",IsReady=true,Recoveries=1,
            Error="Route stalled",Destination="private",LastDecision="private"};
        Verify(NavigationPolicy.MotionLabel(avoiding)=="Recovering from an obstacle" &&
            NavigationPolicy.Summary(avoiding).Contains("recovering") &&
            !NavigationPolicy.Summary(avoiding).Contains("private"),"sanitized recovery status");
        Verify(!NavigationPolicy.CanSend(avoiding,avoiding,"retry") &&
            !NavigationPolicy.CanSend(avoiding,avoiding,"recalculate") &&
            NavigationPolicy.CanSend(avoiding,avoiding,"pause") &&
            NavigationPolicy.CanSend(avoiding,avoiding,"cancel"),"recovery respects pause and cancel");
        var observation=new MovementMeter();
        observation.Route(idle,44,routes,true,0);
        observation.Route(avoiding,44,routes,true,100);
        Verify(observation.All.Recovered==1 && observation.All.Failed==0,"active recovery is not a terminal error");
        observation.Route(avoiding with {Paused=true},44,routes,true,200);
        Verify(observation.All.Failed==1 && observation.All.Recovered==1,"terminal error remains visible");
        Console.WriteLine($"PASS {passed} measured-motion simulations, defaults, ownership transitions and persistence checks");
    }
}
