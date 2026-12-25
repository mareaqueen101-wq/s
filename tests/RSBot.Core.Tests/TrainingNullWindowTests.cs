using RSBot.Core;
using RSBot.Core.Objects;
using RSBot.Training;
using RSBot.Training.Bundle.Loop;
using Xunit;

namespace RSBot.Core.Tests;

// DEF-03 / DEF-02: the training botbase must not dereference the container bot before Register() creates it, and
// must not throw when there is no active area. Tests set only the container's bot and the kernel's bot: Register()
// is not used because it starts a background timer, and a fake Player cannot be constructed in tests.
// Start() reads the static PlayerConfig.Profile. Other classes swap that static (PlayerConfig.Load/ApplyProfile),
// so this class shares the serial GlobalConfigIsolation group instead of running in parallel with them.
[Collection("GlobalConfigIsolation")]
public class TrainingNullWindowTests : System.IDisposable
{
    private readonly RSBot.Core.Bot _previousBot = Kernel.Bot;
    private readonly RSBot.Training.Bot.Botbase _previousContainerBot = RSBot.Training.Container.Bot;

    public void Dispose()
    {
        Kernel.Bot = _previousBot;
        RSBot.Training.Container.Bot = _previousContainerBot;
    }

    [Fact]
    public void Start_BeforeRegister_DoesNotThrow()
    {
        RSBot.Training.Container.Bot = null;
        var training = new TrainingBase();
        Kernel.Bot = new RSBot.Core.Bot();
        Kernel.Bot.SetBotbase(training);

        Assert.Null(Record.Exception(() => training.Start()));
    }

    [Fact]
    public void Start_WithoutActiveArea_DoesNotThrow()
    {
        // The container bot exists but no training area was loaded: the area is the default value.
        RSBot.Training.Container.Bot = new RSBot.Training.Bot.Botbase();
        var training = new TrainingBase();
        Kernel.Bot = new RSBot.Core.Bot();
        Kernel.Bot.SetBotbase(training);

        Assert.Null(Record.Exception(() => training.Start()));
    }

    [Fact]
    public void ResolveArea_WithoutBot_ReturnsDefaultArea()
    {
        var area = TrainingBase.ResolveArea(null);

        Assert.Equal(0f, area.Position.X);
        Assert.Equal(0, area.Radius);
    }

    [Fact]
    public void ShouldUseSpeedDrug_WithoutLoopConfig_ReturnsFalse()
    {
        Assert.False(RSBot.Training.Bot.Botbase.ShouldUseSpeedDrug(null));
    }

    [Fact]
    public void ShouldUseSpeedDrug_WithLoopConfig_ReturnsSetting()
    {
        Assert.True(RSBot.Training.Bot.Botbase.ShouldUseSpeedDrug(new LoopConfig { UseSpeedDrug = true }));
        Assert.False(RSBot.Training.Bot.Botbase.ShouldUseSpeedDrug(new LoopConfig { UseSpeedDrug = false }));
    }

    [Fact]
    public void Tick_BeforeRegister_ReturnsWithoutThrowing()
    {
        RSBot.Training.Container.Bot = null;
        var training = new TrainingBase();
        Kernel.Bot = new RSBot.Core.Bot { Running = true };
        Kernel.Bot.SetBotbase(training);

        Assert.Null(Record.Exception(() => training.Tick()));
    }
}
