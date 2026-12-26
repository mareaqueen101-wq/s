using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;
using RSBot.Core.Event;
using RSBot.Core.MultiChar;
using RSBot.Core.Network;
using RSBot.Core.Plugins;

namespace RSBot.Core;

public static class Kernel
{
    /// <summary>
    ///     The updater token source
    /// </summary>
    private static CancellationTokenSource _updaterTokenSource;

    /// <summary>
    ///     Gets or sets the botbase manager.
    /// </summary>
    /// <value>
    ///     The botbase manager.
    /// </value>
    public static BotbaseManager BotbaseManager { get; private set; }

    /// <summary>
    ///     Gets the plugin manager.
    /// </summary>
    /// <value>
    ///     The plugin manager.
    /// </value>
    public static PluginManager PluginManager { get; private set; }

    /// <summary>
    ///     Gets the proxy.
    /// </summary>
    /// <value>
    ///     The proxy.
    /// </value>
    public static Proxy Proxy { get; set; }

    /// <summary>
    ///     Gets or sets the bot.
    /// </summary>
    /// <value>
    ///     The bot.
    /// </value>
    public static Bot Bot { get; set; }

    /// <summary>
    ///     Gets the centralized multi-character bot manager.
    /// </summary>
    public static BotManager BotManager { get; private set; }

    /// <summary>
    ///     The application language
    /// </summary>
    public static string Language { get; set; }

    /// <summary>
    ///     Launch mode set by command line arguments (launch-client, launch-clientless)
    /// </summary>
    public static string LaunchMode { get; set; }

    /// <summary>
    ///     Get environment tick count in milliseconds. 64-bit, so it does not wrap in practice.
    /// </summary>
    public static long TickCount64 => Environment.TickCount64;

    /// <summary>
    ///     Milliseconds from <paramref name="last"/> to <paramref name="now"/>, computed on 64-bit ticks (DEF-05).
    /// </summary>
    internal static int ElapsedSince(long last, long now) => (int)Math.Clamp(now - last, 0, int.MaxValue);

    /// <summary>
    ///     Delay between component updater passes. 10 ms while the game is ready; 100 ms while it is not (PERF-04).
    /// </summary>
    internal static int ComponentUpdaterDelay(bool gameReady) => gameReady ? 10 : 100;

    /// <summary>
    ///     Get environment base directory
    /// </summary>
    public static string BasePath => AppDomain.CurrentDomain.BaseDirectory;

    /// <summary>
    /// Returns a value indicating if the NavMeshApi should be used or not.
    /// </summary>
    public static bool EnableCollisionDetection
    {
        get => GlobalConfig.Profile.EnableCollisionDetection;
        set => GlobalConfig.Profile.EnableCollisionDetection = value;
    }

    /// <summary>
    /// Returns a value indicating if this is a debug environment.
    /// </summary>
    public static bool Debug
    {
        get
        {
#if DEBUG
            return true;
#endif
            return GlobalConfig.Profile.DebugEnvironment;
        }
        set => GlobalConfig.Profile.DebugEnvironment = value;
    }

    /// <summary>
    ///     Initializes this instance.
    /// </summary>
    public static void Initialize()
    {
        Bot = new Bot();
        BotbaseManager = new BotbaseManager();
        PluginManager = new PluginManager();
        BotManager = new BotManager(Path.Combine(BasePath, "Configurations"), Path.Combine(BasePath, "User"));
        try
        {
            BotManager.Load();
        }
        catch (Exception ex)
        {
            Log.Warn($"[BotManager] Failed to initialize manager store: {ex.Message}");
        }

        //Network handlers/hooks
        RegisterNetworkHandlers();
        RegisterNetworkHooks();

        //CLI Commands
        CLIManager.Register(new StartBotCLICommand());
        CLIManager.Register(new StopBotCLICommand());
        CLIManager.Register(new StatusCLICommand());

        _updaterTokenSource = new CancellationTokenSource();

        Task.Factory.StartNew(
            ComponentUpdaterAsync,
            _updaterTokenSource.Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Current
        );
    }

    private static async Task ComponentUpdaterAsync()
    {
        var lastTick = TickCount64;
        var lastClockTick = TickCount64;

        while (!_updaterTokenSource.IsCancellationRequested)
        {
            await Task.Delay(ComponentUpdaterDelay(Game.Ready));

            if (TickCount64 - lastClockTick >= 1000)
            {
                lastClockTick = TickCount64;
                EventManager.FireEvent("OnClock");
            }

            if (!Game.Ready)
            {
                lastTick = TickCount64;
                continue;
            }

            try
            {
                var elapsed = ElapsedSince(lastTick, TickCount64);

                Game.Player.Update(elapsed);
                Game.Player.Transport?.Update(elapsed);
                Game.Player.JobTransport?.Update(elapsed);
                Game.Player.AbilityPet?.Update(elapsed);
                Game.Player.Growth?.Update(elapsed);
                Game.Player.Fellow?.Update(elapsed);

                SpawnManager.Update(elapsed);

                EventManager.FireEvent("OnTick");

                lastTick = TickCount64;
            }
            catch (Exception e)
            {
                Log.Fatal(e);
            }
        }
    }

    /// <summary>
    ///     Registers the network handler.
    /// </summary>
    private static void RegisterNetworkHandlers()
    {
        var type = typeof(IPacketHandler);
        var types = AppDomain
            .CurrentDomain.GetAssemblies()
            .SelectMany(s => s.GetTypes())
            .Where(p => type.IsAssignableFrom(p) && !p.IsInterface)
            .ToArray();

        foreach (var handler in types)
        {
            var instance = (IPacketHandler)Activator.CreateInstance(handler);

            PacketManager.RegisterHandler(instance);
        }
    }

    /// <summary>
    ///     Registers the network hooks.
    /// </summary>
    private static void RegisterNetworkHooks()
    {
        var type = typeof(IPacketHook);
        var types = AppDomain
            .CurrentDomain.GetAssemblies()
            .SelectMany(s => s.GetTypes())
            .Where(p => type.IsAssignableFrom(p) && !p.IsInterface)
            .ToArray();

        foreach (var hook in types)
        {
            var instance = (IPacketHook)Activator.CreateInstance(hook);

            PacketManager.RegisterHook(instance);
        }
    }
}
