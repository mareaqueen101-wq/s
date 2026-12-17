using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;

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
            RegionId = player != null ? player.Position.Region.Id : (ushort)0,
            PosX = player != null ? player.Position.X : 0f,
            PosY = player != null ? player.Position.Y : 0f,
            PosZ = player != null ? player.Position.ZOffset : 0f,
            IsDead = player != null && player.State.LifeState == LifeState.Dead,
            IsTeleporting = player?.Teleportation?.IsTeleporting == true,
            LastError = _lastError,
            TimestampUtc = DateTime.UtcNow,
        };
    }

    public IpcLiveGameDataPayload GetLiveGameData() => CaptureLiveGameData();

    /// <summary>
    /// Captures real learned skills, active position, party members, and inventory items from the
    /// live OasisBot session. Returns an honest offline payload when no game session is active.
    /// </summary>
    public static IpcLiveGameDataPayload CaptureLiveGameData()
    {
        var proxy = Kernel.Proxy;
        var player = Game.Player;
        var clientConnected =
            proxy != null && (Game.Clientless ? proxy.IsConnectedToAgentserver : proxy.ClientConnected);
        var hasLiveSession = Game.Ready && player != null && !string.IsNullOrWhiteSpace(player.Name);

        var payload = new IpcLiveGameDataPayload
        {
            HasLiveSession = hasLiveSession,
            ClientConnected = clientConnected,
            CharacterName = player?.Name ?? ProfileManager.SelectedCharacter ?? string.Empty,
            ServerName = Game.JoinedServer ?? string.Empty,
            CurrentAreaName = Kernel.Bot?.Botbase?.Area.Name ?? string.Empty,
            CapturedAtUtc = DateTime.UtcNow,
        };

        if (!hasLiveSession)
        {
            payload.DataSourceMessage = clientConnected
                ? "Game client connected, waiting for character login to populate live game data."
                : "No active game session. Log in to populate live skills, party members, inventory, and coordinates.";
            return payload;
        }

        payload.RegionId = player.Position.Region.Id;
        payload.PosX = player.Position.X;
        payload.PosY = player.Position.Y;
        payload.PosZ = player.Position.ZOffset;
        payload.IsDead = player.State.LifeState == LifeState.Dead;
        payload.IsTeleporting = player.Teleportation?.IsTeleporting == true;

        try
        {
            var skills = player.Skills?.KnownSkills;
            if (skills != null)
            {
                foreach (var skill in skills)
                {
                    if (skill == null)
                        continue;

                    var rec = skill.Record;
                    payload.KnownSkills.Add(
                        new IpcSkillInfo
                        {
                            Id = skill.Id,
                            Name = rec?.GetRealName() ?? $"Skill #{skill.Id}",
                            CodeName = rec?.Basic_Code ?? string.Empty,
                            Level = (byte)(rec?.Basic_Level ?? 0),
                            MasteryId = (uint)(rec?.ReqCommon_Mastery1 ?? 0),
                            IsPassive = rec != null && rec.Basic_Activity == 0,
                            TargetsEnemy = rec != null && (rec.TargetGroup_Enemy_M || rec.TargetGroup_Enemy_P),
                            TargetsSelf = rec != null && rec.TargetGroup_Self,
                            TargetsParty = rec != null && (rec.TargetGroup_Party || rec.TargetGroup_Ally),
                        }
                    );
                }
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"[IPC] Unable to snapshot known skills: {ex.Message}");
        }

        try
        {
            var members = Game.Party?.Members;
            if (members != null)
            {
                foreach (var member in members.Where(m => m != null && !string.IsNullOrWhiteSpace(m.Name)))
                    payload.PartyMembers.Add(member.Name);
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"[IPC] Unable to snapshot party members: {ex.Message}");
        }

        try
        {
            var items = player.Inventory?.GetNormalPartItems();
            if (items != null)
            {
                foreach (var item in items.Take(128))
                {
                    if (item == null)
                        continue;

                    var rec = item.Record;
                    payload.InventoryItems.Add(
                        new IpcItemInfo
                        {
                            ItemId = item.ItemId,
                            CodeName = rec?.CodeName ?? string.Empty,
                            Name = rec?.GetRealName() ?? $"Item #{item.ItemId}",
                            Slot = item.Slot,
                            Amount = item.Amount,
                        }
                    );
                }
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"[IPC] Unable to snapshot inventory items: {ex.Message}");
        }

        payload.DataSourceMessage =
            $"Live data captured for '{payload.CharacterName}' ({payload.KnownSkills.Count} skills, "
            + $"{payload.PartyMembers.Count} party members, {payload.InventoryItems.Count} inventory items).";
        return payload;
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
