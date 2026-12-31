using SentinelCore.UI;
using SentinelHub.Ecosystem;

namespace SentinelHub.Configuration;

public enum HubWidget { Readiness, Next, Launch, Activity }

public partial class HubSettings
{
    public ObsidianOptions Design { get; set; } = new();

    // v0.12 preferences. Only consult these when upgrading. An empty v0.13 list means hide all.
    public HubWidget[] WidgetOrder { get; set; } = Enum.GetValues<HubWidget>();
    public HashSet<HubWidget> HiddenWidgets { get; set; } = [];
    public bool FollowActivity { get; set; }
    public Dictionary<string,CardContent> CardContents { get; set; } = [];
    public string ActiveLayout { get; set; } = "Home";
    public Dictionary<string, DashboardLayout> Layouts { get; set; } = [];
    public Dictionary<string, CardSize> CardSizes { get; set; } = [];
    public string[]? Cards { get; set; }
    public string[]? Shortcuts { get; set; }

    internal void RepairLayout()
    {
        Design ??= new();
        CardContents = DashboardLayout.SafeContent(CardContents);
        ActiveLayout = DashboardLayout.Name(ActiveLayout);
        Layouts = (Layouts ?? []).Where(x => x.Value != null && DashboardLayout.Name(x.Key) == x.Key)
            .ToDictionary(x => x.Key, x => x.Value.Clean());
        CardSizes = DashboardLayout.SafeSizes(CardSizes);
        HiddenWidgets ??= [];
        var all = Enum.GetValues<HubWidget>();
        WidgetOrder = (WidgetOrder ?? []).Where(Enum.IsDefined).Concat(all).Distinct().ToArray();
        var legacy = WidgetOrder.Where(w => !HiddenWidgets.Contains(w)).Select(w => DashboardItem.DefaultCards[(int)w]);
        Cards = (Cards ?? legacy).Where(DashboardItem.CanPin).Distinct().ToArray();
        Shortcuts = (Shortcuts ?? DashboardItem.DefaultShortcuts).Where(DashboardItem.CanLaunch)
            .Distinct().Take(DashboardItem.MaxShortcuts).ToArray();
    }
}

