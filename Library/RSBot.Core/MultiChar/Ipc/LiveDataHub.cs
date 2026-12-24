using System;
using System.Threading.Tasks;

namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
///     Holds the most recent live game-data snapshot published by the Configure Character
///     dialog so hosted original views can resolve game-dependent state (skill names, the
///     configured character's current position, ...) without fabricating data. The dialog
///     publishes after every successful live query and clears the snapshot when it closes.
/// </summary>
public static class LiveDataHub
{
    /// <summary>
    ///     Gets or sets the latest published payload, or null when no live session is available.
    /// </summary>
    public static IpcLiveGameDataPayload Current { get; set; }

    /// <summary>
    ///     Async requester for one page of the party matching list, wired by the Bot Manager to
    ///     the edited character's instance while a Configure Character dialog is open. Null when
    ///     no dialog is open, which makes scoped views fall back to their honest offline state.
    /// </summary>
    public static Func<byte, Task<IpcPartyMatchingPayload>> PartyMatchingRequester { get; set; }

    /// <summary>
    /// Async provider that forwards a map click-to-move to the edited character's own instance
    /// while a Configure Character dialog is open. Null when no dialog is open, which makes
    /// the map ignore clicks instead of acting on this process's own session.
    /// </summary>
    public static Func<IpcMoveToPayload, Task<bool>> MoveToRequester { get; set; }

    /// <summary>
    ///     Async provider that re-queries the edited character's live session on demand,
    ///     wired by the Configure Character dialog while it is open. Null when no dialog
    ///     is open, which makes refresh requests fall back to the last known snapshot.
    /// </summary>
    public static Func<Task<IpcLiveGameDataPayload>> SnapshotRefresher { get; set; }

    /// <summary>
    ///     Re-queries the live snapshot through the dialog's provider (when open) and publishes
    ///     it, so position reads after the character moves are fresh instead of the snapshot
    ///     taken when the dialog opened. Falls back to the last known snapshot when no provider
    ///     is available or the query fails — callers decide honestly from its HasLiveSession
    ///     flag; nothing is fabricated here.
    /// </summary>
    public static async Task<IpcLiveGameDataPayload> RefreshSnapshotAsync()
    {
        IpcLiveGameDataPayload fresh = null;

        if (SnapshotRefresher != null)
        {
            try
            {
                fresh = await SnapshotRefresher();
            }
            catch (Exception)
            {
                // Offline or query failure: keep the last known snapshot.
            }
        }

        if (fresh != null)
            Current = fresh;

        return Current;
    }

    /// <summary>
    ///     True when this process's live game session may be used as the data source (and as
    ///     the target of runtime operations) for the view currently being edited: always
    ///     outside an editing scope (main window), and inside a scope only when the
    ///     published snapshot confirms the local session belongs to the character being
    ///     edited. Prevents one character's Configure dialog from reading another
    ///     character's session or acting on it.
    /// </summary>
    public static bool CanUseLocalSession
    {
        get
        {
            if (!PlayerConfig.IsScopeActive)
                return true;

            var live = Current;
            var localName = Game.Player?.Name;
            if (live == null || string.IsNullOrEmpty(localName))
                return false;

            return string.Equals(live.CharacterName, localName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
