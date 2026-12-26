using System;
using System.Drawing;
using System.Linq;
using RSBot.Core.UI;
using Xunit;

namespace RSBot.Core.Tests;

public class UiDesignAndPerfTests
{
    [Fact]
    public void DarkAndLightPalettes_HaveAccessibleContrastAndOpaqueColors()
    {
        foreach (var palette in new[] { UiDesignTokens.Dark, UiDesignTokens.Light })
        {
            Assert.Equal(255, palette.AppBackground.A);
            Assert.Equal(255, palette.ContentBackground.A);
            Assert.Equal(255, palette.Surface.A);
            Assert.Equal(255, palette.TextPrimary.A);
            Assert.Equal(255, palette.PrimaryAccent.A);
            Assert.Equal(255, palette.Success.A);
            Assert.Equal(255, palette.Warning.A);
            Assert.Equal(255, palette.Error.A);
            Assert.Equal(255, palette.Info.A);
            Assert.Equal(255, palette.Danger.A);

            Assert.Equal(palette.IsDark, UiDesignTokens.IsDarkColor(palette.AppBackground));
            Assert.True(
                UiDesignTokens.GetContrastRatio(palette.TextPrimary, palette.ContentBackground) >= 4.5,
                $"Primary text contrast too low for {(palette.IsDark ? "Dark" : "Light")} palette."
            );
            Assert.True(
                UiDesignTokens.GetContrastRatio(palette.TextSecondary, palette.Surface) >= 4.0,
                $"Secondary text contrast too low for {(palette.IsDark ? "Dark" : "Light")} palette."
            );
        }
    }

    [Fact]
    public void SpacingScale_IsStrictlyIncreasing()
    {
        int[] scale =
        [
            UiDesignTokens.Space4,
            UiDesignTokens.Space8,
            UiDesignTokens.Space12,
            UiDesignTokens.Space16,
            UiDesignTokens.Space20,
            UiDesignTokens.Space24,
            UiDesignTokens.Space32,
        ];

        for (var i = 1; i < scale.Length; i++)
            Assert.True(scale[i] > scale[i - 1]);
    }

    [Fact]
    public void GetFont_ReusesCachedInstancesPerRole()
    {
        foreach (var role in Enum.GetValues<UiFontRole>())
        {
            var first = UiDesignTokens.GetFont(role);
            var second = UiDesignTokens.GetFont(role);
            Assert.NotNull(first);
            Assert.Same(first, second);
        }
    }

    [Fact]
    public void ResolveSafeThemeColor_FixesZeroAndTransparentValues()
    {
        Assert.Equal(UiDesignTokens.DefaultDarkBase, UiThemeManager.ResolveSafeThemeColor(0, preferDark: true));
        Assert.Equal(UiDesignTokens.DefaultLightBase, UiThemeManager.ResolveSafeThemeColor(0, preferDark: false));

        var transparent = Color.FromArgb(0, 12, 34, 56).ToArgb();
        Assert.Equal(
            UiDesignTokens.DefaultDarkBase,
            UiThemeManager.ResolveSafeThemeColor(transparent, preferDark: true)
        );

        var translucent = Color.FromArgb(128, 30, 40, 50).ToArgb();
        var resolved = UiThemeManager.ResolveSafeThemeColor(translucent);
        Assert.Equal(255, resolved.A);
        Assert.Equal(30, resolved.R);
        Assert.Equal(40, resolved.G);
        Assert.Equal(50, resolved.B);
    }

    [Fact]
    public void CreatePalette_DerivesValidCustomPalettes()
    {
        var darkCustom = UiDesignTokens.CreatePalette(Color.FromArgb(24, 28, 40));
        Assert.True(darkCustom.IsDark);
        Assert.Equal(255, darkCustom.SurfaceElevated.A);

        var lightCustom = UiDesignTokens.CreatePalette(Color.FromArgb(230, 236, 245));
        Assert.False(lightCustom.IsDark);
        Assert.Equal(255, lightCustom.SurfaceElevated.A);
    }

    [Fact]
    public void ApplyTheme_UpdatesCurrentAndNotifiesSubscribers()
    {
        var previous = UiThemeManager.Current;
        UiPalette received = null;
        void Handler(object sender, UiPalette palette) => received = palette;

        UiThemeManager.ThemeChanged += Handler;
        try
        {
            var applied = UiThemeManager.ApplyTheme(UiDesignTokens.DefaultLightBase);
            Assert.False(applied.IsDark);
            Assert.Same(applied, UiThemeManager.Current);
            Assert.Same(applied, received);
        }
        finally
        {
            UiThemeManager.ThemeChanged -= Handler;
            UiThemeManager.ApplyTheme(previous.AppBackground, previous.IsDark);
        }
    }

