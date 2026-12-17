using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using RSBot.Core.UI;
using RSBot.Views.Dialog;
using SDUI;
using SDUI.Controls;

namespace RSBot.Views;

/// <summary>
/// Centralized Bot Manager window for adding, configuring, launching, pausing/resuming
/// (when supported), stopping, restarting, and monitoring multiple character instances.
/// </summary>
public sealed class BotManagerForm : UIWindowBase
{
    private readonly BotManager _manager;
    private readonly Timer _refreshTimer = new();
    private readonly SplitContainer _split = new();
    private readonly BufferedListView _listCharacters = new();
    private readonly System.Windows.Forms.TextBox _txtLogs = new();
    private readonly System.Windows.Forms.ComboBox _comboLogFilter = new();
    private readonly System.Windows.Forms.Label _lblSummary = new();
    private readonly System.Windows.Forms.Label _lblStatusFeedback = new();
    private readonly System.Windows.Forms.Label _lblMaxLimit = new();
    private readonly System.Windows.Forms.Label _lblLogTitle = new();
    private readonly System.Windows.Forms.NumericUpDown _numMaxInstances = new();
    private readonly System.Windows.Forms.Panel _headerPanel = new();
    private readonly System.Windows.Forms.Panel _globalBar = new();
    private readonly System.Windows.Forms.Panel _instanceBar = new();
    private readonly System.Windows.Forms.Panel _logHeader = new();
    private readonly System.Windows.Forms.Panel _bottomPanel = new();

    private readonly System.Windows.Forms.Button _btnStartAll = new();
    private readonly System.Windows.Forms.Button _btnStopAll = new();
    private readonly System.Windows.Forms.Button _btnRefresh = new();
    private readonly System.Windows.Forms.Button _btnAdd = new();
    private readonly System.Windows.Forms.Button _btnImportCurrent = new();
    private readonly System.Windows.Forms.Button _btnImportLegacy = new();
    private readonly System.Windows.Forms.Button _btnApplyLimit = new();

    private readonly System.Windows.Forms.Button _btnStart = new();
    private readonly System.Windows.Forms.Button _btnStop = new();
    private readonly System.Windows.Forms.Button _btnPauseResume = new();
    private readonly System.Windows.Forms.Button _btnRestart = new();
    private readonly System.Windows.Forms.Button _btnEdit = new();
    private readonly System.Windows.Forms.Button _btnConfig = new();
    private readonly System.Windows.Forms.Button _btnRemove = new();
    private readonly System.Windows.Forms.Button _btnClearLogs = new();

    private bool _isBusy;
    private string _selectedId;
    private Font _monoFont;

    public BotManagerForm(BotManager manager = null)
    {
        _manager = manager ?? Kernel.BotManager;

        DwmMargin = 0;
        Text = "OasisBot - Multi-Character Bot Manager";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1280, 720);
        MinimumSize = new Size(980, 560);

        BuildLayout();
        HookEvents();

        _refreshTimer.Interval = 1000;
        _refreshTimer.Tick += (_, _) => SafeRefresh();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _numMaxInstances.Value = Math.Min(_numMaxInstances.Maximum, _manager?.MaxConcurrentInstances ?? 0);
        ApplyTheme();
        SafeRefresh();
        _refreshTimer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _refreshTimer.Stop();
        _refreshTimer.Dispose();
        _monoFont?.Dispose();
        _monoFont = null;
        UnhookEvents();
        base.OnFormClosed(e);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var bg = BackColor.A == 255 ? BackColor : UiThemeManager.Current.AppBackground;
        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(UiThemeManager.Current.Border, 1f);
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void BuildLayout()
    {
        _headerPanel.Dock = DockStyle.Top;
        _headerPanel.Height = 36;
        _headerPanel.Padding = new Padding(12, 6, 12, 6);

        _lblSummary.Dock = DockStyle.Fill;
        _lblSummary.TextAlign = ContentAlignment.MiddleLeft;
        _lblSummary.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);

        _lblMaxLimit.Text = "Max (0 = ∞):";
        _lblMaxLimit.AutoSize = false;
        _lblMaxLimit.Size = new Size(76, 24);
        _lblMaxLimit.TextAlign = ContentAlignment.MiddleRight;
        _lblMaxLimit.Dock = DockStyle.Right;

