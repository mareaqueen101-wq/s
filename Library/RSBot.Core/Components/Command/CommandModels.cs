using System;
using System.Collections.Generic;
using System.Text;

namespace RSBot.Core.Components.Command;

public enum CommandExecutionStatus
{
    Success,
    NoOp,
    UnknownCommand,
    InvalidArguments,
    BlockedByGameState,
    ServiceUnavailable,
    Failed,
}

public sealed class CommandResult
{
    public CommandResult(CommandExecutionStatus status, string message, string commandName = null)
    {
        Status = status;
        Message = message ?? string.Empty;
        CommandName = commandName ?? string.Empty;
    }

    public CommandExecutionStatus Status { get; }
    public string Message { get; }
    public string CommandName { get; }

    public bool Succeeded => Status is CommandExecutionStatus.Success or CommandExecutionStatus.NoOp;

    public static CommandResult Ok(string message, string commandName = null) =>
        new(CommandExecutionStatus.Success, message, commandName);

    public static CommandResult NoOp(string message = "", string commandName = null) =>
        new(CommandExecutionStatus.NoOp, message, commandName);

    public static CommandResult Unknown(string commandName) =>
        new(
            CommandExecutionStatus.UnknownCommand,
            $"Unknown command '{commandName}'. Type 'help' to list available commands.",
            commandName
        );

    public static CommandResult InvalidArgs(string message, string commandName = null) =>
        new(CommandExecutionStatus.InvalidArguments, message, commandName);

    public static CommandResult Blocked(string message, string commandName = null) =>
        new(CommandExecutionStatus.BlockedByGameState, message, commandName);

    public static CommandResult Unavailable(string message, string commandName = null) =>
        new(CommandExecutionStatus.ServiceUnavailable, message, commandName);

    public static CommandResult Fail(string message, string commandName = null) =>
        new(CommandExecutionStatus.Failed, message, commandName);
}

public sealed class ParsedCommand
{
    private ParsedCommand(
        string rawInput,
        string name,
        IReadOnlyList<string> arguments,
        bool isEmpty,
        string errorMessage
    )
    {
        RawInput = rawInput ?? string.Empty;
        Name = name ?? string.Empty;
        Arguments = arguments ?? Array.Empty<string>();
        IsEmpty = isEmpty;
        ErrorMessage = errorMessage;
    }

    public string RawInput { get; }
    public string Name { get; }
    public IReadOnlyList<string> Arguments { get; }
    public bool IsEmpty { get; }
    public string ErrorMessage { get; }
    public bool IsValid => !IsEmpty && string.IsNullOrEmpty(ErrorMessage);

    public static ParsedCommand Empty(string rawInput) =>
        new(rawInput, string.Empty, Array.Empty<string>(), true, null);

    public static ParsedCommand Malformed(string rawInput, string errorMessage) =>
        new(rawInput, string.Empty, Array.Empty<string>(), false, errorMessage);

    public static ParsedCommand Valid(string rawInput, string name, IReadOnlyList<string> arguments) =>
        new(rawInput, name, arguments, false, null);
}

public sealed class CommandMetadata
{
    public CommandMetadata(
        string name,
        IReadOnlyList<string> aliases,
        string usage,
        string description,
        bool requiresGameReady
    )
    {
        Name = name;
        Aliases = aliases ?? Array.Empty<string>();
        Usage = string.IsNullOrWhiteSpace(usage) ? name : usage;
        Description = description ?? string.Empty;
        RequiresGameReady = requiresGameReady;
    }

    public string Name { get; }
    public IReadOnlyList<string> Aliases { get; }
    public string Usage { get; }
    public string Description { get; }
    public bool RequiresGameReady { get; }
}

/// <summary>
/// Optional extension to <see cref="ICommandExecutor"/> supporting aliases, usage text,
/// arguments, game-state flags, and structured execution results.
/// </summary>
public interface ICommandExecutorWithArgs : ICommandExecutor
{
    IReadOnlyList<string> Aliases => Array.Empty<string>();
    string Usage => CommandName;
    bool RequiresGameReady => false;
    CommandResult Execute(IReadOnlyList<string> args, bool silent = false);
}

/// <summary>
/// Parses command-center input lines with whitespace normalization, optional leading backslash,
/// case-insensitive command names, and quoted arguments.
/// </summary>
public static class CommandParser
{
    public static ParsedCommand Parse(string rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
            return ParsedCommand.Empty(rawInput);

        var trimmed = rawInput.Trim();
        if (trimmed.StartsWith('\\'))
            trimmed = trimmed[1..].TrimStart();

        if (string.IsNullOrWhiteSpace(trimmed))
            return ParsedCommand.Malformed(rawInput, "No command name provided.");

        var tokens = new List<string>();
        var current = new StringBuilder();
        var inToken = false;
        char quoteChar = '\0';

        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];

            if (quoteChar != '\0')
            {
                if (ch == '\\' && i + 1 < trimmed.Length && (trimmed[i + 1] == quoteChar || trimmed[i + 1] == '\\'))
                {
                    current.Append(trimmed[++i]);
                    continue;
                }

                if (ch == quoteChar)
                {
                    quoteChar = '\0';
                    continue;
                }

                current.Append(ch);
                continue;
            }

            if (ch == '"' || ch == '\'')
            {
                quoteChar = ch;
                inToken = true;
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (inToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    inToken = false;
                }

                continue;
            }

            current.Append(ch);
            inToken = true;
        }

        if (quoteChar != '\0')
            return ParsedCommand.Malformed(rawInput, $"Unclosed quote ({quoteChar}) in command input.");

        if (inToken)
            tokens.Add(current.ToString());

        if (tokens.Count == 0 || string.IsNullOrWhiteSpace(tokens[0]))
            return ParsedCommand.Malformed(rawInput, "No command name provided.");

        var commandName = tokens[0].ToLowerInvariant();
        var args = tokens.Count > 1 ? tokens.GetRange(1, tokens.Count - 1) : new List<string>();

        return ParsedCommand.Valid(rawInput, commandName, args);
    }
}
