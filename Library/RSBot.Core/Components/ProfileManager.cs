using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;

namespace RSBot.Core.Components;

public class ProfileManager
{
    /// <summary>
    ///     The profile config
    /// </summary>
    private static readonly Config<ProfileConfig> _config;

    /// <summary>
    ///     Get active profiles
    /// </summary>
    private static readonly ObservableCollection<string> _profiles;

    private static string _sessionProfileOverride;
    private static bool _lastProfilesSaveSucceeded = true;

    /// <summary>
    ///     Initialize static ctor
    /// </summary>
    static ProfileManager()
    {
        var configPath = GetProfileConfigFileName();
        var hasExistingConfig = File.Exists(configPath) && new FileInfo(configPath).Length > 0;

        _config = new Config<ProfileConfig>(configPath);
        _config.Load();

        if (!hasExistingConfig)
            MigrateOldProfiles();

        var loadedProfiles = (_config.Data.Profiles ?? ["Default"])
            .Where(IsValidProfileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _profiles = new ObservableCollection<string>(loadedProfiles);

        if (!_profiles.Any(p => p.Equals("Default", StringComparison.OrdinalIgnoreCase)))
            _profiles.Insert(0, "Default");

        if (!IsValidProfileName(_config.Data.SelectedProfile) || !ProfileExists(_config.Data.SelectedProfile))
            _config.Data.SelectedProfile = "Default";

        _profiles.CollectionChanged += Profiles_CollectionChanged;
    }

    /// <summary>
    ///     Get active profiles
    /// </summary>
    public static string[] Profiles => _profiles.ToArray();

    /// <summary>
    ///     If the selected profile loaded via program args <c>true</c>; otherwise <c>false</c>.
    /// </summary>
    public static bool IsProfileLoadedByArgs { get; set; }

    /// <summary>
    ///     The selected character
    /// </summary>
    public static string SelectedCharacter { get; set; }

    /// <summary>
    ///     The selected account
    /// </summary>
    public static string SelectedAccount { get; set; }

    /// <summary>
    ///     The selected profile
    /// </summary>
    public static string SelectedProfile
    {
        get
        {
            if (IsValidProfileName(_sessionProfileOverride))
                return _sessionProfileOverride;

            return IsValidProfileName(_config.Data.SelectedProfile) ? _config.Data.SelectedProfile : "Default";
        }
    }

    /// <summary>
    ///     Overrides the active profile for the current process only without modifying User/Profiles.json.
    ///     Used by isolated child instances launched via --instance-id.
    /// </summary>
    public static bool OverrideSelectedProfile(string profile)
    {
        if (!IsValidProfileName(profile))
            return false;

        _sessionProfileOverride = profile;
        return true;
    }

    public static void ClearSelectedProfileOverride() => _sessionProfileOverride = null;

    /// <summary>
    ///     Show the profile dialog <c>true</c>; otherwise <c>false</c>
    /// </summary>
    public static bool ShowProfileDialog
    {
        get => _config.Data.ShowProfileDialog;
        set => _config.Update(data => data.ShowProfileDialog = value);
    }

    /// <summary>
    ///     There have any value in the collection <c>true</c>; otherwise <c>false</c>
    /// </summary>
    public static bool Any()
    {
        return _profiles.Any();
    }

    /// <summary>
    ///     Called after Profiles are changed
    /// </summary>
    private static void Profiles_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        var snapshot = _profiles.ToList();
        try
        {
            _lastProfilesSaveSucceeded = _config.TryUpdate(data => data.Profiles = snapshot);
        }
        catch
        {
            _lastProfilesSaveSucceeded = false;
        }
    }

    /// <summary>
    ///     Set selected profile
    /// </summary>
    /// <param name="profile">The profile</param>
    public static bool SetSelectedProfile(string profile)
    {
        if (!_profiles.Any(p => p.Equals(profile, StringComparison.InvariantCultureIgnoreCase)))
            return false;

        if (InstanceRuntimeContext.IsIsolated)
        {
            _sessionProfileOverride = profile;
            return true;
        }

        _config.Update(data => data.SelectedProfile = profile);

        return true;
    }

    /// <summary>
    /// Attempts profile selection and reloads the persisted profile index after a save failure.
    /// </summary>
    public static bool TrySetSelectedProfile(string profile)
    {
        if (!_profiles.Any(p => p.Equals(profile, StringComparison.InvariantCultureIgnoreCase)))
            return false;
        if (InstanceRuntimeContext.IsIsolated)
            return OverrideSelectedProfile(profile);

        try
        {
            return _config.TryUpdate(data => data.SelectedProfile = profile);
        }
        catch
        {
            try
            {
                _config.Load();
            }
            catch { }
            return false;
        }
    }

