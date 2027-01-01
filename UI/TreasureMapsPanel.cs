using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using SentinelCore.UI;
using SentinelHub.TreasureMaps;
namespace SentinelHub.UI;

public sealed class TreasureMapsPanel(TreasureSettings settings, Func<TreasureView> view,
    Action<TreasureRequest> request, Action changed, Action save, Func<ImFontPtr>? iconFont = null)
{
    private static float UiScale => ObsidianStyle.Active ? ObsidianStyle.Scale : ImGuiHelpers.GlobalScale;
    internal const string DragPayload = "SHUB_TREASURE_QUEUE";
    private readonly Func<ImFontPtr> icons = iconFont ?? (() => UiBuilder.IconFont);
    private bool confirmClear;
    private Guid hoveredTeleport;
    private bool hoveredFlight;
    private int lastHoverFrame;
    private long previewAfter;
    private static readonly Dictionary<FontAwesomeIcon, string> Glyphs = new[] { FontAwesomeIcon.GripVertical, FontAwesomeIcon.MapMarkerAlt,
        FontAwesomeIcon.Flag, FontAwesomeIcon.LocationArrow, FontAwesomeIcon.ShareAlt, FontAwesomeIcon.Check, FontAwesomeIcon.EllipsisH, FontAwesomeIcon.Undo,
        FontAwesomeIcon.Trash, FontAwesomeIcon.ArrowUp, FontAwesomeIcon.ArrowDown, FontAwesomeIcon.Plus }.ToDictionary(i => i, i => i.ToIconString());
    private readonly Dictionary<string, (string Display, string Widget)> captions = new();
    private (nint Font, nint Icons, float Size, float Spacing) captionKey;
    private TreasureEntry[]? presentedEntries;
    private CardVisual[] presented = [];
    private (float Width, float Size, float Scale, nint Font, nint Icons, Vector2 Padding, Vector2 Spacing, float Inner, bool Compact, bool Fly) presentationKey;
    public void Draw()
    {
        Toggle("Enable Treasure Maps", settings.Enabled, value => settings.Enabled = value);
        ImGui.BeginDisabled(!settings.Enabled);
        var v = view();
        ImGui.TextWrapped("Your deciphered map");
        ImGui.TextWrapped(v.Current?.Location.Label ?? "View or decipher a treasure map to identify its location.");
        ImGui.TextWrapped(v.Detection);
        ImGui.BeginDisabled(!v.Available || v.Current is null);
        if (Button("Open My Map")) Send(TreasureAction.OpenMine);
        if (Button("Add My Map to Queue")) Send(TreasureAction.AddMine);
        ImGui.EndDisabled();
        if (Button(settings.FloatingOpen ? "Hide Floating Queue" : "Show Floating Queue"))
        { settings.FloatingOpen = !settings.FloatingOpen; changed(); save(); }
        DrawOpacity();
        DrawCardOpacity();
        ImGui.Separator(); Queue(v, false); ImGui.Separator();
        ImGui.TextWrapped("Queue settings");
        Toggle("Fly after teleport", settings.FlyAfterTeleport, value => settings.FlyAfterTeleport = value);
        ImGui.TextWrapped("Teleport + Fly uses MappingTheRealm to reach the flag, including dives for recognized Thief's Maps. Travel within the same zone skips the teleport and fare. Use More for the other travel option.");
        Toggle("Automatically detect deciphered maps", settings.DetectDeciphered, value => settings.DetectDeciphered = value);
        Toggle("Show location after deciphering", settings.OpenAfterDecipher, value => settings.OpenAfterDecipher = value);
        Toggle("Show location when viewing a deciphered map", settings.OpenWhenViewed, value => settings.OpenWhenViewed = value);
        Toggle("Add deciphered maps to the queue", settings.AddOwnMap, value => settings.AddOwnMap = value);
        Toggle("Capture Party map flags", settings.CaptureParty, value => settings.CaptureParty = value);
        Toggle("Capture Alliance map flags", settings.CaptureAlliance, value => settings.CaptureAlliance = value);
        var maximum = settings.MaximumEntries; ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderInt("##TreasureMaximum", ref maximum, 5, 200)) { settings.MaximumEntries = maximum; changed(); save(); }
        ImGui.TextWrapped("Maximum queued entries (existing entries are never evicted)");
        ImGui.TextWrapped("Click a location to open its flag. Hover over a travel action to check the destination and gil cost.");
        ImGui.TextWrapped("Chat capture pauses in PvP. Share restores the selected flag and submits /p <flag> to Party chat without opening the map. If submission is unavailable, paste the prepared command manually when prompted.");
        ImGui.TextWrapped("Repeated flags from one owner are ignored. Different owners remain independent. Use Add another for a second map at the same location.");
        if (Button("Clear Entire Queue...")) confirmClear = true;
        if (confirmClear)
        {
            ImGui.TextWrapped("Remove all unfinished maps for this character?");
            if (Button("Confirm Clear Queue")) { Send(TreasureAction.Clear); confirmClear = false; }
            if (Button("Cancel Clear")) confirmClear = false;
        }
        ImGui.EndDisabled();
    }
    internal void DrawOpacity()
    {
        var opacity = (int)MathF.Round(settings.FloatingOpacity * 100);
        ImGui.TextWrapped("Floating queue background opacity");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderInt("##TreasureFloatingOpacity", ref opacity, 20, 100, "%d%%")) settings.FloatingOpacity = opacity / 100f;
        if (ImGui.IsItemDeactivatedAfterEdit()) save();
    }
    internal void DrawCardOpacity()
    {
        var opacity = (int)MathF.Round(settings.FloatingCardOpacity * 100);
        ImGui.TextWrapped("Floating map card opacity");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderInt("##TreasureFloatingCardOpacity", ref opacity, 20, 100, "%d%%")) settings.FloatingCardOpacity = opacity / 100f;
        if (ImGui.IsItemDeactivatedAfterEdit()) save();
    }
    public void Queue(TreasureView v, bool compact)
    {
        PushQueueStyle();
        try { QueueBody(v, compact); }
        finally { PopQueueStyle(); }
    }
    internal bool QueueHeading(TreasureView v)
    {
        const string heading = "TREASURE MAP QUEUE";
        var countLabel = $"{v.Entries.Length} remaining";
        var widthAvailable = ImGui.GetContentRegionAvail().X;
        var edge = ImGui.GetCursorScreenPos().X + widthAvailable;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var countWidth = ImGui.CalcTextSize(countLabel).X;
        var nextInline = v.Entries.Length > 0 && ImGui.CalcTextSize(heading).X + 2 * spacing
            + ControlWidth("Next Map", FontAwesomeIcon.Flag) + countWidth <= widthAvailable;
        if (nextInline) ImGui.AlignTextToFramePadding();
        ImGui.PushTextWrapPos(0); ImGui.TextColored(TreasureQueuePalette.Muted, heading); ImGui.PopTextWrapPos();
        if (nextInline)
        {
            ImGui.SameLine(); ImGui.BeginDisabled(!v.Available);
            var nextFirst = true;
            if (ActionControl("Next Map", FontAwesomeIcon.Flag, edge, ref nextFirst)) Send(TreasureAction.Next);
            ImGui.EndDisabled();
        }
        if (ImGui.GetItemRectMax().X + spacing + countWidth <= edge)
        {
            ImGui.SameLine(); var cursor = ImGui.GetCursorScreenPos(); ImGui.SetCursorScreenPos(new(edge - countWidth, cursor.Y));
            if (nextInline) ImGui.AlignTextToFramePadding();
        }
        ImGui.TextColored(TreasureQueuePalette.Accent, countLabel);
        return nextInline;
    }
    private void QueueBody(TreasureView v, bool compact)
    {
        if (v.Flight is { } flight)
        {
            if (ImGui.Button("Stop flight###Stop flight")) request(new(TreasureAction.StopFlight, flight.EntryId));
            if (ImGui.GetContentRegionAvail().X >= ImGui.GetItemRectSize().X + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(flight.Status).X)
            {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
            }
            ImGui.TextWrapped(flight.Status);
            ImGui.Separator();
        }
        var nextInline = QueueHeading(v);
        if (!v.Available) ImGui.TextWrapped("Log in and enable Treasure Maps to use this character's queue.");
        ImGui.BeginDisabled(!v.Available);
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        var first = true;
        if (!nextInline && v.Entries.Length > 0 && ActionControl("Next Map", FontAwesomeIcon.Flag, right, ref first)) Send(TreasureAction.Next);
        if (v.CanUndo && ActionControl("Undo Complete", FontAwesomeIcon.Undo, right, ref first)) Send(TreasureAction.Undo);
        ImGui.Spacing();
        var rowWidth = ImGui.GetContentRegionAvail().X;
        var cards = Presentations(v.Entries, compact, rowWidth);
        var cardOpacity = compact ? settings.FloatingCardOpacity : 1f;
        for (var i = 0; i < v.Entries.Length; i++)
        {
            var entry = v.Entries[i]; var card = cards[i]; ImGui.PushID(card.Id);
            var start = ImGui.GetCursorScreenPos(); var width = rowWidth;
            var layout = card.Layout;
            var end = start + new Vector2(width, layout.Height);
            var draw = ImGui.GetWindowDrawList();
            var hovered = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(start, end);
            var fill = hovered ? TreasureQueuePalette.CardHover : TreasureQueuePalette.Card;
            draw.AddRectFilled(start, end, ImGui.GetColorU32(fill with { W = fill.W * cardOpacity }), 7 * UiScale);
            draw.AddRect(start, end, ImGui.GetColorU32(i == 0 ? TreasureQueuePalette.Accent with { W = .55f } : TreasureQueuePalette.Border), 7 * UiScale);
            var pad = 12 * UiScale;
            ImGui.SetCursorScreenPos(start + new Vector2(pad, pad));
            EntryLink(entry, i, v.Available, layout.LinkWidth, card.Owner, card.Location, layout.Metadata);
            if (!compact)
            {
                ImGui.SetCursorScreenPos(new(start.X + pad, ImGui.GetCursorScreenPos().Y));
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + layout.LinkWidth);
                ImGui.TextColored(TreasureQueuePalette.Muted, card.Received);
                ImGui.PopTextWrapPos();
            }
            var actions = layout.Inline
                ? start + new Vector2(width - pad - layout.ActionsWidth, pad + (layout.ContentHeight - ImGui.GetFrameHeight()) / 2)
                : start + new Vector2(pad, pad + layout.LinkHeight + 10 * UiScale);
            ImGui.SetCursorScreenPos(actions);
            RowActions(entry, i, v.Entries.Length, end.X - pad, compact, v.Flight?.EntryId);
            ImGui.SetCursorScreenPos(new(start.X, end.Y + Math.Max(0, 10 * UiScale - ImGui.GetStyle().ItemSpacing.Y)));
            ImGui.Dummy(Vector2.Zero); ImGui.PopID();
        }
        if (v.Entries.Length == 0)
        {
            var start = ImGui.GetCursorScreenPos(); var width = ImGui.GetContentRegionAvail().X;
            var pad = 12 * UiScale;
            const string empty = "No unfinished maps. Party flags appear here when capture is enabled.";
            var height = ImGui.CalcTextSize(empty, false, Math.Max(1, width - 2 * pad)).Y + 2 * pad;
            ImGui.GetWindowDrawList().AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(TreasureQueuePalette.Card with { W = cardOpacity }), 7 * UiScale);
            ImGui.SetCursorScreenPos(start + new Vector2(pad));
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - 2 * pad); ImGui.TextUnformatted(empty); ImGui.PopTextWrapPos();
            ImGui.SetCursorScreenPos(new(start.X, start.Y + height)); ImGui.Dummy(Vector2.Zero);
        }
        // Keep action feedback in the Hub page; the floating list is intentionally quiet.
        if (!compact && v.Notice.Length > 0) { ImGui.Spacing(); ImGui.TextWrapped(v.Notice); }
        ImGui.EndDisabled();
    }
    private string TravelLabel(float available) => !settings.FlyAfterTeleport ? "Teleport" :
        ControlWidth("Teleport + Fly", FontAwesomeIcon.LocationArrow) <= available ? "Teleport + Fly" : "TP + Fly";

    internal void RowActions(TreasureEntry entry, int index, int count, float right, bool compact = false, Guid? activeFlight = null)
    {
            var first = true;
            var left = ImGui.GetCursorScreenPos().X;
            var fly = settings.FlyAfterTeleport;
            var label = TravelLabel(right - left);
            if (activeFlight == entry.Id)
            {
                // Keep Stop accessible even when the header has scrolled out of view.
                if (ImGui.Button("Stop###Stop", new(ControlWidth(label, FontAwesomeIcon.LocationArrow), ImGui.GetFrameHeight())))
                    request(new(TreasureAction.StopFlight, entry.Id));
                first = false;
            }
            else
            {
                ImGui.BeginDisabled(activeFlight.HasValue);
                if (ActionControl(label, FontAwesomeIcon.LocationArrow, right, ref first, left: left) && !activeFlight.HasValue)
                    request(new(fly ? TreasureAction.TeleportAndFly : TreasureAction.Teleport, entry.Id));
                else if (ImGui.IsItemHovered() && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    ImGui.SetTooltip(TeleportTooltip(entry.Id, ImGui.GetFrameCount(), Environment.TickCount64, fly));
                ImGui.EndDisabled();
            }
            if (ActionControl("Share", FontAwesomeIcon.ShareAlt, right, ref first, left: left)) request(new(TreasureAction.Share, entry.Id));
            if (ActionControl("Complete", FontAwesomeIcon.Check, right, ref first, left: left)) request(new(TreasureAction.Complete, entry.Id));
            if (!compact)
            {
                Arrow("Move Up", ImGuiDir.Up, TreasureAction.Up, entry.Id, index == 0, right, ref first, left);
                Arrow("Move Down", ImGuiDir.Down, TreasureAction.Down, entry.Id, index == count - 1, right, ref first, left);
            }
            if (ActionControl("More...", FontAwesomeIcon.EllipsisH, right, ref first, false, left)) ImGui.OpenPopup("queue-actions");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("More actions");
            // MenuItem supplies intrinsic text widths. BeginPopup creates an independent
            // auto-sizing popup window and lets ImGui place it inside the viewport.
            if (ImGui.BeginPopup("queue-actions", ImGuiWindowFlags.AlwaysAutoResize))
            {
                if (IconMenuItem("Delete", FontAwesomeIcon.Trash)) request(new(TreasureAction.Delete, entry.Id));
                ImGui.BeginDisabled(index == 0);
                if (IconMenuItem("Move Up", FontAwesomeIcon.ArrowUp) && index > 0) request(new(TreasureAction.Up, entry.Id));
                ImGui.EndDisabled();
                ImGui.BeginDisabled(index == count - 1);
                if (IconMenuItem("Move Down", FontAwesomeIcon.ArrowDown) && index < count - 1) request(new(TreasureAction.Down, entry.Id));
                ImGui.EndDisabled();
                if (IconMenuItem("Add another", FontAwesomeIcon.Plus)) request(new(TreasureAction.AddCopy, entry.Id));
                ImGui.BeginDisabled(activeFlight.HasValue);
                if (IconMenuItem(fly ? "Teleport only" : "Teleport + Fly", FontAwesomeIcon.LocationArrow) && !activeFlight.HasValue)
                    request(new(fly ? TreasureAction.Teleport : TreasureAction.TeleportAndFly, entry.Id));
                else if (ImGui.IsItemHovered() && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    ImGui.SetTooltip(TeleportTooltip(entry.Id, ImGui.GetFrameCount(), Environment.TickCount64, !fly));
                ImGui.EndDisabled();
                ImGui.EndPopup();
            }
    }
    internal string TeleportTooltip(Guid id, int frame, long now, bool fly = false)
    {
        // A brief pass over the button should never trigger a destination lookup.
        if (hoveredTeleport != id || hoveredFlight != fly || frame > lastHoverFrame + 1)
        {
            hoveredTeleport = id;
            hoveredFlight = fly;
            previewAfter = now + 300;
        }
        lastHoverFrame = frame;
        var current = view();
        if (current.Flight is not null) return "Stop the current flight before starting another trip.";
        if (current.Available && current.TeleportHint is { } hint && hint.EntryId == id && hint.IsFlight == fly && hint.Until > now)
            return hint.Text;
        if (current.Available && now >= previewAfter)
        {
            previewAfter = now + 5000;
            request(new(fly ? TreasureAction.PreviewFlight : TreasureAction.PreviewTeleport, id));
        }
        if (fly) return "Fly to this flag with MappingTheRealm. Outside this zone, teleport first. A gil cost may apply.";
        return "Teleport to the nearest unlocked aetheryte for this flag. A gil cost may apply.";
    }
    private void Toggle(string label, bool initial, Action<bool> set)
    {
        var value = initial;
        if (ObsidianStyle.Checkbox(ObsidianStyle.Active ? label : "##" + label, ref value)) { set(value); changed(); save(); }
        if (!ObsidianStyle.Active) { ImGui.SameLine(); ImGui.TextWrapped(label); }
    }
    private static bool Button(string label) => ImGui.Button(label, new Vector2(-1, Math.Max(ImGui.GetFrameHeight(), 28 * UiScale)));
    private bool ActionControl(string label, FontAwesomeIcon icon, float right, ref bool first, bool text = true, float left = float.NaN)
    {
        var width = ControlWidth(label, icon, text);
        PlaceControl(width, right, ref first, left);
        var clicked = ImGui.Button(captions[label].Widget, new(width, ImGui.GetFrameHeight()));
        var min = ImGui.GetItemRectMin(); var size = ImGui.GetItemRectSize();
        ImGui.PushFont(icons()); var glyph = Glyphs[icon]; var measured = ImGui.CalcTextSize(glyph);
        ImGui.GetWindowDrawList().AddText(new(min.X + (text ? ImGui.GetStyle().FramePadding.X : (size.X - measured.X) / 2),
            min.Y + (size.Y - measured.Y) / 2), ImGui.GetColorU32(ImGuiCol.Text), glyph);
        ImGui.PopFont(); return clicked;
    }
    private float ControlWidth(string label, FontAwesomeIcon icon, bool text = true)
    {
        var caption = Caption(label, icon, text);
        return MathF.Ceiling(text ? ImGui.CalcTextSize(caption).X + 2 * ImGui.GetStyle().FramePadding.X : ImGui.GetFrameHeight());
    }
    private void Arrow(string label, ImGuiDir direction, TreasureAction action, Guid id, bool disabled, float right, ref bool first, float left = float.NaN)
    {
        PlaceControl(MathF.Ceiling(ImGui.GetFrameHeight()), right, ref first, left);
        ImGui.BeginDisabled(disabled);
        if (ImGui.ArrowButton(label, direction) && !disabled) request(new(action, id));
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(label);
    }
    private static void PlaceControl(float width, float right, ref bool first, float left = float.NaN)
    {
        if (!first && ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right)
            ImGui.SameLine();
        else if (!first && float.IsFinite(left)) ImGui.SetCursorScreenPos(new(left, ImGui.GetCursorScreenPos().Y));
        first = false;
    }
    private void Send(TreasureAction action) => request(new(action));

    internal static void PushQueueStyle()
    {
        var scale = UiScale;
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 6) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(7, 6) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1);
        ImGui.PushStyleColor(ImGuiCol.Text, TreasureQueuePalette.Text);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, TreasureQueuePalette.Muted);
        ImGui.PushStyleColor(ImGuiCol.Button, TreasureQueuePalette.Button);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, TreasureQueuePalette.ButtonHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, TreasureQueuePalette.ButtonActive);
        ImGui.PushStyleColor(ImGuiCol.Border, TreasureQueuePalette.Border);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, TreasureQueuePalette.Card);
        ImGui.PushStyleColor(ImGuiCol.Header, TreasureQueuePalette.ButtonActive);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, TreasureQueuePalette.ButtonHover);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, TreasureQueuePalette.ButtonActive);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, TreasureQueuePalette.Accent);
    }
    internal static void PopQueueStyle() { ImGui.PopStyleVar(6); ImGui.PopStyleColor(11); }
    private unsafe string Caption(string label, FontAwesomeIcon icon, bool text = true)
    {
        var key = ((nint)ImGui.GetFont().Handle, (nint)icons().Handle, ImGui.GetFontSize(), ImGui.GetStyle().ItemInnerSpacing.X);
        if (captionKey != key) { captions.Clear(); captionKey = key; }
        if (captions.TryGetValue(label, out var existing)) return existing.Display;
        if (!text) { captions[label] = ("", "###" + label); return ""; }
        ImGui.PushFont(icons()); var width = ImGui.CalcTextSize(Glyphs[icon]).X; ImGui.PopFont();
        var spaces = (int)Math.Ceiling((width + ImGui.GetStyle().ItemInnerSpacing.X) / Math.Max(1, ImGui.CalcTextSize(" ").X));
        var display = new string(' ', spaces) + label;
        captions[label] = (display, display + "###" + (label == "TP + Fly" ? "Teleport + Fly" : label));
        return display;
    }
    internal readonly record struct LinkLayout(float OwnerWidth, float LocationWidth, float Height, bool Inline);
    internal readonly record struct CardLayout(float Height, float LinkWidth, float LinkHeight, float ContentHeight, float ActionsWidth, bool Inline, LinkLayout Metadata);
    internal sealed record CardVisual(string Id, string Owner, string Location, string Received, CardLayout Layout);
    internal unsafe CardVisual[] Presentations(TreasureEntry[] entries, bool compact, float width)
    {
        var style = ImGui.GetStyle();
        var key = (width, ImGui.GetFontSize(), UiScale, (nint)ImGui.GetFont().Handle, (nint)icons().Handle,
            style.FramePadding, style.ItemSpacing, style.ItemInnerSpacing.X, compact, settings.FlyAfterTeleport);
        if (ReferenceEquals(entries, presentedEntries) && presentationKey == key) return presented;
        presentationKey = key; presentedEntries = entries;
        var next = new CardVisual[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i]; var owner = $"{i + 1}. {entry.Owner.Name}"; var location = entry.Location.Label;
            var received = "Received " + entry.ReceivedAt.ToLocalTime().ToString("g");
            next[i] = new(entry.Id.ToString("N"), owner, location, received, MeasureCard(owner, location, received, compact, width));
        }
        return presented = next;
    }
    internal CardLayout MeasureCard(TreasureEntry entry, int index, bool compact, float width)
        => MeasureCard($"{index + 1}. {entry.Owner.Name}", entry.Location.Label, "Received " + entry.ReceivedAt.ToLocalTime().ToString("g"), compact, width);
    private CardLayout MeasureCard(string owner, string location, string received, bool compact, float width)
    {
        var style = ImGui.GetStyle(); var scale = UiScale; var pad = 12 * scale; var gap = 10 * scale;
        var available = Math.Max(1, width - 2 * pad);
        Span<float> controls = stackalloc float[compact ? 4 : 6];
        controls[0] = ControlWidth(TravelLabel(available), FontAwesomeIcon.LocationArrow);
        controls[1] = ControlWidth("Share", FontAwesomeIcon.ShareAlt);
        controls[2] = ControlWidth("Complete", FontAwesomeIcon.Check);
        controls[3..].Fill(MathF.Ceiling(ImGui.GetFrameHeight()));
        var actions = (controls.Length - 1) * style.ItemSpacing.X + 2; foreach (var w in controls) actions += w;
        var inline = available >= 220 * scale + gap + actions;
        var linkWidth = inline ? available - actions - gap : available;
        var metadata = MeasureLink(owner, location, linkWidth);
        // Prefer a single metadata line over side-by-side actions when the full card fits both labels.
        if (inline && !metadata.Inline)
        {
            var full = MeasureLink(owner, location, available);
            if (full.Inline) { inline = false; linkWidth = available; metadata = full; }
        }
        var linkHeight = metadata.Height;
        if (!compact) linkHeight += style.ItemSpacing.Y + ImGui.CalcTextSize(received, false, linkWidth).Y;
        var rows = 1; float used = 0;
        foreach (var w in controls)
        {
            if (used > 0 && used + style.ItemSpacing.X + w > available) { rows++; used = 0; }
            used += (used > 0 ? style.ItemSpacing.X : 0) + w;
        }
        var actionHeight = rows * ImGui.GetFrameHeight() + (rows - 1) * style.ItemSpacing.Y;
        var contentHeight = inline ? Math.Max(linkHeight, ImGui.GetFrameHeight()) : linkHeight + gap + actionHeight;
        return new(contentHeight + 2 * pad, linkWidth, linkHeight, contentHeight, actions, inline, metadata);
    }

    private LinkLayout MeasureLink(string owner, string location, float width)
    {
        var style = ImGui.GetStyle();
        ImGui.PushFont(icons());
        var iconWidth = Math.Max(ImGui.CalcTextSize(Glyphs[FontAwesomeIcon.GripVertical]).X, ImGui.CalcTextSize(Glyphs[FontAwesomeIcon.MapMarkerAlt]).X);
        var iconHeight = ImGui.GetFontSize(); ImGui.PopFont();
        var prefix = iconWidth + style.ItemInnerSpacing.X;
        var ownerWidth = MathF.Ceiling(prefix + ImGui.CalcTextSize(owner).X) + 1;
        var locationWidth = MathF.Ceiling(prefix + ImGui.CalcTextSize(location).X) + 1;
        var inline = ownerWidth + style.ItemSpacing.X + locationWidth <= width;
        if (inline) return new(ownerWidth, locationWidth, Math.Max(iconHeight, ImGui.GetTextLineHeight()), true);
        var wrap = Math.Max(1, width - prefix);
        var height = Math.Max(iconHeight, ImGui.CalcTextSize(owner, false, wrap).Y)
            + style.ItemSpacing.Y + Math.Max(iconHeight, ImGui.CalcTextSize(location, false, wrap).Y);
        return new(width, width, height, false);
    }

    private bool IconMenuItem(string label, FontAwesomeIcon icon)
    {
        // Keep MenuItem's intrinsic size and native hit box, reserving an icon column.
        var indent = (int)Math.Ceiling((ImGui.GetFontSize() + ImGui.GetStyle().ItemInnerSpacing.X)
            / Math.Max(1, ImGui.CalcTextSize(" ").X));
        var clicked = ImGui.MenuItem(new string(' ', indent) + label + "##" + label);
        var min = ImGui.GetItemRectMin(); var height = ImGui.GetItemRectSize().Y;
        ImGui.PushFont(icons());
        var glyph = Glyphs[icon]; var size = ImGui.CalcTextSize(glyph);
        ImGui.GetWindowDrawList().AddText(new(min.X + ImGui.GetStyle().ItemSpacing.X / 2,
            min.Y + (height - size.Y) / 2), ImGui.GetColorU32(ImGuiCol.Text), glyph);
        ImGui.PopFont();
        return clicked;
    }

    // Shared by both windows. Only explicit drops publish work; hover and previews are read-only.
    internal unsafe void EntryLink(TreasureEntry entry, int index, bool available = true, float width = 0, string? owner = null, string? location = null, LinkLayout? measured = null)
    {
        if (width <= 0) width = ImGui.GetContentRegionAvail().X;
        owner ??= $"{index + 1}. {entry.Owner.Name}";
        location ??= entry.Location.Label;
        var layout = measured ?? MeasureLink(owner, location, width);
        ImGui.BeginGroup();
        LinkLine(FontAwesomeIcon.GripVertical, owner, layout.OwnerWidth, TreasureQueuePalette.Text, wrap: !layout.Inline);
        if (layout.Inline) ImGui.SameLine();
        LinkLine(FontAwesomeIcon.MapMarkerAlt, location, layout.LocationWidth, TreasureQueuePalette.Link, true, wrap: !layout.Inline);
        ImGui.EndGroup();
        if (!available) return;
        var min = ImGui.GetItemRectMin(); var max = ImGui.GetItemRectMax();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Drag this map to reorder. Click to open its flag.");
        if (ImGui.IsItemHovered() && ImGui.IsMouseReleased(ImGuiMouseButton.Left)
            && ImGui.GetIO().MouseDragMaxDistanceSqr[0] < MathF.Pow(ImGui.GetIO().MouseDragThreshold, 2))
            request(new(TreasureAction.Open, entry.Id));
        if (ImGui.BeginDragDropSource(ImGuiDragDropFlags.SourceAllowNullId))
        {
            Span<byte> id = stackalloc byte[16]; entry.Id.TryWriteBytes(id);
            ImGui.SetDragDropPayload(DragPayload, id, ImGuiCond.Once);
            ImGui.TextUnformatted(entry.Owner.Name); ImGui.TextWrapped(entry.Location.Label);
            ImGui.EndDragDropSource();
        }
        if (ImGui.BeginDragDropTarget())
        {
            var payload = ImGui.AcceptDragDropPayload(DragPayload, ImGuiDragDropFlags.AcceptBeforeDelivery);
            if (payload.Handle != null && payload.DataSize == 16)
            {
                var source = new Guid(new ReadOnlySpan<byte>(payload.Data, 16));
                if (source != entry.Id)
                {
                    var after = ImGui.GetMousePos().Y >= (min.Y + max.Y) / 2;
                    var y = after ? max.Y : min.Y;
                    ImGui.GetWindowDrawList().AddLine(new(min.X, y), new(max.X, y),
                        ImGui.GetColorU32(ImGuiCol.CheckMark), 2 * UiScale);
                    if (payload.IsDelivery()) request(new(after ? TreasureAction.MoveAfter : TreasureAction.MoveBefore, source, entry.Id));
                }
            }
            ImGui.EndDragDropTarget();
        }
    }
    private void LinkLine(FontAwesomeIcon icon, string label, float width, Vector4 colour, bool underline = false, bool wrap = true)
    {
        ImGui.BeginGroup();
        var start = ImGui.GetCursorScreenPos();
        ImGui.PushFont(icons());
        var column = Math.Max(ImGui.CalcTextSize(Glyphs[FontAwesomeIcon.GripVertical]).X, ImGui.CalcTextSize(Glyphs[FontAwesomeIcon.MapMarkerAlt]).X);
        ImGui.TextColored(underline ? TreasureQueuePalette.Link : TreasureQueuePalette.Muted, Glyphs[icon]); ImGui.PopFont();
        ImGui.SameLine(); var cursor = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new(start.X + column + ImGui.GetStyle().ItemInnerSpacing.X, cursor.Y));
        // A measured single-line pair must not be re-wrapped at fractional font scales.
        ImGui.PushTextWrapPos(wrap ? ImGui.GetCursorPosX() + Math.Max(1, width - column - ImGui.GetStyle().ItemInnerSpacing.X) : -1);
        ImGui.TextColored(colour, label); ImGui.PopTextWrapPos();
        if (underline && ImGui.GetItemRectSize().Y <= ImGui.GetTextLineHeight() + 1)
        {
            var min = ImGui.GetItemRectMin(); var max = ImGui.GetItemRectMax();
            ImGui.GetWindowDrawList().AddLine(new(min.X, max.Y - 1), new(max.X, max.Y - 1), ImGui.GetColorU32(colour));
        }
        ImGui.EndGroup();
    }
}
