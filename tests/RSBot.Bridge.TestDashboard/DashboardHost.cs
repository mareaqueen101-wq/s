using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace RSBot.Bridge.TestDashboard;

internal sealed record DashboardOptions(int? ProcessId)
{
    internal static DashboardOptions Parse(string[] args)
    {
        int? pid = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--pid" && i + 1 < args.Length && int.TryParse(args[++i], out var parsed) && parsed > 0)
                pid = parsed;
            else if (args[i] is "--help" or "-h")
            {
                Console.WriteLine("Usage: RSBot.Bridge.TestDashboard [--pid <running OasisBot process ID>]");
                Environment.Exit(0);
            }
            else
                throw new ArgumentException("Only --pid <positive process ID> and --help are supported.");
        }
        return new DashboardOptions(pid);
    }
}

internal sealed class DashboardApp(
    WebApplication application,
    string baseUrl,
    string launchUrl,
    DashboardSession session
) : IAsyncDisposable
{
    internal WebApplication Application { get; } = application;
    internal string BaseUrl { get; } = baseUrl;
    internal string LaunchUrl { get; } = launchUrl;
    internal DashboardSession Session { get; } = session;

    public async ValueTask DisposeAsync()
    {
        await Session.DisposeAsync().ConfigureAwait(false);
        await Application.StopAsync().ConfigureAwait(false);
        await Application.DisposeAsync().ConfigureAwait(false);
    }
}

