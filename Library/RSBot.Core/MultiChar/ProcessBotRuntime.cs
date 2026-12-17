using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Runtime adapter that executes a character inside an isolated child OasisBot.exe
/// process so static Core singletons never collide across characters.
/// </summary>
public sealed class ProcessBotRuntime : IBotInstanceRuntime
{
    private readonly object _sync = new();
    private readonly string _executablePath;
    private readonly CharacterConfigStore _store;
    private Process _process;
    private bool _stopRequested;
    private bool _disposed;
    private string _lastExitError = string.Empty;

    public bool IsCurrentProcess => false;
    public bool SupportsPause => false;

    public event Action<string, LogLevel> LogEmitted;

    public ProcessBotRuntime(CharacterConfigStore store, string executablePath = null)
    {
        _store = store;
        _executablePath = executablePath;
    }

    /// <summary>
    /// Builds safe CLI arguments matching OasisBot Program.CommandLineOptions.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(CharacterProfile profile)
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
                break;
            case BotLaunchMode.Clientless:
                args.Add("--launch-clientless");
                break;
            case BotLaunchMode.Client:
                args.Add("--launch-client");
                break;
        }

        return args;
    }

    public Task StartAsync(CharacterProfile profile, CharacterConfiguration configuration, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CharacterProfileValidator.ValidateProfile(profile);

        if (_disposed)
            throw new ObjectDisposedException(nameof(ProcessBotRuntime));

        if (_store != null && configuration != null)
            _store.SyncToLegacyPlayerConfig(profile, configuration);

        var exePath = ResolveExecutablePath();
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"OasisBot executable not found at '{exePath}'.", exePath);

        lock (_sync)
        {
            if (_process != null && !SafeHasExited(_process))
                return Task.CompletedTask;

            CleanupProcessLocked();
            _stopRequested = false;
            _lastExitError = string.Empty;

            var isHeadless = profile.LaunchMode == BotLaunchMode.Headless;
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

            foreach (var arg in BuildArguments(profile))
                startInfo.ArgumentList.Add(arg);

            var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            if (isHeadless)
            {
                process.OutputDataReceived += OnOutputDataReceived;
                process.ErrorDataReceived += OnErrorDataReceived;
            }

            process.Exited += OnProcessExited;

            if (!process.Start())
            {
                process.Dispose();
                throw new InvalidOperationException("Failed to start child OasisBot process.");
            }

            if (isHeadless)
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            _process = process;
            LogEmitted?.Invoke(
                $"Started isolated process PID {process.Id} ({profile.LaunchMode}) for '{profile.CharacterName}'.",
                LogLevel.Notify
            );
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken token)
    {
        Process process;
        bool isHeadless;

        lock (_sync)
        {
            process = _process;
            if (process == null || SafeHasExited(process))
            {
                CleanupProcessLocked();
                return;
            }

            _stopRequested = true;
            isHeadless = process.StartInfo.RedirectStandardInput;
        }

        try
        {
            if (isHeadless)
            {
                TryWriteLine(process, "stop");
                TryWriteLine(process, "exit");
            }
            else
            {
                try
                {
                    process.CloseMainWindow();
                }
                catch (InvalidOperationException)
                {
                    // Process exited between checks.
                }
            }

            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            waitCts.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // Graceful timeout elapsed; terminate below.
            }

            if (!SafeHasExited(process))
            {
                process.Kill(entireProcessTree: true);
                using var killCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                killCts.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    await process.WaitForExitAsync(killCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            }
        }
        catch (InvalidOperationException)
        {
            // Process already terminated.
        }
        catch (Win32Exception ex)
        {
            LogEmitted?.Invoke($"Error stopping child process: {ex.Message}", LogLevel.Warning);
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_process, process))
                    CleanupProcessLocked();
            }
        }
    }

    public Task PauseAsync(CancellationToken token) =>
        throw new NotSupportedException(
            "Pause/Resume is not supported for out-of-process child instances without an IPC control channel."
        );

    public Task ResumeAsync(CancellationToken token) =>
        throw new NotSupportedException(
            "Pause/Resume is not supported for out-of-process child instances without an IPC control channel."
        );

    public BotRuntimePollResult PollStatus()
    {
        lock (_sync)
        {
            if (_process == null)
            {
                return new BotRuntimePollResult
                {
                    Status = string.IsNullOrEmpty(_lastExitError) ? BotInstanceStatus.Stopped : BotInstanceStatus.Error,
                    ErrorMessage = _lastExitError,
                };
            }

            if (SafeHasExited(_process))
            {
                var exitCode = SafeExitCode(_process);
                var status = _stopRequested || exitCode == 0 ? BotInstanceStatus.Stopped : BotInstanceStatus.Error;
                var error = status == BotInstanceStatus.Error ? $"Process exited with code {exitCode}." : string.Empty;
                _lastExitError = error;
                CleanupProcessLocked();
                return new BotRuntimePollResult { Status = status, ErrorMessage = error };
            }

            var pid = 0;
            var memory = 0L;
            try
            {
                _process.Refresh();
                pid = _process.Id;
                memory = _process.WorkingSet64;
            }
            catch (InvalidOperationException)
            {
                // Process exited mid-refresh.
            }
            catch (Win32Exception)
            {
                // Best-effort telemetry.
            }

            return new BotRuntimePollResult
            {
                Status = BotInstanceStatus.Running,
                ProcessId = pid,
                MemoryBytes = memory,
                ActivityState = _process.StartInfo.RedirectStandardInput ? "Headless Process" : "Isolated Process",
            };
        }
    }

    private string ResolveExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(_executablePath))
            return _executablePath;

        var currentProcessPath = Environment.ProcessPath;
        if (
            !string.IsNullOrWhiteSpace(currentProcessPath)
            && string.Equals(
                Path.GetFileNameWithoutExtension(currentProcessPath),
                "OasisBot",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return currentProcessPath;
        }

        return Path.Combine(Kernel.BasePath, "OasisBot.exe");
    }

    private void OnOutputDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.Data))
            return;

        var (level, message) = ParseChildLogLine(e.Data);
        LogEmitted?.Invoke(message, level);
    }

    private void OnErrorDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(e.Data))
            LogEmitted?.Invoke(e.Data, LogLevel.Error);
    }

    private void OnProcessExited(object sender, EventArgs e)
    {
        if (sender is not Process exitedProcess)
            return;

        var code = SafeExitCode(exitedProcess);
        lock (_sync)
        {
            if (!_stopRequested && code != 0)
            {
                _lastExitError = $"Process exited unexpectedly with code {code}.";
                LogEmitted?.Invoke(_lastExitError, LogLevel.Error);
            }
            else
            {
                LogEmitted?.Invoke($"Child process exited (code {code}).", LogLevel.Notify);
            }
        }
    }

    private static (LogLevel Level, string Message) ParseChildLogLine(string line)
    {
        if (line.StartsWith("[Error] ", StringComparison.OrdinalIgnoreCase))
            return (LogLevel.Error, line[8..]);
        if (line.StartsWith("[Fatal] ", StringComparison.OrdinalIgnoreCase))
            return (LogLevel.Fatal, line[8..]);
        if (line.StartsWith("[Warning] ", StringComparison.OrdinalIgnoreCase))
            return (LogLevel.Warning, line[10..]);
        if (line.StartsWith("[Debug] ", StringComparison.OrdinalIgnoreCase))
            return (LogLevel.Debug, line[8..]);
        if (line.StartsWith("[Notify] ", StringComparison.OrdinalIgnoreCase))
            return (LogLevel.Notify, line[9..]);

        return (LogLevel.Notify, line);
    }

    private static void TryWriteLine(Process process, string command)
    {
        try
        {
            if (process.StandardInput != null)
            {
                process.StandardInput.WriteLine(command);
                process.StandardInput.Flush();
            }
        }
        catch
        {
            // Process may already have closed stdin.
        }
    }

    private static bool SafeHasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static int SafeExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : 0;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    private void CleanupProcessLocked()
    {
        if (_process == null)
            return;

        _process.Exited -= OnProcessExited;
        _process.OutputDataReceived -= OnOutputDataReceived;
        _process.ErrorDataReceived -= OnErrorDataReceived;
        _process.Dispose();
        _process = null;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            CleanupProcessLocked();
        }
    }
}
