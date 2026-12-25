using System;
using System.Diagnostics;
using System.Threading.Tasks;
using RSBot.Training.Bundle.Berzerk;
using Xunit;

namespace RSBot.Core.Tests;

// PERF-01: a berserk entry request must not block the bot loop, and must not be re-sent on every tick while the
// server does not answer. The gate allows at most one request per cooldown.
public class BerzerkRequestGateTests
{
    [Fact]
    public void TryRequest_WithoutReply_DoesNotBlock()
    {
        var gate = new BerzerkRequestGate(() => 0);
        Task noReply = new TaskCompletionSource<bool>().Task;

        var stopwatch = Stopwatch.StartNew();
        gate.TryRequest(() => noReply);
        stopwatch.Stop();

        Assert.True(stopwatch.ElapsedMilliseconds < 250, $"TryRequest blocked for {stopwatch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void TryRequest_WithinCooldown_SendsOnce()
    {
        long now = 0;
        var gate = new BerzerkRequestGate(() => now);
        var sent = 0;
        Func<Task> send = () =>
        {
            sent++;
            return Task.CompletedTask;
        };

        gate.TryRequest(send);
        now = 500;
        gate.TryRequest(send);
        now = BerzerkRequestGate.CooldownMilliseconds - 1;
        gate.TryRequest(send);

        Assert.Equal(1, sent);
    }

    [Fact]
    public void TryRequest_AfterCooldown_SendsAgain()
    {
        long now = 0;
        var gate = new BerzerkRequestGate(() => now);
        var sent = 0;
        Func<Task> send = () =>
        {
            sent++;
            return Task.CompletedTask;
        };

        gate.TryRequest(send);
        now = BerzerkRequestGate.CooldownMilliseconds;
        gate.TryRequest(send);

        Assert.Equal(2, sent);
    }

    [Fact]
    public void TryRequest_WhenRequestFails_DoesNotThrow()
    {
        var gate = new BerzerkRequestGate(() => 0);
        var failed = Task.FromException(new InvalidOperationException("no reply channel"));

        var exception = Record.Exception(() => gate.TryRequest(() => failed));

        Assert.Null(exception);
    }
}