internal static class DashboardHost
{
    private const int MaximumRequestBytes = 32768;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    internal static async Task<DashboardApp> StartAsync(
        DashboardOptions options,
        IBridgeClientFactory factory,
        CancellationToken cancellationToken
    )
    {
        var sessionKey = Convert
            .ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var session = new DashboardSession(factory, options.ProcessId);
        var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { Args = [], EnvironmentName = "Production" }
        );
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server =>
            server.Listen(IPAddress.Loopback, port, listen => listen.Protocols = HttpProtocols.Http1)
        );
        var app = builder.Build();
        string? allowedHost = null;
        string? expectedOrigin = null;

        app.Use(
            async (context, next) =>
            {
                context.Response.Headers["Cache-Control"] = "no-store, max-age=0";
                context.Response.Headers["Pragma"] = "no-cache";
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                context.Response.Headers["Content-Security-Policy"] =
                    "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; connect-src 'self'; img-src 'self' data:; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

                if (
                    allowedHost is null
                    || !string.Equals(context.Request.Host.Value, allowedHost, StringComparison.OrdinalIgnoreCase)
                    || context.Request.IsHttps
                )
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }

                var suppliedOrigin = context.Request.Headers["Origin"].ToString();
                if (
                    suppliedOrigin.Length > 0
                    && !string.Equals(suppliedOrigin, expectedOrigin, StringComparison.Ordinal)
                )
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                var fetchSiteHeader = context.Request.Headers["Sec-Fetch-Site"].ToString();
                if (fetchSiteHeader.Length > 0 && fetchSiteHeader is not "same-origin" and not "none")
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }

                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    if (!HttpMethods.IsPost(context.Request.Method))
                    {
                        context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                        return;
                    }
                    if (!string.Equals(suppliedOrigin, expectedOrigin, StringComparison.Ordinal))
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return;
                    }
                    if (
                        !DashboardSecurity.IsValidSessionKey(
                            context.Request.Headers[DashboardSecurity.SessionKeyHeader].ToString(),
                            sessionKey
                        )
                    )
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }
                    if (context.Request.ContentLength is > MaximumRequestBytes)
                    {
                        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                        return;
                    }
                }
                await next().ConfigureAwait(false);
            }
        );

        app.MapGet(
            "/",
            async context =>
            {
                var assembly = typeof(DashboardHost).Assembly;
                await using var stream = assembly.GetManifestResourceStream("RSBot.Bridge.TestDashboard.index.html");
                if (stream is null)
                {
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    return;
                }
                context.Response.ContentType = "text/html; charset=utf-8";
                await stream.CopyToAsync(context.Response.Body, context.RequestAborted).ConfigureAwait(false);
            }
        );
        app.MapPost(
            "/api/instances",
            async context =>
            {
                if (!await ReadBodyAsync(context).ConfigureAwait(false))
                    return;
                await WriteJsonAsync(context, new { instances = session.ListInstances() }).ConfigureAwait(false);
            }
        );
        app.MapPost(
            "/api/catalog",
            async context =>
            {
                if (!await ReadBodyAsync(context).ConfigureAwait(false))
                    return;
                var catalog = DashboardTestCatalog.All.Select(test => new
                {
                    test.Id,
                    test.Section,
                    test.Title,
                    test.Expected,
                    test.Destructive,
                    twoStep = test.ExecuteCommand is not null,
                    test.RequiresClickConfirmation,
                    inputs = test.Inputs.Select(input => new
                    {
                        input.Key,
                        input.Label,
                        input.Type,
                        input.Required,
                        input.DefaultValue,
                        input.Options,
                        input.Help,
                    }),
                });
                await WriteJsonAsync(
                        context,
                        new
                        {
                            sections = DashboardTestCatalog.Sections,
                            noteOptions = DashboardTestCatalog.NoteOptions,
                            tests = catalog,
                        }
                    )
                    .ConfigureAwait(false);
            }
        );
        app.MapPost(
            "/api/connect",
            async context =>
            {
                using var doc = await ReadJsonAsync(context).ConfigureAwait(false);
                if (doc is null)
                    return;
                if (
                    !doc.RootElement.TryGetProperty("processId", out var pidElement)
                    || !pidElement.TryGetInt32(out var pid)
                    || pid <= 0
                )
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await WriteJsonAsync(context, new { error = "Choose a listed running process." })
                        .ConfigureAwait(false);
                    return;
                }
                try
                {
                    await session.ConnectAsync(pid, context.RequestAborted).ConfigureAwait(false);
                    await WriteJsonAsync(context, new { connected = true, processId = pid }).ConfigureAwait(false);
                }
                catch (Exception ex)
                    when (ex
                            is IOException
                                or InvalidOperationException
                                or UnauthorizedAccessException
                                or TimeoutException
                    )
                {
                    context.Response.StatusCode = StatusCodes.Status409Conflict;
                    await WriteJsonAsync(
                            context,
                            new
                            {
                                error = "Could not connect to that bridge instance. Confirm it is running and no other bridge client is connected.",
                            }
                        )
                        .ConfigureAwait(false);
                }
            }
        );
        app.MapPost(
            "/api/state",
            async context =>
            {
                if (!await ReadBodyAsync(context).ConfigureAwait(false))
                    return;
                await WriteJsonAsync(context, session.GetState()).ConfigureAwait(false);
            }
        );
        app.MapPost(
            "/api/poll",
            async context =>
            {
                if (!await ReadBodyAsync(context).ConfigureAwait(false))
                    return;
                await WriteJsonAsync(context, new { events = session.DrainEvents() }).ConfigureAwait(false);
            }
        );
        app.MapPost(
            "/api/run",
            async context =>
            {
                using var doc = await ReadJsonAsync(context).ConfigureAwait(false);
                if (doc is null)
                    return;
                try
                {
                    var testId = ReadString(doc.RootElement, "testId");
                    var inputs = ReadInputs(doc.RootElement);
                    var confirmed =
                        doc.RootElement.TryGetProperty("userConfirmed", out var confirmElement)
                        && confirmElement.ValueKind == JsonValueKind.True;
                    var result = await session
                        .RunAsync(testId, inputs, confirmed, context.RequestAborted)
                        .ConfigureAwait(false);
                    await WriteJsonAsync(context, result).ConfigureAwait(false);
                }
                catch (DashboardRequestException ex)
                {
                    context.Response.StatusCode = ex.StatusCode;
                    await WriteJsonAsync(context, new { error = ex.Message, errorCode = ex.ErrorCode })
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
                {
                    context.Response.StatusCode = StatusCodes.Status502BadGateway;
                    await WriteJsonAsync(
                            context,
                            new
                            {
                                error = DashboardFailureClassifier.ResponseUncertain.Reason,
                                errorCode = DashboardFailureClassifier.ResponseUncertain.Code,
                            }
                        )
                        .ConfigureAwait(false);
                }
            }
        );
        app.MapPost(
            "/api/execute",
            async context =>
            {
                using var doc = await ReadJsonAsync(context).ConfigureAwait(false);
                if (doc is null)
                    return;
                try
                {
                    var testId = ReadString(doc.RootElement, "testId");
                    var confirmed =
                        doc.RootElement.TryGetProperty("userConfirmed", out var confirmElement)
                        && confirmElement.ValueKind == JsonValueKind.True;
                    var result = await session
                        .ExecutePreparedAsync(testId, confirmed, context.RequestAborted)
                        .ConfigureAwait(false);
                    await WriteJsonAsync(context, result).ConfigureAwait(false);
                }
                catch (DashboardRequestException ex)
                {
                    context.Response.StatusCode = ex.StatusCode;
                    await WriteJsonAsync(context, new { error = ex.Message, errorCode = ex.ErrorCode })
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
                {
                    context.Response.StatusCode = StatusCodes.Status502BadGateway;
                    await WriteJsonAsync(
                            context,
                            new
                            {
                                consumed = true,
                                error = DashboardFailureClassifier.ResponseUncertain.Reason
                                    + " The one-use confirmation was consumed; do not retry.",
                                errorCode = DashboardFailureClassifier.ResponseUncertain.Code,
                            }
                        )
                        .ConfigureAwait(false);
                }
            }
        );
        app.MapPost(
            "/api/mark",
            async context =>
            {
                using var doc = await ReadJsonAsync(context).ConfigureAwait(false);
                if (doc is null)
                    return;
                try
                {
                    session.Mark(
                        ReadString(doc.RootElement, "testId"),
                        ReadString(doc.RootElement, "status"),
                        ReadString(doc.RootElement, "note")
                    );
                    await WriteJsonAsync(context, new { saved = true }).ConfigureAwait(false);
                }
                catch (DashboardRequestException ex)
                {
                    context.Response.StatusCode = ex.StatusCode;
                    await WriteJsonAsync(context, new { error = ex.Message, errorCode = ex.ErrorCode })
                        .ConfigureAwait(false);
                }
            }
        );
        app.MapPost(
            "/api/report",
            async context =>
            {
                if (!await ReadBodyAsync(context).ConfigureAwait(false))
                    return;
                context.Response.ContentType = "text/plain; charset=utf-8";
                context.Response.Headers["Content-Disposition"] = "attachment; filename=bridge-test-report.txt";
                await context.Response.WriteAsync(session.ExportReport(), context.RequestAborted).ConfigureAwait(false);
            }
        );

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        allowedHost = $"127.0.0.1:{port}";
        expectedOrigin = $"http://{allowedHost}";
        var baseUrl = expectedOrigin + "/";
        return new DashboardApp(app, baseUrl, baseUrl + "#" + sessionKey, session);
    }

    private static Task<bool> ReadBodyAsync(HttpContext context)
    {
        if (!context.Request.HasJsonContentType())
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return Task.FromResult(false);
        }
        return Task.FromResult(true);
    }

    private static async Task<JsonDocument?> ReadJsonAsync(HttpContext context)
    {
        if (!await ReadBodyAsync(context).ConfigureAwait(false))
            return null;
        await using var memory = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > MaximumRequestBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return null;
            }
            await memory.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
        }
        try
        {
            var document = JsonDocument.Parse(memory.ToArray(), new JsonDocumentOptions { MaxDepth = 12 });
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return document;
            document.Dispose();
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await WriteJsonAsync(context, new { error = "Request must be a JSON object." }).ConfigureAwait(false);
            return null;
        }
        catch (JsonException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await WriteJsonAsync(context, new { error = "Request must be a valid JSON object." }).ConfigureAwait(false);
            return null;
        }
    }

    private static Dictionary<string, string> ReadInputs(JsonElement document)
    {
        if (!document.TryGetProperty("input", out var input) || input.ValueKind == JsonValueKind.Null)
            return new Dictionary<string, string>(StringComparer.Ordinal);
        if (input.ValueKind != JsonValueKind.Object)
            throw new DashboardRequestException("Test inputs must be an object.", StatusCodes.Status400BadRequest);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in input.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
                throw new DashboardRequestException("Test input values must be text.", StatusCodes.Status400BadRequest);
            result.Add(property.Name, property.Value.GetString() ?? string.Empty);
        }
        return result;
    }

    private static string ReadString(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static Task WriteJsonAsync(HttpContext context, object value) =>
        context.Response.WriteAsJsonAsync(value, JsonOptions, context.RequestAborted);
}

internal static class DashboardSecurity
{
    internal const string SessionKeyHeader = "X-Dashboard-Session-Key";

    internal static bool IsValidSessionKey(string supplied, string expected)
    {
        var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        return suppliedBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
    }
}

internal sealed class DashboardRequestException(string message, int statusCode, string? errorCode = null)
    : Exception(message)
{
    internal int StatusCode { get; } = statusCode;
    internal string? ErrorCode { get; } = errorCode;
}