    /// <summary>
    /// Attempts to save the startup profile-dialog preference and restores persisted state on failure.
    /// </summary>
    public static bool TrySetShowProfileDialog(bool value)
    {
        try
        {
            return _config.TryUpdate(data => data.ShowProfileDialog = value);
        }
        catch
        {
            try
            {
                _config.Load();
            }
            catch { }
            return false;
        }
    }

    /// <summary>
    ///     Is profile exists <c>true</c>; otherwise <c>false</c>
    /// </summary>
    /// <param name="profile">The profile</param>
    public static bool ProfileExists(string profile)
    {
        return _profiles.Any(p => p.Equals(profile, StringComparison.InvariantCultureIgnoreCase));
    }

    /// <summary>
    ///     Create new profile
    /// </summary>
    /// <param name="profile">The profile</param>
    /// <param name="useAsBase">Use as base <c>true</c>; otherwise <c>false</c></param>
    /// <returns>Is created <c>true</c>; otherwise <c>false</c></returns>
    public static bool Add(string profile, bool useAsBase = false)
    {
        if (!IsValidProfileName(profile))
            return false;

        string[] reservedNames = { "Profiles", "Default", "Settings" };

        if (reservedNames.Any(n => n.Equals(profile, StringComparison.InvariantCultureIgnoreCase)))
            return false;

        if (ProfileExists(profile))
        {
            SetSelectedProfile(profile);
            return true;
        }

        _profiles.Add(profile);

        if (useAsBase)
            CopyOldProfileData(profile);

        var newProfileDirectory = GetProfileDirectory(profile);
        if (!Directory.Exists(newProfileDirectory))
            Directory.CreateDirectory(newProfileDirectory);

        SetSelectedProfile(profile);

        return true;
    }

    /// <summary>
    ///     Creates a profile without making it the active profile. This supports callers that need
    ///     an explicit, separate selection/apply step while preserving the existing Add behavior.
    /// </summary>
    public static bool CreateUnselected(string profile, bool useAsBase = false)
    {
        if (!IsValidProfileName(profile))
            return false;

        string[] reservedNames = { "Profiles", "Default", "Settings" };
        if (reservedNames.Any(n => n.Equals(profile, StringComparison.InvariantCultureIgnoreCase)))
            return false;

        if (ProfileExists(profile))
            return false;

        var newProfileDirectory = GetProfileDirectory(profile);
        var createdDirectory = !Directory.Exists(newProfileDirectory);
        try
        {
            if (createdDirectory)
                Directory.CreateDirectory(newProfileDirectory);
            if (useAsBase)
                CopyOldProfileData(profile);
            _lastProfilesSaveSucceeded = true;
            _profiles.Add(profile);
            if (!_lastProfilesSaveSucceeded)
            {
                _profiles.Remove(profile);
                if (
                    createdDirectory
                    && Directory.Exists(newProfileDirectory)
                    && !Directory.EnumerateFileSystemEntries(newProfileDirectory).Any()
                )
                    Directory.Delete(newProfileDirectory);
                return false;
            }
            return true;
        }
        catch
        {
            if (_profiles.Contains(profile))
            {
                try
                {
                    _profiles.Remove(profile);
                }
                catch { }
            }
            if (
                createdDirectory
                && Directory.Exists(newProfileDirectory)
                && !Directory.EnumerateFileSystemEntries(newProfileDirectory).Any()
            )
                Directory.Delete(newProfileDirectory);
            throw;
        }
    }

