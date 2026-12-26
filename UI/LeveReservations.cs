using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using S=Lumina.Excel.Sheets;

namespace SentinelHub.UI;
public sealed partial class MainWindow
{
    private Dictionary<uint,Dictionary<uint,int>>? deliveries;
    private bool leveBridge;
    private static Dictionary<uint,Dictionary<uint,int>> DeliveryItems(IDataManager data)
    {
        Dictionary<uint,Dictionary<uint,int>> result=[];
        foreach(var c in data.GetExcelSheet<S.CraftLeve>()){
            uint key=c.Leve.RowId;
            if(key==0)continue;
            for(int i=0;i<4;i++){
                var item=c.Item[i].RowId;
                var count=c.ItemCount[i];
                if(item==0 || count<=0)continue;
                if(!result.TryGetValue(key,out var set))result[key]=set=[];
                set[item]=checked(set.GetValueOrDefault(item)+(int)count);
            }
        }
        return result;
    }

    // Compatibility bridge for Leves 0.2.0.0, which has no reservation channel.
    // Only explicit Hub delivery plans are shared locally. Never inspect a queue,
    // change approvals or replace an endpoint already supplied by another plugin.
    private void BindReservations()
    {
        const string channel="Sentinel.SentinelLeves.Needs.v1";
        try
        {
            if(Plugin.Pi.GetIpcSubscriber<string>(channel).HasFunction)return;
            var provider=Plugin.Pi.GetIpcProvider<string>(channel);
            provider.RegisterFunc(()=>{
                try
                {
                    if(!Plugin.Framework.IsInFrameworkUpdateThread || owner==0 || readOnly ||
                        !Plugin.Client.IsLoggedIn || !Plugin.Player.IsLoaded || owner!=Plugin.Player.ContentId)return "";
                    if(book.Reservations.Count==0)return "{}";
                    // Restored plans must be available before opening the search UI.
                    deliveries??=DeliveryItems(Plugin.Data);
                    return JsonSerializer.Serialize(CombineDeliveries(book.Reservations,deliveries));
                }
                catch{return "";}
            });
            leveBridge=true;
            deskCleanup.Push(provider.UnregisterFunc);
        }
        catch{/* Inventory and Hub each remain usable alone. */}
    }
    internal static Dictionary<uint,int> CombineDeliveries(Dictionary<uint,int> plans,Dictionary<uint,Dictionary<uint,int>> sheets)
    {
        Dictionary<uint,int> total=[];
        foreach(var (id,times) in plans){
            if(id==0 || times is <1 or >100 || !sheets.TryGetValue(id,out var items))continue;
            foreach(var (item,each) in items)
                if(item>0 && each>0)total[item]=(int)Math.Min(int.MaxValue,total.GetValueOrDefault(item)+(long)times*each);
        }
        return total;
    }

    private sealed record DeliveryQuote(long? Nq,long? Hq,int Estimate,OfferCost[] Vendors);
    private readonly Dictionary<uint,DeliveryQuote> quotes=[];
    private ulong deliveryOwner;
    private long quoteTime;
    private void ReadDeliveryQuotes()
    {
        if(owner==0 || search==null || !Plugin.Player.IsLoaded || owner!=Plugin.Player.ContentId)return;
        quotes.Clear();deliveryOwner=owner;quoteTime=Clock;
        var rows=Local<Located[]>("Sentinel.SentinelInventory.QualityStock.v1");
        foreach(var item in new[]{pickedLeve,otherLeve}.Where(i=>search.Routes.ContainsKey(i))
                .SelectMany(i=>search.Routes[i].Materials.Keys).Distinct().Take(16)){
            var bags=rows?.Where(x=>x!=null && x.Item==item && !x.Cached && x.Location?.StartsWith("Inventory ",StringComparison.Ordinal)==true &&
                x.ObservedUnix>=quoteTime-30 && x.ObservedUnix<=quoteTime+3 && x.Hq>=0 && x.Nq>=0).ToArray();
            // An absent stack is zero only if we have a current live inventory reading.
            if(rows==null || !rows.Any(x=>x!=null && !x.Cached && x.ObservedUnix>=quoteTime-30 && x.ObservedUnix<=quoteTime+3))bags=null;
            int estimate=-1;OfferCost[] offers=[];
            try{
                var gate=Plugin.Pi.GetIpcSubscriber<uint,int>("Sentinel.SentinelInventory.Estimate.v1");
                if(gate.HasFunction)estimate=gate.InvokeFunc(item);
            }catch{}
            try{
                var gate=Plugin.Pi.GetIpcSubscriber<uint,string>("Sentinel.SentinelExchange.Cost.v1");
                if(gate.HasFunction && gate.InvokeFunc(item) is {Length:>1 and <=65536} json)
                    offers=(JsonSerializer.Deserialize<OfferCost[]>(json)??[])
                        .Where(x=>x!=null && x.Currency==1 && x.Cost>0 && x.Yield>0).Take(64).ToArray();
            }catch{}
            quotes[item]=new(bags?.Sum(x=>(long)x.Nq),bags?.Sum(x=>(long)x.Hq),estimate,offers);
        }
    }

