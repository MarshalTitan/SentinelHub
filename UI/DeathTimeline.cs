using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using SentinelCore.UI;
using SentinelHub.DeathRecaps;
using Palette = SentinelCore.UI.SentinelThemePalette;
using Sheets = Lumina.Excel.Sheets;

namespace SentinelHub.UI;

public sealed partial class DeathRecapsPanel
{
    private sealed record TimelineRow(RecapLine Line, float Position, string Stamp, string Name,
        string From, string Effect, string Hp, string Information, GameIconKind Icon, uint RowId);

    private DeathAnalysis analysis = null!;
    private TimelineRow[] rows = [], activeRows = [];
    private string rewindMessage = "", intervalsText = "", contributors = "", sampleContext = "", graphStart = "";
    private TimelineRow? described;
    private string description = "";

    private static string Amount(long? amount) => amount?.ToString("N0") ?? "Unavailable";
    private string Source(RecapEvent e) => e.SourceToken == -1 ? "Self" :
        privacy && e.SourceIsPlayer ? e.SourceToken > 0 ? $"Player {e.SourceToken}" : "Player" :
        string.IsNullOrWhiteSpace(e.Source) ? "Unavailable" : e.Source;
    private static string StatusType(StatusRole role) => role switch {
        StatusRole.PeriodicDamage => "Damage over time",
        StatusRole.Vulnerability => "Vulnerability",
        StatusRole.Mitigation => "Mitigation",
        StatusRole.Shield => "Barrier",
        StatusRole.Buff => "Buff",
        StatusRole.Debuff => "Debuff",
        _ => "Status"
    };
    private static Vector4 Tone(RecapLine line) => line.Change switch {
        RecapChange.Damage => Palette.Error,
        RecapChange.Healing => Palette.Teal,
        RecapChange.Shield => Palette.Violet,
        RecapChange.Removed => Palette.Muted,
        _ => line.Status?.Role switch {
            StatusRole.Shield => Palette.Violet,
            StatusRole.Mitigation => Palette.AccentStrong,
            StatusRole.Vulnerability => Obsidian.Color(Obsidian.Gold),
            StatusRole.Debuff or StatusRole.PeriodicDamage => Palette.Rose,
            StatusRole.Buff or StatusRole.Unknown => Palette.Accent,
            _ => Palette.Text
        }
    };

