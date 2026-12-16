using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Views;

public partial class Updater : UIWindow
{
    private readonly System.Collections.Generic.Dictionary<(float, FontStyle), Font> _cachedFonts = new();

    /// <summary>
    ///     GitHub update address
    /// </summary>
    private readonly string _githubUrl = "https://api.github.com/repos/Silkroad-Developer-Community/OasisBot/releases";

    /// <summary>
    ///     Localhost update address (for testing)
    /// </summary>
    private readonly string _localhostUrl = "http://localhost:8000/update.json";

    /// <summary>
    ///     Final update address
    /// </summary>
    private string _updateUrl => GlobalConfig.Profile.DebugEnvironment ? _localhostUrl : _githubUrl;

    /// <summary>
    ///     Get or sets the web client
    /// </summary>
    private WebClient _webClient;

    /// <summary>
    /// The download URL for the installer
    /// </summary>
    private string _downloadUrl;

    private string _downloadTempPath;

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

    private static bool IsAllowedDownloadUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        if (GlobalConfig.Profile.DebugEnvironment)
        {
            if (uri.Scheme is "http" or "https" && uri.IsLoopback)
                return true;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        return uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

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
        CleanupWebClient();
        foreach (var font in _cachedFonts.Values)
            font.Dispose();
        _cachedFonts.Clear();
    }

    private void CleanupWebClient()
    {
        if (_webClient == null)
            return;

        _webClient.DownloadProgressChanged -= _Client_DownloadProgressChanged;
        _webClient.DownloadFileCompleted -= _Client_DownloadFileCompleted;
        _webClient.Dispose();
        _webClient = null;
    }

    private void _Client_DownloadFileCompleted(object sender, AsyncCompletedEventArgs e)
    {
        var tempPath = _downloadTempPath;
        _downloadTempPath = null;
        CleanupWebClient();

        if (e.Cancelled || e.Error != null)
        {
            if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch { }
            }

            btnDownload.Enabled = true;
            var reason = e.Cancelled ? "Download was cancelled." : e.Error.Message;
            MessageBox.Show(
                $"Failed to download update: {reason}",
                "Update Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            return;
        }

        var installerPath = Path.Combine(Kernel.BasePath, "RSBot-Setup-Latest.exe");
        try
        {
            if (string.IsNullOrEmpty(tempPath) || !File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
                throw new IOException("Downloaded installer file is missing or empty.");

            File.Move(tempPath, installerPath, overwrite: true);
            Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true });
            Application.Exit();
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch { }
            }

            btnDownload.Enabled = true;
            MessageBox.Show(
                $"Failed to launch installer: {ex.Message}\n\nNote: If you are testing with the mock updater, the downloaded file is a dummy and cannot be executed.",
                "Update Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
    }

    private void _Client_DownloadProgressChanged(object sender, DownloadProgressChangedEventArgs e)
    {
        try
        {
            downloadProgress.Value = Math.Clamp(e.ProgressPercentage, 0, 100);
            lblDownloadInfo.Text = string.Format(
                "{0} MB / {1} MB",
                (e.BytesReceived / 1024d / 1024d).ToString("0.00"),
                (e.TotalBytesToReceive / 1024d / 1024d).ToString("0.00")
            );
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Error!", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void btnDownload_Click(object sender, EventArgs e)
    {
        if (!IsAllowedDownloadUrl(_downloadUrl))
        {
            MessageBox.Show(
                "Update download URL is invalid or untrusted.",
                "Update Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            return;
        }

        try
        {
            btnDownload.Enabled = false;
            downloadProgress.Visible = true;
            downloadProgress.Location = new Point(20, 45);
            cbChangeLog.Checked = false;
            centerPanel.Visible = false;
            lblInfo.Text = "Downloading updates ...";

            CleanupWebClient();
            _webClient = new WebClient();
            _webClient.Headers.Add("User-Agent", "OasisBot-Updater");
            _webClient.DownloadProgressChanged += _Client_DownloadProgressChanged;
            _webClient.DownloadFileCompleted += _Client_DownloadFileCompleted;

            _downloadTempPath = Path.Combine(Kernel.BasePath, $"RSBot-Setup-Latest.{Guid.NewGuid():N}.part");
            _webClient.DownloadFileAsync(new Uri(_downloadUrl), _downloadTempPath);
        }
        catch (Exception ex)
        {
            CleanupWebClient();
            btnDownload.Enabled = true;
            MessageBox.Show(ex.Message, "Error!", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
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
    ///     Check for Updates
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
            var releases = Newtonsoft.Json.JsonConvert.DeserializeObject<dynamic>(json);

            if (releases == null || releases.Count == 0)
                return false;

            var latest = releases[0];
            var versionString = (string)latest.tag_name;
            if (string.IsNullOrWhiteSpace(versionString))
                return false;

            if (versionString.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                versionString = versionString.Substring(1);

            if (!Version.TryParse(versionString, out var version))
                return false;

            if (version > _currentVersion)
            {
                if (latest.assets == null || latest.assets.Count == 0)
                    return false;

                var candidateUrl = (string)latest.assets[0].browser_download_url;
                if (!IsAllowedDownloadUrl(candidateUrl))
                {
                    Log.Error("Rejected untrusted update download URL.");
                    return false;
                }

                _downloadUrl = candidateUrl;
                var body = (string)latest.body;

                var palette = UiThemeManager.Current;
                Append("Build " + version, palette.PrimaryAccent, FontStyle.Bold, 13);
                Append("\n", palette.TextMuted);

                if (!string.IsNullOrEmpty(body))
                {
                    foreach (var line in body.Split('\n'))
                        Append(line + "\n", palette.TextSecondary);
                }

                rtbUpdateInfo.SelectionStart = 0;

                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to check for updates: {ex.Message}");
        }

        return false;
    }
}
