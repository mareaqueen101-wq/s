using System;
using System.Collections.Generic;
using RSBot.Core;
using RSBot.Core.Components.Command;
using RSBot.Core.Objects;

namespace RSBot.CommandCenter.Components.Command;

internal class StartCommandExecutor : ICommandExecutorWithArgs
{
    public string CommandName => "start";
    public string CommandDescription => "Starts the active botbase";
    public IReadOnlyList<string> Aliases => new[] { "run" };
    public string Usage => "start";
    public bool RequiresGameReady => true;

    public bool Execute(bool silent = false) => Execute(Array.Empty<string>(), silent).Succeeded;

    public CommandResult Execute(IReadOnlyList<string> args, bool silent = false)
    {
        if (args != null && args.Count > 0)
            return CommandResult.InvalidArgs(
                $"Command '{CommandName}' does not accept arguments. Usage: {Usage}",
                CommandName
            );

        if (!Game.Ready || Game.Player?.State == null)
            return CommandResult.Blocked("Player is not loaded in game.", CommandName);

        var bot = Kernel.Bot;
        if (bot == null)
            return CommandResult.Unavailable("Bot instance is not initialized.", CommandName);

        if (bot.Botbase == null)
            return CommandResult.Unavailable("No botbase is selected.", CommandName);

        if (bot.Running)
            return CommandResult.NoOp("Bot is already running.", CommandName);

        if (Game.Player.State.LifeState != LifeState.Alive)
            return CommandResult.Blocked("Cannot start bot while the character is dead.", CommandName);

        if (Game.Player.Exchanging)
            return CommandResult.Blocked("Cannot start bot while exchanging.", CommandName);

        if (
            string.Equals(bot.Botbase.Name, "RSBot.Training", StringComparison.OrdinalIgnoreCase)
            && !PlayerConfig.Profile.Training.AssistantModeEnabled
            && bot.Botbase.Area.Position.X == 0
        )
        {
            return CommandResult.Blocked(
                "No training area configured. Use 'area' or 'here' first.",
                CommandName
            );
        }

        var botDisplayName = bot.BotbaseView?.DisplayName ?? bot.Botbase.Name;
        bot.Start();

        if (!bot.Running)
            return CommandResult.Fail($"Bot '{botDisplayName}' failed to start.", CommandName);

        Log.StatusLang("Running");
        if (!silent)
            Game.ShowNotification($"[RSBot] Starting bot [{botDisplayName}]");

        return CommandResult.Ok($"Bot '{botDisplayName}' started.", CommandName);
    }
}
