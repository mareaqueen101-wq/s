namespace RSBot.Core;

/// <summary>
///     Remembers error keys so that a repeating error is logged once, not on every call (PERF-03).
/// </summary>
public static class ErrorLogOnce
{
    /// <summary>
    ///     Returns true the first time a key is seen. Seam: not yet limited (always true).
    /// </summary>
    public static bool MarkFirstOccurrence(string key) => true;
}
