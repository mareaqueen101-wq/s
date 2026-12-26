using RSBot.Training.Bot;
using RSBot.Training.Views;

namespace RSBot.Training;

internal static class Container
{
    /// <summary>
    ///     Gets or sets the bot.
    /// </summary>
    /// <value>
    ///     The bot.
    /// </value>
    public static Botbase Bot { get; set; }

    /// <summary>
    ///     Gets the lock. Created once, where it is declared, and never reassigned (CODE-01, hardening).
    /// </summary>
    /// <value>
    ///     The lock.
    /// </value>
    public static object Lock { get; } = new();
}
