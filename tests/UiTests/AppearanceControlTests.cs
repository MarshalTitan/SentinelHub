using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelHub.Configuration;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.UI;

internal static partial class Program
{
    private static void AppearanceControlTests(ImFontPtr font)
    {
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
                if(command=="report:changes")return "Updated controls";
                return "{\"Options\":"+appearance+",\"Observed\":3,\"Known\":6,\"Changes\":1,\"Conflicts\":2}";
            }
            if(channel==channels[1].Channel)return tracker;
            if(channel==channels[2].Channel)return pins;
            if(channel==channels[3].Channel)return JsonSerializer.Serialize(new {Id=profile,Pins=true});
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
        foreach(var key in new[]{"prism","automatic","coverage","tracker","looks"})
        {
            Check(DashboardItem.CanPin(key)&&DashboardItem.CanLaunch(key),"Appearance shortcut missing");
            win.OpenDashboardItem(DashboardItem.Get(key));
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
