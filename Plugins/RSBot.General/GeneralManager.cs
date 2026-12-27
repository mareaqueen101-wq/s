using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.General.Components;

namespace RSBot.General
{
    public class GeneralManager
    {
        private static int _reloginSeq;
        private int _clientStartPending;
        private int _clientlessStartPending;
        private readonly SynchronizationContext _uiContext = SynchronizationContext.Current;

        public static bool IsClientless =>
            Game.Clientless && Kernel.Proxy != null && Kernel.Proxy.IsConnectedToAgentserver;
        public static bool IsConnected => Kernel.Proxy != null && Kernel.Proxy.IsConnectedToAgentserver;

        public GeneralManager()
        {
            SubscribeEvents();
        }

        private void SubscribeEvents()
        {
            ClientlessManager.RegionalAuthHandler = HandleRegionalAuth;

            EventManager.SubscribeEvent("OnAgentServerConnected", OnAgentServerConnected);
            EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
            EventManager.SubscribeEvent("OnGatewayServerDisconnected", OnGatewayServerDisconnected);
            EventManager.SubscribeEvent("OnEnterGame", OnEnterGame);
            EventManager.SubscribeEvent("OnExitClient", OnExitClient);
            EventManager.SubscribeEvent("OnProfileChanged", OnProfileChanged);
            EventManager.SubscribeEvent(
                LocalSessionControl.RequestEventName,
                new Action<LocalSessionControlRequest>(OnLocalSessionControlRequested)
            );
        }

        private static async Task<bool> HandleRegionalAuth()
        {
            if (Game.ClientType == GameClientType.RuSro)
                return await RuSroAuthService.Auth();
            else if (Game.ClientType == GameClientType.Japanese)
                return await JSROAuthService.GetTokenAsync();
            return true;
        }

        private void OnAgentServerConnected()
        {
            EventManager.FireEvent("OnBridgeSessionStateChanged", CaptureSessionStatus());
            Interlocked.Increment(ref _reloginSeq);
            AutoLogin.Pending = false;
            EventManager.FireEvent("OnAutoLoginAborted");
        }

        private async void OnAgentServerDisconnected()
        {
            PacketHandler.CharacterListing.ClearCurrentCharacters();
            EventManager.FireEvent("OnBridgeSessionStateChanged", CaptureSessionStatus());
            Kernel.Bot.Stop();

            // Skiped: Cuz managing from ClientlessManager
            if (Game.Clientless)
                return;

            ClientManager.Kill();

            if (GlobalConfig.Profile.Bot.EnableAutomatedLogin)
            {
                var reloginSeq = Interlocked.Increment(ref _reloginSeq);

                EventManager.FireEvent("OnAutoReloginStarted");

                int delay = 10000;
                if (GlobalConfig.Profile.Bot.EnableWaitAfterDC)
                    delay = (int)GlobalConfig.Profile.Bot.WaitAfterDC * 60 * 1000;

                Log.Warn($"Attempting relogin in {delay / 1000} seconds...");
                await Task.Delay(delay);

                if (reloginSeq != Volatile.Read(ref _reloginSeq))
                    return;

                var userAuthenticated = await HandleRegionalAuth();
                if (!userAuthenticated)
                {
                    Log.Warn("Regional auth failed!");
                    return;
                }

                await StartClientProcess();
                return;
            }
            EventManager.FireEvent("OnClientDisconnected");
        }

