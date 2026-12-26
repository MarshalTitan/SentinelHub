using System.Globalization;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelCore.Ipc;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using static SentinelCore.UI.Obsidian;

namespace SentinelHub.UI;
public sealed partial class MainWindow
{
    private static readonly (string Key,string Name)[] Sections=[("plan","What should I do next?"),("today","Daily overview"),
        ("search","Universal search"),("alerts","Notifications"),("sessions","Session summaries"),("leves","Leve efficiency"),
        ("backups","Backups"),("updates","Versions and release notes"),("settings","Privacy and accessibility")];
    private string section="plan",dateFrom="",dateTo="";
    private int period,filter,palette;
    private float textScale=1,iconScale=1;
    private bool unread,reduce;
    private static readonly string[] Ranges=["Today","Yesterday","Last seven days","Previous month","Custom dates"];
    internal void OpenDesk(string tab)
    {
        section=tab;Navigate((int)HubPage.Planning);
    }
    private void Recording(string action)
    {
        try{
            var provider=Plugin.Pi.GetIpcSubscriber<string,bool>("SentinelRewind.Recording.v1");
            Notice=provider.HasFunction && provider.InvokeFunc(action)?"Rewind accepted "+action+".":"Check Rewind recording state and permissions.";
        }catch{Notice="Rewind controls are unavailable.";}
    }
    private void Report(string id)
    {
        Notice=PlanningPort.Report(Plugin.Pi,id)?"Review the local issue report in Rewind.":"Enable an updated Rewind to prepare a report.";
    }
    private void Recent(string id)
    {
        if(owner==0 || HubDirectory.Find(id)==null)return;
        book.Recent.Remove(id);book.Recent.Insert(0,id);
        if(book.Recent.Count>8)book.Recent.RemoveAt(8);Touch();
    }

