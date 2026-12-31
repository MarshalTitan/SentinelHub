using SentinelCore.Ipc;
using SentinelCore.Diagnostics;

namespace SentinelHub.Ecosystem;

internal enum FeedKind { Info, Success, Warning, Error, Deadline, Achievement, Interruption, Partner, Inventory }
internal sealed record News(long At,FeedKind Kind,string Source,string Text,bool Read=false);
internal sealed record SavedPlan(string Label,int Budget,List<string> Keys);
internal sealed record LeveRun(string Title,long When,int Seconds,bool Credit,string Outcome,uint Id=0);
internal sealed record SessionTotals
{
    public long From {get;set;}
    public long Until {get;set;}
    public int Seconds,Deaths,Duties,PvP,Crafts,Gathers,Leves,Hunts,Achievements,Workflows,Mounts,Minions;
    public long Earned,Spent;
    public bool HasGil;
    public Dictionary<uint,long> Gains=new();
    public Dictionary<string,int> Activities=new();
    public DateOnly Date=>DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(From).LocalDateTime);
    public void Add(SessionTotals x)
    {
        Seconds+=x.Seconds;Deaths+=x.Deaths;Duties+=x.Duties;PvP+=x.PvP;Crafts+=x.Crafts;
        Gathers+=x.Gathers;Leves+=x.Leves;Hunts+=x.Hunts;Achievements+=x.Achievements;Workflows+=x.Workflows;
        Mounts+=x.Mounts;Minions+=x.Minions;Earned+=x.Earned;Spent+=x.Spent;HasGil|=x.HasGil;
        foreach(var p in x.Gains)Gains[p.Key]=Gains.GetValueOrDefault(p.Key)+p.Value;
        foreach(var p in x.Activities)Activities[p.Key]=Activities.GetValueOrDefault(p.Key)+p.Value;
    }
}

internal sealed class Daybook
{
    public int Schema=1;
    public List<SessionTotals> Sessions=[];
    public List<News> History=[];
    public HashSet<FeedKind> Muted=[];
    public HashSet<SignalSource> MutedSources=[];
    public int QuietStart=22,QuietEnd=7,Minutes=60,Retention=8,Reserve;
    public bool Quiet,Surprise=false,AutoSnapshot=false,BeforeUpdate=false,OwnLayout=false,Tooltips=true;
    public string Layout="";
    public Dictionary<uint,int> Reservations=[],LeveMinutes=[];
    public List<string> Recent=[],Overview=[..Defaults];
    public HashSet<string> Hidden=[],Interests=[],Favourites=[];
    public List<SavedPlan> Plans=[];
    public List<RestorePoint> Points=[];
    public Dictionary<string,SentinelCore.Navigation.MtrPreferences> TravelBackups=[];
    public SentinelCore.Navigation.MtrPreferences? Travel;
    public MovementDisplay Meter=new();
    public MovementHistory Mileage=new();
    public Dictionary<string,MovementDisplay> MeterBackups=[];
    public Dictionary<string,string> LookBackups=[];
    public List<LeveRun> Leves=[];
    public Dictionary<string,List<int>> Durations=[];
    public Dictionary<uint,int> MaterialCosts=[];
    public static readonly string[] Defaults=["Gear","Inventory","Mounts","Minions","Maps","Leves","Ventures","Wallet","Duo","Workshop","Goals","Fishing","Reset","Roster","Azure","Hunts","Train","Exchange","Farms","Glamour","Atlas","Leveling","Production"];
    public bool QuietAt(int hour)=>Quiet && (QuietStart<QuietEnd?hour>=QuietStart && hour<QuietEnd:
        QuietStart!=QuietEnd && (hour>=QuietStart || hour<QuietEnd));
    public bool Note(News n)
    {
        if(Muted.Contains(n.Kind) || Enum.TryParse<SignalSource>(n.Source,out var origin) && MutedSources.Contains(origin) || History.Take(32).Any(x=>x.Kind==n.Kind && x.Source==n.Source &&
            x.Text==n.Text && Math.Abs(n.At-x.At)<45))return false;
        History.Insert(0,n);
        if(History.Count>350)History.RemoveRange(350,History.Count-350);
        return !QuietAt(DateTimeOffset.FromUnixTimeSeconds(n.At).LocalDateTime.Hour);
    }
    public SessionTotals Range(DateOnly from,DateOnly to)
    {
        var total=new SessionTotals();
        foreach(var x in Sessions)if(x.Date>=from && x.Date<=to)total.Add(x);
        return total;
    }
    public void Remember(string key,int seconds)
    {
        if(seconds is <10 or >86400 || key.Length>180)return;
        if(!Durations.TryGetValue(key,out var times))
        {
            if(Durations.Count>=256)Durations.Remove(Durations.Keys.First());
            Durations[key]=times=[];
        }
        times.Add(seconds);
        if(times.Count>20)times.RemoveAt(0);
    }
    public int? Typical(string key)=>Durations.TryGetValue(key,out var times) && times.Count>=2?
        (int)Math.Ceiling(times.Order().ElementAt(times.Count/2)/60d):null;
    internal static bool CompatiblePatch(string oldVersion,string installed) =>
        Version.TryParse(oldVersion,out var a) && Version.TryParse(installed,out var b) &&
        a.Build>=0 && a.Major==b.Major && a.Minor==b.Minor && a.Build==b.Build && a<b;
    public static long CapTime(int count,long next,long now)=>count switch
    {
        <0 or >100=>0,100=>now,_=>next>now?next+((99-count)/3)*43200L:0
    };
    public static FeedKind? Classify(SentinelSignal s)=>s.Kind switch
    {
        SignalKind.WorkflowFailed or SignalKind.Error or SignalKind.DependencyFailed or SignalKind.NavigationFailed or SignalKind.TravelFailed=>FeedKind.Error,
        SignalKind.Warning or SignalKind.Stuck or SignalKind.TimedOut or SignalKind.DependencyLost=>FeedKind.Warning,
        SignalKind.Paused or SignalKind.Interrupted or SignalKind.UnexpectedStop=>FeedKind.Interruption,
        SignalKind.WindowMinutes=>FeedKind.Deadline,SignalKind.SupplyLow=>FeedKind.Inventory,
        SignalKind.Milestone=>FeedKind.Achievement,
        SignalKind.ActivityCompleted or SignalKind.LeveCompleted or SignalKind.DutyCompleted or SignalKind.TagConfirmed=>FeedKind.Success,
        SignalKind.Started or SignalKind.Resumed or SignalKind.Stopped or SignalKind.Ready or SignalKind.Recovery=>FeedKind.Info,
        _=>null
    };
    public void Normalize()
    {
        if(Schema!=1)throw new InvalidDataException();
        TravelBackups=(TravelBackups??[]).Where(p=>p.Key.Length<=160 && NavigationPolicy.Valid(p.Value)).Take(64).ToDictionary();
        if(!NavigationPolicy.Valid(Travel))Travel=null;
        Meter??=new();Meter.Normalize();
        Mileage??=new();Mileage.Normalize();
        MeterBackups=(MeterBackups??[]).Where(p=>TravelBackups.ContainsKey(p.Key) && p.Value!=null).Take(64).ToDictionary();
        LookBackups=(LookBackups??[]).Where(p=>AppearanceData.Valid(p.Key,p.Value)).Take(3).ToDictionary();
        Reservations=Reservations.Where(x=>x.Key>0 && x.Value is >=1 and <=100).Take(100).ToDictionary(x=>x.Key,x=>x.Value);
        Overview=Overview.Concat(Defaults).Where(Defaults.Contains).Distinct().ToList();
        Retention=Math.Clamp(Retention,1,20);
        Minutes=Math.Clamp(Minutes,0,1440);
        Reserve=Math.Clamp(Reserve,0,100);
        Points=Points.Where(x=>x is {Valid:true}).Take(Retention).ToList();
        Plans=Plans.Where(x=>x.Keys?.Count is >0 and <=24 && x.Label.Length<=48).Take(24).ToList();
        Sessions=Sessions.Where(x=>x.From is >0 and <253402214400).TakeLast(400).ToList();
        History=History.Where(x=>x.At is >0 and <253402214400).Take(350).ToList();
        Leves=Leves.Take(500).ToList();
    }
}

