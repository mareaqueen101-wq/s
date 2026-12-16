using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.CommandCenter.Components;
using RSBot.CommandCenter.Views.Controls;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;
using RSBot.Core.Event;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.CommandCenter.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    private const int MaxHistoryItems = 50;
    private const int MaxOutputLines = 250;

    private readonly List<string> _history = new();
    private int _historyIndex = -1;
    private bool _isRefreshing;
    private bool _isExecuting;

    private TextBox _txtCommandInput;
    private SDUI.Controls.Button _btnRunCommand;
    private SDUI.Controls.Button _btnClearOutput;
    private RichTextBox _rtbCommandOutput;

    public Main()
    {
        InitializeComponent();
        InitializeCommandConsole();

        EventManager.SubscribeEvent("OnLoadCharacter", RefreshFromConfig);
        UiThemeManager.ThemeChanged += OnThemeChanged;
        Disposed += OnViewDisposed;

        ApplyTheme(UiThemeManager.Current);
        RefreshView();
    }

    public void RefreshFromConfig()
    {
        if (IsDisposed)
            return;

        this.SafeUi(() =>
        {
            if (!IsDisposed)
                RefreshView();
        });
    }

    public void RefreshLocalization()
    {
        if (IsDisposed)
            return;

        this.SafeUi(() =>
        {
            if (IsDisposed)
                return;

            var isRtl =
                string.Equals(Kernel.Language, "ar_AR", StringComparison.OrdinalIgnoreCase)
                || RightToLeft == RightToLeft.Yes;

            var rtl = isRtl ? RightToLeft.Yes : RightToLeft.No;
            RightToLeft = rtl;
            tabControl1.RightToLeftLayout = isRtl;
            lblChatCommandDescriptions.RightToLeft = RightToLeft.No;
            _txtCommandInput.RightToLeft = RightToLeft.No;
            _rtbCommandOutput.RightToLeft = RightToLeft.No;

            _btnRunCommand.Text = LanguageManager.GetLangBySpecificKey(
                "RSBot.CommandCenter",
                "RunButton",
                "Run"
            );
            _btnClearOutput.Text = LanguageManager.GetLangBySpecificKey(
                "RSBot.CommandCenter",
                "ClearButton",
                "Clear"
            );
            _txtCommandInput.PlaceholderText = LanguageManager.GetLangBySpecificKey(
                "RSBot.CommandCenter",
                "CommandPlaceholder",
                "Type a command (e.g. help, start, area 40)..."
            );

            PopulateChatCommandPage();
        });
    }

    private void InitializeCommandConsole()
    {
        lblChatCommandDescriptions.Location = new Point(8, 34);
        lblChatCommandDescriptions.Size = new Size(355, 92);
        lblChatCommandDescriptions.ScrollBars = ScrollBars.Vertical;
        lblChatCommandDescriptions.WordWrap = false;
        lblChatCommandDescriptions.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        _txtCommandInput = new TextBox
        {
            Name = "txtCommandInput",
            Location = new Point(8, 132),
            Size = new Size(218, 24),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = "Type a command (e.g. help, start, area 40)...",
        };
        _txtCommandInput.KeyDown += TxtCommandInput_KeyDown;

        _btnRunCommand = new SDUI.Controls.Button
        {
            Name = "btnRunCommand",
            Text = "Run",
            Location = new Point(232, 131),
            Size = new Size(64, 26),
            Radius = 6,
            ShadowDepth = 4F,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        _btnRunCommand.Click += BtnRunCommand_Click;

        _btnClearOutput = new SDUI.Controls.Button
        {
            Name = "btnClearOutput",
            Text = "Clear",
            Location = new Point(302, 131),
            Size = new Size(61, 26),
            Radius = 6,
            ShadowDepth = 4F,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        _btnClearOutput.Click += BtnClearOutput_Click;

        _rtbCommandOutput = new RichTextBox
        {
            Name = "rtbCommandOutput",
            Location = new Point(8, 163),
            Size = new Size(355, 156),
            ReadOnly = true,
            DetectUrls = false,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            Font = new Font("Consolas", 8.25F, FontStyle.Regular, GraphicsUnit.Point),
        };

        tabPage2.Controls.Add(_txtCommandInput);
        tabPage2.Controls.Add(_btnRunCommand);
        tabPage2.Controls.Add(_btnClearOutput);
        tabPage2.Controls.Add(_rtbCommandOutput);
    }

    private void OnViewDisposed(object sender, EventArgs e)
    {
        Disposed -= OnViewDisposed;
        UiThemeManager.ThemeChanged -= OnThemeChanged;
        EventManager.UnsubscribeEvent("OnLoadCharacter", RefreshFromConfig);
        DisposeEmoticonControls();
    }

    private void OnThemeChanged(object sender, UiPalette palette)
    {
        if (IsDisposed)
            return;

        this.SafeUi(() =>
        {
            if (!IsDisposed)
                ApplyTheme(palette ?? UiThemeManager.Current);
        });
    }

    private void ApplyTheme(UiPalette palette)
    {
        if (palette == null)
            return;

        UiThemeManager.ApplyToControlTree(this, palette);

        tabPage1.BackColor = palette.ContentBackground;
        tabPage2.BackColor = palette.ContentBackground;
        tabPage3.BackColor = palette.ContentBackground;
        panelActions.BackColor = palette.Surface;
        label1.ForeColor = palette.TextPrimary;
        label2.ForeColor = palette.TextSecondary;

        lblChatCommandDescriptions.BackColor = palette.Surface;
        lblChatCommandDescriptions.ForeColor = palette.TextPrimary;

        _txtCommandInput.BackColor = palette.SurfaceElevated;
        _txtCommandInput.ForeColor = palette.TextPrimary;

        _rtbCommandOutput.BackColor = palette.Surface;
        _rtbCommandOutput.ForeColor = palette.TextPrimary;

        _btnRunCommand.Color = palette.PrimaryAccent;
        _btnRunCommand.ForeColor = Color.White;
        _btnClearOutput.Color = palette.SurfaceElevated;
        _btnClearOutput.ForeColor = palette.TextPrimary;
    }

    private void RefreshView()
    {
        _isRefreshing = true;
        try
        {
            checkEnable.Checked = PlayerConfig.Profile?.EnableCommandCenter ?? false;

            panelActions.SuspendLayout();
            panelActions.Hide();
            DisposeEmoticonControls();
            PopulateEmoticonActions();
            PopulateChatCommandPage();
            panelActions.Show();
            panelActions.ResumeLayout();
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void DisposeEmoticonControls()
    {
        while (panelActions.Controls.Count > 0)
        {
            var control = panelActions.Controls[0];
            panelActions.Controls.RemoveAt(0);
            control.Dispose();
        }
    }

    private void PopulateEmoticonActions()
    {
        foreach (var emoticon in Emoticons.Items)
        {
            var selectedName = PluginConfig.GetAssignedEmoteCommand(emoticon.Name);
            panelActions.Controls.Add(new EmoticonActionElement(emoticon, selectedName) { Dock = DockStyle.Top });
        }
    }

    private void PopulateChatCommandPage()
    {
        var sb = new StringBuilder();
        foreach (var command in CommandManager.GetRegisteredCommands())
        {
            var aliases = command.Aliases.Count > 0 ? $" [{string.Join(", ", command.Aliases)}]" : "";
            var tag = command.RequiresGameReady ? " (in-game)" : "";
            sb.AppendLine($"\\{command.Usage}{aliases}{tag} - {command.Description}");
        }

        lblChatCommandDescriptions.Text = sb.ToString().TrimEnd();
    }

    private async void TxtCommandInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;
            await ExecuteInputCommandAsync();
            return;
        }

        if (e.KeyCode == Keys.Up && _history.Count > 0)
        {
            e.SuppressKeyPress = true;
            _historyIndex = _historyIndex < 0 ? _history.Count - 1 : Math.Max(0, _historyIndex - 1);
            _txtCommandInput.Text = _history[_historyIndex];
            _txtCommandInput.SelectionStart = _txtCommandInput.TextLength;
            return;
        }

        if (e.KeyCode == Keys.Down && _history.Count > 0)
        {
            e.SuppressKeyPress = true;
            if (_historyIndex < 0)
                return;

            _historyIndex++;
            if (_historyIndex >= _history.Count)
            {
                _historyIndex = -1;
                _txtCommandInput.Clear();
            }
            else
            {
                _txtCommandInput.Text = _history[_historyIndex];
                _txtCommandInput.SelectionStart = _txtCommandInput.TextLength;
            }
        }
    }

    private async void BtnRunCommand_Click(object sender, EventArgs e)
    {
        await ExecuteInputCommandAsync();
    }

    private void BtnClearOutput_Click(object sender, EventArgs e)
    {
        _rtbCommandOutput.Clear();
    }

    private async Task ExecuteInputCommandAsync()
    {
        if (_isExecuting || IsDisposed)
            return;

        var rawInput = _txtCommandInput.Text?.Trim();
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            AppendOutput("Enter a command. Type 'help' to list available commands.", UiThemeManager.Current.TextMuted);
            return;
        }

        AddHistory(rawInput);
        _txtCommandInput.Clear();
        _isExecuting = true;
        _btnRunCommand.Enabled = false;
        AppendOutput($"> {rawInput}", UiThemeManager.Current.Info);

        try
        {
            var result = await CommandManager.ExecuteCommandAsync(rawInput, silent: true);
            if (IsDisposed)
                return;

            var color = GetStatusColor(result.Status, UiThemeManager.Current);
            var label = result.Status switch
            {
                CommandExecutionStatus.Success => "OK",
                CommandExecutionStatus.NoOp => "INFO",
                CommandExecutionStatus.UnknownCommand => "UNKNOWN",
                CommandExecutionStatus.InvalidArguments => "INVALID",
                CommandExecutionStatus.BlockedByGameState => "BLOCKED",
                CommandExecutionStatus.ServiceUnavailable => "UNAVAILABLE",
                _ => "ERROR",
            };

            AppendOutput($"[{label}] {result.Message}", color);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                AppendOutput($"[ERROR] {ex.Message}", UiThemeManager.Current.Error);
        }
        finally
        {
            _isExecuting = false;
            if (!IsDisposed)
            {
                _btnRunCommand.Enabled = true;
                _txtCommandInput.Focus();
            }
        }
    }

    private void AddHistory(string input)
    {
        if (_history.Count == 0 || !string.Equals(_history[^1], input, StringComparison.Ordinal))
        {
            _history.Add(input);
            if (_history.Count > MaxHistoryItems)
                _history.RemoveAt(0);
        }

        _historyIndex = -1;
    }

    private void AppendOutput(string text, Color color)
    {
        if (IsDisposed || _rtbCommandOutput == null || _rtbCommandOutput.IsDisposed)
            return;

        if (_rtbCommandOutput.Lines.Length >= MaxOutputLines)
        {
            var lines = _rtbCommandOutput.Lines;
            var keep = lines[(lines.Length - MaxOutputLines + 25)..];
            _rtbCommandOutput.Lines = keep;
        }

        var timestamp = DateTime.Now.ToString("HH:mm:ss");
        _rtbCommandOutput.SelectionStart = _rtbCommandOutput.TextLength;
        _rtbCommandOutput.SelectionLength = 0;
        _rtbCommandOutput.SelectionColor = color;
        _rtbCommandOutput.AppendText($"[{timestamp}] {text}{Environment.NewLine}");
        _rtbCommandOutput.SelectionColor = _rtbCommandOutput.ForeColor;
        _rtbCommandOutput.ScrollToCaret();
    }

    private static Color GetStatusColor(CommandExecutionStatus status, UiPalette palette)
    {
        return status switch
        {
            CommandExecutionStatus.Success => palette.Success,
            CommandExecutionStatus.NoOp => palette.TextSecondary,
            CommandExecutionStatus.BlockedByGameState => palette.Warning,
            CommandExecutionStatus.InvalidArguments => palette.Warning,
            CommandExecutionStatus.UnknownCommand => palette.Error,
            CommandExecutionStatus.ServiceUnavailable => palette.Error,
            _ => palette.Error,
        };
    }

    private void btnResetToDefaults_Click(object sender, EventArgs e)
    {
        if (
            MessageBox.Show(
                @"Do you really want to reset all settings to default?",
                @"Reset",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning
            ) != DialogResult.OK
        )
            return;

        var commands = PlayerConfig.Profile?.Commands;
        if (commands == null)
            return;

        commands.EmoticonYes = "start";
        commands.EmoticonNo = "stop";
        commands.EmoticonRush = "area";
        commands.EmoticonGreeting = "area";
        commands.EmoticonSmile = "show";

        PlayerConfig.Save();
        RefreshView();
        AppendOutput("[INFO] Emoticon command settings reset to defaults.", UiThemeManager.Current.Info);
    }

    private void checkEnable_CheckedChanged(object sender, EventArgs e)
    {
        if (_isRefreshing || PlayerConfig.Profile == null)
            return;

        PlayerConfig.Profile.EnableCommandCenter = checkEnable.Checked;
        PlayerConfig.Save();
    }

    private void btnSave_Click(object sender, EventArgs e)
    {
        PlayerConfig.Save();
        AppendOutput("[OK] Command center settings saved.", UiThemeManager.Current.Success);
    }
}
