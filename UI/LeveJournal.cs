using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using SentinelHub.Ecosystem;
using S=Lumina.Excel.Sheets;

namespace SentinelHub.UI;

public sealed partial class MainWindow
{
    // A Leves receipt has no guaranteed quest ID. The game can remove a journal row
    // before or after that callback. Match the exact live task name and a single
    // journal exit within two seconds, never a title or a journal change alone.
    internal sealed class LeveJournalState
    {
        private const int Window=2;
        private readonly Dictionary<ushort,long> accepted=[];
        private ulong character;
        private long last,received,removed,started;
        private ushort departed;
        private string? pending;

        private void DiscardPair()
        {
            received=removed=started=0;
            departed=0;
            pending=null;
        }

        internal void Clear()
        {
            DiscardPair();
            character=0;
            accepted.Clear();
            last=0;
        }

        internal LeveRun? Read(ulong who,long now,ReadOnlySpan<ushort> active,string? receipt,Func<ushort,string> title)
        {
            if (who==0 || now<=0 || active.Length>16) { Clear(); return null; }
            for (int i=0;i<active.Length;i++)
                if (active[i]==0 || active[..i].Contains(active[i])) { Clear(); return null; }

            if (character!=who || last==0 || now<last || now-last>Window)
            {
                Clear();
                character=who;
                last=now;
                // Pre-existing rows and rows observed after a loading gap do not
                // have a reliable acceptance timestamp.
                foreach (var id in active) accepted[id]=0;
                return null;
            }

            last=now;
            if ((received>0 && now-received>Window) || (removed>0 && now-removed>Window))
                DiscardPair();
            Span<ushort> missing=stackalloc ushort[16];
            int absent=0;
            foreach (var id in accepted.Keys)
                if (!active.Contains(id)) missing[absent++]=id;
            bool added=false;
            foreach (var id in active) added|=accepted.TryAdd(id,now);
            var began=absent>0?accepted[missing[0]]:0;
            for (int i=0;i<absent;i++) accepted.Remove(missing[i]);

            // Simultaneous exits, substitutions and repeated callbacks are ambiguous.
            if (absent>1 || (absent>0 && (added || departed!=0)) ||
                (added && (pending!=null || departed!=0)) ||
                (receipt!=null && (pending!=null || string.IsNullOrWhiteSpace(receipt))))
            {
                DiscardPair();
                return null;
            }
            if (absent==1)
            {
                departed=missing[0];
                removed=now;
                started=began;
            }
            if (receipt!=null)
            {
                pending=receipt;
                received=now;
            }
            if (pending==null || departed==0) return null;
            var row=departed;
            var at=received;
            var task=pending;
            var elapsed=started>0?at-started:0;
            DiscardPair();
            var label=title(row);
            if (string.IsNullOrWhiteSpace(label) || !string.Equals(task,label,StringComparison.Ordinal)) return null;
            var seconds=elapsed is >0 and <=86400?(int)elapsed:0;
            return new(label,at,seconds,true,seconds==0?"Reward and journal exit · duration unknown":
                "Reward and journal exit · acceptance to reward",row);
        }
    }

    private readonly LeveJournalState journalReadings=new();
    private void ClearLeveJournal()=>journalReadings.Clear();
    private void ObserveLeveJournal()=>SampleLeveRows(null);
    private void RecordLeveReceipt()
    {
        // The caller has already counted the callback in the session total.
        SampleLeveRows(leveTask);
        leveStart=0;
    }

    private unsafe void SampleLeveRows(string? receipt)
    {
        try
        {
            if (owner==0 || readOnly || !Plugin.Framework.IsInFrameworkUpdateThread ||
                !Plugin.Client.IsLoggedIn || !Plugin.Player.IsLoaded || owner!=Plugin.Player.ContentId ||
                Plugin.Client.IsPvPExcludingDen || Plugin.Objects.LocalPlayer==null ||
                Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
            {
                ClearLeveJournal();
                return;
            }

            var quests=QuestManager.Instance();
            if (quests==null) { ClearLeveJournal(); return; }
            Span<ushort> rows=stackalloc ushort[16];
            int count=0;
            foreach (ref var entry in quests->LeveQuests)
            {
                if (entry.LeveId==0) continue;
                if (count==rows.Length) { ClearLeveJournal(); return; }
                rows[count++]=entry.LeveId;
            }
            static string Title(ushort id)=>Plugin.Data.GetExcelSheet<S.Leve>().GetRowOrDefault(id)?.Name.ExtractText()??"";
            if (journalReadings.Read(owner,Clock,rows[..count],receipt,Title) is not {} run) return;
            book.Leves.Insert(0,run);
            if (run.Seconds>0) book.Remember("Leve/ID/"+run.Id,run.Seconds);
            Touch();
        }
        catch { ClearLeveJournal(); }
    }
}
