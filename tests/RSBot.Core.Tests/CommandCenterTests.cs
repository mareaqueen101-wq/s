using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;
using RSBot.Core.Event;
using Xunit;

namespace RSBot.Core.Tests;

[CollectionDefinition("CommandManagerTests", DisableParallelization = true)]
public class CommandManagerTestCollection
{
    // Marker class for xUnit non-parallel collection.
}

[Collection("CommandManagerTests")]
public class CommandCenterTests : IDisposable
{
    public CommandCenterTests()
    {
        CommandManager.Reset();
        CommandManager.Initialize();
    }

    public void Dispose()
    {
        CommandManager.Reset();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t  ")]
    public void Parser_EmptyInput_ReturnsEmpty(string input)
    {
        var parsed = CommandParser.Parse(input);
        Assert.True(parsed.IsEmpty);
        Assert.False(parsed.IsValid);
    }

    [Theory]
    [InlineData("\\")]
    [InlineData("\\   ")]
    [InlineData("cmd \"unclosed")]
    [InlineData("cmd 'unclosed")]
    public void Parser_MalformedInput_ReturnsErrorWithoutThrowing(string input)
    {
        var parsed = CommandParser.Parse(input);
        Assert.False(parsed.IsEmpty);
        Assert.False(parsed.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(parsed.ErrorMessage));
    }

    [Fact]
    public void Parser_NormalizesCaseWhitespaceBackslashAndQuotes()
    {
        var parsed = CommandParser.Parse(@"  \StArT   40   ""hello world""  'single arg'  ""hi \""bot\"""" ");
        Assert.True(parsed.IsValid);
        Assert.Equal("start", parsed.Name);
        Assert.Equal(4, parsed.Arguments.Count);
        Assert.Equal("40", parsed.Arguments[0]);
        Assert.Equal("hello world", parsed.Arguments[1]);
        Assert.Equal("single arg", parsed.Arguments[2]);
        Assert.Equal("hi \"bot\"", parsed.Arguments[3]);
    }

    [Fact]
    public void Parser_WithoutBackslash_ParsesCommandAndArgs()
    {
        var parsed = CommandParser.Parse("area   35");
        Assert.True(parsed.IsValid);
        Assert.Equal("area", parsed.Name);
        Assert.Equal(new[] { "35" }, parsed.Arguments);
    }

    [Fact]
    public void Registry_RejectsInvalidDuplicateAndConflictingAliases()
    {
        Assert.False(CommandManager.Register(null, out _));
        Assert.False(CommandManager.Register(new LegacyCommand("", "empty"), out _));
        Assert.False(CommandManager.Register(new LegacyCommand("none", "reserved"), out _));

        var primary = new ArgsCommand("alpha", new[] { "a1", "a2" }, "alpha [x]", "Alpha command");
        Assert.True(CommandManager.Register(primary, out var err));
        Assert.Null(err);

        var dup = new ArgsCommand("ALPHA", Array.Empty<string>(), "alpha", "dup");
        var aliasConflict = new ArgsCommand("beta", new[] { "a1" }, "beta", "conflict");
        var nameConflict = new ArgsCommand("a2", Array.Empty<string>(), "a2", "conflict");
        Assert.False(CommandManager.Register(dup, out _));
        Assert.False(CommandManager.Register(aliasConflict, out _));
        Assert.False(CommandManager.Register(nameConflict, out _));

        Assert.Same(primary, CommandManager.GetExecutor("alpha"));
        Assert.Same(primary, CommandManager.GetExecutor(@" \A1 "));
        Assert.Same(primary, CommandManager.GetExecutor("a2"));
    }

    [Fact]
    public void Initialize_IsIdempotent_AndDescriptionsIncludeNone()
    {
        var cmd = new LegacyCommand("idemp", "idempotent check");
        Assert.True(CommandManager.Register(cmd, out _));

        CommandManager.Initialize();
        CommandManager.Initialize();

        Assert.Same(cmd, CommandManager.GetExecutor("idemp"));
        var descriptions = CommandManager.GetCommandDescriptions();
        Assert.True(descriptions.ContainsKey("none"));
        Assert.True(descriptions.ContainsKey("idemp"));
    }

    [Fact]
    public void ExecuteCommand_HandlesEmptyNoneUnknownAndMalformed()
    {
        Assert.Equal(CommandExecutionStatus.NoOp, CommandManager.ExecuteCommand("   ", silent: true).Status);
        Assert.Equal(CommandExecutionStatus.NoOp, CommandManager.ExecuteCommand("none", silent: true).Status);

        var unknown = CommandManager.ExecuteCommand("doesnotexist", silent: true);
        Assert.Equal(CommandExecutionStatus.UnknownCommand, unknown.Status);
        Assert.False(unknown.Succeeded);
        Assert.Contains("help", unknown.Message, StringComparison.OrdinalIgnoreCase);

        var bad = CommandManager.ExecuteCommand("test \"unclosed", silent: true);
        Assert.Equal(CommandExecutionStatus.InvalidArguments, bad.Status);
        Assert.False(bad.Succeeded);
    }

    [Fact]
    public void ExecuteCommand_LegacyExecutor_ValidatesArgsAndReturnValue()
    {
        var okLegacy = new LegacyCommand("legacyok", "returns true", () => true);
        var failLegacy = new LegacyCommand("legacyfail", "returns false", () => false);
        Assert.True(CommandManager.Register(okLegacy, out _));
        Assert.True(CommandManager.Register(failLegacy, out _));

        var okResult = CommandManager.ExecuteCommand("legacyok", silent: true);
        Assert.Equal(CommandExecutionStatus.Success, okResult.Status);
        var extraResult = CommandManager.ExecuteCommand("legacyok extra", silent: true);
        Assert.Equal(CommandExecutionStatus.InvalidArguments, extraResult.Status);
        var failResult = CommandManager.ExecuteCommand("legacyfail", silent: true);
        Assert.Equal(CommandExecutionStatus.Failed, failResult.Status);
    }

    [Fact]
    public void ExecuteCommand_ArgsExecutor_ReceivesArgumentsAndCatchesExceptions()
    {
        IReadOnlyList<string> captured = null;

        CommandResult EchoHandler(IReadOnlyList<string> args, bool _)
        {
            captured = args;
            return CommandResult.Ok($"Echoed {args.Count}", "echo");
        }

        CommandResult BoomHandler(IReadOnlyList<string> _, bool __)
        {
            throw new InvalidOperationException("boom detail");
        }

        var echo = new ArgsCommand("echo", new[] { "say" }, "echo <text>", "Echo arguments", EchoHandler);
        var boom = new ArgsCommand("boom", Array.Empty<string>(), "boom", "Throws exception", BoomHandler);

        Assert.True(CommandManager.Register(echo, out _));
        Assert.True(CommandManager.Register(boom, out _));

        var res = CommandManager.ExecuteCommand("SAY \"hello world\" 42", silent: true);
        Assert.Equal(CommandExecutionStatus.Success, res.Status);
        Assert.Equal(new[] { "hello world", "42" }, captured);

        var err = CommandManager.ExecuteCommand("boom", silent: true);
        Assert.Equal(CommandExecutionStatus.Failed, err.Status);
        Assert.Contains("boom detail", err.Message);
    }

    [Fact]
    public void ExecuteCommand_RequiresGameReady_BlocksWhenDisconnected()
    {
        var invoked = false;

        CommandResult GatedHandler(IReadOnlyList<string> _, bool __)
        {
            invoked = true;
            return CommandResult.Ok("ok", "gated");
        }

        var gated = new ArgsCommand("gated", Array.Empty<string>(), "gated", "Requires game", GatedHandler, true);

        Assert.True(CommandManager.Register(gated, out _));

        var result = CommandManager.ExecuteCommand("gated", silent: true);
        Assert.Equal(CommandExecutionStatus.BlockedByGameState, result.Status);
        Assert.False(result.Succeeded);
        Assert.False(invoked);
    }

    [Fact]
    public async Task ExecuteCommandAsync_RunsOffCallerThread_AndHonorsCancellation()
    {
        var callerThread = Environment.CurrentManagedThreadId;
        var execThread = callerThread;
        using var handlerStarted = new ManualResetEventSlim(false);

        CommandResult AsyncHandler(IReadOnlyList<string> _, bool __)
        {
            execThread = Environment.CurrentManagedThreadId;
            handlerStarted.Set();
            return CommandResult.Ok("done", "bg");
        }

        var asyncCmd = new ArgsCommand("bg", Array.Empty<string>(), "bg", "Runs async", AsyncHandler);
        Assert.True(CommandManager.Register(asyncCmd, out _));

        var pending = CommandManager.ExecuteCommandAsync("bg", silent: true);

        // Keep this (pool) caller thread busy until the handler has started elsewhere, so
        // the handler can neither run on the caller's stack nor be assigned the caller's
        // still-in-use thread id — a plain thread-id comparison races with id reuse once
        // the test awaits.
        Assert.True(handlerStarted.Wait(TimeSpan.FromSeconds(10)));
        Assert.NotEqual(callerThread, execThread);

        var result = await pending;
        Assert.Equal(CommandExecutionStatus.Success, result.Status);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var canceledTask = CommandManager.ExecuteCommandAsync("bg", silent: true, cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledTask);
    }

    [Fact]
    public void ExecuteCommand_IntegratesWithEventManagerDispatch()
    {
        const string eventName = "TestCommandShowWindow";
        var firedCount = 0;
        Action handler = () => firedCount++;
        EventManager.SubscribeEvent(eventName, handler);

        try
        {
            CommandResult EventHandler(IReadOnlyList<string> _, bool __)
            {
                EventManager.FireEvent(eventName);
                return CommandResult.Ok("event fired", "evtcmd");
            }

            var trigger = new ArgsCommand("evtcmd", Array.Empty<string>(), "evtcmd", "Fires event", EventHandler);
            Assert.True(CommandManager.Register(trigger, out _));

            var result = CommandManager.ExecuteCommand(@"\evtcmd", silent: true);
            Assert.True(result.Succeeded);
            Assert.Equal(1, firedCount);
        }
        finally
        {
            EventManager.UnsubscribeEvent(eventName, handler);
        }
    }

    [Fact]
    public void GetRegisteredCommands_ReturnsMetadataSortedByName()
    {
        var zeta = new ArgsCommand("zeta", new[] { "z" }, "zeta [arg]", "Zeta");
        Assert.True(CommandManager.Register(zeta, out _));
        Assert.True(CommandManager.Register(new LegacyCommand("alpha2", "Alpha2"), out _));

        var metadata = CommandManager.GetRegisteredCommands();
        var zetaIndex = metadata.FindIndex(m => m.Name == "zeta");
        var alphaIndex = metadata.FindIndex(m => m.Name == "alpha2");

        Assert.True(alphaIndex >= 0 && zetaIndex > alphaIndex);
        Assert.Equal("zeta [arg]", metadata[zetaIndex].Usage);
        Assert.Equal(new[] { "z" }, metadata[zetaIndex].Aliases);
    }

    private sealed class LegacyCommand : ICommandExecutor
    {
        private readonly Func<bool> _action;

        public LegacyCommand(string name, string description, Func<bool> action = null)
        {
            CommandName = name;
            CommandDescription = description;
            _action = action ?? DefaultAction;
        }

        public string CommandName { get; }
        public string CommandDescription { get; }

        public bool Execute(bool silent = false) => _action();

        private static bool DefaultAction() => true;
    }

    private sealed class ArgsCommand : ICommandExecutorWithArgs
    {
        private readonly Func<IReadOnlyList<string>, bool, CommandResult> _action;

        public ArgsCommand(
            string name,
            IReadOnlyList<string> aliases,
            string usage,
            string description,
            Func<IReadOnlyList<string>, bool, CommandResult> action = null,
            bool requiresGameReady = false
        )
        {
            CommandName = name;
            Aliases = aliases;
            Usage = usage;
            CommandDescription = description;
            RequiresGameReady = requiresGameReady;
            _action = action ?? DefaultAction;
        }

        public string CommandName { get; }
        public string CommandDescription { get; }
        public IReadOnlyList<string> Aliases { get; }
        public string Usage { get; }
        public bool RequiresGameReady { get; }

        public bool Execute(bool silent = false) => Execute(Array.Empty<string>(), silent).Succeeded;

        public CommandResult Execute(IReadOnlyList<string> args, bool silent = false) => _action(args, silent);

        private CommandResult DefaultAction(IReadOnlyList<string> _, bool __) => CommandResult.Ok("ok", CommandName);
    }
}
