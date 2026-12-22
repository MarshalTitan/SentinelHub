using SentinelCore.Ipc;

namespace SentinelHub.Ecosystem;

// Poll only while a consumer is visible. All IPC and commands are dispatched from Update.
// Only known identities and fixed actions can be invoked. Never persist provider text.
internal sealed class WorkflowBoard(Func<string,WorkflowState?> read, Func<string,string,bool> control,
    Func<long,bool> focus, Func<string,bool> companion)
{
    internal readonly Dictionary<string,WorkflowState> Rows = [];
    internal readonly Dictionary<string,long> Incidents = [];
    internal string Feedback { get; private set; } = "";
    internal int ActiveCount { get; private set; }
    internal event Action<string,string,bool>? Dispatched;
    private long next;
    private bool stopAll,includePaused;
    internal bool Pending=>stopAll || batch.Length!=0 || pending!=null;
    private string batch="";
    private readonly Dictionary<string,string> pausedByHub=[];
    internal void PauseAll(){if(!stopAll){batch="Pause";pending=null;}}
    internal void ResumeAll(){if(!stopAll){batch="Resume";pending=null;}}
    internal bool PausedAny=>pausedByHub.Count>0;
    internal void ClearGroup(){pausedByHub.Clear();batch="";pending=null;}
    private (string Id,string Action,WorkflowState? Seen)? pending;
    private static readonly string[] Known = HubDirectory.Entries
        .Select(e=>e.Id).OrderByDescending(id=>id=="SentinelScheduler").ToArray();

    internal void Reset()
    {
        if(pending is {} cancelled)Dispatched?.Invoke(cancelled.Id,cancelled.Action,false);
        Rows.Clear(); Incidents.Clear(); next=0; pending=null; ActiveCount=0; Feedback="";
        // Preserve a pending emergency stop through a zone transition.
    }
    internal void StopAll(bool paused=false) { stopAll=true;includePaused=paused; pending=null; ClearGroup(); }
    internal void Queue(string id,string action)
    {
        if (pending!=null || batch!="" || stopAll || !Known.Contains(id)) return;
        pending=(id,action,Rows.GetValueOrDefault(id));
    }
    internal void Tick(bool visible, HubSnapshot snapshot,long now,long utc)
    {
        bool Loaded(string id) => snapshot.Plugins.Any(x=>x.Component.Id==id && x.State==Presence.Loaded);
        var request=pending;
        pending=null;
        bool stop=stopAll;
        stopAll=false;
        var group=batch;batch="";
        if (!stop && group=="" && request==null && (!visible || now<next)) return;
        next=now+750;
        var stopped=0;
        var failed=new List<string>();
        foreach (var id in Known)
        {
            if (!stop && !Loaded(id)) { Rows.Remove(id); Incidents.Remove(id);pausedByHub.Remove(id); continue; }
            WorkflowState? state;
            try { state=read(id); } catch { state=null; }
            if (state is not { Valid:true })
            {
                Rows.Remove(id);pausedByHub.Remove(id);
                if ((stop || group!="") && Loaded(id) && IsAutomation(id)) failed.Add(id);
                continue;
            }
            if (state.Error.Length>0 && (!Rows.TryGetValue(id,out var old) || old.Error!=state.Error))
                Incidents[id]=utc;
            Rows[id]=state;
            if(state.Phase!="Paused" || pausedByHub.GetValueOrDefault(id)!=state.Task)pausedByHub.Remove(id);
            if(group!="")
            {
                if(!IsAutomation(id) && !state.CanPause && !state.CanResume) continue;
                bool pause=group=="Pause";
                if(pause && state.Phase is not ("Running" or "Waiting"))continue;
                if(!pause && !pausedByHub.ContainsKey(id))continue;
                if(state.Allows(group,id,SentinelCore.SentinelActivityLease.CurrentOwner) && Send(id,group))
                {
                    stopped++;
                    if(pause)
                    {
                        // A provider can switch its caption to "Paused" when relinquishing control.
                        // Bind to the resulting task while the acknowledged pause is synchronous.
                        try{
                            var after=read(id);
                            if(after is {Valid:true,Phase:"Paused"})pausedByHub[id]=after.Task;
                            else if(after is {Valid:true} && after.Task==state.Task)pausedByHub[id]=state.Task;
                        }catch{pausedByHub.Remove(id);}
                    }
                    else pausedByHub.Remove(id);
                }
                else failed.Add(id);
                continue;
            }
            if (!stop || !IsAutomation(id) && !state.CanStop || state.Phase=="Idle" || state.Phase=="Paused" && !includePaused) continue;
            if (state.CanStop && Send(id,"Stop")) stopped++;
            else failed.Add(id);
        }
        if(group!="")
        {
            Feedback=$"{group} accepted by {stopped} workflow(s)."+(failed.Count==0?"":" Busy or blocked · "+string.Join(", ",failed));
            next=0;
        }
        else if (stop)
        {
            Feedback=$"Stop accepted by {stopped} workflow(s)."+(failed.Count>0 ? " Check manually · "+string.Join(", ",failed) : "");
            next=0;
        }
        else if (request is {} r)
        {
            bool accepted=false;
            try
            {
                if (Loaded(r.Id))
                    accepted=r.Action switch
                    {
                        "Rewind" => focus(Incidents.GetValueOrDefault(r.Id,utc)),
                        "Sync" when r.Id=="SentinelGoals" => companion("Sentinel.SentinelGoals.Sync.v1"),
                        "Invite" when r.Id=="SentinelDuo" => companion("Sentinel.SentinelDuo.OpenInvite.v1"),
                        "Start" or "Pause" or "Resume" or "Stop" =>
                            r.Seen!=null && Rows.TryGetValue(r.Id,out var current) &&
                            (r.Action=="Stop" || (current.Phase==r.Seen.Phase && current.Task==r.Seen.Task)) &&
                            current.Allows(r.Action,r.Id,SentinelCore.SentinelActivityLease.CurrentOwner) && Send(r.Id,r.Action),
                        _ => false
                    };
            }
            catch { /* The plugin may have unloaded since the last frame. */ }
            Dispatched?.Invoke(r.Id,r.Action,accepted);
            Feedback=accepted ? $"{r.Id} · {r.Action} accepted" : r.Action=="Rewind" ?
                "No matching local recording. Open Rewind to review available history." :
                $"{r.Id} · {r.Action} unavailable. Check current activity and plugin settings.";
            next=0;
        }
        ActiveCount=Rows.Values.Count(w=>w.Active);
    }
    private bool Send(string id,string action)
    {
        try { return control(id,action); } catch { return false; }
    }
    internal static bool IsAutomation(string id) => id is "SentinelWorkshop" or "SentinelAzure" or "SentinelLeves"
        or "SentinelTrain" or "SRankSentinel" or "SentinelScheduler" or "SentinelExchange" or "PvPSentinel";
}
