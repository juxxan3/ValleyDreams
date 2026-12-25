using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.UI;

namespace ValleyDreams.Services
{
    /// <summary>
    /// Ghost Blueprint renderer (v1.3.0 Part 2). World overlay plus a compact touch-friendly HUD bar.
    /// Draw paths only read precomputed data: no LINQ, no text measuring, no allocations, no offscreen targets.
    /// Colors, rectangles and strings are rebuilt in RebuildColors() / RebuildHudLayout() when the cache changes.
    /// </summary>
    public sealed class DreamBlueprintRenderer
    {
        private const int Margin = 128; // 2 tiles of culling margin
        private const int BarPad = 10;
        private const int ButtonH = 42;
        private const int ButtonGap = 6;

        private static readonly Color PendingBase = new(155, 225, 255);
        private static readonly Color BlockedBase = new(255, 130, 130);
        private static readonly Color MissingBase = new(255, 196, 92);
        private static readonly Color WaterBase = new(70, 150, 235);
        private static readonly Color GroundBase = new(196, 150, 82);
        private static readonly Color CliffBase = new(150, 150, 160);

        private readonly IModHelper _helper;
        private readonly DreamBlueprintService _service;
        private readonly FreeDecorService _freeDecor;
        private readonly DreamTourManager _tour;
        private readonly Func<DreamConfig> _getConfig;
        private readonly Action _openMaterialsMenu;

        // Precomputed colors (RebuildColors)
        private int _colorVersion = -1;
        private Color _pendingTint;
        private Color _blockedTint;
        private Color _pendingFill;
        private Color _blockedFill;
        private Color _pendingEdge;
        private Color _blockedEdge;
        private Color _missingEdge;
        private Color _waterEdge;
        private Color _groundEdge;
        private Color _cliffEdge;
        private Color _doorColor;

        // Reusable struct scratch values: mutated in draw, never allocated
        private Rectangle _r;
        private Vector2 _v;

        // HUD layout (RebuildHudLayout)
        private int _hudVersion = -1;
        private int _hudViewportW = -1;
        private int _hudViewportH = -1;
        private bool _hudCompact;
        private int _hudDecorBottom;
        private bool _hudVisible;
        private Rectangle _barRect;
        private Rectangle _progressTrack;
        private Rectangle _progressFill;
        private string _titleText = string.Empty;
        private Vector2 _titlePos;
        private string _progressText = string.Empty;
        private Vector2 _progressPos;
        private string _layerText = string.Empty;
        private Vector2 _layerPos;
        private readonly Rectangle[] _buttonRects = new Rectangle[4];
        private readonly string[] _buttonTexts = { string.Empty, string.Empty, string.Empty, string.Empty };
        private readonly Vector2[] _buttonTextPos = new Vector2[4];
        private readonly bool[] _buttonDanger = { false, false, false, true };

        public DreamBlueprintRenderer(
            IModHelper helper,
            DreamBlueprintService service,
            FreeDecorService freeDecor,
            DreamTourManager tour,
            Func<DreamConfig> getConfig,
            Action openMaterialsMenu)
        {
            _helper = helper;
            _service = service;
            _freeDecor = freeDecor;
            _tour = tour;
            _getConfig = getConfig;
            _openMaterialsMenu = openMaterialsMenu;
        }

        private bool ShouldDrawWorld =>
            Context.IsWorldReady &&
            _service.IsActive &&
            _service.IsVisible &&
            _service.CurrentLocationHasPlan &&
            !_tour.IsInTour &&
            Game1.currentLocation != null;

        // ==================================================================
        // World overlay
        // ==================================================================

        public void OnRenderedWorld(SpriteBatch b)
        {
            if (!ShouldDrawWorld)
                return;

            List<GhostRenderItem> items = _service.CurrentItems;
            if (items.Count == 0)
                return;

            if (_colorVersion != _service.CacheVersion)
                RebuildColors();

            int vx = Game1.viewport.X;
            int vy = Game1.viewport.Y;
            int minX = vx - Margin;
            int minY = vy - Margin;
            int maxX = vx + Game1.viewport.Width + Margin;
            int maxY = vy + Game1.viewport.Height + Margin;
            BlueprintLayerFilter filter = _service.ActiveFilter;

            for (int i = 0; i < items.Count; i++)
            {
                GhostRenderItem it = items[i];
                if (it.IsPlaced)
                    continue;
                if (filter != BlueprintLayerFilter.All && it.Category != filter)
                    continue;

                Rectangle wb = it.WorldBounds;
                if (wb.Right < minX || wb.X > maxX || wb.Bottom < minY || wb.Y > maxY)
                    continue;

                switch (it.Category)
                {
                    case BlueprintLayerFilter.Terraforming:
                        DrawTerrain(b, it, vx, vy);
                        break;
                    case BlueprintLayerFilter.Buildings:
                        DrawBuilding(b, it, vx, vy);
                        break;
                    default:
                        DrawSprite(b, it, vx, vy);
                        break;
                }
            }
        }

