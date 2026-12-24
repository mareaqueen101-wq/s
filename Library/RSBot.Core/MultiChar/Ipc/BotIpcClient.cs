using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
/// Child-side bidirectional Named Pipe client that pushes periodic telemetry and logs
/// to the parent Bot Manager and executes validated remote lifecycle commands.
/// </summary>
public sealed class BotIpcClient : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _pipeName;
    private readonly IBotIpcCommandHandler _handler;
    private readonly int _telemetryIntervalMs;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();

    private NamedPipeClientStream _pipe;
    private StreamReader _reader;
    private StreamWriter _writer;
    private Task _readTask;
    private Task _telemetryTask;
    private int _isConnected;
    private volatile bool _disposed;

    public bool IsConnected
    {
        get
        {
            if (Volatile.Read(ref _isConnected) != 1 || _disposed || _pipe == null)
                return false;

            try
            {
                return _pipe.IsConnected;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }

    public event Action<string> ErrorReceived;
    public event Action Disconnected;
    public event Action ShutdownRequested;

    public BotIpcClient(
        string pipeName,
        IBotIpcCommandHandler handler,
        int telemetryIntervalMs = IpcProtocolConstants.DefaultTelemetryIntervalMs
    )
    {
        if (!IpcPipeName.IsValid(pipeName))
            throw new ArgumentException($"Invalid IPC pipe name '{pipeName}'.", nameof(pipeName));

        ArgumentNullException.ThrowIfNull(handler);

        _pipeName = pipeName;
        _handler = handler;
        _telemetryIntervalMs = Math.Max(100, telemetryIntervalMs);
    }

    public async Task ConnectAsync(
        int timeoutMs = IpcProtocolConstants.DefaultConnectTimeoutMs,
        CancellationToken token = default
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _pipe = new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _cts.Token);
        linked.CancelAfter(Math.Max(200, timeoutMs));

        try
        {
            await _pipe.ConnectAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && !_cts.IsCancellationRequested)
        {
            throw new TimeoutException($"Timed out connecting to IPC pipe '{_pipeName}'.");
        }

        _reader = new StreamReader(_pipe, Utf8NoBom, detectEncodingFromByteOrderMarks: false, 4096, leaveOpen: true);
        _writer = new StreamWriter(_pipe, Utf8NoBom, 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        Volatile.Write(ref _isConnected, 1);

        _readTask = Task.Run(() => ReadLoopAsync(_cts.Token), _cts.Token);
        _telemetryTask = Task.Run(() => TelemetryLoopAsync(_cts.Token), _cts.Token);
    }

    public async Task PushTelemetryAsync(CancellationToken token = default)
    {
        if (!IsConnected)
            return;

        try
        {
            var telemetry = _handler.GetTelemetry();
            var message = IpcMessage.CreateTelemetry(telemetry);
            await WriteMessageAsync(message, token).ConfigureAwait(false);
        }
        catch (Exception) when (_disposed || token.IsCancellationRequested || !IsConnected) { }
    }

    public async Task SendLogAsync(LogLevel level, string message, CancellationToken token = default)
    {
        if (!IsConnected)
            return;

        try
        {
            var envelope = IpcMessage.CreateLog(level, message);
            await WriteMessageAsync(envelope, token).ConfigureAwait(false);
        }
        catch
        {
            // Log forwarding must never disrupt bot execution.
        }
    }

    private async Task TelemetryLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && IsConnected)
            {
                await PushTelemetryAsync(token).ConfigureAwait(false);
                if (!token.IsCancellationRequested && IsConnected)
                    await Task.Delay(_telemetryIntervalMs, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch
        {
            // Disconnect handling occurs in ReadLoopAsync.
        }
    }

    private async Task ReadLoopAsync(CancellationToken token)
    {
        try
        {
            var readerState = new BufferedLineReader(_reader, IpcProtocolConstants.MaxMessageBytes);
            while (!token.IsCancellationRequested && _pipe != null && _pipe.IsConnected)
            {
                var line = await readerState.ReadLineAsync(token).ConfigureAwait(false);
                if (line == null)
                    break;

                if (!IpcMessage.TryDeserializeLine(line, out var message, out var error))
                {
                    await TrySendErrorEventAsync(error, token).ConfigureAwait(false);
                    continue;
                }

                if (message.Kind == IpcMessageKind.Command)
                    await HandleCommandAsync(message, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            ErrorReceived?.Invoke($"IPC read error: {ex.Message}");
            var wasConnected = Interlocked.Exchange(ref _isConnected, 0) == 1;
            try
            {
                _pipe?.Dispose();
            }
            catch { }
            if (wasConnected && !_disposed)
                Disconnected?.Invoke();
        }
        finally
        {
            var wasConnected = Interlocked.Exchange(ref _isConnected, 0) == 1;
            if (wasConnected && !_disposed)
                Disconnected?.Invoke();
        }
    }

    private async Task HandleCommandAsync(IpcMessage request, CancellationToken token)
    {
        IpcAckPayload ack;
        var shouldShutdown = false;

        try
        {
            switch (request.Type)
            {
                case IpcCommandTypes.Ping:
                    ack = new IpcAckPayload
                    {
                        Success = true,
                        Message = "pong",
                        Telemetry = _handler.GetTelemetry(),
                    };
                    break;
                case IpcCommandTypes.GetStatus:
                    ack = new IpcAckPayload
                    {
                        Success = true,
                        Message = "status",
                        Telemetry = _handler.GetTelemetry(),
                    };
                    break;
                case IpcCommandTypes.StartBot:
                    ack = _handler.StartBot();
                    break;
                case IpcCommandTypes.StopBot:
                    ack = _handler.StopBot();
                    break;
                case IpcCommandTypes.PauseBot:
                    ack = _handler.PauseBot();
                    break;
                case IpcCommandTypes.ResumeBot:
                    ack = _handler.ResumeBot();
                    break;
                case IpcCommandTypes.ReloadConfig:
                    ack = _handler.ReloadConfig();
                    break;
                case IpcCommandTypes.GetLiveData:
                    var liveData = _handler.GetLiveGameData();
                    var liveResponse = IpcMessage.CreateResponse(
                        request.Id,
                        IpcCommandTypes.GetLiveData,
                        new IpcLiveDataResponse
                        {
                            Success = liveData != null,
                            Message = liveData?.DataSourceMessage ?? "No live data available.",
                            Data = liveData,
                        }
                    );
                    try
                    {
                        await WriteMessageAsync(liveResponse, token).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Pipe may already have closed.
                    }
                    return;
                case IpcCommandTypes.GetPartyMatching:
                    var requestedPage = (byte)(request.Payload?["page"]?.ToObject<byte>() ?? 0);
                    var partyData = _handler.GetPartyMatchingList(requestedPage);
                    var partyResponse = IpcMessage.CreateResponse(
                        request.Id,
                        IpcCommandTypes.GetPartyMatching,
                        new IpcPartyMatchingResponse
                        {
                            Success = partyData != null && partyData.Success,
                            Message = partyData?.Message ?? string.Empty,
                            Data = partyData,
                        }
                    );
                    try
                    {
                        await WriteMessageAsync(partyResponse, token).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Pipe may already have closed.
                    }
                    return;
                case IpcCommandTypes.MoveTo:
                    var moveTarget = request.Payload?.ToObject<IpcMoveToPayload>();
                    var moveAck = _handler.MoveTo(moveTarget);
                    var moveResponse = IpcMessage.CreateResponse(request.Id, IpcCommandTypes.MoveTo, moveAck);
                    try
                    {
                        await WriteMessageAsync(moveResponse, token).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Pipe may already have closed.
                    }
                    return;
                case IpcCommandTypes.Shutdown:
                    ack = new IpcAckPayload
                    {
                        Success = true,
                        Message = "Shutting down child instance.",
                        Telemetry = _handler.GetTelemetry(),
                    };
                    shouldShutdown = true;
                    break;
                default:
                    ack = new IpcAckPayload
                    {
                        Success = false,
                        Message = $"Unknown IPC command '{request.Type}'.",
                        Telemetry = _handler.GetTelemetry(),
                    };
                    break;
            }
        }
        catch (Exception ex)
        {
            ack = new IpcAckPayload { Success = false, Message = ex.Message };
        }

        ack ??= new IpcAckPayload { Success = false, Message = "Command handler returned null." };
        var response = IpcMessage.CreateResponse(request.Id, IpcCommandTypes.Ack, ack);
        try
        {
            await WriteMessageAsync(response, token).ConfigureAwait(false);
        }
        catch
        {
            // Pipe may already have closed.
        }

        if (shouldShutdown)
        {
            _handler.RequestShutdown();
            ShutdownRequested?.Invoke();
        }
    }

    private async Task TrySendErrorEventAsync(string error, CancellationToken token)
    {
        try
        {
            await WriteMessageAsync(IpcMessage.CreateErrorEvent(error), token).ConfigureAwait(false);
        }
        catch { }
    }

    private async Task WriteMessageAsync(IpcMessage message, CancellationToken token)
    {
        var line = message.SerializeLine();
        await _writeLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_disposed || _writer == null || _pipe == null || !_pipe.IsConnected)
                throw new IOException("IPC client pipe is closed.");

            await _writer.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
            await _writer.FlushAsync(token).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    // Replaced by shared BufferedLineReader (see IpcProtocol.cs).
    private static Task<string> ReadBoundedLineAsync(StreamReader reader, CancellationToken token) =>
        new BufferedLineReader(reader, IpcProtocolConstants.MaxMessageBytes).ReadLineAsync(token);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Volatile.Write(ref _isConnected, 0);

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException) { }

        try
        {
            _reader?.Dispose();
        }
        catch { }

        try
        {
            _writer?.Dispose();
        }
        catch { }

        try
        {
            _pipe?.Dispose();
        }
        catch { }

        _writeLock.Dispose();
        _cts.Dispose();
    }
}
