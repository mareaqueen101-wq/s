using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Client;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.MultiChar.Ipc;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Runtime adapter bound to the bot engine hosted inside the current OasisBot process.
/// </summary>
public sealed class LocalBotRuntime : IBotInstanceRuntime
{
    private readonly Action<string, LogLevel> _logHandler;
    private string _boundCharacterName = string.Empty;
    private bool _subscribed;
    private bool _disposed;

    public bool IsCurrentProcess => true;
    public bool SupportsPause => true;

    public event Action<string, LogLevel> LogEmitted;

    public LocalBotRuntime()
    {
        _logHandler = OnCoreLogAdded;
    }

    public Task StartAsync(CharacterProfile profile, CharacterConfiguration configuration, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(profile);

        _boundCharacterName = profile.CharacterName;
        SubscribeToLogs();

        if (Kernel.Bot == null)
            throw new InvalidOperationException("The local bot engine is not initialized.");

        if (Kernel.Bot.Botbase == null)
            throw new InvalidOperationException("No botbase is loaded in the current OasisBot window.");

        if (configuration?.Settings != null && !string.IsNullOrWhiteSpace(profile.CharacterName))
        {
            var cloned = CharacterConfiguration.CloneSettings(configuration.Settings);
            PlayerConfig.ApplyProfile(cloned, profile.CharacterName);
        }

        if (!Kernel.Bot.Running)
            Kernel.Bot.Start();
        else if (Kernel.Bot.Paused)
            Kernel.Bot.Resume();

        LogEmitted?.Invoke($"Local runtime started for '{profile.CharacterName}'.", LogLevel.Notify);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken token)
    {
        if (Kernel.Bot != null && Kernel.Bot.Running)
            Kernel.Bot.Stop();

        LogEmitted?.Invoke($"Local runtime stopped for '{_boundCharacterName}'.", LogLevel.Notify);
        return Task.CompletedTask;
    }

    public Task PauseAsync(CancellationToken token)
    {
        if (Kernel.Bot == null || !Kernel.Bot.Running)
            return Task.CompletedTask;

        Kernel.Bot.Pause();
        LogEmitted?.Invoke($"Local runtime paused for '{_boundCharacterName}'.", LogLevel.Notify);
        return Task.CompletedTask;
    }

    public Task ResumeAsync(CancellationToken token)
    {
        if (Kernel.Bot == null || !Kernel.Bot.Running)
            return Task.CompletedTask;

        Kernel.Bot.Resume();
        LogEmitted?.Invoke($"Local runtime resumed for '{_boundCharacterName}'.", LogLevel.Notify);
        return Task.CompletedTask;
    }

    public Task<BotOperationResult> ReloadConfigAsync(CancellationToken token)
    {
        var charName = Game.Player?.Name ?? _boundCharacterName;
        if (string.IsNullOrWhiteSpace(charName))
        {
            return Task.FromResult(
                BotOperationResult.Fail(
                    string.Empty,
                    string.Empty,
                    BotInstanceStatus.Error,
                    "No character name available."
                )
            );
        }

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
                    Log.Debug($"[LocalBotRuntime] Plugin reload error: {ex.Message}");
                }
            }
        }

        LogEmitted?.Invoke($"Reloaded local configuration for '{charName}'.", LogLevel.Notify);
        var status = PollStatus().Status;
        return Task.FromResult(BotOperationResult.Ok(string.Empty, charName, status));
    }

    public Task<IpcLiveGameDataPayload> GetLiveGameDataAsync(CancellationToken token) =>
        Task.FromResult(LocalBotIpcHost.CaptureLiveGameData());

    public Task<IpcPartyMatchingPayload> RequestPartyMatchingListAsync(byte page, CancellationToken token) =>
        Task.FromResult(LocalBotIpcHost.CapturePartyMatchingList(page));

    public Task<IpcAckPayload> MoveToAsync(IpcMoveToPayload target, CancellationToken token) =>
        Task.FromResult(LocalBotIpcHost.TryMoveLocal(target));

    public BotRuntimePollResult PollStatus()
    {
        var bot = Kernel.Bot;
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var processId = ClientManager.ProcessId;
        if (processId <= 0)
            processId = Environment.ProcessId;
        var memoryBytes = 0L;
        try
        {
            using var current = Process.GetCurrentProcess();
            memoryBytes = current.WorkingSet64;
        }
        catch
        {
            // Working set query is best-effort.
        }

        var botInitialized = bot != null && bot.Botbase != null;
        var clientConnected =
            proxy != null && (Game.Clientless ? proxy.IsConnectedToAgentserver : proxy.ClientConnected);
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
            lastError: string.Empty
        );
        var status = IpcTelemetryPayload.ComputeStatus(stage);

        return new BotRuntimePollResult
        {
            Status = status,
            Stage = stage,
            ProcessRunning = true,
            BotInitialized = botInitialized,
            ClientConnected = clientConnected,
            CharacterLoggedIn = characterLoggedIn,
            BotRunning = botRunning,
            BotPaused = botPaused,
            IpcConnected = true,
            IpcStatus = "Local",
            LastHeartbeatUtc = DateTime.UtcNow,
            ProcessId = processId,
            MemoryBytes = memoryBytes,
            RegionId = player != null ? player.Position.Region.Id : (ushort)0,
            PosX = player != null ? player.Position.X : 0f,
            PosY = player != null ? player.Position.Y : 0f,
            PosZ = player != null ? player.Position.ZOffset : 0f,
            IsDead = player != null && player.State.LifeState == RSBot.Core.Objects.LifeState.Dead,
            IsTeleporting = player?.Teleportation?.IsTeleporting == true,
            ActivityState = bot?.ActivityState ?? string.Empty,
            AreaName = bot?.Botbase?.Area.Name ?? string.Empty,
            Level = player?.Level ?? 0,
            Health = player?.Health ?? 0,
            MaxHealth = player?.MaximumHealth ?? 0,
            Mana = player?.Mana ?? 0,
            MaxMana = player?.MaximumMana ?? 0,
            ServerName = Game.JoinedServer ?? string.Empty,
            CharacterName = player?.Name ?? string.Empty,
        };
    }

    private void SubscribeToLogs()
    {
        if (_subscribed || _disposed)
            return;

        EventManager.SubscribeEvent("OnAddLog", _logHandler);
        _subscribed = true;
    }

    private void UnsubscribeFromLogs()
    {
        if (!_subscribed)
            return;

        EventManager.UnsubscribeEvent("OnAddLog", _logHandler);
        _subscribed = false;
    }

    private void OnCoreLogAdded(string message, LogLevel level)
    {
        if (!_disposed && !string.IsNullOrEmpty(message))
            LogEmitted?.Invoke(message, level);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        UnsubscribeFromLogs();
    }
}
