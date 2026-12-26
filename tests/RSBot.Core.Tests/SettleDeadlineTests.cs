using RSBot.Training;
using Xunit;

namespace RSBot.Core.Tests;

// PERF-02: a vehicle dismount or summon holds dependent actions for about 1 s, without blocking the bot thread.
public class SettleDeadlineTests
{
    [Fact]
    public void Start_HoldsUntilDeadline()
    {
        long now = 0;
        var deadline = new SettleDeadline(() => now);

        deadline.Start(1000);
        now = 999;

        Assert.True(deadline.IsPending(), "The hold released before its 1000 ms deadline.");
    }

    [Fact]
    public void AfterDeadline_IsNotPending()
    {
        long now = 0;
        var deadline = new SettleDeadline(() => now);

        deadline.Start(1000);
        now = 1000;

        Assert.False(deadline.IsPending());
    }

    [Fact]
    public void Clear_ReleasesHold()
    {
        long now = 0;
        var deadline = new SettleDeadline(() => now);

        deadline.Start(1000);
        deadline.Clear();

        Assert.False(deadline.IsPending());
    }

    [Fact]
    public void NotStarted_IsNotPending()
    {
        var deadline = new SettleDeadline(() => 0);

        Assert.False(deadline.IsPending());
    }
}