    private void BuildTimeline(DeathRecord record)
    {
        described = null;
        rows = analysis.Lines.Select(line => {
            var e = line.Event;
            var status = line.Status;
            var action = line.Change is RecapChange.Damage or RecapChange.Healing;
            var age = (e.At - record.At).TotalSeconds;
            var position = Math.Clamp((float)(1 + age / analysis.Seconds), 0f, 1f);
            var name = status?.Name ?? (action ? e.Ability : line.Change == RecapChange.Shield ? "Shield sample" :
                e.Hp == 0 ? "Death observed" : "HP sample");
            var from = action ? Source(e) : status?.Origin ?? "Unavailable";
            var effect = line.Change switch {
                RecapChange.Damage => e.Amount is {} dmg ? $"−{dmg:N0}" : "Damage",
                RecapChange.Healing => e.Amount is {} heal ? $"+{heal:N0}" : "Healing",
                RecapChange.Shield => $"{line.PreviousShield?.ToString() ?? "?"}% → {e.ShieldPercent}%",
                RecapChange.Present => "Present",
                RecapChange.Applied => "Gained",
                RecapChange.Removed => "Removed",
                RecapChange.Stacks => "Stacks",
                _ => e.MaxHp > 0 ? $"{(double)e.Hp!.Value / e.MaxHp.Value:P0}" : "Observed"
            };
            if (status?.Stacks > 0) effect += $" ×{status.Stacks}";
            var hp = $"{line.SampleBefore?.ToString("N0") ?? "?"} → {line.SampleAfter?.ToString("N0") ?? "?"}";
            var evidence = status != null ? StatusType(status.Role) + " · sampled" : e.Evidence;
            if (action && e.SourceJob > 0) evidence += $" · Job {e.SourceJob}";
            return new TimelineRow(line, position, $"{age:0.00}s", name, from, effect, hp, evidence,
                status != null ? GameIconKind.Status : GameIconKind.Action, status?.Id ?? e.ActionId);
        }).ToArray();
        graphStart = $"−{analysis.Seconds}s";
        intervalsText = string.Join("     ", analysis.Damage.Select(w => $"{w.Seconds}s   {w.Amount?.ToString("N0") ?? "—"}"));
        string distinct = analysis.Attackers > 0 ? (analysis.UnknownAttackers ? "at least " : "") + analysis.Attackers : "Unavailable";
        string healing = analysis.LastHealingSeconds is {} since ? $"{since:F2}s before death" : "Unavailable";
        contributors = $"Attackers observed in 60s   {distinct}     Last captured heal   {healing}";
        var alive = analysis.LastAlive;
        activeRows = alive is null ? [] : (analysis.Active ?? []).Select(status => {
            var line = new RecapLine(alive, RecapChange.Present, status, null, alive.Hp, alive.ShieldPercent);
            var role = StatusType(status.Role);
            var name = status.Stacks > 0 ? $"{status.Name} ×{status.Stacks}" : status.Name;
            return new TimelineRow(line, 0, "Last living sample", role + " · " + name, status.Origin ?? "Unavailable",
                "Present", Value(alive.Hp), role + " · sampled", GameIconKind.Status, status.Id);
        }).ToArray();
        sampleContext = alive is null ? "Last living sample unavailable." :
            $"Last living sample · {(record.At - alive.At).TotalSeconds:F2}s before death · HP {Value(alive.Hp)}/{Value(alive.MaxHp)} · shield {alive.ShieldPercent?.ToString() ?? "?"}%";
    }

    private void DrawTimeline(DeathRecord record)
    {
        ImGui.TextColored(Palette.Accent, "Incoming damage by time before death");
        ImGui.TextWrapped(intervalsText);
        ImGui.TextWrapped(contributors);
        ImGui.TextWrapped("Amounts come from captured action effects. Coverage can be partial. A dash means no amount was captured. Effective healing, absorbed damage and the cause of an HP change may be unknown.");
        ImGui.Separator();
        ImGui.TextWrapped(sampleContext);
        if (activeRows.Length > 0) {
            ImGui.TextWrapped("Statuses at last living sample · checked approximately once per second");
            foreach (var item in activeRows) {
                DrawIcon(item, ImGui.GetTextLineHeight() * 1.2f);
                ImGui.SameLine();
                ColouredText(Tone(item.Line), item.Name);
            }
        }
        else ImGui.TextWrapped(analysis.Active is null ? "Status data unavailable." : "No active statuses observed in the last living sample.");
        if (record.Fatal is { ActionId: > 0 } fatalHit && Plugin.Icons is {} game) {
            game.Draw(GameIconKind.Action, fatalHit.ActionId, new Vector2(ImGui.GetTextLineHeight() * 1.3f));
            ImGui.SameLine(); ColouredText(Palette.Error, "Confirmed killing blow · " + fatalHit.Ability);
        }
        ImGui.Separator();
        ImGui.TextColored(Palette.Accent, "HP history · sampled percentage");
        DrawGraph(record);
        ImGui.TextWrapped("HP shows nearby samples before and after. Several actions can share a sample pair. ? means unavailable. Hover icons for details.");
        if (analysis.LateEvents > 0) ImGui.TextWrapped("Observations timestamped after death were excluded.");
        if (analysis.Limited) ImGui.TextWrapped("Status display limit reached. Some changes are hidden.");
        if (rows.Length == 0) { ImGui.TextWrapped("No events in this window."); return; }
        DrawTable();
    }

