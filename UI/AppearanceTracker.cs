using Dalamud.Bindings.ImGui;
using SentinelHub.Ecosystem;
using SentinelHub.Profiles;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private void DrawTracker()
    {
        const LookOwner tracker=LookOwner.Tracker, pins=LookOwner.Pins;
        var small=Controls[tracker];
        var large=Controls[pins];
        ImGui.TextUnformatted("Compact tracker · Sentinel HUD");
        if(!small.Ready)Unavailable(tracker);
        else
        {
            FlagControl(small,"Enabled","Show achievement tracker",tracker);
            if(small.Flag("CharacterAvailable")) FlagControl(small,"PerCharacter","Save separate settings for each character",tracker);
            var editing=small.Flag("Editing");
            var preview=small.Flag("Preview");
            SafeText(editing?"Drag anywhere on the tracker. Lock when finished.":"Position locked. Clicks pass through the tracker.");
            ControlButton(editing?"Lock position":"Unlock and edit position",editing?"lock":"edit",tracker);
            ControlButton("Reset position","reset",tracker);
            ControlButton(preview?"Stop preview":"Preview with sample goals",preview?"stoppreview":"preview",tracker);
            if(editing && ImGui.CollapsingHeader("Fine-tune position"))
            {
                SliderControl(small,"X","Horizontal",0,1,tracker,integer:false);
                SliderControl(small,"Y","Vertical",0,1,tracker,integer:false);
            }
            if(ImGui.CollapsingHeader("Tracker appearance",ImGuiTreeNodeFlags.DefaultOpen))
            {
                SliderControl(small,"Scale","Tracker scale",.5f,2,tracker,integer:false);
                SliderControl(small,"TextSize","Text size",.7f,1.8f,tracker,integer:false);
                SliderControl(small,"Opacity","Background opacity",0,1,tracker,integer:false);
                FlagControl(small,"Background","Background",tracker);
                FlagControl(small,"Border","Border",tracker);
                SliderControl(small,"Maximum","Maximum goals",1,10,tracker);
                FlagControl(small,"Names","Show names",tracker);
                FlagControl(small,"Progress","Show progress",tracker);
                FlagControl(small,"Daily","Show daily progress",tracker);
                FlagControl(small,"Bars","Show progress bars",tracker);
                FlagControl(small,"Compact","Compact display (off for expanded)",tracker);
            }
        }

        ImGui.Separator();
        ImGui.TextUnformatted("Pinned Goals · Sentinel Goals");
        if(!large.Ready)Unavailable(pins);
        else
        {
            FlagControl(large,"Enabled","Show the larger Pinned Goals window",pins);
            if(large.Flag("CharacterAvailable"))
            {
                SafeText("Sharing lets the compact tracker display this character’s pinned progress even when the larger window is hidden.");
                FlagControl(large,"ShareHud","Share pinned progress and achievement names with HUD",pins);
                if(large.Flag("ShareHud"))
                    FlagControl(large,"ShareLabels","Also share custom goal names with HUD",pins);
            }
            else SafeText("Log in to manage sharing for this character.");
        }
        if(ImGui.Button("Profiles and backups"))ChooseControls(LookPage.Backups);
    }

    private void DrawLookBackups()
    {
        SafeText("Save one local copy of each setting group for this character. Restoring can affect shared settings. Native write approval and goal sharing permissions stay unchanged.");
        if(owner==0 || readOnly){SafeText("Log in with writable character preferences to manage backups.");return;}
        var currentOwner=owner;
        foreach(var (source,id,label) in AppearanceBridge.Parts)
        {
            ImGui.PushID(id);
            try
            {
                ImGui.Separator();
                var saved=book.LookBackups.TryGetValue(id,out var json);
                ImGui.TextUnformatted(label+(saved?" · saved":" · no backup"));
                if(Controls[source].Ready)
                {
                    if(saved ? ConfirmLook("Replace backup","save"+id) : ImGui.Button("Save backup"))
                    {
                        Controls.Send(source,"capture",raw=>
                        {
                            if(owner!=currentOwner || readOnly)throw new InvalidOperationException();
                            book.LookBackups[id]=raw;
                            Touch(); FlushDesk();
                            if(dirtyBook)
                            {
                                if(saved)book.LookBackups[id]=json!;
                                else book.LookBackups.Remove(id);
                                throw new IOException();
                            }
                        });
                    }
                    if(saved && !unsafeSession && ConfirmLook("Restore settings","restore"+id) && AppearanceData.Valid(id,json))
                        Controls.Send(source,(source==LookOwner.Prism?"restore:":"set:")+json);
                }
                else Unavailable(source);
                if(saved && ConfirmLook("Remove backup","delete"+id))
                {book.LookBackups.Remove(id);Touch();}
            }
            finally {ImGui.PopID();}
        }
        if(unsafeSession)SafeText("Wait for an idle period to restore settings.");
        ImGui.Separator();
        ImGui.TextUnformatted("Sentinel Profiles");
        var view=profilesView();
        if(view.Availability!=ProfilesAvailability.Ready){Unavailable(LookOwner.Profiles);return;}
        if(view.Applying){SafeText("A profile is being applied.");return;}
        if(view.Profiles.Length==0){SafeText("Create a profile in Sentinel Profiles to link settings.");return;}
        var active=profileId;
        string Caption(int index)=>index<0?"Choose a profile":Masked?"Profile "+(index+1):view.Profiles[index].Name;
        ImGui.SetNextItemWidth(-1);
        if(ImGui.BeginCombo("##targetProfile",Caption(Array.FindIndex(view.Profiles,p=>p.Id==active))))
        {
            try
            {
                for(int i=0;i<view.Profiles.Length;i++)
                {
                    var key=view.Profiles[i].Id;
                    if(ImGui.Selectable(Caption(i)+"##"+key,key==active))
                    {selectedProfile=key;confirmLook="";}
                }
            }
            finally {ImGui.EndCombo();}
        }
        if(active=="" || active!=profileId)return;
        var profile=Controls[LookOwner.Profiles];
        if(profile.Text("Id")!=active){Unavailable(LookOwner.Profiles);return;}
        SafeText("Attach the current settings to this profile for this character. Review changes in Profiles before applying them.");
        foreach(var (source,id,label) in AppearanceBridge.Parts)
            Association(id,label,profile.Flag(source.ToString()),Controls[source].Ready);
        // A missing field identifies earlier versions of Profiles. Do not
        // enqueue a command that those versions cannot process.
        if(profile["Studio"].Value.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)
            Association("studio","HUD elements and rendering",profile.Flag("Studio"),true);
        else SafeText("Update Sentinel Profiles to attach shared HUD appearance.");
        ControlButton("Review in Profiles","review:"+active,LookOwner.Profiles);

        void Association(string id,string label,bool attached,bool available)
        {
            ImGui.TextUnformatted(label+(attached?" · attached":" · not attached"));
            if(available && ConfirmLook(attached?"Replace attached settings":"Attach settings","attach"+active+id))
                Controls.Send(LookOwner.Profiles,"capture:"+active+":"+id);
            if(attached && ConfirmLook("Detach settings","detach"+active+id))
                Controls.Send(LookOwner.Profiles,"remove:"+active+":"+id);
        }
    }
}
