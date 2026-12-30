using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Bridge.TestDashboard;
using Xunit;

namespace RSBot.Bridge.Tests;

public sealed class BridgeDashboardTests
{
    [Fact]
    public async Task LocalApi_RequiresSessionKeyOriginAndExactHost()
    {
        var fake = new FakeBridgeFactory();
        await using var app = await DashboardHost.StartAsync(new DashboardOptions(null), fake, CancellationToken.None);
        using var client = new HttpClient { BaseAddress = new Uri(app.BaseUrl) };

        using var noKey = Request(app, "/api/catalog", includeKey: false);
        using var deniedNoKey = await client.SendAsync(noKey);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedNoKey.StatusCode);

        using var badOrigin = Request(app, "/api/catalog");
        badOrigin.Headers.Remove("Origin");
        badOrigin.Headers.Add("Origin", "http://evil.example");
        using var deniedOrigin = await client.SendAsync(badOrigin);
        Assert.Equal(HttpStatusCode.Forbidden, deniedOrigin.StatusCode);

        using var badHost = Request(app, "/api/catalog");
        badHost.Headers.Host = "localhost:" + new Uri(app.BaseUrl).Port;
        using var deniedHost = await client.SendAsync(badHost);
        Assert.Equal(HttpStatusCode.BadRequest, deniedHost.StatusCode);
        Assert.Empty(fake.Client.Commands);
    }

    [Fact]
    public async Task Dashboard_UsesOnlyCatalogCommands_RedactsRepliesAndExportsSafeReport()
    {
        var fake = new FakeBridgeFactory();
        await using var app = await DashboardHost.StartAsync(new DashboardOptions(null), fake, CancellationToken.None);
        using var client = new HttpClient { BaseAddress = new Uri(app.BaseUrl) };

        using var connect = Request(app, "/api/connect", new { processId = 4242 });
        using var connectReply = await client.SendAsync(connect);
        Assert.Equal(HttpStatusCode.OK, connectReply.StatusCode);

        var statusTest = DashboardTestCatalog.All.Single(test => test.Title == "Read bot status");
        using var arbitrary = Request(
            app,
            "/api/run",
            new { testId = statusTest.Id, input = new { command = "shutdown" } }
        );
        using var arbitraryReply = await client.SendAsync(arbitrary);
        Assert.Equal(HttpStatusCode.BadRequest, arbitraryReply.StatusCode);
        Assert.Empty(fake.Client.Commands);

        using var run = Request(
            app,
            "/api/run",
            new { testId = statusTest.Id, input = new System.Collections.Generic.Dictionary<string, string>() }
        );
        using var runResponse = await client.SendAsync(run);
        Assert.Equal(HttpStatusCode.OK, runResponse.StatusCode);
        var responseText = await runResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("BRIDGE_SECRET_TOKEN", responseText, StringComparison.Ordinal);
        Assert.DoesNotContain("PrivateHeroAccount", responseText, StringComparison.Ordinal);
        Assert.DoesNotContain("PrivateChatBody", responseText, StringComparison.Ordinal);
        Assert.Contains("[redacted]", responseText, StringComparison.Ordinal);
        Assert.Single(fake.Client.Commands);
        Assert.Equal("getStatus", fake.Client.Commands[0].Command);

        using var poll = Request(app, "/api/poll", new System.Collections.Generic.Dictionary<string, string>());
        using var pollResponse = await client.SendAsync(poll);
        var eventText = await pollResponse.Content.ReadAsStringAsync();
        Assert.Contains("bridge-event", eventText, StringComparison.Ordinal);
        Assert.DoesNotContain("PrivateHeroAccount", eventText, StringComparison.Ordinal);

        using var mark = Request(
            app,
            "/api/mark",
            new
            {
                testId = statusTest.Id,
                status = "pass",
                note = "Confirmed in game",
            }
        );
        using var markResponse = await client.SendAsync(mark);
        Assert.Equal(HttpStatusCode.OK, markResponse.StatusCode);
        using var unsafeMark = Request(
            app,
            "/api/mark",
            new
            {
                testId = statusTest.Id,
                status = "pass",
                note = "PrivateHeroAccount",
            }
        );
        using var unsafeMarkResponse = await client.SendAsync(unsafeMark);
        Assert.Equal(HttpStatusCode.BadRequest, unsafeMarkResponse.StatusCode);

        using var reportRequest = Request(
            app,
            "/api/report",
            new System.Collections.Generic.Dictionary<string, string>()
        );
        using var reportResponse = await client.SendAsync(reportRequest);
        var report = await reportResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, reportResponse.StatusCode);
        Assert.DoesNotContain("BRIDGE_SECRET_TOKEN", report, StringComparison.Ordinal);
        Assert.DoesNotContain("BRIDGE_CONFIRMATION_ID", report, StringComparison.Ordinal);
        Assert.DoesNotContain("PrivateHeroAccount", report, StringComparison.Ordinal);
        Assert.DoesNotContain("PrivateChatBody", report, StringComparison.Ordinal);
        Assert.Contains("Read bot status | PASS | Note: Confirmed in game", report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "setPickupSetting",
        "Stop the bot before changing training, pickup, Lure, Trade, or Party settings.",
        "BOT_MUST_BE_STOPPED"
    )]
    [InlineData(
        "castSkill",
        "Only a learned, ready non-attack buff with safe current equipment/target is allowed.",
        "BUFF_PRECONDITION_FAILED"
    )]
    [InlineData(
        "setPartySetting",
        "Stop the bot before changing training, pickup, Lure, Trade, or Party settings.",
        "BOT_MUST_BE_STOPPED"
    )]
    [InlineData(
        "invitePartyMember",
        "The current party must be active, led by this character, and accepting invites.",
        "INVITE_PRECONDITION_FAILED"
    )]
    [InlineData("joinMatchingParty", "Party selection is invalid, expired, or already used.", "PARTY_SELECTION_STALE")]
    [InlineData("sendChat", "Chat could not be sent.", "CHAT_DISPATCH_REJECTED")]
    public void FailureClassifier_ProvidesSafeReasonsForObservedCommandFamilies(
        string command,
        string bridgeError,
        string expectedCode
    )
    {
        var failure = DashboardFailureClassifier.FromBridgeReply(command, bridgeError);
        Assert.Equal(expectedCode, failure.Code);
        Assert.False(string.IsNullOrWhiteSpace(failure.Reason));
        Assert.DoesNotContain(bridgeError, failure.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BridgeFailure_ShowsSafeReasonAndExportsOnlyCode()
    {
        var fake = new FakeBridgeFactory();
        fake.Client.NextReplyBody =
            """{"version":1,"type":"response","success":false,"error":"Stop the bot before changing training, pickup, Lure, Trade, or Party settings. PRIVATE_TARGET_NAME"}""";
        await using var app = await DashboardHost.StartAsync(new DashboardOptions(null), fake, CancellationToken.None);
        using var client = new HttpClient { BaseAddress = new Uri(app.BaseUrl) };
        using var connect = Request(app, "/api/connect", new { processId = 4242 });
        using var connectReply = await client.SendAsync(connect);
        Assert.Equal(HttpStatusCode.OK, connectReply.StatusCode);

        var test = DashboardTestCatalog.All.Single(item => item.Command == "setPickupSetting");
        using var run = Request(
            app,
            "/api/run",
            new { testId = test.Id, input = new System.Collections.Generic.Dictionary<string, string>() }
        );
        using var runResponse = await client.SendAsync(run);
        var runBody = await runResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, runResponse.StatusCode);
        Assert.Contains("BOT_MUST_BE_STOPPED", runBody, StringComparison.Ordinal);
        Assert.Contains("The bot must be stopped", runBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Stop the bot before changing", runBody, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE_TARGET_NAME", runBody, StringComparison.Ordinal);
        using var poll = Request(app, "/api/poll", new System.Collections.Generic.Dictionary<string, string>());
        using var pollResponse = await client.SendAsync(poll);
        var pollBody = await pollResponse.Content.ReadAsStringAsync();
        Assert.Contains("BOT_MUST_BE_STOPPED", pollBody, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE_TARGET_NAME", pollBody, StringComparison.Ordinal);

        using var mark = Request(
            app,
            "/api/mark",
            new
            {
                testId = test.Id,
                status = "fail",
                note = "Reply did not match expectation",
            }
        );
        using var markResponse = await client.SendAsync(mark);
        Assert.Equal(HttpStatusCode.OK, markResponse.StatusCode);
        using var reportRequest = Request(
            app,
            "/api/report",
            new System.Collections.Generic.Dictionary<string, string>()
        );
        using var reportResponse = await client.SendAsync(reportRequest);
        var report = await reportResponse.Content.ReadAsStringAsync();
        Assert.Contains("Error code: BOT_MUST_BE_STOPPED", report, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE_TARGET_NAME", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Stop the bot before changing", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PipeFailure_ShowsUncertainCodeAndDoesNotRetry()
    {
        var fake = new FakeBridgeFactory();
        fake.Client.NextException = new IOException("simulated disconnect after command dispatch");
        await using var app = await DashboardHost.StartAsync(new DashboardOptions(null), fake, CancellationToken.None);
        using var client = new HttpClient { BaseAddress = new Uri(app.BaseUrl) };
        using var connect = Request(app, "/api/connect", new { processId = 4242 });
        using var connectReply = await client.SendAsync(connect);
        Assert.Equal(HttpStatusCode.OK, connectReply.StatusCode);

        var test = DashboardTestCatalog.All.Single(item => item.Command == "sendChat");
        using var run = Request(
            app,
            "/api/run",
            new
            {
                testId = test.Id,
                input = new System.Collections.Generic.Dictionary<string, string> { ["message"] = "SAFE_TEST_MESSAGE" },
            }
        );
        using var runResponse = await client.SendAsync(run);
        var runBody = await runResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadGateway, runResponse.StatusCode);
        Assert.Contains("RESPONSE_UNCERTAIN", runBody, StringComparison.Ordinal);
        Assert.DoesNotContain("SAFE_TEST_MESSAGE", runBody, StringComparison.Ordinal);
        Assert.Single(fake.Client.Commands);

        using var mark = Request(
            app,
            "/api/mark",
            new
            {
                testId = test.Id,
                status = "fail",
                note = "Response uncertain — do not retry",
            }
        );
        using var markResponse = await client.SendAsync(mark);
        Assert.Equal(HttpStatusCode.OK, markResponse.StatusCode);
        using var reportRequest = Request(
            app,
            "/api/report",
            new System.Collections.Generic.Dictionary<string, string>()
        );
        using var reportResponse = await client.SendAsync(reportRequest);
        var report = await reportResponse.Content.ReadAsStringAsync();
        Assert.Contains("Error code: RESPONSE_UNCERTAIN", report, StringComparison.Ordinal);
        Assert.DoesNotContain("SAFE_TEST_MESSAGE", report, StringComparison.Ordinal);
        Assert.Single(fake.Client.Commands);
    }

    [Fact]
    public async Task DestructiveAction_RequiresBridgePrepareAndDistinctClick_AndIsNeverRetried()
    {
        var fake = new FakeBridgeFactory();
        await using var app = await DashboardHost.StartAsync(new DashboardOptions(null), fake, CancellationToken.None);
        using var client = new HttpClient { BaseAddress = new Uri(app.BaseUrl) };
        using var connect = Request(app, "/api/connect", new { processId = 4242 });
        using var connected = await client.SendAsync(connect);
        Assert.Equal(HttpStatusCode.OK, connected.StatusCode);

        var drop = DashboardTestCatalog.All.Single(test => test.Title == "Drop one expendable full stack");
        using var prepare = Request(app, "/api/run", new { testId = drop.Id, input = new { setting = "7" } });
        using var preparedResponse = await client.SendAsync(prepare);
        Assert.Equal(HttpStatusCode.OK, preparedResponse.StatusCode);
        var preparedText = await preparedResponse.Content.ReadAsStringAsync();
        Assert.Contains("requiresExecuteClick", preparedText, StringComparison.Ordinal);
        Assert.DoesNotContain("BRIDGE_CONFIRMATION_ID", preparedText, StringComparison.Ordinal);
        Assert.Single(fake.Client.Commands);
        Assert.Equal("prepareItemDrop", fake.Client.Commands[0].Command);

        using var repeatedPrepare = Request(app, "/api/run", new { testId = drop.Id, input = new { setting = "7" } });
        using var repeatedPrepareResponse = await client.SendAsync(repeatedPrepare);
        Assert.Equal(HttpStatusCode.Conflict, repeatedPrepareResponse.StatusCode);
        Assert.Single(fake.Client.Commands);

        using var noClick = Request(app, "/api/execute", new { testId = drop.Id, userConfirmed = false });
        using var noClickResponse = await client.SendAsync(noClick);
        Assert.Equal(HttpStatusCode.BadRequest, noClickResponse.StatusCode);
        Assert.Single(fake.Client.Commands);

        using var execute = Request(app, "/api/execute", new { testId = drop.Id, userConfirmed = true });
        using var executeResponse = await client.SendAsync(execute);
        Assert.Equal(HttpStatusCode.OK, executeResponse.StatusCode);
        Assert.Equal("dropItem", fake.Client.Commands[1].Command);
        Assert.Equal("BRIDGE_CONFIRMATION_ID", fake.Client.Commands[1].Fields["value"]);

        using var retry = Request(app, "/api/execute", new { testId = drop.Id, userConfirmed = true });
        using var retryResponse = await client.SendAsync(retry);
        Assert.Equal(HttpStatusCode.Conflict, retryResponse.StatusCode);
        Assert.Equal(2, fake.Client.Commands.Length);
    }

    private static HttpRequestMessage Request(DashboardApp app, string path, object body = null, bool includeKey = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body ?? new System.Collections.Generic.Dictionary<string, string>()),
        };
        request.Headers.Add("Origin", new Uri(app.BaseUrl).GetLeftPart(UriPartial.Authority));
        if (includeKey)
            request.Headers.Add(DashboardSecurity.SessionKeyHeader, new Uri(app.LaunchUrl).Fragment.TrimStart('#'));
        return request;
    }

    private sealed class FakeBridgeFactory : IBridgeClientFactory
    {
        internal readonly FakeBridgeClient Client = new();

        public IReadOnlyList<BridgeInstanceInfo> ListInstances() => [new BridgeInstanceInfo(4242, 1)];

        public Task<IBridgeClient> ConnectAsync(int processId, CancellationToken cancellationToken) =>
            processId == 4242
                ? Task.FromResult<IBridgeClient>(Client)
                : throw new InvalidOperationException("No fake bridge.");
    }

    private sealed class FakeBridgeClient : IBridgeClient
    {
        private readonly ConcurrentQueue<(
            string Command,
            System.Collections.Generic.Dictionary<string, string> Fields
        )> _commands = new();
        private Action<JsonElement> _eventReceived;
        internal string NextReplyBody;
        internal Exception NextException;
        internal (string Command, System.Collections.Generic.Dictionary<string, string> Fields)[] Commands =>
            _commands.ToArray();
        public event Action<JsonElement> EventReceived
        {
            add => _eventReceived += value;
            remove => _eventReceived -= value;
        }
        public event Action Disconnected
        {
            add { }
            remove { }
        }

        public Task<JsonElement> SendCommandAsync(
            string command,
            IReadOnlyDictionary<string, string> fields,
            CancellationToken cancellationToken
        )
        {
            _commands.Enqueue(
                (command, fields.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal))
            );
            if (NextException != null)
            {
                var exception = NextException;
                NextException = null;
                throw exception;
            }
            using var eventDocument = JsonDocument.Parse(
                """{"version":1,"type":"event","event":"status","data":{"characterName":"PrivateHeroAccount","status":"Running"}}"""
            );
            _eventReceived?.Invoke(eventDocument.RootElement.Clone());
            var body =
                NextReplyBody
                ?? (
                    command.StartsWith("prepare", StringComparison.Ordinal)
                        ? """{"version":1,"type":"response","requestId":"req","command":"prepareItemDrop","success":true,"data":{"confirmationId":"BRIDGE_CONFIRMATION_ID"}}"""
                        : """{"version":1,"type":"response","requestId":"req","command":"getStatus","success":true,"data":{"characterName":"PrivateHeroAccount","message":"PrivateChatBody","token":"BRIDGE_SECRET_TOKEN","status":"Running"}}"""
                );
            NextReplyBody = null;
            using var document = JsonDocument.Parse(body);
            return Task.FromResult(document.RootElement.Clone());
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
