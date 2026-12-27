using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using static SentinelCore.UI.Obsidian;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private const string LevesId = "SentinelLeves", WorkshopId = "SentinelWorkshop", ScheduleId = "SentinelScheduler";
    internal sealed record JobReading(string Job,int Level,int Target);
    internal sealed record LeveReading
    {
        public bool Active {get;init;}
        public bool Paused {get;init;}
        public string Owner {get;init;} = "";
        public string Title {get;init;} = "";
        public string Step {get;init;} = "";
        public string Status {get;init;} = "";
        public string Job {get;init;} = "";
        public int Level {get;init;}
        public int Target {get;init;}
        public long Xp {get;init;} = -1;
        public long RemainingXp {get;init;} = -1;
        public int Allowances {get;init;} = -1;
        public int Reserve {get;init;}
        public int Required {get;init;}
        public int Missing {get;init;} = -1;
        public int Deliveries {get;init;}
        public int Done {get;init;}
        public int Total {get;init;}
        public int Accepted {get;init;}
        public int Spent {get;init;}
        public long Profit {get;init;}
        public int Eta {get;init;} = -1;
        public string Order {get;init;} = "";
        public string Destination {get;init;} = "";
        public string Recommendation {get;init;} = "";
        public bool Tracker {get;init;}
        public long NextAllowance {get;init;}
        public JobReading[] Jobs {get;init;} = [];

        internal bool Valid => Allowances is >= -1 and <=100 && Reserve is >=0 and <=100 &&
            Level is >=0 and <=255 && Target is >=0 and <=255 &&
            Required>=0 && Missing>=-1 && Done>=0 && Total>=0 && Spent>=0 && Accepted>=0 && Deliveries>=0 &&
            NextAllowance is >=0 and <253400000000 && Jobs is { Length: <=11 } &&
            Jobs.All(x=>x is { Level: >=0 and <=255, Target: >=0 and <=255 } && JobCodes.Contains(x.Job)) &&
            Jobs.Select(x=>x.Job).Distinct().Count()==Jobs.Length &&
            new[]{Owner,Title,Step,Status,Job,Order,Destination,Recommendation}
                .All(s=>s is {Length:<=2048} && !s.Any(char.IsControl));
        internal string Progress => Total>0 ? $"{Done:N0} / {Total:N0} complete" : "No queued levequests";
        internal string Current => Target>0 ? $"{Job} · Lv. {Level} → {Target}" : "No leveling target";
        internal string Time => Eta>0 ? $"~{TimeSpan.FromSeconds(Eta):g} left" : "ETA unavailable";
        internal string Stock => Missing switch { <0=>"Checking items", 0 when Total>Done=>"Items in bag", 0=>"No shortage", _=>$"{Missing:N0} items short" };
    }

    internal static readonly string[] JobCodes = ["CRP","BSM","ARM","GSM","LTW","WVR","ALC","CUL","MIN","BTN","FSH"];
    internal LeveReading? ProductionView {get;set;}
    private long nextProduction;
    private string scheduleLine="";
    private void PollProduction(bool visible)
    {
        if (Clock < nextProduction) return;
        nextProduction = Clock+(visible?1:10);
        var before = ProductionView;
        ProductionView = Availability(LevesId)==Presence.Loaded &&
            Local<LeveReading>("Sentinel.SentinelLeves.Live.v1") is {Valid:true} now ? now : null;
        if (Availability(WorkshopId)!=Presence.Loaded) stock=null;
        var after=ProductionView;
        if (before==null || after==null) return;
        // Persist counts and local labels only. Provider text may contain private order names.
        if (before.Active && !before.Paused && after.Paused)
            Notify(FeedKind.Interruption,"Leves","Queue paused. Review the active step and materials.");
        if (before.Level<after.Level && before.Job==after.Job && JobCodes.Contains(after.Job))
            Notify(FeedKind.Success,"Leves",$"{after.Job} reached level {after.Level}.");
        if (after.Total>0 && after.Done>=after.Total && before.Done<after.Total && before.Total==after.Total)
            Notify(FeedKind.Success,"Leves",$"{after.Done:N0} levequests completed.");
        if (before.Missing>0 && after.Missing==0 && after.Total>after.Done)
            Notify(FeedKind.Inventory,"Leves","Delivery items available. Review the queue before spending allowances.");
        if (before.Allowances>after.Reserve && after.Allowances>=0 && after.Allowances<=after.Reserve && before.Active)
            Notify(FeedKind.Deadline,"Leves","Allowance reserve reached.");
    }

    private static string LabelOr(string? first,string fallback) => string.IsNullOrWhiteSpace(first)?fallback:first;
    internal (string Line,string Detail) ProductionSummary(string id)
    {
        if(id is "work-vendors" or "find-vendors" or "vendor-list" or "vendor-history" or "vendor-settings" or "counter-sync" or "prism-controls" or "prism-diagnostics")
        {
            var route=ProductionSections.First(x=>x.Key==id);
            var status=Availability(route.Provider);
            if(status!=Presence.Loaded)return (StatusPolicy.PresenceText(status),route.Provider);
            if(Workflows?.Rows.TryGetValue(route.Provider,out var current)==true && current.Active)
                return (current.Phase,LabelOr(current.Step,current.Task));
            var summary=Companions?.Request(route.Provider);
            return (summary?.Line??route.Title,route.Provider);
        }
        var v=ProductionView;
        int available=v?.Allowances is >=0?v.Allowances:allowances;
        var reserve=v?.Reserve??book.Reserve;
        var next=v?.NextAllowance is >0?v.NextAllowance:nextAllowance;
        if(id=="leve-balance")return (available>=0?$"{available} / 100 allowances":"Balance unknown",
            v!=null?$"Reserve {reserve} · {v.Required} needed":$"Planning reserve {reserve}");
        if(id=="leve-cap"){
            long cap=Daybook.CapTime(available,next,Clock);
            return (available>=100?"At cap":cap>Clock?$"~{TimeSpan.FromSeconds(cap-Clock):g} to cap":"Cap time unknown",
                next>Clock && available<100?$"Next three · {TimeSpan.FromSeconds(next-Clock):g}":"Allowance management");
        }
        if(id=="leve-production")return (stock==null?"No production reading":$"{stock.Orders} orders · {(stock.Crafts<0?"idle":stock.Crafts+" crafts")}",
            stock is {Crafting:true}?$"Progress {stock.Progress}/{stock.MaxProgress} · quality {stock.Quality}/{stock.MaxQuality}":
            stock is {Intermediate:>=0}?$"{stock.Intermediate} subcrafts · {Math.Max(0,stock.Items-stock.Intermediate)} final items":"Workshop orders");
        if(id=="leve-gather")return (stock is {Gathered:>=0}?$"{stock.Gathered:N0} gathered":"Gathering status unknown",
            stock is {Short:>=0,Needed:>=0}?$"{stock.Needed-stock.Short} / {stock.Needed} materials":"Workshop sources");
        if(id=="leve-schedule")return (LabelOr(scheduleLine,"No scheduled batch reported"),fishMinutes>=0?$"Fishing in {fishMinutes} min":"Scheduler calendar");
        if(id=="leve-goals")return ($"{book.Leves.Count(x=>x.Credit)} recorded rewards",
            $"{book.Leves.Where(x=>x.Credit && x.Id>0).Select(x=>x.Id).Distinct().Count()} unique · review goals");
        if(v==null)return ("No live Leves reading", Availability(LevesId)==Presence.Loaded?"Check the active character":"Enable Sentinel Leves");
        if (id.StartsWith("leve-job-",StringComparison.Ordinal)){
            var key=id[9..];
            var row=v.Jobs.FirstOrDefault(x=>x.Job==key);
            return row==null?("No saved target","Set up job leveling"):($"{key} · Lv. {row.Level} → {row.Target}",
                row.Level>=row.Target?"Target reached":v.Job==key?v.Time:"In leveling queue");
        }
        return id switch {
            "leve-all"=>($"{v.Jobs.Count(j=>j.Level>=j.Target)} / {v.Jobs.Length} job targets",v.Current),
            "leve-active"=>(LabelOr(v.Title,"No active levequest"),LabelOr(v.Destination, v.Step)),
            "leve-missing"=>(v.Stock,LabelOr(v.Order,"Review material requirements")),
            "leve-deliveries"=>($"{v.Deliveries:N0} hand-ins",$"{v.Accepted:N0} accepted · {v.Spent:N0} allowances used"),
            "leve-profit"=>($"{v.Profit:N0} gil net",v.Time),
            "leve-monitor"=>(LabelOr(v.Owner,v.Active?"Working":"Idle"),LabelOr(v.Step,v.Status)),
            "leve-target"=>(v.Current,v.RemainingXp>=0?$"{v.RemainingXp:N0} XP remaining":v.Time),
            _=>(v.Progress,v.Paused?"Paused":v.Active?v.Time:v.Stock)
        };
    }

    private void DrawProductionPin(ObsidianCanvas box,DashboardItem item)
    {
        var (line,detail)=ProductionSummary(item.Id);
        box.Card(item.Title,item.Icon,true);
        var v=ProductionView;
        float progress=-1;
        if (item.Id=="leve-balance" && (v?.Allowances??allowances)>=0)progress=(v?.Allowances??allowances)/100f;
        else if (item.Id=="leve-queue" && v is {Total:>0})progress=(float)v.Done/v.Total;
        else if (item.Id=="leve-all" && v is {Jobs.Length:>0})progress=(float)v.Jobs.Count(j=>j.Level>=j.Target)/v.Jobs.Length;
        else if (item.Id=="leve-target" && v is {Target:>0})progress=(float)v.Level/v.Target;
        else if (item.Id=="leve-production" && stock is {Crafting:true,MaxProgress:>0})progress=(float)stock.Progress/stock.MaxProgress;
        else if (item.Id.StartsWith("leve-job-",StringComparison.Ordinal) && v?.Jobs.FirstOrDefault(j=>j.Job==item.Id[9..]) is {Target:>0} jobRow)
            progress=(float)jobRow.Level/jobRow.Target;
        float y=box.Height/2+5;
        box.Text(line,22,y,25,box.Width-44,Ink,true);
        box.Text(detail,22,y+39,20,box.Width-44,Silver);
        if(progress>=0)box.Meter(22,box.Height-20,box.Width-44,Math.Clamp(progress,0,1),Mint);
        if(draft==null && box.Hit("##Manage",0,0,box.Width,box.Height,line+" · "+detail))
            OpenDashboardItem(item);
    }
}