    /// <summary>
    ///     Remove the profile
    /// </summary>
    /// <param name="profile">The profile</param>
    /// <returns>Is removed <c>true</c>; otherwise <c>false</c></returns>
    public static bool Remove(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile) || profile.Equals("Default", StringComparison.OrdinalIgnoreCase))
            return false;

        var removed = _profiles.Remove(profile);
        if (removed && string.Equals(_config.Data.SelectedProfile, profile, StringComparison.OrdinalIgnoreCase))
            _config.Update(data => data.SelectedProfile = "Default");

        return removed;
    }

    /// <summary>
    /// Removes an inactive profile-list entry only when the updated profile index is persisted.
    /// User data is intentionally retained.
    /// </summary>
    public static bool TryRemoveUnselected(string profile)
    {
        if (
            string.IsNullOrWhiteSpace(profile)
            || profile.Equals("Default", StringComparison.OrdinalIgnoreCase)
            || profile.Equals(SelectedProfile, StringComparison.OrdinalIgnoreCase)
        )
            return false;

        var existing = _profiles.FirstOrDefault(p => p.Equals(profile, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
            return false;

        _lastProfilesSaveSucceeded = true;
        if (!_profiles.Remove(existing))
            return false;
        if (_lastProfilesSaveSucceeded)
            return true;

        _profiles.Add(existing);
        return false;
    }

    /// <summary>
    ///     Copies the old profile data to the new profile.
    /// </summary>
    /// <param name="profile">Name of the profile.</param>
    private static void CopyOldProfileData(string profile)
    {
        try
        {
            var oldProfileFilePath = GetProfileFile(SelectedProfile);
            var newProfileFilePath = GetProfileFile(profile);
            var oldAutoLoginFile = Path.Combine(GetProfileDirectory(SelectedProfile), "autologin.data");
            var newAutoLoginFile = Path.Combine(GetProfileDirectory(profile), "autologin.data");

            if (File.Exists(oldProfileFilePath))
                File.Copy(oldProfileFilePath, newProfileFilePath);

            if (File.Exists(oldAutoLoginFile))
                File.Copy(oldAutoLoginFile, newAutoLoginFile);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not copy old profile data to the new profile: {ex.Message}");
        }
    }

    /// <summary>
    ///     Get profile config file name
    /// </summary>
    /// <returns></returns>
    public static string GetProfileConfigFileName()
    {
        return Path.Combine(Kernel.BasePath, "User", "Profiles.json");
    }

    public static bool IsValidProfileName(string profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName))
            return false;

        var trimmed = profileName.Trim();
        if (trimmed != profileName || trimmed is "." or "..")
            return false;

        if (trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains(Path.AltDirectorySeparatorChar))
            return false;

        return trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    public static string SanitizeFileSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "Unknown";

        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(
            value
                .Select(c =>
                    c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar || invalid.Contains(c)
                        ? '_'
                        : c
                )
                .ToArray()
        ).Trim();

        return sanitized is "" or "." or ".." ? "Unknown" : sanitized;
    }

    private static string ResolveUserChildPath(string relativeName, string parameterName)
    {
        var userRoot = Path.GetFullPath(Path.Combine(Kernel.BasePath, "User"));
        var candidate = Path.GetFullPath(Path.Combine(userRoot, relativeName));
        var userRootWithSeparator = userRoot.EndsWith(Path.DirectorySeparatorChar)
            ? userRoot
            : userRoot + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(userRootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Invalid profile path.", parameterName);

        return candidate;
    }

    public static string GetProfileFile(string profileName)
    {
        if (!IsValidProfileName(profileName))
            throw new ArgumentException($"Invalid profile name '{profileName}'.", nameof(profileName));

        return ResolveUserChildPath($"{profileName}.json", nameof(profileName));
    }

    public static string GetProfileDirectory(string profileName)
    {
        if (!IsValidProfileName(profileName))
            throw new ArgumentException($"Invalid profile name '{profileName}'.", nameof(profileName));

        return ResolveUserChildPath(profileName, nameof(profileName));
    }

    private static void MigrateOldProfiles()
    {
        var oldPath = Path.Combine(Kernel.BasePath, "User", "Profiles.rs");
        if (!File.Exists(oldPath))
            return;

        try
        {
            foreach (var line in File.ReadAllLines(oldPath))
            {
                if (string.IsNullOrWhiteSpace(line) || !line.Contains('{'))
                    continue;

                var parts = line.Split('{', 2);
                if (parts.Length < 2)
                    continue;

                var key = parts[0].Trim();
                var value = parts[1].TrimEnd('}').Trim();
                if (key == "RSBot.Profiles" && !string.IsNullOrEmpty(value))
                {
                    var migrated = value
                        .Split('|', StringSplitOptions.RemoveEmptyEntries)
                        .Where(IsValidProfileName)
                        .ToList();
                    if (migrated.Count > 0)
                        _config.Data.Profiles = migrated;
                }
                else if (key == "RSBot.SelectedProfile" && IsValidProfileName(value))
                    _config.Data.SelectedProfile = value;
                else if (key == "RSBot.ShowProfileDialog" && bool.TryParse(value, out var show))
                    _config.Data.ShowProfileDialog = show;
            }

            _config.Save();
        }
        catch (Exception ex)
        {
            Log.Warn($"[ProfileManager] Error migrating old profiles: {ex.Message}");
        }
    }

    public class ProfileConfig
    {
        public List<string> Profiles { get; set; } = ["Default"];
        public string SelectedProfile { get; set; } = "Default";
        public bool ShowProfileDialog { get; set; } = false;
    }
}
