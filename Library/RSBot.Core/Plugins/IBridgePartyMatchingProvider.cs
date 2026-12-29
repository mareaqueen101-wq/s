using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.Plugins;

/// <summary>
/// Provides bounded fresh party-list pages and revalidated joins to the local Bridge.
/// </summary>
public interface IBridgePartyMatchingProvider
{
    Task<BridgePartyMatchingPage> GetFreshPageAsync(byte page, CancellationToken cancellationToken);

    Task<BridgePartyJoinResult> JoinFreshPartyAsync(
        byte page,
        uint partyId,
        string expectedLeader,
        string expectedTitle,
        DateTimeOffset selectionExpiresAt,
        CancellationToken cancellationToken
    );
}

public sealed class BridgePartyMatchingPage
{
    public bool Available { get; init; }
    public byte Page { get; init; }
    public byte PageCount { get; init; }
    public bool HasMore { get; init; }
    public string Error { get; init; }
    public IReadOnlyList<BridgePartyMatch> Parties { get; init; }
}

public sealed class BridgePartyMatch
{
    public uint Id { get; init; }
    public string Leader { get; init; }
    public string Title { get; init; }
    public string Purpose { get; init; }
    public bool Joinable { get; init; }
    public byte MemberCount { get; init; }
    public byte MinLevel { get; init; }
    public byte MaxLevel { get; init; }
}

public sealed class BridgePartyJoinResult
{
    public bool Success { get; init; }
    public string Error { get; init; }
}
