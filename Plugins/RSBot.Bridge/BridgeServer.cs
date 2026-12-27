using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;

namespace RSBot.Bridge;

internal sealed class BridgeServer : IDisposable
{
    private static readonly TimeSpan AuthenticationTimeout = TimeSpan.FromSeconds(5);

    private readonly IBridgeRuntime _runtime;
    private readonly IBridgeEventSource _eventSource;
    private readonly BridgeManifestStore _manifestStore;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Channel<QueuedCommand> _commands = Channel.CreateBounded<QueuedCommand>(
        new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        }
    );
    private readonly object _activePipeLock = new();
    private readonly Action _statusChangedHandler;
    private readonly Action _characterChangedHandler;
    private readonly Action _statsChangedHandler;
    private readonly Action<string, LogLevel> _logHandler;

    private BridgeConnection _activeConnection;
    private NamedPipeServerStream _activePipe;
    private string _pipeName = string.Empty;
    private string _token = string.Empty;
    private int _disposed;
    private bool _subscribed;

    public BridgeServer(SynchronizationContext uiContext)
        : this(new AppBridgeRuntime(uiContext), new EventManagerBridgeEventSource(), new BridgeManifestStore()) { }

    internal BridgeServer(IBridgeRuntime runtime, IBridgeEventSource eventSource, BridgeManifestStore manifestStore)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _eventSource = eventSource ?? throw new ArgumentNullException(nameof(eventSource));
        _manifestStore = manifestStore ?? throw new ArgumentNullException(nameof(manifestStore));
        _statusChangedHandler = OnStatusChanged;
        _characterChangedHandler = OnCharacterChanged;
        _statsChangedHandler = OnStatsChanged;
        _logHandler = OnLogAdded;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var nonce = Guid.NewGuid().ToString("N");
        _pipeName = $"oasisbot-bridge-{Environment.ProcessId}-{nonce}";
        _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        _manifestStore.PrepareAndWrite(
            new BridgeManifest
            {
                PipeName = _pipeName,
                Token = _token,
                ProcessId = Environment.ProcessId,
                ProtocolVersion = BridgeProtocol.Version,
                ProcessStartTimeUtcTicks = process.StartTime.ToUniversalTime().Ticks,
            }
        );

        SubscribeEvents();
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        _ = Task.Run(() => CommandLoopAsync(_shutdown.Token));
        _ = Task.Run(() => AcceptLoopAsync(_shutdown.Token));
    }

    public void PublishSnapshot()
    {
        Volatile.Read(ref _activeConnection)?.QueueSnapshot();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        UnsubscribeEvents();
        _shutdown.Cancel();
        _commands.Writer.TryComplete();

        lock (_activePipeLock)
        {
            try
            {
                _activePipe?.Dispose();
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            _activePipe = null;
        }

        Volatile.Read(ref _activeConnection)?.Dispose();
        _manifestStore.Delete();
    }

    private void OnProcessExit(object sender, EventArgs e) => Dispose();

    private void SubscribeEvents()
    {
        if (_subscribed)
            return;

        _eventSource.Subscribe(_statusChangedHandler, _characterChangedHandler, _statsChangedHandler, _logHandler);
        _subscribed = true;
    }

    private void UnsubscribeEvents()
    {
        if (!_subscribed)
            return;

        _eventSource.Unsubscribe(_statusChangedHandler, _characterChangedHandler, _statsChangedHandler, _logHandler);
        _subscribed = false;
    }

    private void OnStatusChanged()
    {
        Volatile.Read(ref _activeConnection)?.QueueStatus();
    }

    private void OnCharacterChanged()
    {
        Volatile.Read(ref _activeConnection)?.QueueSnapshot();
    }

    private void OnStatsChanged()
    {
        Volatile.Read(ref _activeConnection)?.QueueCharacterStats();
    }

    private void OnLogAdded(string message, LogLevel level)
    {
        Volatile.Read(ref _activeConnection)?.QueueLog(message, level);
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    inBufferSize: 4096,
                    outBufferSize: 4096
                );

                lock (_activePipeLock)
                    _activePipe = pipe;

                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                await RunConnectionAsync(pipe, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
            catch (IOException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Log.Error($"[RSBot.Bridge] Pipe connection failed: {ex.Message}");
            }
            finally
            {
                lock (_activePipeLock)
                {
                    if (ReferenceEquals(_activePipe, pipe))
                        _activePipe = null;
                }

                try
                {
                    pipe?.Dispose();
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
        }
    }

    private async Task RunConnectionAsync(NamedPipeServerStream pipe, CancellationToken serverToken)
    {
        using var writeLock = new SemaphoreSlim(1, 1);
        using var connection = new BridgeConnection(pipe, serverToken, writeLock, _runtime);
        var reader = new BoundedPipeLineReader(pipe);

        string authLine;
        using (var authTimeout = CancellationTokenSource.CreateLinkedTokenSource(connection.Token))
        {
            authTimeout.CancelAfter(AuthenticationTimeout);
            try
            {
                authLine = await reader.ReadLineAsync(authTimeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!serverToken.IsCancellationRequested)
            {
                return;
            }
            catch (InvalidDataException ex)
            {
                await TryWriteAsync(pipe, writeLock, BridgeProtocol.Error(ex.Message), serverToken)
                    .ConfigureAwait(false);
                return;
            }
        }

        if (authLine == null)
        {
            await TryWriteAsync(
                    pipe,
                    writeLock,
                    BridgeProtocol.AuthenticationResult(false, "Authentication message is missing."),
                    serverToken
                )
                .ConfigureAwait(false);
            return;
        }

        if (!BridgeProtocol.TryParse(authLine, out var authDocument, out var parseError))
        {
            await TryWriteAsync(pipe, writeLock, BridgeProtocol.AuthenticationResult(false, parseError), serverToken)
                .ConfigureAwait(false);
            return;
        }

        using (authDocument)
        {
            var auth = authDocument.RootElement;
            if (
                !BridgeProtocol.TryGetInt32(auth, "version", out var version)
                || version != BridgeProtocol.Version
                || !string.Equals(BridgeProtocol.GetString(auth, "type"), "authenticate", StringComparison.Ordinal)
            )
            {
                await TryWriteAsync(
                        pipe,
                        writeLock,
                        BridgeProtocol.AuthenticationResult(false, "Unsupported or malformed authentication message."),
                        serverToken
                    )
                    .ConfigureAwait(false);
                return;
            }

            var suppliedToken = BridgeProtocol.GetString(auth, "token") ?? string.Empty;
            if (!TokenMatches(suppliedToken))
            {
                await TryWriteAsync(
                        pipe,
                        writeLock,
                        BridgeProtocol.AuthenticationResult(false, "Authentication failed."),
                        serverToken
                    )
                    .ConfigureAwait(false);
                return;
            }
        }

        if (
            !await TryWriteAsync(pipe, writeLock, BridgeProtocol.AuthenticationResult(true), serverToken)
                .ConfigureAwait(false)
        )
            return;

        Volatile.Write(ref _activeConnection, connection);
        connection.QueueSnapshot();

        var writerTask = Task.Run(() => connection.WriteEventsAsync(writeLock));
        var updateTask = Task.Run(() => connection.PeriodicUpdatesAsync());

        try
        {
            while (!connection.Token.IsCancellationRequested && pipe.IsConnected)
            {
                string line;
                try
                {
                    line = await reader.ReadLineAsync(connection.Token).ConfigureAwait(false);
                }
                catch (InvalidDataException ex)
                {
                    await connection.TryWriteAsync(BridgeProtocol.Error(ex.Message)).ConfigureAwait(false);
                    break;
                }

                if (line == null)
                    break;

                if (!BridgeProtocol.TryParse(line, out var requestDocument, out var error))
                {
                    await connection.TryWriteAsync(BridgeProtocol.Error(error)).ConfigureAwait(false);
                    continue;
                }

                using (requestDocument)
                {
                    var root = requestDocument.RootElement;
                    var requestId = LimitField(BridgeProtocol.GetString(root, "requestId"));
                    var command = LimitField(BridgeProtocol.GetString(root, "command"));
                    if (
                        !BridgeProtocol.TryGetInt32(root, "version", out var requestVersion)
                        || requestVersion != BridgeProtocol.Version
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(requestId, command, false, error: "Unsupported protocol version.")
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (!string.Equals(BridgeProtocol.GetString(root, "type"), "command", StringComparison.Ordinal))
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(requestId, command, false, error: "Expected a command message.")
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(requestId))
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    null,
                                    command,
                                    false,
                                    error: "requestId is required and must be 1-64 characters."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(command))
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    null,
                                    false,
                                    error: "command is required and must be 1-64 characters."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (
                        root.EnumerateObject()
                            .Any(property =>
                                property.Name is not "version" and not "type" and not "requestId" and not "command"
                            )
                    )
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, false, error: "Unsupported command field."))
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (string.Equals(command, "getStatus", StringComparison.Ordinal))
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, true, data: _runtime.CaptureStatus()))
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (
                        !string.Equals(command, "startBot", StringComparison.Ordinal)
                        && !string.Equals(command, "stopBot", StringComparison.Ordinal)
                        && !string.Equals(command, "showWindow", StringComparison.Ordinal)
                        && !string.Equals(command, "hideWindow", StringComparison.Ordinal)
                        && !string.Equals(command, "shutdown", StringComparison.Ordinal)
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "Unknown command. Allowed commands: getStatus, startBot, stopBot, showWindow, hideWindow, shutdown."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    var work = new QueuedCommand(command, requestId, connection);
                    try
                    {
                        await _commands.Writer.WriteAsync(work, connection.Token).ConfigureAwait(false);
                        var response = await work.Completion.Task.WaitAsync(connection.Token).ConfigureAwait(false);
                        var responseSent = await connection.TryWriteAsync(response).ConfigureAwait(false);
                        if (string.Equals(command, "shutdown", StringComparison.Ordinal))
                            _runtime.OnCommandResponseSent(command, responseSent, _shutdown.Token);
                    }
                    catch (OperationCanceledException) when (connection.Token.IsCancellationRequested)
                    {
                        if (string.Equals(command, "shutdown", StringComparison.Ordinal))
                            _runtime.OnCommandResponseSent(command, sent: false, token: _shutdown.Token);
                    }
                    catch (ChannelClosedException)
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, false, error: "Bridge is shutting down."))
                            .ConfigureAwait(false);
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (connection.Token.IsCancellationRequested) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            Volatile.Write(ref _activeConnection, null);
            connection.Stop();
            try
            {
                await Task.WhenAll(writerTask, updateTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (TimeoutException) { }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
    }

    private async Task CommandLoopAsync(CancellationToken token)
    {
        try
        {
            await foreach (var command in _commands.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (command.Connection.Token.IsCancellationRequested)
                {
                    command.Completion.TrySetResult(
                        MakeResponse(
                            command.RequestId,
                            command.Command,
                            false,
                            error: "Client disconnected before command execution."
                        )
                    );
                    continue;
                }

                BridgeCommandResult response;
                try
                {
                    response = command.Command is "startBot" or "stopBot"
                        ? await _runtime.ExecuteLifecycleCommandAsync(command.Command, token).ConfigureAwait(false)
                        : await _runtime.ExecuteUiCommandAsync(command.Command, token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    response = new BridgeCommandResult(false, error: $"Command failed: {ex.Message}");
                }

                command.Completion.TrySetResult(
                    MakeResponse(
                        command.RequestId,
                        command.Command,
                        response.Success,
                        error: response.Error,
                        warning: response.Warning,
                        data: response.Data
                    )
                );
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private bool TokenMatches(string candidate)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(_token);
        var candidateBytes = Encoding.UTF8.GetBytes(candidate ?? string.Empty);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, candidateBytes);
    }

    private static string LimitField(string value) => value != null && value.Length <= 64 ? value : null;

    private static BridgeWireResponse MakeResponse(
        string requestId,
        string command,
        bool success,
        string error = null,
        string warning = null,
        object data = null
    ) => new(requestId, command, success, error, warning, data);

    private static async Task<bool> TryWriteAsync(
        Stream stream,
        SemaphoreSlim writeLock,
        object message,
        CancellationToken token
    )
    {
        var lockTaken = false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await writeLock.WaitAsync(timeout.Token).ConfigureAwait(false);
            lockTaken = true;
            var bytes = BridgeProtocol.SerializeLine(message);
            await stream.WriteAsync(bytes.AsMemory(), timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) { }
        catch (TimeoutException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (InvalidDataException) { }
        finally
        {
            if (lockTaken)
                writeLock.Release();
        }

        return false;
    }

    private sealed class BridgeConnection : IDisposable
    {
        private readonly NamedPipeServerStream _pipe;
        private readonly CancellationTokenSource _cancel;
        private readonly CancellationToken _token;
        private readonly SemaphoreSlim _writeLock;
        private readonly IBridgeRuntime _runtime;
        private readonly Channel<object> _events = Channel.CreateBounded<object>(
            new BoundedChannelOptions(128)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            }
        );
        private int _disposed;

        public CancellationToken Token => _token;

        public BridgeConnection(
            NamedPipeServerStream pipe,
            CancellationToken serverToken,
            SemaphoreSlim writeLock,
            IBridgeRuntime runtime
        )
        {
            _pipe = pipe;
            _writeLock = writeLock;
            _runtime = runtime;
            _cancel = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
            _token = _cancel.Token;
        }

        public void QueueSnapshot()
        {
            QueueStatus();
            QueueCharacterStats();
        }

        public void QueueStatus()
        {
            TryQueueEvent("status", _runtime.CaptureStatus());
        }

        public void QueueCharacterStats()
        {
            TryQueueEvent("characterStats", _runtime.CaptureCharacterStats());
        }

        public void QueueLog(string message, LogLevel level)
        {
            var boundedMessage = message ?? string.Empty;
            if (boundedMessage.Length > 8192)
                boundedMessage = boundedMessage[..8192] + " [truncated]";

            TryQueueEvent("log", new { level = level.ToString(), message = boundedMessage });
        }

        public async Task WriteEventsAsync(SemaphoreSlim writeLock)
        {
            try
            {
                await foreach (var message in _events.Reader.ReadAllAsync(Token).ConfigureAwait(false))
                {
                    if (!await BridgeServer.TryWriteAsync(_pipe, writeLock, message, Token).ConfigureAwait(false))
                    {
                        Stop();
                        return;
                    }
                }
            }
            catch (OperationCanceledException) when (Token.IsCancellationRequested) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        public async Task PeriodicUpdatesAsync()
        {
            try
            {
                while (!Token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), Token).ConfigureAwait(false);
                    QueueSnapshot();
                }
            }
            catch (OperationCanceledException) when (Token.IsCancellationRequested) { }
        }

        public async Task<bool> TryWriteAsync(object message)
        {
            var written = await BridgeServer.TryWriteAsync(_pipe, _writeLock, message, Token).ConfigureAwait(false);
            if (!written)
                Stop();
            return written;
        }

        private void TryQueueEvent(string eventName, object data)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            _events.Writer.TryWrite(
                new
                {
                    version = BridgeProtocol.Version,
                    type = "event",
                    @event = eventName,
                    data,
                }
            );
        }

        public void Stop()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _cancel.Cancel();
            _events.Writer.TryComplete();
            try
            {
                _pipe.Dispose();
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            Stop();
            _cancel.Dispose();
        }
    }

    private sealed class BridgeWireResponse
    {
        public int Version => BridgeProtocol.Version;
        public string Type => "response";
        public string RequestId { get; }
        public string Command { get; }
        public bool Success { get; }
        public string Error { get; }
        public string Warning { get; }
        public object Data { get; }

        public BridgeWireResponse(
            string requestId,
            string command,
            bool success,
            string error,
            string warning,
            object data
        )
        {
            RequestId = requestId;
            Command = command;
            Success = success;
            Error = error;
            Warning = warning;
            Data = data;
        }
    }

    private sealed class QueuedCommand
    {
        public string Command { get; }
        public string RequestId { get; }
        public BridgeConnection Connection { get; }
        public TaskCompletionSource<BridgeWireResponse> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public QueuedCommand(string command, string requestId, BridgeConnection connection)
        {
            Command = command;
            RequestId = requestId;
            Connection = connection;
        }
    }
}
