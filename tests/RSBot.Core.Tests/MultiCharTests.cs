using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using RSBot.Core;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;
using RSBot.Core.PlayerConfigProfile;
using Xunit;

namespace RSBot.Core.Tests;

public sealed class MultiCharTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _configRoot;
    private readonly string _userRoot;

    public MultiCharTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"OasisBot_MultiCharTests_{Guid.NewGuid():N}");
        _configRoot = Path.Combine(_tempRoot, "Configurations");
        _userRoot = Path.Combine(_tempRoot, "User");
        Directory.CreateDirectory(_configRoot);
        Directory.CreateDirectory(_userRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of isolated test directory.
        }
    }

    private sealed class FakeBotRuntime : IBotInstanceRuntime
    {
        private int _startCalls;
        private int _stopCalls;
        private int _pauseCalls;
        private int _resumeCalls;

        public bool IsCurrentProcess { get; init; }
        public bool SupportsPause { get; init; } = true;
        public BotInstanceStatus ReportedStatus { get; set; } = BotInstanceStatus.Stopped;
        public int ReportedPid { get; set; } = 1234;
        public long ReportedMemory { get; set; } = 64 * 1024 * 1024;
        public string ReportedArea { get; set; } = "Jangan";
        public int ReportedHp { get; set; } = 1000;
        public int ReportedMaxHp { get; set; } = 1200;
        public int ReportedMp { get; set; } = 800;
        public int ReportedMaxMp { get; set; } = 1000;
        public Exception StartException { get; set; }
        public Exception StopException { get; set; }
        public Exception PollException { get; set; }
        public int StartDelayMs { get; set; }
        public CharacterConfiguration LastConfiguration { get; private set; }

        public int StartCalls => Volatile.Read(ref _startCalls);
        public int StopCalls => Volatile.Read(ref _stopCalls);
        public int PauseCalls => Volatile.Read(ref _pauseCalls);
        public int ResumeCalls => Volatile.Read(ref _resumeCalls);

        public event Action<string, LogLevel> LogEmitted;

        public async Task StartAsync(
            CharacterProfile profile,
            CharacterConfiguration configuration,
            CancellationToken token
        )
        {
            Interlocked.Increment(ref _startCalls);
            LastConfiguration = configuration?.DeepClone();

            if (StartDelayMs > 0)
                await Task.Delay(StartDelayMs, token).ConfigureAwait(false);

            if (StartException != null)
                throw StartException;

            ReportedStatus = BotInstanceStatus.Running;
            LogEmitted?.Invoke($"Fake started {profile.CharacterName}", LogLevel.Notify);
        }

        public Task StopAsync(CancellationToken token)
        {
            Interlocked.Increment(ref _stopCalls);
            if (StopException != null)
                throw StopException;

            ReportedStatus = BotInstanceStatus.Stopped;
            LogEmitted?.Invoke("Fake stopped", LogLevel.Notify);
            return Task.CompletedTask;
        }

        public Task PauseAsync(CancellationToken token)
        {
            Interlocked.Increment(ref _pauseCalls);
            if (!SupportsPause)
                throw new NotSupportedException("Pause unsupported.");

            ReportedStatus = BotInstanceStatus.Paused;
            return Task.CompletedTask;
        }

        public Task ResumeAsync(CancellationToken token)
        {
            Interlocked.Increment(ref _resumeCalls);
            if (!SupportsPause)
                throw new NotSupportedException("Resume unsupported.");

            ReportedStatus = BotInstanceStatus.Running;
            return Task.CompletedTask;
        }

        public BotRuntimePollResult PollStatus()
        {
            if (PollException != null)
                throw PollException;

            return new BotRuntimePollResult
            {
                Status = ReportedStatus,
                ProcessId = ReportedStatus == BotInstanceStatus.Stopped ? 0 : ReportedPid,
                MemoryBytes = ReportedStatus == BotInstanceStatus.Stopped ? 0 : ReportedMemory,
                ActivityState = ReportedStatus == BotInstanceStatus.Running ? "Hunting" : string.Empty,
                AreaName = ReportedArea,
                Level = 90,
                Health = ReportedHp,
                MaxHealth = ReportedMaxHp,
                Mana = ReportedMp,
                MaxMana = ReportedMaxMp,
            };
        }

        public void EmitLog(string message, LogLevel level) => LogEmitted?.Invoke(message, level);

        public void Dispose() { }
    }

    private static CharacterProfile MakeProfile(
        string name,
        string server = "Aege",
        string profileName = "Default",
        BotLaunchMode mode = BotLaunchMode.Headless
    ) =>
        new()
        {
            Id = Guid.NewGuid().ToString("N"),
            CharacterName = name,
            ServerName = server,
            ProfileName = profileName,
            LaunchMode = mode,
        };

    [Fact]
    public void ConfigurationIsolation_EditingOneCharacterNeverAffectsAnother()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();

        var charA = manager.AddCharacter(MakeProfile("WarriorA"));
        var charB = manager.AddCharacter(MakeProfile("WizardB"));

        var cfgA = manager.GetConfiguration(charA.Id);
        cfgA.Settings.Training.Areas.Add(
            new TrainingAreaConfig
            {
                Name = "Alexandria",
                Region = 24001,
                Radius = 60,
                IsActive = true,
            }
        );
        cfgA.Settings.Protection.MinHpPotionPercent = 82;
        cfgA.Settings.Skills.BuffSkills.Add(1001);
        cfgA.Settings.Pickup.PickupEverything = true;
        cfgA.Settings.Party.MasterCharacterName = "LeaderA";
        cfgA.Settings.Party.Matching.Title = "PartyA";
        cfgA.Settings.Party.Matching.AutoAccept = false;
        cfgA.Settings.Party.Buffing.SelectedGroup = "GroupA";
        cfgA.Settings.Party.Buffing.Groups.Add("GroupA");
        cfgA.Settings.Party.Buffing.Members = "MemberA|GroupA|1001;";
        cfgA.Settings.Inventory.AutoSort = false;
        cfgA.Settings.Inventory.ItemsAtTrainplace.Add("ITEM_TEST");
        cfgA.Settings.Shopping.AccessoryGroup.Add("ACCESSORY_GROUP_A");
        cfgA.Settings.Shopping.PotionGroup.Add("POTION_GROUP_A");
        cfgA.Settings.Shopping.ProtectorGroup.Add("PROTECTOR_GROUP_A");
        cfgA.Settings.Shopping.StableGroup.Add("STABLE_GROUP_A");
        cfgA.Settings.Shopping.WeaponGroup.Add("WEAPON_GROUP_A");
        cfgA.Settings.Shopping.Enabled = false;
        cfgA.Settings.Shopping.RepairGear = false;
        cfgA.Settings.Shopping.SellList.Add("ITEM_SELL_ONLY_A");
        cfgA.Settings.Trade.RouteScripts["A"] = new List<string> { "route-a.txt" };
        cfgA.Settings.Statistics.Deaths = false;
        cfgA.Settings.Alarms.PlayTigerGirl = true;
        cfgA.Settings.Commands.EmoticonNo = "stop-a";
        cfgA.Settings.Quests.TrackedQuests.Add(1234);
        cfgA.Settings.AutoSelectUniqueOnMap = true;
        manager.SaveConfiguration(charA.Id, cfgA);

        // Mutate the caller's object after save to verify no shared reference leaks back.
        cfgA.Settings.Protection.MinHpPotionPercent = 12;
        cfgA.Settings.Skills.BuffSkills.Add(9999);

        var loadedA = manager.GetConfiguration(charA.Id);
        var loadedB = manager.GetConfiguration(charB.Id);

        Assert.Equal("Alexandria", loadedA.Settings.Training.Areas[0].Name);
        Assert.Equal(82, loadedA.Settings.Protection.MinHpPotionPercent);
        Assert.Equal(new uint[] { 1001 }, loadedA.Settings.Skills.BuffSkills);
        Assert.True(loadedA.Settings.Pickup.PickupEverything);
        Assert.Equal("LeaderA", loadedA.Settings.Party.MasterCharacterName);
        Assert.Equal("PartyA", loadedA.Settings.Party.Matching.Title);
        Assert.False(loadedA.Settings.Party.Matching.AutoAccept);
        Assert.Equal("GroupA", loadedA.Settings.Party.Buffing.SelectedGroup);
        Assert.Contains("GroupA", loadedA.Settings.Party.Buffing.Groups);
        Assert.Equal("MemberA|GroupA|1001;", loadedA.Settings.Party.Buffing.Members);
        Assert.False(loadedA.Settings.Inventory.AutoSort);
        Assert.Equal(new[] { "ITEM_TEST" }, loadedA.Settings.Inventory.ItemsAtTrainplace);
        Assert.False(loadedA.Settings.Shopping.Enabled);
        Assert.False(loadedA.Settings.Shopping.RepairGear);
        Assert.Equal(new[] { "ACCESSORY_GROUP_A" }, loadedA.Settings.Shopping.AccessoryGroup);
        Assert.Equal(new[] { "POTION_GROUP_A" }, loadedA.Settings.Shopping.PotionGroup);
        Assert.Equal(new[] { "PROTECTOR_GROUP_A" }, loadedA.Settings.Shopping.ProtectorGroup);
        Assert.Equal(new[] { "STABLE_GROUP_A" }, loadedA.Settings.Shopping.StableGroup);
        Assert.Equal(new[] { "WEAPON_GROUP_A" }, loadedA.Settings.Shopping.WeaponGroup);
        Assert.Equal(new[] { "ITEM_SELL_ONLY_A" }, loadedA.Settings.Shopping.SellList);
        Assert.Equal(new[] { "route-a.txt" }, loadedA.Settings.Trade.RouteScripts["A"]);
        Assert.False(loadedA.Settings.Statistics.Deaths);
        Assert.True(loadedA.Settings.Alarms.PlayTigerGirl);
        Assert.Equal("stop-a", loadedA.Settings.Commands.EmoticonNo);
        Assert.Equal(new uint[] { 1234 }, loadedA.Settings.Quests.TrackedQuests);
        Assert.True(loadedA.Settings.AutoSelectUniqueOnMap);

        Assert.Empty(loadedB.Settings.Training.Areas);
        Assert.Equal(75, loadedB.Settings.Protection.MinHpPotionPercent);
        Assert.Empty(loadedB.Settings.Skills.BuffSkills);
        Assert.False(loadedB.Settings.Pickup.PickupEverything);
        Assert.Equal(string.Empty, loadedB.Settings.Party.MasterCharacterName);
        Assert.Equal("For opening hunting on the silkroad!", loadedB.Settings.Party.Matching.Title);
        Assert.True(loadedB.Settings.Party.Matching.AutoAccept);
        Assert.Equal("Default", loadedB.Settings.Party.Buffing.SelectedGroup);
        Assert.Equal(new[] { "Default" }, loadedB.Settings.Party.Buffing.Groups);
        Assert.Empty(loadedB.Settings.Party.Buffing.Members);
        Assert.True(loadedB.Settings.Inventory.AutoSort);
        Assert.Empty(loadedB.Settings.Inventory.ItemsAtTrainplace);
        Assert.True(loadedB.Settings.Shopping.Enabled);
        Assert.True(loadedB.Settings.Shopping.RepairGear);
        Assert.Empty(loadedB.Settings.Shopping.AccessoryGroup);
        Assert.Empty(loadedB.Settings.Shopping.PotionGroup);
        Assert.Empty(loadedB.Settings.Shopping.ProtectorGroup);
        Assert.Empty(loadedB.Settings.Shopping.StableGroup);
        Assert.Empty(loadedB.Settings.Shopping.WeaponGroup);
        Assert.Empty(loadedB.Settings.Shopping.SellList);
        Assert.Empty(loadedB.Settings.Trade.RouteScripts);
        Assert.True(loadedB.Settings.Statistics.Deaths);
        Assert.False(loadedB.Settings.Alarms.PlayTigerGirl);
        Assert.Equal("stop", loadedB.Settings.Commands.EmoticonNo);
        Assert.Empty(loadedB.Settings.Quests.TrackedQuests);
        Assert.False(loadedB.Settings.AutoSelectUniqueOnMap);
    }

    [Fact]
    public void TrainingScopedContext_UsesSelectedCloneAndSupportsSaveCancelAndOfflineEditing()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();
        var characterA = manager.AddCharacter(MakeProfile("TrainingA"));
        var characterB = manager.AddCharacter(MakeProfile("TrainingB"));

        var configA = manager.GetConfiguration(characterA.Id);
        var contextA = new CharacterConfigurationContext(configA.Settings);
        Assert.Null(contextA.LiveData);

        // Offline configuration edits are permitted and stay inside the selected character clone.
        contextA.Profile.Training.Areas.Add(
            new TrainingAreaConfig
            {
                Name = "Scoped area",
                Region = 24576,
                X = 120.5f,
                Y = 98.25f,
                Radius = 65,
            }
        );
        contextA.Profile.Training.Index = 0;
        contextA.Profile.Training.Areas[0].IsActive = true;
        contextA.Profile.Avoidance.AvoidMonsters.Add(MonsterRarity.Champion);
        manager.SaveConfiguration(characterA.Id, configA);

        var configB = manager.GetConfiguration(characterB.Id);
        Assert.Empty(configB.Settings.Training.Areas);
        Assert.Empty(configB.Settings.Avoidance.AvoidMonsters);

        // A subsequent unsaved edit represents Cancel; it must not alter the stored character.
        var cancelledContext = new CharacterConfigurationContext(manager.GetConfiguration(characterA.Id).Settings);
        cancelledContext.Profile.Training.Areas[0].Name = "Cancelled rename";
        cancelledContext.Profile.Training.Areas.Add(new TrainingAreaConfig { Name = "Cancelled addition" });

        var reopenedA = manager.GetConfiguration(characterA.Id);
        Assert.Single(reopenedA.Settings.Training.Areas);
        Assert.Equal("Scoped area", reopenedA.Settings.Training.Areas[0].Name);
        Assert.Equal(0, reopenedA.Settings.Training.Index);
        Assert.True(reopenedA.Settings.Training.Areas[0].IsActive);
        Assert.Contains(MonsterRarity.Champion, reopenedA.Settings.Avoidance.AvoidMonsters);

        // Profile switching creates a fresh context; no selected-character data is carried over.
        var switchedContext = new CharacterConfigurationContext(configB.Settings);
        Assert.Empty(switchedContext.Profile.Training.Areas);
        Assert.Empty(switchedContext.Profile.Avoidance.AvoidMonsters);
    }

    [Fact]
    public void PartyScopedContext_ModelSimulation_IsOfflineEditableAndIsolatedAcrossCharacters()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();
        var characterA = manager.AddCharacter(MakeProfile("PartyScopeA"));
        var characterB = manager.AddCharacter(MakeProfile("PartyScopeB"));

        var configA = manager.GetConfiguration(characterA.Id);
        var contextA = new CharacterConfigurationContext(configA.Settings);
        Assert.False(contextA.HasFreshLiveData);

        var party = contextA.Profile.Party;
        party.AllowInvitations = false;
        party.ExpAutoShare = false;
        party.AcceptAll = true;
        party.InviteFromListOnly = true;
        party.AutoPartyList.Add("TrustedA");
        party.CommandAllowedPlayers.Add("CommandA");
        party.Buffing.Groups.Add("Raid");
        party.Buffing.SelectedGroup = "Raid";
        party.Buffing.Members = "MemberA|Raid|5001;";
        party.Matching.Title = "Scoped party title";
        party.Matching.Purpose = PartyPurpose.Quest;
        manager.SaveConfiguration(characterA.Id, configA);

        var configB = manager.GetConfiguration(characterB.Id);
        Assert.True(configB.Settings.Party.AllowInvitations);
        Assert.Empty(configB.Settings.Party.AutoPartyList);
        Assert.Empty(configB.Settings.Party.CommandAllowedPlayers);
        Assert.Equal(new[] { "Default" }, configB.Settings.Party.Buffing.Groups);
        Assert.NotEqual("Scoped party title", configB.Settings.Party.Matching.Title);

        // Model-only Cancel simulation: an edited clone is discarded without calling SaveConfiguration.
        var cancelled = new CharacterConfigurationContext(manager.GetConfiguration(characterA.Id).Settings);
        cancelled.Profile.Party.Buffing.Members = "cancelled";
        cancelled.Profile.Party.Matching.Title = "cancelled";
        var reopened = manager.GetConfiguration(characterA.Id);
        Assert.Equal("MemberA|Raid|5001;", reopened.Settings.Party.Buffing.Members);
        Assert.Equal("Scoped party title", reopened.Settings.Party.Matching.Title);

        var switched = new CharacterConfigurationContext(configB.Settings);
        Assert.Empty(switched.Profile.Party.AutoPartyList);
        Assert.False(switched.HasFreshLiveData);
    }

    [Fact]
    public void InventoryScopedContext_ModelSimulation_IsOfflineEditableAndIsolatedAcrossCharacters()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();
        var characterA = manager.AddCharacter(MakeProfile("InventoryScopeA"));
        var characterB = manager.AddCharacter(MakeProfile("InventoryScopeB"));

        var configA = manager.GetConfiguration(characterA.Id);
        var contextA = new CharacterConfigurationContext(configA.Settings);
        Assert.False(contextA.HasFreshLiveData);
        contextA.Profile.Inventory.AutoSort = false;
        contextA.Profile.Inventory.ItemsAtTrainplace.Add("ITEM_TRAIN_A");
        contextA.Profile.Inventory.AutoUseAccordingToPurpose.Add("ITEM_PURPOSE_A");
        manager.SaveConfiguration(characterA.Id, configA);

        var configB = manager.GetConfiguration(characterB.Id);
        Assert.True(configB.Settings.Inventory.AutoSort);
        Assert.Empty(configB.Settings.Inventory.ItemsAtTrainplace);
        Assert.Empty(configB.Settings.Inventory.AutoUseAccordingToPurpose);

        var cancelled = new CharacterConfigurationContext(manager.GetConfiguration(characterA.Id).Settings);
        cancelled.Profile.Inventory.ItemsAtTrainplace.Clear();
        var reopened = manager.GetConfiguration(characterA.Id);
        Assert.Equal(new[] { "ITEM_TRAIN_A" }, reopened.Settings.Inventory.ItemsAtTrainplace);
        Assert.Equal(new[] { "ITEM_PURPOSE_A" }, reopened.Settings.Inventory.AutoUseAccordingToPurpose);

        var switched = new CharacterConfigurationContext(configB.Settings);
        Assert.True(switched.Profile.Inventory.AutoSort);
        Assert.False(switched.HasFreshLiveData);
    }

    [Fact]
    public void ItemsScopedContext_ModelSimulation_IsOfflineEditableAndIsolatedAcrossCharacters()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();
        var characterA = manager.AddCharacter(MakeProfile("ItemsScopeA"));
        var characterB = manager.AddCharacter(MakeProfile("ItemsScopeB"));

        var configA = manager.GetConfiguration(characterA.Id);
        var contextA = new CharacterConfigurationContext(configA.Settings);
        Assert.False(contextA.HasFreshLiveData);
        contextA.Profile.Shopping.Enabled = false;
        contextA.Profile.Shopping.PotionGroup.Add("POTION_GROUP_A");
        contextA.Profile.Shopping.SellList.Add("ITEM_SELL_A");
        contextA.Profile.Shopping.StoreList.Add("ITEM_STORE_A");
        contextA.Profile.Shopping.PickupList.Add("ITEM_PICKUP_A|true");
        contextA.Profile.Pickup.PickupEverything = true;
        manager.SaveConfiguration(characterA.Id, configA);

        var configB = manager.GetConfiguration(characterB.Id);
        Assert.True(configB.Settings.Shopping.Enabled);
        Assert.Empty(configB.Settings.Shopping.PotionGroup);
        Assert.Empty(configB.Settings.Shopping.SellList);
        Assert.Empty(configB.Settings.Shopping.StoreList);
        Assert.Empty(configB.Settings.Shopping.PickupList);
        Assert.False(configB.Settings.Pickup.PickupEverything);

        var cancelled = new CharacterConfigurationContext(manager.GetConfiguration(characterA.Id).Settings);
        cancelled.Profile.Shopping.PotionGroup.Clear();
        cancelled.Profile.Shopping.SellList.Clear();
        var reopened = manager.GetConfiguration(characterA.Id);
        Assert.Equal(new[] { "POTION_GROUP_A" }, reopened.Settings.Shopping.PotionGroup);
        Assert.Equal(new[] { "ITEM_SELL_A" }, reopened.Settings.Shopping.SellList);
        Assert.Equal(new[] { "ITEM_STORE_A" }, reopened.Settings.Shopping.StoreList);
        Assert.Equal(new[] { "ITEM_PICKUP_A|true" }, reopened.Settings.Shopping.PickupList);
        Assert.True(reopened.Settings.Pickup.PickupEverything);
    }

    [Fact]
    public void CharacterConfigurationContext_RejectsMissingOfflineAndStaleLiveSnapshots()
    {
        var profile = new PlayerConfig.PlayerConfigProfile();
        var context = new CharacterConfigurationContext(profile);
        Assert.False(context.HasFreshLiveData);

        context.UpdateLiveData(new IpcLiveGameDataPayload { HasLiveSession = false, CapturedAtUtc = DateTime.UtcNow });
        Assert.False(context.HasFreshLiveData);

        context.UpdateLiveData(
            new IpcLiveGameDataPayload { HasLiveSession = true, CapturedAtUtc = DateTime.UtcNow.AddMinutes(-5) }
        );
        Assert.False(context.HasFreshLiveData);

        context.UpdateLiveData(new IpcLiveGameDataPayload { HasLiveSession = true, CapturedAtUtc = DateTime.UtcNow });
        Assert.True(context.HasFreshLiveData);
    }

    [Fact]
    public void UnsavedDialogEdits_AreDiscardedWhenCancelledAndProfilesRemainIsolated()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();
        var charA = manager.AddCharacter(MakeProfile("CancelA"));
        var charB = manager.AddCharacter(MakeProfile("CancelB"));

        var initialA = manager.GetConfiguration(charA.Id);
        initialA.Settings.Training.AttackWeakerFirst = true;
        manager.SaveConfiguration(charA.Id, initialA);
        var initialB = manager.GetConfiguration(charB.Id);
        initialB.Settings.Training.AttackWeakerFirst = false;
        manager.SaveConfiguration(charB.Id, initialB);

        // CharacterConfigDialog edits a deep clone and only calls SaveConfiguration after OK.
        var cancelledEdit = manager.GetConfiguration(charA.Id);
        cancelledEdit.Settings.Training.AttackWeakerFirst = false;
        cancelledEdit.Settings.Party.MasterCharacterName = "must-not-persist";
        // Simulate Cancel: deliberately do not call SaveConfiguration.

        var switchedToB = manager.GetConfiguration(charB.Id);
        Assert.False(switchedToB.Settings.Training.AttackWeakerFirst);
        Assert.Equal(string.Empty, switchedToB.Settings.Party.MasterCharacterName);

        var reopenedA = manager.GetConfiguration(charA.Id);
        Assert.True(reopenedA.Settings.Training.AttackWeakerFirst);
        Assert.Equal(string.Empty, reopenedA.Settings.Party.MasterCharacterName);
    }

    [Fact]
    public void LegacyMigration_ImportsOnceWithoutModifyingSourceFiles()
    {
        var legacyDir = Path.Combine(_userRoot, "MainProfile");
        Directory.CreateDirectory(legacyDir);
        var legacyFile = Path.Combine(legacyDir, "Troy_BowMan.json");
        var originalSettings = new PlayerConfig.PlayerConfigProfile
        {
            Protection = new ProtectionConfig { MinHpPotionPercent = 66 },
            Pickup = new PickupConfig { PickupGold = false },
        };
        var originalJson = JsonConvert.SerializeObject(originalSettings, Formatting.Indented);
        File.WriteAllText(legacyFile, originalJson);

        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();

        var snapshots = manager.GetSnapshots();
        Assert.Single(snapshots);
        Assert.Equal("BowMan", snapshots[0].CharacterName);
        Assert.Equal("Troy", snapshots[0].ServerName);
        Assert.Equal("MainProfile", snapshots[0].ProfileName);

        var importedConfig = manager.GetConfiguration(snapshots[0].InstanceId);
        Assert.Equal(66, importedConfig.Settings.Protection.MinHpPotionPercent);
        Assert.False(importedConfig.Settings.Pickup.PickupGold);

        // Repeated imports are idempotent and leave legacy file untouched.
        Assert.Equal(0, manager.ImportLegacyProfiles());
        Assert.Equal(originalJson, File.ReadAllText(legacyFile));
    }

    [Fact]
    public void CorruptFiles_AreBackedUpAndRecoverGracefully()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        Directory.CreateDirectory(_configRoot);
        File.WriteAllText(store.ManifestPath, "{ invalid json");

        var manifest = store.LoadManifest(out var manifestWarning);
        Assert.NotNull(manifestWarning);
        Assert.NotNull(manifest);
        Assert.Empty(manifest.Characters);
        Assert.True(File.Exists(store.ManifestPath + ".corrupt"));

        var id = "abc123def456";
        var charPath = store.GetCharacterConfigPath(id);
        Directory.CreateDirectory(store.CharactersRoot);
        File.WriteAllText(charPath, "<<<corrupt>>>");

        var cfg = store.LoadConfiguration(id, out var cfgWarning);
        Assert.NotNull(cfgWarning);
        Assert.Equal(id, cfg.CharacterId);
        Assert.NotNull(cfg.Settings);
        Assert.True(File.Exists(charPath + ".corrupt"));
    }

    [Fact]
    public void PathTraversalIds_AreRejected()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        Assert.Throws<ArgumentException>(() => store.GetCharacterConfigPath("../evil"));
        Assert.Throws<ArgumentException>(() => store.GetCharacterConfigPath("..\\evil"));
        Assert.Throws<ArgumentException>(() => store.GetCharacterConfigPath("CON"));
        Assert.Throws<ArgumentException>(() => store.GetCharacterConfigPath("a/b"));
        Assert.False(CharacterProfileValidator.IsValidCharacterId(""));
        Assert.False(CharacterProfileValidator.IsValidCharacterId(".."));
    }

    [Fact]
    public async Task RemoveCharacter_DeletesOnlyTargetConfigurationAndPreservesLegacy()
    {
        var legacyDir = Path.Combine(_userRoot, "Default");
        Directory.CreateDirectory(legacyDir);

        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();

        var charA = manager.AddCharacter(MakeProfile("CharA"));
        var charB = manager.AddCharacter(MakeProfile("CharB"));

        // Write a legacy User/ config file for CharA after Load() (so auto-migration didn't duplicate it)
        // and verify deleting CharA removes only Configurations/Characters/<idA>.json.
        var legacyFile = Path.Combine(legacyDir, "Aege_CharA.json");
        File.WriteAllText(legacyFile, "{}");

        var pathA = manager.Store.GetCharacterConfigPath(charA.Id);
        var pathB = manager.Store.GetCharacterConfigPath(charB.Id);
        Assert.True(File.Exists(pathA));
        Assert.True(File.Exists(pathB));

        Assert.True(await manager.RemoveCharacterAsync(charA.Id));
        Assert.False(File.Exists(pathA));
        Assert.True(File.Exists(pathB));
        Assert.True(File.Exists(legacyFile));
        Assert.Single(manager.GetSnapshots());
    }

    [Fact]
    public async Task LifecycleAndPauseSupport_WorkAsExpected()
    {
        var runtimes = new ConcurrentDictionary<string, FakeBotRuntime>();
        using var manager = new BotManager(
            _configRoot,
            _userRoot,
            (profile, _) =>
            {
                var rt = new FakeBotRuntime { SupportsPause = profile.LaunchMode == BotLaunchMode.AttachCurrent };
                runtimes[profile.Id] = rt;
                return rt;
            }
        );
        manager.Load();

        var local = manager.AddCharacter(MakeProfile("LocalChar", mode: BotLaunchMode.AttachCurrent));
        var child = manager.AddCharacter(MakeProfile("ChildChar", mode: BotLaunchMode.Headless));

        Assert.Equal(BotInstanceStatus.Running, (await manager.StartInstanceAsync(local.Id)).Status);
        Assert.Equal(BotInstanceStatus.Paused, (await manager.PauseInstanceAsync(local.Id)).Status);
        Assert.Equal(BotInstanceStatus.Running, (await manager.ResumeInstanceAsync(local.Id)).Status);
        Assert.Equal(BotInstanceStatus.Running, (await manager.RestartInstanceAsync(local.Id)).Status);
        Assert.Equal(BotInstanceStatus.Stopped, (await manager.StopInstanceAsync(local.Id)).Status);

        Assert.Equal(2, runtimes[local.Id].StartCalls);
        Assert.Equal(1, runtimes[local.Id].PauseCalls);
        Assert.Equal(1, runtimes[local.Id].ResumeCalls);
        Assert.Equal(2, runtimes[local.Id].StopCalls);

        Assert.True((await manager.StartInstanceAsync(child.Id)).Success);
        var unsupportedPause = await manager.PauseInstanceAsync(child.Id);
        Assert.False(unsupportedPause.Success);
        Assert.Contains("not supported", unsupportedPause.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DuplicateConcurrentStart_StartsRuntimeExactlyOnce()
    {
        FakeBotRuntime runtime = null;
        using var manager = new BotManager(
            _configRoot,
            _userRoot,
            (_, _) =>
            {
                runtime = new FakeBotRuntime { StartDelayMs = 60 };
                return runtime;
            }
        );
        manager.Load();

        var profile = manager.AddCharacter(MakeProfile("Solo"));
        var tasks = Enumerable.Range(0, 6).Select(_ => manager.StartInstanceAsync(profile.Id)).ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.True(r.Success));
        Assert.Equal(1, runtime.StartCalls);
        Assert.Equal(BotInstanceStatus.Running, manager.GetSnapshot(profile.Id).Status);
    }

    [Fact]
    public async Task ErrorIsolation_OneFailingCharacterDoesNotAffectOthers()
    {
        var runtimes = new ConcurrentDictionary<string, FakeBotRuntime>();
        using var manager = new BotManager(
            _configRoot,
            _userRoot,
            (profile, _) =>
            {
                var rt = new FakeBotRuntime
                {
                    StartException =
                        profile.CharacterName == "Broken" ? new InvalidOperationException("Simulated failure") : null,
                };
                runtimes[profile.Id] = rt;
                return rt;
            }
        );
        manager.Load();

        var broken = manager.AddCharacter(MakeProfile("Broken"));
        var healthy = manager.AddCharacter(MakeProfile("Healthy"));

        var startResults = await manager.StartAllAsync();
        Assert.False(startResults.Single(r => r.InstanceId == broken.Id).Success);
        Assert.True(startResults.Single(r => r.InstanceId == healthy.Id).Success);

        Assert.Equal(BotInstanceStatus.Error, manager.GetSnapshot(broken.Id).Status);
        Assert.Contains("Simulated failure", manager.GetSnapshot(broken.Id).LastError);
        Assert.Equal(BotInstanceStatus.Running, manager.GetSnapshot(healthy.Id).Status);

        runtimes[broken.Id].PollException = new IOException("Poll exploded");
        var refreshed = manager.RefreshStatuses();
        Assert.Equal(BotInstanceStatus.Error, refreshed.Single(s => s.InstanceId == broken.Id).Status);
        Assert.Equal(BotInstanceStatus.Running, refreshed.Single(s => s.InstanceId == healthy.Id).Status);
    }

    [Fact]
    public async Task MaxConcurrentInstances_EnforcesConfiguredLimit()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();
        manager.SetMaxConcurrentInstances(2);

        var c1 = manager.AddCharacter(MakeProfile("C1"));
        var c2 = manager.AddCharacter(MakeProfile("C2"));
        var c3 = manager.AddCharacter(MakeProfile("C3"));

        Assert.True((await manager.StartInstanceAsync(c1.Id)).Success);
        Assert.True((await manager.StartInstanceAsync(c2.Id)).Success);
        var blocked = await manager.StartInstanceAsync(c3.Id);
        Assert.False(blocked.Success);
        Assert.Contains("limit reached", blocked.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // Removing the limit allows unlimited instances.
        manager.SetMaxConcurrentInstances(0);
        Assert.True((await manager.StartInstanceAsync(c3.Id)).Success);
        Assert.Equal(3, manager.GetSummary().RunningCount);
    }

    [Fact]
    public void CharacterLogBuffer_IsBoundedAndIsolated()
    {
        var buffer = new CharacterLogBuffer(capacity: 3);
        buffer.Add("id1", "Alpha", LogLevel.Notify, "m1");
        buffer.Add("id1", "Alpha", LogLevel.Warning, "m2");
        buffer.Add("id1", "Alpha", LogLevel.Error, "m3");
        buffer.Add("id1", "Alpha", LogLevel.Debug, "m4");

        var entries = buffer.GetEntries();
        Assert.Equal(3, entries.Count);
        Assert.Equal(new[] { "m2", "m3", "m4" }, entries.Select(e => e.Message).ToArray());

        buffer.Clear();
        Assert.Equal(0, buffer.Count);
    }

    [Fact]
    public void ProcessBotRuntime_BuildArguments_MatchesOasisBotCli()
    {
        var headless = new CharacterProfile
        {
            Id = "id1",
            CharacterName = "Hunter One",
            ServerName = "Troy",
            ProfileName = "FarmProfile",
            AccountName = "acc1",
            LaunchMode = BotLaunchMode.Headless,
        };
        var args = ProcessBotRuntime.BuildArguments(headless);
        Assert.Equal(
            new[] { "-p", "FarmProfile", "-a", "acc1", "-c", "Hunter One", "--headless", "--launch-client" },
            args
        );

        var clientless = headless.Clone();
        clientless.AccountName = string.Empty;
        clientless.LaunchMode = BotLaunchMode.Clientless;
        Assert.Equal(
            new[] { "-p", "FarmProfile", "-c", "Hunter One", "--launch-clientless" },
            ProcessBotRuntime.BuildArguments(clientless)
        );

        var client = headless.Clone();
        client.LaunchMode = BotLaunchMode.Client;
        Assert.Contains("--launch-client", ProcessBotRuntime.BuildArguments(client));
    }

    [Fact]
    public async Task ConcurrentConfigReadWrite_AcrossManyCharacters_StaysConsistent()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();

        var profiles = Enumerable.Range(1, 12).Select(i => manager.AddCharacter(MakeProfile($"Bot{i:D2}"))).ToArray();

        var tasks = profiles.Select(
            (profile, idx) =>
                Task.Run(() =>
                {
                    for (var round = 0; round < 5; round++)
                    {
                        var cfg = manager.GetConfiguration(profile.Id);
                        cfg.Settings.Protection.MinHpPotionPercent = 40 + idx + round;
                        cfg.Settings.Training.FollowDistance = 5 + idx;
                        manager.SaveConfiguration(profile.Id, cfg);
                        _ = manager.GetSnapshots();
                        _ = manager.RefreshStatuses();
                    }
                })
        );

        await Task.WhenAll(tasks);

        for (var idx = 0; idx < profiles.Length; idx++)
        {
            var finalCfg = manager.GetConfiguration(profiles[idx].Id);
            Assert.Equal(44 + idx, finalCfg.Settings.Protection.MinHpPotionPercent);
            Assert.Equal(5 + idx, finalCfg.Settings.Training.FollowDistance);
        }
    }

    [Fact]
    public void SaveConfiguration_SyncsLegacyPlayerConfigFile()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new FakeBotRuntime());
        manager.Load();

        var profile = manager.AddCharacter(MakeProfile("SyncChar", server: "Olympus", profileName: "AltProfile"));
        var cfg = manager.GetConfiguration(profile.Id);
        cfg.Settings.Pickup.PickupBlueItems = false;
        cfg.Settings.Protection.MinMpPotionPercent = 58;
        manager.SaveConfiguration(profile.Id, cfg, syncLegacyFile: true);

        var syncedPath = Path.Combine(_userRoot, "AltProfile", "Olympus_SyncChar.json");
        Assert.True(File.Exists(syncedPath));
        var synced = JsonConvert.DeserializeObject<PlayerConfig.PlayerConfigProfile>(File.ReadAllText(syncedPath));
        Assert.False(synced.Pickup.PickupBlueItems);
        Assert.Equal(58, synced.Protection.MinMpPotionPercent);
    }

    [Fact]
    public void Bot_PauseAndResume_NoOpWhenNotRunning()
    {
        var bot = new Bot();
        Assert.False(bot.Running);
        Assert.False(bot.Paused);

        bot.Pause();
        Assert.False(bot.Paused);

        bot.Resume();
        Assert.False(bot.Paused);
    }
}
