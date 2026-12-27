using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;

namespace RSBot.Bridge;

internal sealed class BridgeManifest
{
    public string PipeName { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public int ProtocolVersion { get; set; }
    public long ProcessStartTimeUtcTicks { get; set; }
}

internal sealed class BridgeManifestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _directory;
    private string _manifestPath;

    public BridgeManifestStore()
        : this(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OasisBot",
                "bridge"
            )
        ) { }

    internal BridgeManifestStore(string directory)
    {
        _directory = directory ?? throw new ArgumentNullException(nameof(directory));
    }

    public void PrepareAndWrite(BridgeManifest manifest)
    {
        Directory.CreateDirectory(_directory);
        RestrictPathToCurrentUser(_directory, isDirectory: true);
        RemoveStaleManifests();

        var nonce = Guid.NewGuid().ToString("N");
        _manifestPath = Path.Combine(_directory, $"bridge-{manifest.ProcessId}-{nonce}.json");
        var pendingPath = Path.Combine(
            _directory,
            $"bridge-{manifest.ProcessId}-{manifest.ProcessStartTimeUtcTicks}-{nonce}.pending"
        );

        try
        {
            var contents = JsonSerializer.Serialize(manifest, JsonOptions);
            using (var stream = new FileStream(pendingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
                writer.Write(contents);

            RestrictPathToCurrentUser(pendingPath, isDirectory: false);
            File.Move(pendingPath, _manifestPath);
            RestrictPathToCurrentUser(_manifestPath, isDirectory: false);
        }
        catch
        {
            TryDelete(pendingPath);
            TryDelete(_manifestPath);
            _manifestPath = null;
            throw;
        }
    }

    public void Delete()
    {
        if (string.IsNullOrEmpty(_manifestPath))
            return;

        TryDelete(_manifestPath);
        _manifestPath = null;
    }

    private void RemoveStaleManifests()
    {
        foreach (var path in Directory.EnumerateFiles(_directory, "bridge-*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var manifest = JsonSerializer.Deserialize<BridgeManifest>(File.ReadAllText(path), JsonOptions);
                if (manifest == null || manifest.ProcessId <= 0 || manifest.ProcessStartTimeUtcTicks <= 0)
                {
                    TryDelete(path);
                    continue;
                }

                if (IsSameProcessRunning(manifest.ProcessId, manifest.ProcessStartTimeUtcTicks) == false)
                    TryDelete(path);
            }
            catch (IOException)
            {
                TryDelete(path);
            }
            catch (UnauthorizedAccessException)
            {
                // Leave inaccessible entries untouched; do not guess whether their process is alive.
            }
            catch (JsonException)
            {
                TryDelete(path);
            }
        }

        foreach (var path in Directory.EnumerateFiles(_directory, "bridge-*.pending", SearchOption.TopDirectoryOnly))
        {
            var parts = Path.GetFileNameWithoutExtension(path).Split('-');
            if (
                parts.Length != 4
                || !int.TryParse(parts[1], out var processId)
                || !long.TryParse(parts[2], out var startTicks)
            )
            {
                TryDelete(path);
                continue;
            }

            if (IsSameProcessRunning(processId, startTicks) == false)
                TryDelete(path);
        }
    }

    private static bool? IsSameProcessRunning(int processId, long processStartTimeUtcTicks)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == processStartTimeUtcTicks;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void RestrictPathToCurrentUser(string path, bool isDirectory)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value;
        if (string.IsNullOrWhiteSpace(sid))
            throw new InvalidOperationException("Could not determine the current Windows user SID.");

        var inheritanceFlags = isDirectory ? "OICI" : string.Empty;
        var sddl = $"D:P(A;{inheritanceFlags};FA;;;{sid})";

        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out var descriptor, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the bridge access descriptor.");

        try
        {
            if (!GetSecurityDescriptorDacl(descriptor, out var daclPresent, out var dacl, out _) || !daclPresent)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read the bridge access descriptor.");

            const uint daclSecurityInformation = 0x00000004;
            const uint protectedDaclSecurityInformation = 0x80000000;
            const uint fileObject = 1;
            var result = SetNamedSecurityInfo(
                path,
                fileObject,
                daclSecurityInformation | protectedDaclSecurityInformation,
                IntPtr.Zero,
                IntPtr.Zero,
                dacl,
                IntPtr.Zero
            );
            if (result != 0)
                throw new Win32Exception((int)result, "Could not restrict bridge file access to the current user.");
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string stringSecurityDescriptor,
        uint stringSDRevision,
        out IntPtr securityDescriptor,
        out uint securityDescriptorSize
    );

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSecurityDescriptorDacl(
        IntPtr securityDescriptor,
        [MarshalAs(UnmanagedType.Bool)] out bool daclPresent,
        out IntPtr dacl,
        [MarshalAs(UnmanagedType.Bool)] out bool daclDefaulted
    );

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint SetNamedSecurityInfo(
        string objectName,
        uint objectType,
        uint securityInformation,
        IntPtr owner,
        IntPtr group,
        IntPtr dacl,
        IntPtr sacl
    );

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr memory);
}