        private async void OnGatewayServerDisconnected()
        {
            PacketHandler.CharacterListing.ClearCurrentCharacters();
            EventManager.FireEvent("OnBridgeSessionStateChanged", CaptureSessionStatus());
            AutoLogin.Pending = false;
            EventManager.FireEvent("OnAutoLoginAborted");

            var wasClientless = Game.Clientless;

            if (!Kernel.Proxy.IsConnectedToAgentserver && !Kernel.Proxy.IsSwitchingToAgentserver)
            {
                if (GlobalConfig.Profile.Bot.EnableAutomatedLogin)
                {
                    var reloginSeq = Interlocked.Increment(ref _reloginSeq);

                    EventManager.FireEvent("OnAutoReloginStarted");

                    // Gateway disconnect can happen briefly during Gateway -> Agent switch (or the switch can start late
                    // due to thread scheduling). Give it a short grace period before we decide it's a real DC.
                    await Task.Delay(2000);

                    if (reloginSeq != Volatile.Read(ref _reloginSeq))
                        return;

                    if (Kernel.Proxy.IsConnectedToAgentserver || Kernel.Proxy.IsSwitchingToAgentserver)
                        return;

                    EventManager.FireEvent("OnAutoReloginOngoing");

                    Log.StatusLang("Ready");
                    Kernel.Proxy.Shutdown();

                    int delay = 10000;
                    if (GlobalConfig.Profile.Bot.EnableWaitAfterDC)
                        delay = (int)GlobalConfig.Profile.Bot.WaitAfterDC * 60 * 1000;

                    Log.Warn($"Attempting relogin in {delay / 1000} seconds...");
                    await Task.Delay(delay);

                    // Prevent double-start if the disconnect event fires multiple times.
                    if (reloginSeq != Volatile.Read(ref _reloginSeq))
                        return;

                    var userAuthenticated = await HandleRegionalAuth();
                    if (!userAuthenticated)
                    {
                        Log.Warn("Regional auth failed!");
                        return;
                    }

                    if (wasClientless)
                    {
                        // Clientless relogin: restart proxy flow only.
                        Game.Clientless = true;
                        Game.Start();
                    }
                    else
                    {
                        // Client relogin: restart client process.
                        ClientManager.Kill();
                        await StartClientProcess();
                    }

                    return;
                }

                EventManager.FireEvent("OnClientDisconnected");

                Log.StatusLang("Ready");
                Kernel.Proxy.Shutdown();

                Game.Clientless = false;
            }
        }

        private async void OnEnterGame()
        {
            while (!Game.Ready)
                await Task.Delay(100);

            var startBot = GlobalConfig.Profile.Bot.StartBot || !string.IsNullOrEmpty(Kernel.LaunchMode);
            var useReturnScroll = GlobalConfig.Profile.Bot.UseReturnScroll;

            if (useReturnScroll)
                Game.Player.UseReturnScroll();

            if (startBot)
                Kernel.Bot.Start();
        }

        private void OnExitClient()
        {
            Log.StatusLang("Ready");

            if (Game.Clientless)
                return;

            if (!GlobalConfig.Profile.Bot.StayConnected)
            {
                Kernel.Proxy.Shutdown();
            }
            else
            {
                if (!Kernel.Proxy.IsConnectedToAgentserver)
                    return;

                if (!ClientlessManager.TryGoClientless())
                    return;

                EventManager.FireEvent("OnSwitchToClientless");

                Log.NotifyLang("ClientlessModeActivated");
            }
        }

        private void OnProfileChanged()
        {
            Accounts.Load();
        }

        private async Task StartClientProcess()
        {
            EventManager.FireEvent("OnClientProcessStarted");
            Game.Start();

            await Task.Run(async () =>
            {
                bool startedResult;
                try
                {
                    startedResult = await ClientManager.Start();
                }
                catch (System.Exception ex)
                {
                    Log.Error($"[GeneralManager] Failed to start client: {ex.Message}");
                    startedResult = false;
                }

                if (!startedResult)
                {
                    EventManager.FireEvent("OnExitClient");
                    Log.WarnLang("ClientStartingError");
                }
            });
        }

        private void OnLocalSessionControlRequested(LocalSessionControlRequest request)
        {
            _ = HandleLocalSessionControlAsync(request);
        }

