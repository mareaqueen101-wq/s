using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.MultiChar.Ipc;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Runtime adapter that executes a character inside an isolated child OasisBot.exe process
/// paired with a dedicated bidirectional Named Pipe IPC channel for live telemetry, logs,
/// remote Pause/Resume, config reload, graceful shutdown, and crash/timeout recovery.
/// </summary>
public sealed class ProcessBotRuntime : IBotInstanceRuntime
{
    private readonly object _sync = new();
    private readonly object _telemetryLock = new();
    private readonly string _executablePath;
    private readonly CharacterConfigStore _store;
    private readonly int _ipcConnectTimeoutMs;
    private readonly int _ipcCommandTimeoutMs;
    private readonly int _gracefulShutdownTimeoutMs;

    private Process _process;
    private BotIpcServer _ipcServer;
    private IpcTelemetryPayload _lastTelemetry;
    private DateTime? _lastIpcHeartbeatUtc;
    private string _lastIpcError = string.Empty;
    private string _lastExitError = string.Empty;
    private string _characterName = string.Empty;
    private string _instanceId = string.Empty;
    private int _heartbeatProbeInFlight;
    private int _failedHeartbeatProbes;
    private volatile bool _stopRequested;
    private volatile bool _disposed;

    public bool IsCurrentProcess => false;
    public bool SupportsPause => _ipcServer != null && _ipcServer.IsConnected;

    public event Action<string, LogLevel> LogEmitted;

    public ProcessBotRuntime(
        CharacterConfigStore store,
        string executablePath = null,
        int ipcConnectTimeoutMs = IpcProtocolConstants.DefaultConnectTimeoutMs,
        int ipcCommandTimeoutMs = IpcProtocolConstants.DefaultCommandTimeoutMs,
        int gracefulShutdownTimeoutMs = 4000
    )
    {
        _store = store;
        _executablePath = executablePath;
        _ipcConnectTimeoutMs = Math.Max(500, ipcConnectTimeoutMs);
        _ipcCommandTimeoutMs = Math.Max(250, ipcCommandTimeoutMs);
        _gracefulShutdownTimeoutMs = Math.Max(500, gracefulShutdownTimeoutMs);
    }

