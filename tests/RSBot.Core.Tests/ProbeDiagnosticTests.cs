using RSBot.Core;
using RSBot.Training;
using Xunit;

namespace RSBot.Core.Tests;

// TEMPORARY diagnostic: isolates which step of TrainingBase.Start() throws in the test host.
public class ProbeDiagnosticTests
{
    [Fact]
    public void Probe1_PlayerConfigProfile()
    {
        Assert.Null(Record.Exception(() => { var _ = PlayerConfig.Profile.Training.AssistantModeEnabled; }));
    }

    [Fact]
    public void Probe2_WarnLang()
    {
        Assert.Null(Record.Exception(() => Log.WarnLang("ConfigureTrainingAreaBeforeStartBot")));
    }

    [Fact]
    public void Probe3_KernelStopNotRunning()
    {
        var bot = new RSBot.Core.Bot();
        Assert.Null(Record.Exception(() => bot.Stop()));
    }
}