        private async Task HandleLocalSessionControlAsync(LocalSessionControlRequest request)
        {
            try
            {
                switch (request.Command)
                {
                    case LocalSessionCommand.GetStatus:
                        request.Complete(LocalSessionCommandResult.Completed(status: CaptureSessionStatus()));
                        return;
                    case LocalSessionCommand.StartClient:
                        if (Game.Clientless || HasConnectedGameSession() || ClientManager.IsRunning)
                        {
                            request.Complete(
                                LocalSessionCommandResult.Completed("A client or game session is already active.")
                            );
                            return;
                        }
                        if (Interlocked.CompareExchange(ref _clientStartPending, 1, 0) != 0)
                        {
                            request.Complete(LocalSessionCommandResult.Completed("Client startup is already pending."));
                            return;
                        }
                        request.Complete(LocalSessionCommandResult.Completed("Client startup accepted."));
                        StartOperationOnUi(async () =>
                        {
                            try
                            {
                                await StartClientAsync().ConfigureAwait(true);
                            }
                            finally
                            {
                                Interlocked.Exchange(ref _clientStartPending, 0);
                            }
                        });
                        return;
                    case LocalSessionCommand.StartClientless:
                        if (Game.Clientless)
                        {
                            request.Complete(
                                LocalSessionCommandResult.Completed("Clientless session is already active.")
                            );
                            return;
                        }
                        if (HasConnectedGameSession())
                        {
                            request.Complete(LocalSessionCommandResult.Rejected("A game session is already active."));
                            return;
                        }
                        if (!CanStartClientless(out var clientlessError))
                        {
                            request.Complete(LocalSessionCommandResult.Rejected(clientlessError));
                            return;
                        }
                        if (Interlocked.CompareExchange(ref _clientlessStartPending, 1, 0) != 0)
                        {
                            request.Complete(
                                LocalSessionCommandResult.Completed("Clientless startup is already pending.")
                            );
                            return;
                        }
                        request.Complete(LocalSessionCommandResult.Completed("Clientless startup accepted."));
                        StartOperationOnUi(async () =>
                        {
                            try
                            {
                                await StartClientlessAsync().ConfigureAwait(true);
                            }
                            finally
                            {
                                Interlocked.Exchange(ref _clientlessStartPending, 0);
                            }
                        });
                        return;
                    case LocalSessionCommand.SwitchToClientless:
                        request.Complete(
                            GoClientless()
                                ? LocalSessionCommandResult.Completed("Clientless switch requested.")
                                : LocalSessionCommandResult.Rejected(
                                    "Clientless switch is not available in the current session."
                                )
                        );
                        return;
                    case LocalSessionCommand.Disconnect:
                        if (
                            Kernel.Proxy == null
                            || (!Kernel.Proxy.IsConnectedToGatewayserver && !Kernel.Proxy.IsConnectedToAgentserver)
                        )
                        {
                            request.Complete(
                                LocalSessionCommandResult.Rejected("No connected game session is available.")
                            );
                            return;
                        }
                        await DisconnectAsync().ConfigureAwait(false);
                        var disconnectedStatus = CaptureSessionStatus();
                        EventManager.FireEvent("OnBridgeSessionStateChanged", disconnectedStatus);
                        request.Complete(
                            LocalSessionCommandResult.Completed("Disconnect requested.", disconnectedStatus)
                        );
                        return;
                    case LocalSessionCommand.SetClientVisible:
                        request.Complete(
                            SetClientVisible(request.ClientVisible)
                                ? LocalSessionCommandResult.Completed(
                                    request.ClientVisible ? "Client shown." : "Client hidden."
                                )
                                : LocalSessionCommandResult.Rejected("The game client is not running.")
                        );
                        return;
                    case LocalSessionCommand.StartLogin:
                        if (Kernel.Proxy?.IsConnectedToGatewayserver != true)
                        {
                            request.Complete(LocalSessionCommandResult.Rejected("Gateway server is not connected."));
                            return;
                        }
                        if (!GlobalConfig.Profile.Bot.EnableAutomatedLogin || !HasSelectedSavedAccount())
                        {
                            request.Complete(
                                LocalSessionCommandResult.Rejected(
                                    "Automated login and a locally saved account are required."
                                )
                            );
                            return;
                        }
                        if (AutoLogin.Pending)
                        {
                            request.Complete(LocalSessionCommandResult.Completed("Login is already pending."));
                            return;
                        }
                        request.Complete(LocalSessionCommandResult.Completed("Login request accepted."));
                        StartOperationOnUi(() =>
                        {
                            AutoLogin.Handle();
                            return Task.CompletedTask;
                        });
                        return;
                    case LocalSessionCommand.SelectCharacter:
                        if (Kernel.Proxy?.IsConnectedToGatewayserver != true || Kernel.Proxy.IsConnectedToAgentserver)
                        {
                            request.Complete(
                                LocalSessionCommandResult.Rejected(
                                    "Character selection is not available in this session state."
                                )
                            );
                            return;
                        }
                        request.Complete(
                            PacketHandler.CharacterListing.TrySelectCharacter(request.CharacterName)
                                ? LocalSessionCommandResult.Completed("Character selection sent.")
                                : LocalSessionCommandResult.Rejected("Character is not in the current character list.")
                        );
                        return;
                    default:
                        request.Complete(LocalSessionCommandResult.Rejected("Unsupported session command."));
                        return;
                }
            }
            catch (Exception)
            {
                request.Complete(LocalSessionCommandResult.Rejected("General session command failed."));
            }
        }

