using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.GlobalConfigProfile;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Inventory;
using RSBot.Core.UI;

namespace RSBot.Views;

/// <summary>
/// External borderless floating WinForms HUD bound to the launched Silkroad client window.
/// Uses standard user32 window-positioning APIs only (no injection, hooks, or memory reads).
/// </summary>
public sealed class SummaryOverlayForm : Form
{
    private const int TimerIntervalMs = 250;
    private const int TopMostAssertEveryTicks = 8;
    private const int LogicalWidth = 292;
    private const int LogicalCornerRadius = 10;
    private const int LogicalPadding = 10;

    private readonly Timer _timer;
    private readonly OverlaySnapshot _snapshot = new();
    private readonly OverlayRateTracker _rateTracker = new();

    private IntPtr _attachedHwnd;
    private bool _isAttached;
    private bool _isOverlayVisible;
    private int _tickCount;
    private bool _appliedClickThrough = true;
    private Size _lastRegionSize;

    private bool _isDragging;
    private Point _dragStartCursor;
    private Point _dragStartLocation;
    private Rectangle _lastClientRect;

    private Font _headerFont;
    private Font _bodyFont;
    private Font _smallFont;
    private Font _pillFont;

    public SummaryOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        TopMost = true;
        DoubleBuffered = true;
        Name = "SummaryOverlayForm";
        Text = "OasisBot Summary Overlay";

        var styles = ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint;
        SetStyle(styles, true);

        BuildFonts();
        Size = new Size(this.ScaleLogical(LogicalWidth), this.ScaleLogical(204));
        UpdateRoundedRegion();

        _timer = new Timer { Interval = TimerIntervalMs };
        _timer.Tick += OnTimerTick;

        UiThemeManager.ThemeChanged += OnThemeChanged;
        ApplyConfigSettings();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate | NativeMethods.WsExLayered;

            var clickThrough = GlobalConfig.Profile?.Overlay?.OverlayClickThrough ?? true;
            if (clickThrough)
                cp.ExStyle |= NativeMethods.WsExTransparent;

