using System;
using System.IO;
using RSBot.Core.Components;
using RSBot.Core.Config.PlayerConfigProfile;
using RSBot.Core.Event;
using RSBot.Core.PlayerConfigProfile;

namespace RSBot.Core;

public static class PlayerConfig
{
    /// <summary>
    ///     The config
    /// </summary>
    private static Config<PlayerConfigProfile> _config;

    /// <summary>
    ///     Gets the active character configuration.
    /// </summary>
    public static PlayerConfigProfile Profile => _config?.Data ?? new();

    /// <summary>
    ///     Gets the configuration file path for the character on the joined server.
    /// </summary>
    public static string GetConfigPath(string charName)
    {
        var directory = ProfileManager.GetProfileDirectory(ProfileManager.SelectedProfile);
        var safeServer = ProfileManager.SanitizeFileSegment(Game.JoinedServer);
        var safeCharName = ProfileManager.SanitizeFileSegment(charName);
        return Path.Combine(directory, $"{safeServer}_{safeCharName}.json");
    }

    /// <summary>
    ///     Load config from file
    /// </summary>
    /// <param name="charName">The character name.</param>
    public static void Load(string charName)
    {
        _config = new Config<PlayerConfigProfile>(GetConfigPath(charName));
        _config.Load();
        Log.Notify("[Player] Config have been loaded!");
    }

    /// <summary>
    ///     Saves the specified file. While an editing scope is active on the calling thread this
    ///     is a no-op: the Configure Character dialog persists its working copy on OK and
    ///     discards it on Cancel, so view-level save calls must not touch the live file.
    /// </summary>
    /// <param name="file">The file.</param>
    public static void Save()
    {
        if (_config == null)
            return;

        if (!_config.Save())
        {
            Log.Error("[Player] Settings could NOT be saved (see the previous error).");
            return; // Nothing was persisted, so do not announce success or fire OnSavePlayerConfig.
        }

        Log.Notify("[Player] have been saved!");
        EventManager.FireEvent("OnSavePlayerConfig");
    }

    /// <summary>
    ///     Saves player settings without firing log or save events (used during shutdown so
    ///     subscribers like RSBot.Training do not acquire Container.Lock and reload bundles on exit).
    /// </summary>
    public static void SaveSilent()
    {
        SaveSilent(ConfigFileLock.DefaultTimeoutMs);
    }

    /// <summary>
    ///     Saves player settings with a bounded lock wait and without firing log or save events.
    /// </summary>
    public static void SaveSilent(int lockTimeoutMs)
    {
        if (_config == null)
            return;

        _config.Save(lockTimeoutMs);
    }

    public static void ApplyProfile(PlayerConfigProfile profile, string charName = null)
    {
        if (profile == null)
            return;

        var targetName = string.IsNullOrWhiteSpace(charName) ? Game.Player?.Name : charName;
        var saveFailed = false;
        if (!string.IsNullOrWhiteSpace(targetName) && !string.IsNullOrWhiteSpace(Game.JoinedServer))
        {
            _config = new Config<PlayerConfigProfile>(GetConfigPath(targetName)) { Data = profile };
            saveFailed = !_config.Save();
        }
        else if (_config != null)
        {
            _config.Data = profile;
            saveFailed = !_config.Save();
        }

        // A failed write is not a saved profile, so listeners are not told it was saved.
        if (!saveFailed)
            EventManager.FireEvent("OnSavePlayerConfig");
    }

    public class PlayerConfigProfile
    {
        public ProtectionConfig Protection { get; set; } = new();
        public TrainingConfig Training { get; set; } = new();
        public TradeConfig Trade { get; set; } = new();
        public SkillConfig Skills { get; set; } = new();
        public InventoryConfig Inventory { get; set; } = new();
        public PartyConfig Party { get; set; } = new();
        public TownConfig Shopping { get; set; } = new();
        public PickupConfig Pickup { get; set; } = new();
        public LureConfig Lure { get; set; } = new();
        public AlarmConfig Alarms { get; set; } = new();
        public AvoidanceConfig Avoidance { get; set; } = new();
        public CommandsConfig Commands { get; set; } = new();
        public StatisticsConfig Statistics { get; set; } = new();
        public QuestConfig Quests { get; set; } = new();

        public bool AutoSelectUniqueOnMap { get; set; } = false;

        /// <summary>
        ///     Per-character override for the navigation collision preference. Null keeps the
        ///     process-global (GlobalConfig) behavior for characters that never changed it
        ///     in the Configure Character dialog, preserving legacy configurations.
        /// </summary>
        public bool? EnableCollisionDetection { get; set; }
        public bool EnableCommandCenter { get; set; } = false;
        public string LastWhisper { get; set; } = string.Empty;
    }
}
