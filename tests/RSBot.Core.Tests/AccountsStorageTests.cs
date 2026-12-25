using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RSBot.Core.Network.Protocol;
using RSBot.General.Components;
using RSBot.General.Models;
using Xunit;

namespace RSBot.Core.Tests;

// SEC-01: stored game accounts must use a real key (DPAPI), migrate legacy zero-key files,
// and never be replaced by an empty list after a failed load. All passwords here are fake fixtures.
public class AccountsStorageTests : IDisposable
{
    private static readonly byte[] FormatMarker = { (byte)'O', (byte)'A', (byte)'S', (byte)'2' };

    private readonly string _directory;
    private readonly string _path;

    public AccountsStorageTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "OasisBotAccountsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "autologin.data");
        Accounts.FilePathOverride = _path;
    }

    public void Dispose()
    {
        Accounts.FilePathOverride = null;
        Accounts.SavedAccounts = null;

        if (!Directory.Exists(_directory))
            return;

        foreach (var file in Directory.GetFiles(_directory))
            File.SetAttributes(file, FileAttributes.Normal);

        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void Save_AfterFailedLoad_RetriesLoadAndKeepsAccountsAddedMeanwhile()
    {
        Accounts.Load();
        Accounts.SavedAccounts = SampleAccounts("fake-pw-1");
        Accounts.Save();

        using (new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Accounts.Load();
        }

        Accounts.SavedAccounts.Add(new Account { Username = "fake-added", Password = "fake-pw-2" });
        Accounts.Save();

        Accounts.Load();
        var names = Accounts.SavedAccounts.Select(account => account.Username).ToList();
        Assert.Contains("fake-user", names);
        Assert.Contains("fake-added", names);
    }

    private static List<Account> SampleAccounts(string password)
    {
        return new List<Account>
        {
            new Account { Username = "fake-user", Password = password },
        };
    }

    // Byte-for-byte what the legacy Save() wrote: zero-key Blowfish over the UTF-8 JSON.
    private static byte[] LegacyFileBytes(List<Account> accounts)
    {
        var json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(accounts));
        return new Blowfish().Encode(json);
    }

    [Fact]
    public void Save_WritesVersionedProtectedBlob_WithoutPlaintext()
    {
        Accounts.Load();
        Accounts.SavedAccounts = SampleAccounts("fixture-pass-123");
        Accounts.Save();

        var bytes = File.ReadAllBytes(_path);
        Assert.Equal(FormatMarker, bytes.Take(4).ToArray());
        Assert.DoesNotContain("fixture-pass-123", Encoding.UTF8.GetString(bytes));

        Accounts.SavedAccounts = null;
        Accounts.Load();
        Assert.Equal("fixture-pass-123", Accounts.SavedAccounts.Single().Password);
    }

    [Fact]
    public void Load_LegacyZeroKeyFile_LoadsAndMigratesToProtectedFormat()
    {
        File.WriteAllBytes(_path, LegacyFileBytes(SampleAccounts("legacy-fixture-pass")));

        Accounts.Load();

        Assert.Equal("legacy-fixture-pass", Accounts.SavedAccounts.Single().Password);
        Assert.Equal(FormatMarker, File.ReadAllBytes(_path).Take(4).ToArray());

        Accounts.SavedAccounts = null;
        Accounts.Load();
        Assert.Equal("legacy-fixture-pass", Accounts.SavedAccounts.Single().Password);
    }

    [Fact]
    public void Load_TamperedProtectedBlob_ReturnsEmptyList_AndSaveDoesNotOverwriteFile()
    {
        var tampered = FormatMarker.Concat(Enumerable.Repeat((byte)0x11, 64)).ToArray();
        File.WriteAllBytes(_path, tampered);

        Accounts.Load();
        Assert.Empty(Accounts.SavedAccounts);

        Accounts.SavedAccounts.Add(new Account { Username = "fake-new", Password = "fake-new-pass" });
        Accounts.Save();

        Assert.Equal(tampered, File.ReadAllBytes(_path));
    }

    [Fact]
    public void Load_CorruptLegacyFile_ReturnsEmptyList_AndSaveDoesNotOverwriteFile()
    {
        var junk = Enumerable.Repeat((byte)0x5A, 13).ToArray();
        File.WriteAllBytes(_path, junk);

        Accounts.Load();
        Assert.Empty(Accounts.SavedAccounts);

        Accounts.SavedAccounts.Add(new Account { Username = "fake-new", Password = "fake-new-pass" });
        Accounts.Save();

        Assert.Equal(junk, File.ReadAllBytes(_path));
    }

    [Fact]
    public void Migration_WhenProtectedWriteFails_KeepsLegacyFileIntact()
    {
        var legacy = LegacyFileBytes(SampleAccounts("legacy-fixture-pass"));
        File.WriteAllBytes(_path, legacy);
        File.SetAttributes(_path, FileAttributes.ReadOnly);

        Accounts.Load();

        Assert.Equal("legacy-fixture-pass", Accounts.SavedAccounts.Single().Password);
        Assert.Equal(legacy, File.ReadAllBytes(_path));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }
}
