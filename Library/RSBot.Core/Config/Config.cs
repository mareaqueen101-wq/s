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
    /// </summary>
    public void Load()
    {
        lock (_syncRoot)
        {
            ConfigFileLock.WithFileLock(_path, LoadInternal);
        }
    }

    /// <summary>
    ///     Saves the specified file atomically with in-process and cross-process locking.
    /// </summary>
    public void Save()
    {
        Save(ConfigFileLock.DefaultTimeoutMs);
    }

    /// <summary>
    ///     Saves the specified file atomically with a bounded cross-process lock wait.
    /// </summary>
    public void Save(int lockTimeoutMs)
    {
        lock (_syncRoot)
        {
            ConfigFileLock.WithFileLock(_path, () => SaveInternal(), lockTimeoutMs);
        }
    }

    /// <summary>
    /// Saves current data and reports atomic-write failure, reloading the last persisted state on failure.
    /// </summary>
    public bool TrySave(int lockTimeoutMs = ConfigFileLock.DefaultTimeoutMs)
    {
        lock (_syncRoot)
        {
            var persisted = false;
            try
            {
                ConfigFileLock.WithFileLock(
                    _path,
                    () =>
                    {
                        persisted = SaveInternal();
                        if (!persisted)
                            LoadInternal();
                    },
                    lockTimeoutMs
                );
            }
            catch
            {
                try
                {
                    ConfigFileLock.WithFileLock(_path, LoadInternal, lockTimeoutMs);
                }
                catch { }
                return false;
            }
            return persisted;
        }
    }

    /// <summary>
    ///     Reloads the latest persisted state under a cross-process lock, applies <paramref name="mutate" />,
    ///     and writes the result atomically so concurrent processes cannot overwrite unrelated fields.
    /// </summary>
    public void Update(Action<T> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_syncRoot)
        {
            ConfigFileLock.WithFileLock(
                _path,
                () =>
                {
                    LoadInternal();
                    mutate(Data);
                    SaveInternal();
                }
            );
        }
    }

    /// <summary>
    /// Reloads, updates, and persists data, returning false when the atomic file write fails.
    /// Restores the in-memory data from disk after a failed write.
    /// </summary>
    public bool TryUpdate(Action<T> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_syncRoot)
        {
            var persisted = false;
            ConfigFileLock.WithFileLock(
                _path,
                () =>
                {
                    LoadInternal();
                    mutate(Data);
                    persisted = SaveInternal();
                    if (!persisted)
                        LoadInternal();
                }
            );
            return persisted;
        }
    }

    private void LoadInternal()
    {
        EnsureDirectoryExists();
        if (!File.Exists(_path))
        {
            Data = new T();
            SaveInternal();
            return;
        }

        try
        {
            var json = ConfigFileLock.ReadAllTextWithRetry(_path);
            if (string.IsNullOrWhiteSpace(json))
            {
                Data = new T();
                return;
            }

            Data = JsonConvert.DeserializeObject<T>(json, _jsonSettings) ?? new T();
        }
        catch (Exception ex)
        {
            Log.Debug($"[Config] Error loading config from '{_path}': {ex.Message}");
            BackupCorruptFile();
            Data = new T();
        }
    }

    private bool SaveInternal()
    {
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
            Log.Debug($"[Config] Error saving config to '{_path}': {ex.Message}");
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
