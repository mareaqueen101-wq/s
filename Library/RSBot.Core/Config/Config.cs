using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace RSBot.Core;

public class Config<T>
    where T : class, new()
{
    private readonly object _syncRoot = new();

    /// <summary>
    ///     Gets the path.
    /// </summary>
    private readonly string _path;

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
        _path = file;
        EnsureDirectoryExists();
    }

    /// <summary>
    ///     Loads the specified file.
    /// </summary>
    public void Load()
    {
        lock (_syncRoot)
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
                var json = File.ReadAllText(_path);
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
    }

    /// <summary>
    ///     Saves the specified file.
    /// </summary>
    public void Save()
    {
        lock (_syncRoot)
        {
            SaveInternal();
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

            File.Move(tempPath, _path, overwrite: true);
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
