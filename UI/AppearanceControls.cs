using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using SentinelHub.Profiles;

namespace SentinelHub.UI;

internal enum LookPage { Themes, Native, Automatic, Coverage, Tracker, Backups, Synchronize, HudElements, ClassSwap }

public sealed partial class MainWindow
{
    internal AppearanceBridge Controls {get;}=new();
    internal Func<bool>? DrawSwapSettings {get;set;}
    internal Func<bool>? DrawContrastSettings {get;set;}
    private LookPage lookPage;
    private static readonly string[] LookTitles=["Sentinel Plugin Appearance","Native FFXIV Appearance","Automatic Theming","UI Coverage","Achievement tracker","Profiles and backups","Synchronize settings","HUD elements","Class Swap"];
    private static readonly (string Key,string Title,LookPage Page)[] ControlRoutes=
    [
        ("sync-look","Synchronize appearance · text size, compact navigation and background opacity",LookPage.Synchronize),
        ("prism","Prism · Native FFXIV Appearance, login and character settings",LookPage.Native),
        ("automatic","Automatic Theming · recognition, exclusions and compatibility",LookPage.Automatic),
        ("coverage","UI Coverage · Deep UI Scan, changes and developer reports",LookPage.Coverage),
        ("tracker","Achievement tracker and Pinned Goals · move, edit and lock",LookPage.Tracker),
        ("looks","Prism, HUD and achievement tracker · Profiles and backups",LookPage.Backups),
        ("class-swap","Classy Sentinel · Class Swap background, opacity, icons and hover",LookPage.ClassSwap),
        ("hud-elements","HUD elements · Prism and HUD rendering, conflicts, overrides and presets",LookPage.HudElements)
    ];
    private string? editKey;
    private float slider;
    private Vector3 colorDraft;
    private string confirmLook="", selectedProfile="";
    private int? priorChanges,priorConflicts;
    private int dashboardRequests;
    private string reportKind="review", reportFilter="", addon="";
    private int reportPage;
    private string profileId
    {
        get
        {
            var view=profilesView();
            if(view.Availability!=ProfilesAvailability.Ready || view.Applying)return "";
            return view.Profiles.Any(x=>x.Id==selectedProfile)?selectedProfile:view.SelectedId??"";
        }
    }
    internal bool HudElementsSection=>lookPage==LookPage.HudElements;
    internal bool ProfileControlsVisible=>config.Page==HubPage.Appearance && lookPage==LookPage.Backups;
    internal void ResetControls()
    {
        Controls.Reset(); priorChanges=priorConflicts=null;
        editKey=null; confirmLook=selectedProfile=reportFilter=addon="";
        reportPage=dashboardRequests=0;pinSummaries.Clear();
    }
    internal bool OpenAppearanceCommand(string command)
    {
        var section=command.Trim().ToLowerInvariant() switch
        {
            "swap" or "class-swap"=>LookPage.ClassSwap,
            "contrast"=>LookPage.Native,
            "hud" or "hud-elements"=>LookPage.HudElements,
            "coverage"=>LookPage.Coverage,
            "automatic"=>LookPage.Automatic,
            "tracker"=>LookPage.Tracker,
            "looks"=>LookPage.Backups,
            _=>LookPage.Themes
        };
        if(section==LookPage.Themes)return false;
        OpenControls(section);
        return true;
    }
    internal void OpenControls(LookPage page)
    {
        ChooseControls(page);
        Navigate((int)HubPage.Appearance);
    }
    private void ChooseControls(LookPage page)
    {
        lookPage=page;
        if(page==LookPage.Synchronize)ThemeManager.OpenSync();
        editKey=null; opacityEdit=null;
        confirmLook="";
        Controls.ClearReport();reportPage=0;
    }
    private static int MaskFor(LookPage page)=>page switch
    {
        LookPage.Tracker=>AppearanceBridge.Mask(LookOwner.Tracker)|AppearanceBridge.Mask(LookOwner.Pins),
        LookPage.Backups=>15,
        LookPage.Themes or LookPage.Synchronize or LookPage.HudElements or LookPage.ClassSwap=>0,
        _=>AppearanceBridge.Mask(LookOwner.Prism)
    };
    internal void TickControls(bool expanded,HubSnapshot status,long now)
    {
        int visible=expanded?config.Page switch
        {
            HubPage.Appearance=>MaskFor(lookPage),
            HubPage.Dashboard=>dashboardRequests,
            HubPage.Dependencies=>AppearanceBridge.Mask(LookOwner.Prism),
            _=>0
        }:0;
        // Dashboard content requested during Draw is valid until its next draw.
        if(!expanded || config.Page!=HubPage.Dashboard)dashboardRequests=0;
        if(visible==0){editKey=null;confirmLook="";opacityEdit=null;}
        Controls.Tick(visible,status,now,expanded && ProfileControlsVisible?profileId:"");
        var state=Controls[LookOwner.Prism];
        if(!state.Ready || owner==0 || readOnly)return;
        var changes=state.Int("Changes");var conflicts=state.Int("Conflicts");
        if(state["Options"].Flag("Notify"))
        {
            if(changes>0 && priorChanges!=changes)
                Notify(FeedKind.Info,"Prism",$"{changes} UI definition changes. Review UI Coverage.");
            if(conflicts>0 && priorConflicts!=conflicts)
                Notify(FeedKind.Warning,"Prism",$"{conflicts} compatibility conflicts. Review UI Coverage.");
        }
        priorChanges=changes;priorConflicts=conflicts;
    }
    // Effective decisions are cached by Core. Reading a dashboard card or
    // opening Health must not discover providers or change any settings.
    internal static (string Line,string Detail) HudSummary()
    {
        if(!HudStudio.Connected)return ("HUD appearance unavailable","Open the editor to check status");
        int explicitModes=0,unavailable=0;
        foreach(var id in HudStudio.Ids)
        {
            var decision=HudStudio.For(id);
            if(decision.Mode!=HudMode.Automatic)explicitModes++;
            if(decision.Status.Contains("unavailable",StringComparison.OrdinalIgnoreCase))unavailable++;
        }
        return ($"{HudStudio.Ids.Count-explicitModes} automatic · {explicitModes} manual",
            unavailable==0?"All selected renderers available":$"{unavailable} with unavailable renderers");
    }

