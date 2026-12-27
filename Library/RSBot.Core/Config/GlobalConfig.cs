using System.IO;
using RSBot.Core.Components;
using RSBot.Core.Config.GlobalConfigProfile;
using RSBot.Core.Event;
using RSBot.Core.GlobalConfigProfile;

namespace RSBot.Core;

public static class GlobalConfig
{
    private static readonly object _loadLock = new();

    /// <summary>
    ///     The config
    /// </summary>
    private static Config<GlobalConfigProfile> _config;

    /// <summary>
    /// Direktes typisiertes Profil
    /// </summary>
    public static GlobalConfigProfile Profile
    {
        get
        {
            var current = _config;
            if (current != null)
                return current.Data;

            lock (_loadLock)
            {
                _config ??= LoadGlobalConfig();
                return _config.Data;
            }
        }
    }

    /// <summary>
    ///     Load config from file
    /// </summary>
    public static void Load()
    {
        lock (_loadLock)
        {
            _config = LoadGlobalConfig();
        }

        Log.Notify("[Global] settings have been loaded!");
    }

    private static Config<GlobalConfigProfile> LoadGlobalConfig()
    {
        var path = ProfileManager.GetProfileFile(ProfileManager.SelectedProfile);
        var cfg = new Config<GlobalConfigProfile>(path);
        cfg.Load();
        return cfg;
    }

    /// <summary>
    ///     Saves the specified file.
    /// </summary>
    /// <param name="file">The file.</param>
    public static void Save()
    {
        if (_config == null)
            return;

        _config.Save();

        Log.Notify("[Global] settings have been saved!");
        EventManager.FireEvent("OnSaveGlobalConfig");
    }

    /// <summary>
    /// Attempts to save current global settings and reports persistence failure.
    /// </summary>
    public static bool TrySave()
    {
        if (_config == null || !_config.TrySave())
            return false;

        Log.Notify("[Global] settings have been saved!");
        EventManager.FireEvent("OnSaveGlobalConfig");
        return true;
    }

    /// <summary>
    ///     Saves global settings without firing log or save events (used during shutdown).
    /// </summary>
    public static void SaveSilent()
    {
        SaveSilent(ConfigFileLock.DefaultTimeoutMs);
    }

    /// <summary>
    ///     Saves global settings with a bounded lock wait and without firing log or save events.
    /// </summary>
    public static void SaveSilent(int lockTimeoutMs)
    {
        if (_config == null)
            return;

        _config.Save(lockTimeoutMs);
    }

    public static void Update(System.Action<GlobalConfigProfile> mutate)
    {
        System.ArgumentNullException.ThrowIfNull(mutate);
        Config<GlobalConfigProfile> target;
        lock (_loadLock)
        {
            _config ??= LoadGlobalConfig();
            target = _config;
        }

        target.Update(mutate);
        Log.Notify("[Global] settings have been saved!");
        EventManager.FireEvent("OnSaveGlobalConfig");
    }

    public static string GetSilkroadDirectoryFromProfile(string profileName)
    {
        if (!ProfileManager.IsValidProfileName(profileName))
            return string.Empty;

        var path = ProfileManager.GetProfileFile(profileName);
        if (!File.Exists(path))
            return string.Empty;

        var cfg = new Config<GlobalConfigProfile>(path);
        cfg.Load();
        return cfg.Data.SilkroadDirectory;
    }

    public class GlobalConfigProfile
    {
        public BotConfig Bot { get; set; } = new();
        public JsroConfig Jsro { get; set; } = new();
        public JcPlanetConfig JcPlanet { get; set; } = new();
        public RuSroConfig RuSro { get; set; } = new();
        public PythonPluginConfig PythonPlugins { get; set; } = new();
        public OverlayConfig Overlay { get; set; } = new();

        public bool EnableCollisionDetection { get; set; } = false;
        public bool DebugEnvironment { get; set; } = false;
        public bool TrayWhenMinimize { get; set; } = false;
        public bool ShowSidebar { get; set; } = true;
        public bool ShowPythonPlugins { get; set; } = true;
        public bool LoaderDebugMode { get; set; } = false;
        public string Pk2Key { get; set; } = "169841";
        public int DivisionIndex { get; set; } = 0;
        public int GatewayIndex { get; set; } = 0;
        public string SilkroadDirectory { get; set; } = string.Empty;
        public string SilkroadExecutable { get; set; } = string.Empty;
        public int TranslationIndex { get; set; } = -1;
        public int ThemeColor { get; set; } = 0;
        public int[] CustomColors { get; set; } = [];
    }
}
