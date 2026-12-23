using System.Text.Json;

namespace SentinelHub.Ecosystem;

// These two-way settings channels are optional. Poll only the displayed providers,
// never write in Draw, and never retry mutations after an ambiguous reply.
internal enum LookOwner { Prism, Tracker, Pins, Profiles }

internal readonly record struct LookState(JsonElement Value)
{
    internal bool Ready => Value.ValueKind==JsonValueKind.Object;
    internal LookState this[string key] => Ready && Value.TryGetProperty(key,out var item) ? new(item) : default;
    internal bool Flag(string key)=>this[key].Value.ValueKind==JsonValueKind.True;
    internal int Int(string key)=>this[key].Value is {ValueKind:JsonValueKind.Number} n && n.TryGetInt32(out int v)?v:0;
    internal float Number(string key)=>this[key].Value is {ValueKind:JsonValueKind.Number} n && n.TryGetSingle(out float v) && float.IsFinite(v)?v:0;
    internal string Text(string key)=>this[key].Value is {ValueKind:JsonValueKind.String} t?t.GetString()??"":"";
    internal string[] Strings(string key)=>this[key].Value is {ValueKind:JsonValueKind.Array} a?
        a.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.String).Select(x=>x.GetString()!).ToArray():[];
    internal static LookState Parse(LookOwner source,string? raw)
    {
        if (raw is not {Length:>1 and <=262144})return default;
        try
        {
            var state=new LookState(JsonSerializer.Deserialize<JsonElement>(raw,
                new JsonSerializerOptions{MaxDepth=12,AllowDuplicateProperties=false}));
            if (!state.Ready) return default;
            return source switch
            {
                LookOwner.Prism when state["Options"].Ready => state,
                LookOwner.Tracker or LookOwner.Pins when state["Enabled"].Value.ValueKind is JsonValueKind.True or JsonValueKind.False=>state,
                LookOwner.Profiles when Guid.TryParseExact(state.Text("Id"),"D",out _) => state,
                _=>default
            };
        }
        catch(JsonException) {return default;}
    }
}

internal sealed class AppearanceBridge
{
    internal static readonly (string Plugin,string Channel)[] Endpoints=
    [
        ("SentinelPrism","SentinelPrism.Control.v1"),
        ("SentinelHUD","SentinelHUD.GoalTracker.v1"),
        ("SentinelGoals","SentinelGoals.Pins.v1"),
        ("SentinelProfiles","SentinelProfiles.Appearance.v1")
    ];
    internal static readonly (LookOwner Owner,string Id,string Label)[] Parts=
    [
        (LookOwner.Prism,"prism","Prism settings"),
        (LookOwner.Tracker,"tracker","Achievement tracker"),
        (LookOwner.Pins,"pins","Pinned Goals")
    ];
    private readonly LookState[] states=new LookState[Endpoints.Length];
    private readonly long[] next=new long[Endpoints.Length];
    private (LookOwner Owner,string Command,Action<string>? Capture)? pending;
    private string profile="";
    internal Func<string,string,string?> Exchange {get;set;}=(_,_)=>null;
    internal string Message {get;private set;}="";
    internal string Report {get;private set;}="";
    internal string ReportRequest {get;private set;}="";
    internal LookState this[LookOwner owner]=>states[(int)owner];
    internal void ClearReport()=>Report=ReportRequest="";
    internal void Reset()
    {
        Array.Clear(states); Array.Clear(next); pending=null; profile=Message="";
        ClearReport();
    }
    internal bool Send(LookOwner source,string command,Action<string>? capture=null)
    {
        if(pending!=null || command.Length is 0 or >16500)return false;
        pending=(source,command,capture);
        return true;
    }
    internal void Set(LookOwner source,string key,object value,bool finish=false)
    {
        var data=new Dictionary<string,object>{{key,value}};
        if (finish)data=new(){{"Finish",data}};
        Send(source,"set:"+JsonSerializer.Serialize(data));
    }
    internal void Tick(int visible,HubSnapshot snapshot,long now,string profileId="")
    {
        if(visible==0 || !snapshot.DiscoveryAvailable){Reset();return;}
        if(profile!=profileId)
        {
            states[(int)LookOwner.Profiles]=default;
            next[(int)LookOwner.Profiles]=0;
            profile=profileId;
            if(pending?.Owner==LookOwner.Profiles)pending=null;
        }
        var action=pending;
        pending=null;
        for(int i=0;i<states.Length;i++)
        {
            var source=(LookOwner)i;
            var write=action?.Owner==source;
            if((visible&(1<<i))==0 && !write)
            {
                states[i]=default; next[i]=0; continue;
            }
            var (plugin,channel)=Endpoints[i];
            if(!Loaded(snapshot,plugin) || source==LookOwner.Profiles && profileId=="")
            {
                states[i]=default; next[i]=0;
                if(write)Message="Provider unavailable. No request was sent.";
                if(source==LookOwner.Prism)ClearReport();
                continue;
            }
            if(!write && now<next[i])continue;
            next[i]=now+1000;
            var cmd=write?action!.Value.Command:source==LookOwner.Profiles?"status:"+profileId:"status";
            try
            {
                var raw=Exchange(channel,cmd);
                if(write && cmd=="capture")
                {
                    var part=Parts.First(x=>x.Owner==source);
                    if(AppearanceData.Valid(part.Id,raw) && action!.Value.Capture!=null)
                    {
                        try {action.Value.Capture!(raw!);}
                        catch
                        {
                            Message="Backup could not be saved. Previous data retained.";
                            continue;
                        }
                        Message=part.Label+" backed up for this character.";
                    }
                    else Message="Provider did not supply a compatible backup. Previous data retained.";
                    continue;
                }
                if(write && source==LookOwner.Prism && cmd.StartsWith("report:",StringComparison.Ordinal))
                {
                    ClearReport();
                    if(raw is {Length:>0 and <=65536} && !raw.Contains('\0'))
                    {
                        Report=raw;ReportRequest=cmd;Message="Report prepared locally.";
                    }
                    else Message="No report returned. Check Prism availability.";
                    continue;
                }
                states[i]=LookState.Parse(source,raw);
                if(source==LookOwner.Profiles && states[i].Text("Id")!=profileId)states[i]=default;
                if(write)
                {
                    Message=!states[i].Ready ? "Request unavailable or rejected. Check the provider." :
                        cmd.StartsWith("export:") ? "Export requested. See the Prism message for the result." :
                        cmd.StartsWith("review:") ? "Review changes in Sentinel Profiles." :
                        "Current settings received.";
                    if(source==LookOwner.Prism)ClearReport();
                    if(!states[i].Ready)next[i]=0;
                }
            }
            catch
            {
                states[i]=default;
                if(source==LookOwner.Prism)ClearReport();
                if(write)Message="Provider stopped responding. Request will not be retried.";
            }
        }
    }
    internal static int Mask(LookOwner source)=>1<<(int)source;
    private static bool Loaded(HubSnapshot snapshot,string plugin)
    {
        foreach(var row in snapshot.Plugins)if(row.Component.Id==plugin)return row.State==Presence.Loaded;
        return false;
    }
}
