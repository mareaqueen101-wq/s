using System;
using System.Collections.Generic;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;

namespace RSBot.CommandCenter.Components.Command;

internal class StartHereCommandExecutor : ICommandExecutorWithArgs
{
    public string CommandName => "here";
    public string CommandDescription => "Sets the training area here and starts the bot (optional radius 5-100)";
    public IReadOnlyList<string> Aliases => new[] { "starthere" };
    public string Usage => "here [radius]";
    public bool RequiresGameReady => true;

    public bool Execute(bool silent = false) => Execute(Array.Empty<string>(), silent).Succeeded;

    public CommandResult Execute(IReadOnlyList<string> args, bool silent = false)
    {
        if (args != null && args.Count > 1)
            return CommandResult.InvalidArgs($"Too many arguments. Usage: {Usage}", CommandName);

        var areaCommand = args is { Count: 1 } ? $"area {args[0]}" : "area";
        var areaResult = CommandManager.ExecuteCommand(areaCommand, silent: true);
        if (!areaResult.Succeeded)
            return new CommandResult(areaResult.Status, areaResult.Message, CommandName);

        var startResult = CommandManager.ExecuteCommand("start", silent: true);
        if (!startResult.Succeeded)
            return new CommandResult(
                startResult.Status,
                $"Training area updated, but bot could not start: {startResult.Message}",
                CommandName
            );

        var message = $"{areaResult.Message} {startResult.Message}";
        if (!silent)
            Game.ShowNotification($"[RSBot] {message}");

        return CommandResult.Ok(message, CommandName);
    }
}
