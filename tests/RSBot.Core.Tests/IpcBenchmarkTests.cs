using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RSBot.Core.MultiChar.Ipc;
using Xunit;
using Phase3FakeHandler = RSBot.Core.Tests.MultiCharPhase3Tests.Phase3FakeHandler;

namespace RSBot.Core.Tests;

// The IPC latency benchmark asserts a timing threshold. It runs alone (no other test collection runs alongside it),
// so unrelated parallel tests cannot add CPU or thread-pool contention to its measurements.
[CollectionDefinition("IpcBenchmark", DisableParallelization = true)]
public class IpcBenchmarkCollection
{
    // Marker class for the xUnit non-parallel collection.
}

[Collection("IpcBenchmark")]
public sealed class IpcBenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public IpcBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task ScalabilityBenchmark_ConcurrentIpcChannels_MeasuresLatencyAndCleansUp()
    {
        var counts = new[] { 1, 4, 8, 12 };
        foreach (var count in counts)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var proc = Process.GetCurrentProcess();
            proc.Refresh();
            var memBefore = proc.WorkingSet64;
            var threadsBefore = proc.Threads.Count;
            var handlesBefore = proc.HandleCount;

            var swStart = Stopwatch.StartNew();
            var servers = new List<BotIpcServer>(count);
            var clients = new List<BotIpcClient>(count);
            var connectTasks = new List<Task>(count);

            for (var i = 0; i < count; i++)
            {
                var pipe = IpcPipeName.Create($"bench-{count}-{i}");
                var server = new BotIpcServer(pipe);
                var client = new BotIpcClient(pipe, new Phase3FakeHandler(10, 5), telemetryIntervalMs: 500);
                servers.Add(server);
                clients.Add(client);
                var accept = server.WaitForConnectionAsync(5000);
                connectTasks.Add(Task.WhenAll(accept, client.ConnectAsync(5000)));
            }

            await Task.WhenAll(connectTasks);
            swStart.Stop();

            // Warm-up: one ping per channel before any measured round. It is excluded from the averages
            // and the threshold, but its timing is logged so a cold start can be told apart from a stall.
            var warmupMs = new List<double>(count);
            foreach (var s in servers)
            {
                var warmSw = Stopwatch.StartNew();
                var warmAck = await s.SendAckCommandAsync(IpcCommandTypes.Ping, 5000);
                warmSw.Stop();
                Assert.True(warmAck.Success);
                warmupMs.Add(warmSw.Elapsed.TotalMilliseconds);
            }

            var latencies = new List<double>(count * 5);
            for (var round = 0; round < 5; round++)
            {
                var pingSw = servers
                    .Select(async s =>
                    {
                        var sw = Stopwatch.StartNew();
                        var ack = await s.SendAckCommandAsync(IpcCommandTypes.Ping, 5000);
                        sw.Stop();
                        Assert.True(ack.Success);
                        return sw.Elapsed.TotalMilliseconds;
                    })
                    .ToArray();
                latencies.AddRange(await Task.WhenAll(pingSw));
            }

            latencies.Sort();
            var avgMs = latencies.Average();
            var p95Ms = latencies[(int)Math.Clamp(Math.Ceiling(latencies.Count * 0.95) - 1, 0, latencies.Count - 1)];
            var maxMs = latencies[latencies.Count - 1];
            var warmupText = string.Join("/", warmupMs.Select(v => v.ToString("F1")));

            proc.Refresh();
            var memDeltaMb = (proc.WorkingSet64 - memBefore) / (1024d * 1024d);
            var threadDelta = proc.Threads.Count - threadsBefore;
            var handleDelta = proc.HandleCount - handlesBefore;

            var swStop = Stopwatch.StartNew();
            foreach (var c in clients)
                c.Dispose();
            foreach (var s in servers)
                s.Dispose();
            swStop.Stop();

            var benchLine =
                $"[BENCH N={count, 2}] start={swStart.ElapsedMilliseconds, 4}ms | "
                + $"avgPing={avgMs:F2}ms p95={p95Ms:F2}ms maxPing={maxMs:F2}ms | "
                + $"warmup={warmupText}ms | "
                + $"stop={swStop.ElapsedMilliseconds, 3}ms | "
                + $"dMem={memDeltaMb:+0.0;-0.0}MB dThr={threadDelta:+0;-0} dHnd={handleDelta:+0;-0}";
            _output.WriteLine(benchLine);
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "oasisbot-phase3-bench.txt"),
                    benchLine + Environment.NewLine
                );
            }
            catch { }

            Assert.True(avgMs < 250, $"Unexpected IPC ping latency ({avgMs:F1}ms) at N={count}.");
        }
    }
}
