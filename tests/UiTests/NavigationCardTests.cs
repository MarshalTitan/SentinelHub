using Dalamud.Bindings.ImGui;
using SentinelCore.Navigation;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.UI;

internal static partial class Program
{
    private static unsafe void NavigationCardTests(ImFontPtr font)
    {
        var current=MtrDependency.Evaluate(true,true,true,new Version(2,0));
        var missing=MtrDependency.Evaluate(true,false,false,null);
        var disabled=MtrDependency.Evaluate(true,true,false,new Version(2,0));
        var outdated=MtrDependency.Evaluate(true,true,true,new Version(1,0));
        var loading=new MtrStatus { Installed=true,Enabled=true,Version="2.0",Status="Loading" };
        var building=loading with { Compatible=true,ApiVersion=1,Building=true,Status="Building navigation mesh" };
        var ready=building with { Building=false,IsReady=true,Status="Ground navigation ready" };
        var connection=typeof(MainWindow).GetField("connection",
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        const string copy="Copy Puni.sh repository", open="Open Settings";
        (MtrDependency State,MtrStatus? Probe,string? Action,string Status)[] changes=
        [
            (missing,null,copy,"Not installed"),
            (disabled,null,open,"Installed but disabled"),
            (outdated,ready,open,"Incompatible version"),
            (current,loading,open,"Loading"),
            (current,building,open,"Building navigation mesh"),
            (current,ready,open,"Ground navigation ready"),
            (current,loading with { Status="IPC unavailable" },open,"Loaded / status unavailable"),
            (default,ready,null,"Status unavailable"),
            (missing,ready,copy,"Not installed")
        ];
        Check(disabled.Guidance.Contains("Enable") && outdated.Guidance.Contains("Update") &&
            current.Guidance.Length==0,"MTR instructions did not reflect installation state");
        int renders=0;
        foreach(var theme in ThemeSpec.BuiltIns)
        foreach(var page in new[]{HubPage.Plugins,HubPage.Dependencies,HubPage.Navigation})
        {
            using var appearance=Appearance.Preview(theme);
            var config=new HubSettings { Theme=Appearance.Resolve(2),Page=page };
            using var win=new MainWindow(config,()=>HubSnapshot.Unknown,new FaultJournal(),()=>{},()=>{},
                (_,_)=>false,()=>{},()=>true,()=>font);
            foreach(var (state,probe,action,status) in changes)
            {
                win.NavigationInstall=state;
                connection.SetValue(win,probe);
                Check(win.NavigationStatus==status && state.ActionLabel==action,
                    $"Incorrect MTR card {theme.Name} {page} {status}");
                foreach(float width in new[]{480f,960f})
                {
                    for(int i=0;i<3;i++)Frame(win,new(width,740),1);
                    var content=Find(MainWindow.WindowId,config.Theme switch
                        { 1=>"##Modern2Page",2=>"##ObsidianContent",_=>null });
                    Check(config.Page==page && ImGui.GetDrawData().TotalVtxCount>0 &&
                        content.ContentSize.X<=content.Size.X+1 && !content.ScrollbarX,
                        $"MTR layout {theme.Name} {page} {width} {status}");
                    renders++;
                }
            }
        }
        Console.WriteLine($"PASS {renders} MappingTheRealm Health, Plugins and Navigation transitions in {ThemeSpec.BuiltIns.Count} themes");
    }
}
