using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore;
using SentinelCore.Ipc;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    // Navigation requests are one-shot. Subsequent frames send an empty string,
    // allowing clicks inside the provider to change its own page and saved settings.
    internal static readonly (string Key,string Title,string Provider,string Section)[] ProductionSections =
    [
        ("leve-queue","Levequest queue",LevesId,"queue"),
        ("leve-target","Job leveling",LevesId,"job"),
        ("leve-active","Levequest browser",LevesId,"browse"),
        ("leve-missing","Delivery materials",LevesId,"materials"),
        ("leve-balance","Allowance management",LevesId,"allowances"),
        ("leve-goals","Leve achievements",LevesId,"goals"),
        ("leve-coverage","Automation coverage",LevesId,"coverage"),
        ("leve-deliveries","Delivery history",LevesId,"history"),
        ("leve-tracker","Workflow tracker",LevesId,"tracker"),
        ("leve-settings","Leves settings",LevesId,"settings"),
        ("leve-production","Workshop production",WorkshopId,"production"),
        ("work-orders","Production orders",WorkshopId,"orders"),
        ("work-recipes","Crafting recipes",WorkshopId,"browser"),
        ("work-materials","Production materials",WorkshopId,"materials"),
        ("leve-gather","Gathering",WorkshopId,"gather"),
        ("work-combat","Monster materials",WorkshopId,"hunt"),
        ("work-rotations","Crafting rotations",WorkshopId,"rotations"),
        ("work-shopping","Vendor shopping",WorkshopId,"shopping"),
        ("work-storage","Storage retrieval",WorkshopId,"storage"),
        ("work-prices","Production costs",WorkshopId,"costs"),
        ("work-settings","Workshop settings",WorkshopId,"settings"),
        ("leve-schedule","Scheduled levequests",ScheduleId,"calendar"),
        ("work-priority","Activity priorities",ScheduleId,"priorities"),
        ("vendor-wallet","Currency balances","SentinelExchange","wallet"),
        ("vendor-planner","Shop planning","SentinelExchange","planner"),
        ("vendor-plugins","Vendor dependencies","SentinelExchange","plugins"),
        ("work-history","Order history",WorkshopId,"history"),
        ("work-scrips","Scrip spending",WorkshopId,"scrips"),
        ("work-delivery","Collectable deliveries",WorkshopId,"collectables"),
        ("work-restock","Restock targets",WorkshopId,"restock"),
        ("work-plugins","Production dependencies",WorkshopId,"plugins"),
        ("work-vendors","Acquisition and budgets","SentinelWorkshop","vendors"),
        ("find-vendors","Find vendors","SentinelExchange","vendors"),
        ("vendor-list","Shopping list","SentinelExchange","shopping"),
        ("vendor-history","Purchase history","SentinelExchange","history"),
        ("vendor-settings","Purchase permissions","SentinelExchange","settings"),
        ("counter-sync","Achievement sync","SentinelGoals","sync"),
        ("prism-controls","Prism controls","SentinelPrism","controls"),
        ("prism-diagnostics","Prism diagnostics","SentinelPrism","diagnostics")
    ];
    private string providerId=LevesId, requestedSection="queue";
    private string productionMessage="";
    private long nextOffer;
    private int copies=1;
    private bool sendingDelivery, renderingProduction, showDetails;
    internal Func<string,string,bool> RenderProvider = static (id,page) =>
    {
        var gate=Plugin.Pi.GetIpcSubscriber<string,bool>(SentinelCore.Ipc.Production.DrawHub(id));
        return gate.HasFunction && gate.InvokeFunc(page);
    };

    internal void OpenProduction(string key)
    {
        if (draft!=null) return;
        string target=key switch
        {
            "leve-all"=>"leve-target", "leve-cap"=>"leve-balance",
            "leve-monitor"=>"leve-queue", "leve-profit"=>"leve-deliveries",
            _ when key.StartsWith("leve-job-",StringComparison.Ordinal)=>"leve-target",
            _=>key
        };
        foreach(var route in ProductionSections)
        {
            if(route.Key!=target)continue;
            providerId=route.Provider;
            requestedSection=route.Section;
            productionMessage="";
            showDetails=key=="leve-monitor" || key=="leve-profit";
            Navigate((int)HubPage.Production);
            Recent(providerId);
            return;
        }
    }

    private void ClearProduction()
    {
        providerId=LevesId;
        requestedSection="queue";
        productionMessage=scheduleLine="";
        nextProduction=nextOffer=0;
        sendingDelivery=showDetails=false;
        ProductionView=null;
        copies=1;
        pinSummaries.Clear();
    }

    // A queue edit never starts gameplay, changes a farming preset or authorizes purchases.
    internal static string? QueueCsv(IEnumerable<KeyValuePair<uint,int>> entries)
    {
        var ids=new List<uint>();
        foreach(var (id,count) in entries)
        {
            if (id is 0 or >ushort.MaxValue || count<1 || count>250-ids.Count) return null;
            for(int n=0;n<count;n++) ids.Add(id);
        }
        return ids.Count>0 ? string.Join(",",ids):null;
    }
    private void QueueDeliveries(Dictionary<uint,int> ids,bool transfer=false)
    {
        if (queued!=null || sendingDelivery || Clock<nextOffer)
        { message="Wait for the previous request to finish."; return; }
        var list=QueueCsv(ids);
        if (list==null)
        { message="Choose between 1 and 250 levequests, including repeats."; return; }
        var user=owner;
        sendingDelivery=true;
        Later(()=>
        {
            sendingDelivery=false;
            if (user==0 || owner!=user || !Plugin.Player.IsLoaded || Plugin.Player.ContentId!=owner ||
                Availability(LevesId)!=Presence.Loaded || unsafeSession || readOnly ||
                transfer && ids.Any(p=>book.Reservations.GetValueOrDefault(p.Key)!=p.Value))
            {
                message="Queue unchanged. Check character, saved plan and plugin availability outside combat or travel.";
                return;
            }
            nextOffer=Clock+2;
            try
            {
                var gate=Plugin.Pi.GetIpcSubscriber<string,bool>("Sentinel.SentinelLeves.Queue.v1");
                if (!gate.HasFunction || !gate.InvokeFunc(list))
                {
                    message="Leves declined this queue edit. Check the queue, selected routes and version.";
                    return;
                }
                if (transfer)
                {
                    foreach(var id in ids.Keys)book.Reservations.Remove(id);
                    Touch();
                }
                nextProduction=0;
                OpenProduction("leve-queue");
                productionMessage=message=$"{ids.Values.Sum()} added to Leves. Review deliveries and spending before starting.";
            }
            catch { message="Queue update unconfirmed. Check Leves before trying again."; }
        });
    }
    private void AddLeveControls(uint id)
    {
        if (id is 0 or >ushort.MaxValue) return;
        ImGui.PushID("addLeve"+id);
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X*.55f,160*ControlScale));
        if(ImGui.InputInt("Repetitions",ref copies)) copies=Math.Clamp(copies,1,250);
        ImGui.BeginDisabled(sendingDelivery || owner==0 || Availability(LevesId)!=Presence.Loaded || readOnly);
        if(ImGui.Button("Add to Leves queue"))QueueDeliveries(new(){{id,copies}});
        ImGui.EndDisabled();
        ImGui.PopID();
    }
    private static bool CompactAction(string label,bool first=false)
    {
        if(!first && ImGui.GetContentRegionAvail().X>0)
        {
            var last=ImGui.GetItemRectMax().X-ImGui.GetCursorScreenPos().X;
            if (last+ImGui.CalcTextSize(label).X+2*ImGui.GetStyle().FramePadding.X+ImGui.GetStyle().ItemSpacing.X+4
                <ImGui.GetContentRegionAvail().X) ImGui.SameLine();
        }
        return ImGui.SmallButton(label);
    }
    private void ProductionDetails()
    {
        if (ProductionView is {} v)
        {
            ImGui.TextWrapped(v.Current+" · "+v.Progress+" · "+v.Time);
            if (v.RemainingXp>=0)ImGui.TextWrapped($"Remaining XP {v.RemainingXp:N0}"+(v.Xp>=0?$" · Current XP {v.Xp:N0}":""));
            if(v.Total>0)ImGui.ProgressBar(Math.Clamp((float)v.Done/v.Total,0,1),new(-1,0),v.Progress);
            ImGui.TextWrapped(LabelOr(v.Title,"No selected levequest")+" · "+LabelOr(v.Step,v.Status));
            ImGui.TextWrapped(v.Stock+" · "+LabelOr(v.Order,"No active order"));
            if(v.Destination!="")ImGui.TextWrapped("Destination · "+v.Destination);
            ImGui.TextWrapped($"{v.Accepted:N0} accepted · {v.Deliveries:N0} hand-ins · {v.Spent:N0} allowances used");
            if(v.Allowances>=0)ImGui.TextWrapped($"{v.Allowances} allowances · reserve {v.Reserve} · {v.Required} needed");
            ImGui.TextWrapped($"Net gil {v.Profit:N0}");
            if(v.Recommendation!="")ImGui.TextWrapped(v.Recommendation);
        }
        else ImGui.TextWrapped("No live Leves reading. Open the provider to check readiness.");
        if(stock is {} s)
        {
            ImGui.TextWrapped($"Workshop · {s.Orders} orders"+(s.Intermediate>=0?$" · {s.Intermediate} intermediate · {Math.Max(0,s.Items-s.Intermediate)} final":""));
            if(s.Gathered>=0)ImGui.TextWrapped($"{s.Gathered:N0} gathered · {s.Retrieved:N0} retrieved");
            if(s.Crafting && s.MaxProgress>0)
                ImGui.ProgressBar(Math.Clamp((float)s.Progress/s.MaxProgress,0,1),new(-1,0),$"Progress {s.Progress} / {s.MaxProgress} · quality {s.Quality} / {s.MaxQuality}");
        }
        var lease=SentinelActivityLease.CurrentOwner;
        ImGui.TextWrapped("In control · "+LabelOr(lease,"No exclusive activity"));
        if(Workflows is not {} board)return;
        foreach(var id in new[]{LevesId,WorkshopId,ScheduleId,"SentinelExchange"})
        {
            if(!board.Rows.TryGetValue(id,out var state))continue;
            ImGui.PushID(id);
            ImGui.TextWrapped($"{id} · {state.Phase} · {state.Task}");
            if(state.Step.Length>0)ImGui.TextWrapped(state.Step);
            if(state.Error.Length>0)ImGui.TextWrapped(state.Error);
            if(state.Dependency.Length>0)ImGui.TextWrapped("Waiting for "+state.Dependency);
            if(id==WorkshopId && ImGui.SmallButton("Review sources and limits"))OpenProduction("work-vendors");
            if(id=="SentinelExchange" && ImGui.SmallButton("Review receipts"))OpenProduction("vendor-history");
            bool first=true;
            foreach(var action in new[]{"Start","Pause","Resume","Stop"})
            {
                if(!state.Allows(action,id,lease))continue;
                if(CompactAction(action,first))board.Queue(id,action);
                first=false;
            }
            ImGui.PopID();
        }
        if(CompactAction("Report issue",true))Later(()=>Report(providerId));
        if(CompactAction("Navigation"))Navigate((int)HubPage.Navigation);
        if(CompactAction("Stop all automations"))board.StopAll();
        if(board.Feedback.Length>0)ImGui.TextWrapped(board.Feedback);
    }

    private void DrawProduction()
    {
        if(CompactAction("Leves",true))OpenProduction("leve-queue");
        if(CompactAction("Job leveling"))OpenProduction("leve-target");
        if(CompactAction("Workshop"))OpenProduction("leve-production");
        if(CompactAction("Vendors"))OpenProduction("find-vendors");
        if(CompactAction("Budgets"))OpenProduction("work-vendors");
        if(CompactAction("Shopping list"))OpenProduction("vendor-list");
        if(CompactAction("Schedule"))OpenProduction("leve-schedule");
        if(CompactAction("Efficiency"))OpenDesk("leves");
        if(CompactAction("Backups"))OpenDesk("backups");
        if(CompactAction("Workflows"))Navigate((int)HubPage.Workflows);
        ImGui.SetNextItemWidth(-1);
        var label=HubDirectory.Find(providerId)?.ShortTitle??providerId;
        if(ImGui.BeginCombo("##ProductionSection",label+" · Jump to a section"))
        {
            try
            {
                string last="";
                foreach(var row in ProductionSections)
                {
                    if(last!=row.Provider)ImGui.TextDisabled(last=row.Provider);
                    if(ImGui.Selectable(row.Title))OpenProduction(row.Key);
                }
            }
            finally { ImGui.EndCombo(); }
        }
        if(productionMessage!="")ImGui.TextWrapped(productionMessage);
        ObsidianStyle.Checkbox("Show live workflow details",ref showDetails);
        if(showDetails)ProductionDetails();
        if(!deskAttached || owner==0)
        {
            ImGui.TextWrapped("Sign in to load production controls for this character.");return;
        }
        var available=Availability(providerId);
        if(available!=Presence.Loaded)
        {
            ImGui.TextWrapped($"{label} · {StatusPolicy.PresenceText(available)}. Enable the plugin in Dalamud to manage it here.");
            if(ImGui.SmallButton("Plugin health"))Navigate((int)HubPage.Dependencies);
            return;
        }
        var height=Math.Max(ImGui.GetContentRegionAvail().Y,330*ControlScale);
        var visible=ImGui.BeginChild("##Production"+providerId,new Vector2(0,height),false,ImGuiWindowFlags.HorizontalScrollbar);
        try
        {
            if(!visible || renderingProduction)return;
            renderingProduction=true;
            bool handled=false;
            try
            {
                using var host=EmbeddedTheme.Publish(config.Theme, EmbeddedReducedMotion);
                handled=RenderProvider(providerId,requestedSection);
            }
            catch { /* Loading or unloading the child must leave Hub usable. */ }
            finally { renderingProduction=false; }
            if(handled)
            {
                // Goals and Prism keep their own section state for the complete embedded view.
                if(providerId is not ("SentinelGoals" or "SentinelPrism"))requestedSection="";
                return;
            }
            ImGui.TextWrapped($"Embedded controls unavailable. Check the active character and update {label} through Dalamud.");
            if(ImGui.Button("Open standalone plugin"))OpenDashboardItem(DashboardItem.Get(providerId));
        }
        finally { ImGui.EndChild(); }
    }
}
