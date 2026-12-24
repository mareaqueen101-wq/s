using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Manages the isolated lifecycle, granular telemetry snapshot, error state, cancellation token,
/// bounded automatic restart policy, and log buffer for a single managed character.
/// </summary>
public sealed class BotInstance : IDisposable
{
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly CharacterLogBuffer _logs = new();
    private readonly IBotInstanceRuntime _runtime;

    private CharacterProfile _profile;
    private CharacterConfiguration _lastConfiguration;
    private BotInstanceStatus _status = BotInstanceStatus.Stopped;
    private BotHealthStage _stage = BotHealthStage.Stopped;
    private bool _processRunning;
    private bool _botInitialized;
    private bool _clientConnected;
    private bool _characterLoggedIn;
    private bool _botRunning;
    private bool _botPaused;
    private bool _ipcConnected;
    private string _ipcStatus = "Disconnected";
    private DateTime? _lastHeartbeatUtc;
    private CancellationTokenSource _runTokenSource;
    private CancellationTokenSource _restartCts;
    private DateTime? _startedAtUtc;
    private DateTime? _healthySinceUtc;
    private DateTime _lastUpdatedUtc = DateTime.UtcNow;
    private string _lastError = string.Empty;
    private int _processId;
    private long _memoryBytes;
    private double _ipcLatencyMs;
    private ushort _regionId;
    private float _posX;
    private float _posY;
    private float _posZ;
    private bool _isDead;
    private bool _isTeleporting;
    private string _activityState = string.Empty;
    private string _areaName = string.Empty;
    private int _level;
    private int _health;
    private int _maxHealth;
    private int _mana;
    private int _maxMana;
    private int _restartAttempts;
    private bool _manualStopRequested;
    private bool _restartScheduled;
    private bool _restartLimitLogged;
    private bool _disposed;

    public event Action<BotRuntimeSnapshot> SnapshotChanged;
    public event Action<CharacterLogEntry> LogAdded;

    /// <summary>
    /// Raised when telemetry proves part of the profile metadata wrong (currently the real
    /// server name), carrying an updated profile copy for the manager to persist.
    /// </summary>
    public event Action<CharacterProfile> ProfileMetadataChanged;

    public BotInstance(CharacterProfile profile, IBotInstanceRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(runtime);

        _profile = profile.Clone();
        _runtime = runtime;
        _runtime.LogEmitted += OnRuntimeLog;
    }

    public string Id
    {
        get
        {
            lock (_stateLock)
                return _profile.Id;
        }
    }

    public bool IsCurrentProcess => _runtime.IsCurrentProcess;
    public bool SupportsPause => _runtime.SupportsPause;

    public CharacterProfile GetProfileCopy()
    {
        lock (_stateLock)
            return _profile.Clone();
    }

    public void UpdateProfile(CharacterProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_stateLock)
            _profile = profile.Clone();