        _numMaxInstances.Minimum = 0;
        _numMaxInstances.Maximum = 100;
        _numMaxInstances.Size = new Size(56, 24);
        _numMaxInstances.Dock = DockStyle.Right;

        ConfigureButton(_btnApplyLimit, "Set", 46, (_, _) => ApplyMaxLimit());
        _btnApplyLimit.Dock = DockStyle.Right;

        _headerPanel.Controls.Add(_lblSummary);
        _headerPanel.Controls.Add(_lblMaxLimit);
        _headerPanel.Controls.Add(_numMaxInstances);
        _headerPanel.Controls.Add(_btnApplyLimit);

        _globalBar.Dock = DockStyle.Top;
        _globalBar.Height = 42;
        _globalBar.Padding = new Padding(10, 6, 10, 6);
        var globalFlow = CreateToolbarFlow();
        ConfigureButton(_btnStartAll, "Start All", 84, async (_, _) => await RunGlobalStartAsync());
        ConfigureButton(_btnStopAll, "Stop All", 84, async (_, _) => await RunGlobalStopAsync());
        ConfigureButton(_btnRefresh, "Refresh", 76, (_, _) => SafeRefresh());
        ConfigureButton(_btnAdd, "Add Character", 108, (_, _) => AddCharacter());
        ConfigureButton(_btnImportCurrent, "Import Current", 112, (_, _) => ImportCurrentCharacter());
        ConfigureButton(_btnImportLegacy, "Import Legacy", 108, (_, _) => ImportLegacyProfiles());

        globalFlow.Controls.Add(_btnStartAll);
        globalFlow.Controls.Add(_btnStopAll);
        globalFlow.Controls.Add(_btnRefresh);
        globalFlow.Controls.Add(_btnAdd);
        globalFlow.Controls.Add(_btnImportCurrent);
        globalFlow.Controls.Add(_btnImportLegacy);
        _globalBar.Controls.Add(globalFlow);

        _instanceBar.Dock = DockStyle.Top;
        _instanceBar.Height = 42;
        _instanceBar.Padding = new Padding(10, 6, 10, 6);
        var instanceFlow = CreateToolbarFlow();
        ConfigureButton(_btnStart, "Start", 70, async (_, _) => await RunSelectedAsync(StartSelectedAsync));
        ConfigureButton(_btnStop, "Stop", 70, async (_, _) => await RunSelectedAsync(StopSelectedAsync));
        ConfigureButton(_btnPauseResume, "Pause", 78, async (_, _) => await RunSelectedAsync(TogglePauseSelectedAsync));
        ConfigureButton(_btnRestart, "Restart", 76, async (_, _) => await RunSelectedAsync(RestartSelectedAsync));
        ConfigureButton(_btnEdit, "Edit Details", 94, (_, _) => EditSelectedCharacter());
        ConfigureButton(_btnConfig, "Configure", 86, (_, _) => ConfigureSelectedCharacter());
        ConfigureButton(_btnRemove, "Remove", 78, async (_, _) => await RemoveSelectedCharacterAsync());

        instanceFlow.Controls.Add(_btnStart);
        instanceFlow.Controls.Add(_btnStop);
        instanceFlow.Controls.Add(_btnPauseResume);
        instanceFlow.Controls.Add(_btnRestart);
        instanceFlow.Controls.Add(_btnEdit);
        instanceFlow.Controls.Add(_btnConfig);
        instanceFlow.Controls.Add(_btnRemove);
        _instanceBar.Controls.Add(instanceFlow);

        _split.Dock = DockStyle.Fill;
        _split.Orientation = Orientation.Horizontal;
        _split.SplitterDistance = 360;
        _split.SplitterWidth = 5;

        _listCharacters.Dock = DockStyle.Fill;
        _listCharacters.View = View.Details;
        _listCharacters.FullRowSelect = true;
        _listCharacters.MultiSelect = false;
        _listCharacters.HideSelection = false;
        _listCharacters.BorderStyle = BorderStyle.None;
        _listCharacters.OwnerDraw = true;
        _listCharacters.DrawColumnHeader += OnDrawColumnHeader;
        _listCharacters.DrawItem += OnDrawItemIgnore;
        _listCharacters.DrawSubItem += OnDrawSubItem;
        _listCharacters.SelectedIndexChanged += (_, _) => OnSelectionChanged();
        _listCharacters.DoubleClick += (_, _) => ConfigureSelectedCharacter();

