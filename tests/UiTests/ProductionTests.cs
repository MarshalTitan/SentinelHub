using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Diagnostics;
using SentinelHub.Ecosystem;
using SentinelHub.UI;

internal static partial class Program
{
    private static unsafe void ProductionTests(ImFontPtr font)
    {
        Check(MainWindow.QueueCsv(new Dictionary<uint,int>{{21,3},{99,2}})=="21,21,21,99,99","Repetitions lost");
        Check(MainWindow.QueueCsv(new Dictionary<uint,int>{{21,0}})==null &&
            MainWindow.QueueCsv(new Dictionary<uint,int>{{0,3}})==null &&
            MainWindow.QueueCsv(new Dictionary<uint,int>{{65536,1}})==null &&
            MainWindow.QueueCsv(new Dictionary<uint,int>{{21,250},{77,1}})==null &&
            MainWindow.QueueCsv(new Dictionary<uint,int>{{65535,250}})?.Length==1499,"Invalid queue transfer limit");
        var sample=new MainWindow.LeveReading
        {
            Active=true,Title="Sample tradecraft",Step="Preparing",Order="Production order",Owner="SentinelWorkshop",
            Destination="Delivery",Job="CRP",Level=42,Target=55,Xp=3000,RemainingXp=540000,Allowances=42,
            Reserve=10,Required=20,Spent=3,Total=20,Done=3,Deliveries=9,Accepted=4,Missing=108,
            Profit=10000,Eta=600,Jobs=[new("CRP",42,55),new("ALC",51,51)]
        };
        Check(sample.Valid && !(sample with {Allowances=101}).Valid && !(sample with {Job="\n"}).Valid &&
            !(sample with {Jobs=[new("CRP",0,255),new("CRP",99,99)]}).Valid &&
            !(sample with {Jobs=[new("XYZ",1,40)]}).Valid,"Malformed production reading");
        var loaded=StatusPolicy.Build(Catalog.Components.Select(c=>new InstalledPlugin(c.Id,true,"1.0")),true,_=>Response.Ready);
        var cards=DashboardItem.Items.Where(i=>i.Page==HubPage.Production).ToArray();
        Check(cards.Length==33 && cards.All(i=>DashboardItem.CanPin(i.Id) && DashboardItem.CanLaunch(i.Id)),"Production cards");
        Check(MainWindow.ProductionSections.Select(p=>p.Key).Distinct().Count()==MainWindow.ProductionSections.Length,"Production keys");
        var renders=0;
        foreach(var theme in ThemeSpec.BuiltIns)
        foreach(var width in new[]{480f,1100f})
        {
            using var appearance=Appearance.Preview(theme);
            var cfg=new HubSettings{Theme=Appearance.Resolve(2),Cards=cards.Select(i=>i.Id).ToArray()};
            cfg.RepairLayout();
            using var w=new MainWindow(cfg,()=>loaded,new FaultJournal(),()=>{},()=>{},(_,_)=>false,()=>{},()=>true,()=>font);
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            typeof(MainWindow).GetField("deskAttached",flags)!.SetValue(w,true);
            typeof(MainWindow).GetField("owner",flags)!.SetValue(w,42UL);
            w.ProductionView=sample;
            Check(w.ProductionSummary("leve-missing").Line=="108 items short" &&
                w.ProductionSummary("leve-all").Line=="1 / 2 job targets" &&
                w.ProductionSummary("leve-deliveries").Line=="9 hand-ins","Live production readings");
            foreach(var page in MainWindow.ProductionSections)
            {
                string first="",last="",plugin="";
                int calls=0;
                bool inherited=true;
                w.RenderProvider=(id,section)=>{
                    using var host=EmbeddedTheme.Inherit();
                    inherited &= host.Present && host.Layout==cfg.Theme && host.Scale>0 &&
                        Appearance.Current.Toggle==theme.Toggle && ObsidianStyle.Active==(cfg.Theme==Obsidian.Theme);
                    if(calls++==0)first=section;
                    last=section;plugin=id;
                    ImGui.TextWrapped("Provider controls");
                    return true;
                };
                w.OpenProduction(page.Key);
                for(int i=0;i<4;i++)Frame(w,new(width,760),1);
                Check(cfg.Page==HubPage.Production && calls>=2 && plugin==page.Provider && first==page.Section && last==(page.Provider is "SentinelGoals" or "SentinelPrism"?page.Section:""),
                    $"Provider controls {theme.Name} {width} {page.Key} {calls}");
                Check(inherited,$"Provider lost Hub appearance on {page.Key} in {theme.Name}");
                var content=Find(MainWindow.WindowId,cfg.Theme switch{1=>"##Modern2Page",2=>"##ObsidianContent",_=>null});
                Check(content.ContentSize.X<=content.Size.X+1 && !content.ScrollbarX,$"Production layout {theme.Name} {width}");
                renders++;
            }
            w.RenderProvider=(_,_)=>throw new InvalidOperationException("unloaded");
            Frame(w,new(width,760),1);
            using (var after=EmbeddedTheme.Inherit())
                Check(!after.Present,"Failed provider left an active theme for the next window");
            w.ProductionView=null;
            Check(w.ProductionSummary("leve-missing").Line=="No live Leves reading","Stale production state");
            foreach(var card in cards)
            {
                w.OpenDashboardItem(card);
                Check(cfg.Page==HubPage.Production,"Unroutable card "+card.Id);
                cfg.Page=HubPage.Dashboard;
            }
            Frame(w,new(width,760),1);
        }
        Console.WriteLine($"PASS {renders} Hub embedded Leves, Workshop and Scheduler paths across {ThemeSpec.BuiltIns.Count} themes, 33 dashboard bindings, bounded queue edits and provider loss");
    }
}
