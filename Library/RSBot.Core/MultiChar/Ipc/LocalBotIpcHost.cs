using System;
using System.Diagnostics;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Event;

namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
/// Wires a child OasisBot process's real <see cref="Kernel.Bot" />, <see cref="Game" />,
/// <see cref="PlayerConfig" />, and <see cref="EventManager" /> events into <see cref="BotIpcClient" />.
/// </summary>
public sealed class LocalBotIpcHost : IBotIpcCommandHandler, IDisposable
{
    private readonly BotIpcClient _client;
    private readonly Action _onShutdownRequested;
    private readonly Action _stateChangedHandler;
    private readonly Action<string, LogLevel> _logHandler;
    private bool _subscribed;
    private bool _disposed;
    private string _lastError = string.Empty;

    public BotIpcClient Client => _client;

    public LocalBotIpcHost(string pipeName, Action onShutdownRequested = null)
    {
        _onShutdownRequested = onShutdownRequested;
        _client = new BotIpcClient(pipeName, this);
        _stateChangedHandler = OnStateChanged;
        _logHandler = OnLogAdded;
    }

    public async Task StartAsync(int connectTimeoutMs = IpcProtocolConstants.DefaultConnectTimeoutMs)
    {
        SubscribeEvents();
        await _client.ConnectAsync(connectTimeoutMs).ConfigureAwait(false);
    }

    public IpcTelemetryPayload GetTelemetry()
    {
        var bot = Kernel.Bot;
        var player = Game.Player;
        var proxy = Kernel.Proxy;

        var botInitialized = bot != null && bot.Botbase != null;
        var clientConnected = false;
        if (proxy != null)
            clientConnected = Game.Clientless ? proxy.IsConnectedToAgentserver : proxy.ClientConnected;

        var characterLoggedIn = Game.Ready && player != null && !string.IsNullOrWhiteSpace(player.Name);
        var botRunning = bot != null && bot.Running;
        var botPaused = botRunning && bot.Paused;
        var botDisconnected = Game.Started && !clientConnected;

        var stage = IpcTelemetryPayload.ComputeStage(
            processRunning: true,
            botInitialized,
            clientConnected,
            characterLoggedIn,
            botRunning,
            botPaused,
            botDisconnected,
            _lastError
        );

        var memoryBytes = 0L;
        try
        {
            using var current = Process.GetCurrentProcess();
            memoryBytes = current.WorkingSet64;
        }
        catch { }

        return new IpcTelemetryPayload
        {
            ProcessRunning = true,
            BotInitialized = botInitialized,
            ClientConnected = clientConnected,
            CharacterLoggedIn = characterLoggedIn,
            BotRunning = botRunning,
            BotPaused = botPaused,
            BotDisconnected = botDisconnected,
            Stage = stage,
            Status = IpcTelemetryPayload.ComputeStatus(stage),
            CharacterName = player?.Name ?? ProfileManager.SelectedCharacter ?? string.Empty,
            ServerName = Game.JoinedServer ?? string.Empty,
            BotbaseName = bot?.Botbase?.Name ?? string.Empty,
            ActivityState = bot?.ActivityState ?? string.Empty,
            AreaName = bot?.Botbase?.Area.Name ?? string.Empty,
            Level = player?.Level ?? 0,
            Health = player?.Health ?? 0,
            MaxHealth = player?.MaximumHealth ?? 0,
            Mana = player?.Mana ?? 0,
            MaxMana = player?.MaximumMana ?? 0,
            ProcessId = Environment.ProcessId,
            MemoryBytes = memoryBytes,
            LastError = _lastError,
            TimestampUtc = DateTime.UtcNow,
        };
    }

    public IpcAckPayload StartBot()
    {
        if (Kernel.Bot == null)
            return Fail("Local bot kernel is not initialized.");

        if (Kernel.Bot.Botbase == null)
            return Fail("No botbase is loaded in this child process.");

        _lastError = string.Empty;
        if (!Kernel.Bot.Running)
            Kernel.Bot.Start();
        else if (Kernel.Bot.Paused)
            Kernel.Bot.Resume();

        return new IpcAckPayload
        {
            Success = true,
            Message = "Bot started.",
            Telemetry = GetTelemetry(),
        };
    }

