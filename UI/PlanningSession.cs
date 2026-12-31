using System.Text.Json;
using System.Collections.Concurrent;
using Dalamud.Game.ClientState.Conditions;
using SentinelCore.Ipc;
using SentinelCore.UI;
using SentinelCore.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.Configuration;
using SentinelHub.Readiness;
using SentinelHub.Storage;
using Native=FFXIVClientStructs.FFXIV.Client.Game;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private sealed record WalletEntry(uint Item,long Balance,long Cap);
    private sealed record ProductionState(int Orders,int Crafts,int Quality,int MaxQuality,int Progress,int MaxProgress,int Durability,int MaxDurability,bool Crafting,long LifetimeCrafts=-1,long LifetimeGathered=-1,int Gathered=-1,int Intermediate=-1,int Retrieved=-1,int Items=-1,int Needed=-1,int Short=-1);
    private sealed record RosterInfo(int Clients,int Active,int Attention,int ReadyVentures);
    private static readonly JsonSerializerOptions BookFormat=new(){IncludeFields=true,MaxDepth=16};
    private static long Clock=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private readonly ConcurrentQueue<SentinelSignal> incoming=new();
    private readonly Stack<Action> deskCleanup=[];
    private Daybook book=new();
    private Itinerary itinerary=new();
    private SessionTotals? current;
    private ulong owner;
    private long sampleAt,refreshAt,planAt,writeAt,previousGil=-1,lastFit,leveStart,nextAllowance;
    private int allowances=-1,weekly=-1,weeklyMax,jobLevel;
    private bool fallen,unsafeSession,dirtyBook,readOnly;
    private string bookPath="",leveTask="",message="",toast="";
    private long toastUntil;
    private Action? queued;
    private WalletEntry[] wallet=[];
    private RosterInfo? roster;
    private ProductionState? stock;
    private long craftsBaseline=-1,gatherBaseline=-1;
    private (string Id,string Key)? waitingStart;
    private List<PlanStep> evidence=[];
    private readonly Dictionary<uint,long> balances=[];
    private int? condition,free;
    private uint place,job;
    private bool privateMode;
    private bool deskAttached;
    private string priorLayout="";
    private string? latestError;
    internal bool Masked=>privateMode;
    private static T? Local<T>(string key)
    {
        try{
            var client=Plugin.Pi.GetIpcSubscriber<string>(key);
            if(client.HasFunction && client.InvokeFunc() is {Length:>0 and <=1048576} value)
                return JsonSerializer.Deserialize<T>(value);
        }catch{}
        return default;
    }
    private void Later(Action request)
    {
        if(queued==null)queued=request;
    }
    private void Touch(){dirtyBook=true;}
    internal void BindDesk()
    {
        deskAttached=true;
        BindReservations();
        if(Workflows!=null)Workflows.Dispatched+=ConfirmDispatched;
        privateMode=config.Privacy;
        var events=SentinelSignals.Listen(Plugin.Pi,s=>{if(owner!=0 && incoming.Count<256)incoming.Enqueue(s);});
        deskCleanup.Push(events.Dispose);
        void Bind(Action register){try{register();}catch{/* Older or unavailable IPC is optional. */}}
        Bind(()=>{
            var privacy=Plugin.Pi.GetIpcProvider<bool>("Sentinel.SentinelHub.Private.v1");
            privacy.RegisterFunc(()=>privateMode);deskCleanup.Push(privacy.UnregisterFunc);
        });
        Bind(()=>{
            var totals=Plugin.Pi.GetIpcProvider<int,string>("Sentinel.SentinelHub.Totals.v1");
            totals.RegisterFunc(days=>{
                if(privateMode || owner==0 || days is not (1 or 7) || !Plugin.Framework.IsInFrameworkUpdateThread)return "";
                var to=DateOnly.FromDateTime(DateTime.Now);
                var t=book.Range(to.AddDays(1-days),to);
                return JsonSerializer.Serialize(new{Minutes=t.Seconds/60,t.Duties,t.Deaths,t.Crafts,t.Leves,t.Hunts,t.Achievements,t.Workflows});
            });
            deskCleanup.Push(totals.UnregisterFunc);
        });
        Bind(()=>{
            var capture=Plugin.Pi.GetIpcProvider<string>("Sentinel.SentinelHub.LayoutCapture.v1");
            capture.RegisterFunc(()=>owner!=0 && Plugin.Framework.IsInFrameworkUpdateThread && draft==null?LayoutSnapshot():"");
            deskCleanup.Push(capture.UnregisterFunc);
            var apply=Plugin.Pi.GetIpcProvider<string,bool>("Sentinel.SentinelHub.LayoutRestore.v1");
            apply.RegisterFunc(data=>owner!=0 && Plugin.Framework.IsInFrameworkUpdateThread && draft==null && RestoreLayout(data));
            deskCleanup.Push(apply.UnregisterFunc);
        });
    }
    private string LayoutSnapshot()=>JsonSerializer.Serialize(new DashboardLayout{
        Cards=config.Cards??[],Shortcuts=config.Shortcuts??[],Sizes=config.CardSizes,Content=config.CardContents}.Clean());
    private bool RestoreLayout(string json)
    {
        if(json is not {Length:>2 and <=32768})return false;
        try{
            using var doc=JsonDocument.Parse(json);
            if(!doc.RootElement.TryGetProperty("Cards",out _) || !doc.RootElement.TryGetProperty("Shortcuts",out _))return false;
            var raw=JsonSerializer.Deserialize<DashboardLayout>(json);
            if(raw==null || raw.Cards==null || raw.Shortcuts==null || raw.Sizes==null || raw.Content==null)return false;
            var d=raw.Clean();
            if(!raw.Cards.SequenceEqual(d.Cards) || !raw.Shortcuts.SequenceEqual(d.Shortcuts) ||
                raw.Sizes.Count!=d.Sizes.Count || raw.Content.Count!=d.Content.Count)return false;
            config.Cards=d.Cards;config.Shortcuts=d.Shortcuts;config.CardSizes=d.Sizes;config.CardContents=d.Content;
            activityLayout=null;save();return true;
        }catch{return false;}
    }
    private void FlushDesk()
    {
        if(!dirtyBook || readOnly || owner==0 || bookPath=="")return;
        try{
            book.Normalize();
            AtomicFile.Write(bookPath,JsonSerializer.SerializeToUtf8Bytes(book,BookFormat));
            dirtyBook=false;
        }catch{message="Could not save local history. Check disk space and permissions.";}
    }
    internal void EndDesk()
    {
        ResetControls();ResetNavigationView();ClearProduction();
        ClearLeveJournal();cancelPaused=false;Workflows?.ClearGroup();waitingStart=null;approvalKey=null;lastFit=0;
        seenGoals.Clear();seenPets.Clear();seenMounts.Clear();observedGoals=observedCollections=false;
        pendingPlan=false;shuffle=0;collectionAt=planAt=place=job=0;jobLevel=0;fishMinutes=-1;weeklyMax=0;
        if(owner!=0 && book.OwnLayout && draft==null)book.Layout=ScopeSnapshot();
        Touch();FlushDesk();
        if(priorLayout!="")RestoreScope(priorLayout);
        owner=0;bookPath=priorLayout="";book=new();current=null;itinerary=new();queued=null;incoming.Clear();
        evidence.Clear();balances.Clear();wallet=[];roster=null;stock=null;allowances=weekly=-1;craftsBaseline=gatherBaseline=-1;
        previousGil=-1;leveTask="";leveStart=sampleAt=refreshAt=planAt=nextAllowance=toastUntil=0;
        readOnly=dirtyBook=fallen=false;message=toast="";latestError=null;free=condition=null;
        previewPoint=null;confirmRestore=false;quotes.Clear();deliveryOwner=0;chosenParts.Clear();previewParts.Clear();itemDetails=null;
        chosenHit=null;searchPhrase=lastSearch=lastKind=leveFilter=dateFrom=dateTo="";hits=[];firstResult=0;pickedLeve=0;otherLeve=0;planName="";pointName="";draft=null;
    }
    internal void ShutdownDesk()
    {
        searchLife.Cancel();
        if(Workflows!=null)Workflows.Dispatched-=ConfirmDispatched;
        while(deskCleanup.TryPop(out var release))try{release();}catch{}
        EndDesk();
    }
    private void SwitchCharacter(ulong id)
    {
        EndDesk();
        if(id==0)return;
        owner=id;bookPath=Path.Combine(Plugin.Pi.GetPluginConfigDirectory(),"Daily",$"{id:X16}.json");
        try{
            if(File.Exists(bookPath)){
                if(new FileInfo(bookPath).Length>8*1024*1024)throw new InvalidDataException();
                book=JsonSerializer.Deserialize<Daybook>(File.ReadAllBytes(bookPath),BookFormat)??throw new InvalidDataException();
                book.Normalize();
            }
        }catch{book=new();readOnly=true;message="Saved history could not be validated. The original is preserved.";}
        if(book.OwnLayout){priorLayout=ScopeSnapshot();RestoreScope(book.Layout);}
        book.Travel??=NavigationPolicy.Copy(config.Navigation);
        sharedPreferences=JsonSerializer.Serialize(book.Travel);
        writeAt=Clock+30;
    }
    private void Notify(FeedKind kind,string source,string text)
    {
        if(privateMode && kind==FeedKind.Partner)return;
        if(book.Note(new(Clock,kind,source,text))){toast=source+" · "+text;toastUntil=Clock+8;}
        Touch();
    }
    internal void FinishedDuty(bool pvp)
    {
        if(current==null || !Plugin.Player.IsLoaded || owner!=Plugin.Player.ContentId)return;
        current.Duties++;if(pvp)current.PvP++;Touch();
    }
    private void Signal(SentinelSignal s)
    {
        if(current==null)return;
        if(s.Kind==SignalKind.WindowMinutes)return; // Reading changes every minute. Notify once at the threshold.
        if(s.Kind==SignalKind.LeveCompleted && s.Source==SignalSource.Leves)
        {
            current.Leves++;
            RecordLeveReceipt();
        }
        if(s.Kind==SignalKind.ActivityCompleted)current.Workflows++;
        if(s.Kind is SignalKind.ConfirmedS or SignalKind.ConfirmedA)current.Hunts++;
        if(s.Kind==SignalKind.FishCaught)current.Gathers++;
        if(s.Source==SignalSource.Leves && s.Kind is SignalKind.WorkflowFailed or SignalKind.NavigationFailed or SignalKind.TimedOut or SignalKind.UnexpectedStop)
            RecordLeve(false,s.Kind.ToString());
        if(s.Source==SignalSource.Workshop && s.Kind==SignalKind.Milestone)
            Notify(FeedKind.Success,"Workshop","Order finished");
        else if(Daybook.Classify(s) is {} group)
            Notify(s.Source==SignalSource.Duo?FeedKind.Partner:group,s.Source.ToString(),s.Kind.ToString());
    }
    private void RecordLeve(bool ok,string outcome)
    {
        if(leveTask=="" || leveStart==0)return;
        var elapsed=(int)Math.Clamp(Clock-leveStart,0,86400);
        book.Leves.Insert(0,new(leveTask,Clock,elapsed,ok,outcome));
        if(ok)book.Remember("Leve/"+leveTask,elapsed);
        leveStart=0;Touch();
    }
    internal static bool CanBeginWorkflow() => Plugin.Client.IsLoggedIn && Plugin.Player.IsLoaded && Plugin.Player.ContentId!=0 &&
        !Plugin.Condition[ConditionFlag.BetweenAreas] && !Plugin.Condition[ConditionFlag.BetweenAreas51] &&
        !Plugin.Condition[ConditionFlag.BoundByDuty] && !Plugin.Condition[ConditionFlag.BoundByDuty56] &&
        !Plugin.Condition[ConditionFlag.InCombat] && !Plugin.Client.IsPvPExcludingDen;
    internal void DesktopTick(ReadinessController controller,bool visible)
    {
        try
        {
            var now=Clock;
            if(Plugin.Client.IsLoggedIn && (!Plugin.Player.IsLoaded || Plugin.Player.ContentId==0)){ProductionView=null;stock=null;scheduleLine="";nextProduction=refreshAt=0;return;}
            var id=Plugin.Client.IsLoggedIn?Plugin.Player.ContentId:0;
            if(owner!=id)SwitchCharacter(id);
            if(owner==0 || !deskAttached)return;
            if(current==null || current.Date!=DateOnly.FromDateTime(DateTime.Now))
            {
                current=new(){From=now,Until=now};book.Sessions.Add(current);Touch();
            }
            if(queued is {} work){
                queued=null;
                unsafeSession=Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51] ||
                    Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] ||
                    Plugin.Condition[ConditionFlag.InCombat] || Plugin.Client.IsPvPExcludingDen;
                work();
            }
            while(incoming.TryDequeue(out var s))Signal(s);
            if(now<sampleAt)return;
            sampleAt=now+1;
            bool transit=Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51];
            unsafeSession=transit || Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] ||
                Plugin.Condition[ConditionFlag.InCombat] || Plugin.Client.IsPvPExcludingDen;
            if(transit){ProductionView=null;stock=null;scheduleLine="";nextProduction=refreshAt=0;}
            var elapsed=(int)Math.Clamp(now-current.Until,0,10);
            current.Seconds+=elapsed;current.Until=now;
            var active=SentinelCore.SentinelActivityLease.CurrentOwner;
            var activity=transit?"Loading":Plugin.Client.IsPvPExcludingDen?"PvP":active!=""?active:
                Plugin.Condition[ConditionFlag.Crafting]?"Crafting":Plugin.Condition[ConditionFlag.Gathering]?"Gathering":
                unsafeSession?"Duty / combat":"Other";
            current.Activities[activity]=current.Activities.GetValueOrDefault(activity)+elapsed;
            Touch();
            if(!transit && Plugin.Objects.LocalPlayer is {} self)
            {
                place=Plugin.Client.TerritoryType;job=self.ClassJob.RowId;jobLevel=self.Level;
                if(!fallen && self.IsDead)current.Deaths++;
                fallen=self.IsDead;
                SampleNative();ObserveLeveJournal();PollProduction(visible);
                if(pendingPlan && (search!=null || pendingIndex?.IsCompleted==true)){
                    pendingPlan=false;Generate();
                }
                if(now>=refreshAt)
                {
                    refreshAt=now+(visible || itinerary.Accepted ? 5 : 15);
                    try{
                        var info=controller.DashboardReadings();
                        if(info.Free is <=5 && free is null or >5)Notify(FeedKind.Inventory,"Inventory","Five or fewer free slots");
                        if(info.Condition is <=15 && condition is null or >15)Notify(FeedKind.Warning,"Gear","Repairs due");
                        free=info.Free;condition=info.Condition;
                    }catch{free=condition=null;}
                    RefreshEvidence();
                    if(!unsafeSession && book.BeforeUpdate)CaptureUpdates();
                }
                var live=WorkflowPort.Read(Plugin.Pi,"SentinelLeves");
                string task=live is {Active:true} && live.Task!="Levequests"?live.Task:"";
                if(leveTask!=task){leveTask=task;leveStart=task==""?0:now;}
                else if(leveStart==0 && task!="" && live?.Phase=="Running")leveStart=now;
                if(itinerary.Accepted && !unsafeSession && now>=lastFit && itinerary.Refit(book.Minutes,now,false))
                    message="Plan shortened to fit the remaining time. Review before approval.";
                if(now>=lastFit)lastFit=now+30;
            }
            if(now>=writeAt)
            {
                if(book.OwnLayout && draft==null)book.Layout=ScopeSnapshot();
                writeAt=now+60;FlushDesk();
            }
        }
        catch(Exception e)
        {
            if(latestError!=e.GetType().Name)message="Planner waiting for a valid reading · "+e.GetType().Name;
            latestError=e.GetType().Name;
        }
    }
    private unsafe void SampleNative()
    {
        if(current==null)return;
        var q=Native.QuestManager.Instance();
        allowances=q==null?-1:q->NumLeveAllowances;
        if(q!=null)nextAllowance=Native.QuestManager.GetNextLeveAllowancesUnixTimestamp();
        var inv=Native.InventoryManager.Instance();
        if(inv==null){previousGil=-1;weekly=-1;return;}
        long gil=inv->GetGil();
        if(previousGil>=0)
        {
            current.HasGil=true;
            current.Earned+=Math.Max(0,gil-previousGil);current.Spent+=Math.Max(0,previousGil-gil);
        }
        previousGil=gil;
        weekly=(int)inv->GetWeeklyAcquiredTomestoneCount();weeklyMax=(int)Native.InventoryManager.GetLimitedTomestoneWeeklyLimit();
    }
}