// User approval is ephemeral. Recalculate suggestions only, never dispatch on a timer.
internal sealed class Itinerary
{
    internal List<PlanStep> Steps=[];
    internal static bool Shared(PlanStep x)=>x.Plugin=="SentinelDuo" || x.Offer.Category=="Duo";
    internal static bool MaySchedule(PlanStep x,bool ready,bool accepted,string agreed,int minutes) =>
        !Shared(x) || x.Plugin=="SentinelDuo" && ready && accepted && x.Offer.Title==agreed && x.Cost==minutes;
    internal bool Accepted,Approved;
    internal long Started,StepStart;
    internal string Current="";
    internal void Edit(){Accepted=Approved=false;Started=StepStart=0;Current="";}
    internal void Accept(long now){Accepted=true;Approved=false;Started=now;}
    internal int Left(int minutes,long now)=>minutes==0?int.MaxValue:
        Math.Max(0,minutes-(int)Math.Floor(Math.Max(0,now-Started)/60d));
    internal static bool Matches(PlanStep original,PlanStep live) =>
        live.Valid && original.Key==live.Key && live.Cost<=original.Cost && original.Offer.GilCost==live.Offer.GilCost &&
        original.Offer.Job==live.Offer.Job && original.Offer.Level==live.Offer.Level &&
        original.Offer.Territory==live.Offer.Territory && original.Offer.Reward==live.Offer.Reward;
    internal bool Fits(List<PlanStep> evidence,int minutes,long now)
    {
        if(Steps.Count is 0 or >24 || Current!="")return false;
        var seen=new HashSet<string>();
        long finish=minutes==0?long.MaxValue:now+60L*(Accepted?Left(minutes,now):minutes);
        foreach(var step in Steps){
            var live=evidence.FirstOrDefault(y=>Matches(step,y));
            if(live==null || !seen.Add(step.Key))return false;
            now+=step.Cost*60L;
            if(now>finish || live.Offer.DeadlineUtc>0 && now>live.Offer.DeadlineUtc ||
                step.Offer.DeadlineUtc>0 && now>step.Offer.DeadlineUtc)return false;
        }
        return true;
    }
    internal bool Refit(int minutes,long now,bool duty)
    {
        if(!Accepted || minutes==0 || duty)return false;
        int left=Left(minutes,now);
        if(Steps.FirstOrDefault(x=>x.Key==Current) is {} active)
        {
            int reserve=Math.Max(0,active.Cost-(int)(Math.Max(0,now-StepStart)/60));
            left=Math.Max(0,left-reserve);now+=reserve*60L;
        }
        var before=Steps.Count;
        Steps=Steps.Where(s=>{
            if(s.Key==Current)return true;
            if(s.Cost>left || s.Offer.DeadlineUtc>0 && now+s.Cost*60L>s.Offer.DeadlineUtc)return false;
            left-=s.Cost;now+=s.Cost*60L;return true;
        }).ToList();
        if(Steps.Count==before)return false;
        Approved=false;
        return true;
    }
}
