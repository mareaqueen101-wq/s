using System;
using System.Threading.Tasks;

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
        // Current behavior, kept so the tests can show the problem: waits for the reply and has no cooldown.
        _ = _clock();
        send().Wait(500);
        return true;
    }
}
