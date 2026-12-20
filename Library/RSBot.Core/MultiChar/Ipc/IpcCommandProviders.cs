using System;
using System.Collections.Generic;

namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
///     Static registration points for instance-side data providers backing the IPC
///     commands that require a live session. Plugins register their capture
///     functions during initialization; <see cref="LocalBotIpcHost" /> invokes them
///     when the manager asks the instance for data. When no provider is registered
///     the command returns an honest "not available" payload instead of fabricating
///     data.
/// </summary>
public static class IpcCommandProviders
{
    /// <summary>
    ///     Captures one page of the party matching list from the instance's live
    ///     session (server request 0x706C). Registered by RSBot.Party.
    /// </summary>
    public static Func<byte, IpcPartyMatchingPayload> PartyMatchingList { get; set; }

    /// <summary>
    ///     Captures the current statistics calculator values from the instance's
    ///     session. Registered by RSBot.Statistics.
    /// </summary>
    public static Func<List<IpcStatisticInfo>> Statistics { get; set; }
}
