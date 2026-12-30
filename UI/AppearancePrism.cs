using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Ecosystem;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    private static readonly string[] RecognitionModes=["Conservative","Balanced","Manual approval"];
    private static readonly string[] ReportKinds=["review","all","missing","new","conflicts","changes","performance","auto","contrast"];
    private static readonly string[] ReportTitles=["Review queue","All definitions","Outstanding elements","New windows","Compatibility conflicts","Game update changes","Performance","Automatic matches","Text contrast risks"];

    private void DrawPrismOptions(LookState state)
    {
        if(!state.Ready){Unavailable(LookOwner.Prism);return;}
        var o=state["Options"];
        if(ImGui.CollapsingHeader("Text contrast"))
        {
            if(!DrawAppearanceOwner(DrawContrastSettings,"PrismReadability"))
                SafeText("Update Prism for automatic text contrast and stronger lettering.");
        }
        if(ImGui.CollapsingHeader("Login and character appearance"))
        {
            FlagControl(o,"PreLogin","Style the interface before login");
            FlagControl(o,"GlobalBeforeLogin","Use global theme before login");
            FlagControl(o,"CharacterAppearance","Use character appearances");
            FlagControl(o,"RememberLast","Remember last appearance");
            FlagControl(o,"RestoreGlobal","Restore global appearance at logout");
            if(owner!=0 && Prism.State is {} native)
            {
                string linked=state.Text("Linked");
                SafeText(linked.Length==0?"No character preset linked.":Masked?"Character preset linked.":"Character preset · "+linked);
                if(native.Presets.Length!=0 && ImGui.BeginCombo("##linkedPreset","Link a preset to this character"))
                {
                    try
                    {
                        for(int i=0;i<native.Presets.Length;i++)
                        {
                            var preset=native.Presets[i];
                            if(ImGui.Selectable(Masked?"Preset "+(i+1):preset,preset==linked))
                                Controls.Send(LookOwner.Prism,"link:"+preset);
                        }
                    }
                    finally {ImGui.EndCombo();}
                }
                if(linked.Length!=0)ControlButton("Unlink this character","unlink");
            }
        }
        if(ImGui.CollapsingHeader("Colours and visual effects"))
        {
            var f=o["Finish"];
            if(o.Flag("Sync")) SafeText("Theme sync can override the native colours.");
            ColourControl(f,"Tint","Panel tint");
            ColourControl(f,"Accent","Accent");
            SliderControl(f,"Frost","Frost",0,100,finish:true);
            if(o["ReadableText"].Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                SliderControl(f,"Contrast","Contrast",0,100,finish:true);
            SliderControl(f,"Border","Border",0,100,finish:true);
            SliderControl(f,"Reflection","Reflections",0,100,finish:true);
            SliderControl(f,"Shadow","Shadow",0,100,finish:true);
            SliderControl(f,"Rounding","Corner rounding",0,100,finish:true);
            SliderControl(f,"Hover","Hover intensity",0,100,finish:true);
            SliderControl(f,"Saturation","Saturation",0,100,finish:true);
            SliderControl(f,"Speed","Animation speed (%)",25,300,finish:true);
            FlagControl(f,"ReducedMotion","Reduce motion",finish:true);
        }
        if(ImGui.CollapsingHeader("Native controls and icons"))
        {
            FlagControl(o,"PackOnly","Use texture pack only");
            if(o.Flag("PackOnly"))SafeText("Live native styling is suspended in pack-only mode.");
            FlagControl(o,"CrystalIcons","Crystal menu and command icons");
            FlagControl(o,"CrystalJobIcons","Crystal class and job icons");
            FlagControl(o,"Buttons","Buttons");
            FlagControl(o,"Panels","Panels");
            FlagControl(o,"Checks","Checkboxes");
            FlagControl(o,"Tabs","Tabs");
            FlagControl(o,"Rails","Scrollbars");
        }
        if(ImGui.CollapsingHeader("Window categories") &&
            state["Groups"].Value is {ValueKind:JsonValueKind.Array} groups)
        {
            var enabled=o.Strings("Groups").ToHashSet(StringComparer.Ordinal);
            foreach(var row in groups.EnumerateArray())
            {
                var group=new LookState(row);
                var id=group.Text("Id");
                if(id.Length==0)continue;
                // Shared components have their own editor. Preserve the original
                // fallback group IDs when changing an unrelated window category.
                if(group.Flag("Hud"))continue;
                var label=group.Text("Name");
                bool on=enabled.Contains(id);
                if(ObsidianStyle.Checkbox(label+"##category"+id,ref on))
                {
                    if(on)enabled.Add(id);else enabled.Remove(id);
                    Controls.Set(LookOwner.Prism,"Groups",enabled.Order(StringComparer.Ordinal).ToArray());
                }
            }
        }
        if(ImGui.CollapsingHeader("Performance and texture cache"))
        {
            FlagControl(o,"Preload","Preload textures");
            FlagControl(o,"BackgroundEconomy","Reduce work in background clients");
            FlagControl(o,"Combat","Reduce effects in combat");
            FlagControl(o,"Crowded","Reduce effects in busy areas");
            SliderControl(o,"CrowdLimit","Players in object table",10,150);
            SliderControl(o,"Interval","Minimum refresh interval (ms)",100,2000);
            SafeText(state.Text("Performance"));
            SafeText($"Cached entries · {state.Int("Cached")}");
            if(ConfirmLook("Clear cache","clearcache"))Controls.Send(LookOwner.Prism,"clearcache");
        }
        if(ImGui.Button("Review automatic theming"))ChooseControls(LookPage.Automatic);
        if(ImGui.Button("Check UI coverage"))ChooseControls(LookPage.Coverage);
    }

    private void DrawAutomatic(LookState state)
    {
        var o=state["Options"];
        FlagControl(o,"Automatic","Enable automatic theming");
        int mode=Math.Clamp(o.Int("Mode"),0,RecognitionModes.Length-1);
        ImGui.SetNextItemWidth(-1);
        if(ImGui.Combo("##RecognitionMode",ref mode,RecognitionModes,RecognitionModes.Length))Controls.Set(LookOwner.Prism,"Mode",mode);
        FlagControl(o,"NewWindows","Recognize new windows");
        FlagControl(o,"Controls","Recognize shared controls");
        FlagControl(o,"Textures","Recognize shared textures");
        FlagControl(o,"Variations","Recognize layout variations");
        FlagControl(o,"Partial","Style supported parts of partial matches");
        FlagControl(o,"AfterUpdate","Recheck after a game update");
        FlagControl(o,"Remember","Remember matches");
        FlagControl(o,"Notify","Show notices about changes and conflicts");
        FlagControl(o,"ReportUnsupported","Report unsupported elements locally");
        ControlButton("Disable automatic theming now","emergencyauto");
        ControlButton("Revalidate compatibility","revalidate");
        if(ImGui.CollapsingHeader("Window exclusions and restoration"))
        {
            ImGui.SetNextItemWidth(-1);
            if(ImGui.InputTextWithHint("##addon","Exact addon name from a coverage report",ref addon,49))confirmLook="";
            if(addon.Length>0 && addon.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'))
            {
                ControlButton("Exclude window","exclude:"+addon);
                if(ConfirmLook("Restore and exclude window","restorewindow"))
                    Controls.Send(LookOwner.Prism,"restorewindow:"+addon);
            }
            foreach(var name in state.Strings("Excluded"))
                ControlButton("Include "+name+"##exclude","include:"+name);
        }
        if(ImGui.CollapsingHeader("Recognition rules"))
        {
            var disabled=state.Strings("DisabledRules").ToHashSet(StringComparer.Ordinal);
            foreach(var rule in state.Strings("Rules"))
            {
                bool on=!disabled.Contains(rule);
                if(ObsidianStyle.Checkbox(rule+"##rule",ref on))Controls.Send(LookOwner.Prism,(on?"allow:":"block:")+rule);
            }
        }
        if(ImGui.CollapsingHeader("Review matches"))
        {
            var pending=state.Strings("Pending");
            if(pending.Length==0)SafeText("No matches awaiting approval.");
            foreach(var name in pending)
                if(ConfirmLook("Approve "+name,"approve"+name))Controls.Send(LookOwner.Prism,"approve:"+name);
            foreach(var name in state.Strings("Approved"))
                if(ConfirmLook("Revoke approval for "+name,"revoke"+name))Controls.Send(LookOwner.Prism,"revoke:"+name);
        }
        if(ImGui.Button("Review coverage and reports"))ChooseControls(LookPage.Coverage);
    }

    private void DrawCoverage(LookState state)
    {
        var o=state["Options"];
        int found=state.Int("Observed"), known=state.Int("Known");
        SafeText($"Observed {found} of {known}"+(known>0?$" ({100d*found/known:F1}%)":"")+
            " · Detection alone cannot verify visual quality.");
        SafeText($"{state.Int("AutoWindows")} automatic windows · {state.Int("AutoParts")} matched parts · {state.Int("Partial")} partial");
        SafeText($"{state.Int("Outstanding")} outstanding · {state.Int("Changes")} changes · {state.Int("Conflicts")} conflicts");
        SafeText(state.Text("Performance"));
        FlagControl(o,"Discovery","Enable background discovery");
        SafeText(state.Text("Scan"));
        if(state.Flag("Deep") || state.Int("Total")>0)
            SafeText($"Deep scan · {state.Int("Done")} of {state.Int("Total")}");
        if(state.Flag("Deep") || state.Flag("Session") || state.Flag("Paused"))
        {
            bool paused=state.Flag("Paused");
            ControlButton(paused?"Resume scan":"Pause scan",paused?"resume":"pause");
            ControlButton("Cancel scan","stopscan");
        }
        else
        {
            ControlButton("Start timed scan","scan");
            ControlButton("Start continuous audit","audit");
            ControlButton("Start Deep UI Scan","deepscan");
        }
        if(ConfirmLook("Clear scan results","clearscan"))Controls.Send(LookOwner.Prism,"clearscan");
        ImGui.Separator();
        int kind=Array.IndexOf(ReportKinds,reportKind);
        ImGui.SetNextItemWidth(-1);
        if(ImGui.Combo("##report",ref kind,ReportTitles,ReportTitles.Length))
        {reportKind=ReportKinds[kind];reportPage=0;Controls.ClearReport();}
        ImGui.SetNextItemWidth(-1);
        if(ImGui.InputTextWithHint("##filter","Filter local view",ref reportFilter,65)){reportPage=0;Controls.ClearReport();}
        if(reportKind=="contrast")
        {
            SafeText("Deep UI Scan checks game layouts without opening each window. Results are potential problems. Run the scan again after a theme or game change.");
            if(!state.Flag("Deep") && !state.Flag("Paused"))ControlButton("Scan layouts for contrast","deepscan");
        }
        string request="report:"+reportKind+(reportFilter.Length==0?"":":"+reportFilter.Replace(':',' '));
        ControlButton("Generate report",request);
        ControlButton("Export full report to Prism folder","export:"+reportKind);
        if(Controls.ReportRequest!=request || Controls.Report.Length==0)return;
        if(ImGui.Button("Copy report to clipboard"))
        {
            try {ImGui.SetClipboardText(Controls.Report);}
            catch {Notice="Clipboard unavailable. Use report export in Prism.";}
        }
        const int chunk=3600;
        int last=(Controls.Report.Length-1)/chunk;
        reportPage=Math.Clamp(reportPage,0,last);
        if(last!=0)
        {
            if(reportPage>0 && ImGui.SmallButton("Previous page"))reportPage--;
            ImGui.TextUnformatted($"Page {reportPage+1} of {last+1}");
            if(reportPage<last && ImGui.SmallButton("Next page"))reportPage++;
        }
        int start=chunk*reportPage;
        SafeText(Controls.Report.Substring(start,Math.Min(chunk,Controls.Report.Length-start)));
    }
}
