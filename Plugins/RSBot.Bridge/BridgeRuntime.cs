using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Chat;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.Network;
using RSBot.Core.Objects.Inventory;
using RSBot.Core.Objects.Party;
using RSBot.Core.Objects.Quests;
using RSBot.Core.Objects.Skill;
using RSBot.Core.Objects.Spawn;
using RSBot.Core.Plugins;
using RSBot.Statistics.Stats;

namespace RSBot.Bridge;

internal interface IBridgeRuntime
{
    object CaptureStatus();
    object CaptureCharacterStats();
    object CaptureInventory();
    object SearchItems(string query, string category, int degreeFrom, int degreeTo, string gender, bool rareOnly);
    object CapturePickupSettings();
    object CaptureShoppingSettings();
    object CapturePartyStatus();
    object CaptureQuestStatus();
    object CaptureMapStatus();
    object CaptureLureSettings();
    object CaptureTradeSettings();
    object CaptureAlchemySettings();
    object CaptureStatistics();
    object CaptureMultiCharacterStatus();
    object CaptureServerInformation();
    object CaptureCommandCenterStatus();
    object CapturePythonPluginStatus();
    object CaptureProfileStatus();
    object CaptureBotbaseStatus();
    object CaptureGeneralSettings();
    object CaptureTrainingSettings();
    object CaptureSkillSettings();
    object CaptureProtectionSettings();
    object CaptureSessionStatus();
    void UpdateSessionStatus(LocalSessionSnapshot status);
    InteractivePromptDescriptor[] CapturePendingPrompts();
    Task<BridgeCommandResult> ExecuteLifecycleCommandAsync(string command, CancellationToken token);
    Task<BridgeCommandResult> ExecuteChatCommandAsync(
        string command,
        string chatType,
        string recipient,
        string message,
        string confirmationId,
        CancellationToken token
    );
    Task<BridgeCommandResult> ExecuteConfigurationCommandAsync(
        string command,
        string profileName,
        string botbaseName,
        string settingName,
        string settingValue,
        CancellationToken token
    );
    Task<BridgeCommandResult> ExecuteUiCommandAsync(string command, CancellationToken token);
    Task<BridgeCommandResult> ExecuteSessionCommandAsync(string command, string characterName, CancellationToken token);
    BridgeCommandResult SubmitPromptResponse(string requestId, string response);
    void OnCommandResponseSent(string command, bool sent, CancellationToken token);
}

internal interface IBridgeEventSource
{
    void Subscribe(
        Action statusChanged,
        Action characterChanged,
        Action statsChanged,
        Action<string, LogLevel> logAdded,
        Action<LocalSessionSnapshot> sessionChanged,
        Action<string[]> charactersAvailable,
        Action<InteractivePromptDescriptor> promptCreated,
        Action<string> promptClosed,
        Action<string, string, RSBot.Core.Objects.ChatType> chatMessageReceived
    );
    void Unsubscribe(
        Action statusChanged,
        Action characterChanged,
        Action statsChanged,
        Action<string, LogLevel> logAdded,
        Action<LocalSessionSnapshot> sessionChanged,
        Action<string[]> charactersAvailable,
        Action<InteractivePromptDescriptor> promptCreated,
        Action<string> promptClosed,
        Action<string, string, RSBot.Core.Objects.ChatType> chatMessageReceived
    );
}

internal sealed class EventManagerBridgeEventSource : IBridgeEventSource
{
    public void Subscribe(
        Action statusChanged,
        Action characterChanged,
        Action statsChanged,
        Action<string, LogLevel> logAdded,
        Action<LocalSessionSnapshot> sessionChanged,
        Action<string[]> charactersAvailable,
        Action<InteractivePromptDescriptor> promptCreated,
        Action<string> promptClosed,
        Action<string, string, RSBot.Core.Objects.ChatType> chatMessageReceived
    )
    {
        EventManager.SubscribeEvent("OnStartBot", statusChanged);
        EventManager.SubscribeEvent("OnStopBot", statusChanged);
        EventManager.SubscribeEvent("OnPauseBot", statusChanged);
        EventManager.SubscribeEvent("OnResumeBot", statusChanged);
        EventManager.SubscribeEvent("OnLoadCharacter", characterChanged);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", characterChanged);
        EventManager.SubscribeEvent("OnUpdateHP", statsChanged);
        EventManager.SubscribeEvent("OnUpdateMP", statsChanged);
        EventManager.SubscribeEvent("OnUpdateHPMP", statsChanged);
        EventManager.SubscribeEvent("OnLoadCharacterStats", statsChanged);
        EventManager.SubscribeEvent("OnAddLog", logAdded);
        EventManager.SubscribeEvent("OnBridgeSessionStateChanged", sessionChanged);
        EventManager.SubscribeEvent("OnBridgeCharacterList", charactersAvailable);
        EventManager.SubscribeEvent("OnMessageReceived", chatMessageReceived);
        InteractivePromptBroker.PromptCreated += promptCreated;
        InteractivePromptBroker.PromptClosed += promptClosed;
    }

    public void Unsubscribe(
        Action statusChanged,
        Action characterChanged,
        Action statsChanged,
        Action<string, LogLevel> logAdded,
        Action<LocalSessionSnapshot> sessionChanged,
        Action<string[]> charactersAvailable,
        Action<InteractivePromptDescriptor> promptCreated,
        Action<string> promptClosed,
        Action<string, string, RSBot.Core.Objects.ChatType> chatMessageReceived
    )
    {
        EventManager.UnsubscribeEvent("OnStartBot", statusChanged);
        EventManager.UnsubscribeEvent("OnStopBot", statusChanged);
        EventManager.UnsubscribeEvent("OnPauseBot", statusChanged);
        EventManager.UnsubscribeEvent("OnResumeBot", statusChanged);
        EventManager.UnsubscribeEvent("OnLoadCharacter", characterChanged);
        EventManager.UnsubscribeEvent("OnAgentServerDisconnected", characterChanged);
        EventManager.UnsubscribeEvent("OnUpdateHP", statsChanged);
        EventManager.UnsubscribeEvent("OnUpdateMP", statsChanged);
        EventManager.UnsubscribeEvent("OnUpdateHPMP", statsChanged);
        EventManager.UnsubscribeEvent("OnLoadCharacterStats", statsChanged);
        EventManager.UnsubscribeEvent("OnAddLog", logAdded);
        EventManager.UnsubscribeEvent("OnBridgeSessionStateChanged", sessionChanged);
        EventManager.UnsubscribeEvent("OnBridgeCharacterList", charactersAvailable);
        EventManager.UnsubscribeEvent("OnMessageReceived", chatMessageReceived);
        InteractivePromptBroker.PromptCreated -= promptCreated;
        InteractivePromptBroker.PromptClosed -= promptClosed;
    }
}

internal sealed class BridgeCommandResult
{
    public bool Success { get; }
    public string Error { get; }
    public string Warning { get; }
    public object Data { get; }

    public BridgeCommandResult(bool success, string error = null, string warning = null, object data = null)
    {
        Success = success;
        Error = error;
        Warning = warning;
        Data = data;
    }
}

internal sealed class AppBridgeRuntime : IBridgeRuntime
{
    private static readonly TimeSpan UiCallbackTimeout = TimeSpan.FromSeconds(2);
    private readonly SynchronizationContext _uiContext;
    private readonly PartyJoinSelectionStore _partyJoinSelections = new();
    private readonly BridgeDestructiveConfirmationFlow _destructiveConfirmations = new();
    private object _sessionStatus = new { generalAvailable = false, statusKnown = false };
    private int _shutdownRequested;

    public AppBridgeRuntime(SynchronizationContext uiContext)
    {
        _uiContext = uiContext;
    }

    public async Task<BridgeCommandResult> ExecuteUiCommandAsync(string command, CancellationToken token)
    {
        if (string.Equals(command, "shutdown", StringComparison.Ordinal))
        {
            if (_uiContext == null)
                return new BridgeCommandResult(false, error: "Windows UI synchronization context is unavailable.");

            if (Interlocked.CompareExchange(ref _shutdownRequested, 1, 0) != 0)
                return new BridgeCommandResult(true, data: new { message = "Safe shutdown is already requested." });

            return new BridgeCommandResult(true, data: new { message = "Safe shutdown requested." });
        }

        if (string.Equals(command, "leaveParty", StringComparison.Ordinal))
        {
            if (Game.Player == null)
                return new BridgeCommandResult(false, error: "A loaded character is required to leave a party.");
            if (Kernel.Bot?.Running == true)
                return new BridgeCommandResult(false, error: "Stop the bot before leaving the party.");
            if (Game.Party?.IsInParty != true)
                return new BridgeCommandResult(false, error: "The loaded character is not currently in a party.");

            var leaveRequested = false;
            var leaveResult = await InvokeOnUiAsync(
                    () =>
                    {
                        if (Game.Player == null || Kernel.Bot?.Running == true || Game.Party?.IsInParty != true)
                            return new UiActionResult(translationFound: true);
                        Game.Party.Leave();
                        leaveRequested = true;
                        return new UiActionResult(translationFound: true);
                    },
                    token
                )
                .ConfigureAwait(false);
            return leaveResult.Succeeded && leaveRequested
                ? new BridgeCommandResult(true, data: new { accepted = true, action = "leaveParty" })
                : new BridgeCommandResult(
                    false,
                    error: "Party state changed or the leave request could not be dispatched."
                );
        }

        var eventName = command switch
        {
            "showWindow" => "OnBridgeShowWindow",
            "hideWindow" => "OnBridgeHideWindow",
            _ => null,
        };
        if (eventName == null)
            return new BridgeCommandResult(false, error: "Unsupported UI command.");

        var dispatch = await InvokeOnUiAsync(
                () =>
                {
                    EventManager.FireEvent(eventName);
                    return new UiActionResult(translationFound: true);
                },
                token
            )
            .ConfigureAwait(false);
        if (!dispatch.Succeeded)
            return new BridgeCommandResult(false, error: $"Could not execute {command}: {dispatch.Error}");

        return new BridgeCommandResult(
            true,
            data: new { message = command == "showWindow" ? "Window shown." : "Window hidden." }
        );
    }

    public void OnCommandResponseSent(string command, bool sent, CancellationToken token)
    {
        if (!string.Equals(command, "shutdown", StringComparison.Ordinal))
            return;

        if (!sent)
        {
            Interlocked.CompareExchange(ref _shutdownRequested, 0, 1);
            return;
        }

        if (Interlocked.CompareExchange(ref _shutdownRequested, 2, 1) == 1)
            _ = RequestSafeShutdownAsync(token);
    }

    private async Task RequestSafeShutdownAsync(CancellationToken token)
    {
        try
        {
            var dispatch = await InvokeOnUiAsync(
                    () =>
                    {
                        EventManager.FireEvent("OnBridgeShutdownRequested");
                        return new UiActionResult(translationFound: true);
                    },
                    token
                )
                .ConfigureAwait(false);
            if (!dispatch.Succeeded)
                Log.Error($"[RSBot.Bridge] Safe shutdown could not reach the UI: {dispatch.Error}");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Error($"[RSBot.Bridge] Safe shutdown request failed: {ex.Message}");
        }
    }

