using System;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;

namespace RSBot.Training.Bundle.Berzerk;

/// <summary>
///     Decides when a berserk entry request may be sent. It allows one request per cooldown, so a server that never
///     answers can neither stall the bot loop nor be flooded with requests every tick.
/// </summary>
internal sealed class BerzerkRequestGate
{
    /// <summary>
    ///     Minimum time between two berserk entry requests, in milliseconds.
    /// </summary>
    public const int CooldownMilliseconds = 1_000;

    private readonly Func<long> _clock;

    // Clock value of the last request. long.MinValue means no request has been sent yet.
    private long _lastRequest = long.MinValue;

    /// <summary>
    ///     Initializes a new instance of the <see cref="BerzerkRequestGate" /> class.
    /// </summary>
    /// <param name="clock">The clock, in milliseconds.</param>
    public BerzerkRequestGate(Func<long> clock)
    {
        _clock = clock;
    }

    /// <summary>
    ///     Sends a berserk entry request if the cooldown has passed.
    /// </summary>
    /// <param name="send">Sends the request and returns a task that completes when the server answers.</param>
    /// <returns><c>true</c> if a request was sent; otherwise, <c>false</c>.</returns>
    public bool TryRequest(Func<Task> send)
    {
        var now = _clock();
        if (_lastRequest != long.MinValue && now - _lastRequest < CooldownMilliseconds)
            return false;

        // The cooldown starts with the attempt, so a failing request is not retried on the next tick.
        _lastRequest = now;

        Task request;
        try
        {
            request = send();
        }
        catch (Exception ex)
        {
            Log.Debug($"[Berserk] Entry request could not be sent: {ex.Message}");
            return false;
        }

        // The bot loop does not wait for the reply. A failed reply is only logged.
        request.ContinueWith(
            t => Log.Debug($"[Berserk] Entry request failed: {t.Exception?.GetBaseException().Message}"),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default
        );
        return true;
    }
}