    private (string,string) StatusFor(LookPage page)
    {
        if(page==LookPage.Synchronize)return (Appearance.Shared==null?"Local preferences":"Sharing "+Appearance.Shared.Fields,"Manage shared settings");
        if(page==LookPage.HudElements)return HudSummary();
        if(page==LookPage.ClassSwap)return ("Classy Sentinel",Availability("ClassySentinel")==Presence.Loaded ?
            "Edit the Class Swap background and icons" : "Enable Classy Sentinel to edit");
        if(page==LookPage.Backups)return ("Manage saved appearances","Character backups and profiles");
        if(page==LookPage.Tracker)
        {
            var tracker=Controls[LookOwner.Tracker];var pins=Controls[LookOwner.Pins];
            static string Status(LookState s)=>!s.Ready?"unavailable":s.Flag("Enabled")?"shown":"hidden";
            return ("Tracker "+Status(tracker),"Pinned Goals "+Status(pins));
        }
        var prism=Controls[LookOwner.Prism];
        if(!prism.Ready)return ("Prism status unavailable","Check the plugin in Health");
        var options=prism["Options"];
        if(page==LookPage.Native)
            return (options["Finish"].Text("Theme"),prism.Int("Conflicts")+" compatibility conflicts");
        if(page==LookPage.Automatic)
            return (options.Flag("Automatic")?"Recognition enabled":"Recognition off",prism.Int("AutoParts")+" automatic matches");
        return (prism.Flag("Deep")?$"Scanning {prism.Int("Done")}/{prism.Int("Total")}":$"{prism.Int("Observed")} observed",
            $"{prism.Int("Outstanding")} outstanding · {prism.Int("Conflicts")} conflicts");
    }

