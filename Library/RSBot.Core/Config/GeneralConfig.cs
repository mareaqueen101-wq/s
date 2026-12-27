using System;
using System.IO;
using RSBot.Core.Components;

namespace RSBot.Core;

public static class GeneralConfig
{
    private static readonly object _sync = new();

    /// <summary>
    /// The config
    /// </summary>
    private static Config<GeneralConfigProfile> _config;

    private static string _overrideSettingsPath;

    /// <summary>
    /// Gets the settings file currently targeted by this process.
    /// Defaults to User/Settings.json unless instance isolation is enabled.
    /// </summary>
    public static string ActiveSettingsPath
    {
        get
        {
            lock (_sync)
                return _overrideSettingsPath ?? GetSharedSettingsPath();
        }
    }

    /// <summary>
    /// Direktes typisiertes Profil
    /// </summary>
    public static GeneralConfigProfile Profile
    {
        get
        {
            var current = _config;
            if (current != null)
                return current.Data;

            lock (_sync)
            {
                _config ??= LoadGeneralConfig();
                return _config.Data;
            }
        }
    }

    /// <summary>
    /// Isolates this process's general settings to User/Instances/&lt;instanceId&gt;/Settings.json,
    /// seeding initial preferences from User/Settings.json when the instance file does not exist.
    /// </summary>
    public static void UseInstanceIsolation(string instanceId, string userDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
            return;

        var rootUser = string.IsNullOrWhiteSpace(userDirectory)
            ? Path.Combine(Kernel.BasePath, "User")
            : Path.GetFullPath(userDirectory);
        var safeId = ProfileManager.SanitizeFileSegment(instanceId);
        var instanceDir = Path.Combine(rootUser, "Instances", safeId);
        var instancePath = Path.Combine(instanceDir, "Settings.json");
        var sharedPath = Path.Combine(rootUser, "Settings.json");

        InstanceRuntimeContext.SetInstance(instanceId, rootUser);

        lock (_sync)
        {
            SeedInstanceSettings(sharedPath, instancePath);
            _overrideSettingsPath = instancePath;
            _config = LoadGeneralConfig();
        }
    }

    /// <summary>
    /// Resets settings path back to the shared User/Settings.json path.
    /// </summary>
    public static void ClearInstanceIsolation()
    {
        InstanceRuntimeContext.Clear();
        lock (_sync)
        {
            _overrideSettingsPath = null;
            _config = null;
        }
    }

    /// <summary>
    /// Load config from file
    /// </summary>
    public static void Load()
    {
        lock (_sync)
        {
            _config = LoadGeneralConfig();
        }
    }

    /// <summary>
    /// Atomically updates settings by reloading the latest persisted state under a cross-process
    /// lock before applying <paramref name="mutate" />, preventing concurrent overwrites.
    /// </summary>
    public static void Update(Action<GeneralConfigProfile> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_sync)
        {
            _config ??= LoadGeneralConfig();
            try
            {
                _config.Update(mutate);
            }
            catch (Exception ex)
            {
                Log.Debug($"[GeneralConfig] Could not update settings: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Attempts an atomic General settings update and reports persistence failure to callers.
    /// </summary>
    public static bool TryUpdate(Action<GeneralConfigProfile> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        lock (_sync)
        {
            try
            {
                _config ??= LoadGeneralConfig();
                return _config.TryUpdate(mutate);
            }
            catch (Exception ex)
            {
                Log.Debug($"[GeneralConfig] Could not update settings: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// Saves the specified file.
    /// </summary>
    public static void Save()
    {
        Config<GeneralConfigProfile> current;
        lock (_sync)
        {
            current = _config;
        }

        if (current == null)
            return;

        try
        {
            current.Save();
        }
        catch (Exception ex)
        {
            Log.Debug($"[GeneralConfig] Could not save settings: {ex.Message}");
        }
    }

    private static Config<GeneralConfigProfile> LoadGeneralConfig()
    {
        var path = _overrideSettingsPath ?? GetSharedSettingsPath();
        var cfg = new Config<GeneralConfigProfile>(path);
        cfg.Load();
        return cfg;
    }

    private static string GetSharedSettingsPath() => Path.Combine(Kernel.BasePath, "User", "Settings.json");

    private static void SeedInstanceSettings(string sharedPath, string instancePath)
    {
        try
        {
            var dir = Path.GetDirectoryName(instancePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            if (!File.Exists(instancePath) && File.Exists(sharedPath))
                File.Copy(sharedPath, instancePath, overwrite: false);
        }
        catch (Exception ex)
        {
            Log.Debug($"[GeneralConfig] Failed to seed instance settings '{instancePath}': {ex.Message}");
        }
    }

    public class GeneralConfigProfile
    {
        public bool AutoTheme { get; set; } = true;
        public bool AutoUpdate { get; set; } = true;
        public bool ShowExitDialog { get; set; } = true;
        public string Language { get; set; } = "en_US";
        public DateTime LastUpdateCheck { get; set; } = DateTime.Now;
    }
}
