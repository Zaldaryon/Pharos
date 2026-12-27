using Vintagestory.API.Common;

namespace Zaldaryon.Pharos.Server;

/// <summary>Runs edits and undo/redo through the game's revertable accessor on the server thread.</summary>
public sealed class BlockHistory
{
    private readonly EmbeddedServerHost _host;
    private IBlockAccessorRevertable? _accessor;
    internal BlockHistory(EmbeddedServerHost host) => _host = host;

    private IBlockAccessorRevertable Accessor =>
        _accessor ??= _host.Api.World.GetBlockAccessorRevertable(true, true);

    /// <summary>The number of stored edits.</summary>
    public int Available => _host.RunOnGameThread(() => Accessor.AvailableHistoryStates);

    /// <summary>Number of edits currently undone.</summary>
    public int Current => _host.RunOnGameThread(() => Accessor.CurrentHistoryState);

    /// <summary>Commits a staged edit, then captures new block-entity trees for redo.</summary>
    /// <remarks>The callback must only stage edits. Use afterCommit to initialize the new block entities.
    /// An exception from afterCommit occurs after the native commit: the committed edit remains undoable,
    /// and any initialized block-entity data is captured in its history even if the callback fails.</remarks>
    public void Edit(Action<IBlockAccessor> edit, Action<IBlockAccessor>? afterCommit = null)
    {
        ArgumentNullException.ThrowIfNull(edit);
        _host.RunOnGameThread(() =>
        {
            IBlockAccessorRevertable access = Accessor;
            try
            {
                edit(access);
                access.Commit();
            }
            catch
            {
                access.Rollback();
                throw;
            }
            try { afterCommit?.Invoke(access); }
            finally
            {
                access.Rollback(); // Clears only pending stages, not the committed edit.
                if (access.AvailableHistoryStates > 0) access.CommitBlockEntityData();
            }
        });
    }

    /// <summary>Undoes the requested number of available edits.</summary>
    public void Undo(int steps = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        _host.RunOnGameThread(() =>
        {
            if (steps > Accessor.AvailableHistoryStates - Accessor.CurrentHistoryState)
                throw new InvalidOperationException("Not enough history states to undo.");
            Accessor.ChangeHistoryState(steps);
        });
    }

    /// <summary>Redoes the requested number of undone edits.</summary>
    public void Redo(int steps = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        _host.RunOnGameThread(() =>
        {
            if (steps > Accessor.CurrentHistoryState)
                throw new InvalidOperationException("Not enough history states to redo.");
            Accessor.ChangeHistoryState(-steps);
        });
    }

    internal void Reset() => _accessor = null;
}