        RaiseSnapshotChanged();
    }

    public void SetCachedConfiguration(CharacterConfiguration configuration)
    {
        if (configuration == null)
            return;

        lock (_stateLock)
            _lastConfiguration = configuration.DeepClone();
    }

    public BotInstanceStatus CurrentStatus
    {
        get
        {
            lock (_stateLock)
                return _status;
        }
    }

    public bool IsActive
    {
        get
        {
            lock (_stateLock)
                return _status
                    is BotInstanceStatus.Starting
                        or BotInstanceStatus.Running
                        or BotInstanceStatus.Pausing
                        or BotInstanceStatus.Paused
                        or BotInstanceStatus.Restarting;
        }
    }

    public Task<BotOperationResult> StartAsync(CharacterConfiguration configuration, CancellationToken callerToken) =>
        StartInternalAsync(configuration, resetRestartCount: true, callerToken);

    private async Task<BotOperationResult> StartInternalAsync(
        CharacterConfiguration configuration,
        bool resetRestartCount,
        CancellationToken callerToken
    )
    {
        if (_disposed)
            return BotOperationResult.Fail(Id, GetCharacterName(), BotInstanceStatus.Error, "Instance is disposed.");

        await _lifecycleLock.WaitAsync(callerToken).ConfigureAwait(false);
        try
        {
            lock (_stateLock)
            {
                CancelPendingRestartLocked();
                _manualStopRequested = false;
                if (resetRestartCount)
                {
                    _restartAttempts = 0;
                    _restartLimitLogged = false;
                }

                if (configuration != null)
                    _lastConfiguration = configuration.DeepClone();
            }

            if (IsActive)
                return BotOperationResult.Ok(Id, GetCharacterName(), CurrentStatus);

            SetState(BotInstanceStatus.Starting, BotHealthStage.Starting, clearError: true);
            var profile = GetProfileCopy();
            var configCopy = configuration?.DeepClone() ?? new CharacterConfiguration { CharacterId = profile.Id };

            ReplaceTokenSource(callerToken, out var linkedToken);
            await _runtime.StartAsync(profile, configCopy, linkedToken).ConfigureAwait(false);

            lock (_stateLock)
            {
                _status = BotInstanceStatus.Running;
                _stage = BotHealthStage.ProcessRunning;
                _processRunning = true;
                _startedAtUtc = DateTime.UtcNow;
                _healthySinceUtc = null;
                _lastError = string.Empty;
                _lastUpdatedUtc = DateTime.UtcNow;
            }

            AppendLog(LogLevel.Notify, $"Instance started ({profile.LaunchMode}).");
            ApplyPoll(safeOnlyActiveFields: false, allowAutoRestart: false);
            return BotOperationResult.Ok(profile.Id, profile.CharacterName, CurrentStatus);
        }
        catch (Exception ex)
        {
            RecordError($"Start failed: {ex.Message}");
            return BotOperationResult.Fail(Id, GetCharacterName(), BotInstanceStatus.Error, ex.Message);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task<BotOperationResult> StopAsync(CancellationToken callerToken)
    {
        if (_disposed)
            return BotOperationResult.Fail(Id, GetCharacterName(), BotInstanceStatus.Stopped, "Instance is disposed.");

        lock (_stateLock)
        {
            _manualStopRequested = true;
            CancelPendingRestartLocked();
        }

        await _lifecycleLock.WaitAsync(callerToken).ConfigureAwait(false);
        try
        {
            var current = CurrentStatus;
            if (current == BotInstanceStatus.Stopped)
                return BotOperationResult.Ok(Id, GetCharacterName(), current);

            SetState(BotInstanceStatus.Stopping, BotHealthStage.Stopped, clearError: false);
            CancelRunToken();
            await _runtime.StopAsync(callerToken).ConfigureAwait(false);

            lock (_stateLock)
            {
                _status = BotInstanceStatus.Stopped;
                _stage = BotHealthStage.Stopped;
                _processRunning = false;
                _botInitialized = false;
                _clientConnected = false;
                _characterLoggedIn = false;
                _botRunning = false;
                _botPaused = false;
                _ipcConnected = false;
                _ipcStatus = "Disconnected";
                _lastHeartbeatUtc = null;
                _startedAtUtc = null;
                _healthySinceUtc = null;
                _processId = 0;
                _memoryBytes = 0;
                _ipcLatencyMs = 0;
                _regionId = 0;
                _posX = 0f;
                _posY = 0f;
                _posZ = 0f;
                _isDead = false;
                _isTeleporting = false;
                _activityState = string.Empty;
                _areaName = string.Empty;
                _level = 0;
                _health = 0;
                _maxHealth = 0;
                _mana = 0;
                _maxMana = 0;
                _lastUpdatedUtc = DateTime.UtcNow;
            }

            AppendLog(LogLevel.Notify, "Instance stopped.");
            RaiseSnapshotChanged();
            return BotOperationResult.Ok(Id, GetCharacterName(), BotInstanceStatus.Stopped);
        }
        catch (Exception ex)
        {
            RecordError($"Stop failed: {ex.Message}");
            return BotOperationResult.Fail(Id, GetCharacterName(), BotInstanceStatus.Error, ex.Message);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task<BotOperationResult> PauseAsync(CancellationToken callerToken)
    {
        if (!SupportsPause)
        {
            var msg = "Pause is not supported without an active IPC connection or local runtime.";
            return BotOperationResult.Fail(Id, GetCharacterName(), CurrentStatus, msg);
        }

        await _lifecycleLock.WaitAsync(callerToken).ConfigureAwait(false);
        try
        {
            var current = CurrentStatus;
            if (current == BotInstanceStatus.Paused)
                return BotOperationResult.Ok(Id, GetCharacterName(), current);

            if (current != BotInstanceStatus.Running)
                return BotOperationResult.Fail(Id, GetCharacterName(), current, $"Cannot pause from state {current}.");

            SetState(BotInstanceStatus.Pausing, _stage, clearError: false);
            await _runtime.PauseAsync(callerToken).ConfigureAwait(false);

            lock (_stateLock)
            {
                _status = BotInstanceStatus.Paused;
                _stage = BotHealthStage.Paused;
                _botPaused = true;
                _lastUpdatedUtc = DateTime.UtcNow;
            }

            AppendLog(LogLevel.Notify, "Instance paused.");
            RaiseSnapshotChanged();
            return BotOperationResult.Ok(Id, GetCharacterName(), BotInstanceStatus.Paused);
        }
        catch (Exception ex)
        {
            RecordError($"Pause failed: {ex.Message}");
            return BotOperationResult.Fail(Id, GetCharacterName(), BotInstanceStatus.Error, ex.Message);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task<BotOperationResult> ResumeAsync(CancellationToken callerToken)
    {
        if (!SupportsPause)
        {
            var msg = "Resume is not supported without an active IPC connection or local runtime.";
            return BotOperationResult.Fail(Id, GetCharacterName(), CurrentStatus, msg);
        }

        await _lifecycleLock.WaitAsync(callerToken).ConfigureAwait(false);
        try
        {
            var current = CurrentStatus;
            if (current == BotInstanceStatus.Running)
                return BotOperationResult.Ok(Id, GetCharacterName(), current);

            if (current != BotInstanceStatus.Paused)
                return BotOperationResult.Fail(Id, GetCharacterName(), current, $"Cannot resume from state {current}.");

            await _runtime.ResumeAsync(callerToken).ConfigureAwait(false);

            lock (_stateLock)
            {
                _status = BotInstanceStatus.Running;
                _botPaused = false;
                _lastUpdatedUtc = DateTime.UtcNow;
            }

            AppendLog(LogLevel.Notify, "Instance resumed.");
            ApplyPoll(safeOnlyActiveFields: true, allowAutoRestart: false);
            return BotOperationResult.Ok(Id, GetCharacterName(), BotInstanceStatus.Running);
        }
        catch (Exception ex)
        {
            RecordError($"Resume failed: {ex.Message}");
            return BotOperationResult.Fail(Id, GetCharacterName(), BotInstanceStatus.Error, ex.Message);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task<BotOperationResult> ReloadConfigAsync(CancellationToken callerToken)
    {
        if (_disposed)
            return BotOperationResult.Fail(Id, GetCharacterName(), BotInstanceStatus.Error, "Instance is disposed.");

        try
        {
            // Serialize with start/stop/restart so a save-time reload can never race a lifecycle
            // transition (process spawn, shutdown) on the underlying runtime.
            await _lifecycleLock.WaitAsync(callerToken).ConfigureAwait(false);
            BotOperationResult result;
            try
            {
                result = await _runtime.ReloadConfigAsync(callerToken).ConfigureAwait(false);
            }
            finally
            {
                _lifecycleLock.Release();
            }

            ApplyPoll(safeOnlyActiveFields: true, allowAutoRestart: false);
            if (result.Success)
                AppendLog(LogLevel.Notify, "Configuration reloaded on active runtime.");

            // Never surface a failure without a reason: callers treat an empty error message as
            // "no failure reported", which would turn a rejected reload into a fake success.
            var errorMessage = result.ErrorMessage;
            if (!result.Success && string.IsNullOrWhiteSpace(errorMessage))
                errorMessage = "The instance did not confirm the configuration reload.";

            return new BotOperationResult
            {
                Success = result.Success,
                InstanceId = Id,
                CharacterName = GetCharacterName(),
                Status = CurrentStatus,
                ErrorMessage = errorMessage,
            };
        }
        catch (Exception ex)
        {
            AppendLog(LogLevel.Warning, $"Config reload failed: {ex.Message}");
            return BotOperationResult.Fail(Id, GetCharacterName(), CurrentStatus, ex.Message);
        }
    }

    public async Task<BotOperationResult> RestartAsync(
        CharacterConfiguration configuration,
        CancellationToken callerToken
    )
    {
        SetState(BotInstanceStatus.Restarting, BotHealthStage.Starting, clearError: true);
        AppendLog(LogLevel.Notify, "Restarting instance...");

        var stopResult = await StopAsync(callerToken).ConfigureAwait(false);
        if (!stopResult.Success)
            return stopResult;

        return await StartInternalAsync(configuration, resetRestartCount: true, callerToken).ConfigureAwait(false);
    }

    public BotRuntimeSnapshot PollStatus()
    {
        if (_disposed)
            return GetSnapshot();

        ApplyPoll(safeOnlyActiveFields: true, allowAutoRestart: true);
        return GetSnapshot();
    }

    public BotRuntimeSnapshot GetSnapshot()
    {
        lock (_stateLock)
        {
            var uptime =
                _startedAtUtc.HasValue && _status is BotInstanceStatus.Running or BotInstanceStatus.Paused
                    ? DateTime.UtcNow - _startedAtUtc.Value
                    : TimeSpan.Zero;

            return new BotRuntimeSnapshot
            {
                InstanceId = _profile.Id,
                CharacterName = _profile.CharacterName,
                ServerName = _profile.ServerName,
                ProfileName = _profile.ProfileName,
                AccountName = _profile.AccountName,
                BotbaseName = _profile.BotbaseName,
                LaunchMode = _profile.LaunchMode,
                Status = _status,
                Stage = _stage,
                ProcessRunning = _processRunning,
                BotInitialized = _botInitialized,
                ClientConnected = _clientConnected,
                CharacterLoggedIn = _characterLoggedIn,
                BotRunning = _botRunning,
                BotPaused = _botPaused,
                IpcConnected = _ipcConnected,
                IpcStatus = _ipcStatus,
                LastHeartbeatUtc = _lastHeartbeatUtc,
                RestartAttempts = _restartAttempts,
                ProcessId = _processId,
                MemoryBytes = _memoryBytes,
                IpcLatencyMs = _ipcLatencyMs,
                RegionId = _regionId,
                PosX = _posX,
                PosY = _posY,
                PosZ = _posZ,
                IsDead = _isDead,
                IsTeleporting = _isTeleporting,
                ActivityState = _activityState,
                AreaName = _areaName,
                Level = _level,
                Health = _health,
                MaxHealth = _maxHealth,
                Mana = _mana,
                MaxMana = _maxMana,
                StartedAtUtc = _startedAtUtc,
                Uptime = uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime,
                LastError = _lastError,
                LastUpdatedUtc = _lastUpdatedUtc,
                IsCurrentProcess = _runtime.IsCurrentProcess,
                SupportsPause = _runtime.SupportsPause,
                LogCount = _logs.Count,
            };
        }
    }

    public IReadOnlyList<CharacterLogEntry> GetLogs() => _logs.GetEntries();

    public void ClearLogs() => _logs.Clear();

    public Task<Ipc.IpcLiveGameDataPayload> GetLiveGameDataAsync(CancellationToken token) =>
        _disposed
            ? Task.FromResult(
                new Ipc.IpcLiveGameDataPayload { HasLiveSession = false, DataSourceMessage = "Instance is disposed." }
            )
            : _runtime.GetLiveGameDataAsync(token);

    public Task<Ipc.IpcPartyMatchingPayload> RequestPartyMatchingListAsync(byte page, CancellationToken token) =>
        _disposed
            ? Task.FromResult(new Ipc.IpcPartyMatchingPayload { Success = false, Message = "Instance is disposed." })
            : _runtime.RequestPartyMatchingListAsync(page, token);

    public Task<Ipc.IpcAckPayload> MoveToAsync(Ipc.IpcMoveToPayload target, CancellationToken token) =>
        _disposed
            ? Task.FromResult(new Ipc.IpcAckPayload { Success = false, Message = "Instance is disposed." })
            : _runtime.MoveToAsync(target, token);

    public void AppendLog(LogLevel level, string message)
    {
        string id;
        string name;
        lock (_stateLock)
        {
            id = _profile.Id;
            name = _profile.CharacterName;
        }

        var entry = _logs.Add(id, name, level, message);
        LogAdded?.Invoke(entry);
    }

    private void ApplyPoll(bool safeOnlyActiveFields, bool allowAutoRestart)
    {
        var shouldTriggerRestart = false;
        var shouldLogRestartExhausted = false;
        var restartReason = string.Empty;
        var backoffSeconds = 5;
        var attemptNumber = 0;
        var maxRestartsForLog = 0;
        var serverCorrected = false;
        var correctedServer = string.Empty;

        try
        {
            var poll = _runtime.PollStatus();
            if (poll == null)
                return;

            lock (_stateLock)
            {
                if (
                    _status
                    is not (BotInstanceStatus.Starting or BotInstanceStatus.Stopping or BotInstanceStatus.Restarting)
                )
                {
                    if (poll.Status == BotInstanceStatus.Running && !_startedAtUtc.HasValue)
                        _startedAtUtc = DateTime.UtcNow;
                    else if (poll.Status == BotInstanceStatus.Stopped)
                        _startedAtUtc = null;

                    _status = poll.Status;
                    _stage = poll.Stage;
                }

                _processRunning = poll.ProcessRunning;
                _botInitialized = poll.BotInitialized;
                _clientConnected = poll.ClientConnected;
                _characterLoggedIn = poll.CharacterLoggedIn;
                _botRunning = poll.BotRunning;
                _botPaused = poll.BotPaused;
                _ipcConnected = poll.IpcConnected;
                _ipcStatus = string.IsNullOrWhiteSpace(poll.IpcStatus) ? "Disconnected" : poll.IpcStatus;
                _lastHeartbeatUtc = poll.LastHeartbeatUtc;
                _processId = poll.ProcessId;
                _memoryBytes = poll.MemoryBytes;
                _ipcLatencyMs = poll.IpcLatencyMs;
                _regionId = poll.RegionId;
                _posX = poll.PosX;
                _posY = poll.PosY;
                _posZ = poll.PosZ;
                _isDead = poll.IsDead;
                _isTeleporting = poll.IsTeleporting;
                _activityState = poll.ActivityState ?? string.Empty;
                _areaName = poll.AreaName ?? string.Empty;
                _level = poll.Level;
                _health = poll.Health;
                _maxHealth = poll.MaxHealth;
                _mana = poll.Mana;
                _maxMana = poll.MaxMana;
                _lastUpdatedUtc = DateTime.UtcNow;

                // Telemetry carries the server the character actually joined. When it differs from
                // the stored metadata (manual entry or "Unknown" legacy imports), self-heal the
                // profile so legacy config sync and duplicate guards use the real identity. Only
                // applied when the telemetry character matches this profile.
                var actualServer = poll.ServerName?.Trim();
                var actualCharacter = poll.CharacterName?.Trim();
                if (
                    !string.IsNullOrWhiteSpace(actualServer)
                    && !string.IsNullOrWhiteSpace(actualCharacter)
                    && string.Equals(actualCharacter, _profile.CharacterName, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(actualServer, _profile.ServerName, StringComparison.OrdinalIgnoreCase)
                )
                {
                    _profile.ServerName = actualServer;
                    serverCorrected = true;
                    correctedServer = actualServer;
                }

                if (!string.IsNullOrWhiteSpace(poll.ErrorMessage))
                    _lastError = poll.ErrorMessage;
                else if (safeOnlyActiveFields && poll.Status == BotInstanceStatus.Running)
                    _lastError = string.Empty;

                if (allowAutoRestart)
                {
                    if (
                        _status == BotInstanceStatus.Running
                        && poll.Stage is BotHealthStage.Hunting or BotHealthStage.LoggedIn
                    )
                    {
                        _healthySinceUtc ??= DateTime.UtcNow;
                        var policy = _profile.RestartPolicy ?? new RestartPolicy();
                        var healthySec = (DateTime.UtcNow - _healthySinceUtc.Value).TotalSeconds;
                        if (healthySec >= policy.EffectiveResetWindowSeconds)
                        {
                            _restartAttempts = 0;
                            _restartLimitLogged = false;
                        }
                    }
                    else if (_status is BotInstanceStatus.Error or BotInstanceStatus.Disconnected)
                    {
                        _healthySinceUtc = null;
                        if (CanScheduleRestartLocked(poll, out restartReason, out backoffSeconds))
                        {
                            _restartScheduled = true;
                            _restartAttempts++;
                            attemptNumber = _restartAttempts;
                            _restartCts = new CancellationTokenSource();
                            shouldTriggerRestart = true;
                        }
                        else if (
                            !_manualStopRequested
                            && !_restartScheduled
                            && !_restartLimitLogged
                            && _profile.RestartPolicy?.Enabled == true
                            && _restartAttempts >= _profile.RestartPolicy.EffectiveMaxRestarts
                        )
                        {
                            _restartLimitLogged = true;
                            maxRestartsForLog = _profile.RestartPolicy.EffectiveMaxRestarts;
                            shouldLogRestartExhausted = true;
                        }
                    }
                }
            }

            RaiseSnapshotChanged();

            if (serverCorrected)
            {
                AppendLog(
                    LogLevel.Warning,
                    $"Server metadata corrected to '{correctedServer}' based on the live session."
                );
                ProfileMetadataChanged?.Invoke(GetProfileCopy());
            }

            if (shouldLogRestartExhausted)
            {
                AppendLog(
                    LogLevel.Warning,
                    $"Auto-restart limit reached ({maxRestartsForLog}/{maxRestartsForLog}); "
                        + "manual restart required."
                );
            }

            if (shouldTriggerRestart)
                ScheduleAutoRestart(restartReason, backoffSeconds, attemptNumber);
        }
        catch (Exception ex)
        {
            RecordError($"Status poll failed: {ex.Message}");
        }
    }

    private bool CanScheduleRestartLocked(BotRuntimePollResult poll, out string reason, out int backoffSeconds)
    {
        reason = string.Empty;
        backoffSeconds = 5;

        if (_manualStopRequested || _restartScheduled || _disposed || _runtime.IsCurrentProcess)
            return false;

        var policy = _profile.RestartPolicy;
        if (policy == null || !policy.Enabled)
            return false;

        if (_restartAttempts >= policy.EffectiveMaxRestarts)
            return false;

        var isUnexpectedExit =
            poll.Status == BotInstanceStatus.Error && !poll.ProcessRunning && policy.RestartOnUnexpectedExit;
        var isIpcTimeout =
            poll.Status == BotInstanceStatus.Disconnected
            && string.Equals(poll.IpcStatus, "Timeout", StringComparison.OrdinalIgnoreCase)
            && policy.RestartOnIpcTimeout;

        if (!isUnexpectedExit && !isIpcTimeout)
            return false;

        reason = isIpcTimeout ? "IPC timeout" : "unexpected process exit";
        backoffSeconds = policy.EffectiveBackoffSeconds;
        return true;
    }

    private void ScheduleAutoRestart(string reason, int backoffSeconds, int attemptNumber)
    {
        CancellationTokenSource cts;
        int maxRestarts;
        CharacterConfiguration config;
        lock (_stateLock)
        {
            cts = _restartCts;
            maxRestarts = (_profile.RestartPolicy ?? new RestartPolicy()).EffectiveMaxRestarts;
            config = _lastConfiguration?.DeepClone();
        }

        if (cts == null)
            return;

        AppendLog(
            LogLevel.Warning,
            $"Auto-restart {attemptNumber}/{maxRestarts} scheduled in {backoffSeconds}s ({reason})."
        );

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), cts.Token).ConfigureAwait(false);
                if (_disposed || cts.IsCancellationRequested)
                    return;

                await _lifecycleLock.WaitAsync(cts.Token).ConfigureAwait(false);
                try
                {
                    if (_manualStopRequested || _disposed)
                        return;

                    await _runtime.StopAsync(cts.Token).ConfigureAwait(false);
                    lock (_stateLock)
                        _status = BotInstanceStatus.Stopped;
                }
                finally
                {
                    _lifecycleLock.Release();
                }

                await StartInternalAsync(config, resetRestartCount: false, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                AppendLog(LogLevel.Error, $"Auto-restart attempt {attemptNumber} failed: {ex.Message}");
            }
            finally
            {
                lock (_stateLock)
                {
                    if (ReferenceEquals(_restartCts, cts))
                    {
                        _restartCts = null;
                        _restartScheduled = false;
                    }
                }

                cts.Dispose();
            }
        });
    }

    private void CancelPendingRestartLocked()
    {
        if (_restartCts != null)
        {
            try
            {
                _restartCts.Cancel();
            }
            catch (ObjectDisposedException) { }
        }

        _restartScheduled = false;
    }

    private void SetState(BotInstanceStatus status, BotHealthStage stage, bool clearError)
    {
        lock (_stateLock)
        {
            _status = status;
            _stage = stage;
            if (clearError)
                _lastError = string.Empty;

            _lastUpdatedUtc = DateTime.UtcNow;
        }

        RaiseSnapshotChanged();
    }

    private void RecordError(string errorMessage)
    {
        lock (_stateLock)
        {
            _status = BotInstanceStatus.Error;
            _stage = BotHealthStage.Error;
            _processRunning = false;
            _ipcConnected = false;
            _ipcStatus = "Disconnected";
            _lastError = errorMessage ?? "Unknown error.";
            _lastUpdatedUtc = DateTime.UtcNow;
        }

        AppendLog(LogLevel.Error, errorMessage);
        RaiseSnapshotChanged();
    }

    private string GetCharacterName()
    {
        lock (_stateLock)
            return _profile.CharacterName;
    }

    private void ReplaceTokenSource(CancellationToken callerToken, out CancellationToken linkedToken)
    {
        CancelRunToken();
        _runTokenSource = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        linkedToken = _runTokenSource.Token;
    }

    private void CancelRunToken()
    {
        CancellationTokenSource old;
        lock (_stateLock)
        {
            old = _runTokenSource;
            _runTokenSource = null;
        }

        if (old == null)
            return;

        try
        {
            old.Cancel();
        }
        catch (ObjectDisposedException) { }
        finally
        {
            old.Dispose();
        }
    }

    private void OnRuntimeLog(string message, LogLevel level)
    {
        if (!_disposed)
            AppendLog(level, message);
    }

    private void RaiseSnapshotChanged() => SnapshotChanged?.Invoke(GetSnapshot());

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _manualStopRequested = true;
            CancelPendingRestartLocked();
        }

        CancelRunToken();
        _runtime.LogEmitted -= OnRuntimeLog;
        _runtime.Dispose();
        _lifecycleLock.Dispose();
    }
}
