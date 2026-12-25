using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Client;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;
using RSBot.Core.UI;
using RSBot.Map.Renderer;
using RSBot.NavMeshApi.Dungeon;
using SDUI;
using SDUI.Controls;
using Region = RSBot.Core.Objects.Region;

namespace RSBot.Map.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl, IConfigurationReloadable
{
    /// <summary>
    ///     The grid size
    /// </summary>
    private const int GridSize = 3;

    /// <summary>
    ///     The Sector Image Size
    /// </summary>
    private const int SectorSize = 256;

    /// <summary>
    ///     The cached Images
    /// </summary>
    private readonly Dictionary<string, Image> _cachedImages;

    /// <summary>
    ///     The current sector graphic
    /// </summary>
    private Image _currentSectorGraphic;

    // Position used by the render path: the live player's movement source when this process
    // has a session, otherwise the edited character's position from the live-data payload
    // (Configure Character dialog in a headless manager).
    private Position _renderPosition;
    private bool _hasRenderPosition;

    /// <summary>
    ///     The X Sector identifier
    /// </summary>
    private byte _currentXSec;

    /// <summary>
    ///     The Y Sector identifier
    /// </summary>
    private byte _currentYSec;

    /// <summary>
    ///     The map points
    /// </summary>
    private Image[] _mapEntityImages;

    /// <summary>
    ///     The Zoom identifier
    /// </summary>
    private readonly float _scale = SectorSize / 192.0f;

    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private BufferedGraphics bufferedGraphics;

    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private readonly BufferedGraphicsContext bufferedGraphicsContext;

    private readonly NavMeshRenderer _navMeshRenderer;

    /// <summary>
    /// The region name
    /// </summary>
    private string _regionName;

    /// <summary>
    ///     Auxiliary variable to auto select unique
    /// </summary>
    private bool _autoSelectUnqiue = false;
    private bool _loadingSettings = false;

    /// <summary>
    ///     Auxiliary variable, so sound is only played once if unique is spotted.
    /// </summary>
    private bool _isUniqueSpotted = false;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();
        if (DesignMode)
            return;

        _cachedImages ??= new();

        EventManager.SubscribeEvent("OnEnterGame", OnEnterGame);

        mapCanvas.BackColor = Color.Black;
        bufferedGraphicsContext = BufferedGraphicsManager.Current;
        EnsureBufferedGraphics();

        Disposed += OnViewDisposed;

        // All
        comboViewType.SelectedIndex = 6;
        checkEnableCollisions.Checked = Kernel.EnableCollisionDetection;
        tabNavMeshViewer.Visible = Kernel.Debug;

        if (Kernel.Debug)
        {
            _navMeshRenderer = new NavMeshRenderer() { Dock = DockStyle.Fill };

            panelNavMeshRendererCanvas.Controls.Add(_navMeshRenderer);
            labelSectorInfo.Visible = true;
        }