            _appliedClickThrough = clickThrough;
            return cp;
        }
    }

    /// <summary>
    /// Applies current <see cref="OverlayConfig"/> options immediately and updates visibility.
    /// </summary>
    public void ApplyConfigSettings()
    {
        if (IsDisposed)
            return;

        var cfg = GlobalConfig.Profile?.Overlay ?? new OverlayConfig();
        Opacity = OverlayGeometry.ClampOpacity(cfg.OverlayOpacity);

        var targetHeight = ComputeLogicalHeight(cfg);
        var targetSize = new Size(this.ScaleLogical(LogicalWidth), this.ScaleLogical(targetHeight));
        if (Size != targetSize)
        {
            Size = targetSize;
            UpdateRoundedRegion();
        }

        if (IsHandleCreated)
        {
            if (_appliedClickThrough != cfg.OverlayClickThrough)
                ApplyClickThroughStyle(cfg.OverlayClickThrough);
            else
                ApplyLayeredAlpha(cfg.OverlayOpacity);
        }

        if (!cfg.OverlayEnabled)
        {
            _timer.Stop();
            HideOverlay();
            DetachClient();
            return;
        }

        if (!_timer.Enabled)
            _timer.Start();

        UpdateWindowBindingAndPosition(cfg, forceTopMost: true);
        if (_isOverlayVisible)
        {
            RefreshSnapshot(cfg);
            Invalidate();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var cfg = GlobalConfig.Profile?.Overlay;
        if (cfg != null)
            ApplyClickThroughStyle(cfg.OverlayClickThrough);

        UpdateRoundedRegion();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AssertTopMost();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateRoundedRegion();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var cfg = GlobalConfig.Profile?.Overlay;
        if (e.Button != MouseButtons.Left || cfg == null || cfg.OverlayClickThrough)
            return;

        _isDragging = true;
        _dragStartCursor = Cursor.Position;
        _dragStartLocation = Location;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging)
            return;

        var delta = new Point(Cursor.Position.X - _dragStartCursor.X, Cursor.Position.Y - _dragStartCursor.Y);
        var desired = new Point(_dragStartLocation.X + delta.X, _dragStartLocation.Y + delta.Y);
        if (!_lastClientRect.IsEmpty)
        {
            var maxX = Math.Max(_lastClientRect.Left, _lastClientRect.Right - Width);
            var maxY = Math.Max(_lastClientRect.Top, _lastClientRect.Bottom - Height);
            desired = new Point(
                Math.Clamp(desired.X, _lastClientRect.Left, maxX),
                Math.Clamp(desired.Y, _lastClientRect.Top, maxY)
            );
        }

        Location = desired;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_isDragging)
            return;

        _isDragging = false;
        Capture = false;

        var cfg = GlobalConfig.Profile?.Overlay;
        if (cfg == null || _lastClientRect.IsEmpty)
            return;

        var offsetX = cfg.OverlayCorner is OverlayCorner.TopRight or OverlayCorner.BottomRight
            ? _lastClientRect.Right - Right
            : Left - _lastClientRect.Left;
        var offsetY = cfg.OverlayCorner is OverlayCorner.BottomLeft or OverlayCorner.BottomRight
            ? _lastClientRect.Bottom - Bottom
            : Top - _lastClientRect.Top;

        cfg.OverlayOffsetX = OverlayGeometry.ClampOffset(offsetX);
        cfg.OverlayOffsetY = OverlayGeometry.ClampOffset(offsetY);
        GlobalConfig.Save();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var palette = ResolvePalette();
        var cfg = GlobalConfig.Profile?.Overlay ?? new OverlayConfig();
        var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        var radius = this.ScaleLogical(LogicalCornerRadius);

        using (var path = CreateRoundedRectangle(bounds, radius))
        using (var bgBrush = new SolidBrush(palette.Background))
        using (var borderPen = new Pen(palette.Border, 1f))
        {
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);
        }

        var pad = this.ScaleLogical(LogicalPadding);
        var innerWidth = Math.Max(1, Width - pad * 2);
        var y = pad;

        y = DrawHeader(g, palette, pad, y, innerWidth);
        y += this.ScaleLogical(6);

        if (cfg.ShowVitals)
        {
            y = DrawVitals(g, palette, pad, y, innerWidth);
            y += this.ScaleLogical(5);
        }

        if (cfg.ShowLocation)
        {
            y = DrawKeyValueRow(g, palette, pad, y, innerWidth, "Location", _snapshot.LocationText);
            y += this.ScaleLogical(2);
        }

        if (cfg.ShowEconomy)
        {
            y = DrawKeyValueRow(g, palette, pad, y, innerWidth, "Economy", _snapshot.EconomyText);
            y += this.ScaleLogical(2);
        }

        if (cfg.ShowParty)
        {
            y = DrawKeyValueRow(g, palette, pad, y, innerWidth, "Party/Aux", _snapshot.PartyText);
            y += this.ScaleLogical(2);
        }

        if (cfg.ShowProtection)
            DrawProtectionRow(g, palette, pad, y, innerWidth);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiThemeManager.ThemeChanged -= OnThemeChanged;

            if (_timer != null)
            {
                _timer.Stop();
                _timer.Tick -= OnTimerTick;
                _timer.Dispose();
            }

            _headerFont?.Dispose();
            _bodyFont?.Dispose();
            _smallFont?.Dispose();
            _pillFont?.Dispose();
            Region?.Dispose();
            DetachClient();
        }

        base.Dispose(disposing);
    }

    private void OnThemeChanged(object sender, UiPalette palette)
    {
        if (!IsDisposed && _isOverlayVisible)
            this.SafeUi(Invalidate);
    }

    private void OnTimerTick(object sender, EventArgs e)
    {
        if (IsDisposed)
            return;

        var cfg = GlobalConfig.Profile?.Overlay;
        if (cfg == null || !cfg.OverlayEnabled)
        {
            _timer.Stop();
            HideOverlay();
            DetachClient();
            return;
        }

        _tickCount++;
        var forceTopMost = (_tickCount % TopMostAssertEveryTicks) == 0;
        UpdateWindowBindingAndPosition(cfg, forceTopMost);

        if (!_isOverlayVisible)
            return;

        RefreshSnapshot(cfg);
        Invalidate();
    }

    private void UpdateWindowBindingAndPosition(OverlayConfig cfg, bool forceTopMost)
    {
        var hwnd = ResolveClientWindowHandle();
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            DetachClient();
            HideOverlay();
            return;
        }

        if (!_isAttached || _attachedHwnd != hwnd)
        {
            _attachedHwnd = hwnd;
            _isAttached = true;
            Log.Debug($"[Overlay] Attached to game window handle 0x{hwnd.ToInt64():X}.");
        }

        if (NativeMethods.IsIconic(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
        {
            HideOverlay();
            return;
        }

        if (cfg.HideWhenNotForeground)
        {
            var fg = NativeMethods.GetForegroundWindow();
            if (fg != hwnd && fg != Handle)
            {
                HideOverlay();
                return;
            }
        }

        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            HideOverlay();
            return;
        }

        var clientRect = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        if (clientRect.Width < 100 || clientRect.Height < 100)
        {
            HideOverlay();
            return;
        }

        _lastClientRect = clientRect;
        if (!_isDragging)
        {
            var targetLocation = OverlayGeometry.ComputeLocation(
                clientRect,
                Size,
                cfg.OverlayCorner,
                cfg.OverlayOffsetX,
                cfg.OverlayOffsetY
            );
            if (Location != targetLocation)
                Location = targetLocation;
        }

        if (!_isOverlayVisible)
        {
            Show();
            _isOverlayVisible = true;
            forceTopMost = true;
            Log.Debug("[Overlay] Shown above game client.");
        }

        if (forceTopMost)
            AssertTopMost();
    }

    private void AssertTopMost()
    {
        if (!IsHandleCreated)
            return;

        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HwndTopMost,
            0,
            0,
            0,
            0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate
        );
    }

    private void HideOverlay()
    {
        if (!_isOverlayVisible && !Visible)
            return;

        Hide();
        _isOverlayVisible = false;
        Log.Debug("[Overlay] Hidden.");
    }

    private void DetachClient()
    {
        if (!_isAttached)
            return;

        _attachedHwnd = IntPtr.Zero;
        _isAttached = false;
        _lastClientRect = Rectangle.Empty;
        Log.Debug("[Overlay] Detached from game window.");
    }

    private void ApplyClickThroughStyle(bool clickThrough)
    {
        if (!IsHandleCreated)
            return;

        var exStyle = NativeMethods.GetWindowLong(Handle, NativeMethods.GwlExStyle);
        exStyle |= NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate | NativeMethods.WsExLayered;

        if (clickThrough)
            exStyle |= NativeMethods.WsExTransparent;
        else
            exStyle &= ~NativeMethods.WsExTransparent;

        NativeMethods.SetWindowLong(Handle, NativeMethods.GwlExStyle, exStyle);
        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HwndTopMost,
            0,
            0,
            0,
            0,
            NativeMethods.SwpNoMove
                | NativeMethods.SwpNoSize
                | NativeMethods.SwpNoActivate
                | NativeMethods.SwpFrameChanged
        );
        ApplyLayeredAlpha(GlobalConfig.Profile?.Overlay?.OverlayOpacity ?? 0.85);
        _appliedClickThrough = clickThrough;
    }

    private void ApplyLayeredAlpha(double opacity)
    {
        if (!IsHandleCreated)
            return;

        var alpha = (byte)Math.Clamp((int)Math.Round(OverlayGeometry.ClampOpacity(opacity) * 255.0), 1, 255);
        NativeMethods.SetLayeredWindowAttributes(Handle, 0, alpha, NativeMethods.LwaAlpha);
    }

    private static IntPtr ResolveClientWindowHandle()
    {
        var hwnd = ClientManager.MainWindowHandle;
        if (hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd) && NativeMethods.IsWindowVisible(hwnd))
            return hwnd;

        var targetPid = ClientManager.ProcessId;
        if (targetPid <= 0)
            return IntPtr.Zero;

        var bestHwnd = IntPtr.Zero;
        long bestArea = 0;

        NativeMethods.EnumWindows(
            (candidate, _) =>
            {
                NativeMethods.GetWindowThreadProcessId(candidate, out var pid);
                if (pid != (uint)targetPid)
                    return true;

                if (!NativeMethods.IsWindowVisible(candidate))
                    return true;

                if (NativeMethods.GetWindow(candidate, NativeMethods.GwOwner) != IntPtr.Zero)
                    return true;

                if (!NativeMethods.GetWindowRect(candidate, out var rect))
                    return true;

                var w = rect.Right - rect.Left;
                var h = rect.Bottom - rect.Top;
                if (w < 100 || h < 100)
                    return true;

                var area = (long)w * h;
                if (area > bestArea)
                {
                    bestArea = area;
                    bestHwnd = candidate;
                }

                return true;
            },
            IntPtr.Zero
        );

        return bestHwnd;
    }

    private void RefreshSnapshot(OverlayConfig cfg)
    {
        RefreshHeaderSnapshot();

        if (cfg.ShowVitals)
            RefreshVitalsSnapshot();

        if (cfg.ShowLocation)
            RefreshLocationSnapshot();

        if (cfg.ShowEconomy)
            RefreshEconomySnapshot();

        if (cfg.ShowParty)
            RefreshPartySnapshot();

        if (cfg.ShowProtection)
            RefreshProtectionSnapshot();
    }

    private void RefreshHeaderSnapshot()
    {
        try
        {
            var player = Game.Ready ? Game.Player : null;
            _snapshot.CharacterName = player != null ? OverlayGeometry.TruncateWithEllipsis(player.Name, 18) : "—";
            _snapshot.LevelText = player != null ? $"Lv.{player.Level}" : "Lv.—";

            var bot = Kernel.Bot;
            var assistantEnabled = PlayerConfig.Profile?.Training?.AssistantModeEnabled ?? false;
            _snapshot.StatusText = OverlayGeometry.ResolveBotStatusText(
                bot?.Running == true,
                bot?.BotbaseView?.DisplayName ?? bot?.Botbase?.Name,
                assistantEnabled,
                bot?.ActivityState
            );
            _snapshot.IsBotRunning = bot?.Running == true;
        }
        catch
        {
            _snapshot.CharacterName = "—";
            _snapshot.LevelText = "Lv.—";
            _snapshot.StatusText = "Idle";
            _snapshot.IsBotRunning = false;
        }
    }

    private void RefreshVitalsSnapshot()
    {
        try
        {
            var player = Game.Ready ? Game.Player : null;
            if (player == null)
            {
                _snapshot.HpRatio = 0;
                _snapshot.MpRatio = 0;
                _snapshot.ExpRatio = 0;
                _snapshot.SpRatio = 0;
                _snapshot.HpText = "—";
                _snapshot.MpText = "—";
                _snapshot.ExpText = "—";
                _snapshot.SpText = "—";
                return;
            }

            _snapshot.HpRatio = OverlayGeometry.ComputeRatio(player.Health, player.MaximumHealth);
            var curHp = OverlayGeometry.FormatCompactNumber(player.Health);
            var maxHp = OverlayGeometry.FormatCompactNumber(player.MaximumHealth);
            _snapshot.HpText = player.MaximumHealth > 0 ? $"{curHp}/{maxHp}" : "—";

            _snapshot.MpRatio = OverlayGeometry.ComputeRatio(player.Mana, player.MaximumMana);
            var curMp = OverlayGeometry.FormatCompactNumber(player.Mana);
            var maxMp = OverlayGeometry.FormatCompactNumber(player.MaximumMana);
            _snapshot.MpText = player.MaximumMana > 0 ? $"{curMp}/{maxMp}" : "—";

            var expCap = Game.ReferenceManager?.GetRefLevel(player.Level)?.Exp_C ?? 0;
            _snapshot.ExpRatio = expCap > 0 ? OverlayGeometry.ComputeRatio(player.Experience, expCap) : 0;
            _snapshot.ExpText = expCap > 0 ? $"{_snapshot.ExpRatio * 100.0:0.0}%" : "—";

            // Silkroad SP bar wraps every 400 SP EXP chunk (400 skill experience = 1 SP).
            const double spChunkMax = 400.0;
            var spPct = OverlayGeometry.ComputeRatio(player.SkillExperience, spChunkMax);
            _snapshot.SpRatio = spPct;
            _snapshot.SpText = $"{OverlayGeometry.FormatCompactNumber(player.SkillPoints)} ({player.SkillExperience})";
        }
        catch
        {
            _snapshot.HpRatio = 0;
            _snapshot.MpRatio = 0;
            _snapshot.ExpRatio = 0;
            _snapshot.SpRatio = 0;
            _snapshot.HpText = "—";
            _snapshot.MpText = "—";
            _snapshot.ExpText = "—";
            _snapshot.SpText = "—";
        }
    }

    private void RefreshLocationSnapshot()
    {
        try
        {
            var player = Game.Ready ? Game.Player : null;
            if (player == null || player.Position.Region.Id == 0)
            {
                _snapshot.LocationText = "—";
                return;
            }

            var pos = player.Position;
            var regionText = $"R:{pos.Region.Id} ({pos.Region.X},{pos.Region.Y})";
            _snapshot.LocationText = $"{regionText}  X:{pos.X:0.#} Y:{pos.Y:0.#}";
        }
        catch
        {
            _snapshot.LocationText = "—";
        }
    }

    private void RefreshEconomySnapshot()
    {
        try
        {
            var player = Game.Ready ? Game.Player : null;
            if (player == null)
            {
                _rateTracker.Reset();
                _snapshot.EconomyText = "Gold —  |  EXP/h —  |  G/h —";
                return;
            }

            var expCap = Game.ReferenceManager?.GetRefLevel(player.Level)?.Exp_C ?? 0;
            var currentExp = player.Experience > 0 ? (ulong)player.Experience : 0UL;
            var safeExpCap = expCap > 0 ? (ulong)expCap : 0UL;
            var rates = _rateTracker.Sample(
                player.Name,
                player.Level,
                currentExp,
                safeExpCap,
                player.Gold,
                DateTime.UtcNow
            );
            var gold = OverlayGeometry.FormatCompactNumber(player.Gold);
            var expRate = rates.HasData ? OverlayGeometry.FormatExpRatePerHour(rates.ExpPercentPerHour) : "—";
            var goldRate = rates.HasData ? OverlayGeometry.FormatGoldRatePerHour(rates.GoldPerHour) : "—";
            _snapshot.EconomyText = $"{gold} g  |  {expRate}  |  {goldRate}";
        }
        catch
        {
            _snapshot.EconomyText = "—";
        }
    }

    private void RefreshPartySnapshot()
    {
        try
        {
            var player = Game.Ready ? Game.Player : null;
            if (player == null)
            {
                _snapshot.PartyText = "—";
                return;
            }

            var buffCount = player.State?.ActiveBuffs?.Count ?? 0;
            var hammerCount = 0;
            if (player.Inventory != null)
            {
                var hammers = WeaponDurabilityHelper.GetUsableRepairHammers(
                    player.Inventory.GetNormalPartItems().ToList(),
                    CharacterInventory.NORMAL_PART_MIN_SLOT,
                    PlayerConfig.Profile?.Inventory?.AutoUseAccordingToPurpose
                );
                hammerCount = WeaponDurabilityHelper.CountTotalAmount(hammers);
            }

            var assistantEnabled = PlayerConfig.Profile?.Training?.AssistantModeEnabled ?? false;
            var party = Game.Party;
            var masterPart = string.Empty;

            if (party != null && (party.IsInParty || assistantEnabled))
            {
                var configuredMaster = PlayerConfig.Profile?.Party?.MasterCharacterName;
                var master = !string.IsNullOrWhiteSpace(configuredMaster)
                    ? party.GetMemberByName(configuredMaster)
                    : party.Leader;

                if (master != null && !string.Equals(master.Name, player.Name, StringComparison.OrdinalIgnoreCase))
                {
                    var masterPos = master.Player != null ? master.Player.Movement.Source : master.Position;
                    var sameRegion = masterPos.Region.Id == player.Position.Region.Id;
                    var dist = sameRegion ? $"{player.Position.DistanceTo(masterPos):0.#}m" : "other map";
                    masterPart = $"{OverlayGeometry.TruncateWithEllipsis(master.Name, 12)} ({dist})  ";
                }
            }

            _snapshot.PartyText = $"{masterPart}B:{buffCount}  H:{hammerCount}";
        }
        catch
        {
            _snapshot.PartyText = "—";
        }
    }

    private void RefreshProtectionSnapshot()
    {
        try
        {
            var enabled = PlayerConfig.Profile?.Protection?.AutoRepairWeaponWithHammer ?? false;
            if (!enabled)
            {
                _snapshot.ProtectionText = "Auto-repair: Off";
                _snapshot.ProtectionWarning = false;
                return;
            }

            var player = Game.Ready ? Game.Player : null;
            if (player?.Inventory == null)
            {
                _snapshot.ProtectionText = "Auto-repair: On (—)";
                _snapshot.ProtectionWarning = false;
                return;
            }

            var weapon = player.Inventory.GetItemAt(WeaponDurabilityHelper.PrimaryWeaponSlot);
            var durability = WeaponDurabilityHelper.Calculate(weapon);
            if (!durability.IsValid)
            {
                _snapshot.ProtectionText = "Weapon dur: —";
                _snapshot.ProtectionWarning = false;
                return;
            }

            var isLow = WeaponDurabilityHelper.ShouldTriggerRepair(durability);
            _snapshot.ProtectionWarning = isLow;
            _snapshot.ProtectionText = isLow
                ? $"LOW DURABILITY {durability.DisplayPercentage:0.#}%"
                : $"Weapon dur: {durability.DisplayPercentage:0.#}%";
        }
        catch
        {
            _snapshot.ProtectionText = "—";
            _snapshot.ProtectionWarning = false;
        }
    }

    private int DrawHeader(Graphics g, OverlayPalette palette, int x, int y, int width)
    {
        var rowHeight = this.ScaleLogical(20);
        var pillText = _snapshot.StatusText ?? "Idle";
        var pillWidth = Math.Min(
            width / 2,
            (int)Math.Ceiling(g.MeasureString(pillText, _pillFont).Width) + this.ScaleLogical(14)
        );
        var pillRect = new Rectangle(x + width - pillWidth, y + this.ScaleLogical(1), pillWidth, rowHeight - 2);
        var pillColor = _snapshot.IsBotRunning ? palette.Accent : palette.MutedPill;

        using (var pillPath = CreateRoundedRectangle(pillRect, this.ScaleLogical(6)))
        using (var pillBrush = new SolidBrush(pillColor))
        using (var pillTextBrush = new SolidBrush(Color.White))
        using (var sf = CenterFormat())
        {
            g.FillPath(pillBrush, pillPath);
            g.DrawString(pillText, _pillFont, pillTextBrush, pillRect, sf);
        }

        var titleWidth = Math.Max(1, width - pillWidth - this.ScaleLogical(6));
        var title = $"{_snapshot.CharacterName}  {_snapshot.LevelText}";
        using var textBrush = new SolidBrush(palette.TextPrimary);
        using var leftSf = LeftFormat();
        g.DrawString(title, _headerFont, textBrush, new Rectangle(x, y, titleWidth, rowHeight), leftSf);

        return y + rowHeight;
    }

    private int DrawVitals(Graphics g, OverlayPalette palette, int x, int y, int width)
    {
        var barHeight = this.ScaleLogical(13);
        var gap = this.ScaleLogical(3);

        y = DrawBar(g, palette, x, y, width, barHeight, "HP", _snapshot.HpRatio, _snapshot.HpText, palette.HpBar);
        y += gap;
        y = DrawBar(g, palette, x, y, width, barHeight, "MP", _snapshot.MpRatio, _snapshot.MpText, palette.MpBar);
        y += gap;
        y = DrawBar(g, palette, x, y, width, barHeight, "EXP", _snapshot.ExpRatio, _snapshot.ExpText, palette.ExpBar);
        y += gap;
        y = DrawBar(g, palette, x, y, width, barHeight, "SP", _snapshot.SpRatio, _snapshot.SpText, palette.SpBar);
        return y;
    }

    private int DrawBar(
        Graphics g,
        OverlayPalette palette,
        int x,
        int y,
        int width,
        int height,
        string label,
        double ratio,
        string valueText,
        Color fillColor
    )
    {
        var labelWidth = this.ScaleLogical(28);
        var barRect = new Rectangle(x + labelWidth, y, Math.Max(1, width - labelWidth), height);

        using (var labelBrush = new SolidBrush(palette.TextSecondary))
        using (var leftSf = LeftFormat())
        {
            g.DrawString(label, _smallFont, labelBrush, new Rectangle(x, y, labelWidth, height), leftSf);
        }

        using (var trackPath = CreateRoundedRectangle(barRect, this.ScaleLogical(3)))
        using (var trackBrush = new SolidBrush(palette.BarTrack))
        {
            g.FillPath(trackBrush, trackPath);
        }

        var fillWidth = (int)Math.Round(barRect.Width * Math.Clamp(ratio, 0.0, 1.0));
        if (fillWidth > 1)
        {
            var fillRect = new Rectangle(barRect.X, barRect.Y, Math.Min(fillWidth, barRect.Width), barRect.Height);
            using var fillPath = CreateRoundedRectangle(fillRect, this.ScaleLogical(3));
            using var fillBrush = new SolidBrush(fillColor);
            g.FillPath(fillBrush, fillPath);
        }

        using (var valueBrush = new SolidBrush(palette.TextOnBar))
        using (var centerSf = CenterFormat())
        {
            g.DrawString(valueText ?? "—", _smallFont, valueBrush, barRect, centerSf);
        }

        return y + height;
    }

    private int DrawKeyValueRow(Graphics g, OverlayPalette palette, int x, int y, int width, string label, string value)
    {
        var rowHeight = this.ScaleLogical(16);
        var labelWidth = this.ScaleLogical(58);

        using var keyBrush = new SolidBrush(palette.TextSecondary);
        using var valBrush = new SolidBrush(palette.TextPrimary);
        using var leftSf = LeftFormat();

        g.DrawString(label, _smallFont, keyBrush, new Rectangle(x, y, labelWidth, rowHeight), leftSf);
        var valueRect = new Rectangle(x + labelWidth, y, Math.Max(1, width - labelWidth), rowHeight);
        g.DrawString(value ?? "—", _bodyFont, valBrush, valueRect, leftSf);

        return y + rowHeight;
    }

    private void DrawProtectionRow(Graphics g, OverlayPalette palette, int x, int y, int width)
    {
        var rowHeight = this.ScaleLogical(17);
        var labelWidth = this.ScaleLogical(58);
        var textColor = _snapshot.ProtectionWarning ? palette.Warning : palette.TextPrimary;

        using var keyBrush = new SolidBrush(palette.TextSecondary);
        using var valBrush = new SolidBrush(textColor);
        using var leftSf = LeftFormat();

        g.DrawString("Protect", _smallFont, keyBrush, new Rectangle(x, y, labelWidth, rowHeight), leftSf);
        var valueRect = new Rectangle(x + labelWidth, y, Math.Max(1, width - labelWidth), rowHeight);
        g.DrawString(_snapshot.ProtectionText ?? "—", _bodyFont, valBrush, valueRect, leftSf);
    }

    private static int ComputeLogicalHeight(OverlayConfig cfg)
    {
        var height = LogicalPadding * 2 + 20 + 6;
        if (cfg.ShowVitals)
            height += 13 * 4 + 3 * 3 + 5;
        if (cfg.ShowLocation)
            height += 18;
        if (cfg.ShowEconomy)
            height += 18;
        if (cfg.ShowParty)
            height += 18;
        if (cfg.ShowProtection)
            height += 17;

        return Math.Max(56, height);
    }

    private void BuildFonts()
    {
        _headerFont = new Font("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
        _bodyFont = new Font("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
        _smallFont = new Font("Segoe UI", 7.25f, FontStyle.Bold, GraphicsUnit.Point);
        _pillFont = new Font("Segoe UI", 7.25f, FontStyle.Bold, GraphicsUnit.Point);
    }

    private void UpdateRoundedRegion()
    {
        if (Width <= 0 || Height <= 0 || _lastRegionSize == Size)
            return;

        var radius = this.ScaleLogical(LogicalCornerRadius);
        using var path = CreateRoundedRectangle(new Rectangle(0, 0, Width, Height), radius);
        var oldRegion = Region;
        Region = new System.Drawing.Region(path);
        oldRegion?.Dispose();
        _lastRegionSize = Size;
    }

    private static GraphicsPath CreateRoundedRectangle(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(2, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)));
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static StringFormat LeftFormat() =>
        new()
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };

    private static StringFormat CenterFormat() =>
        new()
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };

    private static OverlayPalette ResolvePalette()
    {
        var theme = UiThemeManager.Current;
        if (theme == null)
        {
            return new OverlayPalette(
                Color.FromArgb(24, 28, 36),
                Color.FromArgb(62, 70, 86),
                Color.FromArgb(240, 244, 250),
                Color.FromArgb(160, 170, 188),
                Color.FromArgb(46, 52, 66),
                Color.FromArgb(56, 132, 244),
                Color.FromArgb(95, 106, 124),
                Color.FromArgb(214, 69, 69),
                Color.FromArgb(54, 124, 214),
                Color.FromArgb(64, 176, 108),
                Color.FromArgb(196, 146, 52),
                Color.White,
                Color.FromArgb(245, 166, 35)
            );
        }

        return new OverlayPalette(
            theme.Surface,
            theme.Border,
            theme.TextPrimary,
            theme.TextSecondary,
            theme.IsDark ? Color.FromArgb(42, 48, 60) : Color.FromArgb(218, 224, 234),
            theme.PrimaryAccent,
            Color.FromArgb(100, 110, 128),
            Color.FromArgb(206, 66, 66),
            Color.FromArgb(48, 122, 212),
            theme.Success,
            theme.Warning,
            Color.White,
            theme.Warning
        );
    }

    private sealed class OverlaySnapshot
    {
        public string CharacterName { get; set; } = "—";
        public string LevelText { get; set; } = "Lv.—";
        public string StatusText { get; set; } = "Idle";
        public bool IsBotRunning { get; set; }

        public double HpRatio { get; set; }
        public double MpRatio { get; set; }
        public double ExpRatio { get; set; }
        public double SpRatio { get; set; }
        public string HpText { get; set; } = "—";
        public string MpText { get; set; } = "—";
        public string ExpText { get; set; } = "—";
        public string SpText { get; set; } = "—";

        public string LocationText { get; set; } = "—";
        public string EconomyText { get; set; } = "—";
        public string PartyText { get; set; } = "—";
        public string ProtectionText { get; set; } = "—";
        public bool ProtectionWarning { get; set; }
    }

    private readonly record struct OverlayPalette(
        Color Background,
        Color Border,
        Color TextPrimary,
        Color TextSecondary,
        Color BarTrack,
        Color Accent,
        Color MutedPill,
        Color HpBar,
        Color MpBar,
        Color ExpBar,
        Color SpBar,
        Color TextOnBar,
        Color Warning
    );

    private static class NativeMethods
    {
        public static readonly IntPtr HwndTopMost = new(-1);

        public const int GwlExStyle = -20;
        public const int WsExTransparent = 0x00000020;
        public const int WsExToolWindow = 0x00000080;
        public const int WsExLayered = 0x00080000;
        public const int WsExNoActivate = 0x08000000;

        public const uint SwpNoSize = 0x0001;
        public const uint SwpNoMove = 0x0002;
        public const uint SwpNoActivate = 0x0010;
        public const uint SwpFrameChanged = 0x0020;
        public const uint LwaAlpha = 0x00000002;
        public const uint GwOwner = 4;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags
        );

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    }
}
