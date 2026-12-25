using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Extensions;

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
    /// Requests one page of the party matching list from the live session via the
    /// plugin-registered provider (see <see cref="IpcCommandProviders.PartyMatchingList" />).
    /// </summary>
    public IpcPartyMatchingPayload GetPartyMatchingList(byte page) => CapturePartyMatchingList(page);

    /// <summary>
    /// Moves this process's own live character to a map position (click-to-move forwarded
    /// from a Configure Character dialog editing this instance's character).
    /// </summary>
    public IpcAckPayload MoveTo(IpcMoveToPayload target) => TryMoveLocal(target);

    /// <summary>
    /// Moves this process's own live character to the given map position. Shared by the IPC
    /// command handler and the in-process runtime; honest failure when no session is active.
    /// </summary>
    public static IpcAckPayload TryMoveLocal(IpcMoveToPayload target)
    {
        var player = Game.Player;
        if (target == null || !Game.Ready || player == null)
            return new IpcAckPayload { Success = false, Message = "No live character session to move." };

        try
        {
            var destination = new Objects.Position(
                new Objects.Region(target.RegionId),
                target.XOffset,
                target.YOffset,
                target.ZOffset
            );
            return player.MoveTo(destination, false)
                ? new IpcAckPayload { Success = true, Message = "Move requested." }
                : new IpcAckPayload { Success = false, Message = "The live session rejected the move." };
        }
        catch (Exception ex)
        {
            return new IpcAckPayload { Success = false, Message = ex.Message };
        }
    }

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
        payload.PosXOffset = player.Position.XOffset;
        payload.PosYOffset = player.Position.YOffset;
        payload.RegionSectorX = player.Position.Region.X;
        payload.RegionSectorY = player.Position.Region.Y;
        payload.Angle = player.Position.Angle;
        payload.InventoryCapacity = player.Inventory?.NormalPartSize ?? 0;
        payload.Statistics = CaptureStatistics();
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
                            IsPassive = rec != null && rec.Basic_Activity == 0,
                            TargetsEnemy = rec != null && (rec.TargetGroup_Enemy_M || rec.TargetGroup_Enemy_P),
                            TargetsSelf = rec != null && rec.TargetGroup_Self,
                            TargetsParty = rec != null && (rec.TargetGroup_Party || rec.TargetGroup_Ally),
                            IsAttack = rec != null && skill.IsAttack,
                            IsImbue = rec != null && skill.IsImbue,
                            IsLowLevel = rec != null && skill.IsLowLevel(),
                            MasteryName = rec != null ? GetMasteryName(rec.ReqCommon_Mastery1) : string.Empty,
                            MasteryLevel = rec != null ? GetMasteryLevel(rec.ReqCommon_Mastery1) : (byte)0,
                            IconFile = rec?.UI_IconFile ?? string.Empty,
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
            var members = Game.Party?.Members?.ToArray();
            if (members != null)
            {
                foreach (var member in members.Where(m => m != null && !string.IsNullOrWhiteSpace(m.Name)))
                    payload.PartyMembers.Add(member.Name);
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
                            IconFile = rec?.AssocFileIcon ?? string.Empty,
                            OptLevel = item.OptLevel,
                            IsEquip = rec != null && rec.IsEquip,
                            RarityName = rec != null && rec.IsEquip ? rec.GetRarityName() : string.Empty,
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

        try
        {
            const int maxMapEntities = 160;
            var playerPosition = player.Position;
            var mapEntitiesCapped = false;

            void AddEntity(
                IpcMapEntityKind kind,
                string name,
                string typeLabel,
                byte level,
                Objects.Position position,
                float? maxDistance = null
            )
            {
                // Grid rows are ungated to mirror the live map path; only the party list
                // keeps a range check (the map applies its own marker range per entity).
                if (maxDistance.HasValue && playerPosition.DistanceTo(position) > maxDistance.Value)
                    return;

                if (payload.MapEntities.Count >= maxMapEntities)
                {
                    mapEntitiesCapped = true;
                    return;
                }

                payload.MapEntities.Add(
                    new IpcMapEntityInfo
                    {
                        Kind = kind,
                        Name = name ?? string.Empty,
                        TypeLabel = typeLabel ?? string.Empty,
                        Level = level,
                        RegionId = position.Region.Id,
                        XOffset = position.XOffset,
                        YOffset = position.YOffset,
                        ZOffset = position.ZOffset,
                    }
                );
            }

            // Each kind is captured on its own so one bad spawn entry cannot empty the
            // whole map snapshot (the failure is reported honestly as a partial capture).
            void CaptureKind(string label, System.Action capture)
            {
                try
                {
                    capture();
                }
                catch (Exception ex)
                {
                    payload.IsPartial = true;
                    payload.Warnings.Add($"{label} map entities skipped: {ex.Message}");
                    Log.Debug($"[IPC] {label} map snapshot failed: {ex.Message}");
                }
            }

            CaptureKind(
                "Monsters",
                () =>
                {
                    if (SpawnManager.TryGetEntities<Objects.Spawn.SpawnedMonster>(out var monsters))
                    {
                        foreach (var entry in monsters)
                        {
                            var isUnique =
                                entry.Rarity is Objects.MonsterRarity.Unique or Objects.MonsterRarity.Unique2;
                            var kind = isUnique ? IpcMapEntityKind.Unique : IpcMapEntityKind.Monster;
                            AddEntity(
                                kind,
                                entry.Record?.GetRealName(),
                                entry.Rarity.GetName(),
                                entry.Record?.Level ?? 0,
                                entry.Movement.Source
                            );
                        }
                    }
                }
            );

            CaptureKind(
                "Players",
                () =>
                {
                    if (SpawnManager.TryGetEntities<Objects.Spawn.SpawnedPlayer>(out var players))
                    {
                        foreach (var entry in players)
                        {
                            if (Game.Party?.GetMemberByName(entry.Name) != null)
                                continue;

                            AddEntity(IpcMapEntityKind.Player, entry.Name, "Player", 0, entry.Movement.Source);
                        }
                    }
                }
            );

            CaptureKind(
                "NPCs",
                () =>
                {
                    if (SpawnManager.TryGetEntities<Objects.Spawn.SpawnedNpcNpc>(out var npcs))
                    {
                        foreach (var entry in npcs)
                        {
                            AddEntity(
                                IpcMapEntityKind.Npc,
                                entry.Record?.GetRealName(),
                                entry.UniqueId.ToString(),
                                entry.Record?.Level ?? 0,
                                entry.Movement.Source
                            );
                        }
                    }
                }
            );

            CaptureKind(
                "COS",
                () =>
                {
                    if (SpawnManager.TryGetEntities<Objects.Spawn.SpawnedCos>(out var coses))
                    {
                        foreach (var entry in coses)
                        {
                            // Avoid painting the main player's own vehicle.
                            if (Game.Player.Vehicle?.UniqueId == entry.UniqueId)
                                continue;

                            AddEntity(
                                IpcMapEntityKind.Cos,
                                entry.Name,
                                entry.Record?.GetRealName(),
                                entry.Record?.Level ?? 0,
                                entry.Movement.Source
                            );
                        }
                    }
                }
            );

            CaptureKind(
                "Party",
                () =>
                {
                    if (Game.Party?.Members != null)
                    {
                        foreach (var member in Game.Party.Members.ToArray())
                        {
                            if (member.Name == player.Name)
                                continue;

                            // The live map only lists party members within 50 units.
                            AddEntity(
                                IpcMapEntityKind.Party,
                                member.Name,
                                "Party Member",
                                member.Level,
                                member.Position,
                                50f
                            );
                        }
                    }
                }
            );

            CaptureKind(
                "Portals",
                () =>
                {
                    if (SpawnManager.TryGetEntities<Objects.Spawn.SpawnedPortal>(out var portals))
                    {
                        foreach (var entry in portals)
                        {
                            AddEntity(
                                IpcMapEntityKind.Portal,
                                entry.Record?.GetRealName(),
                                "Teleport",
                                0,
                                entry.Movement.Source
                            );
                        }
                    }
                }
            );

            if (mapEntitiesCapped)
                payload.Warnings.Add($"Map entities capped at {maxMapEntities} spawns.");
        }
        catch (Exception ex)
        {
            payload.IsPartial = true;
            payload.Warnings.Add($"Map entity snapshot incomplete: {ex.Message}");
            Log.Debug($"[IPC] Unable to snapshot map entities: {ex.Message}");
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
            $"Live data captured for '{payload.CharacterName}'{suffix} ({payload.MapEntities.Count} map entities, "
            + $"{payload.KnownSkills.Count} skills, {payload.PartyMembers.Count} party members, "
            + $"{payload.InventoryItems.Count} inventory items).";
        return payload;
    }

    /// <summary>
    /// Translates a mastery id to its localized name for the skill book grouping.
    /// </summary>
    private static string GetMasteryName(int masteryId)
    {
        if (masteryId <= 0)
            return string.Empty;

        var record = Game.ReferenceManager.GetRefSkillMastery((uint)masteryId);
        if (record == null)
            return string.Empty;

        try
        {
            return Game.ReferenceManager.GetTranslation(record.NameCode) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Returns the character's level in the given mastery (0 when not learned).
    /// </summary>
    private static byte GetMasteryLevel(int masteryId)
    {
        if (masteryId <= 0)
            return 0;

        try
        {
            return Game.Player?.Skills?.GetMasteryInfoById((uint)masteryId)?.Level ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Captures one page of the party matching list from the live session through the
    /// plugin-registered provider. Returns an honest failure when no provider is
    /// registered (plugin not loaded) or no live session exists.
    /// </summary>
    public static IpcPartyMatchingPayload CapturePartyMatchingList(byte page)
    {
        var provider = IpcCommandProviders.PartyMatchingList;
        if (provider == null)
        {
            return new IpcPartyMatchingPayload
            {
                Success = false,
                Message = "Party matching provider is not available.",
            };
        }

        try
        {
            var captured = provider(page);
            if (captured != null)
                return captured;

            return new IpcPartyMatchingPayload
            {
                Success = false,
                Message = "Party matching provider returned no data.",
            };
        }
        catch (Exception ex)
        {
            Log.Debug($"[IPC] Party matching capture failed: {ex.Message}");
            return new IpcPartyMatchingPayload { Success = false, Message = ex.Message };
        }
    }

    /// <summary>
    /// Captures the statistics calculator values through the plugin-registered provider.
    /// </summary>
    public static List<IpcStatisticInfo> CaptureStatistics()
    {
        var provider = IpcCommandProviders.Statistics;
        if (provider == null)
            return new List<IpcStatisticInfo>();

        try
        {
            return provider() ?? new List<IpcStatisticInfo>();
        }
        catch (Exception ex)
        {
            Log.Debug($"[IPC] Statistics capture failed: {ex.Message}");
            return new List<IpcStatisticInfo>();
        }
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
