using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using CommandLine;
using CommandLine.Text;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;
using RSBot.Core.Event;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Views;

namespace RSBot;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    public static string AssemblyTitle = Assembly
        .GetExecutingAssembly()
        .GetCustomAttribute<AssemblyProductAttribute>()
        ?.Product;

    public static string AssemblyVersion =
        $"v{Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version}";

    public static string AssemblyDescription = Assembly
        .GetExecutingAssembly()
        .GetCustomAttribute<AssemblyDescriptionAttribute>()
        ?.Description;

    public class CommandLineOptions
    {
        [Option('p', "profile", Required = false, HelpText = "Set the profile name to use.")]
        public string Profile { get; set; }

        [Option('a', "account", Required = false, HelpText = "Set the account name to use.")]
        public string Account { get; set; }

        [Option('c', "character", Required = false, HelpText = "Set the character name to use.")]
        public string Character { get; set; }

        [Option("launch-client", Required = false, HelpText = "Start with client")]
        public bool LaunchClient { get; set; }

        [Option("launch-clientless", Required = false, HelpText = "Start clientless")]
        public bool LaunchClientless { get; set; }

        [Option("headless", Required = false, HelpText = "Start the bot without graphical user interface")]
        public bool Headless { get; set; }

        [Option("start-hidden", Required = false, HelpText = "Start the graphical bot hidden in the system tray")]
        public bool StartHidden { get; set; }

        [Option("instance-id", Required = false, HelpText = "Isolate general settings under User/Instances/<id>.")]
        public string InstanceId { get; set; }

        [Option("ipc-pipe", Required = false, HelpText = "Connect to parent Bot Manager over a Named Pipe.")]
        public string IpcPipe { get; set; }

        [Option('h', "help", Required = false, HelpText = "Show help message.")]
        public bool Help { get; set; }
    }

    private static void DisplayHelp(ParserResult<CommandLineOptions> result)
    {
        var helpText = new HelpText
        {
            Heading = new HeadingInfo(AssemblyTitle, AssemblyVersion),
            AdditionalNewLineAfterOption = false,
            AddDashesToOption = true,
        };
        helpText.AddPreOptionsLine(
            "Copyright (C) 2017-2021 ngoedde; 2021-2026 RSBot Team; 2026 Silkroad Developer Community"
        );
        helpText.AddOptions(result);

        var lines = helpText.ToString().Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        var filteredLines = lines.Where(line =>
            !line.TrimStart().StartsWith("--help") && !line.TrimStart().StartsWith("--version")
        );

        Console.WriteLine(string.Join(Environment.NewLine, filteredLines));
    }

    [STAThread]
    private static void Main(string[] args)
    {
        var parser = new Parser(with => with.HelpWriter = null);
        var parserResult = parser.ParseArguments<CommandLineOptions>(args);

        bool isHeadless = false;
        bool startHidden = false;
        string ipcPipe = null;

        parserResult
            .WithParsed(options =>
            {
                if (options.Help)
                {
                    DisplayHelp(parserResult);
                    Environment.Exit(0);
                }

                RunOptions(options);
                isHeadless = options.Headless;
                startHidden = options.StartHidden && !options.Headless;
                ipcPipe = options.IpcPipe;
            })
            .WithNotParsed(errs =>
            {
                DisplayHelp(parserResult);
                Environment.Exit(1);
            });

        // We need "." instead of "," while saving float numbers
        // Also client data is "." based float digit numbers
        CultureInfo.CurrentCulture = new CultureInfo("en-US");

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        if (isHeadless)
        {
            RunHeadless(ipcPipe);
        }
        else
        {
            FreeConsole();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

            Main mainForm = null;
            var shutdownRequestedEarly = 0;
            using var ipcHost = StartIpcHostIfConfigured(
                ipcPipe,
                () =>
                {
                    System.Threading.Interlocked.Exchange(ref shutdownRequestedEarly, 1);
                    var form = mainForm;
                    if (form != null && !form.IsDisposed)
                    {
                        form.RequestIpcShutdown();
                    }
                    else
                    {
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(150).ConfigureAwait(false);
                            Environment.Exit(0);
                        });
                    }
                }
            );

            mainForm = new Main { StartHidden = startHidden };
            if (System.Threading.Volatile.Read(ref shutdownRequestedEarly) == 1)
                return;

            SplashScreen splashScreen = new SplashScreen(mainForm);
            splashScreen.ShowDialog();
            if (System.Threading.Volatile.Read(ref shutdownRequestedEarly) == 1 || mainForm.IsDisposed)
                return;

            Application.Run(mainForm);
        }
    }

    private static void RunHeadless(string ipcPipe)
    {
        EventManager.SubscribeEvent(
            "OnAddLog",
            (string message, LogLevel level) => Terminal.WriteLog($"[{level}] {message}")
        );
        EventManager.SubscribeEvent("OnChangeStatusText", (string status) => Terminal.WriteLog($"[Status] {status}"));

        var shutdownTriggered = 0;
        using var ipcHost = StartIpcHostIfConfigured(
            ipcPipe,
            () =>
            {
                if (System.Threading.Interlocked.Exchange(ref shutdownTriggered, 1) != 0)
                    return;

                _ = Task.Run(async () =>
                {
                    // Allow the IPC Shutdown ACK to flush before terminating the blocking stdin loop.
                    await Task.Delay(250).ConfigureAwait(false);
                    Environment.Exit(0);
                });
            }
        );

        BotCL.Initialize(ProfileManager.SelectedProfile);

        if (Kernel.LaunchMode == "client")
            CLIManager.Execute("start-client", Array.Empty<string>());

        bool running = true;
        while (running && System.Threading.Volatile.Read(ref shutdownTriggered) == 0)
        {
            var inputLine = Terminal.ReadLine();
            if (inputLine == null)
            {
                running = false;
                continue;
            }

            if (string.IsNullOrWhiteSpace(inputLine))
                continue;

            var input = inputLine.Split(',');
            if (input == null || input.Length == 0)
                continue;

            var command = input[0].ToLowerInvariant();
            var args = input.Skip(1).ToArray();

            if (command == "exit" || command == "quit" || command == "bye")
            {
                running = false;
                continue;
            }

            CLIManager.Execute(command, args);
        }

        Kernel.Bot?.Stop();
        GlobalConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);
        PlayerConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);
    }

    private static LocalBotIpcHost StartIpcHostIfConfigured(string ipcPipe, Action onShutdownRequested)
    {
        if (string.IsNullOrWhiteSpace(ipcPipe) || !IpcPipeName.IsValid(ipcPipe))
            return null;

        var host = new LocalBotIpcHost(ipcPipe, onShutdownRequested);
        _ = Task.Run(async () =>
        {
            try
            {
                await host.StartAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Debug($"[IPC] Child failed to connect to parent pipe '{ipcPipe}': {ex.Message}");
            }
        });
        return host;
    }

    private static void RunOptions(CommandLineOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.InstanceId))
        {
            GeneralConfig.UseInstanceIsolation(options.InstanceId);
            Log.Debug($"Enabled isolated general settings for instance '{options.InstanceId}'.");
        }

        if (options.LaunchClient)
        {
            Kernel.LaunchMode = "client";
            Log.Debug("Launching with client dictated by launch paramaters");
        }
        else if (options.LaunchClientless)
        {
            Kernel.LaunchMode = "clientless";
            Log.Debug("Launching client as clientless dictated by launch paramaters");
        }

        if (!string.IsNullOrEmpty(options.Profile))
        {
            var profile = options.Profile;
            if (ProfileManager.ProfileExists(profile))
            {
                if (InstanceRuntimeContext.IsIsolated)
                    ProfileManager.OverrideSelectedProfile(profile);
                else
                    ProfileManager.SetSelectedProfile(profile);
            }
            else
            {
                ProfileManager.Add(profile);
                if (InstanceRuntimeContext.IsIsolated)
                    ProfileManager.OverrideSelectedProfile(profile);
            }

            ProfileManager.IsProfileLoadedByArgs = true;
            Log.Debug($"Selected profile by args: {profile}");
        }

        if (!string.IsNullOrEmpty(options.Account))
        {
            var account = options.Account;
            ProfileManager.SelectedAccount = account;
            Log.Debug($"Selected account by args: {account}");
        }

        if (!string.IsNullOrEmpty(options.Character))
        {
            var character = options.Character;
            ProfileManager.SelectedCharacter = character;
            Log.Debug($"Selected character by args: {character}");
        }
    }
}
