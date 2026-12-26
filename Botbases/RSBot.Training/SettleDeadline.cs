using System;

namespace RSBot.Training;

/// <summary>
///     A short hold that expires after a deadline on a monotonic clock (PERF-02). Replaces a blocking sleep.
/// </summary>
public sealed class SettleDeadline
{
    private readonly Func<long> _clock;

    public SettleDeadline()
        : this(() => Environment.TickCount64) { }

    public SettleDeadline(Func<long> clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>
    ///     Holds for <paramref name="milliseconds"/> from now. Seam: no hold yet.
    /// </summary>
    public void Start(int milliseconds) { }

    /// <summary>
    ///     True while the hold is active. Seam: never pending yet.
    /// </summary>
    public bool IsPending() => false;

    /// <summary>
    ///     Releases the hold.
    /// </summary>
    public void Clear() { }
}
