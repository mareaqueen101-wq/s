using System;
using System.Threading;
using RSBot.Core.Objects;
using RSBot.Core.Plugins;
using Xunit;

namespace RSBot.Core.Tests;

// UX-01 / DEF-07: Start, Stop, then Start must end with exactly one running worker.
// Stop must cancel and clear state even when no botbase is set.
public class BotLifecycleTests
{
    [Fact]
    public void Start_StopThenStart_WhileWorkerFinishing_EndsRunning()
    {
        var gate = new ManualResetEventSlim(false);
        var botbase = new CountingBotbase { StartGate = gate };
        var bot = new Bot();
        bot.SetBotbase(botbase);

        try
        {
            bot.Start();
            Assert.True(WaitUntil(() => botbase.StartCalls == 1), "First worker did not enter Botbase.Start.");

            // The first worker is blocked inside Botbase.Start, so it is still alive when Start is called again.
            bot.Stop();
            bot.Start();
            gate.Set();

            Assert.True(
                WaitUntil(() => bot.Running && botbase.StartCalls == 2, 5000),
                "Bot did not end running after Start, Stop, Start. "
                    + $"Running={bot.Running}, StartCalls={botbase.StartCalls}."
            );
        }
        finally
        {
            gate.Set();
            bot.Stop();
        }
    }

    [Fact]
    public void Start_WhenAlreadyRunning_DoesNotStartSecondWorker()
    {
        var botbase = new CountingBotbase();
        var bot = new Bot();
        bot.SetBotbase(botbase);

        try
        {
            bot.Start();
            Assert.True(WaitUntil(() => botbase.StartCalls == 1), "Worker did not start.");

            bot.Start();
            Thread.Sleep(200);

            Assert.Equal(1, botbase.StartCalls);
        }
        finally
        {
            bot.Stop();
        }
    }

    [Fact]
    public void Stop_WithNullBotbase_StillStopsRunningWorker()
    {
        var botbase = new CountingBotbase();
        var bot = new Bot();
        bot.SetBotbase(botbase);

        try
        {
            bot.Start();
            Assert.True(WaitUntil(() => bot.Running), "Bot did not start.");

            bot.SetBotbase(null);
            bot.Stop();

            Assert.False(bot.Running);
            Assert.True(bot.TokenSource.IsCancellationRequested, "Worker token was not cancelled.");
        }
        finally
        {
            bot.SetBotbase(botbase);
            bot.Stop();
        }
    }

    private static bool WaitUntil(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;

            Thread.Sleep(10);
        }

        return condition();
    }

    private sealed class CountingBotbase : IBotbase
    {
        private int _startCalls;

        public ManualResetEventSlim StartGate { get; init; }

        public int StartCalls => Volatile.Read(ref _startCalls);

        public string Name => "Fake botbase";

        public Area Area => default;

        public void Tick() { }

        public void Start()
        {
            Interlocked.Increment(ref _startCalls);
            StartGate?.Wait();
        }

        public void Stop() { }

        public void Register() { }
    }
}
