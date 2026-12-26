using System;

namespace RSBot.Training;

/// <summary>
///     A short hold that expires after a deadline on a monotonic clock (PERF-02). Replaces a blocking sleep.
/// </summary>
public sealed class SettleDeadline
{
    /// <summary>
    ///     How long a dismount or summon takes to settle (PERF-02). Was a 1000 ms blocking sleep.
    /// </summary>
    public const int VehicleMilliseconds = 1000;

    private readonly Func<long> _clock;
    private readonly object _lock = new();
    private long _until;

    public SettleDeadline()
    {
        _clock = () => Environment.TickCount64;
    }

    public SettleDeadline(Func<long> clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>
    ///     Holds for <paramref name="milliseconds"/> from now.
    /// </summary>
    public void Start(int milliseconds)
    {
        lock (_lock)
        {
            _until = _clock() + milliseconds;
        }
    }

    /// <summary>
    ///     True while the hold is active. Never blocks.
    /// </summary>
    public bool IsPending()
    {
        lock (_lock)
        {
            return _until != 0 && _clock() < _until;
        }
    }

    /// <summary>
    ///     Releases the hold.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            _until = 0;
        }
    }
}
