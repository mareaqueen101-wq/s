using System;
using System.Collections.Generic;
using RSBot.Core;
using RSBot.Core.Components.Command;

namespace RSBot.CommandCenter.Components.Command;

internal class StopCommandExecutor : ICommandExecutorWithArgs
{
    public string CommandName => "stop";
    public string CommandDescription => "Stops the active botbase";
    public IReadOnlyList<string> Aliases => new[] { "halt" };
    public string Usage => "stop";
    public bool RequiresGameReady => false;

    public bool Execute(bool silent = false) => Execute(Array.Empty<string>(), silent).Succeeded;

    public CommandResult Execute(IReadOnlyList<string> args, bool silent = false)
    {
        if (args != null && args.Count > 0)
            return CommandResult.InvalidArgs(
                $"Command '{CommandName}' does not accept arguments. Usage: {Usage}",
                CommandName
            );

        var bot = Kernel.Bot;
        if (bot == null)
            return CommandResult.Unavailable("Bot instance is not initialized.", CommandName);

        if (!bot.Running)
            return CommandResult.NoOp("Bot is not running.", CommandName);

        var botDisplayName = bot.BotbaseView?.DisplayName ?? bot.Botbase?.Name ?? "bot";
        if (!silent)
            Game.ShowNotification($"[RSBot] Stopping bot [{botDisplayName}]");

        bot.Stop();
        Log.StatusLang("Ready");

        return CommandResult.Ok($"Bot '{botDisplayName}' stopped.", CommandName);
    }
}
