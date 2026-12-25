using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Config.PlayerConfigProfile;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.Plugins;
using RSBot.Core.UI;
using SDUI;
using SDUI.Controls;

namespace RSBot.Views.Dialog;

/// <summary>
///     Per-character configuration editor. Every original OasisBot configuration view (Skills,
///     Protection, Party, Inventory, Items, Map, Statistics and the selected botbase) is hosted
///     directly inside an isolated <see cref="PlayerConfig" /> editing scope bound to this
///     character's <see cref="CharacterConfiguration" />, so the exact original UI is reused
///     instead of a parallel implementation. Sections the original application does not provide
///     as views (alarms, chat commands, quest tracking) keep their dedicated editors here.
/// </summary>
public sealed partial class CharacterConfigDialog : UIWindow
{
    private readonly CharacterProfile _profile;
    private readonly CharacterConfiguration _config;
    private readonly System.Windows.Forms.Panel _contentPanel = new() { Tag = "shell" };
    private readonly System.Windows.Forms.TabControl _tabs = new();
    private readonly System.Windows.Forms.Button _btnSave = new();
    private readonly System.Windows.Forms.Button _btnCancel = new();
    private readonly System.Windows.Forms.Label _lblHeader = new();

    // Live-data bar (refresh action + honest offline state)
    private readonly Func<Task<IpcLiveGameDataPayload>> _liveDataProvider;
    private readonly System.Windows.Forms.Button _btnQueryLive = new();
    private readonly System.Windows.Forms.Label _lblLiveStatus = new();

    // Alarms editor (original SoundNotificationWindow options, scoped per character)
    private readonly SDUI.Controls.CheckBox _chkAlarmUnique = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmUnique = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmTiger = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmTiger = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmCerb = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmCerb = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmIvy = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmIvy = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmUruchi = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmUruchi = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmIsy = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmIsy = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmYarkan = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmYarkan = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmShaitan = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmShaitan = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmGeneral = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmGeneral = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmRegex = new();

    // Chat command editor (the original application exposes no view for these profile fields)
    private readonly System.Windows.Forms.TextBox _txtCmdYes = new();
    private readonly System.Windows.Forms.TextBox _txtCmdNo = new();
    private readonly System.Windows.Forms.TextBox _txtCmdRush = new();
    private readonly System.Windows.Forms.TextBox _txtCmdGreeting = new();
    private readonly System.Windows.Forms.TextBox _txtCmdSmile = new();
    private readonly SDUI.Controls.CheckBox _chkEnableCmdCenter = new();
    private readonly System.Windows.Forms.TextBox _txtLastWhisper = new();

    // Quest tracking editor (the original edits tracked quests from the runtime quest sidebar;
    // a raw ID editor keeps that profile field editable per character offline).
    private readonly System.Windows.Forms.TextBox _txtTrackedQuests = new();

    /// <summary>
    ///     Views created for this dialog (never the shared main-window singletons). Kept alive
    ///     for the application lifetime so their event subscriptions stay valid; they are
    ///     detached from this dialog's pages before the dialog is disposed.
    /// </summary>
    private static readonly Dictionary<string, Control> HostedViewCache = new();

    private readonly List<Control> _dialogHostedViews = new();
    private readonly List<Action> _reloadActions = new();

    private readonly PlayerConfig.PlayerConfigScope _scope;
    private readonly PlayerConfig.PlayerConfigProfile _originalSettings;
    private bool _scopeEnded;
    private bool _isDirty;
    private bool _trackingReady;
    private string _headerBaseText = string.Empty;

    public CharacterConfiguration ResultConfiguration => _config.DeepClone();

    public CharacterConfigDialog(
        CharacterProfile profile,
        CharacterConfiguration configuration,
        Func<Task<IpcLiveGameDataPayload>> liveDataProvider = null,
        Func<byte, Task<IpcPartyMatchingPayload>> partyMatchingProvider = null,
        Func<IpcMoveToPayload, Task<bool>> moveToProvider = null
    )
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(configuration);

        _profile = profile.Clone();
        _config = configuration.DeepClone();
        _config.Settings ??= new();
        _liveDataProvider = liveDataProvider;

        // Position reads in hosted views re-query through this provider on demand so they
        // reflect where the character is now, not where it was when the dialog opened.
        LiveDataHub.SnapshotRefresher = liveDataProvider;

