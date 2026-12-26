using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using RSBot.Core.Components;

namespace RSBot.Core;

public class Config<T>
    where T : class, new()
{
    private readonly object _syncRoot = new();
    private readonly string _path;

    // Set when the file could not be read (IO error, or the cross-process lock was not obtained).
    // While set, saves are refused so that a failed read can never be replaced by defaults or stale data.
    // Cleared by the next load that reads the file successfully.
    private bool _loadFailed;

    public string FilePath => _path;

    public T Data { get; set; } = new();

    private static readonly JsonSerializerSettings _jsonSettings = new()
    {
        Formatting = Formatting.Indented,
        ObjectCreationHandling = ObjectCreationHandling.Replace,
        Converters = { new StringEnumConverter() },
    };

    public Config(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        _path = Path.GetFullPath(file);
        EnsureDirectoryExists();
    }

    /// <summary>
    ///     Loads the specified file with in-process and cross-process locking.
    ///     If the lock is not obtained the file is not read, and saves are refused until a load succeeds.
    /// </summary>
    public void Load()
    {
        lock (_syncRoot)
        {
            if (!ConfigFileLock.WithFileLock(_path, LoadInternal))
            {
                _loadFailed = true;
            }
        }
    }

    /// <summary>
    ///     Saves the specified file atomically with in-process and cross-process locking.
    /// </summary>
    /// <returns>True only when the lock was obtained and the file was written.</returns>
    public bool Save()
    {
        return Save(ConfigFileLock.DefaultTimeoutMs);
    }

    /// <summary>
    ///     Saves the specified file atomically with a bounded cross-process lock wait.
    /// </summary>
    /// <returns>True only when the lock was obtained and the file was written. A timeout skips the write.</returns>
    public bool Save(int lockTimeoutMs)
    {
        lock (_syncRoot)
        {
            var saved = false;
            Action write = () => saved = SaveAfterFailedLoadCheck();
            var locked = ConfigFileLock.WithFileLock(_path, write, lockTimeoutMs);
            if (!locked)
            {
                Log.Error($"[Config] Save not written to '{_path}': the file lock was not acquired.");
            }

            return locked && saved;
        }
    }

    /// <summary>
    ///     Reloads the latest persisted state under a cross-process lock, applies <paramref name="mutate" />,
    ///     and writes the result atomically so concurrent processes cannot overwrite unrelated fields.
    /// </summary>
    /// <returns>True only when the lock was obtained, the file was read, and the result was written.</returns>
    public bool Update(Action<T> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_syncRoot)
        {
            var applied = false;
            Action reloadMutateSave = () =>
            {
                LoadInternal();
                mutate(Data);
                applied = SaveInternal();
            };

            var locked = ConfigFileLock.WithFileLock(_path, reloadMutateSave);
            if (!locked)
            {
                _loadFailed = true;
                Log.Error($"[Config] Update not applied to '{_path}': the file lock was not acquired.");
            }

            return locked && applied;
        }
    }

    private void LoadInternal()
    {
        EnsureDirectoryExists();
        if (!File.Exists(_path))
        {
            Data = new T();
            _loadFailed = false;
            SaveInternal();
            return;
        }

        try
        {
            var json = ConfigFileLock.ReadAllTextWithRetry(_path);
            _loadFailed = false;
            if (string.IsNullOrWhiteSpace(json))
            {
                Data = new T();
                return;
            }

            Data = JsonConvert.DeserializeObject<T>(json, _jsonSettings) ?? new T();
        }
        catch (JsonException ex)
        {
            // Invalid JSON: keep a copy for inspection and start from defaults.
            Log.Warn($"[Config] Corrupt config '{_path}' backed up and reset: {ex.Message}");
            BackupCorruptFile();
            Data = new T();
            _loadFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Transient or access failure: keep the current data and refuse saves until a load succeeds.
            Log.Warn($"[Config] Could not read '{_path}' ({ex.Message}); keeping current data and blocking saves.");
            _loadFailed = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"[Config] Error loading config from '{_path}' ({ex.Message}); backed up and reset.");
            BackupCorruptFile();
            Data = new T();
            _loadFailed = false;
        }
    }

    /// <returns>True only when the temp file was moved into place.</returns>
    /// <summary>
    ///     After a failed read, the next save re-reads the file instead of staying blocked until restart. The
    ///     in-memory data came from defaults, so this call is skipped: the next save writes the reloaded state.
    /// </summary>
    private bool SaveAfterFailedLoadCheck()
    {
        if (!_loadFailed)
            return SaveInternal();

        LoadInternal();
        if (_loadFailed)
            return false;

        Log.Warn(
            $"[Config] '{_path}' was read again after a failed read; this save was skipped and the next one will write."
        );
        return false;
    }

    private bool SaveInternal()
    {
        if (_loadFailed)
        {
            Log.Error($"[Config] Save refused for '{_path}': it could not be read, so it will not be overwritten.");
            return false;
        }

        string tempPath = null;
        try
        {
            EnsureDirectoryExists();
            var json = JsonConvert.SerializeObject(Data, _jsonSettings);
            tempPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            ConfigFileLock.MoveWithRetry(tempPath, _path);
            tempPath = null;
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"[Config] Failed to save config to '{_path}': {ex.Message}");
            return false;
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

    private void BackupCorruptFile()
    {
        try
        {
            var backupPath = _path + ".corrupt";
            File.Copy(_path, backupPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Debug($"[Config] Failed to back up corrupt config '{_path}': {ex.Message}");
        }
    }

    private void EnsureDirectoryExists()
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            Directory.CreateDirectory(directory);
    }
}