        private void RebuildColors()
        {
            float o = _service.Opacity;
            _pendingTint = PendingBase * o;
            _blockedTint = BlockedBase * o;
            _pendingFill = PendingBase * (o * 0.30f);
            _blockedFill = BlockedBase * (o * 0.30f);
            _pendingEdge = PendingBase * Math.Min(1f, o + 0.25f);
            _blockedEdge = BlockedBase * Math.Min(1f, o + 0.25f);
            _missingEdge = MissingBase * Math.Min(1f, o + 0.25f);
            _waterEdge = WaterBase * Math.Min(1f, o + 0.15f);
            _groundEdge = GroundBase * Math.Min(1f, o + 0.15f);
            _cliffEdge = CliffBase * Math.Min(1f, o + 0.15f);
            _doorColor = Color.White * Math.Min(1f, o + 0.3f);
            _colorVersion = _service.CacheVersion;
        }

        private void DrawTerrain(SpriteBatch b, GhostRenderItem it, int vx, int vy)
        {
            Color edge = it.TerrainKind == 1 ? _waterEdge : (it.TerrainKind == 2 ? _cliffEdge : _groundEdge);
            _r.X = it.WorldBounds.X - vx + 6;
            _r.Y = it.WorldBounds.Y - vy + 6;
            _r.Width = 52;
            _r.Height = 52;
            DrawOutline(b, edge, 2);
        }