        // Scoped party matching: hosted views request list pages through the edited
        // character's instance instead of the manager process's own session.
        LiveDataHub.PartyMatchingRequester = partyMatchingProvider;

        // Scoped click-to-move: the Map tab forwards map clicks to the edited character's
        // own instance instead of acting on the manager process's (possibly other) session.
        LiveDataHub.MoveToRequester = moveToProvider;

        _originalSettings = CharacterConfiguration.CloneSettings(_config.Settings);

        // All original views read/write PlayerConfig.Profile; the scope redirects that to this
        // character's isolated working copy for the lifetime of the dialog on this thread.
        _scope = PlayerConfig.BeginScope(_config.Settings);

        try
        {
            ControlBox = false;
            ShowTitle = true;
            Movable = true;
            MinimizeBox = true;
            MaximizeBox = true;
            DwmMargin = 0;
            Text = $"Configure - {_profile.CharacterName} ({_profile.ServerName})";
            StartPosition = FormStartPosition.CenterParent;
            var titleHeight = Padding.Top > 0 ? Padding.Top : 32;
            ClientSize = new Size(960, 660 + titleHeight);
            MinimumSize = new Size(860, 600 + titleHeight);

            BuildLayout();
            LoadFromConfig();
            HookDirtyTracking();

            UiThemeManager.ThemeChanged += OnThemeChanged;
            Disposed += (_, _) =>
            {
                UiThemeManager.ThemeChanged -= OnThemeChanged;
                EndScope();
            };
        }
        catch
        {
            EndScope();
            throw;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyTheme();

        // Populate game-dependent state from the character's live session as soon as the
        // dialog opens instead of waiting for a manual refresh click. No-op without a
        // provider; on failure the status label reports the error.
        _ = QueryLiveDataAsync();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Anything other than an explicit Save (Cancel, Escape, Alt+F4) discards edits — ask
        // first so saved and unsaved states are never confused. Dirty detection combines the
        // hand-held field hooks with a shape compare of the isolated working copy, which also
        // catches edits made by the hosted original views.
        if (!e.Cancel && DialogResult != DialogResult.OK && e.CloseReason == CloseReason.UserClosing && IsEditDirty())
        {
            var answer = MessageBox.Show(
                this,
                "Discard unsaved configuration changes?",
                "Unsaved Changes",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2
            );
            if (answer != DialogResult.Yes)
            {
                e.Cancel = true;
                DialogResult = DialogResult.None;
            }
        }

        if (!e.Cancel)
        {
            // The hosted views outlive this dialog (static cache): detach them before WinForms
            // disposes the tab pages, and always release the editing scope.
            DetachHostedViews();
            EndScope();

            // The live-data snapshot belongs to this dialog session only.
            LiveDataHub.Current = null;
            LiveDataHub.SnapshotRefresher = null;
            LiveDataHub.PartyMatchingRequester = null;
            LiveDataHub.MoveToRequester = null;
        }

        base.OnFormClosing(e);
    }

    /// <summary>
    ///     Marks the dialog as having edits in the hand-held fields. Edits made through the
    ///     hosted original views are detected by <see cref="IsEditDirty" /> instead.
    /// </summary>
    private void MarkDirty()
    {
        if (!_trackingReady || _isDirty)
            return;

        _isDirty = true;
        _lblHeader.Text = _headerBaseText + "  |  Unsaved changes";
    }

    private void HookDirtyTracking()
    {
        foreach (var control in HandHeldControls())
            HookControl(control);

        _trackingReady = true;
    }

    private IEnumerable<Control> HandHeldControls()
    {
        yield return _txtCmdYes;
        yield return _txtCmdNo;
        yield return _txtCmdRush;
        yield return _txtCmdGreeting;
        yield return _txtCmdSmile;
        yield return _chkEnableCmdCenter;
        yield return _txtLastWhisper;
        yield return _txtTrackedQuests;
        yield return _chkAlarmUnique;
        yield return _txtAlarmUnique;
        yield return _chkAlarmTiger;
        yield return _txtAlarmTiger;
        yield return _chkAlarmCerb;
        yield return _txtAlarmCerb;
        yield return _chkAlarmIvy;
        yield return _txtAlarmIvy;
        yield return _chkAlarmUruchi;
        yield return _txtAlarmUruchi;
        yield return _chkAlarmIsy;
        yield return _txtAlarmIsy;
        yield return _chkAlarmYarkan;
        yield return _txtAlarmYarkan;
        yield return _chkAlarmShaitan;
        yield return _txtAlarmShaitan;
        yield return _chkAlarmGeneral;
        yield return _txtAlarmGeneral;
        yield return _txtAlarmRegex;
    }