    private void DrawLookFavourites()
    {
        if(owner==0 || readOnly)return;
        foreach(var route in ControlRoutes)
        {
            var key="appearance."+route.Key;
            var saved=book.Favourites.Contains(key);
            if(lookPage==route.Page)
            {
                if(ImGui.SmallButton((saved?"Remove from favourites":"Add to favourites")+"##"+key))
                {
                    if(!book.Favourites.Remove(key))book.Favourites.Add(key);
                    Touch();
                }
            }
            else if(saved && ImGui.SmallButton("★ "+LookTitles[(int)route.Page]+"##"+key))
                ChooseControls(route.Page);
        }
    }
    private bool SelectControls()
    {
        ImGui.SetNextItemWidth(-1);
        int index=(int)lookPage;
        if(ImGui.Combo("##AppearancePage",ref index,LookTitles,LookTitles.Length))ChooseControls((LookPage)index);
        DrawLookFavourites();
        ImGui.Separator();
        if(lookPage is LookPage.Native or LookPage.Coverage or LookPage.Backups)
        {
            if(ImGui.SmallButton("HUD elements and presets"))ChooseControls(LookPage.HudElements);
        }
        if(lookPage==LookPage.ClassSwap)
        {
            SafeText("Class Swap · Classy Sentinel");
            if(!DrawAppearanceOwner(DrawSwapSettings,"ClassSwapOwner"))
                SafeText("Install or enable the updated Classy Sentinel to edit its swap window. Your saved settings stay intact.");
            return true;
        }
        if(HudElementsSection)
        {
            if(ImGui.SmallButton("Profiles and backups"))ChooseControls(LookPage.Backups);
            if(ImGui.SmallButton("Native FFXIV appearance"))ChooseControls(LookPage.Native);
            if(HudElementsSection)
            {
                using var host=EmbeddedTheme.Publish(config.Theme, EmbeddedReducedMotion);
                HudStudio.Draw();
            }
            return true;
        }
        if(lookPage==LookPage.Synchronize){ThemeManager.Draw(config.Theme);return true;}
        if(lookPage==LookPage.Themes)return false;
        if(lookPage==LookPage.Tracker && ImGui.SmallButton("Achievement sync")) OpenProduction("counter-sync");
        if(lookPage is LookPage.Coverage or LookPage.Native or LookPage.Automatic)
        {
            if(ImGui.SmallButton("All Prism controls"))OpenProduction("prism-controls");
            if(ImGui.SmallButton("Prism diagnostics"))OpenProduction("prism-diagnostics");
        }
        if(Controls.Message!="")SafeText(Controls.Message);
        if(lookPage==LookPage.Tracker){DrawTracker();return true;}
        if(lookPage==LookPage.Backups){DrawLookBackups();return true;}
        var state=Controls[LookOwner.Prism];
        if(!Masked && state.Ready && state.Text("Message")!="")SafeText(state.Text("Message"));
        if(lookPage==LookPage.Native)return false;
        if(!state.Ready){Unavailable(LookOwner.Prism);return true;}
        if(lookPage==LookPage.Automatic)DrawAutomatic(state);
        else DrawCoverage(state);
        return true;
    }
    // Invoke the owner only when this section is drawn. No cached copy of the
    // settings, configuration messages or polling is needed for embedded UI.
    private bool EmbeddedReducedMotion => config.ReducedMotion || config.Design.ReducedMotion ||
        (modern ? shell.Motion.ReducedMotion : systemReducedMotion());
    private bool DrawAppearanceOwner(Func<bool>? draw,string id)
    {
        if (draw==null) return false;
        using var host=EmbeddedTheme.Publish(config.Theme, EmbeddedReducedMotion);
        ImGui.PushID(id);
        try {return draw();}
        catch {return false;}
        finally {ImGui.PopID();}
    }
    private static void SafeText(string text)
    {
        ImGui.PushTextWrapPos(0);
        try { ImGui.TextUnformatted(text); } finally { ImGui.PopTextWrapPos(); }
    }
    private void Unavailable(LookOwner owner)
    {
        string plugin=AppearanceBridge.Endpoints[(int)owner].Plugin;
        var state=Availability(plugin);
        SafeText(plugin+" · "+(state==Presence.Loaded?"Waiting for controls. If unavailable, update this plugin.":StatusPolicy.PresenceText(state)));
    }
    private void FlagControl(LookState source,string key,string label,LookOwner target=LookOwner.Prism,bool finish=false)
    {
        var on=source.Flag(key);
        if(ObsidianStyle.Checkbox(label,ref on))Controls.Set(target,key,on,finish);
    }
    private void SliderControl(LookState source,string key,string label,float min,float max,LookOwner target=LookOwner.Prism,bool finish=false,bool integer=true)
    {
        ImGui.TextUnformatted(label);
        ImGui.SetNextItemWidth(-1);
        float value=editKey==key ? slider:source.Number(key);
        bool changed;
        if(integer)
        {
            int amount=(int)value;
            changed=ImGui.SliderInt("##look"+key,ref amount,(int)min,(int)max);
            value=amount;
        }
        else changed=ImGui.SliderFloat("##look"+key,ref value,min,max,"%.2f");
        if(changed && float.IsFinite(value)){slider=Math.Clamp(value,min,max);editKey=key;}
        if(editKey==key && !ImGui.IsItemActive())
        {
            editKey=null;
            Controls.Set(target,key,integer?(object)(int)slider:slider,finish);
        }
    }
    private void ColourControl(LookState source,string key,string label)
    {
        int value=source.Int(key);
        var colour=editKey==key?colorDraft:new Vector3((value>>16)&255,(value>>8)&255,value&255)/255f;
        if(ImGui.ColorEdit3(label,ref colour,ImGuiColorEditFlags.NoInputs|ImGuiColorEditFlags.NoOptions))
        {colorDraft=colour;editKey=key;}
        if(editKey==key && !ImGui.IsItemActive())
        {
            editKey=null;
            static int Byte(float value)=>(int)Math.Clamp(MathF.Round(value*255),0,255);
            Controls.Set(LookOwner.Prism,key,Byte(colour.X)<<16|Byte(colour.Y)<<8|Byte(colour.Z),true);
        }
    }
    private bool ConfirmLook(string label,string key)
    {
        if(ImGui.Button(label+"##"+key))confirmLook=key;
        if(confirmLook!=key)return false;
        if(ImGui.SmallButton("Confirm##"+key)){confirmLook="";return true;}
        ImGui.SameLine();
        if(ImGui.SmallButton("Cancel##"+key))confirmLook="";
        return false;
    }
    private void ControlButton(string title,string command,LookOwner target=LookOwner.Prism)
    {
        if(ImGui.Button(title))Controls.Send(target,command);
    }
}
