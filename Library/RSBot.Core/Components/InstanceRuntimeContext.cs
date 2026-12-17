using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RSBot.Core.Components;

/// <summary>
/// Tracks optional per-instance isolation state for child OasisBot processes launched
/// with <c>--instance-id</c>. Standalone single-instance runs leave <see cref="IsIsolated" /> false.
/// </summary>
public static class InstanceRuntimeContext
{
    private static readonly object _sync = new();
    private static string _instanceId;
    private static string _userRootOverride;

    public static string InstanceId
    {
        get
        {
            lock (_sync)
                return _instanceId;
        }
    }

    public static bool IsIsolated
    {
        get
        {
            lock (_sync)
                return !string.IsNullOrWhiteSpace(_instanceId);
        }
    }

    public static void SetInstance(string instanceId, string userDirectory = null)
    {
        lock (_sync)
        {
            _instanceId = string.IsNullOrWhiteSpace(instanceId) ? null : ProfileManager.SanitizeFileSegment(instanceId);
            _userRootOverride = string.IsNullOrWhiteSpace(userDirectory) ? null : Path.GetFullPath(userDirectory);
        }
    }

    public static void Clear()
    {
        lock (_sync)
        {
            _instanceId = null;
            _userRootOverride = null;
        }
    }

    public static string GetInstanceRoot(string instanceId = null, string userDirectory = null)
    {
        string activeId;
        string activeUser;
        lock (_sync)
        {
            activeId = string.IsNullOrWhiteSpace(instanceId)
                ? _instanceId
                : ProfileManager.SanitizeFileSegment(instanceId);
            activeUser = string.IsNullOrWhiteSpace(userDirectory) ? _userRootOverride : Path.GetFullPath(userDirectory);
        }

        if (string.IsNullOrWhiteSpace(activeId))
            return null;

        var rootUser = string.IsNullOrWhiteSpace(activeUser) ? Path.Combine(Kernel.BasePath, "User") : activeUser;
        return Path.GetFullPath(Path.Combine(rootUser, "Instances", activeId));
    }

    public static string ResolveLogPath(params string[] relativeSegments)
    {
        var instanceRoot = GetInstanceRoot();
        var baseDir =
            instanceRoot != null ? Path.Combine(instanceRoot, "Logs") : Path.Combine(Kernel.BasePath, "User", "Logs");
        var parts = new string[relativeSegments.Length + 1];
        parts[0] = baseDir;
        Array.Copy(relativeSegments, 0, parts, 1, relativeSegments.Length);
        return Path.Combine(parts);
    }

    public static string ResolveBootErrorLogPath()
    {
        var instanceRoot = GetInstanceRoot();
        return instanceRoot != null
            ? Path.Combine(instanceRoot, "Logs", "boot-error.log")
            : Path.Combine(Kernel.BasePath, "Data", "Logs", "boot-error.log");
    }

    public static string ResolveTempDirectory()
    {
        var instanceRoot = GetInstanceRoot();
        return instanceRoot != null
            ? Path.Combine(instanceRoot, "Temp")
            : Path.Combine(Kernel.BasePath, "User", "Temp");
    }
}

/// <summary>
/// Shared deterministic cross-process file mutex and transient I/O retry helper reused by
/// Config&lt;T&gt;, CharacterConfigStore, Log, and Accounts persistence.
/// </summary>
public static class ConfigFileLock
{
    public const int DefaultTimeoutMs = 5000;
    public const int ShutdownTimeoutMs = 1500;
    public const int DefaultRetryCount = 3;
    public const int DefaultRetryDelayMs = 50;

    public static string BuildMutexName(string fullPath)
    {
        var normalized = Path.GetFullPath(fullPath).ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var hex = Convert.ToHexString(hash)[..16];
        return $@"Local\OasisBot_Cfg_{hex}";
    }

    public static void WithFileLock(string path, Action action, int timeoutMs = DefaultTimeoutMs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(action);

        Mutex mutex = null;
        var acquired = false;
        try
        {
            try
            {
                mutex = new Mutex(initiallyOwned: false, BuildMutexName(path));
                acquired = mutex.WaitOne(Math.Max(100, timeoutMs));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }
            catch (Exception ex)
            {
                Log.Debug($"[ConfigFileLock] Mutex unavailable for '{path}': {ex.Message}");
            }

            if (mutex != null && !acquired)
                Log.Debug($"[ConfigFileLock] Lock timeout for '{path}'; proceeding safely.");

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

    public static T WithFileLock<T>(string path, Func<T> func, int timeoutMs = DefaultTimeoutMs)
    {
        ArgumentNullException.ThrowIfNull(func);
        T result = default;
        Action action = () => result = func();
        WithFileLock(path, action, timeoutMs);
        return result;
    }

    public static string ReadAllTextWithRetry(string path, int retries = DefaultRetryCount)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) when (attempt < retries)
            {
                Thread.Sleep(DefaultRetryDelayMs * attempt);
            }
        }
    }

    public static byte[] ReadAllBytesWithRetry(string path, int retries = DefaultRetryCount)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (IOException) when (attempt < retries)
            {
                Thread.Sleep(DefaultRetryDelayMs * attempt);
            }
        }
    }

    public static void MoveWithRetry(string sourcePath, string destinationPath, int retries = DefaultRetryCount)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(sourcePath, destinationPath, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < retries)
            {
                Thread.Sleep(DefaultRetryDelayMs * attempt);
            }
        }
    }
}
