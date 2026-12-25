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
        private readonly WallPaintingService _paintings;

        private readonly List<FreeDecorPlacement> _placements = new();
        private readonly List<FreeDecorPlacement> _hungPaintings = new();
        private readonly List<UndoAction> _undoStack = new();
        private bool _isActive;
        private HeldOrnament? _heldBefore;

        private string? _loadedFilePath;
        private int _scaleIndex = 1; // 1.0f default
        private string? _locatedPlacementId;
        private ulong _locateExpireTick;

        /// <summary>The tools of the F7 bar, in the order they are drawn.</summary>
        private enum HudTool { Catalog, Eraser, List, Grid, Flip, Scale, Layer, Undo, Exit }

        // v1.3.2 (B12/B14): precomputed F7 HUD layout cache (zero MeasureString/LINQ/Translation per frame)
        private sealed class HudBtnSlot
        {
            public Rectangle Bounds;
            public string Label = string.Empty;
            public string Tooltip = string.Empty;
            public DreamIconKind Icon;
            public ButtonStyle Style;
            public bool Selected;
            public bool Disabled;
        }

        private const int HudIconPx = 20;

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
        private int _hudCacheTop;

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

        public bool IsActive
        {
            get => _isActive;
            private set
            {
                _isActive = value;
                if (!value)
                    PutPaintingDown();
            }
        }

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

        /// <summary>v2.0.0: the paintings of the dream journal that can be hung as one more ornament.</summary>
        public WallPaintingService Paintings => _paintings;

        /// <summary>v1.4.2: first free row under the F7 bar, for whatever is drawn below it.</summary>
        public int HudBarBottom => IsHanging ? HudBarTop() : _hudBarRect.Bottom;

        /// <summary>v2.0.0: the player holds a painting and looks for its place on the wall.</summary>
        public bool IsHanging => _heldBefore != null;

        /// <summary>v1.4.2: the pointer is on the F7 bar, so it points at no spot of the map.</summary>
        public bool IsCursorOnHudBar => _hudBarRect.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));

        public FreeDecorService(IModHelper helper, IMonitor monitor, Func<DreamConfig> getConfig, FreeDecorCatalog catalog, DreamAtomicDataStore dataStore, WallPaintingService paintings)
        {
            _paintings = paintings;
            _helper = helper;
            _monitor = monitor;
            _getConfig = getConfig;
            _catalog = catalog;
            _dataStore = dataStore;
        }

        public void LoadForCurrentSave()
        {
            IsActive = false;
            IsEraserMode = false;
            _locatedPlacementId = null;
            _locateExpireTick = 0;
            _undoStack.Clear();
            _placements.Clear();
            _hungPaintings.Clear();
            _catalog.Invalidate();

            string? path = DecorFilePath;
            if (path == null)
                return;

            _loadedFilePath = path;
            string fileName = System.IO.Path.GetFileName(path);
            try
            {
                FreeDecorSaveFile? loaded = _dataStore.TryRead<FreeDecorSaveFile>(path);
                if (loaded?.Placements != null)
                {
                    foreach (FreeDecorPlacement p in loaded.Placements)
                    {
                        if (p != null && !string.IsNullOrWhiteSpace(p.QualifiedItemId))
                            _placements.Add(p);
                    }
                }

                _monitor.Log($"[ValleyDreams] Loaded {_placements.Count} FreeDecor item(s) from {fileName}.", LogLevel.Debug);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not load FreeDecor save '{fileName}': {ex.Message}", LogLevel.Warn);
            }

            ListHungPaintings();
        }

        public void UnloadOnTitle()
        {
            IsActive = false;
            IsEraserMode = false;
            _locatedPlacementId = null;
            _locateExpireTick = 0;
            _undoStack.Clear();
            _placements.Clear();
            _hungPaintings.Clear();
            _loadedFilePath = null;
        }

        public void Deactivate()
        {
            IsActive = false;
            IsEraserMode = false;
        }

        /// <summary>v2.0.0: the player comes from the journal with a painting under the arm; the next click hangs it.</summary>
        public void StartHanging(DreamPostcard card)
        {
            if (!Context.IsWorldReady || GetEditableLocationKey(Game1.currentLocation) == null)
            {
                DreamNotice.Show(_helper.Translation.Get("journal.hang_where"), HUDMessage.error_type);
                return;
            }

            _heldBefore ??= new HeldOrnament(SelectedQualifiedItemId, LayerMode, Flipped, ElevationPx);
            SelectedQualifiedItemId = WallPaintingService.ItemIdOf(card);
            LayerMode = "tabletop";
            Flipped = false;
            ElevationPx = 0;
            IsActive = true;
            IsEraserMode = false;
            PlaySafeSound("bigSelect", "smallSelect");
        }

        /// <summary>v2.0.0: a page was torn out of the journal: its painting comes off the walls of this save.</summary>
        public void TakeDown(DreamPostcard card)
        {
            string itemId = WallPaintingService.ItemIdOf(card);
            _undoStack.RemoveAll(step => step.Snapshot.QualifiedItemId == itemId);
            if (_placements.RemoveAll(p => p.QualifiedItemId == itemId) > 0)
                SaveToDisk();
        }

        /// <summary>v2.0.0: the painting the player is looking at from close by, if any.</summary>
        public DreamPostcard? FindPaintingInReach()
        {
            if (_hungPaintings.Count == 0 || GetEditableLocationKey(Game1.currentLocation) is not { } here)
                return null;

            Point cursor = new(Game1.getMouseX(ui_scale: false) + Game1.viewport.X, Game1.getMouseY(ui_scale: false) + Game1.viewport.Y);
            Point feet = Game1.player.StandingPixel;
            var ahead = new Rectangle(feet.X - 8, feet.Y - 260, 16, 230);
            bool isLookingUp = Game1.player.FacingDirection == 0 && Game1.options.gamepadControls;
            foreach (FreeDecorPlacement hung in _hungPaintings)
            {
                if (!string.Equals(hung.LocationKey, here, StringComparison.OrdinalIgnoreCase))
                    continue;

                Rectangle area = _paintings.AreaOf(hung);
                bool isClose = feet.X > area.Left - 150 && feet.X < area.Right + 150 && feet.Y > area.Top - 100 && feet.Y < area.Bottom + 270;
                if (isClose && (area.Contains(cursor) || (isLookingUp && area.Intersects(ahead))) && _paintings.CardOf(hung.QualifiedItemId) is { } card)
                    return card;
            }

            return null;
        }

        /// <summary>The hand goes back to the ornament it held before the painting.</summary>
        private void PutPaintingDown()
        {
            if (_heldBefore is not { } before)
                return;

            _heldBefore = null;
            SelectedQualifiedItemId = before.ItemId;
            LayerMode = before.LayerMode;
            Flipped = before.IsFlipped;
            ElevationPx = before.Elevation;
        }

        private void ListHungPaintings()
        {
            _hungPaintings.Clear();
            _hungPaintings.AddRange(_placements.Where(p => WallPaintingService.IsPainting(p.QualifiedItemId)));
        }

        public bool ToggleMode()
        {
            if (!Context.IsWorldReady)
                return false;

            if (IsInTourLocation(Game1.currentLocation))
            {
                IsActive = false;
                IsEraserMode = false;
                DreamNotice.Show(_helper.Translation.Get("decor.mode.disabled_in_tour"), HUDMessage.error_type);
                return false;
            }

            if (IsActive)
            {
                IsActive = false;
                IsEraserMode = false;
                PlaySafeSound("bigDeSelect", "smallSelect");
                DreamNotice.Show(_helper.Translation.Get("decor.mode.off"), HUDMessage.newQuest_type);
                return false;
            }

            string? locKey = GetEditableLocationKey(Game1.currentLocation);
            if (string.IsNullOrWhiteSpace(locKey))
            {
                DreamNotice.Show(_helper.Translation.Get("decor.mode.invalid_location"), HUDMessage.error_type);
                return false;
            }

            IsActive = true;
            IsEraserMode = false;
            PlaySafeSound("bigSelect", "smallSelect");
            DreamNotice.Show(_helper.Translation.Get("decor.mode.on"), HUDMessage.newQuest_type);
            return true;
        }

        public void OpenPaletteMenu()
        {
            if (!Context.IsWorldReady || IsInTourLocation(Game1.currentLocation))
                return;

            IsEraserMode = false;
            PutPaintingDown();
            DreamNotice.DismissAll();
            Game1.activeClickableMenu = new FreeDecorPaletteMenu(_helper, _catalog, this);
        }

        public void OpenInspectorMenu()
        {
            if (!Context.IsWorldReady || IsInTourLocation(Game1.currentLocation))
                return;

            DreamNotice.DismissAll();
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

            // The paintings stay out: they are made of pictures that only this computer has
            var result = new List<FreeDecorPlacement>();
            foreach (FreeDecorPlacement p in _placements)
            {
                if (string.Equals(p.LocationKey, locationKey, StringComparison.OrdinalIgnoreCase) && !WallPaintingService.IsPainting(p.QualifiedItemId))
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
            _placements.RemoveAll(p => string.Equals(p.LocationKey, locationKey, StringComparison.OrdinalIgnoreCase) && !WallPaintingService.IsPainting(p.QualifiedItemId));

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
                DreamNotice.Show(_helper.Translation.Get("decor.cleared", new { count = removed }), HUDMessage.newQuest_type);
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
                if (WallPaintingService.IsPainting(p.QualifiedItemId))
                {
                    // A painting is taken by any spot of it, but what stands in front of it goes first
                    dist = _paintings.AreaOf(p).Contains((int)rawCursorWorld.X, (int)rawCursorWorld.Y) ? Math.Min(dist, radius * 0.95f) : float.MaxValue;
                }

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

            if (IsHanging && e.Button is SButton.Tab or SButton.X or SButton.L or SButton.V or SButton.MouseRight)
            {
                // The painting goes back into the journal; the rest of the tools have nothing to do with it
                _helper.Input.Suppress(e.Button);
                if (e.Button == SButton.MouseRight)
                {
                    PlaySafeSound("bigDeSelect", "smallSelect");
                    Deactivate();
                }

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
                if (!IsCursorOnHudBar)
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

        /// <summary>A click anywhere on the bar belongs to the bar: a near miss between two buttons must not drop an ornament under it.</summary>
        private bool HandleHudToolbarClick(int mx, int my)
        {
            if (!_hudBarRect.Contains(mx, my))
                return false;

            for (int i = 0; i < _hudButtons.Length; i++)
            {
                if (_hudButtons[i].Bounds.Contains(mx, my))
                {
                    UseHudTool((HudTool)i);
                    break;
                }
            }

            return true;
        }

        private void UseHudTool(HudTool tool)
        {
            switch (tool)
            {
                case HudTool.Catalog:
                    PlaySafeSound("bigSelect", "smallSelect");
                    OpenPaletteMenu();
                    break;

                case HudTool.Eraser:
                    IsEraserMode = !IsEraserMode;
                    PlaySafeSound("shwip", "smallSelect");
                    break;

                case HudTool.List:
                    PlaySafeSound("bigSelect", "smallSelect");
                    OpenInspectorMenu();
                    break;

                case HudTool.Grid:
                    SnapToGrid16 = !SnapToGrid16;
                    PlaySafeSound("smallSelect", "shwip");
                    break;

                case HudTool.Flip:
                    Flipped = !Flipped;
                    PlaySafeSound("shwip", "smallSelect");
                    break;

                case HudTool.Scale:
                    _scaleIndex = (_scaleIndex + 1) % ScaleSteps.Length;
                    PlaySafeSound("smallSelect", "shwip");
                    break;

                case HudTool.Layer:
                    LayerMode = LayerMode == "tabletop" ? "ground" : "tabletop";
                    PlaySafeSound("smallSelect", "shwip");
                    break;

                case HudTool.Undo:
                    PerformUndo();
                    break;

                case HudTool.Exit:
                    ToggleMode();
                    break;
            }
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
                DreamNotice.Show(_helper.Translation.Get("decor.limit_reached", new { max = maxCap }), HUDMessage.error_type);
                return;
            }

            bool isPainting = WallPaintingService.IsPainting(SelectedQualifiedItemId);
            if (!isPainting && string.Equals(cfg.FreeDecorEconomyMode, "GoldCost", StringComparison.OrdinalIgnoreCase))
            {
                if (Game1.player.Money < GoldCostPerItem)
                {
                    PlaySafeSound("cancel", "dwop");
                    DreamNotice.Show(_helper.Translation.Get("decor.not_enough_gold", new { cost = GoldCostPerItem }), HUDMessage.error_type);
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
            if (!isPainting)
            {
                PlaySafeSound("woodyStep", "pickUpItem");
                return;
            }

            // One nail, one painting: there is nothing else to place
            string? farm = _paintings.CardOf(placed.QualifiedItemId)?.FarmName;
            Deactivate();
            PlaySafeSound("hammer", "woodyStep");
            DreamNotice.Show(_helper.Translation.Get("decor.painting.hung", new { farm }), HUDMessage.newQuest_type);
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
            int barY = HudBarTop();

            if (_hudCacheValid &&
                _hudCacheViewportW == vw &&
                _hudCacheTop == barY &&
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
            _hudCacheTop = barY;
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

            bool isPainting = WallPaintingService.IsPainting(SelectedQualifiedItemId);
            ParsedItemData? itemData = isPainting ? null : ItemRegistry.GetDataOrErrorItem(SelectedQualifiedItemId);
            string itemName = itemData?.DisplayName ?? SelectedQualifiedItemId;

            void SetSlot(HudTool tool, DreamIconKind icon, string labelKey, ButtonStyle style, bool selected, bool disabled, string tipKey, object? tokens = null)
            {
                HudBtnSlot s = _hudButtons[(int)tool];
                s.Icon = icon;
                s.Label = _helper.Translation.Get(labelKey, tokens).ToString();
                s.Style = style;
                s.Selected = selected;
                s.Disabled = disabled;
                s.Tooltip = _helper.Translation.Get(tipKey).ToString();
            }

            bool onTable = LayerMode == "tabletop";
            SetSlot(HudTool.Catalog, DreamIconKind.Armchair, "decor.hud.catalog", ButtonStyle.Primary, false, false, "decor.hud.tip.catalog");
            SetSlot(HudTool.Eraser, DreamIconKind.Eraser, "decor.hud.eraser", IsEraserMode ? ButtonStyle.Danger : ButtonStyle.Secondary, IsEraserMode, false, "decor.hud.tip.eraser");
            SetSlot(HudTool.List, DreamIconKind.List, "decor.hud.list", ButtonStyle.Cloud, false, false, "decor.hud.tip.list");
            SetSlot(HudTool.Grid, SnapToGrid16 ? DreamIconKind.Grid : DreamIconKind.FreeMove, SnapToGrid16 ? "decor.hud.grid_snap" : "decor.hud.grid_free", SnapToGrid16 ? ButtonStyle.Action : ButtonStyle.Neutral, SnapToGrid16, false, "decor.hud.tip.grid");
            SetSlot(HudTool.Flip, DreamIconKind.Flip, "decor.hud.flip", Flipped ? ButtonStyle.Accent : ButtonStyle.Neutral, Flipped, false, "decor.hud.tip.flip");
            SetSlot(HudTool.Scale, DreamIconKind.Resize, "decor.hud.scale", ButtonStyle.Neutral, false, false, "decor.hud.tip.scale", new { scale = CurrentScale.ToString("0.##") });
            SetSlot(HudTool.Layer, onTable ? DreamIconKind.OnTable : DreamIconKind.OnFloor, onTable ? "decor.hud.layer_tabletop" : "decor.hud.layer_ground", onTable ? ButtonStyle.Secondary : ButtonStyle.Action, false, false, "decor.hud.tip.layer");
            SetSlot(HudTool.Undo, DreamIconKind.Undo, "decor.hud.undo", ButtonStyle.Neutral, false, _undoStack.Count == 0, "decor.hud.tip.undo");
            SetSlot(HudTool.Exit, DreamIconKind.Door, "decor.hud.exit", ButtonStyle.Danger, false, false, "decor.hud.tip.exit");

            if (isPainting)
            {
                LayOutHangingBar(vw);
                return;
            }

            // v1.3.2 (B14): 296px on the right belong to the game's clock, on narrow and Android screens too
            const int clockMargin = 296;
            const int leftMargin = 14;
            int maxSafeBarW = Math.Max(320, vw - clockMargin - leftMargin);
            int contentW = LayOutHudButtons(maxSafeBarW - 24, Math.Min(720, maxSafeBarW) - 24);
            int barW = contentW + 24;
            int maxBarX = Math.Max(leftMargin, vw - clockMargin - barW);
            int barX = Math.Clamp((vw - barW) / 2, leftMargin, maxBarX);
            int buttonsH = 0;
            foreach (HudBtnSlot slot in _hudButtons)
            {
                slot.Bounds.Offset(barX + 12, barY + 50);
                buttonsH = Math.Max(buttonsH, slot.Bounds.Bottom - barY);
            }

            _hudBarRect = new Rectangle(barX, barY, barW, buttonsH + 12);

            _hudModeLabel = IsEraserMode
                ? _helper.Translation.Get("decor.hud.eraser_mode").ToString()
                : _helper.Translation.Get("decor.hud.mode_place").ToString();
            Vector2 modeSz = Game1.smallFont.MeasureString(_hudModeLabel);
            int modePillW = (int)Math.Ceiling(modeSz.X) + 20;
            int drop = DreamUiTheme.TextDrop; // the Korean letters are taller and hang lower than the rest
            _hudModePillRect = new Rectangle(barX + 12, barY + 10 - drop, modePillW, 28 + drop * 2);
            _hudModeTextPos = new Vector2(_hudModePillRect.X + 10, (int)(_hudModePillRect.Center.Y - modeSz.Y / 2f) + drop);
            int headerY = barY + 12 + (28 - Game1.smallFont.LineSpacing) / 2 + drop;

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
            _hudCountPos = new Vector2(barX + barW - 12 - countW, headerY);

            string titleBase = _helper.Translation.Get("decor.hud.title").ToString();
            string headerText = IsEraserMode ? titleBase : $"{titleBase}: {itemName}";
            int maxHeaderW = Math.Max(60, barX + barW - 14 - countW - textStartX);
            _hudHeaderFitted = DreamUiTheme.TrimEllipsis(Game1.smallFont, headerText, maxHeaderW);
            _hudHeaderPos = new Vector2(textStartX, headerY);
        }

        /// <summary>
        /// Shares the tools out in as few rows as they need to be read whole (three at most) and stretches every row to the
        /// same width. Only when not even three rows are enough do they stay as bare icons with their tooltip.
        /// </summary>
        /// <returns>The width of the rows, whose bounds start at 0,0.</returns>
        private int LayOutHudButtons(int maxRowW, int minRowW)
        {
            const int gap = 6;
            int[] widths = _hudButtons.Select(tool => (int)Math.Ceiling(Game1.smallFont.MeasureString(tool.Label).X) + HudIconPx + 6 + 20).ToArray();
            int[]? ends = RowLayout.Split(widths, gap, maxRowW, minRows: 1, maxRows: 3);
            if (ends == null)
            {
                foreach (HudBtnSlot tool in _hudButtons)
                    tool.Label = string.Empty;
                Array.Fill(widths, 44);
                ends = RowLayout.Split(widths, gap, maxRowW, minRows: 1, maxRows: 9) ?? new[] { widths.Length };
            }

            int rowW = Math.Max(minRowW, RowLayout.WidestRow(widths, ends, gap));
            Rectangle[] places = RowLayout.Place(widths, ends, gap, rowW, rowHeight: 36, rowGap: 6);
            for (int i = 0; i < places.Length; i++)
                _hudButtons[i].Bounds = places[i];
            return rowW;
        }

        /// <summary>
        /// v2.0.0: with a painting in hand, the whole bar would cover the very wall where it goes. A small one waits at the
        /// bottom instead, with the only two tools a painting needs.
        /// </summary>
        private void LayOutHangingBar(int vw)
        {
            const int pad = 12;
            const int height = 60;
            foreach (HudBtnSlot slot in _hudButtons)
                slot.Bounds = Rectangle.Empty;
            _hudModeLabel = string.Empty;
            _hudModePillRect = Rectangle.Empty;
            _hudCountText = string.Empty;

            HudBtnSlot size = _hudButtons[(int)HudTool.Scale];
            HudBtnSlot exit = _hudButtons[(int)HudTool.Exit];
            int sizeW = (int)Math.Ceiling(Game1.smallFont.MeasureString(size.Label).X) + HudIconPx + 26;
            int exitW = (int)Math.Ceiling(Game1.smallFont.MeasureString(exit.Label).X) + HudIconPx + 26;

            _hudItemIconTex = _paintings.IconOf(SelectedQualifiedItemId);
            int iconW = _hudItemIconTex?.Width ?? 0;
            int iconH = _hudItemIconTex?.Height ?? 0;
            int roomW = vw - 32 - pad * 2 - iconW - 12 - 14 - sizeW - 6 - exitW;
            _hudHeaderFitted = DreamUiTheme.TrimEllipsis(Game1.smallFont, _helper.Translation.Get("decor.painting.where"), roomW);
            int textW = (int)Math.Ceiling(Game1.smallFont.MeasureString(_hudHeaderFitted).X);

            int barW = pad + iconW + 12 + textW + 14 + sizeW + 6 + exitW + pad;
            int barX = (vw - barW) / 2;
            int barY = Game1.uiViewport.Height - height - (HudBarTop() > 12 ? 16 : 116);
            _hudBarRect = new Rectangle(barX, barY, barW, height);
            _hudItemIconSrc = new Rectangle(0, 0, iconW, iconH);
            _hudItemIconRect = new Rectangle(barX + pad, barY + (height - iconH) / 2, iconW, iconH);
            _hudHeaderPos = new Vector2(barX + pad + iconW + 12, barY + (height - Game1.smallFont.LineSpacing) / 2 + DreamUiTheme.TextDrop);
            size.Bounds = new Rectangle(barX + pad + iconW + 12 + textW + 14, barY + 12, sizeW, height - 24);
            exit.Bounds = new Rectangle(size.Bounds.Right + 6, barY + 12, exitW, height - 24);
        }

        /// <summary>The game moves its own toolbar to the top of the screen when the farmer stands low: the bar then waits right under it.</summary>
        private static int HudBarTop()
        {
            foreach (IClickableMenu menu in Game1.onScreenMenus)
            {
                if (menu is Toolbar toolbar && toolbar.yPositionOnScreen < Game1.uiViewport.Height / 2)
                    return Math.Max(12, toolbar.yPositionOnScreen + 2);
            }

            return 12;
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

            if (!_hudModePillRect.IsEmpty)
            {
                b.Draw(Game1.staminaRect, _hudModePillRect, IsEraserMode ? DreamUiTheme.RedAlert : DreamUiTheme.GreenAction);
                DreamUiTheme.DrawCrispText(b, Game1.smallFont, _hudModeLabel, _hudModeTextPos, Color.White, darkShadowForLightText: true);
            }

            if (!IsEraserMode && _hudItemIconTex != null && !_hudItemIconTex.IsDisposed)
                b.Draw(_hudItemIconTex, _hudItemIconRect, _hudItemIconSrc, Color.White);

            DreamUiTheme.DrawCrispText(b, Game1.smallFont, _hudHeaderFitted, _hudHeaderPos, IsEraserMode ? DreamUiTheme.RedAlert : DreamUiTheme.InkPrimary);
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, _hudCountText, _hudCountPos, DreamUiTheme.InkSecondary);

            string? hoverTip = null;
            for (int i = 0; i < _hudButtons.Length; i++)
            {
                HudBtnSlot s = _hudButtons[i];
                if (s.Bounds.IsEmpty)
                    continue;

                bool hov = s.Bounds.Contains(mx, my);
                if (hov)
                    hoverTip = s.Tooltip;
                DreamUiTheme.DrawStyledButton(b, s.Bounds, s.Label, Game1.smallFont, s.Style, hov, isSelected: s.Selected, isDisabled: s.Disabled, icon: s.Icon, iconPixels: HudIconPx);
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

        private string? DecorFilePath => _dataStore.GetSaveScopedPath("decor_", ".json");

        private void SaveToDisk()
        {
            string? path = _loadedFilePath ?? DecorFilePath;
            if (path == null)
                return;

            var payload = new FreeDecorSaveFile
            {
                SchemaVersion = "1.0",
                Placements = _placements
            };

            // Atomic .tmp + .bak write so a crash mid-save never corrupts the decor file
            if (!_dataStore.TryWrite(path, payload, out string error))
                _monitor.Log($"[ValleyDreams] Could not save FreeDecor file '{System.IO.Path.GetFileName(path)}': {error}", LogLevel.Warn);

            _hudDataVersion++;
            ListHungPaintings();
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

        private readonly record struct HeldOrnament(string ItemId, string LayerMode, bool IsFlipped, int Elevation);
    }
}
