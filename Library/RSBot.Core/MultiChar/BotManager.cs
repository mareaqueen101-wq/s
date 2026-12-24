using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Components;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Central coordinator for multi-character profile storage, isolated per-character
/// configuration management, runtime lifecycle control, duplicate-process guards,
/// IPC config reload, status monitoring, and logs.
/// </summary>
public sealed class BotManager : IDisposable
{
    private readonly object _manifestLock = new();
    private readonly object _launchLock = new();

    /// <summary>
    /// Serializes every isolated-JSON/legacy-file read-modify-write (user saves, live-session
    /// sync, telemetry corrections) so a sync can never interleave with a save and write stale
    /// data over newer user changes. Always a leaf lock: manifest/lifecycle locks are released
    /// before it is taken.
    /// </summary>
    private readonly object _configWriteLock = new();
    private readonly HashSet<string> _reservedLaunchKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reservedInstanceIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly CharacterConfigStore _store;
    private readonly Func<CharacterProfile, CharacterConfigStore, IBotInstanceRuntime> _runtimeFactory;
    private readonly ConcurrentDictionary<string, BotInstance> _instances = new(StringComparer.OrdinalIgnoreCase);

    private BotManagerManifest _manifest = new();
    private bool _disposed;

    public event Action<BotRuntimeSnapshot> InstanceChanged;
    public event Action<CharacterLogEntry> LogAdded;
    public event Action CollectionChanged;

    public BotManager(
        string configurationsRoot,
        string userDirectory,
        Func<CharacterProfile, CharacterConfigStore, IBotInstanceRuntime> runtimeFactory = null
    )
    {
        _store = new CharacterConfigStore(configurationsRoot, userDirectory);
        _runtimeFactory = runtimeFactory ?? CreateDefaultRuntime;
    }

    public CharacterConfigStore Store => _store;

    public int MaxConcurrentInstances
    {
        get
        {
            lock (_manifestLock)
                return _manifest.MaxConcurrentInstances;
        }
    }

