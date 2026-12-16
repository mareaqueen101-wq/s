using System;
using System.Collections.Generic;
using RSBot.Core;
using RSBot.Core.Components.Command;
using RSBot.Core.Event;

namespace RSBot.CommandCenter.Components.Command;

internal class ShowBotCommandExecutor : ICommandExecutorWithArgs
{
    public string CommandName => "show";
    public string CommandDescription => "Shows and focuses the bot window";
    public IReadOnlyList<string> Aliases => new[] { "window" };
    public string Usage => "show";
    public bool RequiresGameReady => false;

    public bool Execute(bool silent = false) => Execute(Array.Empty<string>(), silent).Succeeded;

    public CommandResult Execute(IReadOnlyList<string> args, bool silent = false)
    {
        if (args != null && args.Count > 0)
            return CommandResult.InvalidArgs(
                $"Command '{CommandName}' does not accept arguments. Usage: {Usage}",
                CommandName
            );

        if (!silent)
            Game.ShowNotification("[RSBot] Showing bot window");

        EventManager.FireEvent("OnShowBotWindow");
        return CommandResult.Ok("Requested showing the bot window.", CommandName);
    }
}
