using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Menus;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.UI;

namespace ValleyDreams.Services
{
    public sealed class FreeDecorService
    {
        private const int GoldCostPerItem = 25;
        private const int MaxUndoSteps = 30;
        private const float QuickRemoveRadiusPx = 32f;
        private const float EraserRemoveRadiusPx = 36f;
        private static readonly float[] ScaleSteps = { 0.75f, 1.0f, 1.25f };

        private sealed class UndoAction
        {
            public bool WasPlacement { get; init; }
            public FreeDecorPlacement Snapshot { get; init; } = null!;
        }

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly FreeDecorCatalog _catalog;

        private readonly List<FreeDecorPlacement> _placements = new();
        private readonly List<UndoAction> _undoStack = new();

        private string? _loadedSaveKey;
        private int _scaleIndex = 1; // 1.0f default
        private string? _locatedPlacementId;
        private ulong _locateExpireTick;

        // Interactive HUD toolbar buttons
        private Rectangle _btnCatalogBounds;
        private Rectangle _btnEraserBounds;
        private Rectangle _btnListBounds;
        private Rectangle _btnGridBounds;
        private Rectangle _btnFlipBounds;
        private Rectangle _btnScaleBounds;
        private Rectangle _btnLayerBounds;
        private Rectangle _btnUndoBounds;
        private Rectangle _btnExitBounds;

        public bool IsActive { get; private set; }

        public bool IsEraserMode { get; set; }

        public string SelectedQualifiedItemId { get; set; } = "(O)395"; // Coffee

        public bool SnapToGrid16 { get; set; }

        public bool Flipped { get; set; }

        public float CurrentScale => ScaleSteps[_scaleIndex];

        public string LayerMode { get; set; } = "tabletop";

        public int ElevationPx { get; set; }

        public string? ActiveLocatedPlacementId =>
            ModEntry.CurrentTick <= _locateExpireTick ? _locatedPlacementId : null;

        public FreeDecorCatalog Catalog => _catalog;

        public FreeDecorService(IModHelper helper, IMonitor monitor, Func<DreamConfig> getConfig, FreeDecorCatalog catalog)
        {
            _helper = helper;
            _monitor = monitor;
            _getConfig = getConfig;
            _catalog = catalog;
        }

        public void LoadForCurrentSave()
        {
            IsActive = false;
            IsEraserMode = false;
            _locatedPlacementId = null;
            _locateExpireTick = 0;
            _undoStack.Clear();
            _placements.Clear();
            _catalog.Invalidate();

            string? relPath = GetSaveDataRelativePath();
            if (string.IsNullOrWhiteSpace(relPath))
                return;

            _loadedSaveKey = relPath;
            try
            {
                FreeDecorSaveFile? loaded = _helper.Data.ReadJsonFile<FreeDecorSaveFile>(relPath);
                if (loaded?.Placements != null)
                {
                    foreach (FreeDecorPlacement p in loaded.Placements)
                    {
                        if (p != null && !string.IsNullOrWhiteSpace(p.QualifiedItemId))
                            _placements.Add(p);
                    }
                }

                _monitor.Log($"[ValleyDreams] Loaded {_placements.Count} FreeDecor item(s) from {relPath}.", LogLevel.Debug);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not load FreeDecor save '{relPath}': {ex.Message}", LogLevel.Warn);
            }
        }

        public void UnloadOnTitle()
        {
            IsActive = false;
            IsEraserMode = false;
            _locatedPlacementId = null;
            _locateExpireTick = 0;
            _undoStack.Clear();
            _placements.Clear();
            _loadedSaveKey = null;
        }

        public void Deactivate()
        {
            IsActive = false;
            IsEraserMode = false;
        }

        public bool ToggleMode()
        {
            if (!Context.IsWorldReady)
                return false;

            if (IsInTourLocation(Game1.currentLocation))
            {
                IsActive = false;
                IsEraserMode = false;
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("decor.mode.disabled_in_tour"), HUDMessage.error_type));
                return false;
            }