    private void DrawDesk()
    {
        if(ImGui.IsWindowFocused() && !ImGui.GetIO().WantTextInput)
        {
            bool prev=ImGui.IsKeyPressed(ImGuiKey.GamepadL1) || ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.LeftArrow);
            bool next=ImGui.IsKeyPressed(ImGuiKey.GamepadR1) || ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.RightArrow);
            if(prev||next)section=Sections[Accessibility.Move(Array.FindIndex(Sections,x=>x.Key==section),Sections.Length,prev,next)].Key;
        }
        if(ImGui.Button("Dashboard"))Navigate((int)HubPage.Dashboard);
        ImGui.SameLine();
        if(ImGui.Button("Active Workflows"))Navigate((int)HubPage.Workflows);
        if(ImGui.GetContentRegionAvail().X>170)ImGui.SameLine();
        if(ImGui.Button("Report Issue"))Later(()=>Report("SentinelHub"));
        ImGui.SetNextItemWidth(-1);
        if(ImGui.BeginCombo("##centre",Sections.First(x=>x.Key==section).Name))
        {
            foreach(var (k,v) in Sections)
                if(ImGui.Selectable(v,section==k))section=k;
            ImGui.EndCombo();
        }
        if(!deskAttached || owner==0){ImGui.TextWrapped("Sign in to load character-specific planning data.");return;}
        if(readOnly)ImGui.TextWrapped("Read-only session. The saved file could not be loaded.");
        if(privateMode)ImGui.TextWrapped("Privacy mode · partner and local roster details hidden.");
        if(message.Length>0)ImGui.TextWrapped(message);
        if(toastUntil>Clock && !privateMode)ImGui.TextWrapped(toast);
        ImGui.Separator();
        switch(section){
            case "plan":ReviewPlan();break;
            case "today":DrawToday();break;
            case "alerts":DrawFeed();break;
            case "sessions":DrawSessions();break;
            case "search":DrawSearch();break;
            case "backups":DrawBackups();break;
            case "updates":DrawVersions();break;
            case "settings":DrawAccess();break;
            case "leves":DrawLeves();break;
        }
    }

    private void DrawToday()
    {
        string Label(string id)
        {
            if(Availability(id)!=Presence.Loaded)return "Plugin unavailable";
            var c=Companions?.Request(id);
            return c is { } t && !string.IsNullOrEmpty(t.Line)?t.Line+" "+t.Detail:"Checking current reading";
        }
        string Qty(int? count,string unit)=>count.HasValue?count+unit:"Unavailable";
        string[] recently=book.Recent.ToArray();
        if(recently.Length!=0 && ImGui.CollapsingHeader("Recently opened"))
            foreach(var id in recently)
                if(HubDirectory.Find(id) is {} item && ImGui.Button(item.Name))OpenDashboardItem(DashboardItem.Get(id));
        if(ImGui.CollapsingHeader("Customize overview"))
        {
            for(int i=0;i<book.Overview.Count;i++)
            {
                var name=book.Overview[i];bool show=!book.Hidden.Contains(name);
                ImGui.PushID(name);
                if(ImGui.Checkbox(name,ref show)){if(show)book.Hidden.Remove(name);else book.Hidden.Add(name);Touch();}
                ImGui.SameLine();if(ImGui.SmallButton("Up")){DashboardDraft.Move(book.Overview,i,i-1);Touch();}
                ImGui.SameLine();if(ImGui.SmallButton("Down")){DashboardDraft.Move(book.Overview,i,i+1);Touch();}
                ImGui.PopID();
            }
        }
        ImGui.TextDisabled("Select a reading to open its source.");
        foreach(var key in book.Overview.Where(x=>!book.Hidden.Contains(x)))
        {
            var (id,value)=key switch{
                "Gear"=>("readiness",Qty(condition,"% minimum condition")),
                "Inventory"=>("SentinelInventory",Qty(free," free slots")),
                "Mounts"=>("mounts",mountSummary().Character.Available?$"{mountSummary().Character.Unlocks.Values.Count(v=>!v)} locked":"Open Mounts to check unlocks"),
                "Minions"=>("minions",SentinelHub.Collections.CollectionQuery.Progress(minionSummary()).Remaining is {} missing?$"{missing} confirmed entries missing":"Open Minions to check unlocks"),
                "Maps"=>("treasure-maps",mapsSummary().Available?$"{mapsSummary().Entries.Length} queued":"Queue unavailable"),
                "Wallet"=>("SentinelExchange",weeklyMax>0?$"{weekly} / {weeklyMax} weekly tomestones":"Weekly limit unavailable"),
                "Leveling"=>("leve-target",ProductionSummary("leve-target").Line),
                "Production"=>("leve-queue",ProductionSummary("leve-queue").Line+" · "+ProductionSummary("leve-missing").Line),
                "Leves"=>("SentinelLeves",allowances<0?"Unavailable":$"{allowances} / 100 allowances"),
                "Ventures"=>("SentinelRoster",roster?.ReadyVentures>=0?$"{roster.ReadyVentures} ready across clients":"Unavailable"),
                "Roster"=>("SentinelRoster",roster==null?"Unavailable":$"{roster.Active} active · {roster.Clients} clients · {roster.Attention} need attention"),
                "Workshop"=>("SentinelWorkshop",stock==null?Label("SentinelWorkshop"):$"{stock.Orders} orders"+(stock.Crafts>=0?$" · {stock.Crafts} crafts":" · idle")),
                "Duo"=>("SentinelDuo",Masked?"Hidden":Label("SentinelDuo")),
                "Fishing"=>("SentinelScheduler",fishMinutes>=0?$"{fishMinutes} min to fishing window":Label("SentinelScheduler")),
                "Hunts"=>("SRankSentinel",Label("SRankSentinel")),
                "Exchange"=>("SentinelExchange",wallet.Length==0?"Balances unavailable":$"{wallet.Count(c=>c!=null && c.Item>1 && c.Cap>0 && c.Balance>=c.Cap*.9)} balances near cap"),
                _=>("Sentinel"+key,Label("Sentinel"+key))
            };
            if(ImGui.Selectable(key+"   ·   "+value+"##overview-"+key)){
                if(id==LevesId)OpenDesk("leves");else if(id==WorkshopId)OpenProduction("leve-production");else OpenDashboardItem(DashboardItem.Get(id));}
            if(book.Tooltips && ImGui.IsItemHovered())ImGui.SetTooltip(value);
        }
    }
    private void DrawFeed()
    {
        var filters=Enum.GetValues<FeedKind>();
        ImGui.Checkbox("Unread only",ref unread);
        ImGui.SameLine();if(ImGui.SmallButton("Mark all read")){
            for(int i=0;i<book.History.Count;i++)book.History[i]=book.History[i] with{Read=true};Touch();}
        if(ImGui.BeginCombo("Category",filter==0?"All":filters[filter-1].ToString())){
            if(ImGui.Selectable("All"))filter=0;
            for(int i=0;i<filters.Length;i++)if(ImGui.Selectable(filters[i].ToString()))filter=i+1;
            ImGui.EndCombo();
        }
        if(ImGui.CollapsingHeader("Alerts and quiet hours"))
        {
            ImGui.TextWrapped("During quiet hours, keep history and suppress notices. Hours use local time. Equal hours disable the interval.");
            if(ImGui.Checkbox("Quiet hours",ref book.Quiet))Touch();
            if(ImGui.SliderInt("From",ref book.QuietStart,0,23))Touch();
            if(ImGui.SliderInt("Until",ref book.QuietEnd,0,23))Touch();
            foreach(var k in filters){
                bool show=!book.Muted.Contains(k);
                if(ImGui.Checkbox(k.ToString(),ref show)){if(show)book.Muted.Remove(k);else book.Muted.Add(k);Touch();}
            }
        }
        if(ImGui.CollapsingHeader("Notification sources")){
            foreach(var source in Enum.GetValues<SentinelCore.Diagnostics.SignalSource>()){
                bool enabled=!book.MutedSources.Contains(source);
                if(ImGui.Checkbox(source+"##origin",ref enabled)){
                    if(enabled)book.MutedSources.Remove(source);else book.MutedSources.Add(source);Touch();}
            }
        }
        for(int i=0;i<book.History.Count;i++){
            var n=book.History[i];
            if(unread && n.Read || filter!=0 && n.Kind!=filters[filter-1] || privateMode && n.Kind==FeedKind.Partner)continue;
            ImGui.PushID(i);
            ImGui.TextWrapped($"{DateTimeOffset.FromUnixTimeSeconds(n.At).LocalDateTime:g} · {n.Source} · {n.Kind} · {n.Text}");
            if(ImGui.SmallButton(n.Read?"Mark unread":"Mark read")){book.History[i]=n with{Read=!n.Read};Touch();}
            if(n.Source=="Leves" && ImGui.SmallButton("Manage queue"))OpenProduction("leve-queue");
            if(n.Source=="Navigation"){ImGui.SameLine();if(ImGui.SmallButton("Navigation"))Navigate((int)HubPage.Navigation);}
            if(n.Kind is FeedKind.Error or FeedKind.Interruption){
                ImGui.SameLine();if(ImGui.SmallButton("Rewind"))Later(()=>{
                    var f=Plugin.Pi.GetIpcSubscriber<long,bool>("SentinelRewind.Focus.v1");
                    message=f.HasFunction && f.InvokeFunc(n.At*1000)?"Recording opened.":"No matching local recording.";});
            }
            ImGui.PopID();ImGui.Separator();
        }
    }

    private void DrawSessions()
    {
        var today=DateOnly.FromDateTime(DateTime.Today);
        var from=today;var to=today;
        if(ImGui.BeginCombo("Period",Ranges[period])){
            for(int i=0;i<Ranges.Length;i++)if(ImGui.Selectable(Ranges[i]))period=i;ImGui.EndCombo();}
        if(period==1)from=to=today.AddDays(-1);
        if(period==2)from=today.AddDays(-6);
        if(period==3){to=today.AddDays(-today.Day);from=to.AddDays(1-to.Day);}
        if(period==4){
            ImGui.InputTextWithHint("From","yyyy-MM-dd",ref dateFrom,10);
            ImGui.InputTextWithHint("Until","yyyy-MM-dd",ref dateTo,10);
            if(!DateOnly.TryParseExact(dateFrom,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out from)||
                !DateOnly.TryParseExact(dateTo,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out to)||to<from)return;
        }
        var total=book.Range(from,to);
        if(total.Seconds==0){ImGui.TextWrapped("No observed play in this period.");return;}
        ImGui.TextWrapped($"{from:d} – {to:d} · {TimeSpan.FromSeconds(total.Seconds):g} observed");
        ImGui.TextWrapped(total.HasGil?$"Gil balance increases +{total.Earned:N0} · decreases −{total.Spent:N0}":"Gil unavailable");
        ImGui.TextWrapped($"Duties {total.Duties} · PvP completions {total.PvP} · deaths {total.Deaths} · hunt credits {total.Hunts}");
        ImGui.TextWrapped($"Leves {total.Leves} · crafts observed {total.Crafts} · gathering gains {total.Gathers} · workflows {total.Workflows}");
        ImGui.TextWrapped($"New observations · achievements {total.Achievements} · mounts {total.Mounts} · minions {total.Minions}");
        foreach(var x in total.Gains)ImGui.TextUnformatted(ItemLabel(x.Key)+"  +"+x.Value.ToString("N0"));
        foreach(var x in total.Activities.OrderByDescending(x=>x.Value)){
            ImGui.ProgressBar((float)x.Value/total.Seconds,new(-1,0),x.Key+" · "+TimeSpan.FromSeconds(x.Value).ToString("g"));}
        ImGui.TextWrapped("Only observed changes are counted. Zero can mean no coverage. Transfers can change balances. Teleport costs cannot be isolated from a balance change.");
        if(ImGui.CollapsingHeader("Individual sessions"))foreach(var s in book.Sessions.Where(x=>x.Date>=from && x.Date<=to).Reverse())
            ImGui.TextWrapped($"{DateTimeOffset.FromUnixTimeSeconds(s.From).LocalDateTime:g} · {TimeSpan.FromSeconds(s.Seconds):g} · {s.Duties} duties · {s.Leves} leves · {s.Workflows} workflows");
    }

    private void DrawAccess()
    {
        if(ImGui.Checkbox("Global privacy mode",ref privateMode)){
            config.Privacy=privateMode;save();
            approvalKey=null;waitingStart=null;itemDetails=null;roster=null;Companions?.Reset();evidence.Clear();itinerary=new();toastUntil=refreshAt=0;
        }
        ImGui.TextWrapped("Masks local roster and partner details and asks participating plugins to suppress private summaries. Sharing permissions stay in their owning plugins.");
        ImGui.BeginDisabled(readOnly);
        if(ImGui.Checkbox("Character-specific dashboard and shortcuts",ref book.OwnLayout)){
            if(book.OwnLayout){priorLayout=ScopeSnapshot();book.Layout=priorLayout;}
            else if(priorLayout!=""){RestoreScope(priorLayout);priorLayout="";}
            Touch();
        }
        ImGui.EndDisabled();
        if(ImGui.Checkbox("Show planner tooltips",ref book.Tooltips))Touch();
        var labels=new[]{"Keep current colours","Blue and orange","Teal and pink","High contrast"};
        if(ImGui.BeginCombo("Palette",labels[palette])){
            for(int i=0;i<labels.Length;i++)if(ImGui.Selectable(labels[i]))palette=i;ImGui.EndCombo();}
        if(ImGui.Button("1080p"))textScale=iconScale=1;
        ImGui.SameLine();if(ImGui.Button("1440p")){textScale=1.1f;iconScale=1.15f;}
        ImGui.SameLine();if(ImGui.Button("4K"))textScale=iconScale=1.3f;
        ImGui.SliderFloat("Text scale",ref textScale,.85f,1.3f);
        ImGui.SliderFloat("Icon scale",ref iconScale,.8f,1.3f);
        ImGui.Checkbox("Reduce motion",ref reduce);
        if(ImGui.Button("Apply through Theme Manager")){
            var style=Accessibility.Accessible(Appearance.Current,palette,textScale,iconScale,reduce);
            message=Appearance.Apply(style,false)?"Appearance updated. Individual overrides retained.":"Appearance could not be applied.";
        }
        ImGui.TextWrapped("While focused, use the left and right shoulder buttons or Ctrl + Left / Right to change planning pages.");
    }
    private void DrawVersions()
    {
        if(ImGui.Button("Health and update checks"))Navigate((int)HubPage.Dependencies);
        ImGui.TextWrapped(healthView().CatalogStatus);
        ImGui.TextWrapped("Release highlights included with this Hub version. Check Health for live catalog availability.");
        foreach(var plugin in snapshot().Plugins){
            string id=plugin.Component.Id;
            var health=healthView().Checks.FirstOrDefault(x=>x.Id==id);
            ImGui.Separator();ImGui.TextWrapped($"{plugin.Component.Name} · {plugin.State} · installed {plugin.Version} · published {health?.PublicVersion??"Unknown"}");
            ImGui.TextWrapped(ReleaseText.GetValueOrDefault(id,plugin.Component.Purpose));
            if(plugin.State==Presence.Loaded){
                ImGui.PushID(id);
                if(ImGui.SmallButton("Open")){if(id=="SentinelHub")Navigate((int)HubPage.Dashboard);else OpenDashboardItem(DashboardItem.Get(id));}
                ImGui.SameLine();if(ImGui.SmallButton("Report Issue"))Later(()=>Report(id));
                ImGui.PopID();
            }
        }
    }
    internal static readonly Dictionary<string,string> ReleaseText=new(){
        ["SentinelHub"]="Activity plans, session review, alerts, search, restore points and shared workflow controls.",
        ["SentinelRewind"]="Issue reports, incident detection and run comparisons.",
        ["SentinelDuo"]="Together Planner, invitations and shared activity preferences.",
        ["SentinelRoster"]="Local client status, search and attention alerts.",
        ["SentinelWorkshop"]="Production planning, observed costs and restock options.",
        ["SentinelInventory"]="Storage analysis, reservations and item history.",
        ["SentinelExchange"]="Currency forecasts, budgets and purchase planning.",
        ["SentinelGoals"]="Progression chains, calendar and forecasts.",
        ["SentinelReset"]="Deadline planning and weekly history.",
        ["SentinelAtlas"]="Multi-stop exploration routes.",
        ["SentinelScheduler"]="Daily calendar and approved plan handoff.",
        ["SentinelSpoils"]="Map economics and contributions.",
        ["SentinelFarms"]="Farming efficiency and outcome history.",
        ["SentinelGlamour"]="Outfit costs, models and missing pieces.",
        ["SentinelTrain"]="Hunt performance and travel comparisons.",
        ["SRankSentinel"]="Hunt performance and missed mark analysis.",
        ["SentinelPrism"]="Liquid Crystal for native game windows. Open Appearance to check compatibility and preview a theme.",
        ["SentinelAzure"]="Spell progression and stage performance review.",
        ["SentinelProfiles"]="Profile comparison, history and associations.",
        ["SentinelHUD"]="Layout presets, accessibility and editor tools.",
        ["ClassySentinel"]="Gearset library and readiness.",
        ["SentinelRelay"]="Optional activity summaries and quiet hours.",
        ["SentinelLeves"]="Worldwide queues and route assistance. Open Leve efficiency in this Hub for local analysis."
    };
}
