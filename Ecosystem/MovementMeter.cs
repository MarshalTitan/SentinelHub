using System.Numerics;
using SentinelCore.Navigation;

namespace SentinelHub.Ecosystem;

// The meter has no navigation commands. Use the framework's monotonic clock for
// displacement and wall time only for calendar buckets. Never persist positions.
[Flags]
internal enum MovementFlags
{
    None=0, Sprint=1, Peloton=2, Jog=4, Mounted=8, Flight=16, Swimming=32, Diving=64,
    Forced=128, Loading=256, Restricted=512, Mounting=1024, Landing=2048, Teleport=4096
}

internal readonly record struct MovementSample(long Milliseconds,uint Zone,Vector3 Position,MovementFlags Flags,
    string Owner="",bool Navigating=false)
{
    internal bool Has(MovementFlags mask)=>(Flags&mask)!=0;
    internal bool Valid=>Zone!=0 && !Has(MovementFlags.Loading|MovementFlags.Forced) && float.IsFinite(Position.LengthSquared());
}

internal sealed record MovementDisplay
{
    public bool Locked, ClickThrough, MovingOnly, AutomatedOnly, Compact;
    public bool ShowManual=true, ShowSpeedStats=true, ShowTimes=true, ShowRoute=true, ShowBuffs=true, ShowOwner=true;
    public int Opacity=84;
    public float X=32,Y=120,Width=330,Height=218;
    public void Normalize()
    {
        Opacity=Math.Clamp(Opacity,0,100);
        Width=float.IsFinite(Width)?Math.Clamp(Width,165,1000):330;
        Height=float.IsFinite(Height)?Math.Clamp(Height,42,800):218;
        X=float.IsFinite(X)?Math.Clamp(X,0,32768):32;
        Y=float.IsFinite(Y)?Math.Clamp(Y,0,32768):120;
        if(ClickThrough)Locked=true;
    }
    internal bool Visible(bool enabled,bool moving,bool automated)=>
        enabled && (!MovingOnly || moving) && (automated || ShowManual && !AutomatedOnly);
}

internal sealed class MovementTotals
{
    public double Distance,Moving,Still,Restricted,Loading,Peak,Automated,AutomatedStill,Unexplained;
    public double Walking,WalkY,Running,RunY,Riding,RideY,Flying,FlyY;
    public double MountDelay,TakeoffDelay,LandingDelay;
    public int Mounts,Takeoffs,Landings,Arrived,Failed,Recovered,Teleports;
    public double Average=>Moving>0?Distance/Moving:0;

    public void Add(MovementTotals s)
    {
        Distance+=s.Distance;Moving+=s.Moving;Still+=s.Still;Restricted+=s.Restricted;
        Loading+=s.Loading;Peak=Math.Max(Peak,s.Peak);Automated+=s.Automated;AutomatedStill+=s.AutomatedStill;
        Unexplained+=s.Unexplained;Walking+=s.Walking;WalkY+=s.WalkY;Running+=s.Running;RunY+=s.RunY;
        Riding+=s.Riding;RideY+=s.RideY;Flying+=s.Flying;FlyY+=s.FlyY;
        MountDelay+=s.MountDelay;TakeoffDelay+=s.TakeoffDelay;LandingDelay+=s.LandingDelay;
        Mounts+=s.Mounts;Takeoffs+=s.Takeoffs;Landings+=s.Landings;
        Arrived+=s.Arrived;Failed+=s.Failed;Recovered+=s.Recovered;Teleports+=s.Teleports;
    }

    internal void Sample(in MovementSample p,bool moving,double delta,double elapsed,double idle,
        double mount,double takeoff,double landing)
    {
        if(mount>0){MountDelay+=mount;Mounts++;}
        if(takeoff>0){TakeoffDelay+=takeoff;Takeoffs++;}
        if(landing>0){LandingDelay+=landing;Landings++;}
        if(!moving)
        {
            Still+=elapsed;
            if(p.Owner!="")AutomatedStill+=elapsed;
            if(p.Has(MovementFlags.Restricted|MovementFlags.Mounting|MovementFlags.Landing|MovementFlags.Teleport))
                Restricted+=elapsed;
            else if(p.Navigating && p.Owner!="" && idle>3)Unexplained+=elapsed;
            return;
        }
        double speed=delta/elapsed;
        Moving+=elapsed;Distance+=delta;Peak=Math.Max(Peak,speed);
        if(p.Owner!="")Automated+=elapsed;
        if(p.Has(MovementFlags.Flight)){Flying+=elapsed;FlyY+=delta;}
        else if(p.Has(MovementFlags.Mounted)){Riding+=elapsed;RideY+=delta;}
        else if(!p.Has(MovementFlags.Swimming|MovementFlags.Diving))
        {
            if(speed<=3.5){Walking+=elapsed;WalkY+=delta;}
            else {Running+=elapsed;RunY+=delta;}
        }
    }
}

