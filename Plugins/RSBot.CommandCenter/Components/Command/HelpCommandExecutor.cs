using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;

namespace RSBot.CommandCenter.Components.Command;

internal class HelpCommandExecutor : ICommandExecutorWithArgs
{
    public string CommandName => "help";
    public string CommandDescription => "Lists available commands, aliases, and usage";
    public IReadOnlyList<string> Aliases => new[] { "?", "commands" };
    public string Usage => "help [command]";
    public bool RequiresGameReady => false;

    public bool Execute(bool silent = false) => Execute(Array.Empty<string>(), silent).Succeeded;

    public CommandResult Execute(IReadOnlyList<string> args, bool silent = false)
    {
        if (args != null && args.Count > 1)
            return CommandResult.InvalidArgs($"Too many arguments. Usage: {Usage}", CommandName);

        var commands = CommandManager.GetRegisteredCommands();
        if (args is { Count: 1 })
        {
            var target = CommandManager.GetExecutor(args[0]);
            if (target == null)
                return CommandResult.Unknown(args[0]);

            var metadata = commands.FirstOrDefault(c =>
                string.Equals(c.Name, target.CommandName, StringComparison.OrdinalIgnoreCase)
            );
            if (metadata == null)
                return CommandResult.Unknown(args[0]);

            var aliasText = metadata.Aliases.Count > 0 ? $" (aliases: {string.Join(", ", metadata.Aliases)})" : "";
            var reqText = metadata.RequiresGameReady ? " [in-game]" : "";
            var detail = $"\\{metadata.Usage}{aliasText}{reqText} - {metadata.Description}";

            if (!silent)
                Game.ShowNotification($"[RSBot] {detail}");

            return CommandResult.Ok(detail, CommandName);
        }

        var sb = new StringBuilder();
        sb.AppendLine("Available commands:");
        foreach (var cmd in commands)
        {
            var aliasText = cmd.Aliases.Count > 0 ? $" [{string.Join(", ", cmd.Aliases)}]" : "";
            var reqText = cmd.RequiresGameReady ? " (in-game)" : "";
            sb.AppendLine($"  \\{cmd.Usage}{aliasText}{reqText} - {cmd.Description}");
        }

        var message = sb.ToString().TrimEnd();
        if (!silent)
            Game.ShowNotification($"[RSBot] Commands: {string.Join(", ", commands.Select(c => "\\" + c.Name))}");

        return CommandResult.Ok(message, CommandName);
    }
}
