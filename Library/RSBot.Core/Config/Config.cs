using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace RSBot.Core;

public class Config<T>
    where T : class, new()
{
    private const int CrossProcessLockTimeoutMs = 5000;
    private const int IoRetryCount = 3;
    private const int IoRetryDelayMs = 50;

    private readonly object _syncRoot = new();

    /// <summary>
    ///     Gets the path.
    /// </summary>
    private readonly string _path;

    private readonly string _mutexName;

    public string FilePath => _path;

    public T Data { get; set; } = new();

    /// <summary>
    ///     The JSON settings for serialization and deserialization
    /// </summary>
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
        _mutexName = BuildMutexName(_path);
        EnsureDirectoryExists();
    }

    /// <summary>
    ///     Loads the specified file with in-process and cross-process locking.
    /// </summary>
    public void Load()
    {
        lock (_syncRoot)
        {
            WithCrossProcessLock(LoadInternal);
        }
    }

    /// <summary>
    ///     Saves the specified file atomically with in-process and cross-process locking.
    /// </summary>
    public void Save()
    {
        lock (_syncRoot)
        {
            WithCrossProcessLock(SaveInternal);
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
            WithCrossProcessLock(() =>
            {
                LoadInternal();
                mutate(Data);
                SaveInternal();
            });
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
            var json = ReadTextWithRetry(_path);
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

    private void SaveInternal()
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

            MoveWithRetry(tempPath, _path);
            tempPath = null;
        }
        catch (Exception ex)
        {
            Log.Debug($"[Config] Error saving config to '{_path}': {ex.Message}");
        }
        finally
        {
            if (tempPath != null && File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temporary config file.
                }
            }
        }
    }

    private void WithCrossProcessLock(Action action)
    {
        Mutex mutex = null;
        var acquired = false;
        try
        {
            try
            {
                mutex = new Mutex(initiallyOwned: false, _mutexName);
                acquired = mutex.WaitOne(CrossProcessLockTimeoutMs);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }
            catch (Exception ex)
            {
                Log.Debug($"[Config] Cross-process mutex unavailable for '{_path}': {ex.Message}");
            }

            if (mutex != null && !acquired)
                Log.Debug($"[Config] Timed out waiting for config lock on '{_path}'; proceeding safely.");

            action();
        }
        finally
        {
            if (acquired && mutex != null)
            {
                try
                {
                    mutex.ReleaseMutex();
                }
                catch (ApplicationException) { }
            }

            mutex?.Dispose();
        }
    }

    private static string ReadTextWithRetry(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) when (attempt < IoRetryCount)
            {
                Thread.Sleep(IoRetryDelayMs * attempt);
            }
        }
    }

    private static void MoveWithRetry(string sourcePath, string destinationPath)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(sourcePath, destinationPath, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < IoRetryCount)
            {
                Thread.Sleep(IoRetryDelayMs * attempt);
            }
        }
    }

    private static string BuildMutexName(string fullPath)
    {
        var normalized = fullPath.ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var hex = Convert.ToHexString(hash)[..16];
        return $@"Local\OasisBot_Cfg_{hex}";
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
