using System;
using System.Collections.Generic;

namespace RSBot.Core;

/// <summary>
///     Remembers error keys so that a repeating error is logged once, not on every call (PERF-03).
/// </summary>
public static class ErrorLogOnce
{
    private const int MaxRemembered = 256;
    private static readonly object _lock = new();
    private static readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>
    ///     Returns true the first time a key is seen. The memory is cleared when it grows past 256 keys.
    /// </summary>
    public static bool MarkFirstOccurrence(string key)
    {
        lock (_lock)
        {
            if (_seen.Count >= MaxRemembered)
                _seen.Clear();

            return _seen.Add(key ?? string.Empty);
        }
    }
}
