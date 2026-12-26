using System;
using RSBot.Core.Event;
using Xunit;

namespace RSBot.Core.Tests;

public class EventManagerTests
{
    [Fact]
    public void SubscribeFireAndUnsubscribe_InvokesOnlyWhileSubscribed()
    {
        var eventName = "Test_" + Guid.NewGuid().ToString("N");
        var calls = 0;
        Action handler = () => calls++;

        EventManager.SubscribeEvent(eventName, handler);
        EventManager.FireEvent(eventName);
        Assert.Equal(1, calls);

        EventManager.UnsubscribeEvent(eventName, handler);
        EventManager.FireEvent(eventName);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void FireEvent_WhenFirstHandlerThrows_StillInvokesSubsequentHandlers()
    {
        var eventName = "TestIsolation_" + Guid.NewGuid().ToString("N");
        var secondCalled = false;

        Action throwingHandler = () => throw new InvalidOperationException("Expected test failure");
        Action healthyHandler = () => secondCalled = true;

        try
        {
            EventManager.SubscribeEvent(eventName, throwingHandler);
            EventManager.SubscribeEvent(eventName, healthyHandler);

            EventManager.FireEvent(eventName);

            Assert.True(secondCalled);
        }
        finally
        {
            EventManager.UnsubscribeEvent(eventName, throwingHandler);
            EventManager.UnsubscribeEvent(eventName, healthyHandler);
        }
    }

    [Fact]
    public void FireEvent_FiltersHandlersByParameterCount()
    {
        var eventName = "TestArgs_" + Guid.NewGuid().ToString("N");
        string received = null;
        var zeroArgCalled = false;

        Action zeroArg = () => zeroArgCalled = true;
        Action<string> oneArg = value => received = value;

        try
        {
            EventManager.SubscribeEvent(eventName, zeroArg);
            EventManager.SubscribeEvent(eventName, oneArg);

            EventManager.FireEvent(eventName, "payload");

            Assert.False(zeroArgCalled);
            Assert.Equal("payload", received);
        }
        finally
        {
            EventManager.UnsubscribeEvent(eventName, zeroArg);
            EventManager.UnsubscribeEvent(eventName, oneArg);
        }
    }
}
