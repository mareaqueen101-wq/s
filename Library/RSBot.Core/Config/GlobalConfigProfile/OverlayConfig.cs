namespace RSBot.Core.GlobalConfigProfile;

public enum OverlayCorner
{
    TopLeft = 0,
    TopRight = 1,
    BottomLeft = 2,
    BottomRight = 3,
}

/// <summary>
/// Application-wide configuration for the floating Summary Overlay HUD window.
/// Stored in GlobalConfig alongside UI settings (ShowSidebar, ThemeColor, TranslationIndex).
/// </summary>
public class OverlayConfig
{
    public bool OverlayEnabled { get; set; } = false;
    public double OverlayOpacity { get; set; } = 0.85;
    public bool OverlayClickThrough { get; set; } = true;
    public OverlayCorner OverlayCorner { get; set; } = OverlayCorner.TopRight;
    public int OverlayOffsetX { get; set; } = 12;
    public int OverlayOffsetY { get; set; } = 36;
    public bool HideWhenNotForeground { get; set; } = false;

    public bool ShowVitals { get; set; } = true;
    public bool ShowLocation { get; set; } = true;
    public bool ShowEconomy { get; set; } = true;
    public bool ShowParty { get; set; } = true;
    public bool ShowProtection { get; set; } = true;
}
