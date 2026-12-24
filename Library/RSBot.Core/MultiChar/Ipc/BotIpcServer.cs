using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
/// Parent-side bidirectional Named Pipe server dedicated to a single managed child process.
/// Handles framed JSON messages, correlated command/response timeouts, telemetry, and logs.
/// </summary>
public sealed class BotIpcServer : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _pipeName;
    private readonly NamedPipeServerStream _pipe;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<IpcMessage>> _pending = new(
        StringComparer.Ordinal
    );
    private readonly CancellationTokenSource _cts = new();

    private StreamReader _reader;
    private StreamWriter _writer;
    private Task _readTask;
    private int _consecutiveTimeouts;
    private long _lastLatencyTicks;
    private int _isConnected;
    private volatile bool _disposed;
    private long _lastHeartbeatUtcTicks;

    public string PipeName => _pipeName;
    public bool IsConnected
    {
        get
        {
            if (Volatile.Read(ref _isConnected) != 1 || _disposed)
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

    public int ConsecutiveTimeouts => Volatile.Read(ref _consecutiveTimeouts);

    public double LastLatencyMs => TimeSpan.FromTicks(Interlocked.Read(ref _lastLatencyTicks)).TotalMilliseconds;

    public DateTime? LastHeartbeatUtc
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastHeartbeatUtcTicks);
            return ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : null;
        }
    }

    public event Action<IpcTelemetryPayload> TelemetryReceived;
    public event Action<LogLevel, string> LogReceived;
    public event Action<string> ErrorReceived;
    public event Action Disconnected;

    public BotIpcServer(string pipeName)
    {
        if (!IpcPipeName.IsValid(pipeName))
            throw new ArgumentException($"Invalid IPC pipe name '{pipeName}'.", nameof(pipeName));

        _pipeName = pipeName;
        _pipe = new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
            inBufferSize: 65536,
            outBufferSize: 65536
        );
    }

    public async Task WaitForConnectionAsync(int timeoutMs, CancellationToken token = default)
    {
        ThrowIfDisposed();

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _cts.Token);
        linked.CancelAfter(Math.Max(100, timeoutMs));

        try
        {
            await _pipe.WaitForConnectionAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && !_cts.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Child process did not connect to IPC pipe '{_pipeName}' within {timeoutMs}ms."
            );
        }

        _reader = new StreamReader(_pipe, Utf8NoBom, detectEncodingFromByteOrderMarks: false, 4096, leaveOpen: true);
        _writer = new StreamWriter(_pipe, Utf8NoBom, 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        Volatile.Write(ref _isConnected, 1);
        Interlocked.Exchange(ref _lastHeartbeatUtcTicks, DateTime.UtcNow.Ticks);
        _readTask = Task.Run(() => ReadLoopAsync(_cts.Token), _cts.Token);
    }

    public async Task<IpcMessage> SendCommandAsync(
        string commandType,
        object payload = null,
        int timeoutMs = IpcProtocolConstants.DefaultCommandTimeoutMs,
        CancellationToken token = default
    )
    {
        if (!IsConnected)
            throw new InvalidOperationException("IPC server is not connected.");

        var request = IpcMessage.CreateCommand(commandType, payload);
        var tcs = new TaskCompletionSource<IpcMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(request.Id, tcs))
            throw new InvalidOperationException("Duplicate IPC request ID generated.");

        var sw = Stopwatch.StartNew();
        try
        {
            await WriteMessageAsync(request, token).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token, _cts.Token);
            timeoutCts.CancelAfter(Math.Max(50, timeoutMs));
            using var reg = timeoutCts.Token.Register(() => tcs.TrySetCanceled(timeoutCts.Token));

            var response = await tcs.Task.ConfigureAwait(false);
            sw.Stop();
            Interlocked.Exchange(ref _lastLatencyTicks, sw.Elapsed.Ticks);
            Interlocked.Exchange(ref _consecutiveTimeouts, 0);
            Interlocked.Exchange(ref _lastHeartbeatUtcTicks, DateTime.UtcNow.Ticks);
            return response;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && !_cts.IsCancellationRequested)
        {
            Interlocked.Increment(ref _consecutiveTimeouts);
            throw new TimeoutException($"IPC command '{commandType}' timed out after {timeoutMs}ms.");
        }
        finally
        {
            _pending.TryRemove(request.Id, out _);
        }
    }

    public async Task<IpcLiveGameDataPayload> RequestLiveGameDataAsync(
        int timeoutMs = IpcProtocolConstants.DefaultCommandTimeoutMs,
        CancellationToken token = default
    )
    {
        var response = await SendCommandAsync(IpcCommandTypes.GetLiveData, null, timeoutMs, token)
            .ConfigureAwait(false);
        var envelope = response.ReadPayload<IpcLiveDataResponse>();
        return envelope?.Data
            ?? new IpcLiveGameDataPayload
            {
                HasLiveSession = false,
                DataSourceMessage = envelope?.Message ?? "Empty live game data response.",
            };
    }

    public async Task<IpcPartyMatchingPayload> RequestPartyMatchingListAsync(
        byte page,
        int timeoutMs = IpcProtocolConstants.DefaultCommandTimeoutMs,
        CancellationToken token = default
    )
    {
        var response = await SendCommandAsync(IpcCommandTypes.GetPartyMatching, new { page }, timeoutMs, token)
            .ConfigureAwait(false);
        var envelope = response.ReadPayload<IpcPartyMatchingResponse>();
        return envelope?.Data
            ?? new IpcPartyMatchingPayload
            {
                Success = false,
                Message = envelope?.Message ?? "Empty party matching response.",
            };
    }

    public async Task<IpcAckPayload> MoveToAsync(
        IpcMoveToPayload target,
        int timeoutMs = IpcProtocolConstants.DefaultCommandTimeoutMs,
        CancellationToken token = default
    )
    {
        var response = await SendCommandAsync(IpcCommandTypes.MoveTo, target, timeoutMs, token).ConfigureAwait(false);
        return response.ReadPayload<IpcAckPayload>()
            ?? new IpcAckPayload { Success = false, Message = "Empty IPC move response." };
    }

    public async Task<IpcAckPayload> SendAckCommandAsync(
        string commandType,
        int timeoutMs = IpcProtocolConstants.DefaultCommandTimeoutMs,
        CancellationToken token = default
    )
    {
        var response = await SendCommandAsync(commandType, null, timeoutMs, token).ConfigureAwait(false);
        return response.ReadPayload<IpcAckPayload>()
            ?? new IpcAckPayload { Success = false, Message = "Empty IPC acknowledgment payload." };
    }

    private async Task WriteMessageAsync(IpcMessage message, CancellationToken token)
    {
        var line = message.SerializeLine();
        await _writeLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_disposed || _writer == null || !_pipe.IsConnected)
                throw new IOException("IPC pipe is closed.");

            await _writer.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
            await _writer.FlushAsync(token).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken token)
    {
        try
        {
            var readerState = new BufferedLineReader(_reader, IpcProtocolConstants.MaxMessageBytes);
            while (!token.IsCancellationRequested && _pipe.IsConnected)
            {
                var line = await readerState.ReadLineAsync(token).ConfigureAwait(false);
                if (line == null)
                    break;

                if (!IpcMessage.TryDeserializeLine(line, out var message, out var error))
                {
                    ErrorReceived?.Invoke(error);
                    continue;
                }

                Interlocked.Exchange(ref _lastHeartbeatUtcTicks, DateTime.UtcNow.Ticks);
                Interlocked.Exchange(ref _consecutiveTimeouts, 0);
                DispatchIncoming(message);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException)
        {
            // Pipe disconnected by peer.
        }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            ErrorReceived?.Invoke($"IPC read error: {ex.Message}");
            MarkDisconnected();
            try
            {
                _pipe.Dispose();
            }
            catch { }
        }
        finally
        {
            MarkDisconnected();
        }
    }

    private void DispatchIncoming(IpcMessage message)
    {
        switch (message.Kind)
        {
            case IpcMessageKind.Response:
                if (!string.IsNullOrEmpty(message.ReplyTo) && _pending.TryGetValue(message.ReplyTo, out var tcs))
                    tcs.TrySetResult(message);
                break;
            case IpcMessageKind.Telemetry:
                var telemetry = message.ReadPayload<IpcTelemetryPayload>();
                if (telemetry != null)
                    TelemetryReceived?.Invoke(telemetry);
                break;
            case IpcMessageKind.Log:
                var log = message.ReadPayload<IpcLogPayload>();
                if (log != null)
                    LogReceived?.Invoke(log.Level, log.Message);
                break;
            case IpcMessageKind.Event:
                var evt = message.ReadPayload<IpcAckPayload>();
                if (evt != null && !string.IsNullOrWhiteSpace(evt.Message))
                    ErrorReceived?.Invoke(evt.Message);
                break;
        }
    }

    // Replaced by shared BufferedLineReader (see IpcProtocol.cs).
    private static Task<string> ReadBoundedLineAsync(StreamReader reader, CancellationToken token) =>
        new BufferedLineReader(reader, IpcProtocolConstants.MaxMessageBytes).ReadLineAsync(token);

    private void MarkDisconnected()
    {
        var wasConnected = Interlocked.Exchange(ref _isConnected, 0) == 1;

        foreach (var pair in _pending)
        {
            if (_pending.TryRemove(pair.Key, out var tcs))
                tcs.TrySetException(new IOException("IPC connection closed."));
        }

        if (wasConnected && !_disposed)
            Disconnected?.Invoke();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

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

        MarkDisconnected();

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
            _pipe.Dispose();
        }
        catch { }

        _writeLock.Dispose();
        _cts.Dispose();
    }
}