    private void HookControl(Control control)
    {
        switch (control)
        {
            case System.Windows.Forms.TextBox textBox:
                textBox.TextChanged += (_, _) => MarkDirty();
                break;
            case SDUI.Controls.CheckBox checkBox:
                checkBox.CheckedChanged += (_, _) => MarkDirty();
                break;
        }
    }

    private bool IsEditDirty() =>
        _isDirty || !CharacterConfiguration.SettingsEqual(_originalSettings, _config.Settings);

    private void EndScope()
    {
        if (_scopeEnded)
            return;

        _scopeEnded = true;
        _scope?.End();
    }

    private void DetachHostedViews()
    {
        foreach (var view in _dialogHostedViews)
            view.Parent?.Controls.Remove(view);

        _dialogHostedViews.Clear();
    }

    private void BuildLayout()
    {
        const int bodyWidth = 960;
        const int bodyHeight = 660;

        _contentPanel.Dock = DockStyle.Fill;
        Controls.Add(_contentPanel);

        _headerBaseText =
            $"Isolated Profile: {_profile.CharacterName}  |  Server: {_profile.ServerName}  |  "
            + $"OasisBot Profile: {_profile.ProfileName}  |  ID: {_profile.Id}";
        _lblHeader.Text = _headerBaseText;
        _lblHeader.Font = UiDesignTokens.GetFont(UiFontRole.Secondary);
        _lblHeader.Bounds = new Rectangle(16, 10, bodyWidth - 32, 20);
        _lblHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _contentPanel.Controls.Add(_lblHeader);

        BuildLiveDataBar();

        _tabs.Bounds = new Rectangle(16, 68, bodyWidth - 32, bodyHeight - 126);
        _tabs.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        _tabs.SizeMode = TabSizeMode.Fixed;
        _tabs.ItemSize = new Size(88, 28);
        _tabs.DrawItem += OnDrawTabItem;

        _tabs.TabPages.Add(BuildBotbaseTab());
        _tabs.TabPages.Add(HostPluginView("RSBot.Skills", "Skills"));
        _tabs.TabPages.Add(HostPluginView("RSBot.Protection", "Protection"));
        _tabs.TabPages.Add(HostPluginView("RSBot.Party", "Party"));
        _tabs.TabPages.Add(
            CreateGroupedTab("Inventory", HostPluginView("RSBot.Inventory", "Inventory"), BuildQuestsTab())
        );
        _tabs.TabPages.Add(HostPluginView("RSBot.Items", "Items"));
        _tabs.TabPages.Add(HostPluginView("RSBot.Map", "Map"));
        _tabs.TabPages.Add(
            CreateGroupedTab("Statistics", HostPluginView("RSBot.Statistics", "Statistics"), BuildAlarmsTab())
        );
        _tabs.TabPages.Add(BuildChatTab());
        _contentPanel.Controls.Add(_tabs);

        _btnSave.Text = "Save Character Config";
        _btnSave.Bounds = new Rectangle(bodyWidth - 270, bodyHeight - 46, 158, 32);
        _btnSave.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _btnSave.FlatStyle = FlatStyle.Flat;
        _btnSave.FlatAppearance.BorderSize = 0;
        _btnSave.Tag = "private";
        _btnSave.Click += OnSaveClick;

        _btnCancel.Text = "Cancel";
        _btnCancel.Bounds = new Rectangle(bodyWidth - 104, bodyHeight - 46, 88, 32);
        _btnCancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _btnCancel.FlatStyle = FlatStyle.Flat;
        _btnCancel.FlatAppearance.BorderSize = 1;
        _btnCancel.DialogResult = DialogResult.Cancel;
        _btnCancel.Tag = "private";

        _contentPanel.Controls.Add(_btnSave);
        _contentPanel.Controls.Add(_btnCancel);
        CancelButton = _btnCancel;
    }

