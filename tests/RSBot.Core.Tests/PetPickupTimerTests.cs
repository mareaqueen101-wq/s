using System;
using RSBot.Training;
using Xunit;

namespace RSBot.Core.Tests;

// PERF-03: the 200 ms pet pickup timer runs only while the bot is stopped, and never without a loot config.
public class PetPickupDecisionTests
{
    [Fact]
    public void StoppedBot_WithPet_PicksUp()
    {
        Assert.True(Decide(botRunning: false));
    }

    [Fact]
    public void RunningBot_DoesNotPickUp()
    {
        Assert.False(Decide(botRunning: true));
    }

    [Fact]
    public void GameNotReady_DoesNotPickUp()
    {
        Assert.False(Decide(gameReady: false));
    }

    [Fact]
    public void MissingLootConfig_DoesNotPickUp()
    {
        Assert.False(Decide(lootConfigured: false));
    }

    [Fact]
    public void PickupAlreadyRunning_DoesNotPickUp()
    {
        Assert.False(Decide(pickupRunning: true));
    }

    private static bool Decide(
        bool botRunning = false,
        bool gameReady = true,
        bool lootConfigured = true,
        bool pickupRunning = false
    )
    {
        return TrainingManager.ShouldPickUpWithPet(
            botRunning: botRunning,
            gameReady: gameReady,
            lootConfigured: lootConfigured,
            useAbilityPet: true,
            loopConfigured: true,
            playerPresent: true,
            hasActiveAbilityPet: true,
            pickupRunning: pickupRunning
        );
    }
}

public class ErrorLogOnceTests
{
    [Fact]
    public void RepeatedError_IsLoggedOnce()
    {
        var key = Guid.NewGuid().ToString();

        Assert.True(ErrorLogOnce.MarkFirstOccurrence(key));
        Assert.False(ErrorLogOnce.MarkFirstOccurrence(key));
    }

    [Fact]
    public void DistinctErrors_EachLoggedOnce()
    {
        var first = Guid.NewGuid().ToString();
        var second = Guid.NewGuid().ToString();

        Assert.True(ErrorLogOnce.MarkFirstOccurrence(first));
        Assert.True(ErrorLogOnce.MarkFirstOccurrence(second));
        Assert.False(ErrorLogOnce.MarkFirstOccurrence(second));
    }
}