        private void DrawBuilding(SpriteBatch b, GhostRenderItem it, int vx, int vy)
        {
            _r.X = it.WorldBounds.X - vx;
            _r.Y = it.WorldBounds.Y - vy;
            _r.Width = it.WorldBounds.Width;
            _r.Height = it.WorldBounds.Height;
            b.Draw(Game1.staminaRect, _r, it.IsBlockedByOther ? _blockedFill : _pendingFill);

            if (it.Texture != null && !it.Texture.IsDisposed)
            {
                _v.X = it.PixelX - vx;
                _v.Y = it.PixelY - vy;
                b.Draw(it.Texture, _v, it.SourceRect, it.IsBlockedByOther ? _blockedTint : _pendingTint, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
            }

            _r.X = it.WorldBounds.X - vx;
            _r.Y = it.WorldBounds.Y - vy;
            _r.Width = it.WorldBounds.Width;
            _r.Height = it.WorldBounds.Height;
            DrawOutline(b, it.IsMissingModItem ? _missingEdge : (it.IsBlockedByOther ? _blockedEdge : _pendingEdge), 2);

            if (it.DoorMarker.Width > 0)
            {
                _r.X = it.DoorMarker.X - vx;
                _r.Y = it.DoorMarker.Y - vy;
                _r.Width = it.DoorMarker.Width;
                _r.Height = it.DoorMarker.Height;
                b.Draw(Game1.staminaRect, _r, _doorColor);
            }
        }

        private void DrawSprite(SpriteBatch b, GhostRenderItem it, int vx, int vy)
        {
            if (it.Texture != null && !it.Texture.IsDisposed && !it.IsMissingModItem)
            {
                _v.X = it.PixelX - vx;
                _v.Y = it.PixelY - vy;
                b.Draw(
                    it.Texture,
                    _v,
                    it.SourceRect,
                    it.IsBlockedByOther ? _blockedTint : _pendingTint,
                    0f,
                    Vector2.Zero,
                    it.Scale,
                    it.Flipped ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
                    1f);

                if (it.IsBlockedByOther)
                {
                    _r.X = it.TileX * 64 - vx + 4;
                    _r.Y = it.TileY * 64 - vy + 4;
                    _r.Width = 56;
                    _r.Height = 56;
                    DrawOutline(b, _blockedEdge, 2);
                }

                return;
            }

            // Missing mod item: clean tile frame, never a broken sprite
            _r.X = it.TileX * 64 - vx + 4;
            _r.Y = it.TileY * 64 - vy + 4;
            _r.Width = 56;
            _r.Height = 56;
            b.Draw(Game1.staminaRect, _r, _blockedFill);
            DrawOutline(b, _missingEdge, 2);
        }

        private void DrawOutline(SpriteBatch b, Color col, int t)
        {
            int x = _r.X;
            int y = _r.Y;
            int w = _r.Width;
            int h = _r.Height;

            _r.Height = t;
            b.Draw(Game1.staminaRect, _r, col);
            _r.Y = y + h - t;
            b.Draw(Game1.staminaRect, _r, col);
            _r.Y = y;
            _r.Width = t;
            _r.Height = h;
            b.Draw(Game1.staminaRect, _r, col);
            _r.X = x + w - t;
            b.Draw(Game1.staminaRect, _r, col);
            _r.X = x;
            _r.Width = w;
        }

        // ==================================================================
        // HUD bar
        // ==================================================================

        private bool ShouldShowHud =>
            _getConfig().ShowBlueprintHudBar &&
            Context.IsWorldReady &&
            _service.IsActive &&
            _service.CurrentLocationHasPlan &&
            Game1.activeClickableMenu == null &&
            Game1.displayHUD &&
            !Game1.eventUp &&
            !_tour.IsInTour;

        public void OnRenderedHud(SpriteBatch b)
        {
            _hudVisible = ShouldShowHud;
            if (!_hudVisible)
                return;

            if (_hudVersion != _service.CacheVersion ||
                _hudViewportW != Game1.uiViewport.Width ||
                _hudViewportH != Game1.uiViewport.Height ||
                _hudCompact != _freeDecor.IsActive || (_hudCompact && _hudDecorBottom != _freeDecor.HudBarBottom))
            {
                RebuildHudLayout();
            }

            // Panel
            _r = _barRect;
            _r.X += 3;
            _r.Y += 4;
            b.Draw(Game1.staminaRect, _r, Color.Black * 0.22f);
            _r = _barRect;
            _r.Inflate(3, 3);
            b.Draw(Game1.staminaRect, _r, DreamUiTheme.WoodBorder);
            b.Draw(Game1.staminaRect, _barRect, DreamUiTheme.ParchmentMain);

            b.DrawString(Game1.smallFont, _titleText, _titlePos, DreamUiTheme.InkPrimary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            if (!_hudCompact)
            {
                b.Draw(Game1.staminaRect, _progressTrack, DreamUiTheme.ParchmentSecondary);
                if (_progressFill.Width > 0)
                    b.Draw(Game1.staminaRect, _progressFill, DreamUiTheme.GreenAction);
            }

            b.DrawString(Game1.smallFont, _progressText, _progressPos, DreamUiTheme.InkSecondary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            b.DrawString(Game1.smallFont, _layerText, _layerPos, DreamUiTheme.TealAction, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);
            for (int i = 0; i < _buttonRects.Length; i++)
            {
                Rectangle br = _buttonRects[i];
                bool hover = br.Contains(mx, my);
                _r = br;
                _r.Inflate(2, 2);
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.WoodBorderSoft);
                b.Draw(Game1.staminaRect, br, _buttonDanger[i]
                    ? (hover ? DreamUiTheme.RedAlert : DreamUiTheme.RoseHeart)
                    : (hover ? DreamUiTheme.CloudBlue : DreamUiTheme.TealAction));
                b.DrawString(Game1.smallFont, _buttonTexts[i], _buttonTextPos[i], Color.White, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            }
        }

        /// <summary>Computes every rectangle and string of the HUD bar. Only runs when progress/size/language changed.</summary>
        public void RebuildHudLayout()
        {
            _hudVersion = _service.CacheVersion;
            _hudViewportW = Game1.uiViewport.Width;
            _hudViewportH = Game1.uiViewport.Height;
            _hudCompact = _freeDecor.IsActive;
            _hudDecorBottom = _freeDecor.HudBarBottom;

            SpriteFont font = Game1.smallFont;
            BlueprintProgressSummary s = _service.Summary;

            string code = string.IsNullOrWhiteSpace(_service.DreamCode) ? "VD" : _service.DreamCode;
            string farm = _service.FarmName;
            _titleText = _service.SameFarmType
                ? T("blueprint.hud.title", new { code, farm })
                : T("blueprint.hud.title_interiors", new { code, farm });
            _progressText = T("blueprint.hud.progress", new { placed = s.PlacedItems, total = s.TotalItems, percent = s.CompletionPercent.ToString("0") });
            _layerText = T("blueprint.hud.layer", new { layer = T("blueprint.layer." + _service.ActiveFilter.ToString().ToLowerInvariant()) });

            _buttonTexts[0] = T(_service.IsVisible ? "blueprint.hud.btn_hide" : "blueprint.hud.btn_show");
            _buttonTexts[1] = T("blueprint.hud.btn_layer");
            _buttonTexts[2] = T("blueprint.hud.btn_materials");
            _buttonTexts[3] = T("blueprint.hud.btn_remove");

            int lineH = DreamUiTheme.LineHeight;
            int buttonsW = 0;
            int[] widths = new int[4];
            for (int i = 0; i < 4; i++)
            {
                widths[i] = Math.Max(64, (int)Math.Ceiling(font.MeasureString(_buttonTexts[i]).X) + 24);
                buttonsW += widths[i];
            }

            buttonsW += ButtonGap * 3;

            const int minTrackW = 96;
            int progressW = (int)Math.Ceiling(font.MeasureString(_progressText).X);
            int layerW = (int)Math.Ceiling(font.MeasureString(_layerText).X);
            int statusW = progressW + 14 + layerW;
            int room = Math.Max(320, _hudViewportW - 320) - BarPad * 2;
            _titleText = DreamUiTheme.TrimEllipsis(font, _titleText, _hudCompact ? Math.Max(160, room - 14 - statusW) : room);
            int titleW = (int)Math.Ceiling(font.MeasureString(_titleText).X);
            int contentW = Math.Max(Math.Max(buttonsW, titleW), _hudCompact ? titleW + 14 + statusW : minTrackW + 8 + statusW);
            int barW = Math.Min(contentW, room) + BarPad * 2;

            int x = 14;
            int y;
            int contentY;
            if (_hudCompact)
            {
                // FreeDecor (F7) bar occupies the top centre: sit right below it, however many rows it has
                y = _hudDecorBottom + 14;
                contentY = y + BarPad;
                _titlePos = new Vector2(x + BarPad, contentY);
                _progressPos = new Vector2(x + BarPad + titleW + 14, contentY);
                _layerPos = new Vector2(_progressPos.X + progressW + 14, contentY);
                contentY += lineH + 8;
            }
            else
            {
                y = 12;
                contentY = y + BarPad;
                _titlePos = new Vector2(x + BarPad, contentY);
                contentY += lineH + 4;
                _progressTrack = new Rectangle(x + BarPad, contentY + 2, Math.Max(40, barW - BarPad * 2 - statusW - 8), 24);
                float fraction = s.TotalItems > 0 ? s.PlacedItems / (float)s.TotalItems : 0f;
                _progressFill = new Rectangle(_progressTrack.X, _progressTrack.Y, (int)(_progressTrack.Width * Math.Clamp(fraction, 0f, 1f)), _progressTrack.Height);
                _progressPos = new Vector2(_progressTrack.Right + 8, contentY);
                _layerPos = new Vector2(_progressPos.X + progressW + 14, contentY);
                contentY += lineH + 8;
            }

            int bx = x + BarPad;
            for (int i = 0; i < 4; i++)
            {
                _buttonRects[i] = new Rectangle(bx, contentY, widths[i], ButtonH);
                Vector2 sz = font.MeasureString(_buttonTexts[i]);
                _buttonTextPos[i] = new Vector2(bx + (widths[i] - (int)sz.X) / 2, contentY + (ButtonH - (int)sz.Y) / 2 + DreamUiTheme.TextDrop);
                bx += widths[i] + ButtonGap;
            }

            int barH = contentY + ButtonH + BarPad - y;
            _barRect = new Rectangle(x, y, Math.Max(barW, bx - ButtonGap - x + BarPad), barH);
        }

        /// <summary>Handles clicks and taps on the HUD bar. Returns true when the input was consumed.</summary>
        public bool OnButtonPressed(ButtonPressedEventArgs e)
        {
            if (!_hudVisible || !ShouldShowHud)
                return false;

            // Mouse click or Android tap only: a gamepad A press must never be swallowed by the bar
            if (e.Button != SButton.MouseLeft)
                return false;

            // v1.4.2: the bar is drawn in interface pixels, and outside a menu SMAPI gives the cursor in world pixels: with an
            // interface size other than the zoom, the clicks fell beside the buttons
            Vector2 cursor = Utility.ModifyCoordinatesForUIScale(e.Cursor.ScreenPixels);
            int cx = (int)cursor.X;
            int cy = (int)cursor.Y;
            if (!_barRect.Contains(cx, cy))
                return false;

            _helper.Input.Suppress(e.Button);
            for (int i = 0; i < _buttonRects.Length; i++)
            {
                if (!_buttonRects[i].Contains(cx, cy))
                    continue;

                Game1.playSound("smallSelect");
                switch (i)
                {
                    case 0:
                        _service.ToggleVisibility();
                        break;
                    case 1:
                        _service.CycleLayerFilter();
                        break;
                    case 2:
                        _openMaterialsMenu();
                        break;
                    case 3:
                        AskRemoveBlueprint();
                        break;
                }

                break;
            }

            return true;
        }

        public void AskRemoveBlueprint()
        {
            if (!_service.IsActive)
                return;

            Game1.activeClickableMenu = new ConfirmationDialog(
                T("blueprint.confirm.remove", new { code = _service.DreamCode }),
                _ =>
                {
                    Game1.exitActiveMenu();
                    _service.ClearBlueprint();
                },
                _ => Game1.exitActiveMenu());
        }

        private string T(string key, object? tokens = null)
        {
            return _helper.Translation.Get(key, tokens).ToString();
        }
    }
}