        _listCharacters.Columns.Add("Character", 120);
        _listCharacters.Columns.Add("Server", 90);
        _listCharacters.Columns.Add("Profile", 86);
        _listCharacters.Columns.Add("Mode", 82);
        _listCharacters.Columns.Add("PID", 56);
        _listCharacters.Columns.Add("Stage", 104);
        _listCharacters.Columns.Add("IPC", 86);
        _listCharacters.Columns.Add("Lvl", 42);
        _listCharacters.Columns.Add("Activity", 112);
        _listCharacters.Columns.Add("Area", 100);
        _listCharacters.Columns.Add("HP / MP", 110);
        _listCharacters.Columns.Add("Uptime", 70);
        _listCharacters.Columns.Add("Rst", 38);
        _listCharacters.Columns.Add("Last Error", 170);

        _split.Panel1.Controls.Add(_listCharacters);

        _logHeader.Dock = DockStyle.Top;
        _logHeader.Height = 32;
        _logHeader.Padding = new Padding(10, 4, 10, 4);

        _lblLogTitle.Text = "Character Logs (select a character)";
        _lblLogTitle.Dock = DockStyle.Fill;
        _lblLogTitle.TextAlign = ContentAlignment.MiddleLeft;
        _lblLogTitle.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);

        _comboLogFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboLogFilter.Items.AddRange(new object[] { "All", "Notify", "Warning", "Error", "Debug" });
        _comboLogFilter.SelectedIndex = 0;
        _comboLogFilter.Width = 96;
        _comboLogFilter.Dock = DockStyle.Right;
        _comboLogFilter.SelectedIndexChanged += (_, _) => RefreshSelectedLogs();

        ConfigureButton(_btnClearLogs, "Clear Logs", 86, (_, _) => ClearSelectedLogs());
        _btnClearLogs.Dock = DockStyle.Right;

        _logHeader.Controls.Add(_lblLogTitle);
        _logHeader.Controls.Add(_comboLogFilter);
        _logHeader.Controls.Add(_btnClearLogs);

        _txtLogs.Dock = DockStyle.Fill;
        _txtLogs.Multiline = true;
        _txtLogs.ReadOnly = true;
        _txtLogs.ScrollBars = ScrollBars.Both;
        _txtLogs.WordWrap = false;
        _txtLogs.BorderStyle = BorderStyle.None;
        _monoFont = new Font(FontFamily.GenericMonospace, 8.75f);
        _txtLogs.Font = _monoFont;

        _split.Panel2.Controls.Add(_txtLogs);
        _split.Panel2.Controls.Add(_logHeader);

        _bottomPanel.Dock = DockStyle.Bottom;
        _bottomPanel.Height = 24;
        _bottomPanel.Padding = new Padding(10, 2, 10, 2);
        _lblStatusFeedback.Dock = DockStyle.Fill;
        _lblStatusFeedback.TextAlign = ContentAlignment.MiddleLeft;
        _lblStatusFeedback.Font = UiDesignTokens.GetFont(UiFontRole.Caption);
        _lblStatusFeedback.Text = "Ready.";
        _bottomPanel.Controls.Add(_lblStatusFeedback);

        Controls.Add(_split);
        Controls.Add(_instanceBar);
        Controls.Add(_globalBar);
        Controls.Add(_headerPanel);
        Controls.Add(_bottomPanel);
    }

    private void HookEvents()
    {
        UiThemeManager.ThemeChanged += OnThemeChanged;
        if (_manager == null)
            return;

        _manager.CollectionChanged += OnManagerCollectionChanged;
        _manager.InstanceChanged += OnManagerInstanceChanged;
        _manager.LogAdded += OnManagerLogAdded;
    }

    private void UnhookEvents()
    {
        UiThemeManager.ThemeChanged -= OnThemeChanged;
        if (_manager == null)
            return;

        _manager.CollectionChanged -= OnManagerCollectionChanged;
        _manager.InstanceChanged -= OnManagerInstanceChanged;
        _manager.LogAdded -= OnManagerLogAdded;
    }

    private void OnManagerCollectionChanged() => this.SafeUi(SafeRefresh);

    private void OnManagerInstanceChanged(BotRuntimeSnapshot snapshot) => this.SafeUi(() => UpdateRow(snapshot));

    private void OnManagerLogAdded(CharacterLogEntry entry)
    {
        if (string.Equals(entry.CharacterId, _selectedId, StringComparison.OrdinalIgnoreCase))
            this.SafeUi(RefreshSelectedLogs);
    }

    private void SafeRefresh()
    {
        if (IsDisposed || Disposing || _manager == null)
            return;

        var snapshots = _manager.RefreshStatuses();
        _listCharacters.BeginUpdate();
        try
        {
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var snap in snapshots)
            {
                seenIds.Add(snap.InstanceId);
                UpdateOrAddRow(snap);
            }

            for (var i = _listCharacters.Items.Count - 1; i >= 0; i--)
            {
                var id = _listCharacters.Items[i].Tag as string;
                if (id == null || !seenIds.Contains(id))
                    _listCharacters.Items.RemoveAt(i);
            }
        }
        finally
        {
            _listCharacters.EndUpdate();
        }

        UpdateSummary();
        UpdateActionButtons();
        RefreshSelectedLogs();
    }

    private void UpdateRow(BotRuntimeSnapshot snapshot)
    {
        if (IsDisposed || Disposing || snapshot == null)
            return;

        UpdateOrAddRow(snapshot);
        UpdateSummary();
        if (string.Equals(snapshot.InstanceId, _selectedId, StringComparison.OrdinalIgnoreCase))
            UpdateActionButtons();
    }

    private void UpdateOrAddRow(BotRuntimeSnapshot snap)
    {
        ListViewItem item = null;
        foreach (ListViewItem existing in _listCharacters.Items)
        {
            if (string.Equals(existing.Tag as string, snap.InstanceId, StringComparison.OrdinalIgnoreCase))
            {
                item = existing;
                break;
            }
        }

        if (item == null)
        {
            item = new ListViewItem(snap.CharacterName) { Tag = snap.InstanceId };
            for (var i = 1; i < _listCharacters.Columns.Count; i++)
                item.SubItems.Add(string.Empty);

            _listCharacters.Items.Add(item);
            if (string.Equals(snap.InstanceId, _selectedId, StringComparison.OrdinalIgnoreCase))
                item.Selected = true;
        }

        item.SubItems[0].Text = snap.CharacterName;
        item.SubItems[1].Text = snap.ServerName;
        item.SubItems[2].Text = snap.ProfileName;
        item.SubItems[3].Text = snap.LaunchMode.ToString();
        item.SubItems[4].Text = snap.ProcessId > 0 ? snap.ProcessId.ToString() : "-";
        item.SubItems[5].Text = snap.Stage.ToString();
        item.SubItems[6].Text = string.IsNullOrEmpty(snap.IpcStatus) ? "-" : snap.IpcStatus;
        item.SubItems[7].Text = snap.Level > 0 ? snap.Level.ToString() : "-";
        item.SubItems[8].Text = string.IsNullOrEmpty(snap.ActivityState) ? "-" : snap.ActivityState;
        item.SubItems[9].Text = string.IsNullOrEmpty(snap.AreaName) ? "-" : snap.AreaName;
        item.SubItems[10].Text = FormatVitals(snap);
        item.SubItems[11].Text = snap.Uptime > TimeSpan.Zero ? snap.Uptime.ToString(@"hh\:mm\:ss") : "-";
        item.SubItems[12].Text = snap.RestartAttempts > 0 ? snap.RestartAttempts.ToString() : "-";
        item.SubItems[13].Text = snap.LastError;
    }

    private static string FormatVitals(BotRuntimeSnapshot snap)
    {
        if (snap.MaxHealth <= 0 && snap.MaxMana <= 0)
            return snap.IpcConnected || snap.IsCurrentProcess ? "-" : "No IPC";

        return $"{snap.Health}/{snap.MaxHealth} | {snap.Mana}/{snap.MaxMana}";
    }

    private void UpdateSummary()
    {
        if (_manager == null)
        {
            _lblSummary.Text = "Bot Manager kernel is not initialized.";
            return;
        }

        var summary = _manager.GetSummary();
        var memMb = summary.TotalMemoryBytes / (1024d * 1024d);
        var limitText = summary.MaxConcurrentInstances > 0 ? summary.MaxConcurrentInstances.ToString() : "∞";
        _lblSummary.Text =
            $"Total: {summary.TotalCount}  |  Hunting: {summary.HuntingCount}  |  "
            + $"Paused: {summary.PausedCount}  |  IPC: {summary.IpcConnectedCount}  |  "
            + $"Disc: {summary.DisconnectedCount}  |  Errors: {summary.ErrorCount}  |  "
            + $"Limit: {limitText}  |  Mem: {memMb:F1} MB";
    }

    private void OnSelectionChanged()
    {
        if (_listCharacters.SelectedItems.Count > 0)
            _selectedId = _listCharacters.SelectedItems[0].Tag as string;
        else
            _selectedId = null;

        UpdateActionButtons();
        RefreshSelectedLogs();
    }

    private void UpdateActionButtons()
    {
        var snap = !string.IsNullOrEmpty(_selectedId) ? _manager?.GetSnapshot(_selectedId) : null;
        var hasSelection = snap != null && !_isBusy;
        var isRunning = snap?.Status == BotInstanceStatus.Running;
        var isPaused = snap?.Status == BotInstanceStatus.Paused;
        var isActive = isRunning || isPaused || snap?.Status == BotInstanceStatus.Starting;

        _btnStartAll.Enabled = !_isBusy && _manager != null;
        _btnStopAll.Enabled = !_isBusy && _manager != null;
        _btnRefresh.Enabled = !_isBusy && _manager != null;
        _btnAdd.Enabled = !_isBusy && _manager != null;
        _btnImportCurrent.Enabled = !_isBusy && _manager != null;
        _btnImportLegacy.Enabled = !_isBusy && _manager != null;
        _btnApplyLimit.Enabled = !_isBusy && _manager != null;

        _btnStart.Enabled = hasSelection && !isActive;
        _btnStop.Enabled = hasSelection && isActive;
        _btnPauseResume.Enabled = hasSelection && snap.SupportsPause && (isRunning || isPaused);
        _btnPauseResume.Text = isPaused ? "Resume" : "Pause";
        _btnRestart.Enabled = hasSelection;
        _btnEdit.Enabled = hasSelection;
        _btnConfig.Enabled = hasSelection;
        _btnRemove.Enabled = hasSelection;
        _btnClearLogs.Enabled = hasSelection;
    }

    private void RefreshSelectedLogs()
    {
        if (string.IsNullOrEmpty(_selectedId) || _manager == null)
        {
            _lblLogTitle.Text = "Character Logs (select a character)";
            _txtLogs.Text = string.Empty;
            return;
        }

        var snap = _manager.GetSnapshot(_selectedId);
        if (snap != null)
            _lblLogTitle.Text = $"Logs — {snap.CharacterName} ({snap.ServerName}) [{snap.LogCount}]";
        else
            _lblLogTitle.Text = "Character Logs";

        var filter = _comboLogFilter.SelectedItem as string ?? "All";
        var entries = _manager.GetLogs(_selectedId);
        if (filter != "All")
            entries = entries.Where(e => MatchesLogFilter(e, filter)).ToArray();

        var lines = entries.Select(e => $"[{e.TimestampUtc.ToLocalTime():HH:mm:ss}] [{e.Level}] {e.Message}");
        _txtLogs.Text = string.Join(Environment.NewLine, lines);
        _txtLogs.SelectionStart = _txtLogs.TextLength;
        _txtLogs.ScrollToCaret();
    }

    private static bool MatchesLogFilter(CharacterLogEntry entry, string filter)
    {
        if (string.Equals(entry.Level.ToString(), filter, StringComparison.OrdinalIgnoreCase))
            return true;

        return filter == "Error" && entry.Level == LogLevel.Fatal;
    }

    private void ClearSelectedLogs()
    {
        if (string.IsNullOrEmpty(_selectedId) || _manager == null)
            return;

        _manager.ClearLogs(_selectedId);
        RefreshSelectedLogs();
    }

    private void ApplyMaxLimit()
    {
        if (_manager == null)
            return;

        var limit = (int)_numMaxInstances.Value;
        _manager.SetMaxConcurrentInstances(limit);
        if (limit > 0)
            SetFeedback($"Max concurrent instances set to {limit}.");
        else
            SetFeedback("Max concurrent instances set to unlimited.");
        UpdateSummary();
    }

    private void AddCharacter()
    {
        if (_manager == null)
            return;

        using var dialog = new CharacterEditorDialog();
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            var created = _manager.AddCharacter(dialog.ResultProfile);
            _selectedId = created.Id;
            SetFeedback($"Added character '{created.CharacterName}' ({created.ServerName}).");
            SafeRefresh();
        }
        catch (Exception ex)
        {
            ShowError("Add Character Failed", ex.Message);
        }
    }

    private void EditSelectedCharacter()
    {
        if (_manager == null || string.IsNullOrEmpty(_selectedId))
            return;

        var existing = _manager.GetProfile(_selectedId);
        if (existing == null)
            return;

        using var dialog = new CharacterEditorDialog(existing);
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            var updated = _manager.UpdateCharacterDetails(dialog.ResultProfile);
            SetFeedback($"Updated '{updated.CharacterName}'.");
            SafeRefresh();
        }
        catch (Exception ex)
        {
            ShowError("Update Character Failed", ex.Message);
        }
    }

    private void ConfigureSelectedCharacter()
    {
        if (_manager == null || string.IsNullOrEmpty(_selectedId))
            return;

        var profile = _manager.GetProfile(_selectedId);
        if (profile == null)
            return;

        try
        {
            var config = _manager.GetConfiguration(_selectedId);
            using var dialog = new CharacterConfigDialog(profile, config);
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            _manager.SaveConfiguration(profile.Id, dialog.ResultConfiguration);
            SetFeedback($"Saved isolated configuration for '{profile.CharacterName}'.");
            SafeRefresh();
        }
        catch (Exception ex)
        {
            ShowError("Save Configuration Failed", ex.Message);
        }
    }

    private void ImportCurrentCharacter()
    {
        if (_manager == null)
            return;

        if (Game.Player == null || string.IsNullOrWhiteSpace(Game.Player.Name))
        {
            MessageBox.Show(
                this,
                "No character is currently logged into this OasisBot window.",
                "Import Current",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
            return;
        }

        try
        {
            var created = _manager.RegisterCurrentCharacter(
                Game.Player.Name,
                Game.JoinedServer,
                ProfileManager.SelectedProfile,
                Kernel.Bot?.Botbase?.Name,
                PlayerConfig.Profile
            );
            _selectedId = created.Id;
            SetFeedback($"Registered current character '{created.CharacterName}'.");
            SafeRefresh();
        }
        catch (Exception ex)
        {
            ShowError("Import Current Failed", ex.Message);
        }
    }

    private void ImportLegacyProfiles()
    {
        if (_manager == null)
            return;

        try
        {
            var imported = _manager.ImportLegacyProfiles();
            if (imported > 0)
                SetFeedback($"Imported {imported} legacy character profile(s) from User/.");
            else
                SetFeedback("No new legacy character profiles found.");
            SafeRefresh();
        }
        catch (Exception ex)
        {
            ShowError("Import Legacy Failed", ex.Message);
        }
    }

    private async Task RemoveSelectedCharacterAsync()
    {
        if (_manager == null || string.IsNullOrEmpty(_selectedId))
            return;

        var profile = _manager.GetProfile(_selectedId);
        if (profile == null)
            return;

        var confirm = MessageBox.Show(
            this,
            $"Remove '{profile.CharacterName}' ({profile.ServerName}) from Bot Manager?\n"
                + "Only this character's Bot Manager JSON file will be deleted. Legacy User/ files stay untouched.",
            "Remove Character",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning
        );
        if (confirm != DialogResult.Yes)
            return;

        await RunBusyAsync(async () =>
        {
            await _manager.RemoveCharacterAsync(profile.Id);
            _selectedId = null;
            SetFeedback($"Removed '{profile.CharacterName}'.");
        });
    }

    private Task<BotOperationResult> StartSelectedAsync(string id) => _manager.StartInstanceAsync(id);

    private Task<BotOperationResult> StopSelectedAsync(string id) => _manager.StopInstanceAsync(id);

    private Task<BotOperationResult> RestartSelectedAsync(string id) => _manager.RestartInstanceAsync(id);

    private Task<BotOperationResult> TogglePauseSelectedAsync(string id)
    {
        var snap = _manager.GetSnapshot(id);
        if (snap?.Status == BotInstanceStatus.Paused)
            return _manager.ResumeInstanceAsync(id);

        return _manager.PauseInstanceAsync(id);
    }

    private async Task RunSelectedAsync(Func<string, Task<BotOperationResult>> action)
    {
        if (_manager == null || string.IsNullOrEmpty(_selectedId))
            return;

        var targetId = _selectedId;
        await RunBusyAsync(async () =>
        {
            var result = await action(targetId);
            if (!result.Success)
                ShowError("Operation Failed", result.ErrorMessage);
            else
                SetFeedback($"{result.CharacterName}: {result.Status}.");
        });
    }

    private async Task RunGlobalStartAsync()
    {
        if (_manager == null)
            return;

        await RunBusyAsync(async () =>
        {
            var results = await _manager.StartAllAsync();
            var ok = results.Count(r => r.Success);
            var fail = results.Count - ok;
            SetFeedback($"Start All finished: {ok} succeeded, {fail} failed.");
        });
    }

    private async Task RunGlobalStopAsync()
    {
        if (_manager == null)
            return;

        await RunBusyAsync(async () =>
        {
            var results = await _manager.StopAllAsync();
            var ok = results.Count(r => r.Success);
            var fail = results.Count - ok;
            SetFeedback($"Stop All finished: {ok} succeeded, {fail} failed.");
        });
    }

    private async Task RunBusyAsync(Func<Task> work)
    {
        if (_isBusy)
            return;

        _isBusy = true;
        UpdateActionButtons();
        SetFeedback("Working...");
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            ShowError("Bot Manager Error", ex.Message);
        }
        finally
        {
            _isBusy = false;
            SafeRefresh();
        }
    }

    private void OnDrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
    {
        var palette = UiThemeManager.Current;
        using var bg = new SolidBrush(palette.SurfaceElevated);
        using var border = new Pen(palette.Border, 1f);
        e.Graphics.FillRectangle(bg, e.Bounds);
        e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        e.Graphics.DrawLine(border, e.Bounds.Right - 1, e.Bounds.Top + 3, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
        var rect = Rectangle.Inflate(e.Bounds, -4, 0);
        TextRenderer.DrawText(
            e.Graphics,
            e.Header.Text,
            UiDesignTokens.GetFont(UiFontRole.BodyBold),
            rect,
            palette.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
        );
    }

    private static void OnDrawItemIgnore(object sender, DrawListViewItemEventArgs e) { }

    private void OnDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
    {
        var palette = UiThemeManager.Current;
        var isSelected = e.Item.Selected;
        var rowColor = e.ItemIndex % 2 == 0 ? palette.ContentBackground : palette.Surface;
        var bgColor = isSelected ? palette.Selected : rowColor;
        var fgColor = palette.TextPrimary;

        if (!isSelected && e.ColumnIndex == 5)
            fgColor = ResolveStageColor(e.SubItem.Text, palette);
        else if (!isSelected && e.ColumnIndex == 6)
            fgColor = ResolveIpcColor(e.SubItem.Text, palette);

        using var bg = new SolidBrush(bgColor);
        e.Graphics.FillRectangle(bg, e.Bounds);

        var rect = Rectangle.Inflate(e.Bounds, -4, 0);
        TextRenderer.DrawText(
            e.Graphics,
            e.SubItem.Text,
            e.ColumnIndex is 5 or 6 ? UiDesignTokens.GetFont(UiFontRole.BodyBold) : Font,
            rect,
            fgColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
        );
    }

    private static Color ResolveStageColor(string stageText, UiPalette palette)
    {
        if (!Enum.TryParse<BotHealthStage>(stageText, out var stage))
            return palette.TextPrimary;

        switch (stage)
        {
            case BotHealthStage.Hunting:
                return palette.Success;
            case BotHealthStage.Paused:
                return palette.Warning;
            case BotHealthStage.Starting:
            case BotHealthStage.ProcessRunning:
            case BotHealthStage.BotInitialized:
            case BotHealthStage.ClientConnected:
            case BotHealthStage.LoggedIn:
                return palette.Info;
            case BotHealthStage.Error:
            case BotHealthStage.Disconnected:
                return palette.Danger;
            default:
                return palette.TextMuted;
        }
    }

    private static Color ResolveIpcColor(string ipcText, UiPalette palette)
    {
        if (
            string.Equals(ipcText, "Connected", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ipcText, "Local", StringComparison.OrdinalIgnoreCase)
        )
            return palette.Success;

        if (string.Equals(ipcText, "Timeout", StringComparison.OrdinalIgnoreCase))
            return palette.Warning;

        if (string.Equals(ipcText, "Error", StringComparison.OrdinalIgnoreCase))
            return palette.Danger;

        return palette.TextMuted;
    }

    private void OnThemeChanged(object sender, UiPalette palette)
    {
        this.SafeUi(() => ApplyTheme(palette));
    }

    private void ApplyTheme(UiPalette palette = null)
    {
        if (IsDisposed || Disposing)
            return;

        palette ??= UiThemeManager.Current;
        ColorScheme.BackColor = palette.AppBackground;
        BackColor = palette.AppBackground;
        ForeColor = palette.TextPrimary;

        _headerPanel.BackColor = palette.NavigationBackground;
        _globalBar.BackColor = palette.AppBackground;
        _instanceBar.BackColor = palette.AppBackground;
        _logHeader.BackColor = palette.SurfaceElevated;
        _bottomPanel.BackColor = palette.StatusBarBackground;
        _lblStatusFeedback.ForeColor = palette.StatusBarForeground;
        _lblSummary.ForeColor = palette.TextPrimary;
        _lblMaxLimit.ForeColor = palette.TextSecondary;
        _lblLogTitle.ForeColor = palette.TextPrimary;
        _numMaxInstances.BackColor = palette.Surface;
        _numMaxInstances.ForeColor = palette.TextPrimary;
        _comboLogFilter.BackColor = palette.Surface;
        _comboLogFilter.ForeColor = palette.TextPrimary;
        _split.BackColor = palette.Border;
        _listCharacters.BackColor = palette.ContentBackground;
        _listCharacters.ForeColor = palette.TextPrimary;
        _txtLogs.BackColor = palette.Surface;
        _txtLogs.ForeColor = palette.TextPrimary;

        StyleSemanticButton(_btnStartAll, palette.Success, Color.White, Color.Transparent);
        StyleSemanticButton(_btnStopAll, palette.Danger, Color.White, Color.Transparent);
        StyleSemanticButton(_btnAdd, palette.PrimaryAccent, Color.White, Color.Transparent);
        StyleSemanticButton(_btnStart, palette.Success, Color.White, Color.Transparent);
        StyleSemanticButton(_btnStop, palette.Danger, Color.White, Color.Transparent);
        StyleSemanticButton(_btnPauseResume, palette.Warning, Color.Black, Color.Transparent);
        StyleSemanticButton(_btnRemove, palette.Danger, Color.White, Color.Transparent);
        StyleSemanticButton(_btnConfig, palette.PrimaryAccent, Color.White, Color.Transparent);

        StyleNeutralButton(_btnRefresh, palette);
        StyleNeutralButton(_btnImportCurrent, palette);
        StyleNeutralButton(_btnImportLegacy, palette);
        StyleNeutralButton(_btnApplyLimit, palette);
        StyleNeutralButton(_btnRestart, palette);
        StyleNeutralButton(_btnEdit, palette);
        StyleNeutralButton(_btnClearLogs, palette);

        Invalidate(true);
    }

    private static void ConfigureButton(
        System.Windows.Forms.Button button,
        string text,
        int width,
        EventHandler onClick
    )
    {
        button.Text = text;
        button.Width = width;
        button.Height = 28;
        button.Margin = new Padding(0, 0, 6, 0);
        button.FlatStyle = FlatStyle.Flat;
        button.Tag = "private";
        button.Click += onClick;
    }

    private static void StyleSemanticButton(System.Windows.Forms.Button button, Color bg, Color fg, Color border)
    {
        button.BackColor = bg;
        button.ForeColor = fg;
        button.FlatAppearance.BorderSize = border == Color.Transparent ? 0 : 1;
        button.FlatAppearance.BorderColor = border;
    }

    private static void StyleNeutralButton(System.Windows.Forms.Button button, UiPalette palette)
    {
        button.BackColor = palette.Surface;
        button.ForeColor = palette.TextPrimary;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = palette.Border;
    }

    private void SetFeedback(string message) => _lblStatusFeedback.Text = message;

    private void ShowError(string title, string message)
    {
        SetFeedback($"Error: {message}");
        MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static System.Windows.Forms.FlowLayoutPanel CreateToolbarFlow()
    {
        var flow = new System.Windows.Forms.FlowLayoutPanel();
        flow.Dock = DockStyle.Fill;
        flow.WrapContents = false;
        flow.AutoSize = false;
        return flow;
    }

    private sealed class BufferedListView : System.Windows.Forms.ListView
    {
        public BufferedListView()
        {
            DoubleBuffered = true;
        }
    }
}
