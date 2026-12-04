using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buffs;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.UI;

namespace ValleyDreams.Services
{
    public sealed class DreamTourManager : IDisposable
    {
        public const string TourLocationName = "ValleyDreams_Tour";
        public const string TourHouseLocationName = "ValleyDreams_Tour_House";
        public const string TourShedLocationPrefix = "ValleyDreams_Tour_Shed_";
        public const string TourSpeedBuffId = "Juxxan3.ValleyDreams.TourStroll";

        public static readonly Point DefaultSpawnTile = new(74, 15);
        public static readonly Point FallbackPorchSpawnTile = new(64, 17);
        public static readonly Point ReturnPostTile = new(76, 14);

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly DreamCatalogService _catalog;
        private readonly DreamHostCompanionService _hostCompanion;
        private readonly Action _openAlbumCallback;

        private Texture2D? _returnPostTexture;
        private Texture2D? _hostSignTexture;
        private bool _leavingInProgress;
        private bool _isTransitioningInterior;
        private int _interiorWarpCooldownTicks;
        private bool _photoMode;

        // Dynamic exterior door detection & interior return routing
        private Point _houseDoorTile = new(64, 14);
        private readonly List<(Point DoorTile, DreamInteriorSnapshot Snapshot, int Index)> _shedDoors = new();
        private Point _interiorReturnExteriorTile = new(64, 15);
        private Point _interiorExitDoorTile = new(3, 11);
        private DreamInteriorSnapshot? _activeInteriorSnapshot;

        // Interactive HUD button hitboxes (in UI viewport space)
        private Rectangle _btnFavBounds;
        private Rectangle _btnNextBounds;
        private Rectangle _btnAlbumBounds;
        private Rectangle _btnHostBounds;
        private Rectangle _btnPhotoBounds;
        private Rectangle _btnReportBounds;
        private Rectangle _btnExitInteriorBounds;
        private Rectangle _btnLeaveBounds;
        private Rectangle _photoRestoreBounds;

        private Action<string>? _reportCloudDreamCallback;
        private Func<string, bool>? _hasReportedCallback;
        private string? _pendingHudReportCode;

        public DreamCatalogEntry? ActiveEntry { get; private set; }

        public Point ActiveHostSignTile { get; private set; } = new(67, 16);

        public string ActiveHostAuthor { get; private set; } = string.Empty;

        public string ActiveHostMessage { get; private set; } = string.Empty;

        public bool IsInAnyTourLocation =>
            Context.IsWorldReady &&
            Game1.currentLocation?.Name != null &&
            Game1.currentLocation.Name.StartsWith(TourLocationName, StringComparison.OrdinalIgnoreCase);

        public bool IsInExteriorTour =>
            Context.IsWorldReady &&
            string.Equals(Game1.currentLocation?.Name, TourLocationName, StringComparison.OrdinalIgnoreCase);

        public bool IsInInteriorTour => IsInAnyTourLocation && !IsInExteriorTour;

        public bool IsInTour => IsInAnyTourLocation;

        public bool IsPhotoMode => _photoMode;

        public DreamTourManager(
            IModHelper helper,
            IMonitor monitor,
            Func<DreamConfig> getConfig,
            DreamCatalogService catalog,
            DreamHostCompanionService hostCompanion,
            Action openAlbumCallback)
        {
            _helper = helper;
            _monitor = monitor;
            _getConfig = getConfig;
            _catalog = catalog;
            _hostCompanion = hostCompanion;
            _openAlbumCallback = openAlbumCallback;
        }

        public void SetCloudReportHandlers(Action<string> reportCallback, Func<string, bool> hasReportedCallback)
        {
            _reportCloudDreamCallback = reportCallback;
            _hasReportedCallback = hasReportedCallback;
        }

        public IEnumerable<FreeDecorPlacement> GetActiveTourFreeDecor()
        {
            if (ActiveEntry?.Snapshot == null || !IsInAnyTourLocation)
                yield break;

            if (IsInExteriorTour)
            {
                if (ActiveEntry.Snapshot.FreeDecor != null)
                {
                    foreach (FreeDecorPlacement p in ActiveEntry.Snapshot.FreeDecor)
                        yield return p;
                }
                yield break;
            }

            if (_activeInteriorSnapshot?.FreeDecor != null)
            {
                foreach (FreeDecorPlacement p in _activeInteriorSnapshot.FreeDecor)
                    yield return p;
            }
        }

