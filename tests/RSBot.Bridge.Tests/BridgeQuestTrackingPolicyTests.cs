using System.Collections.Generic;
using RSBot.Bridge;
using Xunit;

namespace RSBot.Bridge.Tests;

public sealed class BridgeQuestTrackingPolicyTests
{
    [Fact]
    public void SetAndRepeat_TracksActiveQuestIdempotently()
    {
        var tracked = new List<uint>();

        Assert.True(BridgeQuestTrackingPolicy.TrySet(tracked, true, 77, true, out var changed, out var error));
        Assert.True(changed);
        Assert.Null(error);
        Assert.Equal(new uint[] { 77 }, tracked);

        Assert.True(BridgeQuestTrackingPolicy.TrySet(tracked, true, 77, true, out changed, out error));
        Assert.False(changed);
        Assert.Null(error);
        Assert.Equal(new uint[] { 77 }, tracked);

        Assert.True(BridgeQuestTrackingPolicy.TrySet(tracked, true, 77, false, out changed, out error));
        Assert.True(changed);
        Assert.Empty(tracked);
    }

    [Fact]
    public void Set_RejectsInactiveQuestZeroAndFifthTrackedQuestWithoutMutation()
    {
        var tracked = new List<uint> { 1, 2, 3, 4 };

        Assert.False(BridgeQuestTrackingPolicy.TrySet(tracked, false, 5, true, out var changed, out var error));
        Assert.False(changed);
        Assert.Contains("active quest", error);
        Assert.False(BridgeQuestTrackingPolicy.TrySet(tracked, true, 0, true, out changed, out error));
        Assert.False(changed);
        Assert.False(BridgeQuestTrackingPolicy.TrySet(tracked, true, 5, true, out changed, out error));
        Assert.False(changed);
        Assert.Contains("four", error);
        Assert.Equal(new uint[] { 1, 2, 3, 4 }, tracked);
    }
}
