using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Components.Command;

namespace RSBot.Core.Components;

public static class CommandManager
{
    private static readonly object _sync = new();
    private static readonly Dictionary<string, ICommandExecutor> _commands = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ICommandExecutor> _aliases = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<ICommandExecutor> _orderedCommands = new();
    private static bool _initialized;

    /// <summary>
    ///     Gets whether the command registry has been initialized.
    /// </summary>
    public static bool IsInitialized
    {
        get
        {
            lock (_sync)
                return _initialized;
        }
    }

    /// <summary>
    ///     Initializes the command manager deterministically and prevents duplicate registration.
    /// </summary>
    public static void Initialize()
    {
        lock (_sync)
        {
            if (_initialized)
                return;

            var executorType = typeof(ICommandExecutor);
            var discoveredTypes = new List<Type>();

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] assemblyTypes;
                try
                {
                    assemblyTypes = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    assemblyTypes = ex.Types.Where(t => t != null).ToArray();
                    Log.Warn($"[CommandManager] Partial type load for assembly '{assembly.GetName().Name}'.");
                }
                catch (Exception ex)
                {
                    Log.Debug($"[CommandManager] Skipping assembly '{assembly.GetName().Name}': {ex.Message}");
                    continue;
                }

                foreach (var type in assemblyTypes)
                {
                    if (
                        type == null
                        || !executorType.IsAssignableFrom(type)
                        || type.IsInterface
                        || type.IsAbstract
                        || type.IsGenericTypeDefinition
                    )
                    {
                        continue;
                    }

                    if (type.GetConstructor(Type.EmptyTypes) == null)
                        continue;

                    discoveredTypes.Add(type);
                }
            }

            foreach (var handler in discoveredTypes.OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                try
                {
                    var instance = (ICommandExecutor)Activator.CreateInstance(handler);
                    RegisterCore(instance, out var error);
                    if (!string.IsNullOrEmpty(error))
                        Log.Warn($"[CommandManager] {error}");
                }
                catch (Exception ex)
                {
                    Log.Warn($"[CommandManager] Failed to instantiate command '{handler.FullName}': {ex.Message}");
                }
            }