    public IpcAckPayload StopBot()
    {
        if (Kernel.Bot != null && Kernel.Bot.Running)
            Kernel.Bot.Stop();

        return new IpcAckPayload
        {
            Success = true,
            Message = "Bot stopped.",
            Telemetry = GetTelemetry(),
        };
    }

    public IpcAckPayload PauseBot()
    {
        if (Kernel.Bot == null || !Kernel.Bot.Running)
            return Fail("Bot is not running.");

        Kernel.Bot.Pause();
        return new IpcAckPayload
        {
            Success = true,
            Message = "Bot paused.",
            Telemetry = GetTelemetry(),
        };
    }

    public IpcAckPayload ResumeBot()
    {
        if (Kernel.Bot == null || !Kernel.Bot.Running)
            return Fail("Bot is not running.");

        Kernel.Bot.Resume();
        return new IpcAckPayload
        {
            Success = true,
            Message = "Bot resumed.",
            Telemetry = GetTelemetry(),
        };
    }

    public IpcAckPayload ReloadConfig()
    {
        var charName = Game.Player?.Name ?? ProfileManager.SelectedCharacter;
        if (string.IsNullOrWhiteSpace(charName))
            return Fail("Character name is not available for config reload.");

        PlayerConfig.Load(charName);
        if (Kernel.PluginManager?.Extensions != null && Game.Player != null)
        {
            foreach (var plugin in Kernel.PluginManager.Extensions.Values)
            {
                try
                {
                    plugin.OnLoadCharacter();
                }
                catch (Exception ex)
                {
                    Log.Debug($"[IPC] Plugin reload error: {ex.Message}");
                }
            }
        }

        return new IpcAckPayload
        {
            Success = true,
            Message = "Configuration reloaded.",
            Telemetry = GetTelemetry(),
        };
    }

    public void RequestShutdown()
    {
        try
        {
            Kernel.Bot?.Stop();
            GlobalConfig.Save();
            PlayerConfig.Save();
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
        }

        _onShutdownRequested?.Invoke();
    }

    private IpcAckPayload Fail(string message)
    {
        _lastError = message ?? "Unknown error.";
        return new IpcAckPayload
        {
            Success = false,
            Message = _lastError,
            Telemetry = GetTelemetry(),
        };
    }

    private void SubscribeEvents()
    {
        if (_subscribed || _disposed)
            return;

        EventManager.SubscribeEvent("OnStartBot", _stateChangedHandler);
        EventManager.SubscribeEvent("OnStopBot", _stateChangedHandler);
        EventManager.SubscribeEvent("OnPauseBot", _stateChangedHandler);
        EventManager.SubscribeEvent("OnResumeBot", _stateChangedHandler);
        EventManager.SubscribeEvent("OnLoadCharacter", _stateChangedHandler);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", _stateChangedHandler);
        EventManager.SubscribeEvent("OnAddLog", _logHandler);
        _subscribed = true;
    }

    private void UnsubscribeEvents()
    {
        if (!_subscribed)
            return;

        EventManager.UnsubscribeEvent("OnStartBot", _stateChangedHandler);
        EventManager.UnsubscribeEvent("OnStopBot", _stateChangedHandler);
        EventManager.UnsubscribeEvent("OnPauseBot", _stateChangedHandler);
        EventManager.UnsubscribeEvent("OnResumeBot", _stateChangedHandler);
        EventManager.UnsubscribeEvent("OnLoadCharacter", _stateChangedHandler);
        EventManager.UnsubscribeEvent("OnAgentServerDisconnected", _stateChangedHandler);
        EventManager.UnsubscribeEvent("OnAddLog", _logHandler);
        _subscribed = false;
    }

    private void OnStateChanged()
    {
        if (!_disposed)
            _ = _client.PushTelemetryAsync();
    }

    private void OnLogAdded(string message, LogLevel level)
    {
        if (_disposed)
            return;

        if (level is LogLevel.Error or LogLevel.Fatal)
            _lastError = message ?? string.Empty;

        _ = _client.SendLogAsync(level, message);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        UnsubscribeEvents();
        _client.Dispose();
    }
}
