using SentinelCore.UI;

namespace SentinelHub.Configuration;

public enum HubWidget { Readiness, Next, Launch, Activity }

public partial class HubSettings
{
    public ObsidianOptions Design { get; set; } = new();
    public HubWidget[] WidgetOrder { get; set; } = Enum.GetValues<HubWidget>();
    public HashSet<HubWidget> HiddenWidgets { get; set; } = [];

    internal void RepairLayout()
    {
        Design ??= new();
        HiddenWidgets ??= [];
        var all = Enum.GetValues<HubWidget>();
        WidgetOrder = (WidgetOrder ?? []).Where(Enum.IsDefined).Concat(all).Distinct().ToArray();
    }
}
