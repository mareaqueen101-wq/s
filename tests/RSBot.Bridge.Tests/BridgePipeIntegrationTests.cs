using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Bridge;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.MultiChar;
using RSBot.Core.Plugins;
using RSBot.Statistics.Stats;
using Xunit;

namespace RSBot.Bridge.Tests;

[CollectionDefinition("BridgePipe", DisableParallelization = true)]
public sealed class BridgePipeCollection { }

[Collection("BridgePipe")]
public sealed class BridgePipeIntegrationTests
{
    [Theory]
    [InlineData("RSBot.Alchemy")]
    [InlineData("RSBot.Lure")]
    [InlineData("RSBot.Trade")]
    public void DeferredExecutionPolicy_BlocksOnlyDeferredBotbases(string botbaseName)
    {
        Assert.True(BridgeDeferredExecutionPolicy.IsDeferredBotbase(botbaseName));
        Assert.False(BridgeDeferredExecutionPolicy.IsDeferredBotbase("RSBot.Training"));
        Assert.False(BridgeDeferredExecutionPolicy.IsDeferredBotbase(null));
    }

    [Fact]
    public void ConfirmationStore_BindsExactOperationAndBurnsOnMismatchOrReplay()
    {
        var now = DateTimeOffset.UtcNow;
        var store = new BridgeConfirmationStore(() => now);
        Assert.True(store.TryPrepare("drop", "item:42", 3, "state-a", out var id));

        Assert.False(store.TryConsume(id, "drop", "item:42", 2, "state-a"));
        Assert.False(store.TryConsume(id, "drop", "item:42", 3, "state-a"));

        Assert.True(store.TryPrepare("sell", "item:42", 3, "state-a", out var freshId));
        Assert.False(store.TryConsume(freshId, "drop", "item:42", 3, "state-a"));
        Assert.False(store.TryConsume(freshId, "sell", "item:42", 3, "state-a"));

        Assert.True(store.TryPrepare("sell", "item:42", 3, "state-a", out var targetId));
        Assert.False(store.TryConsume(targetId, "sell", "item:43", 3, "state-a"));

        Assert.True(store.TryPrepare("sell", "item:42", 3, "state-a", out var staleId));
        Assert.False(store.TryConsume(staleId, "sell", "item:42", 3, "state-b"));
    }

    [Fact]
    public void ConfirmationStore_AllowsOnlyOneLiveIdPerExactActionTargetAndState()
    {
        var store = new BridgeConfirmationStore();
        Assert.True(store.TryPrepare("drop", "item:42", 3, "state-a", out var firstId));
        Assert.False(store.TryPrepare("drop", "item:42", 3, "state-a", out _));
        Assert.True(store.TryConsume(firstId, "drop", "item:42", 3, "state-a"));
        Assert.False(store.TryConsume(firstId, "drop", "item:42", 3, "state-a"));
        Assert.True(store.TryPrepare("drop", "item:42", 3, "state-a", out _));
    }

    [Fact]
    public void ConfirmationStore_ExpiresAndOnlyOneConcurrentConsumerWins()
    {
        var now = DateTimeOffset.UtcNow;
        var store = new BridgeConfirmationStore(() => now);
        Assert.True(store.TryPrepare("abandon", "quest:17", 1, "quest-state", out var expiredId));
        now += BridgeConfirmationStore.Lifetime;
        Assert.False(store.TryConsume(expiredId, "abandon", "quest:17", 1, "quest-state"));

        Assert.True(store.TryPrepare("kick", "party-member:3", 1, "party-state", out var concurrentId));
        var attempts = Enumerable
            .Range(0, 16)
            .Select(_ => Task.Run(() => store.TryConsume(concurrentId, "kick", "party-member:3", 1, "party-state")))
            .ToArray();
        var results = Task.WhenAll(attempts).GetAwaiter().GetResult();
        Assert.Equal(1, results.Count(success => success));

        Assert.True(store.TryPrepare("fusion", "equipment:9", 1, "inventory-state", out var uncertainId));
        Assert.Throws<TimeoutException>(() =>
        {
            if (store.TryConsume(uncertainId, "fusion", "equipment:9", 1, "inventory-state"))
                throw new TimeoutException("Fake dispatch outcome is uncertain.");
        });
        Assert.False(store.TryConsume(uncertainId, "fusion", "equipment:9", 1, "inventory-state"));
    }

    [Fact]
    public async Task AuthenticatedGetStatus_ReturnsFakeRuntimeSnapshot_AndInitialEvents()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        var first = await client.ReadMessageAsync();
        var second = await client.ReadMessageAsync();
        Assert.Contains(new[] { EventName(first), EventName(second) }, name => name == "status");
        Assert.Contains(new[] { EventName(first), EventName(second) }, name => name == "characterStats");
        first.Dispose();
        second.Dispose();

