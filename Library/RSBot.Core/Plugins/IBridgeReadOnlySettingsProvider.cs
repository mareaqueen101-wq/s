namespace RSBot.Core.Plugins;

/// <summary>
/// Provides a bounded, read-only configuration summary for a specific loaded botbase.
/// Implementations must not expose item identities, paths, arbitrary text, or mutable objects.
/// </summary>
public interface IBridgeReadOnlySettingsProvider
{
    object CaptureBridgeReadOnlySettings();
}
