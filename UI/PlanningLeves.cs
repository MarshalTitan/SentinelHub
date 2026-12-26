using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using S=Lumina.Excel.Sheets;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;
public sealed partial class MainWindow
{
    private sealed record RouteInfo(uint Id,string Title,int Level,int Cost,int Group,string Area,long Xp,long Gil,
        string Coverage,Dictionary<uint,int> Materials,int Extra)
    {
        public bool For(uint job,int level)=>level>=Level && (Group switch{
            2=>job==16,3=>job==17,4=>job==18,>=5 and <=12=>job==Group+3,
            1 or >=13 and <=15=>job is >=1 and <=7 or >=19 and <=42,_=>false});
        public string Type=>Group switch {1=>"Battlecraft",2=>"Miner",3=>"Botanist",4=>"Fisher",>=5 and <=12=>"Tradecraft",>=13 and <=15=>"Company",_=>"Unknown"};
    }
    // The five numeric columns come from the published 0.2.0.0 route matrix.
    // Keep job assignment independent of localized names and game sheet enum ordinals.
    internal static Dictionary<uint,(string State,int Job,int Cost,int Extra)> CoverageIndex()
    {
        var coverage=new Dictionary<uint,(string State,int Job,int Cost,int Extra)>();
        using var stream=typeof(MainWindow).Assembly.GetManifestResourceStream("SentinelHub.LeveCoverage");
        if(stream!=null){
            using var reader=new StreamReader(stream);
            while(reader.ReadLine() is {} line){
                var cells=line.Split(',');
                if(cells.Length==5 && uint.TryParse(cells[0],out var key) && int.TryParse(cells[2],out var group)
                    && int.TryParse(cells[3],out var cost) && int.TryParse(cells[4],out var extra))
                    coverage[key]=(cells[1]=="1"?"Implemented · needs testing":"Partial",group,cost,extra);
            }
        }
        return coverage;
    }
    private static void ReadLeves(SearchData index,IDataManager data)
    {
        var coverage=CoverageIndex();
        foreach(var l in data.GetExcelSheet<S.Leve>()){
            if(l.RowId==0 || l.Name.IsEmpty)continue;
            var title=l.Name.ExtractText();
            index.All.Add(new("Leve",l.RowId,title,"SentinelLeves"));
            var area=l.PlaceNameIssued.ValueNullable?.Name.ExtractText()??"";
            bool known=coverage.TryGetValue(l.RowId,out var route);
            index.Routes[l.RowId]=new(l.RowId,title,l.ClassJobLevel,l.AllowanceCost,known?route.Job:0,area,
                l.ExpReward,l.GilReward,known && route.Cost==l.AllowanceCost?route.State:"Unsupported",[],known?route.Extra:0);
        }
        foreach(var (id,items) in DeliveryItems(data))
            if(index.Routes.TryGetValue(id,out var route))index.Routes[id]=route with {Materials=items};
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
        ImGui.TextWrapped("Set the spending limit separately in Leves. Listed base rewards can vary. Matched journal entries time acceptance to reward, including waits. A missing duration means acceptance was not observed. A reward signal does not prove unattended completion.");
        if(ImGui.Button("Manage queues and leveling"))OpenProduction("leve-queue");
        if(ImGui.Button("Open Sentinel Leves"))OpenDashboardItem(DashboardItem.Get("SentinelLeves"));
        ImGui.SameLine();if(ImGui.Button("Achievement progress"))OpenDashboardItem(DashboardItem.Get("SentinelGoals"));
        if(!IndexReady())return;
        DrawReservations();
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
            5=>-(book.Typical("Leve/ID/"+x.Id)??book.Typical("Leve/"+x.Title)??int.MaxValue),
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
            ImGui.TextWrapped($"{DateTimeOffset.FromUnixTimeSeconds(x.When).LocalDateTime:g} · {x.Title} · {x.Outcome} · {(x.Seconds>0?TimeSpan.FromSeconds(x.Seconds).ToString("g"):"—")}");
    }
    private void RouteDetails(RouteInfo route)
    {
        ImGui.PushID((int)route.Id+100000);
        ImGui.Separator();
        ImGui.TextWrapped($"{route.Title} · {route.Type} · {route.Area} · {route.Coverage}");
        AddLeveControls(route.Id);
        if(route.Coverage=="Partial"){
            if(route.Cost>1)ImGui.TextWrapped("Large-scale pickup may require manual menu selection. Verify the allowance cost before accepting.");
            if(route.Type is "Battlecraft" or "Company")ImGui.TextWrapped("Complete the field objective manually. Travel, initiation and reward assistance are available.");
            else if(route.Type=="Tradecraft")ImGui.TextWrapped("Check hand-ins and any repeat prompts. Inventory support uses the base delivery.");
            else ImGui.TextWrapped("Verify the gathering item and equipped tool. Handle unmatched nodes manually.");
        }
        if(route.Extra>0)ImGui.TextWrapped($"Up to {route.Extra} extra turn-ins. Estimates below cover the base delivery only.");
        var records=book.Leves.Where(x=>x.Id==0?x.Title==route.Title:x.Id==route.Id).ToArray();
        var elapsed=records.Where(x=>x.Credit && x.Seconds>0).Select(x=>x.Seconds).ToList();
        double minutes=elapsed.Count>0?elapsed.Average()/60:0;
        string Rate(long n,double d)=>n>0 && d>0?(n/d).ToString("N1"):"unknown";
        ImGui.TextWrapped($"{route.Cost} allowances · XP per allowance {Rate(route.Xp,route.Cost)} · gil per allowance {Rate(route.Gil,route.Cost)}");
        if(allowances<0 || allowances-book.Reserve<route.Cost)ImGui.TextWrapped("Allowance balance unavailable or below reserve.");
        ImGui.TextWrapped($"{elapsed.Count} timed rewards · {records.Count(x=>!x.Credit)} interruptions · "+
            (minutes>0?$"~{minutes:N1} min · XP/min {Rate(route.Xp,minutes)} · gil/min {Rate(route.Gil,minutes)}":"Duration unknown"));
        int minutesEstimate=book.LeveMinutes.GetValueOrDefault(route.Id);
        if(ImGui.InputInt("Planning minutes · 0 uses observed times",ref minutesEstimate,0,0)){
            minutesEstimate=Math.Clamp(minutesEstimate,0,1440);
            if(minutesEstimate==0)book.LeveMinutes.Remove(route.Id);
            else book.LeveMinutes[route.Id]=minutesEstimate;
            Touch();
        }
        if(minutesEstimate>0)ImGui.TextWrapped($"Entered estimate · XP/min {Rate(route.Xp,minutesEstimate)} · gil/min {Rate(route.Gil,minutesEstimate)}");
        if(route.Materials.Count>0)DeliveryBudget(route);
        ImGui.PopID();
    }
}
