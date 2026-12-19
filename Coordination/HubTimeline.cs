using SentinelCore.Diagnostics;
using SentinelHub.Activity;
using SentinelHub.Diagnostics;
using SentinelHub.Readiness;
using SentinelHub.TreasureMaps;

namespace SentinelHub.Coordination;

// No external calls during a game action or while mutating a queue. Only bounded,
// typed changes are dispatched at the end of framework updates, outside this lock.
internal sealed class HubTimeline(Action<SignalKind, int> emit)
{
    private readonly Queue<(SignalKind Kind, int Value)> pending = new();
    private volatile bool hasPending;
    private bool inventoryBusy;

    internal void InventoryBusy(bool active)
    {
        if (inventoryBusy == active) return;
        inventoryBusy = active;
        Add(active ? SignalKind.Busy : SignalKind.Idle);
    }

    private void Add(SignalKind kind, int value = 0)
    {
        lock (pending)
        {
            if (pending.Count >= 256) return;
            pending.Enqueue((kind, value));
            hasPending = true;
        }
    }

    internal void Drain(int limit = 32)
    {
        while (hasPending && limit-- > 0)
        {
            (SignalKind Kind, int Value) entry;
            lock (pending)
            {
                entry = pending.Dequeue();
                hasPending = pending.Count != 0;
            }
            emit(entry.Kind, entry.Value);
        }
    }

    internal void Map(MapChange change, int depth)
    {
        // Restoring an entry must never grant new progress in Goals.
        if (change == MapChange.Added) Add(SignalKind.MapAdded);
        if (change == MapChange.Removed) Add(SignalKind.MapRemoved);
        Add(SignalKind.QueueCount, depth);
    }

    internal void ActionRequest(ReadinessCheck check, bool accepted)
    {
        var kind = check switch
        {
            ReadinessCheck.Repair => SignalKind.Repair,
            ReadinessCheck.Food => SignalKind.Food,
            ReadinessCheck.Materia => SignalKind.Extract,
            ReadinessCheck.Stance => SignalKind.Stance,
            _ => (SignalKind?)null
        };
        if (kind is not { } action) return;
        // Accepted means submitted to the game. It never claims a confirmed outcome.
        Add(action);
        if (!accepted) Add(SignalKind.Rejected);
    }

    internal void Fault(FaultCode code) => Add(code is FaultCode.ConfigurationSaveUnavailable or FaultCode.ExportUnavailable
        or FaultCode.DiscoveryUnavailable ? SignalKind.Error : SignalKind.Warning, (int)code);

    internal void Recorded(ActivityCode code)
    {
        switch (code)
        {
            case ActivityCode.HealthRecovered: Add(SignalKind.DependencyReady); break;
            case ActivityCode.HealthUnavailable: Add(SignalKind.DependencyLost); break;
            case ActivityCode.CompatibilitySuspended: Add(SignalKind.Warning); break;
            case ActivityCode.CompatibilityRecovered: Add(SignalKind.Recovery); break;
            case ActivityCode.ProfileApplied: Add(SignalKind.ProfileApplied); break;
            case ActivityCode.ProfileVerificationFailed: Add(SignalKind.Error); break;
            case ActivityCode.DiagnosticsSaved: Add(SignalKind.Checkpoint); break;
        }
    }
}
