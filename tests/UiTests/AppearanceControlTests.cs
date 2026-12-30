using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.UI;

internal static partial class Program
{
    private static void AppearanceControlTests(ImFontPtr font)
    {
        Check(AppearanceData.Valid("prism","""{"Finish":{"Theme":"Obsidian"},"Groups":[],"ReadableText":true,"StrongText":false}""") &&
        !AppearanceData.Valid("prism","""{"Finish":{"Theme":"Obsidian"},"Groups":[],"ReadableText":123}"""),"Prism contrast backup validation");
        var channels=AppearanceBridge.Endpoints;
        var loaded=StatusPolicy.Build(channels.Select(x=>new InstalledPlugin(x.Plugin,true,"1.0.0.0")),true,_=>Response.Unknown);
        var absent=StatusPolicy.Build([],true,_=>Response.Unknown);
        var service=new AppearanceBridge();
        var profile=Guid.NewGuid().ToString("D");
        var calls=new List<(string Channel,string Command)>();
        string tracker="""{"Enabled":true,"X":0.5,"Y":0.02,"Scale":1,"TextSize":1,"Maximum":3,"PerCharacter":true}""";
        string appearance="""{"Groups":["character"],"Finish":{"Theme":"Liquid Crystal","Speed":100},"Interval":300}""";
        string pins="""{"Enabled":false}""";
        string Mock(string channel,string command)
        {
            calls.Add((channel,command));
            if(channel==channels[0].Channel)
            {
                if(command=="capture")return appearance;
                if(command=="report:contrast")return "Contrast risks";
                if(command=="report:changes")return "Updated controls";
                return "{\"Options\":"+appearance+",\"Observed\":3,\"Known\":6,\"Changes\":1,\"Conflicts\":2}";
            }
            if(channel==channels[1].Channel)return tracker;
            if(channel==channels[2].Channel)return pins;
            if(channel==channels[3].Channel)return JsonSerializer.Serialize(new {Id=profile,Pins=true,Studio=command=="capture:"+profile+":studio"});
            throw new InvalidOperationException();
        }
        service.Exchange=Mock;
        service.Tick(0,loaded,0);
        Check(calls.Count==0,"Hidden controls polled plugins");
        service.Tick(15,loaded,1,profile);
        service.Tick(15,loaded,800,profile);
        Check(calls.Count==4 && service[LookOwner.Prism].Int("Observed")==3 && service[LookOwner.Profiles].Flag("Pins"),"Status polling or profile metadata");
        service.Set(LookOwner.Tracker,"Scale",1.5f);
        Check(!service.Send(LookOwner.Pins,"edit") && calls.Count==4,"Writes must queue once");
        service.Tick(15,loaded,801,profile);
        Check(calls[^1]==(channels[1].Channel,"set:{\"Scale\":1.5}"),"Tracker request modified unrelated data");
        pins="""{"Enabled":true}""";
        service.Tick(15,loaded,2001,profile);
        Check(service[LookOwner.Pins].Flag("Enabled"),"Plugin changes were not reflected");
        service.Set(LookOwner.Prism,"Frost",52,true);
        service.Tick(15,loaded,2002,profile);
        Check(calls[^1].Command=="set:{\"Finish\":{\"Frost\":52}}","Native appearance must use a partial update");
        service.Send(LookOwner.Prism,"report:changes");
        service.Tick(15,loaded,2003,profile);
        Check(service.Report=="Updated controls","Missing report");
        service.Send(LookOwner.Prism,"report:contrast");
        service.Tick(15,loaded,2004,profile);
        Check(service.Report=="Contrast risks" && service.ReportRequest=="report:contrast","Contrast report must replace the previous result");
        service.Send(LookOwner.Profiles,"capture:"+profile+":pins");
        service.Tick(15,loaded,2004,Guid.NewGuid().ToString("D"));
        Check(!service[LookOwner.Profiles].Ready && !calls.Any(x=>x.Command.StartsWith("capture:")),"Stale profile write");
        foreach(var part in AppearanceBridge.Parts)
        {
            var copy="";
            service.Send(part.Owner,"capture",s=>copy=s);
            service.Tick(15,loaded,2100,profile);
            Check(AppearanceData.Valid(part.Id,copy),"Invalid capture "+part.Id);
        }
        service.Send(LookOwner.Prism,"revoke:TestWindow");
        service.Tick(15,loaded,2102,profile);
        Check(calls[^1]==(channels[0].Channel,"revoke:TestWindow"),"Window approval revocation went to the wrong owner");
        service.Send(LookOwner.Tracker,"capture",_=>throw new IOException());
        service.Tick(15,loaded,2103,profile);
        Check(service.Message.Contains("could not be saved") && service[LookOwner.Tracker].Ready,"Local backup error invalidated provider");
        service.Send(LookOwner.Profiles,"capture:"+profile+":studio");
        service.Tick(15,loaded,2104,profile);
        Check(calls[^1]==(channels[3].Channel,"capture:"+profile+":studio") && service[LookOwner.Profiles].Flag("Studio"),
            "Hub must ask Profiles to capture its own shared settings");
        service.Send(LookOwner.Profiles,"remove:"+profile+":studio");
        service.Tick(15,loaded,2105,profile);
        Check(calls[^1]==(channels[3].Channel,"remove:"+profile+":studio") && !service[LookOwner.Profiles].Flag("Studio"),
            "Shared settings did not detach");
        var daybook=new Daybook{LookBackups=new(){{"tracker",tracker},{"pins",pins},{"prism",appearance},{"other",pins}}};
        daybook.Normalize();
        Check(daybook.LookBackups.Count==3 &&
            !AppearanceData.Valid("pins","""{"Enabled":true,"ShareHud":true}""") &&
            !AppearanceData.Valid("pins","""{"Enabled":true,"Enabled":false}""") &&
            !AppearanceData.Valid("tracker","""{"Enabled":true,"X":1.5,"Y":0}""") &&
            !AppearanceData.Valid("prism","""{"Finish":{"Theme":"Obsidian"},"Groups":[],"Enabled":true}"""),"Unsafe backup accepted");
        service.Send(LookOwner.Prism,"scan");
        service.Tick(15,absent,2200);
        service.Tick(15,loaded,2300);
        Check(service.Report=="" && !calls.Any(x=>x.Command=="scan"),"Unloaded action replay");
        int attempts=0;
        service.Exchange=(_,command)=>{if(command=="edit")attempts++;throw new InvalidOperationException();};
        service.Send(LookOwner.Tracker,"edit");
        service.Tick(2,loaded,2301);
        service.Tick(2,loaded,4301);
        Check(attempts==1 && !service[LookOwner.Tracker].Ready,"Ambiguous response replay");
        var settings=new HubSettings{Page=HubPage.Appearance};
        using var win=new MainWindow(settings,()=>loaded,new FaultJournal(),()=>{},()=>{},(_,_)=>false,()=>{},()=>true,()=>font);
        win.Controls.Exchange=Mock;
        foreach(var key in new[]{"prism","automatic","coverage","tracker","looks","hud-elements"})
        {
            Check(DashboardItem.CanPin(key)&&DashboardItem.CanLaunch(key),"Appearance shortcut missing");
            win.OpenDashboardItem(DashboardItem.Get(key));
            Check(win.HudElementsSection==(key=="hud-elements"),"Wrong HUD navigation target");
            foreach(var snapshot in new[]{loaded,absent})
            {
                win.TickControls(true,snapshot,5000);
                int before=calls.Count;
                Frame(win,new(520,740),1);
                Frame(win,new(980,780),1.5f);
                Check(calls.Count==before && settings.Page==HubPage.Appearance && ImGui.GetDrawData().TotalVtxCount>0,
                    "Appearance control rendering called IPC");
            }
        }
        calls.Clear();
        Check(win.OpenAppearanceCommand("  HUD ") && win.HudElementsSection &&
            win.OpenAppearanceCommand("tracker") && !win.HudElementsSection &&
            win.OpenAppearanceCommand("hud-elements") && win.HudElementsSection &&
            !win.OpenAppearanceCommand("sync"),"Appearance command routing displaced another command");
        Check(DashboardItem.CanPin("class-swap") && DashboardItem.CanLaunch("class-swap"),"Class Swap shortcut");
        win.OpenDashboardItem(DashboardItem.Get("class-swap"));
        int renders=0;
        foreach(var theme in ThemeSpec.BuiltIns)
        {
            using var preview=Appearance.Preview(theme);
            int expected=Appearance.Resolve(settings.Theme);
            bool inherited=true;
            win.DrawSwapSettings=()=>{
                using var host=EmbeddedTheme.Inherit();
                inherited &= host.Present && host.Layout==expected && Appearance.Current.Toggle==theme.Toggle;
                renders++;
                ImGui.TextUnformatted("Class Swap Background Opacity");
                return true;
            };
            win.TickControls(true,loaded,6000);
            int count=renders;
            Frame(win,new(520,740),1);
            Frame(win,new(980,780),1.5f);
            Check(inherited && renders>count && calls.Count==0,"Owner-drawn Class Swap settings in "+theme.Name);
        }
        Check(win.OpenAppearanceCommand("swap"),"Class Swap route");
        win.DrawSwapSettings=()=>throw new InvalidOperationException("simulated unload");
        Frame(win,new(520,740),1);
        using (var after=EmbeddedTheme.Inherit())
            Check(!after.Present,"Class Swap unload left Hub's appearance active");
        win.DrawSwapSettings=null;
        Frame(win,new(520,740),1);
        Check(win.OpenAppearanceCommand("contrast") && win.NativeSection,"Contrast route");
        Console.WriteLine("PASS Class Swap owner rendering in all themes, missing and unloading providers");
        var dir=Directory.CreateTempSubdirectory("HubHudElements-");
        try
        {
            var plugin=IdlePerformanceTests.Fake<IDalamudPluginInterface>((method,args)=>
            {
                if(method.Name=="GetPluginConfigDirectory")return Path.Combine(dir.FullName,"SentinelHub");
                if(method.Name!="GetIpcSubscriber")return IdlePerformanceTests.Default(method.ReturnType);
                var channel=(string)args![0]!;
                return IdlePerformanceTests.Proxy(method.ReturnType,(call,payload)=>
                {
                    if(call.Name=="get_HasFunction")return true;
                    if(call.Name!="InvokeFunc")return IdlePerformanceTests.Default(call.ReturnType);
                    calls.Add((channel,(string)payload![0]!));
                    return """{"Ready":true,"Enabled":["casts"],"Theme":null}""";
                });
            });
            var client=IdlePerformanceTests.Fake<IClientState>((m,_)=>m.Name=="get_IsLoggedIn"?true:IdlePerformanceTests.Default(m.ReturnType));
            var player=IdlePerformanceTests.Fake<IPlayerState>((m,_)=>m.Name switch
            {
                "get_IsLoaded"=>true,"get_ContentId"=>123UL,_=>IdlePerformanceTests.Default(m.ReturnType)
            });
            using var studio=HudStudio.Connect(plugin,"SentinelHub",IdlePerformanceTests.Fake<IFramework>(),client,player);
            Check(HudStudio.Connected && HudStudio.For("casts").AllowHud && !HudStudio.For("casts").UsePrism,
                "Hub failed to discover an active HUD replacement");
            var original=HudStudio.Export();
            Check(MainWindow.HudSummary().Line.StartsWith(HudStudio.Ids.Count+" automatic"),"Wrong automatic HUD count");
            calls.Clear();
            foreach(var theme in ThemeSpec.BuiltIns)
            {
                using var preview=Appearance.Preview(theme);
                win.OpenControls(LookPage.HudElements);
                win.TickControls(true,loaded,7_000);
                Frame(win,new(520,740),1);
                Frame(win,new(980,780),1.5f);
                Check(calls.Count==0 && win.HudElementsSection && ImGui.GetDrawData().TotalVtxCount>0,
                    "Shared editor polling closed controls or losing focus in "+theme.Name);
            }
            Check(!dir.EnumerateFiles("*",SearchOption.AllDirectories).Any() && original==HudStudio.Export(),
                "Viewing HUD appearance altered settings");
            Check(HudStudio.Set("casts",new HudLook {Mode=HudMode.Prism}) && HudStudio.For("casts").UsePrism &&
                !HudStudio.For("casts").AllowHud,"Prism handoff left the replacement enabled");
            Check(MainWindow.HudSummary().Line.EndsWith("1 manual"),"Ownership change did not reach the dashboard");
            Check(HudStudio.Import(original,true) && !HudStudio.For("casts").UsePrism && HudStudio.For("casts").AllowHud,
                "Hub failed to restore automatic ownership");
        }
        finally { dir.Delete(true); }
        settings.Page=HubPage.Dashboard;
        calls.Clear();
        win.TickControls(true,loaded,10_000);
        Check(calls.Count==0,"Dashboard without visible cards should not poll customization channels");
        win.OpenControls(LookPage.Tracker);
        win.TickControls(true,loaded,11_000);
        Check(calls.Count==2 && calls.All(c=>c.Channel==channels[1].Channel || c.Channel==channels[2].Channel),
            "Tracker controls must only poll Goals and HUD");
        calls.Clear();
        win.TickControls(false,loaded,12_001);
        Check(calls.Count==0,"Hidden window polled optional channels");
        Console.WriteLine("PASS two-way appearance controls, profile isolation, backup projections, report lifecycle and dashboard routes");
    }
}