    /// <summary>
    /// Builds safe CLI argument tokens matching OasisBot Program.CommandLineOptions.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(
        CharacterProfile profile,
        string instanceId = null,
        string ipcPipeName = null
    )
    {
        ArgumentNullException.ThrowIfNull(profile);

        var args = new List<string> { "-p", profile.ProfileName };

        if (!string.IsNullOrWhiteSpace(profile.AccountName))
        {
            args.Add("-a");
            args.Add(profile.AccountName);
        }

        if (!string.IsNullOrWhiteSpace(profile.CharacterName))
        {
            args.Add("-c");
            args.Add(profile.CharacterName);
        }

        switch (profile.LaunchMode)
        {
            case BotLaunchMode.Headless:
                args.Add("--headless");
                args.Add("--launch-client");
                break;
            case BotLaunchMode.Clientless:
                args.Add("--launch-clientless");
                break;
            case BotLaunchMode.Client:
                args.Add("--launch-client");
                break;
        }

        if (!string.IsNullOrWhiteSpace(instanceId))
        {
            args.Add("--instance-id");
            args.Add(instanceId);
        }

        if (!string.IsNullOrWhiteSpace(ipcPipeName))
        {
            args.Add("--ipc-pipe");
            args.Add(ipcPipeName);
        }

        return args;
    }

    public async Task StartAsync(
        CharacterProfile profile,
        CharacterConfiguration configuration,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        CharacterProfileValidator.ValidateProfile(profile);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_store != null && configuration != null)
            _store.SyncToLegacyPlayerConfig(profile, configuration);

        var exePath = ResolveExecutablePath();
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"OasisBot executable not found at '{exePath}'.", exePath);

        Process process;
        BotIpcServer server;
        var isHeadless = profile.LaunchMode == BotLaunchMode.Headless;

        lock (_sync)
        {
            if (_process != null && !SafeHasExited(_process))
                return;

            CleanupProcessAndIpcLocked();
            _stopRequested = false;
            _lastExitError = string.Empty;
            _characterName = profile.CharacterName;
            _instanceId = profile.Id;
            Interlocked.Exchange(ref _failedHeartbeatProbes, 0);

            lock (_telemetryLock)
            {
                _lastTelemetry = null;
                _lastIpcHeartbeatUtc = null;
                _lastIpcError = string.Empty;
            }

            var pipeName = IpcPipeName.Create(profile.Id);
            server = CreateAndWireIpcServer(pipeName);
            _ipcServer = server;

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? Kernel.BasePath,
                UseShellExecute = false,
                CreateNoWindow = isHeadless,
                RedirectStandardInput = isHeadless,
                RedirectStandardOutput = isHeadless,
                RedirectStandardError = isHeadless,
            };

            foreach (var arg in BuildArguments(profile, profile.Id, pipeName))
                startInfo.ArgumentList.Add(arg);

            process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            if (isHeadless)
            {
                process.OutputDataReceived += OnOutputDataReceived;
                process.ErrorDataReceived += OnErrorDataReceived;
            }

            process.Exited += OnProcessExited;

            try
            {
                if (!process.Start())
                {
                    throw new InvalidOperationException(
                        $"Failed to spawn OasisBot process for '{profile.CharacterName}'."
                    );
                }

                _process = process;
                if (isHeadless)
                {
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                }
            }
            catch
            {
                CleanupProcessAndIpcLocked();
                throw;
            }
        }

        LogEmitted?.Invoke(
            $"Spawned process PID {process.Id} ({profile.LaunchMode}), awaiting IPC handshake...",
            LogLevel.Notify
        );

        try
        {
            using var exitCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            void CancelOnExit(object sender, EventArgs e)
            {
                try
                {
                    exitCts.Cancel();
                }
                catch (ObjectDisposedException) { }
            }

            process.Exited += CancelOnExit;
            try
            {
                await server.WaitForConnectionAsync(_ipcConnectTimeoutMs, exitCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (SafeHasExited(process) && !token.IsCancellationRequested)
            {
                var exitCode = SafeExitCode(process);
                throw new InvalidOperationException(
                    $"Child process PID {process.Id} exited (code {exitCode}) before completing IPC handshake."
                );
            }
            finally
            {
                process.Exited -= CancelOnExit;
            }

            LogEmitted?.Invoke($"IPC channel connected for PID {process.Id}.", LogLevel.Notify);
        }
        catch (Exception ex)
        {
            LogEmitted?.Invoke($"Startup failed (rolling back partial instance): {ex.Message}", LogLevel.Error);
            await AbortPartialStartupAsync(process).ConfigureAwait(false);
            lock (_sync)
                CleanupProcessAndIpcLocked();
            throw;
        }
    }

    public async Task StopAsync(CancellationToken token)
    {
        Process process;
        BotIpcServer server;
        lock (_sync)
        {
            _stopRequested = true;
            process = _process;
            server = _ipcServer;
        }

        if (process == null)
        {
            lock (_sync)
                CleanupProcessAndIpcLocked();
            return;
        }

        try
        {
            if (!SafeHasExited(process))
            {
                // 1. Prefer graceful IPC shutdown command so child saves config & disconnects cleanly.
                if (server != null && server.IsConnected)
                {
                    try
                    {
                        await server
                            .SendAckCommandAsync(IpcCommandTypes.Shutdown, Math.Min(_ipcCommandTimeoutMs, 2500), token)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        LogEmitted?.Invoke($"IPC graceful shutdown failed: {ex.Message}", LogLevel.Warning);
                    }
                }

                // 2. Fallback to redirected stdin for headless or CloseMainWindow for GUI.
                if (!SafeHasExited(process))
                {
                    if (process.StartInfo.RedirectStandardInput)
                    {
                        try
                        {
                            await process.StandardInput.WriteLineAsync("stop").ConfigureAwait(false);
                            await process.StandardInput.WriteLineAsync("exit").ConfigureAwait(false);
                            await process.StandardInput.FlushAsync(token).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Stdin may already be closed.
                        }
                    }
                    else
                    {
                        try
                        {
                            process.CloseMainWindow();
                        }
                        catch
                        {
                            // Window handle may not exist.
                        }
                    }
                }

                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                waitCts.CancelAfter(_gracefulShutdownTimeoutMs);
                try
                {
                    await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!SafeHasExited(process))
                {
                    LogEmitted?.Invoke(
                        $"Graceful shutdown timed out for PID {process.Id}; terminating process tree.",
                        LogLevel.Warning
                    );
                    TryKillProcessTree(process);
                    await WaitExitBoundedAsync(process, 2000).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            lock (_sync)
                CleanupProcessAndIpcLocked();
        }
    }

    public async Task PauseAsync(CancellationToken token)
    {
        var ack = await SendIpcCommandOrThrowAsync(IpcCommandTypes.PauseBot, token).ConfigureAwait(false);
        ApplyTelemetry(ack.Telemetry);
        if (!ack.Success)
            throw new InvalidOperationException($"Remote pause rejected: {ack.Message}");

        LogEmitted?.Invoke("Remote bot paused via IPC.", LogLevel.Notify);
    }

    public async Task ResumeAsync(CancellationToken token)
    {
        var ack = await SendIpcCommandOrThrowAsync(IpcCommandTypes.ResumeBot, token).ConfigureAwait(false);
        ApplyTelemetry(ack.Telemetry);
        if (!ack.Success)
            throw new InvalidOperationException($"Remote resume rejected: {ack.Message}");

        LogEmitted?.Invoke("Remote bot resumed via IPC.", LogLevel.Notify);
    }

    public async Task<BotOperationResult> ReloadConfigAsync(CancellationToken token)
    {
        BotIpcServer server;
        lock (_sync)
            server = _ipcServer;

        if (server == null || !server.IsConnected)
        {
            return BotOperationResult.Fail(
                _instanceId,
                _characterName,
                BotInstanceStatus.Disconnected,
                "IPC channel is not connected."
            );
        }

        try
        {
            var ack = await server
                .SendAckCommandAsync(IpcCommandTypes.ReloadConfig, _ipcCommandTimeoutMs, token)
                .ConfigureAwait(false);
            ApplyTelemetry(ack.Telemetry);
            return ack.Success
                ? BotOperationResult.Ok(_instanceId, _characterName, PollStatus().Status)
                : BotOperationResult.Fail(_instanceId, _characterName, PollStatus().Status, ack.Message);
        }
        catch (Exception ex)
        {
            lock (_telemetryLock)
                _lastIpcError = ex.Message;

            return BotOperationResult.Fail(_instanceId, _characterName, BotInstanceStatus.Error, ex.Message);
        }
    }

    public async Task<IpcLiveGameDataPayload> GetLiveGameDataAsync(CancellationToken token)
    {
        BotIpcServer server;
        lock (_sync)
            server = _ipcServer;

        if (server == null || !server.IsConnected)
        {
            return new IpcLiveGameDataPayload
            {
                HasLiveSession = false,
                DataSourceMessage = "Child process IPC channel is not connected. Start the instance first.",
            };
        }

        try
        {
            return await server.RequestLiveGameDataAsync(_ipcCommandTimeoutMs, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            lock (_telemetryLock)
                _lastIpcError = ex.Message;

            return new IpcLiveGameDataPayload
            {
                HasLiveSession = false,
                DataSourceMessage = $"Failed to query live game data over IPC: {ex.Message}",
            };
        }
    }

    public async Task<IpcPartyMatchingPayload> RequestPartyMatchingListAsync(byte page, CancellationToken token)
    {
        BotIpcServer server;
        lock (_sync)
            server = _ipcServer;

        if (server == null || !server.IsConnected)
        {
            return new IpcPartyMatchingPayload
            {
                Success = false,
                Message = "Child process IPC channel is not connected. Start the instance first.",
            };
        }

        try
        {
            return await server.RequestPartyMatchingListAsync(page, _ipcCommandTimeoutMs, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            lock (_telemetryLock)
                _lastIpcError = ex.Message;

            return new IpcPartyMatchingPayload
            {
                Success = false,
                Message = $"Failed to query the party matching list over IPC: {ex.Message}",
            };
        }
    }

    public async Task<IpcAckPayload> MoveToAsync(IpcMoveToPayload target, CancellationToken token)
    {
        BotIpcServer server;
        lock (_sync)
            server = _ipcServer;

        if (server == null || !server.IsConnected)
        {
            return new IpcAckPayload
            {
                Success = false,
                Message = "Child process IPC channel is not connected. Start the instance first.",
            };
        }

        try
        {
            return await server.MoveToAsync(target, _ipcCommandTimeoutMs, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            lock (_telemetryLock)
                _lastIpcError = ex.Message;

            return new IpcAckPayload { Success = false, Message = $"Failed to forward move over IPC: {ex.Message}" };
        }
    }

    public BotRuntimePollResult PollStatus()
    {
        Process process;
        BotIpcServer server;
        bool stopRequested;
        string lastExitError;

        lock (_sync)
        {
            process = _process;
            server = _ipcServer;
            stopRequested = _stopRequested;
            lastExitError = _lastExitError;
        }

        if (process == null)
        {
            return new BotRuntimePollResult
            {
                Status = string.IsNullOrEmpty(lastExitError) ? BotInstanceStatus.Stopped : BotInstanceStatus.Error,
                Stage = string.IsNullOrEmpty(lastExitError) ? BotHealthStage.Stopped : BotHealthStage.Error,
                IpcStatus = "Disconnected",
                ErrorMessage = lastExitError,
            };
        }

        if (SafeHasExited(process))
        {
            var exitCode = SafeExitCode(process);
            var cleanStop = stopRequested || exitCode == 0;
            var err = string.Empty;
            if (!cleanStop)
            {
                err = string.IsNullOrEmpty(lastExitError)
                    ? $"Process exited unexpectedly (code {exitCode})."
                    : lastExitError;
            }

            return new BotRuntimePollResult
            {
                Status = cleanStop ? BotInstanceStatus.Stopped : BotInstanceStatus.Error,
                Stage = cleanStop ? BotHealthStage.Stopped : BotHealthStage.Error,
                IpcStatus = cleanStop ? "Closed" : "Disconnected",
                ErrorMessage = err,
            };
        }

        var memoryBytes = 0L;
        var processId = 0;
        try
        {
            process.Refresh();
            processId = process.Id;
            memoryBytes = process.WorkingSet64;
        }
        catch
        {
            // Process may exit mid-poll.
        }

        IpcTelemetryPayload telemetry;
        DateTime? lastHeartbeat;
        string lastIpcError;
        lock (_telemetryLock)
        {
            telemetry = _lastTelemetry;
            lastHeartbeat = _lastIpcHeartbeatUtc;
            lastIpcError = _lastIpcError;
        }

        var ipcConnected = server != null && server.IsConnected;
        var heartbeatAgeMs = lastHeartbeat.HasValue
            ? (DateTime.UtcNow - lastHeartbeat.Value).TotalMilliseconds
            : double.MaxValue;
        var staleHeartbeat = lastHeartbeat.HasValue && heartbeatAgeMs > IpcProtocolConstants.HeartbeatTimeoutMs;
        if (ipcConnected && staleHeartbeat && !_stopRequested)
            TriggerHeartbeatRecoveryProbe(server);

        var probeFailed = staleHeartbeat && Volatile.Read(ref _failedHeartbeatProbes) >= 2;
        var ipcTimedOut = ipcConnected && (server.ConsecutiveTimeouts >= 2 || probeFailed);
        var latencyMs = server?.LastLatencyMs ?? 0;

        string ipcStatus;
        if (!ipcConnected)
            ipcStatus = "Disconnected";
        else if (ipcTimedOut)
            ipcStatus = "Timeout";
        else if (staleHeartbeat)
            ipcStatus = "Probing";
        else
            ipcStatus = "Connected";

        if (telemetry == null)
        {
            var fallbackStage = BotHealthStage.ProcessRunning;
            if (!string.IsNullOrWhiteSpace(lastIpcError))
                fallbackStage = BotHealthStage.Error;

            var fallbackStatus = IpcTelemetryPayload.ComputeStatus(fallbackStage);
            if (ipcTimedOut)
            {
                fallbackStage = BotHealthStage.Disconnected;
                fallbackStatus = BotInstanceStatus.Disconnected;
            }

            return new BotRuntimePollResult
            {
                Status = fallbackStatus,
                Stage = fallbackStage,
                ProcessRunning = true,
                IpcConnected = ipcConnected,
                IpcStatus = ipcStatus,
                LastHeartbeatUtc = lastHeartbeat,
                ProcessId = processId,
                MemoryBytes = memoryBytes,
                IpcLatencyMs = latencyMs,
                ActivityState = ipcTimedOut ? "IPC timeout" : "Awaiting telemetry",
                ErrorMessage = ipcTimedOut ? "IPC heartbeat timed out." : lastIpcError,
            };
        }

        string effectiveError;
        if (ipcTimedOut)
            effectiveError = "IPC heartbeat timed out.";
        else if (!string.IsNullOrWhiteSpace(telemetry.LastError))
            effectiveError = telemetry.LastError;
        else
            effectiveError = lastIpcError;

        var stage = BotHealthStage.Disconnected;
        if (!ipcTimedOut)
        {
            stage = IpcTelemetryPayload.ComputeStage(
                processRunning: true,
                telemetry.BotInitialized,
                telemetry.ClientConnected,
                telemetry.CharacterLoggedIn,
                telemetry.BotRunning,
                telemetry.BotPaused,
                telemetry.BotDisconnected,
                effectiveError
            );
        }

        return new BotRuntimePollResult
        {
            Status = ipcTimedOut ? BotInstanceStatus.Disconnected : IpcTelemetryPayload.ComputeStatus(stage),
            Stage = stage,
            ProcessRunning = true,
            BotInitialized = telemetry.BotInitialized,
            ClientConnected = telemetry.ClientConnected,
            CharacterLoggedIn = telemetry.CharacterLoggedIn,
            BotRunning = telemetry.BotRunning,
            BotPaused = telemetry.BotPaused,
            IpcConnected = ipcConnected,
            IpcStatus = ipcStatus,
            LastHeartbeatUtc = lastHeartbeat,
            ProcessId = processId,
            MemoryBytes = memoryBytes > 0 ? memoryBytes : telemetry.MemoryBytes,
            IpcLatencyMs = latencyMs,
            RegionId = telemetry.RegionId,
            PosX = telemetry.PosX,
            PosY = telemetry.PosY,
            PosZ = telemetry.PosZ,
            IsDead = telemetry.IsDead,
            IsTeleporting = telemetry.IsTeleporting,
            ActivityState = ipcTimedOut ? "IPC timeout" : telemetry.ActivityState,
            AreaName = telemetry.AreaName,
            Level = telemetry.Level,
            Health = telemetry.Health,
            MaxHealth = telemetry.MaxHealth,
            Mana = telemetry.Mana,
            MaxMana = telemetry.MaxMana,
            ServerName = telemetry.ServerName ?? string.Empty,
            CharacterName = telemetry.CharacterName ?? string.Empty,
            ErrorMessage = effectiveError,
        };
    }

    private BotIpcServer CreateAndWireIpcServer(string pipeName)
    {
        var server = new BotIpcServer(pipeName);
        server.TelemetryReceived += telemetry => ApplyTelemetry(telemetry);
        server.LogReceived += (level, msg) => LogEmitted?.Invoke(msg, level);
        server.ErrorReceived += err =>
        {
            lock (_telemetryLock)
                _lastIpcError = err ?? string.Empty;

            LogEmitted?.Invoke($"[IPC] {err}", LogLevel.Warning);
        };
        server.Disconnected += () =>
        {
            bool stopping;
            lock (_sync)
                stopping = _stopRequested;

            if (!stopping)
                LogEmitted?.Invoke("IPC channel disconnected from child process.", LogLevel.Warning);
        };
        return server;
    }

    private void ApplyTelemetry(IpcTelemetryPayload telemetry)
    {
        if (telemetry == null)
            return;

        Interlocked.Exchange(ref _failedHeartbeatProbes, 0);
        lock (_telemetryLock)
        {
            _lastTelemetry = telemetry;
            _lastIpcHeartbeatUtc = DateTime.UtcNow;
            _lastIpcError = telemetry.LastError ?? string.Empty;
        }
    }

    private void TriggerHeartbeatRecoveryProbe(BotIpcServer server)
    {
        if (_disposed || _stopRequested || server == null || !server.IsConnected)
            return;

        if (Interlocked.CompareExchange(ref _heartbeatProbeInFlight, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                if (_disposed || _stopRequested || !server.IsConnected)
                    return;

                var ack = await server
                    .SendAckCommandAsync(IpcCommandTypes.Ping, Math.Min(_ipcCommandTimeoutMs, 2000))
                    .ConfigureAwait(false);
                Interlocked.Exchange(ref _failedHeartbeatProbes, 0);
                if (ack?.Telemetry != null)
                    ApplyTelemetry(ack.Telemetry);
                else
                {
                    lock (_telemetryLock)
                        _lastIpcHeartbeatUtc = DateTime.UtcNow;
                }
            }
            catch
            {
                if (!_disposed && !_stopRequested)
                    Interlocked.Increment(ref _failedHeartbeatProbes);
            }
            finally
            {
                Interlocked.Exchange(ref _heartbeatProbeInFlight, 0);
            }
        });
    }

    private async Task<IpcAckPayload> SendIpcCommandOrThrowAsync(string commandType, CancellationToken token)
    {
        BotIpcServer server;
        lock (_sync)
            server = _ipcServer;

        if (server == null || !server.IsConnected)
            throw new InvalidOperationException("IPC channel is not connected for this child process.");

        try
        {
            return await server.SendAckCommandAsync(commandType, _ipcCommandTimeoutMs, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            lock (_telemetryLock)
                _lastIpcError = ex.Message;

            throw;
        }
    }

    private async Task AbortPartialStartupAsync(Process process)
    {
        if (process == null)
            return;

        try
        {
            if (!SafeHasExited(process))
            {
                TryKillProcessTree(process);
                await WaitExitBoundedAsync(process, 2000).ConfigureAwait(false);
            }
        }
        catch { }
    }

    private string ResolveExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(_executablePath))
            return _executablePath;

        var current = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(current) && File.Exists(current))
            return current;

        return Path.Combine(Kernel.BasePath, "OasisBot.exe");
    }

    private void OnOutputDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.Data))
            LogEmitted?.Invoke(e.Data, LogLevel.Notify);
    }

    private void OnErrorDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.Data))
            LogEmitted?.Invoke(e.Data, LogLevel.Error);
    }

    private void OnProcessExited(object sender, EventArgs e)
    {
        if (sender is not Process proc)
            return;

        var exitCode = SafeExitCode(proc);
        bool unexpected;
        string exitError;
        lock (_sync)
        {
            unexpected = !_stopRequested && exitCode != 0;
            exitError = unexpected ? $"Child process exited unexpectedly (code {exitCode})." : string.Empty;
            if (unexpected)
                _lastExitError = exitError;
        }

        if (unexpected)
            LogEmitted?.Invoke(exitError, LogLevel.Error);
        else
            LogEmitted?.Invoke($"Child process exited (code {exitCode}).", LogLevel.Notify);
    }

    private void CleanupProcessAndIpcLocked()
    {
        var server = _ipcServer;
        _ipcServer = null;
        if (server != null)
        {
            try
            {
                server.Dispose();
            }
            catch { }
        }

        var proc = _process;
        _process = null;
        if (proc == null)
            return;

        try
        {
            proc.Exited -= OnProcessExited;
            proc.OutputDataReceived -= OnOutputDataReceived;
            proc.ErrorDataReceived -= OnErrorDataReceived;
            proc.Dispose();
        }
        catch { }
    }

    private static bool SafeHasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    private static int SafeExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch
        {
            return -1;
        }
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!SafeHasExited(process))
                process.Kill(entireProcessTree: true);
        }
        catch { }
    }

    private static async Task WaitExitBoundedAsync(Process process, int timeoutMs)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch { }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            _stopRequested = true;
            if (_process != null && !SafeHasExited(_process))
                TryKillProcessTree(_process);

            CleanupProcessAndIpcLocked();
        }
    }
}
