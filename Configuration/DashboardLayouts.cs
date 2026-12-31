namespace SentinelHub.Configuration;

public enum CardContent { Summary, Headline, Workflow, Availability }

public enum CardSize { Standard, Wide, Tall, Large }

public sealed class DashboardLayout
{
    public Dictionary<string,CardContent> Content { get; set; } = [];
    internal static Dictionary<string,CardContent> SafeContent(Dictionary<string,CardContent>? value) =>
        (value ?? []).Where(x=>DashboardItem.CanPin(x.Key) && Enum.IsDefined(x.Value) && x.Value!=CardContent.Summary)
            .ToDictionary(x=>x.Key,x=>x.Value);
    public string[] Cards { get; set; } = [];
    public string[] Shortcuts { get; set; } = [];
    public Dictionary<string, CardSize> Sizes { get; set; } = [];
    internal static string Name(string? candidate)
    {
        var name = candidate?.Trim();
        return name is { Length: > 0 and <= 32 } && !name.Any(char.IsControl) && !name.Contains('#') ? name : "Home";
    }
    internal static Dictionary<string,CardSize> SafeSizes(Dictionary<string,CardSize>? sizes) =>
        (sizes ?? []).Where(x => DashboardItem.CanPin(x.Key) && Enum.IsDefined(x.Value) && x.Value != CardSize.Standard)
            .ToDictionary(x => x.Key, x => x.Value);
    internal DashboardLayout Clean() => new()
    {
        Cards = (Cards ?? []).Where(DashboardItem.CanPin).Distinct().ToArray(),
        Shortcuts = (Shortcuts ?? []).Where(DashboardItem.CanLaunch).Distinct().Take(DashboardItem.MaxShortcuts).ToArray(),
        Sizes = SafeSizes(Sizes), Content = SafeContent(Content)
    };
}

internal sealed partial class DashboardDraft
{
    internal Dictionary<string,CardContent> Content = new(settings.CardContents);
    internal bool Automatic = settings.FollowActivity;
    internal string Name = settings.ActiveLayout;
    internal string NewName = "";
    internal Dictionary<string,CardSize> Sizes = new(settings.CardSizes);
    internal readonly Dictionary<string,DashboardLayout> Saved = settings.Layouts.ToDictionary(x => x.Key, x => x.Value.Clean());
    internal static readonly string[] Presets = ["Home","Crafting","Leves and leveling","Hunting","Fishing","Daily Tasks","PvP","Achievement Hunting","Collection Hunting","Movement"];
    internal IEnumerable<string> Names => Presets.Concat(Saved.Keys).Append(Name).Distinct();
    internal void Store() => Saved[Name] = new DashboardLayout
    {
        Cards = Cards.ToArray(), Shortcuts = Shortcuts.ToArray(), Sizes = new(Sizes), Content = new(Content)
    }.Clean();

    internal bool Duplicate()
    {
        var next = NewName.Trim();
        if (next != DashboardLayout.Name(next) || Names.Contains(next, StringComparer.OrdinalIgnoreCase) || Saved.Count >= 64) return false;
        Store();
        Name = next;
        NewName = "";
        return true;
    }

    internal bool Rename()
    {
        var next=NewName.Trim();
        if (Presets.Contains(Name) || next!=DashboardLayout.Name(next) || Names.Contains(next,StringComparer.OrdinalIgnoreCase)) return false;
        Saved.Remove(Name);
        Name=next;
        NewName="";
        Store();
        return true;
    }

    internal void Switch(string name)
    {
        if (!Names.Contains(name) || name == Name) return;
        Store();
        Name = name;
        Reset();
        if (!Saved.TryGetValue(name, out var item)) return;
        Cards.Clear();
        Cards.AddRange(item.Cards);
        Shortcuts.Clear();
        Shortcuts.AddRange(item.Shortcuts);
        Sizes = new(item.Sizes); Content = new(item.Content);
    }

    internal void Delete()
    {
        if (Presets.Contains(Name)) return;
        var old = Name;
        Switch("Home");
        Saved.Remove(old);
    }

    private void Preset()
    {
        string[] ids = Name switch
        {
            "Leves and leveling" => ["leve-queue","leve-target","leve-balance","leve-production","leve-missing","leve-monitor","leve-deliveries","leve-schedule","leve-all"],
            "Crafting" => ["SentinelWorkshop","SentinelExchange","SentinelInventory","SentinelRoster","readiness","SentinelGlamour"],
            "Movement" => ["move-speed","move-owner","move-performance","move-destination","move-eta","move-buffs","move-recovery","move-options"],
            "Hunting" => ["SRankSentinel","SentinelTrain","SentinelAtlas","SentinelFarms","readiness","activity"],
            "Fishing" => ["SentinelScheduler","up-next","SentinelAtlas","SentinelGoals","SentinelInventory","readiness"],
            "PvP" => ["pvp-session","readiness","death-recaps","SentinelRewind","SentinelDuo","SentinelGoals","activity"],
            "Achievement Hunting" => ["SentinelGoals","SentinelLeves","SentinelAzure","SentinelFarms","SRankSentinel","workflows"],
            "Collection Hunting" => ["mounts","minions","SentinelGlamour","SentinelExchange","SentinelInventory","SentinelAtlas"],
            "Daily Tasks" => ["SentinelReset","SentinelRoster","SentinelLeves","SentinelGoals","SentinelDuo","treasure-maps"],
            _ => []
        };
        if (ids.Length == 0) return;
        Cards.Clear(); Cards.AddRange(ids); Cards.Insert(2,"quick-launch");
        Shortcuts.Clear(); Shortcuts.AddRange(ids.Where(DashboardItem.CanLaunch).Take(4));
    }
}
