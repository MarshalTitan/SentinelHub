using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace SentinelHub.TreasureMaps;

public enum TreasureShareResult { Unavailable, NoParty, FlagUnavailable, Prepared, Submitted, Unconfirmed }

// The only command this surface can submit is a constant, user-requested Party flag.
// No hooks, packet injection, arbitrary command text, or calls to ICommandManager/IChatGui.Print.
internal sealed unsafe class TreasurePartyShare(IClientState client, IPlayerState player, IPartyList party,
    ICondition condition, IFramework framework, ISigScanner scanner)
{
    internal const string Command = "/p <flag>";
    public TreasureShareResult Share(TreasureLocation location)
    {
        if (!framework.IsInFrameworkUpdateThread || !client.IsLoggedIn || !player.IsLoaded || client.IsPvP
            || condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51]
            || condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78]
            || client.IsGPosing) return TreasureShareResult.Unavailable;
        if (!location.Valid || !TryWorld(location.RawX, out var x) || !TryWorld(location.RawY, out var y))
            return TreasureShareResult.FlagUnavailable;
        var submissionAttempted = false;
        var flagPrepared = false;
        try
        {
            if (!HasParty()) return TreasureShareResult.NoParty;
            if (!InText((nint)AgentMap.MemberFunctionPointers.SetFlagMapMarker))
                return TreasureShareResult.FlagUnavailable;
            var ui = UIModule.Instance();
            var map = AgentMap.Instance();
            if (ui == null || map == null) return TreasureShareResult.Unavailable;
            var shell = ui->GetRaptureShellModule();
            if (shell == null || shell->IsTextCommandUnavailable || shell->MacroLocked)
                return TreasureShareResult.Unavailable;

            // AgentMap's maintained world-position overload clears this count before setting
            // a replacement. Use its typed float overload to avoid extra rounding of raw units.
            var count = map->FlagMarkerCount;
            if (count > 1) return TreasureShareResult.FlagUnavailable;
            var previous = count == 1 ? map->FlagMapMarkers[0] : default;
            map->FlagMarkerCount = 0;
            map->SetFlagMapMarker(location.TerritoryId, location.MapId, x, y);
            if (map->FlagMarkerCount != 1 || !Matches(location, map->FlagMapMarkers[0]))
            {
                map->FlagMarkerCount = 0;
                if (count == 1) map->SetFlagMapMarker(previous.TerritoryId, previous.MapId, previous.XFloat, previous.YFloat, previous.MapMarker.IconId);
                return TreasureShareResult.FlagUnavailable;
            }
            flagPrepared = true;

            // If command submission is unavailable after the flag was verified, provide
            // the distinct manual-send fallback. Never call OpenMapWithMapLink here.
            if (!InText((nint)UIModule.MemberFunctionPointers.ProcessChatBoxEntry)
                || !InText((nint)Utf8String.MemberFunctionPointers.Ctor)
                || !InText((nint)Utf8String.MemberFunctionPointers.SetString)
                || !InText((nint)Utf8String.MemberFunctionPointers.Dtor))
                return TreasureShareResult.Prepared;

            Utf8String command = default;
            command.Ctor();
            try
            {
                command.SetString(Command);
                // The native UI entry point expands <flag> and dispatches the normal
                // Party command. It returns void; we cannot claim server delivery.
                submissionAttempted = true;
                ui->ProcessChatBoxEntry(&command, 0, false);
                return TreasureShareResult.Submitted;
            }
            finally { command.Dtor(); }
        }
        catch
        {
            return submissionAttempted ? TreasureShareResult.Unconfirmed
                : flagPrepared ? TreasureShareResult.Prepared : TreasureShareResult.Unavailable;
        }
    }
    private bool HasParty()
    {
        if (party.Length is >= 2 and <= 8) return true;
        // Dalamud's IPartyList covers the local group; use the current typed
        // cross-realm group API only when the client reports cross-world membership.
        return condition[ConditionFlag.ParticipatingInCrossWorldPartyOrAlliance]
            && InText((nint)InfoProxyCrossRealm.MemberFunctionPointers.IsCrossRealmParty)
            && InText((nint)InfoProxyCrossRealm.MemberFunctionPointers.IsLocalPlayerInParty)
            && InText((nint)InfoProxyCrossRealm.MemberFunctionPointers.GetPartyMemberCount)
            && InfoProxyCrossRealm.IsCrossRealmParty() && InfoProxyCrossRealm.IsLocalPlayerInParty()
            && InfoProxyCrossRealm.GetPartyMemberCount() is >= 2 and <= 8;
    }
    private bool InText(nint address)
    {
        var start = scanner.Module.BaseAddress + (nint)scanner.TextSectionOffset;
        return address != 0 && address >= start && address - start < scanner.TextSectionSize;
    }
    internal static bool TryWorld(int raw, out float world)
    {
        world = raw / 1000f;
        return RawMatches(raw, world);
    }
    private static bool RawMatches(int raw, float world) =>
        float.IsFinite(world) && Math.Round((double)world * 1000, MidpointRounding.AwayFromZero) == raw;
    internal static bool Matches(TreasureLocation location, FlagMapMarker marker) =>
        marker.TerritoryId == location.TerritoryId && marker.MapId == location.MapId
        && RawMatches(location.RawX, marker.XFloat) && RawMatches(location.RawY, marker.YFloat);
}