    /// <summary>
    ///     Hosts the view of the character's configured botbase. Training, Lure and Trade keep
    ///     per-character settings and are shown with their original botbase view; other botbases
    ///     (e.g. Alchemy) have no character-scoped configuration section and show an info page.
    /// </summary>
    private TabPage BuildBotbaseTab()
    {
        var botbaseName = (_profile.BotbaseName ?? string.Empty).Trim();
        var botbaseView = Kernel.BotbaseManager?.BotsViews?.Values.FirstOrDefault(view =>
            view != null
            && (IsBotbase(botbaseName, view.Name, view.DisplayName) || IsBotbase(botbaseName, view.Name, view.TabText))
        );

        var title = botbaseView?.TabText;
        if (string.IsNullOrWhiteSpace(title))
            title = string.IsNullOrWhiteSpace(botbaseName) ? "Botbase" : botbaseName;

        if (botbaseView != null && SupportsCharacterConfiguration(botbaseName))
            return HostView(title, GetOrCreateView($"botbase:{botbaseView.Name}", botbaseView.CreateView));

        return BuildInfoTab(
            title,
            botbaseView == null
                ? $"No configuration view is available for botbase '{botbaseName}'."
                : $"Botbase '{botbaseName}' has no character-scoped configuration section."
        );
    }

    private static bool IsBotbase(string value, string fullName, string shortName) =>
        value.Equals(fullName, StringComparison.OrdinalIgnoreCase)
        || value.Equals(shortName, StringComparison.OrdinalIgnoreCase);

    private static bool SupportsCharacterConfiguration(string botbaseName) =>
        IsBotbase(botbaseName, "RSBot.Training", "Training")
        || IsBotbase(botbaseName, "RSBot.Lure", "Lure")
        || IsBotbase(botbaseName, "RSBot.Trade", "Trade");

    /// <summary>
    ///     Hosts a plugin view (fresh instance — never the shared main-window singleton) on its
    ///     own tab page and schedules the first-visit configuration reload.
    /// </summary>
    private TabPage HostPluginView(string internalName, string title)
    {
        var pluginView = Kernel.PluginManager?.ExtensionsViews?.Values.FirstOrDefault(view =>
            view != null && string.Equals(view.InternalName, internalName, StringComparison.OrdinalIgnoreCase)
        );

        if (pluginView == null)
            return BuildInfoTab(title, $"Plugin view '{internalName}' is not loaded.");

        var view = GetOrCreateView(internalName, pluginView.CreateView);
        return HostView(title, view);
    }

    private static Control GetOrCreateView(string key, Func<Control> factory)
    {
        if (!HostedViewCache.TryGetValue(key, out var view))
        {
            view = factory();
            HostedViewCache[key] = view;
        }

        return view;
    }

    private TabPage HostView(string title, Control view)
    {
        var page = new TabPage(title) { Padding = new Padding(0) };
        view.Dock = DockStyle.Fill;
        view.Enabled = true;

        // A control can only have one parent; defensively detach from any previous host.
        view.Parent?.Controls.Remove(view);
        page.Controls.Add(view);
        _dialogHostedViews.Add(view);

        var reload = new Action(() =>
        {
            if (view is IConfigurationReloadable reloadable && !view.IsDisposed)
                reloadable.ReloadFromConfiguration();
        });
        _reloadActions.Add(reload);

        // The original views load their configuration from lifecycle events that fire only once
        // per control instance; reload on the first visit of each tab of this dialog so a
        // reused cached view always shows the character currently being edited (and never
        // wipes edits made on other tabs).
        var firstVisit = true;
        page.Enter += (_, _) =>
        {
            if (!firstVisit)
                return;

            firstVisit = false;
            RequestReload(view, reload);
        };

        return page;
    }

    private void RequestReload(Control view, Action reload)
    {
        void Run()
        {
            try
            {
                reload();
            }
            catch (Exception ex)
            {
                Log.Warn($"[Configure] Failed to reload view configuration: {ex.Message}");
            }
        }

        if (view.IsHandleCreated)
        {
            Run();
            return;
        }

        // Some views marshal through Invoke/HandleCreated; wait for the handle instead of
        // silently skipping the reload.
        EventHandler handler = null;
        handler = (_, _) =>
        {
            view.HandleCreated -= handler;
            Run();
        };
        view.HandleCreated += handler;
    }

    private void ReloadHostedViews()
    {
        foreach (var reload in _reloadActions)
        {
            try
            {
                reload();
            }
            catch (Exception ex)
            {
                Log.Warn($"[Configure] Failed to reload view configuration: {ex.Message}");
            }
        }
    }