    public static IBotInstanceRuntime CreateDefaultRuntime(CharacterProfile profile, CharacterConfigStore store)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return profile.LaunchMode == BotLaunchMode.AttachCurrent ? new LocalBotRuntime() : new ProcessBotRuntime(store);
    }

    public void Load()
    {
        ThrowIfDisposed();

        var manifest = _store.LoadManifest(out var warning);
        if (!string.IsNullOrEmpty(warning))
            Log.Warn($"[BotManager] {warning}");

        if (manifest.AutoMigrateLegacyProfiles)
        {
            var imported = _store.MigrateLegacyUserProfiles(manifest);
            if (imported > 0)
            {
                _store.SaveManifest(manifest);
                Log.Notify($"[BotManager] Imported {imported} legacy character profile(s).");
            }
        }

        lock (_manifestLock)
        {
            _manifest = manifest;
        }

        foreach (var old in _instances.Values.ToArray())
        {
            if (_instances.TryRemove(old.Id, out var removed))
                DisposeInstance(removed);
        }

        foreach (var profile in manifest.Characters)
        {
            RegisterInstanceInternal(profile);
        }

        CollectionChanged?.Invoke();
    }

    public void SetMaxConcurrentInstances(int limit)
    {
        ThrowIfDisposed();

        lock (_manifestLock)
        {
            _manifest.MaxConcurrentInstances = Math.Max(0, limit);
            _store.SaveManifest(_manifest);
        }

        CollectionChanged?.Invoke();
    }

    public int ImportLegacyProfiles()
    {
        ThrowIfDisposed();

        List<CharacterProfile> newProfiles;
        int imported;
        lock (_manifestLock)
        {
            var existingIds = new HashSet<string>(
                _manifest.Characters.Select(c => c.Id),
                StringComparer.OrdinalIgnoreCase
            );
            imported = _store.MigrateLegacyUserProfiles(_manifest);
            if (imported == 0)
                return 0;

            _store.SaveManifest(_manifest);
            newProfiles = _manifest.Characters.Where(c => !existingIds.Contains(c.Id)).ToList();
        }

        foreach (var profile in newProfiles)
            RegisterInstanceInternal(profile);

        CollectionChanged?.Invoke();
        return imported;
    }

    public CharacterProfile AddCharacter(CharacterProfile profile, CharacterConfiguration initialConfiguration = null)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(profile);

        var copy = profile.Clone();
        if (string.IsNullOrWhiteSpace(copy.Id))
            copy.Id = Guid.NewGuid().ToString("N");

        CharacterProfileValidator.ValidateProfile(copy);

        var now = DateTime.UtcNow;
        copy.SchemaVersion = CharacterProfile.CurrentSchemaVersion;
        copy.CreatedUtc = now;
        copy.ModifiedUtc = now;

        var config =
            initialConfiguration?.DeepClone()
            ?? new CharacterConfiguration
            {
                CharacterId = copy.Id,
                ModifiedUtc = now,
                Settings = new PlayerConfig.PlayerConfigProfile(),
            };
        config.CharacterId = copy.Id;

        lock (_manifestLock)
        {
            if (_instances.ContainsKey(copy.Id))
                throw new InvalidOperationException($"A character with ID '{copy.Id}' already exists.");

            _store.SaveConfiguration(copy.Id, config);
            _manifest.Characters.Add(copy.Clone());
            _store.SaveManifest(_manifest);
        }

        RegisterInstanceInternal(copy);
        CollectionChanged?.Invoke();
        return copy.Clone();
    }

    /// <summary>
    /// Registers or refreshes the character currently logged into this OasisBot process
    /// using <see cref="BotLaunchMode.AttachCurrent" />.
    /// </summary>
    public CharacterProfile RegisterCurrentCharacter(
        string characterName,
        string serverName,
        string profileName,
        string botbaseName = null,
        PlayerConfig.PlayerConfigProfile currentSettings = null
    )
    {
        ThrowIfDisposed();

        if (string.IsNullOrWhiteSpace(characterName))
            throw new ArgumentException("Character name is required.", nameof(characterName));

        var resolvedServer = string.IsNullOrWhiteSpace(serverName) ? "Unknown" : serverName.Trim();
        var resolvedProfile = string.IsNullOrWhiteSpace(profileName) ? "Default" : profileName.Trim();

        CharacterProfile existing;
        lock (_manifestLock)
        {
            existing = _manifest.Characters.FirstOrDefault(c =>
                string.Equals(c.CharacterName, characterName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.ServerName, resolvedServer, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.ProfileName, resolvedProfile, StringComparison.OrdinalIgnoreCase)
            );
        }

        if (existing != null)
        {
            var updated = existing.Clone();
            updated.LaunchMode = BotLaunchMode.AttachCurrent;
            if (!string.IsNullOrWhiteSpace(botbaseName))
                updated.BotbaseName = botbaseName;

            var saved = UpdateCharacterDetails(updated);

            // The live session is authoritative for this character: refresh the isolated
            // configuration so the Bot Manager window and Start/Restart read current values.
            TrySyncLiveSettings(saved.Id, currentSettings);

            if (_instances.TryGetValue(saved.Id, out var inst))
                inst.PollStatus();

            return saved;
        }

        var profile = new CharacterProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            CharacterName = characterName.Trim(),
            ServerName = resolvedServer,
            ProfileName = resolvedProfile,
            BotbaseName = string.IsNullOrWhiteSpace(botbaseName) ? "RSBot.Training" : botbaseName,
            LaunchMode = BotLaunchMode.AttachCurrent,
            Notes = "Registered from active OasisBot session",
        };

        var config = new CharacterConfiguration
        {
            CharacterId = profile.Id,
            Settings = CharacterConfiguration.CloneSettings(currentSettings),
        };

        var created = AddCharacter(profile, config);
        if (_instances.TryGetValue(created.Id, out var createdInstance))
            createdInstance.PollStatus();

        return created;
    }

    public CharacterProfile UpdateCharacterDetails(CharacterProfile updated)
    {
        ThrowIfDisposed();
        CharacterProfileValidator.ValidateProfile(updated);

        var copy = updated.Clone();
        copy.SchemaVersion = CharacterProfile.CurrentSchemaVersion;
        copy.ModifiedUtc = DateTime.UtcNow;

        bool modeChanged = false;
        lock (_manifestLock)
        {
            var index = _manifest.Characters.FindIndex(c =>
                string.Equals(c.Id, copy.Id, StringComparison.OrdinalIgnoreCase)
            );
            if (index < 0)
                throw new KeyNotFoundException($"Character '{copy.Id}' was not found.");

            modeChanged = _manifest.Characters[index].LaunchMode != copy.LaunchMode;
            copy.CreatedUtc = _manifest.Characters[index].CreatedUtc;
            _manifest.Characters[index] = copy.Clone();
            _store.SaveManifest(_manifest);
        }

        if (_instances.TryGetValue(copy.Id, out var existingInstance))
        {
            if (modeChanged && !existingInstance.IsActive)
            {
                if (_instances.TryRemove(copy.Id, out var oldInstance))
                    DisposeInstance(oldInstance);

                RegisterInstanceInternal(copy);
            }
            else
            {
                existingInstance.UpdateProfile(copy);
            }
        }
        else
        {
            RegisterInstanceInternal(copy);
        }

        CollectionChanged?.Invoke();
        return copy.Clone();
    }

    public async Task<bool> RemoveCharacterAsync(string characterId, CancellationToken token = default)
    {
        ThrowIfDisposed();

        if (!CharacterProfileValidator.IsValidCharacterId(characterId))
            return false;

        if (_instances.TryRemove(characterId, out var instance))
        {
            if (instance.IsActive)
                await instance.StopAsync(token).ConfigureAwait(false);

            DisposeInstance(instance);
        }

        bool removed;
        lock (_manifestLock)
        {
            var index = _manifest.Characters.FindIndex(c =>
                string.Equals(c.Id, characterId, StringComparison.OrdinalIgnoreCase)
            );
            if (index < 0)
                removed = false;
            else
            {
                _manifest.Characters.RemoveAt(index);
                _store.SaveManifest(_manifest);
                removed = true;
            }
        }

        _store.DeleteConfiguration(characterId);
        CollectionChanged?.Invoke();
        return removed;
    }

    public CharacterConfiguration GetConfiguration(string characterId)
    {
        ThrowIfDisposed();

        // Keep the three configuration states aligned: for the character bound to this live
        // session, the values the running bot is using win over a possibly stale store copy.
        SyncConfigurationFromLiveSession(characterId);

        var config = _store.LoadConfiguration(characterId, out var warning);
        if (!string.IsNullOrEmpty(warning))
            Log.Warn($"[BotManager] {warning}");

        return config.DeepClone();
    }

    /// <summary>
    /// Mirrors the running session's <see cref="PlayerConfig" /> into the isolated configuration of
    /// the matching AttachCurrent character so the configuration window and Start/Restart always
    /// read what the live bot is actually using. Returns true when the stored configuration was
    /// refreshed. No-op when no character is logged into this OasisBot window.
    /// </summary>
    public bool SyncConfigurationFromLiveSession(string characterId)
    {
        ThrowIfDisposed();

        if (Game.Player == null || string.IsNullOrWhiteSpace(Game.Player.Name))
            return false;

        if (!CharacterProfileValidator.IsValidCharacterId(characterId))
            return false;

        CharacterProfile profile;
        lock (_manifestLock)
        {
            profile = _manifest
                .Characters.FirstOrDefault(c => string.Equals(c.Id, characterId, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }

        if (profile == null || profile.LaunchMode != BotLaunchMode.AttachCurrent)
            return false;

        if (
            !string.Equals(profile.CharacterName, Game.Player.Name, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(profile.ServerName, Game.JoinedServer, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(profile.ProfileName, ProfileManager.SelectedProfile, StringComparison.OrdinalIgnoreCase)
        )
            return false;

        return TrySyncLiveSettings(profile.Id, PlayerConfig.Profile);
    }

    /// <summary>
    /// Writes <paramref name="liveSettings" /> into the character's isolated configuration when it
    /// actually differs, refreshing the instance cache. Used by the live-session sync paths.
    /// </summary>
    private bool TrySyncLiveSettings(string characterId, PlayerConfig.PlayerConfigProfile liveSettings)
    {
        if (liveSettings == null || !CharacterProfileValidator.IsValidCharacterId(characterId))
            return false;

        var settings = CharacterConfiguration.CloneSettings(liveSettings);
        lock (_configWriteLock)
        {
            var config = _store.LoadConfiguration(characterId, out var warning);
            if (!string.IsNullOrEmpty(warning))
                Log.Warn($"[BotManager] {warning}");

            if (CharacterConfiguration.SettingsEqual(config.Settings, settings))
                return false;

            config.Settings = settings;
            config.CharacterId = characterId;
            _store.SaveConfiguration(characterId, config);

            if (_instances.TryGetValue(characterId, out var instance))
                instance.SetCachedConfiguration(config);

            Log.Debug($"[BotManager] Refreshed isolated configuration for '{characterId}' from the live session.");
            return true;
        }
    }

    public void SaveConfiguration(string characterId, CharacterConfiguration configuration, bool syncLegacyFile = true)
    {
        var persisted = PersistConfiguration(characterId, configuration, syncLegacyFile);
        ScheduleConfigReload(persisted.Instance);
    }

    /// <summary>
    /// Persists the configuration and, unlike <see cref="SaveConfiguration" />, awaits the push to a
    /// running remote instance so callers can report whether the settings actually reached the bot.
    /// </summary>
    public async Task<CharacterConfigSaveOutcome> SaveConfigurationAsync(
        string characterId,
        CharacterConfiguration configuration,
        bool syncLegacyFile = true,
        CancellationToken token = default
    )
    {
        var persisted = PersistConfiguration(characterId, configuration, syncLegacyFile);

        var instance = persisted.Instance;
        var reloadAttempted = false;
        var reloadSucceeded = false;
        var errorMessage = string.Empty;
        var status = instance?.CurrentStatus ?? BotInstanceStatus.Stopped;

        if (instance != null && instance.IsActive && !instance.IsCurrentProcess)
        {
            reloadAttempted = true;
            var reload = await instance.ReloadConfigAsync(token).ConfigureAwait(false);
            reloadSucceeded = reload.Success;
            errorMessage = reload.ErrorMessage ?? string.Empty;
            status = reload.Status;

            // A rejected reload must never read as success, even when the runtime omitted details.
            if (!reloadSucceeded && string.IsNullOrWhiteSpace(errorMessage))
                errorMessage = "The instance did not confirm the configuration reload.";
        }

        return new CharacterConfigSaveOutcome
        {
            // Failure is determined by the reload result itself; the normalization above
            // guarantees every failure carries a non-empty message for the caller to show.
            Success = !reloadAttempted || reloadSucceeded,
            ErrorMessage = errorMessage,
            AppliedToLiveSession = persisted.AppliedToLiveSession,
            ReloadAttempted = reloadAttempted,
            ReloadSucceeded = reloadSucceeded,
            Status = status,
        };
    }

    private sealed class PersistedConfiguration
    {
        public BotInstance Instance { get; init; }
        public bool AppliedToLiveSession { get; init; }
    }

    /// <summary>
    /// Shared persistence core: isolated JSON, legacy mirror, live-session apply and instance cache.
    /// </summary>
    private PersistedConfiguration PersistConfiguration(
        string characterId,
        CharacterConfiguration configuration,
        bool syncLegacyFile
    )
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(configuration);

        CharacterProfile profile;
        lock (_manifestLock)
        {
            profile = _manifest
                .Characters.FirstOrDefault(c => string.Equals(c.Id, characterId, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }

        if (profile == null)
            throw new KeyNotFoundException($"Character '{characterId}' was not found.");

        lock (_configWriteLock)
        {
            _store.SaveConfiguration(characterId, configuration);

            if (syncLegacyFile)
                _store.SyncToLegacyPlayerConfig(profile, configuration);

            var appliedToLiveSession =
                profile.LaunchMode == BotLaunchMode.AttachCurrent
                && Game.Player != null
                && string.Equals(Game.Player.Name, profile.CharacterName, StringComparison.OrdinalIgnoreCase);

            if (appliedToLiveSession)
            {
                PlayerConfig.ApplyProfile(
                    CharacterConfiguration.CloneSettings(configuration.Settings),
                    profile.CharacterName
                );
            }

            _instances.TryGetValue(characterId, out var instance);
            if (instance != null)
            {
                instance.SetCachedConfiguration(configuration);
                instance.AppendLog(LogLevel.Notify, "Configuration saved.");
            }

            return new PersistedConfiguration { Instance = instance, AppliedToLiveSession = appliedToLiveSession };
        }
    }

    /// <summary>
    /// Fire-and-forget push used by the synchronous save path (batch operations); failures are
    /// logged into the character log.
    /// </summary>
    private void ScheduleConfigReload(BotInstance instance)
    {
        if (instance == null || !instance.IsActive || instance.IsCurrentProcess)
            return;

        _ = instance
            .ReloadConfigAsync(CancellationToken.None)
            .ContinueWith(
                t =>
                {
                    if (t.IsFaulted && t.Exception != null)
                    {
                        instance.AppendLog(
                            LogLevel.Warning,
                            $"Config reload faulted: {t.Exception.GetBaseException().Message}"
                        );
                    }
                    else if (t.IsCompletedSuccessfully && !t.Result.Success)
                    {
                        instance.AppendLog(LogLevel.Warning, $"Config reload failed: {t.Result.ErrorMessage}");
                    }
                },
                TaskScheduler.Default
            );
    }

    public Task<BotOperationResult> ReloadInstanceConfigAsync(string characterId, CancellationToken token = default)
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
        {
            var notFound = BotOperationResult.Fail(
                characterId,
                string.Empty,
                BotInstanceStatus.Error,
                "Character not found."
            );
            return Task.FromResult(notFound);
        }

        return instance.ReloadConfigAsync(token);
    }

    public CharacterProfile GetProfile(string characterId)
    {
        lock (_manifestLock)
        {
            return _manifest
                .Characters.FirstOrDefault(c => string.Equals(c.Id, characterId, StringComparison.OrdinalIgnoreCase))
                ?.Clone();
        }
    }

    public async Task<BotOperationResult> StartInstanceAsync(string characterId, CancellationToken token = default)
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
            return BotOperationResult.Fail(characterId, string.Empty, BotInstanceStatus.Error, "Character not found.");

        var profile = instance.GetProfileCopy();
        var identityKey = CharacterConfigStore.BuildIdentityKey(profile);
        var reserved = false;

        if (!instance.IsActive)
        {
            lock (_launchLock)
            {
                if (_reservedLaunchKeys.Contains(identityKey) || HasDuplicateActiveInstance(instance, profile))
                {
                    var label = $"{profile.CharacterName} ({profile.ServerName}/{profile.ProfileName})";
                    var dupMessage = $"Duplicate launch blocked: {label} is already active.";
                    instance.AppendLog(LogLevel.Warning, dupMessage);
                    return BotOperationResult.Fail(
                        characterId,
                        profile.CharacterName,
                        instance.CurrentStatus,
                        dupMessage
                    );
                }

                var limit = MaxConcurrentInstances;
                if (limit > 0)
                {
                    var activeCount = _instances.Values.Count(i => i.IsActive || _reservedInstanceIds.Contains(i.Id));
                    if (activeCount >= limit)
                    {
                        var message = $"Concurrent instance limit reached ({limit}).";
                        instance.AppendLog(LogLevel.Warning, message);
                        return BotOperationResult.Fail(
                            characterId,
                            profile.CharacterName,
                            instance.CurrentStatus,
                            message
                        );
                    }
                }

                _reservedLaunchKeys.Add(identityKey);
                _reservedInstanceIds.Add(instance.Id);
                reserved = true;
            }
        }

        try
        {
            var config = GetConfiguration(characterId);
            var startResult = await instance.StartAsync(config, token).ConfigureAwait(false);
            if (startResult.Success)
                await ReconcileStartedConfigurationAsync(instance, config).ConfigureAwait(false);
            return startResult;
        }
        finally
        {
            if (reserved)
            {
                lock (_launchLock)
                {
                    _reservedLaunchKeys.Remove(identityKey);
                    _reservedInstanceIds.Remove(instance.Id);
                }
            }
        }
    }

    /// <summary>
    /// Closes the window where a configuration save lands while a start/restart is already in
    /// flight: the start consumed a configuration read before the save, so compare the store
    /// against what the instance actually started with and push a reload when they diverged.
    /// </summary>
    private async Task ReconcileStartedConfigurationAsync(BotInstance instance, CharacterConfiguration startedWith)
    {
        if (instance == null || instance.IsCurrentProcess || !instance.IsActive)
            return;

        try
        {
            var current = GetConfiguration(instance.Id);
            if (CharacterConfiguration.SettingsEqual(current.Settings, startedWith?.Settings))
                return;

            var reload = await instance.ReloadConfigAsync(CancellationToken.None).ConfigureAwait(false);
            instance.AppendLog(
                reload.Success ? LogLevel.Notify : LogLevel.Warning,
                reload.Success
                    ? "Applied configuration saved while the instance was starting."
                    : $"Post-start configuration reconcile failed: {reload.ErrorMessage}"
            );
        }
        catch (Exception ex)
        {
            instance.AppendLog(LogLevel.Warning, $"Post-start configuration reconcile failed: {ex.Message}");
        }
    }

    public async Task<BotOperationResult> StopInstanceAsync(string characterId, CancellationToken token = default)
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
        {
            return BotOperationResult.Fail(
                characterId,
                string.Empty,
                BotInstanceStatus.Stopped,
                "Character not found."
            );
        }

        return await instance.StopAsync(token).ConfigureAwait(false);
    }

    public async Task<BotOperationResult> PauseInstanceAsync(string characterId, CancellationToken token = default)
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
            return BotOperationResult.Fail(characterId, string.Empty, BotInstanceStatus.Error, "Character not found.");

        return await instance.PauseAsync(token).ConfigureAwait(false);
    }

    public async Task<BotOperationResult> ResumeInstanceAsync(string characterId, CancellationToken token = default)
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
            return BotOperationResult.Fail(characterId, string.Empty, BotInstanceStatus.Error, "Character not found.");

        return await instance.ResumeAsync(token).ConfigureAwait(false);
    }

    public async Task<BotOperationResult> RestartInstanceAsync(string characterId, CancellationToken token = default)
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
            return BotOperationResult.Fail(characterId, string.Empty, BotInstanceStatus.Error, "Character not found.");

        var profile = instance.GetProfileCopy();
        if (!instance.IsActive && HasDuplicateActiveInstance(instance, profile))
        {
            var label = $"{profile.CharacterName} ({profile.ServerName}/{profile.ProfileName})";
            var dupMessage = $"Duplicate restart blocked: {label} is already active.";
            instance.AppendLog(LogLevel.Warning, dupMessage);
            return BotOperationResult.Fail(characterId, profile.CharacterName, instance.CurrentStatus, dupMessage);
        }

        var config = GetConfiguration(characterId);
        var restartResult = await instance.RestartAsync(config, token).ConfigureAwait(false);
        if (restartResult.Success)
            await ReconcileStartedConfigurationAsync(instance, config).ConfigureAwait(false);
        return restartResult;
    }

    public async Task<IReadOnlyList<BotOperationResult>> StartAllAsync(CancellationToken token = default)
    {
        ThrowIfDisposed();

        var snapshotIds = _instances.Values.Select(i => i.Id).ToArray();
        var results = new List<BotOperationResult>(snapshotIds.Length);

        foreach (var id in snapshotIds)
        {
            if (token.IsCancellationRequested)
                break;

            try
            {
                results.Add(await StartInstanceAsync(id, token).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                results.Add(BotOperationResult.Fail(id, string.Empty, BotInstanceStatus.Error, ex.Message));
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<BotOperationResult>> StopAllAsync(CancellationToken token = default)
    {
        ThrowIfDisposed();

        var tasks = _instances
            .Values.ToArray()
            .Select(async inst =>
            {
                try
                {
                    return await inst.StopAsync(token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    return BotOperationResult.Fail(
                        inst.Id,
                        inst.GetProfileCopy().CharacterName,
                        BotInstanceStatus.Error,
                        ex.Message
                    );
                }
            });

        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<BotOperationResult>> StartManyAsync(
        IEnumerable<string> characterIds,
        CancellationToken token = default
    ) => ExecuteBatchSequentialAsync(characterIds, StartInstanceAsync, token);

    public Task<IReadOnlyList<BotOperationResult>> StopManyAsync(
        IEnumerable<string> characterIds,
        CancellationToken token = default
    ) => ExecuteBatchParallelAsync(characterIds, StopInstanceAsync, token);

    public Task<IReadOnlyList<BotOperationResult>> PauseManyAsync(
        IEnumerable<string> characterIds,
        CancellationToken token = default
    ) => ExecuteBatchParallelAsync(characterIds, PauseInstanceAsync, token);

    public Task<IReadOnlyList<BotOperationResult>> ResumeManyAsync(
        IEnumerable<string> characterIds,
        CancellationToken token = default
    ) => ExecuteBatchParallelAsync(characterIds, ResumeInstanceAsync, token);

    public Task<IReadOnlyList<BotOperationResult>> RestartManyAsync(
        IEnumerable<string> characterIds,
        CancellationToken token = default
    ) => ExecuteBatchSequentialAsync(characterIds, RestartInstanceAsync, token);

    public async Task<IReadOnlyList<BotOperationResult>> StartEligibleAsync(
        bool autoStartOnly = false,
        CancellationToken token = default
    )
    {
        ThrowIfDisposed();

        var eligibleIds = _instances
            .Values.Where(i => !i.IsActive)
            .Select(i => i.GetProfileCopy())
            .Where(p => !autoStartOnly || p.AutoStart)
            .OrderByDescending(p => p.AutoStart)
            .ThenBy(p => p.CharacterName, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Id)
            .ToArray();

        return await StartManyAsync(eligibleIds, token).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BotOperationResult>> ApplyConfigurationToManyAsync(
        IEnumerable<string> targetIds,
        CharacterConfiguration sourceConfiguration,
        bool includeTrainingAreas = false,
        CancellationToken token = default
    )
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(targetIds);
        ArgumentNullException.ThrowIfNull(sourceConfiguration);

        var results = new List<BotOperationResult>();
        var distinctIds = targetIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var id in distinctIds)
        {
            if (token.IsCancellationRequested)
                break;

            var profile = GetProfile(id);
            if (profile == null)
            {
                results.Add(BotOperationResult.Fail(id, string.Empty, BotInstanceStatus.Error, "Not found."));
                continue;
            }

            try
            {
                var targetConfig = GetConfiguration(id);
                var existingAreas = targetConfig.Settings?.Training?.Areas;
                var clonedSettings = CharacterConfiguration.CloneSettings(sourceConfiguration.Settings);
                if (!includeTrainingAreas && existingAreas != null)
                    clonedSettings.Training.Areas = existingAreas;

                targetConfig.Settings = clonedSettings;
                targetConfig.CharacterId = id;

                // Await the push to running instances so a failed reload shows up in the batch
                // results instead of succeeding silently with only a character-log warning.
                var outcome = await SaveConfigurationAsync(id, targetConfig, syncLegacyFile: true, token: token);
                if (!outcome.Success)
                {
                    results.Add(
                        BotOperationResult.Fail(
                            id,
                            profile.CharacterName,
                            outcome.Status,
                            $"Saved, but the configuration reload failed: {outcome.ErrorMessage}"
                        )
                    );
                }
                else
                {
                    var status = GetSnapshot(id)?.Status ?? BotInstanceStatus.Stopped;
                    results.Add(BotOperationResult.Ok(id, profile.CharacterName, status));
                }
            }
            catch (Exception ex)
            {
                var status = GetSnapshot(id)?.Status ?? BotInstanceStatus.Error;
                results.Add(BotOperationResult.Fail(id, profile.CharacterName, status, ex.Message));
            }
        }

        return results;
    }

    public Task<Ipc.IpcLiveGameDataPayload> GetLiveGameDataAsync(string characterId, CancellationToken token = default)
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
        {
            return Task.FromResult(
                new Ipc.IpcLiveGameDataPayload
                {
                    HasLiveSession = false,
                    DataSourceMessage = "Character instance was not found.",
                }
            );
        }

        return instance.GetLiveGameDataAsync(token);
    }

    public Task<Ipc.IpcPartyMatchingPayload> RequestPartyMatchingListAsync(
        string characterId,
        byte page,
        CancellationToken token = default
    )
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
        {
            return Task.FromResult(
                new Ipc.IpcPartyMatchingPayload { Success = false, Message = "Character instance was not found." }
            );
        }

        return instance.RequestPartyMatchingListAsync(page, token);
    }

    public Task<Ipc.IpcAckPayload> MoveToAsync(
        string characterId,
        Ipc.IpcMoveToPayload target,
        CancellationToken token = default
    )
    {
        ThrowIfDisposed();

        if (!_instances.TryGetValue(characterId, out var instance))
        {
            return Task.FromResult(
                new Ipc.IpcAckPayload { Success = false, Message = "Character instance was not found." }
            );
        }

        return instance.MoveToAsync(target, token);
    }

    private async Task<IReadOnlyList<BotOperationResult>> ExecuteBatchSequentialAsync(
        IEnumerable<string> characterIds,
        Func<string, CancellationToken, Task<BotOperationResult>> operation,
        CancellationToken token
    )
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(characterIds);

        var distinctIds = characterIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var results = new List<BotOperationResult>(distinctIds.Length);

        foreach (var id in distinctIds)
        {
            if (token.IsCancellationRequested)
                break;

            try
            {
                results.Add(await operation(id, token).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                var name = GetProfile(id)?.CharacterName ?? string.Empty;
                results.Add(BotOperationResult.Fail(id, name, BotInstanceStatus.Error, ex.Message));
            }
        }

        return results;
    }

    private async Task<IReadOnlyList<BotOperationResult>> ExecuteBatchParallelAsync(
        IEnumerable<string> characterIds,
        Func<string, CancellationToken, Task<BotOperationResult>> operation,
        CancellationToken token
    )
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(characterIds);

        var distinctIds = characterIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var tasks = distinctIds.Select(async id =>
        {
            try
            {
                return await operation(id, token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var name = GetProfile(id)?.CharacterName ?? string.Empty;
                return BotOperationResult.Fail(id, name, BotInstanceStatus.Error, ex.Message);
            }
        });

        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public IReadOnlyList<BotRuntimeSnapshot> RefreshStatuses()
    {
        if (_disposed)
            return Array.Empty<BotRuntimeSnapshot>();

        return _instances
            .Values.Select(i => i.PollStatus())
            .OrderBy(s => s.ServerName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<BotRuntimeSnapshot> GetSnapshots()
    {
        return _instances
            .Values.Select(i => i.GetSnapshot())
            .OrderBy(s => s.ServerName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public BotRuntimeSnapshot GetSnapshot(string characterId) =>
        _instances.TryGetValue(characterId, out var instance) ? instance.GetSnapshot() : null;

    public IReadOnlyList<CharacterLogEntry> GetLogs(string characterId) =>
        _instances.TryGetValue(characterId, out var instance) ? instance.GetLogs() : Array.Empty<CharacterLogEntry>();

    public void ClearLogs(string characterId)
    {
        if (_instances.TryGetValue(characterId, out var instance))
            instance.ClearLogs();
    }

    public int GetActiveChildProcessCount() => _instances.Values.Count(i => !i.IsCurrentProcess && i.IsActive);

    public BotManagerSummary GetSummary()
    {
        var snapshots = GetSnapshots();
        return new BotManagerSummary
        {
            TotalCount = snapshots.Count,
            RunningCount = snapshots.Count(s => s.Status == BotInstanceStatus.Running),
            HuntingCount = snapshots.Count(s => s.Stage == BotHealthStage.Hunting),
            PausedCount = snapshots.Count(s => s.Status == BotInstanceStatus.Paused),
            ErrorCount = snapshots.Count(s => s.Status == BotInstanceStatus.Error),
            DisconnectedCount = snapshots.Count(s => s.Status == BotInstanceStatus.Disconnected),
            StoppedCount = snapshots.Count(s => s.Status == BotInstanceStatus.Stopped),
            ActiveCount = snapshots.Count(s =>
                s.Status
                    is BotInstanceStatus.Starting
                        or BotInstanceStatus.Running
                        or BotInstanceStatus.Pausing
                        or BotInstanceStatus.Paused
                        or BotInstanceStatus.Restarting
            ),
            IpcConnectedCount = snapshots.Count(s => s.IpcConnected && !s.IsCurrentProcess),
            MaxConcurrentInstances = MaxConcurrentInstances,
            TotalMemoryBytes = snapshots.Sum(s => s.MemoryBytes),
            AvgIpcLatencyMs = ComputeAverageLatency(snapshots),
        };
    }

    private static double ComputeAverageLatency(IReadOnlyList<BotRuntimeSnapshot> snapshots)
    {
        var samples = snapshots.Where(s => s.IpcConnected && s.IpcLatencyMs > 0).ToArray();
        return samples.Length == 0 ? 0 : samples.Average(s => s.IpcLatencyMs);
    }

    public bool HasShutdownTargets(bool stopChildProcesses) =>
        _instances.Values.Any(instance => ShouldShutdownInstance(instance, stopChildProcesses));

    public async Task ShutdownAllAsync(bool stopChildProcesses, CancellationToken token = default)
    {
        var targets = _instances
            .Values.ToArray()
            .Where(instance => ShouldShutdownInstance(instance, stopChildProcesses))
            .ToArray();

        if (targets.Length == 0)
            return;

        var tasks = targets.Select(async instance =>
        {
            try
            {
                await instance.StopAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Debug($"[BotManager] Shutdown error for '{instance.Id}': {ex.Message}");
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static bool ShouldShutdownInstance(BotInstance instance, bool stopChildProcesses) =>
        (instance.IsCurrentProcess || stopChildProcesses) && instance.IsActive;

    private bool HasDuplicateActiveInstance(BotInstance target, CharacterProfile profile)
    {
        foreach (var other in _instances.Values)
        {
            if (ReferenceEquals(other, target) || !other.IsActive)
                continue;

            var otherProfile = other.GetProfileCopy();
            if (
                string.Equals(otherProfile.CharacterName, profile.CharacterName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(otherProfile.ServerName, profile.ServerName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(otherProfile.ProfileName, profile.ProfileName, StringComparison.OrdinalIgnoreCase)
            )
                return true;
        }

        return false;
    }

    private void RegisterInstanceInternal(CharacterProfile profile)
    {
        var runtime = _runtimeFactory(profile.Clone(), _store);
        var instance = new BotInstance(profile, runtime);
        instance.SnapshotChanged += OnInstanceSnapshotChanged;
        instance.LogAdded += OnInstanceLogAdded;
        instance.ProfileMetadataChanged += OnInstanceProfileMetadataChanged;

        if (!_instances.TryAdd(profile.Id, instance))
            DisposeInstance(instance);
    }

    private void DisposeInstance(BotInstance instance)
    {
        instance.SnapshotChanged -= OnInstanceSnapshotChanged;
        instance.LogAdded -= OnInstanceLogAdded;
        instance.ProfileMetadataChanged -= OnInstanceProfileMetadataChanged;
        instance.Dispose();
    }

    private void OnInstanceSnapshotChanged(BotRuntimeSnapshot snapshot) => InstanceChanged?.Invoke(snapshot);

    private void OnInstanceLogAdded(CharacterLogEntry entry) => LogAdded?.Invoke(entry);

    /// <summary>
    /// Handles telemetry-driven profile corrections (currently the real server name discovered
    /// after login): persists the manifest, re-syncs the legacy configuration under the corrected
    /// identity, and pushes a config reload to a running child instance so the Bot Manager
    /// configuration keeps reaching the actual bot runtime.
    /// </summary>
    private void OnInstanceProfileMetadataChanged(CharacterProfile updated)
    {
        if (_disposed || updated == null)
            return;

        try
        {
            UpdateCharacterDetails(updated);
        }
        catch (Exception ex)
        {
            Log.Warn($"[BotManager] Failed to persist corrected profile metadata: {ex.Message}");
            return;
        }

        try
        {
            lock (_configWriteLock)
            {
                var config = _store.LoadConfiguration(updated.Id, out var warning);
                if (!string.IsNullOrEmpty(warning))
                    Log.Warn($"[BotManager] {warning}");

                _store.SyncToLegacyPlayerConfig(updated, config);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[BotManager] Failed to re-sync legacy configuration after metadata correction: {ex.Message}");
        }

        if (_instances.TryGetValue(updated.Id, out var instance))
        {
            instance.AppendLog(
                LogLevel.Notify,
                $"Server metadata corrected to '{updated.ServerName}'; configuration re-synced."
            );
            ScheduleConfigReload(instance);
        }

        CollectionChanged?.Invoke();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var instance in _instances.Values.ToArray())
        {
            if (_instances.TryRemove(instance.Id, out var removed))
                DisposeInstance(removed);
        }
    }
}
