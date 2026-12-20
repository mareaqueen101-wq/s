namespace RSBot.Core;

/// <summary>
///     Implemented by configuration views that can re-read their bound configuration into their
///     controls on demand. The Configure Character dialog hosts fresh view instances and calls
///     this after the isolated editing scope is active (and again when a view is first shown)
///     so the controls always display the configuration of the character being edited rather
///     than values captured at construction time.
/// </summary>
public interface IConfigurationReloadable
{
    /// <summary>
    ///     Re-reads the current <see cref="PlayerConfig.Profile" /> (which resolves to the
    ///     active editing scope when one is present on this thread) into this view's controls.
    /// </summary>
    void ReloadFromConfiguration();
}
