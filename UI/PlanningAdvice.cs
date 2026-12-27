using System.Text.Json;
using SentinelCore.Ipc;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using Dalamud.Bindings.ImGui;
using S=Lumina.Excel.Sheets;
using SentinelHub.Mounts;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private string planName="";
    private int shuffle;
    private readonly HashSet<uint> seenMounts=[],seenPets=[],seenGoals=[];
    private bool observedCollections,observedGoals;
    private long collectionAt;
    private int fishMinutes=-1;
    private string? approvalKey;
    private static readonly Dictionary<string,string> Types=new(){
        ["Achievement"]="Achievement hunting",["Mount"]="Mount farming",["Collection"]="Collection completion",
        ["Daily"]="Daily and weekly activities",["Craft"]="Crafting",["Gather"]="Gathering",["Fishing"]="Fishing",
        ["Hunt"]="Hunting",["PvP"]="PvP",["Azure"]="Blue Mage",["Leve"]="Levequests",["Map"]="Treasure maps",
        ["Gil"]="Gil earning",["Glamour"]="Glamour collection",["Duo"]="Playing with a Duo partner"};
    private static readonly (int Time,string Label)[] Budgets=[(15,"15 minutes"),(30,"30 minutes"),(45,"45 minutes"),
        (60,"1 hour"),(120,"2 hours"),(180,"3 hours"),(300,"Entire evening (5 h)"),(0,"No time limit")];

    private unsafe void CollectionChanges()
    {
        if(current==null || Clock<collectionAt || unsafeSession)return;
        collectionAt=Clock+60;
        try{
            var mountsNow=new HashSet<uint>();var petsNow=new HashSet<uint>();
            foreach(var m in Plugin.Data.GetExcelSheet<S.Mount>())
                if(m.RowId>0 && !m.Singular.IsEmpty && Plugin.Unlocks.IsMountUnlocked(m))mountsNow.Add(m.RowId);
            foreach(var m in Plugin.Data.GetExcelSheet<S.Companion>())
                if(m.RowId>0 && !m.Singular.IsEmpty && Plugin.Unlocks.IsCompanionUnlocked(m))petsNow.Add(m.RowId);
            if(observedCollections){
                current.Mounts+=mountsNow.Count(x=>!seenMounts.Contains(x));current.Minions+=petsNow.Count(x=>!seenPets.Contains(x));
            }
            observedCollections=true;seenMounts.UnionWith(mountsNow);seenPets.UnionWith(petsNow);
            var ledger=FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.Instance();
            if(ledger==null || !ledger->IsLoaded())return;
            var earned=0;
            foreach(var a in Plugin.Data.GetExcelSheet<S.Achievement>())
                if(a.RowId>0 && !a.Name.IsEmpty && Plugin.Unlocks.IsAchievementComplete(a) && seenGoals.Add(a.RowId))earned++;
            if(observedGoals && earned>0){current.Achievements+=earned;Notify(FeedKind.Achievement,"Goals",$"{earned} new completed achievements");}
            observedGoals=true;
        }catch{collectionAt=Clock+120;}
    }
    private sealed record DuoConsent(int Minutes,bool Ready,bool Accepted,string Activity);
    private IEnumerable<ActivityOffer> GoalOptions()
    {
        const string id="SentinelGoals";
        // Read the first page of each requested category. Rotate later pages on explicit regeneration.
        var offers=PlanningPort.Read(Plugin.Pi,id);
        var filters=book.Interests.Count==0?book.Favourites:book.Interests;
        if(filters.Count==0 && shuffle<=1)return offers;
        try{
            var channel=Plugin.Pi.GetIpcSubscriber<string,int,string>("Sentinel.SentinelGoals.Opportunities.v1");
            if(!channel.HasFunction)return offers;
            var all=new List<ActivityOffer>();
            var used=new HashSet<uint>();
            foreach(var filter in filters.DefaultIfEmpty("Achievement").OrderBy(x=>x=="Achievement"))
            {
                if(filter is not ("Achievement" or "Mount" or "Collection" or "PvP" or "Leve" or "Azure" or "Craft" or "Hunt" or "Gather" or "Map" or "Fishing"))continue;
                var page=Math.Max(0,shuffle-1)%96;
                var first=ActivityOffer.Decode(channel.InvokeFunc(filter,0));
                var extra=page>0?ActivityOffer.Decode(channel.InvokeFunc(filter,page)):[];
                foreach(var a in first.Concat(extra))
                    if(a.RowId>0 && a.Category==filter && used.Add(a.RowId))all.Add(a);
            }
            all.AddRange(offers.Where(x=>used.Add(x.RowId)));
            return all;
        }catch{return offers;}
    }
    private void GoalDetail(uint row)
    {
        try{
            var gate=Plugin.Pi.GetIpcSubscriber<uint,bool>("Sentinel.SentinelGoals.Achievement.v1");
            if(gate.HasFunction && gate.InvokeFunc(row)){Recent("SentinelGoals");return;}
        }catch{}
        OpenDashboardItem(DashboardItem.Get("SentinelGoals"));
    }
    private void RefreshEvidence()
    {
        CollectionChanges();
        roster=privateMode?null:Local<RosterInfo>("SentinelRoster.Overview.v1");
        wallet=Local<WalletEntry[]>("Sentinel.SentinelExchange.Wallet.v1")??[];
        stock=Local<ProductionState>("Sentinel.SentinelWorkshop.Production.v1");
        if(current!=null && stock!=null){
            if(craftsBaseline>=0 && stock.LifetimeCrafts>craftsBaseline)current.Crafts+=(int)Math.Min(stock.LifetimeCrafts-craftsBaseline,999999);
            if(gatherBaseline>=0 && stock.LifetimeGathered>gatherBaseline)current.Gathers+=(int)Math.Min(stock.LifetimeGathered-gatherBaseline,999999);
        }
        craftsBaseline=stock?.LifetimeCrafts??-1;gatherBaseline=stock?.LifetimeGathered??-1;
        foreach(var coin in wallet.Where(c=>c!=null&&c.Item>1&&c.Balance>=0).Take(128)){
            if(current!=null && balances.TryGetValue(coin.Item,out var last) && coin.Balance>last)
                current.Gains[coin.Item]=current.Gains.GetValueOrDefault(coin.Item)+coin.Balance-last;
            balances[coin.Item]=coin.Balance;
        }
        var oldFish=fishMinutes;
        fishMinutes=-1;
        try{
            var endpoint=Plugin.Pi.GetIpcSubscriber<int>(CompanionCards.WindowChannel);
            if(endpoint.HasFunction)fishMinutes=endpoint.InvokeFunc();
        }catch{}
        if(fishMinutes is >=0 and <=15 && oldFish is <0 or >15)
            Notify(FeedKind.Deadline,"Scheduler","Fishing window within 15 minutes");
        var live=new List<PlanStep>();
        var source=snapshot();
        foreach(var plugin in source.Plugins.Where(x=>x.State==Presence.Loaded))
        {
            var id=plugin.Component.Id;
            if(privateMode && id is "SentinelDuo" or "SentinelRoster")continue;
            foreach(var a in id=="SentinelGoals"?GoalOptions():PlanningPort.Read(Plugin.Pi,id))
            {
                if(a.DeadlineUtc>0 && a.DeadlineUtc<=Clock || privateMode && a.Category=="Duo")continue;
                var offer=a;
                if(id!="SentinelDuo" && a.Category!="Duo" && book.Typical(id+"|"+a.Category+"|"+a.RowId+"|"+a.Title) is {} estimated)
                    offer=a with{Minutes=estimated,Reason=Short(a.Reason+" · local median")};
                if(id=="SentinelFarms" && a.RowId>0)
                {
                    try{
                        if(Plugin.Data.GetExcelSheet<S.ContentFinderCondition>().GetRowOrDefault(a.RowId) is not {} duty ||
                            duty.ContentLinkType!=1 || duty.PvP || duty.Content.RowId==0 ||
                            Plugin.Data.GetExcelSheet<S.InstanceContent>().GetRowOrDefault(duty.Content.RowId) is not {} instance ||
                            !Plugin.Unlocks.IsInstanceContentUnlocked(instance))continue;
                        string requirement=jobLevel<duty.ClassJobLevelRequired?"Change job first":"Duty unlocked";
                        offer=offer with {Reason=Short($"{requirement} · Lv. {duty.ClassJobLevelRequired} · ilvl {duty.ItemLevelRequired} · {offer.Reason}")};
                    }catch{continue;}
                }
                if(id=="SentinelGoals" && seenGoals.Contains(a.RowId))continue;
                if(id is "SentinelAzure" or "SentinelWorkshop" or "SentinelTrain" or "SRankSentinel" or "SentinelLeves" &&
                    source.Dependencies.Any(x=>x.Dependency.Id=="MappingTheRealm" && (x.State!=Presence.Loaded || x.Response is Response.Incompatible or Response.Unavailable or Response.Failed)))
                    offer=offer with {Value=Math.Max(0,offer.Value-20),Reason=Short("Manual travel · MappingTheRealm unavailable · "+offer.Reason)};
                live.Add(new(id,offer));
            }
        }
        void Add(string id,ActivityOffer a)
        {
            if(a.Valid && (id=="SentinelHub"||Availability(id)==Presence.Loaded) && !live.Any(p=>p.Key==new PlanStep(id,a).Key))
                live.Add(new(id,a));
        }
        scheduleLine=live.FirstOrDefault(p=>p.Plugin==ScheduleId && p.Offer.Title is "Calendar · SentinelLeves" or "Calendar · SentinelWorkshop")?.Offer.Reason??"";
        if(ProductionView is {} v){
            if(v.Target>v.Level && v.Target>0 && v.Job!="")
                Add(LevesId,new("Leve",Short("Job leveling · "+v.Current),Short(LabelOr(v.Recommendation,v.Stock)),
                    v.RemainingXp>=0?$"{v.RemainingXp:N0} XP remaining":"Check the leveling route",
                    v.Eta>0?Math.Clamp((int)Math.Ceiling(v.Eta/60d),1,1440):4,45,70));
            if(v.Total>v.Done && v.Missing>0)
                Add(LevesId,new("Craft","Prepare leve deliveries",v.Stock,"Review inventory, costs and Workshop orders",4,50,72));
            if(v.Total>v.Done && v.Missing==0 && v.Required>0 && v.Required<=v.Allowances-v.Reserve)
                Add(LevesId,new("Leve","Review stocked levequests",v.Progress+" · items available",
                    $"Budget {v.Required} allowances · check HQ and unlocks",5,65,76));
        }
        var mountsNow=mountSummary();
        if(mountsNow is {State:MountLoadState.Ready,Character.Available:true}){
            foreach(var m in mountsNow.Catalog.Entries.Where(m=>m.Obtainable==MountKnowledge.Yes &&
                m.Sources.Any(s=>s.Category is MountCategory.Trial or MountCategory.Raid or MountCategory.Dungeon or MountCategory.Exchange or MountCategory.Pvp) &&
                mountsNow.Character.Ownership(m.Id)==MountOwnership.Locked && !seenMounts.Contains(m.Id)).Take(4))
            {
                var sourceName=m.Sources.First(s=>s.Category is MountCategory.Trial or MountCategory.Raid or MountCategory.Dungeon or MountCategory.Exchange or MountCategory.Pvp).Category;
                Add("SentinelHub",new(sourceName==MountCategory.Pvp && book.Interests.Contains("PvP")?"PvP":"Mount",
                    Short("Review "+m.Name),$"Missing mount · {sourceName} · confirm access first","Review acquisition options",4,10,22,RowId:m.Id));
            }
        }
        var pets=minionSummary();
        if(pets.Owned!=null){
            var remaining=pets.Entries.Where(m=>m.ReleaseConfirmed && !pets.Owned.Contains(m.Id) && !seenPets.Contains(m.Id));
            foreach(var pet in remaining.OrderByDescending(m=>config.Minions.Favourites.Contains(m.Id)).Take(2))
                Add("SentinelHub",new("Collection",Short("Review "+pet.Name),config.Minions.Favourites.Contains(pet.Id)?
                    "Missing favourite minion":"Missing minion","Check local minion sources",3,10,25,RowId:pet.Id));
        }
        if(mapsSummary() is {Available:true,Entries.Length:>0} maps && !live.Any(x=>x.Offer.Category=="Map"))
            Add("SentinelHub",new("Map","Review queued maps",$"{maps.Entries.Length} queued in Hub","Select the next map",3,20,30));
        if(condition is <=25)Add("SentinelHub",new("Daily","Review gear condition",$"Lowest gear condition {condition}%","Prevent broken gear",3,100,90));
        if(free is <=10)Add("SentinelInventory",new("Collection","Review storage",$"{free} free slots","Space for rewards",5,95,70));
        if(allowances>book.Reserve && (allowances>=94 || leveTask!=""))
            Add("SentinelLeves",new("Leve",leveTask==""?"Review levequests near the cap":Short(leveTask),
                $"{allowances}/100 allowances · reserve {book.Reserve}","Check the in-game XP and gil offer",
                book.Typical("Leve/"+leveTask)??10,allowances>=97?90:25,55));
        if(allowances>book.Reserve && search!=null)
            foreach(var (id,count) in book.Reservations){
                if(!search.Routes.TryGetValue(id,out var row) || !row.For(job,jobLevel) || row.Cost<=0 ||
                   row.Cost>allowances-book.Reserve || row.Coverage=="Unsupported")continue;
                int minutes=book.LeveMinutes.GetValueOrDefault(id,book.Typical("Leve/ID/"+id)??0);
                if(minutes==0)continue;
                Add("SentinelHub",new("Leve",Short(row.Title),$"One of {count} reserved · {row.Cost} allowances · {row.Coverage}",
                    $"Base {row.Xp:N0} XP and {row.Gil:N0} gil before expenses",minutes,allowances>=97?92:30,55,RowId:id));
            }
        if(weekly>=0 && weeklyMax>weekly){
            var now=DateTimeOffset.UtcNow;var until=now.UtcDateTime.Date.AddDays((9-(int)now.DayOfWeek)%7).AddHours(8);
            if(until<=now.UtcDateTime)until=until.AddDays(7);
            Add("SentinelReset",new("Daily","Review weekly tomestones",$"{weekly}/{weeklyMax} this week",
                $"{weeklyMax-weekly} remaining before cap",5,until-now.UtcDateTime<TimeSpan.FromDays(1)?80:15,35,1,0,new DateTimeOffset(until).ToUnixTimeSeconds()));
        }
        var near=wallet.Count(x=>x!=null && x.Item>1 && x.Cap>0 && x.Balance>=x.Cap*.9);
        if(near>0)Add("SentinelExchange",new("Gil","Review balances near cap",$"{near} currencies at 90% or higher",
            "Avoid overflow · purchases require separate approval",5,90,50,near));
        if(stock is {Orders:>0,Short:>0})
            Add("SentinelExchange",new("Craft","Review vendor options",$"{stock.Short} materials missing","Compare costs before approving a purchase",4,48,62));
        if(Availability("SentinelGoals")==Presence.Loaded && !live.Any(p=>p.Plugin=="SentinelGoals"))
            Add("SentinelGoals",new("Achievement","Check achievement sync","No current goal suggestions","Review counter availability",2,10,15));
        if(stock?.Orders>0 && !live.Any(x=>x.Plugin=="SentinelWorkshop"))
            Add("SentinelWorkshop",new("Craft","Review production queue",$"{stock.Orders} open orders","Review required materials",5,30,45));
        if(roster?.ReadyVentures>0)Add("SentinelRoster",new("Daily","Review ventures",$"{roster.ReadyVentures} ready across local clients","Check rewards per character",4,40,30));
        if(fishMinutes is >0 and <=90 && !live.Any(x=>x.Offer.Category=="Fishing"))
            Add("SentinelScheduler",new("Fishing","Prepare for fishing",$"Window in {fishMinutes} minutes","Check bait and route",Math.Min(10,fishMinutes),90,55,1,0,Clock+60L*fishMinutes));
        evidence=live.Where(x=>x.Valid).DistinctBy(x=>x.Key).ToList();
        if(itinerary.Steps.RemoveAll(x=>(x.Plugin=="SentinelDuo" || x.Offer.Category=="Duo") &&
            !evidence.Any(y=>y.Key==x.Key))>0)
        {
            if(!itinerary.Steps.Any(x=>x.Key==itinerary.Current))itinerary.Current="";
            itinerary.Approved=false;approvalKey=null;
            message="Shared activity no longer available. Review your remaining plan.";
        }
        planAt=Clock;
    }
    private static string Short(string value)=>value.Length>156?value[..156]:value;
    private void Generate()
    {
        if(owner==0 || waitingStart!=null || itinerary.Current!="")return;
        if(book.Reservations.Count>0 && search==null && pendingIndex?.IsFaulted!=true && !LoadSearchData()){
            pendingPlan=true;message="Checking reserved leve deliveries…";return;
        }
        int variant=shuffle++;
        RefreshEvidence();
        var rows=Agenda.Build(evidence,book.Minutes,Clock,place,job,jobLevel,book.Interests,book.Favourites,variant,book.Surprise);
        itinerary=new(){Steps=rows};
        approvalKey=null;
        message=rows.Count>0?"Review suggestions. No gameplay actions were started.":"No matching observations fit. Change the duration or enable a related plugin.";
    }
    private bool StillLive(PlanStep x)=>Clock-planAt<=15 && evidence.Any(p=>Itinerary.Matches(x,p) && (p.Offer.DeadlineUtc==0 || p.Offer.DeadlineUtc>Clock));
    private void ConfirmDispatched(string id,string command,bool ok)
    {
        if(command!="Start" || waitingStart is not {} pending || pending.Id!=id)return;
        waitingStart=null;
        if(ok && itinerary.Steps.Any(x=>x.Key==pending.Key)){
            itinerary.Current=pending.Key;itinerary.StepStart=Clock;message="Workflow start accepted.";
        }else message="Start was declined or the plan changed. Review Active Workflows.";
    }
    private void Schedule()
    {
        RefreshEvidence();
        if(itinerary.Steps.Any(Itinerary.Shared)){
            var both=privateMode?null:Local<DuoConsent>("Sentinel.SentinelDuo.Plan.v1");
            if(both==null || !itinerary.Steps.All(x=>Itinerary.MaySchedule(x,both.Ready,both.Accepted,both.Activity,both.Minutes))){
                message="Review Duo permissions, accepted activity and both ready checks before sending this plan.";return;}
        }
        if(!itinerary.Approved || !itinerary.Accepted || !itinerary.Fits(evidence,book.Minutes,Clock)){
            message="Review the plan again. Approval or a current observation is missing.";return;
        }
        try{
            var api=Plugin.Pi.GetIpcSubscriber<string,bool>("Sentinel.SentinelScheduler.Plan.v1");
            var json=JsonSerializer.Serialize(itinerary.Steps.Select(s=>new{s.Plugin,Minutes=s.Cost,s.Offer.RowId}));
            if(api.HasFunction && api.InvokeFunc(json)){message="Sent to Scheduler as calendar entries.";itinerary.Approved=false;return;}
        }catch{}
        message="Scheduler unavailable or declined the plan. Check the calendar.";
    }
    private void OpenStep(PlanStep step)
    {
        if(step.Plugin=="SentinelHub"){
            if(step.Offer.Category=="Leve"){pickedLeve=step.Offer.RowId;OpenDesk("leves");}
            else if(step.Offer.Category is "Mount" or "PvP")OpenMount(step.Offer.RowId);
            else Navigate((int)(step.Offer.Category switch {"Map"=>HubPage.TreasureMaps,"Collection"=>HubPage.Minions,_=>HubPage.Readiness}));
            return;
        }
        if(step.Plugin==LevesId){
            OpenProduction(step.Offer.Title.StartsWith("Job leveling · ",StringComparison.Ordinal)?"leve-target":
                step.Offer.Category=="Craft"?"leve-missing":"leve-queue");return;}
        if(step.Plugin=="SentinelExchange" && step.Offer.Title=="Review vendor options"){OpenProduction("work-vendors");return;}
        if(step.Plugin=="SentinelExchange" && step.Offer.Title=="Review balances near cap"){OpenProduction("vendor-wallet");return;}
        if(step.Plugin=="SentinelGoals" && step.Offer.Title=="Check achievement sync"){OpenProduction("counter-sync");return;}
        if(step.Plugin==WorkshopId){OpenProduction("leve-production");return;}
        if(step.Plugin=="SentinelGoals" && step.Offer.RowId>0){Later(()=>GoalDetail(step.Offer.RowId));return;}
        if(Availability(step.Plugin)!=Presence.Loaded){message="Plugin is not loaded.";return;}
        OpenDashboardItem(DashboardItem.Get(step.Plugin));
    }
    private void ChangeStep(int index,int next)
    {
        var list=itinerary.Steps;
        if(next<0)list.RemoveAt(index);else if(next<list.Count)(list[index],list[next])=(list[next],list[index]);
        itinerary.Edit();approvalKey=null;
    }
    private void Replace(int index)
    {
        var left=book.Minutes==0?0:book.Minutes-itinerary.Steps.Where((_,i)=>i!=index).Sum(x=>x.Cost);
        if(book.Minutes>0 && left<=0){message="No time remaining.";return;}
        var choices=evidence.Where(x=>!itinerary.Steps.Any(y=>x.Key==y.Key));
        var step=Agenda.Build(choices,left,Clock,place,job,jobLevel,book.Interests,book.Favourites,shuffle+index+1,book.Surprise).FirstOrDefault();
        if(step==null){message="No replacement fits this slot.";return;}
        itinerary.Steps[index]=step;itinerary.Edit();approvalKey=null;
    }
    private void ReviewPlan()
    {
        bool active=itinerary.Current!="" || waitingStart!=null;
        if(active)ImGui.TextWrapped("Timing an activity. Mark it finished before editing the plan.");
        ImGui.BeginDisabled(active);
        if(ImGui.BeginCombo("Available playtime",Budgets.FirstOrDefault(x=>x.Time==book.Minutes).Label??$"{book.Minutes} minutes"))
        {
            foreach(var (duration,label) in Budgets)
                if(ImGui.Selectable(label,book.Minutes==duration)){book.Minutes=duration;itinerary.Edit();Touch();}
            ImGui.EndCombo();
        }
        if(ImGui.InputInt("Custom minutes",ref book.Minutes)){book.Minutes=Math.Clamp(book.Minutes,0,1440);itinerary.Edit();Touch();}
        ImGui.TextWrapped("Zero means no time limit. Times and travel are estimates. Unknown costs and rewards are excluded from scoring.");
        if(ImGui.CollapsingHeader("Categories and favourites"))
        {
            if(ImGui.Button("Anything productive")){book.Interests.Clear();book.Surprise=false;Touch();}
            ImGui.SameLine();if(ImGui.Checkbox("Surprise me",ref book.Surprise))Touch();
            foreach(var (k,v) in Types)
            {
                bool selected=book.Interests.Contains(k);
                if(ImGui.Checkbox(v,ref selected)){if(selected)book.Interests.Add(k);else book.Interests.Remove(k);Touch();}
                ImGui.SameLine();
                if(ImGui.SmallButton((book.Favourites.Contains(k)?"Unfavourite":"Favourite")+"##"+k))
                {if(!book.Favourites.Remove(k))book.Favourites.Add(k);Touch();}
            }
        }
        if(ImGui.Button(itinerary.Steps.Count==0?"Generate plan":"Generate another plan"))Later(Generate);
        ImGui.SameLine();ImGui.TextUnformatted($"{evidence.Count} current suggestions");
        ImGui.EndDisabled();
        if(itinerary.Steps.Count!=0)
        {
            var total=itinerary.Steps.Sum(x=>x.Cost);
            ImGui.TextWrapped($"{total} min estimated · "+(book.Minutes==0?"no limit":$"{book.Minutes} min available")+
                (itinerary.Accepted?" · accepted":" · draft"));
            if(!itinerary.Accepted){
                if(ImGui.Button("Accept plan")){
                    if(book.Minutes>0 && total>book.Minutes)message="Remove steps to fit the selected time.";
                    else if(Clock-planAt>15 || !itinerary.Fits(evidence,book.Minutes,Clock))message="Refresh or reorder the plan to fit current evidence and deadlines.";
                    else{itinerary.Accept(Clock);message="Accepted as suggestions only.";}
                }
            }else{
                ImGui.Checkbox("Approve workflows for manual start or scheduling",ref itinerary.Approved);
                if(itinerary.Approved && itinerary.Current=="" && ImGui.Button("Send approved activities to Scheduler"))Later(Schedule);
            }
            ImGui.InputTextWithHint("##saved-plan","Plan name",ref planName,48);ImGui.SameLine();
            if(ImGui.Button("Save plan") && planName.Trim().Length>0 && !planName.Contains('#'))
            {
                var keys=itinerary.Steps.Where(x=>x.Plugin!="SentinelDuo" && x.Offer.Category!="Duo").Select(x=>x.Key).ToList();
                if(keys.Count==0)message="Partner details remain session-only.";
                else{
                    book.Plans.RemoveAll(x=>x.Label==planName.Trim());book.Plans.Insert(0,new(planName.Trim(),book.Minutes,keys));
                    Touch();message="Saved using local activity references. Shared activities are excluded.";
                }
            }
            for(int i=0;i<itinerary.Steps.Count;i++)
            {
                var x=itinerary.Steps[i];var o=x.Offer;
                ImGui.PushID(i);
                try{
                    ImGui.Separator();
                    ImGui.TextWrapped($"{i+1}. {o.Title} · ~{x.Cost} min · {HubDirectory.Find(x.Plugin)?.Name}");
                    ImGui.TextWrapped($"{o.Reason} · {o.Reward}");
                    if(x.Plugin=="SentinelGoals" && o.RowId>0)ImGui.TextWrapped($"Achievement #{o.RowId} · {o.Title}");
                    if(o.Objectives>1)ImGui.TextWrapped($"{o.Objectives} related objectives");
                    if(o.DeadlineUtc>0)ImGui.TextWrapped("Due "+DateTimeOffset.FromUnixTimeSeconds(o.DeadlineUtc).LocalDateTime.ToString("g"));
                    if(o.TravelMinutes>0 || o.GilCost>=0)ImGui.TextWrapped($"Travel ~{o.TravelMinutes} min · "+(o.GilCost>=0?$"{o.GilCost} gil":"Fare unknown"));
                    if(x.Plugin=="SentinelHub" && o.Category=="Leve" && o.RowId>0)AddLeveControls(o.RowId);
                    if(ImGui.SmallButton("Open relevant plugin"))OpenStep(x);
                    if(!active){
                    ImGui.SameLine();
                    if(ImGui.SmallButton("Replace activity")){Replace(i);break;}
                    if(ImGui.SmallButton("Remove activity")){ChangeStep(i,-1);break;}
                    if(i>0){ImGui.SameLine();if(ImGui.SmallButton("Up")){ChangeStep(i,i-1);break;}}
                    if(i+1<itinerary.Steps.Count){ImGui.SameLine();if(ImGui.SmallButton("Down")){ChangeStep(i,i+1);break;}}
                    }
                    if(!StillLive(x) && itinerary.Current!=x.Key){ImGui.TextWrapped("This observation expired. Regenerate before starting.");continue;}
                    if(x.Plugin!="SentinelHub" && ImGui.TreeNode("Plugin requirements")){
                        foreach(var row in StatusPolicy.IntegrationRows(snapshot(),x.Plugin))
                        {
                            if(row.Id=="MappingTheRealm")DrawNavigationDependency();
                            else ImGui.TextWrapped(row.Text);
                        }
                        ImGui.TextWrapped("Some integrations are optional. The plugin verifies permissions before starting.");
                        ImGui.TreePop();
                    }
                    if(!itinerary.Accepted)continue;
                    if(itinerary.Current==x.Key && ImGui.Button("Mark finished")){
                        if(x.Plugin!="SentinelDuo" && o.Category!="Duo")book.Remember(x.Key,(int)(Clock-itinerary.StepStart));
                        itinerary.Steps.RemoveAt(i);itinerary.Current="";itinerary.Approved=false;
                        itinerary.Refit(book.Minutes,Clock,unsafeSession);Touch();break;
                    }
                    if(active || !itinerary.Approved)continue;
                    if(!itinerary.Fits(evidence,book.Minutes,Clock)){ImGui.TextWrapped("Time or evidence changed. Review your plan.");continue;}
                    if(ImGui.Button("Start selected activity"))approvalKey=x.Key;
                    if(approvalKey==x.Key){
                        var w=Workflows?.Rows.GetValueOrDefault(x.Plugin);
                        if(w is {CanStart:true} && !unsafeSession){
                            ImGui.TextWrapped("Current plugin workflow · "+w.Task+" · "+w.Step+". Verify that it matches your selected activity.");
                            if(ImGui.Button("Confirm start of this plugin workflow") && !Workflows!.Pending){
                                waitingStart=(x.Plugin,x.Key);Workflows!.Queue(x.Plugin,"Start");approvalKey=null;itinerary.Approved=false;
                            }
                        }else{
                            ImGui.TextWrapped(unsafeSession?"No new automation during combat or a duty.":"This activity needs setup or manual control in the plugin.");
                        }
                        if(ImGui.Button("Open and time manually")){
                            itinerary.Current=x.Key;itinerary.StepStart=Clock;approvalKey=null;OpenStep(x);
                        }
                    }
                }finally{ImGui.PopID();}
            }
        }
        if(!active && ImGui.CollapsingHeader("Saved plans"))foreach(var plan in book.Plans.ToArray()){
            ImGui.PushID(plan.Label);
            if(ImGui.SmallButton("Load")){
                var matches=plan.Keys.Select(k=>evidence.FirstOrDefault(s=>s.Key==k)).OfType<PlanStep>().ToList();
                approvalKey=null;itinerary=new(){Steps=matches};book.Minutes=plan.Budget;Touch();
                message=$"Restored {matches.Count}/{plan.Keys.Count} activities with current evidence.";
            }
            ImGui.SameLine();if(ImGui.SmallButton("Delete")){book.Plans.Remove(plan);Touch();}
            ImGui.SameLine();ImGui.TextUnformatted(privateMode?"Saved plan":plan.Label);ImGui.PopID();
        }
    }
}
