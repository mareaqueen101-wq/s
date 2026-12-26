using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using RSBot.Core.Components;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Thread-safe, atomic JSON persistence store for Bot Manager metadata and isolated
/// per-character configuration files under Configurations/BotManager.json and
/// Configurations/Characters/&lt;id&gt;.json.
/// </summary>
public sealed class CharacterConfigStore
{
    public const string ManifestFileName = "BotManager.json";
    public const string CharactersDirectoryName = "Characters";

    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        Formatting = Formatting.Indented,
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Converters = { new StringEnumConverter() },
    };

    private static readonly HashSet<string> SkippedUserSubdirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Logs",
        "Exceptions",
        "Cache",
        "Temp",
        "Instances",
    };

    private readonly string _configurationsRoot;
    private readonly string _charactersRoot;
    private readonly string _manifestPath;
    private readonly string _userDirectory;
    private readonly ConcurrentDictionary<string, object> _fileLocks = new(StringComparer.OrdinalIgnoreCase);

    // Set when a file could not be read under the lock. Saves are refused until a read of that file succeeds,
    // so an unread file is never replaced by an empty one.
    private volatile bool _manifestUnreadable;
    private readonly ConcurrentDictionary<string, byte> _unreadableConfigPaths = new(StringComparer.OrdinalIgnoreCase);

    // DAT-03: a missing config file is reported once per file per app session, not on every load.
    private static readonly ConcurrentDictionary<string, byte> _missingWarned = new(StringComparer.OrdinalIgnoreCase);

    public CharacterConfigStore(string configurationsRoot, string userDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationsRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(userDirectory);

        _configurationsRoot = Path.GetFullPath(configurationsRoot);
        _charactersRoot = Path.Combine(_configurationsRoot, CharactersDirectoryName);
        _manifestPath = Path.Combine(_configurationsRoot, ManifestFileName);
        _userDirectory = Path.GetFullPath(userDirectory);
    }

    public string ConfigurationsRoot => _configurationsRoot;
    public string CharactersRoot => _charactersRoot;
    public string ManifestPath => _manifestPath;
    public string UserDirectory => _userDirectory;

    public string GetCharacterConfigPath(string characterId)
    {
        if (!CharacterProfileValidator.IsValidCharacterId(characterId))
            throw new ArgumentException($"Invalid character ID '{characterId}'.", nameof(characterId));

        var candidate = Path.GetFullPath(Path.Combine(_charactersRoot, $"{characterId}.json"));
        EnsureInsideDirectory(candidate, _charactersRoot, nameof(characterId));
        return candidate;
    }

    public BotManagerManifest LoadManifest(out string warning)
    {
        warning = null;
        var fileLock = GetLock(_manifestPath);

        string localWarning = null;
        var result = new BotManagerManifest();
        var read = false;
        var ioFailed = false;
        lock (fileLock)
        {
            read = ConfigFileLock.WithFileLock(
                _manifestPath,
                () =>
                {
                    EnsureDirectory(_configurationsRoot);
                    if (!File.Exists(_manifestPath))
                        return;

                    try
                    {
                        var json = ConfigFileLock.ReadAllTextWithRetry(_manifestPath);
                        if (string.IsNullOrWhiteSpace(json))
                            return;

                        var manifest = JsonConvert.DeserializeObject<BotManagerManifest>(json, JsonSettings);
                        if (manifest == null)
                            return;

                        manifest.Characters ??= new List<CharacterProfile>();
                        result = MigrateManifest(manifest);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Not corruption: the file may be locked or inaccessible. Leave it untouched.
                        ioFailed = true;
                    }
                    catch (Exception ex)
                    {
                        localWarning = $"Corrupt BotManager manifest backed up ({ex.Message}).";
                        BackupCorruptFile(_manifestPath);
                    }
                }
            );
        }

        _manifestUnreadable = !read || ioFailed;
        if (_manifestUnreadable)
        {
            localWarning = ioFailed
                ? "BotManager manifest could not be read; changes are not saved until it is read."
                : "BotManager manifest is locked by another process; changes are not saved until it is read.";
        }

        warning = localWarning;
        return result;
    }

    public void SaveManifest(BotManagerManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (_manifestUnreadable)
        {
            // Re-read so a brief lock does not block saving until restart. Entries that exist only in memory
            // (added while the file was unreadable) are kept; entries on disk are kept unless the same Id is in memory.
            var pending = manifest.Characters ?? new List<CharacterProfile>();
            var disk = LoadManifest(out var warning);
            if (!string.IsNullOrEmpty(warning))
                Log.Warn($"[BotManager] {warning}");

            if (_manifestUnreadable)
            {
                Log.Error($"[BotManager] Manifest save refused: '{_manifestPath}' was not read; not overwriting it.");
                return;
            }

            manifest.Characters = MergeCharacters(disk.Characters, pending);
        }

        manifest.SchemaVersion = BotManagerManifest.CurrentSchemaVersion;
        manifest.ModifiedUtc = DateTime.UtcNow;
        manifest.Characters ??= new List<CharacterProfile>();

        var fileLock = GetLock(_manifestPath);
        lock (fileLock)
        {
            if (!WriteJsonAtomic(_manifestPath, manifest))
            {
                Log.Error($"[BotManager] Manifest not written to '{_manifestPath}': the file lock was not acquired.");
            }
        }
    }

    public CharacterConfiguration LoadConfiguration(string characterId, out string warning)
    {
        warning = null;
        var path = GetCharacterConfigPath(characterId);
        var fileLock = GetLock(path);

        lock (fileLock)
        {
            EnsureDirectory(_charactersRoot);

            try
            {
                var missing = false;
                Func<string> readJson = () =>
                {
                    if (!File.Exists(path))
                    {
                        missing = true;
                        return null;
                    }

                    return ConfigFileLock.ReadAllTextWithRetry(path);
                };

                var read = ConfigFileLock.TryWithFileLock(path, readJson, out var json);
                if (!read)
                {
                    _unreadableConfigPaths[path] = 0;
                    warning = $"Character config '{characterId}' is locked by another process; not saved yet.";
                    return new CharacterConfiguration { CharacterId = characterId, Settings = new() };
                }

                _unreadableConfigPaths.TryRemove(path, out _);
                if (missing)
                {
                    // The character is listed but its file is gone: defaults are used, and the user is told which file.
                    if (_missingWarned.TryAdd(path, 0))
                        warning = $"Character config '{characterId}' has no file at '{path}': using default settings.";

                    return new CharacterConfiguration { CharacterId = characterId, Settings = new() };
                }

                if (string.IsNullOrWhiteSpace(json))
                    return new CharacterConfiguration { CharacterId = characterId, Settings = new() };

                var config = JsonConvert.DeserializeObject<CharacterConfiguration>(json, JsonSettings);
                if (config == null)
                    return new CharacterConfiguration { CharacterId = characterId, Settings = new() };

                return MigrateConfiguration(config, characterId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Not corruption: keep the file, and refuse saves until a later read succeeds.
                _unreadableConfigPaths[path] = 0;
                warning = $"Character config '{characterId}' is unreadable ({ex.Message}); not saved until read.";
                return new CharacterConfiguration { CharacterId = characterId, Settings = new() };
            }
            catch (Exception ex)
            {
                warning = $"Corrupt character config '{characterId}' backed up ({ex.Message}).";
                BackupCorruptFile(path);
                return new CharacterConfiguration { CharacterId = characterId, Settings = new() };
            }
        }
    }

    public void SaveConfiguration(string characterId, CharacterConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var path = GetCharacterConfigPath(characterId);
        var snapshot = configuration.DeepClone();
        snapshot.SchemaVersion = CharacterConfiguration.CurrentSchemaVersion;
        snapshot.CharacterId = characterId;
        snapshot.ModifiedUtc = DateTime.UtcNow;
        snapshot.Settings ??= new PlayerConfig.PlayerConfigProfile();

        var fileLock = GetLock(path);
        lock (fileLock)
        {
            if (_unreadableConfigPaths.ContainsKey(path))
            {
                Log.Error($"[BotManager] Character config save refused: '{path}' was not read; not overwriting it.");
                return;
            }

            if (!WriteJsonAtomic(path, snapshot))
            {
                Log.Error($"[BotManager] Character config not written to '{path}': the file lock was not acquired.");
            }
        }
    }

    public bool DeleteConfiguration(string characterId)
    {
        var path = GetCharacterConfigPath(characterId);
        var fileLock = GetLock(path);

        lock (fileLock)
        {
            return ConfigFileLock.WithFileLock(
                path,
                () =>
                {
                    if (!File.Exists(path))
                        return false;

                    File.Delete(path);
                    return true;
                }
            );
        }
    }

    /// <summary>
    /// Scans legacy User/&lt;Profile&gt;/&lt;Server&gt;_&lt;Character&gt;.json files without modifying them
    /// and imports any characters not already present in the manifest.
    /// </summary>
    public int MigrateLegacyUserProfiles(BotManagerManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        manifest.Characters ??= new List<CharacterProfile>();

        if (!Directory.Exists(_userDirectory))
            return 0;

        var existingKeys = new HashSet<string>(
            manifest.Characters.Select(BuildIdentityKey),
            StringComparer.OrdinalIgnoreCase
        );

        var importedCount = 0;
        foreach (var profileDir in Directory.EnumerateDirectories(_userDirectory))
        {
            var profileName = Path.GetFileName(profileDir);
            if (string.IsNullOrWhiteSpace(profileName) || SkippedUserSubdirectories.Contains(profileName))
                continue;

            foreach (var filePath in Directory.EnumerateFiles(profileDir, "*.json", SearchOption.TopDirectoryOnly))
            {
                var stem = Path.GetFileNameWithoutExtension(filePath);
                if (string.IsNullOrWhiteSpace(stem) || stem.EndsWith(".corrupt", StringComparison.OrdinalIgnoreCase))
                    continue;

                var (serverName, charName) = ParseLegacyFileName(stem);
                var key = $"{profileName}|{serverName}|{charName}";
                if (existingKeys.Contains(key))
                    continue;

                var settings = TryReadLegacyPlayerConfig(filePath);
                if (settings == null)
                    continue;

                var now = DateTime.UtcNow;
                var profile = new CharacterProfile
                {
                    Id = Guid.NewGuid().ToString("N"),
                    CharacterName = charName,
                    ServerName = serverName,
                    ProfileName = profileName,
                    LaunchMode = BotLaunchMode.Headless,
                    Notes = "Imported from legacy OasisBot profile",
                    CreatedUtc = now,
                    ModifiedUtc = now,
                };

                var config = new CharacterConfiguration
                {
                    CharacterId = profile.Id,
                    ModifiedUtc = now,
                    Settings = settings,
                };

                SaveConfiguration(profile.Id, config);
                manifest.Characters.Add(profile);
                existingKeys.Add(key);
                importedCount++;
            }
        }

        return importedCount;
    }

    /// <summary>
    /// Writes a character's settings to the legacy User/&lt;Profile&gt;/&lt;Server&gt;_&lt;Char&gt;.json path
    /// so launched child OasisBot.exe processes load the exact Bot Manager configuration.
    /// </summary>
    public string SyncToLegacyPlayerConfig(CharacterProfile profile, CharacterConfiguration configuration)
    {
        CharacterProfileValidator.ValidateProfile(profile);
        ArgumentNullException.ThrowIfNull(configuration);

        var safeProfile = ProfileManager.SanitizeFileSegment(profile.ProfileName);
        var safeServer = ProfileManager.SanitizeFileSegment(profile.ServerName);
        var safeChar = ProfileManager.SanitizeFileSegment(profile.CharacterName);

        var profileDir = Path.GetFullPath(Path.Combine(_userDirectory, safeProfile));
        EnsureInsideDirectory(profileDir, _userDirectory, nameof(profile));

        var filePath = Path.GetFullPath(Path.Combine(profileDir, $"{safeServer}_{safeChar}.json"));
        EnsureInsideDirectory(filePath, profileDir, nameof(profile));

        var settingsCopy = CharacterConfiguration.CloneSettings(configuration.Settings);
        var fileLock = GetLock(filePath);
        lock (fileLock)
        {
            WriteJsonAtomic(filePath, settingsCopy);
        }

        return filePath;
    }

    private static BotManagerManifest MigrateManifest(BotManagerManifest manifest)
    {
        if (manifest.SchemaVersion <= 0)
            manifest.SchemaVersion = BotManagerManifest.CurrentSchemaVersion;

        foreach (var profile in manifest.Characters)
        {
            if (profile.SchemaVersion <= 0)
                profile.SchemaVersion = CharacterProfile.CurrentSchemaVersion;

            if (!CharacterProfileValidator.IsValidCharacterId(profile.Id))
                profile.Id = Guid.NewGuid().ToString("N");
        }

        manifest.MaxConcurrentInstances = Math.Max(0, manifest.MaxConcurrentInstances);
        return manifest;
    }

    private static CharacterConfiguration MigrateConfiguration(CharacterConfiguration config, string characterId)
    {
        if (config.SchemaVersion <= 0)
            config.SchemaVersion = CharacterConfiguration.CurrentSchemaVersion;

        config.CharacterId = characterId;
        config.Settings ??= new PlayerConfig.PlayerConfigProfile();
        return config;
    }

    internal static string BuildIdentityKey(CharacterProfile profile) =>
        $"{profile.ProfileName}|{profile.ServerName}|{profile.CharacterName}";

    private static (string ServerName, string CharacterName) ParseLegacyFileName(string stem)
    {
        var separatorIndex = stem.IndexOf('_');
        if (separatorIndex <= 0 || separatorIndex >= stem.Length - 1)
            return ("Unknown", stem);

        return (stem[..separatorIndex], stem[(separatorIndex + 1)..]);
    }

    private static PlayerConfig.PlayerConfigProfile TryReadLegacyPlayerConfig(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            return JsonConvert.DeserializeObject<PlayerConfig.PlayerConfigProfile>(json, JsonSettings);
        }
        catch (Exception ex)
        {
            Log.Debug($"[BotManager] Skipping unreadable legacy config '{path}': {ex.Message}");
            return null;
        }
    }

    private object GetLock(string path) => _fileLocks.GetOrAdd(path, _ => new object());

    private static bool WriteJsonAtomic<T>(string path, T data)
    {
        return ConfigFileLock.WithFileLock(
            path,
            () =>
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    EnsureDirectory(directory);

                string tempPath = null;
                try
                {
                    var json = JsonConvert.SerializeObject(data, JsonSettings);
                    tempPath = $"{path}.{Guid.NewGuid():N}.tmp";

                    using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(stream))
                    {
                        writer.Write(json);
                        writer.Flush();
                        stream.Flush(flushToDisk: true);
                    }

                    ConfigFileLock.MoveWithRetry(tempPath, path);
                    tempPath = null;
                }
                finally
                {
                    if (tempPath != null && File.Exists(tempPath))
                    {
                        try
                        {
                            File.Delete(tempPath);
                        }
                        catch { }
                    }
                }
            }
        );
    }

    private static List<CharacterProfile> MergeCharacters(List<CharacterProfile> disk, List<CharacterProfile> pending)
    {
        var merged = disk.Where(entry => pending.All(current => current.Id != entry.Id)).ToList();
        merged.AddRange(pending);
        return merged;
    }

    private static void BackupCorruptFile(string path)
    {
        try
        {
            File.Copy(path, path + ".corrupt", overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Debug($"[BotManager] Failed to back up corrupt file '{path}': {ex.Message}");
        }
    }

    private static void EnsureDirectory(string directory)
    {
        if (!Directory.Exists(directory))
            Directory.CreateDirectory(directory);
    }

    private static void EnsureInsideDirectory(string candidatePath, string rootDirectory, string paramName)
    {
        var normalizedRoot = Path.GetFullPath(rootDirectory);
        if (!normalizedRoot.EndsWith(Path.DirectorySeparatorChar))
            normalizedRoot += Path.DirectorySeparatorChar;

        if (!candidatePath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Resolved path escapes the allowed directory.", paramName);
    }
}