internal sealed class MovementHistory
{
    public Dictionary<int,Dictionary<string,MovementTotals>> Days=[];
    public Dictionary<string,MovementTotals> Lifetime=[];
    internal static bool ValidId(string id)=>id=="" || Catalog.Find(id)!=null;
    internal void Normalize()
    {
        Days??=[];Lifetime??=[];
        static void Clean(Dictionary<string,MovementTotals> row)
        {
            foreach(var key in row.Where(x=>x.Value==null || !ValidId(x.Key)).Select(x=>x.Key).ToArray())
                row.Remove(key);
        }
        Clean(Lifetime);
        foreach(var day in Days.Keys.OrderDescending().ToArray())
            if(day<=0 || Days[day]==null)Days.Remove(day);
            else Clean(Days[day]);
        while(Days.Count>62)Days.Remove(Days.Keys.Min());
    }
    internal static MovementTotals Get(Dictionary<string,MovementTotals> items,string key)
    {
        if(!items.TryGetValue(key,out var total))items[key]=total=new();
        return total;
    }
    internal MovementTotals Day(int number,string key)
    {
        if(!Days.TryGetValue(number,out var row))
        {
            if(Days.Count>=62)Days.Remove(Days.Keys.Min());
            Days[number]=row=[];
        }
        return Get(row,key);
    }
    internal static void Combine(MovementTotals total,Dictionary<string,MovementTotals> rows,string filter)
    {
        foreach(var pair in rows)
            if(filter=="*" || (filter=="+"?pair.Key.Length>0:pair.Key==filter))total.Add(pair.Value);
    }
    internal MovementTotals Range(int from,int through,string filter)
    {
        var total=new MovementTotals();
        if(from<0)Combine(total,Lifetime,filter);
        else foreach(var day in Days)if(day.Key>=from && day.Key<=through)Combine(total,day.Value,filter);
        return total;
    }
}

internal sealed class MovementMeter
{
    private MovementSample previous;
    private bool seeded;
    private long mountedAt,mountingAt,landingAt,teleportAt;
    private readonly Dictionary<string,MovementTotals> session=[];
    private readonly Dictionary<string,(DateTimeOffset? Success,string Failure,int Recoveries)> receipts=[];
    internal MovementTotals All {get;}=new();
    internal MovementSample Current=>previous;
    internal bool HasReading {get;private set;}
    internal double Speed {get;private set;}
    internal bool Moving=>HasReading && Speed>0;
    internal double Idle {get;private set;}
    internal string State {get;private set;}="Waiting";
    internal string Buffs=>
        (previous.Flags & (MovementFlags.Sprint|MovementFlags.Jog|MovementFlags.Peloton)) switch
        {
            MovementFlags.Sprint=>"Sprint",MovementFlags.Peloton=>"Peloton",MovementFlags.Jog=>"Jog",
            MovementFlags.Sprint|MovementFlags.Peloton=>"Sprint + Peloton",
            MovementFlags.Jog|MovementFlags.Peloton=>"Jog + Peloton",
            MovementFlags.Sprint|MovementFlags.Jog=>"Sprint + Jog",
            MovementFlags.Sprint|MovementFlags.Jog|MovementFlags.Peloton=>"Sprint + Jog + Peloton",
            _=>"None"
        };
    internal MovementTotals Totals(string filter)
    {
        var total=new MovementTotals();
        MovementHistory.Combine(total,session,filter);
        return total;
    }
    internal void Break()
    {
        seeded=false;HasReading=false;Speed=Idle=0;State="Unavailable";
        previous=default;mountedAt=mountingAt=landingAt=teleportAt=0;
    }
    internal void Route(MtrStatus row,int day,MovementHistory history,bool record)
    {
        var fresh=(row.LastSuccess,row.Error,row.Recoveries);
        bool seen=receipts.TryGetValue(row.Plugin,out var prior);
        receipts[row.Plugin]=fresh;
        if(!record || !seen || prior==fresh)return;
        int arrival=row.LastSuccess!=null && row.LastSuccess!=prior.Success?1:0;
        int failed=!string.IsNullOrEmpty(row.Error) && row.Error!=prior.Failure?1:0;
        int recovered=Math.Max(0,row.Recoveries-prior.Recoveries);
        if(arrival+failed+recovered==0)return;
        void Apply(MovementTotals t){t.Arrived+=arrival;t.Failed+=failed;t.Recovered+=recovered;}
        Apply(All);Apply(MovementHistory.Get(session,row.Plugin));
        Apply(history.Day(day,row.Plugin));Apply(MovementHistory.Get(history.Lifetime,row.Plugin));
    }

