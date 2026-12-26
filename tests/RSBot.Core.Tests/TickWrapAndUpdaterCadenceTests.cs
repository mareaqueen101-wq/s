using RSBot.Core;
using Xunit;

namespace RSBot.Core.Tests;

// DEF-05: tick deltas must stay correct across the 32-bit wrap of the masked tick (about 24.85 days).
public class TickDeltaTests
{
    private const long WrapBoundary = 2147483648L; // 2^31, where the masked 32-bit tick returns to 0

    [Fact]
    public void ElapsedSince_AcrossMaskedWrap_ReturnsRealDelta()
    {
        Assert.Equal(200, Kernel.ElapsedSince(WrapBoundary - 100, WrapBoundary + 100));
    }

    [Fact]
    public void ElapsedSince_WithoutWrap_ReturnsDelta()
    {
        Assert.Equal(600, Kernel.ElapsedSince(400, 1000));
    }
}

// PERF-04: the component updater should not wake every 10 ms while the game is not ready.
public class ComponentUpdaterCadenceTests
{
    [Fact]
    public void Delay_WhenGameNotReady_IsIdleInterval()
    {
        var delay = Kernel.ComponentUpdaterDelay(false);

        Assert.True(
            delay > 10 && delay <= 100,
            $"Idle delay was {delay} ms; expected more than 10 ms and at most 100 ms."
        );
    }

    [Fact]
    public void Delay_WhenGameReady_KeepsFastInterval()
    {
        Assert.Equal(10, Kernel.ComponentUpdaterDelay(true));
    }
}
