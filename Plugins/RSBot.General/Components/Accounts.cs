using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network.Protocol;
using RSBot.General.Models;

namespace RSBot.General.Components;

internal class Accounts
{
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
        try
        {
            EnsureDirectoryExists();

            SavedAccounts = new List<Account>();

            if (!File.Exists(_filePath))
                return;

            var buffer = ConfigFileLock.WithFileLock(
                _filePath,
                () => File.Exists(_filePath) ? ConfigFileLock.ReadAllBytesWithRetry(_filePath) : Array.Empty<byte>()
            );
            if (buffer.Length == 0)
                return;

            //Decode credentials
            var blowfish = new Blowfish();
            buffer = blowfish.Decode(buffer);
            if (buffer == null)
            {
                Log.Error($"[Accounts] Saved account data is corrupted or invalid length: '{_filePath}'.");
                return;
            }

            var serialized = Encoding.UTF8.GetString(buffer).Trim('\0');

            SavedAccounts = JsonSerializer.Deserialize<List<Account>>(serialized) ?? new List<Account>(4);
        }
        catch (Exception ex)
        {
            Log.NotifyLang("FileNotFound", _filePath);
            Log.Fatal(ex);
        }
    }

    /// <summary>
    ///     Saves this instance.
    /// </summary>
    public static void Save()
    {
        EnsureDirectoryExists();

        if (SavedAccounts == null)
            return;

        string tempPath = null;
        try
        {
            //Encode user credentials
            var buffer = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(SavedAccounts));

            //Maybe add some password protection and use blowfish.initialize(password)
            var blowfish = new Blowfish();
            buffer = blowfish.Encode(buffer);
            if (buffer == null)
                return;

            ConfigFileLock.WithFileLock(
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
}
