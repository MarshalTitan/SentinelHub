using System.Text.Json;
using SentinelHub.Configuration;

namespace SentinelHub.Configuration
{
    // A dashboard save also writes the active named layout. Isolate the entire
    // library, including the activity-switching preference, while a character
    // layout is active. This local format never crosses the profile IPC.
    internal sealed record DashboardScope(int Schema, DashboardLayout Visible, string Active,
        bool Follow, Dictionary<string, DashboardLayout> Library)
    {
        internal static DashboardScope Capture(HubSettings settings) => new(1,
            new DashboardLayout
            {
                Cards = settings.Cards ?? [], Shortcuts = settings.Shortcuts ?? [],
                Sizes = settings.CardSizes, Content = settings.CardContents
            }.Clean(),
            settings.ActiveLayout, settings.FollowActivity,
            settings.Layouts.ToDictionary(pair => pair.Key, pair => pair.Value.Clean()));

        internal static DashboardScope Read(string json, HubSettings fallback)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 4 * 1024 * 1024)
                throw new InvalidDataException("Invalid dashboard snapshot size.");
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
            var root = doc.RootElement;
            // A previous snapshot may contain only the four visible layout fields.
            // Never treat a partial or empty document as an instruction to hide all cards.
            if (!root.TryGetProperty("Schema", out _))
            {
                if (!root.TryGetProperty("Cards", out _) || !root.TryGetProperty("Shortcuts", out _))
                    throw new InvalidDataException("Unrecognized dashboard.");
                return Capture(fallback) with { Visible = Check(root.Deserialize<DashboardLayout>()) };
            }
            var parsed = root.Deserialize<DashboardScope>();
            if (parsed is not { Schema: 1, Library: not null } || !root.TryGetProperty("Follow", out _) ||
                DashboardLayout.Name(parsed.Active) != parsed.Active ||
                parsed.Library.Keys.Any(k => DashboardLayout.Name(k) != k))
                throw new InvalidDataException("Invalid named dashboard.");
            return parsed with
            {
                Visible = Check(parsed.Visible),
                Library = parsed.Library.ToDictionary(pair => pair.Key, pair => Check(pair.Value))
            };
        }

        private static DashboardLayout Check(DashboardLayout? value)
        {
            if (value is not { Cards: not null, Shortcuts: not null, Sizes: not null, Content: not null })
                throw new InvalidDataException("Incomplete dashboard.");
            var clean = value.Clean();
            if (!value.Cards.SequenceEqual(clean.Cards) || !value.Shortcuts.SequenceEqual(clean.Shortcuts) ||
                value.Sizes.Count != clean.Sizes.Count || value.Content.Count != clean.Content.Count)
                throw new InvalidDataException("Unrecognized dashboard entry.");
            return clean;
        }

        internal void WriteTo(HubSettings destination)
        {
            destination.Cards = Visible.Cards;
            destination.Shortcuts = Visible.Shortcuts;
            destination.CardSizes = Visible.Sizes;
            destination.CardContents = Visible.Content;
            destination.ActiveLayout = Active;
            destination.FollowActivity = Follow;
            destination.Layouts = Library;
        }
    }

    public partial class HubSettings
    {
        internal HubSettings ForSharedSave(string snapshot)
        {
            if (string.IsNullOrEmpty(snapshot)) return this;
            // Preserve runtime type, config version and every unrelated preference.
            // Replace scoped collections with fresh objects, never temporarily edit
            // the live configuration while Dalamud serializes or defers the save.
            var copy = (HubSettings)MemberwiseClone();
            DashboardScope.Read(snapshot, this).WriteTo(copy);
            return copy;
        }
    }
}

namespace SentinelHub.UI
{
    public sealed partial class MainWindow
    {
        private string ScopeSnapshot() => JsonSerializer.Serialize(DashboardScope.Capture(config));

        private void RestoreScope(string snapshot)
        {
            try
            {
                DashboardScope.Read(snapshot, config).WriteTo(config);
                activityLayout = null;
            }
            catch (Exception e) when (e is InvalidDataException or JsonException or InvalidOperationException)
            {
                message = "Character dashboard unavailable. Current layout retained.";
            }
        }

        internal SentinelHub.Configuration.Configuration SharedConfig(SentinelHub.Configuration.Configuration settings)
            => (SentinelHub.Configuration.Configuration)settings.ForSharedSave(priorLayout);
    }
}
