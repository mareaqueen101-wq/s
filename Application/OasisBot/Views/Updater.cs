using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.UI;
using RSBot.Core.Updates;
using SDUI.Controls;

namespace RSBot.Views;

/// <summary>
///     Notify-only update prompt. It never downloads or runs an installer; it offers the official release page.
/// </summary>
public partial class Updater : UIWindow
{
    private readonly System.Collections.Generic.Dictionary<(float, FontStyle), Font> _cachedFonts = new();

    /// <summary>
    ///     GitHub release list (drafts and prereleases are filtered by ReleaseSelector)
    /// </summary>
    private readonly string _githubUrl = ReleaseSelector.ReleasesApiUrl;

    /// <summary>
    ///     Localhost update address (for testing)
    /// </summary>
    private readonly string _localhostUrl = "http://localhost:8000/update.json";

    /// <summary>
    ///     Final update address
    /// </summary>
    private string _updateUrl => GlobalConfig.Profile.DebugEnvironment ? _localhostUrl : _githubUrl;

    /// <summary>
    ///     Official release page of the announced release. Only ever opened, never downloaded.
    /// </summary>
    private string _releasePageUrl;

    public Updater()
    {
        InitializeComponent();
        FullDrawHatch = false;
        Disposed += OnUpdaterDisposed;
        UiThemeManager.ApplyToControlTree(this);
    }

    /// <summary>
    ///     Get current version
    /// </summary>
    private Version _currentVersion => Assembly.GetExecutingAssembly().GetName().Version;

    private Font GetOrCreateFont(float emSize, FontStyle fontStyle)
    {
        var size = emSize == 0 ? rtbUpdateInfo.Font.Size : emSize;
        var key = (size, fontStyle);
        if (!_cachedFonts.TryGetValue(key, out var font))
        {
            font = new Font(Font.FontFamily, size, fontStyle);
            _cachedFonts[key] = font;
        }

        return font;
    }

    private void Append(string text, Color color, FontStyle fontStyle = FontStyle.Regular, float emSize = 0)
    {
        rtbUpdateInfo.SuspendLayout();
        try
        {
            rtbUpdateInfo.Select(rtbUpdateInfo.TextLength, text.Length);
            rtbUpdateInfo.SelectionColor = color;
            rtbUpdateInfo.SelectionFont = GetOrCreateFont(emSize, fontStyle);
            rtbUpdateInfo.Write(text);
        }
        finally
        {
            rtbUpdateInfo.ResumeLayout();
        }
    }

    private void OnUpdaterDisposed(object sender, EventArgs e)
    {
        foreach (var font in _cachedFonts.Values)
            font.Dispose();
        _cachedFonts.Clear();
    }

    private async void cbChangeLog_CheckedChanged(object sender, EventArgs e)
    {
        var expand = cbChangeLog.Checked;
        while (!IsDisposed && !Disposing && (expand ? Height < 400 : Height > 110))
        {
            Height = expand ? Math.Min(400, Height + 4) : Math.Max(110, Height - 4);
            await Task.Delay(5);
        }
    }

    /// <summary>
    ///     Opens the official release page in the default browser. Nothing is downloaded or executed.
    /// </summary>
    private void btnDownload_Click(object sender, EventArgs e)
    {
        if (!ReleaseSelector.IsOfficialReleasePage(_releasePageUrl))
        {
            MessageBox.Show(
                "The release page is invalid or untrusted.",
                "Update Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(_releasePageUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"[Updater] Could not open the release page: {ex.Message}");
            MessageBox.Show(
                $"Could not open the release page: {ex.Message}",
                "Update Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
    }

    /// <summary>
    ///     Check for Updates. Returns true when a newer stable release exists and the prompt should be shown.
    /// </summary>
    /// <returns><c>true</c> if there is otherwise, <c>false</c>.</returns>
    public async Task<bool> Check()
    {
        if (!GeneralConfig.Profile.AutoUpdate)
            return false;

        // Rate limiting: Only check once every 12 hours unless in debug environment
        var lastCheck = GeneralConfig.Profile.LastUpdateCheck;
        if (DateTime.Now < lastCheck.AddHours(12) && !GlobalConfig.Profile.DebugEnvironment)
            return false;

        if (!File.Exists(Path.Combine(Kernel.BasePath, "unins000.exe")) && !GlobalConfig.Profile.DebugEnvironment)
            return false;

        // Update the last check time immediately to prevent multiple instances from triggering simultaneously
        GeneralConfig.Profile.LastUpdateCheck = DateTime.Now;
        GeneralConfig.Save();

        try
        {
            using var checkClient = new WebClient();
            checkClient.Headers.Add("User-Agent", "OasisBot-Updater");
            var json = await checkClient.DownloadStringTaskAsync(_updateUrl);

            var selection = ReleaseSelector.Select(json, _currentVersion);
            foreach (var tag in selection.SkippedTags)
                Log.Warn($"[Updater] Skipped release tag '{tag}': not a stable version tag.");

            if (!selection.IsUpdateAvailable || !ReleaseSelector.IsOfficialReleasePage(selection.LatestPageUrl))
                return false;

            _releasePageUrl = selection.LatestPageUrl;

            var palette = UiThemeManager.Current;
            lblInfo.Text = $"Version {selection.LatestTag} is available. Open the release page to download it.";
            btnDownload.Text = "Open release page";

            Append("Version " + selection.LatestTag, palette.PrimaryAccent, FontStyle.Bold, 13);
            Append("\n", palette.TextMuted);

            if (!string.IsNullOrEmpty(selection.LatestBody))
            {
                foreach (var line in selection.LatestBody.Split('\n'))
                    Append(line + "\n", palette.TextSecondary);
            }

            rtbUpdateInfo.SelectionStart = 0;

            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to check for updates: {ex.Message}");
        }

        return false;
    }
}
