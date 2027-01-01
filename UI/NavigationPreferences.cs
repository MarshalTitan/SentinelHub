using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.Navigation;
using SentinelHub.Ecosystem;
using SentinelHub.Configuration;
using SentinelHub.Profiles;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private MtrPreferences? travelDraft;
    private MovementDisplay? meterDraft;
    private MtrPreferences Applied=>book.Travel??config.Navigation;
    internal MtrPreferences? TreasureTravelPreferences() =>
        owner != 0 && owner == Plugin.Player.ContentId && !readOnly ? Applied : null;
    private string excludedIds="",preferenceResult="";
    private static readonly string[] TravelToggles=["Inherit","Allow","Avoid"];
    private static readonly string[] TravelObjectives=["Provider default","Fastest","Cheapest"];

    private static bool? TravelToggle(string label,bool? value)
    {
        int index=value switch {true=>1,false=>2,_=>0};
        ImGui.SetNextItemWidth(150);
        ImGui.Combo(label,ref index,TravelToggles,TravelToggles.Length);
        return index switch {1=>true,2=>false,_=>null};
    }

    private void LoadTravelDraft(MtrPreferences source)
    {
        travelDraft=NavigationPolicy.Copy(source);
        meterDraft=null;
        excludedIds=string.Join(",",source.ExcludedAetheryteIds);
        preferenceResult="Review the draft under Travel preferences before applying.";
    }

    private void DrawTravelPreferences()
    {
        if(travelDraft==null){LoadTravelDraft(Applied);preferenceResult="";}
        var p=travelDraft!;
        float field=Math.Clamp(ImGui.GetContentRegionAvail().X*0.45f,105,240);
        if(!sharingPreferences)SafeText("Could not share preferences with other plugins. Reload Hub to retry.");
        SafeText("Automatic recovery and the retry limit apply to participating routes. Open Movement Optimization → Routes and recovery for detour and flight controls. Individual workflows retain their flight, landing and spending restrictions.");
        var recovery=p.AutomaticRecovery;
        if(ImGui.Checkbox("Automatic recovery",ref recovery))p.AutomaticRecovery=recovery;
        var attempts=p.MaxRetries;
        ImGui.SetNextItemWidth(field);
        if(ImGui.SliderInt("Maximum retries",ref attempts,0,5))p.MaxRetries=attempts;
        ImGui.Separator();
        int objective=p.PreferFastest?1:p.PreferCheapest?2:0;
        ImGui.SetNextItemWidth(field);
        if(ImGui.Combo("Route preference",ref objective,TravelObjectives,TravelObjectives.Length))
        {
            p.PreferFastest=objective==1;p.PreferCheapest=objective==2;
        }
        int reserve=p.MinimumGilReserve,cap=p.MaximumCost;
        ImGui.SetNextItemWidth(field);
        if(ImGui.InputInt("Minimum gil reserve",ref reserve))p.MinimumGilReserve=Math.Clamp(reserve,0,999999999);
        ImGui.SetNextItemWidth(field);
        if(ImGui.InputInt("Maximum cost",ref cap))p.MaximumCost=Math.Clamp(cap,-1,999999999);
        SafeText("Use -1 to inherit. With any limit, shared travel disallows paid travel because MTR cannot enforce an exact per-route cap.");
        p.UseFlight=TravelToggle("Flight",p.UseFlight);
        p.UseMount=TravelToggle("Mount",p.UseMount);
        p.UseMountRoulette=TravelToggle("Mount Roulette",p.UseMountRoulette);
        if(p.UseMountRoulette==true)p.MountId=null;
        else
        {
            int mount=(int)(p.MountId??0);
            ImGui.SetNextItemWidth(field);
            if(ImGui.InputInt("Mount ID (0 inherits)",ref mount))p.MountId=mount<=0?null:(uint)Math.Min(mount,65535);
        }
        p.UseSprint=TravelToggle("Automatic sprint",p.UseSprint);
        p.LandAndDismount=TravelToggle("Land and dismount",p.LandAndDismount);
        p.UseAetherytes=TravelToggle("Aetherytes",p.UseAetherytes);
        p.UseAethernet=TravelToggle("Aethernet",p.UseAethernet);
        p.UseWarps=TravelToggle("Warps",p.UseWarps);
        p.UseChocoboPorter=TravelToggle("Chocobo porter",p.UseChocoboPorter);
        ImGui.SetNextItemWidth(field);
        ImGui.InputTextWithHint("Excluded aetheryte IDs","Comma-separated IDs",ref excludedIds,512);
        var excluded=NavigationPolicy.Exclusions(excludedIds);
        if(excluded==null)SafeText("Enter up to 64 unique positive IDs from 1 to 65535.");
        else if(ImGui.Button("Apply travel preferences"))
        {
            p.ExcludedAetheryteIds=excluded;
            if(NavigationPolicy.Valid(p))
            {
                if(owner==0 || readOnly){preferenceResult="Sign in with writable character storage first.";return;}
                book.Travel=NavigationPolicy.Copy(p);
                if(meterDraft!=null){book.Meter=meterDraft with {};book.Meter.Normalize();placeMeter=true;}
                PublishMovement();FlushDesk();
                preferenceResult=dirtyBook?"Applied for this session. Could not save.":sharingPreferences?"Saved. Participating clients in this game process will read the new defaults.":"Saved in Hub. Sharing unavailable.";
            }
            else preferenceResult="Review the values. Existing settings are unchanged.";
        }
        if(ImGui.SmallButton("Discard draft")){LoadTravelDraft(Applied);preferenceResult="Draft discarded.";}
        ImGui.SameLine();
        if(ImGui.SmallButton("Preview defaults"))LoadTravelDraft(new());
        SafeText(preferenceResult);
    }

    private void DrawTravelBackups()
    {
        if(owner==0 || readOnly){SafeText("Character storage unavailable.");return;}
        SafeText("Save movement, monitor and travel settings for this character or the selected profile. Load for review and apply under Travel preferences.");
        void Slot(string key,string label)
        {
            ImGui.PushID(key);
            try
            {
                SafeText(label);
                bool exists=book.TravelBackups.TryGetValue(key,out var saved);
                if(ImGui.SmallButton(exists?"Replace backup":"Save backup"))
                {
                    if(!exists && book.TravelBackups.Count>=64){preferenceResult="All 64 backup slots are used.";return;}
                    var oldMeter=book.MeterBackups.GetValueOrDefault(key);
                    book.TravelBackups[key]=NavigationPolicy.Copy(Applied);
                    book.MeterBackups[key]=book.Meter with {};
                    Touch();FlushDesk();
                    if(dirtyBook)
                    {
                        if(oldMeter==null)book.MeterBackups.Remove(key);else book.MeterBackups[key]=oldMeter;
                        if(saved==null)book.TravelBackups.Remove(key);else book.TravelBackups[key]=saved;
                        preferenceResult="Could not save. Previous backup retained.";
                    }
                    else preferenceResult="Navigation backup saved.";
                }
                if(exists)
                {
                    ImGui.SameLine();
                    if(ImGui.SmallButton("Load for review"))
                    {
                        LoadTravelDraft(saved!);
                        if(book.MeterBackups.TryGetValue(key,out var overlay))meterDraft=overlay with {};
                    }
                }
            }
            finally{ImGui.PopID();}
        }
        Slot("local","Character backup");
        var view=profilesView();
        if(view.Availability==ProfilesAvailability.Ready && !view.Applying && view.SelectedId is {Length:>0 and <=128} id &&
            view.Profiles.Any(p=>p.Id==id))
            Slot("profile-"+id,privateMode?"Selected profile":"Sentinel Profiles · "+view.Selected);
        else SafeText("Select a profile in Sentinel Profiles to associate a separate local backup.");
        if(ImGui.SmallButton("Open Sentinel Profiles"))OpenDashboardItem(DashboardItem.Get("SentinelProfiles"));
        if(preferenceResult!="")SafeText(preferenceResult);
    }
}
