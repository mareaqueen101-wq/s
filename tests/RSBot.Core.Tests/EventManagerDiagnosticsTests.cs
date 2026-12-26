using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RSBot.Core.Event;
using Xunit;

namespace RSBot.Core.Tests;

// SIL-03: a listener skipped for a parameter-count mismatch must be reported once, and async dispatch must be
// chosen by an explicit packet-thread flag, not by the thread name.
public class EventManagerDiagnosticsTests
{
    [Fact]
    public void ParameterCountMismatch_IsLoggedAsWarning()
    {
        var name = "Test.Mismatch." + Guid.NewGuid();
        Action<string, int> listener = (_, _) => { };
        var captured = Capture(out var log);

        try
        {
            EventManager.SubscribeEvent(name, listener);
            EventManager.FireEvent(name, "one argument only");

            Assert.Contains(log, line => line.Contains(name));
        }
        finally
        {
            EventManager.UnsubscribeEvent(name, listener);
            EventManager.UnsubscribeEvent("OnAddLog", captured);
        }
    }

    [Fact]
    public void ParameterCountMismatch_IsLoggedOnce()
    {
        var name = "Test.MismatchOnce." + Guid.NewGuid();
        Action<string, int> listener = (_, _) => { };
        var captured = Capture(out var log);

        try
        {
            EventManager.SubscribeEvent(name, listener);
            EventManager.FireEvent(name, "one");
            EventManager.FireEvent(name, "one");
            EventManager.FireEvent(name, "one");

            Assert.Single(log.Where(line => line.Contains(name)));
        }
        finally
        {
            EventManager.UnsubscribeEvent(name, listener);
            EventManager.UnsubscribeEvent("OnAddLog", captured);
        }
    }

    [Fact]
    public void FlaggedPacketThread_DispatchesAsync()
    {
        var name = "Test.Flagged." + Guid.NewGuid();
        var handlerThread = -1;
        var done = new ManualResetEventSlim(false);
        Action listener = () =>
        {
            handlerThread = Environment.CurrentManagedThreadId;
            done.Set();
        };
        EventManager.SubscribeEvent(name, listener);

        try
        {
            var firingThread = -1;
            var firer = new Thread(() =>
            {
                EventManager.IsPacketThread = true;
                firingThread = Environment.CurrentManagedThreadId;
                EventManager.FireEvent(name);
            })
            {
                IsBackground = true,
            };
            firer.Start();
            firer.Join(5000);

            Assert.True(done.Wait(5000), "The listener did not run.");
            Assert.NotEqual(firingThread, handlerThread);
        }
        finally
        {
            EventManager.UnsubscribeEvent(name, listener);
        }
    }

    [Fact]
    public void UnflaggedThread_WithPacketThreadName_DispatchesSynchronously()
    {
        var name = "Test.NamedOnly." + Guid.NewGuid();
        var handlerThread = -1;
        var firingThread = -1;
        var done = new ManualResetEventSlim(false);
        Action listener = () =>
        {
            handlerThread = Environment.CurrentManagedThreadId;
            done.Set();
        };
        EventManager.SubscribeEvent(name, listener);

        try
        {
            var worker = new Thread(() =>
            {
                firingThread = Environment.CurrentManagedThreadId;
                EventManager.FireEvent(name);
            })
            {
                Name = "Network.PacketProcessor",
                IsBackground = true,
            };
            worker.Start();
            worker.Join(5000);

            Assert.True(done.Wait(5000), "The listener did not run.");
            Assert.Equal(firingThread, handlerThread);
        }
        finally
        {
            EventManager.UnsubscribeEvent(name, listener);
        }
    }

    private static Action<string, LogLevel> Capture(out List<string> lines)
    {
        var sink = new List<string>();
        var gate = new object();
        Action<string, LogLevel> capture = (text, level) =>
        {
            if (level == LogLevel.Warning)
            {
                lock (gate)
                {
                    sink.Add(text);
                }
            }
        };
        EventManager.SubscribeEvent("OnAddLog", capture);
        lines = sink;
        return capture;
    }
}
