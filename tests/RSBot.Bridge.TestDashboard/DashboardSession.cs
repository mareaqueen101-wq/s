using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RSBot.Bridge.TestDashboard;

internal sealed record TestMark(string Status, string Note, string? ErrorCode = null);

internal sealed record DashboardState(
    bool Connected,
    int? ProcessId,
    int? PreferredProcessId,
    IReadOnlyDictionary<string, TestMark> Marks,
    bool HasPendingConfirmation
);

internal sealed class DashboardSession(IBridgeClientFactory factory, int? preferredProcessId) : IAsyncDisposable
{
    private static readonly string[] ValidStatuses = ["pass", "fail", "skip"];
    private readonly object _sync = new();
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private readonly SemaphoreSlim _commandGate = new(1, 1);
    private readonly ConcurrentQueue<object> _events = new();
    private readonly Dictionary<string, TestMark> _marks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _lastErrorCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PreparedAction> _prepared = new(StringComparer.Ordinal);
    private readonly HashSet<string> _attemptedDestructiveTests = new(StringComparer.Ordinal);
    private IBridgeClient? _client;
    private int? _processId;
    private bool _isConnected;
    private int _disposed;

    internal IReadOnlyList<BridgeInstanceInfo> ListInstances() => factory.ListInstances();

    internal async Task ConnectAsync(int processId, CancellationToken cancellationToken)
    {
        await _connectionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_client is not null && _processId == processId && _isConnected)
                return;
            if (_client is not null)
            {
                _client.EventReceived -= OnBridgeEvent;
                _client.Disconnected -= OnBridgeDisconnected;
                await _client.DisposeAsync().ConfigureAwait(false);
                _client = null;
                _processId = null;
                _isConnected = false;
                lock (_sync)
                    ClearPreparedActions();
            }
            var client = await factory.ConnectAsync(processId, cancellationToken).ConfigureAwait(false);
            client.EventReceived += OnBridgeEvent;
            client.Disconnected += OnBridgeDisconnected;
            _client = client;
            _processId = processId;
            _isConnected = true;
            Enqueue(
                new
                {
                    kind = "connection",
                    connected = true,
                    processId,
                }
            );
        }
        finally
        {
            _connectionGate.Release();
        }
    }

    internal DashboardState GetState()
    {
        lock (_sync)
        {
            ExpirePreparedActions();
            return new DashboardState(
                _isConnected,
                _processId,
                preferredProcessId,
                new Dictionary<string, TestMark>(_marks, StringComparer.Ordinal),
                _prepared.Count > 0
            );
        }
    }

    internal object[] DrainEvents()
    {
        var result = new List<object>();
        while (result.Count < 80 && _events.TryDequeue(out var item))
            result.Add(item);
        return result.ToArray();
    }

    internal void Mark(string testId, string status, string note)
    {
        if (!DashboardTestCatalog.TryGet(testId, out _))
            throw new DashboardRequestException("Unknown test ID.", 400);
        if (!ValidStatuses.Contains(status, StringComparer.Ordinal))
            throw new DashboardRequestException("Status must be Pass, Fail, or Skip.", 400);
        if (!DashboardTestCatalog.NoteOptions.Contains(note, StringComparer.Ordinal))
            throw new DashboardRequestException("Choose one of the safe note options.", 400);
        lock (_sync)
        {
            var errorCode = status == "fail" ? _lastErrorCodes.GetValueOrDefault(testId, "NO_CAPTURED_ERROR") : null;
            _marks[testId] = new TestMark(status, note, errorCode);
        }
    }

    internal async Task<object> RunAsync(
        string testId,
        Dictionary<string, string> input,
        bool userConfirmed,
        CancellationToken cancellationToken
    )
    {
        if (!DashboardTestCatalog.TryGet(testId, out var test))
            throw new DashboardRequestException("Unknown test ID. Only catalogued tests can run.", 400);
        if (test.RequiresClickConfirmation && !userConfirmed)
            throw new DashboardRequestException("This disruptive action requires a separate confirmation click.", 400);
        var fields = ValidateAndBuildFields(test, input);
        if (test.Destructive && test.ExecuteCommand is not null)
        {
            lock (_sync)
            {
                ExpirePreparedActions();
                if (_prepared.ContainsKey(test.Id) || _attemptedDestructiveTests.Contains(test.Id))
                    throw new DashboardRequestException(
                        "This destructive test has already been attempted in this dashboard session. Do not prepare or execute it again.",
                        409
                    );
                _attemptedDestructiveTests.Add(test.Id);
            }
        }
        var client = GetClient();
        await _commandGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            JsonElement reply;
            try
            {
                reply = await client.SendCommandAsync(test.Command, fields, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
                when (ex is IOException or TimeoutException or OperationCanceledException or InvalidOperationException)
            {
                var transportFailure = DashboardFailureClassifier.ResponseUncertain;
                RememberErrorCode(test.Id, transportFailure.Code);
                Enqueue(
                    new
                    {
                        kind = "command-failure",
                        testId = test.Id,
                        title = test.Title,
                        failure = transportFailure,
                    }
                );
                throw new DashboardRequestException(transportFailure.Reason, 502, transportFailure.Code);
            }

            var success = IsSuccess(reply);
            var failure = success
                ? null
                : DashboardFailureClassifier.FromBridgeReply(test.Command, ReadBridgeError(reply));
            if (failure is null)
                ForgetErrorCode(test.Id);
            else
                RememberErrorCode(test.Id, failure.Code);
            var confirmationId = test.ExecuteCommand is not null && success ? ReadConfirmationId(reply) : null;
            if (confirmationId is not null)
            {
                lock (_sync)
                    _prepared[test.Id] = new PreparedAction(
                        test,
                        new Dictionary<string, string>(fields, StringComparer.Ordinal),
                        confirmationId,
                        DateTimeOffset.UtcNow.AddSeconds(30)
                    );
            }
            var safeReply = DashboardRedaction.Redact(reply);
            Enqueue(
                new
                {
                    kind = "reply",
                    testId = test.Id,
                    title = test.Title,
                    reply = safeReply,
                    failure,
                }
            );
            return new
            {
                reply = safeReply,
                prepared = confirmationId is not null,
                requiresExecuteClick = confirmationId is not null,
                failure,
                autoResult = failure is null
                    ? "Bridge reply succeeded; confirm the real outcome in game where listed."
                    : $"Command failed [{failure.Code}]: {failure.Reason}",
                noRetry = test.Destructive,
            };
        }
        finally
        {
            _commandGate.Release();
            fields.Clear();
        }
    }

    internal async Task<object> ExecutePreparedAsync(
        string testId,
        bool userConfirmed,
        CancellationToken cancellationToken
    )
    {
        if (!userConfirmed)
            throw new DashboardRequestException("Execution requires a separate explicit confirmation click.", 400);
        PreparedAction prepared;
        lock (_sync)
        {
            ExpirePreparedActions();
            if (!_prepared.Remove(testId, out prepared!))
                throw new DashboardRequestException(
                    "No live one-use bridge confirmation is available. Do not prepare again after an uncertain result.",
                    409
                );
        }
        var gateAcquired = false;
        try
        {
            var client = GetClient();
            await _commandGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;
            // The dashboard confirmation and bridge ID are burned before the single dispatch.
            var fields = new Dictionary<string, string>(prepared.Fields, StringComparer.Ordinal)
            {
                ["value"] = prepared.ConfirmationId,
            };
            JsonElement reply;
            try
            {
                reply = await client
                    .SendCommandAsync(prepared.Test.ExecuteCommand!, fields, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
                when (ex is IOException or TimeoutException or OperationCanceledException or InvalidOperationException)
            {
                var transportFailure = DashboardFailureClassifier.ResponseUncertain;
                RememberErrorCode(testId, transportFailure.Code);
                throw new DashboardRequestException(
                    $"{transportFailure.Reason} The one-use confirmation was consumed; do not retry.",
                    502,
                    transportFailure.Code
                );
            }
            var success = IsSuccess(reply);
            var failure = success
                ? null
                : DashboardFailureClassifier.FromBridgeReply(prepared.Test.ExecuteCommand!, ReadBridgeError(reply));
            if (failure is not null)
                RememberErrorCode(testId, failure.Code);
            else
                ForgetErrorCode(testId);
            var safeReply = DashboardRedaction.Redact(reply);
            Enqueue(
                new
                {
                    kind = "reply",
                    testId,
                    title = prepared.Test.Title,
                    reply = safeReply,
                    failure,
                    destructiveExecution = true,
                }
            );
            return new
            {
                reply = safeReply,
                failure,
                consumed = true,
                noRetry = true,
                autoResult = failure is null
                    ? "One execution reply received. Verify the post-state; never retry."
                    : $"Execution rejected [{failure.Code}]: {failure.Reason} The one-use confirmation is consumed; never retry.",
            };
        }
        finally
        {
            if (gateAcquired)
                _commandGate.Release();
            prepared.ClearSensitiveReferences();
        }
    }

    internal string ExportReport()
    {
        Dictionary<string, TestMark> marks;
        lock (_sync)
            marks = new Dictionary<string, TestMark>(_marks, StringComparer.Ordinal);
        var output = new StringBuilder();
        output.AppendLine("Local Bridge Test Dashboard report");
        output.AppendLine($"Generated UTC: {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}");
        output.AppendLine(
            "Privacy: no bridge token, session key, input value, code, chat text, account/character name, raw bridge error, or raw bridge reply is included. Failed rows include safe error codes only."
        );
        output.AppendLine(
            "No live-session result is inferred from a successful command reply unless the reply itself proves the listed protocol check."
        );
        foreach (var section in DashboardTestCatalog.Sections)
        {
            output.AppendLine();
            output.AppendLine(section);
            foreach (var test in DashboardTestCatalog.All.Where(item => item.Section == section))
            {
                marks.TryGetValue(test.Id, out var mark);
                output
                    .Append("- ")
                    .Append(test.Title)
                    .Append(" | ")
                    .Append(mark?.Status.ToUpperInvariant() ?? "NOT RATED");
                if (mark is not null)
                {
                    output.Append(" | Note: ").Append(mark.Note);
                    if (mark.Status == "fail")
                        output.Append(" | Error code: ").Append(mark.ErrorCode ?? "NO_CAPTURED_ERROR");
                }
                output.AppendLine();
            }
        }
        output.AppendLine();
        output.AppendLine(
            "Deferred by me: Alchemy execution; Lure/Trade route or script editing/execution; other unimplemented destructive operations."
        );
        output.AppendLine("Blocked: NPC purchase (exact pre-dispatch price cannot be verified).");
        output.AppendLine("Warning: any uncertain destructive dispatch is consumed and must not be retried.");
        return output.ToString();
    }

    private static Dictionary<string, string> ValidateAndBuildFields(
        DashboardTest test,
        Dictionary<string, string> input
    )
    {
        var allowed = test.Inputs.Select(field => field.Key).ToHashSet(StringComparer.Ordinal);
        if (input.Keys.Any(key => !allowed.Contains(key)))
            throw new DashboardRequestException("Input contains a field not defined for this test.", 400);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var spec in test.Inputs)
        {
            input.TryGetValue(spec.Key, out var value);
            value ??= spec.DefaultValue ?? string.Empty;
            if (spec.Required && string.IsNullOrWhiteSpace(value))
                throw new DashboardRequestException($"{spec.Label} is required.", 400);
            if (value.Length > 1024 || value.Any(char.IsControl))
                throw new DashboardRequestException($"{spec.Label} is invalid or too long.", 400);
            if (spec.Options is not null && !spec.Options.Contains(value, StringComparer.Ordinal))
                throw new DashboardRequestException($"Choose a listed value for {spec.Label}.", 400);
            if (
                spec.Type == "number"
                && (
                    !decimal.TryParse(
                        value,
                        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,
                        out _
                    )
                )
            )
                throw new DashboardRequestException($"{spec.Label} must be a number.", 400);
            if (!string.IsNullOrEmpty(value))
                fields[spec.Key] = value;
        }
        return fields;
    }

    private IBridgeClient GetClient() =>
        _isConnected && _client is not null
            ? _client
            : throw new DashboardRequestException("Choose and connect to a running bridge instance first.", 409);

    private void OnBridgeDisconnected()
    {
        lock (_sync)
        {
            _isConnected = false;
            ClearPreparedActions();
        }
        Enqueue(
            new
            {
                kind = "connection",
                connected = false,
                processId = _processId,
            }
        );
    }

    private void ClearPreparedActions()
    {
        foreach (var action in _prepared.Values)
            action.ClearSensitiveReferences();
        _prepared.Clear();
    }

    private static bool IsSuccess(JsonElement reply) =>
        reply.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True;

    private static string? ReadBridgeError(JsonElement reply) =>
        reply.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
            ? error.GetString()
            : null;

    private void RememberErrorCode(string testId, string code)
    {
        lock (_sync)
        {
            _lastErrorCodes[testId] = code;
            if (_marks.TryGetValue(testId, out var mark) && mark.Status == "fail")
                _marks[testId] = mark with { ErrorCode = code };
        }
    }

    private void ForgetErrorCode(string testId)
    {
        lock (_sync)
        {
            _lastErrorCodes.Remove(testId);
            if (_marks.TryGetValue(testId, out var mark) && mark.Status == "fail")
                _marks[testId] = mark with { ErrorCode = "NO_CAPTURED_ERROR" };
        }
    }

    private static string? ReadConfirmationId(JsonElement reply)
    {
        if (!reply.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            return null;
        return data.TryGetProperty("confirmationId", out var id) && id.ValueKind == JsonValueKind.String
            ? id.GetString()
            : null;
    }

    private void OnBridgeEvent(JsonElement message) =>
        Enqueue(new { kind = "bridge-event", payload = DashboardRedaction.Redact(message) });

    private void Enqueue(object item)
    {
        _events.Enqueue(item);
        while (_events.Count > 200)
            _events.TryDequeue(out _);
    }

    private void ExpirePreparedActions()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (
            var expired in _prepared.Where(entry => entry.Value.ExpiresAt <= now).Select(entry => entry.Key).ToArray()
        )
        {
            if (_prepared.Remove(expired, out var prepared))
                prepared.ClearSensitiveReferences();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        if (_client is not null)
        {
            _client.EventReceived -= OnBridgeEvent;
            _client.Disconnected -= OnBridgeDisconnected;
            await _client.DisposeAsync().ConfigureAwait(false);
        }
        lock (_sync)
            ClearPreparedActions();
        _connectionGate.Dispose();
        _commandGate.Dispose();
    }

    private sealed class PreparedAction(
        DashboardTest test,
        Dictionary<string, string> fields,
        string confirmationId,
        DateTimeOffset expiresAt
    )
    {
        internal DashboardTest Test { get; } = test;
        internal Dictionary<string, string> Fields { get; } = fields;
        internal string ConfirmationId { get; private set; } = confirmationId;
        internal DateTimeOffset ExpiresAt { get; } = expiresAt;

        internal void ClearSensitiveReferences()
        {
            ConfirmationId = string.Empty;
            Fields.Clear();
        }
    }
}

internal static class DashboardRedaction
{
    private static readonly string[] SensitiveKeys =
    [
        "token",
        "password",
        "captcha",
        "code",
        "prompt",
        "character",
        "account",
        "recipient",
        "profileName",
        "name",
        "message",
        "chat",
        "confirmation",
        "path",
        "log",
        "error",
        "warning",
    ];

    internal static object? Redact(JsonElement value, string? propertyName = null)
    {
        if (propertyName is not null && IsSensitive(propertyName))
            return "[redacted]";
        return value.ValueKind switch
        {
            JsonValueKind.Object => value
                .EnumerateObject()
                .ToDictionary(
                    property => property.Name,
                    property => Redact(property.Value, property.Name),
                    StringComparer.Ordinal
                ),
            JsonValueKind.Array => value.EnumerateArray().Select(item => Redact(item)).ToArray(),
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.TryGetInt64(out var integer) ? integer : value.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static bool IsSensitive(string key) =>
        SensitiveKeys.Any(part => key.Contains(part, StringComparison.OrdinalIgnoreCase));
}