    private TabPage CreateGroupedTab(string title, params TabPage[] sections)
    {
        var page = CreateTabPage(title);
        var nestedTabs = new System.Windows.Forms.TabControl
        {
            Dock = DockStyle.Fill,
            DrawMode = TabDrawMode.OwnerDrawFixed,
            ItemSize = new Size(112, 28),
            Padding = new Point(8, 4),
            SizeMode = TabSizeMode.Fixed,
        };
        nestedTabs.DrawItem += OnDrawTabItem;
        foreach (var section in sections)
            nestedTabs.TabPages.Add(section);

        page.Controls.Add(nestedTabs);
        return page;
    }

    private static TabPage BuildInfoTab(string title, string message)
    {
        var page = CreateTabPage(title);
        page.Controls.Add(
            new System.Windows.Forms.Label
            {
                Text = message,
                Bounds = new Rectangle(16, 16, 640, 80),
                TextAlign = ContentAlignment.TopLeft,
            }
        );
        return page;
    }

    private TabPage BuildChatTab()
    {
        var page = CreateTabPage("Chat");
        var panel = CreateColumnPanel(page, 14, 14, 470, 250);
        AddSectionLabel(panel, "Chat Commands", 0);
        AddField(panel, "Yes", _txtCmdYes, 28);
        AddField(panel, "No", _txtCmdNo, 58);
        AddField(panel, "Rush", _txtCmdRush, 88);
        AddField(panel, "Greeting", _txtCmdGreeting, 118);
        AddField(panel, "Smile", _txtCmdSmile, 148);
        AddCheck(panel, _chkEnableCmdCenter, "Enable command center", 184);
        AddField(panel, "Last Whisper", _txtLastWhisper, 214);
        return page;
    }

    private TabPage BuildAlarmsTab()
    {
        var page = CreateTabPage("Alarms");
        var panel = CreateColumnPanel(page, 14, 14, 700, 440);
        AddSectionLabel(panel, "Alarms (checkbox + audio path)", 0);
        AddAlarmRow(panel, _chkAlarmUnique, "Unique in range", _txtAlarmUnique, 26);
        AddAlarmRow(panel, _chkAlarmTiger, "Tiger Girl", _txtAlarmTiger, 58);
        AddAlarmRow(panel, _chkAlarmCerb, "Cerberus", _txtAlarmCerb, 90);
        AddAlarmRow(panel, _chkAlarmIvy, "Captain Ivy", _txtAlarmIvy, 122);
        AddAlarmRow(panel, _chkAlarmUruchi, "Uruchi", _txtAlarmUruchi, 154);
        AddAlarmRow(panel, _chkAlarmIsy, "Isyutaru", _txtAlarmIsy, 186);
        AddAlarmRow(panel, _chkAlarmYarkan, "Lord Yarkan", _txtAlarmYarkan, 218);
        AddAlarmRow(panel, _chkAlarmShaitan, "Demon Shaitan", _txtAlarmShaitan, 250);
        AddAlarmRow(panel, _chkAlarmGeneral, "General regex", _txtAlarmGeneral, 282);
        AddField(panel, "General Regex", _txtAlarmRegex, 316, 400);
        return page;
    }

    private TabPage BuildQuestsTab()
    {
        var page = CreateTabPage("Quests");
        var panel = CreateColumnPanel(page, 14, 14, 470, 300);
        AddSectionLabel(panel, "Quest Tracking", 0);
        AddMultilineField(panel, "Tracked Quest IDs", _txtTrackedQuests, 26, 140);
        return page;
    }

    private void BuildLiveDataBar()
    {
        _btnQueryLive.Text = "Query Live Data";
        _btnQueryLive.Bounds = new Rectangle(16, 36, 128, 25);
        _btnQueryLive.FlatStyle = FlatStyle.Flat;
        _btnQueryLive.FlatAppearance.BorderSize = 0;
        _btnQueryLive.Tag = "private";
        _btnQueryLive.Enabled = _liveDataProvider != null;
        _btnQueryLive.Click += async (_, _) => await QueryLiveDataAsync();

        if (_liveDataProvider != null)
            _lblLiveStatus.Text = "Offline — click 'Query Live Data' when logged in. Manual editing stays available.";
        else
            _lblLiveStatus.Text = "Offline preview — connect a live session for skills, party, items, and coords.";
        _lblLiveStatus.Font = UiDesignTokens.GetFont(UiFontRole.Caption);
        _lblLiveStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblLiveStatus.Bounds = new Rectangle(152, 36, 960 - 168, 25);
        _lblLiveStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        _contentPanel.Controls.Add(_btnQueryLive);
        _contentPanel.Controls.Add(_lblLiveStatus);
    }

