using System;
using System.Collections.Generic;
using System.Globalization;
using RSBot.Core;
using RSBot.Core.Components.Command;
using RSBot.Core.Config.PlayerConfigProfile;
using RSBot.Core.Event;

namespace RSBot.CommandCenter.Components.Command;

internal class AreaCommandExecutor : ICommandExecutorWithArgs
{
    public const int MinRadius = 5;
    public const int MaxRadius = 100;
    public const int DefaultRadius = 50;

    public string CommandName => "area";
    public string CommandDescription => "Sets the training area to the current player position (optional radius 5-100)";
    public IReadOnlyList<string> Aliases => new[] { "setarea" };
    public string Usage => "area [radius]";
    public bool RequiresGameReady => true;

    public bool Execute(bool silent = false) => Execute(Array.Empty<string>(), silent).Succeeded;

    public CommandResult Execute(IReadOnlyList<string> args, bool silent = false)
    {
        if (!Game.Ready || Game.Player == null)
            return CommandResult.Blocked("Player is not loaded in game.", CommandName);

        var position = Game.Player.Position;
        if (position.Region.Id == 0)
            return CommandResult.Blocked("Current player position is not initialized.", CommandName);

        int? explicitRadius = null;
        if (args != null && args.Count > 0)
        {
            if (args.Count > 1)
                return CommandResult.InvalidArgs($"Too many arguments. Usage: {Usage}", CommandName);

            if (
                !int.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRadius)
                || parsedRadius < MinRadius
                || parsedRadius > MaxRadius
            )
            {
                return CommandResult.InvalidArgs(
                    $"Invalid radius '{args[0]}'. Expected integer {MinRadius}-{MaxRadius}. Usage: {Usage}",
                    CommandName
                );
            }

            explicitRadius = parsedRadius;
        }

        var training = PlayerConfig.Profile?.Training;
        if (training == null)
            return CommandResult.Unavailable("Player training configuration is unavailable.", CommandName);

        training.Areas ??= new List<TrainingAreaConfig>();
        var activeArea = training.Areas.Find(a => a.IsActive);
        if (activeArea == null)
        {
            activeArea = new TrainingAreaConfig
            {
                Name = "Command Center",
                IsActive = true,
                Radius = DefaultRadius,
            };
            training.Areas.Add(activeArea);
        }

        activeArea.Region = position.Region.Id;
        activeArea.X = position.XOffset;
        activeArea.Y = position.YOffset;
        activeArea.Z = position.ZOffset;

        if (explicitRadius.HasValue)
            activeArea.Radius = explicitRadius.Value;
        else if (activeArea.Radius < MinRadius || activeArea.Radius > MaxRadius)
            activeArea.Radius = Math.Clamp(
                activeArea.Radius <= 0 ? DefaultRadius : activeArea.Radius,
                MinRadius,
                MaxRadius
            );

        PlayerConfig.Save();
        EventManager.FireEvent("OnSetTrainingArea");

        var message =
            $"Training area updated to X:{Math.Round(position.X, 1)} Y:{Math.Round(position.Y, 1)} "
            + $"(radius {activeArea.Radius}).";

        if (!silent)
            Game.ShowNotification($"[RSBot] {message}");

        return CommandResult.Ok(message, CommandName);
    }
}
