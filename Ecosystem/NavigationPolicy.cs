using System.Globalization;
using SentinelCore.Navigation;

namespace SentinelHub.Ecosystem;

internal static class NavigationPolicy
{
    private static bool Sane(MovementPreferences? p)=>p is
        {SprintDistance:>=3 and <=500,MountDistance:>=3 and <=500,PelotonDistance:>=3 and <=500};
    public static bool Valid(MtrPreferences? p) => p is
    {
        MaximumCost: >=-1 and <=999999999, MinimumGilReserve: >=0 and <=999999999,
        MaxRetries: >=0 and <=5, ExcludedAetheryteIds.Length: <=64
    } && Sane(p.Movement) && p.Overrides is { Count:<=64 } &&
        p.Overrides.All(x=>x.Key.Length>0 && x.Key.Length<=64 && x.Key.All(char.IsAsciiLetterOrDigit) && Sane(x.Value)) &&
        !(p.PreferCheapest && p.PreferFastest) && (p.MountId is null or (>0 and <=65535)) &&
        !(p.UseMountRoulette==true && p.MountId!=null) &&
        p.ExcludedAetheryteIds.All(x=>x is >0 and <=65535) &&
        p.ExcludedAetheryteIds.Distinct().Count()==p.ExcludedAetheryteIds.Length;

    public static MtrPreferences Copy(MtrPreferences p) => p with
    {
        ExcludedAetheryteIds=[..p.ExcludedAetheryteIds], Movement=p.Movement with {},
        Overrides=p.Overrides.ToDictionary(x=>x.Key,x=>x.Value with {})
    };

    public static uint[]? Exclusions(string input)
    {
        HashSet<uint> result=[];
        if(input.Length>512)return null;
        if(input.Trim()=="")return [];
        foreach(var token in input.Split(',',StringSplitOptions.TrimEntries))
        {
            if(!uint.TryParse(token,NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
               id is 0 or >65535 || !result.Add(id) || result.Count>64)return null;
        }
        return result.Order().ToArray();
    }

    public static bool AvoidingObstacle(MtrStatus? route) =>
        route is {Owns:true, Paused:false, Motion:"RecoveringObstacle"};

    public static string MotionLabel(MtrStatus route) =>
        AvoidingObstacle(route) ? "Recovering from an obstacle" : route.Motion;

    public static string ObstacleGuidance(MtrPreferences travel,MovementPreferences p)
    {
        if(!travel.AutomaticRecovery || travel.MaxRetries==0)
            return "Recovery is off. Enable automatic recovery and allow retries under Navigation and ownership → Travel preferences.";
        if(p.Enabled && (!p.PathRecovery || !p.StuckRecovery))
            return "Enable both path and stuck recovery for automatic detours.";
        if(!p.FlyOverObstacles)
            return "Eligible routes can try ground detours. Obstacle flight is off.";
        if(p.Enabled && !p.PreferFlight)
            return "Ground detours are available. Enable Prefer flying over ground travel under Mount, flight and landing to allow obstacle flights.";
        if(travel.UseMount==false || travel.UseFlight==false || travel.LandAndDismount==false)
            return "Ground detours are available. Review Mount, Flight and Land and dismount in Travel preferences.";
        return "The route owner checks ground detours first. Flight requires permission from the plugin, unlocked flight and a safe landing.";
    }

    public static bool CanSend(MtrStatus old,MtrStatus current,string command) =>
        Catalog.Find(old.Plugin)!=null && current.Plugin==old.Plugin && old.Territory==current.Territory &&
        old.Workflow==current.Workflow && old.Destination==current.Destination && old.Mode==current.Mode &&
        (command is not ("retry" or "recalculate") || (!AvoidingObstacle(old) && !AvoidingObstacle(current))) &&
        command switch
        {
            "pause" => old.Owns && current.Owns && !current.Paused,
            "resume" => old.Paused && current.Paused && current.IsReady,
            "cancel" => old.Owns && current.Owns || old.Paused && current.Paused || old.Pending && current.Pending,
            "recalculate" => old.Owns && current.Owns && !current.Paused && current.IsReady && current.Mode!="External",
            "retry" => current.IsReady && !string.IsNullOrEmpty(old.Error) && old.Error==current.Error,
            "clear" => !current.Owns && !string.IsNullOrEmpty(old.Error) && old.Error==current.Error,
            _=>false
        };

    public static string Summary(MtrStatus row)
    {
        // Never export arbitrary provider text or locations. The detailed activity log lives in Rewind.
        var mode=row.Mode is "Ground" or "Flight" or "Travel" or "External" or "NPC" or "Interactable" or
            "Follow" or "Stopping" or "Idle"?row.Mode:"Unknown";
        var plugin=Catalog.Find(row.Plugin)?.Name??"Unknown plugin";
        string state=row.Paused?"paused":AvoidingObstacle(row)?"recovering from an obstacle":row.Owns?"owner":row.Pending?"waiting":"idle";
        return $"{plugin} · {mode} · {state} · {row.Retries} retries"+(AvoidingObstacle(row) || string.IsNullOrEmpty(row.Error)?"":" · failure recorded");
    }
}