    private async Task QueryLiveDataAsync()
    {
        if (_liveDataProvider == null)
            return;

        _btnQueryLive.Enabled = false;
        _lblLiveStatus.Text = "Querying live game session...";
        try
        {
            var data = await _liveDataProvider();
            if (IsDisposed || Disposing)
                return;

            // Publish the snapshot for the hosted views (skill names, current position, ...)
            // before any reload so they resolve game-dependent state from this character's own
            // session instead of the manager process's state.
            LiveDataHub.Current = data is { HasLiveSession: true } ? data : null;

            if (data != null && data.HasLiveSession)
            {
                // Show the real capture summary (counts + partial-capture warnings) so a
                // screenshot of this label diagnoses an empty Map tab directly.
                _lblLiveStatus.Text = "Live session connected — " + data.DataSourceMessage;

                if (data.Warnings.Count > 0)
                    _lblLiveStatus.Text += " " + string.Join(" ", data.Warnings);
            }
            else
                _lblLiveStatus.Text = "No live session for this character — showing configuration only.";

            // Never wipe unsaved edits with a refresh.
            if (IsEditDirty())
                _lblLiveStatus.Text += " Refresh skipped: save or discard unsaved changes first.";
            else
                ReloadHostedViews();
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing)
                return;

            _lblLiveStatus.Text = $"Live query failed: {ex.Message}";
        }
        finally
        {
            if (!IsDisposed && !Disposing)
                _btnQueryLive.Enabled = true;
        }
    }

    private void LoadFromConfig()
    {
        var s = _config.Settings;

        var cmds = s.Commands ??= new CommandsConfig();
        _txtCmdYes.Text = cmds.EmoticonYes;
        _txtCmdNo.Text = cmds.EmoticonNo;
        _txtCmdRush.Text = cmds.EmoticonRush;
        _txtCmdGreeting.Text = cmds.EmoticonGreeting;
        _txtCmdSmile.Text = cmds.EmoticonSmile;

        var quests = s.Quests ??= new QuestConfig();
        _txtTrackedQuests.Text = string.Join(", ", quests.TrackedQuests ?? new List<uint>());

        _chkEnableCmdCenter.Checked = s.EnableCommandCenter;
        _txtLastWhisper.Text = s.LastWhisper;

        var alarms = s.Alarms ??= new AlarmConfig();
        _chkAlarmUnique.Checked = alarms.PlayAlarmUniqueInRange;
        _txtAlarmUnique.Text = alarms.AlarmPathUniqueInRange;
        _chkAlarmTiger.Checked = alarms.PlayTigerGirl;
        _txtAlarmTiger.Text = alarms.AlarmPathTigerGirl;
        _chkAlarmCerb.Checked = alarms.PlayCerberus;
        _txtAlarmCerb.Text = alarms.AlarmPathCerberus;
        _chkAlarmIvy.Checked = alarms.PlayCaptainIvy;
        _txtAlarmIvy.Text = alarms.AlarmPathCaptainIvy;
        _chkAlarmUruchi.Checked = alarms.PlayUruchi;
        _txtAlarmUruchi.Text = alarms.AlarmPathUruchi;
        _chkAlarmIsy.Checked = alarms.PlayIsyutaru;
        _txtAlarmIsy.Text = alarms.AlarmPathIsyutaru;
        _chkAlarmYarkan.Checked = alarms.PlayLordYarkan;
        _txtAlarmYarkan.Text = alarms.AlarmPathLordYarkan;
        _chkAlarmShaitan.Checked = alarms.PlayDemonShaitan;
        _txtAlarmShaitan.Text = alarms.AlarmPathDemonShaitan;
        _chkAlarmGeneral.Checked = alarms.PlayGeneral;
        _txtAlarmGeneral.Text = alarms.AlarmPathGeneral;
        _txtAlarmRegex.Text = alarms.RegexGeneral;
    }

    private void FlushHandHeldFields(PlayerConfig.PlayerConfigProfile s)
    {
        var cmds = s.Commands ??= new CommandsConfig();
        cmds.EmoticonYes = _txtCmdYes.Text.Trim();
        cmds.EmoticonNo = _txtCmdNo.Text.Trim();
        cmds.EmoticonRush = _txtCmdRush.Text.Trim();
        cmds.EmoticonGreeting = _txtCmdGreeting.Text.Trim();
        cmds.EmoticonSmile = _txtCmdSmile.Text.Trim();

        s.EnableCommandCenter = _chkEnableCmdCenter.Checked;
        s.LastWhisper = _txtLastWhisper.Text.Trim();

        var alarms = s.Alarms ??= new AlarmConfig();
        alarms.PlayAlarmUniqueInRange = _chkAlarmUnique.Checked;
        alarms.AlarmPathUniqueInRange = _txtAlarmUnique.Text.Trim();
        alarms.PlayTigerGirl = _chkAlarmTiger.Checked;
        alarms.AlarmPathTigerGirl = _txtAlarmTiger.Text.Trim();
        alarms.PlayCerberus = _chkAlarmCerb.Checked;
        alarms.AlarmPathCerberus = _txtAlarmCerb.Text.Trim();
        alarms.PlayCaptainIvy = _chkAlarmIvy.Checked;
        alarms.AlarmPathCaptainIvy = _txtAlarmIvy.Text.Trim();
        alarms.PlayUruchi = _chkAlarmUruchi.Checked;
        alarms.AlarmPathUruchi = _txtAlarmUruchi.Text.Trim();
        alarms.PlayIsyutaru = _chkAlarmIsy.Checked;
        alarms.AlarmPathIsyutaru = _txtAlarmIsy.Text.Trim();
        alarms.PlayLordYarkan = _chkAlarmYarkan.Checked;
        alarms.AlarmPathLordYarkan = _txtAlarmYarkan.Text.Trim();
        alarms.PlayDemonShaitan = _chkAlarmShaitan.Checked;
        alarms.AlarmPathDemonShaitan = _txtAlarmShaitan.Text.Trim();
        alarms.PlayGeneral = _chkAlarmGeneral.Checked;
        alarms.AlarmPathGeneral = _txtAlarmGeneral.Text.Trim();
        alarms.RegexGeneral = _txtAlarmRegex.Text.Trim();
    }

    private void OnSaveClick(object sender, EventArgs e)
    {
        if (!TryParseSkillIds(_txtTrackedQuests.Text, out var questIds, out var badQuest))
        {
            MessageBox.Show(
                this,
                $"Invalid quest ID '{badQuest}'. Enter comma-separated unsigned integers.",
                "Invalid Quest IDs",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }

        var s = _config.Settings;
        var quests = s.Quests ??= new QuestConfig();
        quests.TrackedQuests = questIds;

        FlushHandHeldFields(s);

        // Do not end the editing scope here: closing detaches the hosted views first
        // (OnFormClosing), and any control events raised while they unwind must still
        // write into the isolated copy, never into another character's live profile.
        DialogResult = DialogResult.OK;
        Close();
    }

    private void OnDrawTabItem(object sender, DrawItemEventArgs e)
    {
        if (sender is not System.Windows.Forms.TabControl tabs || e.Index < 0 || e.Index >= tabs.TabPages.Count)
            return;

        var palette = UiThemeManager.Current;
        var selected = e.Index == tabs.SelectedIndex;
        var bg = selected ? palette.PrimaryAccent : palette.Surface;
        var fg = selected ? Color.White : palette.TextPrimary;

        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, e.Bounds);
        TextRenderer.DrawText(
            e.Graphics,
            tabs.TabPages[e.Index].Text,
            Font,
            e.Bounds,
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
        );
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
        _lblHeader.BackColor = palette.AppBackground;
        _lblHeader.ForeColor = palette.TextSecondary;

        ApplyRecursive(this, palette);

        _btnSave.BackColor = palette.PrimaryAccent;
        _btnSave.ForeColor = Color.White;
        _btnCancel.BackColor = palette.Surface;
        _btnCancel.ForeColor = palette.TextPrimary;
        _btnCancel.FlatAppearance.BorderColor = palette.Border;

        _tabs.Invalidate();
        Invalidate(true);
    }

    private static void ApplyRecursive(Control parent, UiPalette palette)
    {
        foreach (Control c in parent.Controls)
        {
            if (Equals(c.Tag, "private"))
                continue;

            if (Equals(c.Tag, "shell"))
            {
                c.BackColor = palette.AppBackground;
                c.ForeColor = palette.TextPrimary;
            }
            else if (c is SDUI.Controls.ComboBox or NumUpDown or SDUI.Controls.CheckBox)
            {
                continue;
            }
            else if (c is System.Windows.Forms.TabControl tabControl)
            {
                tabControl.BackColor = palette.ContentBackground;
                tabControl.ForeColor = palette.TextPrimary;
            }
            else if (c is TabPage tp)
            {
                tp.BackColor = palette.ContentBackground;
                tp.ForeColor = palette.TextPrimary;
            }
            else if (c is System.Windows.Forms.Panel panel)
            {
                panel.BackColor = palette.ContentBackground;
                panel.ForeColor = palette.TextPrimary;
            }
            else if (c is System.Windows.Forms.TextBox tb)
            {
                tb.BackColor = palette.Surface;
                tb.ForeColor = palette.TextPrimary;
                tb.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (c is System.Windows.Forms.Label lbl)
            {
                lbl.BackColor = Color.Transparent;
                lbl.ForeColor = Equals(lbl.Tag, "heading") ? palette.PrimaryAccent : palette.TextPrimary;
            }

            if (c.HasChildren)
                ApplyRecursive(c, palette);
        }
    }

    private static TabPage CreateTabPage(string title) => new(title) { AutoScroll = true, Padding = new Padding(8) };

    private static System.Windows.Forms.Panel CreateColumnPanel(TabPage page, int x, int y, int width, int height)
    {
        var panel = new System.Windows.Forms.Panel { Bounds = new Rectangle(x, y, width, height) };
        page.Controls.Add(panel);
        return panel;
    }

    private static void AddSectionLabel(Control parent, string text, int y)
    {
        var label = new System.Windows.Forms.Label
        {
            Text = text,
            Tag = "heading",
            Font = UiDesignTokens.GetFont(UiFontRole.BodyBold),
            Bounds = new Rectangle(0, y, parent.Width - 4, 20),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        parent.Controls.Add(label);
    }

    private static void AddField(Control parent, string label, Control input, int y, int inputWidth = 174)
    {
        parent.Controls.Add(
            new System.Windows.Forms.Label
            {
                Text = label,
                Bounds = new Rectangle(0, y + 2, 150, 20),
                TextAlign = ContentAlignment.MiddleLeft,
            }
        );
        input.Bounds = new Rectangle(156, y, inputWidth, 25);
        parent.Controls.Add(input);
    }

    private static void AddCheck(Control parent, SDUI.Controls.CheckBox chk, string text, int y, int w = 320)
    {
        chk.Text = text;
        chk.AutoSize = false;
        chk.Ripple = false;
        chk.Bounds = new Rectangle(0, y, w, 22);
        parent.Controls.Add(chk);
    }

    private static void AddAlarmRow(
        Control parent,
        SDUI.Controls.CheckBox chk,
        string label,
        System.Windows.Forms.TextBox pathBox,
        int y
    )
    {
        chk.Text = label;
        chk.AutoSize = false;
        chk.Ripple = false;
        chk.Bounds = new Rectangle(0, y + 1, 148, 22);
        parent.Controls.Add(chk);
        pathBox.Bounds = new Rectangle(156, y, parent.Width - 166, 24);
        parent.Controls.Add(pathBox);
    }

    private static void AddMultilineField(Control p, string lbl, System.Windows.Forms.TextBox tb, int y, int h)
    {
        p.Controls.Add(
            new System.Windows.Forms.Label
            {
                Text = lbl,
                Bounds = new Rectangle(0, y + 2, 120, 20),
                TextAlign = ContentAlignment.MiddleLeft,
            }
        );
        tb.Multiline = true;
        tb.ScrollBars = ScrollBars.Vertical;
        tb.Bounds = new Rectangle(124, y, p.Width - 132, h);
        p.Controls.Add(tb);
    }

    private static bool TryParseSkillIds(string text, out List<uint> ids, out string badToken)
    {
        ids = new List<uint>();
        badToken = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var tokens = text.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            if (!uint.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                badToken = token;
                return false;
            }

            if (!ids.Contains(id))
                ids.Add(id);
        }

        return true;
    }
}
