using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Bounded, opt-in automatic restart policy for crashed or unresponsive managed instances.
/// Hard-capped so characters can never restart indefinitely.
/// </summary>
public sealed class RestartPolicy
{
    public const int AbsoluteMaxRestarts = 20;

    public bool Enabled { get; set; }
    public int MaxRestarts { get; set; } = 3;
    public int BackoffSeconds { get; set; } = 5;
    public int ResetWindowSeconds { get; set; } = 300;
    public bool RestartOnUnexpectedExit { get; set; } = true;
    public bool RestartOnIpcTimeout { get; set; }

    public int EffectiveMaxRestarts => Math.Clamp(MaxRestarts, 0, AbsoluteMaxRestarts);

    public int EffectiveBackoffSeconds => Math.Clamp(BackoffSeconds, 1, 300);

    public int EffectiveResetWindowSeconds => Math.Clamp(ResetWindowSeconds, 30, 3600);

    public RestartPolicy Clone() =>
        new()
        {
            Enabled = Enabled,
            MaxRestarts = EffectiveMaxRestarts,
            BackoffSeconds = EffectiveBackoffSeconds,
            ResetWindowSeconds = EffectiveResetWindowSeconds,
            RestartOnUnexpectedExit = RestartOnUnexpectedExit,
            RestartOnIpcTimeout = RestartOnIpcTimeout,
        };
}

/// <summary>
/// Persistent metadata describing a single character managed by <see cref="BotManager" />.
/// </summary>
public sealed class CharacterProfile
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CharacterName { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public string ProfileName { get; set; } = "Default";
    public string AccountName { get; set; } = string.Empty;
    public string AssociatedProcessName { get; set; } = "sro_client.exe";
    public string BotbaseName { get; set; } = "RSBot.Training";
    public BotLaunchMode LaunchMode { get; set; } = BotLaunchMode.Headless;
    public bool AutoStart { get; set; }
    public string Notes { get; set; } = string.Empty;
    public RestartPolicy RestartPolicy { get; set; } = new();
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;

    public CharacterProfile Clone() =>
        new()
        {
            SchemaVersion = SchemaVersion,
            Id = Id,
            CharacterName = CharacterName,
            ServerName = ServerName,
            ProfileName = ProfileName,
            AccountName = AccountName,
            AssociatedProcessName = AssociatedProcessName,
            BotbaseName = BotbaseName,
            LaunchMode = LaunchMode,
            AutoStart = AutoStart,
            Notes = Notes,
            RestartPolicy = (RestartPolicy ?? new RestartPolicy()).Clone(),
            CreatedUtc = CreatedUtc,
            ModifiedUtc = ModifiedUtc,
        };
}

/// <summary>
/// Isolated per-character gameplay configuration reusing OasisBot's existing
/// <see cref="PlayerConfig.PlayerConfigProfile" /> model hierarchy.
/// </summary>
public sealed class CharacterConfiguration
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerSettings CloneJsonSettings = new()
    {
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Converters = { new StringEnumConverter() },
    };

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string CharacterId { get; set; } = string.Empty;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
    public PlayerConfig.PlayerConfigProfile Settings { get; set; } = new();

    /// <summary>
    /// Creates a deep copy so callers never share mutable config state across characters.
    /// </summary>
    public CharacterConfiguration DeepClone()
    {
        var json = JsonConvert.SerializeObject(this, CloneJsonSettings);
        return JsonConvert.DeserializeObject<CharacterConfiguration>(json, CloneJsonSettings)
            ?? new CharacterConfiguration { CharacterId = CharacterId };
    }

    public static PlayerConfig.PlayerConfigProfile CloneSettings(PlayerConfig.PlayerConfigProfile source)
    {
        if (source == null)
            return new PlayerConfig.PlayerConfigProfile();

        var json = JsonConvert.SerializeObject(source, CloneJsonSettings);
        return JsonConvert.DeserializeObject<PlayerConfig.PlayerConfigProfile>(json, CloneJsonSettings)
            ?? new PlayerConfig.PlayerConfigProfile();
    }

    /// <summary>
    /// Compares two settings graphs by their serialized shape so callers can skip
    /// redundant writes when a live session already matches the stored configuration.
    /// </summary>
    public static bool SettingsEqual(PlayerConfig.PlayerConfigProfile left, PlayerConfig.PlayerConfigProfile right)
    {
        if (ReferenceEquals(left, right))
            return true;

        if (left == null || right == null)
            return false;

        return string.Equals(
            JsonConvert.SerializeObject(left, CloneJsonSettings),
            JsonConvert.SerializeObject(right, CloneJsonSettings),
            StringComparison.Ordinal
        );
    }
}

/// <summary>
/// Root Bot Manager manifest persisted to Configurations/BotManager.json.
/// </summary>
public sealed class BotManagerManifest
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public int MaxConcurrentInstances { get; set; }
    public bool AutoMigrateLegacyProfiles { get; set; } = true;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
    public List<CharacterProfile> Characters { get; set; } = new();
}

/// <summary>
/// Validation helpers shared across storage, manager services, and UI dialogs.
/// </summary>
public static class CharacterProfileValidator
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "COM1",
        "COM2",
        "COM3",
        "COM4",
        "COM5",
        "COM6",
        "COM7",
        "COM8",
        "COM9",
        "LPT1",
        "LPT2",
        "LPT3",
        "LPT4",
        "LPT5",
        "LPT6",
        "LPT7",
        "LPT8",
        "LPT9",
    };

    public static bool IsValidCharacterId(string characterId)
    {
        if (string.IsNullOrWhiteSpace(characterId))
            return false;

        var trimmed = characterId.Trim();
        if (trimmed != characterId || trimmed.Length > 64)
            return false;

        if (trimmed.Contains("..") || trimmed.Contains(Path.DirectorySeparatorChar))
            return false;

        if (trimmed.Contains(Path.AltDirectorySeparatorChar) || ReservedNames.Contains(trimmed))
            return false;

        var invalid = Path.GetInvalidFileNameChars();
        return trimmed.All(c => !invalid.Contains(c) && (char.IsLetterOrDigit(c) || c is '-' or '_'));
    }

    public static void ValidateProfile(CharacterProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (!IsValidCharacterId(profile.Id))
            throw new ArgumentException($"Invalid character ID '{profile.Id}'.", nameof(profile));

        if (string.IsNullOrWhiteSpace(profile.CharacterName))
            throw new ArgumentException("Character name is required.", nameof(profile));

        if (string.IsNullOrWhiteSpace(profile.ServerName))
            throw new ArgumentException("Server name is required.", nameof(profile));

        if (string.IsNullOrWhiteSpace(profile.ProfileName))
            throw new ArgumentException("Profile name is required.", nameof(profile));

        if (profile.ProfileName.Contains("..") || profile.ProfileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException($"Invalid OasisBot profile name '{profile.ProfileName}'.", nameof(profile));
    }
}
