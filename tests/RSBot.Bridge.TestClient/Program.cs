using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal static class Program
{
    private const int ProtocolVersion = 1;
    private const int MaximumMessageBytes = 65536;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            var options = ParseArguments(args);
            var manifests = LoadManifests();
            if (options.List)
            {
                foreach (var entry in manifests)
                    Console.WriteLine($"PID {entry.ProcessId}: {entry.PipeName} (protocol {entry.ProtocolVersion})");
                return manifests.Count == 0 ? 1 : 0;
            }

            var manifest = SelectManifest(manifests, options.ProcessId);
            if (options.Scenario != null)
                return await RunScenarioAsync(manifest, options.Scenario).ConfigureAwait(false);

            var command = options.Command ?? "getStatus";
            if (command == "setTradeSetting" && options.Setting == "tracePlayerName")
                return await RunInteractiveTradeTraceTargetAsync(manifest).ConfigureAwait(false);

            if (
                command
                is "selectCharacter"
                    or "submitPromptResponse"
                    or "sendChat"
                    or "prepareGlobalChat"
                    or "sendGlobalChat"
            )
                return await RunInteractiveCommandAsync(manifest, command, options.Value).ConfigureAwait(false);

            var fields = new Dictionary<string, object>();
            if (options.ProfileName != null)
                fields["profileName"] = options.ProfileName;
            if (options.BotbaseName != null)
                fields["botbaseName"] = options.BotbaseName;
            if (options.Setting != null)
                fields["setting"] = options.Setting;
            if (options.Value != null)
                fields["value"] = options.Value;
            if (options.Query != null)
                fields["query"] = options.Query;
            if (options.Category != null)
                fields["category"] = options.Category;
            if (options.DegreeFrom.HasValue)
                fields["degreeFrom"] = options.DegreeFrom.Value;
            if (options.DegreeTo.HasValue)
                fields["degreeTo"] = options.DegreeTo.Value;
            if (options.Gender != null)
                fields["gender"] = options.Gender;
            if (options.RareOnly.HasValue)
                fields["rareOnly"] = options.RareOnly.Value;
            using var response =
                fields.Count == 0
                    ? await SendCommandAsync(manifest, command).ConfigureAwait(false)
                    : await SendCommandWithFieldsAsync(manifest, command, fields).ConfigureAwait(false);
            Console.WriteLine(response.RootElement.GetRawText());
            return IsSuccess(response.RootElement) ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static async Task<int> RunScenarioAsync(BridgeManifest manifest, string scenario)
    {
        switch (scenario)
        {
            case "wrong-token":
                using (var connection = await ConnectAsync(manifest, wrongToken: true).ConfigureAwait(false))
                using (var response = await SendAuthenticationAsync(connection).ConfigureAwait(false))
                {
                    if (
                        !response.RootElement.TryGetProperty("type", out var type)
                        || type.GetString() != "authenticated"
                    )
                        throw new InvalidDataException("Expected an authentication response.");
                    if (IsSuccess(response.RootElement))
                        throw new InvalidDataException("Server accepted the wrong token.");
                    if (
                        !response.RootElement.TryGetProperty("error", out var authError)
                        || authError.GetString() != "Authentication failed."
                    )
                        throw new InvalidDataException("Wrong-token response did not use the expected generic error.");

                    await ConfirmPeerClosedAsync(connection).ConfigureAwait(false);
                    Console.WriteLine(
                        "PASS: server returned the generic wrong-token rejection and closed the unauthenticated pipe."
                    );
                }
                return 0;

            case "unknown-command":
            {
                var response = await SendRawCommandAsync(manifest, "notACommand").ConfigureAwait(false);
                if (IsSuccess(response.RootElement))
                    throw new InvalidDataException("Server accepted an unknown command.");
                if (
                    !response.RootElement.TryGetProperty("error", out var unknownError)
                    || string.IsNullOrWhiteSpace(unknownError.GetString())
                )
                    throw new InvalidDataException("Unknown command response did not include an error reason.");
                Console.WriteLine("PASS: unknown command returned a clear error.");
                response.Dispose();
                return 0;
            }

            case "oversized":
            {
                using var connection = await ConnectAsync(manifest).ConfigureAwait(false);
                await AuthenticateAsync(connection).ConfigureAwait(false);
                var oversized = Encoding.UTF8.GetBytes(new string('x', MaximumMessageBytes + 1) + "\n");
                await connection.Pipe.WriteAsync(oversized.AsMemory()).ConfigureAwait(false);
                await connection.Pipe.FlushAsync().ConfigureAwait(false);
                using var response = await ReadUntilTypeAsync(connection.Reader, "error", TimeSpan.FromSeconds(5))
                    .ConfigureAwait(false);
                var sizeErrorText = response.RootElement.TryGetProperty("error", out var sizeError)
                    ? sizeError.GetString() ?? string.Empty
                    : string.Empty;
                if (!sizeErrorText.Contains("limit", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Oversized message response did not explain the size limit.");
                Console.WriteLine("PASS: oversized message received a protocol error response.");
                return 0;
            }

            case "status-events":
            {
                using var connection = await ConnectAsync(manifest).ConfigureAwait(false);
                await AuthenticateAsync(connection).ConfigureAwait(false);
                var receivedStatus = false;
                var receivedStats = false;
                var until = DateTime.UtcNow.AddSeconds(8);
                while ((!receivedStatus || !receivedStats) && DateTime.UtcNow < until)
                {
                    using var message = await ReadJsonAsync(connection.Reader, TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);
                    if (!message.RootElement.TryGetProperty("type", out var type) || type.GetString() != "event")
                        continue;
                    if (!message.RootElement.TryGetProperty("event", out var eventName))
                        continue;
                    receivedStatus |= eventName.GetString() == "status";
                    receivedStats |= eventName.GetString() == "characterStats";
                }
                if (!receivedStatus || !receivedStats)
                    throw new TimeoutException("Did not receive both status and characterStats snapshots.");
                var response = await SendCommandOnConnectionAsync(connection, "getStatus").ConfigureAwait(false);
                using (response)
                {
                    if (!IsSuccess(response.RootElement))
                        throw new InvalidDataException("getStatus failed after event snapshots.");
                }
                Console.WriteLine(
                    "PASS: authenticated pipe delivered status and characterStats snapshots and getStatus."
                );
                return 0;
            }

            case "watch-chat":
            {
                using var connection = await ConnectAsync(manifest).ConfigureAwait(false);
                await AuthenticateAsync(connection).ConfigureAwait(false);
                Console.WriteLine(
                    "Waiting up to 60 seconds for a chatReceived event. Chat content will not be displayed or saved."
                );
                var until = DateTime.UtcNow.AddSeconds(60);
                while (DateTime.UtcNow < until)
                {
                    try
                    {
                        using var message = await ReadJsonAsync(connection.Reader, TimeSpan.FromSeconds(8))
                            .ConfigureAwait(false);
                        if (
                            message.RootElement.TryGetProperty("type", out var type)
                            && type.GetString() == "event"
                            && message.RootElement.TryGetProperty("event", out var eventName)
                            && eventName.GetString() == "chatReceived"
                        )
                        {
                            Console.WriteLine("PASS: received chatReceived event; message content omitted.");
                            return 0;
                        }
                    }
                    catch (OperationCanceledException) { }
                }

                throw new TimeoutException("No chatReceived event was received within 60 seconds.");
            }

            case "pending-prompt":
            {
                using var connection = await ConnectAsync(manifest).ConfigureAwait(false);
                await AuthenticateAsync(connection).ConfigureAwait(false);
                var until = DateTime.UtcNow.AddSeconds(8);
                while (DateTime.UtcNow < until)
                {
                    using var message = await ReadJsonAsync(connection.Reader, TimeSpan.FromSeconds(8))
                        .ConfigureAwait(false);
                    if (
                        !message.RootElement.TryGetProperty("type", out var type)
                        || type.GetString() != "event"
                        || !message.RootElement.TryGetProperty("event", out var eventName)
                        || eventName.GetString() != "prompt"
                    )
                        continue;

                    var data = message.RootElement.GetProperty("data");
                    var requestId = data.GetProperty("requestId").GetString();
                    var kind = data.GetProperty("kind").GetString();
                    var expiresAtUtc = data.GetProperty("expiresAtUtc").GetString();
                    Console.WriteLine($"Pending prompt: {requestId} | {kind} | expires {expiresAtUtc}");
                    return 0;
                }

                throw new TimeoutException("No pending prompt event was received.");
            }

            case "session-status":
            {
                using var connection = await ConnectAsync(manifest).ConfigureAwait(false);
                await AuthenticateAsync(connection).ConfigureAwait(false);
                var receivedClientState = false;
                var until = DateTime.UtcNow.AddSeconds(8);
                while (!receivedClientState && DateTime.UtcNow < until)
                {
                    using var message = await ReadJsonAsync(connection.Reader, TimeSpan.FromSeconds(5))
                        .ConfigureAwait(false);
                    if (
                        message.RootElement.TryGetProperty("type", out var type)
                        && type.GetString() == "event"
                        && message.RootElement.TryGetProperty("event", out var eventName)
                        && eventName.GetString() == "clientState"
                    )
                        receivedClientState = true;
                }
                if (!receivedClientState)
                    throw new TimeoutException("Did not receive the clientState snapshot.");
                using var response = await SendCommandOnConnectionAsync(connection, "getSessionStatus")
                    .ConfigureAwait(false);
                if (!IsSuccess(response.RootElement))
                    throw new InvalidDataException("getSessionStatus failed.");
                Console.WriteLine("PASS: authenticated pipe delivered clientState and getSessionStatus.");
                return 0;
            }

            case "window-controls":
            {
                foreach (var command in new[] { "showWindow", "hideWindow", "showWindow" })
                {
                    using var response = await SendCommandAsync(manifest, command).ConfigureAwait(false);
                    if (!IsSuccess(response.RootElement))
                        throw new InvalidDataException($"{command} failed: {response.RootElement}");
                }
                Console.WriteLine("PASS: bridge accepted show, hide, and repeated show window commands.");
                return 0;
            }

            case "disconnect-during-updates":
            {
                using (var connection = await ConnectAsync(manifest).ConfigureAwait(false))
                {
                    await AuthenticateAsync(connection).ConfigureAwait(false);
                    var updates = 0;
                    var until = DateTime.UtcNow.AddSeconds(5);
                    while (updates < 3 && DateTime.UtcNow < until)
                    {
                        using var message = await ReadJsonAsync(connection.Reader, TimeSpan.FromSeconds(5))
                            .ConfigureAwait(false);
                        if (message.RootElement.TryGetProperty("type", out var type) && type.GetString() == "event")
                            updates++;
                    }
                    if (updates < 3)
                        throw new TimeoutException("Did not receive enough bridge updates before disconnecting.");
                    Console.WriteLine("Received bridge updates; disconnecting intentionally.");
                }

                await Task.Delay(150).ConfigureAwait(false);
                using (var reconnect = await ConnectAsync(manifest).ConfigureAwait(false))
                {
                    await AuthenticateAsync(reconnect).ConfigureAwait(false);
                    var response = await SendCommandOnConnectionAsync(reconnect, "getStatus").ConfigureAwait(false);
                    if (!IsSuccess(response.RootElement))
                        throw new InvalidDataException("Bridge did not recover after the update-stream disconnect.");
                    Console.WriteLine("PASS: bridge accepted a reconnect and getStatus after a mid-update disconnect.");
                    response.Dispose();
                }
                return 0;
            }

            default:
                throw new ArgumentException(
                    "Unknown scenario. Use wrong-token, unknown-command, oversized, status-events, session-status, pending-prompt, window-controls, disconnect-during-updates, or watch-chat."
                );
        }
    }

    private static async Task<int> RunInteractiveTradeTraceTargetAsync(BridgeManifest manifest)
    {
        Console.Write("Exact currently visible non-self Trade trace target: ");
        var targetName = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(targetName))
            throw new ArgumentException("A visible Trade trace target is required.");

        using var response = await SendCommandWithFieldsAsync(
                manifest,
                "setTradeSetting",
                new Dictionary<string, object> { ["setting"] = "tracePlayerName", ["value"] = targetName }
            )
            .ConfigureAwait(false);
        Console.WriteLine(
            IsSuccess(response.RootElement) ? "Trade trace target saved." : "Trade trace target rejected."
        );
        return IsSuccess(response.RootElement) ? 0 : 1;
    }

    private static async Task<int> RunInteractiveCommandAsync(
        BridgeManifest manifest,
        string command,
        string confirmationId = null
    )
    {
        if (command is "prepareGlobalChat" or "sendGlobalChat")
        {
            if (command == "sendGlobalChat" && string.IsNullOrWhiteSpace(confirmationId))
                throw new ArgumentException("--value must contain the one-use prepareGlobalChat confirmation ID.");
            var globalMessage = ReadHiddenChatMessage();
            var fields = new Dictionary<string, object> { ["chatType"] = "Global", ["message"] = globalMessage };
            if (command == "sendGlobalChat")
                fields["value"] = confirmationId;
            using var globalResponse = await SendCommandWithFieldsAsync(manifest, command, fields)
                .ConfigureAwait(false);
            if (!IsSuccess(globalResponse.RootElement))
            {
                Console.WriteLine("Global chat prepare/send rejected; message content omitted.");
                return 1;
            }
            if (command == "prepareGlobalChat")
            {
                var id = globalResponse.RootElement.GetProperty("data").GetProperty("confirmationId").GetString();
                Console.WriteLine($"Global chat prepared. One-use confirmation ID: {id}");
            }
            else
                Console.WriteLine("Global chat send accepted; message content omitted.");
            return 0;
        }

        if (command == "sendChat")
        {
            Console.Write("Chat type (All, Private, Party, Guild, Stall, Union, Academy): ");
            var chatType = Console.ReadLine();
            var recipient = string.Empty;
            if (string.Equals(chatType, "Private", StringComparison.Ordinal))
            {
                Console.Write("Recipient: ");
                recipient = Console.ReadLine();
            }
            var message = ReadHiddenChatMessage();

            using var response = await SendCommandWithFieldsAsync(
                    manifest,
                    command,
                    new Dictionary<string, object>
                    {
                        ["chatType"] = chatType ?? string.Empty,
                        ["recipient"] = recipient ?? string.Empty,
                        ["message"] = message,
                    }
                )
                .ConfigureAwait(false);
            Console.WriteLine(IsSuccess(response.RootElement) ? "Chat send accepted." : "Chat send rejected.");
            return IsSuccess(response.RootElement) ? 0 : 1;
        }

        if (command == "selectCharacter")
        {
            Console.Write("Character name: ");
            var characterName = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(characterName))
                throw new ArgumentException("A character name is required.");

            using var selection = await SendCommandWithFieldsAsync(
                    manifest,
                    command,
                    new Dictionary<string, object> { ["characterName"] = characterName }
                )
                .ConfigureAwait(false);
            Console.WriteLine(
                IsSuccess(selection.RootElement)
                    ? "Character selection request accepted."
                    : "Character selection request failed."
            );
            return IsSuccess(selection.RootElement) ? 0 : 1;
        }

        Console.Write("Pending prompt ID: ");
        var promptId = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(promptId))
            throw new ArgumentException("A prompt ID is required.");

        var code = ReadSecretResponse();
        try
        {
            using var result = await SendCommandWithFieldsAsync(
                    manifest,
                    command,
                    new Dictionary<string, object> { ["promptId"] = promptId, ["response"] = code }
                )
                .ConfigureAwait(false);
            var accepted = IsSuccess(result.RootElement);
            Console.WriteLine(accepted ? "Prompt response accepted." : "Prompt response rejected or expired.");
            return accepted ? 0 : 1;
        }
        catch
        {
            throw new InvalidOperationException("Prompt response request failed; the response was not displayed.");
        }
        finally
        {
            code = null;
        }
    }

    private static string ReadHiddenChatMessage()
    {
        if (Console.IsInputRedirected)
            throw new InvalidOperationException("Chat text must be entered interactively in a terminal.");

        Console.Write("Chat message (input hidden): ");
        var characters = new char[501];
        var length = 0;
        try
        {
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                {
                    Console.WriteLine();
                    break;
                }
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (length > 0)
                        characters[--length] = '\0';
                    continue;
                }
                if (key.Key == ConsoleKey.Escape)
                {
                    Console.WriteLine();
                    throw new OperationCanceledException("Chat entry cancelled.");
                }
                if (!char.IsControl(key.KeyChar) && length < characters.Length)
                    characters[length++] = key.KeyChar;
            }

            if (length == 0)
                throw new ArgumentException("A chat message is required.");
            return new string(characters, 0, length);
        }
        finally
        {
            Array.Clear(characters, 0, characters.Length);
        }
    }

    private static string ReadSecretResponse()
    {
        if (Console.IsInputRedirected)
            throw new InvalidOperationException("Prompt codes must be entered interactively in a terminal.");

        Console.Write("Email confirmation code (input hidden): ");
        var characters = new char[33];
        var length = 0;
        try
        {
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                {
                    Console.WriteLine();
                    break;
                }
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (length > 0)
                        characters[--length] = '\0';
                    continue;
                }
                if (key.Key == ConsoleKey.Escape)
                {
                    Console.WriteLine();
                    throw new OperationCanceledException("Prompt response entry cancelled.");
                }
                if (!char.IsControl(key.KeyChar) && length < characters.Length)
                    characters[length++] = key.KeyChar;
            }

            if (length is < 1 or > 32)
                throw new ArgumentException("Prompt code must contain 1-32 characters.");
            return new string(characters, 0, length);
        }
        finally
        {
            Array.Clear(characters, 0, characters.Length);
        }
    }

    private static async Task<JsonDocument> SendCommandWithFieldsAsync(
        BridgeManifest manifest,
        string command,
        Dictionary<string, object> fields
    )
    {
        using var connection = await ConnectAsync(manifest).ConfigureAwait(false);
        await AuthenticateAsync(connection).ConfigureAwait(false);
        return await SendCommandOnConnectionAsync(connection, command, fields).ConfigureAwait(false);
    }

    private static async Task<JsonDocument> SendCommandAsync(BridgeManifest manifest, string command)
    {
        using var connection = await ConnectAsync(manifest).ConfigureAwait(false);
        await AuthenticateAsync(connection).ConfigureAwait(false);
        return await SendCommandOnConnectionAsync(connection, command).ConfigureAwait(false);
    }

    private static async Task<JsonDocument> SendRawCommandAsync(BridgeManifest manifest, string command)
    {
        using var connection = await ConnectAsync(manifest).ConfigureAwait(false);
        await AuthenticateAsync(connection).ConfigureAwait(false);
        return await SendCommandOnConnectionAsync(connection, command).ConfigureAwait(false);
    }

    private static async Task<JsonDocument> SendCommandOnConnectionAsync(
        PipeConnection connection,
        string command,
        Dictionary<string, object> fields = null
    )
    {
        var requestId = Guid.NewGuid().ToString("N");
        var commandMessage = new Dictionary<string, object>
        {
            ["version"] = ProtocolVersion,
            ["type"] = "command",
            ["requestId"] = requestId,
            ["command"] = command,
        };
        if (fields != null)
        {
            foreach (var field in fields)
                commandMessage.Add(field.Key, field.Value);
        }
        await WriteJsonAsync(connection.Writer, commandMessage).ConfigureAwait(false);

        var until = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < until)
        {
            var message = await ReadJsonAsync(connection.Reader, TimeSpan.FromSeconds(8)).ConfigureAwait(false);
            var root = message.RootElement;
            if (
                root.TryGetProperty("type", out var type)
                && type.GetString() == "response"
                && root.TryGetProperty("requestId", out var responseId)
                && responseId.GetString() == requestId
            )
                return message;

            message.Dispose();
        }

        throw new TimeoutException($"No response received for command '{command}'.");
    }

    private static async Task<PipeConnection> ConnectAsync(BridgeManifest manifest, bool wrongToken = false)
    {
        var pipe = new NamedPipeClientStream(".", manifest.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            pipe.Dispose();
            throw;
        }

        var reader = new StreamReader(pipe, new UTF8Encoding(false, true), false, 4096, leaveOpen: true);
        var writer = new StreamWriter(pipe, new UTF8Encoding(false, true), 4096, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\n",
        };
        return new PipeConnection(pipe, reader, writer, wrongToken ? "intentionally-wrong-token" : manifest.Token);
    }

    private static async Task<JsonDocument> SendAuthenticationAsync(PipeConnection connection)
    {
        await WriteJsonAsync(
                connection.Writer,
                new
                {
                    version = ProtocolVersion,
                    type = "authenticate",
                    token = connection.Token,
                }
            )
            .ConfigureAwait(false);
        return await ReadJsonAsync(connection.Reader, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    private static async Task AuthenticateAsync(PipeConnection connection)
    {
        using var response = await SendAuthenticationAsync(connection).ConfigureAwait(false);
        if (
            !response.RootElement.TryGetProperty("type", out var type)
            || type.GetString() != "authenticated"
            || !IsSuccess(response.RootElement)
        )
        {
            var error = response.RootElement.TryGetProperty("error", out var errorElement)
                ? errorElement.GetString()
                : "Authentication failed.";
            throw new InvalidDataException(error);
        }
    }

    private static async Task ConfirmPeerClosedAsync(PipeConnection connection)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var extraLine = await connection.Reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
        if (extraLine != null)
            throw new InvalidDataException("Server sent unexpected data after rejecting the wrong token.");
    }

    private static async Task WriteJsonAsync(StreamWriter writer, object message)
    {
        await writer.WriteLineAsync(JsonSerializer.Serialize(message)).ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);
    }

    private static async Task<JsonDocument> ReadUntilTypeAsync(
        StreamReader reader,
        string expectedType,
        TimeSpan timeout
    )
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var message = await ReadJsonAsync(reader, timeout).ConfigureAwait(false);
            if (
                message.RootElement.TryGetProperty("type", out var type)
                && string.Equals(type.GetString(), expectedType, StringComparison.Ordinal)
            )
                return message;
            message.Dispose();
        }

        throw new TimeoutException($"Did not receive a '{expectedType}' message.");
    }

    private static async Task<JsonDocument> ReadJsonAsync(StreamReader reader, TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        var line = await reader.ReadLineAsync(cancellation.Token).ConfigureAwait(false);
        if (line == null)
            throw new EndOfStreamException("Bridge disconnected before sending a response.");
        if (Encoding.UTF8.GetByteCount(line) > MaximumMessageBytes)
            throw new InvalidDataException("Bridge response exceeded the message limit.");
        return JsonDocument.Parse(line);
    }

    private static bool IsSuccess(JsonElement element) =>
        element.TryGetProperty("success", out var property) && property.ValueKind == JsonValueKind.True;

    private static System.Collections.Generic.List<BridgeManifest> LoadManifests()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OasisBot",
            "bridge"
        );
        if (!Directory.Exists(directory))
            return new System.Collections.Generic.List<BridgeManifest>();

        return Directory
            .EnumerateFiles(directory, "bridge-*.json", SearchOption.TopDirectoryOnly)
            .Select(path => JsonSerializer.Deserialize<BridgeManifest>(File.ReadAllText(path), JsonOptions))
            .Where(manifest =>
                manifest != null && manifest.ProcessId > 0 && !string.IsNullOrWhiteSpace(manifest.PipeName)
            )
            .ToList();
    }

    private static BridgeManifest SelectManifest(
        System.Collections.Generic.List<BridgeManifest> manifests,
        int? processId
    )
    {
        if (processId.HasValue)
        {
            var match = manifests.FirstOrDefault(manifest => manifest.ProcessId == processId.Value);
            return match
                ?? throw new InvalidOperationException($"No bridge manifest found for process {processId.Value}.");
        }

        if (manifests.Count == 1)
            return manifests[0];

        if (manifests.Count == 0)
            throw new InvalidOperationException("No bridge manifest found. Is OasisBot running?");

        throw new InvalidOperationException("Several bridge manifests exist. Select one with --pid <process-id>.");
    }

    private static int ParseDegree(string value, string optionName)
    {
        if (!int.TryParse(value, out var degree) || degree is < 0 or > 15)
            throw new ArgumentException($"{optionName} must be an integer from 0 through 15.");
        return degree;
    }

    private static ClientOptions ParseArguments(string[] args)
    {
        var options = new ClientOptions();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--list":
                    options.List = true;
                    break;
                case "--pid" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out var pid) || pid <= 0)
                        throw new ArgumentException("--pid requires a positive process ID.");
                    options.ProcessId = pid;
                    break;
                case "--scenario" when i + 1 < args.Length:
                    options.Scenario = args[++i];
                    break;
                case "--command" when i + 1 < args.Length:
                    options.Command = args[++i];
                    break;
                case "--profile-name" when i + 1 < args.Length:
                    options.ProfileName = args[++i];
                    break;
                case "--botbase-name" when i + 1 < args.Length:
                    options.BotbaseName = args[++i];
                    break;
                case "--setting" when i + 1 < args.Length:
                    options.Setting = args[++i];
                    break;
                case "--value" when i + 1 < args.Length:
                    options.Value = args[++i];
                    break;
                case "--query" when i + 1 < args.Length:
                    options.Query = args[++i];
                    break;
                case "--category" when i + 1 < args.Length:
                    options.Category = args[++i];
                    break;
                case "--degree-from" when i + 1 < args.Length:
                    options.DegreeFrom = ParseDegree(args[++i], "--degree-from");
                    break;
                case "--degree-to" when i + 1 < args.Length:
                    options.DegreeTo = ParseDegree(args[++i], "--degree-to");
                    break;
                case "--gender" when i + 1 < args.Length:
                    options.Gender = args[++i];
                    break;
                case "--rare-only" when i + 1 < args.Length:
                    if (!bool.TryParse(args[++i], out var rareOnly))
                        throw new ArgumentException("--rare-only requires true or false.");
                    options.RareOnly = rareOnly;
                    break;
                case "--help":
                    Console.WriteLine(
                        "Usage: --list | --pid <pid> [--command getStatus|searchItems|getInventory|getPickupSettings|getShoppingSettings|getPartyStatus|commandCenterAction|getPartyMatchingPage|joinMatchingParty|invitePartyMember|getQuestStatus|getMapStatus|selectTarget|moveCharacter|castSkill|castAttackSkill|multiCharacterAction|prepareQuestAbandon|abandonQuest|preparePartyKick|kickPartyMember|prepareStatPoint|spendStatPoint|prepareItemDrop|dropItem|prepareItemUse|useItem|prepareItemSell|sellItem|getLureSettings|getTradeSettings|getAlchemySettings|getStatisticsStatus|getMultiCharacterStatus|getServerInformation|getCommandCenterStatus|getPythonPluginStatus|getRecentLogs|getProfileStatus|getBotbaseStatus|getGeneralSettings|getTrainingSettings|getSkillSettings|getProtectionSettings|setQuestTracking|setTrainingArea|setWalkbackScript|setAttackSkills|setBuffSkills|createProfile|prepareProfileDelete|deleteProfile|selectProfile|selectBotbase|setProfileDialogPreference|setGeneralSetting|setTrainingSetting|setSkillSetting|setProtectionSetting|setLureSetting|setTradeSetting|setPartySetting|setPickupSetting|setPickupFilter|setShoppingFilter|setShoppingListEntry|setShoppingSetting|startBot|stopBot|pauseBot|resumeBot|showWindow|hideWindow|shutdown|leaveParty|getSessionStatus|startClient|showClient|hideClient|startClientless|switchToClientless|disconnect|startLogin|selectCharacter|submitPromptResponse|sendChat|prepareGlobalChat|sendGlobalChat] [--profile-name <name>] [--botbase-name <name>] [--setting <allowlisted-key> --value <value>] [--query <2-64 characters> --category <all|equipment|weapon|armor|accessory|shield|stackable|quest|alchemy|ammo|trading> --degree-from <0-15> --degree-to <0-15> --gender <any|neutral|male|female> --rare-only <true|false>] | --pid <pid> --scenario wrong-token|unknown-command|oversized|status-events|session-status|pending-prompt|window-controls|disconnect-during-updates|watch-chat. Do not pass credentials or CAPTCHA material. Character names and prompt codes are requested interactively; prompt code input is hidden."
                    );
                    options.List = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown or incomplete argument '{args[i]}'. Use --help.");
            }
        }

        return options;
    }

    private sealed class BridgeManifest
    {
        public string PipeName { get; set; }
        public string Token { get; set; }
        public int ProcessId { get; set; }
        public int ProtocolVersion { get; set; }
    }

    private sealed class ClientOptions
    {
        public bool List { get; set; }
        public int? ProcessId { get; set; }
        public string Scenario { get; set; }
        public string Command { get; set; }
        public string ProfileName { get; set; }
        public string BotbaseName { get; set; }
        public string Setting { get; set; }
        public string Value { get; set; }
        public string Query { get; set; }
        public string Category { get; set; }
        public int? DegreeFrom { get; set; }
        public int? DegreeTo { get; set; }
        public string Gender { get; set; }
        public bool? RareOnly { get; set; }
    }

    private sealed class PipeConnection : IDisposable
    {
        public NamedPipeClientStream Pipe { get; }
        public StreamReader Reader { get; }
        public StreamWriter Writer { get; }
        public string Token { get; }

        public PipeConnection(NamedPipeClientStream pipe, StreamReader reader, StreamWriter writer, string token)
        {
            Pipe = pipe;
            Reader = reader;
            Writer = writer;
            Token = token;
        }

        public void Dispose()
        {
            Writer.Dispose();
            Reader.Dispose();
            Pipe.Dispose();
        }
    }
}
