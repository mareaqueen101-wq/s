using System;
using System.IO;
using System.Threading;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using Xunit;

namespace RSBot.Core.Tests;

/// <summary>
///     Configure Character editing-scope guarantees: Profile redirection to the isolated
///     working copy, Save() neutrality while a scope is active, thread isolation so the live
///     session is never affected, and reliable/idempotent scope release.
/// </summary>
[Collection("GlobalConfigIsolation")]
public sealed class ConfigurationScopeTests
{
    [Fact]
    public void BeginScope_RedirectsProfile_SaveIsNeutral_AndEndRestoresLiveConfiguration()
    {
        var charName = "ScopeTest_" + Guid.NewGuid().ToString("N")[..8];
        var playerPath = PlayerConfig.GetConfigPath(charName);
        try
        {
            PlayerConfig.Load(charName);
            PlayerConfig.Profile.LastWhisper = "live-value";
            PlayerConfig.Save();
            Assert.False(PlayerConfig.IsScopeActive);

            var workingCopy = new PlayerConfig.PlayerConfigProfile { LastWhisper = "scope-value" };
            using (PlayerConfig.BeginScope(workingCopy))
            {
                Assert.True(PlayerConfig.IsScopeActive);
                Assert.Same(workingCopy, PlayerConfig.Profile);
                Assert.Equal("scope-value", PlayerConfig.Profile.LastWhisper);

                // View-level save calls inside the dialog must not touch the live file.
                PlayerConfig.Profile.LastWhisper = "scope-edited";
                PlayerConfig.Save();
                Assert.Contains("live-value", File.ReadAllText(playerPath));
                Assert.DoesNotContain("scope-edited", File.ReadAllText(playerPath));
            }

            Assert.False(PlayerConfig.IsScopeActive);
            Assert.NotSame(workingCopy, PlayerConfig.Profile);
            Assert.Equal("live-value", PlayerConfig.Profile.LastWhisper);
        }
        finally
        {
            if (File.Exists(playerPath))
                File.Delete(playerPath);
        }
    }

