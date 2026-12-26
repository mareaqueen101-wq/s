using System;
using System.Collections.Generic;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Immutable log entry tagged with its owning character identity.
/// </summary>
public sealed record CharacterLogEntry(
    DateTime TimestampUtc,
    string CharacterId,
    string CharacterName,
    LogLevel Level,
    string Message
);

/// <summary>
/// Thread-safe bounded ring buffer keeping character-specific runtime logs isolated
/// without unbounded memory growth during long multi-instance sessions.
/// </summary>
public sealed class CharacterLogBuffer
{
    public const int DefaultCapacity = 500;

    private readonly object _sync = new();
    private readonly int _capacity;
    private readonly LinkedList<CharacterLogEntry> _entries = new();

    public CharacterLogBuffer(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");

        _capacity = capacity;
    }

    public int Count
    {
        get
        {
            lock (_sync)
                return _entries.Count;
        }
    }

    public CharacterLogEntry Add(string characterId, string characterName, LogLevel level, string message)
    {
        var entry = new CharacterLogEntry(
            DateTime.UtcNow,
            characterId ?? string.Empty,
            characterName ?? string.Empty,
            level,
            message ?? string.Empty
        );

        lock (_sync)
        {
            if (_entries.Count >= _capacity)
                _entries.RemoveFirst();

            _entries.AddLast(entry);
        }

        return entry;
    }

    public IReadOnlyList<CharacterLogEntry> GetEntries()
    {
        lock (_sync)
        {
            var result = new CharacterLogEntry[_entries.Count];
            _entries.CopyTo(result, 0);
            return result;
        }
    }

    public void Clear()
    {
        lock (_sync)
            _entries.Clear();
    }
}
