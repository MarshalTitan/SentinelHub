using Dalamud.Plugin.Services;
using Dalamud.Game;
using Lumina.Excel.Sheets;
using SentinelHub.Mounts;

namespace SentinelHub.Collections;

internal sealed class MinionCatalog(IDataManager data)
{
    private const uint CompanionUnlockAction = 853;
    private sealed record Candidate(uint Id, string Name, string English, uint Icon)
    {
        public List<bool> Tradeability { get; } = [];
        public List<CollectionSource> Sources { get; } = [];
    }

    public CollectionEntry[] Entries { get; private set; } = [];

    public IEnumerable<int> Build()
    {
        var candidates = new Dictionary<uint, Candidate>();
        var items = new Dictionary<uint, Candidate>();
        var english = data.GetExcelSheet<Companion>(ClientLanguage.English);
        var work = 0;
        foreach (var row in data.GetExcelSheet<Companion>())
        {
            var name = row.Singular.ToString();
            var identity = english.GetRowOrDefault(row.RowId)?.Singular.ToString();
            if (row.RowId != 0 && row.Icon != 0 && row.Model.RowId != 0 && row.Order != ushort.MaxValue
                && !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(identity))
                candidates.Add(row.RowId, new(row.RowId, name, identity, row.Icon));
            if (++work % 96 == 0) yield return 0;
        }
        foreach (var item in data.GetExcelSheet<Item>())
        {
            if (item.ItemAction.IsValid && item.ItemAction.Value.Action.RowId == CompanionUnlockAction
                && candidates.TryGetValue(item.ItemAction.Value.Data[0], out var candidate))
            {
                items[item.RowId] = candidate;
                candidate.Tradeability.Add(!item.IsUntradable && item.ItemSearchCategory.RowId != 0);
            }
            if (++work % 256 == 0) yield return 0;
        }
        foreach (var achievement in data.GetExcelSheet<Achievement>())
        {
            if (items.TryGetValue(achievement.Item.RowId, out var candidate))
                candidate.Sources.Add(new("Achievement", achievement.Name.ToString(), "Game data"));
            if (++work % 192 == 0) yield return 0;
        }
        foreach (var quest in data.GetExcelSheet<Quest>())
        {
            if (quest.ItemRewardType is 1 or 3 or 5)
                foreach (var reward in quest.Reward)
                    if (items.TryGetValue(reward.RowId, out var candidate))
                        candidate.Sources.Add(new("Quest", quest.Name.ToString(), "Game data"));
            foreach (var reward in quest.OptionalItemReward)
                if (items.TryGetValue(reward.RowId, out var candidate))
                    candidate.Sources.Add(new("Quest", quest.Name.ToString() + " (optional reward)", "Game data"));
            if (++work % 128 == 0) yield return 0;
        }
        foreach (var recipe in data.GetExcelSheet<Recipe>())
        {
            if (items.TryGetValue(recipe.ItemResult.RowId, out var candidate) && recipe.ItemResult.IsValid)
                candidate.Sources.Add(new("Crafting", $"Recipe for {recipe.ItemResult.Value.Name}", "Game data"));
            if (++work % 192 == 0) yield return 0;
        }
        var gilShops = data.GetExcelSheet<GilShop>();
        foreach (var listing in data.GetSubrowExcelSheet<GilShopItem>().Flatten())
        {
            if (items.TryGetValue(listing.Item.RowId, out var candidate) && listing.Item.IsValid)
            {
                var shop = gilShops.GetRowOrDefault(listing.RowId);
                var requirements = new List<string>();
                foreach (var quest in listing.QuestRequired)
                    if (quest.IsValid && quest.RowId != 0) requirements.Add(quest.Value.Name.ToString());
                if (listing.AchievementRequired.IsValid && listing.AchievementRequired.RowId != 0)
                    requirements.Add(listing.AchievementRequired.Value.Name.ToString());
                if (shop is { } gate && gate.Quest.IsValid && gate.Quest.RowId != 0)
                    requirements.Add(gate.Quest.Value.Name.ToString());
                var source = MountAcquisitionMetadata.GilSource(listing.RowId, listing.SubrowId,
                    shop?.Name.ToString() ?? "", listing.Item.Value.Name.ToString(), listing.Item.Value.PriceMid,
                    listing.IsHQ, requirements.Distinct().ToArray());
                candidate.Sources.Add(new("Vendor", source.Description, source.Evidence));
            }
            if (++work % 192 == 0) yield return 0;
        }
        foreach (var shop in data.GetExcelSheet<SpecialShop>())
        {
            foreach (var offer in shop.Item)
            foreach (var received in offer.ReceiveItems)
            {
                if (received.ReceiveCount == 0 || !items.TryGetValue(received.Item.RowId, out var candidate)) continue;
                var costs = new List<string>();
                foreach (var cost in offer.ItemCosts)
                {
                    if (cost.CurrencyCost == 0) continue;
                    if (cost.ItemCost.IsValid && MountAcquisitionMetadata.DirectCost(shop.UseCurrencyType, cost.ItemCost.RowId,
                        cost.CostType, cost.CollectabilityCost))
                        costs.Add($"{cost.CurrencyCost:N0} × {cost.ItemCost.Value.Name}");
                    else costs.Add("unresolved currency or requirement");
                }
                var name = shop.Name.ToString();
                if (string.IsNullOrWhiteSpace(name)) name = $"Special shop #{shop.RowId}";
                candidate.Sources.Add(new("Vendor", $"{name} · {(costs.Count == 0 ? "cost unavailable" : string.Join(" + ", costs))}",
                    "Game data · shop availability may vary"));
            }
            if (++work % 4 == 0) yield return 0;
        }
        Entries = candidates.Values.Select(c => new CollectionEntry(c.Id, c.Name, c.English, c.Icon,
            c.Tradeability.Count == 0 ? null : c.Tradeability.Any(x => x), null, false, c.Sources.Distinct().ToArray())).ToArray();
    }
}
