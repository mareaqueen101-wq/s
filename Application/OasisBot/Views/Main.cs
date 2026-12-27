using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using RSBot.Core;
using RSBot.Core.Client;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.Plugins;
using RSBot.Core.UI;
using RSBot.Views.Dialog;
using SDUI;
using SDUI.Controls;
using SDUI.Helpers;

namespace RSBot.Views;

public partial class Main : UIWindow
{
    public static readonly Color LightThemeColor = UiDesignTokens.DefaultLightBase;
    public static readonly Color DarkThemeColor = UiDesignTokens.DefaultDarkBase;

    #region Members

    /// <summary>
    ///     Bot player name [_cached]
    /// </summary>
    private string _playerName;
    private readonly Dictionary<string, UIWindow> _pluginWindows = new(8);
    private bool _isWindowLoaded;
    private bool _isSwitchingBotbase;
    private bool _isShuttingDown;
    private SDUI.Controls.Button btnStartSetArea;
    private readonly OasisMenuRenderer _menuRenderer = new();
    private SummaryOverlayForm _summaryOverlay;
    private ToolStripMenuItem _menuSummaryOverlay;
    private BotManagerForm _botManagerForm;
    private ToolStripMenuItem _menuBotManager;

    internal bool StartHidden;

    #endregion Members

    #region Constructor

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        using var scope = UiDiagnostics.MeasureScope("Main.Ctor");
        InitializeComponent();
        menuStrip.Renderer = _menuRenderer;
        FullDrawHatch = false;
        var minWidth = this.ScaleLogical(UiDesignTokens.MinMainWindowWidth);
        var minHeight = this.ScaleLogical(UiDesignTokens.MinMainWindowHeight);
        MinimumSize = new Size(minWidth, minHeight);
        stripStatus.Height = this.ScaleLogical(UiDesignTokens.StatusBarHeight);
        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        RegisterEvents();

        Text = Program.AssemblyTitle;
        Icon = Properties.Resources.app_icon;
        notifyIcon.Text = Program.AssemblyTitle;
        notifyIcon.BalloonTipTitle = Program.AssemblyTitle;
        notifyIcon.Icon = Properties.Resources.tray;