        private void StartOperationOnUi(Func<Task> operation)
        {
            void Start(object _)
            {
                _ = RunOperationSafelyAsync(operation);
            }

            if (_uiContext == null)
                ThreadPool.QueueUserWorkItem(Start);
            else
                _uiContext.Post(Start, null);
        }

        private static async Task RunOperationSafelyAsync(Func<Task> operation)
        {
            try
            {
                await operation().ConfigureAwait(false);
            }
            catch (Exception)
            {
                Log.Error("[RSBot.General] A bridge-requested session operation failed.");
            }
            finally
            {
                EventManager.FireEvent("OnBridgeSessionStateChanged", CaptureSessionStatus());
            }
        }

        public static bool CanStartClientless(out string error)
        {
            error = null;
            if (Game.Clientless)
                return true;
            if (!GlobalConfig.Profile.Bot.EnableAutomatedLogin || !HasSelectedSavedAccount())
            {
                error = "Clientless startup requires automated login and a locally saved account.";
                return false;
            }
            return true;
        }

        private static bool HasConnectedGameSession() =>
            Kernel.Proxy?.IsConnectedToGatewayserver == true || Kernel.Proxy?.IsConnectedToAgentserver == true;

        private static bool HasSelectedSavedAccount() =>
            !string.IsNullOrWhiteSpace(GlobalConfig.Profile.Bot.AutoLoginAccountUsername)
            && Accounts.SavedAccounts?.Any(account =>
                string.Equals(
                    account.Username,
                    GlobalConfig.Profile.Bot.AutoLoginAccountUsername,
                    StringComparison.Ordinal
                )
            ) == true;

        public static LocalSessionSnapshot CaptureSessionStatus() =>
            new()
            {
                ClientRunning = ClientManager.IsRunning,
                ClientProcessId = ClientManager.ProcessId,
                Clientless = Game.Clientless,
                GatewayConnected = Kernel.Proxy?.IsConnectedToGatewayserver == true,
                AgentConnected = Kernel.Proxy?.IsConnectedToAgentserver == true,
                LoginPending = AutoLogin.Pending,
                Characters = PacketHandler.CharacterListing.CurrentCharacters,
            };

        public static bool SetClientVisible(bool visible)
        {
            if (!ClientManager.IsRunning)
                return false;
            ClientManager.SetVisible(visible);
            return true;
        }

        public static void ChangeSilkroadPath(string path)
        {
            GlobalConfig.Profile.SilkroadDirectory = Path.GetDirectoryName(path);
            GlobalConfig.Profile.SilkroadExecutable = Path.GetFileName(path);
            GlobalConfig.Save();
        }

        public static bool GoClientless()
        {
            if (Game.Clientless)
                return true;
            if (Kernel.Proxy == null || !Kernel.Proxy.IsConnectedToAgentserver)
                return false;
            if (!ClientlessManager.TryGoClientless())
                return false;

            ClientManager.Kill();
            EventManager.FireEvent("OnSwitchToClientless");
            EventManager.FireEvent("OnBridgeSessionStateChanged", CaptureSessionStatus());
            return true;
        }

        public static async Task StartClientlessAsync()
        {
            await Task.Run(async () =>
            {
                if (Game.Clientless)
                    return;

                var started = false;
                Game.Clientless = true;
                try
                {
                    Log.StatusLang("StartingClientless");
                    EventManager.FireEvent("OnClientlessProcessStarted");

                    var userAuthenticated = await HandleRegionalAuth();
                    if (!userAuthenticated)
                    {
                        Log.Warn("Regional auth failed!");
                        return;
                    }

                    Game.Start();
                    started = true;
                }
                finally
                {
                    if (!started)
                    {
                        Game.Clientless = false;
                        EventManager.FireEvent("OnClientDisconnected");
                    }
                }
            });
        }

        public static async Task DisconnectAsync()
        {
            var proxy = Kernel.Proxy;
            await Task.Run(() =>
            {
                Game.Clientless = false;
                AutoLogin.Pending = false;
                EventManager.FireEvent("OnAutoLoginAborted");
                EventManager.FireEvent("OnAutoReloginOngoing");
                proxy?.Shutdown();
            });
        }

        public async Task StartClientAsync()
        {
            var userAuthenticated = await HandleRegionalAuth();

            if (userAuthenticated)
            {
                await StartClientProcess();
            }
        }

        public static void KillClient()
        {
            if (!IsClientless)
            {
                ClientManager.Kill();
            }
        }
    }
}
