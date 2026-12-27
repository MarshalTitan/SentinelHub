using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using SentinelCore.UI;
using SentinelCore.Ipc;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using S=Lumina.Excel.Sheets;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private sealed record Hit(string Kind,uint Row,string Name,string Plugin,uint Item=0,int Page=-1);
    private sealed record Located(uint Item,int Nq,int Hq,int Collectable,string Location,long ObservedUnix,bool Cached);
    private sealed record OfferCost(uint Currency,int Cost,int Yield,string Seller);
    private sealed class SearchData
    {
        internal readonly List<Hit> All=[];
        internal readonly HashSet<uint> Vendors=[];
        internal readonly Dictionary<uint,List<uint>> Recipes=[];
        internal readonly Dictionary<uint,List<string>> Achievements=[];
        internal readonly Dictionary<uint,RouteInfo> Routes=[];
        internal readonly List<string> Gaps=[];
        internal static SearchData Build(IDataManager data,CancellationToken token)
        {
            var index=new SearchData();
            void Source(string name,Action read){
                token.ThrowIfCancellationRequested();
                try{read();}catch(OperationCanceledException){throw;}catch{index.Gaps.Add(name);}
            }
            void Add(string kind,uint id,string name,string plugin,uint item=0){
                if(id!=0 && !string.IsNullOrWhiteSpace(name))index.All.Add(new(kind,id,name,plugin,item));}
            foreach(var plugin in HubDirectory.Entries)
            {
                index.All.Add(new("Plugin",0,plugin.Name,plugin.Id));
                index.All.Add(new("Settings",0,plugin.Name+" · "+plugin.Description,plugin.Id));
            }
            index.All.Add(new("Settings",0,"MappingTheRealm (MTR) · Navigation and recovery","SentinelHub",0,(int)HubPage.Navigation));
            foreach(var p in Enum.GetValues<HubPage>())index.All.Add(new("Settings",0,PageTitle(p),"SentinelHub",0,(int)p));
            foreach(var route in ProductionSections)
                index.All.Add(new("Settings",0,route.Provider.Replace("Sentinel","")+" · "+route.Title,"SentinelHub",0,(int)HubPage.Production));
            foreach(var route in ControlRoutes)
                index.All.Add(new("Settings",0,route.Title,"SentinelHub",0,(int)HubPage.Appearance));
            foreach(var k in Sections)index.All.Add(new("Settings",0,k.Name,"SentinelHub",0,(int)HubPage.Planning));
            Source("Items",()=>{
                foreach(var r in data.GetExcelSheet<S.Item>()){
                    token.ThrowIfCancellationRequested();
                    if(r.RowId==0 || r.Name.IsEmpty)continue;
                    var name=r.Name.ExtractText();
                    Add("Item",r.RowId,name,"SentinelInventory",r.RowId);
                    if(r.EquipSlotCategory.RowId!=0)Add("Glamour",r.RowId,name,"SentinelGlamour",r.RowId);
                    if(r.ItemUICategory.RowId==100 || r.RowId==1)Add("Currency",r.RowId,name,"SentinelExchange",r.RowId);
                }});
            Source("Shops",()=>{
                foreach(var store in data.GetSubrowExcelSheet<S.GilShopItem>())
                    foreach(var o in store)if(o.Item.RowId>0)index.Vendors.Add(o.Item.RowId);
            });
            Source("Recipes",()=>{
                foreach(var r in data.GetExcelSheet<S.Recipe>()){
                    if(r.ItemResult.RowId==0 || r.ItemResult.ValueNullable is not {} item)continue;
                    if(!index.Recipes.TryGetValue(item.RowId,out var list))index.Recipes[item.RowId]=list=[];
                    list.Add(r.RowId);Add("Recipe",r.RowId,item.Name.ExtractText(),"SentinelWorkshop",item.RowId);
                }});
            Source("Achievements",()=>{
                foreach(var a in data.GetExcelSheet<S.Achievement>()){
                    if(a.Name.IsEmpty)continue;
                    var name=a.Name.ExtractText();Add("Achievement",a.RowId,name,"SentinelGoals");
                    if(a.Item.RowId==0)continue;
                    if(!index.Achievements.TryGetValue(a.Item.RowId,out var names))index.Achievements[a.Item.RowId]=names=[];
                    names.Add(name);
                }});
            Source("Mounts",()=>{foreach(var r in data.GetExcelSheet<S.Mount>())Add("Mount",r.RowId,r.Singular.ExtractText(),"SentinelHub");});
            Source("Minions",()=>{foreach(var r in data.GetExcelSheet<S.Companion>())Add("Minion",r.RowId,r.Singular.ExtractText(),"SentinelHub");});
            Source("Duties",()=>{foreach(var r in data.GetExcelSheet<S.ContentFinderCondition>())Add("Duty",r.RowId,r.Name.ExtractText(),"SentinelFarms");});
            Source("Locations",()=>{foreach(var r in data.GetExcelSheet<S.PlaceName>())Add("Location",r.RowId,r.Name.ExtractText(),"SentinelAtlas");});
            Source("Blue Mage",()=>{foreach(var r in data.GetExcelSheet<S.AozAction>())if(r.Action.ValueNullable is {} a)Add("Blue Mage",a.RowId,a.Name.ExtractText(),"SentinelAzure");});
            Source("Levequests",()=>ReadLeves(index,data));
            return index;
        }
    }
    private Task<SearchData>? pendingIndex;
    private SearchData? search;
    private readonly CancellationTokenSource searchLife=new();
    private string searchPhrase="",searchKind="All",lastSearch="",lastKind="";
    private Hit[] hits=[];
    private Hit? chosenHit;
    private ItemFacts? itemDetails;
    private int firstResult;
    private static readonly string[] Kinds=["All","Item","Recipe","Achievement","Mount","Minion","Glamour","Currency","Duty","Location","Leve","Blue Mage","Plugin","Settings"];
    private bool pendingPlan;
    private bool LoadSearchData()
    {
        if(search!=null)return true;
        if(pendingIndex==null)
        {
            var data=Plugin.Data;var token=searchLife.Token;
            pendingIndex=Task.Run(()=>SearchData.Build(data,token),token);
        }
        if(pendingIndex.IsCompletedSuccessfully){
            search=pendingIndex.Result;pendingIndex=null;lastSearch="";return true;
        }
        return false;
    }
    private bool IndexReady()
    {
        if(LoadSearchData())return true;
        ImGui.TextWrapped(pendingIndex!.IsFaulted?"Game index unavailable.":"Indexing local game data…");
        if(pendingIndex.IsFaulted && ImGui.Button("Retry indexing"))pendingIndex=null;
        return false;
    }
    private static string ItemLabel(uint id)
    {
        try{return Plugin.Data.GetExcelSheet<S.Item>().GetRowOrDefault(id)?.Name.ExtractText()??$"Item #{id}";}catch{return $"Item #{id}";}
    }
    private void InspectItem(uint row)
    {
        if(search==null || Plugin.Data.GetExcelSheet<S.Item>().GetRowOrDefault(row) is not {} item)return;
        var all=Local<Located[]>("Sentinel.SentinelInventory.QualityStock.v1");
        var found=all?.Where(x=>x.Item==row).ToArray()??[];
        var live=found.Where(x=>!x.Cached).ToArray();
        var locations=privateMode?"":string.Join(" · ",found.Take(6).Select(x=>$"{x.Location} {x.Nq+x.Hq+x.Collectable}"+(x.Cached?" (last seen)":"")));
        OfferCost[] offers=[];int estimate=-1,reserved=0;bool observed=false;
        foreach(var p in new[]{"SentinelWorkshop","SentinelExchange","SentinelGoals","SentinelGlamour","SentinelLeves"})
            if(Local<Dictionary<uint,int>>("Sentinel."+p+".Needs.v1") is {} counts){
                observed=true;reserved+=Math.Clamp(counts.GetValueOrDefault(row),0,10000000);
            }
        try{
            var ask=Plugin.Pi.GetIpcSubscriber<uint,string>("Sentinel.SentinelExchange.Cost.v1");
            if(ask.HasFunction && ask.InvokeFunc(row) is {Length:>0 and <=65536} str)
                offers=JsonSerializer.Deserialize<OfferCost[]>(str)??[];
        }catch{}
        try{
            var price=Plugin.Pi.GetIpcSubscriber<uint,int>("Sentinel.SentinelInventory.Estimate.v1");
            if(price.HasFunction)estimate=price.InvokeFunc(row);
        }catch{}
        var recipes=search.Recipes.GetValueOrDefault(row)??[];
        var sources=(recipes.Count>0?"Craftable · ":"")+(search.Vendors.Contains(row)?$"Gil shop · base {item.PriceMid} gil":"");
        itemDetails=new(row,item.Name.ExtractText(),item.Description.ExtractText(),
            all==null?-1:live.Sum(x=>x.Nq),all==null?-1:live.Sum(x=>x.Hq),locations,sources,
            string.Join(", ",recipes.Take(8).Select(id=>"#"+id)),
            string.Join(", ",offers.Select(o=>o.Seller).Distinct().Take(4)),
            string.Join(" · ",offers.Take(4).Select(o=>$"{o.Cost} {ItemLabel(o.Currency)} for {o.Yield}")),
            string.Join(", ",(search.Achievements.GetValueOrDefault(row)??[]).Take(3)),observed?reserved:-1,estimate);
    }
    private void FindIn(string id,uint item)
    {
        if(Availability(id)!=Presence.Loaded){message="Plugin not loaded. Check Plugins for details.";return;}
        if(id=="SentinelExchange" && item>0)
        {
            try
            {
                var vendors=Plugin.Pi.GetIpcSubscriber<uint,bool>(SentinelCore.Ipc.Production.VendorSearch);
                if(vendors.HasFunction && vendors.InvokeFunc(item))
                { Recent(id); message="Vendor results opened for review.";return; }
            } catch { }
        }
        if(!PlanningPort.Find(Plugin.Pi,id,item)){
            message="Item lookup unavailable. Opened the plugin for manual review.";
            OpenDashboardItem(DashboardItem.Get(id));return;
        }
        Recent(id);message="Opened the item for review. No transaction or workflow started.";
    }
    private void DrawSearch()
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##universal","Search by name or row ID",ref searchPhrase,96);
        if(ImGui.BeginCombo("Filter",searchKind)){
            foreach(var k in Kinds)if(ImGui.Selectable(k,k==searchKind))searchKind=k;
            ImGui.EndCombo();
        }
        if(!IndexReady())return;
        if(search!.Gaps.Count!=0)ImGui.TextWrapped("Unavailable · "+string.Join(", ",search.Gaps));
        if(lastSearch!=searchPhrase || lastKind!=searchKind){
            firstResult=0;lastSearch=searchPhrase;lastKind=searchKind;
            var term=searchPhrase.Trim();
            uint.TryParse(term,out uint row);
            hits=search.All.Where(h=>(searchKind=="All"||h.Kind==searchKind)&&
                (term.Length>0?h.Name.Contains(term,StringComparison.OrdinalIgnoreCase)||row>0 && h.Row==row:searchKind!="All"||h.Kind=="Plugin"))
                .OrderByDescending(x=>row!=0 && x.Row==row || x.Name.Equals(term,StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x=>x.Name.StartsWith(term,StringComparison.OrdinalIgnoreCase)).ThenBy(x=>x.Name.Length).ToArray();
        }
        if(chosenHit is {} h){
            ImGui.Separator();
            ImGui.TextWrapped(h.Name+" · "+h.Kind+(h.Row>0?" #"+h.Row:""));
            if(h.Item>0)
            {
                if(itemDetails is {} facts){
                    Plugin.Icons.Draw(GameIconKind.Item,h.Item,new(42,42));
                    ItemInspector.Tooltip(Plugin.Icons,privateMode?facts with {Storage=""}:facts,book.Tooltips);
                    ImGui.SameLine();ImGui.TextWrapped(facts.Nq<0?"Stock unknown":$"{facts.Nq} NQ · {facts.Hq} HQ (observed)");
                    if(!privateMode)ImGui.TextWrapped(facts.Storage);
                    if(facts.Reserved>=0)ImGui.TextWrapped($"Reported reservations · {facts.Reserved}");
                    ImGui.TextWrapped(facts.Acquisition+" "+facts.Vendors+" "+facts.Costs);
                    if(facts.Achievements!="")ImGui.TextWrapped("Rewards from · "+facts.Achievements);
                }
                foreach(var id in new[]{"SentinelInventory","SentinelWorkshop","SentinelAtlas","SentinelExchange","SentinelGoals","SentinelGlamour","SentinelRoster"}){
                    if(ImGui.GetContentRegionAvail().X>170 && id!="SentinelInventory")ImGui.SameLine();
                    if(ImGui.SmallButton((id=="SentinelExchange"?"Find vendors":HubDirectory.Find(id)!.ShortTitle)+"##lookup"))Later(()=>FindIn(id,h.Item));
                }
                if(ImGui.SmallButton("Refresh item"))Later(()=>InspectItem(h.Item));
            }
            else if(ImGui.Button("Open "+HubDirectory.Find(h.Plugin)?.Name)){
                if(h.Page==(int)HubPage.Planning)OpenDesk(Sections.FirstOrDefault(s=>s.Name==h.Name).Key??"plan");
                else if(h.Page==(int)HubPage.Appearance)OpenControls(ControlRoutes.FirstOrDefault(x=>x.Title==h.Name).Page);
                else if(h.Page==(int)HubPage.Production)OpenProduction(ProductionSections.FirstOrDefault(r=>h.Name.EndsWith(" · "+r.Title,StringComparison.Ordinal)).Key??"leve-queue");
                else if(h.Page>=0)Navigate(h.Page);
                else if(h.Kind=="Achievement")Later(()=>GoalDetail(h.Row));
                else if(h.Kind=="Mount")OpenMount(h.Row);
                else if(h.Kind=="Minion")Navigate((int)HubPage.Minions);
                else if(h.Kind=="Leve"){pickedLeve=h.Row;section="leves";}
                else OpenDashboardItem(DashboardItem.Get(h.Plugin));
            }
            if(h.Kind=="Leve")AddLeveControls(h.Row);
            ImGui.Separator();
        }
        if(ImGui.SmallButton("Previous"))firstResult=Math.Max(0,firstResult-15);
        ImGui.SameLine();ImGui.TextUnformatted($"{firstResult+Math.Min(1,hits.Length)}–{Math.Min(firstResult+15,hits.Length)} / {hits.Length}");
        ImGui.SameLine();if(ImGui.SmallButton("Next")&& firstResult+15<hits.Length)firstResult+=15;
        for(int i=firstResult;i<Math.Min(firstResult+15,hits.Length);i++){
            var x=hits[i];
            if(ImGui.Selectable($"{x.Kind} · {x.Name}##match{i}",chosenHit==x)){
                chosenHit=x;itemDetails=null;
                if(x.Item>0)Later(()=>InspectItem(x.Item));
            }
        }
    }
}