        Shown += Main_Shown;
        InitializeCustomButtons();
        InitializeSummaryOverlay();
        InitializeBotManagerMenu();
        ApplyShellTypography();
    }

    #endregion Constructor

    #region Events

    public static event UserPreferenceChangingEventHandler UserPreferenceChanging;

    #endregion

    #region Methods

    private void ApplyShellTypography()
    {
        btnSave.Font = UiDesignTokens.GetFont(UiFontRole.Button);
        btnStartStop.Font = UiDesignTokens.GetFont(UiFontRole.Button);
        if (btnStartSetArea != null)
            btnStartSetArea.Font = UiDesignTokens.GetFont(UiFontRole.Button);

        buttonConfig.Font = UiDesignTokens.GetFont(UiFontRole.Body);
        lblIngameStatus.Font = UiDesignTokens.GetFont(UiFontRole.Secondary);
        menuCurrentProfile.Font = UiDesignTokens.GetFont(UiFontRole.Secondary);
    }

    private void UpdateRunButtonAppearance(bool isRunning)
    {
        var palette = UiThemeManager.Current;
        var accent = isRunning ? palette.Danger : palette.PrimaryAccent;
        btnStartStop.BackColor = accent;
        btnStartStop.Color = accent;
        btnStartStop.ForeColor = Color.White;

        if (btnStartSetArea != null)
        {
            btnStartSetArea.Enabled = !isRunning;
            btnStartSetArea.BackColor = palette.SecondaryAccent;
            btnStartSetArea.Color = palette.SecondaryAccent;
            btnStartSetArea.ForeColor = Color.White;
        }
    }

    // TODO
    private void donateButton_Click(object sender, EventArgs e)
    {
        Process.Start(
            new ProcessStartInfo
            {
                FileName = "https://github.com/Silkroad-Developer-Community/OasisBot",
                UseShellExecute = true,
            }
        );
    }

    /// <summary>
    ///     Called when user preference changing
    /// </summary>
    /// <param name="sender">The sender</param>
    /// <param name="e">The event args</param>
    private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (BackColor.IsDark() == WindowsHelper.IsDark())
            return;

        var detectDarkLight = GeneralConfig.Profile.AutoTheme;
        if (!detectDarkLight)
            return;

        this.SafeUi(() => SetThemeColor(WindowsHelper.IsDark() ? DarkThemeColor : LightThemeColor));
    }

    /// <summary>
    ///     Set theme color
    /// </summary>
    /// <param name="color">The color</param>
    private void SetThemeColor(Color color)
    {
        var safeColor = UiThemeManager.ResolveSafeThemeColor(color.ToArgb(), WindowsHelper.IsDark());
        GlobalConfig.Profile.ThemeColor = safeColor.ToArgb();
        ColorScheme.BackColor = safeColor;
        RefreshTheme();
    }

    /// <summary>
    ///     Refreshes the theme.
    /// </summary>
    public void RefreshTheme(bool save = true)
    {
        using var scope = UiDiagnostics.MeasureScope("Main.RefreshTheme");

        var safeColor = UiThemeManager.ResolveSafeThemeColor(ColorScheme.BackColor.ToArgb(), WindowsHelper.IsDark());
        var palette = UiThemeManager.ApplyTheme(safeColor);

        ColorScheme.BackColor = palette.AppBackground;

        SuspendLayout();
        try
        {
            BackColor = palette.AppBackground;
            ForeColor = palette.TextPrimary;

            stripStatus.BackColor = palette.StatusBarBackground;
            stripStatus.ForeColor = palette.StatusBarForeground;
            lblIngameStatus.ForeColor = palette.StatusBarForeground;
            menuCurrentProfile.ForeColor = palette.StatusBarForeground;

            btnSave.BackColor = palette.Success;
            btnSave.Color = palette.Success;
            btnSave.ForeColor = Color.White;
            UpdateRunButtonAppearance(Kernel.Bot?.Running == true);

            UiThemeManager.ApplyToControlTree(bottomPanel, palette);
            UiThemeManager.ApplyToControlTree(pSidebar, palette);
            UiThemeManager.ApplyToControlTree(topCharacter, palette);
            UiThemeManager.ApplyToControlTree(menuStrip, palette);
            menuStrip.Invalidate(true);
            bottomPanel.BackColor = palette.NavigationBackground;
            bottomPanel.BorderColor = palette.Divider;
            pSidebar.BackColor = palette.NavigationBackground;
            pSidebar.BorderColor = palette.Divider;
            topCharacter.BackColor = palette.Surface;

            foreach (var window in _pluginWindows.Values)
            {
                if (window == null || window.IsDisposed)
                    continue;

                window.BackColor = palette.AppBackground;
                UiThemeManager.ApplyToControlTree(window, palette);
            }
        }
        finally
        {
            ResumeLayout(performLayout: false);
        }

        if (save)
            GlobalConfig.Save();
    }

    /// <summary>
    ///     Registers the events.
    /// </summary>
    private void RegisterEvents()
    {
        EventManager.SubscribeEvent("OnChangeStatusText", new Action<string>(OnChangeStatusText));
        EventManager.SubscribeEvent("OnShowBotWindow", OnShowBotWindow);
        EventManager.SubscribeEvent("OnBridgeShowWindow", OnBridgeShowWindow);
        EventManager.SubscribeEvent("OnBridgeHideWindow", OnBridgeHideWindow);
        EventManager.SubscribeEvent("OnBridgeShutdownRequested", OnBridgeShutdownRequested);
        EventManager.SubscribeEvent("OnBridgeProfileChanged", new Action<string>(OnBridgeProfileChanged));
        EventManager.SubscribeEvent(
            "OnBridgeSelectBotbase",
            new Action<string, Action<bool, string>>(OnBridgeSelectBotbase)
        );
        EventManager.SubscribeEvent(
            "OnBridgeGeneralSettingsChanged",
            new Action<string, string>(OnBridgeGeneralSettingsChanged)
        );
        EventManager.SubscribeEvent("OnLoadPlugins", OnLoadPlugins);
        EventManager.SubscribeEvent("OnLoadDivisionInfo", new Action<DivisionInfo>(OnLoadDivisionInfo));
        EventManager.SubscribeEvent("OnLoadBotbases", OnLoadBotbases);
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnStartBot", OnStartBot);
        EventManager.SubscribeEvent("OnStopBot", OnStopBot);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnClientDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnShowScriptRecorder", new Action<int, bool>(OnShowScriptRecorder));
        EventManager.SubscribeEvent("OnAddSidebarElement", new Action<Control>(OnAddSidebarElement));
    }

    private void OnBridgeProfileChanged(string profileName)
    {
        this.SafeUi(() => menuCurrentProfile.Text = "Profile: " + (profileName ?? string.Empty));
    }

    private void OnBridgeSelectBotbase(string name, Action<bool, string> complete)
    {
        if (complete == null)
            return;
        try
        {
            if (Kernel.Bot == null)
            {
                complete(false, "Bot is not initialized.");
                return;
            }
            if (Kernel.Bot.Running)
            {
                complete(false, "Stop the bot before changing botbase.");
                return;
            }
            if (
                Kernel.BotbaseManager?.BotsViews?.Values.Any(view =>
                    string.Equals(view.Name, name, StringComparison.Ordinal)
                ) != true
            )
            {
                complete(false, "Botbase is not loaded or has no selectable window view.");
                return;
            }

            var previousBotbaseName = Kernel.Bot.Botbase?.Name;
            SelectBotbase(name).GetAwaiter().GetResult();
            var selected = string.Equals(Kernel.Bot.Botbase?.Name, name, StringComparison.Ordinal);
            if (
                selected
                && !string.Equals(previousBotbaseName, name, StringComparison.Ordinal)
                && !GlobalConfig.TrySave()
            )
            {
                if (!string.IsNullOrWhiteSpace(previousBotbaseName))
                    SelectBotbase(previousBotbaseName).GetAwaiter().GetResult();
                complete(false, "Botbase selection could not be saved; the previous botbase was restored.");
                return;
            }
            complete(selected, selected ? null : "The main window did not select the requested botbase.");
        }
        catch (Exception ex)
        {
            complete(false, $"Botbase selection failed: {ex.Message}");
        }
    }

    private void OnBridgeGeneralSettingsChanged(string settingName, string settingValue)
    {
        if (settingName == "general.autoTheme" && GeneralConfig.Profile.AutoTheme)
        {
            SystemEvents_UserPreferenceChanged(null, new UserPreferenceChangedEventArgs(UserPreferenceCategory.Color));
            return;
        }

        if (settingName == "application.themeMode")
        {
            if (settingValue == "auto")
                SystemEvents_UserPreferenceChanged(
                    null,
                    new UserPreferenceChangedEventArgs(UserPreferenceCategory.Color)
                );
            else
                SetThemeColor(settingValue == "dark" ? DarkThemeColor : LightThemeColor);
            return;
        }

        if (settingName == "application.showSidebar")
        {
            menuSidebar.Checked = GlobalConfig.Profile.ShowSidebar;
            ConfigureSidebar();
            return;
        }

        if (settingName == "application.showPythonPlugins")
        {
            pyPluginsToolStripMenuItem.Checked = GlobalConfig.Profile.ShowPythonPlugins;
            ApplyPythonPluginVisibility(pyPluginsToolStripMenuItem.Checked);
            return;
        }

        if (settingName == "application.overlayEnabled")
        {
            ApplySummaryOverlayConfig();
            return;
        }

        if (settingName == "general.language")
        {
            var languageItem = languageToolStripMenuItem
                .DropDownItems.OfType<ToolStripMenuItem>()
                .FirstOrDefault(item =>
                    string.Equals(item.Tag?.ToString(), settingValue, StringComparison.OrdinalIgnoreCase)
                );
            if (languageItem != null)
                LanguageDropdown_Click(languageItem, EventArgs.Empty);
        }
    }

    private void OnAddSidebarElement(Control obj)
    {
        if (obj == null)
            return;

        this.SafeUi(() =>
        {
            pSidebarCustom.Controls.Add(obj);
            UiThemeManager.ApplyToControlTree(obj, UiThemeManager.Current);
        });
    }

    private void OnShowScriptRecorder(int ownerId, bool startRecording)
    {
        this.SafeUi(() =>
        {
            var recorder = new ScriptRecorder(ownerId, startRecording);
            recorder.Show();
        });
    }

    /// <summary>
    ///     Forces to show the bot window
    /// </summary>
    private void OnShowBotWindow()
    {
        this.SafeUi(() =>
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;

            TopMost = true;

            BringToFront();
            Activate();

            TopMost = false;
        });
    }

    /// <summary>
    ///     Selects the botbase immediately without artificial delay or flicker.
    /// </summary>
    /// <param name="name">The botbase name.</param>
    private Task SelectBotbase(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || Kernel.Bot?.Running == true || _isSwitchingBotbase)
            return Task.CompletedTask;

        _isSwitchingBotbase = true;
        try
        {
            using var scope = UiDiagnostics.MeasureScope($"Main.SelectBotbase({name})");

            var oldBotbaseName = Kernel.Bot?.Botbase?.Name;
            if (string.Equals(oldBotbaseName, name, StringComparison.Ordinal))
                return Task.CompletedTask;

            var newBotbase = Kernel.BotbaseManager.Bots.FirstOrDefault(bot => bot.Value.Name == name);
            var newBotbaseView = Kernel.BotbaseManager.BotsViews.FirstOrDefault(bot => bot.Value.Name == name);
            if (newBotbase.Value == null || newBotbaseView.Value == null)
            {
                Log.Error($"Botbase [{name}] could not be found!");
                return Task.CompletedTask;
            }

            newBotbaseView.Value.Translate();

            var control = newBotbaseView.Value.View;
            control.Name = newBotbaseView.Value.Name;
            control.Text = LanguageManager.GetLangBySpecificKey(
                newBotbaseView.Value.Name,
                "TabText",
                newBotbaseView.Value.TabText
            );
            control.Enabled = Game.Ready;

            const int botbaseIndex = 1;
            var previousSelectedIndex = windowPageControl.SelectedIndex;

            windowPageControl.SuspendLayout();
            try
            {
                if (!string.IsNullOrWhiteSpace(oldBotbaseName))
                {
                    if (windowPageControl.Controls.ContainsKey(oldBotbaseName))
                        windowPageControl.Controls.RemoveByKey(oldBotbaseName);
                }

                if (!windowPageControl.Controls.Contains(control))
                    windowPageControl.Controls.Add(control);

                var clampedIndex = Math.Min(botbaseIndex, Math.Max(0, windowPageControl.Controls.Count - 1));
                windowPageControl.Controls.SetChildIndex(control, clampedIndex);

                if (_isWindowLoaded)
                {
                    if (previousSelectedIndex == clampedIndex)
                    {
                        for (var i = 0; i < windowPageControl.Controls.Count; i++)
                            windowPageControl.Controls[i].Visible = i == clampedIndex;
                    }
                    else
                    {
                        windowPageControl.SelectedIndex = clampedIndex;
                    }
                }
            }
            finally
            {
                windowPageControl.ResumeLayout(performLayout: true);
            }

            Kernel.Bot?.SetBotbase(newBotbase.Value);
            GlobalConfig.Profile.Bot.BotbaseName = newBotbase.Value.Name;

            if (Game.Player != null)
                EventManager.FireEvent("OnLoadCharacter");

            foreach (ToolStripMenuItem item in botsToolStripMenuItem.DropDown.Items)
                item.Checked = newBotbase.Value.Name == item.Name;
        }
        finally
        {
            _isSwitchingBotbase = false;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Loads the extensions.
    /// </summary>
    private void LoadExtensions()
    {
        foreach (var plugin in Kernel.PluginManager.Extensions.Values)
            plugin.Initialize();

        var extensions = Kernel
            .PluginManager.ExtensionsViews.OrderBy(entry => entry.Value.Index)
            .ToDictionary(x => x.Key, x => x.Value);

        foreach (var extension in extensions.Where(extension => extension.Value.DisplayAsTab))
        {
            extension.Value.Translate();

            var control = extension.Value.View;
            control.Name = extension.Value.InternalName;

            control.Text = LanguageManager.GetLangBySpecificKey(
                extension.Value.InternalName,
                "DisplayName",
                extension.Value.DisplayName
            );
            control.Enabled = !extension.Value.RequireIngame;
            control.Dock = DockStyle.Fill;

            windowPageControl.Controls.Add(control);
            if (control.Name == "RSBot.Python" && !GlobalConfig.Profile.ShowPythonPlugins)
                windowPageControl.Controls.Remove(control);
        }

        foreach (var extension in extensions.Where(extension => !extension.Value.DisplayAsTab))
        {
            var menuItemText = LanguageManager.GetLangBySpecificKey(
                extension.Value.InternalName,
                "DisplayName",
                extension.Value.DisplayName
            );
            var menuItem = new ToolStripMenuItem(menuItemText) { Enabled = !extension.Value.RequireIngame };
            menuItem.Click += PluginMenuItem_Click;
            menuItem.Tag = extension.Value;

            menuPlugins.DropDownItems.Add(menuItem);
        }
    }

    /// <summary>
    ///     Configures the sidebar.
    /// </summary>
    private void ConfigureSidebar()
    {
        pSidebar.Visible = menuSidebar.Checked;
    }

    /// <summary>
    ///     Populates the server combobox.
    /// </summary>
    /// <param name="info">The information.</param>
    private void PopulateServerCombobox(DivisionInfo info)
    {
        if (info?.Divisions == null || info.Divisions.Count == 0)
            return;

        var divisionIndex = comboDivision.SelectedIndex;
        if (divisionIndex < 0 || divisionIndex >= info.Divisions.Count)
            return;

        comboServer.BeginUpdate();
        try
        {
            comboServer.Items.Clear();
            foreach (var item in info.Divisions[divisionIndex].GatewayServers)
                comboServer.Items.Add(item);

            var gatewayIndex = GlobalConfig.Profile.GatewayIndex;
            if (comboServer.Items.Count > 0)
            {
                var maxIndex = comboServer.Items.Count - 1;
                comboServer.SelectedIndex = gatewayIndex >= 0 && gatewayIndex <= maxIndex ? gatewayIndex : 0;
            }
        }
        finally
        {
            comboServer.EndUpdate();
        }

        GlobalConfig.Profile.GatewayIndex = comboServer.SelectedIndex;
    }

    private void Main_Shown(object sender, EventArgs e)
    {
        _isWindowLoaded = true;
        if (StartHidden)
            Hide();
    }

    private void OnBridgeShowWindow()
    {
        this.SafeUi(() =>
        {
            if (_isShuttingDown || IsDisposed)
                return;

            if (!Visible)
                Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;

            BringToFront();
            Activate();
        });
    }

    private void OnBridgeHideWindow()
    {
        this.SafeUi(() =>
        {
            if (!_isShuttingDown && !IsDisposed)
                Hide();
        });
    }

    private void OnBridgeShutdownRequested() => RequestIpcShutdown();

    #endregion Methods

    #region Form events

    /// <summary>
    ///     Handles the Click event of the MenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    /// <exception cref="System.NotImplementedException"></exception>
    private void PluginMenuItem_Click(object sender, EventArgs e)
    {
        var menuItem = (ToolStripMenuItem)sender;
        var plugin = (IPluginView)menuItem.Tag;
        var content = plugin.View;

        if (content == null)
        {
            Log.Debug($"Plugin [{plugin.InternalName}] does not have a view defined!");
            return;
        }

        if (!_pluginWindows.TryGetValue(plugin.InternalName, out var pluginWindow) || pluginWindow.IsDisposed)
        {
            using var scope = UiDiagnostics.MeasureScope($"Main.OpenPluginWindow({plugin.InternalName})");
            pluginWindow = new UIWindow
            {
                Text = plugin.DisplayName,
                Name = plugin.InternalName,
                MaximizeBox = false,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                Icon = Icon,
                StartPosition = FormStartPosition.CenterParent,
                ShowTitle = true,
            };

            content.Dock = DockStyle.Fill;

            plugin.Translate();

            var width = content.Size.Width + pluginWindow.ScaleLogical(16);
            var height = content.Size.Height + pluginWindow.ScaleLogical(36);
            pluginWindow.Size = new Size(width, height);
            pluginWindow.Controls.Add(content);
            pluginWindow.BackColor = UiThemeManager.Current.AppBackground;
            UiThemeManager.ApplyToControlTree(pluginWindow, UiThemeManager.Current);

            _pluginWindows[plugin.InternalName] = pluginWindow;
        }

        if (!pluginWindow.Visible)
            pluginWindow.Show();
    }

    /// <summary>
    ///     Handles the Click event of the menuScriptRecorder control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuScriptRecorder_Click(object sender, EventArgs e)
    {
        var scriptRecorder = new ScriptRecorder();
        scriptRecorder.Show();
    }

    private void InitializeBotManagerMenu()
    {
        _menuBotManager = new ToolStripMenuItem { Name = "menuBotManager", Text = "Bot Manager..." };
        _menuBotManager.Click += (_, _) => OpenBotManager();

        var recorderIndex = toolsToolStripMenuItem.DropDownItems.IndexOf(menuScriptRecorder);
        if (recorderIndex >= 0)
            toolsToolStripMenuItem.DropDownItems.Insert(recorderIndex + 1, _menuBotManager);
        else
            toolsToolStripMenuItem.DropDownItems.Add(_menuBotManager);
    }

    private void OpenBotManager()
    {
        if (_botManagerForm == null || _botManagerForm.IsDisposed)
        {
            _botManagerForm = new BotManagerForm { Icon = Icon };
            _botManagerForm.FormClosed += (_, _) => _botManagerForm = null;
        }

        if (!_botManagerForm.Visible)
            _botManagerForm.Show(this);
        else
            _botManagerForm.BringToFront();
    }

    private void btnSave_Click(object sender, EventArgs e)
    {
        GlobalConfig.Save();
        PlayerConfig.Save();
    }

    /// <summary>
    ///     Handles the Click event of the menuSidebar control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuSidebar_Click(object sender, EventArgs e)
    {
        menuSidebar.Checked = !menuSidebar.Checked;
        GlobalConfig.Profile.ShowSidebar = menuSidebar.Checked;

        ConfigureSidebar();
    }

    private void InitializeSummaryOverlay()
    {
        var overlayCfg = GlobalConfig.Profile.Overlay ??= new RSBot.Core.GlobalConfigProfile.OverlayConfig();

        _menuSummaryOverlay = new ToolStripMenuItem
        {
            Name = "menuSummaryOverlay",
            Text = "Summary Overlay",
            Checked = overlayCfg.OverlayEnabled,
        };
        _menuSummaryOverlay.Click += (_, _) =>
        {
            var cfg = GlobalConfig.Profile.Overlay ??= new RSBot.Core.GlobalConfigProfile.OverlayConfig();
            cfg.OverlayEnabled = !cfg.OverlayEnabled;
            _menuSummaryOverlay.Checked = cfg.OverlayEnabled;
            GlobalConfig.Save();
            ApplySummaryOverlayConfig();

            if (cfg.OverlayEnabled && ClientManager.MainWindowHandle == IntPtr.Zero && ClientManager.ProcessId == 0)
                Log.Notify("Summary Overlay enabled — waiting for a game client window launched by OasisBot.");
        };

        if (networkConfigToolStripMenuItem != null)
            networkConfigToolStripMenuItem.Text = "Proxy & Overlay Config";

        var sidebarIndex = viewToolStripMenuItem.DropDownItems.IndexOf(menuSidebar);
        if (sidebarIndex >= 0)
            viewToolStripMenuItem.DropDownItems.Insert(sidebarIndex + 1, _menuSummaryOverlay);
        else
            viewToolStripMenuItem.DropDownItems.Add(_menuSummaryOverlay);

        ApplySummaryOverlayConfig();
    }

    private void ApplySummaryOverlayConfig()
    {
        var cfg = GlobalConfig.Profile.Overlay ??= new RSBot.Core.GlobalConfigProfile.OverlayConfig();
        if (_menuSummaryOverlay != null)
            _menuSummaryOverlay.Checked = cfg.OverlayEnabled;

        if (cfg.OverlayEnabled && (_summaryOverlay == null || _summaryOverlay.IsDisposed))
            _summaryOverlay = new SummaryOverlayForm();

        if (_summaryOverlay != null && !_summaryOverlay.IsDisposed)
            _summaryOverlay.ApplyConfigSettings();
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboDivision control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboDivision_SelectedIndexChanged(object sender, EventArgs e)
    {
        GlobalConfig.Profile.DivisionIndex = comboDivision.SelectedIndex;

        if (Game.ReferenceManager.DivisionInfo != null)
            PopulateServerCombobox(Game.ReferenceManager.DivisionInfo);
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboServer control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboServer_SelectedIndexChanged(object sender, EventArgs e)
    {
        GlobalConfig.Profile.GatewayIndex = comboServer.SelectedIndex;
    }

    /// <summary>
    ///     Handles the Load event of the Main window.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void Main_Load(object sender, EventArgs e)
    {
        using var scope = UiDiagnostics.MeasureScope("Main.Load");
        menuSidebar.Checked = GlobalConfig.Profile.ShowSidebar;
        pyPluginsToolStripMenuItem.Checked = GlobalConfig.Profile.ShowPythonPlugins;

        foreach (var item in LanguageManager.GetLanguages())
        {
            var dropdown = new ToolStripMenuItem(item.Value);
            dropdown.Click += LanguageDropdown_Click;
            dropdown.Tag = item.Key;
            languageToolStripMenuItem.DropDownItems.Add(dropdown);

            if (string.Equals(Kernel.Language, item.Key, StringComparison.OrdinalIgnoreCase))
                dropdown.Checked = true;
        }

        ConfigureSidebar();
        RefreshTheme(save: false);
        menuCurrentProfile.Text = "Profile: " + ProfileManager.SelectedProfile;

        EventManager.FireEvent("OnInitialized");
    }

    /// <summary>
    ///     Handles the Click event of the MenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    /// <exception cref="System.NotImplementedException"></exception>
    private void LanguageDropdown_Click(object sender, EventArgs e)
    {
        var dropdown = sender as ToolStripMenuItem;
        if (dropdown.Checked)
            return;

        Kernel.Language = dropdown.Tag.ToString();

        foreach (ToolStripMenuItem item in languageToolStripMenuItem.DropDownItems)
            item.Checked = false;

        foreach (var plugin in Kernel.PluginManager.ExtensionsViews)
        {
            plugin.Value.Translate();

            var tabpage = windowPageControl.Controls[plugin.Key];
            if (tabpage == null)
                continue;

            tabpage.Text = LanguageManager.GetLangBySpecificKey(plugin.Key, "DisplayName", tabpage.Text);
        }

        foreach (var botbaseview in Kernel.BotbaseManager.BotsViews)
        {
            botbaseview.Value.Translate();

            if (!windowPageControl.Controls.ContainsKey(botbaseview.Key))
                continue;

            var tabpage = windowPageControl.Controls[botbaseview.Key];
            tabpage.Text = LanguageManager.GetLangBySpecificKey(botbaseview.Key, "DisplayName", tabpage.Text);
        }

        LanguageManager.Translate(this, Kernel.Language);

        dropdown.Checked = true;

        GeneralConfig.Profile.Language = Kernel.Language;
        GeneralConfig.Save();
        GlobalConfig.Save();
    }

    private void ToggleBotRunning(bool setTrainingArea)
    {
        if (Kernel.Proxy == null || !Kernel.Proxy.IsConnectedToAgentserver)
            return;

        if (Kernel.Bot == null)
        {
            Log.NotifyLang("NotifyPleaseSelectProperBotBase");
            return;
        }

        if (Game.Player == null)
        {
            Log.WarnLang("NotifyPlayerWasNull");
            return;
        }

        if (!Kernel.Bot.Running)
        {
            if (setTrainingArea)
            {
                var pos = Game.Player.Position;
                var currentArea = PlayerConfig.Profile.Training.Areas.Find(a => a.IsActive);

                if (currentArea == null)
                {
                    currentArea = new TrainingAreaConfig { IsActive = true };
                    PlayerConfig.Profile.Training.Areas.Add(currentArea);
                }

                currentArea.Region = pos.Region.Id;
                currentArea.X = pos.XOffset;
                currentArea.Y = pos.YOffset;
                currentArea.Z = pos.ZOffset;

                PlayerConfig.Save();
                EventManager.FireEvent("OnSetTrainingArea");
            }

            Kernel.Bot.Start();
            Log.StatusLang("Running");
        }
        else
        {
            Log.NotifyLang("StopingBot", Kernel.Bot.BotbaseView?.DisplayName);
            Kernel.Bot.Stop();
            Log.StatusLang("Ready");
        }
    }

    /// <summary>
    ///     Handles the Click event of the btnStartStop control.
    /// </summary>
    private void btnStartStop_Click(object sender, EventArgs e)
    {
        ToggleBotRunning(setTrainingArea: false);
    }

    /// <summary>
    ///     Initializes custom buttons.
    /// </summary>
    private void InitializeCustomButtons()
    {
        var palette = UiThemeManager.Current;
        btnStartSetArea = new SDUI.Controls.Button
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = palette.SecondaryAccent,
            Color = palette.SecondaryAccent,
            Font = UiDesignTokens.GetFont(UiFontRole.Button),
            ForeColor = Color.White,
            Size = new Size(Math.Max(btnSave.Width, this.ScaleLogical(150)), btnSave.Height),
            TabIndex = 2,
            TabStop = false,
            Tag = "private",
            Text = "START + SET AREA",
            UseVisualStyleBackColor = false,
        };

        var gap = btnStartStop.Left - (btnSave.Left + btnSave.Width);
        if (gap <= 0)
            gap = this.ScaleLogical(UiDesignTokens.Space8);

        btnStartSetArea.Location = new Point(btnSave.Left - btnStartSetArea.Width - gap, btnSave.Top);

        btnStartSetArea.Click += btnStartSetArea_Click;
        bottomPanel.Controls.Add(btnStartSetArea);
    }

    /// <summary>
    ///     Handles the Click event of the btnStartSetArea control.
    /// </summary>
    private void btnStartSetArea_Click(object sender, EventArgs e)
    {
        ToggleBotRunning(setTrainingArea: true);
    }

    internal void RequestIpcShutdown()
    {
        this.SafeUi(() => ShutdownApplication(killClient: false));
    }

    private static void HideWindowSafely(Form form)
    {
        if (form != null && !form.IsDisposed)
            form.Hide();
    }

    private void ShutdownApplication(bool killClient)
    {
        if (_isShuttingDown)
            return;

        _isShuttingDown = true;
        SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;

        // Hide visible windows and drop the tray icon immediately so exit feels instant;
        // Environment.Exit(0) releases plugin control handles without blocking on WM_DESTROY cascades.
        HideWindowSafely(_summaryOverlay);
        HideWindowSafely(_botManagerForm);
        HideWindowSafely(this);

        if (notifyIcon != null)
        {
            notifyIcon.Visible = false;
            notifyIcon.Dispose();
        }

        // Skip log/save events during shutdown so listeners (e.g. RSBot.Training.ConfigSubscriber)
        // cannot block on Container.Lock and reload bundles right before process exit.
        GlobalConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);
        PlayerConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);

        var stopChildren = _stopManagedChildrenOnExit;
        if (Kernel.BotManager != null && Kernel.BotManager.HasShutdownTargets(stopChildren))
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(7));
                var shutdownTask = Task.Run(() => Kernel.BotManager.ShutdownAllAsync(stopChildren, cts.Token));
                shutdownTask.Wait(TimeSpan.FromSeconds(7));
            }
            catch (Exception ex)
            {
                Log.Debug($"[BotManager] Shutdown wait error: {ex.Message}");
            }
        }

        if (killClient)
            ClientManager.Kill();

        Environment.Exit(0);
    }

    private bool _stopManagedChildrenOnExit;

    private bool ConfirmExitIfConnected(out bool killClient)
    {
        killClient = false;
        _stopManagedChildrenOnExit = false;

        var activeChildren = Kernel.BotManager?.GetActiveChildProcessCount() ?? 0;
        if (activeChildren > 0)
        {
            var choice = MessageBox.Show(
                this,
                $"{activeChildren} managed OasisBot instance(s) are currently running.\n\n"
                    + "Stop them on exit?\n"
                    + "Yes = Stop managed instances and exit\n"
                    + "No = Leave them running and exit\n"
                    + "Cancel = Stay open",
                "Managed Instances Running",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question
            );
            if (choice == DialogResult.Cancel)
                return false;

            _stopManagedChildrenOnExit = choice == DialogResult.Yes;
        }

        if (Kernel.Proxy == null || !Kernel.Proxy.ClientConnected || !GeneralConfig.Profile.ShowExitDialog)
            return true;

        using var exitDialog = new ExitDialog();
        if (exitDialog.ShowDialog(this) != DialogResult.Yes)
            return false;

        killClient = true;
        return true;
    }

    /// <summary>
    ///     Handles the FormClosing event of the Main control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="FormClosingEventArgs" /> instance containing the event data.</param>
    private void Main_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (!ConfirmExitIfConnected(out var killClient))
        {
            e.Cancel = true;
            return;
        }

        ShutdownApplication(killClient);
    }

    /// <summary>
    ///     Handles the Click event of the notifyIcon control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void notifyIcon_Click(object sender, EventArgs e)
    {
        if (Visible && WindowState == FormWindowState.Normal)
            return;

        /*notifyIcon.Visible = true;
        notifyIcon.ShowBalloonTip(1000, "RSBot", "RSBot visible mode", ToolTipIcon.Info);*/

        Show();
        WindowState = FormWindowState.Normal;
    }

    /// <summary>
    ///     Handles the Click event of the menuItemExit control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuItemExit_Click(object sender, EventArgs e)
    {
        if (!ConfirmExitIfConnected(out var killClient))
            return;

        ShutdownApplication(killClient);
    }

    /// <summary>
    ///     Handles the Resize event of the Main control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void Main_Resize(object sender, EventArgs e)
    {
        if (WindowState != FormWindowState.Minimized)
            return;

        if (!GlobalConfig.Profile.Bot.TrayWhenMinimize)
            return;

        notifyIcon.Visible = true;
        notifyIcon.ShowBalloonTip(1000);

        Hide();
    }

    /// <summary>
    ///     Handles the Click event of the menuItemThis control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuItemThis_Click(object sender, EventArgs e)
    {
        using var aboutDialog = new AboutDialog();
        aboutDialog.ShowDialog(this);
    }

    /// <summary>
    ///     Handles the Click event of the networkConfigToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void networkConfigToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var scope = UiDiagnostics.MeasureScope("Main.OpenConfigDialog");
        using var configDialog = new ConfigDialog();
        if (configDialog.ShowDialog() == DialogResult.OK)
            ApplySummaryOverlayConfig();
    }

    /// <summary>
    ///     Handles the Click event of the darkToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void darkToolStripMenuItem_Click(object sender, EventArgs e)
    {
        GeneralConfig.Profile.AutoTheme = false;
        GeneralConfig.Save();
        SetThemeColor(DarkThemeColor);
    }

    /// <summary>
    ///     Handles the Click event of the lightToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void lightToolStripMenuItem_Click(object sender, EventArgs e)
    {
        GeneralConfig.Profile.AutoTheme = false;
        GeneralConfig.Save();
        SetThemeColor(LightThemeColor);
    }

    /// <summary>
    ///     Handles the Click event of the autoToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void autoToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (WindowsHelper.IsModern)
        {
            GeneralConfig.Profile.AutoTheme = true;
            GeneralConfig.Save();
            SystemEvents_UserPreferenceChanged(null, new UserPreferenceChangedEventArgs(UserPreferenceCategory.Color));

            return;
        }

        MessageBox.Show(
            "Unfortunately, it does not support this mode because your operating system is outdated!",
            "Warning",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning
        );
    }

    /// <summary>
    ///     Handles the Click event of the coloredToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void coloredToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var colorDialog = new ColorDialog { CustomColors = GlobalConfig.Profile.CustomColors };

        if (colorDialog.ShowDialog(this) == DialogResult.OK)
        {
            GeneralConfig.Profile.AutoTheme = false;
            GeneralConfig.Save();
            GlobalConfig.Profile.CustomColors = colorDialog.CustomColors;
            SetThemeColor(colorDialog.Color);
        }
    }

    /// <summary>
    ///     Handles the Click event of the menuSelectProfile control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuSelectProfile_Click(object sender, EventArgs e)
    {
        using var dialog = new ProfileSelectionDialog();
        dialog.StartPosition = FormStartPosition.CenterParent;
        dialog.ShowInTaskbar = false;
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        if (string.IsNullOrWhiteSpace(dialog.SelectedProfile))
            return;

        if (dialog.SelectedProfile == ProfileManager.SelectedProfile)
            return;

        var oldSroPath = GlobalConfig.Profile.SilkroadDirectory;

        // Pass the profile name (not full path) so GlobalConfig can validate and read the target profile.
        var tempNewSroPath = GlobalConfig.GetSilkroadDirectoryFromProfile(dialog.SelectedProfile);
        var directoryChanged = !string.Equals(oldSroPath, tempNewSroPath, StringComparison.OrdinalIgnoreCase);

        if (directoryChanged)
        {
            var answer = MessageBox.Show(
                this,
                "This profile references to a different client, do you want to restart the bot?",
                "Restart bot?",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning
            );
            if (answer == DialogResult.OK)
            {
                ProfileManager.SetSelectedProfile(dialog.SelectedProfile);
                Application.Restart();
                return;
            }
        }

        ProfileManager.SetSelectedProfile(dialog.SelectedProfile);
        GeneralConfig.Load();
        GlobalConfig.Load();

        EventManager.FireEvent("OnProfileChanged");
        menuCurrentProfile.Text = "Profile: " + dialog.SelectedProfile;

        if (Game.Player == null)
            return;

        //Reload player config
        PlayerConfig.Load(Game.Player.Name);

        //A little hack to tell all plugins to reload their UI
        EventManager.FireEvent("OnLoadCharacter");
    }

    /// <summary>
    ///     Handles the Click event of the buttonConfig control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void buttonConfig_Click(object sender, EventArgs e)
    {
        const string title = "IP Bind";

        var currentBind = GlobalConfig.Profile.Bot.BindIp;

        const string message =
            "Use your custom interface ip for connect to game.\nEnter your interface Ip:\t(default: 0.0.0.0)";

        using var dialog = new InputDialog(title, title, message, defaultValue: currentBind);
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        if (!IPAddress.TryParse(dialog.Value?.ToString(), out var ipAddress))
        {
            const string errorMessage = "The IP address is incorrect or cannot be verified.You can try like '0.0.0.0'.";
            MessageBox.Show(this, errorMessage, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

            return;
        }

        GlobalConfig.Profile.Bot.BindIp = ipAddress.ToString();
        GlobalConfig.Save();
    }

    private void pyPluginsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        pyPluginsToolStripMenuItem.Checked = !pyPluginsToolStripMenuItem.Checked;
        GlobalConfig.Profile.ShowPythonPlugins = pyPluginsToolStripMenuItem.Checked;
        GlobalConfig.Save();
        ApplyPythonPluginVisibility(pyPluginsToolStripMenuItem.Checked);
    }

    private void ApplyPythonPluginVisibility(bool visible)
    {
        foreach (var plugin in Kernel.PluginManager.ExtensionsViews.Values)
        {
            if (plugin.InternalName != "RSBot.Python")
                continue;

            var control = plugin.View;
            var pluginIndex = windowPageControl.Controls.IndexOf(control);
            var currentIndex = windowPageControl.SelectedIndex;
            if (visible && !windowPageControl.Controls.Contains(control))
                windowPageControl.Controls.Add(control);
            else if (!visible && windowPageControl.Controls.Contains(control))
            {
                windowPageControl.Controls.Remove(control);
                if (pluginIndex == currentIndex)
                    windowPageControl.SelectedIndex = 0;
            }
        }
    }
    #endregion Form events

    #region Core events

    /// <summary>
    ///     Called when [start bot].
    /// </summary>
    private void OnStartBot()
    {
        this.SafeUi(() =>
        {
            btnStartStop.Text = LanguageManager.GetLang("StopBot");
            UpdateRunButtonAppearance(isRunning: true);
        });
    }

    /// <summary>
    ///     Called when [stop bot].
    /// </summary>
    private void OnStopBot()
    {
        this.SafeUi(() =>
        {
            btnStartStop.Text = LanguageManager.GetLang("StartBot");
            UpdateRunButtonAppearance(isRunning: false);
        });
    }

    /// <summary>
    ///     Called when [load botbases].
    /// </summary>
    private void OnLoadBotbases()
    {
        this.SafeUi(() =>
        {
            if (Kernel.BotbaseManager.Bots == null || Kernel.BotbaseManager.Bots.Count == 0)
            {
                var title = LanguageManager.GetLang("NoBotbaseDetected");
                var message = LanguageManager.GetLang("NoBotbaseDetectedDesc");
                var messageResult = MessageBox.Show(
                    this,
                    message,
                    title,
                    MessageBoxButtons.AbortRetryIgnore,
                    MessageBoxIcon.Error
                );

                if (messageResult == DialogResult.Retry)
                    Kernel.BotbaseManager.LoadAssemblies();
                else if (messageResult == DialogResult.Abort)
                    ShutdownApplication(killClient: false);
            }

            foreach (var bot in Kernel.BotbaseManager.BotsViews)
            {
                var item = new ToolStripMenuItem { Name = bot.Value.Name, Text = bot.Value.DisplayName };
                item.Click += Item_Click;
                botsToolStripMenuItem.DropDown.Items.Add(item);
            }

            _ = SelectBotbase(GlobalConfig.Profile.Bot.BotbaseName);
        });
    }

    /// <summary>
    ///     Handles the Click event of the MenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private async void Item_Click(object sender, EventArgs e)
    {
        try
        {
            if (sender is ToolStripMenuItem item)
                await SelectBotbase(item.Name);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to switch botbase: {ex.Message}");
        }
    }

    /// <summary>
    ///     Reset UI after character disconnect
    /// </summary>
    private void OnAgentServerDisconnected()
    {
        this.SafeUi(() =>
        {
            foreach (Control control in windowPageControl.Controls)
            {
                if (!control.Controls.ContainsKey("overlay"))
                    continue;

                control.Enabled = false;
                control.Controls["overlay"].Show();
            }

            var disconnectedText = LanguageManager.GetLang("Disconnected");
            if (!Text.EndsWith(disconnectedText))
            {
                Text = $@"OasisBot - {_playerName} - {disconnectedText}";
                notifyIcon.Text = Text;
            }
        });
    }

    /// <summary>
    ///     Called when [change status text].
    /// </summary>
    /// <param name="text">The text.</param>
    private void OnChangeStatusText(string text)
    {
        this.SafeUi(() => lblIngameStatus.Text = text);
    }

    /// <summary>
    ///     Called when [load plugins].
    /// </summary>
    private void OnLoadPlugins()
    {
        this.SafeUi(LoadExtensions);
    }

    /// <summary>
    ///     Called when [load division information].
    /// </summary>
    /// <param name="info">The information.</param>
    private void OnLoadDivisionInfo(DivisionInfo info)
    {
        if (info?.Divisions == null)
            return;

        this.SafeUi(() =>
        {
            comboDivision.BeginUpdate();
            try
            {
                comboDivision.Items.Clear();
                foreach (var divInfo in info.Divisions)
                    comboDivision.Items.Add(divInfo.Name);

                var divisionIndex = GlobalConfig.Profile.DivisionIndex;
                if (comboDivision.Items.Count > 0)
                {
                    var maxIndex = comboDivision.Items.Count - 1;
                    comboDivision.SelectedIndex = divisionIndex >= 0 && divisionIndex <= maxIndex ? divisionIndex : 0;
                }
            }
            finally
            {
                comboDivision.EndUpdate();
            }

            PopulateServerCombobox(info);
        });
    }

    /// <summary>
    ///     Called when [load character].
    /// </summary>
    private void OnLoadCharacter()
    {
        this.SafeUi(() =>
        {
            if (Game.Player == null)
                return;

            foreach (Control control in windowPageControl.Controls)
            {
                control.Enabled = true;

                control.Controls["overlay"]?.Hide();
            }

            foreach (ToolStripItem item in menuPlugins.DropDownItems)
                item.Enabled = true;

            _playerName = Game.Player.Name;
            Text = $@"OasisBot - {_playerName}";
            notifyIcon.Text = Text;

            if (Game.Clientless)
                Text += " [Clientless]";

            if (Kernel.Debug)
                Text += $@" [JID = {Game.Player.JID}]";

            ApplyPlayerConfig();

            try
            {
                Kernel.BotManager?.RegisterCurrentCharacter(
                    Game.Player.Name,
                    Game.JoinedServer,
                    ProfileManager.SelectedProfile,
                    Kernel.Bot?.Botbase?.Name,
                    PlayerConfig.Profile
                );
            }
            catch (Exception ex)
            {
                Log.Debug($"[BotManager] Failed to register active character: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Applys all player settings to plugins
    /// </summary>
    private static void ApplyPlayerConfig()
    {
        foreach (var plugin in Kernel.PluginManager.Extensions.Values)
            plugin.OnLoadCharacter();
    }

    #endregion Core events
}
