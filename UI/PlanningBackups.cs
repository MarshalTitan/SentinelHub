using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.Ipc;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private readonly HashSet<string> chosenParts=[];
    private readonly Dictionary<string,PreferencePart> previewParts=[];
    private RestorePoint? previewPoint;
    private string pointName="",targetPlugin="All";
    private bool confirmRestore;
    private string Installed(string id)=>snapshot().Plugins.FirstOrDefault(x=>x.Component.Id==id && x.State==Presence.Loaded)?.Version??"";
    private PreferencePart? CapturePart(string id)
    {
        var version=Installed(id);
        if(!Version.TryParse(version,out _))return null;
        if(id!="SentinelHub"){
            var part=PlanningPort.Capture(Plugin.Pi,id,version);
            if(part!=null)return part;
            // A Hub-managed theme override can be backed up independently from private plugin settings.
            if(!Appearance.Overrides.TryGetValue(id,out var spec))return null;
            return new(id,version,JsonSerializer.Serialize(new {ThemeOnly=true,spec.Accent,spec.TextScale,spec.IconScale,spec.ReducedMotion}));
        }
        var values=new Dictionary<string,int>{
            ["HubSchema"]=1,["Budget"]=book.Minutes,["Reserve"]=book.Reserve,["Tooltips"]=book.Tooltips?1:0,
            ["Quiet"]=book.Quiet?1:0,["StartHour"]=book.QuietStart,["EndHour"]=book.QuietEnd,
            ["FollowActivity"]=config.FollowActivity?1:0,["ReduceMotion"]=config.ReducedMotion?1:0,
            ["Opacity"]=(int)Math.Round(config.WindowOpacity*100)
        };
        var items=DashboardItem.Items;
        foreach(var (id2,i) in (config.Cards??[]).Select((x,i)=>(x,i))){
            var idx=Array.FindIndex(items,x=>x.Id==id2);
            if(idx<0)continue;
            values["Card"+i]=idx*100+(int)config.CardSizes.GetValueOrDefault(id2)*10+(int)config.CardContents.GetValueOrDefault(id2);
        }
        foreach(var (id2,i) in (config.Shortcuts??[]).Select((x,i)=>(x,i)))
            values["Shortcut"+i]=Array.FindIndex(items,x=>x.Id==id2);
        return new(id,version,JsonSerializer.Serialize(values));
    }
    private bool RestorePart(PreferencePart p,bool apply)
    {
        if(!p.Valid || draft!=null)return false;
        var version=Installed(p.Plugin);
        if(!p.Compatible(version)){
            // Only a revision update with the same projected schema can proceed.
            // Provider preview must still accept every setting before any write.
            if(!Daybook.CompatiblePatch(p.Version,version) || CapturePart(p.Plugin) is not {Valid:true} current)return false;
            using var oldDoc=JsonDocument.Parse(p.Json);
            using var newDoc=JsonDocument.Parse(current.Json);
            if(oldDoc.RootElement.EnumerateObject().Any(field=>
                !newDoc.RootElement.TryGetProperty(field.Name,out var next) ||
                (field.Value.ValueKind==JsonValueKind.Number)!=(next.ValueKind==JsonValueKind.Number)) ||
                oldDoc.RootElement.EnumerateObject().Count()!=newDoc.RootElement.EnumerateObject().Count())return false;
            p=p with {Version=version};
        }
        try{
            if(p.Plugin!="SentinelHub"){
                using var j=JsonDocument.Parse(p.Json);var root=j.RootElement;
                if(!root.TryGetProperty("ThemeOnly",out var flag))
                    return PlanningPort.Restore(Plugin.Pi,p,Installed(p.Plugin),apply);
                if(!flag.GetBoolean() || root.EnumerateObject().Count()!=5 ||
                    !Appearance.Overrides.TryGetValue(p.Plugin,out var spec))return false;
                var proposed=spec with {Accent=root.GetProperty("Accent").GetUInt32(),TextScale=root.GetProperty("TextScale").GetSingle(),
                    IconScale=root.GetProperty("IconScale").GetSingle(),ReducedMotion=root.GetProperty("ReducedMotion").GetBoolean()};
                return proposed.Export()!="" && (!apply || Appearance.Assign(proposed,[p.Plugin]));
            }
            var data=JsonSerializer.Deserialize<Dictionary<string,int>>(p.Json)!;
            bool Flag(string id)=>data[id] switch {0=>false,1=>true,_=>throw new InvalidDataException()};
            if(data["HubSchema"]!=1 || data["Budget"] is <0 or >1440 || data["Reserve"] is <0 or >100 ||
                data["StartHour"] is <0 or >23 || data["EndHour"] is <0 or >23 || data["Opacity"] is <1 or >100)return false;
            bool tips=Flag("Tooltips"),quiet=Flag("Quiet"),follow=Flag("FollowActivity"),reduceMotion=Flag("ReduceMotion");
            var cards=new List<string>();var shortcuts=new List<string>();
            var sizes=new Dictionary<string,CardSize>();var content=new Dictionary<string,CardContent>();
            for(int i=0;data.TryGetValue("Card"+i,out int v);i++){
                if(v<0)return false;
                string key=DashboardItem.Items[v/100].Id;
                var size=(CardSize)(v/10%10);var mode=(CardContent)(v%10);
                if(!DashboardItem.CanPin(key) || cards.Contains(key) || !Enum.IsDefined(size) || !Enum.IsDefined(mode))return false;
                cards.Add(key);if(size!=0)sizes[key]=size;if(mode!=0)content[key]=mode;
            }
            for(int i=0;data.TryGetValue("Shortcut"+i,out int link);i++){
                var key=DashboardItem.Items[link].Id;
                if(!DashboardItem.CanLaunch(key) || shortcuts.Contains(key) || i>=DashboardItem.MaxShortcuts)return false;
                shortcuts.Add(key);
            }
            if(data.Count!=10+cards.Count+shortcuts.Count)return false;
            if(!apply)return true;
            var layout=new DashboardLayout{Cards=[..cards],Shortcuts=[..shortcuts],Sizes=sizes,Content=content};
            if(!RestoreLayout(JsonSerializer.Serialize(layout)))return false;
            book.Minutes=data["Budget"];book.Reserve=data["Reserve"];book.Tooltips=tips;book.Quiet=quiet;
            book.QuietStart=data["StartHour"];book.QuietEnd=data["EndHour"];itinerary.Edit();
            config.ReducedMotion=reduceMotion;config.FollowActivity=follow;config.WindowOpacity=data["Opacity"]/100f;
            save();Touch();return true;
        }catch{return false;}
    }
    private void StorePoint(string title,IEnumerable<PreferencePart> settings)
    {
        var point=new RestorePoint(1,title,Clock,settings.ToArray());
        if(readOnly || !point.Valid){message="No compatible preference data. Original settings retained.";return;}
        book.Points.Insert(0,point);Touch();FlushDesk();
        if(!dirtyBook)message=$"Saved {point.Parts.Length} preference sets.";
    }
    private void CaptureUpdates()
    {
        var health=healthView();
        if(!health.Available || health.CatalogAt==null || readOnly || draft!=null || owner==0)return;
        const string label="Before channel update";
        var changes=health.Checks.Where(c=>c.Loaded && !c.DevelopmentOverride && HubDirectory.Find(c.Id)!=null &&
            Version.TryParse(c.RuntimeVersion,out var a) && Version.TryParse(c.PublicVersion,out var b) && b>a &&
            !book.Points.Any(x=>x.Label==label && x.Parts.Any(p=>p.Plugin==c.Id && p.Version==c.RuntimeVersion)))
            .Select(c=>CapturePart(c.Id)).OfType<PreferencePart>().Where(p=>p.Valid).ToArray();
        if(changes.Length==0)return;
        var keep=book.Points.FirstOrDefault(x=>x.Label==label);
        if(keep!=null)changes=changes.Concat(keep.Parts).DistinctBy(x=>x.Plugin).ToArray();
        StorePoint(label,changes);
    }
    private void Snapshot()
    {
        var parts=HubDirectory.Entries.Where(x=>targetPlugin=="All" || x.Id==targetPlugin).Select(x=>CapturePart(x.Id))
            .OfType<PreferencePart>().Where(x=>x.Valid).ToArray();
        StorePoint(pointName.Trim()==""?DateTime.Now.ToString("g"):pointName.Trim(),parts);
        if(targetPlugin=="All" && parts.Length>0)
            message+=$" {HubDirectory.Entries.Count-parts.Length} unavailable or without a safe projection.";
    }
    private void Preview(RestorePoint point)
    {
        previewPoint=point;chosenParts.Clear();previewParts.Clear();confirmRestore=false;
        foreach(var p in point.Parts)
            if(CapturePart(p.Plugin) is {Valid:true} current && RestorePart(p,false))previewParts[p.Plugin]=current;
    }
    private void ExecuteRestore()
    {
        confirmRestore=false;
        if(previewPoint==null || unsafeSession || readOnly || SentinelCore.SentinelActivityLease.CurrentOwner!="" || Workflows?.Rows.Any(x=>x.Value.Phase is "Running" or "Waiting")==true){
            message="Wait for a safe idle period to restore.";return;}
        var selected=previewPoint.Parts.Where(x=>chosenParts.Contains(x.Plugin)).ToList();
        if(selected.Count==0 || selected.Any(x=>!previewParts.TryGetValue(x.Plugin,out var prior) ||
            prior!=CapturePart(x.Plugin) || !RestorePart(x,false))){
            message="Settings or availability changed. Preview again.";return;
        }
        if(book.AutoSnapshot){
            StorePoint("Before restore",selected.Select(x=>previewParts[x.Plugin]));
            if(dirtyBook)return;
        }
        var issues=selected.Where(x=>!RestorePart(x,true)).Select(x=>x.Plugin).ToArray();
        message=$"Restored {selected.Count-issues.Length} of {selected.Count}."+(issues.Length>0?" Check "+string.Join(", ",issues):"");
        previewPoint=null;previewParts.Clear();chosenParts.Clear();
    }
    private void DrawBackups()
    {
        if(ImGui.Button("Navigation backups"))Navigate((int)HubPage.Navigation);
        if(ImGui.Button("Prism, HUD, tracker and Pinned Goals backups"))OpenControls(LookPage.Backups);
        ImGui.TextWrapped("Character restore points include settings explicitly provided by each plugin. Private data, credentials, gameplay approvals and histories stay out. A theme-only entry contains accent, text size, icon size and motion for an existing override.");
        if(ImGui.BeginCombo("Scope",targetPlugin)){
            if(ImGui.Selectable("All compatible plugins"))targetPlugin="All";
            foreach(var e in HubDirectory.Entries)if(ImGui.Selectable(e.Name))targetPlugin=e.Id;
            ImGui.EndCombo();
        }
        ImGui.InputTextWithHint("##point","Restore point name",ref pointName,48);
        if(ImGui.Button("Create backup"))Later(Snapshot);
        ImGui.SameLine();
        if(ImGui.Button("Import clipboard")){
            var imported=RestorePoint.Import(ImGui.GetClipboardText());
            if(imported==null)message="Incompatible or unsafe preference file.";
            else Later(()=>Preview(imported with{Label="Imported preferences"}));
        }
        if(ImGui.Checkbox("Back up selected preferences before restore",ref book.AutoSnapshot))Touch();
        if(ImGui.Checkbox("Save compatible settings when Health detects updates",ref book.BeforeUpdate))Touch();
        if(book.BeforeUpdate)ImGui.TextWrapped("Check public versions in Health before updating. Only loaded providers can contribute. Restores require matching versions or a compatible revision with the same fields.");
        if(ImGui.SliderInt("Restore points to retain",ref book.Retention,1,20))Touch();
        if(previewPoint is {} point){
            ImGui.Separator();ImGui.TextWrapped("Preview · "+(privateMode?"Private restore point":point.Label));
            foreach(var p in point.Parts){
                if(!previewParts.TryGetValue(p.Plugin,out var prior)){ImGui.TextWrapped(p.Plugin+" · incompatible version, unavailable or rejected");continue;}
                bool selected=chosenParts.Contains(p.Plugin);
                if(ImGui.Checkbox(p.Plugin+" "+p.Version+(p.Version!=prior.Version?" → "+prior.Version:""),ref selected)){
                    confirmRestore=false;if(selected)chosenParts.Add(p.Plugin);else chosenParts.Remove(p.Plugin);}
                if(ImGui.TreeNode("Compare##"+p.Plugin)){
                    ImGui.TextWrapped("Current · "+prior.Json);ImGui.TextWrapped("Proposed · "+p.Json);ImGui.TreePop();}
            }
            if(chosenParts.Count>0 && ImGui.Button(confirmRestore?"Confirm selected restore":"Restore selected")){
                if(confirmRestore)Later(ExecuteRestore);else confirmRestore=true;}
            if(ImGui.Button("Cancel preview"))previewPoint=null;
        }
        for(int i=0;i<book.Points.Count;i++){
            var p=book.Points[i];
            ImGui.PushID(i);ImGui.Separator();ImGui.TextWrapped($"{(privateMode?"Private restore point":p.Label)} · {DateTimeOffset.FromUnixTimeSeconds(p.Created).LocalDateTime:g} · {p.Parts.Length} plugins");
            if(ImGui.SmallButton("Preview"))Later(()=>Preview(p));
            ImGui.SameLine();if(ImGui.SmallButton("Export to clipboard")){ImGui.SetClipboardText(p.Portable());message="Copied portable preferences without the local label.";}
            ImGui.PopID();
        }
    }
}