    [Fact]
    public void UiDiagnostics_RespectsOptInFlagAndBoundsBuffer()
    {
        var wasEnabled = UiDiagnostics.Enabled;
        var previousMax = UiDiagnostics.MaxEntries;
        try
        {
            UiDiagnostics.Clear();
            UiDiagnostics.Enabled = false;
            UiDiagnostics.Measure("IgnoredOp", () => { });
            Assert.Empty(UiDiagnostics.GetSnapshot());

            UiDiagnostics.MaxEntries = 16;
            UiDiagnostics.Enabled = true;

            for (var i = 0; i < 25; i++)
                UiDiagnostics.Measure($"Op_{i}", () => { }, isUiThread: true);

            var snapshot = UiDiagnostics.GetSnapshot();
            Assert.Equal(16, snapshot.Count);
            Assert.Equal("Op_9", snapshot.First().Operation);
            Assert.Equal("Op_24", snapshot.Last().Operation);
            Assert.All(snapshot, entry => Assert.True(entry.Succeeded && entry.DurationMs >= 0));

            Assert.Throws<InvalidOperationException>(() =>
                UiDiagnostics.Measure("FailingOp", () => throw new InvalidOperationException("boom"))
            );

            var last = UiDiagnostics.GetSnapshot().Last();
            Assert.Equal("FailingOp", last.Operation);
            Assert.False(last.Succeeded);
        }
        finally
        {
            UiDiagnostics.Clear();
            UiDiagnostics.MaxEntries = previousMax;
            UiDiagnostics.Enabled = wasEnabled;
        }
    }

    [Fact]
    public void SafeUi_HandlesNullControlSafely()
    {
        System.Windows.Forms.Control control = null;
        var invoked = false;
        control.SafeUi(() => invoked = true);
        Assert.False(invoked);
    }

    [Fact]
    public void SafeUi_HandlesDisposedControlSafely()
    {
        var control = new System.Windows.Forms.Panel();
        control.Dispose();

        var invoked = false;
        control.SafeUi(() => invoked = true);
        Assert.False(invoked);
    }

    [Fact]
    public void ApplyToControlTree_RespectsPrivateTag()
    {
        var previous = UiThemeManager.Current;
        using var root = new System.Windows.Forms.Panel();
        using var normalChild = new System.Windows.Forms.Label();
        using var privateChild = new System.Windows.Forms.Label
        {
            Tag = "private",
            BackColor = Color.FromArgb(12, 34, 56),
            ForeColor = Color.FromArgb(200, 100, 50),
        };
        root.Controls.Add(normalChild);
        root.Controls.Add(privateChild);

        try
        {
            var light = UiThemeManager.ApplyTheme(UiDesignTokens.DefaultLightBase, forceDark: false);
            UiThemeManager.ApplyToControlTree(root, light);

            Assert.Equal(light.TextPrimary, normalChild.ForeColor);
            Assert.Equal(Color.FromArgb(12, 34, 56), privateChild.BackColor);
            Assert.Equal(Color.FromArgb(200, 100, 50), privateChild.ForeColor);
        }
        finally
        {
            UiThemeManager.ApplyTheme(previous.AppBackground, previous.IsDark);
        }
    }

    [Fact]
    public void UiDiagnostics_MeasureScopeRecordsThreadIdAndElapsedTime()
    {
        var wasEnabled = UiDiagnostics.Enabled;
        try
        {
            UiDiagnostics.Clear();
            UiDiagnostics.Enabled = true;

            using (UiDiagnostics.MeasureScope("Main.TestScope"))
            {
                System.Threading.Thread.SpinWait(100);
            }

            var snapshot = UiDiagnostics.GetSnapshot();
            Assert.Single(snapshot);
            var entry = snapshot[0];
            Assert.Equal("Main.TestScope", entry.Operation);
            Assert.Equal(Environment.CurrentManagedThreadId, entry.ThreadId);
            Assert.True(entry.DurationMs >= 0);
            Assert.True(entry.Succeeded);
        }
        finally
        {
            UiDiagnostics.Clear();
            UiDiagnostics.Enabled = wasEnabled;
        }
    }
}
