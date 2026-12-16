using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.UI;
using RSBot.Views.Dialog;
using SDUI;
using SDUI.Controls;
using SDUI.Helpers;

namespace RSBot.Views;

public partial class SplashScreen : UIWindow
{
    public readonly Main _mainForm;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SplashScreen" /> class.
    /// </summary>
    public SplashScreen(Main mainForm)
    {
        InitializeComponent();

        FullDrawHatch = false;
        var palette = UiThemeManager.ApplyTheme(Main.DarkThemeColor, forceDark: true);
        ColorScheme.BackColor = palette.AppBackground;
        BackColor = palette.AppBackground;
        ForeColor = palette.TextPrimary;
        labelVersion.ForeColor = palette.TextSecondary;
        lblLoading.ForeColor = palette.TextSecondary;

        _mainForm = mainForm;

        labelVersion.Text = Program.AssemblyVersion;
        referenceDataLoader.RunWorkerCompleted += ReferenceDataLoaderCompleted;
    }

    /// <summary>
    ///     Handles the Load event of the SplashScreen control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private async void SplashScreen_Load(object sender, EventArgs e)
    {
        try
        {
            using var startupScope = UiDiagnostics.MeasureScope("SplashScreen.Startup");

            if (!LoadProfileConfig())
            {
                Environment.Exit(0);
                return;
            }

            Kernel.Language = GeneralConfig.Profile.Language;
            LanguageManager.Translate(_mainForm, Kernel.Language);

            lblLoading.Text = "Checking for updates...";
            using (var updater = new Updater())
            {
                if (await updater.Check())
                    updater.ShowDialog(this);
            }

            if (
                string.IsNullOrWhiteSpace(GlobalConfig.Profile.SilkroadDirectory)
                || !File.Exists(Path.Combine(GlobalConfig.Profile.SilkroadDirectory, "media.pk2"))
            )
            {
                using var dialog = new OpenFileDialog
                {
                    Title = LanguageManager.GetLang("OpenFileDialogTitle"),
                    Filter = "Executable (*.exe)|*.exe",
                    FileName = "sro_client.exe",
                };

                var result = dialog.ShowDialog(this);
                var silkroadDirectory = Path.GetDirectoryName(dialog.FileName);

                if (
                    result == DialogResult.OK
                    && !string.IsNullOrWhiteSpace(silkroadDirectory)
                    && File.Exists(Path.Combine(silkroadDirectory, "media.pk2"))
                )
                {
                    GlobalConfig.Profile.SilkroadDirectory = silkroadDirectory;
                    GlobalConfig.Profile.SilkroadExecutable = Path.GetFileName(dialog.FileName);

                    var title = LanguageManager.GetLang("ClientTypeInputDialogTitle");
                    var content = LanguageManager.GetLang("ClientTypeInputDialogContent");

                    using var clientTypeDialog = new InputDialog(title, title, content, InputDialog.InputType.Combobox);
                    clientTypeDialog.ShowInTaskbar = true;
                    clientTypeDialog.StartPosition = FormStartPosition.CenterScreen;
                    clientTypeDialog.Selector.Items.AddRange(Enum.GetNames(typeof(GameClientType)));
                    clientTypeDialog.Selector.SelectedIndex = 2;
                    clientTypeDialog.TopMost = true;

                    if (clientTypeDialog.ShowDialog(this) == DialogResult.OK)
                    {
                        if (Enum.TryParse<GameClientType>(clientTypeDialog.Value?.ToString(), out var clientType))
                            GlobalConfig.Profile.Bot.ClientType = clientType;
                    }
                    else
                    {
                        MessageBox.Show(this, LanguageManager.GetLang("ClientTypeNotSelected"));
                        GlobalConfig.Profile.Bot.ClientType = GameClientType.Vietnam;
                    }

                    GlobalConfig.Save();
                }
                else
                {
                    MessageBox.Show(this, LanguageManager.GetLang("SelectSroDirWarn"));
                    Environment.Exit(0);
                    return;
                }
            }

            lblLoading.Text = "Loading plugins and botbases...";
            InitializeBot();

            referenceDataLoader.RunWorkerAsync();
        }
        catch (Exception ex)
        {
            Log.Error($"[SplashScreen] Startup failed: {ex.Message}");
            MessageBox.Show(
                this,
                $"Startup failed:\n{ex.Message}",
                "OasisBot - Startup Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            Environment.Exit(1);
        }
    }

    /// <summary>
    ///     Handles the RunWorkerCompleted event of the Initializer control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">
    ///     The <see cref="System.ComponentModel.RunWorkerCompletedEventArgs" /> instance containing the event
    ///     data.
    /// </param>
    private void ReferenceDataLoaderCompleted(object sender, RunWorkerCompletedEventArgs e)
    {
        if (e.Error != null)
        {
            Log.Error($"[SplashScreen] Reference data load failed: {e.Error.Message}");
            MessageBox.Show(
                this,
                $"Failed to load game data:\n{e.Error.Message}",
                "Initialize Application - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
        else if (!e.Cancelled && e.Result is false)
        {
            MessageBox.Show(
                this,
                @"Failed to load game data. Boot process canceled!",
                @"Initialize Application - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }

        var preferDark = WindowsHelper.IsDark();
        Color resolvedColor;
        if (GeneralConfig.Profile.AutoTheme)
        {
            resolvedColor = preferDark ? Main.DarkThemeColor : Main.LightThemeColor;
        }
        else
        {
            resolvedColor = UiThemeManager.ResolveSafeThemeColor(GlobalConfig.Profile.ThemeColor, preferDark);
        }

        ColorScheme.BackColor = resolvedColor;
        _mainForm.RefreshTheme(save: false);

        Close();
    }

    /// <summary>
    ///     Loads the profile configuration.
    /// </summary>
    private bool LoadProfileConfig()
    {
        if (!ProfileManager.IsProfileLoadedByArgs)
        {
            if (ProfileManager.ShowProfileDialog)
            {
                using var dialog = new ProfileSelectionDialog();
                if (dialog.ShowDialog(this) != DialogResult.Cancel)
                    ProfileManager.SetSelectedProfile(dialog.SelectedProfile);
                else
                    return false;
            }
            else //Load selected profile without dialog
            {
                var selectedProfile = ProfileManager.SelectedProfile;
                var profilePath = ProfileManager.GetProfileFile(selectedProfile);

                //Configured profile could not be found. Fallback to default profile
                if (!string.IsNullOrEmpty(selectedProfile) && !File.Exists(profilePath))
                    selectedProfile = "Default";

                ProfileManager.SetSelectedProfile(selectedProfile);
            }
        }

        GeneralConfig.Load();
        GlobalConfig.Load();
        Log.Notify($"Loaded profile {ProfileManager.SelectedProfile}");

        return true;
    }

    /// <summary>
    ///     Initializes the bot.
    /// </summary>
    private void InitializeBot()
    {
        using var scope = UiDiagnostics.MeasureScope("SplashScreen.InitializeBot");

        //---- Boot kernel -----
        Kernel.Initialize();
        Game.Initialize();

        //---- Load Plugins (STA UI thread required: plugin views instantiate WinForms controls) ----
        using (UiDiagnostics.MeasureScope("SplashScreen.LoadPlugins"))
        {
            if (!Kernel.PluginManager.LoadAssemblies())
            {
                MessageBox.Show(
                    this,
                    @"Failed to load plugins. Process canceled!",
                    @"Initialize Application - Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
                return;
            }
        }

        //---- Load Botbases (STA UI thread required: botbase views instantiate WinForms controls) ----
        using (UiDiagnostics.MeasureScope("SplashScreen.LoadBotbases"))
        {
            if (!Kernel.BotbaseManager.LoadAssemblies())
                MessageBox.Show(
                    this,
                    @"Failed to load botbases. Process canceled!",
                    @"Initialize Application - Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
        }

        CommandManager.Initialize();
    }

    /// <summary>
    ///     Handles the DoWork event of the referenceDataLoader control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.ComponentModel.DoWorkEventArgs" /> instance containing the event data.</param>
    private void referenceDataLoader_DoWork(object sender, DoWorkEventArgs e)
    {
        if (!Game.InitializeArchiveFiles())
        {
            e.Result = false;
            return;
        }

        Game.ReferenceManager.Load(GlobalConfig.Profile.TranslationIndex, referenceDataLoader);
        e.Result = true;
    }

    private void referenceDataLoader_ProgressChanged(object sender, ProgressChangedEventArgs e)
    {
        this.SafeUi(() =>
        {
            lblLoading.Text = $"Loading: {e.UserState}";
            progressLoading.Value = Math.Clamp(e.ProgressPercentage, 0, (int)progressLoading.Maximum);
        });
    }
}
