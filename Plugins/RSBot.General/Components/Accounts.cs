using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network.Protocol;
using RSBot.General.Models;

namespace RSBot.General.Components;

internal class Accounts
{
    // Format marker for the protected store: "OAS2" followed by a DPAPI (CurrentUser) blob.
    // Files without the marker are legacy zero-key Blowfish blobs and are migrated on the first successful load.
    private static readonly byte[] FormatMarker = { (byte)'O', (byte)'A', (byte)'S', (byte)'2' };

    // True only after a load that read the file successfully (or found no file).
    // Save() refuses to run otherwise, so an unreadable store is never replaced with an empty list.
    private static bool _loadSucceeded;

    /// <summary>
    ///     Gets or sets the saved accounts.
    /// </summary>
    /// <value>
    ///     The saved accounts.
    /// </value>
    public static List<Account> SavedAccounts { get; set; }

    /// <summary>
    ///     Gets or sets the joined account.
    /// </summary>
    public static Account Joined { get; set; }

    /// <summary>
    ///     Overrides the data file path. Used by regression tests only; null means the selected profile directory.
    /// </summary>
    internal static string FilePathOverride { get; set; }

    /// <summary>
    ///     Get the data file path
    /// </summary>
    private static string _filePath =>
        FilePathOverride
        ?? Path.Combine(ProfileManager.GetProfileDirectory(ProfileManager.SelectedProfile), "autologin.data");

    /// <summary>
    ///     Check the saving directory
    /// </summary>
    /// <returns></returns>
    private static void EnsureDirectoryExists()
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
    }

    /// <summary>
    ///     Loads this instance.
    /// </summary>
    public static void Load()
    {
        _loadSucceeded = false;

        try
        {
            EnsureDirectoryExists();

            SavedAccounts = new List<Account>();

            if (!File.Exists(_filePath))
            {
                _loadSucceeded = true;
                return;
            }

            var readLocked = ConfigFileLock.TryWithFileLock(
                _filePath,
                () => File.Exists(_filePath) ? ConfigFileLock.ReadAllBytesWithRetry(_filePath) : Array.Empty<byte>(),
                out var buffer
            );
            if (!readLocked)
            {
                Log.Error($"[Accounts] Could not read '{_filePath}' (locked by another process); saving is disabled.");
                return;
            }

            if (buffer.Length == 0)
            {
                _loadSucceeded = true;
                return;
            }

            var isProtected = HasFormatMarker(buffer);
            var plain = isProtected ? UnprotectAccounts(buffer) : DecodeLegacyAccounts(buffer);
            if (plain == null)
            {
                Log.Error($"[Accounts] Saved account data is corrupted or invalid length: '{_filePath}'.");
                return;
            }

            var serialized = Encoding.UTF8.GetString(plain).Trim('\0');

            SavedAccounts = JsonSerializer.Deserialize<List<Account>>(serialized) ?? new List<Account>(4);
            _loadSucceeded = true;

            // One-time migration. Save() writes a temp file and replaces the original only after the write
            // succeeds, so a failed migration leaves the legacy file untouched.
            if (!isProtected)
                Save();
        }
        catch (CryptographicException ex)
        {
            SavedAccounts = new List<Account>();
            Log.Error($"[Accounts] Cannot decrypt '{_filePath}'; saving is disabled: {ex.Message}");
        }
        catch (Exception ex)
        {
            Log.NotifyLang("FileNotFound", _filePath);
            Log.Fatal(ex);
        }
    }

    /// <summary>
    ///     After a failed load, re-reads the file and merges the in-memory accounts into it, so a brief lock does not
    ///     block saving until restart and accounts added meanwhile are kept. Same-username entries keep the in-memory
    ///     value.
    /// </summary>
    private static bool TryReloadBeforeSave()
    {
        var pending = SavedAccounts ?? new List<Account>();
        Load();
        if (!_loadSucceeded)
        {
            SavedAccounts = pending;
            return false;
        }

        var merged = SavedAccounts.Where(disk => pending.All(entry => entry.Username != disk.Username)).ToList();
        merged.AddRange(pending);
        SavedAccounts = merged;
        return true;
    }

    /// <summary>
    ///     Saves this instance.
    /// </summary>
    public static void Save()
    {
        EnsureDirectoryExists();

        if (SavedAccounts == null)
            return;

        if (!_loadSucceeded && !TryReloadBeforeSave())
        {
            Log.Error($"[Accounts] Save refused: '{_filePath}' was not loaded and must not be overwritten.");
            return;
        }

        string tempPath = null;
        try
        {
            var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(SavedAccounts));
            var protectedBlob = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            var buffer = FormatMarker.Concat(protectedBlob).ToArray();

            var written = ConfigFileLock.WithFileLock(
                _filePath,
                () =>
                {
                    tempPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(buffer, 0, buffer.Length);
                        stream.Flush(flushToDisk: true);
                    }

                    ConfigFileLock.MoveWithRetry(tempPath, _filePath);
                    tempPath = null;
                }
            );
            if (!written)
            {
                Log.Error($"[Accounts] Accounts not saved to '{_filePath}': the file lock was not acquired.");
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[Accounts] Failed to save accounts to '{_filePath}': {ex.Message}");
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

    private static bool HasFormatMarker(byte[] buffer)
    {
        return buffer.Length >= FormatMarker.Length && buffer.Take(FormatMarker.Length).SequenceEqual(FormatMarker);
    }

    private static byte[] UnprotectAccounts(byte[] buffer)
    {
        var blob = buffer.Skip(FormatMarker.Length).ToArray();
        return ProtectedData.Unprotect(blob, null, DataProtectionScope.CurrentUser);
    }

    // LEGACY: zero-key Blowfish blob written by earlier versions. Read-only; remove after two releases.
    private static byte[] DecodeLegacyAccounts(byte[] buffer)
    {
        var blowfish = new Blowfish();
        return blowfish.Decode(buffer);
    }
}