// Stable save keys are independent of translated labels, navigation order and enum ordinals.
internal sealed record DashboardItem(string Id, string Title, ObsidianIcon Icon, HubPage? Page = null,
    string? PluginId = null, string? ShortTitle = null)
{
    public const int MaxShortcuts = 12;
    public static readonly string[] DefaultCards = ["readiness", "up-next", "quick-launch", "activity"];
    public static readonly string[] DefaultShortcuts = ["SRankSentinel", "SentinelTrain", "treasure-maps", "SentinelScheduler"];

    public static readonly DashboardItem[] Items =
    [
        new("readiness", "Readiness", ObsidianIcon.BagCheck, HubPage.Readiness),
        new("up-next", "Up next", ObsidianIcon.Calendar),
        new("quick-launch", "Quick launch", ObsidianIcon.Rocket),
        new("activity", "Recent activity", ObsidianIcon.List, HubPage.RecentActivity, ShortTitle: "Activity"),
        new("pvp-session", "PvP session", ObsidianIcon.Shield, HubPage.RecentActivity, ShortTitle:"PvP"),
        new("planning", "Planning centre", ObsidianIcon.Calendar, HubPage.Planning, ShortTitle: "Plan"),
        new("workflows", "Active Workflows", ObsidianIcon.Play, HubPage.Workflows, ShortTitle: "Workflows"),
        new("plugins", "Plugins", ObsidianIcon.Puzzle, HubPage.Plugins),
        new("profiles", "Profiles", ObsidianIcon.Layers, HubPage.Profiles),
        new("treasure-maps", "Treasure Maps", ObsidianIcon.Map, HubPage.TreasureMaps, ShortTitle: "Maps"),
        new("mounts", "Mounts", ObsidianIcon.Book, HubPage.Mounts),
        new("minions", "Minions", ObsidianIcon.Star, HubPage.Minions),
        new("death-recaps", "Death Recaps", ObsidianIcon.Skull, HubPage.DeathRecaps, ShortTitle: "Recaps"),
        new("diagnostics", "Diagnostics", ObsidianIcon.Pulse, HubPage.Diagnostics),
        new("appearance", "Appearance", ObsidianIcon.Brush, HubPage.Appearance),
        new("overview", "Ecosystem overview", ObsidianIcon.Grid, ShortTitle: "Overview"),
        new("utilities", "Utilities", ObsidianIcon.Gear, HubPage.Utilities),
        new("fashion", "Fashion Accessories", ObsidianIcon.Palette, HubPage.Fashion, ShortTitle: "Fashion"),
        new("inspector", "Player Inspector", ObsidianIcon.Search, HubPage.PlayerInspector, ShortTitle: "Inspector"),
        new("health", "Health", ObsidianIcon.Pulse, HubPage.Dependencies),
        new("about", "About", ObsidianIcon.Crest, HubPage.About),
        .. SentinelCore.Ipc.HubDirectory.Entries.Select(e =>
            Companion(e.Id,e.ShortTitle, Enum.TryParse<ObsidianIcon>(e.Icon, out var icon) ? icon : ObsidianIcon.Puzzle)),
        // Append after existing entries to keep old numeric restore-point IDs stable.
        new("prism","Prism and current theme",ObsidianIcon.Palette,HubPage.Appearance,ShortTitle:"Prism"),
        new("automatic","Automatic theming",ObsidianIcon.Gear,HubPage.Appearance,ShortTitle:"Automatic"),
        new("coverage","UI coverage and scans",ObsidianIcon.Search,HubPage.Appearance,ShortTitle:"Coverage"),
        new("tracker","Achievement tracker",ObsidianIcon.Star,HubPage.Appearance,ShortTitle:"Tracker"),
        new("looks","Appearance backups",ObsidianIcon.Layers,HubPage.Appearance,ShortTitle:"Backups"),
        new("navigation","Navigation",ObsidianIcon.Map,HubPage.Navigation,ShortTitle:"MTR"),
        new("leve-queue","Levequest queue",ObsidianIcon.List,HubPage.Production,ShortTitle:"Leves"),
        new("leve-balance","Leve allowances",ObsidianIcon.BagCheck,HubPage.Production,ShortTitle:"Allowances"),
        new("leve-active","Active levequest",ObsidianIcon.Book,HubPage.Production,ShortTitle:"Browse"),
        new("leve-production","Workshop production",ObsidianIcon.Layers,HubPage.Production,ShortTitle:"Crafts"),
        new("leve-missing","Missing materials",ObsidianIcon.Bag,HubPage.Production,ShortTitle:"Materials"),
        new("leve-gather","Gathering progress",ObsidianIcon.Map,HubPage.Production,ShortTitle:"Gather"),
        new("leve-deliveries","Delivery progress",ObsidianIcon.History,HubPage.Production,ShortTitle:"Deliveries"),
        new("leve-profit","Leve profit",ObsidianIcon.Pulse,HubPage.Production,ShortTitle:"Profit"),
        new("leve-goals","Leve achievements",ObsidianIcon.Star,HubPage.Production,ShortTitle:"Goals"),
        new("leve-cap","Upcoming allowance cap",ObsidianIcon.Clock,HubPage.Production,ShortTitle:"Cap"),
        new("leve-schedule","Scheduled levequests",ObsidianIcon.Calendar,HubPage.Production,ShortTitle:"Schedule"),
        new("leve-monitor","Production workflow",ObsidianIcon.Play,HubPage.Production,ShortTitle:"Monitor"),
        new("leve-target","Job leveling",ObsidianIcon.Target,HubPage.Production,ShortTitle:"Leveling"),
        new("leve-all","Multi-job progress",ObsidianIcon.Grid,HubPage.Production,ShortTitle:"All jobs"),
        .. new[]{"CRP","BSM","ARM","GSM","LTW","WVR","ALC","CUL","MIN","BTN","FSH"}
            .Select(j=>new DashboardItem("leve-job-"+j,j+" progress",ObsidianIcon.Target,HubPage.Production,ShortTitle:j)),
        new("sync-look","Synchronize appearance",ObsidianIcon.Brush,HubPage.Appearance,ShortTitle:"Sync UI"),
        new("work-vendors","Acquisition and budgets",ObsidianIcon.Bag,HubPage.Production,ShortTitle:"Vendors"),
        new("find-vendors","Find vendors",ObsidianIcon.Search,HubPage.Production,ShortTitle:"Vendors"),
        new("vendor-list","Shopping list",ObsidianIcon.List,HubPage.Production,ShortTitle:"Shopping"),
        new("vendor-history","Purchase history",ObsidianIcon.History,HubPage.Production,ShortTitle:"History"),
        new("vendor-settings","Purchase permissions",ObsidianIcon.Gear,HubPage.Production,ShortTitle:"Settings"),
        new("counter-sync","Achievement sync",ObsidianIcon.Star,HubPage.Production,ShortTitle:"Sync"),
        new("prism-controls","Prism controls",ObsidianIcon.Palette,HubPage.Production,ShortTitle:"Controls"),
        new("prism-diagnostics","Prism diagnostics",ObsidianIcon.Search,HubPage.Production,ShortTitle:"Diagnostics"),
        new("class-swap","Class Swap",ObsidianIcon.Brush,HubPage.Appearance,ShortTitle:"Class Swap"),
        new("hud-elements","HUD elements",ObsidianIcon.Layers,HubPage.Appearance,ShortTitle:"HUD style"),
        new("move-speed","Live movement speed",ObsidianIcon.Pulse,HubPage.Navigation,ShortTitle:"Speed"),
        new("move-manual","Manual movement status",ObsidianIcon.Pulse,HubPage.Navigation,ShortTitle:"Manual"),
        new("move-active","Active navigation",ObsidianIcon.Map,HubPage.Navigation,ShortTitle:"Route"),
        new("move-performance","Movement performance",ObsidianIcon.History,HubPage.Navigation,ShortTitle:"Travel log"),
        new("move-destination","Current destination",ObsidianIcon.Target,HubPage.Navigation,ShortTitle:"Destination"),
        new("move-eta","Estimated arrival time",ObsidianIcon.Clock,HubPage.Navigation,ShortTitle:"ETA"),
        new("move-recovery","Movement recovery",ObsidianIcon.Shield,HubPage.Navigation,ShortTitle:"Recovery"),
        new("move-provider","Navigation provider status",ObsidianIcon.Layers,HubPage.Navigation,ShortTitle:"Provider"),
        new("move-owner","Movement ownership",ObsidianIcon.Play,HubPage.Navigation,ShortTitle:"Owner"),
        new("move-buffs","Movement buffs",ObsidianIcon.Star,HubPage.Navigation,ShortTitle:"Buffs"),
        new("move-options","Movement optimization",ObsidianIcon.Gear,HubPage.Navigation,ShortTitle:"Optimize"),
        new("move-diagnostics","Native UI diagnostics",ObsidianIcon.Search,HubPage.Navigation,ShortTitle:"Native UI"),
        new("move-theme","Theme compatibility",ObsidianIcon.Palette,HubPage.Navigation,ShortTitle:"Theme")
    ];

    private static DashboardItem Companion(string id, string label, ObsidianIcon icon) =>
        new(id, Catalog.Find(id)!.Name, icon, PluginId: id, ShortTitle: label);

    private static readonly Dictionary<string, DashboardItem> ById = Items.ToDictionary(item => item.Id);
    public static DashboardItem Get(string id) => ById[id];
    public static bool CanPin(string? id) => id != null && ById.TryGetValue(id, out var item) && (item.PluginId == null || CompanionCards.Supports(item.Id));
    public static bool CanLaunch(string? id) => id != null && ById.TryGetValue(id, out var item)
        && (item.Page != null || item.PluginId != null || id == "overview");
}

