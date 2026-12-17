using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Manages the isolated lifecycle, telemetry snapshot, error state, cancellation token,
/// and bounded log buffer for a single managed character.
/// </summary>
public sealed class BotInstance : IDisposable
{
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly CharacterLogBuffer _logs = new();
    private readonly IBotInstanceRuntime _runtime;

    private CharacterProfile _profile;
    private BotInstanceStatus _status = BotInstanceStatus.Stopped;
    private CancellationTokenSource _runTokenSource;
    private DateTime? _startedAtUtc;
    private DateTime _lastUpdatedUtc = DateTime.UtcNow;
    private string _lastError = string.Empty;
    private int _processId;
    private long _memoryBytes;
    private string _activityState = string.Empty;
    private string _areaName = string.Empty;
    private int _level;
    private int _health;
    private int _maxHealth;
    private int _mana;
    private int _maxMana;
    private bool _disposed;

    public event Action<BotRuntimeSnapshot> SnapshotChanged;
    public event Action<CharacterLogEntry> LogAdded;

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

    public async Task<BotOperationResult> StartAsync(
        CharacterConfiguration configuration,
        CancellationToken callerToken
    )
    {
        if (_disposed)
            return BotOperationResult.Fail(Id, GetCharacterName(), BotInstanceStatus.Error, "Instance is disposed.");

        await _lifecycleLock.WaitAsync(callerToken).ConfigureAwait(false);
        try
        {
            if (IsActive)
                return BotOperationResult.Ok(Id, GetCharacterName(), CurrentStatus);

            SetState(BotInstanceStatus.Starting, clearError: true);
            var profile = GetProfileCopy();
            var configCopy = configuration?.DeepClone() ?? new CharacterConfiguration { CharacterId = profile.Id };

            ReplaceTokenSource(callerToken, out var linkedToken);
            await _runtime.StartAsync(profile, configCopy, linkedToken).ConfigureAwait(false);

            lock (_stateLock)
            {
                _status = BotInstanceStatus.Running;
                _startedAtUtc = DateTime.UtcNow;
                _lastError = string.Empty;
                _lastUpdatedUtc = DateTime.UtcNow;
            }

            AppendLog(LogLevel.Notify, $"Instance started ({profile.LaunchMode}).");
            ApplyPoll(safeOnlyActiveFields: false);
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

        await _lifecycleLock.WaitAsync(callerToken).ConfigureAwait(false);
        try
        {
            var current = CurrentStatus;
            if (current == BotInstanceStatus.Stopped)
                return BotOperationResult.Ok(Id, GetCharacterName(), current);

            SetState(BotInstanceStatus.Stopping, clearError: false);
            CancelRunToken();
            await _runtime.StopAsync(callerToken).ConfigureAwait(false);

            lock (_stateLock)
            {
                _status = BotInstanceStatus.Stopped;
                _startedAtUtc = null;
                _processId = 0;
                _memoryBytes = 0;
                _activityState = string.Empty;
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
            var msg = "Pause is not supported for this launch mode.";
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

            SetState(BotInstanceStatus.Pausing, clearError: false);
            await _runtime.PauseAsync(callerToken).ConfigureAwait(false);

            lock (_stateLock)
            {
                _status = BotInstanceStatus.Paused;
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
            var msg = "Resume is not supported for this launch mode.";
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
                _lastUpdatedUtc = DateTime.UtcNow;
            }

            AppendLog(LogLevel.Notify, "Instance resumed.");
            RaiseSnapshotChanged();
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

    public async Task<BotOperationResult> RestartAsync(
        CharacterConfiguration configuration,
        CancellationToken callerToken
    )
    {
        SetState(BotInstanceStatus.Restarting, clearError: true);
        AppendLog(LogLevel.Notify, "Restarting instance...");

        var stopResult = await StopAsync(callerToken).ConfigureAwait(false);
        if (!stopResult.Success)
            return stopResult;

        return await StartAsync(configuration, callerToken).ConfigureAwait(false);
    }

    public BotRuntimeSnapshot PollStatus()
    {
        if (_disposed)
            return GetSnapshot();

        ApplyPoll(safeOnlyActiveFields: true);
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
                ProcessId = _processId,
                MemoryBytes = _memoryBytes,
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

    private void ApplyPoll(bool safeOnlyActiveFields)
    {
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
                }

                _processId = poll.ProcessId;
                _memoryBytes = poll.MemoryBytes;
                _activityState = poll.ActivityState ?? string.Empty;
                _areaName = poll.AreaName ?? string.Empty;
                _level = poll.Level;
                _health = poll.Health;
                _maxHealth = poll.MaxHealth;
                _mana = poll.Mana;
                _maxMana = poll.MaxMana;
                _lastUpdatedUtc = DateTime.UtcNow;

                if (!string.IsNullOrWhiteSpace(poll.ErrorMessage))
                    _lastError = poll.ErrorMessage;
                else if (safeOnlyActiveFields && poll.Status == BotInstanceStatus.Running)
                    _lastError = string.Empty;
            }

            RaiseSnapshotChanged();
        }
        catch (Exception ex)
        {
            RecordError($"Status poll failed: {ex.Message}");
        }
    }

    private void SetState(BotInstanceStatus status, bool clearError)
    {
        lock (_stateLock)
        {
            _status = status;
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
        }

        CancelRunToken();
        _runtime.LogEmitted -= OnRuntimeLog;
        _runtime.Dispose();
        _lifecycleLock.Dispose();
    }
}