        panel1.Resize += (_, _) => LayoutSidePanel();
        label3.TextChanged += (_, _) => LayoutSidePanel();
        HandleCreated += (_, _) => LayoutSidePanel();
        DpiChangedAfterParent += (_, _) => LayoutSidePanel();
        LayoutSidePanel();
    }

    private void LayoutSidePanel()
    {
        if (IsDisposed || panel1 == null || lvMonster == null || label3 == null)
            return;

        var padX = this.ScaleLogical(16);
        var bottomPad = this.ScaleLogical(12);
        var cbH = this.ScaleLogical(24);
        var cbGap = this.ScaleLogical(2);
        var innerW = Math.Max(this.ScaleLogical(180), panel1.ClientSize.Width - padX * 2);

        label3.AutoSize = false;
        label3.MaximumSize = Size.Empty;
        var noteH = MeasureWrappedLabelHeight(label3, innerW);

        var minListH = this.ScaleLogical(80);
        var listGap = this.ScaleLogical(8);
        var noteGap = this.ScaleLogical(4);
        var minNoteTop = panel3.Bottom + minListH + listGap + cbH * 2 + cbGap + noteGap;
        var noteTop = Math.Max(minNoteTop, panel1.ClientSize.Height - bottomPad - noteH);
        label3.Bounds = new Rectangle(padX, noteTop, innerW, noteH);

        checkBoxAutoSelectUniques.AutoSize = false;
        var uniqueTop = noteTop - noteGap - cbH;
        checkBoxAutoSelectUniques.Bounds = new Rectangle(padX, uniqueTop, innerW, cbH);

        checkEnableCollisions.AutoSize = false;
        var collisionTop = uniqueTop - cbGap - cbH;
        checkEnableCollisions.Bounds = new Rectangle(padX, collisionTop, innerW, cbH);

        var listBottom = collisionTop - listGap;
        lvMonster.Height = Math.Max(minListH, listBottom - panel3.Bottom);
    }

    private int MeasureWrappedLabelHeight(Control label, int width)
    {
        var text = label.Text ?? string.Empty;
        var font = label.Font;
        var minH = this.ScaleLogical(60);
        if (string.IsNullOrEmpty(text))
            return minH;

        var flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
        var gdiHeight = TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), flags).Height;

        var gdiPlusHeight = 0;
        if (label.IsHandleCreated)
        {
            using var g = label.CreateGraphics();
            using var sf = new StringFormat();
            gdiPlusHeight = (int)Math.Ceiling(g.MeasureString(text, font, new SizeF(width, 10000f), sf).Height);
        }

        var measured = Math.Max(gdiHeight, gdiPlusHeight > 0 ? gdiPlusHeight : (int)Math.Ceiling(gdiHeight * 1.25f));
        return Math.Max(minH, measured + this.ScaleLogical(10));
    }

    private void ClearCachedImages()
    {
        foreach (var image in _cachedImages.Values)
            image?.Dispose();

        _cachedImages.Clear();
    }

    private void OnViewDisposed(object sender, EventArgs e)
    {
        ClearCachedImages();

        _currentSectorGraphic?.Dispose();
        _currentSectorGraphic = null;

        if (_mapEntityImages != null)
        {
            foreach (var image in _mapEntityImages)
                image?.Dispose();

            _mapEntityImages = null;
        }

        bufferedGraphics?.Dispose();
        bufferedGraphics = null;
    }

    #region Core Handlers

    private void OnEnterGame()
    {
        this.SafeUi(() =>
        {
            ClearCachedImages();
            _mapEntityImages = null;
            EnsureEntityImages();
        });
    }

    /// <summary>
    ///     Loads the entity marker images from the media PK2 on first use, so the map can
    ///     render in a headless manager where no login event ever fired. Missing archives or
    ///     files degrade to drawn stand-ins instead of silently losing the player arrow.
    /// </summary>
    private void EnsureEntityImages()
    {
        if (_mapEntityImages != null)
            return;

        var colors = new[]
        {
            Color.White,
            Color.LimeGreen,
            Color.Gold,
            Color.DeepSkyBlue,
            Color.OrangeRed,
            Color.MediumPurple,
            Color.Cyan,
            Color.MediumPurple,
        };

        try
        {
            if (Game.MediaPk2 == null)
                Game.InitializeArchiveFiles();

            if (Game.MediaPk2 != null)
            {
                var files = new[]
                {
                    "interface\\minimap\\mm_sign_character.ddj",
                    "interface\\minimap\\mm_sign_animal.ddj",
                    "interface\\minimap\\mm_sign_npc.ddj",
                    "interface\\minimap\\mm_sign_otherplayer.ddj",
                    "interface\\minimap\\mm_sign_monster.ddj",
                    "interface\\minimap\\mm_sign_unique.ddj",
                    "interface\\minimap\\mm_sign_party.ddj",
                    "interface\\minimap\\mm_sign_unique.ddj",
                };

                var images = new Image[files.Length];
                for (var i = 0; i < files.Length; i++)
                {
                    images[i] = Game.MediaPk2.TryGetFile(files[i], out var file)
                        ? file.ToImage()
                        : CreateMarkerFallback(colors[i]);
                }

                _mapEntityImages = images;
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"[Map] Unable to load entity marker images: {ex.Message}");
        }

        // Never leave the array null: DrawPointAt silently skips every draw when it is
        // null, which would hide the player arrow and all markers for the whole session.
        var fallbacks = new Image[colors.Length];
        for (var i = 0; i < colors.Length; i++)
            fallbacks[i] = CreateMarkerFallback(colors[i]);
        _mapEntityImages = fallbacks;
    }

    /// <summary>
    ///     Draws a simple marker stand-in when the media archive lacks a minimap sign file,
    ///     so the player arrow and entity markers still render instead of disappearing.
    /// </summary>
    private static Image CreateMarkerFallback(Color color)
    {
        var bitmap = new Bitmap(12, 12);
        using var gfx = Graphics.FromImage(bitmap);
        using var brush = new SolidBrush(color);
        using var pen = new Pen(Color.Black, 1);
        gfx.SmoothingMode = SmoothingMode.AntiAlias;
        gfx.FillEllipse(brush, 1, 1, 10, 10);
        gfx.DrawEllipse(pen, 1, 1, 10, 10);
        return bitmap;
    }

    /// <summary>
    ///     Resolves the position the map renders around: the live player's movement source
    ///     when this process has a session, otherwise the edited character's position from
    ///     the live-data snapshot published by the Configure Character dialog.
    /// </summary>
    private static bool TryGetCurrentPosition(out Position position)
    {
        // The local session may only serve this view when it belongs to the character being
        // edited; otherwise the edited character's snapshot is the only honest source.
        if (LiveDataHub.CanUseLocalSession && Game.Player != null)
        {
            position = Game.Player.Movement.Source;
            return true;
        }

        var live = LiveDataHub.Current;
        if (PlayerConfig.IsScopeActive && live is { HasLiveSession: true })
        {
            position = new Position
            {
                Region = new Region(live.RegionId),
                XOffset = live.PosXOffset,
                YOffset = live.PosYOffset,
                ZOffset = live.PosZ,
            };
            return true;
        }

        position = default;
        return false;
    }

    #endregion Core Handlers

    /// <summary>
    ///     Adds the grid item.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="type">The type.</param>
    /// <param name="level">The level.</param>
    /// <param name="position"></param>
    private void AddGridItem(string name, string type, byte level, Position position)
    {
        lvMonster.SafeUi(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
                name = LanguageManager.GetLang("NoName");

            var item = new ListViewItem(name);
            item.SubItems.Add(type);
            item.SubItems.Add(level.ToString());
            item.SubItems.Add(position.ToString());
            lvMonster.Items.Add(item);
        });
    }

    /// <summary>
    ///     Draws the point at.
    /// </summary>
    private void DrawPointAt(Graphics gfx, Position position, int entityIndex)
    {
        // Distance to the player requires a live player; offline the marker is always drawn.
        var distanceToPosition = Game.Player != null ? position.DistanceToPlayer() : 0d;
        if (distanceToPosition > 150)
            return;

        try
        {
            if (_mapEntityImages == null)
                return;

            var x = GetMapX(position);
            var y = GetMapY(position);

            using var img = (Image)_mapEntityImages[entityIndex].Clone();

            if (entityIndex == 0)
            {
                // The facing angle only exists with a live movement state; without one the
                // marker is drawn unrotated rather than with a fabricated orientation.
                var angle = Game.Player != null ? Geometry.RadianToDegree(Game.Player.Movement.Angle) : 0f;
                using var rotated = RotateImage(img, angle);
                gfx.DrawImage(rotated, x - img.Width / 2, y - img.Height / 2);
            }
            else
            {
                gfx.DrawImage(img, x - img.Width / 2, y - img.Height / 2);
            }
        }
        catch { }
    }

    private void DrawRectangleAt(Graphics gfx, Position position, Brush brush, Size size, string label = "")
    {
        var distanceToPosition = position.DistanceToPlayer();
        if (distanceToPosition > 150)
            return;

        try
        {
            var x = GetMapX(position);
            var y = GetMapY(position);

            if (!string.IsNullOrEmpty(label))
                gfx.DrawString(label, Font, brush, x + size.Width, y - size.Width / 2);

            gfx.FillRectangle(brush, new RectangleF(new PointF(x, y), size));
        }
        catch { }
    }

    private void DrawLineAt(Graphics gfx, Position source, Position destination, Pen color)
    {
        var distanceToPositionA = source.DistanceToPlayer();
        var distanceToPositionB = destination.DistanceToPlayer();
        if (distanceToPositionA > 150 || distanceToPositionB > 150)
            return;

        var srcX = GetMapX(source);
        var srcY = GetMapY(source);
        var destinationX = GetMapX(destination);
        var destinationY = GetMapY(destination);

        gfx.DrawLine(color, srcX, srcY, destinationX, destinationY);
    }

    private void DrawCircleAt(Graphics gfx, Position position, Color color, int diameter)
    {
        var distanceToPosition = position.DistanceToPlayer();
        if (distanceToPosition > 150)
            return;

        try
        {
            var x = GetMapX(position);
            var y = GetMapY(position);

            using var brush = new SolidBrush(color);
            using var pen = new Pen(color);

            var diameterF = diameter * _scale;
            var point = new PointF(x - diameterF / 2, y - diameterF / 2);

            gfx.FillEllipse(brush, new RectangleF(point, new SizeF(diameterF, diameterF)));
            gfx.DrawEllipse(pen, new RectangleF(point, new SizeF(diameterF, diameterF)));
        }
        catch { }
    }

    /// <summary>
    ///     Fills the grid.
    /// </summary>
    private void PopulateMapAndGrid(Graphics graphics)
    {
        // Spawn data belongs to this process's own session: while the dialog edits a
        // different character, the grid and entity markers are served from the live-data
        // snapshot (captured over IPC) instead of this process's spawns.
        if (!LiveDataHub.CanUseLocalSession)
        {
            PopulateMapAndGridFromSnapshot(graphics);
            return;
        }

        int topIndex = lvMonster.TopItem?.Index ?? 0;
        int selectedIndex = lvMonster.SelectedIndices.Count > 0 ? lvMonster.SelectedIndices[0] : -1;

        lvMonster.BeginUpdate();
        lvMonster.Items.Clear();

        try
        {
            if (Game.Player != null && Game.Player.Movement.HasDestination)
            {
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                using var pen = new Pen(Color.BlanchedAlmond, 1);
                pen.DashStyle = DashStyle.Dot;
                DrawLineAt(graphics, Game.Player.Movement.Source, Game.Player.Movement.Destination, pen);

                DrawCircleAt(graphics, Game.Player.Movement.Destination, Color.PaleGreen, 4);
                graphics.SmoothingMode = SmoothingMode.HighSpeed;
            }

            //Draw walk script
            if (ScriptManager.Running)
            {
                var walkScript = ScriptManager.GetWalkScript();
                for (var i = 0; i < walkScript.Count; i++)
                {
                    var nextPosition = walkScript[i];

                    DrawLineAt(graphics, i != 0 ? walkScript[i - 1] : nextPosition, nextPosition, Pens.LightBlue);
                    DrawCircleAt(graphics, nextPosition, ColorScheme.AccentColor.Alpha(150), 4);
                }
            }

            if (Kernel.Bot?.Running == true)
            {
                var position = Kernel.Bot.Botbase.Area.Position;
                var radius = Kernel.Bot.Botbase.Area.Radius;

                DrawCircleAt(graphics, position, Color.DarkRed.Alpha(100), radius * 2);
                DrawCircleAt(graphics, position, Color.LawnGreen.Alpha(50), radius);
            }

            if (comboViewType.SelectedIndex == 0 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedMonster>(out var monsters))
                    foreach (var entry in monsters)
                    {
                        AddGridItem(
                            entry.Record.GetRealName(),
                            entry.Rarity.GetName(),
                            entry.Record.Level,
                            entry.Movement.Source
                        );

                        if (Game.SelectedEntity?.UniqueId == entry.UniqueId)
                            DrawCircleAt(graphics, entry.Position, Color.Wheat.Alpha(100), 6);

                        if (entry.Rarity == MonsterRarity.Unique || entry.Rarity == MonsterRarity.Unique2)
                            DrawPointAt(graphics, entry.Position, 5);
                        else
                            DrawPointAt(graphics, entry.Position, 4);
                    }

            if (comboViewType.SelectedIndex == 4 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedCos>(out var coses))
                    foreach (var entry in coses)
                        // Avoid painting vehicles from main player
                        if (Game.Player.Vehicle?.UniqueId != entry.UniqueId)
                        {
                            AddGridItem(
                                entry.Name,
                                entry.Record?.GetRealName(),
                                entry.Record.Level,
                                entry.Movement.Source
                            );
                            DrawPointAt(graphics, entry.Movement.Source, 1);
                        }

            if (comboViewType.SelectedIndex == 2 || comboViewType.SelectedIndex == 6)
                if (Game.Party != null && Game.Party.Members != null)
                    foreach (var member in Game.Party.Members.ToArray())
                    {
                        if (Game.Player.Position.DistanceTo(member.Position) > 50)
                            continue;

                        if (member.Name == Game.Player.Name)
                            continue;

                        DrawPointAt(graphics, member.Position, 6);
                        AddGridItem(member.Name, "Party Member", member.Level, member.Position);
                    }

            if (comboViewType.SelectedIndex == 1 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedPlayer>(out var players))
                    foreach (var entry in players)
                    {
                        if (
                            Game.Party != null
                            && Game.Party.Members != null
                            && Game.Party.GetMemberByName(entry.Name) != null
                        )
                            continue;

                        AddGridItem(entry.Name, "Player", 0, entry.Movement.Source);
                        DrawPointAt(graphics, entry.Movement.Source, 3);
                    }

            if (comboViewType.SelectedIndex == 3 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedNpcNpc>(out var npcs))
                    foreach (var entry in npcs)
                    {
                        AddGridItem(
                            entry.Record.GetRealName(),
                            entry.UniqueId.ToString(),
                            entry.Record.Level,
                            entry.Movement.Source
                        );
                        DrawPointAt(graphics, entry.Movement.Source, 2);
                    }

            if (comboViewType.SelectedIndex == 5 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedPortal>(out var portals))
                    foreach (var entry in portals)
                    {
                        AddGridItem(entry.Record.GetRealName(), "Teleport", 0, entry.Movement.Source);
                        DrawPointAt(graphics, entry.Movement.Source, 7);
                    }
        }
        catch (Exception ex)
        {
            Log.Debug($"[Map] Render error: {ex.Message}");
        }

        lvMonster.EndUpdate();

        if (lvMonster.Items.Count > 0)
        {
            if (topIndex < lvMonster.Items.Count)
                lvMonster.TopItem = lvMonster.Items[topIndex];

            if (selectedIndex >= 0 && selectedIndex < lvMonster.Items.Count)
                lvMonster.Items[selectedIndex].Selected = true;
        }
    }

    /// <summary>
    ///     Fills the grid and entity markers from the edited character's live-data snapshot
    ///     while this process has no session of its own (Configure dialog in a headless
    ///     manager). Filter and marker choices mirror the live spawn loops above.
    /// </summary>
    private void PopulateMapAndGridFromSnapshot(Graphics graphics)
    {
        var live = LiveDataHub.Current;

        int topIndex = lvMonster.TopItem?.Index ?? 0;
        int selectedIndex = lvMonster.SelectedIndices.Count > 0 ? lvMonster.SelectedIndices[0] : -1;

        lvMonster.BeginUpdate();
        lvMonster.Items.Clear();

        try
        {
            if (!PlayerConfig.IsScopeActive || live is not { HasLiveSession: true })
                return;

            // Rows mirror the live map path, which lists every spawn regardless of range;
            // markers keep the live 150-unit range check against this character's own
            // snapshot position (this process has no local player to measure from).
            var snapshotPlayer = new Position
            {
                Region = new Region(live.RegionId),
                XOffset = live.PosXOffset,
                YOffset = live.PosYOffset,
                ZOffset = live.PosZ,
            };

            var view = comboViewType.SelectedIndex;
            var entities = live.MapEntities;
            if (entities == null)
                return;

            foreach (var entity in entities)
            {
                try
                {
                    if (!IsSnapshotKindVisible(view, entity.Kind))
                        continue;

                    var position = new Position(
                        new Region(entity.RegionId),
                        entity.XOffset,
                        entity.YOffset,
                        entity.ZOffset
                    );
                    AddGridItem(entity.Name, entity.TypeLabel, entity.Level, position);

                    if (snapshotPlayer.DistanceTo(position) <= 150f)
                        DrawPointAt(graphics, position, SnapshotMarkerIndex(entity.Kind));
                }
                catch (Exception ex)
                {
                    Log.Debug($"[Map] Snapshot entity skipped: {ex.Message}");
                }
            }
        }
        finally
        {
            lvMonster.EndUpdate();

            if (lvMonster.Items.Count > 0)
            {
                if (topIndex < lvMonster.Items.Count)
                    lvMonster.TopItem = lvMonster.Items[topIndex];

                if (selectedIndex >= 0 && selectedIndex < lvMonster.Items.Count)
                    lvMonster.Items[selectedIndex].Selected = true;
            }
        }
    }

    /// <summary>
    ///     Maps the combo view filter (Monsters/Players/Party/NPCs/COS/Portals/All) onto the
    ///     snapshot entity kinds, mirroring the live render loops.
    /// </summary>
    private static bool IsSnapshotKindVisible(int view, IpcMapEntityKind kind) =>
        view switch
        {
            0 => kind is IpcMapEntityKind.Monster or IpcMapEntityKind.Unique,
            1 => kind == IpcMapEntityKind.Player,
            2 => kind == IpcMapEntityKind.Party,
            3 => kind == IpcMapEntityKind.Npc,
            4 => kind == IpcMapEntityKind.Cos,
            5 => kind == IpcMapEntityKind.Portal,
            _ => true,
        };

    /// <summary>
    ///     Maps a snapshot entity kind onto the shared minimap marker index used by the live
    ///     render path.
    /// </summary>
    private static int SnapshotMarkerIndex(IpcMapEntityKind kind) =>
        kind switch
        {
            IpcMapEntityKind.Monster => 4,
            IpcMapEntityKind.Unique => 5,
            IpcMapEntityKind.Player => 3,
            IpcMapEntityKind.Npc => 2,
            IpcMapEntityKind.Cos => 1,
            IpcMapEntityKind.Party => 6,
            _ => 7,
        };

    private Image LoadSectorImage(string sectorImgName)
    {
        if (_cachedImages.ContainsKey(sectorImgName))
            return (Image)_cachedImages[sectorImgName].Clone();

        if (Game.MediaPk2.FileExists(sectorImgName) && Game.MediaPk2.TryGetFile(sectorImgName, out var file))
        {
            var img = file.ToImage();
            _cachedImages.Add(sectorImgName, img);

            return (Image)img.Clone();
        }

        return new Bitmap(SectorSize, SectorSize);
    }

    private bool EnsureBufferedGraphics()
    {
        if (IsDisposed || mapCanvas == null || mapCanvas.IsDisposed || !mapCanvas.IsHandleCreated)
            return false;

        var size = mapCanvas.ClientSize;
        if (size.Width <= 0 || size.Height <= 0)
            return false;

        if (
            bufferedGraphicsContext.MaximumBuffer.Width < size.Width
            || bufferedGraphicsContext.MaximumBuffer.Height < size.Height
        )
        {
            bufferedGraphicsContext.MaximumBuffer = new Size(size.Width + 1, size.Height + 1);
        }

        if (
            bufferedGraphics == null
            || bufferedGraphics.Graphics.VisibleClipBounds.Width != size.Width
            || bufferedGraphics.Graphics.VisibleClipBounds.Height != size.Height
        )
        {
            bufferedGraphics?.Dispose();
            using var canvasGraphics = mapCanvas.CreateGraphics();
            bufferedGraphics = bufferedGraphicsContext.Allocate(canvasGraphics, new Rectangle(Point.Empty, size));
            bufferedGraphics.Graphics.Clear(Color.Black);
        }

        return bufferedGraphics != null;
    }

    /// <summary>
    ///     Redraw the map image
    /// </summary>
    private void RedrawMap()
    {
        if (!EnsureBufferedGraphics() || !_hasRenderPosition)
            return;

        // Set layer path & sectors
        var p = _renderPosition;

        var tempX = p.Region.X;
        var tempY = p.Region.Y;

        if (p.Region.IsDungeon)
        {
            tempX = p.GetSectorFromOffset(p.XOffset);
            tempY = p.GetSectorFromOffset(p.YOffset);
        }

        if (tempX == _currentXSec && tempY == _currentYSec)
            return;

        _currentXSec = tempX;
        _currentYSec = tempY;

        if (_cachedImages.Count >= 25)
            ClearCachedImages();

        try
        {
            _currentSectorGraphic?.Dispose();
            _currentSectorGraphic = new Bitmap(SectorSize * 3, SectorSize * 3, PixelFormat.Format32bppArgb);

            using var gfx = Graphics.FromImage(_currentSectorGraphic);
            gfx.InterpolationMode = InterpolationMode.Bicubic;

            var floorName = string.Empty;
            var dungeonName = string.Empty;
            if (p.Region.IsDungeon)
            {
                if (!p.TryGetNavMeshTransform(out var pTransform))
                    return;

                if (pTransform.Instance is not NavMeshInstBlock dungeonBlock)
                    return;

                if (dungeonBlock.Parent is not NavMeshDungeon dungeon)
                    return;

                floorName = dungeon.FloorStringIDs[dungeonBlock.FloorIndex]; //e.g "DH_A01_FLOOR01"
                var roomName = dungeon.RoomStringIDs[dungeonBlock.RoomIndex];
                var roomNameTranslated = Game.ReferenceManager.GetTranslation(roomName);

                _regionName = roomNameTranslated;
                dungeonName = RegionInfoManager.GetDungeonName(p.Region);
            }
            else
                _regionName = Game.ReferenceManager.GetTranslation(p.Region.ToString());

            for (byte x = 0; x < GridSize; x++)
            {
                for (byte z = 0; z < GridSize; z++)
                {
                    var xSector = (byte)(_currentXSec + x - 1);
                    var ySector = (byte)(_currentYSec + z - 1);

                    var sectorImgName = GetMinimapFileName(new Region(xSector, ySector), dungeonName, floorName);
                    using var bitmap = LoadSectorImage(sectorImgName);
                    var pos = new Point(bitmap.Width * x, bitmap.Height * (GridSize - 1 - z));

                    gfx.DrawImage(bitmap, pos);

                    if (Kernel.Debug)
                    {
                        using var pen = new Pen(Color.Black);
                        pen.DashStyle = DashStyle.Dot;
                        gfx.DrawRectangle(pen, new Rectangle(pos, new Size(SectorSize, SectorSize)));
                    }
                }
            }
        }
        catch (Exception e)
        {
            Log.Warn($"Error in minimap: {e.Message}");
        }
    }

    private string GetMinimapFileName(Region region, string dungeonName, string floorName)
    {
        if (!string.IsNullOrWhiteSpace(dungeonName) && !string.IsNullOrWhiteSpace(floorName))
        {
            return $"minimap_d\\{dungeonName}\\{floorName}_{region.X}x{region.Y}.ddj";
        }

        return $"minimap\\{region.X}x{region.Y}.ddj";
    }

    private Bitmap RotateImage(Image image, float angle)
    {
        var sizedBitmap = new Bitmap(image.Width + 1, image.Height + 1);

        using (var matrix = new Matrix())
        {
            matrix.RotateAt(angle, new PointF(sizedBitmap.Width / 2, sizedBitmap.Height / 2));

            // Some decoders report a zero resolution, which makes SetResolution throw and
            // would silently swallow the marker draw that follows this rotation.
            if (image.HorizontalResolution > 0 && image.VerticalResolution > 0)
                sizedBitmap.SetResolution(image.HorizontalResolution, image.VerticalResolution);

            using (var graphics = Graphics.FromImage(sizedBitmap))
            {
                graphics.Transform = matrix;
                graphics.InterpolationMode = InterpolationMode.Bicubic;
                graphics.DrawImage(image, 1, 1);
            }
        }

        sizedBitmap.RotateFlip(RotateFlipType.RotateNoneFlipY);

        return sizedBitmap;
    }

    private void DrawObjects(Graphics graphics)
    {
        if (_currentSectorGraphic != null && _hasRenderPosition)
        {
            graphics.InterpolationMode = InterpolationMode.Bicubic;
            graphics.SmoothingMode = SmoothingMode.HighSpeed;
            graphics.PixelOffsetMode = PixelOffsetMode.HighSpeed;
            graphics.CompositingQuality = CompositingQuality.HighSpeed;

            PointF point = new()
            {
                X = mapCanvas.Width / 2f - SectorSize - _renderPosition.XSectorOffset / 10f * _scale,
                Y = mapCanvas.Height / 2f - SectorSize * 2f + _renderPosition.YSectorOffset / 10f * _scale,
            };

            graphics.DrawImage(_currentSectorGraphic, point);

            // The player arrow must survive any grid/snapshot failure: without this
            // isolation an exception here aborts the tick before the arrow is drawn.
            try
            {
                PopulateMapAndGrid(graphics);
            }
            catch (Exception ex)
            {
                Log.Debug($"[Map] Grid populate failed: {ex.Message}");
            }

            DrawPointAt(graphics, _renderPosition, 0);
        }
    }

    private void trmInterval_Tick(object sender, EventArgs e)
    {
        if (!Visible)
            return;

        _hasRenderPosition = TryGetCurrentPosition(out _renderPosition);
        if (!_hasRenderPosition)
            return;

        if (Kernel.Debug)
        {
            labelSectorInfo.Text = $"{_renderPosition.Region} ({_renderPosition.Region.X}x{_renderPosition.Region.Y})";

            if (
                Kernel.EnableCollisionDetection
                && LiveDataHub.CanUseLocalSession
                && Game.Player != null
                && Game.Player.Position.TryGetNavMeshTransform(out var playerTransform)
            )
                _navMeshRenderer?.Update(playerTransform);
        }

        if (!EnsureBufferedGraphics())
            return;

        EnsureEntityImages();

        bufferedGraphics.Graphics.Clear(Color.Black);
        RedrawMap();
        DrawObjects(bufferedGraphics.Graphics);

        var font = UiDesignTokens.GetFont(UiFontRole.BodyBold);

        var text = _renderPosition.ToString();
        var measuredText = bufferedGraphics.Graphics.MeasureString(text, font);

        var x = mapCanvas.Width - measuredText.Width;

        bufferedGraphics.Graphics.DrawString(_regionName, font, Brushes.Black, 12, 7);
        bufferedGraphics.Graphics.DrawString(_regionName, font, Brushes.White, 10, 5);

        bufferedGraphics.Graphics.DrawString(text, font, Brushes.Black, x - 8, 21 - measuredText.Height / 2);
        bufferedGraphics.Graphics.DrawString(text, font, Brushes.White, x - 10, 20 - measuredText.Height / 2);

        mapCanvas.Invalidate();
    }

    private float GetMapX(Position gamePosition)
    {
        return mapCanvas.Width / 2f + (gamePosition.X - _renderPosition.X) * _scale;
    }

    private float GetMapY(Position gamePosition)
    {
        return mapCanvas.Height / 2f + (gamePosition.Y - _renderPosition.Y) * _scale * -1.0f;
    }

    private void mapCanvas_MouseClick(object sender, MouseEventArgs e)
    {
        if (LiveDataHub.CanUseLocalSession)
        {
            if (!Game.Ready || Game.Player == null)
                return;

            var position = Game.Player.Movement.Source;
            position.XOffset =
                Game.Player.Movement.Source.XOffset + (mapCanvas.Width / 2f - e.X) / SectorSize * 192f * 10 * -1f;
            position.YOffset =
                Game.Player.Movement.Source.YOffset + (mapCanvas.Height / 2f - e.Y) / SectorSize * 192f * 10;

            Game.Player.MoveTo(position, false);
            return;
        }

        // Headless manager: forward the click to the edited character's own instance so the
        // move happens on the session that owns the character being configured.
        if (!PlayerConfig.IsScopeActive || LiveDataHub.MoveToRequester == null || !_hasRenderPosition)
            return;

        var target = _renderPosition;
        target.XOffset = _renderPosition.XOffset + (mapCanvas.Width / 2f - e.X) / SectorSize * 192f * 10 * -1f;
        target.YOffset = _renderPosition.YOffset + (mapCanvas.Height / 2f - e.Y) / SectorSize * 192f * 10;

        _ = LiveDataHub.MoveToRequester(
            new IpcMoveToPayload
            {
                RegionId = _renderPosition.Region.Id,
                XOffset = target.XOffset,
                YOffset = target.YOffset,
                ZOffset = _renderPosition.ZOffset,
            }
        );
    }

    private void checkEnableCollisions_CheckedChanged(object sender, EventArgs e)
    {
        if (_loadingSettings)
            return;

        // Persisted per character; the process-global toggle only follows outside an
        // editing scope so configuring one character never changes another's live behavior.
        PlayerConfig.Profile.EnableCollisionDetection = checkEnableCollisions.Checked;
        PlayerConfig.Save();

        if (!PlayerConfig.IsScopeActive)
            Kernel.EnableCollisionDetection = checkEnableCollisions.Checked;
    }

    /// <summary>
    ///     Re-reads the map configuration into this view (Configure Character dialog).
    /// </summary>
    public void ReloadFromConfiguration()
    {
        Main_Load(this, EventArgs.Empty);

        // Re-render immediately with the edited character's position when visible (the
        // 150 ms timer would otherwise show the previous frame until its next tick).
        if (Visible)
            trmInterval_Tick(this, EventArgs.Empty);
    }

    /// <summary>
    ///     Occurs before Main form is displayed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Main_Load(object sender, EventArgs e)
    {
        _loadingSettings = true;
        try
        {
            _autoSelectUnqiue = PlayerConfig.Profile.AutoSelectUniqueOnMap;
            checkBoxAutoSelectUniques.Checked = _autoSelectUnqiue;

            // Per-character collision preference; falls back to the process-global setting
            // when this character never overrode it in the Configure Character dialog.
            checkEnableCollisions.Checked = PlayerConfig.IsScopeActive
                ? PlayerConfig.Profile.EnableCollisionDetection ?? Kernel.EnableCollisionDetection
                : Kernel.EnableCollisionDetection;
        }
        finally
        {
            _loadingSettings = false;
        }

        checkBoxAutoSelectUniques.Enabled = Game.Player != null;
        timerUniqueChecker.Enabled = _autoSelectUnqiue && Game.Player != null && LiveDataHub.CanUseLocalSession;
        LayoutSidePanel();
    }

    private void btnNvmResetToPlayer_Click(object sender, EventArgs e)
    {
        if (Game.Player != null && Game.Player.Position.TryGetNavMeshTransform(out var playerTransform))
            _navMeshRenderer?.Update(playerTransform);
    }

    private void tabMinimap_Paint(object sender, PaintEventArgs e)
    {
        if (bufferedGraphics == null)
        {
            e.Graphics.Clear(Color.Black);
            return;
        }

        bufferedGraphics.Render(e.Graphics);
    }

    /// <summary>
    ///     Initialize all objects for uniques.
    /// </summary>
    public void InitUniqueObjects()
    {
        _autoSelectUnqiue = PlayerConfig.Profile.AutoSelectUniqueOnMap;

        checkBoxAutoSelectUniques.Enabled = true;
        timerUniqueChecker.Enabled = _autoSelectUnqiue && Game.Player != null && LiveDataHub.CanUseLocalSession;
    }

    /// <summary>
    /// Auto select uniuqe
    /// </summary>
    private void checkBoxAutoSelectUniques_CheckedChanged(object sender, EventArgs e)
    {
        PlayerConfig.Profile.AutoSelectUniqueOnMap = checkBoxAutoSelectUniques.Checked;
        PlayerConfig.Save();
        _autoSelectUnqiue = checkBoxAutoSelectUniques.Checked;

        timerUniqueChecker.Enabled = _autoSelectUnqiue && Game.Player != null && LiveDataHub.CanUseLocalSession;
    }

    /// <summary>
    /// Ticker Event for auto select unique
    /// </summary>
    private void timerUniqueChecker_Tick(object sender, EventArgs e)
    {
        if (Game.Player == null)
            return;

        if (!_autoSelectUnqiue)
            return;

        if (Kernel.Bot.Running)
            return;

        // Check if Unique is on map.
        if (SpawnManager.TryGetEntities<SpawnedMonster>(out var monsters))
        {
            bool atleastOneUnqiueFound = false;

            foreach (var entry in monsters)
            {
                if ((entry.Rarity == MonsterRarity.Unique || entry.Rarity == MonsterRarity.Unique2))
                {
                    // Check if unique was already discovered.
                    // If yes => dont play sound again.
                    if (false == _isUniqueSpotted)
                    {
                        _isUniqueSpotted = true;

                        Game.Player.NotificationSounds?.PlayUniqueInRange();
                    }

                    atleastOneUnqiueFound = true;
                }
            }

            // If no unique was discovered, reset
            // _uniqueSpotted, so sound can play
            // again if unique is in sight again.
            if (!atleastOneUnqiueFound)
            {
                _isUniqueSpotted = false;
            }
        }
        else
        {
            _isUniqueSpotted = false;
        }

        if (
            Game.SelectedEntity?.Record.Rarity == ObjectRarity.ClassD
            || Game.SelectedEntity?.Record.Rarity == ObjectRarity.ClassI
        )
            return;

        if (
            SpawnManager.TryGetEntity<SpawnedMonster>(
                p => p.Record.Rarity == ObjectRarity.ClassD || p.Record.Rarity == ObjectRarity.ClassI,
                out var uniqueEntity
            )
        )
            uniqueEntity.TrySelect();
    }
}
