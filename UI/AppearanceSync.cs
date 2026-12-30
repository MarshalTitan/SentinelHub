using Dalamud.Bindings.ImGui;
using SentinelCore.UI;

namespace SentinelHub.UI;

internal sealed partial class ThemeManagerPanel
{
    private const LookField CompactSet=LookField.Text|LookField.Navigation|LookField.Background;
    private static readonly (LookField Field,string Label)[] Parts=
    [
        (LookField.Text,"Text size"),(LookField.Navigation,"Compact navigation"),(LookField.Background,"Background opacity"),
        (LookField.Theme,"Theme and palette"),(LookField.Headers,"Header size"),(LookField.Icons,"Icon size"),
        (LookField.Interface,"Interface scale"),(LookField.Sidebar,"Sidebar width"),(LookField.Spacing,"Spacing"),
        (LookField.Window,"Window opacity"),(LookField.Cards,"Card opacity"),(LookField.Accents,"Accents"),
        (LookField.Glass,"Glass and surfaces"),(LookField.Motion,"Motion")
    ];
    private LookField fields=CompactSet;
    private bool continuous=Appearance.Continuous;
    private readonly Dictionary<string,string> delivery=new();
    private long poll;
    internal void OpenSync()
    {
        section=5;
        pending=Confirm.None;
        continuous=Appearance.Continuous;
        fields=Appearance.Shared?.Fields??CompactSet;
        poll=0;
    }
    private static string OverridesChanged(LookField mask,bool full)
    {
        var affected=Appearance.Individual.Where(x=>(x.Value.Fields&mask)!=0).Select(x=>x.Key);
        if(full)affected=affected.Concat(Appearance.Overrides.Keys);
        var list=string.Join(", ",affected.Distinct());
        return list==""?"No individual settings will be cleared.":"Replaces matching overrides in "+list+".";
    }
    private static float Percent(string label,float input,int min,int max)
    {
        ImGui.PushID(label);
        int value=(int)MathF.Round(100*input);
        ImGui.TextUnformatted(label);
        ImGui.SetNextItemWidth(-1);
        ImGui.SliderInt("##percent",ref value,min,max,"%d%%",ImGuiSliderFlags.AlwaysClamp);
        ImGui.PopID();
        return Math.Clamp(value,min,max)/100f;
    }
    private void SyncEditor()
    {
        ImGui.TextWrapped("Choose what to synchronize. Theme, motion, colours and glass use the preview settings. Native FFXIV windows stay under Prism control.");
        ImGui.TextWrapped("Embedded controls follow the window showing them. To change how HUD settings look inside Prism, apply your theme to Prism.");
        if(FullButton("Preview 85% / compact / 80%"))
        {
            fields=CompactSet;
            sample=sample with { TextScale=.85f,CompactNavigation=true,BackgroundOpacity=.8f,AbsoluteText=true };
        }
        foreach(var (part,label) in Parts)
        {
            bool use=(fields&part)!=0;
            if(ObsidianStyle.Checkbox(label+"##share",ref use))
                fields=use?fields|part:fields&~part;
            if(!use)continue;
            switch(part)
            {
                case LookField.Text:sample.TextScale=Percent("Body text",sample.TextScale,80,130);break;
                case LookField.Navigation:sample.CompactNavigation=Toggle("Icons only",sample.CompactNavigation??false);break;
                case LookField.Background:sample.BackgroundOpacity=Percent("Background",sample.BackgroundOpacity??1,20,100);break;
                case LookField.Headers:sample.HeaderScale=Percent("Headings",sample.HeaderScale,80,130);break;
                case LookField.Icons:sample.IconScale=Percent("Icons",sample.IconScale,80,130);break;
                case LookField.Interface:sample.InterfaceScale=Percent("Scale",sample.InterfaceScale,80,130);break;
                case LookField.Sidebar:sample.SidebarScale=Percent("Sidebar",sample.SidebarScale,80,130);break;
                case LookField.Spacing:sample.Compact=Toggle("Compact spacing",sample.Compact);sample.Spacing=Percent("Card gap",sample.Spacing,80,130);break;
                case LookField.Window:sample.WindowOpacity=Percent("Window",sample.WindowOpacity,35,100);break;
                case LookField.Cards:sample.CardOpacity=Percent("Cards",sample.CardOpacity,35,100);break;
            }
        }
        ImGui.Separator();
        continuous=Toggle("Continuous sync",continuous);
        ImGui.TextWrapped(continuous?"Keep shared values through profile changes and apply them on load.":"The next profile restore can replace these settings.");
        if(Appearance.Shared is {} shared)ImGui.TextWrapped("Currently shared · "+shared.Fields);
        ImGui.TextWrapped(OverridesChanged(fields,false));
        ImGui.BeginDisabled(fields==0);
        if(FullButton("Apply fields to all"))
            SendFields(null);
        ImGui.BeginDisabled(targets.Count==0);
        if(FullButton($"Apply to selected ({targets.Count})"))SendFields(targets.ToArray());
        if(FullButton("Restore to global"))
        {
            message=Appearance.Restore(targets)?"Returned to global settings.":"Unable to restore.";
            poll=0;
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        if(FullButton("Reset synchronized fields"))pending=Confirm.ClearSync;
        if(pending==Confirm.ClearSync && ConfirmAction("Remove shared fields and individual field overrides? Existing themes will remain."))
        {
            message=Appearance.ClearSync()?"Synchronization reset.":"Unable to reset.";
            baseline=null;
            poll=0;
        }
        ImGui.Separator();
        ImGui.TextWrapped("Delivery and individual overrides");
        if(Environment.TickCount64>=poll)
        {
            poll=Environment.TickCount64+2000;
            foreach(var id in Appearance.Plugins)delivery[id]=Appearance.Delivery(id);
        }
        foreach(var id in Appearance.Plugins)
        {
            ImGui.PushID(id);
            bool chosen=targets.Contains(id);
            if(ObsidianStyle.Checkbox(id,ref chosen))
            {
                if(chosen)targets.Add(id);else targets.Remove(id);
                selectionSummary=null;
            }
            string detail=Appearance.Individual.TryGetValue(id,out var local)?" · "+local.Fields:"";
            if(Appearance.Overrides.TryGetValue(id,out var theme))detail+=" · "+theme.Name;
            ImGui.TextWrapped(delivery.GetValueOrDefault(id,"Waiting")+detail);
            ImGui.PopID();
        }
    }

    private void SendFields(string[]? ids)
    {
        if(!Appearance.Sync(sample,fields,continuous,ids))
        {
            message="Could not save. Review the selected values.";
            return;
        }
        poll=0;
        baseline=Appearance.Global??Appearance.Current;
        message=ids==null?"Shared fields saved. See delivery below.":$"Overrides saved for {ids.Length} plugins.";
    }
}
