using System.Drawing;
using Newtonsoft.Json;
using RSBot.Core.GlobalConfigProfile;
using RSBot.Core.UI;
using Xunit;

namespace RSBot.Core.Tests;

public class SummaryOverlayTests
{
    [Fact]
    public void OverlayConfig_DefaultsMatchSpecification()
    {
        var cfg = new OverlayConfig();

        Assert.False(cfg.OverlayEnabled);
        Assert.Equal(0.85, cfg.OverlayOpacity, 3);
        Assert.True(cfg.OverlayClickThrough);
        Assert.Equal(OverlayCorner.TopRight, cfg.OverlayCorner);
        Assert.False(cfg.HideWhenNotForeground);
        Assert.True(cfg.ShowVitals);
        Assert.True(cfg.ShowLocation);
        Assert.True(cfg.ShowEconomy);
        Assert.True(cfg.ShowParty);
        Assert.True(cfg.ShowProtection);
    }

    [Fact]
    public void OverlayConfig_JsonRoundTrip_PreservesAllFields()
    {
        var source = new OverlayConfig
        {
            OverlayEnabled = true,
            OverlayOpacity = 0.72,
            OverlayClickThrough = false,
            OverlayCorner = OverlayCorner.BottomLeft,
            OverlayOffsetX = 24,
            OverlayOffsetY = 48,
            HideWhenNotForeground = true,
            ShowVitals = true,
            ShowLocation = false,
            ShowEconomy = true,
            ShowParty = false,
            ShowProtection = true,
        };

        var json = JsonConvert.SerializeObject(source);
        var restored = JsonConvert.DeserializeObject<OverlayConfig>(json);

        Assert.NotNull(restored);
        Assert.Equal(source.OverlayEnabled, restored.OverlayEnabled);
        Assert.Equal(source.OverlayOpacity, restored.OverlayOpacity, 3);
        Assert.Equal(source.OverlayClickThrough, restored.OverlayClickThrough);
        Assert.Equal(source.OverlayCorner, restored.OverlayCorner);
        Assert.Equal(source.OverlayOffsetX, restored.OverlayOffsetX);
        Assert.Equal(source.OverlayOffsetY, restored.OverlayOffsetY);
        Assert.Equal(source.HideWhenNotForeground, restored.HideWhenNotForeground);
        Assert.Equal(source.ShowVitals, restored.ShowVitals);
        Assert.Equal(source.ShowLocation, restored.ShowLocation);
        Assert.Equal(source.ShowEconomy, restored.ShowEconomy);
        Assert.Equal(source.ShowParty, restored.ShowParty);
        Assert.Equal(source.ShowProtection, restored.ShowProtection);
    }

    [Theory]
    [InlineData(OverlayCorner.TopLeft, 110, 130)]
    [InlineData(OverlayCorner.TopRight, 690, 130)]
    [InlineData(OverlayCorner.BottomLeft, 110, 570)]
    [InlineData(OverlayCorner.BottomRight, 690, 570)]
    public void ComputeLocation_PlacesOverlayInExpectedCorner(OverlayCorner corner, int expectedX, int expectedY)
    {
        var client = new Rectangle(100, 100, 800, 600);
        var overlay = new Size(200, 100);

        var location = OverlayGeometry.ComputeLocation(client, overlay, corner, 10, 30);

        Assert.Equal(new Point(expectedX, expectedY), location);
    }

    [Fact]
    public void ComputeLocation_ClampsInsideClientBounds()
    {
        var client = new Rectangle(50, 50, 300, 200);
        var overlay = new Size(280, 180);

        var location = OverlayGeometry.ComputeLocation(client, overlay, OverlayCorner.TopRight, 1500, 1500);

        Assert.Equal(new Point(50, 50), location);
    }

    [Fact]
    public void TruncateWithEllipsis_HandlesNullShortAndLongStrings()
    {
        Assert.Equal("—", OverlayGeometry.TruncateWithEllipsis(null, 10));
        Assert.Equal("—", OverlayGeometry.TruncateWithEllipsis(string.Empty, 10));
        Assert.Equal("Oasis", OverlayGeometry.TruncateWithEllipsis("Oasis", 10));
        Assert.Equal("VeryLon…", OverlayGeometry.TruncateWithEllipsis("VeryLongCharacterName", 8));
        Assert.Equal("…", OverlayGeometry.TruncateWithEllipsis("Hello", 1));
    }

    [Fact]
    public void FormatCompactNumber_FormatsThresholdsAndNegative()
    {
        Assert.Equal("—", OverlayGeometry.FormatCompactNumber(-5L));
        Assert.Equal("950", OverlayGeometry.FormatCompactNumber(950UL));
        Assert.Equal("12.3K", OverlayGeometry.FormatCompactNumber(12_345UL));
        Assert.Equal("4.5M", OverlayGeometry.FormatCompactNumber(4_500_000UL));
        Assert.Equal("1.2B", OverlayGeometry.FormatCompactNumber(1_200_000_000UL));
    }

    [Fact]
    public void ClampOpacity_And_ComputeRatio_GuardInvalidValues()
    {
        Assert.Equal(0.85, OverlayGeometry.ClampOpacity(double.NaN), 3);
        Assert.Equal(0.85, OverlayGeometry.ClampOpacity(double.PositiveInfinity), 3);
        Assert.Equal(OverlayGeometry.MinOpacity, OverlayGeometry.ClampOpacity(0.05), 3);
        Assert.Equal(OverlayGeometry.MaxOpacity, OverlayGeometry.ClampOpacity(2.5), 3);

        Assert.Equal(0.0, OverlayGeometry.ComputeRatio(10, 0), 3);
        Assert.Equal(0.0, OverlayGeometry.ComputeRatio(double.NaN, 100), 3);
        Assert.Equal(1.0, OverlayGeometry.ComputeRatio(150, 100), 3);
        Assert.Equal(0.4, OverlayGeometry.ComputeRatio(40, 100), 3);
    }

    [Fact]
    public void ResolveBotStatusText_RespectsRunningAndAssistantState()
    {
        Assert.Equal("Idle", OverlayGeometry.ResolveBotStatusText(false, "Training", true, "Assistant: Engaging"));
        Assert.Equal(
            "Assistant: Engaging",
            OverlayGeometry.ResolveBotStatusText(true, "Training", true, "Assistant: Engaging")
        );
        Assert.Equal("Training", OverlayGeometry.ResolveBotStatusText(true, "Training", false, "Assistant: Engaging"));
        Assert.Equal("Running", OverlayGeometry.ResolveBotStatusText(true, null, false, null));
    }
}