            _initialized = true;
            Log.Debug($"[CommandManager] Found and registered {_orderedCommands.Count} commands");
        }
    }

    /// <summary>
    ///     Resets the registry. Intended for isolated unit testing.
    /// </summary>
    public static void Reset()
    {
        lock (_sync)
        {
            _commands.Clear();
            _aliases.Clear();
            _orderedCommands.Clear();
            _initialized = false;
        }
    }

    /// <summary>
    ///     Registers a command executor, rejecting empty names, duplicate names, and conflicting aliases.
    /// </summary>
    public static bool Register(ICommandExecutor executor, out string error)
    {
        lock (_sync)
            return RegisterCore(executor, out error);
    }

    private static bool RegisterCore(ICommandExecutor executor, out string error)
    {
        error = null;
        if (executor == null)
        {
            error = "Cannot register a null command executor.";
            return false;
        }

        var normalizedName = executor.CommandName?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            error = $"Command type '{executor.GetType().FullName}' has an empty CommandName.";
            return false;
        }

        if (normalizedName == "none")
        {
            error = $"Command name 'none' is reserved and cannot be registered by '{executor.GetType().FullName}'.";
            return false;
        }

        if (_commands.ContainsKey(normalizedName))
        {
            error = $"Duplicate command name '{normalizedName}' ignored ({executor.GetType().FullName}).";
            return false;
        }

        if (_aliases.ContainsKey(normalizedName))
        {
            error = $"Command name '{normalizedName}' conflicts with an existing alias.";
            return false;
        }

        var registeredAliases = new List<string>();
        if (executor is ICommandExecutorWithArgs extended && extended.Aliases != null)
        {
            foreach (var rawAlias in extended.Aliases)
            {
                var alias = rawAlias?.Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(alias) || alias == "none" || alias == normalizedName)
                    continue;

                if (_commands.ContainsKey(alias) || _aliases.ContainsKey(alias) || registeredAliases.Contains(alias))
                {
                    error = $"Alias '{alias}' for command '{normalizedName}' conflicts with an existing command/alias.";
                    return false;
                }

                registeredAliases.Add(alias);
            }
        }

        _commands[normalizedName] = executor;
        foreach (var alias in registeredAliases)
            _aliases[alias] = executor;

        _orderedCommands.Add(executor);
        return true;
    }

    /// <summary>
    ///     Executes the given command string and returns true when execution succeeds or is a no-op.
    /// </summary>
    public static bool Execute(string command, bool silent = false)
    {
        return ExecuteCommand(command, silent).Succeeded;
    }

    /// <summary>
    ///     Runs the full pipeline: Normalize -> Parse -> Resolve -> Validate Game State -> Execute -> Report.
    /// </summary>
    public static CommandResult ExecuteCommand(string rawInput, bool silent = false)
    {
        EnsureInitialized();

        var parsed = CommandParser.Parse(rawInput);
        if (parsed.IsEmpty)
            return CommandResult.NoOp("No command entered.");

        if (!parsed.IsValid)
            return CommandResult.InvalidArgs(parsed.ErrorMessage);

        if (parsed.Name == "none")
            return CommandResult.NoOp("No action configured.", "none");

        var executor = GetExecutor(parsed.Name);
        if (executor == null)
            return CommandResult.Unknown(parsed.Name);

        var canonicalName = executor.CommandName.Trim().ToLowerInvariant();

        if (!silent)
            Log.Notify($"[CommandManager] Executing command '{canonicalName}'");

        if (executor is ICommandExecutorWithArgs extended)
        {
            if (extended.RequiresGameReady && (!Game.Ready || Game.Player == null))
            {
                return CommandResult.Blocked(
                    $"Command '{canonicalName}' requires an active in-game character.",
                    canonicalName
                );
            }

            try
            {
                var result = extended.Execute(parsed.Arguments, silent);
                return result ?? CommandResult.Fail($"Command '{canonicalName}' returned no result.", canonicalName);
            }
            catch (Exception ex)
            {
                Log.Warn($"[CommandManager] Command '{canonicalName}' failed: {ex.Message}");
                return CommandResult.Fail($"Execution error in '{canonicalName}': {ex.Message}", canonicalName);
            }
        }

        if (parsed.Arguments.Count > 0)
        {
            return CommandResult.InvalidArgs(
                $"Command '{canonicalName}' does not accept arguments. Usage: {canonicalName}",
                canonicalName
            );
        }

        try
        {
            var ok = executor.Execute(silent);
            return ok
                ? CommandResult.Ok($"Command '{canonicalName}' executed.", canonicalName)
                : CommandResult.Fail($"Command '{canonicalName}' failed.", canonicalName);
        }
        catch (Exception ex)
        {
            Log.Warn($"[CommandManager] Command '{canonicalName}' failed: {ex.Message}");
            return CommandResult.Fail($"Execution error in '{canonicalName}': {ex.Message}", canonicalName);
        }
    }

    /// <summary>
    ///     Executes a command asynchronously on a background thread so WinForms UI threads never block.
    /// </summary>
    public static Task<CommandResult> ExecuteCommandAsync(
        string rawInput,
        bool silent = false,
        CancellationToken cancellationToken = default
    )
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<CommandResult>(cancellationToken);

        return Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return ExecuteCommand(rawInput, silent);
            },
            cancellationToken
        );
    }

    /// <summary>
    ///     Gets a command executor instance by command name or alias (case-insensitive, trimmed).
    /// </summary>
    public static ICommandExecutor GetExecutor(string commandName)
    {
        if (string.IsNullOrWhiteSpace(commandName))
            return null;

        var normalized = commandName.Trim();
        if (normalized.StartsWith('\\'))
            normalized = normalized[1..].TrimStart();

        normalized = normalized.ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
            return null;

        lock (_sync)
        {
            if (_commands.TryGetValue(normalized, out var direct))
                return direct;

            return _aliases.TryGetValue(normalized, out var aliased) ? aliased : null;
        }
    }

    /// <summary>
    ///     Returns ordered metadata for all registered commands including aliases and usage syntax.
    /// </summary>
    public static List<CommandMetadata> GetRegisteredCommands()
    {
        EnsureInitialized();

        lock (_sync)
        {
            var list = new List<CommandMetadata>(_orderedCommands.Count);
            foreach (var command in _orderedCommands)
            {
                if (command is ICommandExecutorWithArgs extended)
                {
                    list.Add(
                        new CommandMetadata(
                            command.CommandName,
                            extended.Aliases ?? Array.Empty<string>(),
                            extended.Usage,
                            command.CommandDescription,
                            extended.RequiresGameReady
                        )
                    );
                }
                else
                {
                    list.Add(
                        new CommandMetadata(
                            command.CommandName,
                            Array.Empty<string>(),
                            command.CommandName,
                            command.CommandDescription,
                            false
                        )
                    );
                }
            }

            return list
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>
    ///     Returns a dictionary of all available command descriptions (including reserved "none").
    /// </summary>
    public static Dictionary<string, string> GetCommandDescriptions()
    {
        EnsureInitialized();

        lock (_sync)
        {
            var result = new Dictionary<string, string>(_orderedCommands.Count + 1, StringComparer.OrdinalIgnoreCase)
            {
                { "none", "No action" },
            };

            foreach (var command in _orderedCommands)
                result[command.CommandName] = command.CommandDescription;

            return result;
        }
    }

    private static void EnsureInitialized()
    {
        lock (_sync)
        {
            if (!_initialized)
                Initialize();
        }
    }
}
