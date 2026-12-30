using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace RSBot.Bridge.TestDashboard;

internal sealed record BridgeInstanceInfo(int ProcessId, int ProtocolVersion);

internal sealed record BridgeManifest(
    string PipeName,
    string Token,
    int ProcessId,
    int ProtocolVersion,
    long ProcessStartTimeUtcTicks
);

internal interface IBridgeClientFactory
{
    IReadOnlyList<BridgeInstanceInfo> ListInstances();
    Task<IBridgeClient> ConnectAsync(int processId, CancellationToken cancellationToken);
}

internal interface IBridgeClient : IAsyncDisposable
{
    event Action<JsonElement>? EventReceived;
    event Action? Disconnected;
    Task<JsonElement> SendCommandAsync(
        string command,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken cancellationToken
    );
}

internal sealed class ManifestBridgeClientFactory : IBridgeClientFactory
{
    private const int ProtocolVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly string ManifestDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OasisBot",
        "bridge"
    );

    public IReadOnlyList<BridgeInstanceInfo> ListInstances() =>
        ReadManifests()
            .Where(IsSameRunningProcess)
            .Select(manifest => new BridgeInstanceInfo(manifest.ProcessId, manifest.ProtocolVersion))
            .OrderBy(instance => instance.ProcessId)
            .ToArray();

    public async Task<IBridgeClient> ConnectAsync(int processId, CancellationToken cancellationToken)
    {
        var manifest =
            ReadManifests().SingleOrDefault(item => item.ProcessId == processId)
            ?? throw new InvalidOperationException("The selected bridge instance is no longer available.");
        if (
            manifest.ProtocolVersion != ProtocolVersion
            || string.IsNullOrWhiteSpace(manifest.Token)
            || string.IsNullOrWhiteSpace(manifest.PipeName)
        )
            throw new InvalidOperationException(
                "The selected bridge manifest is invalid or uses an unsupported protocol."
            );
        if (!IsSameRunningProcess(manifest))
            throw new InvalidOperationException("The selected bridge process is no longer running.");
        var client = new NamedPipeBridgeClient(manifest);
        try
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static bool IsSameRunningProcess(BridgeManifest manifest)
    {
        try
        {
            using var process = Process.GetProcessById(manifest.ProcessId);
            return !process.HasExited
                && (
                    manifest.ProcessStartTimeUtcTicks <= 0
                    || process.StartTime.ToUniversalTime().Ticks == manifest.ProcessStartTimeUtcTicks
                );
        }
        catch (Exception ex)
            when (ex is ArgumentException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IReadOnlyList<BridgeManifest> ReadManifests()
    {
        if (!Directory.Exists(ManifestDirectory))
            return [];
        var manifests = new List<BridgeManifest>();
        foreach (
            var path in Directory.EnumerateFiles(ManifestDirectory, "bridge-*.json", SearchOption.TopDirectoryOnly)
        )
        {
            try
            {
                var manifest = JsonSerializer.Deserialize<BridgeManifest>(File.ReadAllText(path), JsonOptions);
                if (manifest is not null && manifest.ProcessId > 0 && !string.IsNullOrWhiteSpace(manifest.PipeName))
                    manifests.Add(manifest);
            }
            catch (IOException) { }
            catch (JsonException) { }
            catch (UnauthorizedAccessException) { }
        }
        return manifests;
    }
}

internal sealed class NamedPipeBridgeClient : IBridgeClient
{
    private const int ProtocolVersion = 1;
    private const int MaximumMessageBytes = 65536;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private readonly BridgeManifest _manifest;
    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _pending = new(
        StringComparer.Ordinal
    );
    private StreamReader? _reader;
    private BoundedLineReader? _lineReader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _lifetime;
    private Task? _readLoop;
    private int _disposed;

    internal NamedPipeBridgeClient(BridgeManifest manifest)
    {
        _manifest = manifest;
        _pipe = new NamedPipeClientStream(".", manifest.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
    }

    public event Action<JsonElement>? EventReceived;
    public event Action? Disconnected;

    internal async Task ConnectAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        await _pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
        var reader = new StreamReader(_pipe, new UTF8Encoding(false, true), false, 4096, leaveOpen: true);
        _reader = reader;
        var lineReader = new BoundedLineReader(reader);
        _lineReader = lineReader;
        var writer = new StreamWriter(_pipe, new UTF8Encoding(false, true), 4096, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\n",
        };
        _writer = writer;
        await writer
            .WriteLineAsync(
                JsonSerializer
                    .Serialize(
                        new
                        {
                            version = ProtocolVersion,
                            type = "authenticate",
                            token = _manifest.Token,
                        },
                        JsonOptions
                    )
                    .AsMemory(),
                cancellationToken
            )
            .ConfigureAwait(false);
        var authLine = await lineReader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
        using var auth = JsonDocument.Parse(authLine);
        var root = auth.RootElement;
        if (
            !root.TryGetProperty("type", out var type)
            || type.GetString() != "authenticated"
            || !root.TryGetProperty("success", out var success)
            || !success.GetBoolean()
        )
            throw new InvalidOperationException(
                "Bridge authentication failed. Check that the selected application is still running."
            );
        var lifetime = new CancellationTokenSource();
        _lifetime = lifetime;
        _readLoop = Task.Run(() => ReadLoopAsync(lifetime.Token));
    }

    public async Task<JsonElement> SendCommandAsync(
        string command,
        IReadOnlyDictionary<string, string> fields,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var writer = _writer;
        if (writer is null || !_pipe.IsConnected)
            throw new IOException("Bridge connection is closed. Reconnect explicitly; commands are never retried.");
        var requestId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(requestId, completion))
            throw new InvalidOperationException("Could not register bridge request.");
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["version"] = ProtocolVersion,
            ["type"] = "command",
            ["requestId"] = requestId,
            ["command"] = command,
        };
        foreach (var field in fields)
            payload.Add(field.Key, field.Value);
        try
        {
            await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var json = JsonSerializer.Serialize(payload, JsonOptions);
                if (Encoding.UTF8.GetByteCount(json) > MaximumMessageBytes)
                    throw new InvalidDataException("Bridge request exceeds its protocol size limit.");
                await writer.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _writeGate.Release();
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            return await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            _pending.TryRemove(requestId, out _);
            throw;
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && _reader is not null)
            {
                var line = await _lineReader!.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                using var document = JsonDocument.Parse(line);
                var message = document.RootElement.Clone();
                if (
                    message.TryGetProperty("requestId", out var requestIdElement)
                    && requestIdElement.ValueKind == JsonValueKind.String
                )
                {
                    var requestId = requestIdElement.GetString() ?? string.Empty;
                    if (_pending.TryRemove(requestId, out var completion))
                        completion.TrySetResult(message);
                }
                else
                {
                    EventReceived?.Invoke(message);
                }
            }
        }
        catch (Exception ex)
            when (ex is IOException or ObjectDisposedException or JsonException or OperationCanceledException)
        {
            foreach (var request in _pending.ToArray())
                if (_pending.TryRemove(request.Key, out var completion))
                    completion.TrySetException(
                        new IOException(
                            "Bridge disconnected before the reply arrived; do not retry an action that may have been dispatched."
                        )
                    );
        }
        finally
        {
            if (Volatile.Read(ref _disposed) == 0)
                Disconnected?.Invoke();
        }
    }

    private sealed class BoundedLineReader(StreamReader reader)
    {
        private readonly char[] _buffer = new char[2048];
        private int _offset;
        private int _count;

        internal async Task<string> ReadLineAsync(CancellationToken cancellationToken)
        {
            var line = new StringBuilder();
            while (true)
            {
                if (_offset >= _count)
                {
                    _count = await reader.ReadAsync(_buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                    _offset = 0;
                    if (_count == 0)
                        throw new EndOfStreamException("Bridge connection closed.");
                }
                var start = _offset;
                while (_offset < _count)
                {
                    if (_buffer[_offset++] == '\n')
                    {
                        line.Append(_buffer, start, _offset - start - 1);
                        if (line.Length > 0 && line[line.Length - 1] == '\r')
                            line.Length--;
                        if (Encoding.UTF8.GetByteCount(line.ToString()) > MaximumMessageBytes)
                            throw new InvalidDataException("Bridge reply exceeded its protocol size limit.");
                        return line.ToString();
                    }
                }
                line.Append(_buffer, start, _count - start);
                if (line.Length > MaximumMessageBytes)
                    throw new InvalidDataException("Bridge reply exceeded its protocol size limit.");
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _lifetime?.Cancel();
        _pipe.Dispose();
        if (_readLoop is not null)
        {
            try
            {
                await _readLoop.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (TimeoutException) { }
            catch (OperationCanceledException) { }
        }
        _lifetime?.Dispose();
        _writeGate.Dispose();
    }
}
