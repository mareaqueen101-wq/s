using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
        _client.ErrorReceived += err => Log.Debug($"[IPC] Client read error: {err}");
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
            IsDead = player != null && player.State.LifeState == Objects.LifeState.Dead,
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
        payload.IsDead = player.State?.LifeState == Objects.LifeState.Dead;
        payload.IsTeleporting = player.Teleportation?.IsTeleporting == true;

        try
        {
            var skills = player.Skills?.KnownSkills?.ToArray();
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
                            IsPassive = skill.IsPassive,
                            IsAttack = skill.IsAttack,
                            IsLowLevel = rec != null && skill.IsLowLevel(),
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
            payload.IsPartial = true;
            payload.Warnings.Add($"Skills snapshot incomplete: {ex.Message}");
            Log.Debug($"[IPC] Unable to snapshot known skills: {ex.Message}");
        }

        try
        {
            if (player.TryGetAbilitySkills(out var abilitySkills))
            {
                foreach (var skill in abilitySkills.Where(skill => skill != null))
                {
                    if (payload.KnownSkills.Any(existing => existing.Id == skill.Id))
                        continue;

                    var rec = skill.Record;
                    payload.KnownSkills.Add(
                        new IpcSkillInfo
                        {
                            Id = skill.Id,
                            Name = rec?.GetRealName() ?? $"Ability #{skill.Id}",
                            CodeName = rec?.Basic_Code ?? string.Empty,
                            Level = (byte)(rec?.Basic_Level ?? 0),
                            MasteryId = (uint)(rec?.ReqCommon_Mastery1 ?? 0),
                            IsPassive = skill.IsPassive,
                            IsAbility = true,
                            IsAttack = rec != null && skill.IsAttack,
                            IsLowLevel = rec != null && skill.IsLowLevel(),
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
            payload.IsPartial = true;
            payload.Warnings.Add($"Ability skills snapshot incomplete: {ex.Message}");
            Log.Debug($"[IPC] Unable to snapshot ability skills: {ex.Message}");
        }

        try
        {
            var masteries = player.Skills?.Masteries?.ToArray();
            if (masteries != null)
            {
                foreach (var mastery in masteries)
                {
                    if (mastery?.Record == null)
                        continue;

                    var nameCode = mastery.Record.NameCode ?? string.Empty;
                    payload.KnownMasteries.Add(
                        new IpcMasteryInfo
                        {
                            Id = mastery.Id,
                            Level = mastery.Level,
                            NameCode = nameCode,
                            Name = Game.ReferenceManager.GetTranslation(nameCode),
                        }
                    );
                }
            }
        }
        catch (Exception ex)
        {
            payload.IsPartial = true;
            payload.Warnings.Add($"Mastery snapshot incomplete: {ex.Message}");
            Log.Debug($"[IPC] Unable to snapshot masteries: {ex.Message}");
        }

        try
        {
            var buffs = player.State?.ActiveBuffs?.ToArray();
            if (buffs != null)
            {
                foreach (var buff in buffs)
                {
                    if (buff == null)
                        continue;

                    var rec = buff.Record;
                    payload.ActiveBuffs.Add(
                        new IpcSkillInfo
                        {
                            Id = buff.Id,
                            Name = rec?.GetRealName() ?? $"Buff #{buff.Id}",
                            CodeName = rec?.Basic_Code ?? string.Empty,
                            Level = (byte)(rec?.Basic_Level ?? 0),
                            MasteryId = (uint)(rec?.ReqCommon_Mastery1 ?? 0),
                            IsPassive = buff.IsPassive,
                            IsAttack = buff.IsAttack,
                            IsLowLevel = rec != null && buff.IsLowLevel(),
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
            payload.IsPartial = true;
            payload.Warnings.Add($"Active buffs snapshot incomplete: {ex.Message}");
            Log.Debug($"[IPC] Unable to snapshot active buffs: {ex.Message}");
        }

        try
        {
            var members = Game.Party?.Members?.ToArray();
            if (members != null)
            {
                foreach (var member in members.Where(m => m != null && !string.IsNullOrWhiteSpace(m.Name)))
                {
                    payload.PartyMembers.Add(member.Name);
                    payload.LivePartyMembers.Add(
                        new IpcPartyMemberInfo
                        {
                            Name = member.Name,
                            Level = member.Level,
                            Guild = member.Guild ?? string.Empty,
                            MasteryId1 = member.MasteryId1,
                            MasteryId2 = member.MasteryId2,
                            Position = member.Position.ToString(),
                        }
                    );
                }
            }
        }
        catch (Exception ex)
        {
            payload.IsPartial = true;
            payload.Warnings.Add($"Party snapshot incomplete: {ex.Message}");
            Log.Debug($"[IPC] Unable to snapshot party members: {ex.Message}");
        }

        try
        {
            var items = player.Inventory?.GetNormalPartItems()?.ToArray();
            if (items != null)
            {
                payload.TotalInventoryCount = items.Length;
                const int maxInventoryItems = 128;
                if (items.Length > maxInventoryItems)
                {
                    payload.InventoryTruncated = true;
                    payload.Warnings.Add($"Inventory capped at {maxInventoryItems} of {items.Length} items.");
                }

                foreach (var item in items.Take(maxInventoryItems))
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
            payload.IsPartial = true;
            payload.Warnings.Add($"Inventory snapshot incomplete: {ex.Message}");
            Log.Debug($"[IPC] Unable to snapshot inventory items: {ex.Message}");
        }

        var stateTags = new List<string>();
        if (payload.IsDead)
            stateTags.Add("dead");
        if (payload.IsTeleporting)
            stateTags.Add("teleporting");
        if (payload.IsPartial)
            stateTags.Add("partial");
        var suffix = stateTags.Count > 0 ? $" [{string.Join(", ", stateTags)}]" : string.Empty;
        payload.DataSourceMessage =
            $"Live data captured for '{payload.CharacterName}'{suffix} ({payload.KnownSkills.Count} skills, "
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
            GlobalConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);
            PlayerConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);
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
