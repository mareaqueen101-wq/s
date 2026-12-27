using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;

namespace RSBot.Bridge;

internal interface IBridgeRuntime
{
    object CaptureStatus();
    object CaptureCharacterStats();
    object CaptureInventory();
    object CapturePartyStatus();
    object CaptureQuestStatus();
    object CaptureSessionStatus();
    void UpdateSessionStatus(LocalSessionSnapshot status);
    InteractivePromptDescriptor[] CapturePendingPrompts();
    Task<BridgeCommandResult> ExecuteLifecycleCommandAsync(string command, CancellationToken token);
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
        Action<string> promptClosed
    );
    void Unsubscribe(
        Action statusChanged,
        Action characterChanged,
        Action statsChanged,
        Action<string, LogLevel> logAdded,
        Action<LocalSessionSnapshot> sessionChanged,
        Action<string[]> charactersAvailable,
        Action<InteractivePromptDescriptor> promptCreated,
        Action<string> promptClosed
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
        Action<string> promptClosed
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
        Action<string> promptClosed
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
