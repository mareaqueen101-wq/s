using System;
using System.IO;
using RSBot.Core.Components;
using Xunit;

namespace RSBot.Core.Tests;

public class ProfileManagerTests
{
    [Theory]
    [InlineData("Default")]
    [InlineData("Player_1")]
    [InlineData("Server-A 2026")]
    public void IsValidProfileName_AcceptsSafeNames(string profileName)
    {
        Assert.True(ProfileManager.IsValidProfileName(profileName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" LeadingSpace")]
    [InlineData("TrailingSpace ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("..\\escape")]
    [InlineData("../escape")]
    [InlineData("nested/profile")]
    [InlineData("nested\\profile")]
    [InlineData("bad:name")]
    [InlineData("bad*name")]
    [InlineData("bad?name")]
    public void IsValidProfileName_RejectsTraversalAndInvalidNames(string profileName)
    {
        Assert.False(ProfileManager.IsValidProfileName(profileName));
    }

    [Theory]
    [InlineData(null, "Unknown")]
    [InlineData("", "Unknown")]
    [InlineData("   ", "Unknown")]
    [InlineData(".", "Unknown")]
    [InlineData("..", "Unknown")]
    [InlineData("HeroName", "HeroName")]
    [InlineData("a/b\\c", "a_b_c")]
    [InlineData("srv:ch*1", "srv_ch_1")]
    public void SanitizeFileSegment_ReplacesUnsafeCharacters(string input, string expected)
    {
        Assert.Equal(expected, ProfileManager.SanitizeFileSegment(input));
    }

    [Fact]
    public void GetProfileFile_ReturnsPathUnderUserDirectory()
    {
        var userRoot = Path.GetFullPath(Path.Combine(Kernel.BasePath, "User"));
        var separator = Path.DirectorySeparatorChar;
        var userRootWithSep = userRoot.EndsWith(separator) ? userRoot : userRoot + separator;

        var profileFile = ProfileManager.GetProfileFile("UnitTestProfile");
        var profileDir = ProfileManager.GetProfileDirectory("UnitTestProfile");

        Assert.StartsWith(userRootWithSep, Path.GetFullPath(profileFile), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(userRootWithSep, Path.GetFullPath(profileDir), StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("UnitTestProfile.json", profileFile, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("UnitTestProfile", profileDir, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("..\\outside")]
    [InlineData("../outside")]
    [InlineData("a/b")]
    [InlineData("")]
    public void GetProfilePaths_ThrowForInvalidNames(string invalidName)
    {
        Assert.Throws<ArgumentException>(() => ProfileManager.GetProfileFile(invalidName));
        Assert.Throws<ArgumentException>(() => ProfileManager.GetProfileDirectory(invalidName));
    }

    [Fact]
    public void CreateUnselected_AddsProfileWithoutChangingCurrentSelection()
    {
        var selected = ProfileManager.SelectedProfile;
        var name = $"BridgeCreate_{Guid.NewGuid():N}";
        var directory = ProfileManager.GetProfileDirectory(name);
        var file = ProfileManager.GetProfileFile(name);

        try
        {
            Assert.True(ProfileManager.CreateUnselected(name));
            Assert.True(ProfileManager.ProfileExists(name));
            Assert.Equal(selected, ProfileManager.SelectedProfile);
            Assert.False(ProfileManager.CreateUnselected(name));
        }
        finally
        {
            ProfileManager.Remove(name);
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            if (File.Exists(file))
                File.Delete(file);
        }
    }

    [Fact]
    public void Add_ReturnsFalseForInvalidProfileName()
    {
        Assert.False(ProfileManager.Add("..\\evil"));
        Assert.False(ProfileManager.Add(" "));
        Assert.False(ProfileManager.Add(".."));
    }
}
