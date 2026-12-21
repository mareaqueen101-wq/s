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
    ///     Thread-bound working copy of a configuration editing session (the Configure Character
    ///     dialog). While a scope is active on the calling thread, <see cref="Profile" /> resolves
    ///     to the working copy and <see cref="Save" /> becomes a no-op so the original view code
    ///     edits the isolated copy instead of the live session configuration. Threads without a
    ///     scope (network/bot threads) keep resolving the live configuration, so the running bot
    ///     is unaffected by an open editing session on the UI thread.
    /// </summary>
    [ThreadStatic]
    private static PlayerConfigProfile _scope;

    /// <summary>
    ///     Gets a value indicating whether a configuration editing scope is active on the
    ///     calling thread.
    /// </summary>
    public static bool IsScopeActive => _scope != null;

    public static PlayerConfigProfile Profile => _scope ?? _config?.Data ?? new();

    /// <summary>
    ///     Starts an isolated configuration editing scope on the calling thread. The returned
    ///     scope must be ended (disposed) before the dialog closes; the working copy then holds
    ///     the edits to persist or discard.
    /// </summary>
    /// <param name="workingCopy">The isolated copy the views will read and write.</param>
    public static PlayerConfigScope BeginScope(PlayerConfigProfile workingCopy)
    {
        if (workingCopy == null)
            throw new ArgumentNullException(nameof(workingCopy));

        if (_scope != null)
            throw new InvalidOperationException("A configuration editing scope is already active on this thread.");

        _scope = workingCopy;
        return new PlayerConfigScope(workingCopy);
    }

    /// <summary>
    ///     Ends the editing scope previously started with <see cref="BeginScope" />. No-op when
    ///     the scope was already ended or belongs to another working copy.
    /// </summary>
    public static void EndScope(PlayerConfigProfile workingCopy)
    {
        if (_scope != null && ReferenceEquals(_scope, workingCopy))
            _scope = null;
    }

    /// <summary>
    ///     Handle for an active configuration editing scope. Ending the scope (or disposing it)
    ///     restores <see cref="Profile" /> to the live configuration on this thread.
    /// </summary>
    public sealed class PlayerConfigScope : IDisposable
    {
        internal PlayerConfigScope(PlayerConfigProfile workingCopy)
        {
            WorkingCopy = workingCopy;
        }

        /// <summary>
        ///     Gets the isolated working copy the editing session mutates.
        /// </summary>
        public PlayerConfigProfile WorkingCopy { get; }

        /// <summary>
        ///     Ends the editing scope.
        /// </summary>
        public void End()
        {
            EndScope(WorkingCopy);
        }

        public void Dispose()
        {
            End();
        }
    }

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

        if (_scope != null)
            return;

        _config.Save();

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

        if (_scope != null)
            return;

        _config.Save(lockTimeoutMs);
    }

    public static void ApplyProfile(PlayerConfigProfile profile, string charName = null)
    {
        if (profile == null)
            return;

        var targetName = string.IsNullOrWhiteSpace(charName) ? Game.Player?.Name : charName;
        if (!string.IsNullOrWhiteSpace(targetName) && !string.IsNullOrWhiteSpace(Game.JoinedServer))
        {
            _config = new Config<PlayerConfigProfile>(GetConfigPath(targetName)) { Data = profile };
            _config.Save();
        }
        else if (_config != null)
        {
            _config.Data = profile;
            _config.Save();
        }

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
