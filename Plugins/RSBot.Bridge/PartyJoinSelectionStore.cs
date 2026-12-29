using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using RSBot.Core.Plugins;

namespace RSBot.Bridge;

internal sealed class PartyJoinSelection
{
    public byte Page { get; init; }
    public uint PartyId { get; init; }
    public string Leader { get; init; }
    public string Title { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}

internal sealed class PartyJoinSelectionStore
{
    public static readonly TimeSpan SelectionLifetime = TimeSpan.FromSeconds(30);
    private const int MaximumSelections = 128;
    private readonly object _sync = new();
    private readonly Dictionary<string, (PartyJoinSelection Selection, DateTimeOffset ExpiresAt)> _selections = new(
        StringComparer.Ordinal
    );
    private readonly TimeProvider _timeProvider;

    public PartyJoinSelectionStore(TimeProvider timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool TryRegister(byte page, BridgePartyMatch party, out string selectionId)
    {
        selectionId = null;
        if (
            party == null
            || !party.Joinable
            || party.Id == 0
            || string.IsNullOrEmpty(party.Leader)
            || party.Leader.Length > 32
            || party.Title == null
            || party.Title.Length > 64
        )
            return false;

        lock (_sync)
        {
            RemoveExpired(_timeProvider.GetUtcNow());
            if (_selections.Count >= MaximumSelections)
                return false;

            do
            {
                selectionId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            } while (_selections.ContainsKey(selectionId));

            var expiresAt = _timeProvider.GetUtcNow() + SelectionLifetime;
            _selections.Add(
                selectionId,
                (
                    new PartyJoinSelection
                    {
                        Page = page,
                        PartyId = party.Id,
                        Leader = party.Leader,
                        Title = party.Title,
                        ExpiresAt = expiresAt,
                    },
                    expiresAt
                )
            );
            return true;
        }
    }

    public bool TryConsume(string selectionId, out PartyJoinSelection selection, out string error)
    {
        selection = null;
        error = "Party selection is invalid, expired, or already used.";
        if (!IsSelectionId(selectionId))
            return false;

        lock (_sync)
        {
            var now = _timeProvider.GetUtcNow();
            RemoveExpired(now);
            if (!_selections.Remove(selectionId, out var entry) || entry.ExpiresAt <= now)
                return false;

            selection = entry.Selection;
            error = string.Empty;
            return true;
        }
    }

    public static bool IsSelectionId(string selectionId)
    {
        if (selectionId == null || selectionId.Length != 32)
            return false;
        foreach (var character in selectionId)
        {
            if (!Uri.IsHexDigit(character))
                return false;
        }
        return true;
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var key in new List<string>(_selections.Keys))
        {
            if (_selections[key].ExpiresAt <= now)
                _selections.Remove(key);
        }
    }
}
