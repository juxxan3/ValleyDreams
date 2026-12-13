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
        private readonly DreamAtomicDataStore _dataStore;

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

        // v1.3.2 (B12/B14): precomputed F7 HUD layout cache (zero MeasureString/LINQ/Translation per frame)
        private sealed class HudBtnSlot
        {
            public Rectangle Bounds;
            public string Label = string.Empty;
            public string Tooltip = string.Empty;
            public ButtonStyle Style;
            public bool Selected;
            public bool Disabled;
        }

        private readonly HudBtnSlot[] _hudButtons =
        {
            new(), new(), new(), new(), new(), new(), new(), new(), new()
        };
        private int _hudDataVersion;
        private bool _hudCacheValid;
        private int _hudCacheViewportW;
        private LocalizedContentManager.LanguageCode _hudCacheLang;
        private bool _hudCacheEraser;
        private bool _hudCacheSnap;
        private bool _hudCacheFlip;
        private int _hudCacheScaleIndex;
        private string _hudCacheLayer = string.Empty;
        private string _hudCacheItemId = string.Empty;
        private int _hudCacheUndoCount;
        private int _hudCacheMaxPerLoc;
        private int _hudCachePlacementsCount;
        private int _hudCacheDataVersion;
        private string _hudCacheLocKey = string.Empty;

        private Rectangle _hudBarRect;
        private Rectangle _hudModePillRect;
        private string _hudModeLabel = string.Empty;
        private Vector2 _hudModeTextPos;
        private Rectangle _hudItemIconRect;
        private Texture2D? _hudItemIconTex;
        private Rectangle _hudItemIconSrc;
        private string _hudHeaderFitted = string.Empty;
        private Vector2 _hudHeaderPos;
        private string _hudCountText = string.Empty;
        private Vector2 _hudCountPos;

        /// <summary>Raised after any FreeDecor placement change is persisted (used by the Ghost Blueprint debounce).</summary>
        public event Action? PlacementsChanged;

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
            _dataStore = new DreamAtomicDataStore(helper, monitor);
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
                string fullPath = System.IO.Path.Combine(_helper.DirectoryPath, relPath.Replace('/', System.IO.Path.DirectorySeparatorChar));
                FreeDecorSaveFile? loaded = _dataStore.TryRead<FreeDecorSaveFile>(fullPath);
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

        /// <summary>Deep copy of every placement of the current save (used by the Safe Farm Copy rollback backup).</summary>
        public List<FreeDecorPlacement> GetAllPlacementsClone()
        {
            var result = new List<FreeDecorPlacement>(_placements.Count);
            foreach (FreeDecorPlacement p in _placements)
                result.Add(ClonePlacement(p));
            return result;
        }

        /// <summary>
        /// Replaces every placement of one location key with the given ones (items missing from ItemRegistry are skipped)
        /// and persists data/decor_SAVE.json. Returns how many placements were imported.
        /// </summary>
        public int ReplacePlacementsForLocationKey(string locationKey, IEnumerable<FreeDecorPlacement>? incoming, out int skippedMissing)
        {
            skippedMissing = 0;
            if (string.IsNullOrWhiteSpace(locationKey))
                return 0;

            int maxCap = Math.Clamp(_getConfig().MaxFreeDecorPerLocation, 20, 1000);
            _placements.RemoveAll(p => string.Equals(p.LocationKey, locationKey, StringComparison.OrdinalIgnoreCase));

            int imported = 0;
            if (incoming != null)
            {
                foreach (FreeDecorPlacement src in incoming)
                {
                    if (src == null || string.IsNullOrWhiteSpace(src.QualifiedItemId))
                        continue;

                    if (!ItemRegistry.Exists(src.QualifiedItemId))
                    {
                        skippedMissing++;
                        continue;
                    }

                    if (imported >= maxCap)
                        break;

                    FreeDecorPlacement copy = ClonePlacement(src);
                    copy.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
                    copy.LocationKey = locationKey;
                    _placements.Add(copy);
                    imported++;
                }
            }

            _undoStack.Clear();
            SaveToDisk();
            return imported;
        }

        /// <summary>Restores the complete placement list of the current save (rollback) and persists it.</summary>
        public void ReplaceAllPlacements(IEnumerable<FreeDecorPlacement>? placements)
        {
            _placements.Clear();
            if (placements != null)
            {
                foreach (FreeDecorPlacement p in placements)
                {
                    if (p != null && !string.IsNullOrWhiteSpace(p.QualifiedItemId))
                        _placements.Add(ClonePlacement(p));
                }
            }

            _undoStack.Clear();
            SaveToDisk();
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

        private void RebuildHudLayout(string locKey)
        {
            int vw = Game1.uiViewport.Width;
            LocalizedContentManager.LanguageCode lang = LocalizedContentManager.CurrentLanguageCode;
            int maxPerLoc = _getConfig().MaxFreeDecorPerLocation;

            if (_hudCacheValid &&
                _hudCacheViewportW == vw &&
                _hudCacheLang == lang &&
                _hudCacheEraser == IsEraserMode &&
                _hudCacheSnap == SnapToGrid16 &&
                _hudCacheFlip == Flipped &&
                _hudCacheScaleIndex == _scaleIndex &&
                string.Equals(_hudCacheLayer, LayerMode, StringComparison.Ordinal) &&
                string.Equals(_hudCacheItemId, SelectedQualifiedItemId, StringComparison.Ordinal) &&
                _hudCacheUndoCount == _undoStack.Count &&
                _hudCacheMaxPerLoc == maxPerLoc &&
                _hudCachePlacementsCount == _placements.Count &&
                _hudCacheDataVersion == _hudDataVersion &&
                string.Equals(_hudCacheLocKey, locKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _hudCacheValid = true;
            _hudCacheViewportW = vw;
            _hudCacheLang = lang;
            _hudCacheEraser = IsEraserMode;
            _hudCacheSnap = SnapToGrid16;
            _hudCacheFlip = Flipped;
            _hudCacheScaleIndex = _scaleIndex;
            _hudCacheLayer = LayerMode;
            _hudCacheItemId = SelectedQualifiedItemId;
            _hudCacheUndoCount = _undoStack.Count;
            _hudCacheMaxPerLoc = maxPerLoc;
            _hudCachePlacementsCount = _placements.Count;
            _hudCacheDataVersion = _hudDataVersion;
            _hudCacheLocKey = locKey;

            ParsedItemData itemData = ItemRegistry.GetDataOrErrorItem(SelectedQualifiedItemId);
            string itemName = itemData?.DisplayName ?? SelectedQualifiedItemId;

            string txtCatalog = _helper.Translation.Get("decor.hud.catalog").ToString();
            string txtEraser = _helper.Translation.Get("decor.hud.eraser").ToString();
            string txtList = _helper.Translation.Get("decor.hud.list").ToString();
            string txtGrid = _helper.Translation.Get(SnapToGrid16 ? "decor.hud.grid_snap" : "decor.hud.grid_free").ToString();
            string txtFlip = _helper.Translation.Get("decor.hud.flip").ToString();
            string txtScale = _helper.Translation.Get("decor.hud.scale", new { scale = CurrentScale.ToString("0.##") }).ToString();
            string txtLayer = _helper.Translation.Get(LayerMode == "tabletop" ? "decor.hud.layer_tabletop" : "decor.hud.layer_ground").ToString();
            string txtUndo = _helper.Translation.Get("decor.hud.undo").ToString();
            string txtExit = _helper.Translation.Get("decor.hud.exit").ToString();

            const int gap = 6;
            static int CalcW(string s) => Math.Max(64, (int)Math.Ceiling(Game1.smallFont.MeasureString(s).X) + 18);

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

            int sumW = 0;
            for (int i = 0; i < widths.Length; i++)
                sumW += widths[i];
            int rowW = sumW + gap * (widths.Length - 1);

            // v1.3.2 (B14): strictly reserve 296px on the right even on narrow/Android UI viewports (< 850px) so F7 never overlaps the HUD clock.
            const int clockMargin = 296;
            const int leftMargin = 14;
            int maxSafeBarW = Math.Max(320, vw - clockMargin - leftMargin);
            int targetMinW = Math.Min(720, maxSafeBarW);
            int barW = Math.Min(Math.Max(rowW + 28, targetMinW), maxSafeBarW);
            const int barH = 104;
            int centeredX = (vw - barW) / 2;
            int maxBarX = Math.Max(leftMargin, vw - clockMargin - barW);
            int barX = Math.Clamp(centeredX, leftMargin, maxBarX);
            const int barY = 12;
            _hudBarRect = new Rectangle(barX, barY, barW, barH);

            _hudModeLabel = IsEraserMode
                ? _helper.Translation.Get("decor.hud.eraser_mode").ToString()
                : _helper.Translation.Get("decor.hud.mode_place").ToString();
            Vector2 modeSz = Game1.smallFont.MeasureString(_hudModeLabel);
            int modePillW = (int)Math.Ceiling(modeSz.X) + 20;
            _hudModePillRect = new Rectangle(barX + 12, barY + 10, modePillW, 28);
            _hudModeTextPos = new Vector2(_hudModePillRect.X + 10, _hudModePillRect.Y + (_hudModePillRect.Height - modeSz.Y) / 2f);

            int iconX = _hudModePillRect.Right + 10;
            int iconY = barY + 10;
            int textStartX = iconX;
            _hudItemIconTex = null;
            if (!IsEraserMode && itemData != null && !itemData.IsErrorItem)
            {
                Texture2D? tex = itemData.GetTexture();
                if (tex != null && !tex.IsDisposed)
                {
                    _hudItemIconTex = tex;
                    _hudItemIconSrc = itemData.GetSourceRect();
                    _hudItemIconRect = new Rectangle(iconX, iconY, 28, 28);
                    textStartX = iconX + 34;
                }
            }

            int countHere = 0;
            for (int i = 0; i < _placements.Count; i++)
            {
                if (string.Equals(_placements[i].LocationKey, locKey, StringComparison.OrdinalIgnoreCase))
                    countHere++;
            }

            _hudCountText = $"({countHere}/{maxPerLoc})";
            Vector2 countSz = Game1.smallFont.MeasureString(_hudCountText);
            int countW = (int)Math.Ceiling(countSz.X) + 12;
            _hudCountPos = new Vector2(barX + barW - 12 - countW, barY + 12);

            string titleBase = _helper.Translation.Get("decor.hud.title").ToString();
            string headerText = IsEraserMode ? titleBase : $"{titleBase}: {itemName}";
            int maxHeaderW = Math.Max(60, barX + barW - 14 - countW - textStartX);
            _hudHeaderFitted = DreamUiTheme.TrimEllipsis(Game1.smallFont, headerText, maxHeaderW);
            _hudHeaderPos = new Vector2(textStartX, barY + 12);

            int availW = barW - 24;
            if (rowW > availW)
            {
                int totalGaps = gap * (widths.Length - 1);
                float ratio = Math.Max(0.25f, (availW - totalGaps) / (float)Math.Max(1, sumW));
                int minBtnW = availW < 450 ? 32 : 44;
                int used = 0;
                for (int i = 0; i < widths.Length; i++)
                {
                    widths[i] = Math.Max(minBtnW, (int)(widths[i] * ratio));
                    used += widths[i];
                }

                // Clamp final button widths if rounding/min pushed past availW
                int overflow = used + totalGaps - availW;
                for (int i = widths.Length - 1; i >= 0 && overflow > 0; i--)
                {
                    int trim = Math.Min(overflow, Math.Max(0, widths[i] - 28));
                    widths[i] -= trim;
                    overflow -= trim;
                }
            }

            int btnY = barY + 54;
            const int btnH = 38;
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

            void SetSlot(int idx, Rectangle r, string label, ButtonStyle style, bool selected, bool disabled, string tipKey)
            {
                HudBtnSlot s = _hudButtons[idx];
                s.Bounds = r;
                s.Label = label;
                s.Style = style;
                s.Selected = selected;
                s.Disabled = disabled;
                s.Tooltip = _helper.Translation.Get(tipKey).ToString();
            }

            SetSlot(0, _btnCatalogBounds, txtCatalog, ButtonStyle.Primary, false, false, "decor.hud.tip.catalog");
            SetSlot(1, _btnEraserBounds, txtEraser, IsEraserMode ? ButtonStyle.Danger : ButtonStyle.Secondary, IsEraserMode, false, "decor.hud.tip.eraser");
            SetSlot(2, _btnListBounds, txtList, ButtonStyle.Cloud, false, false, "decor.hud.tip.list");
            SetSlot(3, _btnGridBounds, txtGrid, SnapToGrid16 ? ButtonStyle.Action : ButtonStyle.Neutral, SnapToGrid16, false, "decor.hud.tip.grid");
            SetSlot(4, _btnFlipBounds, txtFlip, Flipped ? ButtonStyle.Accent : ButtonStyle.Neutral, Flipped, false, "decor.hud.tip.flip");
            SetSlot(5, _btnScaleBounds, txtScale, ButtonStyle.Neutral, false, false, "decor.hud.tip.scale");
            SetSlot(6, _btnLayerBounds, txtLayer, LayerMode == "tabletop" ? ButtonStyle.Secondary : ButtonStyle.Action, false, false, "decor.hud.tip.layer");
            SetSlot(7, _btnUndoBounds, txtUndo, ButtonStyle.Neutral, false, _undoStack.Count == 0, "decor.hud.tip.undo");
            SetSlot(8, _btnExitBounds, txtExit, ButtonStyle.Danger, false, false, "decor.hud.tip.exit");
        }

        public void OnRenderedHud(SpriteBatch b)
        {
            if (!IsActive || !Context.IsWorldReady || Game1.activeClickableMenu != null)
                return;

            string locKey = GetEditableLocationKey(Game1.currentLocation) ?? "Farm";
            RebuildHudLayout(locKey);

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);

            DreamUiTheme.DrawPanelBox(b, _hudBarRect, DreamUiTheme.ParchmentMain * 0.97f, DreamUiTheme.WoodBorder, borderThickness: 3, withShadow: true);

            b.Draw(Game1.staminaRect, _hudModePillRect, IsEraserMode ? DreamUiTheme.RedAlert : DreamUiTheme.GreenAction);
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, _hudModeLabel, _hudModeTextPos, Color.White, darkShadowForLightText: true);

            if (!IsEraserMode && _hudItemIconTex != null && !_hudItemIconTex.IsDisposed)
                b.Draw(_hudItemIconTex, _hudItemIconRect, _hudItemIconSrc, Color.White);

            DreamUiTheme.DrawCrispText(b, Game1.smallFont, _hudHeaderFitted, _hudHeaderPos, IsEraserMode ? DreamUiTheme.RedAlert : DreamUiTheme.InkPrimary);
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, _hudCountText, _hudCountPos, DreamUiTheme.InkSecondary);

            string? hoverTip = null;
            for (int i = 0; i < _hudButtons.Length; i++)
            {
                HudBtnSlot s = _hudButtons[i];
                bool hov = s.Bounds.Contains(mx, my);
                if (hov)
                    hoverTip = s.Tooltip;
                DreamUiTheme.DrawStyledButton(b, s.Bounds, s.Label, Game1.smallFont, s.Style, hov, isSelected: s.Selected, isDisabled: s.Disabled, textScale: 1f);
            }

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

            string fullPath = System.IO.Path.Combine(_helper.DirectoryPath, relPath.Replace('/', System.IO.Path.DirectorySeparatorChar));
            var payload = new FreeDecorSaveFile
            {
                SchemaVersion = "1.0",
                Placements = _placements
            };

            // Atomic .tmp + .bak write so a crash mid-save never corrupts the decor file
            if (!_dataStore.TryWrite(fullPath, payload, out string error))
                _monitor.Log($"[ValleyDreams] Could not save FreeDecor file '{relPath}': {error}", LogLevel.Warn);

            _hudDataVersion++;
            PlacementsChanged?.Invoke();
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
