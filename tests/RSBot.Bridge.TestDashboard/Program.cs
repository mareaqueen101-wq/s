using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using RSBot.Bridge.TestDashboard;

var options = DashboardOptions.Parse(args);
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    shutdown.Cancel();
};

var app = await DashboardHost.StartAsync(options, new ManifestBridgeClientFactory(), shutdown.Token);
var launchUrl = app.LaunchUrl;
Console.WriteLine("Bridge Test Dashboard is listening on loopback. Keep this window open; press Ctrl+C to stop.");
Console.WriteLine($"Dashboard: {app.BaseUrl}");
try
{
    Process.Start(new ProcessStartInfo(launchUrl) { UseShellExecute = true });
}
catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or PlatformNotSupportedException)
{
    Console.WriteLine($"The browser could not be opened automatically. Open this one-time URL manually: {launchUrl}");
}

try
{
    await app.Application.WaitForShutdownAsync(shutdown.Token);
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
finally
{
    await app.DisposeAsync();
}
