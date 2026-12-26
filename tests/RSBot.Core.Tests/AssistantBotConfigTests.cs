using Newtonsoft.Json;
using RSBot.Core.PlayerConfigProfile;
using Xunit;

namespace RSBot.Core.Tests;

public class AssistantBotConfigTests
{
    [Fact]
    public void TrainingConfig_AssistantDefaultsPreserveExistingTrainingMode()
    {
        var config = new TrainingConfig();

        Assert.False(config.AssistantModeEnabled);
        Assert.True(config.AssistantCombatEnabled);
        Assert.Equal(7, config.FollowDistance);
        Assert.Equal(15, config.CombatRadius);
        Assert.NotNull(config.SelectedBuffs);
        Assert.Empty(config.SelectedBuffs);
    }

    [Fact]
    public void TrainingConfig_AssistantSettingsRoundTripThroughJson()
    {
        var original = new TrainingConfig
        {
            AssistantModeEnabled = true,
            AssistantCombatEnabled = false,
            FollowDistance = 6,
            CombatRadius = 12,
            SelectedBuffs = ["SKILL_CH_COLD_GANGGI_A_01", "12345"],
        };

        var json = JsonConvert.SerializeObject(original);
        var restored = JsonConvert.DeserializeObject<TrainingConfig>(json);

        Assert.NotNull(restored);
        Assert.True(restored.AssistantModeEnabled);
        Assert.False(restored.AssistantCombatEnabled);
        Assert.Equal(6, restored.FollowDistance);
        Assert.Equal(12, restored.CombatRadius);
        Assert.Equal(original.SelectedBuffs, restored.SelectedBuffs);
    }

    [Fact]
    public void TrainingConfig_DeserializingLegacyProfileUsesSafeDefaults()
    {
        const string legacyJson = """{"WalkAround":true,"ReturnToCenter":false,"CastBuffs":true}""";

        var restored = JsonConvert.DeserializeObject<TrainingConfig>(legacyJson);

        Assert.NotNull(restored);
        Assert.False(restored.AssistantModeEnabled);
        Assert.True(restored.AssistantCombatEnabled);
        Assert.Equal(7, restored.FollowDistance);
        Assert.Equal(15, restored.CombatRadius);
        Assert.NotNull(restored.SelectedBuffs);
        Assert.Empty(restored.SelectedBuffs);
    }
}