    private static void ColouredText(Vector4 colour, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, colour);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private void DrawTable()
    {
        var unit = ImGui.GetTextLineHeight();
        bool wide = ImGui.GetContentRegionAvail().X > unit * 33;
        if (!ImGui.BeginTable("##DeathTimeline", wide ? 4 : 2,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY,
            new Vector2(0, unit * 18))) return;
        try {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("-60.00s").X + 4);
            ImGui.TableSetupColumn(wide ? "Action or status" : "Observation", ImGuiTableColumnFlags.WidthStretch, 1.3f);
            if (wide) {
                ImGui.TableSetupColumn("Effect", ImGuiTableColumnFlags.WidthStretch, .73f);
                ImGui.TableSetupColumn("HP before → after", ImGuiTableColumnFlags.WidthStretch, 1.12f);
            }
            ImGui.TableHeadersRow();
            foreach (var row in rows) {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Stamp);
                ImGui.TableNextColumn();
                if (row.Line.Status != null || row.Line.Change is RecapChange.Damage or RecapChange.Healing) {
                    DrawIcon(row, unit * 1.3f); ImGui.SameLine();
                }
                ImGui.TextWrapped(row.Name);
                if (row.Line.Change is RecapChange.Damage or RecapChange.Healing) ColouredText(Palette.Muted, row.From);
                if (wide) ImGui.TableNextColumn();
                ColouredText(Tone(row.Line), row.Effect);
                if (wide) ImGui.TableNextColumn();
                ImGui.TextWrapped(row.Hp);
            }
        }
        finally { ImGui.EndTable(); }
    }

    private void DrawGraph(DeathRecord record)
    {
        if (analysis.Samples.Length == 0) { ImGui.TextWrapped("No HP observations."); return; }
        var unit = ImGui.GetTextLineHeight();
        var width = ImGui.GetContentRegionAvail().X;
        if (width < 6 * unit) return;
        var size = new Vector2(width, unit * 10);
        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);
        if (!ImGui.IsItemVisible()) return;
        var next = ImGui.GetCursorScreenPos();
        var canvas = ImGui.GetWindowDrawList();
        var pad = unit * .9f;
        var span = width - 2 * pad;
        static uint Ink(Vector4 tint) => ImGui.ColorConvertFloat4ToU32(tint);
        canvas.AddRectFilled(start, start + size, Ink(Palette.SurfaceRail), 5 * ImGuiHelpers.GlobalScale);
        var top = start.Y + unit * 3.7f;
        var bottom = start.Y + unit * 8.1f;
        for (float ratio = 0; ratio <= 1; ratio += .5f) {
            var y = bottom + ratio * (top - bottom);
            canvas.AddLine(new(start.X + pad, y), new(start.X + width - pad, y), Ink(Palette.Border));
        }
        canvas.AddText(new(start.X + pad, bottom + unit * .35f), Ink(Palette.Muted), graphStart);
        canvas.AddText(new(start.X + width - pad - ImGui.CalcTextSize("0s").X, bottom + unit * .35f), Ink(Palette.Muted), "0s");
        Vector2? last = null;
        foreach (var e in analysis.Samples) {
            if (e.MaxHp is not > 0 || !e.Hp.HasValue) { last = null; continue; }
            var t = (float)(1 + (e.At - record.At).TotalSeconds / analysis.Seconds);
            var p = new Vector2(start.X + pad + span * t, bottom + (top - bottom) * Math.Clamp((float)e.Hp.Value / e.MaxHp.Value, 0f, 1f));
            if (last is {} prior) canvas.AddLine(prior, p, Ink(Palette.Accent), Math.Max(1.5f, unit * .12f));
            canvas.AddCircleFilled(p, unit * .16f, Ink(e.Hp == 0 ? Palette.Error : Palette.AccentStrong));
            last = p;
        }
        var marker = unit * 1.34f;
        var actionX = float.NegativeInfinity;
        var statusX = float.NegativeInfinity;
        // Reserve one lane each for actions and statuses. Prefer the latest event
        // in a dense cluster. Every event remains visible in the table.
        for (int i = rows.Length - 1; i >= 0; i--) {
            var item = rows[i];
            if (item.RowId == 0) continue;
            bool status = item.Icon == GameIconKind.Status;
            var x = start.X + pad + span * item.Position;
            ref var previous = ref (status ? ref statusX : ref actionX);
            if (MathF.Abs(previous - x) < marker + unit * .18f) continue;
            previous = x;
            var y = start.Y + unit * (status ? .2f : 1.91f);
            var pos = new Vector2(x - marker / 2, y);
            var tint = Ink(Tone(item.Line));
            canvas.AddLine(new(x, y + marker), new(x, bottom), Ink(Tone(item.Line) with { W = .32f }));
            canvas.AddRectFilled(pos - new Vector2(1.5f), pos + new Vector2(marker + 1.5f), tint, 2f);
            ImGui.SetCursorScreenPos(pos);
            DrawIcon(item, marker);
        }
        ImGui.SetCursorScreenPos(next);
    }

    private void DrawIcon(TimelineRow row, float size)
    {
        var box = new Vector2(size);
        if (!ImGui.IsRectVisible(box) || Plugin.Icons is not {} game) { ImGui.Dummy(box); return; }
        game.Draw(row.Icon, row.RowId, box);
        if (!ImGui.IsItemHovered()) return;
        if (!ReferenceEquals(described, row)) {
            described = row;
            description = Describe(row.Icon, row.RowId);
        }
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 23 * ImGui.GetTextLineHeight());
        try {
            ImGui.TextColored(Tone(row.Line), row.Name);
            ImGui.TextUnformatted(description);
            ImGui.TextUnformatted($"Source  {row.From}");
            ImGui.TextUnformatted($"{row.Stamp} · {row.Effect} · HP {row.Hp}");
            ImGui.TextUnformatted(row.Information);
            if (row.RowId > 0) ImGui.TextDisabled($"{row.Icon} #{row.RowId}");
        }
        finally { ImGui.PopTextWrapPos(); ImGui.EndTooltip(); }
    }

    private static string Describe(GameIconKind kind, uint id)
    {
        try {
            if (Plugin.Data != null && id > 0) {
                if (kind == GameIconKind.Status && Plugin.Data.GetExcelSheet<Sheets.Status>().TryGetRow(id, out var status)) {
                    var detail = status.Description.ExtractText();
                    if (!string.IsNullOrWhiteSpace(detail)) return detail;
                }
                if (kind == GameIconKind.Action && Plugin.Data.GetExcelSheet<Sheets.ActionTransient>().TryGetRow(id, out var action)) {
                    var detail = action.Description.ExtractText();
                    if (!string.IsNullOrWhiteSpace(detail)) return detail;
                }
            }
        } catch { /* Enemy actions and removed rows need no additional services. */ }
        return "No local description available.";
    }

    private void Rewind(DeathRecord record)
    {
        ImGui.BeginDisabled(record.Synthetic);
        if (ImGui.Button("View in Sentinel Rewind", new Vector2(-1, 0))) rewindMessage = Focus(Plugin.Pi, record);
        ImGui.EndDisabled();
        if (rewindMessage.Length != 0) ImGui.TextWrapped(rewindMessage);
    }

    public static string Focus(IDalamudPluginInterface? pi, DeathRecord record)
    {
        const string unavailable = "Sentinel Rewind is unavailable. Enable or update it to review this death.";
        if (record.Synthetic) return "Synthetic previews have no recording.";
        if (pi is null) return unavailable;
        try {
            var endpoint = pi.GetIpcSubscriber<long, bool>("SentinelRewind.Focus.v1");
            if (!endpoint.HasFunction) return unavailable;
            return endpoint.InvokeFunc(record.At.ToUnixTimeMilliseconds())
                ? "Opened Sentinel Rewind at the nearest recorded event."
                : "No matching recording was found in Sentinel Rewind.";
        } catch { return unavailable; }
    }
}