    public async Task<BridgeCommandResult> ExecuteConfigurationCommandAsync(
        string command,
        string profileName,
        string botbaseName,
        string settingName,
        string settingValue,
        CancellationToken token
    )
    {
        try
        {
            switch (command)
            {
                case "prepareProfileDelete":
                    return await PrepareProfileDeleteAsync(profileName, settingValue, token).ConfigureAwait(false);

                case "deleteProfile":
                    return await DeleteProfileAsync(profileName, settingValue, token).ConfigureAwait(false);

                case "createProfile":
                    return await InvokeConfigurationOnUiAsync(
                            () =>
                            {
                                if (InstanceRuntimeContext.IsIsolated)
                                    return new BridgeCommandResult(
                                        false,
                                        error: "Profile changes are disabled in an isolated instance."
                                    );
                                if (!ProfileManager.CreateUnselected(profileName))
                                    return new BridgeCommandResult(
                                        false,
                                        error: "Profile name is invalid, already exists, or could not be saved."
                                    );
                                return new BridgeCommandResult(true, data: new { profileName, created = true });
                            },
                            token
                        )
                        .ConfigureAwait(false);

                case "selectProfile":
                    return await SelectProfileAsync(profileName, token).ConfigureAwait(false);

                case "selectBotbase":
                    return await SelectBotbaseAsync(botbaseName, token).ConfigureAwait(false);

                case "setProfileDialogPreference":
                    return await InvokeConfigurationOnUiAsync(
                            () =>
                            {
                                if (InstanceRuntimeContext.IsIsolated)
                                    return new BridgeCommandResult(
                                        false,
                                        error: "Shared profile preferences cannot be changed by an isolated instance."
                                    );
                                if (!bool.TryParse(settingValue, out var showDialog))
                                    return new BridgeCommandResult(false, error: "value must be true or false.");
                                if (!ProfileManager.TrySetShowProfileDialog(showDialog))
                                    return new BridgeCommandResult(
                                        false,
                                        error: "Profile dialog preference could not be saved."
                                    );
                                return new BridgeCommandResult(
                                    true,
                                    data: new { showProfileDialog = ProfileManager.ShowProfileDialog }
                                );
                            },
                            token
                        )
                        .ConfigureAwait(false);

                case "setGeneralSetting":
                    return await SetGeneralSettingAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "setQuestTracking":
                    return await SetQuestTrackingAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "prepareItemSell":
                    return await PrepareItemSellAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "sellItem":
                    return await SellItemAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "prepareItemUse":
                    return await PrepareItemUseAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "useItem":
                    return await UseItemAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "prepareItemDrop":
                    return await PrepareItemDropAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "dropItem":
                    return await DropItemAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "prepareStatPoint":
                    return await PrepareStatPointAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "spendStatPoint":
                    return await SpendStatPointAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "preparePartyKick":
                    return await PreparePartyKickAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "kickPartyMember":
                    return await KickPartyMemberAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "prepareQuestAbandon":
                    return await PrepareQuestAbandonAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "abandonQuest":
                    return await AbandonQuestAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "setPickupFilter":
                    return await SetPickupFilterAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "setShoppingFilter":
                    return await SetShoppingFilterAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "setShoppingSetting":
                    return await SetShoppingSettingAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "setShoppingListEntry":
                    return await SetShoppingListEntryAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "selectTarget":
                    return await SelectTargetAsync(settingName, token).ConfigureAwait(false);

                case "moveCharacter":
                    return await MoveCharacterAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "castSkill":
                    return await CastSkillAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "castAttackSkill":
                    return await CastAttackSkillAsync(settingName, settingValue, token).ConfigureAwait(false);

                case "multiCharacterAction":
                    return await ExecuteMultiCharacterActionAsync(settingName, settingValue, token)
                        .ConfigureAwait(false);

                case "selectMultiCharacterProfile":
                    return await SelectMultiCharacterProfileAsync(settingName, settingValue, token)
                        .ConfigureAwait(false);

                case "commandCenterAction":
                    return await ExecuteCommandCenterActionAsync(settingName, settingValue, token)
                        .ConfigureAwait(false);

                case "getPartyMatchingPage":
                    return await GetPartyMatchingPageAsync(settingName, token).ConfigureAwait(false);

                case "joinMatchingParty":
                    return await JoinMatchingPartyAsync(settingName, token).ConfigureAwait(false);

                case "invitePartyMember":
                    return await InvitePartyMemberAsync(settingName, token).ConfigureAwait(false);

                case "setLureCenter":
                    return await SetLureCenterAsync(token).ConfigureAwait(false);

                case "setTrainingSetting":
                case "setSkillSetting":
                case "setProtectionSetting":
                case "setLureSetting":
                case "setTradeSetting":
                case "setPartySetting":
                case "setTrainingArea":
                case "setWalkbackScript":
                case "setAttackSkills":
                case "setBuffSkills":
                    return await SetPlayerSettingAsync(command, settingName, settingValue, token).ConfigureAwait(false);

                default:
                    return new BridgeCommandResult(false, error: "Unsupported configuration command.");
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[RSBot.Bridge] Configuration command {command} failed: {ex.Message}");
            return new BridgeCommandResult(false, error: "Configuration operation failed.");
        }
    }

    private async Task<BridgeCommandResult> InvokeConfigurationOnUiAsync(
        Func<BridgeCommandResult> action,
        CancellationToken token
    )
    {
        BridgeCommandResult result = null;
        var dispatch = await InvokeOnUiAsync(
                () =>
                {
                    result = action();
                    return new UiActionResult(translationFound: true);
                },
                token
            )
            .ConfigureAwait(false);
        if (!dispatch.Succeeded)
            return new BridgeCommandResult(false, error: $"Configuration could not be applied: {dispatch.Error}");
        return result ?? new BridgeCommandResult(false, error: "Configuration action did not return a result.");
    }

    private async Task<BridgeCommandResult> SelectTargetAsync(string targetName, CancellationToken token)
    {
        if (
            string.IsNullOrWhiteSpace(targetName)
            || targetName.Length > 32
            || targetName != targetName.Trim()
            || targetName.Any(char.IsControl)
        )
            return new BridgeCommandResult(false, error: "setting must be an exact visible monster name.");

        var player = Game.Player;
        var proxy = Kernel.Proxy;
        if (!CanSelectTargetNow(player, proxy))
            return new BridgeCommandResult(false, error: "A connected character with a stopped bot is required.");
        if (!TryGetCurrentTarget(targetName, player, out var entity))
            return new BridgeCommandResult(false, error: "Target is not a current nearby live monster.");

        try
        {
            var selected = await Task.Run(
                    () =>
                    {
                        if (!CanSelectTargetNow(player, proxy) || !ReferenceEquals(player, Game.Player))
                            return false;
                        if (
                            !TryGetCurrentTarget(targetName, player, out var freshEntity)
                            || !ReferenceEquals(entity, freshEntity)
                        )
                            return false;
                        return freshEntity.TrySelect();
                    },
                    token
                )
                .ConfigureAwait(false);
            return selected
                ? new BridgeCommandResult(true, data: new { selected = true, targetId = entity.UniqueId })
                : new BridgeCommandResult(false, error: "Target changed or selection failed; no retry was attempted.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new BridgeCommandResult(false, error: "Target selection failed; no retry was attempted.");
        }
    }

    private static bool CanSelectTargetNow(RSBot.Core.Objects.Player player, object proxy)
    {
        return player != null
            && Game.Ready
            && ReferenceEquals(player, Game.Player)
            && proxy != null
            && ReferenceEquals(proxy, Kernel.Proxy)
            && Kernel.Proxy.IsConnectedToAgentserver
            && Kernel.Bot?.Running == false
            && player.State?.LifeState == RSBot.Core.Objects.LifeState.Alive
            && !player.Exchanging
            && !player.Untouchable;
    }

    private static bool TryGetCurrentTarget(
        string targetName,
        RSBot.Core.Objects.Player player,
        out SpawnedMonster entity
    )
    {
        entity = null;
        if (!SpawnManager.TryGetEntities<SpawnedMonster>(out var entities))
            return false;

        var matches = entities
            .Where(candidate =>
                candidate != null
                && string.Equals(candidate.Record?.GetRealName(), targetName, StringComparison.Ordinal)
            )
            .Take(2)
            .ToArray();
        if (matches.Length != 1 || matches[0].State?.LifeState != RSBot.Core.Objects.LifeState.Alive)
            return false;
        entity = matches[0];

        var playerPosition = player.Movement.Source;
        var entityPosition = entity.Movement.Source;
        return playerPosition.Region.Id == entityPosition.Region.Id
            && playerPosition.WorldId == entityPosition.WorldId
            && playerPosition.LayerId == entityPosition.LayerId
            && entity.DistanceToPlayer <= 150;
    }

    private async Task<BridgeCommandResult> MoveCharacterAsync(string xText, string yText, CancellationToken token)
    {
        if (
            !float.TryParse(xText, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            || !float.TryParse(yText, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            || !float.IsFinite(x)
            || !float.IsFinite(y)
            || x is < 0 or > 1920
            || y is < 0 or > 1920
        )
            return new BridgeCommandResult(
                false,
                error: "setting/value must be finite current-region offsets from 0 through 1920."
            );

        var player = Game.Player;
        var proxy = Kernel.Proxy;
        if (
            !Game.Ready
            || player == null
            || proxy == null
            || !proxy.IsConnectedToAgentserver
            || player.Movement.Source.Region.Id == 0
        )
            return new BridgeCommandResult(
                false,
                error: "A connected character with an initialized position is required."
            );

        var origin = player.Movement.Source;
        var destination = origin;
        destination.XOffset = x;
        destination.YOffset = y;
        if (origin.DistanceTo(destination) > 150)
            return new BridgeCommandResult(false, error: "Destination is outside the map's 150-unit movement limit.");

        try
        {
            var moved = await Task.Run(
                    () =>
                    {
                        if (
                            !Game.Ready
                            || !ReferenceEquals(player, Game.Player)
                            || !ReferenceEquals(proxy, Kernel.Proxy)
                            || !proxy.IsConnectedToAgentserver
                        )
                            return false;

                        var current = player.Movement.Source;
                        if (
                            current.Region.Id != origin.Region.Id
                            || current.WorldId != origin.WorldId
                            || current.LayerId != origin.LayerId
                        )
                            return false;

                        var freshDestination = current;
                        freshDestination.XOffset = x;
                        freshDestination.YOffset = y;
                        if (current.DistanceTo(freshDestination) > 150)
                            return false;

                        return player.MoveTo(freshDestination, sleep: false);
                    },
                    token
                )
                .ConfigureAwait(false);
            return moved
                ? new BridgeCommandResult(
                    true,
                    data: new
                    {
                        moved = true,
                        xOffset = x,
                        yOffset = y,
                    }
                )
                : new BridgeCommandResult(false, error: "Movement was rejected; no retry was attempted.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new BridgeCommandResult(false, error: "Movement failed; no retry was attempted.");
        }
    }

    private async Task<BridgeCommandResult> CastSkillAsync(
        string skillIdText,
        string targetIdText,
        CancellationToken token
    )
    {
        if (
            !uint.TryParse(skillIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var skillId)
            || skillId == 0
        )
            return new BridgeCommandResult(false, error: "setting must be a learned skill ID.");
        if (
            targetIdText != null
            && !uint.TryParse(targetIdText, NumberStyles.None, CultureInfo.InvariantCulture, out _)
        )
            return new BridgeCommandResult(
                false,
                error: "value must be omitted for self or a current party member ID."
            );
        var targetId =
            targetIdText != null
            && uint.TryParse(targetIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedTarget)
                ? parsedTarget
                : 0;

        var player = Game.Player;
        var proxy = Kernel.Proxy;
        if (!CanCastSkillNow(player, proxy))
            return new BridgeCommandResult(
                false,
                error: "Character, connection, life, or action state does not allow casting."
            );

        var skill = player.Skills?.KnownSkills?.FirstOrDefault(candidate => candidate?.Id == skillId);
        if (!IsSafeDirectBuff(skill, targetId, player))
            return new BridgeCommandResult(
                false,
                error: "Only a learned, ready non-attack buff with safe current equipment/target is allowed."
            );

        try
        {
            var cast = await Task.Run(
                    () =>
                    {
                        if (!CanCastSkillNow(player, proxy) || !ReferenceEquals(player, Game.Player))
                            return false;

                        var freshSkill = player.Skills?.KnownSkills?.FirstOrDefault(candidate =>
                            candidate?.Id == skillId
                        );
                        if (!ReferenceEquals(skill, freshSkill) || !IsSafeDirectBuff(freshSkill, targetId, player))
                            return false;

                        uint target = player.UniqueId;
                        if (targetId != 0)
                        {
                            var member = Game.Party?.Members?.FirstOrDefault(candidate =>
                                candidate != null && candidate.MemberId == targetId
                            );
                            var spawnedMember = member?.Player;
                            if (
                                member == null
                                || spawnedMember == null
                                || spawnedMember.UniqueId != targetId
                                || !freshSkill.Record.TargetGroup_Party
                            )
                                return false;
                            target = spawnedMember.UniqueId;
                        }
                        else if (!freshSkill.Record.TargetGroup_Self && freshSkill.Record.Target_Required)
                        {
                            return false;
                        }

                        freshSkill.Cast(target, buff: true);
                        return true;
                    },
                    token
                )
                .ConfigureAwait(false);
            return cast
                ? new BridgeCommandResult(
                    true,
                    data: new { skillId, targetId = targetId == 0 ? player.UniqueId : targetId }
                )
                : new BridgeCommandResult(false, error: "Skill or target state changed; no retry was attempted.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new BridgeCommandResult(false, error: "Skill cast failed; no retry was attempted.");
        }
    }

    private async Task<BridgeCommandResult> CastAttackSkillAsync(
        string skillIdText,
        string targetName,
        CancellationToken token
    )
    {
        if (
            !uint.TryParse(skillIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var skillId)
            || skillId == 0
        )
            return new BridgeCommandResult(false, error: "setting must be a learned attack skill ID.");
        if (
            string.IsNullOrWhiteSpace(targetName)
            || targetName.Length > 32
            || targetName != targetName.Trim()
            || targetName.Any(char.IsControl)
        )
            return new BridgeCommandResult(false, error: "value must be an exact visible monster name.");

        var player = Game.Player;
        var proxy = Kernel.Proxy;
        if (!CanCastSkillNow(player, proxy) || Kernel.Bot?.Running != false)
            return new BridgeCommandResult(false, error: "A connected live character with a stopped bot is required.");

        var skill = player.Skills?.KnownSkills?.FirstOrDefault(candidate => candidate?.Id == skillId);
        if (!IsSafeAttackSkill(skill) || !TryGetCurrentTarget(targetName, player, out var target))
            return new BridgeCommandResult(
                false,
                error: "A ready non-imbue attack skill and unique nearby live monster are required."
            );

        try
        {
            var cast = await Task.Run(
                    () =>
                    {
                        if (
                            !CanCastSkillNow(player, proxy)
                            || !ReferenceEquals(player, Game.Player)
                            || Kernel.Bot?.Running != false
                        )
                            return false;

                        var freshSkill = player.Skills?.KnownSkills?.FirstOrDefault(candidate =>
                            candidate?.Id == skillId
                        );
                        if (
                            !ReferenceEquals(skill, freshSkill)
                            || !IsSafeAttackSkill(freshSkill)
                            || !TryGetCurrentTarget(targetName, player, out var freshTarget)
                            || !ReferenceEquals(target, freshTarget)
                        )
                            return false;

                        return SkillManager.CastSkill(freshSkill, freshTarget.UniqueId);
                    },
                    token
                )
                .ConfigureAwait(false);
            return cast
                ? new BridgeCommandResult(true, data: new { skillId, targetId = target.UniqueId })
                : new BridgeCommandResult(false, error: "Skill or target changed; no retry was attempted.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new BridgeCommandResult(false, error: "Attack skill cast failed; no retry was attempted.");
        }
    }

    private async Task<BridgeCommandResult> ExecuteMultiCharacterActionAsync(
        string action,
        string characterName,
        CancellationToken token
    )
    {
        if (action is not "start" and not "stop")
            return new BridgeCommandResult(false, error: "setting must be start or stop.");
        if (
            string.IsNullOrWhiteSpace(characterName)
            || characterName.Length > 32
            || characterName != characterName.Trim()
            || characterName.Any(char.IsControl)
        )
            return new BridgeCommandResult(false, error: "value must be an exact managed character name.");

        var manager = Kernel.BotManager;
        if (manager == null)
            return new BridgeCommandResult(false, error: "Multi-character management is unavailable.");

        var matches = manager
            .GetSnapshots()
            .Where(snapshot => string.Equals(snapshot.CharacterName, characterName, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1)
            return new BridgeCommandResult(false, error: "Managed character is missing or ambiguous.");

        var selected = matches[0];
        var profile = manager.GetProfile(selected.InstanceId);
        if (
            action == "start"
            && BridgeDeferredExecutionPolicy.IsDeferredBotbase(profile?.BotbaseName)
        )
            return new BridgeCommandResult(
                false,
                error: "Starting this deferred botbase through the bridge is unavailable."
            );
        if (
            profile == null
            || !string.Equals(profile.CharacterName, characterName, StringComparison.Ordinal)
            || (action == "start" && selected.Status != RSBot.Core.MultiChar.BotInstanceStatus.Stopped)
            || (
                action == "stop"
                && selected.Status
                    is not RSBot.Core.MultiChar.BotInstanceStatus.Running
                        and not RSBot.Core.MultiChar.BotInstanceStatus.Paused
            )
        )
            return new BridgeCommandResult(false, error: "Managed character state does not allow this action.");

        token.ThrowIfCancellationRequested();
        var current = manager.GetSnapshot(selected.InstanceId);
        if (
            !ReferenceEquals(manager, Kernel.BotManager)
            || current == null
            || current.Status != selected.Status
            || !string.Equals(current.CharacterName, characterName, StringComparison.Ordinal)
            || !string.Equals(current.InstanceId, selected.InstanceId, StringComparison.Ordinal)
        )
            return new BridgeCommandResult(false, error: "Managed character changed; no action was dispatched.");

        var result =
            action == "start"
                ? await manager.StartInstanceAsync(selected.InstanceId, token).ConfigureAwait(false)
                : await manager.StopInstanceAsync(selected.InstanceId, token).ConfigureAwait(false);
        return result.Success
            ? new BridgeCommandResult(
                true,
                data: new
                {
                    action,
                    characterName,
                    status = result.Status.ToString(),
                }
            )
            : new BridgeCommandResult(false, error: "Managed character action failed; no retry was attempted.");
    }

    private static bool IsSafeAttackSkill(SkillInfo skill)
    {
        return skill != null
            && skill.Record != null
            && skill.IsAttack
            && !skill.IsImbue
            && !skill.IsPassive
            && skill.CanBeCasted
            && skill.Record.ReqCommon_Mastery1 == 1;
    }

    private static bool CanCastSkillNow(RSBot.Core.Objects.Player player, object proxy)
    {
        return player != null
            && Game.Ready
            && ReferenceEquals(player, Game.Player)
            && proxy != null
            && ReferenceEquals(proxy, Kernel.Proxy)
            && Kernel.Proxy.IsConnectedToAgentserver
            && player.State?.LifeState == RSBot.Core.Objects.LifeState.Alive
            && !player.HasActiveVehicle
            && !player.Exchanging
            && !player.Untouchable
            && player.State.ScrollState == RSBot.Core.Objects.ScrollState.Cancel;
    }

    private static bool IsSafeDirectBuff(SkillInfo skill, uint targetId, RSBot.Core.Objects.Player player)
    {
        return skill != null
            && skill.Record != null
            && !skill.IsAttack
            && !skill.IsPassive
            && skill.CanBeCasted
            && skill.Record.ReqCommon_Mastery1 == 1
            && (targetId == 0 || skill.Record.TargetGroup_Party)
            && (
                targetId == 0
                || Game.Party?.Members?.Any(member => member?.MemberId == targetId && member.Player != null) == true
            );
    }

    private async Task<BridgeCommandResult> SelectMultiCharacterProfileAsync(
        string characterName,
        string selectedProfileName,
        CancellationToken token
    )
    {
        if (
            string.IsNullOrWhiteSpace(characterName)
            || characterName.Length > 32
            || characterName != characterName.Trim()
            || characterName.Any(char.IsControl)
            || string.IsNullOrWhiteSpace(selectedProfileName)
            || selectedProfileName.Length > 64
            || !ProfileManager.IsValidProfileName(selectedProfileName)
            || !ProfileManager.Profiles.Any(profile =>
                string.Equals(profile, selectedProfileName, StringComparison.Ordinal)
            )
        )
            return new BridgeCommandResult(
                false,
                error: "Select one exact existing profile for an exact managed character."
            );

        var manager = Kernel.BotManager;
        if (manager == null)
            return new BridgeCommandResult(false, error: "Multi-character management is unavailable.");

        var matches = manager
            .GetSnapshots()
            .Where(snapshot => string.Equals(snapshot.CharacterName, characterName, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1)
            return new BridgeCommandResult(false, error: "Managed character is missing or ambiguous.");

        var selected = matches[0];
        var profile = manager.GetProfile(selected.InstanceId);
        if (
            profile == null
            || !string.Equals(profile.CharacterName, characterName, StringComparison.Ordinal)
            || selected.Status != RSBot.Core.MultiChar.BotInstanceStatus.Stopped
        )
            return new BridgeCommandResult(
                false,
                error: "Only one uniquely identified stopped character can change profile."
            );

        token.ThrowIfCancellationRequested();
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    if (!ReferenceEquals(manager, Kernel.BotManager))
                        return new BridgeCommandResult(
                            false,
                            error: "Managed character changed; no profile was selected."
                        );

                    var current = manager.GetSnapshot(selected.InstanceId);
                    var currentProfile = manager.GetProfile(selected.InstanceId);
                    if (
                        current == null
                        || current.Status != RSBot.Core.MultiChar.BotInstanceStatus.Stopped
                        || !string.Equals(current.CharacterName, characterName, StringComparison.Ordinal)
                        || current.InstanceId != selected.InstanceId
                        || currentProfile == null
                        || !string.Equals(currentProfile.ProfileName, profile.ProfileName, StringComparison.Ordinal)
                        || !ProfileManager.Profiles.Any(candidate =>
                            string.Equals(candidate, selectedProfileName, StringComparison.Ordinal)
                        )
                    )
                        return new BridgeCommandResult(
                            false,
                            error: "Managed character or profile list changed; no profile was selected."
                        );

                    if (string.Equals(profile.ProfileName, selectedProfileName, StringComparison.Ordinal))
                        return new BridgeCommandResult(
                            true,
                            data: new
                            {
                                selected = true,
                                changed = false,
                                characterName,
                                profileName = selectedProfileName,
                            }
                        );

                    if (
                        !manager.TrySelectStoppedProfile(
                            selected.InstanceId,
                            characterName,
                            profile.ProfileName,
                            selectedProfileName,
                            out _
                        )
                    )
                        return new BridgeCommandResult(
                            false,
                            error: "Managed character started or changed; no profile was selected."
                        );

                    return new BridgeCommandResult(
                        true,
                        data: new
                        {
                            selected = true,
                            changed = true,
                            characterName,
                            profileName = selectedProfileName,
                        }
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> ExecuteCommandCenterActionAsync(
        string action,
        string value,
        CancellationToken token
    )
    {
        if (PlayerConfig.Profile?.EnableCommandCenter != true)
            return new BridgeCommandResult(false, error: "Command Center is not enabled for the loaded profile.");

        if (action is "start" or "stop")
        {
            if (!string.IsNullOrEmpty(value))
                return new BridgeCommandResult(false, error: "This Command Center action does not accept a value.");
            return await ExecuteLifecycleCommandAsync(action == "start" ? "startBot" : "stopBot", token)
                .ConfigureAwait(false);
        }

        if (action == "show")
        {
            if (!string.IsNullOrEmpty(value))
                return new BridgeCommandResult(false, error: "This Command Center action does not accept a value.");
            return await ExecuteUiCommandAsync("showWindow", token).ConfigureAwait(false);
        }

        string commandText;
        if (action == "area")
        {
            if (
                value != null
                && (
                    !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var radius)
                    || radius is < 5 or > 100
                )
            )
                return new BridgeCommandResult(
                    false,
                    error: "area value must be an optional integer radius from 5 through 100."
                );
            commandText = string.IsNullOrEmpty(value) ? "area" : $"area {value}";
        }
        else if (action == "buff")
        {
            if (!string.IsNullOrEmpty(value))
                return new BridgeCommandResult(false, error: "buff does not accept a value.");
            commandText = "buff";
        }
        else
        {
            return new BridgeCommandResult(false, error: "Command Center action is not on the typed allowlist.");
        }

        var player = Game.Player;
        var proxy = Kernel.Proxy;
        if (
            !Game.Ready
            || player == null
            || proxy == null
            || !proxy.IsConnectedToAgentserver
            || Kernel.Bot?.Running != false
        )
            return new BridgeCommandResult(
                false,
                error: "A loaded character, connected agent, and stopped bot are required."
            );

        try
        {
            var result = await Task.Run(
                    () =>
                    {
                        if (
                            !Game.Ready
                            || !ReferenceEquals(player, Game.Player)
                            || !ReferenceEquals(proxy, Kernel.Proxy)
                            || !proxy.IsConnectedToAgentserver
                            || Kernel.Bot?.Running != false
                        )
                            return null;
                        return CommandManager.ExecuteCommand(commandText, silent: true);
                    },
                    token
                )
                .ConfigureAwait(false);
            return result?.Succeeded == true
                ? new BridgeCommandResult(true, data: new { action, message = result.Message })
                : new BridgeCommandResult(
                    false,
                    error: result?.Message ?? "Character or bot state changed before action."
                );
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new BridgeCommandResult(false, error: "Command Center action failed.");
        }
    }

    private async Task<BridgeCommandResult> SelectProfileAsync(string profileName, CancellationToken token)
    {
        if (InstanceRuntimeContext.IsIsolated)
            return new BridgeCommandResult(false, error: "Profile selection is disabled in an isolated instance.");
        if (!ProfileManager.IsValidProfileName(profileName) || !ProfileManager.ProfileExists(profileName))
            return new BridgeCommandResult(false, error: "Profile does not exist or its name is invalid.");
        if (string.Equals(profileName, ProfileManager.SelectedProfile, StringComparison.OrdinalIgnoreCase))
            return new BridgeCommandResult(
                true,
                data: new { selectedProfile = ProfileManager.SelectedProfile, unchanged = true }
            );

        var oldClientPath = GlobalConfig.Profile.SilkroadDirectory ?? string.Empty;
        var newClientPath = GlobalConfig.GetSilkroadDirectoryFromProfile(profileName) ?? string.Empty;
        if (!string.Equals(oldClientPath, newClientPath, StringComparison.OrdinalIgnoreCase))
            return new BridgeCommandResult(
                false,
                error: "This profile uses a different client path; use the profile window to review its restart confirmation."
            );

        var dispatch = await InvokeOnUiAsync(
                () =>
                {
                    if (!ProfileManager.TrySetSelectedProfile(profileName))
                        throw new InvalidOperationException("Profile selection could not be saved.");

                    GeneralConfig.Load();
                    GlobalConfig.Load();
                    EventManager.FireEvent("OnProfileChanged");
                    if (Game.Player != null)
                    {
                        PlayerConfig.Load(Game.Player.Name);
                        EventManager.FireEvent("OnLoadCharacter");
                    }
                    EventManager.FireEvent("OnBridgeProfileChanged", ProfileManager.SelectedProfile);
                    return new UiActionResult(translationFound: true);
                },
                token
            )
            .ConfigureAwait(false);
        if (!dispatch.Succeeded)
            return new BridgeCommandResult(false, error: $"Could not apply profile: {dispatch.Error}");

        return new BridgeCommandResult(true, data: new { selectedProfile = ProfileManager.SelectedProfile });
    }

    private async Task<BridgeCommandResult> SelectBotbaseAsync(string botbaseName, CancellationToken token)
    {
        if (Kernel.Bot == null)
            return new BridgeCommandResult(false, error: "Bot is not initialized.");
        if (Kernel.Bot.Running)
            return new BridgeCommandResult(false, error: "Stop the bot before changing botbase.");

        var views = Kernel.BotbaseManager?.BotsViews;
        if (views == null || !views.Values.Any(view => string.Equals(view.Name, botbaseName, StringComparison.Ordinal)))
            return new BridgeCommandResult(false, error: "Botbase is not loaded or has no selectable window view.");

        var completion = new TaskCompletionSource<(bool Succeeded, string Error)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var dispatch = await InvokeOnUiAsync(
                () =>
                {
                    EventManager.FireEvent(
                        "OnBridgeSelectBotbase",
                        botbaseName,
                        new Action<bool, string>((succeeded, error) => completion.TrySetResult((succeeded, error)))
                    );
                    return new UiActionResult(translationFound: true);
                },
                token
            )
            .ConfigureAwait(false);
        if (!dispatch.Succeeded)
            return new BridgeCommandResult(false, error: $"Could not select botbase: {dispatch.Error}");

        try
        {
            var result = await completion.Task.WaitAsync(UiCallbackTimeout, token).ConfigureAwait(false);
            return result.Succeeded
                ? new BridgeCommandResult(true, data: new { selectedBotbase = botbaseName })
                : new BridgeCommandResult(false, error: result.Error ?? "Botbase selection failed.");
        }
        catch (TimeoutException)
        {
            return new BridgeCommandResult(false, error: "The main window did not apply botbase selection.");
        }
    }

    private async Task<BridgeCommandResult> GetPartyMatchingPageAsync(string pageText, CancellationToken token)
    {
        if (!byte.TryParse(pageText, NumberStyles.None, CultureInfo.InvariantCulture, out var page))
            return new BridgeCommandResult(false, error: "setting must be a party-list page from 0 through 255.");

        var provider = GetPartyMatchingProvider();
        if (provider == null)
            return new BridgeCommandResult(false, error: "Party matching is not available.");

        var snapshot = await provider.GetFreshPageAsync(page, token).ConfigureAwait(false);
        if (snapshot?.Available != true || snapshot.Page != page)
            return new BridgeCommandResult(false, error: snapshot?.Error ?? "Fresh party listing is unavailable.");

        var parties = (snapshot.Parties ?? Array.Empty<BridgePartyMatch>()).Take(128).ToArray();
        var listedParties = parties
            .Select(party =>
            {
                var hasSelection = _partyJoinSelections.TryRegister(page, party, out var selectionId);
                return new
                {
                    partyId = party.Id,
                    leader = party.Leader,
                    title = party.Title,
                    purpose = party.Purpose,
                    memberCount = party.MemberCount,
                    minLevel = party.MinLevel,
                    maxLevel = party.MaxLevel,
                    joinable = hasSelection,
                    selectionId,
                };
            })
            .ToArray();

        return new BridgeCommandResult(
            true,
            data: new
            {
                page = snapshot.Page,
                pageCount = snapshot.PageCount,
                hasMore = snapshot.HasMore,
                selectionLifetimeSeconds = (int)PartyJoinSelectionStore.SelectionLifetime.TotalSeconds,
                parties = listedParties,
            }
        );
    }

    private async Task<BridgeCommandResult> JoinMatchingPartyAsync(string selectionId, CancellationToken token)
    {
        if (!_partyJoinSelections.TryConsume(selectionId, out var selection, out var error))
            return new BridgeCommandResult(false, error: error);

        var provider = GetPartyMatchingProvider();
        if (provider == null)
            return new BridgeCommandResult(false, error: "Party matching is not available.");

        var result = await provider
            .JoinFreshPartyAsync(
                selection.Page,
                selection.PartyId,
                selection.Leader,
                selection.Title,
                selection.ExpiresAt,
                token
            )
            .ConfigureAwait(false);
        return result?.Success == true
            ? new BridgeCommandResult(
                true,
                data: new
                {
                    joined = true,
                    partyId = selection.PartyId,
                    leader = selection.Leader,
                    title = selection.Title,
                }
            )
            : new BridgeCommandResult(false, error: result?.Error ?? "The selected party could not be joined.");
    }

    private static IBridgePartyMatchingProvider GetPartyMatchingProvider() =>
        Kernel.PluginManager?.Extensions?.Values.OfType<IBridgePartyMatchingProvider>().FirstOrDefault();

    private async Task<BridgeCommandResult> InvitePartyMemberAsync(string targetName, CancellationToken token)
    {
        if (
            string.IsNullOrWhiteSpace(targetName)
            || targetName.Length > 64
            || targetName != targetName.Trim()
            || targetName.Any(char.IsControl)
        )
            return new BridgeCommandResult(false, error: "Target player name is invalid or too long.");
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    if (Game.Player == null)
                        return new BridgeCommandResult(
                            false,
                            error: "A loaded character is required to invite a player."
                        );
                    if (Kernel.Bot?.Running == true)
                        return new BridgeCommandResult(false, error: "Stop the bot before inviting a party member.");
                    var party = Game.Party;
                    if (party?.IsInParty != true || !party.IsLeader || !party.CanInvite)
                        return new BridgeCommandResult(
                            false,
                            error: "The current party must be active, led by this character, and accepting invites."
                        );
                    if (party.GetMemberByName(targetName) != null)
                        return new BridgeCommandResult(false, error: "Target player is already in the current party.");
                    if (!SpawnManager.TryGetEntities<SpawnedPlayer>(out var players))
                        return new BridgeCommandResult(false, error: "Current visible players are unavailable.");
                    var matches = players
                        .Where(player => string.Equals(player.Name, targetName, StringComparison.Ordinal))
                        .Take(2)
                        .ToArray();
                    if (matches.Length != 1)
                        return new BridgeCommandResult(
                            false,
                            error: matches.Length == 0
                                ? "Target player is not currently visible by that exact name."
                                : "Target player name is ambiguous among visible players."
                        );
                    party.Invite(matches[0].UniqueId);
                    return new BridgeCommandResult(true, data: new { accepted = true, targetName });
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> PrepareProfileDeleteAsync(
        string profileName,
        string unexpectedValue,
        CancellationToken token
    )
    {
        if (
            !ProfileManager.IsValidProfileName(profileName)
            || unexpectedValue != null
            || InstanceRuntimeContext.IsIsolated
        )
            return new BridgeCommandResult(
                false,
                error: "An exact unselected profile is required; profile deletion is unavailable in an isolated instance."
            );

        return await InvokeConfigurationOnUiAsync(
                () =>
                    _destructiveConfirmations.Prepare(
                        "profileDelete",
                        profileName,
                        1,
                        () => GetProfileDeleteFingerprint(profileName)
                    ),
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> DeleteProfileAsync(
        string profileName,
        string confirmationId,
        CancellationToken token
    )
    {
        if (
            !ProfileManager.IsValidProfileName(profileName)
            || string.IsNullOrWhiteSpace(confirmationId)
            || confirmationId.Length != 32
            || confirmationId.Any(character => !Uri.IsHexDigit(character))
            || InstanceRuntimeContext.IsIsolated
        )
            return new BridgeCommandResult(
                false,
                error: "An exact unselected profile and confirmation ID are required."
            );

        return await InvokeConfigurationOnUiAsync(
                () =>
                    _destructiveConfirmations.Execute(
                        confirmationId,
                        "profileDelete",
                        profileName,
                        1,
                        () => GetProfileDeleteFingerprint(profileName),
                        () =>
                        {
                            if (!ProfileManager.TryRemoveUnselected(profileName))
                                throw new InvalidOperationException("Profile removal was rejected.");
                        }
                    ),
                token
            )
            .ConfigureAwait(false);
    }

    private static string GetProfileDeleteFingerprint(string profileName)
    {
        if (InstanceRuntimeContext.IsIsolated || !ProfileManager.IsValidProfileName(profileName))
            return null;

        var selectedProfile = ProfileManager.SelectedProfile;
        var profiles = ProfileManager.Profiles;
        var matching = profiles.FirstOrDefault(profile =>
            string.Equals(profile, profileName, StringComparison.OrdinalIgnoreCase)
        );
        if (
            matching == null
            || !string.Equals(matching, profileName, StringComparison.Ordinal)
            || string.Equals(matching, "Default", StringComparison.OrdinalIgnoreCase)
            || string.Equals(matching, selectedProfile, StringComparison.OrdinalIgnoreCase)
        )
            return null;

        var data = new StringBuilder(256);
        AppendFingerprintPart(data, selectedProfile ?? string.Empty);
        AppendFingerprintPart(data, matching);
        foreach (var profile in profiles.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
            AppendFingerprintPart(data, profile);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
    }

    private async Task<BridgeCommandResult> PrepareItemSellAsync(
        string slotText,
        string unexpectedValue,
        CancellationToken token
    )
    {
        if (
            !byte.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
            || unexpectedValue != null
        )
            return new BridgeCommandResult(
                false,
                error: "setting must be a current bag slot; omit value when preparing."
            );

        var target = slot.ToString(CultureInfo.InvariantCulture);
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    if (!TryGetSellCandidate(slot, out var item, out _))
                        return new BridgeCommandResult(
                            false,
                            error: "A current sellable bag item and selected live NPC are required."
                        );
                    return _destructiveConfirmations.Prepare(
                        "itemSell",
                        target,
                        item.Amount,
                        () => GetItemSellFingerprint(slot)
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> SellItemAsync(
        string slotText,
        string confirmationId,
        CancellationToken token
    )
    {
        if (
            !byte.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
            || string.IsNullOrWhiteSpace(confirmationId)
            || confirmationId.Length != 32
            || confirmationId.Any(character => !Uri.IsHexDigit(character))
        )
            return new BridgeCommandResult(false, error: "setting must be a current bag slot with a confirmation ID.");

        var target = slot.ToString(CultureInfo.InvariantCulture);
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    TryGetSellCandidate(slot, out var item, out _);
                    var quantity = item?.Amount ?? 0;
                    string latestFingerprint = null;
                    string ReadCurrentFingerprint() => latestFingerprint = GetItemSellFingerprint(slot);
                    return _destructiveConfirmations.Execute(
                        confirmationId,
                        "itemSell",
                        target,
                        quantity,
                        ReadCurrentFingerprint,
                        () =>
                        {
                            var immediateFingerprint = GetItemSellFingerprint(slot);
                            if (!string.Equals(latestFingerprint, immediateFingerprint, StringComparison.Ordinal))
                                throw new InvalidOperationException(
                                    "Inventory item or selected NPC changed before sale."
                                );
                            if (
                                !TryGetSellCandidate(slot, out var currentItem, out var npc)
                                || currentItem.Amount != quantity
                            )
                                throw new InvalidOperationException(
                                    "Inventory item or NPC is no longer eligible for sale."
                                );
                            var packet = new Packet(0x7034);
                            packet.WriteByte((byte)InventoryOperation.SP_SELL_ITEM);
                            packet.WriteByte(currentItem.Slot);
                            packet.WriteUShort(currentItem.Amount);
                            packet.WriteUInt(npc.UniqueId);
                            var awaitResult = new AwaitCallback(null, 0xB034);
                            PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
                            awaitResult.AwaitResponse();
                        }
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private static bool TryGetSellCandidate(byte slot, out RSBot.Core.Objects.InventoryItem item, out SpawnedNpcNpc npc)
    {
        item = null;
        npc = null;
        var player = Game.Player;
        if (
            !Game.Ready
            || player == null
            || Kernel.Proxy?.IsConnectedToAgentserver != true
            || Kernel.Bot?.Running != false
            || player.State?.LifeState != RSBot.Core.Objects.LifeState.Alive
            || player.Exchanging
            || player.Untouchable
            || Game.SelectedEntity is not SpawnedNpcNpc selectedNpc
        )
            return false;

        if (
            !SpawnManager.TryGetEntity<SpawnedNpcNpc>(selectedNpc.UniqueId, out npc)
            || npc.UniqueId != selectedNpc.UniqueId
            || npc.Record == null
        )
            return false;

        var matching = player.Inventory?.GetNormalPartItems(candidate => candidate.Slot == slot).ToArray();
        if (matching == null || matching.Length != 1 || matching[0].Record == null || matching[0].Amount == 0)
            return false;

        item = matching[0];
        return true;
    }

    private static string GetItemSellFingerprint(byte slot)
    {
        var player = Game.Player;
        if (player == null || !TryGetSellCandidate(slot, out var item, out var npc))
            return null;

        var data = new StringBuilder(224);
        AppendFingerprintPart(data, player.UniqueId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.Name ?? string.Empty);
        AppendFingerprintPart(data, npc.UniqueId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, npc.Record.CodeName ?? string.Empty);
        AppendFingerprintPart(data, npc.Position.Region.ToString());
        AppendFingerprintPart(data, npc.Position.X.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, npc.Position.Y.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, slot.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.ItemId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.Record.CodeName ?? string.Empty);
        AppendFingerprintPart(data, item.Amount.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.OptLevel.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.Durability.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.State.ToString());
        AppendFingerprintPart(data, Game.ClientType.ToString());
        AppendFingerprintPart(data, Game.JoinedServer ?? string.Empty);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
    }

    private async Task<BridgeCommandResult> PrepareItemUseAsync(
        string slotText,
        string unexpectedValue,
        CancellationToken token
    )
    {
        if (
            !byte.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
            || unexpectedValue != null
        )
            return new BridgeCommandResult(
                false,
                error: "setting must be a current inventory slot; omit value when preparing."
            );

        var target = slot.ToString(CultureInfo.InvariantCulture);
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    if (GetUsableInventoryItem(slot) == null)
                        return new BridgeCommandResult(
                            false,
                            error: "The exact current inventory item cannot be used through this action."
                        );
                    return _destructiveConfirmations.Prepare("itemUse", target, 1, () => GetItemUseFingerprint(slot));
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> UseItemAsync(
        string slotText,
        string confirmationId,
        CancellationToken token
    )
    {
        if (
            !byte.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
            || string.IsNullOrWhiteSpace(confirmationId)
            || confirmationId.Length != 32
            || confirmationId.Any(character => !Uri.IsHexDigit(character))
        )
            return new BridgeCommandResult(
                false,
                error: "setting must be a current inventory slot with a confirmation ID."
            );

        var target = slot.ToString(CultureInfo.InvariantCulture);
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    string latestFingerprint = null;
                    string ReadCurrentFingerprint() => latestFingerprint = GetItemUseFingerprint(slot);
                    return _destructiveConfirmations.Execute(
                        confirmationId,
                        "itemUse",
                        target,
                        1,
                        ReadCurrentFingerprint,
                        () =>
                        {
                            var immediateFingerprint = GetItemUseFingerprint(slot);
                            if (!string.Equals(latestFingerprint, immediateFingerprint, StringComparison.Ordinal))
                                throw new InvalidOperationException("Inventory item changed before use dispatch.");
                            var item = GetUsableInventoryItem(slot);
                            if (item == null)
                                throw new InvalidOperationException("Inventory item is no longer usable.");
                            var packet = new Packet(0x704C);
                            packet.WriteByte(item.Slot);
                            if (Game.ClientType > GameClientType.Vietnam)
                                packet.WriteInt(item.Record.Tid);
                            else
                                packet.WriteUShort((ushort)item.Record.Tid);
                            PacketManager.SendPacket(packet, PacketDestination.Server);
                        }
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private static RSBot.Core.Objects.InventoryItem GetUsableInventoryItem(byte slot)
    {
        var player = Game.Player;
        if (
            !Game.Ready
            || player == null
            || Kernel.Proxy?.IsConnectedToAgentserver != true
            || Kernel.Bot?.Running != false
        )
            return null;

        var item = player.Inventory?.GetItemAt(slot);
        return
            item?.Record != null
            && item.Amount > 0
            && item.Slot == slot
            && item.Record.Tid > 0
            && (Game.ClientType > GameClientType.Vietnam || item.Record.Tid <= ushort.MaxValue)
            ? item
            : null;
    }

    private static string GetItemUseFingerprint(byte slot)
    {
        var player = Game.Player;
        var item = GetUsableInventoryItem(slot);
        if (player == null || item == null)
            return null;

        var data = new StringBuilder(192);
        AppendFingerprintPart(data, player.UniqueId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.Name ?? string.Empty);
        AppendFingerprintPart(data, slot.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.ItemId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.Record.CodeName ?? string.Empty);
        AppendFingerprintPart(data, item.Record.Tid.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.Amount.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.OptLevel.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.Durability.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.State.ToString());
        AppendFingerprintPart(data, Game.ClientType.ToString());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
    }

    private async Task<BridgeCommandResult> PrepareItemDropAsync(
        string slotText,
        string unexpectedValue,
        CancellationToken token
    )
    {
        if (
            !byte.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
            || unexpectedValue != null
        )
            return new BridgeCommandResult(
                false,
                error: "setting must be a current inventory slot; omit value when preparing."
            );

        var target = slot.ToString(CultureInfo.InvariantCulture);
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    var item = GetDroppableInventoryItem(slot);
                    if (item == null)
                        return new BridgeCommandResult(
                            false,
                            error: "The exact inventory item is unavailable or cannot be dropped."
                        );
                    return _destructiveConfirmations.Prepare(
                        "itemDrop",
                        target,
                        item.Amount,
                        () => GetItemDropFingerprint(slot)
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> DropItemAsync(
        string slotText,
        string confirmationId,
        CancellationToken token
    )
    {
        if (
            !byte.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)
            || string.IsNullOrWhiteSpace(confirmationId)
            || confirmationId.Length != 32
            || confirmationId.Any(character => !Uri.IsHexDigit(character))
        )
            return new BridgeCommandResult(
                false,
                error: "setting must be a current inventory slot with a confirmation ID."
            );

        var target = slot.ToString(CultureInfo.InvariantCulture);
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    var item = GetDroppableInventoryItem(slot);
                    var quantity = item?.Amount ?? 0;
                    string latestFingerprint = null;
                    string ReadCurrentFingerprint() => latestFingerprint = GetItemDropFingerprint(slot);
                    return _destructiveConfirmations.Execute(
                        confirmationId,
                        "itemDrop",
                        target,
                        quantity,
                        ReadCurrentFingerprint,
                        () =>
                        {
                            var immediateFingerprint = GetItemDropFingerprint(slot);
                            if (!string.Equals(latestFingerprint, immediateFingerprint, StringComparison.Ordinal))
                                throw new InvalidOperationException("Inventory item changed before drop dispatch.");
                            var currentItem = GetDroppableInventoryItem(slot);
                            if (currentItem == null || currentItem.Amount != quantity || !currentItem.Drop())
                                throw new InvalidOperationException("Inventory item could not be dropped.");
                        }
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private static RSBot.Core.Objects.InventoryItem GetDroppableInventoryItem(byte slot)
    {
        var player = Game.Player;
        if (
            !Game.Ready
            || player == null
            || Kernel.Proxy?.IsConnectedToAgentserver != true
            || Kernel.Bot?.Running != false
        )
            return null;

        var item = player.Inventory?.GetItemAt(slot);
        return
            item?.Record != null
            && item.Amount > 0
            && item.Slot == slot
            && item.Record.CanDrop != RSBot.Core.Client.ReferenceObjects.ObjectDropType.No
            ? item
            : null;
    }

    private static string GetItemDropFingerprint(byte slot)
    {
        var player = Game.Player;
        var item = GetDroppableInventoryItem(slot);
        if (player == null || item == null)
            return null;

        var data = new StringBuilder(192);
        AppendFingerprintPart(data, player.UniqueId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.Name ?? string.Empty);
        AppendFingerprintPart(data, slot.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.ItemId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.Record.CodeName ?? string.Empty);
        AppendFingerprintPart(data, item.Amount.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.OptLevel.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.Durability.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, item.State.ToString());
        AppendFingerprintPart(data, ((byte)item.Record.CanDrop).ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
    }

    private async Task<BridgeCommandResult> PrepareStatPointAsync(
        string stat,
        string unexpectedValue,
        CancellationToken token
    )
    {
        if (!IsStatPointTarget(stat) || unexpectedValue != null)
            return new BridgeCommandResult(
                false,
                error: "setting must be strength or intelligence; omit value when preparing."
            );

        return await InvokeConfigurationOnUiAsync(
                () => _destructiveConfirmations.Prepare("statPointSpend", stat, 1, () => GetStatPointFingerprint(stat)),
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> SpendStatPointAsync(
        string stat,
        string confirmationId,
        CancellationToken token
    )
    {
        if (
            !IsStatPointTarget(stat)
            || string.IsNullOrWhiteSpace(confirmationId)
            || confirmationId.Length != 32
            || confirmationId.Any(character => !Uri.IsHexDigit(character))
        )
            return new BridgeCommandResult(
                false,
                error: "setting must be strength or intelligence with a confirmation ID."
            );

        return await InvokeConfigurationOnUiAsync(
                () =>
                    _destructiveConfirmations.Execute(
                        confirmationId,
                        "statPointSpend",
                        stat,
                        1,
                        () => GetStatPointFingerprint(stat),
                        () =>
                        {
                            var player = Game.Player;
                            if (player == null || player.StatPoints == 0)
                                throw new InvalidOperationException("No stat points remain.");
                            PacketManager.SendPacket(
                                new Packet(stat == "strength" ? (ushort)0x7050 : (ushort)0x7051),
                                PacketDestination.Server
                            );
                        }
                    ),
                token
            )
            .ConfigureAwait(false);
    }

    private static bool IsStatPointTarget(string stat) => stat is "strength" or "intelligence";

    private static string GetStatPointFingerprint(string stat)
    {
        var player = Game.Player;
        if (
            !IsStatPointTarget(stat)
            || !Game.Ready
            || player == null
            || Kernel.Proxy?.IsConnectedToAgentserver != true
            || Kernel.Bot?.Running != false
            || player.StatPoints == 0
            || (stat == "strength" ? player.Strength : player.Intelligence) == ushort.MaxValue
        )
            return null;

        var data = new StringBuilder(160);
        AppendFingerprintPart(data, player.UniqueId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.Name ?? string.Empty);
        AppendFingerprintPart(data, player.Level.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.StatPoints.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.Strength.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.Intelligence.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, stat);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
    }

    private async Task<BridgeCommandResult> PreparePartyKickAsync(
        string memberName,
        string unexpectedValue,
        CancellationToken token
    )
    {
        if (
            string.IsNullOrWhiteSpace(memberName)
            || memberName.Length > 64
            || memberName.Any(char.IsControl)
            || unexpectedValue != null
        )
            return new BridgeCommandResult(
                false,
                error: "An exact party member name is required; omit value when preparing."
            );

        return await InvokeConfigurationOnUiAsync(
                () =>
                    _destructiveConfirmations.Prepare(
                        "partyKick",
                        memberName,
                        1,
                        () => GetPartyKickFingerprint(memberName)
                    ),
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> KickPartyMemberAsync(
        string memberName,
        string confirmationId,
        CancellationToken token
    )
    {
        if (
            string.IsNullOrWhiteSpace(memberName)
            || memberName.Length > 64
            || memberName.Any(char.IsControl)
            || string.IsNullOrWhiteSpace(confirmationId)
            || confirmationId.Length != 32
            || confirmationId.Any(character => !Uri.IsHexDigit(character))
        )
            return new BridgeCommandResult(
                false,
                error: "An exact party member name and confirmation ID are required."
            );

        return await InvokeConfigurationOnUiAsync(
                () =>
                    _destructiveConfirmations.Execute(
                        confirmationId,
                        "partyKick",
                        memberName,
                        1,
                        () => GetPartyKickFingerprint(memberName),
                        () =>
                        {
                            var member = Game.Party?.GetMemberByName(memberName);
                            if (member == null || !string.Equals(member.Name, memberName, StringComparison.Ordinal))
                                throw new InvalidOperationException("Party member is no longer eligible.");
                            member.Banish();
                        }
                    ),
                token
            )
            .ConfigureAwait(false);
    }

    private static string GetPartyKickFingerprint(string memberName)
    {
        var player = Game.Player;
        var party = Game.Party;
        if (
            !Game.Ready
            || player == null
            || Kernel.Proxy?.IsConnectedToAgentserver != true
            || Kernel.Bot?.Running != false
            || party?.IsInParty != true
            || !party.IsLeader
            || party.Members == null
        )
            return null;

        var matching = party
            .Members.Where(member => string.Equals(member.Name, memberName, StringComparison.Ordinal))
            .Take(2)
            .ToArray();
        if (
            matching.Length != 1
            || matching[0].MemberId == 0
            || string.Equals(matching[0].Name, player.Name, StringComparison.Ordinal)
        )
            return null;

        var data = new StringBuilder(256);
        AppendFingerprintPart(data, player.UniqueId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.Name ?? string.Empty);
        AppendFingerprintPart(data, party.Leader?.MemberId.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
        AppendFingerprintPart(data, party.Leader?.Name ?? string.Empty);
        AppendFingerprintPart(data, matching[0].MemberId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, matching[0].Name ?? string.Empty);
        foreach (
            var member in party
                .Members.OrderBy(value => value.MemberId)
                .ThenBy(value => value.Name, StringComparer.Ordinal)
        )
        {
            AppendFingerprintPart(data, member.MemberId.ToString(CultureInfo.InvariantCulture));
            AppendFingerprintPart(data, member.Name ?? string.Empty);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
    }

    private async Task<BridgeCommandResult> PrepareQuestAbandonAsync(
        string questIdText,
        string unexpectedValue,
        CancellationToken token
    )
    {
        if (
            !uint.TryParse(questIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var questId)
            || questId == 0
            || unexpectedValue != null
        )
            return new BridgeCommandResult(
                false,
                error: "setting must be a positive active quest ID; value is omitted when preparing."
            );

        return await InvokeConfigurationOnUiAsync(
                () =>
                    _destructiveConfirmations.Prepare(
                        "questAbandon",
                        questId.ToString(CultureInfo.InvariantCulture),
                        1,
                        () => GetQuestAbandonFingerprint(questId)
                    ),
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> AbandonQuestAsync(
        string questIdText,
        string confirmationId,
        CancellationToken token
    )
    {
        if (
            !uint.TryParse(questIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var questId)
            || questId == 0
            || string.IsNullOrWhiteSpace(confirmationId)
            || confirmationId.Length != 32
            || confirmationId.Any(character => !Uri.IsHexDigit(character))
        )
            return new BridgeCommandResult(
                false,
                error: "setting must be a positive quest ID and value a confirmation ID."
            );

        return await InvokeConfigurationOnUiAsync(
                () =>
                    _destructiveConfirmations.Execute(
                        confirmationId,
                        "questAbandon",
                        questId.ToString(CultureInfo.InvariantCulture),
                        1,
                        () => GetQuestAbandonFingerprint(questId),
                        () => Game.Player?.QuestLog?.AbandonQuest(questId)
                    ),
                token
            )
            .ConfigureAwait(false);
    }

    private static string GetQuestAbandonFingerprint(uint questId)
    {
        var player = Game.Player;
        var questLog = player?.QuestLog;
        if (
            !Game.Ready
            || player == null
            || Kernel.Proxy?.IsConnectedToAgentserver != true
            || Kernel.Bot?.Running != false
            || questLog?.ActiveQuests == null
            || !questLog.ActiveQuests.TryGetValue(questId, out var quest)
        )
            return null;

        var data = new StringBuilder(256);
        AppendFingerprintPart(data, player.UniqueId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, player.Name ?? string.Empty);
        AppendFingerprintPart(data, questId.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, ((int)quest.Type).ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, ((int)quest.Status).ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, quest.AchievementAmount.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, quest.RequiredShareParty.ToString(CultureInfo.InvariantCulture));
        AppendFingerprintPart(data, quest.RemainingTime.ToString(CultureInfo.InvariantCulture));

        var objectives = quest.Objectives ?? Array.Empty<QuestObjective>();
        AppendFingerprintPart(data, objectives.Length.ToString(CultureInfo.InvariantCulture));
        foreach (var objective in objectives)
        {
            AppendFingerprintPart(data, objective.Id.ToString(CultureInfo.InvariantCulture));
            AppendFingerprintPart(data, objective.InProgress ? "1" : "0");
            AppendFingerprintPart(data, objective.NameStrId ?? string.Empty);
            var tasks = objective.Tasks ?? Array.Empty<uint>();
            AppendFingerprintPart(data, tasks.Length.ToString(CultureInfo.InvariantCulture));
            foreach (var taskId in tasks)
                AppendFingerprintPart(data, taskId.ToString(CultureInfo.InvariantCulture));
        }

        var npcs = quest.Npcs ?? Array.Empty<uint>();
        AppendFingerprintPart(data, npcs.Length.ToString(CultureInfo.InvariantCulture));
        foreach (var npcId in npcs)
            AppendFingerprintPart(data, npcId.ToString(CultureInfo.InvariantCulture));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
    }

    private static void AppendFingerprintPart(StringBuilder builder, string value)
    {
        builder.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append(';');
    }

    private async Task<BridgeCommandResult> SetQuestTrackingAsync(
        string questIdText,
        string trackedText,
        CancellationToken token
    )
    {
        if (
            !uint.TryParse(questIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var questId)
            || questId == 0
        )
            return new BridgeCommandResult(false, error: "setting must be a positive active quest ID.");
        if (!bool.TryParse(trackedText, out var tracked))
            return new BridgeCommandResult(false, error: "value must be true or false.");

        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    var player = Game.Player;
                    if (player?.QuestLog == null)
                        return new BridgeCommandResult(false, error: "A loaded character with quest data is required.");
                    var quests = PlayerConfig.Profile.Quests.TrackedQuests;
                    var previousIndex = quests.IndexOf(questId);
                    if (
                        !BridgeQuestTrackingPolicy.TrySet(
                            quests,
                            player.QuestLog.ActiveQuests.ContainsKey(questId),
                            questId,
                            tracked,
                            out var changed,
                            out var policyError
                        )
                    )
                        return new BridgeCommandResult(false, error: policyError);
                    if (!changed)
                        return new BridgeCommandResult(
                            true,
                            data: new
                            {
                                questId,
                                tracked,
                                unchanged = true,
                            }
                        );

                    if (!PlayerConfig.TrySave())
                    {
                        if (tracked)
                            quests.Remove(questId);
                        else
                            quests.Insert(Math.Clamp(previousIndex, 0, quests.Count), questId);
                        return new BridgeCommandResult(false, error: "Quest tracking could not be saved.");
                    }

                    EventManager.FireEvent("OnUpdateQuests");
                    return new BridgeCommandResult(true, data: new { questId, tracked });
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> SetShoppingFilterAsync(
        string operation,
        string codeName,
        CancellationToken token
    )
    {
        if (Game.Player == null)
            return new BridgeCommandResult(false, error: "A loaded character is required to change shop filters.");
        if (Kernel.Bot?.Running == true)
            return new BridgeCommandResult(false, error: "Stop the bot before changing shop filters.");
        if (operation is not "addSell" and not "removeSell" and not "addStore" and not "removeStore")
            return new BridgeCommandResult(false, error: "Shop filter operation is unsupported.");
        if (string.IsNullOrWhiteSpace(codeName) || codeName.Length > 64 || codeName.Any(char.IsControl))
            return new BridgeCommandResult(false, error: "Shop filter item code is invalid or too long.");
        var refItem = Game.ReferenceManager?.GetRefItem(codeName);
        if (refItem == null || !string.Equals(refItem.CodeName, codeName, StringComparison.Ordinal))
            return new BridgeCommandResult(false, error: "Shop filter item code is not in loaded reference data.");

        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    if (Game.Player == null || Kernel.Bot?.Running == true)
                        return new BridgeCommandResult(
                            false,
                            error: "A loaded character and stopped bot are required."
                        );
                    var currentRefItem = Game.ReferenceManager?.GetRefItem(codeName);
                    if (
                        currentRefItem == null
                        || !string.Equals(currentRefItem.CodeName, codeName, StringComparison.Ordinal)
                    )
                        return new BridgeCommandResult(
                            false,
                            error: "Shop filter item code is not in loaded reference data."
                        );

                    var shopping = PlayerConfig.Profile.Shopping;
                    var oldSellList = shopping.SellList?.ToList() ?? new List<string>();
                    var oldStoreList = shopping.StoreList?.ToList() ?? new List<string>();
                    var oldSellManagerFilter = ShoppingManager.SellFilter;
                    var oldStoreManagerFilter = ShoppingManager.StoreFilter;
                    var sellList = oldSellList.ToList();
                    var storeList = oldStoreList.ToList();
                    var targetList = operation.EndsWith("Sell", StringComparison.Ordinal) ? sellList : storeList;
                    targetList.RemoveAll(item => string.Equals(item, codeName, StringComparison.Ordinal));
                    if (operation.StartsWith("add", StringComparison.Ordinal))
                        targetList.Add(codeName);

                    shopping.SellList = sellList;
                    shopping.StoreList = storeList;
                    ShoppingManager.SellFilter = sellList;
                    ShoppingManager.StoreFilter = storeList;
                    if (!PlayerConfig.TrySave())
                    {
                        shopping.SellList = oldSellList;
                        shopping.StoreList = oldStoreList;
                        ShoppingManager.SellFilter = oldSellManagerFilter;
                        ShoppingManager.StoreFilter = oldStoreManagerFilter;
                        return new BridgeCommandResult(false, error: "Shop filter could not be saved.");
                    }

                    EventManager.FireEvent("OnBridgeShoppingSettingsChanged");
                    return new BridgeCommandResult(true, data: new { operation, codeName });
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> SetShoppingSettingAsync(
        string setting,
        string value,
        CancellationToken token
    )
    {
        if (setting is not "enabled" and not "repairGear" and not "sellPetItems" and not "storePetItems")
            return new BridgeCommandResult(false, error: "Shopping setting is unsupported.");
        if (!bool.TryParse(value, out var enabled))
            return new BridgeCommandResult(false, error: "Shopping setting value must be true or false.");

        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    if (Game.Player == null || Kernel.Bot?.Running == true || ShoppingManager.Running)
                        return new BridgeCommandResult(
                            false,
                            error: "A loaded character and stopped bot/shop manager are required."
                        );

                    var shopping = PlayerConfig.Profile.Shopping;
                    var oldValue = setting switch
                    {
                        "enabled" => shopping.Enabled,
                        "repairGear" => shopping.RepairGear,
                        "sellPetItems" => shopping.SellPetItems,
                        "storePetItems" => shopping.StorePetItems,
                        _ => false,
                    };
                    var oldManagerValue = setting switch
                    {
                        "enabled" => ShoppingManager.Enabled,
                        "repairGear" => ShoppingManager.RepairGear,
                        "sellPetItems" => ShoppingManager.SellPetItems,
                        "storePetItems" => ShoppingManager.StorePetItems,
                        _ => false,
                    };
                    switch (setting)
                    {
                        case "enabled":
                            shopping.Enabled = enabled;
                            ShoppingManager.Enabled = enabled;
                            break;
                        case "repairGear":
                            shopping.RepairGear = enabled;
                            ShoppingManager.RepairGear = enabled;
                            break;
                        case "sellPetItems":
                            shopping.SellPetItems = enabled;
                            ShoppingManager.SellPetItems = enabled;
                            break;
                        case "storePetItems":
                            shopping.StorePetItems = enabled;
                            ShoppingManager.StorePetItems = enabled;
                            break;
                    }

                    if (!PlayerConfig.TrySave())
                    {
                        switch (setting)
                        {
                            case "enabled":
                                shopping.Enabled = oldValue;
                                ShoppingManager.Enabled = oldManagerValue;
                                break;
                            case "repairGear":
                                shopping.RepairGear = oldValue;
                                ShoppingManager.RepairGear = oldManagerValue;
                                break;
                            case "sellPetItems":
                                shopping.SellPetItems = oldValue;
                                ShoppingManager.SellPetItems = oldManagerValue;
                                break;
                            case "storePetItems":
                                shopping.StorePetItems = oldValue;
                                ShoppingManager.StorePetItems = oldManagerValue;
                                break;
                        }
                        return new BridgeCommandResult(false, error: "Shopping setting could not be saved.");
                    }

                    EventManager.FireEvent("OnBridgeShoppingSettingsChanged");
                    return new BridgeCommandResult(true, data: new { setting, value = enabled });
                },
                token
            )
            .ConfigureAwait(false);
    }

    private static void SetShoppingCategoryRows(string category, List<string> rows)
    {
        var config = PlayerConfig.Profile.Shopping;
        switch (category)
        {
            case "potion":
                config.PotionGroup = rows;
                break;
            case "stable":
                config.StableGroup = rows;
                break;
            case "protector":
                config.ProtectorGroup = rows;
                break;
            case "weapon":
                config.WeaponGroup = rows;
                break;
            case "accessory":
                config.AccessoryGroup = rows;
                break;
        }
    }

    private static bool IsShopGoodInCategory(RefShopGood good, string category)
    {
        var referenceManager = Game.ReferenceManager;
        if (good == null || string.IsNullOrEmpty(good.RefPackageItemCodeName) || referenceManager?.ShopGroups == null)
            return false;

        var marker = category switch
        {
            "potion" => "POTION",
            "stable" => "STABLE",
            "protector" => "ARMOR",
            "weapon" => "SMITH",
            "accessory" => "ACCESSORY",
            _ => string.Empty,
        };
        return marker.Length > 0
            && referenceManager.ShopGroups.Values.Any(group =>
                group != null
                && !string.IsNullOrEmpty(group.CodeName)
                && group.CodeName.Contains(marker)
                && !group.CodeName.Contains("MALL_")
                && !good.RefPackageItemCodeName.Contains("_MALL_")
                && referenceManager
                    .GetRefShopGoods(group)
                    .Any(candidate =>
                        candidate != null
                        && string.Equals(
                            candidate.RefPackageItemCodeName,
                            good.RefPackageItemCodeName,
                            StringComparison.Ordinal
                        )
                    )
            );
    }

    private static Dictionary<RefShopGood, int> BuildShoppingListFromSavedSettings()
    {
        var manager = Game.ReferenceManager;
        var result = new Dictionary<RefShopGood, int>();
        var groups = new[]
        {
            PlayerConfig.Profile.Shopping.PotionGroup,
            PlayerConfig.Profile.Shopping.StableGroup,
            PlayerConfig.Profile.Shopping.ProtectorGroup,
            PlayerConfig.Profile.Shopping.WeaponGroup,
            PlayerConfig.Profile.Shopping.AccessoryGroup,
        };

        foreach (var rows in groups)
        {
            foreach (var row in rows ?? new List<string>())
            {
                var delimiter = row?.IndexOf('|') ?? -1;
                if (
                    delimiter <= 0
                    || !int.TryParse(
                        row[(delimiter + 1)..],
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var amount
                    )
                    || amount <= 0
                )
                    continue;

                var packageCodeName = row[..delimiter];
                var package = manager?.GetRefPackageItem(packageCodeName);
                var good = manager?.GetRefShopGood(packageCodeName);
                if (package == null || good == null || manager.GetRefItem(package.RefItemCodeName) == null)
                    continue;

                result.TryAdd(good, amount);
            }
        }

        return result;
    }

    private async Task<BridgeCommandResult> SetShoppingListEntryAsync(
        string setting,
        string value,
        CancellationToken token
    )
    {
        var separator = setting?.IndexOf(':') ?? -1;
        var operation = separator > 0 ? setting[..separator] : string.Empty;
        var category = separator > 0 ? setting[(separator + 1)..] : string.Empty;
        if (
            operation is not "add" and not "set" and not "remove"
            || category is not "potion" and not "stable" and not "protector" and not "weapon" and not "accessory"
        )
            return new BridgeCommandResult(false, error: "Shopping-list operation or category is unsupported.");

        var delimiter = value?.IndexOf('|') ?? -1;
        var packageCodeName =
            operation == "remove" ? value
            : delimiter > 0 ? value[..delimiter]
            : string.Empty;
        var quantity = 0;
        if (
            string.IsNullOrWhiteSpace(packageCodeName)
            || packageCodeName.Length > 64
            || packageCodeName.Any(char.IsControl)
            || (operation == "remove" && delimiter >= 0)
            || ((operation is "add" or "set") && delimiter <= 0)
            || (
                delimiter > 0
                && !int.TryParse(
                    value[(delimiter + 1)..],
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out quantity
                )
            )
            || ((operation is "add" or "set") && (quantity is < 1 or > 999999))
        )
            return new BridgeCommandResult(false, error: "Shopping-list item or quantity is invalid.");

        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    var referenceManager = Game.ReferenceManager;
                    var package = referenceManager?.GetRefPackageItem(packageCodeName);
                    var good = referenceManager?.GetRefShopGood(packageCodeName);
                    if (
                        Game.Player == null
                        || Kernel.Bot?.Running == true
                        || ShoppingManager.Running
                        || package == null
                        || good == null
                        || referenceManager.GetRefItem(package.RefItemCodeName) == null
                        || !IsShopGoodInCategory(good, category)
                    )
                        return new BridgeCommandResult(
                            false,
                            error: "A loaded character, stopped shop, and current reference item are required."
                        );

                    var shopping = PlayerConfig.Profile.Shopping;
                    var originalGroups = new Dictionary<string, List<string>>(StringComparer.Ordinal)
                    {
                        ["potion"] = shopping.PotionGroup,
                        ["stable"] = shopping.StableGroup,
                        ["protector"] = shopping.ProtectorGroup,
                        ["weapon"] = shopping.WeaponGroup,
                        ["accessory"] = shopping.AccessoryGroup,
                    };
                    var oldGroups = originalGroups.ToDictionary(
                        group => group.Key,
                        group => group.Value?.ToList() ?? new List<string>(),
                        StringComparer.Ordinal
                    );
                    var existingRows = oldGroups
                        .SelectMany(group => group.Value.Select(row => new { group.Key, Row = row }))
                        .Where(entry =>
                        {
                            var rowDelimiter = entry.Row?.IndexOf('|') ?? -1;
                            return rowDelimiter > 0
                                && string.Equals(entry.Row[..rowDelimiter], packageCodeName, StringComparison.Ordinal);
                        })
                        .ToArray();

                    if (operation == "set" && !existingRows.Any(entry => entry.Key == category))
                        return new BridgeCommandResult(false, error: "The item is not in the selected shopping group.");
                    if (operation == "remove" && !existingRows.Any(entry => entry.Key == category))
                        return new BridgeCommandResult(false, error: "The item is not in the selected shopping group.");

                    var destinationCategory =
                        operation == "add" && existingRows.Length > 0 ? existingRows[0].Key : category;
                    var destinationRows = oldGroups[destinationCategory];
                    var oldAmount = 0;
                    if (existingRows.Any(entry => entry.Key == destinationCategory))
                    {
                        var existingRow = existingRows.First(entry => entry.Key == destinationCategory).Row;
                        var existingDelimiter = existingRow.IndexOf('|');
                        if (
                            !int.TryParse(
                                existingRow[(existingDelimiter + 1)..],
                                NumberStyles.None,
                                CultureInfo.InvariantCulture,
                                out oldAmount
                            )
                            || oldAmount <= 0
                        )
                            return new BridgeCommandResult(false, error: "The saved shopping quantity is invalid.");
                    }

                    var updatedAmount = operation == "add" ? oldAmount + quantity : quantity;
                    if (updatedAmount > 999999)
                        return new BridgeCommandResult(
                            false,
                            error: "Shopping quantity exceeds the maximum of 999999."
                        );

                    foreach (var group in oldGroups)
                    {
                        if (operation == "remove" && group.Key != category)
                            continue;
                        group.Value.RemoveAll(row =>
                        {
                            var rowDelimiter = row?.IndexOf('|') ?? -1;
                            return rowDelimiter > 0
                                && string.Equals(row[..rowDelimiter], packageCodeName, StringComparison.Ordinal);
                        });
                    }
                    if (operation != "remove")
                        destinationRows.Add(
                            packageCodeName + "|" + updatedAmount.ToString(CultureInfo.InvariantCulture)
                        );

                    foreach (var group in oldGroups)
                        SetShoppingCategoryRows(group.Key, group.Value);
                    if (!PlayerConfig.TrySave())
                    {
                        foreach (var group in originalGroups)
                            SetShoppingCategoryRows(group.Key, group.Value);
                        return new BridgeCommandResult(false, error: "Shopping list could not be saved.");
                    }

                    ShoppingManager.ShoppingList = BuildShoppingListFromSavedSettings();
                    EventManager.FireEvent("OnBridgeShoppingSettingsChanged");
                    return new BridgeCommandResult(
                        true,
                        data: new
                        {
                            operation,
                            category = destinationCategory,
                            packageCodeName,
                            itemCodeName = package.RefItemCodeName,
                            amount = operation == "remove" ? 0 : updatedAmount,
                        }
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> SetPickupFilterAsync(
        string operation,
        string codeName,
        CancellationToken token
    )
    {
        if (Game.Player == null)
            return new BridgeCommandResult(false, error: "A loaded character is required to change pickup filters.");
        if (Kernel.Bot?.Running == true)
            return new BridgeCommandResult(false, error: "Stop the bot before changing pickup filters.");
        if (operation is not "add" and not "addCharacter" and not "remove")
            return new BridgeCommandResult(
                false,
                error: "Pickup filter operation must be add, addCharacter, or remove."
            );
        if (string.IsNullOrWhiteSpace(codeName) || codeName.Length > 64 || codeName.Any(char.IsControl))
            return new BridgeCommandResult(false, error: "Pickup filter item code is invalid or too long.");

        var refItem = Game.ReferenceManager?.GetRefItem(codeName);
        if (refItem == null || !string.Equals(refItem.CodeName, codeName, StringComparison.Ordinal))
            return new BridgeCommandResult(
                false,
                error: "Pickup filter item code is not in the loaded reference data."
            );

        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    if (Game.Player == null || Kernel.Bot?.Running == true)
                        return new BridgeCommandResult(
                            false,
                            error: "A loaded character and stopped bot are required."
                        );
                    var currentRefItem = Game.ReferenceManager?.GetRefItem(codeName);
                    if (
                        currentRefItem == null
                        || !string.Equals(currentRefItem.CodeName, codeName, StringComparison.Ordinal)
                    )
                        return new BridgeCommandResult(
                            false,
                            error: "Pickup filter item code is not in the loaded reference data."
                        );

                    var previousFilters = PickupManager.PickupFilter.ToArray();
                    var previousSavedList = PlayerConfig.Profile.Shopping.PickupList.ToList();
                    PickupManager.PickupFilter.RemoveAll(filter => filter.CodeName == codeName);
                    if (operation != "remove")
                        PickupManager.PickupFilter.Add((codeName, operation == "addCharacter"));
                    PlayerConfig.Profile.Shopping.PickupList = PickupManager
                        .PickupFilter.Select(filter => $"{filter.CodeName}|{filter.PickOnlyChar}")
                        .ToList();

                    if (!PlayerConfig.TrySave())
                    {
                        PickupManager.PickupFilter.Clear();
                        PickupManager.PickupFilter.AddRange(previousFilters);
                        PlayerConfig.Profile.Shopping.PickupList = previousSavedList;
                        return new BridgeCommandResult(false, error: "Pickup filter could not be saved.");
                    }

                    EventManager.FireEvent("OnBridgePickupSettingsChanged");
                    return new BridgeCommandResult(
                        true,
                        data: new
                        {
                            operation,
                            codeName,
                            pickOnlyCharacter = operation == "addCharacter",
                        }
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> SetLureCenterAsync(CancellationToken token)
    {
        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    var player = Game.Player;
                    if (
                        !Game.Ready
                        || player == null
                        || Kernel.Proxy?.IsConnectedToAgentserver != true
                        || Kernel.Bot?.Running != false
                        || player.State?.LifeState != RSBot.Core.Objects.LifeState.Alive
                        || player.Exchanging
                        || player.Untouchable
                    )
                        return new BridgeCommandResult(
                            false,
                            error: "A connected living character with the bot stopped is required to set the Lure center."
                        );

                    var currentPosition = player.Position;
                    var currentArea = PlayerConfig.Profile.Lure.Area;
                    if (
                        currentArea == null
                        || currentArea.Radius is < 0 or > 100
                        || currentPosition.Region.Id == 0
                        || !float.IsFinite(currentPosition.XOffset)
                        || !float.IsFinite(currentPosition.YOffset)
                        || !float.IsFinite(currentPosition.ZOffset)
                    )
                        return new BridgeCommandResult(
                            false,
                            error: "Current Lure area or character position is invalid."
                        );

                    var previousArea = currentArea;
                    PlayerConfig.Profile.Lure.Area = new RSBot.Core.PlayerConfigProfile.TrainingAreaConfig
                    {
                        Name = "Lure",
                        Region = currentPosition.Region.Id,
                        X = currentPosition.XOffset,
                        Y = currentPosition.YOffset,
                        Z = currentPosition.ZOffset,
                        Radius = currentArea.Radius,
                        IsActive = currentArea.IsActive,
                    };
                    if (!PlayerConfig.TrySave())
                    {
                        PlayerConfig.Profile.Lure.Area = previousArea;
                        return new BridgeCommandResult(
                            false,
                            error: "Lure center could not be saved; prior settings were restored."
                        );
                    }

                    EventManager.FireEvent("OnBridgeLureSettingsChanged");
                    return new BridgeCommandResult(
                        true,
                        data: new
                        {
                            set = true,
                            region = currentPosition.Region.Id,
                            x = currentPosition.XOffset,
                            y = currentPosition.YOffset,
                            radius = currentArea.Radius,
                        }
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> SetPlayerSettingAsync(
        string command,
        string settingName,
        string settingValue,
        CancellationToken token
    )
    {
        if (Game.Player == null)
            return new BridgeCommandResult(false, error: "A loaded character is required to change player settings.");

        var requiresStoppedBot =
            command
            is "setTrainingArea"
                or "setWalkbackScript"
                or "setAttackSkills"
                or "setBuffSkills"
                or "setPickupSetting"
                or "setLureSetting"
                or "setTradeSetting"
                or "setPartySetting";
        if (requiresStoppedBot && Kernel.Bot?.Running == true)
            return new BridgeCommandResult(
                false,
                error: "Stop the bot before changing training, pickup, Lure, Trade, or Party settings."
            );

        var settingApplied = false;
        var error = string.Empty;
        var previousBooleanSetting = false;
        var hasPreviousBooleanSetting = false;
        var previousLureNumericSetting = 0;
        var hasPreviousLureNumericSetting = false;
        var previousLureRarity = string.Empty;
        var hasPreviousLureRarity = false;
        var previousTradeTracePlayerName = string.Empty;
        var previousTradeTracePlayer = false;
        var previousTradeUseRouteScripts = false;
        var hasPreviousTradeTraceSettings = false;
        var previousTradeNumericSetting = 0;
        var hasPreviousTradeNumericSetting = false;
        var dispatch = await InvokeOnUiAsync(
                () =>
                {
                    if (Game.Player == null)
                    {
                        error = "A loaded character is required to change player settings.";
                        return new UiActionResult(translationFound: true);
                    }
                    if (requiresStoppedBot && Kernel.Bot?.Running == true)
                    {
                        error = "Stop the bot before changing training, pickup, Lure, Trade, or Party settings.";
                        return new UiActionResult(translationFound: true);
                    }

                    if (command is "setLureSetting" or "setTradeSetting" or "setPartySetting")
                    {
                        hasPreviousBooleanSetting = TryGetSavedBooleanSetting(
                            command,
                            settingName,
                            out previousBooleanSetting
                        );
                        hasPreviousLureNumericSetting =
                            !hasPreviousBooleanSetting
                            && command == "setLureSetting"
                            && TryGetSavedLureNumericSetting(settingName, out previousLureNumericSetting);
                        hasPreviousLureRarity =
                            !hasPreviousBooleanSetting
                            && !hasPreviousLureNumericSetting
                            && command == "setLureSetting"
                            && TryGetSavedLureRaritySetting(settingName, out previousLureRarity);
                        hasPreviousTradeNumericSetting =
                            !hasPreviousBooleanSetting
                            && command == "setTradeSetting"
                            && TryGetSavedTradeNumericSetting(settingName, out previousTradeNumericSetting);
                        if (command == "setTradeSetting" && settingName == "tracePlayerName")
                        {
                            previousTradeTracePlayerName = PlayerConfig.Profile.Trade.TracePlayerName;
                            previousTradeTracePlayer = PlayerConfig.Profile.Trade.TracePlayer;
                            previousTradeUseRouteScripts = PlayerConfig.Profile.Trade.UseRouteScripts;
                            hasPreviousTradeTraceSettings = true;
                        }
                    }

                    var applied = command switch
                    {
                        "setTrainingArea" => TryApplyTrainingArea(settingName, settingValue, out error),
                        "setWalkbackScript" => TryApplyWalkbackScript(settingName, settingValue, out error),
                        "setAttackSkills" => TryApplySkillSelection(
                            settingName,
                            settingValue,
                            isBuffs: false,
                            out error
                        ),
                        "setBuffSkills" => TryApplySkillSelection(settingName, settingValue, isBuffs: true, out error),
                        "setPickupSetting" => TryApplyPickupSetting(settingName, settingValue, out error),
                        "setLureSetting" or "setTradeSetting" or "setPartySetting" => TryApplyPlayerSetting(
                            command,
                            settingName,
                            settingValue,
                            out error
                        ),
                        _ => TryApplyPlayerSetting(command, settingName, settingValue, out error),
                    };
                    if (!applied)
                        return new UiActionResult(translationFound: true);
                    if (!PlayerConfig.TrySave())
                    {
                        if (hasPreviousBooleanSetting)
                            TryApplyPlayerSetting(
                                command,
                                settingName,
                                previousBooleanSetting ? "true" : "false",
                                out _
                            );
                        else if (hasPreviousLureNumericSetting)
                            TryApplyPlayerSetting(
                                command,
                                settingName,
                                previousLureNumericSetting.ToString(CultureInfo.InvariantCulture),
                                out _
                            );
                        else if (hasPreviousLureRarity)
                            TryApplyPlayerSetting(command, settingName, previousLureRarity, out _);
                        else if (hasPreviousTradeNumericSetting)
                        {
                            var trade = PlayerConfig.Profile.Trade;
                            switch (settingName)
                            {
                                case "buyGoodsQuantity":
                                    trade.BuyGoodsQuantity = previousTradeNumericSetting;
                                    break;
                                case "maxTransportDistance":
                                    trade.MaxTransportDistance = previousTradeNumericSetting;
                                    break;
                                case "selectedRouteListIndex":
                                    trade.SelectedRouteListIndex = previousTradeNumericSetting;
                                    break;
                            }
                        }
                        else if (hasPreviousTradeTraceSettings)
                        {
                            PlayerConfig.Profile.Trade.TracePlayerName = previousTradeTracePlayerName;
                            PlayerConfig.Profile.Trade.TracePlayer = previousTradeTracePlayer;
                            PlayerConfig.Profile.Trade.UseRouteScripts = previousTradeUseRouteScripts;
                        }
                        error = "Player settings could not be saved; the change was not confirmed as persisted.";
                        return new UiActionResult(translationFound: true);
                    }
                    EventManager.FireEvent(
                        command switch
                        {
                            "setTrainingSetting" or "setTrainingArea" or "setWalkbackScript" =>
                                "OnBridgeTrainingSettingsChanged",
                            "setSkillSetting" => "OnBridgeSkillSettingsChanged",
                            "setLureSetting" => "OnBridgeLureSettingsChanged",
                            "setTradeSetting" => "OnBridgeTradeSettingsChanged",
                            "setPartySetting" => "OnBridgePartySettingsChanged",
                            "setPickupSetting" => "OnBridgePickupSettingsChanged",
                            "setAttackSkills" or "setBuffSkills" => "OnBridgeSkillSelectionChanged",
                            _ => "OnBridgeProtectionSettingsChanged",
                        }
                    );
                    settingApplied = true;
                    return new UiActionResult(translationFound: true);
                },
                token
            )
            .ConfigureAwait(false);
        if (!dispatch.Succeeded)
            return new BridgeCommandResult(false, error: $"Could not apply player setting: {dispatch.Error}");
        if (!settingApplied)
            return new BridgeCommandResult(false, error: error);
        return requiresStoppedBot
            ? new BridgeCommandResult(true, data: new { saved = true, command })
            : new BridgeCommandResult(true, data: new { setting = settingName, value = settingValue });
    }

    private static bool TryApplyTrainingArea(string mode, string value, out string error)
    {
        error = string.Empty;
        var player = Game.Player;
        if (player == null)
        {
            error = "A loaded character is required to set a training area.";
            return false;
        }

        var position = player.Position;
        var region = position.Region.Id;

        float x;
        float y;
        var z = position.ZOffset;
        int radius;
        if (string.Equals(mode, "current", StringComparison.Ordinal))
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out radius))
            {
                error = "For current-position mode, value must be a radius from 5 through 100.";
                return false;
            }
            x = position.XOffset;
            y = position.YOffset;
        }
        else if (string.Equals(mode, "coordinates", StringComparison.Ordinal))
        {
            var coordinates = value.Split(',', StringSplitOptions.None);
            if (
                coordinates.Length != 3
                || !float.TryParse(coordinates[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                || !float.TryParse(coordinates[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                || !int.TryParse(coordinates[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out radius)
            )
            {
                error =
                    "Coordinates must be finite local X,Y values in [0,1920), followed by a radius from 5 through 100.";
                return false;
            }
        }
        else
        {
            error = "setting must be current or coordinates.";
            return false;
        }

        if (!float.IsFinite(x) || !float.IsFinite(y) || x < 0 || x >= 1920 || y < 0 || y >= 1920)
        {
            error = "Coordinates must be finite local X,Y values in [0,1920) within the loaded character's region.";
            return false;
        }
        if (radius is < 5 or > 100)
        {
            error = "Training-area radius must be between 5 and 100, matching the old-window area control.";
            return false;
        }
        if (!float.IsFinite(z))
        {
            error = "The loaded character position is not valid.";
            return false;
        }

        var training = PlayerConfig.Profile.Training;
        if (training == null)
        {
            error = "Training settings are unavailable.";
            return false;
        }
        training.Areas ??= new();
        var area = training.Areas.FirstOrDefault(existing => existing.IsActive);
        if (area == null)
        {
            area = new RSBot.Core.PlayerConfigProfile.TrainingAreaConfig { Name = "Bridge area" };
            training.Areas.Add(area);
        }
        foreach (var existing in training.Areas)
            existing.IsActive = false;

        area.Region = region;
        area.X = x;
        area.Y = y;
        area.Z = z;
        area.Radius = radius;
        area.IsActive = true;
        training.Index = training.Areas.IndexOf(area);
        return true;
    }

    private static bool TryApplyWalkbackScript(string setting, string value, out string error)
    {
        error = string.Empty;
        if (!string.Equals(setting, "file", StringComparison.Ordinal))
        {
            error = "setting must be file.";
            return false;
        }
        var training = PlayerConfig.Profile.Training;
        if (training == null)
        {
            error = "Training settings are unavailable.";
            return false;
        }
        if (value.Length == 0)
        {
            training.WalkbackFile = string.Empty;
            return true;
        }
        if (!BridgeScriptPathPolicy.TryResolve(ScriptManager.InitialDirectory, value, out var path, out error))
            return false;

        training.WalkbackFile = path;
        return true;
    }

    private static bool TryApplySkillSelection(string setting, string value, bool isBuffs, out string error)
    {
        error = string.Empty;
        var skillsConfig = PlayerConfig.Profile.Skills;
        if (skillsConfig == null || Game.Player?.Skills == null)
        {
            error = "The loaded character's skills are unavailable.";
            return false;
        }

        int rarityIndex = -1;
        if (isBuffs)
        {
            if (!string.Equals(setting, "skills", StringComparison.Ordinal))
            {
                error = "setting must be skills.";
                return false;
            }
        }
        else if (
            !int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out rarityIndex)
            || rarityIndex is < 0 or > 9
        )
        {
            error = "For attacks, setting must be a monster-rarity index from 0 through 9.";
            return false;
        }

        if (!TryParseSkillIds(value, out var skillIds, out error))
            return false;

        var resolvedSkills = new List<SkillInfo>();
        var abilitySkills = new List<SkillInfo>();
        if (isBuffs)
            Game.Player.TryGetAbilitySkills(out abilitySkills);

        foreach (var skillId in skillIds)
        {
            var skill = isBuffs ? abilitySkills.FirstOrDefault(candidate => candidate.Id == skillId) : null;
            var isAbilitySkill = skill != null;
            skill ??= Game.Player.Skills.GetSkillInfoById(skillId);
            if (
                skill == null
                || skill.Record == null
                || skill.IsPassive
                || !skill.Enabled
                || skill.IsImbue
                || (!isAbilitySkill && skill.Record.ReqCommon_Mastery1 == 1000)
            )
            {
                error = $"Skill {skillId} is not an active skill available to the loaded character.";
                return false;
            }

            if (
                isBuffs
                    ? (skill.IsAttack || skill.Record.TargetGroup_Enemy_M)
                    : !(skill.IsAttack || skill.Record.TargetGroup_Enemy_M)
            )
            {
                error = isBuffs
                    ? $"Skill {skillId} is an attack skill and cannot be assigned as a buff."
                    : $"Skill {skillId} is not an attack skill for the selected rarity list.";
                return false;
            }

            if (
                skill.Record.Action_Overlap != 0
                && resolvedSkills.Any(existing => existing.Record.Action_Overlap == skill.Record.Action_Overlap)
            )
            {
                error = $"Skill {skillId} overlaps another selected skill, matching the old-window list rules.";
                return false;
            }
            resolvedSkills.Add(skill);
        }

        if (isBuffs)
        {
            skillsConfig.BuffSkills = skillIds;
        }
        else
        {
            skillsConfig.AttackSkillsByRarity ??= new();
            skillsConfig.AttackSkillsByRarity[rarityIndex] = skillIds;
        }
        return true;
    }

    private static bool TryParseSkillIds(string value, out List<uint> skillIds, out string error)
    {
        skillIds = new List<uint>();
        error = string.Empty;
        if (value.Length == 0)
            return true;
        if (value.Length > 4096)
        {
            error = "Skill selection is too large.";
            return false;
        }

        var entries = value.Split(',', StringSplitOptions.None);
        if (entries.Length > 64)
        {
            error = "At most 64 skill IDs may be assigned at once.";
            return false;
        }
        foreach (var entry in entries)
        {
            if (!uint.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0)
            {
                error = "Skill IDs must be positive unsigned integers separated by commas.";
                return false;
            }
            if (skillIds.Contains(id))
            {
                error = "Duplicate skill IDs are not allowed.";
                return false;
            }
            skillIds.Add(id);
        }
        return true;
    }

    private static bool TryApplyPickupSetting(string settingName, string value, out string error)
    {
        error = string.Empty;
        if (!bool.TryParse(value, out var enabled))
        {
            error = "value must be true or false.";
            return false;
        }

        var pickup = PlayerConfig.Profile.Pickup;
        switch (settingName)
        {
            case "pickupGold":
                pickup.PickupGold = enabled;
                break;
            case "pickupRareItems":
                pickup.PickupRareItems = enabled;
                break;
            case "pickupBlueItems":
                pickup.PickupBlueItems = enabled;
                break;
            case "pickupQuestItems":
                pickup.PickupQuestItems = enabled;
                break;
            case "pickupAnyEquips":
                pickup.PickupAnyEquips = enabled;
                break;
            case "pickupEverything":
                pickup.PickupEverything = enabled;
                break;
            case "pickupWhileBotting":
                pickup.PickupWhileBotting = enabled;
                pickup.PickupWhileAttacking = enabled;
                break;
            case "pickupInBerzerk":
                pickup.PickupInBerzerk = enabled;
                break;
            case "justPickMyItems":
                pickup.JustPickMyItems = enabled;
                break;
            case "useAbilityPet":
                pickup.UseAbilityPet = enabled;
                break;
            default:
                error = "Unsupported pickup setting.";
                return false;
        }

        return true;
    }

    private static bool TryGetSavedLureNumericSetting(string settingName, out int value)
    {
        var lure = PlayerConfig.Profile.Lure;
        value = settingName switch
        {
            "stayAtCenterForSeconds" => lure.StayAtCenterForSeconds,
            "numPartyMemberDead" => lure.NumPartyMemberDead,
            "numPartyMember" => lure.NumPartyMember,
            "numMonsterType" => lure.NumMonsterType,
            "numPartyMembersOnSpot" => lure.NumPartyMembersOnSpot,
            "radius" when lure.Area != null => lure.Area.Radius,
            _ => 0,
        };
        return settingName
                is "stayAtCenterForSeconds"
                    or "numPartyMemberDead"
                    or "numPartyMember"
                    or "numMonsterType"
                    or "numPartyMembersOnSpot"
            || settingName == "radius" && lure.Area != null;
    }

    private static bool TryGetSavedTradeNumericSetting(string settingName, out int value)
    {
        var trade = PlayerConfig.Profile.Trade;
        value = settingName switch
        {
            "buyGoodsQuantity" => trade.BuyGoodsQuantity,
            "maxTransportDistance" => trade.MaxTransportDistance,
            "selectedRouteListIndex" => trade.SelectedRouteListIndex,
            _ => 0,
        };
        return settingName is "buyGoodsQuantity" or "maxTransportDistance" or "selectedRouteListIndex";
    }

    private static bool TryGetSavedLureRaritySetting(string settingName, out string value)
    {
        value = string.Empty;
        if (settingName != "selectedMonsterType")
            return false;

        value = PlayerConfig.Profile.Lure.SelectedMonsterType.ToString();
        return true;
    }

    private static bool TryGetSavedBooleanSetting(string command, string settingName, out bool value)
    {
        value = false;
        if (command == "setLureSetting")
        {
            var lure = PlayerConfig.Profile.Lure;
            switch (settingName)
            {
                case "walkRandomly":
                    value = lure.WalkRandomly;
                    return true;
                case "stayAtCenter":
                    value = lure.StayAtCenter;
                    return true;
                case "stayAtCenterForN":
                    value = lure.StayAtCenterForN;
                    return true;
                case "useSpeedDrug":
                    value = lure.UseSpeedDrug;
                    return true;
                case "useHowlingShout":
                    value = lure.UseHowlingShout;
                    return true;
                case "useNormalAttack":
                    value = lure.UseNormalAttack;
                    return true;
                case "noHowlingAtCenter":
                    value = lure.NoHowlingAtCenter;
                    return true;
                case "useAttackingSkills":
                    value = lure.UseAttackingSkills;
                    return true;
                case "stopIfNumPartyMemberDead":
                    value = lure.StopIfNumPartyMemberDead;
                    return true;
                case "stopIfNumPartyMember":
                    value = lure.StopIfNumPartyMember;
                    return true;
                case "stopIfNumMonsterType":
                    value = lure.StopIfNumMonsterType;
                    return true;
                case "stopIfNumPartyMembersOnSpot":
                    value = lure.StopIfNumPartyMembersOnSpot;
                    return true;
            }
        }
        else if (command == "setTradeSetting")
        {
            var trade = PlayerConfig.Profile.Trade;
            switch (settingName)
            {
                case "mountTransport":
                    value = trade.MountTransport;
                    return true;
                case "runTownScript":
                    value = trade.RunTownScript;
                    return true;
                case "waitForHunter":
                    value = trade.WaitForHunter;
                    return true;
                case "attackThiefPlayers":
                    value = trade.AttackThiefPlayers;
                    return true;
                case "attackThiefNpcs":
                    value = trade.AttackThiefNpcs;
                    return true;
                case "castBuffs":
                    value = trade.CastBuffs;
                    return true;
                case "counterAttack":
                    value = trade.CounterAttack;
                    return true;
                case "protectTransport":
                    value = trade.ProtectTransport;
                    return true;
                case "buyGoods":
                    value = trade.BuyGoods;
                    return true;
                case "sellGoods":
                    value = trade.SellGoods;
                    return true;
            }
        }
        else if (command == "setPartySetting")
        {
            var party = PlayerConfig.Profile.Party;
            switch (settingName)
            {
                case "expAutoShare":
                    value = party.ExpAutoShare;
                    return true;
                case "itemAutoShare":
                    value = party.ItemAutoShare;
                    return true;
                case "allowInvitations":
                    value = party.AllowInvitations;
                    return true;
            }
        }

        return false;
    }

    private static bool TryApplyPlayerSetting(string command, string settingName, string value, out string error)
    {
        error = string.Empty;
        var boolValue = false;
        decimal number;
        var profile = PlayerConfig.Profile;

        if (command == "setLureSetting")
        {
            var lure = profile.Lure;
            if (
                settingName
                is not "walkRandomly"
                    and not "stayAtCenter"
                    and not "stayAtCenterForN"
                    and not "useSpeedDrug"
                    and not "useHowlingShout"
                    and not "useNormalAttack"
                    and not "noHowlingAtCenter"
                    and not "useAttackingSkills"
                    and not "stopIfNumPartyMemberDead"
                    and not "stopIfNumPartyMember"
                    and not "stopIfNumMonsterType"
                    and not "stopIfNumPartyMembersOnSpot"
                    and not "stayAtCenterForSeconds"
                    and not "numPartyMemberDead"
                    and not "numPartyMember"
                    and not "numMonsterType"
                    and not "numPartyMembersOnSpot"
                    and not "radius"
                    and not "selectedMonsterType"
            )
            {
                error = "Lure setting is not allowlisted.";
                return false;
            }
            var booleanSetting =
                settingName
                is "walkRandomly"
                    or "stayAtCenter"
                    or "stayAtCenterForN"
                    or "useSpeedDrug"
                    or "useHowlingShout"
                    or "useNormalAttack"
                    or "noHowlingAtCenter"
                    or "useAttackingSkills"
                    or "stopIfNumPartyMemberDead"
                    or "stopIfNumPartyMember"
                    or "stopIfNumMonsterType"
                    or "stopIfNumPartyMembersOnSpot";
            if (booleanSetting && !bool.TryParse(value, out boolValue))
            {
                error = "value must be true or false.";
                return false;
            }
            if (settingName == "selectedMonsterType")
            {
                var selectedRarity = value switch
                {
                    "General" => RSBot.Core.Objects.MonsterRarity.General,
                    "Champion" => RSBot.Core.Objects.MonsterRarity.Champion,
                    "Giant" => RSBot.Core.Objects.MonsterRarity.Giant,
                    "GeneralParty" => RSBot.Core.Objects.MonsterRarity.GeneralParty,
                    "ChampionParty" => RSBot.Core.Objects.MonsterRarity.ChampionParty,
                    "GiantParty" => RSBot.Core.Objects.MonsterRarity.GiantParty,
                    "Elite" => RSBot.Core.Objects.MonsterRarity.Elite,
                    "EliteStrong" => RSBot.Core.Objects.MonsterRarity.EliteStrong,
                    "Unique" => RSBot.Core.Objects.MonsterRarity.Unique,
                    "Event" => RSBot.Core.Objects.MonsterRarity.Event,
                    _ => (RSBot.Core.Objects.MonsterRarity?)null,
                };
                if (!selectedRarity.HasValue)
                {
                    error = "Lure monster rarity is not on the old-window allowlist.";
                    return false;
                }
                lure.SelectedMonsterType = selectedRarity.Value;
                return true;
            }
            if (!booleanSetting)
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var numericValue))
                {
                    error = "Lure numeric setting must be an integer.";
                    return false;
                }
                var (minimum, maximum) = settingName switch
                {
                    "stayAtCenterForSeconds" => (1, 100),
                    "numPartyMemberDead" => (1, 8),
                    "numPartyMember" => (1, 8),
                    "numMonsterType" => (0, 100),
                    "numPartyMembersOnSpot" => (1, 8),
                    "radius" => (0, 100),
                    _ => (1, 0),
                };
                if (numericValue < minimum || numericValue > maximum)
                {
                    error = "Lure numeric setting is outside the old-window control range.";
                    return false;
                }
                switch (settingName)
                {
                    case "stayAtCenterForSeconds":
                        lure.StayAtCenterForSeconds = numericValue;
                        break;
                    case "numPartyMemberDead":
                        lure.NumPartyMemberDead = numericValue;
                        break;
                    case "numPartyMember":
                        lure.NumPartyMember = numericValue;
                        break;
                    case "numMonsterType":
                        lure.NumMonsterType = numericValue;
                        break;
                    case "numPartyMembersOnSpot":
                        lure.NumPartyMembersOnSpot = numericValue;
                        break;
                    case "radius":
                        if (lure.Area == null)
                        {
                            error = "A configured Lure area is required to set its radius.";
                            return false;
                        }
                        lure.Area.Radius = numericValue;
                        break;
                }
                return true;
            }
            switch (settingName)
            {
                case "walkRandomly":
                    lure.WalkRandomly = boolValue;
                    break;
                case "stayAtCenter":
                    lure.StayAtCenter = boolValue;
                    break;
                case "stayAtCenterForN":
                    lure.StayAtCenterForN = boolValue;
                    break;
                case "useSpeedDrug":
                    lure.UseSpeedDrug = boolValue;
                    break;
                case "useHowlingShout":
                    lure.UseHowlingShout = boolValue;
                    break;
                case "useNormalAttack":
                    lure.UseNormalAttack = boolValue;
                    break;
                case "noHowlingAtCenter":
                    lure.NoHowlingAtCenter = boolValue;
                    break;
                case "useAttackingSkills":
                    lure.UseAttackingSkills = boolValue;
                    break;
                case "stopIfNumPartyMemberDead":
                    lure.StopIfNumPartyMemberDead = boolValue;
                    break;
                case "stopIfNumPartyMember":
                    lure.StopIfNumPartyMember = boolValue;
                    break;
                case "stopIfNumMonsterType":
                    lure.StopIfNumMonsterType = boolValue;
                    break;
                case "stopIfNumPartyMembersOnSpot":
                    lure.StopIfNumPartyMembersOnSpot = boolValue;
                    break;
            }
            return true;
        }

        if (command == "setTradeSetting" && settingName == "selectedRouteListIndex")
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var routeIndex))
            {
                error = "Trade route selection must be an integer index.";
                return false;
            }
            var routeList = profile.Trade.RouteScriptList;
            var routeScripts = profile.Trade.RouteScripts;
            var routeNames = routeScripts?.Keys.ToArray();
            if (
                routeList == null
                || routeNames == null
                || routeIndex < 0
                || routeIndex >= routeList.Count
                || routeIndex >= routeNames.Length
                || !string.Equals(routeList[routeIndex], routeNames[routeIndex], StringComparison.Ordinal)
                || !routeScripts.ContainsKey(routeList[routeIndex])
            )
            {
                error = "Trade route selection is not a current, consistent old-window list.";
                return false;
            }
            profile.Trade.SelectedRouteListIndex = routeIndex;
            return true;
        }

        if (command == "setTradeSetting" && settingName is "buyGoodsQuantity" or "maxTransportDistance")
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var numericValue))
            {
                error = "Trade numeric setting must be an integer.";
                return false;
            }
            var (minimum, maximum) = settingName switch
            {
                "buyGoodsQuantity" => (0, 999999),
                "maxTransportDistance" => (1, 100),
                _ => (1, 0),
            };
            if (numericValue < minimum || numericValue > maximum)
            {
                error = "Trade numeric setting is outside the old-window control range.";
                return false;
            }
            if (settingName == "buyGoodsQuantity")
                profile.Trade.BuyGoodsQuantity = numericValue;
            else
                profile.Trade.MaxTransportDistance = numericValue;
            return true;
        }

        if (command == "setTradeSetting" && settingName == "tracePlayerName")
        {
            if (
                string.IsNullOrWhiteSpace(value)
                || value.Length > 64
                || value != value.Trim()
                || value.Any(char.IsControl)
            )
            {
                error = "Trace target must be an exact visible player name.";
                return false;
            }
            if (
                !Game.Ready
                || Game.Player == null
                || Kernel.Proxy?.IsConnectedToAgentserver != true
                || Kernel.Bot?.Running != false
            )
            {
                error = "A connected character and stopped bot are required to select a Trade trace target.";
                return false;
            }
            if (!SpawnManager.TryGetEntities<SpawnedPlayer>(out var visiblePlayers))
            {
                error = "Current visible players are unavailable.";
                return false;
            }
            var matches = visiblePlayers
                .Where(player => string.Equals(player.Name, value, StringComparison.Ordinal))
                .Take(2)
                .ToArray();
            if (matches.Length != 1 || matches[0].UniqueId == Game.Player.UniqueId)
            {
                error = "Trace target must be one unique visible player other than this character.";
                return false;
            }

            var trade = profile.Trade;
            trade.TracePlayerName = value;
            trade.TracePlayer = true;
            trade.UseRouteScripts = false;
            return true;
        }

        if (command == "setTradeSetting")
        {
            var trade = profile.Trade;
            if (
                settingName
                is not "mountTransport"
                    and not "runTownScript"
                    and not "waitForHunter"
                    and not "attackThiefPlayers"
                    and not "attackThiefNpcs"
                    and not "castBuffs"
                    and not "counterAttack"
                    and not "protectTransport"
                    and not "buyGoods"
                    and not "sellGoods"
            )
            {
                error = "Trade setting is not allowlisted.";
                return false;
            }
            if (!bool.TryParse(value, out boolValue))
            {
                error = "value must be true or false.";
                return false;
            }
            switch (settingName)
            {
                case "mountTransport":
                    trade.MountTransport = boolValue;
                    break;
                case "runTownScript":
                    trade.RunTownScript = boolValue;
                    break;
                case "waitForHunter":
                    trade.WaitForHunter = boolValue;
                    break;
                case "attackThiefPlayers":
                    trade.AttackThiefPlayers = boolValue;
                    break;
                case "attackThiefNpcs":
                    trade.AttackThiefNpcs = boolValue;
                    break;
                case "castBuffs":
                    trade.CastBuffs = boolValue;
                    break;
                case "counterAttack":
                    trade.CounterAttack = boolValue;
                    break;
                case "protectTransport":
                    trade.ProtectTransport = boolValue;
                    break;
                case "buyGoods":
                    trade.BuyGoods = boolValue;
                    break;
                case "sellGoods":
                    trade.SellGoods = boolValue;
                    break;
            }
            return true;
        }

        if (command == "setPartySetting")
        {
            var party = profile.Party;
            if (settingName is not "expAutoShare" and not "itemAutoShare" and not "allowInvitations")
            {
                error = "Party setting is not allowlisted.";
                return false;
            }
            if (!bool.TryParse(value, out boolValue))
            {
                error = "value must be true or false.";
                return false;
            }
            switch (settingName)
            {
                case "expAutoShare":
                    party.ExpAutoShare = boolValue;
                    break;
                case "itemAutoShare":
                    party.ItemAutoShare = boolValue;
                    break;
                case "allowInvitations":
                    party.AllowInvitations = boolValue;
                    break;
            }
            return true;
        }

        if (command == "setTrainingSetting")
        {
            var training = profile.Training;
            if (
                settingName
                is "attackWeakerFirst"
                    or "dontFollowMobs"
                    or "ignoreDimensionPillar"
                    or "walkAround"
                    or "returnToCenter"
                    or "castBuffs"
                    or "useMount"
                    or "useSpeedDrug"
                    or "useReverseScroll"
                    or "berserkWhenFull"
                    or "berserkOnMonsterRarity"
                    or "berserkOnMonsterAmount"
                    or "berserkAvoidance"
                    or "assistantModeEnabled"
                    or "assistantCombatEnabled"
            )
            {
                if (!bool.TryParse(value, out boolValue))
                {
                    error = "value must be true or false.";
                    return false;
                }
                switch (settingName)
                {
                    case "attackWeakerFirst":
                        training.AttackWeakerFirst = boolValue;
                        break;
                    case "dontFollowMobs":
                        training.DontFollowMobs = boolValue;
                        break;
                    case "ignoreDimensionPillar":
                        training.IgnoreDimensionPillar = boolValue;
                        break;
                    case "walkAround":
                        training.WalkAround = boolValue;
                        break;
                    case "returnToCenter":
                        training.ReturnToCenter = boolValue;
                        break;
                    case "castBuffs":
                        training.CastBuffs = boolValue;
                        break;
                    case "useMount":
                        training.UseMount = boolValue;
                        break;
                    case "useSpeedDrug":
                        training.UseSpeedDrug = boolValue;
                        break;
                    case "useReverseScroll":
                        training.UseReverseScroll = boolValue;
                        break;
                    case "berserkWhenFull":
                        training.BerserkWhenFull = boolValue;
                        break;
                    case "berserkOnMonsterRarity":
                        training.BerserkOnMonsterRarity = boolValue;
                        break;
                    case "berserkOnMonsterAmount":
                        training.BerserkOnMonsterAmount = boolValue;
                        break;
                    case "berserkAvoidance":
                        training.BerserkAvoidance = boolValue;
                        break;
                    case "assistantModeEnabled":
                        training.AssistantModeEnabled = boolValue;
                        break;
                    case "assistantCombatEnabled":
                        training.AssistantCombatEnabled = boolValue;
                        break;
                }
                return true;
            }

            if (!TryParseBoundedNumber(value, settingName, out number, out error))
                return false;
            switch (settingName)
            {
                case "minBerserkMonsterAmount" when number is >= 2 and <= 10:
                    training.MinBerserkMonsterAmount = (byte)number;
                    return true;
                case "followDistance" when number is >= 1 and <= 30:
                    training.FollowDistance = (int)number;
                    return true;
                case "combatRadius" when number is >= 1 and <= 50:
                    training.CombatRadius = (int)number;
                    return true;
                default:
                    error = "Training setting is not allowlisted or is outside its supported range.";
                    return false;
            }
        }

        if (command == "setSkillSetting")
        {
            var skills = profile.Skills;
            if (
                settingName
                is "useSkillsInOrder"
                    or "useDefaultAttack"
                    or "castBuffsBetweenAttacks"
                    or "castBuffsDuringWalkBack"
                    or "castBuffsInTowns"
                    or "useTeleportSkill"
                    or "warlockMode"
                    or "doNotAttack"
                    or "acceptResurrection"
                    or "resurrectPartyMembers"
                    or "autoLearnMastery"
                    or "learnMasteryWhenBotStopped"
                    or "showAttacks"
                    or "showBuffs"
                    or "hideLowerLevelSkills"
            )
            {
                if (!bool.TryParse(value, out boolValue))
                {
                    error = "value must be true or false.";
                    return false;
                }
                switch (settingName)
                {
                    case "useSkillsInOrder":
                        skills.UseSkillsInOrder = boolValue;
                        break;
                    case "useDefaultAttack":
                        skills.UseDefaultAttack = boolValue;
                        break;
                    case "castBuffsBetweenAttacks":
                        skills.CastBuffsBetweenAttacks = boolValue;
                        break;
                    case "castBuffsDuringWalkBack":
                        skills.CastBuffsDuringWalkBack = boolValue;
                        break;
                    case "castBuffsInTowns":
                        skills.CastBuffsInTowns = boolValue;
                        break;
                    case "useTeleportSkill":
                        skills.UseTeleportSkill = boolValue;
                        break;
                    case "warlockMode":
                        skills.WarlockMode = boolValue;
                        break;
                    case "doNotAttack":
                        skills.DoNotAttack = boolValue;
                        break;
                    case "acceptResurrection":
                        skills.AcceptResurrection = boolValue;
                        break;
                    case "resurrectPartyMembers":
                        skills.ResurrectPartyMembers = boolValue;
                        break;
                    case "autoLearnMastery":
                        skills.AutoLearnMastery = boolValue;
                        break;
                    case "learnMasteryWhenBotStopped":
                        skills.LearnMasteryWhenBotStopped = boolValue;
                        break;
                    case "showAttacks":
                        skills.ShowAttacks = boolValue;
                        break;
                    case "showBuffs":
                        skills.ShowBuffs = boolValue;
                        break;
                    case "hideLowerLevelSkills":
                        skills.HideLowerLevelSkills = boolValue;
                        break;
                }
                return true;
            }

            if (!TryParseBoundedNumber(value, settingName, out number, out error))
                return false;
            switch (settingName)
            {
                case "resRadius" when number is >= 1 and <= 100:
                    skills.ResRadius = (ushort)number;
                    return true;
                case "resDelaySeconds" when number is >= 1 and <= 300:
                    skills.ResDelaySeconds = (ushort)number;
                    return true;
                case "masteryGap" when number is >= 0 and <= 9:
                    skills.MasteryGap = (int)number;
                    return true;
                default:
                    error = "Skill setting is not allowlisted or is outside its supported range.";
                    return false;
            }
        }

        if (command == "setProtectionSetting")
        {
            var protection = profile.Protection;
            if (
                settingName
                is "useHpPotions"
                    or "useMpPotions"
                    or "useVigorHp"
                    or "useVigorMp"
                    or "useUniversalPills"
                    or "useAbnormalStatePotion"
                    or "useSkillHp"
                    or "useSkillMp"
                    or "useBadStatusSkill"
                    or "usePetHp"
                    or "usePetHgp"
                    or "autoSummonAttackPet"
                    or "autoReviveAttackPet"
                    or "returnOnFullPetInventory"
                    or "checkDead"
                    or "checkDurability"
                    or "autoRepairWeaponWithHammer"
                    or "checkInventoryFull"
                    or "checkNoArrows"
                    or "checkNoHpPotions"
                    or "checkNoMpPotions"
                    or "checkLevelUp"
                    or "stopBotOnReturnToTown"
                    or "increaseWhenBotStopped"
                    or "checkShardFatigue"
            )
            {
                if (!bool.TryParse(value, out boolValue))
                {
                    error = "value must be true or false.";
                    return false;
                }
                switch (settingName)
                {
                    case "useHpPotions":
                        protection.UseHpPotions = boolValue;
                        break;
                    case "useMpPotions":
                        protection.UseMpPotions = boolValue;
                        break;
                    case "useVigorHp":
                        protection.UseVigorHp = boolValue;
                        break;
                    case "useVigorMp":
                        protection.UseVigorMp = boolValue;
                        break;
                    case "useUniversalPills":
                        protection.UseUniversalPills = boolValue;
                        break;
                    case "useAbnormalStatePotion":
                        protection.UseAbnormalStatePotion = boolValue;
                        break;
                    case "useSkillHp":
                        protection.UseSkillHp = boolValue;
                        break;
                    case "useSkillMp":
                        protection.UseSkillMp = boolValue;
                        break;
                    case "useBadStatusSkill":
                        protection.UseBadStatusSkill = boolValue;
                        break;
                    case "usePetHp":
                        protection.UsePetHp = boolValue;
                        break;
                    case "usePetHgp":
                        protection.UsePetHgp = boolValue;
                        break;
                    case "autoSummonAttackPet":
                        protection.AutoSummonAttackPet = boolValue;
                        break;
                    case "autoReviveAttackPet":
                        protection.AutoReviveAttackPet = boolValue;
                        break;
                    case "returnOnFullPetInventory":
                        protection.ReturnOnFullPetInventory = boolValue;
                        break;
                    case "checkDead":
                        protection.CheckDead = boolValue;
                        break;
                    case "checkDurability":
                        protection.CheckDurability = boolValue;
                        break;
                    case "autoRepairWeaponWithHammer":
                        protection.AutoRepairWeaponWithHammer = boolValue;
                        break;
                    case "checkInventoryFull":
                        protection.CheckInventoryFull = boolValue;
                        break;
                    case "checkNoArrows":
                        protection.CheckNoArrows = boolValue;
                        break;
                    case "checkNoHpPotions":
                        protection.CheckNoHpPotions = boolValue;
                        break;
                    case "checkNoMpPotions":
                        protection.CheckNoMpPotions = boolValue;
                        break;
                    case "checkLevelUp":
                        protection.CheckLevelUp = boolValue;
                        break;
                    case "stopBotOnReturnToTown":
                        protection.StopBotOnReturnToTown = boolValue;
                        break;
                    case "increaseWhenBotStopped":
                        protection.IncreaseWhenBotStopped = boolValue;
                        break;
                    case "checkShardFatigue":
                        protection.CheckShardFatigue = boolValue;
                        break;
                }
                return true;
            }

            if (!TryParseBoundedNumber(value, settingName, out number, out error))
                return false;
            switch (settingName)
            {
                case "minHpPotionPercent" when number is >= 1 and <= 100:
                    protection.MinHpPotionPercent = (int)number;
                    return true;
                case "minMpPotionPercent" when number is >= 1 and <= 100:
                    protection.MinMpPotionPercent = (int)number;
                    return true;
                case "minPlayerHpVigorPercent" when number is >= 1 and <= 100:
                    protection.MinPlayerHpVigorPercent = (int)number;
                    return true;
                case "minPlayerMpVigorPercent" when number is >= 1 and <= 100:
                    protection.MinPlayerMpVigorPercent = (int)number;
                    return true;
                case "minSkillHpPercent" when number is >= 1 and <= 100:
                    protection.MinSkillHpPercent = (int)number;
                    return true;
                case "minSkillMpPercent" when number is >= 1 and <= 100:
                    protection.MinSkillMpPercent = (int)number;
                    return true;
                case "minHpPotionsLeft" when number is >= 0 and <= 9999:
                    protection.MinHpPotionsLeft = (int)number;
                    return true;
                case "minMpPotionsLeft" when number is >= 0 and <= 9999:
                    protection.MinMpPotionsLeft = (int)number;
                    return true;
                case "minPetHpPercent" when number is >= 1 and <= 100:
                    protection.MinPetHpPercent = (int)number;
                    return true;
                case "minPetHgpPercent" when number is >= 1 and <= 100:
                    protection.MinPetHgpPercent = (int)number;
                    return true;
                case "deadTimeoutSeconds" when number is >= 1 and <= 600:
                    protection.DeadTimeoutSeconds = (int)number;
                    return true;
                case "shardFatigueMinToDc" when number is >= 0 and <= 300:
                    protection.ShardFatigueMinToDc = (int)number;
                    return true;
                default:
                    error = "Protection setting is not allowlisted or is outside its supported range.";
                    return false;
            }
        }

        error = "Unknown player-settings command.";
        return false;
    }

    private static bool TryParseBoundedNumber(string value, string settingName, out decimal number, out string error)
    {
        error = string.Empty;
        if (!decimal.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
        {
            error = "value must be a whole number using invariant-culture notation.";
            return false;
        }
        return true;
    }

    private async Task<BridgeCommandResult> SetGeneralSettingAsync(
        string settingName,
        string settingValue,
        CancellationToken token
    )
    {
        if (InstanceRuntimeContext.IsIsolated)
            return new BridgeCommandResult(
                false,
                error: "Shared General settings cannot be changed by an isolated instance."
            );

        var appliedValue =
            settingName == "application.themeMode" ? settingValue.Trim().ToLowerInvariant() : settingValue;
        var dispatch = await InvokeOnUiAsync(
                () =>
                {
                    if (!TryApplyGeneralSetting(settingName, appliedValue, out var validationError))
                        throw new ArgumentException(validationError);
                    EventManager.FireEvent("OnBridgeGeneralSettingsChanged", settingName, appliedValue);
                    return new UiActionResult(translationFound: true);
                },
                token
            )
            .ConfigureAwait(false);
        if (!dispatch.Succeeded)
            return new BridgeCommandResult(false, error: $"Could not apply setting: {dispatch.Error}");

        return new BridgeCommandResult(true, data: new { setting = settingName, value = appliedValue });
    }

    private static bool TryApplyGeneralSetting(string settingName, string value, out string error)
    {
        error = null;
        var bot = GlobalConfig.Profile.Bot;
        bool boolValue;
        decimal decimalValue;
        Action rollback = null;
        switch (settingName)
        {
            case "general.language":
            {
                var language = LanguageManager
                    .GetLanguages()
                    .FirstOrDefault(entry => string.Equals(entry.Key, value, StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrWhiteSpace(language.Key))
                {
                    error = "language must match a language installed in OasisBot.";
                    return false;
                }
                if (!GeneralConfig.TryUpdate(settings => settings.Language = language.Key))
                {
                    GeneralConfig.Load();
                    error = "General settings could not be saved.";
                    return false;
                }
                GeneralConfig.Load();
                return true;
            }

            case "application.themeMode":
            {
                var themeMode = value.Trim().ToLowerInvariant();
                if (themeMode is not "auto" and not "light" and not "dark")
                {
                    error = "themeMode must be auto, light, or dark.";
                    return false;
                }
                var autoTheme = themeMode == "auto";
                if (!GeneralConfig.TryUpdate(settings => settings.AutoTheme = autoTheme))
                {
                    GeneralConfig.Load();
                    error = "General settings could not be saved.";
                    return false;
                }
                GeneralConfig.Load();
                return true;
            }

            case "general.autoUpdate":
            case "general.showExitDialog":
            case "general.autoTheme":
                if (!bool.TryParse(value, out boolValue))
                {
                    error = "value must be true or false.";
                    return false;
                }
                if (
                    !GeneralConfig.TryUpdate(settings =>
                    {
                        if (settingName == "general.autoUpdate")
                            settings.AutoUpdate = boolValue;
                        else if (settingName == "general.showExitDialog")
                            settings.ShowExitDialog = boolValue;
                        else
                            settings.AutoTheme = boolValue;
                    })
                )
                {
                    GeneralConfig.Load();
                    error = "General settings could not be saved.";
                    return false;
                }
                GeneralConfig.Load();
                return true;

            case "application.showSidebar":
            case "application.showPythonPlugins":
            case "application.overlayEnabled":
            {
                if (!bool.TryParse(value, out boolValue))
                {
                    error = "value must be true or false.";
                    return false;
                }
                var global = GlobalConfig.Profile;
                if (settingName == "application.showSidebar")
                {
                    var old = global.ShowSidebar;
                    global.ShowSidebar = boolValue;
                    rollback = () => global.ShowSidebar = old;
                }
                else if (settingName == "application.showPythonPlugins")
                {
                    var old = global.ShowPythonPlugins;
                    global.ShowPythonPlugins = boolValue;
                    rollback = () => global.ShowPythonPlugins = old;
                }
                else
                {
                    global.Overlay ??= new RSBot.Core.GlobalConfigProfile.OverlayConfig();
                    var old = global.Overlay.OverlayEnabled;
                    global.Overlay.OverlayEnabled = boolValue;
                    rollback = () => global.Overlay.OverlayEnabled = old;
                }
                break;
            }

            case "bot.clientType":
            {
                if (Game.Player != null)
                {
                    error = "Client type cannot be changed while a character is loaded.";
                    return false;
                }
                if (
                    !Enum.TryParse<GameClientType>(value, ignoreCase: true, out var clientType)
                    || !Enum.IsDefined(clientType)
                )
                {
                    error = "clientType must be a supported GameClientType name.";
                    return false;
                }
                var previousClientType = bot.ClientType;
                var previousGameClientType = Game.ClientType;
                bot.ClientType = clientType;
                Game.ClientType = clientType;
                rollback = () =>
                {
                    bot.ClientType = previousClientType;
                    Game.ClientType = previousGameClientType;
                };
                break;
            }

            case "bot.enableLog":
            case "bot.enableAutomatedLogin":
            case "bot.startBot":
            case "bot.useReturnScroll":
            case "bot.stayConnected":
            case "bot.trayWhenMinimize":
            case "bot.enableLoginDelay":
            case "bot.enableWaitAfterDisconnect":
            case "bot.hideOnStartClient":
            case "bot.characterAutoSelect":
            case "bot.characterAutoSelectFirst":
            case "bot.characterAutoSelectHigher":
            case "bot.autoHidePendingWindow":
            case "bot.enableQueueLogs":
            case "bot.enableQueueNotification":
                if (!bool.TryParse(value, out boolValue))
                {
                    error = "value must be true or false.";
                    return false;
                }
                if (
                    settingName == "bot.startBot"
                    && boolValue
                    && BridgeDeferredExecutionPolicy.IsDeferredBotbase(Kernel.Bot?.Botbase?.Name)
                )
                {
                    error = "Autostart is unavailable for this deferred botbase through the bridge.";
                    return false;
                }
                switch (settingName)
                {
                    case "bot.enableLog":
                    {
                        var old = bot.EnableLog;
                        bot.EnableLog = boolValue;
                        rollback = () => bot.EnableLog = old;
                        break;
                    }
                    case "bot.enableAutomatedLogin":
                    {
                        var old = bot.EnableAutomatedLogin;
                        bot.EnableAutomatedLogin = boolValue;
                        rollback = () => bot.EnableAutomatedLogin = old;
                        break;
                    }
                    case "bot.startBot":
                    {
                        var old = bot.StartBot;
                        bot.StartBot = boolValue;
                        rollback = () => bot.StartBot = old;
                        break;
                    }
                    case "bot.useReturnScroll":
                    {
                        var old = bot.UseReturnScroll;
                        bot.UseReturnScroll = boolValue;
                        rollback = () => bot.UseReturnScroll = old;
                        break;
                    }
                    case "bot.stayConnected":
                    {
                        var old = bot.StayConnected;
                        bot.StayConnected = boolValue;
                        rollback = () => bot.StayConnected = old;
                        break;
                    }
                    case "bot.trayWhenMinimize":
                    {
                        var old = bot.TrayWhenMinimize;
                        bot.TrayWhenMinimize = boolValue;
                        rollback = () => bot.TrayWhenMinimize = old;
                        break;
                    }
                    case "bot.enableLoginDelay":
                    {
                        var old = bot.EnableLoginDelay;
                        bot.EnableLoginDelay = boolValue;
                        rollback = () => bot.EnableLoginDelay = old;
                        break;
                    }
                    case "bot.enableWaitAfterDisconnect":
                    {
                        var old = bot.EnableWaitAfterDC;
                        bot.EnableWaitAfterDC = boolValue;
                        rollback = () => bot.EnableWaitAfterDC = old;
                        break;
                    }
                    case "bot.hideOnStartClient":
                    {
                        var old = bot.HideOnStartClient;
                        bot.HideOnStartClient = boolValue;
                        rollback = () => bot.HideOnStartClient = old;
                        break;
                    }
                    case "bot.characterAutoSelect":
                    {
                        var old = bot.CharacterAutoSelect;
                        bot.CharacterAutoSelect = boolValue;
                        rollback = () => bot.CharacterAutoSelect = old;
                        break;
                    }
                    case "bot.characterAutoSelectFirst":
                    {
                        var old = bot.CharacterAutoSelectFirst;
                        bot.CharacterAutoSelectFirst = boolValue;
                        rollback = () => bot.CharacterAutoSelectFirst = old;
                        break;
                    }
                    case "bot.characterAutoSelectHigher":
                    {
                        var old = bot.CharacterAutoSelectHigher;
                        bot.CharacterAutoSelectHigher = boolValue;
                        rollback = () => bot.CharacterAutoSelectHigher = old;
                        break;
                    }
                    case "bot.autoHidePendingWindow":
                    {
                        var old = bot.AutoHidePendingWindow;
                        bot.AutoHidePendingWindow = boolValue;
                        rollback = () => bot.AutoHidePendingWindow = old;
                        break;
                    }
                    case "bot.enableQueueLogs":
                    {
                        var old = bot.PendingEnableQueueLogs;
                        bot.PendingEnableQueueLogs = boolValue;
                        rollback = () => bot.PendingEnableQueueLogs = old;
                        break;
                    }
                    case "bot.enableQueueNotification":
                    {
                        var old = bot.EnableQueueNotification;
                        bot.EnableQueueNotification = boolValue;
                        rollback = () => bot.EnableQueueNotification = old;
                        break;
                    }
                }
                break;

            case "bot.loginDelay":
            case "bot.waitAfterDisconnect":
                if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimalValue))
                {
                    error = "value must be a number using invariant-culture decimal notation.";
                    return false;
                }
                if (settingName == "bot.loginDelay")
                {
                    if (decimalValue is < 1 or > 60)
                    {
                        error = "loginDelay must be between 1 and 60 seconds, matching the old window control.";
                        return false;
                    }
                    var old = bot.LoginDelay;
                    bot.LoginDelay = decimalValue;
                    rollback = () => bot.LoginDelay = old;
                }
                else
                {
                    if (decimalValue is < 1 or > 10)
                    {
                        error =
                            "waitAfterDisconnect must be between 1 and 10 minutes, matching the old window control.";
                        return false;
                    }
                    var old = bot.WaitAfterDC;
                    bot.WaitAfterDC = decimalValue;
                    rollback = () => bot.WaitAfterDC = old;
                }
                break;

            case "bot.queueLeft":
                if (
                    !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimalValue)
                    || decimalValue is < 0 or > 9999
                )
                {
                    error = "queueLeft must be between 0 and 9999, matching the old window control.";
                    return false;
                }
                var previousQueueLeft = bot.QueueLeft;
                bot.QueueLeft = decimalValue;
                rollback = () => bot.QueueLeft = previousQueueLeft;
                break;

            case "bot.bindIp":
                if (!IPAddress.TryParse(value, out var address))
                {
                    error = "bindIp must be a valid IP address.";
                    return false;
                }
                var previousBindIp = bot.BindIp;
                bot.BindIp = address.ToString();
                rollback = () => bot.BindIp = previousBindIp;
                break;

            default:
                error = "Setting is not on the bridge allowlist.";
                return false;
        }

        try
        {
            if (!GlobalConfig.TrySave())
            {
                rollback?.Invoke();
                error = "Global settings could not be saved.";
                return false;
            }
            return true;
        }
        catch
        {
            rollback?.Invoke();
            throw;
        }
    }

    private async Task<BridgeCommandResult> PrepareGlobalChatAsync(string message, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 500 || message.Any(char.IsControl))
            return new BridgeCommandResult(false, error: "Global chat message is invalid.");

        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    var item = GetGlobalChatItem();
                    if (item == null)
                        return new BridgeCommandResult(false, error: "A usable global-chat item is required.");
                    var target = MakeGlobalChatTarget(item.Slot, message);
                    return _destructiveConfirmations.Prepare(
                        "globalChat",
                        target,
                        1,
                        () => GetGlobalChatFingerprint(item.Slot, message)
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private async Task<BridgeCommandResult> SendGlobalChatAsync(
        string message,
        string confirmationId,
        CancellationToken token
    )
    {
        if (
            string.IsNullOrWhiteSpace(message)
            || message.Length > 500
            || message.Any(char.IsControl)
            || string.IsNullOrWhiteSpace(confirmationId)
            || confirmationId.Length != 32
            || confirmationId.Any(character => !Uri.IsHexDigit(character))
        )
            return new BridgeCommandResult(false, error: "Global chat message or confirmation is invalid.");

        return await InvokeConfigurationOnUiAsync(
                () =>
                {
                    var item = GetGlobalChatItem();
                    if (item == null)
                        return new BridgeCommandResult(false, error: "A usable global-chat item is required.");
                    var target = MakeGlobalChatTarget(item.Slot, message);
                    string latestFingerprint = null;
                    string ReadFingerprint() => latestFingerprint = GetGlobalChatFingerprint(item.Slot, message);
                    return _destructiveConfirmations.Execute(
                        confirmationId,
                        "globalChat",
                        target,
                        1,
                        ReadFingerprint,
                        () =>
                        {
                            var immediateFingerprint = GetGlobalChatFingerprint(item.Slot, message);
                            if (!string.Equals(latestFingerprint, immediateFingerprint, StringComparison.Ordinal))
                                throw new InvalidOperationException("Global-chat item changed before dispatch.");
                            var currentItem = GetGlobalChatItem(item.Slot);
                            if (currentItem == null)
                                throw new InvalidOperationException("Global-chat item is no longer available.");
                            var packet = new Packet(0x704C);
                            packet.WriteByte(currentItem.Slot);
                            if (Game.ClientType > GameClientType.Vietnam)
                            {
                                packet.WriteInt(currentItem.Record.Tid);
                                packet.WriteByte(0);
                            }
                            else
                                packet.WriteUShort((ushort)currentItem.Record.Tid);
                            packet.WriteConditonalString(message);
                            PacketManager.SendPacket(packet, PacketDestination.Server);
                        }
                    );
                },
                token
            )
            .ConfigureAwait(false);
    }

    private static RSBot.Core.Objects.InventoryItem GetGlobalChatItem(byte? requiredSlot = null)
    {
        var player = Game.Player;
        if (
            !Game.Ready
            || player == null
            || Kernel.Proxy?.IsConnectedToAgentserver != true
            || Kernel.Bot?.Running != false
            || player.State?.LifeState != RSBot.Core.Objects.LifeState.Alive
            || player.Exchanging
            || player.Untouchable
            || player.Inventory == null
        )
            return null;

        var item = player.Inventory.GetItem(new RSBot.Core.Objects.TypeIdFilter(3, 3, 3, 5));
        return
            item?.Record != null
            && item.Amount > 0
            && item.Record.Tid > 0
            && (Game.ClientType > GameClientType.Vietnam || item.Record.Tid <= ushort.MaxValue)
            && (!requiredSlot.HasValue || item.Slot == requiredSlot.Value)
            ? item
            : null;
    }

    private static string MakeGlobalChatTarget(byte slot, string message)
    {
        var messageHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message)));
        return $"{slot.ToString(CultureInfo.InvariantCulture)}:{messageHash}";
    }

    private static string GetGlobalChatFingerprint(byte slot, string message)
    {
        var item = GetGlobalChatItem(slot);
        if (item == null)
            return null;

        var itemFingerprint = GetItemUseFingerprint(slot);
        if (itemFingerprint == null)
            return null;

        var data = new StringBuilder(itemFingerprint.Length + message.Length + 80);
        AppendFingerprintPart(data, itemFingerprint);
        AppendFingerprintPart(data, MakeGlobalChatTarget(slot, message));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToString())));
    }

    public async Task<BridgeCommandResult> ExecuteChatCommandAsync(
        string command,
        string chatType,
        string recipient,
        string message,
        string confirmationId,
        CancellationToken token
    )
    {
        if (_uiContext == null)
            return new BridgeCommandResult(false, error: "Windows UI synchronization context is unavailable.");

        if (!Game.Ready || Game.Player == null || Kernel.Proxy == null || !Kernel.Proxy.IsConnectedToAgentserver)
            return new BridgeCommandResult(false, error: "A connected character is required to send chat.");

        if (command == "prepareGlobalChat")
            return await PrepareGlobalChatAsync(message, token).ConfigureAwait(false);

        if (command == "sendGlobalChat")
            return await SendGlobalChatAsync(message, confirmationId, token).ConfigureAwait(false);

        if (chatType == "Global")
            return new BridgeCommandResult(false, error: "Global chat requires the item-confirmation flow.");

        if (
            chatType
            is not "All"
                and not "Private"
                and not "Party"
                and not "Guild"
                and not "Stall"
                and not "Union"
                and not "Academy"
        )
            return new BridgeCommandResult(false, error: "Chat type is not allowed.");

        var dispatch = await InvokeOnUiAsync(
                () =>
                {
                    ChatManager.Send(
                        (RSBot.Core.Objects.ChatType)Enum.Parse(typeof(RSBot.Core.Objects.ChatType), chatType),
                        message,
                        recipient
                    );
                    return new UiActionResult(translationFound: true);
                },
                token
            )
            .ConfigureAwait(false);

        return dispatch.Succeeded
            ? new BridgeCommandResult(true, data: new { accepted = true, chatType })
            : new BridgeCommandResult(false, error: "Chat could not be sent.");
    }

    public async Task<BridgeCommandResult> ExecuteLifecycleCommandAsync(string command, CancellationToken token)
    {
        // Keep this validation order aligned with Main.ToggleBotRunning(bool), Application/OasisBot/Views/Main.cs.
        if (Kernel.Proxy == null || !Kernel.Proxy.IsConnectedToAgentserver)
            return new BridgeCommandResult(false, error: "Agent server is not connected.");

        if (Kernel.Bot == null)
            return new BridgeCommandResult(false, error: "Bot is not initialized.");

        if (Game.Player == null)
            return new BridgeCommandResult(false, error: "No character is loaded.");

        var bot = Kernel.Bot;
        if (command is "pauseBot" or "resumeBot")
        {
            if (!bot.Running)
                return new BridgeCommandResult(false, error: "Bot is not running.");

            var pause = command == "pauseBot";
            if (bot.Paused == pause)
                return new BridgeCommandResult(
                    true,
                    data: new { message = pause ? "Bot is already paused." : "Bot is already resumed." }
                );

            try
            {
                if (pause)
                    bot.Pause();
                else
                    bot.Resume();
            }
            catch (Exception ex)
            {
                return new BridgeCommandResult(false, error: $"Could not {command}: {ex.Message}");
            }

            if (bot.Paused != pause)
                return new BridgeCommandResult(false, error: $"Bot did not {command}.");

            return new BridgeCommandResult(true, data: new { message = pause ? "Bot paused." : "Bot resumed." });
        }

        if (string.Equals(command, "startBot", StringComparison.Ordinal))
        {
            if (BridgeDeferredExecutionPolicy.IsDeferredBotbase(bot.Botbase?.Name))
                return new BridgeCommandResult(
                    false,
                    error: "Starting this deferred botbase through the bridge is unavailable."
                );

            if (bot.Running)
                return new BridgeCommandResult(true, data: new { message = "Bot is already running." });

            try
            {
                bot.Start();
            }
            catch (Exception ex)
            {
                return new BridgeCommandResult(false, error: $"Could not start bot: {ex.Message}");
            }

            if (!bot.Running)
                return new BridgeCommandResult(false, error: "Bot did not start. Check that a botbase is selected.");

            var uiResult = await InvokeOnUiAsync(() => PublishLocalizedStatus("Running", "Running"), token)
                .ConfigureAwait(false);
            var warning = HandleSideEffectFallback(
                uiResult,
                fallback: () => Log.Status("Running"),
                description: "Running status"
            );
            return new BridgeCommandResult(true, warning: warning);
        }

        if (!bot.Running)
            return new BridgeCommandResult(true, data: new { message = "Bot is already stopped." });

        var displayName = bot.BotbaseView?.DisplayName ?? string.Empty;
        var notificationResult = await InvokeOnUiAsync(() => PublishLocalizedStopNotification(displayName), token)
            .ConfigureAwait(false);
        var notificationWarning = HandleSideEffectFallback(
            notificationResult,
            fallback: () => Log.Notify(FormatStopNotification("Stopping bot [{0}]", displayName)),
            description: "Stopping notification"
        );

        try
        {
            bot.Stop();
        }
        catch (Exception ex)
        {
            return new BridgeCommandResult(
                false,
                error: $"Could not stop bot: {ex.Message}",
                warning: notificationWarning
            );
        }

        if (bot.Running)
            return new BridgeCommandResult(
                false,
                error: "Bot.Stop returned but the bot is still running.",
                warning: notificationWarning
            );

        var statusResult = await InvokeOnUiAsync(() => PublishLocalizedStatus("Ready", "Ready"), token)
            .ConfigureAwait(false);
        var statusWarning = HandleSideEffectFallback(
            statusResult,
            fallback: () => Log.Status("Ready"),
            description: "Ready status"
        );

        return new BridgeCommandResult(true, warning: JoinWarnings(notificationWarning, statusWarning));
    }

    private UiActionResult PublishLocalizedStatus(string key, string fallback)
    {
        var translated = LanguageManager.GetLangBySpecificKey("OasisBot", key);
        var found = !string.IsNullOrWhiteSpace(translated);
        Log.Status(found ? translated : fallback);
        return new UiActionResult(translationFound: found);
    }

    private UiActionResult PublishLocalizedStopNotification(string displayName)
    {
        var translated = LanguageManager.GetLangBySpecificKey("OasisBot", "StopingBot");
        var found = !string.IsNullOrWhiteSpace(translated);
        var template = found ? translated : "Stopping bot [{0}]";
        string message;
        try
        {
            // This mirrors LanguageManager.GetLang(key, args): the translation is string.Format-ed with the botbase display name.
            message = string.Format(template, displayName ?? string.Empty);
        }
        catch (FormatException)
        {
            found = false;
            message = template;
        }

        Log.Notify(message);
        return new UiActionResult(translationFound: found);
    }

    private async Task<UiDispatchResult> InvokeOnUiAsync(Func<UiActionResult> action, CancellationToken token)
    {
        if (_uiContext == null)
            return UiDispatchResult.Unavailable("Windows UI synchronization context is unavailable.");

        var completion = new TaskCompletionSource<UiActionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var state = 0; // 0 queued, 1 running, 2 timed out/cancelled before start, 3 finished
        try
        {
            _uiContext.Post(
                _ =>
                {
                    if (Interlocked.CompareExchange(ref state, 1, 0) != 0)
                        return;

                    try
                    {
                        completion.TrySetResult(action());
                    }
                    catch (Exception ex)
                    {
                        completion.TrySetException(ex);
                    }
                    finally
                    {
                        Volatile.Write(ref state, 3);
                    }
                },
                null
            );
        }
        catch (Exception ex)
        {
            return UiDispatchResult.Unavailable($"Could not post to the Windows UI thread: {ex.Message}");
        }

        try
        {
            var result = await completion.Task.WaitAsync(UiCallbackTimeout, token).ConfigureAwait(false);
            return UiDispatchResult.Completed(result);
        }
        catch (TimeoutException)
        {
            var previous = Interlocked.CompareExchange(ref state, 2, 0);
            return previous == 0
                ? UiDispatchResult.Unavailable("Windows UI callback timed out before it started.")
                : UiDispatchResult.Incomplete("Windows UI callback did not finish before the timeout.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            var previous = Interlocked.CompareExchange(ref state, 2, 0);
            return previous == 0
                ? UiDispatchResult.Unavailable("Bridge shutdown cancelled the Windows UI callback.")
                : UiDispatchResult.Incomplete("Bridge shutdown interrupted the Windows UI callback.");
        }
        catch (Exception ex)
        {
            return UiDispatchResult.Incomplete($"Windows UI callback failed: {ex.GetBaseException().Message}");
        }
    }

    private static string HandleSideEffectFallback(UiDispatchResult result, Action fallback, string description)
    {
        var warnings = new System.Collections.Generic.List<string>();
        if (result.CanFallback)
        {
            try
            {
                fallback();
                warnings.Add($"{description} used an English fallback because {result.Error}");
            }
            catch (Exception ex)
            {
                warnings.Add($"{description} could not be published: {ex.Message}");
            }
        }
        else if (!result.Succeeded)
        {
            warnings.Add($"{description} may be delayed or incomplete: {result.Error}");
        }
        else if (!result.TranslationFound)
        {
            warnings.Add($"{description} used an English fallback because the OasisBot translation is missing.");
        }

        if (warnings.Count == 0)
            return null;

        var warning = string.Join(" ", warnings);
        Log.Warn($"[RSBot.Bridge] {warning}");
        return warning;
    }

    private static string JoinWarnings(params string[] warnings)
    {
        return string.Join(" ", warnings.Where(warning => !string.IsNullOrWhiteSpace(warning)));
    }

    private static string FormatStopNotification(string template, string displayName)
    {
        try
        {
            return string.Format(template, displayName ?? string.Empty);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public object CaptureStatus()
    {
        var player = Game.Player;
        var bot = Kernel.Bot;
        return new
        {
            processId = Environment.ProcessId,
            characterLoaded = player != null && !string.IsNullOrWhiteSpace(player.Name),
            characterName = player?.Name ?? string.Empty,
            botRunning = bot?.Running == true,
            botPaused = bot?.Paused == true,
            botbaseName = bot?.Botbase?.Name ?? string.Empty,
        };
    }

    public object CaptureCharacterStats()
    {
        var player = Game.Player;
        return new
        {
            characterLoaded = player != null && !string.IsNullOrWhiteSpace(player.Name),
            characterName = player?.Name ?? string.Empty,
            health = player?.Health,
            maxHealth = player?.MaximumHealth,
            mana = player?.Mana,
            maxMana = player?.MaximumMana,
        };
    }

    public object CaptureInventory()
    {
        var player = Game.Player;
        var inventory = player?.Inventory;
        object[] items =
            inventory == null
                ? Array.Empty<object>()
                : inventory
                    .OrderBy(item => item.Slot)
                    .Select(item =>
                        (object)
                            new
                            {
                                slot = item.Slot,
                                itemId = item.ItemId,
                                amount = item.Amount,
                                plus = item.OptLevel,
                                durability = item.Durability,
                            }
                    )
                    .ToArray();

        return new
        {
            characterLoaded = player != null,
            statusKnown = inventory != null,
            characterName = player?.Name ?? string.Empty,
            gold = player?.Gold,
            usedSlots = inventory?.Count,
            capacity = inventory?.Capacity,
            freeSlots = inventory?.FreeSlots,
            items,
        };
    }

    public object SearchItems(string query, string category, int degreeFrom, int degreeTo, string gender, bool rareOnly)
    {
        var referenceManager = Game.ReferenceManager;
        if (referenceManager?.ItemData == null)
            return new
            {
                statusKnown = false,
                query,
                category,
                items = Array.Empty<object>(),
                hasMore = false,
            };

        bool MatchesCategory(RSBot.Core.Client.ReferenceObjects.RefObjItem item) =>
            category switch
            {
                "all" => true,
                "equipment" => item.IsEquip,
                "weapon" => item.IsEquip && item.TypeID3 == 6,
                "armor" => item.IsEquip && item.TypeID3 is 9 or 10 or 11,
                "accessory" => item.IsEquip && item.TypeID3 is 5 or 12,
                "shield" => item.IsEquip && item.TypeID3 == 4,
                "stackable" => item.IsStackable,
                "quest" => item.IsQuest,
                "alchemy" => item.TypeID1 == 3 && item.TypeID2 == 3 && item.TypeID3 is 10 or 11,
                "ammo" => item.IsAmmunition,
                "trading" => item.IsTrading,
                _ => false,
            };
        var requiredGender = gender switch
        {
            "female" => (byte)RSBot.Core.Client.ReferenceObjects.ObjectGender.Female,
            "male" => (byte)RSBot.Core.Client.ReferenceObjects.ObjectGender.Male,
            "neutral" => (byte)RSBot.Core.Client.ReferenceObjects.ObjectGender.Neutral,
            _ => (byte)0,
        };

        var matches = referenceManager
            .ItemData.Values.Where(item =>
                item != null
                && MatchesCategory(item)
                && (
                    item.CodeName.Contains(query, StringComparison.InvariantCultureIgnoreCase)
                    || (item.GetRealName() ?? string.Empty).Contains(query, StringComparison.InvariantCultureIgnoreCase)
                )
                && (degreeFrom == 0 || item.Degree >= degreeFrom)
                && (degreeTo == 0 || item.Degree <= degreeTo)
                && (gender == "any" || item.ReqGender == requiredGender)
                && (!rareOnly || (byte)item.Rarity >= 2)
            )
            .OrderBy(item => item.CodeName, StringComparer.Ordinal)
            .Take(51)
            .ToArray();

        return new
        {
            statusKnown = true,
            query,
            category,
            degreeFrom,
            degreeTo,
            gender,
            rareOnly,
            hasMore = matches.Length > 50,
            items = matches
                .Take(50)
                .Select(item => new
                {
                    codeName = item.CodeName,
                    name = item.GetRealName(),
                    degree = item.Degree,
                    requiredLevel = item.ReqLevel1,
                    gender = item.ReqGender,
                    rarity = item.Rarity.ToString(),
                    isEquipment = item.IsEquip,
                    maxStack = item.MaxStack,
                })
                .ToArray(),
        };
    }

    public object CapturePickupSettings()
    {
        var player = Game.Player;
        var pickup = PlayerConfig.Profile.Pickup;
        var filters = PickupManager
            .PickupFilter.Where(filter => !string.IsNullOrWhiteSpace(filter.CodeName))
            .OrderBy(filter => filter.CodeName, StringComparer.Ordinal)
            .Select(filter => new { codeName = filter.CodeName, pickOnlyCharacter = filter.PickOnlyChar })
            .Take(512)
            .ToArray();

        return new
        {
            statusKnown = player != null,
            characterName = player?.Name ?? string.Empty,
            pickup = new
            {
                pickup.PickupGold,
                pickup.PickupRareItems,
                pickup.PickupBlueItems,
                pickup.PickupQuestItems,
                pickup.PickupAnyEquips,
                pickup.PickupEverything,
                pickup.PickupWhileBotting,
                pickup.PickupWhileAttacking,
                pickup.PickupInBerzerk,
                pickup.JustPickMyItems,
                pickup.UseAbilityPet,
            },
            filters,
        };
    }

    private static string ResolvePurchaseItemCodeName(string packageCodeName)
    {
        var referenceManager = Game.ReferenceManager;
        var packageItem = referenceManager?.GetRefPackageItem(packageCodeName);
        return packageItem != null && referenceManager.GetRefItem(packageItem.RefItemCodeName) != null
            ? packageItem.RefItemCodeName
            : null;
    }

    internal static object CapturePurchaseList(
        IEnumerable<string> configuredRows,
        Func<string, string> resolveItemCodeName
    )
    {
        var entries = (configuredRows ?? Enumerable.Empty<string>()).Take(129).ToArray();
        var rows = entries
            .Take(128)
            .Select(entry =>
            {
                var delimiter = entry?.IndexOf('|') ?? -1;
                var packageCodeName = delimiter > 0 ? entry[..delimiter] : string.Empty;
                var itemCodeName = delimiter > 0 ? resolveItemCodeName(packageCodeName) : null;
                var amount = 0;
                var valid =
                    !string.IsNullOrWhiteSpace(itemCodeName)
                    && int.TryParse(
                        entry[(delimiter + 1)..],
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out amount
                    )
                    && amount > 0;
                return new
                {
                    packageCodeName = valid ? packageCodeName : string.Empty,
                    itemCodeName = valid ? itemCodeName : string.Empty,
                    amount = valid ? amount : 0,
                    valid,
                };
            })
            .ToArray();

        return new { rows, hasMore = entries.Length > 128 };
    }

    public object CaptureShoppingSettings()
    {
        var player = Game.Player;
        var shopping = PlayerConfig.Profile.Shopping;
        var sellFilters = (shopping.SellList ?? new List<string>())
            .Where(codeName => !string.IsNullOrWhiteSpace(codeName))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(codeName => codeName, StringComparer.Ordinal)
            .Take(512)
            .ToArray();
        var storeFilters = (shopping.StoreList ?? new List<string>())
            .Where(codeName => !string.IsNullOrWhiteSpace(codeName))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(codeName => codeName, StringComparer.Ordinal)
            .Take(512)
            .ToArray();

        return new
        {
            statusKnown = player != null,
            characterName = player?.Name ?? string.Empty,
            enabled = shopping.Enabled,
            repairGear = shopping.RepairGear,
            sellPetItems = shopping.SellPetItems,
            storePetItems = shopping.StorePetItems,
            sellFilters,
            storeFilters,
            configuredPurchaseRows = ShoppingManager.ShoppingList?.Count ?? 0,
            purchaseLists = new
            {
                potion = CapturePurchaseList(shopping.PotionGroup, ResolvePurchaseItemCodeName),
                stable = CapturePurchaseList(shopping.StableGroup, ResolvePurchaseItemCodeName),
                protector = CapturePurchaseList(shopping.ProtectorGroup, ResolvePurchaseItemCodeName),
                weapon = CapturePurchaseList(shopping.WeaponGroup, ResolvePurchaseItemCodeName),
                accessory = CapturePurchaseList(shopping.AccessoryGroup, ResolvePurchaseItemCodeName),
            },
            selectedShopGroups = new
            {
                accessory = Math.Min(shopping.AccessoryGroup?.Count ?? 0, 128),
                potion = Math.Min(shopping.PotionGroup?.Count ?? 0, 128),
                protector = Math.Min(shopping.ProtectorGroup?.Count ?? 0, 128),
                stable = Math.Min(shopping.StableGroup?.Count ?? 0, 128),
                weapon = Math.Min(shopping.WeaponGroup?.Count ?? 0, 128),
            },
        };
    }

    public object CapturePartyStatus()
    {
        var party = Game.Party;
        object[] members =
            party?.Members == null
                ? Array.Empty<object>()
                : party
                    .Members.Select(member =>
                        (object)
                            new
                            {
                                name = member.Name,
                                level = member.Level,
                                guild = member.Guild,
                                healthMana = member.HealthMana,
                                memberId = member.MemberId,
                            }
                    )
                    .ToArray();

        return new
        {
            inParty = party?.IsInParty == true,
            leaderName = party?.Leader?.Name ?? string.Empty,
            isLeader = party?.Leader?.Name == Game.Player?.Name && Game.Player != null,
            memberCount = members.Length,
            members,
            settings = Game.Player == null
                ? null
                : new
                {
                    expAutoShare = PlayerConfig.Profile.Party.ExpAutoShare,
                    itemAutoShare = PlayerConfig.Profile.Party.ItemAutoShare,
                    allowInvitations = PlayerConfig.Profile.Party.AllowInvitations,
                },
        };
    }

    public object CaptureQuestStatus()
    {
        var questLog = Game.Player?.QuestLog;
        object[] activeQuests =
            questLog?.ActiveQuests == null
                ? Array.Empty<object>()
                : questLog
                    .ActiveQuests.OrderBy(entry => entry.Key)
                    .Select(entry =>
                        (object)
                            new
                            {
                                questId = entry.Key,
                                type = entry.Value.Type.ToString(),
                                status = entry.Value.Status.ToString(),
                                achievementAmount = entry.Value.AchievementAmount,
                                requiredShareParty = entry.Value.RequiredShareParty,
                                remainingTime = entry.Value.RemainingTime,
                                objectives = (
                                    entry.Value.Objectives ?? Array.Empty<RSBot.Core.Objects.Quests.QuestObjective>()
                                )
                                    .Select(objective => new
                                    {
                                        id = objective.Id,
                                        inProgress = objective.InProgress,
                                        nameId = objective.NameStrId,
                                        tasks = objective.Tasks ?? Array.Empty<uint>(),
                                    })
                                    .ToArray(),
                            }
                    )
                    .ToArray();

        return new
        {
            characterLoaded = Game.Player != null,
            statusKnown = questLog != null,
            activeQuests,
            completedQuestIds = questLog?.CompletedQuests ?? Array.Empty<uint>(),
            trackedQuestIds = PlayerConfig.Profile.Quests.TrackedQuests.ToArray(),
        };
    }

    public object CaptureMapStatus()
    {
        var player = Game.Player;
        var position = player?.Position;
        return new
        {
            characterLoaded = player != null,
            statusKnown = position.HasValue,
            characterName = player?.Name ?? string.Empty,
            regionId = position?.Region.Id,
            regionX = position?.Region.X,
            regionY = position?.Region.Y,
            x = position?.X,
            y = position?.Y,
            z = position?.ZOffset,
            worldId = position?.WorldId,
            layerId = position?.LayerId,
            collisionDetectionEnabled = Kernel.EnableCollisionDetection,
        };
    }

    public object CaptureLureSettings()
    {
        var player = Game.Player;
        var lure = PlayerConfig.Profile.Lure;
        var area = lure.Area;
        return new
        {
            statusKnown = player != null,
            characterName = player?.Name ?? string.Empty,
            area = new
            {
                region = area?.Region,
                x = area?.X,
                y = area?.Y,
                z = area?.Z,
                radius = area?.Radius,
                active = area?.IsActive,
            },
            useScript = lure.UseScript,
            hasSelectedScript = !string.IsNullOrWhiteSpace(lure.SelectedScriptPath),
            walkRandomly = lure.WalkRandomly,
            stayAtCenter = lure.StayAtCenter,
            stayAtCenterForN = lure.StayAtCenterForN,
            stayAtCenterForSeconds = lure.StayAtCenterForSeconds,
            useSpeedDrug = lure.UseSpeedDrug,
            useHowlingShout = lure.UseHowlingShout,
            useNormalAttack = lure.UseNormalAttack,
            noHowlingAtCenter = lure.NoHowlingAtCenter,
            useAttackingSkills = lure.UseAttackingSkills,
            stopIfNumPartyMemberDead = lure.StopIfNumPartyMemberDead,
            numPartyMemberDead = lure.NumPartyMemberDead,
            stopIfNumPartyMember = lure.StopIfNumPartyMember,
            numPartyMember = lure.NumPartyMember,
            stopIfNumMonsterType = lure.StopIfNumMonsterType,
            numMonsterType = lure.NumMonsterType,
            selectedMonsterType = lure.SelectedMonsterType.ToString(),
            stopIfNumPartyMembersOnSpot = lure.StopIfNumPartyMembersOnSpot,
            numPartyMembersOnSpot = lure.NumPartyMembersOnSpot,
            hasWalkbackScript = !string.IsNullOrWhiteSpace(lure.WalkbackPath),
        };
    }

    public object CaptureTradeSettings()
    {
        var player = Game.Player;
        var trade = PlayerConfig.Profile.Trade;
        return new
        {
            statusKnown = player != null,
            characterName = player?.Name ?? string.Empty,
            tracePlayer = trade.TracePlayer,
            hasTraceTarget = !string.IsNullOrWhiteSpace(trade.TracePlayerName),
            mountTransport = trade.MountTransport,
            useRouteScripts = trade.UseRouteScripts,
            selectedRouteListIndex = trade.SelectedRouteListIndex,
            routeCount = trade.RouteScriptList?.Count ?? 0,
            runTownScript = trade.RunTownScript,
            waitForHunter = trade.WaitForHunter,
            attackThiefPlayers = trade.AttackThiefPlayers,
            attackThiefNpcs = trade.AttackThiefNpcs,
            castBuffs = trade.CastBuffs,
            counterAttack = trade.CounterAttack,
            protectTransport = trade.ProtectTransport,
            buyGoods = trade.BuyGoods,
            sellGoods = trade.SellGoods,
            buyGoodsQuantity = trade.BuyGoodsQuantity,
            maxTransportDistance = trade.MaxTransportDistance,
        };
    }

    public object CaptureAlchemySettings()
    {
        if (Kernel.BotbaseManager?.Bots == null)
            return new { statusKnown = false, configurationAvailable = false };

        if (
            !Kernel.BotbaseManager.Bots.TryGetValue("RSBot.Alchemy", out var alchemyBotbase)
            || alchemyBotbase is not RSBot.Core.Plugins.IBridgeReadOnlySettingsProvider provider
        )
            return new { statusKnown = false, configurationAvailable = false };

        return provider.CaptureBridgeReadOnlySettings();
    }

    public object CaptureStatistics()
    {
        var player = Game.Player;
        var statistics = PlayerConfig.Profile.Statistics;
        return new
        {
            statusKnown = player != null,
            characterName = player?.Name ?? string.Empty,
            level = player?.Level,
            maxLevel = player?.MaxLevel,
            experience = player?.Experience,
            skillExperience = player?.SkillExperience,
            skillPoints = player?.SkillPoints,
            unspentStatPoints = player?.StatPoints,
            gold = player?.Gold,
            sessionStatistics = StatisticsRateSnapshot.Capture(Game.Ready ? player?.Name : null),
            statistics = new
            {
                expPerHour = statistics.EXPPerHour,
                goldPerHour = statistics.GoldPerHour,
                killsPerHour = statistics.KillsPerHour,
                itemsPerHour = statistics.ItemsPerHour,
                skillPointsPerHour = statistics.SPPerHour,
                expGained = statistics.EXPGained,
                goldGained = statistics.GoldGained,
                kills = statistics.Kills,
                itemsPicked = statistics.ItemsPicked,
                deaths = statistics.Deaths,
                levelUps = statistics.LevelUps,
                skillPointsGained = statistics.SPGained,
                bottingTime = statistics.BottingTime,
            },
        };
    }

    private static string LimitMultiCharacterText(string value) =>
        new((value ?? string.Empty).Where(character => !char.IsControl(character)).Take(128).ToArray());

    internal static object CaptureManagedCharacterConfiguration(
        RSBot.Core.MultiChar.CharacterProfile profile,
        RSBot.Core.MultiChar.CharacterConfiguration configuration
    )
    {
        if (profile == null)
            return null;

        var settings = configuration?.Settings;
        var protection = settings?.Protection;
        var training = settings?.Training;
        var skills = settings?.Skills;
        return new
        {
            characterName = LimitMultiCharacterText(profile.CharacterName),
            serverName = LimitMultiCharacterText(profile.ServerName),
            profileName = LimitMultiCharacterText(profile.ProfileName),
            botbaseName = LimitMultiCharacterText(profile.BotbaseName),
            launchMode = profile.LaunchMode.ToString(),
            autoStart = profile.AutoStart,
            hasSavedAccountName = !string.IsNullOrWhiteSpace(profile.AccountName),
            configuration = settings == null
                ? null
                : new
                {
                    modifiedAtUtc = configuration.ModifiedUtc,
                    protection = protection == null
                        ? null
                        : new
                        {
                            useHpPotions = protection.UseHpPotions,
                            minHpPotionPercent = Math.Clamp(protection.MinHpPotionPercent, 0, 100),
                            useMpPotions = protection.UseMpPotions,
                            minMpPotionPercent = Math.Clamp(protection.MinMpPotionPercent, 0, 100),
                            useUniversalPills = protection.UseUniversalPills,
                            useAbnormalStatePotion = protection.UseAbnormalStatePotion,
                        },
                    training = training == null
                        ? null
                        : new
                        {
                            areaCount = Math.Min(training.Areas?.Count ?? 0, 128),
                            attackWeakerFirst = training.AttackWeakerFirst,
                            walkAround = training.WalkAround,
                            returnToCenter = training.ReturnToCenter,
                            castBuffs = training.CastBuffs,
                            useMount = training.UseMount,
                        },
                    skills = skills == null
                        ? null
                        : new
                        {
                            useSkillsInOrder = skills.UseSkillsInOrder,
                            useDefaultAttack = skills.UseDefaultAttack,
                            autoLearnMastery = skills.AutoLearnMastery,
                        },
                },
            restartPolicy = new
            {
                enabled = profile.RestartPolicy?.Enabled ?? false,
                maxRestarts = profile.RestartPolicy?.EffectiveMaxRestarts ?? 0,
                backoffSeconds = profile.RestartPolicy?.EffectiveBackoffSeconds ?? 0,
                resetWindowSeconds = profile.RestartPolicy?.EffectiveResetWindowSeconds ?? 0,
                restartOnUnexpectedExit = profile.RestartPolicy?.RestartOnUnexpectedExit ?? false,
                restartOnIpcTimeout = profile.RestartPolicy?.RestartOnIpcTimeout ?? false,
            },
        };
    }

    public object CaptureMultiCharacterStatus()
    {
        var manager = Kernel.BotManager;
        var instances = manager?.GetSnapshots() ?? Array.Empty<RSBot.Core.MultiChar.BotRuntimeSnapshot>();
        var configuredCharacters = instances
            .Take(128)
            .Select(instance =>
                CaptureManagedCharacterConfiguration(
                    manager?.GetProfile(instance.InstanceId),
                    manager?.GetConfiguration(instance.InstanceId)
                )
            )
            .Where(profile => profile != null)
            .ToArray();
        var summary = manager?.GetSummary();
        return new
        {
            statusKnown = manager != null,
            maxConcurrentInstances = summary?.MaxConcurrentInstances,
            totalCount = summary?.TotalCount ?? 0,
            runningCount = summary?.RunningCount ?? 0,
            activeCount = summary?.ActiveCount ?? 0,
            errorCount = summary?.ErrorCount ?? 0,
            hasMore = instances.Count > 128,
            configuredCharacters,
            instances = instances
                .Take(128)
                .Select(instance =>
                    (object)
                        new
                        {
                            characterName = LimitMultiCharacterText(instance.CharacterName),
                            serverName = LimitMultiCharacterText(instance.ServerName),
                            profileName = LimitMultiCharacterText(instance.ProfileName),
                            botbaseName = LimitMultiCharacterText(instance.BotbaseName),
                            launchMode = instance.LaunchMode.ToString(),
                            status = instance.Status.ToString(),
                            stage = instance.Stage.ToString(),
                            processRunning = instance.ProcessRunning,
                            clientConnected = instance.ClientConnected,
                            characterLoggedIn = instance.CharacterLoggedIn,
                            botRunning = instance.BotRunning,
                            botPaused = instance.BotPaused,
                            ipcConnected = instance.IpcConnected,
                            processId = instance.ProcessId,
                            level = instance.Level,
                            health = instance.Health,
                            maxHealth = instance.MaxHealth,
                            mana = instance.Mana,
                            maxMana = instance.MaxMana,
                            regionId = instance.RegionId,
                            x = instance.PosX,
                            y = instance.PosY,
                            z = instance.PosZ,
                            isDead = instance.IsDead,
                            isTeleporting = instance.IsTeleporting,
                            activityState = instance.ActivityState,
                            areaName = LimitMultiCharacterText(instance.AreaName),
                            uptimeSeconds = instance.Uptime.TotalSeconds,
                            memoryBytes = instance.MemoryBytes,
                            ipcLatencyMs = instance.IpcLatencyMs,
                            hasError = !string.IsNullOrWhiteSpace(instance.LastError),
                        }
                )
                .ToArray(),
        };
    }

    public object CaptureServerInformation()
    {
        return new
        {
            statusKnown = true,
            gameReady = Game.Ready,
            joinedServer = Game.JoinedServer ?? string.Empty,
            port = Game.Port,
            clientType = Game.ClientType.ToString(),
        };
    }

    public object CaptureCommandCenterStatus()
    {
        var commands = PlayerConfig.Profile.Commands;
        return new
        {
            enabled = PlayerConfig.Profile.EnableCommandCenter,
            emoticonCommands = new
            {
                yes = commands?.EmoticonYes ?? string.Empty,
                no = commands?.EmoticonNo ?? string.Empty,
                rush = commands?.EmoticonRush ?? string.Empty,
                greeting = commands?.EmoticonGreeting ?? string.Empty,
                smile = commands?.EmoticonSmile ?? string.Empty,
            },
        };
    }

    public object CapturePythonPluginStatus()
    {
        return new
        {
            statusKnown = true,
            configuredEnabledPluginNames = GlobalConfig.Profile.PythonPlugins?.EnabledPlugins?.ToArray()
                ?? Array.Empty<string>(),
            runtimeLoadedStateAvailable = false,
        };
    }

    public object CaptureProfileStatus()
    {
        return new
        {
            profiles = ProfileManager.Profiles,
            selectedProfile = ProfileManager.SelectedProfile,
            showProfileDialog = ProfileManager.ShowProfileDialog,
            isolated = InstanceRuntimeContext.IsIsolated,
        };
    }

    public object CaptureBotbaseStatus()
    {
        var manager = Kernel.BotbaseManager;
        var names =
            manager?.BotsViews?.Values.Select(view => view.Name).OrderBy(name => name).ToArray()
            ?? Array.Empty<string>();
        return new
        {
            statusKnown = manager?.BotsViews != null,
            selectedBotbase = Kernel.Bot?.Botbase?.Name,
            canSelect = Kernel.Bot != null && Kernel.Bot.Running == false,
            botbases = names,
        };
    }

    public object CaptureGeneralSettings()
    {
        var general = GeneralConfig.Profile;
        var global = GlobalConfig.Profile;
        return new
        {
            general = new
            {
                autoTheme = general.AutoTheme,
                autoUpdate = general.AutoUpdate,
                showExitDialog = general.ShowExitDialog,
                language = general.Language,
            },
            application = new
            {
                enableCollisionDetection = global.EnableCollisionDetection,
                trayWhenMinimize = global.TrayWhenMinimize,
                showSidebar = global.ShowSidebar,
                showPythonPlugins = global.ShowPythonPlugins,
                divisionIndex = global.DivisionIndex,
                gatewayIndex = global.GatewayIndex,
                themeColor = global.ThemeColor,
                overlayEnabled = global.Overlay?.OverlayEnabled ?? false,
            },
            bot = new
            {
                botbaseName = global.Bot?.BotbaseName,
                bindIp = global.Bot?.BindIp,
                enableLog = global.Bot?.EnableLog ?? false,
                clientType = global.Bot?.ClientType.ToString(),
                automatedLoginEnabled = global.Bot?.EnableAutomatedLogin ?? false,
                startBot = global.Bot?.StartBot ?? false,
                useReturnScroll = global.Bot?.UseReturnScroll ?? false,
                stayConnected = global.Bot?.StayConnected ?? false,
                trayWhenMinimize = global.Bot?.TrayWhenMinimize ?? false,
                hideOnStartClient = global.Bot?.HideOnStartClient ?? false,
                enableLoginDelay = global.Bot?.EnableLoginDelay ?? false,
                loginDelay = global.Bot?.LoginDelay ?? 0,
                enableWaitAfterDisconnect = global.Bot?.EnableWaitAfterDC ?? false,
                waitAfterDisconnect = global.Bot?.WaitAfterDC ?? 0,
                autoHidePendingWindow = global.Bot?.AutoHidePendingWindow ?? false,
                enableQueueLogs = global.Bot?.PendingEnableQueueLogs ?? false,
                enableQueueNotification = global.Bot?.EnableQueueNotification ?? false,
                queueLeft = global.Bot?.QueueLeft ?? 0,
            },
        };
    }

    internal static object CaptureSafeTrainingConfiguration(
        RSBot.Core.PlayerConfigProfile.TrainingConfig training,
        RSBot.Core.PlayerConfigProfile.AvoidanceConfig avoidance,
        bool statusKnown,
        string characterName
    )
    {
        var areas = training?.Areas ?? new List<RSBot.Core.PlayerConfigProfile.TrainingAreaConfig>();
        var avoidMonsters = avoidance?.AvoidMonsters ?? new List<RSBot.Core.Objects.MonsterRarity>();
        var preferMonsters = avoidance?.PreferMonsters ?? new List<RSBot.Core.Objects.MonsterRarity>();
        var berserkMonsters = avoidance?.BerserkMonsters ?? new List<RSBot.Core.Objects.MonsterRarity>();
        return new
        {
            statusKnown,
            characterName = LimitMultiCharacterText(characterName),
            training = training == null
                ? null
                : new
                {
                    areaCount = areas.Count,
                    areasHasMore = areas.Count > 128,
                    areas = areas
                        .Take(128)
                        .Where(area => area != null)
                        .Select(area => new
                        {
                            name = LimitMultiCharacterText(area.Name),
                            radius = Math.Clamp(area.Radius, 0, 10000),
                            region = area.Region,
                            x = LimitCoordinate(area.X),
                            y = LimitCoordinate(area.Y),
                            z = LimitCoordinate(area.Z),
                            isActive = area.IsActive,
                        })
                        .ToArray(),
                    index = Math.Clamp(training.Index, 0, Math.Max(areas.Count - 1, 0)),
                    training.AttackWeakerFirst,
                    training.DontFollowMobs,
                    training.IgnoreDimensionPillar,
                    training.WalkAround,
                    training.ReturnToCenter,
                    training.CastBuffs,
                    training.UseMount,
                    training.UseSpeedDrug,
                    training.UseReverseScroll,
                    walkbackScriptConfigured = !string.IsNullOrWhiteSpace(training.WalkbackFile),
                    training.BerserkWhenFull,
                    training.BerserkOnMonsterRarity,
                    training.BerserkOnMonsterAmount,
                    training.MinBerserkMonsterAmount,
                    training.BerserkAvoidance,
                    training.AssistantModeEnabled,
                    training.AssistantCombatEnabled,
                    training.FollowDistance,
                    training.CombatRadius,
                    selectedBuffCount = Math.Min(training.SelectedBuffs?.Count ?? 0, 128),
                    selectedBuffsHasMore = (training.SelectedBuffs?.Count ?? 0) > 128,
                },
            avoidance = new
            {
                avoidMonsters = avoidMonsters.Take(128).Select(rarity => rarity.ToString()).ToArray(),
                avoidMonstersHasMore = avoidMonsters.Count > 128,
                preferMonsters = preferMonsters.Take(128).Select(rarity => rarity.ToString()).ToArray(),
                preferMonstersHasMore = preferMonsters.Count > 128,
                berserkMonsters = berserkMonsters.Take(128).Select(rarity => rarity.ToString()).ToArray(),
                berserkMonstersHasMore = berserkMonsters.Count > 128,
            },
        };
    }

    private static float LimitCoordinate(float value) =>
        float.IsFinite(value) ? Math.Clamp(value, -1000000f, 1000000f) : 0f;

    public object CaptureTrainingSettings()
    {
        if (Game.Player == null)
            return new
            {
                statusKnown = false,
                characterName = (string)null,
                training = (object)null,
                avoidance = (object)null,
            };

        var profile = PlayerConfig.Profile;
        return CaptureSafeTrainingConfiguration(profile.Training, profile.Avoidance, true, Game.Player.Name);
    }

    internal static object CaptureSafeSkillConfiguration(RSBot.Core.PlayerConfigProfile.SkillConfig skills)
    {
        var rarityEntries = skills?.AttackSkillsByRarity ?? new Dictionary<int, List<uint>>();
        var buffSkills = skills?.BuffSkills ?? new List<uint>();
        return skills == null
            ? null
            : new
            {
                imbueSkillId = skills.ImbueSkillId,
                teleportSkillId = skills.TeleportSkillId,
                resurrectionSkillId = skills.ResurrectionSkillId,
                attackSkillsByRarity = Enumerable
                    .Range(0, 10)
                    .Where(rarity => rarityEntries.ContainsKey(rarity))
                    .Select(rarity =>
                    {
                        var configuredSkills = rarityEntries[rarity];
                        return new
                        {
                            rarity,
                            skillIds = (configuredSkills ?? new List<uint>()).Take(128).ToArray(),
                            hasMore = (configuredSkills?.Count ?? 0) > 128,
                        };
                    })
                    .ToArray(),
                buffSkillIds = buffSkills.Take(128).ToArray(),
                buffSkillsHasMore = buffSkills.Count > 128,
                skills.UseSkillsInOrder,
                skills.UseDefaultAttack,
                skills.CastBuffsBetweenAttacks,
                skills.CastBuffsDuringWalkBack,
                skills.CastBuffsInTowns,
                skills.UseTeleportSkill,
                skills.WarlockMode,
                skills.DoNotAttack,
                skills.AcceptResurrection,
                skills.ResurrectPartyMembers,
                skills.ResDelaySeconds,
                skills.ResRadius,
                skills.AutoLearnMastery,
                skills.LearnMasteryWhenBotStopped,
                masteryGap = Math.Clamp(skills.MasteryGap, 0, 9999),
                selectedMastery = LimitMultiCharacterText(skills.SelectedMastery),
                skills.ShowAttacks,
                skills.ShowBuffs,
                skills.HideLowerLevelSkills,
            };
    }

    public object CaptureSkillSettings()
    {
        var player = Game.Player;
        if (player == null)
            return new
            {
                statusKnown = false,
                characterName = (string)null,
                skills = (object)null,
            };

        var knownSkills = player.Skills.KnownSkills ?? new List<SkillInfo>();
        var availableAttackSkills = knownSkills
            .Where(skill =>
                skill != null
                && skill.Record != null
                && skill.Enabled
                && !skill.IsPassive
                && !skill.IsImbue
                && skill.Record.ReqCommon_Mastery1 != 1000
                && (skill.IsAttack || skill.Record.TargetGroup_Enemy_M)
            )
            .OrderBy(skill => skill.Id)
            .Take(513)
            .Select(skill => new
            {
                id = skill.Id,
                name = LimitMultiCharacterText(skill.Record.GetRealName()),
                level = skill.Record.Basic_Level,
            })
            .ToArray();

        player.TryGetAbilitySkills(out var abilitySkills);
        var knownBuffSkills = knownSkills.Where(skill =>
            skill != null
            && skill.Record != null
            && skill.Record.ReqCommon_Mastery1 != 1000
            && !skill.IsPassive
            && !skill.IsImbue
            && !skill.IsAttack
            && !skill.Record.TargetGroup_Enemy_M
        );
        var abilityBuffSkills = abilitySkills.Where(skill =>
            skill != null
            && skill.Record != null
            && !skill.IsPassive
            && !skill.IsImbue
            && !skill.IsAttack
            && !skill.Record.TargetGroup_Enemy_M
        );
        var availableBuffSkills = knownBuffSkills
            .Concat(abilityBuffSkills)
            .GroupBy(skill => skill.Id)
            .Select(group => group.First())
            .OrderBy(skill => skill.Id)
            .Take(513)
            .Select(skill => new
            {
                id = skill.Id,
                name = LimitMultiCharacterText(skill.Record.GetRealName()),
                level = skill.Record.Basic_Level,
            })
            .ToArray();

        return new
        {
            statusKnown = true,
            characterName = LimitMultiCharacterText(player.Name),
            skills = CaptureSafeSkillConfiguration(PlayerConfig.Profile.Skills),
            availableAttackSkills = availableAttackSkills.Take(512).ToArray(),
            availableAttackSkillsHasMore = availableAttackSkills.Length > 512,
            availableBuffSkills = availableBuffSkills.Take(512).ToArray(),
            availableBuffSkillsHasMore = availableBuffSkills.Length > 512,
        };
    }

    internal static object CaptureSafeProtectionConfiguration(
        RSBot.Core.PlayerConfigProfile.ProtectionConfig protection
    )
    {
        if (protection == null)
            return null;

        return new
        {
            protection.UseHpPotions,
            minHpPotionPercent = Math.Clamp(protection.MinHpPotionPercent, 0, 100),
            minHpPotionsLeft = Math.Clamp(protection.MinHpPotionsLeft, 0, 9999),
            protection.UseMpPotions,
            minMpPotionPercent = Math.Clamp(protection.MinMpPotionPercent, 0, 100),
            minMpPotionsLeft = Math.Clamp(protection.MinMpPotionsLeft, 0, 9999),
            protection.UseVigorHp,
            minPlayerHpVigorPercent = Math.Clamp(protection.MinPlayerHpVigorPercent, 0, 100),
            protection.UseVigorMp,
            minPlayerMpVigorPercent = Math.Clamp(protection.MinPlayerMpVigorPercent, 0, 100),
            protection.UseUniversalPills,
            protection.UseAbnormalStatePotion,
            protection.UseSkillHp,
            minSkillHpPercent = Math.Clamp(protection.MinSkillHpPercent, 0, 100),
            protection.HpSkillId,
            protection.UseSkillMp,
            minSkillMpPercent = Math.Clamp(protection.MinSkillMpPercent, 0, 100),
            protection.MpSkillId,
            protection.UseBadStatusSkill,
            protection.BadStatusSkillId,
            protection.AutoIncreaseStr,
            pointsToStr = Math.Clamp(protection.PointsToStr, 0, 9999),
            protection.AutoIncreaseInt,
            pointsToInt = Math.Clamp(protection.PointsToInt, 0, 9999),
            protection.UsePetHp,
            minPetHpPercent = Math.Clamp(protection.MinPetHpPercent, 0, 100),
            protection.UsePetHgp,
            minPetHgpPercent = Math.Clamp(protection.MinPetHgpPercent, 0, 100),
            protection.AutoSummonAttackPet,
            protection.AutoReviveAttackPet,
            protection.ReturnOnFullPetInventory,
            protection.CheckDead,
            deadTimeoutSeconds = Math.Clamp(protection.DeadTimeoutSeconds, 1, 600),
            protection.CheckDurability,
            protection.AutoRepairWeaponWithHammer,
            protection.CheckInventoryFull,
            protection.CheckNoArrows,
            protection.CheckNoHpPotions,
            protection.CheckNoMpPotions,
            protection.CheckLevelUp,
            protection.StopBotOnReturnToTown,
            protection.IncreaseWhenBotStopped,
            protection.CheckShardFatigue,
            shardFatigueMinToDc = Math.Clamp(protection.ShardFatigueMinToDc, 0, 300),
        };
    }

    public object CaptureProtectionSettings()
    {
        return Game.Player == null
            ? new
            {
                statusKnown = false,
                characterName = (string)null,
                protection = (object)null,
            }
            : new
            {
                statusKnown = true,
                characterName = LimitMultiCharacterText(Game.Player.Name),
                protection = CaptureSafeProtectionConfiguration(PlayerConfig.Profile.Protection),
            };
    }

    public object CaptureSessionStatus() => Volatile.Read(ref _sessionStatus);

    public void UpdateSessionStatus(LocalSessionSnapshot status)
    {
        object snapshot = status != null ? status : new { generalAvailable = false, statusKnown = false };
        Volatile.Write(ref _sessionStatus, snapshot);
    }

    public InteractivePromptDescriptor[] CapturePendingPrompts() => InteractivePromptBroker.GetPendingPrompts();

    public async Task<BridgeCommandResult> ExecuteSessionCommandAsync(
        string command,
        string characterName,
        CancellationToken token
    )
    {
        if (string.Equals(command, "submitPromptResponse", StringComparison.Ordinal))
            return new BridgeCommandResult(false, error: "A prompt response requires its own request fields.");

        var mapped = command switch
        {
            "getSessionStatus" => LocalSessionCommand.GetStatus,
            "startClient" => LocalSessionCommand.StartClient,
            "startClientless" => LocalSessionCommand.StartClientless,
            "switchToClientless" => LocalSessionCommand.SwitchToClientless,
            "disconnect" => LocalSessionCommand.Disconnect,
            "showClient" => LocalSessionCommand.SetClientVisible,
            "hideClient" => LocalSessionCommand.SetClientVisible,
            "startLogin" => LocalSessionCommand.StartLogin,
            "selectCharacter" => LocalSessionCommand.SelectCharacter,
            _ => (LocalSessionCommand?)null,
        };
        if (mapped == null)
            return new BridgeCommandResult(false, error: "Unsupported session command.");

        var request = new LocalSessionControlRequest(
            mapped.Value,
            characterName,
            clientVisible: string.Equals(command, "showClient", StringComparison.Ordinal)
        );
        var result = await LocalSessionControl.ExecuteAsync(request, token).ConfigureAwait(false);
        if (!result.Success)
            return new BridgeCommandResult(false, error: result.Error);
        if (result.Status != null)
            UpdateSessionStatus(result.Status);

        object data =
            result.Status != null ? result.Status : new { message = result.Message ?? "Session command completed." };
        return new BridgeCommandResult(true, data: data);
    }

    public BridgeCommandResult SubmitPromptResponse(string requestId, string response) =>
        InteractivePromptBroker.TryRespond(requestId, response, out var error)
            ? new BridgeCommandResult(true, data: new { message = "Prompt response accepted." })
            : new BridgeCommandResult(false, error: error);

    private sealed class UiActionResult
    {
        public bool TranslationFound { get; }

        public UiActionResult(bool translationFound)
        {
            TranslationFound = translationFound;
        }
    }

    private sealed class UiDispatchResult
    {
        public bool Succeeded { get; }
        public bool CanFallback { get; }
        public bool TranslationFound { get; }
        public string Error { get; }

        private UiDispatchResult(bool succeeded, bool canFallback, bool translationFound, string error)
        {
            Succeeded = succeeded;
            CanFallback = canFallback;
            TranslationFound = translationFound;
            Error = error;
        }

        public static UiDispatchResult Completed(UiActionResult result) =>
            new(true, false, result.TranslationFound, null);

        public static UiDispatchResult Unavailable(string error) => new(false, true, false, error);

        public static UiDispatchResult Incomplete(string error) => new(false, false, false, error);
    }
}
