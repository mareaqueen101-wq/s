using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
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
            Assert.True(
                WaitUntil(() => botbase.StartCalls == 1, 15000),
                "First worker did not enter Botbase.Start. " + Describe(bot, botbase)
            );

            // The first worker is blocked inside Botbase.Start, so it is still alive when Start is called again.
            bot.Stop();
            bot.Start();
            gate.Set();

            Assert.True(
                WaitUntil(() => bot.Running && botbase.StartCalls == 2, 5000),
                "Bot did not end running after Start, Stop, Start. " + Describe(bot, botbase)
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
            Assert.True(
                WaitUntil(() => botbase.StartCalls == 1, 15000),
                "Worker did not start. " + Describe(bot, botbase)
            );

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
            Assert.True(WaitUntil(() => bot.Running, 15000), "Bot did not start. " + Describe(bot, botbase));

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

    private static string Describe(Bot bot, CountingBotbase botbase)
    {
        var worker = typeof(Bot).GetField("_workerTask", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(bot);
        var status = (worker as Task)?.Status.ToString() ?? "none";
        return $"Running={bot.Running}, Paused={bot.Paused}, StartCalls={botbase.StartCalls}, WorkerTask={status}.";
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

    internal sealed class CountingBotbase : IBotbase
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