    private void DrawReservations()
    {
        if(book.Reservations.Count==0 || search==null)return;
        long total=book.Reservations.Sum(p=>(long)p.Value*(search.Routes.GetValueOrDefault(p.Key)?.Cost??0));
        var available=allowances<0?"Balance unknown":$"{Math.Max(0,allowances-book.Reserve-total)} above reserve after plan";
        ImGui.TextWrapped($"Delivery plans · {total:N0} allowances · {available}");
        if(allowances>=0 && total>Math.Max(0,allowances-book.Reserve))ImGui.TextWrapped("Planned deliveries exceed spendable allowances.");
        if(ImGui.CollapsingHeader("Reserved deliveries")){
            ImGui.TextWrapped("Move these plans to Leves to review the actual queue and repeat settings. Successful transfer clears the advisory entries here. It never starts production or approves spending.");
            ImGui.BeginDisabled(sendingDelivery || Availability(LevesId)!=SentinelHub.Ecosystem.Presence.Loaded || readOnly);
            if (ImGui.Button("Move plans to queue")) QueueDeliveries(new(book.Reservations),true);
            ImGui.EndDisabled();
            foreach(var (id,count) in book.Reservations.ToArray()){
                ImGui.PushID("plan"+id);
                var row=search.Routes.GetValueOrDefault(id);
                if(row!=null && ImGui.SmallButton("Review"))pickedLeve=id;
                if(row!=null)ImGui.SameLine();
                if(ImGui.SmallButton("Remove")){book.Reservations.Remove(id);Touch();}
                ImGui.SameLine();ImGui.TextWrapped($"{count} × {row?.Title??$"Unavailable #{id}"}");
                ImGui.PopID();
            }
        }
    }

    // A negative manual value falls back to an entered Inventory estimate or a
    // complete bundle at one gil vendor. Zero is an explicit, user-entered cost.
    internal static decimal? DeliveryCost(long quantity,int manual,int market,IEnumerable<(int Cost,int Yield)> shops)
    {
        if(quantity<=0)return 0;
        if(manual>=0)return quantity*(decimal)manual;
        if(market>0)return quantity*(decimal)market;
        decimal? best=null;
        foreach(var (price,size) in shops)
            if(price>0 && size>0){
                decimal cost=((quantity-1)/size+1)*(decimal)price;
                if(best==null || cost<best.Value)best=cost;
            }
        return best;
    }

    private void DeliveryBudget(RouteInfo route)
    {
        int times=book.Reservations.GetValueOrDefault(route.Id);
        if(ImGui.InputInt("Reserve deliveries · 0 clears",ref times)){
            times=Math.Clamp(times,0,100);
            if(times==0)book.Reservations.Remove(route.Id);
            else if(book.Reservations.Count<100 || book.Reservations.ContainsKey(route.Id))book.Reservations[route.Id]=times;
            else {times=0;message="Remove a delivery plan before adding another.";}
            Touch();
        }
        ImGui.TextWrapped(leveBridge?"Hub shares these quantities with Inventory when available. Update them after delivery.":
            "Hub reservations stay local. An existing provider or unavailable IPC prevents sharing.");
        if(ImGui.SmallButton("Check bag counts and prices"))Later(ReadDeliveryQuotes);
        bool fresh=deliveryOwner==owner && owner!=0 && Clock-quoteTime is >=0 and <=60;
        if(fresh)ImGui.TextDisabled($"Checked {DateTimeOffset.FromUnixTimeSeconds(quoteTime).LocalDateTime:T}");
        ImGui.TextWrapped("Manual gil per item · −1 uses Inventory estimates first, then Exchange gil bundles. Verify access before buying.");
        int requested=Math.Max(1,times);
        decimal? full=0,shortage=0;
        foreach(var (item,each) in route.Materials){
            ImGui.PushID((int)item);
            long target=(long)requested*each;
            int manual=book.MaterialCosts.GetValueOrDefault(item,-1);
            ImGui.TextWrapped($"{target:N0} × {ItemLabel(item)}");
            if(ImGui.InputInt("Unit cost",ref manual,0,0)){
                manual=Math.Clamp(manual,-1,999999999);
                if(manual<0)book.MaterialCosts.Remove(item);else book.MaterialCosts[item]=manual;
                Touch();
            }
            var quote=fresh?quotes.GetValueOrDefault(item):null;
            var held=quote?.Nq+quote?.Hq;
            long other=book.Reservations.Where(p=>p.Key!=route.Id)
                .Sum(p=>(long)p.Value*(search!.Routes.GetValueOrDefault(p.Key)?.Materials.GetValueOrDefault(item)??0));
            long? missing=held.HasValue?Math.Max(0,target-Math.Max(0,held.Value-other)):null;
            var vendors=quote?.Vendors.Select(x=>(x.Cost,x.Yield)).ToArray()??[];
            decimal? Price(long qty)=>DeliveryCost(qty,manual,quote?.Estimate??-1,vendors);
            full+=Price(target);
            shortage+=missing.HasValue?Price(missing.Value):null;
            var source=manual>=0?"manual":quote?.Estimate>0?"Inventory estimate":vendors.Length>0?"gil vendor":"price unknown";
            ImGui.TextWrapped((held.HasValue?$"Bags {quote!.Nq} NQ · {quote.Hq} HQ · short {missing}":"Bag quantity unknown")+
                $" · {other:N0} for other leve plans · {source}");
            if(ImGui.SmallButton("Inventory"))Later(()=>FindIn("SentinelInventory",item));
            ImGui.SameLine();if(ImGui.SmallButton("Recipe"))Later(()=>FindIn("SentinelWorkshop",item));
            ImGui.SameLine();if(ImGui.SmallButton("Vendors"))Later(()=>FindIn("SentinelExchange",item));
            ImGui.PopID();
        }
        static string Gil(decimal? value)=>value==null?"unknown":$"~{value:N0} gil";
        decimal? net=route.Gil>0?requested*(decimal)route.Gil-full:null;
        ImGui.TextWrapped($"{requested} base deliveries · replacement cost {Gil(full)} · estimated net {Gil(net)} · shortage cost {Gil(shortage)}");
        ImGui.TextDisabled("Excludes HQ, repeat bonuses, travel and other plugins’ reservations.");
    }
}