    internal void Observe(MovementSample p,int day,MovementHistory history,bool record)
    {
        var old=previous;previous=p;
        var dt=(p.Milliseconds-old.Milliseconds)/1000d;
        HasReading=false;Speed=0;
        State=p.Has(MovementFlags.Loading)?"Loading":p.Has(MovementFlags.Forced)?"Forced movement":"Sampling";
        bool consecutive=seeded && dt>0 && dt<=1.25;
        seeded=true;
        if(p.Has(MovementFlags.Teleport))teleportAt=p.Milliseconds;
        if(!consecutive || !p.Valid || !old.Valid || p.Zone!=old.Zone)
        {
            bool loaded=consecutive && p.Has(MovementFlags.Loading);
            bool teleported=teleportAt!=0 && p.Milliseconds-teleportAt<=12000 && (loaded || p.Zone!=old.Zone);
            if(teleported)teleportAt=0;
            if(record && (loaded || teleported))
            {
                void Transition(MovementTotals t){if(loaded)t.Loading+=dt;if(teleported)t.Teleports++;}
                Transition(All);Transition(MovementHistory.Get(session,old.Owner??""));
                Transition(history.Day(day,old.Owner??""));Transition(MovementHistory.Get(history.Lifetime,old.Owner??""));
            }
            Idle=0;mountedAt=mountingAt=landingAt=0;
            return;
        }
        double delta=Vector3.Distance(old.Position,p.Position);
        // A short displacement may be a real mount stride. Reject jumps that
        // exceed plausible native velocity even when sampling at a low FPS.
        double ceiling=p.Has(MovementFlags.Flight|MovementFlags.Diving|MovementFlags.Mounted) ||
                       old.Has(MovementFlags.Flight|MovementFlags.Diving|MovementFlags.Mounted)?28:15;
        if(!double.IsFinite(delta) || delta>ceiling*dt)
        {Idle=0;State="Displacement";mountedAt=mountingAt=landingAt=0;return;}
        HasReading=true;
        if(delta/dt<.15)delta=0;
        Speed=delta/dt;
        Idle=Moving?0:((old.Owner==p.Owner?Idle:0)+dt);
        State=p.Has(MovementFlags.Teleport)?"Teleporting":p.Has(MovementFlags.Mounting)?"Mounting":
            p.Has(MovementFlags.Landing)?"Landing":!Moving?(p.Has(MovementFlags.Restricted)?"Blocked":"Stationary"):
            p.Has(MovementFlags.Diving)?"Diving":p.Has(MovementFlags.Swimming)?"Swimming":
            p.Has(MovementFlags.Flight)?"Flying":p.Has(MovementFlags.Mounted)?"Mounted":
            p.Has(MovementFlags.Sprint)?"Sprinting":p.Has(MovementFlags.Jog)?"Jogging":
            Speed<=3.5?"Walking":"Running";
        double mount=0,takeoff=0,landing=0;
        if(p.Has(MovementFlags.Mounting) && mountingAt==0)mountingAt=p.Milliseconds;
        if(p.Has(MovementFlags.Landing) && landingAt==0)landingAt=p.Milliseconds;
        if(p.Has(MovementFlags.Mounted) && !old.Has(MovementFlags.Mounted))
        {mountedAt=p.Milliseconds;if(mountingAt>0)mount=(p.Milliseconds-mountingAt)/1000d;}
        if(!p.Has(MovementFlags.Mounting))mountingAt=0;
        if(p.Has(MovementFlags.Flight) && !old.Has(MovementFlags.Flight) && mountedAt>0 && p.Milliseconds-mountedAt<6000)
            takeoff=(p.Milliseconds-mountedAt)/1000d;
        if(!p.Has(MovementFlags.Mounted) || p.Has(MovementFlags.Flight))mountedAt=0;
        if(!p.Has(MovementFlags.Flight) && old.Has(MovementFlags.Flight) && landingAt>0)
            landing=(p.Milliseconds-landingAt)/1000d;
        if(!p.Has(MovementFlags.Landing))landingAt=0;
        if(!record)return;
        All.Sample(p,Moving,delta,dt,Idle,mount,takeoff,landing);
        MovementHistory.Get(session,p.Owner).Sample(p,Moving,delta,dt,Idle,mount,takeoff,landing);
        history.Day(day,p.Owner).Sample(p,Moving,delta,dt,Idle,mount,takeoff,landing);
        MovementHistory.Get(history.Lifetime,p.Owner).Sample(p,Moving,delta,dt,Idle,mount,takeoff,landing);
    }
}
