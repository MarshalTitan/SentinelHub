using Dalamud.Bindings.ImGui;
using SentinelCore;
using SentinelCore.Ipc;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using static SentinelCore.UI.Obsidian;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    internal int PvPDeaths, PvPCompleted;
    internal string PvPActivity = "Outside PvP";
    internal WorkflowBoard? Workflows { get; set; }
    private DashboardDraft? activityLayout;
    private string? expandedError;
    private bool cancelPaused;

    // A temporary activity selection must never overwrite the user's default or any saved card.
    internal void UpdateActivityLayout()
    {
        if (!config.FollowActivity || draft!=null || Workflows==null) { activityLayout=null; return; }
        string? owner=SentinelActivityLease.CurrentOwner;
        if (owner=="") owner=Workflows.Rows.FirstOrDefault(p=>p.Value.Phase=="Running").Key;
        var name=Plugin.Client.IsPvPExcludingDen ? "PvP" : owner switch
        {
            "SentinelWorkshop" => "Crafting", "SRankSentinel" or "SentinelTrain" => "Hunting",
            "SentinelLeves" => "Daily Tasks", "SentinelScheduler" => "Fishing",
            "SentinelAzure" => "Achievement Hunting", _=>null
        };
        if (name==null || name==config.ActiveLayout) { activityLayout=null; return; }
        if (activityLayout?.Name==name) return;
        activityLayout=new(config);
        activityLayout.Switch(name);
    }

    private static string TimeValue(int seconds) => TimeSpan.FromSeconds(seconds).ToString("g");
    private void DrawWorkflows()
    {
        NavigationShortcut(false);
        if(ImGui.CollapsingHeader("Leves and Workshop"))
        {
            if(ImGui.SmallButton("Manage queue"))OpenProduction("leve-queue");
            if(CompactAction("Orders"))OpenProduction("leve-production");
            ImGui.PushID("liveProduction");
            try { ProductionDetails(); } finally { ImGui.PopID(); }
        }
        var board=Workflows;
        if (board==null) { ImGui.TextDisabled("No workflow providers connected."); return; }
        var owner=SentinelActivityLease.CurrentOwner;
        ImGui.TextColored(Color(Mint),owner.Length==0 ? "No exclusive activity" : "In control · "+owner);
        if(ImGui.Button("Pause applicable workflows"))board.PauseAll();
        if(board.PausedAny && ImGui.Button("Resume workflows paused here"))board.ResumeAll();
        ImGui.TextWrapped("Only queues paused as a group are resumed together. Providers recheck readiness and ownership.");
        foreach(var conflict in board.Rows.Where(p=>p.Value.Phase=="Waiting" && owner!="" && p.Key!=owner))
            ImGui.TextWrapped($"{conflict.Key} waiting · {owner} currently owns the activity. {conflict.Value.Dependency}");
        if(ImGui.CollapsingHeader("All active errors"))
        {
            if(!board.Rows.Any(p=>p.Value.Error.Length>0))ImGui.TextDisabled("No reported workflow errors.");
            foreach(var f in board.Rows.Where(p=>p.Value.Error.Length>0))ImGui.TextWrapped(f.Key+" · "+f.Value.Error);
        }
        if(ImGui.CollapsingHeader("Recording and sharing"))
        {
            if(Availability(CompanionCards.Rewind)==Presence.Loaded){
                ImGui.TextWrapped(Companions?.Request(CompanionCards.Rewind).Line??"Checking Rewind");
                foreach(var cmd in new[]{"Pause","Resume","Capture"}){
                    if(ImGui.SmallButton(cmd+" recording"))Later(()=>Recording(cmd));
                }
            }else ImGui.TextDisabled("Enable Rewind for recording controls.");
            if(Availability("SentinelDuo")==Presence.Loaded){
                ImGui.TextWrapped(Masked?"Partner details hidden":Companions?.Request("SentinelDuo").Line??"Checking Duo");
                if(ImGui.SmallButton("Manage sharing"))OpenDashboardItem(DashboardItem.Get("SentinelDuo"));
            }
        }
        if(ImGui.Button("Report Issue"))Later(()=>Report(""));
        ImGui.Checkbox("Also cancel paused queues",ref cancelPaused);
        ImGui.PushStyleColor(ImGuiCol.Text,Color(Danger));
        try
        {
            if (ImGui.Button("Stop All Sentinel Automations",new System.Numerics.Vector2(-1,0))) {board.StopAll(cancelPaused);cancelPaused=false;}
        }
        finally { ImGui.PopStyleColor(); }
        ImGui.TextWrapped("Stops running Sentinel workflows that support cancellation. Paused queues stay saved unless selected above. Actions already sent to the game may finish.");
        if (board.Feedback.Length>0) ImGui.TextWrapped(board.Feedback);
        if (board.ActiveCount==0) ImGui.TextDisabled("No active workflows reported.");
        foreach (var row in board.Rows.OrderByDescending(x=>x.Value.Active).ThenBy(x=>x.Key))
        {
            var id=row.Key;
            var state=row.Value;
            ImGui.PushID(id);
            try
            {
                ImGui.Separator();
                ImGui.TextColored(Color(state.Error.Length>0?Danger:state.Active?Mint:Muted),
                    (Catalog.Find(id)?.Name??id)+"  ·  "+state.Phase);
                ImGui.TextWrapped(state.Task);
                if (state.Step.Length!=0) ImGui.TextWrapped(state.Step);
                if (state.Total>0) ImGui.ProgressBar(Math.Clamp((float)state.Done/state.Total,0,1),
                    new System.Numerics.Vector2(-1,0),$"{state.Done:N0} / {state.Total:N0}");
                if (state.Active)
                {
                    ImGui.TextWrapped($"Elapsed {TimeValue(state.ElapsedSeconds)}   ·   "+
                        (state.RemainingSeconds>=0?"Estimated remaining "+TimeValue(state.RemainingSeconds):"Estimate unavailable"));
                    if (state.Dependency.Length>0) ImGui.TextWrapped("Waiting on · "+state.Dependency);
                }
                if (ImGui.SmallButton("Open plugin")) OpenDashboardItem(DashboardItem.Get(id));
                void Command(string command)
                {
                    if (!state.Allows(command,id,owner)) return;
                    if (ImGui.GetContentRegionAvail().X>320) ImGui.SameLine();
                    if (ImGui.SmallButton(command)) board.Queue(id,command);
                }
                if(ImGui.SmallButton("Report Issue"))Later(()=>Report(id));
                if(state.Active && !state.CanPause && !state.CanStop && !state.CanResume)ImGui.TextWrapped("Status only. Check the owning plugin for permissions and safe interruption points.");
                if(owner!="" && owner!=id && (state.CanStart || state.CanResume))ImGui.TextWrapped("Cannot start while "+owner+" has control.");
                Command("Start"); Command("Pause"); Command("Resume"); Command("Stop");
                if (state.Error.Length>0)
                {
                    if (ImGui.SmallButton("View error")) expandedError=expandedError==id?null:id;
                    if (expandedError==id) ImGui.TextWrapped(state.Error);
                }
                if (state.Active && Availability(CompanionCards.Rewind)==Presence.Loaded)
                {
                    if (state.Error.Length>0 && ImGui.GetContentRegionAvail().X>320) ImGui.SameLine();
                    if (ImGui.SmallButton("View in Rewind")) board.Queue(id,"Rewind");
                }
            }
            finally { ImGui.PopID(); }
        }
        foreach (var row in snapshot().Plugins)
            if (row.State==Presence.Loaded && WorkflowBoard.IsAutomation(row.Component.Id) && !board.Rows.ContainsKey(row.Component.Id))
                ImGui.TextWrapped(row.Component.Name+" · No control channel. Check the plugin directly.");
    }
}
