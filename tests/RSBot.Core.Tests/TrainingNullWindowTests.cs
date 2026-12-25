using RSBot.Core;
using RSBot.Core.Objects;
using RSBot.Training;
using Xunit;

namespace RSBot.Core.Tests;

// DEF-03 / DEF-02: the training botbase must not dereference a missing training area. Start() warns and stops;
// Tick() returns. The tests set only the container's bot (Register() is not used because it starts a background timer).
public class TrainingNullWindowTests : System.IDisposable
{
    private readonly RSBot.Core.Bot _previousBot = Kernel.Bot;
    private readonly Player _previousPlayer = Game.Player;
    private readonly RSBot.Training.Bot.Botbase _previousContainerBot = RSBot.Training.Container.Bot;

    public void Dispose()
    {
        Kernel.Bot = _previousBot;
        Game.Player = _previousPlayer;
        RSBot.Training.Container.Bot = _previousContainerBot;
    }

    [Fact]
    public void Start_WithoutActiveArea_WarnsAndReturnsWithoutThrowing()
    {
        // No active training area: the container's bot exists but its Area stays null.
        RSBot.Training.Container.Bot = new RSBot.Training.Bot.Botbase();
        var training = new TrainingBase();
        Kernel.Bot = new RSBot.Core.Bot();
        Kernel.Bot.SetBotbase(training);

        training.Start();
    }

    [Fact]
    public void Tick_WithoutActiveArea_ReturnsWithoutThrowing()
    {
        RSBot.Training.Container.Bot = new RSBot.Training.Bot.Botbase();
        var training = new TrainingBase();
        Kernel.Bot = new RSBot.Core.Bot { Running = true };
        Kernel.Bot.SetBotbase(training);
        Game.Player = new Player(1);

        training.Tick();
    }
}