            if (IsActive)
            {
                IsActive = false;
                IsEraserMode = false;
                PlaySafeSound("bigDeSelect", "smallSelect");
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("decor.mode.off"), HUDMessage.newQuest_type));
                return false;
            }

            string? locKey = GetEditableLocationKey(Game1.currentLocation);
            if (string.IsNullOrWhiteSpace(locKey))
            {
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("decor.mode.invalid_location"), HUDMessage.error_type));
                return false;
            }

            IsActive = true;
            IsEraserMode = false;
            PlaySafeSound("bigSelect", "smallSelect");
            Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("decor.mode.on"), HUDMessage.newQuest_type));
            return true;
        }

        public void OpenPaletteMenu()
        {
            if (!Context.IsWorldReady || IsInTourLocation(Game1.currentLocation))
                return;

            IsEraserMode = false;
            Game1.activeClickableMenu = new FreeDecorPaletteMenu(_helper, _catalog, this);
        }

        public void OpenInspectorMenu()
        {
            if (!Context.IsWorldReady || IsInTourLocation(Game1.currentLocation))
                return;

            Game1.activeClickableMenu = new FreeDecorInspectorMenu(_helper, this);
        }

        public void HighlightPlacementForLocator(string placementId)
        {
            _locatedPlacementId = placementId;
            _locateExpireTick = ModEntry.CurrentTick + 360; // ~6 seconds at 60 FPS
        }

        public bool RemovePlacementById(string placementId)
        {
            FreeDecorPlacement? target = _placements.FirstOrDefault(p => p.Id == placementId);
            if (target == null)
                return false;

            _placements.Remove(target);
            PushUndo(new UndoAction { WasPlacement = false, Snapshot = ClonePlacement(target) });
            SaveToDisk();
            PlaySafeSound("dwop", "shwip");
            return true;
        }

        public List<FreeDecorPlacement> GetPlacementsForLocationKey(string? locationKey)
        {
            if (string.IsNullOrWhiteSpace(locationKey))
                return new List<FreeDecorPlacement>();

            var result = new List<FreeDecorPlacement>();
            foreach (FreeDecorPlacement p in _placements)
            {
                if (string.Equals(p.LocationKey, locationKey, StringComparison.OrdinalIgnoreCase))
                    result.Add(ClonePlacement(p));
            }
            return result;
        }

        public IEnumerable<FreeDecorPlacement> EnumeratePlayerPlacements(GameLocation? location)
        {
            string? key = GetEditableLocationKey(location);
            if (string.IsNullOrWhiteSpace(key))
                yield break;

            foreach (FreeDecorPlacement p in _placements)
            {
                if (string.Equals(p.LocationKey, key, StringComparison.OrdinalIgnoreCase))
                    yield return p;
            }
        }

        public int ClearCurrentLocation()
        {
            string? key = GetEditableLocationKey(Game1.currentLocation);
            if (string.IsNullOrWhiteSpace(key))
                return 0;

            int removed = _placements.RemoveAll(p => string.Equals(p.LocationKey, key, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                SaveToDisk();
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("decor.cleared", new { count = removed }), HUDMessage.newQuest_type));
            }

            return removed;
        }

        public void OnWarped(WarpedEventArgs e)
        {
            _locatedPlacementId = null;
            _locateExpireTick = 0;

            if (IsActive && GetEditableLocationKey(e.NewLocation) == null)
            {
                IsActive = false;
                IsEraserMode = false;
            }
        }

        public Vector2 GetCursorWorldPosition()
        {
            Vector2 worldPos = new(
                Game1.getMouseX(ui_scale: false) + Game1.viewport.X,
                Game1.getMouseY(ui_scale: false) + Game1.viewport.Y);

            if (SnapToGrid16)
            {
                worldPos.X = (float)Math.Round(worldPos.X / 16f) * 16f;
                worldPos.Y = (float)Math.Round(worldPos.Y / 16f) * 16f;
            }

            return worldPos;
        }

        public FreeDecorPlacement? FindHoveredPlacement(GameLocation? location)
        {
            string? locKey = GetEditableLocationKey(location);
            if (string.IsNullOrWhiteSpace(locKey))
                return null;

            Vector2 rawCursorWorld = new(
                Game1.getMouseX(ui_scale: false) + Game1.viewport.X,
                Game1.getMouseY(ui_scale: false) + Game1.viewport.Y);

            float radius = IsEraserMode ? EraserRemoveRadiusPx : QuickRemoveRadiusPx;
            FreeDecorPlacement? best = null;
            float bestDist = radius;

            foreach (FreeDecorPlacement p in _placements)
            {
                if (!string.Equals(p.LocationKey, locKey, StringComparison.OrdinalIgnoreCase))
                    continue;

                Vector2 center = new(p.WorldX, p.WorldY - p.ElevationPx);
                float dist = Vector2.Distance(rawCursorWorld, center);
                if (dist <= bestDist)
                {
                    bestDist = dist;
                    best = p;
                }
            }

            return best;
        }

        public bool OnButtonPressed(ButtonPressedEventArgs e)
        {
            if (!IsActive || !Context.IsWorldReady || !Context.IsPlayerFree)
                return false;

            if (IsInTourLocation(Game1.currentLocation))
            {
                IsActive = false;
                IsEraserMode = false;
                return false;
            }

            // Ctrl+Z undo
            if (e.Button == SButton.Z && (_helper.Input.IsDown(SButton.LeftControl) || _helper.Input.IsDown(SButton.RightControl)))
            {
                _helper.Input.Suppress(e.Button);
                PerformUndo();
                return true;
            }

            if (e.Button == SButton.Escape)
            {
                _helper.Input.Suppress(e.Button);
                ToggleMode();
                return true;
            }

            if (e.Button == SButton.Tab)
            {
                _helper.Input.Suppress(e.Button);
                PlaySafeSound("bigSelect", "smallSelect");
                OpenPaletteMenu();
                return true;
            }

            if (e.Button == SButton.X)
            {
                _helper.Input.Suppress(e.Button);
                IsEraserMode = !IsEraserMode;
                PlaySafeSound("shwip", "smallSelect");
                return true;
            }

            if (e.Button == SButton.L)
            {
                _helper.Input.Suppress(e.Button);
                PlaySafeSound("bigSelect", "smallSelect");
                OpenInspectorMenu();
                return true;
            }

            if (e.Button == SButton.G)
            {
                _helper.Input.Suppress(e.Button);
                SnapToGrid16 = !SnapToGrid16;
                PlaySafeSound("smallSelect", "shwip");
                return true;
            }

            if (e.Button == SButton.R)
            {
                _helper.Input.Suppress(e.Button);
                Flipped = !Flipped;
                PlaySafeSound("shwip", "smallSelect");
                return true;
            }

            if (e.Button == SButton.Q)
            {
                _helper.Input.Suppress(e.Button);
                _scaleIndex = (_scaleIndex + ScaleSteps.Length - 1) % ScaleSteps.Length;
                PlaySafeSound("smallSelect", "shwip");
                return true;
            }

            if (e.Button == SButton.E)
            {
                _helper.Input.Suppress(e.Button);
                _scaleIndex = (_scaleIndex + 1) % ScaleSteps.Length;
                PlaySafeSound("smallSelect", "shwip");
                return true;
            }

            if (e.Button == SButton.V)
            {
                _helper.Input.Suppress(e.Button);
                LayerMode = LayerMode == "tabletop" ? "ground" : "tabletop";
                PlaySafeSound("smallSelect", "shwip");
                return true;
            }

            if (e.Button == SButton.MouseLeft)
            {
                int mx = Game1.getMouseX(ui_scale: true);
                int my = Game1.getMouseY(ui_scale: true);
                if (HandleHudToolbarClick(mx, my))
                {
                    _helper.Input.Suppress(e.Button);
                    return true;
                }

                _helper.Input.Suppress(e.Button);
                if (IsEraserMode)
                    TryRemoveAtCursor();
                else
                    TryPlaceAtCursor();
                return true;
            }

            if (e.Button == SButton.MouseRight)
            {
                _helper.Input.Suppress(e.Button);
                TryRemoveAtCursor();
                return true;
            }

            if (e.Button.IsUseToolButton())
            {
                _helper.Input.Suppress(e.Button);
                return true;
            }

            return false;
        }

        private bool HandleHudToolbarClick(int mx, int my)
        {
            if (_btnCatalogBounds.Contains(mx, my))
            {
                PlaySafeSound("bigSelect", "smallSelect");
                OpenPaletteMenu();
                return true;
            }

            if (_btnEraserBounds.Contains(mx, my))
            {
                IsEraserMode = !IsEraserMode;
                PlaySafeSound("shwip", "smallSelect");
                return true;
            }

            if (_btnListBounds.Contains(mx, my))
            {
                PlaySafeSound("bigSelect", "smallSelect");
                OpenInspectorMenu();
                return true;
            }

            if (_btnGridBounds.Contains(mx, my))
            {
                SnapToGrid16 = !SnapToGrid16;
                PlaySafeSound("smallSelect", "shwip");
                return true;
            }

            if (_btnFlipBounds.Contains(mx, my))
            {
                Flipped = !Flipped;
                PlaySafeSound("shwip", "smallSelect");
                return true;
            }

            if (_btnScaleBounds.Contains(mx, my))
            {
                _scaleIndex = (_scaleIndex + 1) % ScaleSteps.Length;
                PlaySafeSound("smallSelect", "shwip");
                return true;
            }

            if (_btnLayerBounds.Contains(mx, my))
            {
                LayerMode = LayerMode == "tabletop" ? "ground" : "tabletop";
                PlaySafeSound("smallSelect", "shwip");
                return true;
            }

            if (_btnUndoBounds.Contains(mx, my))
            {
                PerformUndo();
                return true;
            }

            if (_btnExitBounds.Contains(mx, my))
            {
                ToggleMode();
                return true;
            }

            return false;
        }

        private void TryPlaceAtCursor()
        {
            string? locKey = GetEditableLocationKey(Game1.currentLocation);
            if (string.IsNullOrWhiteSpace(locKey))
                return;

            DreamConfig cfg = _getConfig();
            int maxCap = Math.Clamp(cfg.MaxFreeDecorPerLocation, 20, 1000);
            int currentCount = _placements.Count(p => string.Equals(p.LocationKey, locKey, StringComparison.OrdinalIgnoreCase));
            if (currentCount >= maxCap)
            {
                PlaySafeSound("cancel", "dwop");
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("decor.limit_reached", new { max = maxCap }), HUDMessage.error_type));
                return;
            }

            if (string.Equals(cfg.FreeDecorEconomyMode, "GoldCost", StringComparison.OrdinalIgnoreCase))
            {
                if (Game1.player.Money < GoldCostPerItem)
                {
                    PlaySafeSound("cancel", "dwop");
                    Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("decor.not_enough_gold", new { cost = GoldCostPerItem }), HUDMessage.error_type));
                    return;
                }

                Game1.player.Money -= GoldCostPerItem;
            }

            Vector2 worldPos = GetCursorWorldPosition();
            var placed = new FreeDecorPlacement
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                LocationKey = locKey,
                QualifiedItemId = SelectedQualifiedItemId,
                WorldX = worldPos.X,
                WorldY = worldPos.Y,
                Scale = CurrentScale,
                Flipped = Flipped,
                LayerMode = LayerMode,
                ElevationPx = ElevationPx
            };

            _placements.Add(placed);
            PushUndo(new UndoAction { WasPlacement = true, Snapshot = ClonePlacement(placed) });
            SaveToDisk();
            PlaySafeSound("woodyStep", "pickUpItem");
        }

        private void TryRemoveAtCursor()
        {
            FreeDecorPlacement? target = FindHoveredPlacement(Game1.currentLocation);
            if (target == null)
                return;

            _placements.Remove(target);
            PushUndo(new UndoAction { WasPlacement = false, Snapshot = ClonePlacement(target) });
            SaveToDisk();
            PlaySafeSound("dwop", "shwip");
        }

        private void PerformUndo()
        {
            if (_undoStack.Count == 0)
            {
                PlaySafeSound("cancel", "smallSelect");
                return;
            }

            UndoAction action = _undoStack[_undoStack.Count - 1];
            _undoStack.RemoveAt(_undoStack.Count - 1);

            if (action.WasPlacement)
            {
                _placements.RemoveAll(p => p.Id == action.Snapshot.Id);
            }
            else
            {
                _placements.Add(ClonePlacement(action.Snapshot));
            }

            SaveToDisk();
            PlaySafeSound("shwip", "smallSelect");
        }

        private void PushUndo(UndoAction action)
        {
            _undoStack.Add(action);
            if (_undoStack.Count > MaxUndoSteps)
                _undoStack.RemoveAt(0);
        }

        public void OnRenderedHud(SpriteBatch b)
        {
            if (!IsActive || !Context.IsWorldReady || Game1.activeClickableMenu != null)
                return;

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);

            ParsedItemData itemData = ItemRegistry.GetDataOrErrorItem(SelectedQualifiedItemId);
            string itemName = itemData?.DisplayName ?? SelectedQualifiedItemId;

            string txtCatalog = _helper.Translation.Get("decor.hud.catalog");
            string txtEraser = _helper.Translation.Get("decor.hud.eraser");
            string txtList = _helper.Translation.Get("decor.hud.list");
            string txtGrid = _helper.Translation.Get(SnapToGrid16 ? "decor.hud.grid_snap" : "decor.hud.grid_free");
            string txtFlip = _helper.Translation.Get("decor.hud.flip");
            string txtScale = _helper.Translation.Get("decor.hud.scale", new { scale = CurrentScale.ToString("0.##") });
            string txtLayer = _helper.Translation.Get(LayerMode == "tabletop" ? "decor.hud.layer_tabletop" : "decor.hud.layer_ground");
            string txtUndo = _helper.Translation.Get("decor.hud.undo");
            string txtExit = _helper.Translation.Get("decor.hud.exit");

            int gap = 6;
            int CalcW(string s) => Math.Max(68, (int)Math.Ceiling(Game1.smallFont.MeasureString(s).X) + 18);

            int[] widths =
            {
                CalcW(txtCatalog),
                CalcW(txtEraser),
                CalcW(txtList),
                CalcW(txtGrid),
                CalcW(txtFlip),
                CalcW(txtScale),
                CalcW(txtLayer),
                CalcW(txtUndo),
                CalcW(txtExit)
            };

            int sumW = widths.Sum();
            int rowW = sumW + gap * (widths.Length - 1);

            // Reserve 296px on right so the floating bar NEVER touches Stardew's top-right clock/gold box
            int maxSafeBarW = Math.Max(540, Game1.uiViewport.Width - 310);
            int barW = Math.Min(Math.Max(rowW + 28, 720), maxSafeBarW);
            int barH = 104;
            int centeredX = (Game1.uiViewport.Width - barW) / 2;
            int barX = Math.Clamp(centeredX, 14, Math.Max(14, Game1.uiViewport.Width - 296 - barW));
            int barY = 12;

            DreamUiTheme.DrawPanelBox(b, new Rectangle(barX, barY, barW, barH), DreamUiTheme.ParchmentMain * 0.97f, DreamUiTheme.WoodBorder, borderThickness: 3, withShadow: true);

            // Active mode pill (Green Place Mode vs Red Eraser Mode) at exact 1.0f
            string modeLabel = IsEraserMode
                ? _helper.Translation.Get("decor.hud.eraser_mode").ToString()
                : _helper.Translation.Get("decor.hud.mode_place").ToString();
            Vector2 modeSz = Game1.smallFont.MeasureString(modeLabel);
            int modePillW = (int)Math.Ceiling(modeSz.X) + 20;
            var modePillRect = new Rectangle(barX + 12, barY + 10, modePillW, 28);
            b.Draw(Game1.staminaRect, modePillRect, IsEraserMode ? DreamUiTheme.RedAlert : DreamUiTheme.GreenAction);
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, modeLabel, new Vector2(modePillRect.X + 10, modePillRect.Y + (modePillRect.Height - modeSz.Y) / 2f), Color.White, darkShadowForLightText: true);

            int iconX = modePillRect.Right + 10;
            int iconY = barY + 10;
            int textStartX = iconX;
            if (!IsEraserMode && itemData != null && !itemData.IsErrorItem)
            {
                Texture2D? tex = itemData.GetTexture();
                if (tex != null && !tex.IsDisposed)
                {
                    b.Draw(tex, new Rectangle(iconX, iconY, 28, 28), itemData.GetSourceRect(), Color.White);
                    textStartX = iconX + 34;
                }
            }

            string locKey = GetEditableLocationKey(Game1.currentLocation) ?? "Farm";
            int countHere = _placements.Count(p => string.Equals(p.LocationKey, locKey, StringComparison.OrdinalIgnoreCase));
            string countText = $"({countHere}/{_getConfig().MaxFreeDecorPerLocation})";
            Vector2 countSz = Game1.smallFont.MeasureString(countText);
            int countW = (int)Math.Ceiling(countSz.X) + 12;

            string headerText = IsEraserMode
                ? _helper.Translation.Get("decor.hud.title").ToString()
                : $"{_helper.Translation.Get("decor.hud.title")}: {itemName}";

            int maxHeaderW = Math.Max(80, barX + barW - 14 - countW - textStartX);
            DreamUiTheme.DrawEllipsisText(
                b, Game1.smallFont, headerText,
                new Vector2(textStartX, barY + 12),
                maxHeaderW,
                IsEraserMode ? DreamUiTheme.RedAlert : DreamUiTheme.InkPrimary,
                scale: 1f);

            DreamUiTheme.DrawCrispText(b, Game1.smallFont, countText, new Vector2(barX + barW - 12 - countW, barY + 12), DreamUiTheme.InkSecondary);

            int availW = barW - 24;
            if (rowW > availW)
            {
                float ratio = (availW - gap * (widths.Length - 1)) / (float)sumW;
                for (int i = 0; i < widths.Length; i++)
                    widths[i] = Math.Max(48, (int)(widths[i] * ratio));
            }

            int btnY = barY + 54;
            int btnH = 38;
            int cx = barX + 12;

            _btnCatalogBounds = new Rectangle(cx, btnY, widths[0], btnH); cx += widths[0] + gap;
            _btnEraserBounds = new Rectangle(cx, btnY, widths[1], btnH); cx += widths[1] + gap;
            _btnListBounds = new Rectangle(cx, btnY, widths[2], btnH); cx += widths[2] + gap;
            _btnGridBounds = new Rectangle(cx, btnY, widths[3], btnH); cx += widths[3] + gap;
            _btnFlipBounds = new Rectangle(cx, btnY, widths[4], btnH); cx += widths[4] + gap;
            _btnScaleBounds = new Rectangle(cx, btnY, widths[5], btnH); cx += widths[5] + gap;
            _btnLayerBounds = new Rectangle(cx, btnY, widths[6], btnH); cx += widths[6] + gap;
            _btnUndoBounds = new Rectangle(cx, btnY, widths[7], btnH); cx += widths[7] + gap;
            _btnExitBounds = new Rectangle(cx, btnY, widths[8], btnH);

            string? hoverTip = null;
            void DrawDecorBtn(Rectangle r, string label, ButtonStyle style, bool selected, bool disabled, string tipKey)
            {
                bool hov = r.Contains(mx, my);
                if (hov)
                    hoverTip = _helper.Translation.Get(tipKey);
                DreamUiTheme.DrawStyledButton(b, r, label, Game1.smallFont, style, hov, isSelected: selected, isDisabled: disabled, textScale: 1f);
            }

            DrawDecorBtn(_btnCatalogBounds, txtCatalog, ButtonStyle.Primary, false, false, "decor.hud.tip.catalog");
            DrawDecorBtn(_btnEraserBounds, txtEraser, IsEraserMode ? ButtonStyle.Danger : ButtonStyle.Secondary, IsEraserMode, false, "decor.hud.tip.eraser");
            DrawDecorBtn(_btnListBounds, txtList, ButtonStyle.Cloud, false, false, "decor.hud.tip.list");
            DrawDecorBtn(_btnGridBounds, txtGrid, SnapToGrid16 ? ButtonStyle.Action : ButtonStyle.Neutral, SnapToGrid16, false, "decor.hud.tip.grid");
            DrawDecorBtn(_btnFlipBounds, txtFlip, Flipped ? ButtonStyle.Accent : ButtonStyle.Neutral, Flipped, false, "decor.hud.tip.flip");
            DrawDecorBtn(_btnScaleBounds, txtScale, ButtonStyle.Neutral, false, false, "decor.hud.tip.scale");
            DrawDecorBtn(_btnLayerBounds, txtLayer, LayerMode == "tabletop" ? ButtonStyle.Secondary : ButtonStyle.Action, false, false, "decor.hud.tip.layer");
            DrawDecorBtn(_btnUndoBounds, txtUndo, ButtonStyle.Neutral, false, _undoStack.Count == 0, "decor.hud.tip.undo");
            DrawDecorBtn(_btnExitBounds, txtExit, ButtonStyle.Danger, false, false, "decor.hud.tip.exit");

            if (!string.IsNullOrWhiteSpace(hoverTip))
                DreamUiTheme.DrawTooltipBox(b, hoverTip);
        }

        public static bool IsInTourLocation(GameLocation? loc)
        {
            return loc?.Name != null && loc.Name.StartsWith(DreamTourManager.TourLocationName, StringComparison.OrdinalIgnoreCase);
        }

        public static string? GetEditableLocationKey(GameLocation? loc)
        {
            if (loc == null || IsInTourLocation(loc))
                return null;

            if (loc is Farm)
                return "Farm";

            if (loc is Cabin)
            {
                Farm? cabinFarm = Game1.getFarm();
                if (cabinFarm != null)
                {
                    foreach (Building b in cabinFarm.buildings)
                    {
                        if (b != null && b.indoors?.Value == loc)
                            return $"Cabin_{b.tileX.Value}_{b.tileY.Value}";
                    }
                }
                return null;
            }

            if (loc is FarmHouse)
                return "FarmHouse";

            Farm? farm = Game1.getFarm();
            if (farm != null)
            {
                foreach (Building b in farm.buildings)
                {
                    if (b != null && b.indoors?.Value == loc && IsShedBuilding(b))
                        return $"Shed_{b.tileX.Value}_{b.tileY.Value}";
                }
            }

            return null;
        }

        public static bool IsShedBuilding(Building b)
        {
            string type = b.buildingType?.Value ?? string.Empty;
            return type.Contains("Shed", StringComparison.OrdinalIgnoreCase) && b.indoors?.Value is DecoratableLocation;
        }

        private string? GetSaveDataRelativePath()
        {
            string rawSave = Constants.SaveFolderName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawSave))
                return null;

            var sb = new StringBuilder();
            foreach (char c in rawSave)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
            }

            string safe = sb.ToString();
            if (string.IsNullOrWhiteSpace(safe))
                safe = "default";

            return $"data/decor_{safe}.json";
        }

        private void SaveToDisk()
        {
            string? relPath = _loadedSaveKey ?? GetSaveDataRelativePath();
            if (string.IsNullOrWhiteSpace(relPath))
                return;

            try
            {
                _helper.Data.WriteJsonFile(relPath, new FreeDecorSaveFile
                {
                    SchemaVersion = "1.0",
                    Placements = _placements
                });
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not save FreeDecor file '{relPath}': {ex.Message}", LogLevel.Warn);
            }
        }

        private static FreeDecorPlacement ClonePlacement(FreeDecorPlacement p)
        {
            return new FreeDecorPlacement
            {
                Id = p.Id,
                LocationKey = p.LocationKey,
                QualifiedItemId = p.QualifiedItemId,
                WorldX = p.WorldX,
                WorldY = p.WorldY,
                Scale = p.Scale,
                Flipped = p.Flipped,
                LayerMode = p.LayerMode,
                ElevationPx = p.ElevationPx
            };
        }

        private static void PlaySafeSound(string primary, string fallback)
        {
            if (Game1.soundBank == null)
                return;

            if (Game1.soundBank.Exists(primary))
                Game1.playSound(primary);
            else if (Game1.soundBank.Exists(fallback))
                Game1.playSound(fallback);
        }
    }
}
