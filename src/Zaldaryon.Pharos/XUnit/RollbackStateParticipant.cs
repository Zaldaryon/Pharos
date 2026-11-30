using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Vintagestory.API.Common;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>A mod-owned in-memory state surface that must be restored between rollback scenarios.</summary>
public interface IRollbackStateParticipant
{
    /// <summary>A stable, unique name for this state surface, such as <c>mymod:bank</c>.</summary>
    string Name { get; }

    /// <summary>Captures an isolated snapshot. The returned value must not change as the live system changes.</summary>
    object? Capture(ICoreAPI api);

    /// <summary>Restores the value returned by <see cref="Capture"/>.</summary>
    void Restore(ICoreAPI api, object? snapshot);

    /// <summary>Returns a deterministic representation of the state that <see cref="Capture"/> covers.</summary>
    string StateHash(ICoreAPI api);
}

/// <summary>Registers a mod-owned participant for one server or client API instance.</summary>
public static class RollbackStateParticipants
{
    private static readonly ConditionalWeakTable<ICoreAPI, RegistrationSet> s_byApi = new();

    /// <summary>
    /// Registers a participant for the lifetime of this API instance. Register it from the mod's
    /// server-side or client-side startup hook. The registration is included in the next rollback
    /// baseline and is restored and checked when that host is reused.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="api"/> or <paramref name="participant"/> is null.</exception>
    /// <exception cref="ArgumentException">The participant name is empty or already registered for this API.</exception>
    public static IDisposable Register(ICoreAPI api, IRollbackStateParticipant participant)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentException.ThrowIfNullOrWhiteSpace(participant.Name);

        RegistrationSet set = s_byApi.GetValue(api, static _ => new RegistrationSet());
        lock (set)
        {
            if (set.Participants.Any(existing => string.Equals(existing.Name, participant.Name, StringComparison.Ordinal)))
            {
                throw new ArgumentException($"A rollback participant named '{participant.Name}' is already registered for this API.", nameof(participant));
            }

            set.Participants.Add(participant);
        }

        return new Registration(set, participant);
    }

    internal static RollbackParticipantCheckpoint Capture(ICoreAPI api)
    {
        if (!s_byApi.TryGetValue(api, out RegistrationSet? set)) return RollbackParticipantCheckpoint.Empty;
        IRollbackStateParticipant[] participants;
        lock (set) participants = [.. set.Participants];
        return RollbackParticipantCheckpoint.Capture(api, participants);
    }

    private sealed class RegistrationSet
    {
        public List<IRollbackStateParticipant> Participants { get; } = [];
    }

    private sealed class Registration(RegistrationSet set, IRollbackStateParticipant participant) : IDisposable
    {
        private RegistrationSet? _set = set;

        public void Dispose()
        {
            RegistrationSet? current = Interlocked.Exchange(ref _set, null);
            if (current == null) return;
            lock (current) current.Participants.Remove(participant);
        }
    }
}

internal sealed class RollbackParticipantCheckpoint
{
    public static RollbackParticipantCheckpoint Empty { get; } = new([]);

    private readonly IReadOnlyList<CapturedParticipant> _participants;

    private RollbackParticipantCheckpoint(IReadOnlyList<CapturedParticipant> participants) => _participants = participants;

    public IReadOnlyList<RollbackParticipantResult> RestoreAndVerify(ICoreAPI api)
    {
        List<RollbackParticipantResult> results = [];
        foreach (CapturedParticipant captured in _participants)
        {
            string? failure = null;
            try
            {
                captured.Participant.Restore(api, captured.Snapshot);
            }
            catch (Exception ex)
            {
                failure = $"restore threw {ex.GetType().Name}: {ex.Message}";
            }

            string? after = null;
            if (failure == null)
            {
                try
                {
                    after = Hash(captured.Participant.StateHash(api));
                }
                catch (Exception ex)
                {
                    failure = $"state hash threw {ex.GetType().Name}: {ex.Message}";
                }
            }

            string status = failure != null ? "failed" : after == captured.BeforeHash ? "restored" : "mismatch";
            results.Add(new RollbackParticipantResult(captured.Participant.Name, status, captured.BeforeHash, after, failure));
        }

        return results;
    }

    public IReadOnlyList<RollbackParticipantResult> Verify(ICoreAPI api)
    {
        List<RollbackParticipantResult> results = [];
        foreach (CapturedParticipant captured in _participants)
        {
            try
            {
                string after = Hash(captured.Participant.StateHash(api));
                results.Add(new RollbackParticipantResult(captured.Participant.Name, after == captured.BeforeHash ? "restored" : "mismatch", captured.BeforeHash, after));
            }
            catch (Exception ex)
            {
                results.Add(new RollbackParticipantResult(captured.Participant.Name, "failed", captured.BeforeHash, null, $"state hash threw {ex.GetType().Name}: {ex.Message}"));
            }
        }

        return results;
    }

    public static RollbackParticipantCheckpoint Capture(ICoreAPI api, IReadOnlyList<IRollbackStateParticipant> participants)
    {
        List<CapturedParticipant> snapshots = [];
        foreach (IRollbackStateParticipant participant in participants.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            object? snapshot = participant.Capture(api);
            string hash = Hash(participant.StateHash(api));
            snapshots.Add(new CapturedParticipant(participant, snapshot, hash));
        }

        return new RollbackParticipantCheckpoint(snapshots);
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record CapturedParticipant(IRollbackStateParticipant Participant, object? Snapshot, string BeforeHash);
}