        using var response = await client.SendCommandAsync("getStatus");
        Assert.True(IsSuccess(response.RootElement));
        Assert.Equal(
            "TestCharacter",
            response.RootElement.GetProperty("data").GetProperty("characterName").GetString()
        );
        Assert.Equal("RSBot.Test", response.RootElement.GetProperty("data").GetProperty("botbaseName").GetString());
    }

    [Fact]
    public async Task ChatReceiveEvent_IsBoundedAndNeverAddedToRecentLogs()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        const string chatBody = "private-chat-body-must-not-enter-logs";

        EventManager.FireEvent("OnMessageReceived", chatBody, "TestSpeaker", RSBot.Core.Objects.ChatType.Party);

        using (var chatEvent = await client.ReadUntilEventAsync("chatReceived"))
        {
            var data = chatEvent.RootElement.GetProperty("data");
            Assert.Equal(chatBody, data.GetProperty("message").GetString());
            Assert.Equal("TestSpeaker", data.GetProperty("sender").GetString());
            Assert.Equal("Party", data.GetProperty("chatType").GetString());
        }

        EventManager.FireEvent(
            "OnMessageReceived",
            new string('c', 4097),
            new string('s', 65),
            RSBot.Core.Objects.ChatType.Guild
        );
        using (var boundedEvent = await client.ReadUntilEventAsync("chatReceived"))
        {
            var data = boundedEvent.RootElement.GetProperty("data");
            Assert.Equal(4096, data.GetProperty("message").GetString().Length);
            Assert.Equal(64, data.GetProperty("sender").GetString().Length);
        }

        using var recentLogs = await client.SendCommandAsync("getRecentLogs");
        Assert.DoesNotContain(chatBody, recentLogs.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatSend_ValidatesInputAndRateLimitsWithoutEchoingMessage()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        const string message = "message-body-must-not-appear-in-the-response";

        using var sent = await client.SendCommandAsync(
            "sendChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Private",
                ["recipient"] = "TestFriend",
                ["message"] = message,
            }
        );
        Assert.True(IsSuccess(sent.RootElement));
        Assert.DoesNotContain(message, sent.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(1, harness.Runtime.ChatSendCalls);
        Assert.Equal("Private", harness.Runtime.LastChatType);
        Assert.Equal("TestFriend", harness.Runtime.LastChatRecipient);
        Assert.Equal(message, harness.Runtime.LastChatMessage);

        var oversizedMessage = new string('x', 501);
        using var invalidMessage = await client.SendCommandAsync(
            "sendChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Party",
                ["recipient"] = string.Empty,
                ["message"] = oversizedMessage,
            }
        );
        Assert.False(IsSuccess(invalidMessage.RootElement));
        Assert.DoesNotContain(oversizedMessage, invalidMessage.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(1, harness.Runtime.ChatSendCalls);

        using var rateLimited = await client.SendCommandAsync(
            "sendChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Party",
                ["recipient"] = string.Empty,
                ["message"] = "second-message",
            }
        );
        Assert.False(IsSuccess(rateLimited.RootElement));
        Assert.Equal(1, harness.Runtime.ChatSendCalls);

        using var invalidTarget = await client.SendCommandAsync(
            "sendChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Party",
                ["recipient"] = "unexpected-target",
                ["message"] = "target-validation",
            }
        );
        Assert.False(IsSuccess(invalidTarget.RootElement));
        Assert.Equal(1, harness.Runtime.ChatSendCalls);
    }

    [Fact]
    public async Task ChatSend_RejectsWhenCharacterIsNotConnected()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.AgentConnected = false;

        using var response = await client.SendCommandAsync(
            "sendChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Party",
                ["recipient"] = string.Empty,
                ["message"] = "must-not-send-while-disconnected",
            }
        );

        Assert.False(IsSuccess(response.RootElement));
        Assert.DoesNotContain(
            "must-not-send-while-disconnected",
            response.RootElement.GetRawText(),
            StringComparison.Ordinal
        );
        Assert.Equal(0, harness.Runtime.ChatSendCalls);
    }

    [Fact]
    public async Task ChatGlobalSend_IsRejectedUntilItemConfirmationExists()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var response = await client.SendCommandAsync(
            "sendChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Global",
                ["recipient"] = string.Empty,
                ["message"] = "would-consume-a-global-chat-item",
            }
        );

        Assert.False(IsSuccess(response.RootElement));
        Assert.DoesNotContain(
            "would-consume-a-global-chat-item",
            response.RootElement.GetRawText(),
            StringComparison.Ordinal
        );
        Assert.Equal(0, harness.Runtime.ChatSendCalls);
    }

    [Fact]
    public async Task ConfirmedGlobalChat_BindsItemAndMessageAndNeverEchoesContent()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        const string message = "global-chat-content-must-not-be-echoed";
        var globalFields = new Dictionary<string, object> { ["chatType"] = "Global", ["message"] = message };
        harness.Runtime.GlobalChatItemAvailable = false;
        using var missingItem = await client.SendCommandAsync("prepareGlobalChat", globalFields);
        Assert.False(IsSuccess(missingItem.RootElement));
        harness.Runtime.GlobalChatItemAvailable = true;
        harness.Runtime.BotRunning = true;
        using var wrongState = await client.SendCommandAsync("prepareGlobalChat", globalFields);
        Assert.False(IsSuccess(wrongState.RootElement));
        harness.Runtime.BotRunning = false;

        using var prepared = await client.SendCommandAsync("prepareGlobalChat", globalFields);
        Assert.True(IsSuccess(prepared.RootElement));
        Assert.DoesNotContain(message, prepared.RootElement.GetRawText(), StringComparison.Ordinal);
        var firstId = prepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();

        using var mismatched = await client.SendCommandAsync(
            "sendGlobalChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Global",
                ["message"] = message + " changed",
                ["value"] = firstId,
            }
        );
        Assert.False(IsSuccess(mismatched.RootElement));
        Assert.DoesNotContain(message, mismatched.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(0, harness.Runtime.GlobalChatCalls);
        await Task.Delay(TimeSpan.FromMilliseconds(1100));

        using var stalePrepared = await client.SendCommandAsync("prepareGlobalChat", globalFields);
        var staleId = stalePrepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
        harness.Runtime.ChangeGlobalChatStateAfterNextFingerprintRead = true;
        using var stale = await client.SendCommandAsync(
            "sendGlobalChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Global",
                ["message"] = message,
                ["value"] = staleId,
            }
        );
        Assert.False(IsSuccess(stale.RootElement));
        Assert.Equal(0, harness.Runtime.GlobalChatCalls);
        await Task.Delay(TimeSpan.FromMilliseconds(1100));

        using var validPrepared = await client.SendCommandAsync("prepareGlobalChat", globalFields);
        var validId = validPrepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
        using var sent = await client.SendCommandAsync(
            "sendGlobalChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Global",
                ["message"] = message,
                ["value"] = validId,
            }
        );
        Assert.True(IsSuccess(sent.RootElement));
        Assert.DoesNotContain(message, sent.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(1, harness.Runtime.GlobalChatCalls);
        await Task.Delay(TimeSpan.FromMilliseconds(1100));

        using var replay = await client.SendCommandAsync(
            "sendGlobalChat",
            new Dictionary<string, object>
            {
                ["chatType"] = "Global",
                ["message"] = message,
                ["value"] = validId,
            }
        );
        Assert.False(IsSuccess(replay.RootElement));
        Assert.DoesNotContain(message, replay.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(1, harness.Runtime.GlobalChatCalls);
    }

    [Fact]
    public void MultiCharacterProfileSnapshot_RedactsSecretsAndBoundsRestartSettings()
    {
        var profile = new CharacterProfile
        {
            Id = "private-character-id",
            CharacterName = "TestCharacter\r\n",
            ServerName = "TestServer",
            ProfileName = "Default",
            AccountName = "private-account-name",
            AssociatedProcessName = "C:\\private\\client.exe",
            Notes = "private-notes",
            BotbaseName = "RSBot.Training",
            RestartPolicy = new RestartPolicy
            {
                Enabled = true,
                MaxRestarts = 999,
                BackoffSeconds = 999,
                ResetWindowSeconds = 99999,
            },
        };
        var configuration = new CharacterConfiguration();
        configuration.Settings.Protection.MinHpPotionPercent = 140;
        configuration.Settings.Training.Areas.Add(
            new RSBot.Core.PlayerConfigProfile.TrainingAreaConfig { Name = "private-area-name" }
        );
        var snapshot = JsonSerializer.Serialize(
            AppBridgeRuntime.CaptureManagedCharacterConfiguration(profile, configuration)
        );
        using var document = JsonDocument.Parse(snapshot);
        var data = document.RootElement;
        Assert.Equal("TestCharacter", data.GetProperty("characterName").GetString());
        Assert.True(data.GetProperty("hasSavedAccountName").GetBoolean());
        Assert.Equal(20, data.GetProperty("restartPolicy").GetProperty("maxRestarts").GetInt32());
        Assert.Equal(300, data.GetProperty("restartPolicy").GetProperty("backoffSeconds").GetInt32());
        Assert.Equal(3600, data.GetProperty("restartPolicy").GetProperty("resetWindowSeconds").GetInt32());
        var safeConfiguration = data.GetProperty("configuration");
        Assert.Equal(100, safeConfiguration.GetProperty("protection").GetProperty("minHpPotionPercent").GetInt32());
        Assert.Equal(1, safeConfiguration.GetProperty("training").GetProperty("areaCount").GetInt32());
        Assert.DoesNotContain("private-area-name", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("private-character-id", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("private-account-name", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("private\\\\client.exe", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("private-notes", snapshot, StringComparison.Ordinal);
    }

    [Fact]
    public void TrainingSettingsSnapshot_IsWhitelistedSanitizedAndBounded()
    {
        var training = new RSBot.Core.PlayerConfigProfile.TrainingConfig();
        training.Areas.Add(
            new RSBot.Core.PlayerConfigProfile.TrainingAreaConfig
            {
                Name = "Secret\r\n" + new string('x', 140),
                Radius = int.MaxValue,
                X = float.NaN,
            }
        );
        for (var index = 1; index < 129; index++)
            training.Areas.Add(new RSBot.Core.PlayerConfigProfile.TrainingAreaConfig { Name = "Area" + index });

        var avoidance = new RSBot.Core.PlayerConfigProfile.AvoidanceConfig();
        for (var index = 0; index < 129; index++)
            avoidance.AvoidMonsters.Add(RSBot.Core.Objects.MonsterRarity.General);

        var snapshot = JsonSerializer.Serialize(
            AppBridgeRuntime.CaptureSafeTrainingConfiguration(training, avoidance, true, "TestCharacter")
        );
        using var document = JsonDocument.Parse(snapshot);
        var data = document.RootElement;
        var safeTraining = data.GetProperty("training");
        Assert.Equal(129, safeTraining.GetProperty("areaCount").GetInt32());
        Assert.True(safeTraining.GetProperty("areasHasMore").GetBoolean());
        Assert.Equal(128, safeTraining.GetProperty("areas").GetArrayLength());
        var sanitizedName = safeTraining.GetProperty("areas")[0].GetProperty("name").GetString();
        Assert.Equal(128, sanitizedName.Length);
        Assert.DoesNotContain('\r', sanitizedName);
        Assert.DoesNotContain('\n', sanitizedName);
        Assert.Equal(10000, safeTraining.GetProperty("areas")[0].GetProperty("radius").GetInt32());
        Assert.Equal(0, safeTraining.GetProperty("areas")[0].GetProperty("x").GetSingle());
        Assert.True(data.GetProperty("avoidance").GetProperty("avoidMonstersHasMore").GetBoolean());
        Assert.Equal(128, data.GetProperty("avoidance").GetProperty("avoidMonsters").GetArrayLength());
    }

    [Fact]
    public void SkillSettingsSnapshot_AllowListsAndBoundsConfiguredCollections()
    {
        var skills = new RSBot.Core.PlayerConfigProfile.SkillConfig
        {
            SelectedMastery = "Mastery\r\n" + new string('x', 140),
            MasteryGap = int.MaxValue,
        };
        skills.AttackSkillsByRarity[0] = Enumerable.Range(1, 129).Select(value => (uint)value).ToList();
        skills.AttackSkillsByRarity[99] = new List<uint> { uint.MaxValue };
        skills.BuffSkills = Enumerable.Range(1, 129).Select(value => (uint)value).ToList();

        var snapshot = JsonSerializer.Serialize(AppBridgeRuntime.CaptureSafeSkillConfiguration(skills));
        using var document = JsonDocument.Parse(snapshot);
        var data = document.RootElement;
        Assert.Equal(10, data.GetProperty("attackSkillsByRarity").GetArrayLength());
        Assert.Equal(9, data.GetProperty("attackSkillsByRarity")[9].GetProperty("rarity").GetInt32());
        Assert.Equal(128, data.GetProperty("attackSkillsByRarity")[0].GetProperty("skillIds").GetArrayLength());
        Assert.True(data.GetProperty("attackSkillsByRarity")[0].GetProperty("hasMore").GetBoolean());
        Assert.Equal(128, data.GetProperty("buffSkillIds").GetArrayLength());
        Assert.True(data.GetProperty("buffSkillsHasMore").GetBoolean());
        Assert.Equal(128, data.GetProperty("selectedMastery").GetString().Length);
        Assert.Equal(9999, data.GetProperty("masteryGap").GetInt32());
        Assert.DoesNotContain("4294967295", snapshot, StringComparison.Ordinal);
    }

    [Fact]
    public void ProtectionSettingsSnapshot_UsesFixedFieldsAndClampsThresholds()
    {
        var protection = new RSBot.Core.PlayerConfigProfile.ProtectionConfig
        {
            MinHpPotionPercent = 250,
            MinHpPotionsLeft = int.MaxValue,
            PointsToStr = -5,
            DeadTimeoutSeconds = int.MaxValue,
            ShardFatigueMinToDc = -10,
        };
        var snapshot = JsonSerializer.Serialize(AppBridgeRuntime.CaptureSafeProtectionConfiguration(protection));
        using var document = JsonDocument.Parse(snapshot);
        var data = document.RootElement;
        Assert.Equal(100, data.GetProperty("minHpPotionPercent").GetInt32());
        Assert.Equal(9999, data.GetProperty("minHpPotionsLeft").GetInt32());
        Assert.Equal(0, data.GetProperty("pointsToStr").GetInt32());
        Assert.Equal(600, data.GetProperty("deadTimeoutSeconds").GetInt32());
        Assert.Equal(0, data.GetProperty("shardFatigueMinToDc").GetInt32());
        Assert.False(data.TryGetProperty("unrecognizedPrivateField", out _));
    }

    [Fact]
    public void StatisticsRateSnapshot_ReadsPublishedValuesWithoutChangingThem()
    {
        StatisticsRateSnapshot.Publish(
            "TestCharacter",
            new Dictionary<string, object>
            {
                ["GoldPerHour"] = 1250L,
                ["EXPPerHour"] = 2.5d,
                ["NotAScalar"] = new object(),
            },
            new Dictionary<string, object> { ["Gold"] = 8000L, ["Kills"] = 15 }
        );

        using var first = JsonDocument.Parse(JsonSerializer.Serialize(StatisticsRateSnapshot.Capture("TestCharacter")));
        using var second = JsonDocument.Parse(
            JsonSerializer.Serialize(StatisticsRateSnapshot.Capture("TestCharacter"))
        );
        Assert.True(first.RootElement.GetProperty("statusKnown").GetBoolean());
        var rates = first.RootElement.GetProperty("ratesPerHour");
        Assert.Equal(1250, rates.GetProperty("GoldPerHour").GetInt64());
        Assert.Equal(2.5, rates.GetProperty("EXPPerHour").GetDouble());
        Assert.False(rates.TryGetProperty("NotAScalar", out _));
        Assert.Equal(8000, first.RootElement.GetProperty("sessionGains").GetProperty("Gold").GetInt64());
        Assert.Equal(first.RootElement.GetRawText(), second.RootElement.GetRawText());
        using var otherCharacter = JsonDocument.Parse(
            JsonSerializer.Serialize(StatisticsRateSnapshot.Capture("OtherCharacter"))
        );
        Assert.False(otherCharacter.RootElement.GetProperty("statusKnown").GetBoolean());
        StatisticsRateSnapshot.Invalidate();
    }

    [Fact]
    public async Task SearchItems_ValidatesQueryAndReturnsBoundedFakeSnapshot()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.SearchSnapshot = new
        {
            statusKnown = true,
            query = "potion",
            hasMore = false,
            items = new[]
            {
                new
                {
                    codeName = "ITEM_POTION_HP",
                    name = "Health Potion",
                    maxStack = 50,
                },
            },
        };

        using var response = await client.SendCommandAsync(
            "searchItems",
            new()
            {
                ["query"] = "potion",
                ["category"] = "equipment",
                ["degreeFrom"] = 5,
                ["degreeTo"] = 11,
                ["gender"] = "female",
                ["rareOnly"] = true,
            }
        );

        Assert.True(IsSuccess(response.RootElement));
        Assert.Equal("potion", harness.Runtime.LastItemSearchQuery);
        Assert.Equal("equipment", harness.Runtime.LastItemSearchCategory);
        Assert.Equal(5, harness.Runtime.LastItemSearchDegreeFrom);
        Assert.Equal(11, harness.Runtime.LastItemSearchDegreeTo);
        Assert.Equal("female", harness.Runtime.LastItemSearchGender);
        Assert.True(harness.Runtime.LastItemSearchRareOnly);
        Assert.Equal(
            "ITEM_POTION_HP",
            response.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("codeName").GetString()
        );

        using var defaults = await client.SendCommandAsync("searchItems", new() { ["query"] = "gear" });
        Assert.True(IsSuccess(defaults.RootElement));
        Assert.Equal("gear", harness.Runtime.LastItemSearchQuery);
        Assert.Equal("all", harness.Runtime.LastItemSearchCategory);
        Assert.Equal(0, harness.Runtime.LastItemSearchDegreeFrom);
        Assert.Equal(0, harness.Runtime.LastItemSearchDegreeTo);
        Assert.Equal("any", harness.Runtime.LastItemSearchGender);
        Assert.False(harness.Runtime.LastItemSearchRareOnly);

        using var missing = await client.SendCommandAsync("searchItems", new() { ["query"] = "x" });
        using var control = await client.SendCommandAsync("searchItems", new() { ["query"] = "ab\ncd" });
        using var invalidCategory = await client.SendCommandAsync(
            "searchItems",
            new() { ["query"] = "potion", ["category"] = "filesystem" }
        );
        using var invalidDegrees = await client.SendCommandAsync(
            "searchItems",
            new()
            {
                ["query"] = "potion",
                ["degreeFrom"] = 12,
                ["degreeTo"] = 3,
            }
        );
        using var invalidRareOnly = await client.SendCommandAsync(
            "searchItems",
            new() { ["query"] = "potion", ["rareOnly"] = "yes" }
        );
        Assert.False(IsSuccess(missing.RootElement));
        Assert.False(IsSuccess(control.RootElement));
        Assert.False(IsSuccess(invalidCategory.RootElement));
        Assert.False(IsSuccess(invalidDegrees.RootElement));
        Assert.False(IsSuccess(invalidRareOnly.RootElement));
    }

    [Fact]
    public async Task PickupSettingsQuery_ReturnsFakeSettingsAndFilterWithoutMutation()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.PickupSnapshot = new
        {
            statusKnown = true,
            characterName = "TestCharacter",
            pickup = new
            {
                pickupGold = true,
                pickupEverything = false,
                useAbilityPet = true,
            },
            filters = new[] { new { codeName = "ITEM_POTION_HP", pickOnlyCharacter = true } },
        };

        using var response = await client.SendCommandAsync("getPickupSettings");

        Assert.True(IsSuccess(response.RootElement));
        var data = response.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("statusKnown").GetBoolean());
        Assert.Equal("TestCharacter", data.GetProperty("characterName").GetString());
        Assert.True(data.GetProperty("pickup").GetProperty("pickupGold").GetBoolean());
        Assert.Equal("ITEM_POTION_HP", data.GetProperty("filters")[0].GetProperty("codeName").GetString());
        Assert.True(data.GetProperty("filters")[0].GetProperty("pickOnlyCharacter").GetBoolean());
    }

    [Fact]
    public async Task PickupSettingMutation_IsAllowlistedSavedAndRequiresStoppedLoadedCharacter()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var update = await client.SendCommandAsync(
            "setPickupSetting",
            new() { ["setting"] = "pickupGold", ["value"] = "false" }
        );
        using var unknown = await client.SendCommandAsync(
            "setPickupSetting",
            new() { ["setting"] = "arbitraryProperty", ["value"] = "true" }
        );
        using var invalidValue = await client.SendCommandAsync(
            "setPickupSetting",
            new() { ["setting"] = "pickupGold", ["value"] = "sometimes" }
        );

        Assert.True(IsSuccess(update.RootElement));
        Assert.False(IsSuccess(unknown.RootElement));
        Assert.False(IsSuccess(invalidValue.RootElement));
        Assert.Equal("false", harness.Runtime.PlayerSettings["setPickupSetting.pickupGold"]);

        harness.Runtime.BotRunning = true;
        using var running = await client.SendCommandAsync(
            "setPickupSetting",
            new() { ["setting"] = "pickupGold", ["value"] = "true" }
        );
        Assert.False(IsSuccess(running.RootElement));

        harness.Runtime.BotRunning = false;
        harness.Runtime.CharacterLoaded = false;
        using var unloaded = await client.SendCommandAsync(
            "setPickupSetting",
            new() { ["setting"] = "pickupGold", ["value"] = "true" }
        );
        Assert.False(IsSuccess(unloaded.RootElement));
    }

    [Fact]
    public async Task PickupFilterMutation_UsesExistingItemCodesAndStoppedCharacter()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var add = await client.SendCommandAsync(
            "setPickupFilter",
            new() { ["setting"] = "add", ["value"] = "ITEM_POTION_HP" }
        );
        using var addCharacterOnly = await client.SendCommandAsync(
            "setPickupFilter",
            new() { ["setting"] = "addCharacter", ["value"] = "ITEM_ARROW" }
        );
        using var remove = await client.SendCommandAsync(
            "setPickupFilter",
            new() { ["setting"] = "remove", ["value"] = "ITEM_POTION_HP" }
        );
        using var unknownItem = await client.SendCommandAsync(
            "setPickupFilter",
            new() { ["setting"] = "add", ["value"] = "../outside" }
        );

        Assert.True(IsSuccess(add.RootElement));
        Assert.True(IsSuccess(addCharacterOnly.RootElement));
        Assert.True(IsSuccess(remove.RootElement));
        Assert.False(IsSuccess(unknownItem.RootElement));
        Assert.Equal("remove", harness.Runtime.PlayerSettings["pickupFilter.ITEM_POTION_HP"]);
        Assert.Equal("addCharacter", harness.Runtime.PlayerSettings["pickupFilter.ITEM_ARROW"]);

        harness.Runtime.BotRunning = true;
        using var running = await client.SendCommandAsync(
            "setPickupFilter",
            new() { ["setting"] = "remove", ["value"] = "ITEM_ARROW" }
        );
        Assert.False(IsSuccess(running.RootElement));
    }

    [Fact]
    public void ShoppingPurchaseListSnapshot_ValidatesAndBoundsSavedRows()
    {
        var invalidSnapshot = AppBridgeRuntime.CapturePurchaseList(
            new[]
            {
                "PACKAGE_POTION_HP|10",
                "not-an-entry",
                "UNRECOGNIZED|5",
                "PACKAGE_POTION_HP|0",
                "PACKAGE_POTION_HP|not-a-number",
            },
            codeName => codeName == "PACKAGE_POTION_HP" ? "ITEM_POTION_HP" : null
        );
        using var invalidDocument = JsonDocument.Parse(JsonSerializer.Serialize(invalidSnapshot));
        var invalidRows = invalidDocument.RootElement.GetProperty("rows");
        Assert.Equal(5, invalidRows.GetArrayLength());
        Assert.True(invalidRows[0].GetProperty("valid").GetBoolean());
        Assert.Equal("ITEM_POTION_HP", invalidRows[0].GetProperty("itemCodeName").GetString());
        Assert.False(invalidRows[1].GetProperty("valid").GetBoolean());
        Assert.Equal(string.Empty, invalidRows[1].GetProperty("packageCodeName").GetString());
        Assert.Equal(string.Empty, invalidRows[2].GetProperty("packageCodeName").GetString());
        Assert.Equal(0, invalidRows[3].GetProperty("amount").GetInt32());
        Assert.False(invalidDocument.RootElement.GetProperty("hasMore").GetBoolean());

        var oversizedSnapshot = AppBridgeRuntime.CapturePurchaseList(
            Enumerable.Repeat("PACKAGE_POTION_HP|10", 130),
            _ => "ITEM_POTION_HP"
        );
        using var oversizedDocument = JsonDocument.Parse(JsonSerializer.Serialize(oversizedSnapshot));
        Assert.Equal(128, oversizedDocument.RootElement.GetProperty("rows").GetArrayLength());
        Assert.True(oversizedDocument.RootElement.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task ShoppingSettingsQuery_ReturnsBoundedFakeConfiguration()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.ShoppingSnapshot = new
        {
            statusKnown = true,
            characterName = "TestCharacter",
            enabled = true,
            repairGear = false,
            sellFilters = new[] { "ITEM_TEST_SELL" },
            storeFilters = Array.Empty<string>(),
            configuredPurchaseRows = 2,
            purchaseLists = new
            {
                potion = new
                {
                    rows = new[]
                    {
                        new
                        {
                            packageCodeName = "PACKAGE_POTION_HP",
                            itemCodeName = "ITEM_POTION_HP",
                            amount = 10,
                            valid = true,
                        },
                    },
                    hasMore = false,
                },
                stable = new { rows = Array.Empty<object>(), hasMore = false },
            },
            selectedShopGroups = new { potion = 1 },
        };

        using var response = await client.SendCommandAsync("getShoppingSettings");

        Assert.True(IsSuccess(response.RootElement));
        var data = response.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("statusKnown").GetBoolean());
        Assert.Equal("TestCharacter", data.GetProperty("characterName").GetString());
        Assert.True(data.GetProperty("enabled").GetBoolean());
        Assert.Equal("ITEM_TEST_SELL", data.GetProperty("sellFilters")[0].GetString());
        Assert.Equal(2, data.GetProperty("configuredPurchaseRows").GetInt32());
        var potionRows = data.GetProperty("purchaseLists").GetProperty("potion").GetProperty("rows");
        Assert.Equal("PACKAGE_POTION_HP", potionRows[0].GetProperty("packageCodeName").GetString());
        Assert.Equal(10, potionRows[0].GetProperty("amount").GetInt32());
        Assert.True(potionRows[0].GetProperty("valid").GetBoolean());
    }

    [Fact]
    public async Task ShoppingSettingMutation_IsAllowlistedAndRequiresStoppedCharacter()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var enabled = await client.SendCommandAsync(
            "setShoppingSetting",
            new() { ["setting"] = "enabled", ["value"] = "true" }
        );
        using var repair = await client.SendCommandAsync(
            "setShoppingSetting",
            new() { ["setting"] = "repairGear", ["value"] = "false" }
        );
        using var storePet = await client.SendCommandAsync(
            "setShoppingSetting",
            new() { ["setting"] = "storePetItems", ["value"] = "true" }
        );
        using var invalidSetting = await client.SendCommandAsync(
            "setShoppingSetting",
            new() { ["setting"] = "buyNow", ["value"] = "true" }
        );
        using var invalidValue = await client.SendCommandAsync(
            "setShoppingSetting",
            new() { ["setting"] = "sellPetItems", ["value"] = "on" }
        );

        Assert.True(IsSuccess(enabled.RootElement));
        Assert.True(IsSuccess(repair.RootElement));
        Assert.True(IsSuccess(storePet.RootElement));
        Assert.Equal("true", harness.Runtime.PlayerSettings["shopping.enabled"]);
        Assert.Equal("false", harness.Runtime.PlayerSettings["shopping.repairGear"]);
        Assert.Equal("true", harness.Runtime.PlayerSettings["shopping.storePetItems"]);
        Assert.False(IsSuccess(invalidSetting.RootElement));
        Assert.False(IsSuccess(invalidValue.RootElement));

        harness.Runtime.BotRunning = true;
        using var running = await client.SendCommandAsync(
            "setShoppingSetting",
            new() { ["setting"] = "enabled", ["value"] = "false" }
        );
        Assert.False(IsSuccess(running.RootElement));
    }

    [Fact]
    public async Task ShoppingListEntryMutation_UsesFixedCommandAndRequiresStoppedCharacter()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var add = await client.SendCommandAsync(
            "setShoppingListEntry",
            new() { ["setting"] = "add:potion", ["value"] = "PACKAGE_POTION_HP|10" }
        );
        using var set = await client.SendCommandAsync(
            "setShoppingListEntry",
            new() { ["setting"] = "set:weapon", ["value"] = "PACKAGE_SWORD|5" }
        );
        using var remove = await client.SendCommandAsync(
            "setShoppingListEntry",
            new() { ["setting"] = "remove:stable", ["value"] = "PACKAGE_PET" }
        );
        using var invalidOperation = await client.SendCommandAsync(
            "setShoppingListEntry",
            new() { ["setting"] = "execute:potion", ["value"] = "PACKAGE_POTION_HP|10" }
        );
        using var invalidCategory = await client.SendCommandAsync(
            "setShoppingListEntry",
            new() { ["setting"] = "add:filesystem", ["value"] = "PACKAGE_POTION_HP|10" }
        );

        Assert.True(IsSuccess(add.RootElement));
        Assert.True(IsSuccess(set.RootElement));
        Assert.True(IsSuccess(remove.RootElement));
        Assert.False(IsSuccess(invalidOperation.RootElement));
        Assert.False(IsSuccess(invalidCategory.RootElement));
        Assert.Equal("remove:stable", harness.Runtime.LastShoppingListSetting);
        Assert.Equal("PACKAGE_PET", harness.Runtime.LastShoppingListValue);

        harness.Runtime.BotRunning = true;
        using var running = await client.SendCommandAsync(
            "setShoppingListEntry",
            new() { ["setting"] = "add:potion", ["value"] = "PACKAGE_POTION_HP|10" }
        );
        Assert.False(IsSuccess(running.RootElement));
    }

    [Fact]
    public async Task ShoppingFilterMutation_IsAllowlistedAndRequiresStoppedCharacter()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var sellFilter = await client.SendCommandAsync(
            "setShoppingFilter",
            new() { ["setting"] = "addSell", ["value"] = "ITEM_POTION_HP" }
        );
        using var storeFilter = await client.SendCommandAsync(
            "setShoppingFilter",
            new() { ["setting"] = "addStore", ["value"] = "ITEM_ARROW" }
        );
        using var removeFilter = await client.SendCommandAsync(
            "setShoppingFilter",
            new() { ["setting"] = "removeSell", ["value"] = "ITEM_POTION_HP" }
        );
        using var invalidItem = await client.SendCommandAsync(
            "setShoppingFilter",
            new() { ["setting"] = "addSell", ["value"] = "../../outside" }
        );

        Assert.True(IsSuccess(sellFilter.RootElement));
        Assert.True(IsSuccess(storeFilter.RootElement));
        Assert.True(IsSuccess(removeFilter.RootElement));
        Assert.False(IsSuccess(invalidItem.RootElement));
        Assert.Equal("removeSell", harness.Runtime.PlayerSettings["shoppingFilter.ITEM_POTION_HP"]);

        harness.Runtime.BotRunning = true;
        using var running = await client.SendCommandAsync(
            "setShoppingFilter",
            new() { ["setting"] = "removeStore", ["value"] = "ITEM_ARROW" }
        );
        Assert.False(IsSuccess(running.RootElement));
    }

    [Fact]
    public async Task ReadOnlyFeatureQueries_ReturnTypedInventoryPartyAndQuestSnapshots()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.InventorySnapshot = new
        {
            characterName = "TestCharacter",
            gold = 1234UL,
            items = new[]
            {
                new
                {
                    slot = 17,
                    itemId = 42U,
                    amount = 3,
                },
            },
        };
        harness.Runtime.PartySnapshot = new
        {
            inParty = true,
            memberCount = 1,
            members = new[] { new { name = "TestMember", level = 42 } },
            settings = new
            {
                expAutoShare = true,
                itemAutoShare = false,
                allowInvitations = true,
            },
        };
        harness.Runtime.QuestSnapshot = new
        {
            statusKnown = true,
            activeQuests = new[] { new { questId = 9001U, status = "InProgress" } },
        };

        using var inventory = await client.SendCommandAsync("getInventory");
        using var party = await client.SendCommandAsync("getPartyStatus");
        using var quests = await client.SendCommandAsync("getQuestStatus");

        Assert.True(IsSuccess(inventory.RootElement));
        Assert.Equal(1234UL, inventory.RootElement.GetProperty("data").GetProperty("gold").GetUInt64());
        Assert.Equal(
            42U,
            inventory.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("itemId").GetUInt32()
        );
        Assert.True(IsSuccess(party.RootElement));
        Assert.True(
            party.RootElement.GetProperty("data").GetProperty("settings").GetProperty("expAutoShare").GetBoolean()
        );
        Assert.False(
            party.RootElement.GetProperty("data").GetProperty("settings").GetProperty("itemAutoShare").GetBoolean()
        );
        Assert.True(
            party.RootElement.GetProperty("data").GetProperty("settings").GetProperty("allowInvitations").GetBoolean()
        );
        Assert.Equal(
            "TestMember",
            party.RootElement.GetProperty("data").GetProperty("members")[0].GetProperty("name").GetString()
        );
        Assert.True(IsSuccess(quests.RootElement));
        Assert.Equal(
            9001U,
            quests.RootElement.GetProperty("data").GetProperty("activeQuests")[0].GetProperty("questId").GetUInt32()
        );
    }

    [Fact]
    public async Task MapSnapshotAndQuestTrackingCommands_AreFixedAndBounded()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.MapSnapshot = new
        {
            characterLoaded = true,
            regionId = 123,
            x = 45.5f,
            y = 67.5f,
        };

        using var map = await client.SendCommandAsync("getMapStatus");
        Assert.True(IsSuccess(map.RootElement));
        Assert.Equal(123, map.RootElement.GetProperty("data").GetProperty("regionId").GetInt32());

        using var track = await client.SendCommandAsync(
            "setQuestTracking",
            new Dictionary<string, object> { ["setting"] = "9001", ["value"] = "true" }
        );
        Assert.True(IsSuccess(track.RootElement));
        Assert.Equal("true", harness.Runtime.PlayerSettings["setQuestTracking.9001"]);
        using var repeatedTrack = await client.SendCommandAsync(
            "setQuestTracking",
            new Dictionary<string, object> { ["setting"] = "9001", ["value"] = "true" }
        );
        Assert.True(IsSuccess(repeatedTrack.RootElement));

        harness.Runtime.CharacterLoaded = false;
        using var wrongState = await client.SendCommandAsync(
            "setQuestTracking",
            new Dictionary<string, object> { ["setting"] = "9001", ["value"] = "false" }
        );
        Assert.False(IsSuccess(wrongState.RootElement));
        harness.Runtime.CharacterLoaded = true;
        harness.Runtime.ConfigurationFailure = new InvalidOperationException("injected save failure");
        using var failedSave = await client.SendCommandAsync(
            "setQuestTracking",
            new Dictionary<string, object> { ["setting"] = "9001", ["value"] = "false" }
        );
        Assert.False(IsSuccess(failedSave.RootElement));
        harness.Runtime.ConfigurationFailure = null;

        using var invalid = await client.SendCommandAsync(
            "setQuestTracking",
            new Dictionary<string, object> { ["setting"] = "9001", ["value"] = "yes" }
        );
        Assert.False(IsSuccess(invalid.RootElement));
        using var unknownField = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = Guid.NewGuid().ToString("N"),
                ["command"] = "setQuestTracking",
                ["setting"] = "9001",
                ["value"] = "true",
                ["extra"] = 1,
            }
        );
        Assert.False(IsSuccess(unknownField.RootElement));
    }

    [Fact]
    public async Task QuestAbandonConfirmation_RealPipeRejectsMissingExpiredReusedMismatchedAndChangedStateIds()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var missing = await client.SendCommandAsync("abandonQuest", new() { ["setting"] = "9001" });
        Assert.False(IsSuccess(missing.RootElement));
        Assert.Equal(0, harness.Runtime.QuestAbandonCalls);

        using var unknownId = await client.SendCommandAsync(
            "abandonQuest",
            new() { ["setting"] = "9001", ["value"] = new string('0', 32) }
        );
        Assert.False(IsSuccess(unknownId.RootElement));
        Assert.Equal(0, harness.Runtime.QuestAbandonCalls);

        var expiredId = await PrepareQuestAbandonId(client);
        harness.Runtime.AdvanceConfirmationClock(TimeSpan.FromSeconds(31));
        using var expired = await client.SendCommandAsync(
            "abandonQuest",
            new() { ["setting"] = "9001", ["value"] = expiredId }
        );
        Assert.False(IsSuccess(expired.RootElement));
        Assert.Equal(0, harness.Runtime.QuestAbandonCalls);

        var mismatchedId = await PrepareQuestAbandonId(client);
        using var mismatched = await client.SendCommandAsync(
            "abandonQuest",
            new() { ["setting"] = "9002", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatched.RootElement));
        using var mismatchedReplay = await client.SendCommandAsync(
            "abandonQuest",
            new() { ["setting"] = "9001", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatchedReplay.RootElement));
        Assert.Equal(0, harness.Runtime.QuestAbandonCalls);

        var changedId = await PrepareQuestAbandonId(client);
        harness.Runtime.QuestStateFingerprint = "changed-before-execute";
        using var changed = await client.SendCommandAsync(
            "abandonQuest",
            new() { ["setting"] = "9001", ["value"] = changedId }
        );
        Assert.False(IsSuccess(changed.RootElement));
        Assert.Equal(0, harness.Runtime.QuestAbandonCalls);

        harness.Runtime.QuestStateFingerprint = "fresh-state";
        var recheckId = await PrepareQuestAbandonId(client);
        harness.Runtime.ChangeQuestStateAfterNextFingerprintRead = true;
        using var changedImmediatelyBeforeDispatch = await client.SendCommandAsync(
            "abandonQuest",
            new() { ["setting"] = "9001", ["value"] = recheckId }
        );
        Assert.False(IsSuccess(changedImmediatelyBeforeDispatch.RootElement));
        Assert.Equal(0, harness.Runtime.QuestAbandonCalls);

        var validId = await PrepareQuestAbandonId(client);
        using var duplicatePrepared = await client.SendCommandAsync(
            "prepareQuestAbandon",
            new() { ["setting"] = "9001" }
        );
        Assert.False(IsSuccess(duplicatePrepared.RootElement));
        Assert.Equal(0, harness.Runtime.QuestAbandonCalls);
        using var executed = await client.SendCommandAsync(
            "abandonQuest",
            new() { ["setting"] = "9001", ["value"] = validId }
        );
        Assert.True(IsSuccess(executed.RootElement));
        Assert.Equal(1, harness.Runtime.QuestAbandonCalls);
        using var reused = await client.SendCommandAsync(
            "abandonQuest",
            new() { ["setting"] = "9001", ["value"] = validId }
        );
        Assert.False(IsSuccess(reused.RootElement));
        Assert.Equal(1, harness.Runtime.QuestAbandonCalls);
    }

    [Fact]
    public async Task ProfileDeleteConfirmation_RealPipeRejectsMissingExpiredReusedMismatchedAndChangedStateIds()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var missing = await client.SendCommandAsync("deleteProfile", new() { ["profileName"] = "TestProfile" });
        Assert.False(IsSuccess(missing.RootElement));
        Assert.Equal(0, harness.Runtime.ProfileDeleteCalls);

        using var unknown = await client.SendCommandAsync(
            "deleteProfile",
            new() { ["profileName"] = "TestProfile", ["value"] = new string('0', 32) }
        );
        Assert.False(IsSuccess(unknown.RootElement));
        Assert.Equal(0, harness.Runtime.ProfileDeleteCalls);

        var mismatchedId = await PrepareProfileDeleteId(client);
        using var mismatched = await client.SendCommandAsync(
            "deleteProfile",
            new() { ["profileName"] = "Default", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatched.RootElement));
        using var mismatchedReplay = await client.SendCommandAsync(
            "deleteProfile",
            new() { ["profileName"] = "TestProfile", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatchedReplay.RootElement));
        Assert.Equal(0, harness.Runtime.ProfileDeleteCalls);

        var changedId = await PrepareProfileDeleteId(client);
        harness.Runtime.SelectedProfile = "TestProfile";
        using var changedState = await client.SendCommandAsync(
            "deleteProfile",
            new() { ["profileName"] = "TestProfile", ["value"] = changedId }
        );
        Assert.False(IsSuccess(changedState.RootElement));
        Assert.Equal(0, harness.Runtime.ProfileDeleteCalls);
        harness.Runtime.SelectedProfile = "Default";

        var expiredId = await PrepareProfileDeleteId(client);
        harness.Runtime.AdvanceConfirmationClock(TimeSpan.FromSeconds(31));
        using var expired = await client.SendCommandAsync(
            "deleteProfile",
            new() { ["profileName"] = "TestProfile", ["value"] = expiredId }
        );
        Assert.False(IsSuccess(expired.RootElement));
        Assert.Equal(0, harness.Runtime.ProfileDeleteCalls);

        var validId = await PrepareProfileDeleteId(client);
        using var duplicatePrepare = await client.SendCommandAsync(
            "prepareProfileDelete",
            new() { ["profileName"] = "TestProfile" }
        );
        Assert.False(IsSuccess(duplicatePrepare.RootElement));
        using var deleted = await client.SendCommandAsync(
            "deleteProfile",
            new() { ["profileName"] = "TestProfile", ["value"] = validId }
        );
        Assert.True(IsSuccess(deleted.RootElement));
        Assert.Equal(1, harness.Runtime.ProfileDeleteCalls);
        Assert.DoesNotContain("TestProfile", harness.Runtime.Profiles);

        using var reused = await client.SendCommandAsync(
            "deleteProfile",
            new() { ["profileName"] = "TestProfile", ["value"] = validId }
        );
        Assert.False(IsSuccess(reused.RootElement));
        Assert.Equal(1, harness.Runtime.ProfileDeleteCalls);
    }

    [Fact]
    public async Task ItemUseConfirmation_RealPipeRejectsMissingExpiredReusedMismatchedAndChangedStateIds()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.DropItems[13] = new FakeBridgeRuntime.FakeDropItem
        {
            ItemId = 1234,
            CodeName = "ITEM_TEST_POTION",
            Tid = 4567,
            Amount = 5,
            CanDrop = true,
            CanUse = true,
        };

        using var missing = await client.SendCommandAsync("useItem", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(missing.RootElement));
        Assert.Equal(0, harness.Runtime.ItemUseCalls);

        using var unknown = await client.SendCommandAsync(
            "useItem",
            new() { ["setting"] = "13", ["value"] = new string('0', 32) }
        );
        Assert.False(IsSuccess(unknown.RootElement));
        Assert.Equal(0, harness.Runtime.ItemUseCalls);

        var mismatchedId = await PrepareItemUseId(client);
        using var mismatched = await client.SendCommandAsync(
            "useItem",
            new() { ["setting"] = "14", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatched.RootElement));
        Assert.Equal(0, harness.Runtime.ItemUseCalls);

        var changedId = await PrepareItemUseId(client);
        harness.Runtime.DropItems[13].Amount--;
        using var changed = await client.SendCommandAsync(
            "useItem",
            new() { ["setting"] = "13", ["value"] = changedId }
        );
        Assert.False(IsSuccess(changed.RootElement));
        Assert.Equal(0, harness.Runtime.ItemUseCalls);
        harness.Runtime.DropItems[13].Amount++;

        var finalCheckId = await PrepareItemUseId(client);
        harness.Runtime.ChangeUseStateAfterNextFingerprintRead = true;
        using var changedImmediatelyBeforeDispatch = await client.SendCommandAsync(
            "useItem",
            new() { ["setting"] = "13", ["value"] = finalCheckId }
        );
        Assert.False(IsSuccess(changedImmediatelyBeforeDispatch.RootElement));
        Assert.Equal(0, harness.Runtime.ItemUseCalls);
        harness.Runtime.DropItems[13].OptLevel--;

        var expiredId = await PrepareItemUseId(client);
        harness.Runtime.AdvanceConfirmationClock(TimeSpan.FromSeconds(31));
        using var expired = await client.SendCommandAsync(
            "useItem",
            new() { ["setting"] = "13", ["value"] = expiredId }
        );
        Assert.False(IsSuccess(expired.RootElement));
        Assert.Equal(0, harness.Runtime.ItemUseCalls);

        harness.Runtime.BotRunning = true;
        using var runningPrepare = await client.SendCommandAsync("prepareItemUse", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(runningPrepare.RootElement));
        harness.Runtime.BotRunning = false;

        var validId = await PrepareItemUseId(client);
        using var duplicatePrepare = await client.SendCommandAsync("prepareItemUse", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(duplicatePrepare.RootElement));
        using var used = await client.SendCommandAsync("useItem", new() { ["setting"] = "13", ["value"] = validId });
        Assert.True(IsSuccess(used.RootElement));
        Assert.Equal(1, harness.Runtime.ItemUseCalls);
        Assert.Equal((ushort)4, harness.Runtime.DropItems[13].Amount);

        using var reused = await client.SendCommandAsync("useItem", new() { ["setting"] = "13", ["value"] = validId });
        Assert.False(IsSuccess(reused.RootElement));
        Assert.Equal(1, harness.Runtime.ItemUseCalls);
    }

    [Fact]
    public async Task ItemSellConfirmation_RealPipeRejectsMissingExpiredReusedMismatchedAndChangedStateIds()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.DropItems[13] = new FakeBridgeRuntime.FakeDropItem
        {
            ItemId = 1234,
            CodeName = "ITEM_TEST_TRADE",
            Tid = 4567,
            Amount = 3,
            CanDrop = true,
        };

        using var missing = await client.SendCommandAsync("sellItem", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(missing.RootElement));
        Assert.Equal(0, harness.Runtime.ItemSellCalls);
        using var unknown = await client.SendCommandAsync(
            "sellItem",
            new() { ["setting"] = "13", ["value"] = new string('0', 32) }
        );
        Assert.False(IsSuccess(unknown.RootElement));
        Assert.Equal(0, harness.Runtime.ItemSellCalls);

        var mismatchedId = await PrepareItemSellId(client);
        using var mismatched = await client.SendCommandAsync(
            "sellItem",
            new() { ["setting"] = "14", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatched.RootElement));
        Assert.Equal(0, harness.Runtime.ItemSellCalls);

        var changedId = await PrepareItemSellId(client);
        harness.Runtime.DropItems[13].Amount--;
        using var changed = await client.SendCommandAsync(
            "sellItem",
            new() { ["setting"] = "13", ["value"] = changedId }
        );
        Assert.False(IsSuccess(changed.RootElement));
        Assert.Equal(0, harness.Runtime.ItemSellCalls);
        harness.Runtime.DropItems[13].Amount++;

        var targetChangedId = await PrepareItemSellId(client);
        harness.Runtime.SellTargetState += "-moved";
        using var targetChanged = await client.SendCommandAsync(
            "sellItem",
            new() { ["setting"] = "13", ["value"] = targetChangedId }
        );
        Assert.False(IsSuccess(targetChanged.RootElement));
        Assert.Equal(0, harness.Runtime.ItemSellCalls);

        var finalCheckId = await PrepareItemSellId(client);
        harness.Runtime.ChangeSellStateAfterNextFingerprintRead = true;
        using var finalChanged = await client.SendCommandAsync(
            "sellItem",
            new() { ["setting"] = "13", ["value"] = finalCheckId }
        );
        Assert.False(IsSuccess(finalChanged.RootElement));
        Assert.Equal(0, harness.Runtime.ItemSellCalls);

        var expiredId = await PrepareItemSellId(client);
        harness.Runtime.AdvanceConfirmationClock(TimeSpan.FromSeconds(31));
        using var expired = await client.SendCommandAsync(
            "sellItem",
            new() { ["setting"] = "13", ["value"] = expiredId }
        );
        Assert.False(IsSuccess(expired.RootElement));
        Assert.Equal(0, harness.Runtime.ItemSellCalls);

        harness.Runtime.SelectedNpcAvailable = false;
        using var noNpc = await client.SendCommandAsync("prepareItemSell", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(noNpc.RootElement));
        harness.Runtime.SelectedNpcAvailable = true;
        harness.Runtime.BotRunning = true;
        using var running = await client.SendCommandAsync("prepareItemSell", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(running.RootElement));
        harness.Runtime.BotRunning = false;

        var validId = await PrepareItemSellId(client);
        using var duplicatePrepare = await client.SendCommandAsync("prepareItemSell", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(duplicatePrepare.RootElement));
        using var sold = await client.SendCommandAsync("sellItem", new() { ["setting"] = "13", ["value"] = validId });
        Assert.True(IsSuccess(sold.RootElement));
        Assert.Equal(1, harness.Runtime.ItemSellCalls);
        Assert.False(harness.Runtime.DropItems.ContainsKey(13));
        using var reused = await client.SendCommandAsync("sellItem", new() { ["setting"] = "13", ["value"] = validId });
        Assert.False(IsSuccess(reused.RootElement));
        Assert.Equal(1, harness.Runtime.ItemSellCalls);
    }

    private static async Task<string> PrepareItemSellId(PipeTestClient client)
    {
        using var prepared = await client.SendCommandAsync("prepareItemSell", new() { ["setting"] = "13" });
        Assert.True(IsSuccess(prepared.RootElement));
        return prepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
    }

    private static async Task<string> PrepareItemUseId(PipeTestClient client)
    {
        using var prepared = await client.SendCommandAsync("prepareItemUse", new() { ["setting"] = "13" });
        Assert.True(IsSuccess(prepared.RootElement));
        return prepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
    }

    [Fact]
    public async Task ItemDropConfirmation_RealPipeRejectsMissingExpiredReusedMismatchedAndChangedStateIds()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.DropItems[13] = new FakeBridgeRuntime.FakeDropItem
        {
            ItemId = 1234,
            CodeName = "ITEM_TEST_POTION",
            Amount = 5,
            CanDrop = true,
        };

        using var missing = await client.SendCommandAsync("dropItem", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(missing.RootElement));
        Assert.Equal(0, harness.Runtime.ItemDropCalls);

        using var unknown = await client.SendCommandAsync(
            "dropItem",
            new() { ["setting"] = "13", ["value"] = new string('0', 32) }
        );
        Assert.False(IsSuccess(unknown.RootElement));
        Assert.Equal(0, harness.Runtime.ItemDropCalls);

        var mismatchedId = await PrepareItemDropId(client);
        using var mismatched = await client.SendCommandAsync(
            "dropItem",
            new() { ["setting"] = "14", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatched.RootElement));
        Assert.Equal(0, harness.Runtime.ItemDropCalls);

        var changedId = await PrepareItemDropId(client);
        harness.Runtime.DropItems[13].Amount++;
        using var changedQuantity = await client.SendCommandAsync(
            "dropItem",
            new() { ["setting"] = "13", ["value"] = changedId }
        );
        Assert.False(IsSuccess(changedQuantity.RootElement));
        Assert.Equal(0, harness.Runtime.ItemDropCalls);
        harness.Runtime.DropItems[13].Amount--;

        var finalCheckId = await PrepareItemDropId(client);
        harness.Runtime.ChangeDropStateAfterNextFingerprintRead = true;
        using var changedImmediatelyBeforeDispatch = await client.SendCommandAsync(
            "dropItem",
            new() { ["setting"] = "13", ["value"] = finalCheckId }
        );
        Assert.False(IsSuccess(changedImmediatelyBeforeDispatch.RootElement));
        Assert.Equal(0, harness.Runtime.ItemDropCalls);
        harness.Runtime.DropItems[13].OptLevel--;

        var expiredId = await PrepareItemDropId(client);
        harness.Runtime.AdvanceConfirmationClock(TimeSpan.FromSeconds(31));
        using var expired = await client.SendCommandAsync(
            "dropItem",
            new() { ["setting"] = "13", ["value"] = expiredId }
        );
        Assert.False(IsSuccess(expired.RootElement));
        Assert.Equal(0, harness.Runtime.ItemDropCalls);

        harness.Runtime.BotRunning = true;
        using var runningPrepare = await client.SendCommandAsync("prepareItemDrop", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(runningPrepare.RootElement));
        harness.Runtime.BotRunning = false;

        var validId = await PrepareItemDropId(client);
        using var duplicatePrepare = await client.SendCommandAsync("prepareItemDrop", new() { ["setting"] = "13" });
        Assert.False(IsSuccess(duplicatePrepare.RootElement));
        using var dropped = await client.SendCommandAsync(
            "dropItem",
            new() { ["setting"] = "13", ["value"] = validId }
        );
        Assert.True(IsSuccess(dropped.RootElement));
        Assert.Equal(1, harness.Runtime.ItemDropCalls);
        Assert.DoesNotContain((byte)13, harness.Runtime.DropItems.Keys);

        using var reused = await client.SendCommandAsync("dropItem", new() { ["setting"] = "13", ["value"] = validId });
        Assert.False(IsSuccess(reused.RootElement));
        Assert.Equal(1, harness.Runtime.ItemDropCalls);
    }

    private static async Task<string> PrepareItemDropId(PipeTestClient client)
    {
        using var prepared = await client.SendCommandAsync("prepareItemDrop", new() { ["setting"] = "13" });
        Assert.True(IsSuccess(prepared.RootElement));
        return prepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
    }

    [Fact]
    public async Task StatPointConfirmation_RealPipeRejectsMissingExpiredReusedMismatchedAndChangedStateIds()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var missing = await client.SendCommandAsync("spendStatPoint", new() { ["setting"] = "strength" });
        Assert.False(IsSuccess(missing.RootElement));
        Assert.Equal(0, harness.Runtime.StatPointSpendCalls);

        using var invalidTarget = await client.SendCommandAsync("prepareStatPoint", new() { ["setting"] = "luck" });
        Assert.False(IsSuccess(invalidTarget.RootElement));
        Assert.Equal(0, harness.Runtime.StatPointSpendCalls);

        var mismatchedId = await PrepareStatPointId(client);
        using var mismatched = await client.SendCommandAsync(
            "spendStatPoint",
            new() { ["setting"] = "intelligence", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatched.RootElement));
        Assert.Equal(0, harness.Runtime.StatPointSpendCalls);

        var changedId = await PrepareStatPointId(client);
        harness.Runtime.StatPointsRemaining--;
        using var changed = await client.SendCommandAsync(
            "spendStatPoint",
            new() { ["setting"] = "strength", ["value"] = changedId }
        );
        Assert.False(IsSuccess(changed.RootElement));
        Assert.Equal(0, harness.Runtime.StatPointSpendCalls);
        harness.Runtime.StatPointsRemaining++;

        var finalCheckId = await PrepareStatPointId(client);
        harness.Runtime.ChangeStatStateAfterNextFingerprintRead = true;
        using var changedImmediatelyBeforeDispatch = await client.SendCommandAsync(
            "spendStatPoint",
            new() { ["setting"] = "strength", ["value"] = finalCheckId }
        );
        Assert.False(IsSuccess(changedImmediatelyBeforeDispatch.RootElement));
        Assert.Equal(0, harness.Runtime.StatPointSpendCalls);
        harness.Runtime.StatPointsRemaining++;

        var expiredId = await PrepareStatPointId(client);
        harness.Runtime.AdvanceConfirmationClock(TimeSpan.FromSeconds(31));
        using var expired = await client.SendCommandAsync(
            "spendStatPoint",
            new() { ["setting"] = "strength", ["value"] = expiredId }
        );
        Assert.False(IsSuccess(expired.RootElement));
        Assert.Equal(0, harness.Runtime.StatPointSpendCalls);

        harness.Runtime.BotRunning = true;
        using var runningPrepare = await client.SendCommandAsync(
            "prepareStatPoint",
            new() { ["setting"] = "strength" }
        );
        Assert.False(IsSuccess(runningPrepare.RootElement));
        harness.Runtime.BotRunning = false;

        var validId = await PrepareStatPointId(client);
        using var duplicatePrepare = await client.SendCommandAsync(
            "prepareStatPoint",
            new() { ["setting"] = "strength" }
        );
        Assert.False(IsSuccess(duplicatePrepare.RootElement));
        using var spent = await client.SendCommandAsync(
            "spendStatPoint",
            new() { ["setting"] = "strength", ["value"] = validId }
        );
        Assert.True(IsSuccess(spent.RootElement));
        Assert.Equal(1, harness.Runtime.StatPointSpendCalls);
        Assert.Equal(2, harness.Runtime.StatPointsRemaining);
        Assert.Equal(11, harness.Runtime.StrengthValue);

        using var reused = await client.SendCommandAsync(
            "spendStatPoint",
            new() { ["setting"] = "strength", ["value"] = validId }
        );
        Assert.False(IsSuccess(reused.RootElement));
        Assert.Equal(1, harness.Runtime.StatPointSpendCalls);
    }

    private static async Task<string> PrepareStatPointId(PipeTestClient client)
    {
        using var prepared = await client.SendCommandAsync("prepareStatPoint", new() { ["setting"] = "strength" });
        Assert.True(IsSuccess(prepared.RootElement));
        return prepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
    }

    [Fact]
    public async Task PartyKickConfirmation_RealPipeRejectsMissingExpiredReusedMismatchedAndChangedStateIds()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.PartyInParty = true;
        harness.Runtime.PartyIsLeader = true;
        harness.Runtime.PartyMemberNames.Add("MemberOne");

        using var missing = await client.SendCommandAsync("kickPartyMember", new() { ["setting"] = "MemberOne" });
        Assert.False(IsSuccess(missing.RootElement));
        Assert.Equal(0, harness.Runtime.PartyKickCalls);

        using var unknown = await client.SendCommandAsync(
            "kickPartyMember",
            new() { ["setting"] = "MemberOne", ["value"] = new string('0', 32) }
        );
        Assert.False(IsSuccess(unknown.RootElement));
        Assert.Equal(0, harness.Runtime.PartyKickCalls);

        var mismatchedId = await PreparePartyKickId(client);
        using var mismatched = await client.SendCommandAsync(
            "kickPartyMember",
            new() { ["setting"] = "OtherMember", ["value"] = mismatchedId }
        );
        Assert.False(IsSuccess(mismatched.RootElement));
        Assert.Equal(0, harness.Runtime.PartyKickCalls);

        var changedId = await PreparePartyKickId(client);
        harness.Runtime.PartyMemberNames.Clear();
        using var changed = await client.SendCommandAsync(
            "kickPartyMember",
            new() { ["setting"] = "MemberOne", ["value"] = changedId }
        );
        Assert.False(IsSuccess(changed.RootElement));
        Assert.Equal(0, harness.Runtime.PartyKickCalls);
        harness.Runtime.PartyMemberNames.Add("MemberOne");

        var expiredId = await PreparePartyKickId(client);
        harness.Runtime.AdvanceConfirmationClock(TimeSpan.FromSeconds(31));
        using var expired = await client.SendCommandAsync(
            "kickPartyMember",
            new() { ["setting"] = "MemberOne", ["value"] = expiredId }
        );
        Assert.False(IsSuccess(expired.RootElement));
        Assert.Equal(0, harness.Runtime.PartyKickCalls);

        var finalCheckId = await PreparePartyKickId(client);
        harness.Runtime.ChangePartyStateAfterNextFingerprintRead = true;
        using var changedImmediatelyBeforeDispatch = await client.SendCommandAsync(
            "kickPartyMember",
            new() { ["setting"] = "MemberOne", ["value"] = finalCheckId }
        );
        Assert.False(IsSuccess(changedImmediatelyBeforeDispatch.RootElement));
        Assert.Equal(0, harness.Runtime.PartyKickCalls);
        harness.Runtime.PartyMemberNames.Remove("UnexpectedMember");

        harness.Runtime.BotRunning = true;
        using var runningPrepare = await client.SendCommandAsync(
            "preparePartyKick",
            new() { ["setting"] = "MemberOne" }
        );
        Assert.False(IsSuccess(runningPrepare.RootElement));
        Assert.Equal(0, harness.Runtime.PartyKickCalls);
        harness.Runtime.BotRunning = false;

        var validId = await PreparePartyKickId(client);
        using var duplicatePrepare = await client.SendCommandAsync(
            "preparePartyKick",
            new() { ["setting"] = "MemberOne" }
        );
        Assert.False(IsSuccess(duplicatePrepare.RootElement));
        using var kicked = await client.SendCommandAsync(
            "kickPartyMember",
            new() { ["setting"] = "MemberOne", ["value"] = validId }
        );
        Assert.True(IsSuccess(kicked.RootElement));
        Assert.Equal(1, harness.Runtime.PartyKickCalls);
        Assert.DoesNotContain("MemberOne", harness.Runtime.PartyMemberNames);

        using var reused = await client.SendCommandAsync(
            "kickPartyMember",
            new() { ["setting"] = "MemberOne", ["value"] = validId }
        );
        Assert.False(IsSuccess(reused.RootElement));
        Assert.Equal(1, harness.Runtime.PartyKickCalls);
    }

    private static async Task<string> PreparePartyKickId(PipeTestClient client)
    {
        using var prepared = await client.SendCommandAsync("preparePartyKick", new() { ["setting"] = "MemberOne" });
        Assert.True(IsSuccess(prepared.RootElement));
        return prepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
    }

    private static async Task<string> PrepareProfileDeleteId(PipeTestClient client)
    {
        using var prepared = await client.SendCommandAsync(
            "prepareProfileDelete",
            new() { ["profileName"] = "TestProfile" }
        );
        Assert.True(IsSuccess(prepared.RootElement));
        return prepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
    }

    private static async Task<string> PrepareQuestAbandonId(PipeTestClient client)
    {
        using var prepared = await client.SendCommandAsync("prepareQuestAbandon", new() { ["setting"] = "9001" });
        Assert.True(IsSuccess(prepared.RootElement));
        return prepared.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
    }

    [Fact]
    public async Task Stage6SafeReadCommands_ReturnFixedSnapshotsAndBoundedRecentLogs()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.LureSnapshot = new
        {
            statusKnown = true,
            useScript = true,
            hasSelectedScript = true,
        };
        harness.Runtime.TradeSnapshot = new
        {
            statusKnown = true,
            buyGoods = false,
            routeCount = 2,
        };
        harness.Runtime.AlchemySnapshot = new
        {
            statusKnown = true,
            selectedEngine = "Enhance",
            configurationAvailable = true,
            configuration = new { targetConfigured = true, selectedElixirCount = 2 },
        };
        harness.Runtime.StatisticsSnapshot = new
        {
            statusKnown = true,
            level = 42,
            skillPoints = 900U,
            sessionStatistics = new
            {
                statusKnown = true,
                ratesPerHour = new { GoldPerHour = 1250 },
                sessionGains = new { Gold = 8000 },
            },
        };
        harness.Runtime.MultiCharacterSnapshot = new
        {
            statusKnown = true,
            totalCount = 1,
            runningCount = 0,
            hasMore = false,
            configuredCharacters = new[]
            {
                new
                {
                    characterName = "ManagedCharacter",
                    serverName = "TestShard",
                    profileName = "Default",
                    botbaseName = "RSBot.Training",
                    hasSavedAccountName = false,
                },
            },
        };
        harness.Runtime.ServerInformationSnapshot = new { statusKnown = true, joinedServer = "TestShard" };
        harness.Runtime.CommandCenterSnapshot = new { enabled = true };
        harness.Runtime.PythonPluginSnapshot = new
        {
            statusKnown = true,
            configuredEnabledPluginNames = new[] { "SafeInfo" },
        };
        for (var index = 0; index < 105; index++)
            EventManager.FireEvent("OnAddLog", $"stage six log sample {index}", LogLevel.Notify);

        foreach (
            var command in new[]
            {
                "getLureSettings",
                "getTradeSettings",
                "getAlchemySettings",
                "getStatisticsStatus",
                "getMultiCharacterStatus",
                "getServerInformation",
                "getCommandCenterStatus",
                "getPythonPluginStatus",
            }
        )
        {
            using var response = await client.SendCommandAsync(command);
            Assert.True(IsSuccess(response.RootElement));
        }

        using var alchemy = await client.SendCommandAsync("getAlchemySettings");
        var alchemyData = alchemy.RootElement.GetProperty("data");
        Assert.Equal("Enhance", alchemyData.GetProperty("selectedEngine").GetString());
        Assert.Equal(2, alchemyData.GetProperty("configuration").GetProperty("selectedElixirCount").GetInt32());

        using var statistics = await client.SendCommandAsync("getStatisticsStatus");
        var sessionStatistics = statistics.RootElement.GetProperty("data").GetProperty("sessionStatistics");
        Assert.Equal(1250, sessionStatistics.GetProperty("ratesPerHour").GetProperty("goldPerHour").GetInt32());
        Assert.Equal(8000, sessionStatistics.GetProperty("sessionGains").GetProperty("gold").GetInt32());
        using var multiCharacter = await client.SendCommandAsync("getMultiCharacterStatus");
        var configuredCharacters = multiCharacter.RootElement.GetProperty("data").GetProperty("configuredCharacters");
        Assert.Equal("ManagedCharacter", configuredCharacters[0].GetProperty("characterName").GetString());

        using var logs = await client.SendCommandAsync("getRecentLogs");
        Assert.True(IsSuccess(logs.RootElement));
        Assert.Equal(100, logs.RootElement.GetProperty("data").GetProperty("count").GetInt32());
        Assert.Equal(
            "stage six log sample 5",
            logs.RootElement.GetProperty("data").GetProperty("logs")[0].GetProperty("message").GetString()
        );
        using var invalidFields = await client.SendCommandAsync(
            "getRecentLogs",
            new Dictionary<string, object> { ["path"] = "arbitrary.txt" }
        );
        Assert.False(IsSuccess(invalidFields.RootElement));
    }

    [Fact]
    public async Task ProfileBotbaseAndGeneralSettingsQueries_ReturnWhitelistedSnapshots()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var profiles = await client.SendCommandAsync("getProfileStatus");
        using var botbases = await client.SendCommandAsync("getBotbaseStatus");
        using var settings = await client.SendCommandAsync("getGeneralSettings");

        Assert.True(IsSuccess(profiles.RootElement));
        Assert.Equal("Default", profiles.RootElement.GetProperty("data").GetProperty("selectedProfile").GetString());
        Assert.Equal("TestProfile", profiles.RootElement.GetProperty("data").GetProperty("profiles")[1].GetString());
        Assert.True(IsSuccess(botbases.RootElement));
        Assert.Equal("RSBot.Test", botbases.RootElement.GetProperty("data").GetProperty("selectedBotbase").GetString());
        Assert.True(IsSuccess(settings.RootElement));
        Assert.Equal(
            "en_US",
            settings.RootElement.GetProperty("data").GetProperty("general").GetProperty("language").GetString()
        );
        var settingsData = settings.RootElement.GetProperty("data");
        Assert.False(settingsData.TryGetProperty("proxyPassword", out _));
        Assert.False(settingsData.GetProperty("bot").TryGetProperty("staticCaptcha", out _));
        Assert.False(settingsData.GetProperty("bot").TryGetProperty("autoLoginAccountUsername", out _));
    }

    [Fact]
    public async Task ProfileAndBotbaseCommands_ValidateStateAndAreSafeToRepeat()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var missingProfileName = await client.SendCommandAsync("createProfile");
        using var invalidProfileName = await client.SendCommandAsync(
            "createProfile",
            new() { ["profileName"] = "../escape" }
        );
        using var created = await client.SendCommandAsync("createProfile", new() { ["profileName"] = "BridgeTest" });
        using var duplicate = await client.SendCommandAsync("createProfile", new() { ["profileName"] = "BridgeTest" });
        using var profileAfterCreate = await client.SendCommandAsync("getProfileStatus");
        using var missingDeleteConfirmation = await client.SendCommandAsync(
            "deleteProfile",
            new() { ["profileName"] = "BridgeTest" }
        );
        using var selected = await client.SendCommandAsync("selectProfile", new() { ["profileName"] = "TestProfile" });
        using var selectedAgain = await client.SendCommandAsync(
            "selectProfile",
            new() { ["profileName"] = "TestProfile" }
        );
        using var badPreference = await client.SendCommandAsync(
            "setProfileDialogPreference",
            new() { ["value"] = "maybe" }
        );
        using var preference = await client.SendCommandAsync(
            "setProfileDialogPreference",
            new() { ["value"] = "false" }
        );
        using var preferenceAgain = await client.SendCommandAsync(
            "setProfileDialogPreference",
            new() { ["value"] = "false" }
        );
        using var invalidBotbase = await client.SendCommandAsync(
            "selectBotbase",
            new() { ["botbaseName"] = "Unknown" }
        );

        Assert.False(IsSuccess(missingProfileName.RootElement));
        Assert.False(IsSuccess(invalidProfileName.RootElement));
        Assert.True(IsSuccess(created.RootElement));
        Assert.False(IsSuccess(duplicate.RootElement));
        Assert.True(IsSuccess(profileAfterCreate.RootElement));
        Assert.Equal(
            "Default",
            profileAfterCreate.RootElement.GetProperty("data").GetProperty("selectedProfile").GetString()
        );
        Assert.False(IsSuccess(missingDeleteConfirmation.RootElement));
        Assert.Contains("BridgeTest", harness.Runtime.Profiles);
        Assert.True(IsSuccess(selected.RootElement));
        Assert.True(IsSuccess(selectedAgain.RootElement));
        Assert.False(IsSuccess(badPreference.RootElement));
        Assert.True(IsSuccess(preference.RootElement));
        Assert.True(IsSuccess(preferenceAgain.RootElement));
        Assert.False(IsSuccess(invalidBotbase.RootElement));
        Assert.False(harness.Runtime.ShowProfileDialog);
        Assert.Equal("TestProfile", harness.Runtime.SelectedProfile);

        harness.Runtime.BotRunning = true;
        using var runningBotbase = await client.SendCommandAsync(
            "selectBotbase",
            new() { ["botbaseName"] = "RSBot.Test" }
        );
        Assert.False(IsSuccess(runningBotbase.RootElement));
        harness.Runtime.BotRunning = false;
        using var botbase = await client.SendCommandAsync("selectBotbase", new() { ["botbaseName"] = "RSBot.Other" });
        using var botbaseAgain = await client.SendCommandAsync(
            "selectBotbase",
            new() { ["botbaseName"] = "RSBot.Other" }
        );
        Assert.True(IsSuccess(botbase.RootElement));
        Assert.True(IsSuccess(botbaseAgain.RootElement));
        Assert.Equal(1, harness.Runtime.BotbaseSelectionCalls);

        harness.Runtime.ConfigurationFailure = new IOException("fake profile operation failure");
        using var failedCreate = await client.SendCommandAsync(
            "createProfile",
            new() { ["profileName"] = "FailedProfile" }
        );
        using var failedBotbase = await client.SendCommandAsync(
            "selectBotbase",
            new() { ["botbaseName"] = "RSBot.Other" }
        );
        Assert.False(IsSuccess(failedCreate.RootElement));
        Assert.False(IsSuccess(failedBotbase.RootElement));
        Assert.DoesNotContain("FailedProfile", harness.Runtime.Profiles);
        Assert.Equal("RSBot.Other", harness.Runtime.SelectedBotbase);
    }

    [Fact]
    public async Task GeneralSettingCommands_ValidateAllowlistAndReportPersistenceFailures()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var invalidInput = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.queueLeft", ["value"] = "10000" }
        );
        using var invalidBoolean = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.stayConnected", ["value"] = "yes" }
        );
        using var invalidDelay = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.loginDelay", ["value"] = "61" }
        );
        using var invalidWait = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.waitAfterDisconnect", ["value"] = "0" }
        );
        using var invalidBind = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.bindIp", ["value"] = "not-an-ip" }
        );
        using var unsupported = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.StaticCaptcha", ["value"] = "secret" }
        );
        using var invalidLanguage = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "general.language", ["value"] = "not-installed" }
        );
        using var language = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "general.language", ["value"] = "en_US" }
        );
        using var activeClientType = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.clientType", ["value"] = "Vietnam" }
        );
        harness.Runtime.CharacterLoaded = false;
        using var invalidClientType = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.clientType", ["value"] = "UnknownClient" }
        );
        using var clientType = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.clientType", ["value"] = "Vietnam" }
        );
        using var invalidTheme = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "application.themeMode", ["value"] = "custom-script" }
        );
        using var automaticTheme = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "application.themeMode", ["value"] = "auto" }
        );
        using var theme = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "application.themeMode", ["value"] = "dark" }
        );
        using var invalidSidebar = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "application.showSidebar", ["value"] = "yes" }
        );
        using var sidebar = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "application.showSidebar", ["value"] = "false" }
        );
        using var pythonPlugins = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "application.showPythonPlugins", ["value"] = "false" }
        );
        using var overlay = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "application.overlayEnabled", ["value"] = "true" }
        );
        using var logging = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.enableLog", ["value"] = "false" }
        );
        using var autoLogin = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.enableAutomatedLogin", ["value"] = "false" }
        );
        using var changed = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.startBot", ["value"] = "true" }
        );
        using var repeated = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.startBot", ["value"] = "true" }
        );
        using var queue = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.queueLeft", ["value"] = "100" }
        );
        foreach (
            var (setting, value) in new[]
            {
                ("general.autoTheme", "true"),
                ("general.autoUpdate", "false"),
                ("general.showExitDialog", "false"),
                ("bot.useReturnScroll", "true"),
                ("bot.stayConnected", "true"),
                ("bot.trayWhenMinimize", "true"),
                ("bot.enableLoginDelay", "true"),
                ("bot.enableWaitAfterDisconnect", "true"),
                ("bot.hideOnStartClient", "true"),
                ("bot.characterAutoSelect", "true"),
                ("bot.characterAutoSelectFirst", "true"),
                ("bot.characterAutoSelectHigher", "false"),
                ("bot.autoHidePendingWindow", "true"),
                ("bot.enableQueueLogs", "true"),
                ("bot.enableQueueNotification", "true"),
                ("bot.loginDelay", "30"),
                ("bot.waitAfterDisconnect", "5"),
                ("bot.bindIp", "127.0.0.1"),
            }
        )
        {
            using var supportedSetting = await client.SendCommandAsync(
                "setGeneralSetting",
                new() { ["setting"] = setting, ["value"] = value }
            );
            Assert.True(IsSuccess(supportedSetting.RootElement));
            Assert.Equal(value, harness.Runtime.GeneralSettings[setting]);
        }
        harness.Runtime.ConfigurationFailure = new IOException("fake config persistence failure");
        using var failure = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.startBot", ["value"] = "false" }
        );
        using var afterChanges = await client.SendCommandAsync("getGeneralSettings");

        Assert.False(IsSuccess(invalidInput.RootElement));
        Assert.False(IsSuccess(invalidBoolean.RootElement));
        Assert.False(IsSuccess(invalidDelay.RootElement));
        Assert.False(IsSuccess(invalidWait.RootElement));
        Assert.False(IsSuccess(invalidBind.RootElement));
        Assert.False(IsSuccess(unsupported.RootElement));
        Assert.False(IsSuccess(invalidLanguage.RootElement));
        Assert.True(IsSuccess(language.RootElement));
        Assert.False(IsSuccess(activeClientType.RootElement));
        Assert.False(IsSuccess(invalidClientType.RootElement));
        Assert.True(IsSuccess(clientType.RootElement));
        Assert.False(IsSuccess(invalidTheme.RootElement));
        Assert.True(IsSuccess(automaticTheme.RootElement));
        Assert.True(IsSuccess(theme.RootElement));
        Assert.False(IsSuccess(invalidSidebar.RootElement));
        Assert.True(IsSuccess(sidebar.RootElement));
        Assert.True(IsSuccess(pythonPlugins.RootElement));
        Assert.True(IsSuccess(overlay.RootElement));
        Assert.True(IsSuccess(logging.RootElement));
        Assert.True(IsSuccess(autoLogin.RootElement));
        Assert.True(IsSuccess(changed.RootElement));
        Assert.True(IsSuccess(repeated.RootElement));
        Assert.True(IsSuccess(queue.RootElement));
        Assert.False(IsSuccess(failure.RootElement));
        Assert.True(IsSuccess(afterChanges.RootElement));
        var changedSettings = afterChanges.RootElement.GetProperty("data");
        Assert.Equal("false", changedSettings.GetProperty("application").GetProperty("showSidebar").GetString());
        Assert.Equal("false", changedSettings.GetProperty("application").GetProperty("showPythonPlugins").GetString());
        Assert.Equal("true", changedSettings.GetProperty("application").GetProperty("overlayEnabled").GetString());
        Assert.Equal("true", harness.Runtime.GeneralSettings["bot.startBot"]);
        Assert.Equal("100", harness.Runtime.GeneralSettings["bot.queueLeft"]);
        Assert.Equal("en_US", harness.Runtime.GeneralSettings["general.language"]);
        Assert.Equal("Vietnam", harness.Runtime.GeneralSettings["bot.clientType"]);
        Assert.Equal("dark", harness.Runtime.GeneralSettings["application.themeMode"]);
        Assert.Equal("false", harness.Runtime.GeneralSettings["application.showSidebar"]);
        Assert.Equal("false", harness.Runtime.GeneralSettings["application.showPythonPlugins"]);
        Assert.Equal("true", harness.Runtime.GeneralSettings["application.overlayEnabled"]);
        Assert.Equal("false", harness.Runtime.GeneralSettings["bot.enableLog"]);
        Assert.Equal("false", harness.Runtime.GeneralSettings["bot.enableAutomatedLogin"]);
    }

    [Fact]
    public async Task LureAndTradeSettings_OnlyAcceptFixedStoppedBotTogglesAndBoundedNumbers()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.VisiblePlayers.Add("TradeTarget");
        using var lure = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "useSpeedDrug", ["value"] = "true" }
        );
        foreach (
            var setting in new[]
            {
                "walkRandomly",
                "stayAtCenter",
                "stayAtCenterForN",
                "useHowlingShout",
                "noHowlingAtCenter",
                "useAttackingSkills",
                "stopIfNumPartyMemberDead",
                "stopIfNumPartyMember",
                "stopIfNumMonsterType",
                "stopIfNumPartyMembersOnSpot",
            }
        )
        {
            using var toggle = await client.SendCommandAsync(
                "setLureSetting",
                new() { ["setting"] = setting, ["value"] = "true" }
            );
            Assert.True(IsSuccess(toggle.RootElement), setting);
            Assert.Equal("true", harness.Runtime.PlayerSettings[$"setLureSetting.{setting}"]);
        }
        using var trade = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "buyGoods", ["value"] = "false" }
        );
        using var traceTarget = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "tracePlayerName", ["value"] = "TradeTarget" }
        );
        using var tradeQuantity = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "buyGoodsQuantity", ["value"] = "24" }
        );
        using var tradeDistance = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "maxTransportDistance", ["value"] = "50" }
        );
        using var tradeRouteList = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "selectedRouteListIndex", ["value"] = "1" }
        );
        using var invalidTradeRouteList = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "selectedRouteListIndex", ["value"] = "3" }
        );
        using var invalidTradeQuantity = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "buyGoodsQuantity", ["value"] = "1000000" }
        );
        using var hidden = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "tracePlayerName", ["value"] = "other-character" }
        );
        using var unavailableTraceTarget = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "tracePlayerName", ["value"] = "NotVisible" }
        );
        using var invalidBoolean = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "useNormalAttack", ["value"] = "yes" }
        );
        using var lureCenter = await client.SendCommandAsync("setLureCenter");
        using var numericLure = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "stayAtCenterForSeconds", ["value"] = "45" }
        );
        using var outOfRangeLure = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "numPartyMember", ["value"] = "9" }
        );
        using var fractionalLure = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "numMonsterType", ["value"] = "4.5" }
        );
        using var lureRadius = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "radius", ["value"] = "35" }
        );
        using var monsterRarity = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "selectedMonsterType", ["value"] = "Champion" }
        );
        using var invalidMonsterRarity = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "selectedMonsterType", ["value"] = "champion" }
        );
        using var invalidLureRadius = await client.SendCommandAsync(
            "setLureSetting",
            new() { ["setting"] = "radius", ["value"] = "101" }
        );

        Assert.True(IsSuccess(lure.RootElement));
        Assert.True(IsSuccess(trade.RootElement));
        Assert.True(IsSuccess(traceTarget.RootElement));
        Assert.True(IsSuccess(tradeQuantity.RootElement));
        Assert.True(IsSuccess(tradeDistance.RootElement));
        Assert.True(IsSuccess(tradeRouteList.RootElement));
        Assert.False(IsSuccess(invalidTradeRouteList.RootElement));
        Assert.False(IsSuccess(invalidTradeQuantity.RootElement));
        Assert.DoesNotContain("TradeTarget", traceTarget.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("TradeTarget", harness.Runtime.LastTradeTraceTarget);
        Assert.False(IsSuccess(hidden.RootElement));
        Assert.False(IsSuccess(unavailableTraceTarget.RootElement));
        Assert.False(IsSuccess(invalidBoolean.RootElement));
        Assert.True(IsSuccess(lureCenter.RootElement));
        Assert.True(IsSuccess(numericLure.RootElement));
        Assert.False(IsSuccess(outOfRangeLure.RootElement));
        Assert.False(IsSuccess(fractionalLure.RootElement));
        Assert.True(IsSuccess(lureRadius.RootElement));
        Assert.True(IsSuccess(monsterRarity.RootElement));
        Assert.False(IsSuccess(invalidMonsterRarity.RootElement));
        Assert.False(IsSuccess(invalidLureRadius.RootElement));
        Assert.Equal(1, harness.Runtime.LureCenterSetCalls);
        Assert.Equal("true", harness.Runtime.PlayerSettings["setLureSetting.useSpeedDrug"]);
        Assert.Equal("45", harness.Runtime.PlayerSettings["setLureSetting.stayAtCenterForSeconds"]);
        Assert.Equal("35", harness.Runtime.PlayerSettings["setLureSetting.radius"]);
        Assert.Equal("false", harness.Runtime.PlayerSettings["setTradeSetting.buyGoods"]);
        Assert.Equal("24", harness.Runtime.PlayerSettings["setTradeSetting.buyGoodsQuantity"]);
        Assert.Equal("50", harness.Runtime.PlayerSettings["setTradeSetting.maxTransportDistance"]);
        Assert.Equal("1", harness.Runtime.PlayerSettings["setTradeSetting.selectedRouteListIndex"]);
        harness.Runtime.ConfigurationFailure = new IOException("fake player config save failure");
        using var routeSaveFailure = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "selectedRouteListIndex", ["value"] = "2" }
        );
        Assert.False(IsSuccess(routeSaveFailure.RootElement));
        Assert.Equal("1", harness.Runtime.PlayerSettings["setTradeSetting.selectedRouteListIndex"]);
        harness.Runtime.ConfigurationFailure = null;

        harness.Runtime.BotRunning = true;
        using var wrongState = await client.SendCommandAsync(
            "setTradeSetting",
            new() { ["setting"] = "sellGoods", ["value"] = "false" }
        );
        Assert.False(IsSuccess(wrongState.RootElement));
        using var wrongLureCenterState = await client.SendCommandAsync("setLureCenter");
        Assert.False(IsSuccess(wrongLureCenterState.RootElement));
        Assert.Equal(1, harness.Runtime.LureCenterSetCalls);
    }

    [Fact]
    public async Task PartyShareSettings_OnlyAcceptFixedStoppedBotBooleans()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        using var expShare = await client.SendCommandAsync(
            "setPartySetting",
            new() { ["setting"] = "expAutoShare", ["value"] = "false" }
        );
        using var itemShare = await client.SendCommandAsync(
            "setPartySetting",
            new() { ["setting"] = "itemAutoShare", ["value"] = "true" }
        );
        using var inviteSetting = await client.SendCommandAsync(
            "setPartySetting",
            new() { ["setting"] = "allowInvitations", ["value"] = "false" }
        );
        using var unsafeSetting = await client.SendCommandAsync(
            "setPartySetting",
            new() { ["setting"] = "acceptAll", ["value"] = "true" }
        );
        using var invalidBoolean = await client.SendCommandAsync(
            "setPartySetting",
            new() { ["setting"] = "expAutoShare", ["value"] = "1" }
        );

        Assert.True(IsSuccess(expShare.RootElement));
        Assert.True(IsSuccess(itemShare.RootElement));
        Assert.True(IsSuccess(inviteSetting.RootElement));
        Assert.False(IsSuccess(unsafeSetting.RootElement));
        Assert.False(IsSuccess(invalidBoolean.RootElement));
        Assert.Equal("false", harness.Runtime.PlayerSettings["setPartySetting.expAutoShare"]);
        Assert.Equal("true", harness.Runtime.PlayerSettings["setPartySetting.itemAutoShare"]);
        Assert.Equal("false", harness.Runtime.PlayerSettings["setPartySetting.allowInvitations"]);

        harness.Runtime.BotRunning = true;
        using var wrongState = await client.SendCommandAsync(
            "setPartySetting",
            new() { ["setting"] = "expAutoShare", ["value"] = "true" }
        );
        Assert.False(IsSuccess(wrongState.RootElement));

        harness.Runtime.BotRunning = false;
        harness.Runtime.CharacterLoaded = false;
        using var noCharacter = await client.SendCommandAsync(
            "setPartySetting",
            new() { ["setting"] = "itemAutoShare", ["value"] = "false" }
        );
        Assert.False(IsSuccess(noCharacter.RootElement));
    }

    [Fact]
    public async Task TrainingSkillAndProtectionSettings_ValidateStatePersistAndRepeat()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var trainingSnapshot = await client.SendCommandAsync("getTrainingSettings");
        using var skillSnapshot = await client.SendCommandAsync("getSkillSettings");
        using var protectionSnapshot = await client.SendCommandAsync("getProtectionSettings");
        using var invalidTraining = await client.SendCommandAsync(
            "setTrainingSetting",
            new() { ["setting"] = "followDistance", ["value"] = "31" }
        );
        using var fractionalTraining = await client.SendCommandAsync(
            "setTrainingSetting",
            new() { ["setting"] = "followDistance", ["value"] = "2.5" }
        );
        using var unsupportedTraining = await client.SendCommandAsync(
            "setTrainingSetting",
            new() { ["setting"] = "walkbackFile", ["value"] = "C:\\unsafe.rbs" }
        );
        using var training = await client.SendCommandAsync(
            "setTrainingSetting",
            new() { ["setting"] = "attackWeakerFirst", ["value"] = "true" }
        );
        using var trainingAgain = await client.SendCommandAsync(
            "setTrainingSetting",
            new() { ["setting"] = "attackWeakerFirst", ["value"] = "true" }
        );
        using var skill = await client.SendCommandAsync(
            "setSkillSetting",
            new() { ["setting"] = "resRadius", ["value"] = "100" }
        );
        using var protection = await client.SendCommandAsync(
            "setProtectionSetting",
            new() { ["setting"] = "useHpPotions", ["value"] = "false" }
        );
        using var invalidProtection = await client.SendCommandAsync(
            "setProtectionSetting",
            new() { ["setting"] = "minHpPotionPercent", ["value"] = "0" }
        );

        Assert.True(IsSuccess(trainingSnapshot.RootElement));
        Assert.True(IsSuccess(skillSnapshot.RootElement));
        Assert.True(IsSuccess(protectionSnapshot.RootElement));
        Assert.False(IsSuccess(invalidTraining.RootElement));
        Assert.False(IsSuccess(fractionalTraining.RootElement));
        Assert.False(IsSuccess(unsupportedTraining.RootElement));
        Assert.True(IsSuccess(training.RootElement));
        Assert.True(IsSuccess(trainingAgain.RootElement));
        Assert.True(IsSuccess(skill.RootElement));
        Assert.True(IsSuccess(protection.RootElement));
        Assert.False(IsSuccess(invalidProtection.RootElement));
        Assert.Equal("true", harness.Runtime.PlayerSettings["setTrainingSetting.attackWeakerFirst"]);
        Assert.Equal("100", harness.Runtime.PlayerSettings["setSkillSetting.resRadius"]);
        Assert.Equal("false", harness.Runtime.PlayerSettings["setProtectionSetting.useHpPotions"]);

        harness.Runtime.CharacterLoaded = false;
        using var noCharacterTraining = await client.SendCommandAsync("getTrainingSettings");
        using var noCharacterSkills = await client.SendCommandAsync("getSkillSettings");
        using var noCharacterProtection = await client.SendCommandAsync("getProtectionSettings");
        using var wrongState = await client.SendCommandAsync(
            "setProtectionSetting",
            new() { ["setting"] = "useHpPotions", ["value"] = "true" }
        );
        Assert.False(IsSuccess(wrongState.RootElement));
        Assert.False(noCharacterTraining.RootElement.GetProperty("data").GetProperty("statusKnown").GetBoolean());
        Assert.False(noCharacterSkills.RootElement.GetProperty("data").GetProperty("statusKnown").GetBoolean());
        Assert.False(noCharacterProtection.RootElement.GetProperty("data").GetProperty("statusKnown").GetBoolean());
        Assert.False(noCharacterTraining.RootElement.GetProperty("data").TryGetProperty("training", out _));
        Assert.False(noCharacterSkills.RootElement.GetProperty("data").TryGetProperty("skills", out _));
        Assert.False(noCharacterProtection.RootElement.GetProperty("data").TryGetProperty("protection", out _));

        harness.Runtime.CharacterLoaded = true;
        harness.Runtime.ConfigurationFailure = new IOException("fake player config save failure");
        using var saveFailure = await client.SendCommandAsync(
            "setProtectionSetting",
            new() { ["setting"] = "useHpPotions", ["value"] = "true" }
        );
        Assert.False(IsSuccess(saveFailure.RootElement));
        Assert.Equal("false", harness.Runtime.PlayerSettings["setProtectionSetting.useHpPotions"]);
    }

    [Fact]
    public void BridgeScriptPathPolicy_AllowsOnlyExistingScriptsContainedInRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "RSBot.Bridge.ScriptPolicy", Guid.NewGuid().ToString("N"));
        var nested = Path.Combine(root, "walkback");
        Directory.CreateDirectory(nested);
        var validScript = Path.Combine(nested, "safe.rbs");
        var externalScript = Path.Combine(Path.GetDirectoryName(root), Guid.NewGuid().ToString("N") + ".rbs");
        File.WriteAllText(validScript, "return");
        File.WriteAllText(externalScript, "outside");

        try
        {
            Assert.True(BridgeScriptPathPolicy.TryResolve(root, "walkback/safe.rbs", out var resolved, out _));
            Assert.Equal(Path.GetFullPath(validScript), resolved);
            Assert.False(BridgeScriptPathPolicy.TryResolve(root, "..\\outside.rbs", out _, out _));
            Assert.False(BridgeScriptPathPolicy.TryResolve(root, validScript, out _, out _));
            Assert.False(BridgeScriptPathPolicy.TryResolve(root, "walkback/missing.rbs", out _, out _));
            Assert.False(BridgeScriptPathPolicy.TryResolve(root, "walkback/readme.txt", out _, out _));

            var escapedLink = Path.Combine(nested, "outside-link.rbs");
            try
            {
                File.CreateSymbolicLink(escapedLink, externalScript);
                Assert.False(BridgeScriptPathPolicy.TryResolve(root, "walkback/outside-link.rbs", out _, out _));
            }
            catch (UnauthorizedAccessException) { }
            catch (PlatformNotSupportedException) { }
            catch (IOException) { }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            File.Delete(externalScript);
        }
    }

    [Fact]
    public async Task TrainingAreaWalkbackAndSkillListCommands_ValidateStateAndRemainConfigurationOnly()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var currentArea = await client.SendCommandAsync(
            "setTrainingArea",
            new() { ["setting"] = "current", ["value"] = "50" }
        );
        using var coordinates = await client.SendCommandAsync(
            "setTrainingArea",
            new() { ["setting"] = "coordinates", ["value"] = "123.5,456.75,75" }
        );
        using var invalidCoordinates = await client.SendCommandAsync(
            "setTrainingArea",
            new() { ["setting"] = "coordinates", ["value"] = "2000,0,50" }
        );
        using var validScript = await client.SendCommandAsync(
            "setWalkbackScript",
            new() { ["setting"] = "file", ["value"] = "walkback.rbs" }
        );
        using var invalidScript = await client.SendCommandAsync(
            "setWalkbackScript",
            new() { ["setting"] = "file", ["value"] = "..\\outside.rbs" }
        );
        using var attackSkills = await client.SendCommandAsync(
            "setAttackSkills",
            new() { ["setting"] = "0", ["value"] = "1001,1002" }
        );
        using var invalidAttackSkills = await client.SendCommandAsync(
            "setAttackSkills",
            new() { ["setting"] = "0", ["value"] = "9999" }
        );
        using var buffSkills = await client.SendCommandAsync(
            "setBuffSkills",
            new() { ["setting"] = "skills", ["value"] = "2001" }
        );
        using var repeatedBuffs = await client.SendCommandAsync(
            "setBuffSkills",
            new() { ["setting"] = "skills", ["value"] = "2001" }
        );

        Assert.True(IsSuccess(currentArea.RootElement));
        Assert.True(IsSuccess(coordinates.RootElement));
        Assert.False(IsSuccess(invalidCoordinates.RootElement));
        Assert.True(IsSuccess(validScript.RootElement));
        Assert.False(IsSuccess(invalidScript.RootElement));
        Assert.True(IsSuccess(attackSkills.RootElement));
        Assert.False(IsSuccess(invalidAttackSkills.RootElement));
        Assert.True(IsSuccess(buffSkills.RootElement));
        Assert.True(IsSuccess(repeatedBuffs.RootElement));
        Assert.Equal("coordinates:123.5,456.75,75", harness.Runtime.PlayerSettings["trainingArea"]);
        Assert.Equal("walkback.rbs", harness.Runtime.PlayerSettings["walkbackScript"]);
        Assert.Equal("1001,1002", harness.Runtime.PlayerSettings["attackSkills.0"]);
        Assert.Equal("2001", harness.Runtime.PlayerSettings["buffSkills"]);
        Assert.Equal(0, harness.Runtime.CharacterMovementCalls);
        Assert.Equal(0, harness.Runtime.DirectSkillCastCalls);

        harness.Runtime.BotRunning = true;
        using var runningBotArea = await client.SendCommandAsync(
            "setTrainingArea",
            new() { ["setting"] = "current", ["value"] = "50" }
        );
        Assert.False(IsSuccess(runningBotArea.RootElement));
        harness.Runtime.BotRunning = false;
        harness.Runtime.CharacterLoaded = false;
        using var noCharacterSkills = await client.SendCommandAsync(
            "setAttackSkills",
            new() { ["setting"] = "0", ["value"] = "1001" }
        );
        Assert.False(IsSuccess(noCharacterSkills.RootElement));

        harness.Runtime.CharacterLoaded = true;
        harness.Runtime.ConfigurationFailure = new IOException("fake player config save failure");
        using var saveFailure = await client.SendCommandAsync(
            "setTrainingArea",
            new() { ["setting"] = "current", ["value"] = "50" }
        );
        Assert.False(IsSuccess(saveFailure.RootElement));
        Assert.Equal("coordinates:123.5,456.75,75", harness.Runtime.PlayerSettings["trainingArea"]);
    }

    [Fact]
    public async Task StartStopCommands_AreSuccessfulAndRepeatedRequestsAreIdempotent()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var start = await client.SendCommandAsync("startBot");
        using var startAgain = await client.SendCommandAsync("startBot");
        using var stop = await client.SendCommandAsync("stopBot");
        using var stopAgain = await client.SendCommandAsync("stopBot");

        Assert.True(IsSuccess(start.RootElement));
        Assert.True(IsSuccess(startAgain.RootElement));
        Assert.True(IsSuccess(stop.RootElement));
        Assert.True(IsSuccess(stopAgain.RootElement));
        Assert.Equal(1, harness.Runtime.StartCalls);
        Assert.Equal(1, harness.Runtime.StopCalls);
        Assert.Equal(2, harness.Runtime.Ui.StatusPublications);
        Assert.Equal(1, harness.Runtime.Ui.StopNotifications);
    }

    [Theory]
    [InlineData("RSBot.Alchemy")]
    [InlineData("RSBot.Lure")]
    [InlineData("RSBot.Trade")]
    public async Task StartBot_RejectsUserDeferredBotbases(string botbaseName)
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.SelectedBotbase = botbaseName;

        using var start = await client.SendCommandAsync("startBot");
        using var autostart = await client.SendCommandAsync(
            "setGeneralSetting",
            new() { ["setting"] = "bot.startBot", ["value"] = "true" }
        );

        Assert.False(IsSuccess(start.RootElement));
        Assert.Contains("deferred", Error(start.RootElement), StringComparison.OrdinalIgnoreCase);
        Assert.False(IsSuccess(autostart.RootElement));
        Assert.Equal(0, harness.Runtime.StartCalls);
        Assert.False(harness.Runtime.GeneralSettings.ContainsKey("bot.startBot"));
    }

    [Fact]
    public async Task PauseResumeCommands_AreReversibleAndRepeatedRequestsAreIdempotent()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.BotRunning = true;

        using var pause = await client.SendCommandAsync("pauseBot");
        using var pauseAgain = await client.SendCommandAsync("pauseBot");
        using var resume = await client.SendCommandAsync("resumeBot");
        using var resumeAgain = await client.SendCommandAsync("resumeBot");

        Assert.True(IsSuccess(pause.RootElement));
        Assert.True(IsSuccess(pauseAgain.RootElement));
        Assert.True(IsSuccess(resume.RootElement));
        Assert.True(IsSuccess(resumeAgain.RootElement));
        Assert.False(harness.Runtime.BotPaused);
        Assert.Equal(1, harness.Runtime.PauseCalls);
        Assert.Equal(1, harness.Runtime.ResumeCalls);
    }

    [Fact]
    public async Task LifecycleCommands_ReturnWrongStateAndFailureResults()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        harness.Runtime.AgentConnected = false;
        using var disconnected = await client.SendCommandAsync("startBot");
        Assert.False(IsSuccess(disconnected.RootElement));
        Assert.Contains("not connected", Error(disconnected.RootElement), StringComparison.OrdinalIgnoreCase);

        harness.Runtime.AgentConnected = true;
        harness.Runtime.BotInitialized = false;
        using var noBot = await client.SendCommandAsync("startBot");
        Assert.False(IsSuccess(noBot.RootElement));
        Assert.Contains("not initialized", Error(noBot.RootElement), StringComparison.OrdinalIgnoreCase);

        harness.Runtime.BotInitialized = true;
        harness.Runtime.CharacterLoaded = false;
        using var noCharacter = await client.SendCommandAsync("startBot");
        Assert.False(IsSuccess(noCharacter.RootElement));
        Assert.Contains("character", Error(noCharacter.RootElement), StringComparison.OrdinalIgnoreCase);

        harness.Runtime.CharacterLoaded = true;
        harness.Runtime.StartFailure = new InvalidOperationException("fake start failure");
        using var startFailure = await client.SendCommandAsync("startBot");
        Assert.False(IsSuccess(startFailure.RootElement));
        Assert.Contains("fake start failure", Error(startFailure.RootElement));

        harness.Runtime.StartFailure = null;
        harness.Runtime.BotRunning = true;
        harness.Runtime.StopFailure = new InvalidOperationException("fake stop failure");
        using var stopFailure = await client.SendCommandAsync("stopBot");
        Assert.False(IsSuccess(stopFailure.RootElement));
        Assert.Contains("fake stop failure", Error(stopFailure.RootElement));
    }

    [Fact]
    public async Task WindowAndShutdownCommands_AreAuthenticatedIdempotentAndFailSafely()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        harness.Runtime.UiAvailable = false;
        using var noUi = await client.SendCommandAsync("showWindow");
        Assert.False(IsSuccess(noUi.RootElement));
        Assert.Contains("UI", Error(noUi.RootElement), StringComparison.OrdinalIgnoreCase);
        using var noUiShutdown = await client.SendCommandAsync("shutdown");
        Assert.False(IsSuccess(noUiShutdown.RootElement));
        Assert.Equal(0, harness.Runtime.ShutdownRequests);

        harness.Runtime.UiAvailable = true;
        harness.Runtime.UiFailure = new InvalidOperationException("fake UI failure");
        using var failedHide = await client.SendCommandAsync("hideWindow");
        Assert.False(IsSuccess(failedHide.RootElement));
        Assert.Contains("fake UI failure", Error(failedHide.RootElement));
        Assert.True(harness.Runtime.WindowVisible);

        harness.Runtime.UiFailure = null;
        using var hide = await client.SendCommandAsync("hideWindow");
        using var hideAgain = await client.SendCommandAsync("hideWindow");
        using var show = await client.SendCommandAsync("showWindow");
        using var showAgain = await client.SendCommandAsync("showWindow");
        using var hideOnceMore = await client.SendCommandAsync("hideWindow");
        using var shutdown = await client.SendCommandAsync("shutdown");
        using var shutdownAgain = await client.SendCommandAsync("shutdown");

        Assert.True(IsSuccess(show.RootElement));
        Assert.True(IsSuccess(showAgain.RootElement));
        Assert.True(IsSuccess(hide.RootElement));
        Assert.True(IsSuccess(hideAgain.RootElement));
        Assert.True(IsSuccess(hideOnceMore.RootElement));
        Assert.True(IsSuccess(shutdown.RootElement));
        Assert.True(IsSuccess(shutdownAgain.RootElement));
        Assert.False(harness.Runtime.WindowVisible);
        Assert.Equal(1, harness.Runtime.WindowShowTransitions);
        Assert.Equal(2, harness.Runtime.WindowHideTransitions);
        Assert.Equal(1, harness.Runtime.ShutdownRequests);
    }

    [Fact]
    public void PartyJoinSelectionStore_ExpiresAfterThirtySecondsAndConsumesAtomically()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var store = new PartyJoinSelectionStore(clock);
        var party = new BridgePartyMatch
        {
            Id = 21,
            Leader = "Leader",
            Title = "Test party",
            Joinable = true,
        };

        Assert.True(store.TryRegister(2, party, out var validSelection));
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.True(store.TryConsume(validSelection, out var selection, out var error));
        Assert.Equal(string.Empty, error);
        Assert.Equal((byte)2, selection.Page);
        Assert.Equal(21U, selection.PartyId);
        Assert.Equal(clock.GetUtcNow() + TimeSpan.FromSeconds(1), selection.ExpiresAt);
        Assert.False(store.TryConsume(validSelection, out _, out _));

        Assert.True(store.TryRegister(2, party, out var concurrentSelection));
        var consumedCount = 0;
        Parallel.Invoke(
            () =>
            {
                if (store.TryConsume(concurrentSelection, out _, out _))
                    Interlocked.Increment(ref consumedCount);
            },
            () =>
            {
                if (store.TryConsume(concurrentSelection, out _, out _))
                    Interlocked.Increment(ref consumedCount);
            }
        );
        Assert.Equal(1, consumedCount);

        Assert.True(store.TryRegister(2, party, out var expiredSelection));
        clock.Advance(PartyJoinSelectionStore.SelectionLifetime);
        Assert.False(store.TryConsume(expiredSelection, out _, out _));
    }

    [Fact]
    public async Task PartyMatchingCommands_UseBoundedPagesAndOneUseSelectionTokens()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var badPage = await client.SendCommandAsync("getPartyMatchingPage", new() { ["setting"] = "256" });
        using var badSelection = await client.SendCommandAsync(
            "joinMatchingParty",
            new() { ["setting"] = "not-a-selection" }
        );
        Assert.False(IsSuccess(badPage.RootElement));
        Assert.False(IsSuccess(badSelection.RootElement));
        Assert.Empty(harness.Runtime.RequestedPartyPages);

        using var page = await client.SendCommandAsync("getPartyMatchingPage", new() { ["setting"] = "2" });
        Assert.True(IsSuccess(page.RootElement));
        Assert.Equal((byte)2, harness.Runtime.RequestedPartyPages[0]);
        var parties = page.RootElement.GetProperty("data").GetProperty("parties");
        Assert.Equal(30, page.RootElement.GetProperty("data").GetProperty("selectionLifetimeSeconds").GetInt32());
        var selectionId = parties[0].GetProperty("selectionId").GetString();
        Assert.Equal("Leader", parties[0].GetProperty("leader").GetString());

        using var join = await client.SendCommandAsync("joinMatchingParty", new() { ["setting"] = selectionId });
        using var replay = await client.SendCommandAsync("joinMatchingParty", new() { ["setting"] = selectionId });
        Assert.True(IsSuccess(join.RootElement));
        Assert.False(IsSuccess(replay.RootElement));
        Assert.Equal(1, harness.Runtime.PartyJoinCalls);
    }

    [Fact]
    public async Task CommandCenterAction_UsesOnlyTypedAllowlistedActionsAndBoundedAreaRadius()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var arbitrary = await client.SendCommandAsync(
            "commandCenterAction",
            new() { ["setting"] = "start; delete" }
        );
        using var badRadius = await client.SendCommandAsync(
            "commandCenterAction",
            new() { ["setting"] = "area", ["value"] = "101" }
        );
        using var area = await client.SendCommandAsync(
            "commandCenterAction",
            new() { ["setting"] = "area", ["value"] = "25" }
        );
        using var buffs = await client.SendCommandAsync("commandCenterAction", new() { ["setting"] = "buff" });

        Assert.False(IsSuccess(arbitrary.RootElement));
        Assert.False(IsSuccess(badRadius.RootElement));
        Assert.True(IsSuccess(area.RootElement));
        Assert.True(IsSuccess(buffs.RootElement));
        Assert.Equal(2, harness.Runtime.CommandCenterActionCalls);
        Assert.Equal("buff", harness.Runtime.LastCommandCenterAction);
        Assert.Null(harness.Runtime.LastCommandCenterActionValue);
    }

    [Fact]
    public async Task TargetSelection_RequiresAnExactBoundedMonsterName()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var missing = await client.SendCommandAsync("selectTarget", new() { ["setting"] = "" });
        using var padded = await client.SendCommandAsync("selectTarget", new() { ["setting"] = "VisibleMonster " });
        Assert.False(IsSuccess(missing.RootElement));
        Assert.False(IsSuccess(padded.RootElement));
        Assert.Equal(0, harness.Runtime.TargetSelectionCalls);

        using var select = await client.SendCommandAsync("selectTarget", new() { ["setting"] = "VisibleMonster" });
        Assert.True(IsSuccess(select.RootElement));
        Assert.Equal(1, harness.Runtime.TargetSelectionCalls);
        Assert.Equal("VisibleMonster", harness.Runtime.LastSelectedTargetName);
    }

    [Fact]
    public async Task MapMovement_RejectsUnboundedOffsetsAndRoutesOneTypedMove()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var outOfBounds = await client.SendCommandAsync(
            "moveCharacter",
            new() { ["setting"] = "1921", ["value"] = "400" }
        );
        using var malformed = await client.SendCommandAsync(
            "moveCharacter",
            new() { ["setting"] = "NaN", ["value"] = "400" }
        );
        Assert.False(IsSuccess(outOfBounds.RootElement));
        Assert.False(IsSuccess(malformed.RootElement));
        Assert.Equal(0, harness.Runtime.CharacterMoveCalls);

        using var move = await client.SendCommandAsync(
            "moveCharacter",
            new() { ["setting"] = "1200.5", ["value"] = "950" }
        );
        Assert.True(IsSuccess(move.RootElement));
        Assert.Equal(1, harness.Runtime.CharacterMoveCalls);
        Assert.Equal("1200.5", harness.Runtime.LastMoveX);
        Assert.Equal("950", harness.Runtime.LastMoveY);
    }

    [Fact]
    public async Task SkillCasting_RequiresTypedSkillAndOptionalCurrentTargetIds()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var badSkill = await client.SendCommandAsync("castSkill", new() { ["setting"] = "0" });
        using var badTarget = await client.SendCommandAsync(
            "castSkill",
            new() { ["setting"] = "2001", ["value"] = "self" }
        );
        Assert.False(IsSuccess(badSkill.RootElement));
        Assert.False(IsSuccess(badTarget.RootElement));
        Assert.Equal(0, harness.Runtime.SkillCastCalls);

        using var selfBuff = await client.SendCommandAsync("castSkill", new() { ["setting"] = "2001" });
        Assert.True(IsSuccess(selfBuff.RootElement));
        Assert.Equal(1, harness.Runtime.SkillCastCalls);
        Assert.Equal("2001", harness.Runtime.LastCastSkillId);
        Assert.Null(harness.Runtime.LastCastTargetId);

        using var badAttackTarget = await client.SendCommandAsync(
            "castAttackSkill",
            new() { ["setting"] = "2002", ["value"] = "" }
        );
        using var attack = await client.SendCommandAsync(
            "castAttackSkill",
            new() { ["setting"] = "2002", ["value"] = "VisibleMonster" }
        );
        Assert.False(IsSuccess(badAttackTarget.RootElement));
        Assert.True(IsSuccess(attack.RootElement));
        Assert.Equal(1, harness.Runtime.AttackSkillCastCalls);
        Assert.Equal("2002", harness.Runtime.LastAttackSkillId);
        Assert.Equal("VisibleMonster", harness.Runtime.LastAttackTargetName);

        using var invalidManagedAction = await client.SendCommandAsync(
            "multiCharacterAction",
            new() { ["setting"] = "delete", ["value"] = "ManagedOne" }
        );
        using var managedAction = await client.SendCommandAsync(
            "multiCharacterAction",
            new() { ["setting"] = "stop", ["value"] = "ManagedOne" }
        );
        Assert.False(IsSuccess(invalidManagedAction.RootElement));
        Assert.True(IsSuccess(managedAction.RootElement));
        Assert.Equal(1, harness.Runtime.MultiCharacterActionCalls);
        Assert.Equal("stop", harness.Runtime.LastMultiCharacterAction);
        Assert.Equal("ManagedOne", harness.Runtime.LastManagedCharacter);
        harness.Runtime.ManagedCharacterBotbase = "RSBot.Alchemy";
        using var deferredManagedStart = await client.SendCommandAsync(
            "multiCharacterAction",
            new() { ["setting"] = "start", ["value"] = "ManagedOne" }
        );
        Assert.False(IsSuccess(deferredManagedStart.RootElement));
        Assert.Equal(1, harness.Runtime.MultiCharacterActionCalls);

        using var missingManagedProfile = await client.SendCommandAsync(
            "selectMultiCharacterProfile",
            new() { ["setting"] = "Missing", ["value"] = "Alternate" }
        );
        Assert.False(IsSuccess(missingManagedProfile.RootElement));
        using var unknownProfile = await client.SendCommandAsync(
            "selectMultiCharacterProfile",
            new() { ["setting"] = "ManagedOne", ["value"] = "NotAProfile" }
        );
        Assert.False(IsSuccess(unknownProfile.RootElement));
        Assert.Equal(0, harness.Runtime.ManagedProfileSelectionCalls);

        using var selectedProfile = await client.SendCommandAsync(
            "selectMultiCharacterProfile",
            new() { ["setting"] = "ManagedOne", ["value"] = "Alternate" }
        );
        Assert.True(IsSuccess(selectedProfile.RootElement));
        Assert.Equal(1, harness.Runtime.ManagedProfileSelectionCalls);
        Assert.Equal("Alternate", harness.Runtime.ManagedCharacterProfiles["ManagedOne"]);

        harness.Runtime.ManagedCharacterActive = true;
        using var changedWhileActive = await client.SendCommandAsync(
            "selectMultiCharacterProfile",
            new() { ["setting"] = "ManagedOne", ["value"] = "Default" }
        );
        Assert.False(IsSuccess(changedWhileActive.RootElement));
        Assert.Equal(1, harness.Runtime.ManagedProfileSelectionCalls);
    }

    [Fact]
    public async Task PartyInvite_RequiresLeaderAndOneExactVisibleTarget()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        using var noParty = await client.SendCommandAsync("invitePartyMember", new() { ["setting"] = "VisibleTarget" });
        Assert.False(IsSuccess(noParty.RootElement));
        Assert.Equal(0, harness.Runtime.PartyInviteCalls);

        harness.Runtime.PartyInParty = true;
        harness.Runtime.PartyIsLeader = true;
        harness.Runtime.PartyCanInvite = true;
        harness.Runtime.VisiblePlayers.Add("VisibleTarget");

        using var invite = await client.SendCommandAsync("invitePartyMember", new() { ["setting"] = "VisibleTarget" });
        Assert.True(IsSuccess(invite.RootElement));
        Assert.Equal(1, harness.Runtime.PartyInviteCalls);
        Assert.Equal("VisibleTarget", Assert.Single(harness.Runtime.InvitedPlayers));

        harness.Runtime.VisiblePlayers.Add("VisibleTarget");
        using var ambiguous = await client.SendCommandAsync(
            "invitePartyMember",
            new() { ["setting"] = "VisibleTarget" }
        );
        Assert.False(IsSuccess(ambiguous.RootElement));
        Assert.Equal(1, harness.Runtime.PartyInviteCalls);

        harness.Runtime.VisiblePlayers.RemoveAt(1);
        using var wrongCase = await client.SendCommandAsync(
            "invitePartyMember",
            new() { ["setting"] = "visibletarget" }
        );
        Assert.False(IsSuccess(wrongCase.RootElement));
        Assert.Equal(1, harness.Runtime.PartyInviteCalls);

        harness.Runtime.PartyMemberNames.Add("VisibleTarget");
        using var alreadyMember = await client.SendCommandAsync(
            "invitePartyMember",
            new() { ["setting"] = "VisibleTarget" }
        );
        Assert.False(IsSuccess(alreadyMember.RootElement));
        Assert.Equal(1, harness.Runtime.PartyInviteCalls);

        harness.Runtime.PartyMemberNames.Clear();
        harness.Runtime.BotRunning = true;
        using var botRunning = await client.SendCommandAsync(
            "invitePartyMember",
            new() { ["setting"] = "VisibleTarget" }
        );
        Assert.False(IsSuccess(botRunning.RootElement));
        Assert.Equal(1, harness.Runtime.PartyInviteCalls);

        harness.Runtime.BotRunning = false;
        harness.Runtime.PartyIsLeader = false;
        using var notLeader = await client.SendCommandAsync(
            "invitePartyMember",
            new() { ["setting"] = "VisibleTarget" }
        );
        Assert.False(IsSuccess(notLeader.RootElement));
        Assert.Equal(1, harness.Runtime.PartyInviteCalls);
    }

    [Fact]
    public async Task LeaveParty_RequiresLoadedCharacterStoppedBotAndCurrentParty()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var notInParty = await client.SendCommandAsync("leaveParty");
        Assert.False(IsSuccess(notInParty.RootElement));
        Assert.Equal(0, harness.Runtime.PartyLeaveCalls);

        harness.Runtime.PartyInParty = true;
        harness.Runtime.BotRunning = true;
        using var botRunning = await client.SendCommandAsync("leaveParty");
        Assert.False(IsSuccess(botRunning.RootElement));
        Assert.Equal(0, harness.Runtime.PartyLeaveCalls);

        harness.Runtime.BotRunning = false;
        harness.Runtime.CharacterLoaded = false;
        using var noCharacter = await client.SendCommandAsync("leaveParty");
        Assert.False(IsSuccess(noCharacter.RootElement));
        Assert.Equal(0, harness.Runtime.PartyLeaveCalls);

        harness.Runtime.CharacterLoaded = true;
        using var leave = await client.SendCommandAsync("leaveParty");
        Assert.True(IsSuccess(leave.RootElement));
        Assert.Equal(1, harness.Runtime.PartyLeaveCalls);
        Assert.False(harness.Runtime.PartyInParty);
    }

    [Fact]
    public async Task SessionCommands_AreFixedValidatedAndIdempotent()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var status = await client.SendCommandAsync("getSessionStatus");
        Assert.True(IsSuccess(status.RootElement));
        Assert.Equal("TestCharacter", status.RootElement.GetProperty("data").GetProperty("characters")[0].GetString());

        harness.Runtime.SessionFailure = true;
        using var failure = await client.SendCommandAsync("startClientless");
        Assert.False(IsSuccess(failure.RootElement));
        Assert.Contains("fake session failure", Error(failure.RootElement));
        harness.Runtime.SessionFailure = false;

        using var wrongState = await client.SendCommandAsync("disconnect");
        Assert.False(IsSuccess(wrongState.RootElement));
        Assert.Contains("No connected", Error(wrongState.RootElement), StringComparison.OrdinalIgnoreCase);

        using var start = await client.SendCommandAsync("startClient");
        using var startAgain = await client.SendCommandAsync("startClient");
        Assert.True(IsSuccess(start.RootElement));
        Assert.False(IsSuccess(startAgain.RootElement));
        Assert.Equal(1, harness.Runtime.ClientStartEffects);

        using var invalidCharacter = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "invalid-character",
                ["command"] = "selectCharacter",
                ["characterName"] = "not-currently-listed",
            }
        );
        Assert.False(IsSuccess(invalidCharacter.RootElement));
        Assert.Contains(
            "current character list",
            Error(invalidCharacter.RootElement),
            StringComparison.OrdinalIgnoreCase
        );

        using var selected = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "select-character",
                ["command"] = "selectCharacter",
                ["characterName"] = "TestCharacter",
            }
        );
        Assert.True(IsSuccess(selected.RootElement));
        Assert.Equal(1, harness.Runtime.SelectedCharacterCalls);

        using var malformed = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "bad-visibility",
                ["command"] = "showClient",
                ["path"] = "arbitrary",
            }
        );
        Assert.False(IsSuccess(malformed.RootElement));
        Assert.Contains("Unsupported command field", Error(malformed.RootElement));
    }

    [Fact]
    public async Task ProductionRuntime_UsesTypedSessionRequestsWithFakeGeneralController()
    {
        using var fakeGeneral = new FakeLocalSessionController();
        await using var harness = new BridgeHarness(new AppBridgeRuntime(uiContext: null));
        using var client = await harness.ConnectAsync();

        using var status = await client.SendCommandAsync("getSessionStatus");
        Assert.True(IsSuccess(status.RootElement));
        Assert.False(status.RootElement.GetProperty("data").GetProperty("clientRunning").GetBoolean());

        fakeGeneral.PublishCharacters();
        using var characters = await client.ReadUntilEventAsync("characters");
        Assert.Equal("TestCharacter", characters.RootElement.GetProperty("data").GetProperty("names")[0].GetString());

        using var start = await client.SendCommandAsync("startClient");
        using var repeatedStart = await client.SendCommandAsync("startClient");
        Assert.True(IsSuccess(start.RootElement));
        Assert.False(IsSuccess(repeatedStart.RootElement));
        Assert.Equal(1, fakeGeneral.ClientStarts);

        using var shown = await client.SendCommandAsync("showClient");
        Assert.True(IsSuccess(shown.RootElement));
        Assert.True(fakeGeneral.ClientVisible);

        using var wrongState = await client.SendCommandAsync("disconnect");
        Assert.False(IsSuccess(wrongState.RootElement));
        Assert.Contains("No connected", Error(wrongState.RootElement));

        fakeGeneral.FailNextCommand = LocalSessionCommand.StartClientless;
        using var failure = await client.SendCommandAsync("startClientless");
        Assert.False(IsSuccess(failure.RootElement));
        Assert.Contains("fake General failure", Error(failure.RootElement));
    }

    [Fact]
    public async Task ProductionRuntime_ReturnsClearErrorWhenGeneralIsUnavailable()
    {
        await using var harness = new BridgeHarness(new AppBridgeRuntime(uiContext: null));
        using var client = await harness.ConnectAsync();

        using var response = await client.SendCommandAsync("getSessionStatus");
        Assert.False(IsSuccess(response.RootElement));
        Assert.Contains("General session controller is unavailable", Error(response.RootElement));
    }

    [Fact]
    public async Task EmailPromptResponse_IsCorrelatedOneShotAndNeverEchoed()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        using var initialStatus = await client.ReadUntilEventAsync("status");
        using var prompt = InteractivePromptBroker.CreateEmailCodePrompt();

        using var promptEvent = await client.ReadUntilEventAsync("prompt");
        Assert.Equal(
            prompt.Descriptor.RequestId,
            promptEvent.RootElement.GetProperty("data").GetProperty("requestId").GetString()
        );
        var promptData = promptEvent.RootElement.GetProperty("data");
        Assert.False(promptData.TryGetProperty("email", out _));
        Assert.False(promptData.TryGetProperty("response", out _));

        using var wrongId = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "wrong-prompt",
                ["command"] = "submitPromptResponse",
                ["promptId"] = "not-the-active-request",
                ["response"] = "991234",
            }
        );
        Assert.False(IsSuccess(wrongId.RootElement));

        const string invalidCode = "123456789012345678901234567890123";
        using var invalid = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "invalid-prompt-response",
                ["command"] = "submitPromptResponse",
                ["promptId"] = prompt.Descriptor.RequestId,
                ["response"] = invalidCode,
            }
        );
        Assert.False(IsSuccess(invalid.RootElement));
        Assert.DoesNotContain(invalidCode, invalid.RootElement.GetRawText(), StringComparison.Ordinal);

        const string code = "secret-one-time-code";
        using var accepted = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "valid-prompt",
                ["command"] = "submitPromptResponse",
                ["promptId"] = prompt.Descriptor.RequestId,
                ["response"] = code,
            }
        );
        Assert.True(IsSuccess(accepted.RootElement));
        Assert.DoesNotContain(code, accepted.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(code, await prompt.TakeResponseAsync());

        using var repeated = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "repeated-prompt",
                ["command"] = "submitPromptResponse",
                ["promptId"] = prompt.Descriptor.RequestId,
                ["response"] = code,
            }
        );
        Assert.False(IsSuccess(repeated.RootElement));
        Assert.DoesNotContain(code, repeated.RootElement.GetRawText(), StringComparison.Ordinal);

        using var exhaustedPrompt = InteractivePromptBroker.CreateEmailCodePrompt();
        for (var attempt = 0; attempt < InteractivePromptBroker.MaximumInvalidAttempts; attempt++)
        {
            using var rejected = await client.SendRawAsync(
                new Dictionary<string, object>
                {
                    ["version"] = BridgeProtocol.Version,
                    ["type"] = "command",
                    ["requestId"] = $"invalid-attempt-{attempt}",
                    ["command"] = "submitPromptResponse",
                    ["promptId"] = exhaustedPrompt.Descriptor.RequestId,
                    ["response"] = invalidCode,
                }
            );
            Assert.False(IsSuccess(rejected.RootElement));
            Assert.DoesNotContain(invalidCode, rejected.RootElement.GetRawText(), StringComparison.Ordinal);
        }
        Assert.False(InteractivePromptBroker.IsPending(exhaustedPrompt.Descriptor.RequestId));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exhaustedPrompt.TakeResponseAsync());
    }

    [Fact]
    public async Task InvalidCommandsProtocolVersionsAndFields_AreRejected()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var unknown = await client.SendCommandAsync("notACommand");
        Assert.False(IsSuccess(unknown.RootElement));
        Assert.Contains("Unknown command", Error(unknown.RootElement));

        using var invalidVersion = await client.SendRawAsync(
            new
            {
                version = 999,
                type = "command",
                requestId = "unsupported-version",
                command = "getStatus",
            }
        );
        Assert.False(IsSuccess(invalidVersion.RootElement));
        Assert.Contains("protocol version", Error(invalidVersion.RootElement), StringComparison.OrdinalIgnoreCase);

        using var wrongType = await client.SendRawAsync(
            new
            {
                version = BridgeProtocol.Version,
                type = "event",
                requestId = "wrong-type",
                command = "getStatus",
            }
        );
        Assert.False(IsSuccess(wrongType.RootElement));
        Assert.Contains("Expected a command", Error(wrongType.RootElement));

        using var blankRequest = await client.SendRawAsync(
            new
            {
                version = BridgeProtocol.Version,
                type = "command",
                requestId = "",
                command = "getStatus",
            }
        );
        Assert.False(IsSuccess(blankRequest.RootElement));
        Assert.Contains("requestId is required", Error(blankRequest.RootElement));

        using var blankCommand = await client.SendRawAsync(
            new
            {
                version = BridgeProtocol.Version,
                type = "command",
                requestId = "blank-command",
                command = "",
            }
        );
        Assert.False(IsSuccess(blankCommand.RootElement));
        Assert.Contains("command is required", Error(blankCommand.RootElement));

        using var unexpectedField = await client.SendRawAsync(
            new
            {
                version = BridgeProtocol.Version,
                type = "command",
                requestId = "unexpected-field",
                command = "hideWindow",
                file = "arbitrary-path",
            }
        );
        Assert.False(IsSuccess(unexpectedField.RootElement));
        Assert.Contains("Unsupported command field", Error(unexpectedField.RootElement));

        await client.SendInvalidJsonAsync("not-json");
        using var invalidJson = await client.ReadUntilTypeAsync("error");
        Assert.Contains("valid JSON", Error(invalidJson.RootElement), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WrongToken_IsRejectedGenerically_AndDoesNotEchoCredential()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectWithoutAuthenticationAsync();
        const string wrongToken = "never-log-this-test-token";
        await client.SendAuthenticationAsync(wrongToken);

        using var result = await client.ReadMessageAsync();
        Assert.Equal("authenticated", result.RootElement.GetProperty("type").GetString());
        Assert.False(IsSuccess(result.RootElement));
        Assert.Equal("Authentication failed.", Error(result.RootElement));
        Assert.DoesNotContain(wrongToken, result.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OversizedFrame_IsRejectedByTheRealPipeReader()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        var oversized = Encoding.UTF8.GetBytes(
            "{\"padding\":\"" + new string('x', BridgeProtocol.MaximumMessageBytes) + "\"}\n"
        );
        await client.Pipe.WriteAsync(oversized);
        await client.Pipe.FlushAsync();

        using var response = await client.ReadUntilTypeAsync("error");
        Assert.Contains("limit", Error(response.RootElement), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EventsCarryChangedStatusStatsAndBoundedLog_AndReconnectWorks()
    {
        await using var harness = new BridgeHarness();
        var client = await harness.ConnectAsync();
        await client.ReadUntilEventAsync("status");
        await client.ReadUntilEventAsync("characterStats");

        harness.Runtime.Status = new
        {
            processId = 12,
            characterLoaded = true,
            characterName = "Changed",
            botRunning = true,
            botPaused = false,
            botbaseName = "ChangedBase",
        };
        harness.Runtime.Stats = new
        {
            characterLoaded = true,
            characterName = "Changed",
            health = 42,
            maxHealth = 100,
            mana = 9,
            maxMana = 20,
        };
        EventManager.FireEvent("OnStartBot");
        EventManager.FireEvent("OnUpdateHP");
        EventManager.FireEvent("OnAddLog", new string('L', 8193), LogLevel.Notify);

        using var status = await client.ReadUntilEventAsync("status");
        using var stats = await client.ReadUntilEventAsync("characterStats");
        using var log = await client.ReadUntilEventAsync("log");
        Assert.Equal("Changed", status.RootElement.GetProperty("data").GetProperty("characterName").GetString());
        Assert.Equal(42, stats.RootElement.GetProperty("data").GetProperty("health").GetInt32());
        var boundedLog = log.RootElement.GetProperty("data").GetProperty("message").GetString();
        Assert.StartsWith(new string('L', 8192), boundedLog);
        Assert.EndsWith(" [truncated]", boundedLog);

        client.Dispose();
        await Task.Delay(100);
        await using var reconnected = await harness.ConnectAsync();
        await reconnected.ReadUntilEventAsync("status");
        using var response = await reconnected.SendCommandAsync("getStatus");
        Assert.True(IsSuccess(response.RootElement));
    }

    private static bool IsSuccess(JsonElement root) =>
        root.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True;

    private static string Error(JsonElement root) =>
        root.TryGetProperty("error", out var error) ? error.GetString() ?? string.Empty : string.Empty;

    private static string EventName(JsonDocument document) =>
        document.RootElement.TryGetProperty("event", out var name) ? name.GetString() : null;

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan elapsed) => _utcNow += elapsed;
    }

    private sealed class BridgeHarness : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(),
            "RSBotBridgeTests_" + Guid.NewGuid().ToString("N")
        );
        private readonly BridgeServer _server;
        public FakeBridgeRuntime Runtime { get; } = new();
        public BridgeManifest Manifest { get; }

        public BridgeHarness()
            : this(runtime: null) { }

        public BridgeHarness(IBridgeRuntime runtime)
        {
            _server = new BridgeServer(
                runtime ?? Runtime,
                new EventManagerBridgeEventSource(),
                new BridgeManifestStore(_directory)
            );
            _server.Start();
            var path = Directory.GetFiles(_directory, "bridge-*.json").Single();
            Manifest = JsonSerializer.Deserialize<BridgeManifest>(
                File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
            );
        }

        public async Task<PipeTestClient> ConnectAsync()
        {
            var client = await ConnectWithoutAuthenticationAsync();
            await client.SendAuthenticationAsync(Manifest.Token);
            using var response = await client.ReadMessageAsync();
            Assert.Equal("authenticated", response.RootElement.GetProperty("type").GetString());
            Assert.True(IsSuccess(response.RootElement));
            return client;
        }

        public async Task<PipeTestClient> ConnectWithoutAuthenticationAsync()
        {
            var pipe = new NamedPipeClientStream(".", Manifest.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await pipe.ConnectAsync(timeout.Token);
            return new PipeTestClient(pipe);
        }

        public async ValueTask DisposeAsync()
        {
            _server.Dispose();
            await Task.Delay(100);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class FakeLocalSessionController : IDisposable
    {
        private readonly Action<LocalSessionControlRequest> _handler;
        private bool _clientRunning;
        private bool _clientless;
        private bool _gatewayConnected;
        private bool _agentConnected;
        private string[] _characters = { "TestCharacter" };

        public int ClientStarts { get; private set; }
        public bool ClientVisible { get; private set; }
        public LocalSessionCommand? FailNextCommand { get; set; }

        public FakeLocalSessionController()
        {
            _handler = Handle;
            EventManager.SubscribeEvent(LocalSessionControl.RequestEventName, _handler);
        }

        private void Handle(LocalSessionControlRequest request)
        {
            if (FailNextCommand == request.Command)
            {
                FailNextCommand = null;
                request.Complete(LocalSessionCommandResult.Rejected("fake General failure"));
                return;
            }

            switch (request.Command)
            {
                case LocalSessionCommand.GetStatus:
                    request.Complete(LocalSessionCommandResult.Completed(status: CaptureStatus()));
                    break;
                case LocalSessionCommand.StartClient:
                    if (_clientRunning || _clientless || _gatewayConnected || _agentConnected)
                    {
                        request.Complete(LocalSessionCommandResult.Rejected("A client or session is already active."));
                        break;
                    }
                    _clientRunning = true;
                    ClientStarts++;
                    request.Complete(LocalSessionCommandResult.Completed("Client startup accepted."));
                    break;
                case LocalSessionCommand.SetClientVisible:
                    if (!_clientRunning)
                    {
                        request.Complete(LocalSessionCommandResult.Rejected("The game client is not running."));
                        break;
                    }
                    ClientVisible = request.ClientVisible;
                    request.Complete(
                        LocalSessionCommandResult.Completed(request.ClientVisible ? "Client shown." : "Client hidden.")
                    );
                    break;
                case LocalSessionCommand.SelectCharacter:
                    if (
                        !_gatewayConnected
                        || _agentConnected
                        || !_characters.Contains(request.CharacterName, StringComparer.Ordinal)
                    )
                    {
                        request.Complete(LocalSessionCommandResult.Rejected("Character selection is not available."));
                        break;
                    }
                    request.Complete(LocalSessionCommandResult.Completed("Character selection sent."));
                    break;
                case LocalSessionCommand.Disconnect:
                    if (!_gatewayConnected && !_agentConnected)
                    {
                        request.Complete(LocalSessionCommandResult.Rejected("No connected game session is available."));
                        break;
                    }
                    _gatewayConnected = false;
                    _agentConnected = false;
                    request.Complete(LocalSessionCommandResult.Completed("Disconnect requested."));
                    break;
                case LocalSessionCommand.StartClientless:
                    _clientless = true;
                    request.Complete(LocalSessionCommandResult.Completed("Clientless startup accepted."));
                    break;
                default:
                    request.Complete(LocalSessionCommandResult.Rejected("Unsupported fake General command."));
                    break;
            }
        }

        public void PublishCharacters() => EventManager.FireEvent("OnBridgeCharacterList", (object)_characters);

        private LocalSessionSnapshot CaptureStatus() =>
            new()
            {
                ClientRunning = _clientRunning,
                ClientProcessId = _clientRunning ? 123 : 0,
                Clientless = _clientless,
                GatewayConnected = _gatewayConnected,
                AgentConnected = _agentConnected,
                Characters = _characters,
            };

        public void Dispose() => EventManager.UnsubscribeEvent(LocalSessionControl.RequestEventName, _handler);
    }

    private sealed class PipeTestClient : IDisposable, IAsyncDisposable
    {
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;
        public NamedPipeClientStream Pipe { get; }

        public PipeTestClient(NamedPipeClientStream pipe)
        {
            Pipe = pipe;
            _reader = new StreamReader(pipe, new UTF8Encoding(false, true), false, 4096, leaveOpen: true);
            _writer = new StreamWriter(pipe, new UTF8Encoding(false, true), 4096, leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };
        }

        public Task SendAuthenticationAsync(string token) =>
            SendRawLineAsync(
                JsonSerializer.Serialize(
                    new
                    {
                        version = BridgeProtocol.Version,
                        type = "authenticate",
                        token,
                    }
                )
            );

        public Task<JsonDocument> SendCommandAsync(string command) =>
            SendCommandAsync(command, new Dictionary<string, object>());

        public Task<JsonDocument> SendCommandAsync(string command, Dictionary<string, object> fields)
        {
            var request = new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = Guid.NewGuid().ToString("N"),
                ["command"] = command,
            };
            foreach (var field in fields)
                request[field.Key] = field.Value;
            return SendRawAsync(request);
        }

        public async Task<JsonDocument> SendRawAsync(object request)
        {
            var json = JsonSerializer.Serialize(request);
            using var expected = JsonDocument.Parse(json);
            var requestId = expected.RootElement.TryGetProperty("requestId", out var id) ? id.GetString() : null;
            if (string.IsNullOrWhiteSpace(requestId))
                requestId = null;
            await SendRawLineAsync(json);
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                var message = await ReadMessageAsync();
                var root = message.RootElement;
                if (
                    root.TryGetProperty("type", out var type)
                    && type.GetString() == "response"
                    && (
                        requestId == null
                        || (root.TryGetProperty("requestId", out var responseId) && responseId.GetString() == requestId)
                    )
                )
                    return message;
                message.Dispose();
            }
            throw new TimeoutException("Timed out waiting for the bridge command response.");
        }

        public Task SendInvalidJsonAsync(string line) => SendRawLineAsync(line);

        public async Task<JsonDocument> ReadUntilTypeAsync(string expectedType)
        {
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                var message = await ReadMessageAsync();
                if (message.RootElement.TryGetProperty("type", out var type) && type.GetString() == expectedType)
                    return message;
                message.Dispose();
            }
            throw new TimeoutException($"Timed out waiting for '{expectedType}' message.");
        }

        public async Task<JsonDocument> ReadUntilEventAsync(string eventName)
        {
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                var message = await ReadMessageAsync();
                if (EventName(message) == eventName)
                    return message;
                message.Dispose();
            }
            throw new TimeoutException($"Timed out waiting for '{eventName}' bridge event.");
        }

        public async Task<JsonDocument> ReadMessageAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var line = await _reader.ReadLineAsync(timeout.Token);
            if (line == null)
                throw new EndOfStreamException("Bridge closed the named pipe before replying.");
            return JsonDocument.Parse(line);
        }

        private async Task SendRawLineAsync(string line)
        {
            await _writer.WriteLineAsync(line);
            await _writer.FlushAsync();
        }

        public void Dispose()
        {
            _writer.Dispose();
            _reader.Dispose();
            Pipe.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeBridgeRuntime : IBridgeRuntime
    {
        private DateTimeOffset _confirmationNow = DateTimeOffset.UtcNow;
        private readonly BridgeDestructiveConfirmationFlow _destructiveConfirmationFlow;
        private bool _questActive = true;
        public string QuestStateFingerprint { get; set; } = "quest-state-initial";
        public bool ChangeQuestStateAfterNextFingerprintRead { get; set; }
        public int QuestAbandonCalls { get; private set; }
        public int ProfileDeleteCalls { get; private set; }
        public int PartyKickCalls { get; private set; }
        public bool ChangePartyStateAfterNextFingerprintRead { get; set; }
        public int StatPointSpendCalls { get; private set; }
        public int StatPointsRemaining { get; set; } = 3;
        public int StrengthValue { get; set; } = 10;
        public int IntelligenceValue { get; set; } = 10;
        public bool ChangeStatStateAfterNextFingerprintRead { get; set; }
        public int ItemDropCalls { get; private set; }
        public Dictionary<byte, FakeDropItem> DropItems { get; } = new();
        public bool ChangeDropStateAfterNextFingerprintRead { get; set; }
        public int ItemUseCalls { get; private set; }
        public bool ChangeUseStateAfterNextFingerprintRead { get; set; }
        public int ItemSellCalls { get; private set; }
        public bool SelectedNpcAvailable { get; set; } = true;
        public string SellTargetState { get; set; } = "npc:9001";
        public bool ChangeSellStateAfterNextFingerprintRead { get; set; }

        public sealed class FakeDropItem
        {
            public uint ItemId { get; set; }
            public string CodeName { get; set; }
            public int Tid { get; set; }
            public ushort Amount { get; set; }
            public bool CanUse { get; set; }
            public byte OptLevel { get; set; }
            public bool CanDrop { get; set; }
        }

        public FakeBridgeRuntime()
        {
            _destructiveConfirmationFlow = new BridgeDestructiveConfirmationFlow(
                new BridgeConfirmationStore(() => _confirmationNow)
            );
        }

        public void AdvanceConfirmationClock(TimeSpan amount) => _confirmationNow += amount;

        private string ReadQuestFingerprint()
        {
            if (!_questActive)
                return null;
            var current = QuestStateFingerprint;
            if (ChangeQuestStateAfterNextFingerprintRead)
            {
                ChangeQuestStateAfterNextFingerprintRead = false;
                QuestStateFingerprint += "-changed";
            }
            return current;
        }

        private string ReadItemUseFingerprint(byte slot)
        {
            if (
                !CharacterLoaded
                || BotRunning
                || !AgentConnected
                || !DropItems.TryGetValue(slot, out var item)
                || !item.CanUse
                || item.Amount == 0
            )
                return null;
            var current = $"Self|{slot}|{item.ItemId}|{item.CodeName}|{item.Tid}|{item.Amount}|{item.OptLevel}";
            if (ChangeUseStateAfterNextFingerprintRead)
            {
                ChangeUseStateAfterNextFingerprintRead = false;
                item.OptLevel++;
            }
            return current;
        }

        private string ReadItemSellFingerprint(byte slot)
        {
            if (
                !CharacterLoaded
                || BotRunning
                || !AgentConnected
                || !SelectedNpcAvailable
                || !DropItems.TryGetValue(slot, out var item)
                || item.Amount == 0
            )
                return null;
            var current =
                $"Self|{slot}|{item.ItemId}|{item.CodeName}|{item.Tid}|{item.Amount}|{item.OptLevel}|{SellTargetState}";
            if (ChangeSellStateAfterNextFingerprintRead)
            {
                ChangeSellStateAfterNextFingerprintRead = false;
                SellTargetState += "-changed";
            }
            return current;
        }

        private string ReadItemDropFingerprint(byte slot)
        {
            if (
                !CharacterLoaded
                || BotRunning
                || !AgentConnected
                || !DropItems.TryGetValue(slot, out var item)
                || !item.CanDrop
                || item.Amount == 0
            )
                return null;
            var current = $"Self|{slot}|{item.ItemId}|{item.CodeName}|{item.Amount}|{item.OptLevel}";
            if (ChangeDropStateAfterNextFingerprintRead)
            {
                ChangeDropStateAfterNextFingerprintRead = false;
                item.OptLevel++;
            }
            return current;
        }

        private string ReadStatPointFingerprint(string stat)
        {
            if (!CharacterLoaded || BotRunning || !AgentConnected || StatPointsRemaining <= 0)
                return null;
            var current = $"Self|Level30|{StatPointsRemaining}|{StrengthValue}|{IntelligenceValue}|{stat}";
            if (ChangeStatStateAfterNextFingerprintRead)
            {
                ChangeStatStateAfterNextFingerprintRead = false;
                StatPointsRemaining--;
            }
            return current;
        }

        private string ReadPartyKickFingerprint(string memberName)
        {
            if (
                !CharacterLoaded
                || BotRunning
                || !PartyInParty
                || !PartyIsLeader
                || PartyMemberNames.Count(name => string.Equals(name, memberName, StringComparison.Ordinal)) != 1
            )
                return null;
            var current = $"Self|{string.Join("|", PartyMemberNames.OrderBy(name => name, StringComparer.Ordinal))}";
            if (ChangePartyStateAfterNextFingerprintRead)
            {
                ChangePartyStateAfterNextFingerprintRead = false;
                PartyMemberNames.Add("UnexpectedMember");
            }
            return current;
        }

        private string ReadProfileDeleteFingerprint(string profileName)
        {
            var target = Profiles.FirstOrDefault(profile =>
                string.Equals(profile, profileName, StringComparison.OrdinalIgnoreCase)
            );
            if (
                target == null
                || string.Equals(target, "Default", StringComparison.OrdinalIgnoreCase)
                || string.Equals(target, SelectedProfile, StringComparison.OrdinalIgnoreCase)
            )
                return null;
            return $"{SelectedProfile}|{string.Join("|", Profiles.OrderBy(profile => profile, StringComparer.OrdinalIgnoreCase))}";
        }

        public bool AgentConnected { get; set; } = true;
        public bool BotInitialized { get; set; } = true;
        public bool CharacterLoaded { get; set; } = true;
        public bool PartyInParty { get; set; }
        public bool PartyIsLeader { get; set; }
        public bool PartyCanInvite { get; set; }
        public List<string> VisiblePlayers { get; } = new();
        public List<string> PartyMemberNames { get; } = new();
        public List<string> InvitedPlayers { get; } = new();
        public int PartyInviteCalls { get; private set; }
        public int PartyJoinCalls { get; private set; }
        public List<byte> RequestedPartyPages { get; } = new();
        private readonly HashSet<string> _partySelections = new(StringComparer.Ordinal);
        public int PartyLeaveCalls { get; private set; }
        public bool BotRunning { get; set; }
        public bool BotPaused { get; set; }
        public List<string> Profiles { get; } = new() { "Default", "TestProfile" };
        public string SelectedProfile { get; set; } = "Default";
        public bool ShowProfileDialog { get; set; } = true;
        public List<string> Botbases { get; } = new() { "RSBot.Test", "RSBot.Other" };
        public string SelectedBotbase { get; set; } = "RSBot.Test";
        public int BotbaseSelectionCalls { get; private set; }
        public Exception ConfigurationFailure { get; set; }
        public Dictionary<string, string> GeneralSettings { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> PlayerSettings { get; } = new(StringComparer.Ordinal);
        public string LastShoppingListSetting { get; private set; }
        public string LastShoppingListValue { get; private set; }
        public int CharacterMovementCalls { get; private set; }
        public int DirectSkillCastCalls { get; private set; }
        public int ChatSendCalls { get; private set; }
        public string LastChatType { get; private set; }
        public string LastChatRecipient { get; private set; }
        public string LastChatMessage { get; private set; }
        public string LastTradeTraceTarget { get; private set; }
        public int GlobalChatCalls { get; private set; }
        public bool GlobalChatItemAvailable { get; set; } = true;
        public string GlobalChatItemFingerprint { get; set; } = "global-chat-item:slot-5";
        public bool ChangeGlobalChatStateAfterNextFingerprintRead { get; set; }
        private readonly HashSet<uint> _knownAttackSkillIds = new() { 1001, 1002 };
        private readonly HashSet<uint> _knownBuffSkillIds = new() { 2001 };
        public int PauseCalls { get; private set; }
        public int ResumeCalls { get; private set; }
        public bool UiAvailable { get; set; } = true;
        public bool WindowVisible { get; set; } = true;
        public Exception UiFailure { get; set; }
        public int WindowShowTransitions { get; private set; }
        public int WindowHideTransitions { get; private set; }
        public int ShutdownRequests { get; private set; }
        private bool _shutdownAwaitingResponse;
        private bool _shutdownWasRequested;
        public Exception StartFailure { get; set; }
        public Exception StopFailure { get; set; }
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }
        public FakeUi Ui { get; } = new();
        public bool SessionAvailable { get; set; }
        public bool SessionFailure { get; set; }
        public int SelectedCharacterCalls { get; private set; }
        public int ClientStartEffects { get; private set; }
        public Dictionary<string, int> SessionCommandCalls { get; } = new(StringComparer.Ordinal);
        private object _sessionStatus = new { generalAvailable = true, characters = new[] { "TestCharacter" } };
        public object Status { get; set; } = new
        {
            processId = 12,
            characterLoaded = true,
            characterName = "TestCharacter",
            botRunning = false,
            botPaused = false,
            botbaseName = "RSBot.Test",
        };
        public object Stats { get; set; } = new
        {
            characterLoaded = true,
            characterName = "TestCharacter",
            health = 100,
            maxHealth = 100,
            mana = 50,
            maxMana = 50,
        };

        public object InventorySnapshot { get; set; } = new { characterLoaded = true, items = Array.Empty<object>() };
        public object SearchSnapshot { get; set; } = new
        {
            statusKnown = true,
            items = Array.Empty<object>(),
            hasMore = false,
        };
        public string LastItemSearchQuery { get; private set; }
        public string LastItemSearchCategory { get; private set; }
        public int LastItemSearchDegreeFrom { get; private set; }
        public int LastItemSearchDegreeTo { get; private set; }
        public string LastItemSearchGender { get; private set; }
        public bool LastItemSearchRareOnly { get; private set; }
        public object PickupSnapshot { get; set; } = new { statusKnown = false, filters = Array.Empty<object>() };
        public object ShoppingSnapshot { get; set; } = new
        {
            statusKnown = false,
            sellFilters = Array.Empty<string>(),
            storeFilters = Array.Empty<string>(),
        };
        public object PartySnapshot { get; set; } = new { inParty = false, members = Array.Empty<object>() };
        public object QuestSnapshot { get; set; } = new { statusKnown = false, activeQuests = Array.Empty<object>() };
        public object MapSnapshot { get; set; } = new { characterLoaded = false, statusKnown = false };
        public object LureSnapshot { get; set; } = new { statusKnown = false };
        public object TradeSnapshot { get; set; } = new { statusKnown = false };
        public object AlchemySnapshot { get; set; } = new { statusKnown = false, configurationAvailable = false };
        public object StatisticsSnapshot { get; set; } = new { statusKnown = false };
        public object MultiCharacterSnapshot { get; set; } = new { statusKnown = false };
        public object ServerInformationSnapshot { get; set; } = new { statusKnown = false };
        public object CommandCenterSnapshot { get; set; } = new { enabled = false };
        public int CommandCenterActionCalls { get; private set; }
        public string LastCommandCenterAction { get; private set; }
        public string LastCommandCenterActionValue { get; private set; }
        public int TargetSelectionCalls { get; private set; }
        public string LastSelectedTargetName { get; private set; }
        public int CharacterMoveCalls { get; private set; }
        public string LastMoveX { get; private set; }
        public string LastMoveY { get; private set; }
        public int SkillCastCalls { get; private set; }
        public string LastCastSkillId { get; private set; }
        public string LastCastTargetId { get; private set; }
        public int AttackSkillCastCalls { get; private set; }
        public string LastAttackSkillId { get; private set; }
        public string LastAttackTargetName { get; private set; }
        public int MultiCharacterActionCalls { get; private set; }
        public string ManagedCharacterBotbase { get; set; } = "RSBot.Training";
        public string LastMultiCharacterAction { get; private set; }
        public string LastManagedCharacter { get; private set; }
        public int ManagedProfileSelectionCalls { get; private set; }
        public bool ManagedCharacterActive { get; set; }
        public int LureCenterSetCalls { get; private set; }
        public Dictionary<string, string> ManagedCharacterProfiles { get; } =
            new(StringComparer.Ordinal) { ["ManagedOne"] = "Default" };
        public HashSet<string> ManagedProfileNames { get; } = new(StringComparer.Ordinal) { "Default", "Alternate" };
        public object PythonPluginSnapshot { get; set; } = new { statusKnown = false };

        public object CaptureStatus() => Status;

        public object CaptureCharacterStats() => Stats;

        public object CaptureInventory() => InventorySnapshot;

        public object SearchItems(
            string query,
            string category,
            int degreeFrom,
            int degreeTo,
            string gender,
            bool rareOnly
        )
        {
            LastItemSearchQuery = query;
            LastItemSearchCategory = category;
            LastItemSearchDegreeFrom = degreeFrom;
            LastItemSearchDegreeTo = degreeTo;
            LastItemSearchGender = gender;
            LastItemSearchRareOnly = rareOnly;
            return SearchSnapshot;
        }

        public object CapturePickupSettings() => PickupSnapshot;

        public object CaptureShoppingSettings() => ShoppingSnapshot;

        public object CapturePartyStatus() => PartySnapshot;

        public object CaptureQuestStatus() => QuestSnapshot;

        public object CaptureMapStatus() => MapSnapshot;

        public object CaptureLureSettings() => LureSnapshot;

        public object CaptureTradeSettings() => TradeSnapshot;

        public object CaptureAlchemySettings() => AlchemySnapshot;

        public object CaptureStatistics() => StatisticsSnapshot;

        public object CaptureMultiCharacterStatus() => MultiCharacterSnapshot;

        public object CaptureServerInformation() => ServerInformationSnapshot;

        public object CaptureCommandCenterStatus() => CommandCenterSnapshot;

        public object CapturePythonPluginStatus() => PythonPluginSnapshot;

        public object CaptureProfileStatus() =>
            new
            {
                profiles = Profiles,
                selectedProfile = SelectedProfile,
                showProfileDialog = ShowProfileDialog,
            };

        public object CaptureBotbaseStatus() =>
            new
            {
                statusKnown = true,
                selectedBotbase = SelectedBotbase,
                canSelect = !BotRunning,
                botbases = Botbases,
            };

        public object CaptureGeneralSettings() =>
            new
            {
                general = new
                {
                    autoTheme = true,
                    autoUpdate = true,
                    showExitDialog = true,
                    language = GeneralSettings.GetValueOrDefault("general.language", "en_US"),
                },
                application = new
                {
                    themeMode = GeneralSettings.GetValueOrDefault("application.themeMode", "auto"),
                    showSidebar = GeneralSettings.GetValueOrDefault("application.showSidebar", "true"),
                    showPythonPlugins = GeneralSettings.GetValueOrDefault("application.showPythonPlugins", "true"),
                    overlayEnabled = GeneralSettings.GetValueOrDefault("application.overlayEnabled", "false"),
                },
                bot = new { botbaseName = "RSBot.Test" },
            };

        public object CaptureTrainingSettings() =>
            CharacterLoaded
                ? new { statusKnown = true, training = (object)new { attackWeakerFirst = false } }
                : new { statusKnown = false, training = (object)null };

        public object CaptureSkillSettings() =>
            CharacterLoaded
                ? new { statusKnown = true, skills = (object)new { useSkillsInOrder = false } }
                : new { statusKnown = false, skills = (object)null };

        public object CaptureProtectionSettings() =>
            CharacterLoaded
                ? new { statusKnown = true, protection = (object)new { useHpPotions = true } }
                : new { statusKnown = false, protection = (object)null };

        public object CaptureSessionStatus() => _sessionStatus;

        public void UpdateSessionStatus(LocalSessionSnapshot status) => _sessionStatus = status;

        public InteractivePromptDescriptor[] CapturePendingPrompts() => InteractivePromptBroker.GetPendingPrompts();

        public Task<BridgeCommandResult> ExecuteSessionCommandAsync(
            string command,
            string characterName,
            CancellationToken token
        )
        {
            SessionCommandCalls.TryGetValue(command, out var calls);
            SessionCommandCalls[command] = calls + 1;
            if (command == "getSessionStatus")
                return Task.FromResult(new BridgeCommandResult(true, data: _sessionStatus));
            if (SessionFailure)
                return Task.FromResult(new BridgeCommandResult(false, error: "fake session failure"));
            if (command == "disconnect" && !SessionAvailable)
                return Task.FromResult(
                    new BridgeCommandResult(false, error: "No connected game session is available.")
                );
            if (command == "startClient" && SessionAvailable)
                return Task.FromResult(
                    new BridgeCommandResult(false, error: "A client or game session is already active.")
                );
            if (command == "startClient")
                ClientStartEffects++;
            if (command == "selectCharacter")
            {
                if (characterName != "TestCharacter")
                    return Task.FromResult(
                        new BridgeCommandResult(false, error: "Character is not in the current character list.")
                    );
                SelectedCharacterCalls++;
            }
            SessionAvailable = true;
            return Task.FromResult(new BridgeCommandResult(true, data: new { accepted = true }));
        }

        public BridgeCommandResult SubmitPromptResponse(string requestId, string response) =>
            InteractivePromptBroker.TryRespond(requestId, response, out var error)
                ? new BridgeCommandResult(true)
                : new BridgeCommandResult(false, error: error);

        public Task<BridgeCommandResult> ExecuteUiCommandAsync(string command, CancellationToken token)
        {
            if (!UiAvailable)
                return Task.FromResult(new BridgeCommandResult(false, error: "Windows UI is unavailable."));
            if (UiFailure != null)
                return Task.FromResult(
                    new BridgeCommandResult(false, error: $"UI command failed: {UiFailure.Message}")
                );

            switch (command)
            {
                case "leaveParty":
                    if (!CharacterLoaded || BotRunning || !PartyInParty)
                        return Task.FromResult(
                            new BridgeCommandResult(
                                false,
                                error: "A loaded character, stopped bot, and active party are required."
                            )
                        );
                    PartyLeaveCalls++;
                    PartyInParty = false;
                    break;
                case "showWindow":
                    if (!WindowVisible)
                    {
                        WindowVisible = true;
                        WindowShowTransitions++;
                    }
                    break;
                case "hideWindow":
                    if (WindowVisible)
                    {
                        WindowVisible = false;
                        WindowHideTransitions++;
                    }
                    break;
                case "shutdown":
                    if (!_shutdownWasRequested)
                        _shutdownAwaitingResponse = true;
                    break;
                default:
                    return Task.FromResult(new BridgeCommandResult(false, error: "Unsupported UI command."));
            }

            return Task.FromResult(new BridgeCommandResult(true));
        }

        public void OnCommandResponseSent(string command, bool sent, CancellationToken token)
        {
            if (!string.Equals(command, "shutdown", StringComparison.Ordinal) || !_shutdownAwaitingResponse)
                return;

            _shutdownAwaitingResponse = false;
            if (sent)
            {
                _shutdownWasRequested = true;
                ShutdownRequests++;
            }
        }

        private static bool IsBooleanGeneralSetting(string settingName) =>
            settingName
                is "general.autoTheme"
                    or "general.autoUpdate"
                    or "general.showExitDialog"
                    or "application.showSidebar"
                    or "application.showPythonPlugins"
                    or "application.overlayEnabled"
                    or "bot.enableLog"
                    or "bot.enableAutomatedLogin"
                    or "bot.startBot"
                    or "bot.useReturnScroll"
                    or "bot.stayConnected"
                    or "bot.trayWhenMinimize"
                    or "bot.enableLoginDelay"
                    or "bot.enableWaitAfterDisconnect"
                    or "bot.hideOnStartClient"
                    or "bot.characterAutoSelect"
                    or "bot.characterAutoSelectFirst"
                    or "bot.characterAutoSelectHigher"
                    or "bot.autoHidePendingWindow"
                    or "bot.enableQueueLogs"
                    or "bot.enableQueueNotification";

        public Task<BridgeCommandResult> ExecuteConfigurationCommandAsync(
            string command,
            string profileName,
            string botbaseName,
            string settingName,
            string settingValue,
            CancellationToken token
        )
        {
            if (ConfigurationFailure != null)
                return Task.FromResult(new BridgeCommandResult(false, error: "Configuration operation failed."));

            switch (command)
            {
                case "selectTarget":
                    TargetSelectionCalls++;
                    LastSelectedTargetName = settingName;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { selected = true }));
                case "moveCharacter":
                    CharacterMoveCalls++;
                    LastMoveX = settingName;
                    LastMoveY = settingValue;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { moved = true }));
                case "multiCharacterAction":
                    if (
                        settingName == "start"
                        && BridgeDeferredExecutionPolicy.IsDeferredBotbase(ManagedCharacterBotbase)
                    )
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Starting this deferred botbase is unavailable.")
                        );
                    MultiCharacterActionCalls++;
                    LastMultiCharacterAction = settingName;
                    LastManagedCharacter = settingValue;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { action = settingName }));
                case "selectMultiCharacterProfile":
                    if (
                        ManagedCharacterActive
                        || !ManagedCharacterProfiles.ContainsKey(settingName)
                        || !ManagedProfileNames.Contains(settingValue)
                    )
                        return Task.FromResult(new BridgeCommandResult(false, error: "Profile selection is invalid."));
                    ManagedCharacterProfiles[settingName] = settingValue;
                    ManagedProfileSelectionCalls++;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { selected = true }));
                case "castAttackSkill":
                    AttackSkillCastCalls++;
                    LastAttackSkillId = settingName;
                    LastAttackTargetName = settingValue;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { cast = true }));
                case "castSkill":
                    SkillCastCalls++;
                    LastCastSkillId = settingName;
                    LastCastTargetId = settingValue;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { cast = true }));
                case "commandCenterAction":
                    CommandCenterActionCalls++;
                    LastCommandCenterAction = settingName;
                    LastCommandCenterActionValue = settingValue;
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { action = settingName, value = settingValue })
                    );
                case "getPartyMatchingPage":
                    if (!byte.TryParse(settingName, out var page))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Party page is invalid."));
                    RequestedPartyPages.Add(page);
                    const string selectionId = "0123456789ABCDEF0123456789ABCDEF";
                    _partySelections.Add(selectionId);
                    return Task.FromResult(
                        new BridgeCommandResult(
                            true,
                            data: new
                            {
                                page,
                                pageCount = 1,
                                selectionLifetimeSeconds = 30,
                                parties = new[]
                                {
                                    new
                                    {
                                        partyId = 21U,
                                        leader = "Leader",
                                        title = "Test party",
                                        selectionId,
                                    },
                                },
                            }
                        )
                    );
                case "joinMatchingParty":
                    if (!_partySelections.Remove(settingName))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Selection is invalid or used."));
                    PartyJoinCalls++;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { joined = true }));
                case "invitePartyMember":
                    if (!CharacterLoaded || BotRunning || !PartyInParty || !PartyIsLeader || !PartyCanInvite)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Party invitation preconditions failed.")
                        );
                    var exactMatches = VisiblePlayers
                        .Where(name => string.Equals(name, settingName, StringComparison.Ordinal))
                        .Take(2)
                        .ToArray();
                    if (PartyMemberNames.Contains(settingName, StringComparer.Ordinal))
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Target player is already in the party.")
                        );
                    if (exactMatches.Length != 1)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Target player is not uniquely visible.")
                        );
                    PartyInviteCalls++;
                    InvitedPlayers.Add(settingName);
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { accepted = true, targetName = settingName })
                    );
                case "prepareItemUse":
                    if (
                        !byte.TryParse(settingName, out var useSlot)
                        || !DropItems.TryGetValue(useSlot, out var useItem)
                        || !useItem.CanUse
                    )
                        return Task.FromResult(new BridgeCommandResult(false, error: "Item cannot be used."));
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Prepare(
                            "itemUse",
                            useSlot.ToString(CultureInfo.InvariantCulture),
                            1,
                            () => ReadItemUseFingerprint(useSlot)
                        )
                    );
                case "useItem":
                    if (!byte.TryParse(settingName, out var executeUseSlot))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Inventory slot is invalid."));
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Execute(
                            settingValue,
                            "itemUse",
                            executeUseSlot.ToString(CultureInfo.InvariantCulture),
                            1,
                            () => ReadItemUseFingerprint(executeUseSlot),
                            () =>
                            {
                                if (
                                    !DropItems.TryGetValue(executeUseSlot, out var item)
                                    || !item.CanUse
                                    || item.Amount == 0
                                )
                                    throw new InvalidOperationException("Inventory item is no longer usable.");
                                if (item.Amount == 1)
                                    DropItems.Remove(executeUseSlot);
                                else
                                    item.Amount--;
                                ItemUseCalls++;
                            }
                        )
                    );
                case "prepareItemSell":
                    if (
                        !byte.TryParse(settingName, out var sellSlot)
                        || !DropItems.TryGetValue(sellSlot, out var sellItem)
                    )
                        return Task.FromResult(new BridgeCommandResult(false, error: "Item cannot be sold."));
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Prepare(
                            "itemSell",
                            sellSlot.ToString(CultureInfo.InvariantCulture),
                            sellItem.Amount,
                            () => ReadItemSellFingerprint(sellSlot)
                        )
                    );
                case "sellItem":
                    if (!byte.TryParse(settingName, out var executeSellSlot))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Inventory slot is invalid."));
                    var executeSellItem = DropItems.GetValueOrDefault(executeSellSlot);
                    var sellQuantity = executeSellItem?.Amount ?? 0;
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Execute(
                            settingValue,
                            "itemSell",
                            executeSellSlot.ToString(CultureInfo.InvariantCulture),
                            sellQuantity,
                            () => ReadItemSellFingerprint(executeSellSlot),
                            () =>
                            {
                                if (!SelectedNpcAvailable || !DropItems.Remove(executeSellSlot))
                                    throw new InvalidOperationException("Item or NPC is no longer available.");
                                ItemSellCalls++;
                            }
                        )
                    );
                case "prepareItemDrop":
                    if (
                        !byte.TryParse(settingName, out var dropSlot)
                        || !DropItems.TryGetValue(dropSlot, out var dropItem)
                        || !dropItem.CanDrop
                    )
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Item is not currently droppable.")
                        );
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Prepare(
                            "itemDrop",
                            dropSlot.ToString(CultureInfo.InvariantCulture),
                            dropItem.Amount,
                            () => ReadItemDropFingerprint(dropSlot)
                        )
                    );
                case "dropItem":
                    if (!byte.TryParse(settingName, out var executeDropSlot))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Inventory slot is invalid."));
                    var executeDropItem = DropItems.GetValueOrDefault(executeDropSlot);
                    var dropQuantity = executeDropItem?.Amount ?? 0;
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Execute(
                            settingValue,
                            "itemDrop",
                            executeDropSlot.ToString(CultureInfo.InvariantCulture),
                            dropQuantity,
                            () => ReadItemDropFingerprint(executeDropSlot),
                            () =>
                            {
                                if (!DropItems.Remove(executeDropSlot))
                                    throw new InvalidOperationException("Inventory item is no longer present.");
                                ItemDropCalls++;
                            }
                        )
                    );
                case "prepareStatPoint":
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Prepare(
                            "statPointSpend",
                            settingName,
                            1,
                            () => ReadStatPointFingerprint(settingName)
                        )
                    );
                case "spendStatPoint":
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Execute(
                            settingValue,
                            "statPointSpend",
                            settingName,
                            1,
                            () => ReadStatPointFingerprint(settingName),
                            () =>
                            {
                                if (StatPointsRemaining <= 0)
                                    throw new InvalidOperationException("No stat points remain.");
                                StatPointsRemaining--;
                                if (settingName == "strength")
                                    StrengthValue++;
                                else
                                    IntelligenceValue++;
                                StatPointSpendCalls++;
                            }
                        )
                    );
                case "preparePartyKick":
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Prepare(
                            "partyKick",
                            settingName,
                            1,
                            () => ReadPartyKickFingerprint(settingName)
                        )
                    );
                case "kickPartyMember":
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Execute(
                            settingValue,
                            "partyKick",
                            settingName,
                            1,
                            () => ReadPartyKickFingerprint(settingName),
                            () =>
                            {
                                if (!PartyMemberNames.Remove(settingName))
                                    throw new InvalidOperationException("Party member is no longer eligible.");
                                PartyKickCalls++;
                            }
                        )
                    );
                case "prepareProfileDelete":
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Prepare(
                            "profileDelete",
                            profileName,
                            1,
                            () => ReadProfileDeleteFingerprint(profileName)
                        )
                    );
                case "deleteProfile":
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Execute(
                            settingValue,
                            "profileDelete",
                            profileName,
                            1,
                            () => ReadProfileDeleteFingerprint(profileName),
                            () =>
                            {
                                if (!Profiles.Remove(profileName))
                                    throw new InvalidOperationException("Profile removal rejected.");
                                ProfileDeleteCalls++;
                            }
                        )
                    );
                case "createProfile":
                    if (
                        !ProfileManager.IsValidProfileName(profileName)
                        || new[] { "Default", "Profiles", "Settings" }.Contains(
                            profileName,
                            StringComparer.OrdinalIgnoreCase
                        )
                    )
                        return Task.FromResult(new BridgeCommandResult(false, error: "Profile name is invalid."));
                    if (Profiles.Contains(profileName, StringComparer.OrdinalIgnoreCase))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Profile already exists."));
                    Profiles.Add(profileName);
                    return Task.FromResult(new BridgeCommandResult(true, data: new { profileName, created = true }));
                case "selectProfile":
                    if (!Profiles.Contains(profileName, StringComparer.OrdinalIgnoreCase))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Profile does not exist."));
                    SelectedProfile = profileName;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { selectedProfile = profileName }));
                case "selectBotbase":
                    if (BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Stop the bot before changing botbase.")
                        );
                    if (!Botbases.Contains(botbaseName, StringComparer.Ordinal))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Botbase is not loaded."));
                    if (string.Equals(SelectedBotbase, botbaseName, StringComparison.Ordinal))
                        return Task.FromResult(new BridgeCommandResult(true));
                    BotbaseSelectionCalls++;
                    SelectedBotbase = botbaseName;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { selectedBotbase = botbaseName }));
                case "setProfileDialogPreference":
                    if (!bool.TryParse(settingValue, out var showDialog))
                        return Task.FromResult(new BridgeCommandResult(false, error: "value must be true or false."));
                    ShowProfileDialog = showDialog;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { showProfileDialog = showDialog }));
                case "setGeneralSetting":
                    if (
                        settingName == "bot.startBot"
                        && settingValue == "true"
                        && BridgeDeferredExecutionPolicy.IsDeferredBotbase(SelectedBotbase)
                    )
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Autostart is unavailable for this deferred botbase.")
                        );
                    if (IsBooleanGeneralSetting(settingName) && bool.TryParse(settingValue, out var booleanValue))
                        GeneralSettings[settingName] = booleanValue.ToString().ToLowerInvariant();
                    else if (settingName == "general.language" && settingValue == "en_US")
                        GeneralSettings[settingName] = settingValue;
                    else if (
                        settingName == "bot.clientType"
                        && !CharacterLoaded
                        && Enum.TryParse<GameClientType>(settingValue, ignoreCase: true, out var clientType)
                        && Enum.IsDefined(clientType)
                    )
                        GeneralSettings[settingName] = clientType.ToString();
                    else if (
                        settingName == "application.themeMode"
                        && new[] { "auto", "light", "dark" }.Contains(settingValue)
                    )
                        GeneralSettings[settingName] = settingValue;
                    else if (
                        settingName is "bot.loginDelay" or "bot.waitAfterDisconnect" or "bot.queueLeft"
                        && decimal.TryParse(
                            settingValue,
                            System.Globalization.NumberStyles.Number,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out var number
                        )
                    )
                    {
                        var valid = settingName switch
                        {
                            "bot.loginDelay" => number is >= 1 and <= 60,
                            "bot.waitAfterDisconnect" => number is >= 1 and <= 10,
                            _ => number is >= 0 and <= 9999,
                        };
                        if (valid)
                            GeneralSettings[settingName] = number.ToString(
                                System.Globalization.CultureInfo.InvariantCulture
                            );
                        else
                            return Task.FromResult(
                                new BridgeCommandResult(false, error: "Setting value is outside its valid range.")
                            );
                    }
                    else if (settingName == "bot.bindIp" && IPAddress.TryParse(settingValue, out var address))
                        GeneralSettings[settingName] = address.ToString();
                    else
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Setting is not allowlisted or value is invalid.")
                        );
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue })
                    );
                case "prepareQuestAbandon":
                    if (
                        !uint.TryParse(settingName, out var prepareQuestId)
                        || prepareQuestId != 9001
                        || settingValue != null
                    )
                        return Task.FromResult(new BridgeCommandResult(false, error: "Quest is not active."));
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Prepare(
                            "questAbandon",
                            prepareQuestId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            1,
                            ReadQuestFingerprint
                        )
                    );
                case "abandonQuest":
                    if (!uint.TryParse(settingName, out var abandonQuestId))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Quest ID is invalid."));
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Execute(
                            settingValue,
                            "questAbandon",
                            abandonQuestId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            1,
                            ReadQuestFingerprint,
                            () =>
                            {
                                QuestAbandonCalls++;
                                _questActive = false;
                            }
                        )
                    );
                case "setQuestTracking":
                    if (!CharacterLoaded)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character is required.")
                        );
                    if (!uint.TryParse(settingName, out var trackedQuestId) || trackedQuestId == 0)
                        return Task.FromResult(new BridgeCommandResult(false, error: "Quest ID is invalid."));
                    if (!bool.TryParse(settingValue, out var tracked))
                        return Task.FromResult(new BridgeCommandResult(false, error: "value must be true or false."));
                    PlayerSettings[$"setQuestTracking.{trackedQuestId}"] = tracked.ToString().ToLowerInvariant();
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { questId = trackedQuestId, tracked })
                    );
                case "setShoppingSetting":
                    if (!CharacterLoaded || BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character and stopped bot are required.")
                        );
                    if (
                        settingName is not "enabled" and not "repairGear" and not "sellPetItems" and not "storePetItems"
                    )
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Shopping setting is unsupported.")
                        );
                    if (!bool.TryParse(settingValue, out var shoppingEnabled))
                        return Task.FromResult(new BridgeCommandResult(false, error: "Shopping value is invalid."));
                    PlayerSettings[$"shopping.{settingName}"] = shoppingEnabled.ToString().ToLowerInvariant();
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { setting = settingName, value = shoppingEnabled })
                    );
                case "setShoppingListEntry":
                    if (!CharacterLoaded || BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character and stopped bot are required.")
                        );
                    if (settingName is not "add:potion" and not "set:weapon" and not "remove:stable")
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Shopping-list operation is invalid.")
                        );
                    LastShoppingListSetting = settingName;
                    LastShoppingListValue = settingValue;
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue })
                    );
                case "setShoppingFilter":
                    if (!CharacterLoaded)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character is required.")
                        );
                    if (BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Stop the bot before changing shop filters.")
                        );
                    if (settingName is not "addSell" and not "removeSell" and not "addStore" and not "removeStore")
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Shop filter operation is unsupported.")
                        );
                    if (settingValue is not "ITEM_POTION_HP" and not "ITEM_ARROW")
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Shop filter item code is not in reference data.")
                        );
                    PlayerSettings[$"shoppingFilter.{settingValue}"] = settingName;
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { operation = settingName, codeName = settingValue })
                    );
                case "setPickupFilter":
                    if (!CharacterLoaded)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character is required.")
                        );
                    if (BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Stop the bot before changing pickup filters.")
                        );
                    if (settingName is not "add" and not "addCharacter" and not "remove")
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Pickup filter operation is invalid.")
                        );
                    if (settingValue is not "ITEM_POTION_HP" and not "ITEM_ARROW")
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Pickup item code is not in reference data.")
                        );
                    PlayerSettings[$"pickupFilter.{settingValue}"] = settingName;
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { operation = settingName, codeName = settingValue })
                    );
                case "setPickupSetting":
                    if (!CharacterLoaded)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character is required.")
                        );
                    if (BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Stop the bot before changing pickup settings.")
                        );
                    if (
                        settingName
                        is not "pickupGold"
                            and not "pickupRareItems"
                            and not "pickupBlueItems"
                            and not "pickupQuestItems"
                            and not "pickupAnyEquips"
                            and not "pickupEverything"
                            and not "pickupWhileBotting"
                            and not "pickupInBerzerk"
                            and not "justPickMyItems"
                            and not "useAbilityPet"
                    )
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Pickup setting is not allowlisted.")
                        );
                    if (!bool.TryParse(settingValue, out var pickupBoolean))
                        return Task.FromResult(new BridgeCommandResult(false, error: "value must be true or false."));
                    PlayerSettings[$"{command}.{settingName}"] = pickupBoolean.ToString().ToLowerInvariant();
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue })
                    );
                case "setLureCenter":
                    if (!CharacterLoaded || BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Character or bot state is invalid.")
                        );
                    LureCenterSetCalls++;
                    return Task.FromResult(new BridgeCommandResult(true, data: new { set = true }));
                case "setLureSetting":
                case "setTradeSetting":
                case "setPartySetting":
                {
                    if (command == "setTradeSetting" && settingName == "tracePlayerName")
                    {
                        var matches = VisiblePlayers
                            .Where(player => string.Equals(player, settingValue, StringComparison.Ordinal))
                            .Take(2)
                            .ToArray();
                        if (
                            !AgentConnected
                            || !CharacterLoaded
                            || BotRunning
                            || matches.Length != 1
                            || settingValue == "TestCharacter"
                        )
                            return Task.FromResult(
                                new BridgeCommandResult(false, error: "Trace target is unavailable.")
                            );
                        LastTradeTraceTarget = settingValue;
                        PlayerSettings[$"{command}.{settingName}"] = settingValue;
                        return Task.FromResult(new BridgeCommandResult(true, data: new { saved = true, command }));
                    }
                    if (!CharacterLoaded || BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character and stopped bot are required.")
                        );
                    var allowedSettings = command switch
                    {
                        "setLureSetting" => new[]
                        {
                            "walkRandomly",
                            "stayAtCenter",
                            "stayAtCenterForN",
                            "useSpeedDrug",
                            "useHowlingShout",
                            "useNormalAttack",
                            "noHowlingAtCenter",
                            "useAttackingSkills",
                            "stopIfNumPartyMemberDead",
                            "stopIfNumPartyMember",
                            "stopIfNumMonsterType",
                            "stopIfNumPartyMembersOnSpot",
                            "stayAtCenterForSeconds",
                            "numPartyMemberDead",
                            "numPartyMember",
                            "numMonsterType",
                            "numPartyMembersOnSpot",
                            "radius",
                            "selectedMonsterType",
                        },
                        "setTradeSetting" => new[]
                        {
                            "buyGoods",
                            "sellGoods",
                            "buyGoodsQuantity",
                            "maxTransportDistance",
                            "selectedRouteListIndex",
                        },
                        _ => new[] { "expAutoShare", "itemAutoShare", "allowInvitations" },
                    };
                    if (!allowedSettings.Contains(settingName, StringComparer.Ordinal))
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Setting is not allowlisted or value is invalid.")
                        );
                    if (command == "setLureSetting" && settingName == "selectedMonsterType")
                    {
                        if (
                            settingValue
                            is not (
                                "General"
                                or "Champion"
                                or "Giant"
                                or "GeneralParty"
                                or "ChampionParty"
                                or "GiantParty"
                                or "Elite"
                                or "EliteStrong"
                                or "Unique"
                                or "Event"
                            )
                        )
                            return Task.FromResult(new BridgeCommandResult(false, error: "Monster rarity is invalid."));
                        PlayerSettings[$"{command}.{settingName}"] = settingValue;
                        return Task.FromResult(
                            new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue })
                        );
                    }
                    var isLureNumericSetting =
                        command == "setLureSetting"
                        && settingName
                            is "stayAtCenterForSeconds"
                                or "numPartyMemberDead"
                                or "numPartyMember"
                                or "numMonsterType"
                                or "numPartyMembersOnSpot"
                                or "radius";
                    var isTradeNumericSetting =
                        command == "setTradeSetting"
                        && settingName is "buyGoodsQuantity" or "maxTransportDistance" or "selectedRouteListIndex";
                    if (isLureNumericSetting || isTradeNumericSetting)
                    {
                        if (
                            !int.TryParse(settingValue, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                        )
                            return Task.FromResult(
                                new BridgeCommandResult(false, error: "Numeric setting is invalid.")
                            );
                        var (minimum, maximum) = settingName switch
                        {
                            "stayAtCenterForSeconds" => (1, 100),
                            "numPartyMemberDead" => (1, 8),
                            "numPartyMember" => (1, 8),
                            "numMonsterType" => (0, 100),
                            "radius" => (0, 100),
                            "buyGoodsQuantity" => (0, 999999),
                            "maxTransportDistance" => (1, 100),
                            "selectedRouteListIndex" => (0, 2),
                            _ => (1, 8),
                        };
                        if (number < minimum || number > maximum)
                            return Task.FromResult(
                                new BridgeCommandResult(false, error: "Numeric setting is outside range.")
                            );
                        PlayerSettings[$"{command}.{settingName}"] = number.ToString(CultureInfo.InvariantCulture);
                        return Task.FromResult(
                            new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue })
                        );
                    }
                    if (!bool.TryParse(settingValue, out var fixedBoolean))
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Setting is not allowlisted or value is invalid.")
                        );
                    PlayerSettings[$"{command}.{settingName}"] = fixedBoolean.ToString().ToLowerInvariant();
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue })
                    );
                }
                case "setTrainingSetting":
                case "setSkillSetting":
                case "setProtectionSetting":
                    if (!CharacterLoaded)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character is required.")
                        );
                    if (settingName is "attackWeakerFirst" or "useSkillsInOrder" or "useHpPotions")
                    {
                        if (!bool.TryParse(settingValue, out var playerBoolean))
                            return Task.FromResult(
                                new BridgeCommandResult(false, error: "value must be true or false.")
                            );
                        PlayerSettings[$"{command}.{settingName}"] = playerBoolean.ToString().ToLowerInvariant();
                        return Task.FromResult(
                            new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue })
                        );
                    }
                    if (
                        (settingName is "followDistance" or "resRadius" or "minHpPotionPercent")
                        && decimal.TryParse(
                            settingValue,
                            System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out var playerNumber
                        )
                    )
                    {
                        var inRange = settingName switch
                        {
                            "followDistance" => playerNumber is >= 1 and <= 30,
                            _ => playerNumber is >= 1 and <= 100,
                        };
                        if (inRange)
                        {
                            PlayerSettings[$"{command}.{settingName}"] = playerNumber.ToString(
                                System.Globalization.CultureInfo.InvariantCulture
                            );
                            return Task.FromResult(
                                new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue })
                            );
                        }
                    }
                    return Task.FromResult(
                        new BridgeCommandResult(false, error: "Player setting is not allowlisted or invalid.")
                    );
                case "setTrainingArea":
                case "setWalkbackScript":
                case "setAttackSkills":
                case "setBuffSkills":
                    if (!CharacterLoaded)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "A loaded character is required.")
                        );
                    if (BotRunning)
                        return Task.FromResult(
                            new BridgeCommandResult(false, error: "Stop the bot before changing training settings.")
                        );
                    if (command == "setTrainingArea")
                    {
                        if (
                            settingName == "current"
                            && int.TryParse(settingValue, out var currentRadius)
                            && currentRadius is >= 5 and <= 100
                        )
                            PlayerSettings["trainingArea"] = $"current:{currentRadius}";
                        else if (settingName == "coordinates")
                        {
                            var parts = settingValue.Split(',');
                            if (
                                parts.Length != 3
                                || !float.TryParse(
                                    parts[0],
                                    System.Globalization.CultureInfo.InvariantCulture,
                                    out var x
                                )
                                || !float.TryParse(
                                    parts[1],
                                    System.Globalization.CultureInfo.InvariantCulture,
                                    out var y
                                )
                                || !int.TryParse(parts[2], out var radius)
                                || !float.IsFinite(x)
                                || !float.IsFinite(y)
                                || x is < 0 or >= 1920
                                || y is < 0 or >= 1920
                                || radius is < 5 or > 100
                            )
                                return Task.FromResult(
                                    new BridgeCommandResult(false, error: "Training area is invalid.")
                                );
                            PlayerSettings["trainingArea"] = $"coordinates:{settingValue}";
                        }
                        else
                            return Task.FromResult(new BridgeCommandResult(false, error: "Training area is invalid."));
                    }
                    else if (command == "setWalkbackScript")
                    {
                        if (
                            settingName != "file"
                            || (
                                settingValue.Length > 0
                                && (
                                    settingValue.Contains('\\')
                                    || settingValue.Contains('/')
                                    || !settingValue.EndsWith(".rbs", StringComparison.OrdinalIgnoreCase)
                                )
                            )
                        )
                            return Task.FromResult(
                                new BridgeCommandResult(false, error: "Script must be an in-folder .rbs file.")
                            );
                        PlayerSettings["walkbackScript"] = settingValue;
                    }
                    else
                    {
                        var expectedSetting =
                            command == "setAttackSkills"
                                ? int.TryParse(settingName, out var rarity) && rarity is >= 0 and <= 9
                                : settingName == "skills";
                        var allowedIds = command == "setAttackSkills" ? _knownAttackSkillIds : _knownBuffSkillIds;
                        var selectedIds = new List<uint>();
                        var valid = expectedSetting;
                        if (settingValue.Length > 0)
                        {
                            foreach (var part in settingValue.Split(','))
                            {
                                if (
                                    !uint.TryParse(
                                        part,
                                        System.Globalization.NumberStyles.None,
                                        System.Globalization.CultureInfo.InvariantCulture,
                                        out var id
                                    )
                                    || !allowedIds.Contains(id)
                                    || selectedIds.Contains(id)
                                )
                                {
                                    valid = false;
                                    break;
                                }
                                selectedIds.Add(id);
                            }
                        }
                        if (!valid)
                            return Task.FromResult(
                                new BridgeCommandResult(false, error: "Skill selection is invalid.")
                            );
                        var key = command == "setAttackSkills" ? $"attackSkills.{settingName}" : "buffSkills";
                        PlayerSettings[key] = settingValue;
                    }
                    return Task.FromResult(new BridgeCommandResult(true, data: new { saved = true, command }));
                default:
                    return Task.FromResult(new BridgeCommandResult(false, error: "Unsupported configuration command."));
            }
        }

        public Task<BridgeCommandResult> ExecuteChatCommandAsync(
            string command,
            string chatType,
            string recipient,
            string message,
            string confirmationId,
            CancellationToken token
        )
        {
            if (!AgentConnected || !CharacterLoaded)
                return Task.FromResult(new BridgeCommandResult(false, error: "A connected character is required."));
            if (command is "prepareGlobalChat" or "sendGlobalChat")
            {
                if (!AgentConnected || !CharacterLoaded || BotRunning)
                    return Task.FromResult(
                        new BridgeCommandResult(false, error: "A connected character and stopped bot are required.")
                    );
                if (chatType != "Global" || !GlobalChatItemAvailable)
                    return Task.FromResult(new BridgeCommandResult(false, error: "Global-chat item is unavailable."));
                var target = MakeGlobalChatTarget(message);
                string ReadGlobalChatFingerprint()
                {
                    if (!GlobalChatItemAvailable)
                        return null;
                    if (ChangeGlobalChatStateAfterNextFingerprintRead)
                    {
                        ChangeGlobalChatStateAfterNextFingerprintRead = false;
                        GlobalChatItemFingerprint += ":changed";
                    }
                    return GlobalChatItemFingerprint;
                }
                if (command == "prepareGlobalChat")
                    return Task.FromResult(
                        _destructiveConfirmationFlow.Prepare("globalChat", target, 1, ReadGlobalChatFingerprint)
                    );
                var result = _destructiveConfirmationFlow.Execute(
                    confirmationId,
                    "globalChat",
                    target,
                    1,
                    ReadGlobalChatFingerprint,
                    () =>
                    {
                        GlobalChatCalls++;
                        LastChatType = "Global";
                        LastChatMessage = message;
                    }
                );
                return Task.FromResult(result);
            }
            if (chatType == "Global")
                return Task.FromResult(new BridgeCommandResult(false, error: "Global chat requires confirmation."));

            ChatSendCalls++;
            LastChatType = chatType;
            LastChatRecipient = recipient;
            LastChatMessage = message;
            return Task.FromResult(new BridgeCommandResult(true, data: new { accepted = true, chatType }));
        }

        private static string MakeGlobalChatTarget(string message)
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message)));
            return $"5:{hash}";
        }

        public Task<BridgeCommandResult> ExecuteLifecycleCommandAsync(string command, CancellationToken token)
        {
            if (!AgentConnected)
                return Task.FromResult(new BridgeCommandResult(false, error: "Agent server is not connected."));
            if (!BotInitialized)
                return Task.FromResult(new BridgeCommandResult(false, error: "Bot is not initialized."));
            if (!CharacterLoaded)
                return Task.FromResult(new BridgeCommandResult(false, error: "No character is loaded."));

            if (command is "pauseBot" or "resumeBot")
            {
                if (!BotRunning)
                    return Task.FromResult(new BridgeCommandResult(false, error: "Bot is not running."));

                var pause = command == "pauseBot";
                if (BotPaused == pause)
                    return Task.FromResult(new BridgeCommandResult(true));
                if (pause)
                    PauseCalls++;
                else
                    ResumeCalls++;
                BotPaused = pause;
                return Task.FromResult(new BridgeCommandResult(true));
            }

            if (command == "startBot")
            {
                if (BridgeDeferredExecutionPolicy.IsDeferredBotbase(SelectedBotbase))
                    return Task.FromResult(
                        new BridgeCommandResult(false, error: "Starting this deferred botbase is unavailable.")
                    );
                if (BotRunning)
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { message = "Bot is already running." })
                    );
                StartCalls++;
                if (StartFailure != null)
                    return Task.FromResult(
                        new BridgeCommandResult(false, error: $"Could not start bot: {StartFailure.Message}")
                    );
                BotRunning = true;
                Ui.StatusPublications++;
                return Task.FromResult(new BridgeCommandResult(true));
            }

            if (!BotRunning)
                return Task.FromResult(
                    new BridgeCommandResult(true, data: new { message = "Bot is already stopped." })
                );
            Ui.StopNotifications++;
            StopCalls++;
            if (StopFailure != null)
                return Task.FromResult(
                    new BridgeCommandResult(false, error: $"Could not stop bot: {StopFailure.Message}")
                );
            BotRunning = false;
            Ui.StatusPublications++;
            return Task.FromResult(new BridgeCommandResult(true));
        }
    }

    private sealed class FakeUi
    {
        public int StatusPublications { get; set; }
        public int StopNotifications { get; set; }
    }
}
