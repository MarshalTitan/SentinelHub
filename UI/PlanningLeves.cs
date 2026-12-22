using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using S=Lumina.Excel.Sheets;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;
public sealed partial class MainWindow
{
    private sealed record RouteInfo(uint Id,string Title,int Level,int Cost,int Group,string Area,long Xp,long Gil,
        string Coverage,Dictionary<uint,int> Materials)
    {
        public bool For(uint job,int level)=>level>=Level && (Group switch{
            2=>job==16,3=>job==17,4=>job==18,>=5 and <=12=>job==Group+3,
            _=>job is >=1 and <=7 or >=19 and <=42});
        public string Type=>Group switch {1=>"Battlecraft",2=>"Miner",3=>"Botanist",4=>"Fisher",>=5 and <=12=>"Tradecraft",_=>"Company"};
    }
    private static void ReadLeves(SearchData index,IDataManager data)
    {
        // Published Leves 0.2.0.0 coverage keys only. Titles and rewards come from local sheets.
        var coverage=new Dictionary<uint,string>();
        using var stream=typeof(MainWindow).Assembly.GetManifestResourceStream("SentinelHub.LeveCoverage");
        if(stream!=null){
            using var reader=new StreamReader(stream);
            while(reader.ReadLine() is {} line){
                var cells=line.Split(',');
                if(cells.Length==2 && uint.TryParse(cells[0],out var key))coverage[key]=cells[1]=="1"?"Implemented · needs testing":"Partial";
            }
        }
        foreach(var l in data.GetExcelSheet<S.Leve>()){
            if(l.RowId==0 || l.Name.IsEmpty)continue;
            var title=l.Name.ExtractText();
            index.All.Add(new("Leve",l.RowId,title,"SentinelLeves"));
            var area=l.PlaceNameIssued.ValueNullable?.Name.ExtractText()??"";
            index.Routes[l.RowId]=new(l.RowId,title,l.ClassJobLevel,l.AllowanceCost,(int)l.LeveAssignmentType.RowId,area,
                l.ExpReward,l.GilReward,coverage.GetValueOrDefault(l.RowId,"Unsupported"),[]);
        }
        foreach(var c in data.GetExcelSheet<S.CraftLeve>()){
            if(!index.Routes.TryGetValue(c.Leve.RowId,out var route))continue;
            for(int i=0;i<4;i++){
                var item=c.Item[i].RowId;var count=c.ItemCount[i];
                if(item>0 && count>0)route.Materials[item]=route.Materials.GetValueOrDefault(item)+count;
            }
        }
    }
    private uint pickedLeve,otherLeve;
    private string leveFilter="";
    private bool jobOnly=true;
    private static readonly string[] LeveOrder=["Best fit for job","XP per allowance","Gil per allowance","Most rewards observed","Recurring failures","Fastest observed"];
    private static readonly string[] LeveGoals=["Any achievement","Battlecraft","Company","Tradecraft","Miner","Botanist","Fisher"];
    private int leveSort,leveGoal;
    private void DrawLeves()
    {
        if(allowances>=0){
            long cap=Daybook.CapTime(allowances,nextAllowance,Clock);
            ImGui.TextWrapped($"{allowances}/100 allowances · {Math.Max(0,allowances-book.Reserve)} above reserve");
            if(nextAllowance>Clock && allowances<100)ImGui.TextWrapped($"Next three in {TimeSpan.FromSeconds(nextAllowance-Clock):g} · estimated cap {DateTimeOffset.FromUnixTimeSeconds(cap).LocalDateTime:g}");
        }else ImGui.TextDisabled("Allowance reading unavailable");
        if(ImGui.SliderInt("Planning reserve",ref book.Reserve,0,100))Touch();
        ImGui.TextWrapped("Set the spending limit separately in Leves. Listed base rewards can vary. Observations time the workflow, including waits. A reward signal does not prove unattended completion.");
        if(ImGui.Button("Open Sentinel Leves"))OpenDashboardItem(DashboardItem.Get("SentinelLeves"));
        ImGui.SameLine();if(ImGui.Button("Achievement progress"))OpenDashboardItem(DashboardItem.Get("SentinelGoals"));
        if(!IndexReady())return;
        ImGui.InputTextWithHint("##route","Title, area, job group or ID",ref leveFilter,80);
        ImGui.Checkbox("Current job and level",ref jobOnly);
        if(ImGui.BeginCombo("Rank by",LeveOrder[leveSort])){
            for(int i=0;i<LeveOrder.Length;i++)if(ImGui.Selectable(LeveOrder[i]))leveSort=i;
            ImGui.EndCombo();}
        if(ImGui.BeginCombo("Achievement type",LeveGoals[leveGoal])){
            for(int i=0;i<LeveGoals.Length;i++)if(ImGui.Selectable(LeveGoals[i]))leveGoal=i;
            ImGui.EndCombo();}
        if(pickedLeve!=0 && search!.Routes.TryGetValue(pickedLeve,out var first))RouteDetails(first);
        if(otherLeve!=0 && otherLeve!=pickedLeve && search!.Routes.TryGetValue(otherLeve,out var second))RouteDetails(second);
        ImGui.Separator();
        var counts=book.Leves.GroupBy(r=>r.Title).ToDictionary(g=>g.Key,g=>(ok:g.Count(x=>x.Credit),failed:g.Count(x=>!x.Credit)));
        double Score(RouteInfo x)=>leveSort switch{
            1=>(double)x.Xp/Math.Max(1,x.Cost),2=>(double)x.Gil/Math.Max(1,x.Cost),
            3=>counts.GetValueOrDefault(x.Title).ok,4=>counts.GetValueOrDefault(x.Title).failed,
            5=>-(book.Typical("Leve/"+x.Title)??int.MaxValue),
            _=>(x.Coverage.StartsWith("Implemented",StringComparison.Ordinal)?200:0)+x.Level+(allowances-book.Reserve>=x.Cost?100:0)};
        var eligible=search!.Routes.Values.Where(x=>(!jobOnly || x.For(job,jobLevel)) && (leveGoal==0 || x.Type==LeveGoals[leveGoal]) &&
                (leveFilter=="" || x.Title.Contains(leveFilter,StringComparison.OrdinalIgnoreCase) || x.Type.Contains(leveFilter,StringComparison.OrdinalIgnoreCase)
                || x.Area.Contains(leveFilter,StringComparison.OrdinalIgnoreCase) || x.Id.ToString()==leveFilter));
        foreach(var x in eligible.OrderByDescending(Score).ThenBy(x=>x.Id).Take(20)){
            ImGui.PushID((int)x.Id);
            if(ImGui.SmallButton("Details"))pickedLeve=x.Id;
            ImGui.SameLine();if(ImGui.SmallButton("Compare"))otherLeve=x.Id;
            ImGui.SameLine();ImGui.TextWrapped($"Lv. {x.Level} · {x.Title} · {x.Area} · {x.Coverage}");
            ImGui.PopID();
        }
        if(ImGui.CollapsingHeader("Recent outcomes"))foreach(var x in book.Leves.Take(40))
            ImGui.TextWrapped($"{DateTimeOffset.FromUnixTimeSeconds(x.When).LocalDateTime:g} · {x.Title} · {x.Outcome} · {TimeSpan.FromSeconds(x.Seconds):g}");
    }
    private void RouteDetails(RouteInfo route)
    {
        ImGui.PushID((int)route.Id+100000);
        ImGui.Separator();
        ImGui.TextWrapped($"{route.Title} · {route.Type} · {route.Area} · {route.Coverage}");
        var records=book.Leves.Where(x=>x.Title==route.Title).ToArray();
        var elapsed=records.Where(x=>x.Credit && x.Seconds>0).Select(x=>x.Seconds).ToList();
        double minutes=elapsed.Count>0?elapsed.Average()/60:0;
        string Rate(long n,double d)=>n>0 && d>0?(n/d).ToString("N1"):"unknown";
        ImGui.TextWrapped($"{route.Cost} allowances · XP per allowance {Rate(route.Xp,route.Cost)} · gil per allowance {Rate(route.Gil,route.Cost)}");
        if(allowances<0 || allowances-book.Reserve<route.Cost)ImGui.TextWrapped("Allowance balance unavailable or below reserve.");
        ImGui.TextWrapped($"{elapsed.Count} timed rewards · {records.Count(x=>!x.Credit)} interruptions · "+
            (minutes>0?$"~{minutes:N1} min · XP/min {Rate(route.Xp,minutes)} · gil/min {Rate(route.Gil,minutes)}":"Duration unknown"));
        long cost=0;bool known=route.Materials.Count>0;
        foreach(var p in route.Materials){
            int unit=book.MaterialCosts.GetValueOrDefault(p.Key,-1);
            if(ImGui.InputInt($"Cost per unit · {p.Value} × {ItemLabel(p.Key)}##{p.Key}",ref unit))
            {book.MaterialCosts[p.Key]=Math.Clamp(unit,-1,999999999);Touch();}
            if(unit<0)known=false;else cost+=p.Value*(long)unit;
        }
        if(route.Materials.Count>0)ImGui.TextWrapped(known&&route.Gil>0?
            $"One delivery · materials ~{cost:N0} gil · base net ~{route.Gil-cost:N0} before travel":
            "Enter unit prices for an estimate. −1 means unknown. HQ and repeat bonuses excluded.");
        ImGui.PopID();
    }
}
