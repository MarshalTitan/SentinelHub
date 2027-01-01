using System.Reflection;
using Dalamud.Bindings.ImGui;
using SentinelCore.Navigation;
using SentinelCore.UI;
using SentinelHub.Configuration;
using SentinelHub.Ecosystem;
using SentinelHub.UI;

internal static partial class Program
{
    private static unsafe void MovementUiTests(ImFontPtr font)
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        int count=0;
        foreach(var item in DashboardItem.Items.Where(x=>x.Id.StartsWith("move-")))
            Check(DashboardItem.CanPin(item.Id) && DashboardItem.CanLaunch(item.Id) && item.Page==HubPage.Navigation,item.Id);
        foreach(var theme in ThemeSpec.BuiltIns)
        {
            using var active=Appearance.Preview(theme);
            var config=new HubSettings{Theme=Appearance.Resolve(2),Page=HubPage.Navigation};
            using var w=new MainWindow(config,()=>HubSnapshot.Unknown,new(),()=>{},()=>{},(_,_)=>false,()=>{},()=>true,()=>font);
            void Set(string name,object value)=>typeof(MainWindow).GetField(name,flags)!.SetValue(w,value);
            var journal=new Daybook{Travel=new()};
            journal.Travel.Movement.ShowMonitor=true;
            var meter=new MovementMeter();
            meter.Observe(new(100,100,new(0,0,0),0),3,journal.Mileage,true);
            meter.Observe(new(200,100,new(.6f,0,0),MovementFlags.Jog),3,journal.Mileage,true);
            Set("owner",99UL);Set("book",journal);Set("meter",meter);Set("meterAvailable",true);
            foreach(int tab in new[]{1,2,3,4})
            foreach(int width in new[]{480,960})
            {
                Set("movementTab",tab);
                for(int i=0;i<3;i++)Frame(w,new(width,740),1);
                Check(config.Page==HubPage.Navigation && ImGui.GetDrawData().TotalVtxCount>0,"Navigation screen");
                count++;
            }
            Set("movementTab",1);
            for(int scope=0;scope<=10;scope++)
            {
                Set("movementScope",scope);
                Frame(w,new(640,780),1);
                Check(journal.Travel.Overrides.Count==0 && journal.Travel.Movement.ShowMonitor &&
                    ImGui.GetDrawData().TotalVtxCount>0,"Reviewing a route scope must preserve inherited preferences");
                count++;
            }
            foreach(var (id,scope) in new[]{("SentinelTrain",1),("SRankSentinel",2),("SentinelWorkshop",3),("SentinelAzure",4),("SentinelLeves",5)})
            {
                journal.Travel.Overrides[id]=new(){FlyOverObstacles=false};
                Set("movementScope",scope);
                Frame(w,new(480,740),1);
                Check(journal.Travel.Movement.FlyOverObstacles && !journal.Travel.Effective(id).FlyOverObstacles &&
                    ImGui.GetDrawData().TotalVtxCount>0,"Opening recovery options changed an independent override");
                count++;
            }
            Set("movementScope",0);
            var obstacle=new MtrStatus{Plugin="SentinelWorkshop",Owns=true,Motion="RecoveringObstacle",
                Mode="Ground",Status="Busy",Navigating=true,IsReady=true};
            Set("routes",new[]{obstacle});Set("meterRoute",obstacle);
            foreach(int tab in new[]{0,2})
            {
                Set("movementTab",tab);
                Frame(w,new(480,740),1);
                Check(config.Page==HubPage.Navigation && ImGui.GetDrawData().TotalVtxCount>0,
                    "Obstacle recovery status did not render");
                count++;
            }
            foreach(bool mini in new[]{true,false})
            foreach(bool locked in new[]{true,false})
            {
                journal.Meter.Compact=mini;journal.Meter.Locked=locked;journal.Meter.ClickThrough=locked;
                Set("placeMeter",true);
                for(int pass=0;pass<2;pass++)
                {
                    ImGui.NewFrame();
                    var ctx=ImGui.GetCurrentContext();
                    var styles=ctx.StyleVarStack.Size;var colors=ctx.ColorStack.Size;
                    w.DrawMovementOverlay();
                    Check(styles==ctx.StyleVarStack.Size && colors==ctx.ColorStack.Size,"Monitor style leak");
                    ImGui.Render();
                }
                var overlay=Find("##SentinelHubMovement");
                Check(((overlay.Flags&ImGuiWindowFlags.NoMove)!=0)==locked && ImGui.GetDrawData().TotalVtxCount>0,"Floating monitor");
                count++;
            }
        }
        Console.WriteLine($"PASS {count} Navigation pages and independent floating monitor combinations");
    }
}
