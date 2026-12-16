using System;
using System.Windows.Forms;

namespace RSBot.Core.UI;

/// <summary>
/// Thread-safe, disposal-aware WinForms helpers that avoid CheckForIllegalCrossThreadCalls hacks
/// and prevent ObjectDisposedException or deadlock races during shutdown.
/// </summary>
public static class ControlExtensions
{
    /// <summary>
    /// Runs <paramref name="action" /> on the control's UI thread asynchronously when invoked
    /// from a background thread, or immediately when already on the UI thread.
    /// Safely no-ops if the control is null, disposing, disposed, or has no handle yet.
    /// </summary>
    public static void SafeUi(this Control control, Action action)
    {
        if (control == null || action == null || control.IsDisposed || control.Disposing)
            return;

        if (!control.InvokeRequired)
        {
            action();
            return;
        }

        if (!control.IsHandleCreated)
            return;

        try
        {
            control.BeginInvoke(
                new Action(() =>
                {
                    if (control.IsDisposed || control.Disposing)
                        return;

                    action();
                })
            );
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    /// <summary>
    /// Scales a logical 96-DPI pixel value to the control's current DPI.
    /// </summary>
    public static int ScaleLogical(this Control control, int logicalPixels)
    {
        var dpi = control is { IsDisposed: false, DeviceDpi: > 0 } ? control.DeviceDpi : 96;
        return (int)Math.Round(logicalPixels * (dpi / 96.0f));
    }
}