        public bool StartTour(DreamCatalogEntry entry)
        {
            if (!Context.IsWorldReady || entry?.Snapshot == null)
                return false;

            try
            {
                PlaySafeSound("busDriveOff", "wand");
                RemoveExistingTourLocations();
                _hostCompanion.Clear();

                DreamFarmSnapshot snap = entry.Snapshot;
                string mapPath = ResolveVanillaMapPath(snap.FarmTypeId, snap.MapPath);

                var tourLoc = new GameLocation(mapPath, TourLocationName)
                {
                    IsOutdoors = true,
                    IsFarm = false
                };

                _houseDoorTile = DetectFarmHouseDoorTile(tourLoc);

                tourLoc.warps.Clear();
                tourLoc.buildings.Clear();
                tourLoc.objects.Clear();
                tourLoc.terrainFeatures.Clear();
                tourLoc.largeTerrainFeatures.Clear();
                tourLoc.furniture.Clear();

                _shedDoors.Clear();
                PopulateTourLocation(tourLoc, snap);

                ActiveEntry = entry;
                _activeInteriorSnapshot = null;
                ActiveHostSignTile = ResolveHostSignTile(tourLoc, snap.HostSign);
                ActiveHostAuthor = !string.IsNullOrWhiteSpace(snap.HostSign?.AuthorDisplay)
                    ? snap.HostSign.AuthorDisplay
                    : snap.AuthorName;
                ActiveHostMessage = !string.IsNullOrWhiteSpace(snap.HostSign?.Message)
                    ? snap.HostSign.Message
                    : (!string.IsNullOrWhiteSpace(snap.WelcomeMessage)
                        ? snap.WelcomeMessage
                        : _helper.Translation.Get("hostsign.default_message").ToString());

                Point spawnTile = EnsureWalkableSpawnTile(tourLoc);
                ClearTileObstacles(tourLoc, ReturnPostTile);
                ClearTileObstacles(tourLoc, new Point(ReturnPostTile.X, ReturnPostTile.Y + 1));

                Game1.locations.Add(tourLoc);
                _leavingInProgress = false;
                _isTransitioningInterior = false;
                _interiorWarpCooldownTicks = 45;
                _photoMode = false;

                _catalog.MarkVisited(snap.Id);

                if (Game1.activeClickableMenu != null)
                    Game1.exitActiveMenu();

                Game1.warpFarmer(TourLocationName, spawnTile.X, spawnTile.Y, 3);

                // Spawn ephemeral Host Companion near entrance
                _hostCompanion.SpawnForTour(snap, tourLoc, spawnTile);

                // Apply custom farm music track if specified
                DreamMusicCatalog.ApplyTrackSafely(snap.MusicTrackId);

                if (_getConfig().TourWalkSpeedBoost)
                    ApplyOrRefreshTourSpeedBuff();

                string cornerMsg = _helper.Translation.Get("tour.welcome_corner", new
                {
                    author = ActiveHostAuthor,
                    message = ActiveHostMessage
                });
                Game1.addHUDMessage(HUDMessage.ForCornerTextbox(cornerMsg));

                _monitor.Log($"[ValleyDreams] Started ephemeral tour '{snap.FarmName}' (@{snap.AuthorName}) on {mapPath} (music={snap.MusicTrackId}, spawn={spawnTile}).", LogLevel.Info);
                return true;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Failed to start Dream Farm tour: {ex}", LogLevel.Error);
                RemoveExistingTourLocations();
                RemoveTourSpeedBuff();
                _hostCompanion.Clear();
                ActiveEntry = null;
                _activeInteriorSnapshot = null;
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("tour.failed"), HUDMessage.error_type));
                return false;
            }
        }

        public bool VisitNextFarm()
        {
            if (!IsInAnyTourLocation)
                return false;

            string? nextId = _catalog.GetNextDreamId(ActiveEntry?.Snapshot.Id);
            if (string.IsNullOrWhiteSpace(nextId))
            {
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("tour.no_other_farms"), HUDMessage.newQuest_type));
                return false;
            }

            DreamCatalogEntry? next = _catalog.FindByIdOrIndex(nextId);
            if (next == null)
                return false;

            return StartTour(next);
        }

        public bool LeaveTour()
        {
            if (!Context.IsWorldReady)
                return false;

            RemoveTourSpeedBuff();
            _hostCompanion.Clear();

            if (!IsInAnyTourLocation)
            {
                RemoveExistingTourLocations();
                ActiveEntry = null;
                _activeInteriorSnapshot = null;
                _photoMode = false;
                return false;
            }

            if (_leavingInProgress)
                return true;

            _leavingInProgress = true;
            _isTransitioningInterior = false;
            _photoMode = false;
            _pendingHudReportCode = null;
            PlaySafeSound("busDriveOff", "wand");

            if (Game1.activeClickableMenu != null)
                Game1.exitActiveMenu();

            Point returnTile = ResolveWalkableBusStopReturnTile();
            Game1.warpFarmer("BusStop", returnTile.X, returnTile.Y, 2);
            Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("tour.returned"), HUDMessage.newQuest_type));
            return true;
        }

        public bool ExitInteriorToTourFarm()
        {
            if (!IsInInteriorTour)
                return false;

            if (_isTransitioningInterior || Game1.isWarping || Game1.fadeToBlack)
                return true;

            GameLocation? exterior = Game1.getLocationFromName(TourLocationName);
            if (exterior == null)
                return LeaveTour();

            _isTransitioningInterior = true;
            _interiorWarpCooldownTicks = 45;
            PlaySafeSound("doorOpen", "doorClose");
            _activeInteriorSnapshot = null;

            if (Game1.activeClickableMenu != null)
                Game1.exitActiveMenu();

            Point safeReturn = FindWalkableExteriorReturnTile(exterior, _interiorReturnExteriorTile);
            Game1.warpFarmer(TourLocationName, safeReturn.X, safeReturn.Y, 2);
            return true;
        }

        private bool TryEnterHouseInterior()
        {
            if (_isTransitioningInterior || _interiorWarpCooldownTicks > 0 || Game1.isWarping || Game1.fadeToBlack)
                return false;

            DreamInteriorSnapshot? houseSnap = ActiveEntry?.Snapshot?.HouseInterior;
            if (houseSnap == null)
            {
                PlaySafeSound("cancel", "smallSelect");
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("tour.interior.not_included"), HUDMessage.newQuest_type));
                return false;
            }

            string mapPath = ResolveInteriorMapPath(houseSnap, isHouse: true);
            return EnterEphemeralInterior(
                locationName: TourHouseLocationName,
                mapPath: mapPath,
                snapshot: houseSnap,
                returnExteriorTile: new Point(_houseDoorTile.X, _houseDoorTile.Y + 1),
                enterToast: _helper.Translation.Get("tour.interior.entered_house", new { farm = ActiveEntry!.Snapshot.FarmName }));
        }

        private bool TryEnterShedInterior(DreamInteriorSnapshot shedSnap, int index, Point exteriorDoor)
        {
            if (_isTransitioningInterior || _interiorWarpCooldownTicks > 0 || Game1.isWarping || Game1.fadeToBlack)
                return false;

            string mapPath = ResolveInteriorMapPath(shedSnap, isHouse: false);
            return EnterEphemeralInterior(
                locationName: $"{TourShedLocationPrefix}{index}",
                mapPath: mapPath,
                snapshot: shedSnap,
                returnExteriorTile: new Point(exteriorDoor.X, exteriorDoor.Y + 1),
                enterToast: _helper.Translation.Get("tour.interior.entered_shed"));
        }

        private bool EnterEphemeralInterior(
            string locationName,
            string mapPath,
            DreamInteriorSnapshot snapshot,
            Point returnExteriorTile,
            string enterToast)
        {
            try
            {
                _isTransitioningInterior = true;
                _interiorWarpCooldownTicks = 45;

                GameLocation? exterior = Game1.getLocationFromName(TourLocationName);
                Point safeExteriorReturn = exterior != null
                    ? FindWalkableExteriorReturnTile(exterior, returnExteriorTile)
                    : returnExteriorTile;

                for (int i = Game1.locations.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(Game1.locations[i]?.Name, locationName, StringComparison.OrdinalIgnoreCase))
                        Game1.locations.RemoveAt(i);
                }

                var interior = new DecoratableLocation(mapPath, locationName)
                {
                    IsOutdoors = false,
                    IsFarm = false
                };

                bool isHouse = locationName == TourHouseLocationName;

                // Capture all original exit warps targeting Farm and rewrite them cleanly to ValleyDreams_Tour!
                var originalExitWarpTiles = new List<Point>();
                foreach (Warp w in interior.warps)
                {
                    if (string.Equals(w.TargetName, "Farm", StringComparison.OrdinalIgnoreCase))
                        originalExitWarpTiles.Add(new Point(w.X, w.Y));
                }

                Point primaryExitTile = originalExitWarpTiles.Count > 0
                    ? originalExitWarpTiles[0]
                    : GetDefaultInteriorExitTile(snapshot.UpgradeLevel, isHouse);

                if (originalExitWarpTiles.Count == 0)
                {
                    originalExitWarpTiles.Add(primaryExitTile);
                    originalExitWarpTiles.Add(new Point(primaryExitTile.X + 1, primaryExitTile.Y));
                }

                // Clear all original warps and add rewritten warps pointing directly to ValleyDreams_Tour
                interior.warps.Clear();
                foreach (Point exitPt in originalExitWarpTiles)
                {
                    interior.warps.Add(new Warp(
                        exitPt.X,
                        exitPt.Y,
                        TourLocationName,
                        safeExteriorReturn.X,
                        safeExteriorReturn.Y,
                        flipFarmer: false));
                }

                interior.objects.Clear();
                interior.furniture.Clear();
                PopulateInteriorLocation(interior, snapshot);

                _interiorExitDoorTile = primaryExitTile;
                _interiorReturnExteriorTile = safeExteriorReturn;
                _activeInteriorSnapshot = snapshot;

                Game1.locations.Add(interior);
                PlaySafeSound("doorClose", "doorOpen");

                // Spawn 2 tiles ABOVE the exit warp facing up (0) so entering never re-triggers exit!
                int spawnY = Math.Max(1, primaryExitTile.Y - 2);
                if (!interior.isTileOnMap(new Point(primaryExitTile.X, spawnY)))
                    spawnY = Math.Max(1, primaryExitTile.Y - 1);

                Game1.warpFarmer(locationName, primaryExitTile.X, spawnY, 0);
                Game1.addHUDMessage(new HUDMessage(enterToast, HUDMessage.newQuest_type));
                return true;
            }
            catch (Exception ex)
            {
                _isTransitioningInterior = false;
                _monitor.Log($"[ValleyDreams] Could not build ephemeral interior '{locationName}': {ex.Message}", LogLevel.Warn);
                Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("tour.failed"), HUDMessage.error_type));
                return false;
            }
        }

        private void PopulateInteriorLocation(DecoratableLocation interior, DreamInteriorSnapshot snap)
        {
            try
            {
                interior.ReadWallpaperAndFloorTileData();

                if (snap.Wallpapers != null)
                {
                    foreach (KeyValuePair<string, string> wp in snap.Wallpapers)
                    {
                        try { interior.SetWallpaper(wp.Value, wp.Key); } catch { }
                    }
                    interior.setWallpapers();
                }

                if (snap.Floors != null)
                {
                    foreach (KeyValuePair<string, string> fl in snap.Floors)
                    {
                        try { interior.SetFloor(fl.Value, fl.Key); } catch { }
                    }
                    interior.setFloors();
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Minor wallpaper/floor error in interior '{snap.InteriorKey}': {ex.Message}", LogLevel.Trace);
            }

            if (snap.Furniture != null)
            {
                foreach (DreamFurniture f in snap.Furniture)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(f.QualifiedItemId) || !ItemRegistry.Exists(f.QualifiedItemId))
                            continue;

                        var tile = new Vector2(f.TileX, f.TileY);
                        if (!interior.isTileOnMap(tile))
                            continue;

                        Furniture? furn = ItemRegistry.Create<Furniture>(f.QualifiedItemId, allowNull: true);
                        if (furn == null)
                            continue;

                        furn.TileLocation = tile;
                        furn.currentRotation.Value = f.CurrentRotation;
                        furn.updateRotation();

                        if (!string.IsNullOrWhiteSpace(f.HeldObjectQualifiedId) && ItemRegistry.Exists(f.HeldObjectQualifiedId))
                        {
                            try
                            {
                                StardewValley.Object? held = ItemRegistry.Create<StardewValley.Object>(f.HeldObjectQualifiedId, allowNull: true);
                                if (held != null)
                                    furn.SetHeldObject(held);
                            }
                            catch { }
                        }

                        interior.furniture.Add(furn);
                    }
                    catch (Exception ex)
                    {
                        _monitor.Log($"[ValleyDreams] Skipped interior furniture '{f.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
                    }
                }
            }

            if (snap.Objects != null)
            {
                foreach (DreamObject o in snap.Objects)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(o.QualifiedItemId) || !ItemRegistry.Exists(o.QualifiedItemId))
                            continue;

                        var tile = new Vector2(o.TileX, o.TileY);
                        if (!interior.isTileOnMap(tile))
                            continue;

                        StardewValley.Object? obj = ItemRegistry.Create<StardewValley.Object>(o.QualifiedItemId, allowNull: true);
                        if (obj == null)
                            continue;

                        obj.TileLocation = tile;
                        obj.Flipped = o.Flipped;
                        interior.objects[tile] = obj;
                    }
                    catch (Exception ex)
                    {
                        _monitor.Log($"[ValleyDreams] Skipped interior object '{o.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
                    }
                }
            }
        }

        public void OnUpdateTicked()
        {
            if (_interiorWarpCooldownTicks > 0)
                _interiorWarpCooldownTicks--;

            if (!IsInAnyTourLocation)
            {
                if (Context.IsWorldReady && Game1.player != null && Game1.player.hasBuff(TourSpeedBuffId))
                    RemoveTourSpeedBuff();
                return;
            }

            DreamConfig cfg = _getConfig();
            if (cfg.PauseTimeDuringTour)
                Game1.gameTimeInterval = 0;

            if (cfg.TourWalkSpeedBoost)
            {
                if (ModEntry.CurrentTick % 60 == 0 || !Game1.player.hasBuff(TourSpeedBuffId))
                    ApplyOrRefreshTourSpeedBuff();
            }
            else if (Game1.player.hasBuff(TourSpeedBuffId))
            {
                RemoveTourSpeedBuff();
            }

            _hostCompanion.OnUpdateTicked(inAnyTourLocation: true);

            if (!Context.IsPlayerFree || _leavingInProgress || _isTransitioningInterior || Game1.isWarping || Game1.fadeToBlack)
                return;

            if (IsInExteriorTour && Game1.player.Tile.X >= 77)
                LeaveTour();
        }

        public void OnWarped(WarpedEventArgs e)
        {
            _isTransitioningInterior = false;
            _interiorWarpCooldownTicks = 40;

            bool oldWasTour = e.OldLocation?.Name != null && e.OldLocation.Name.StartsWith(TourLocationName, StringComparison.OrdinalIgnoreCase);
            bool newIsTour = e.NewLocation?.Name != null && e.NewLocation.Name.StartsWith(TourLocationName, StringComparison.OrdinalIgnoreCase);

            if (newIsTour && e.NewLocation != null)
            {
                if (string.Equals(e.NewLocation.Name, TourLocationName, StringComparison.OrdinalIgnoreCase))
                    _activeInteriorSnapshot = null;

                // Keep custom farm music alive across exterior/interior transitions
                if (ActiveEntry?.Snapshot != null && !string.Equals(ActiveEntry.Snapshot.MusicTrackId, "auto", StringComparison.OrdinalIgnoreCase))
                    DreamMusicCatalog.ApplyTrackSafely(ActiveEntry.Snapshot.MusicTrackId);

                _hostCompanion.OnTourLocationChanged(e.NewLocation);
            }
            else if (oldWasTour && !newIsTour)
            {
                RemoveTourSpeedBuff();
                _hostCompanion.Clear();
                RemoveExistingTourLocations();
                ActiveEntry = null;
                _activeInteriorSnapshot = null;
                _leavingInProgress = false;
                _photoMode = false;
                DreamMusicCatalog.RestoreLocationMusic();
                _monitor.Log("[ValleyDreams] Purged all ephemeral ValleyDreams_Tour* locations and restored music after leaving.", LogLevel.Debug);
            }
        }

        public void OnButtonPressed(ButtonPressedEventArgs e)
        {
            if (!IsInAnyTourLocation || !Context.IsPlayerFree)
                return;

            if (e.Button == SButton.H)
            {
                _helper.Input.Suppress(e.Button);
                _photoMode = !_photoMode;
                PlaySafeSound("shwip", "smallSelect");
                return;
            }

            if (e.Button == SButton.Back)
            {
                _helper.Input.Suppress(e.Button);
                if (IsInInteriorTour)
                    ExitInteriorToTourFarm();
                else
                    LeaveTour();
                return;
            }

            if (e.Button == SButton.MouseLeft)
            {
                int mx = Game1.getMouseX(ui_scale: true);
                int my = Game1.getMouseY(ui_scale: true);

                if (HandleHudClick(mx, my))
                {
                    _helper.Input.Suppress(e.Button);
                    return;
                }
            }

            if (e.Button.IsUseToolButton())
            {
                _helper.Input.Suppress(e.Button);
                return;
            }

            if (e.Button.IsActionButton())
            {
                _helper.Input.Suppress(e.Button);

                Vector2 playerTile = Game1.player.Tile;
                Vector2 cursorTile = e.Cursor.Tile;
                Vector2 grabTile = e.Cursor.GrabTile;

                // Talk to Host Companion first if nearby
                if (_hostCompanion.TryInteractAt(playerTile, cursorTile))
                    return;

                if (IsInInteriorTour)
                {
                    if (_interiorWarpCooldownTicks == 0 && IsTargetingTile(playerTile, cursorTile, grabTile, _interiorExitDoorTile, allowOneAbove: true))
                        ExitInteriorToTourFarm();
                    return;
                }

                if (IsTargetingTile(playerTile, cursorTile, grabTile, ReturnPostTile, allowOneAbove: true))
                {
                    LeaveTour();
                    return;
                }

                if (IsTargetingTile(playerTile, cursorTile, grabTile, ActiveHostSignTile, allowOneAbove: true))
                {
                    PlaySafeSound("bigSelect", "smallSelect");
                    string text = _helper.Translation.Get("hostsign.dialogue", new
                    {
                        author = ActiveHostAuthor,
                        message = ActiveHostMessage
                    });
                    Game1.drawObjectDialogue(text);
                    return;
                }

                if (IsTargetingDoorTile(playerTile, cursorTile, grabTile, _houseDoorTile))
                {
                    TryEnterHouseInterior();
                    return;
                }

                foreach (var (doorTile, shedSnap, idx) in _shedDoors)
                {
                    if (IsTargetingDoorTile(playerTile, cursorTile, grabTile, doorTile))
                    {
                        TryEnterShedInterior(shedSnap, idx, doorTile);
                        return;
                    }
                }
            }
        }

        private bool HandleHudClick(int mx, int my)
        {
            if (_photoMode)
            {
                if (_photoRestoreBounds.Contains(mx, my))
                {
                    _photoMode = false;
                    PlaySafeSound("shwip", "smallSelect");
                    return true;
                }
                return false;
            }

            if (IsInInteriorTour && _btnExitInteriorBounds.Contains(mx, my))
            {
                ExitInteriorToTourFarm();
                return true;
            }

            if (_btnFavBounds.Contains(mx, my) && ActiveEntry != null)
            {
                bool nowFav = _catalog.ToggleFavorite(ActiveEntry.Snapshot.Id);
                PlaySafeSound(nowFav ? "coin" : "smallSelect", "smallSelect");
                return true;
            }

            if (_btnNextBounds.Contains(mx, my))
            {
                VisitNextFarm();
                return true;
            }

            if (_btnAlbumBounds.Contains(mx, my))
            {
                PlaySafeSound("bigSelect", "smallSelect");
                _openAlbumCallback();
                return true;
            }

            if (_btnHostBounds.Contains(mx, my))
            {
                PlaySafeSound("smallSelect", "shwip");
                _hostCompanion.ToggleFollowFromHud();
                return true;
            }

            if (_btnPhotoBounds.Contains(mx, my))
            {
                _photoMode = true;
                PlaySafeSound("shwip", "smallSelect");
                return true;
            }

            if (ActiveEntry != null &&
                ActiveEntry.IsCloudOrigin &&
                !ActiveEntry.IsOwnedByPlayer &&
                !ActiveEntry.IsLocalExport &&
                _reportCloudDreamCallback != null &&
                _btnReportBounds.Contains(mx, my))
            {
                string code = ActiveEntry.Snapshot.DreamCode;
                if (_hasReportedCallback != null && _hasReportedCallback(code))
                {
                    PlaySafeSound("cancel", "smallSelect");
                    return true;
                }

                if (string.Equals(_pendingHudReportCode, code, StringComparison.OrdinalIgnoreCase))
                {
                    _pendingHudReportCode = null;
                    _reportCloudDreamCallback(code);
                    PlaySafeSound("coin", "smallSelect");
                }
                else
                {
                    _pendingHudReportCode = code;
                    string hint = _helper.Translation.Get("cloud.report.confirm_hint", new { code });
                    Game1.addHUDMessage(new HUDMessage(hint, HUDMessage.newQuest_type));
                    PlaySafeSound("smallSelect", "shwip");
                }
                return true;
            }

            if (_btnLeaveBounds.Contains(mx, my))
            {
                LeaveTour();
                return true;
            }

            return false;
        }

        public void OnRenderedWorld(SpriteBatch b)
        {
            if (!IsInExteriorTour)
                return;

            EnsureTextures();
            Vector2 playerTile = Game1.player.Tile;

            DrawReturnPost(b, playerTile);
            DrawHostSign(b, playerTile);

            if (!_photoMode && Context.IsPlayerFree)
            {
                if (ActiveEntry?.Snapshot?.HouseInterior != null &&
                    Vector2.Distance(playerTile, new Vector2(_houseDoorTile.X, _houseDoorTile.Y)) <= 3.0f)
                {
                    Vector2 local = Game1.GlobalToLocal(Game1.viewport, new Vector2(_houseDoorTile.X * Game1.tileSize + 32f, (_houseDoorTile.Y - 1) * Game1.tileSize));
                    DrawFloatingLabel(b, local, _helper.Translation.Get("tour.interior.house_label"), 0.99f);
                }

                foreach (var (doorTile, _, _) in _shedDoors)
                {
                    if (Vector2.Distance(playerTile, new Vector2(doorTile.X, doorTile.Y)) <= 3.0f)
                    {
                        Vector2 local = Game1.GlobalToLocal(Game1.viewport, new Vector2(doorTile.X * Game1.tileSize + 32f, (doorTile.Y - 1) * Game1.tileSize));
                        DrawFloatingLabel(b, local, _helper.Translation.Get("tour.interior.shed_label"), 0.99f);
                    }
                }
            }
        }

        public void OnRenderedHud(SpriteBatch b)
        {
            if (!IsInAnyTourLocation || ActiveEntry == null || Game1.activeClickableMenu != null)
                return;

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);

            if (_photoMode)
            {
                DrawPhotoRestorePill(b, mx, my);
                return;
            }

            DrawInteractiveTourHudBar(b, mx, my);
        }

        private void DrawPhotoRestorePill(SpriteBatch b, int mx, int my)
        {
            string label = _helper.Translation.Get("tour.hud.photo_restore");
            Vector2 sz = Game1.smallFont.MeasureString(label);
            int w = (int)sz.X + 42;
            int h = 36;
            _photoRestoreBounds = new Rectangle(14, 14, w, h);

            bool hovered = _photoRestoreBounds.Contains(mx, my);
            float alpha = hovered ? 0.92f : 0.42f;

            b.Draw(Game1.staminaRect, new Rectangle(12, 12, w + 4, h + 4), new Color(34, 92, 98) * alpha);
            b.Draw(Game1.staminaRect, _photoRestoreBounds, new Color(252, 240, 212) * alpha);
            DreamPixelIcons.Draw(b, DreamIconKind.Camera, new Rectangle(22, 22, 18, 18), new Color(36, 134, 142) * alpha);
            b.DrawString(Game1.smallFont, label, new Vector2(46, 19), new Color(54, 34, 20) * alpha, 0f, Vector2.Zero, 0.88f, SpriteEffects.None, 0f);
        }

        private void DrawInteractiveTourHudBar(SpriteBatch b, int mx, int my)
        {
            DreamFarmSnapshot snap = ActiveEntry!.Snapshot;
            bool isFav = _catalog.IsFavorite(snap.Id);
            bool paused = _getConfig().PauseTimeDuringTour;
            bool insideInterior = IsInInteriorTour;
            bool showReportBtn = ActiveEntry.IsCloudOrigin &&
                                 !ActiveEntry.IsOwnedByPlayer &&
                                 !ActiveEntry.IsLocalExport &&
                                 _reportCloudDreamCallback != null;

            string seasonName = LocalizeSeason(snap.Season);
            string headerText = $"{snap.FarmName}  ·  @{snap.AuthorName}";

            string favLabel = _helper.Translation.Get("tour.hud.favorite");
            string nextLabel = _helper.Translation.Get("tour.hud.next");
            string albumLabel = _helper.Translation.Get("tour.hud.album");
            string hostLabel = _helper.Translation.Get("tour.hud.host");
            string photoLabel = _helper.Translation.Get("tour.hud.photo");
            bool alreadyReported = showReportBtn && _hasReportedCallback != null && _hasReportedCallback(snap.DreamCode);
            bool confirmReport = showReportBtn && !alreadyReported && string.Equals(_pendingHudReportCode, snap.DreamCode, StringComparison.OrdinalIgnoreCase);
            string reportLabel = alreadyReported
                ? _helper.Translation.Get("album.details.reported_button").ToString()
                : (confirmReport
                    ? _helper.Translation.Get("album.details.report_confirm").ToString()
                    : _helper.Translation.Get("tour.hud.report").ToString());
            string exitIntLabel = _helper.Translation.Get("tour.hud.exit_interior");
            string leaveLabel = _helper.Translation.Get("tour.hud.leave");

            const float btnScale = 0.78f;
            int btnH = 34;
            int gap = 6;

            int CalcBtnW(string text) => Math.Max(68, (int)(Game1.smallFont.MeasureString(text).X * btnScale) + 30);

            int wFav = CalcBtnW(favLabel);
            int wNext = CalcBtnW(nextLabel);
            int wAlbum = CalcBtnW(albumLabel);
            int wHost = CalcBtnW(hostLabel);
            int wPhoto = CalcBtnW(photoLabel);
            int wReport = showReportBtn ? CalcBtnW(reportLabel) : 0;
            int wExitInt = insideInterior ? CalcBtnW(exitIntLabel) : 0;
            int wLeave = CalcBtnW(leaveLabel);

            int btnCount = 6 + (insideInterior ? 1 : 0) + (showReportBtn ? 1 : 0);
            int sumW = wFav + wNext + wAlbum + wHost + wPhoto + wReport + wExitInt + wLeave;
            int buttonsTotalW = sumW + gap * (btnCount - 1);
            int maxBarW = Math.Max(520, Game1.uiViewport.Width - 260);
            int barW = Math.Min(Math.Max(buttonsTotalW + 28, 600), maxBarW);
            int barH = 92;
            int barX = 16;
            int barY = 14;

            DreamUiTheme.DrawPanelBox(
                b,
                new Rectangle(barX, barY, barW, barH),
                DreamUiTheme.ParchmentMain * 0.96f,
                DreamUiTheme.WoodBorder,
                borderThickness: 3,
                withShadow: true);

            int infoX = barX + 14;
            int infoY = barY + 10;

            string codeText = snap.DreamCode ?? string.Empty;
            int codePillW = !string.IsNullOrWhiteSpace(codeText)
                ? (int)(Game1.smallFont.MeasureString(codeText).X * 0.74f) + 16
                : 0;

            string pausedText = _helper.Translation.Get("tour.time_paused_badge");
            int seasonPillW = (int)(Game1.smallFont.MeasureString(seasonName).X * 0.78f) + 16;
            int pausedPillW = paused ? (int)(Game1.smallFont.MeasureString(pausedText).X * 0.76f) + 16 : 0;
            int rightBadgesW = seasonPillW + (paused ? pausedPillW + 8 : 0) + (codePillW > 0 ? codePillW + 8 : 0) + 18;
            int maxHeaderW = Math.Max(120, barW - rightBadgesW - 22);

            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, headerText, new Vector2(infoX, infoY + 1), maxHeaderW, DreamUiTheme.InkPrimary, scale: 0.92f);

            int badgeX = barX + barW - 14 - seasonPillW;
            DrawPill(b, new Rectangle(badgeX, infoY, seasonPillW, 24), seasonName, GetSeasonColor(snap.Season), Color.White, 0.78f);

            if (paused)
            {
                badgeX -= pausedPillW + 8;
                DrawPill(b, new Rectangle(badgeX, infoY, pausedPillW, 24), pausedText, new Color(76, 112, 146), Color.White, 0.76f);
            }

            if (codePillW > 0)
            {
                badgeX -= codePillW + 8;
                DrawPill(b, new Rectangle(badgeX, infoY, codePillW, 24), codeText, DreamUiTheme.TealAction, Color.White, 0.74f);
            }

            int btnY = barY + 46;
            int curX = barX + 14;
            int availRowW = barW - 28;
            if (buttonsTotalW > availRowW && sumW > 0)
            {
                float ratio = (availRowW - gap * (btnCount - 1)) / (float)sumW;
                wFav = Math.Max(50, (int)(wFav * ratio));
                wNext = Math.Max(50, (int)(wNext * ratio));
                wAlbum = Math.Max(50, (int)(wAlbum * ratio));
                wHost = Math.Max(52, (int)(wHost * ratio));
                wPhoto = Math.Max(50, (int)(wPhoto * ratio));
                wReport = showReportBtn ? Math.Max(54, (int)(wReport * ratio)) : 0;
                wExitInt = insideInterior ? Math.Max(66, (int)(wExitInt * ratio)) : 0;
                wLeave = Math.Max(52, (int)(wLeave * ratio));
            }

            _btnFavBounds = new Rectangle(curX, btnY, wFav, btnH); curX += wFav + gap;
            _btnNextBounds = new Rectangle(curX, btnY, wNext, btnH); curX += wNext + gap;
            _btnAlbumBounds = new Rectangle(curX, btnY, wAlbum, btnH); curX += wAlbum + gap;
            _btnHostBounds = new Rectangle(curX, btnY, wHost, btnH); curX += wHost + gap;
            _btnPhotoBounds = new Rectangle(curX, btnY, wPhoto, btnH); curX += wPhoto + gap;

            if (showReportBtn)
            {
                _btnReportBounds = new Rectangle(curX, btnY, wReport, btnH);
                curX += wReport + gap;
            }
            else
            {
                _btnReportBounds = Rectangle.Empty;
            }

            if (insideInterior)
            {
                _btnExitInteriorBounds = new Rectangle(curX, btnY, wExitInt, btnH);
                curX += wExitInt + gap;
            }
            else
            {
                _btnExitInteriorBounds = Rectangle.Empty;
            }

            _btnLeaveBounds = new Rectangle(curX, btnY, wLeave, btnH);

            string? tooltip = null;

            DrawHudButton(
                b,
                _btnFavBounds,
                isFav ? DreamIconKind.StarFilled : DreamIconKind.StarOutline,
                favLabel,
                isFav ? new Color(228, 166, 36) : new Color(172, 128, 72),
                isFav ? new Color(255, 248, 200) : Color.White,
                mx,
                my,
                btnScale,
                ref tooltip,
                _helper.Translation.Get("tour.hud.favorite_tooltip"));

            DrawHudButton(
                b,
                _btnNextBounds,
                DreamIconKind.Next,
                nextLabel,
                new Color(44, 148, 156),
                Color.White,
                mx,
                my,
                btnScale,
                ref tooltip,
                _helper.Translation.Get("tour.hud.next_tooltip"));

            DrawHudButton(
                b,
                _btnAlbumBounds,
                DreamIconKind.Album,
                albumLabel,
                new Color(78, 136, 94),
                Color.White,
                mx,
                my,
                btnScale,
                ref tooltip,
                _helper.Translation.Get("tour.hud.album_tooltip"));

            DrawHudButton(
                b,
                _btnHostBounds,
                DreamIconKind.Check,
                hostLabel,
                _hostCompanion.IsFollowing ? new Color(142, 88, 174) : new Color(116, 96, 126),
                Color.White,
                mx,
                my,
                btnScale,
                ref tooltip,
                _helper.Translation.Get("tour.hud.host_tooltip"));

            DrawHudButton(
                b,
                _btnPhotoBounds,
                DreamIconKind.Camera,
                photoLabel,
                new Color(98, 114, 152),
                Color.White,
                mx,
                my,
                btnScale,
                ref tooltip,
                _helper.Translation.Get("tour.hud.photo_tooltip"));

            if (showReportBtn)
            {
                Color repColor = alreadyReported
                    ? new Color(128, 118, 112)
                    : (confirmReport ? new Color(196, 52, 46) : new Color(162, 96, 66));

                DrawHudButton(
                    b,
                    _btnReportBounds,
                    DreamIconKind.Flag,
                    reportLabel,
                    repColor,
                    Color.White,
                    mx,
                    my,
                    btnScale,
                    ref tooltip,
                    _helper.Translation.Get("tour.hud.report_tooltip"));
            }

            if (insideInterior)
            {
                DrawHudButton(
                    b,
                    _btnExitInteriorBounds,
                    DreamIconKind.Door,
                    exitIntLabel,
                    new Color(204, 124, 38),
                    Color.White,
                    mx,
                    my,
                    btnScale,
                    ref tooltip,
                    _helper.Translation.Get("tour.hud.exit_interior_tooltip"));
            }

            DrawHudButton(
                b,
                _btnLeaveBounds,
                DreamIconKind.Bus,
                leaveLabel,
                DreamUiTheme.RedAlert,
                Color.White,
                mx,
                my,
                btnScale,
                ref tooltip,
                _helper.Translation.Get("tour.hud.leave_tooltip"));

            if (!string.IsNullOrWhiteSpace(tooltip))
                DreamUiTheme.DrawTooltipBox(b, tooltip);
        }

        private static void DrawHudButton(
            SpriteBatch b,
            Rectangle bounds,
            DreamIconKind icon,
            string label,
            Color baseColor,
            Color iconColor,
            int mx,
            int my,
            float textScale,
            ref string? hoveredTooltip,
            string tooltipText)
        {
            bool hovered = bounds.Contains(mx, my);
            if (hovered)
                hoveredTooltip = tooltipText;

            Color fill = hovered ? Color.Lerp(baseColor, Color.White, 0.18f) : baseColor;
            Color border = Color.Lerp(baseColor, Color.Black, 0.35f);

            b.Draw(Game1.staminaRect, new Rectangle(bounds.X - 2, bounds.Y - 2, bounds.Width + 4, bounds.Height + 4), border);
            b.Draw(Game1.staminaRect, bounds, fill);

            int iconSize = 15;
            DreamPixelIcons.Draw(b, icon, new Rectangle(bounds.X + 6, bounds.Y + (bounds.Height - iconSize) / 2, iconSize, iconSize), iconColor);

            int textX = bounds.X + 24;
            int maxTextW = Math.Max(14, bounds.Width - 28);
            string fitted = TrimTextToWidth(Game1.smallFont, label, (int)(maxTextW / textScale));
            Vector2 tsz = Game1.smallFont.MeasureString(fitted) * textScale;
            b.DrawString(
                Game1.smallFont,
                fitted,
                new Vector2(textX, bounds.Y + (bounds.Height - tsz.Y) / 2f),
                Color.White,
                0f,
                Vector2.Zero,
                textScale,
                SpriteEffects.None,
                0f);
        }

        private static void DrawPill(SpriteBatch b, Rectangle bounds, string text, Color bg, Color fg, float scale)
        {
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X - 1, bounds.Y - 1, bounds.Width + 2, bounds.Height + 2), Color.Lerp(bg, Color.Black, 0.35f));
            b.Draw(Game1.staminaRect, bounds, bg);
            Vector2 sz = Game1.smallFont.MeasureString(text) * scale;
            b.DrawString(
                Game1.smallFont,
                text,
                new Vector2(bounds.X + (bounds.Width - sz.X) / 2f, bounds.Y + (bounds.Height - sz.Y) / 2f),
                fg,
                0f,
                Vector2.Zero,
                scale,
                SpriteEffects.None,
                0f);
        }

        public void ForceCleanupBeforeSave()
        {
            RemoveTourSpeedBuff();
            _hostCompanion.Clear();

            if (Context.IsWorldReady && IsInAnyTourLocation)
            {
                GameLocation? busStop = Game1.getLocationFromName("BusStop");
                if (busStop != null && Game1.player != null)
                {
                    Point returnTile = ResolveWalkableBusStopReturnTile();
                    Game1.currentLocation = busStop;
                    Game1.player.currentLocation = busStop;
                    Game1.player.Position = new Vector2(returnTile.X * Game1.tileSize, returnTile.Y * Game1.tileSize);
                }
            }

            int removed = RemoveExistingTourLocations();
            ActiveEntry = null;
            _activeInteriorSnapshot = null;
            _leavingInProgress = false;
            _isTransitioningInterior = false;
            _photoMode = false;
            _pendingHudReportCode = null;

            if (removed > 0)
                _monitor.Log($"[ValleyDreams] Anti-corruption safeguard purged {removed} ephemeral ValleyDreams_Tour* location(s) before save/title.", LogLevel.Info);
        }

        private static Point FindWalkableExteriorReturnTile(GameLocation exterior, Point preferred)
        {
            Point[] candidates =
            {
                preferred,
                new Point(preferred.X, preferred.Y + 1),
                new Point(preferred.X - 1, preferred.Y),
                new Point(preferred.X + 1, preferred.Y),
                FallbackPorchSpawnTile
            };

            foreach (Point c in candidates)
            {
                if (exterior.isTileOnMap(c) && exterior.isTileLocationOpen(new Vector2(c.X, c.Y)))
                    return c;
            }

            return preferred;
        }

        private static Point DetectFarmHouseDoorTile(GameLocation tourLoc)
        {
            foreach (Warp w in tourLoc.warps)
            {
                if (string.Equals(w.TargetName, "FarmHouse", StringComparison.OrdinalIgnoreCase))
                    return new Point(w.X, w.Y);
            }

            return new Point(64, 14);
        }

        private static Point GetDefaultInteriorExitTile(int upgradeLevel, bool isHouse)
        {
            if (isHouse)
            {
                return upgradeLevel switch
                {
                    0 => new Point(3, 11),
                    1 => new Point(9, 11),
                    _ => new Point(12, 20)
                };
            }

            return upgradeLevel > 0 ? new Point(11, 14) : new Point(7, 13);
        }

        private string ResolveInteriorMapPath(DreamInteriorSnapshot snap, bool isHouse)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(snap.MapPath))
                candidates.Add(snap.MapPath);

            if (isHouse)
            {
                candidates.Add(snap.UpgradeLevel switch
                {
                    0 => "Maps\\FarmHouse",
                    1 => "Maps\\FarmHouse1",
                    _ => "Maps\\FarmHouse2"
                });
                candidates.Add("Maps\\FarmHouse");
            }
            else
            {
                candidates.Add(snap.UpgradeLevel > 0 ? "Maps\\Shed2" : "Maps\\Shed");
                candidates.Add("Maps\\Shed");
            }

            foreach (string c in candidates)
            {
                try
                {
                    if (Game1.content.Load<xTile.Map>(c) != null)
                        return c;
                }
                catch { }
            }

            return isHouse ? "Maps\\FarmHouse" : "Maps\\Shed";
        }

        private Point ResolveWalkableBusStopReturnTile()
        {
            DreamConfig cfg = _getConfig();
            Point preferred = new(cfg.BusStopPostTileX, cfg.BusStopPostTileY + 1);
            GameLocation? busStop = Game1.getLocationFromName("BusStop");
            if (busStop == null)
                return preferred;

            Point[] candidates =
            {
                preferred,
                new Point(cfg.BusStopPostTileX - 1, cfg.BusStopPostTileY + 1),
                new Point(cfg.BusStopPostTileX + 1, cfg.BusStopPostTileY + 1),
                new Point(cfg.BusStopPostTileX, cfg.BusStopPostTileY + 2),
                new Point(DreamConfig.DefaultBusStopPostTileX, DreamConfig.DefaultBusStopPostTileY + 1)
            };

            foreach (Point p in candidates)
            {
                if (busStop.isTileOnMap(p) && !busStop.IsTileBlockedBy(new Vector2(p.X, p.Y)))
                    return p;
            }

            return preferred;
        }

        private void ApplyOrRefreshTourSpeedBuff()
        {
            if (Game1.player == null)
                return;

            var effects = new BuffEffects();
            effects.Speed.Value = 1.5f;

            var buff = new Buff(
                id: TourSpeedBuffId,
                source: "Valley Dreams",
                displaySource: "Valley Dreams",
                duration: 4500,
                effects: effects,
                displayName: _helper.Translation.Get("tour.buff.name"),
                description: _helper.Translation.Get("tour.buff.desc"))
            {
                visible = false
            };

            Game1.player.applyBuff(buff);
        }

        private static void RemoveTourSpeedBuff()
        {
            if (Game1.player?.buffs != null && Game1.player.hasBuff(TourSpeedBuffId))
                Game1.player.buffs.Remove(TourSpeedBuffId);
        }

        private string ResolveVanillaMapPath(string? farmTypeId, string? explicitMapPath)
        {
            var candidates = new List<string>();

            switch (farmTypeId)
            {
                case "0": candidates.Add("Maps\\Farm"); break;
                case "1": candidates.Add("Maps\\Farm_Fishing"); break;
                case "2": candidates.Add("Maps\\Farm_Foraging"); break;
                case "3": candidates.Add("Maps\\Farm_Mining"); break;
                case "4": candidates.Add("Maps\\Farm_Combat"); break;
                case "5": candidates.Add("Maps\\Farm_FourCorners"); break;
                case "6": candidates.Add("Maps\\Farm_Beach"); break;
                case "MeadowlandsFarm": candidates.Add("Maps\\Farm_Meadowlands"); break;
            }

            if (!string.IsNullOrWhiteSpace(explicitMapPath))
                candidates.Add(explicitMapPath);

            candidates.Add("Maps\\Farm");

            foreach (string candidate in candidates)
            {
                try
                {
                    if (Game1.content.Load<xTile.Map>(candidate) != null)
                        return candidate;
                }
                catch { }
            }

            return "Maps\\Farm";
        }

        private void PopulateTourLocation(GameLocation tourLoc, DreamFarmSnapshot snap)
        {
            if (snap.Buildings != null)
            {
                int shedCounter = 0;
                foreach (DreamBuilding b in snap.Buildings)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(b.BuildingType) ||
                            Game1.buildingData == null ||
                            !Game1.buildingData.ContainsKey(b.BuildingType))
                            continue;

                        var tile = new Vector2(b.TileX, b.TileY);
                        Building? instance = Building.CreateInstanceFromId(b.BuildingType, tile)
                            ?? new Building(b.BuildingType, tile);

                        instance.daysOfConstructionLeft.Value = 0;
                        if (!string.IsNullOrWhiteSpace(b.SkinId))
                            instance.skinId.Value = b.SkinId;

                        ApplyPaint(instance, b);
                        instance.load();
                        instance.resetTexture();
                        tourLoc.buildings.Add(instance);

                        if (b.BuildingType.Contains("Shed", StringComparison.OrdinalIgnoreCase) && snap.ShedInteriors != null && snap.ShedInteriors.Count > 0)
                        {
                            DreamInteriorSnapshot? matched = null;
                            foreach (DreamInteriorSnapshot candidate in snap.ShedInteriors)
                            {
                                if (candidate.SourceBuildingTileX == b.TileX && candidate.SourceBuildingTileY == b.TileY)
                                {
                                    matched = candidate;
                                    break;
                                }
                            }

                            if (matched == null && shedCounter < snap.ShedInteriors.Count)
                                matched = snap.ShedInteriors[shedCounter];

                            if (matched != null)
                            {
                                Point doorTile = instance.getPointForHumanDoor();
                                _shedDoors.Add((doorTile, matched, shedCounter));
                                shedCounter++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _monitor.Log($"[ValleyDreams] Skipped building '{b.BuildingType}': {ex.Message}", LogLevel.Trace);
                    }
                }
            }

            if (snap.Flooring != null)
            {
                foreach (DreamFlooring fl in snap.Flooring)
                {
                    try
                    {
                        var tile = new Vector2(fl.TileX, fl.TileY);
                        if (tourLoc.isTileOnMap(tile))
                            tourLoc.terrainFeatures[tile] = new Flooring(string.IsNullOrWhiteSpace(fl.WhichFloor) ? "0" : fl.WhichFloor);
                    }
                    catch { }
                }
            }

            if (snap.Trees != null)
            {
                foreach (DreamTree t in snap.Trees)
                {
                    try
                    {
                        var tile = new Vector2(t.TileX, t.TileY);
                        if (!tourLoc.isTileOnMap(tile))
                            continue;

                        var tree = new Tree(string.IsNullOrWhiteSpace(t.TreeType) ? "1" : t.TreeType, Math.Clamp(t.GrowthStage, 0, 5));
                        tree.stump.Value = t.Stump;
                        tourLoc.terrainFeatures[tile] = tree;
                    }
                    catch { }
                }
            }

            if (snap.FruitTrees != null)
            {
                foreach (DreamFruitTree ft in snap.FruitTrees)
                {
                    try
                    {
                        var tile = new Vector2(ft.TileX, ft.TileY);
                        if (tourLoc.isTileOnMap(tile) && !string.IsNullOrWhiteSpace(ft.TreeId))
                            tourLoc.terrainFeatures[tile] = new FruitTree(ft.TreeId, Math.Clamp(ft.GrowthStage, 0, 4));
                    }
                    catch { }
                }
            }

            if (snap.Crops != null)
            {
                foreach (DreamCrop c in snap.Crops)
                {
                    try
                    {
                        var tile = new Vector2(c.TileX, c.TileY);
                        if (!tourLoc.isTileOnMap(tile) || string.IsNullOrWhiteSpace(c.SeedId))
                            continue;

                        var dirt = new HoeDirt(c.Watered ? HoeDirt.watered : HoeDirt.dry, tourLoc);
                        var crop = new Crop(c.SeedId, c.TileX, c.TileY, tourLoc);
                        if (c.FullyGrown)
                            crop.growCompletely();
                        else if (crop.phaseDays != null && crop.phaseDays.Count > 0)
                        {
                            crop.currentPhase.Value = Math.Clamp(c.CurrentPhase, 0, crop.phaseDays.Count - 1);
                            crop.fullyGrown.Value = false;
                        }

                        crop.updateDrawMath(tile);
                        dirt.crop = crop;
                        tourLoc.terrainFeatures[tile] = dirt;
                    }
                    catch { }
                }
            }

            if (snap.Grass != null)
            {
                foreach (DreamGrass g in snap.Grass)
                {
                    try
                    {
                        var tile = new Vector2(g.TileX, g.TileY);
                        if (!tourLoc.isTileOnMap(tile) || tourLoc.terrainFeatures.ContainsKey(tile))
                            continue;

                        var grass = new Grass(g.GrassType, Math.Clamp(g.NumberOfWeeds, 1, 4));
                        grass.loadSprite();
                        tourLoc.terrainFeatures[tile] = grass;
                    }
                    catch { }
                }
            }

            if (snap.Furniture != null)
            {
                foreach (DreamFurniture f in snap.Furniture)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(f.QualifiedItemId) || !ItemRegistry.Exists(f.QualifiedItemId))
                            continue;

                        var tile = new Vector2(f.TileX, f.TileY);
                        if (!tourLoc.isTileOnMap(tile))
                            continue;

                        Furniture? furn = ItemRegistry.Create<Furniture>(f.QualifiedItemId, allowNull: true);
                        if (furn == null)
                            continue;

                        furn.TileLocation = tile;
                        furn.currentRotation.Value = f.CurrentRotation;
                        furn.updateRotation();

                        if (!string.IsNullOrWhiteSpace(f.HeldObjectQualifiedId) && ItemRegistry.Exists(f.HeldObjectQualifiedId))
                        {
                            try
                            {
                                StardewValley.Object? held = ItemRegistry.Create<StardewValley.Object>(f.HeldObjectQualifiedId, allowNull: true);
                                if (held != null)
                                    furn.SetHeldObject(held);
                            }
                            catch { }
                        }

                        tourLoc.furniture.Add(furn);
                    }
                    catch { }
                }
            }

            if (snap.Objects != null)
            {
                foreach (DreamObject o in snap.Objects)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(o.QualifiedItemId) || !ItemRegistry.Exists(o.QualifiedItemId))
                            continue;

                        var tile = new Vector2(o.TileX, o.TileY);
                        if (!tourLoc.isTileOnMap(tile))
                            continue;

                        StardewValley.Object? obj = ItemRegistry.Create<StardewValley.Object>(o.QualifiedItemId, allowNull: true);
                        if (obj == null)
                            continue;

                        obj.TileLocation = tile;
                        obj.Flipped = o.Flipped;
                        tourLoc.objects[tile] = obj;
                    }
                    catch { }
                }
            }
        }

        private static void ApplyPaint(Building instance, DreamBuilding data)
        {
            if (data.PaintBuildingColor == null && data.PaintRoofColor == null && data.PaintTrimColor == null)
                return;

            BuildingPaintColor paint = instance.netBuildingPaintColor.Value ?? new BuildingPaintColor();
            if (data.PaintBuildingColor != null)
            {
                paint.Color1Default.Value = false;
                paint.Color1Hue.Value = data.PaintBuildingColor.Hue;
                paint.Color1Saturation.Value = data.PaintBuildingColor.Saturation;
                paint.Color1Lightness.Value = data.PaintBuildingColor.Lightness;
            }

            if (data.PaintRoofColor != null)
            {
                paint.Color2Default.Value = false;
                paint.Color2Hue.Value = data.PaintRoofColor.Hue;
                paint.Color2Saturation.Value = data.PaintRoofColor.Saturation;
                paint.Color2Lightness.Value = data.PaintRoofColor.Lightness;
            }

            if (data.PaintTrimColor != null)
            {
                paint.Color3Default.Value = false;
                paint.Color3Hue.Value = data.PaintTrimColor.Hue;
                paint.Color3Saturation.Value = data.PaintTrimColor.Saturation;
                paint.Color3Lightness.Value = data.PaintTrimColor.Lightness;
            }

            instance.netBuildingPaintColor.Value = paint;
        }

        private Point ResolveHostSignTile(GameLocation tourLoc, DreamHostSign? hostSign)
        {
            Point candidate = hostSign != null
                ? new Point(hostSign.TileX, hostSign.TileY)
                : new Point(67, 16);

            bool blocksProtected =
                !tourLoc.isTileOnMap(candidate) ||
                (Math.Abs(candidate.X - _houseDoorTile.X) <= 1 && Math.Abs(candidate.Y - _houseDoorTile.Y) <= 1) ||
                candidate == new Point(68, 16) ||
                candidate == DefaultSpawnTile ||
                candidate == ReturnPostTile;

            if (blocksProtected)
                candidate = new Point(67, 16);

            ClearTileObstacles(tourLoc, candidate);
            return candidate;
        }

        private static Point EnsureWalkableSpawnTile(GameLocation tourLoc)
        {
            Point[] candidates =
            {
                DefaultSpawnTile,
                new Point(73, 15),
                new Point(74, 16),
                new Point(72, 15),
                FallbackPorchSpawnTile,
                new Point(64, 18)
            };

            foreach (Point c in candidates)
            {
                if (!tourLoc.isTileOnMap(c))
                    continue;

                var vec = new Vector2(c.X, c.Y);
                if (!IsCoveredByBuilding(tourLoc, c) &&
                    !tourLoc.objects.ContainsKey(vec) &&
                    tourLoc.isTileLocationOpen(vec))
                {
                    return c;
                }
            }

            ClearTileObstacles(tourLoc, FallbackPorchSpawnTile);
            return FallbackPorchSpawnTile;
        }

        private static bool IsCoveredByBuilding(GameLocation location, Point tile)
        {
            foreach (Building b in location.buildings)
            {
                if (tile.X >= b.tileX.Value &&
                    tile.X < b.tileX.Value + b.tilesWide.Value &&
                    tile.Y >= b.tileY.Value &&
                    tile.Y < b.tileY.Value + b.tilesHigh.Value)
                {
                    return true;
                }
            }

            return false;
        }

        private static void ClearTileObstacles(GameLocation location, Point tile)
        {
            var vec = new Vector2(tile.X, tile.Y);
            location.objects.Remove(vec);

            if (location.terrainFeatures.TryGetValue(vec, out TerrainFeature? tf) && tf is not Flooring)
                location.terrainFeatures.Remove(vec);
        }

        private int RemoveExistingTourLocations()
        {
            int removed = 0;
            if (Game1.locations == null)
                return 0;

            for (int i = Game1.locations.Count - 1; i >= 0; i--)
            {
                string? name = Game1.locations[i]?.Name;
                if (name != null && name.StartsWith(TourLocationName, StringComparison.OrdinalIgnoreCase))
                {
                    Game1.locations.RemoveAt(i);
                    removed++;
                }
            }

            return removed;
        }

        private static bool IsTargetingDoorTile(Vector2 playerTile, Vector2 cursorTile, Vector2 grabTile, Point doorTile)
        {
            var doorVec = new Vector2(doorTile.X, doorTile.Y);
            float dist = Vector2.Distance(playerTile, doorVec);
            bool cursorHit =
                ((int)cursorTile.X == doorTile.X && ((int)cursorTile.Y == doorTile.Y || (int)cursorTile.Y == doorTile.Y - 1)) ||
                ((int)grabTile.X == doorTile.X && (int)grabTile.Y == doorTile.Y);

            if (cursorHit && dist <= 3.0f)
                return true;

            return dist <= 1.75f && playerTile.Y >= doorTile.Y && Math.Abs(playerTile.X - doorTile.X) <= 1.0f;
        }

        private static bool IsTargetingTile(
            Vector2 playerTile,
            Vector2 cursorTile,
            Vector2 grabTile,
            Point targetTile,
            bool allowOneAbove)
        {
            var targetVec = new Vector2(targetTile.X, targetTile.Y);
            float dist = Vector2.Distance(playerTile, targetVec);

            bool cursorHit =
                ((int)cursorTile.X == targetTile.X && (int)cursorTile.Y == targetTile.Y) ||
                ((int)grabTile.X == targetTile.X && (int)grabTile.Y == targetTile.Y) ||
                (allowOneAbove && (int)cursorTile.X == targetTile.X && (int)cursorTile.Y == targetTile.Y - 1);

            if (cursorHit && dist <= 3.5f)
                return true;

            return dist <= 1.85f;
        }

        private void DrawReturnPost(SpriteBatch b, Vector2 playerTile)
        {
            if (_returnPostTexture == null)
                return;

            Vector2 worldPos = new(ReturnPostTile.X * Game1.tileSize, (ReturnPostTile.Y - 1) * Game1.tileSize);
            Vector2 localPos = Game1.GlobalToLocal(Game1.viewport, worldPos);
            float depth = ((ReturnPostTile.Y + 1) * Game1.tileSize) / 10000f;

            float pulse = (float)(0.55 + 0.35 * Math.Sin(ModEntry.CurrentTick * 0.07));
            Color haloColor = Color.Lerp(new Color(64, 214, 208), new Color(255, 224, 112), pulse) * 0.42f;
            b.Draw(
                Game1.staminaRect,
                new Rectangle((int)localPos.X + 8, (int)localPos.Y + 6, 48, 48),
                null,
                haloColor,
                0f,
                Vector2.Zero,
                SpriteEffects.None,
                Math.Max(0f, depth - 0.001f));

            b.Draw(_returnPostTexture, localPos, null, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth);

            if (!_photoMode && Context.IsPlayerFree && Vector2.Distance(playerTile, new Vector2(ReturnPostTile.X, ReturnPostTile.Y)) <= 3.5f)
            {
                DrawFloatingLabel(b, localPos + new Vector2(32f, -18f), _helper.Translation.Get("busstop.return.label"), depth + 0.01f);
            }
        }

        private void DrawHostSign(SpriteBatch b, Vector2 playerTile)
        {
            if (_hostSignTexture == null)
                return;

            Vector2 worldPos = new(ActiveHostSignTile.X * Game1.tileSize, (ActiveHostSignTile.Y - 0.5f) * Game1.tileSize);
            Vector2 localPos = Game1.GlobalToLocal(Game1.viewport, worldPos);
            float depth = ((ActiveHostSignTile.Y + 1) * Game1.tileSize) / 10000f;

            b.Draw(_hostSignTexture, localPos, null, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth);

            if (!_photoMode && Context.IsPlayerFree && Vector2.Distance(playerTile, new Vector2(ActiveHostSignTile.X, ActiveHostSignTile.Y)) <= 3.5f)
            {
                DrawFloatingLabel(b, localPos + new Vector2(32f, -16f), _helper.Translation.Get("hostsign.label"), depth + 0.01f);
            }
        }

        private static void DrawFloatingLabel(SpriteBatch b, Vector2 centerTop, string label, float depth)
        {
            SpriteFont font = Game1.smallFont;
            Vector2 size = font.MeasureString(label);
            int padX = 12;
            int padY = 6;
            int boxW = (int)size.X + padX * 2;
            int boxH = (int)size.Y + padY * 2;
            int x = (int)(centerTop.X - boxW / 2f);
            int y = (int)(centerTop.Y - boxH);

            b.Draw(Game1.staminaRect, new Rectangle(x - 2, y - 2, boxW + 4, boxH + 4), null, new Color(76, 46, 24) * 0.92f, 0f, Vector2.Zero, SpriteEffects.None, depth);
            b.Draw(Game1.staminaRect, new Rectangle(x, y, boxW, boxH), null, new Color(252, 240, 206) * 0.95f, 0f, Vector2.Zero, SpriteEffects.None, depth + 0.0005f);
            b.DrawString(font, label, new Vector2(x + padX, y + padY), new Color(62, 34, 18), 0f, Vector2.Zero, 1f, SpriteEffects.None, depth + 0.001f);
        }

        private string LocalizeSeason(string? season)
        {
            string key = (season ?? "spring").Trim().ToLowerInvariant() switch
            {
                "summer" => "season.summer",
                "fall" => "season.fall",
                "winter" => "season.winter",
                _ => "season.spring"
            };
            return _helper.Translation.Get(key);
        }

        private static Color GetSeasonColor(string? season)
        {
            return (season ?? "spring").Trim().ToLowerInvariant() switch
            {
                "summer" => new Color(218, 134, 34),
                "fall" => new Color(182, 86, 42),
                "winter" => new Color(62, 136, 192),
                _ => new Color(64, 152, 82)
            };
        }

        private void EnsureTextures()
        {
            if (Game1.graphics?.GraphicsDevice == null)
                return;

            if (_returnPostTexture == null || _returnPostTexture.IsDisposed)
                _returnPostTexture = BuildReturnPostTexture(Game1.graphics.GraphicsDevice);

            if (_hostSignTexture == null || _hostSignTexture.IsDisposed)
                _hostSignTexture = BuildHostSignTexture(Game1.graphics.GraphicsDevice);
        }

        private static Texture2D BuildReturnPostTexture(GraphicsDevice device)
        {
            const int w = 16;
            const int h = 32;
            var pixels = new Color[w * h];
            void Fill(int x0, int y0, int x1, int y1, Color c)
            {
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        if (x >= 0 && x < w && y >= 0 && y < h)
                            pixels[y * w + x] = c;
            }

            Fill(4, 29, 11, 31, new Color(0, 0, 0, 70));
            Fill(7, 13, 8, 30, new Color(118, 72, 40));
            Fill(8, 13, 8, 30, new Color(92, 54, 28));
            Fill(2, 3, 13, 14, new Color(56, 36, 22));
            Fill(3, 4, 12, 13, new Color(36, 166, 174));
            Fill(4, 5, 11, 12, new Color(246, 214, 108));
            Fill(5, 7, 10, 10, new Color(36, 132, 150));
            Fill(6, 8, 7, 8, new Color(224, 248, 255));
            Fill(9, 8, 9, 8, new Color(224, 248, 255));
            Fill(6, 11, 6, 11, new Color(46, 36, 32));
            Fill(9, 11, 9, 11, new Color(46, 36, 32));

            var tex = new Texture2D(device, w, h);
            tex.SetData(pixels);
            return tex;
        }

        private static Texture2D BuildHostSignTexture(GraphicsDevice device)
        {
            const int w = 16;
            const int h = 24;
            var pixels = new Color[w * h];
            void Fill(int x0, int y0, int x1, int y1, Color c)
            {
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        if (x >= 0 && x < w && y >= 0 && y < h)
                            pixels[y * w + x] = c;
            }

            Fill(4, 21, 11, 23, new Color(0, 0, 0, 65));
            Fill(7, 14, 8, 22, new Color(116, 70, 38));
            Fill(2, 4, 13, 14, new Color(84, 50, 26));
            Fill(3, 5, 12, 13, new Color(204, 152, 92));
            Fill(4, 6, 11, 12, new Color(242, 222, 174));
            Fill(5, 8, 10, 8, new Color(118, 74, 42));
            Fill(5, 10, 9, 10, new Color(118, 74, 42));

            var tex = new Texture2D(device, w, h);
            tex.SetData(pixels);
            return tex;
        }

        private static void PlaySafeSound(string primaryCue, string fallbackCue)
        {
            if (Game1.soundBank == null)
                return;

            if (Game1.soundBank.Exists(primaryCue))
                Game1.playSound(primaryCue);
            else if (Game1.soundBank.Exists(fallbackCue))
                Game1.playSound(fallbackCue);
        }

        private static string TrimTextToWidth(SpriteFont font, string text, int maxWidth)
        {
            if (maxWidth <= 20 || font.MeasureString(text).X <= maxWidth)
                return text;

            const string ellipsis = "...";
            int len = text.Length;
            while (len > 3 && font.MeasureString(text.Substring(0, len) + ellipsis).X > maxWidth)
                len--;

            return text.Substring(0, len) + ellipsis;
        }

        public void Dispose()
        {
            if (_returnPostTexture != null && !_returnPostTexture.IsDisposed)
                _returnPostTexture.Dispose();

            if (_hostSignTexture != null && !_hostSignTexture.IsDisposed)
                _hostSignTexture.Dispose();

            _returnPostTexture = null;
            _hostSignTexture = null;
        }
    }
}
