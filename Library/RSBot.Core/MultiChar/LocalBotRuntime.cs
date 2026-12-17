using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Event;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Runtime adapter that controls OasisBot's existing single-character in-process
/// <see cref="Kernel.Bot" /> instance, reading live vitals and supporting pause/resume.
/// </summary>
public sealed class LocalBotRuntime : IBotInstanceRuntime
{
    private readonly object _sync = new();
    private readonly Action<string, LogLevel> _logHandler;
    private bool _subscribed;
    private bool _disposed;

    public bool IsCurrentProcess => true;
    public bool SupportsPause => true;

    public event Action<string, LogLevel> LogEmitted;

    public LocalBotRuntime()
    {
        _logHandler = OnKernelLog;
        SubscribeLogs();
    }

    public Task StartAsync(CharacterProfile profile, CharacterConfiguration configuration, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (Kernel.Bot == null)
            throw new InvalidOperationException("Local bot kernel is not initialized.");

        if (Kernel.Bot.Botbase == null)
            throw new InvalidOperationException("No botbase is selected in the local OasisBot instance.");

        if (configuration?.Settings != null)
        {
            var clonedSettings = CharacterConfiguration.CloneSettings(configuration.Settings);
            PlayerConfig.ApplyProfile(clonedSettings, profile?.CharacterName);
        }

        SubscribeLogs();

        if (!Kernel.Bot.Running)
            Kernel.Bot.Start();
        else if (Kernel.Bot.Paused)
            Kernel.Bot.Resume();

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (Kernel.Bot != null && Kernel.Bot.Running)
            Kernel.Bot.Stop();

        return Task.CompletedTask;
    }

    public Task PauseAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (Kernel.Bot == null || !Kernel.Bot.Running)
            throw new InvalidOperationException("Local bot is not currently running.");

        Kernel.Bot.Pause();
        return Task.CompletedTask;
    }

    public Task ResumeAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (Kernel.Bot == null || !Kernel.Bot.Running)
            throw new InvalidOperationException("Local bot is not currently running.");

        Kernel.Bot.Resume();
        return Task.CompletedTask;
    }

    public BotRuntimePollResult PollStatus()
    {
        var bot = Kernel.Bot;
        var player = Game.Player;
        var proxy = Kernel.Proxy;

        var status = BotInstanceStatus.Stopped;
        if (Game.Started && proxy != null && !proxy.ClientConnected && !Game.Clientless)
            status = BotInstanceStatus.Disconnected;
        else if (bot != null && bot.Running)
            status = bot.Paused ? BotInstanceStatus.Paused : BotInstanceStatus.Running;

        var memoryBytes = 0L;
        try
        {
            using var current = Process.GetCurrentProcess();
            memoryBytes = current.WorkingSet64;
        }
        catch
        {
            // Memory telemetry is best-effort.
        }

        var pid = ClientManager.ProcessId;
        if (pid <= 0)
            pid = Environment.ProcessId;

        return new BotRuntimePollResult
        {
            Status = status,
            ProcessId = pid,
            MemoryBytes = memoryBytes,
            ActivityState = bot?.ActivityState ?? string.Empty,
            AreaName = bot?.Botbase?.Area.Name ?? string.Empty,
            Level = player?.Level ?? 0,
            Health = player?.Health ?? 0,
            MaxHealth = player?.MaximumHealth ?? 0,
            Mana = player?.Mana ?? 0,
            MaxMana = player?.MaximumMana ?? 0,
        };
    }

    private void SubscribeLogs()
    {
        lock (_sync)
        {
            if (_subscribed || _disposed)
                return;

            EventManager.SubscribeEvent("OnAddLog", _logHandler);
            _subscribed = true;
        }
    }

    private void UnsubscribeLogs()
    {
        lock (_sync)
        {
            if (!_subscribed)
                return;

            EventManager.UnsubscribeEvent("OnAddLog", _logHandler);
            _subscribed = false;
        }
    }

    private void OnKernelLog(string message, LogLevel level)
    {
        if (!_disposed)
            LogEmitted?.Invoke(message, level);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
        }

        UnsubscribeLogs();
    }
}