    [Fact]
    public void SaveSilent_WhileScoped_DoesNotPersistWorkingCopy()
    {
        var charName = "ScopeSilent_" + Guid.NewGuid().ToString("N")[..8];
        var playerPath = PlayerConfig.GetConfigPath(charName);
        try
        {
            PlayerConfig.Load(charName);
            PlayerConfig.Profile.LastWhisper = "live-silent";
            PlayerConfig.Save();

            using (PlayerConfig.BeginScope(new PlayerConfig.PlayerConfigProfile { LastWhisper = "scope-silent" }))
            {
                PlayerConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);
                Assert.Contains("live-silent", File.ReadAllText(playerPath));
                Assert.DoesNotContain("scope-silent", File.ReadAllText(playerPath));
            }
        }
        finally
        {
            if (File.Exists(playerPath))
                File.Delete(playerPath);
        }
    }

    [Fact]
    public void BeginScope_WhenScopeAlreadyActive_Throws()
    {
        using (PlayerConfig.BeginScope(new PlayerConfig.PlayerConfigProfile()))
        {
            Assert.Throws<InvalidOperationException>(() =>
                PlayerConfig.BeginScope(new PlayerConfig.PlayerConfigProfile())
            );
        }

        Assert.False(PlayerConfig.IsScopeActive);
    }

    [Fact]
    public void Scope_IsThreadLocal_OtherThreadsKeepLiveConfiguration()
    {
        var charName = "ScopeThread_" + Guid.NewGuid().ToString("N")[..8];
        var playerPath = PlayerConfig.GetConfigPath(charName);
        try
        {
            PlayerConfig.Load(charName);
            PlayerConfig.Profile.LastWhisper = "live-thread";

            var workingCopy = new PlayerConfig.PlayerConfigProfile { LastWhisper = "scope-thread" };
            using (PlayerConfig.BeginScope(workingCopy))
            {
                var activeOnOtherThread = false;
                var sawWorkingCopyOnOtherThread = false;
                string whisperOnOtherThread = null;

                // A dedicated thread (not a pool task) has a pristine thread-static state
                // and cannot be inlined onto this test thread, which holds the active scope.
                var readerThread = new Thread(() =>
                {
                    activeOnOtherThread = PlayerConfig.IsScopeActive;
                    sawWorkingCopyOnOtherThread = ReferenceEquals(PlayerConfig.Profile, workingCopy);
                    whisperOnOtherThread = PlayerConfig.Profile.LastWhisper;
                });
                readerThread.Start();
                readerThread.Join();

                Assert.False(activeOnOtherThread);
                Assert.False(sawWorkingCopyOnOtherThread);
                Assert.Equal("live-thread", whisperOnOtherThread);
            }
        }
        finally
        {
            if (File.Exists(playerPath))
                File.Delete(playerPath);
        }
    }

    [Fact]
    public void EndScope_IsIdempotent_AndIgnoresForeignWorkingCopies()
    {
        var workingCopy = new PlayerConfig.PlayerConfigProfile();
        var foreignCopy = new PlayerConfig.PlayerConfigProfile();

        var scope = PlayerConfig.BeginScope(workingCopy);

        // A stale release for a different working copy must not end the active scope.
        PlayerConfig.EndScope(foreignCopy);
        Assert.True(PlayerConfig.IsScopeActive);

        scope.End();
        Assert.False(PlayerConfig.IsScopeActive);

        // Double release (Dispose after End) must be harmless.
        scope.End();
        scope.Dispose();
        Assert.False(PlayerConfig.IsScopeActive);
    }

    [Fact]
    public void SequentialEditingSessions_DoNotCrossWrite_BetweenCharacters()
    {
        var charName = "ScopeSeq_" + Guid.NewGuid().ToString("N")[..8];
        var playerPath = PlayerConfig.GetConfigPath(charName);
        try
        {
            PlayerConfig.Load(charName);
            PlayerConfig.Profile.LastWhisper = "character-a-live";
            PlayerConfig.Save();

            // First dialog session edits character A's isolated draft.
            var copyA = new PlayerConfig.PlayerConfigProfile { LastWhisper = "character-a-draft" };
            using (PlayerConfig.BeginScope(copyA))
            {
                PlayerConfig.Profile.LastWhisper = "character-a-edit";
                PlayerConfig.Save();
            }

            Assert.Equal("character-a-live", PlayerConfig.Profile.LastWhisper);
            Assert.Equal("character-a-edit", copyA.LastWhisper);

            // A second dialog session (another character) must receive its own working
            // copy: it neither reads the first draft nor writes into it, and the live
            // configuration stays untouched by both sessions.
            var copyB = new PlayerConfig.PlayerConfigProfile { LastWhisper = "character-b-draft" };
            using (PlayerConfig.BeginScope(copyB))
            {
                Assert.Same(copyB, PlayerConfig.Profile);
                Assert.Equal("character-b-draft", PlayerConfig.Profile.LastWhisper);

                PlayerConfig.Profile.LastWhisper = "character-b-edit";
                PlayerConfig.Save();
            }

            Assert.Equal("character-a-live", PlayerConfig.Profile.LastWhisper);
            Assert.Equal("character-a-edit", copyA.LastWhisper);
            Assert.Equal("character-b-edit", copyB.LastWhisper);

            var fileContent = File.ReadAllText(playerPath);
            Assert.Contains("character-a-live", fileContent);
            Assert.DoesNotContain("character-a-edit", fileContent);
            Assert.DoesNotContain("character-b-edit", fileContent);
        }
        finally
        {
            if (File.Exists(playerPath))
                File.Delete(playerPath);
        }
    }

    [Fact]
    public void CollisionPreference_RoundTripsThroughClone_AndLegacyJsonStaysNull()
    {
        // Legacy profiles (written before the per-character collision preference existed)
        // must deserialize with a null override so they keep the global behavior.
        var legacy = Newtonsoft.Json.JsonConvert.DeserializeObject<PlayerConfig.PlayerConfigProfile>(
            "{\"LastWhisper\":\"legacy\"}"
        );
        Assert.NotNull(legacy);
        Assert.Null(legacy.EnableCollisionDetection);

        // The dialog's clone/equality path must carry the per-character override so it
        // survives save/cancel/switch and the live-session sync detects changes.
        legacy.EnableCollisionDetection = true;
        var clone = CharacterConfiguration.CloneSettings(legacy);
        Assert.Equal(true, clone.EnableCollisionDetection);
        Assert.False(CharacterConfiguration.SettingsEqual(new PlayerConfig.PlayerConfigProfile(), clone));
    }

    [Fact]
    public void SettingsEqual_DetectsHostedViewStyleEditsForDirtyTracking()
    {
        var original = CharacterConfiguration.CloneSettings(new PlayerConfig.PlayerConfigProfile());
        var working = CharacterConfiguration.CloneSettings(original);

        Assert.True(CharacterConfiguration.SettingsEqual(original, working));

        working.Pickup.PickupGold = !working.Pickup.PickupGold;
        Assert.False(CharacterConfiguration.SettingsEqual(original, working));

        // Reverting the edit makes the dialog close without a discard prompt again.
        working.Pickup.PickupGold = original.Pickup.PickupGold;
        Assert.True(CharacterConfiguration.SettingsEqual(original, working));
    }
}