// Edits stay local until Save. Cancel, sidebar navigation or closing the editor never replaces saved preferences.
internal sealed partial class DashboardDraft(HubSettings settings)
{
    public List<string> Cards { get; } = [..settings.Cards!];
    public List<string> Shortcuts { get; } = [..settings.Shortcuts!];
    public bool Preview { get; set; }

    public void Reset()
    {
        Sizes.Clear(); Content.Clear();
        Cards.Clear();
        Cards.AddRange(DashboardItem.DefaultCards);
        Shortcuts.Clear();
        Shortcuts.AddRange(DashboardItem.DefaultShortcuts);
        Preset();
    }

    public static void Move(List<string> list, int from, int to)
    {
        if (from == to || (uint)from >= list.Count || (uint)to >= list.Count) return;
        var id = list[from];
        list.RemoveAt(from);
        list.Insert(to, id);
    }

    public void Apply()
    {
        Store();
        settings.Layouts = Saved.ToDictionary(k => k.Key, k => k.Value.Clean());
        settings.ActiveLayout = Name;
        settings.FollowActivity=Automatic;
        settings.CardContents=new(Content);
        settings.CardSizes = new(Sizes);
        settings.Cards = [..Cards];
        settings.Shortcuts = [..Shortcuts];
        settings.RepairLayout();
    }
}
