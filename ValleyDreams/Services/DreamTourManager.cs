using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buffs;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.GameData.Characters;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.UI;
using ValleyDreams.Watercolor;

namespace ValleyDreams.Services
{
    public sealed class DreamTourManager : IDisposable
    {
        public const string TourLocationName = "ValleyDreams_Tour";
        public const string TourHouseLocationName = "ValleyDreams_Tour_House";
        public const string TourShedLocationPrefix = "ValleyDreams_Tour_Shed_";
        public const string TourSpeedBuffId = "Juxxan3.ValleyDreams.TourStroll";
        private const string BlockedWarpPlaceholder = "ValleyDreamsBlockedWarp";

        public static readonly Point DefaultSpawnTile = new(74, 15);
        public static readonly Point FallbackPorchSpawnTile = new(64, 17);
        public static readonly Point ReturnPostTile = new(76, 14);

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly DreamCatalogService _catalog;
        private readonly DreamHostCompanionService _hostCompanion;
        private readonly DreamCreatureGreeter _greeter = new();
        private DreamEntranceMenu? _entrance;
        private DreamFarewellMenu? _farewell;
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

        // v1.3.1 anti-escape safety net: last ephemeral interior entered and a pending bounce-back from Cellar/FarmHouse
        private string? _lastInteriorLocationName;
        private Point _lastInteriorSpawnTile = new(3, 9);
        private bool _pendingEscapeBounce;
        private ulong _lastBlockedWarpHudTick;

        // v1.3.2 (O4): silent-skip counter per tour/interior build (emits one Trace summary instead of empty catches)
        private int _tourSkipCount;

        // v1.3.2 (B2): cached Tour HUD layout & floating label measurements (rebuilt only on state/viewport/language change)
        private sealed class CachedHudButton
        {
            public Rectangle Bounds;
            public DreamIconKind Icon;
            public Rectangle IconRect;
            public string FittedLabel = string.Empty;
            public Vector2 TextPos;
            public Color BaseColor;
            public Color IconColor;
            public string Tooltip = string.Empty;
        }

        private readonly List<CachedHudButton> _cachedHudButtons = new();
        private Rectangle _cachedHudBarRect;
        private string _cachedHudHeaderText = string.Empty;
        private Vector2 _cachedHudHeaderPos;
        private Rectangle _cachedSeasonPillRect;
        private string _cachedSeasonPillText = string.Empty;
        private Vector2 _cachedSeasonPillTextPos;
        private Color _cachedSeasonPillColor;
        private bool _cachedHasPausedPill;
        private Rectangle _cachedPausedPillRect;
        private string _cachedPausedPillText = string.Empty;
        private Vector2 _cachedPausedPillTextPos;
        private bool _cachedHasCodePill;
        private Rectangle _cachedCodePillRect;
        private string _cachedCodePillText = string.Empty;
        private Vector2 _cachedCodePillTextPos;

        private bool _hudCacheValid;
        private int _hudCacheViewportW;
        private LocalizedContentManager.LanguageCode _hudCacheLang;
        private string? _hudCacheDreamId;
        private bool _hudCacheIsFav;
        private bool _hudCachePaused;
        private bool _hudCacheInsideInterior;
        private int _hudCacheHearts;
        private bool _hudCacheMyHearted;
        private bool _hudCacheMyVoted;
        private string? _hudCacheMyKudos;
        private int _hudCacheRemVotes;
        private int _hudCacheMaxVotes;
        private bool _hudCacheAlreadyReported;
        private bool _hudCacheConfirmReport;
        private bool _hudCacheHostFollowing;

        private string _cachedPhotoRestoreLabel = string.Empty;
        private Vector2 _cachedPhotoRestoreTextPos;
        private LocalizedContentManager.LanguageCode _photoCacheLang;

        private LocalizedContentManager.LanguageCode _floatingLabelLang;
        private string _cachedHouseDoorLabel = string.Empty;
        private Vector2 _cachedHouseDoorLabelSize;
        private string _cachedShedDoorLabel = string.Empty;
        private Vector2 _cachedShedDoorLabelSize;
        private string _cachedReturnPostLabel = string.Empty;
        private Vector2 _cachedReturnPostLabelSize;
        private string _cachedHostSignLabel = string.Empty;
        private Vector2 _cachedHostSignLabelSize;

        // Interactive HUD button hitboxes (in UI viewport space)
        private Rectangle _btnFavBounds;
        private Rectangle _btnNextBounds;
        private Rectangle _btnAlbumBounds;
        private Rectangle _btnHostBounds;
        private Rectangle _btnPhotoBounds;
        private Rectangle _btnPaintBounds;
        private Rectangle _btnHeartBounds;
        private Rectangle _btnVoteBounds;
        private Rectangle _btnKudosBounds;
        private Rectangle _btnReportBounds;
        private Rectangle _btnExitInteriorBounds;
        private Rectangle _btnLeaveBounds;
        private Rectangle _photoRestoreBounds;

        private Action<string>? _reportCloudDreamCallback;
        private Func<string, bool>? _hasReportedCallback;
        private Action<string, Action<CommunityActionResult>>? _toggleHeartCallback;
        private Action<string, Action<CommunityActionResult>>? _toggleVoteCallback;
        private Action<string, string, Action<CommunityActionResult>>? _sendKudosCallback;
        private string? _pendingHudReportCode;

        public DreamCatalogEntry? ActiveEntry { get; private set; }

        public Point ActiveReturnPostTile { get; private set; } = ReturnPostTile;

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

        public void SetCloudCommunityHandlers(
            Action<string, Action<CommunityActionResult>> toggleHeartCallback,
            Action<string, Action<CommunityActionResult>> toggleVoteCallback,
            Action<string, string, Action<CommunityActionResult>> sendKudosCallback)
        {
            _toggleHeartCallback = toggleHeartCallback;
            _toggleVoteCallback = toggleVoteCallback;
            _sendKudosCallback = sendKudosCallback;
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

            // v1.3.2 (A4): ephemeral ValleyDreams_Tour* locations exist only locally; block Farmhands in co-op.
            if (Context.IsMultiplayer && !Context.IsMainPlayer)
            {
                PlaySafeSound("cancel", "smallSelect");
                DreamNotice.Show(_helper.Translation.Get("tour.coop_host_only"), HUDMessage.error_type);
                _monitor.Log("[ValleyDreams] Blocked Dream Tour start for multiplayer farmhand (Host-only in co-op).", LogLevel.Debug);
                return false;
            }

            if (IsCurtainDown)
                return false;

            return OpenEntrance(entry) || BuildAndEnter(entry, isDreaming: false);
        }

        /// <summary>v2.0.0: true while the visitor is falling asleep or waking up: nothing else can start until it ends.</summary>
        public bool IsCurtainDown => _entrance != null || _farewell != null;

        /// <summary>v2.0.0: where the postcards of the visits go.</summary>
        public DreamJournalService? Journal { get; set; }

        /// <summary>v2.0.0: sets up the easel right where the visitor stands.</summary>
        public Action? OpenEasel { get; set; }

        /// <summary>v2.0.0: the visitor falls asleep, and the farm is painted in front of them.</summary>
        private bool OpenEntrance(DreamCatalogEntry entry)
        {
            string style = _getConfig().DreamEntrance;
            if (string.Equals(style, DreamConfig.EntranceOff, StringComparison.OrdinalIgnoreCase) || Game1.eventUp || Game1.isWarping)
                return false;

            DreamFarmSnapshot snap = entry.Snapshot;
            bool isFirstTime = !_catalog.IsPainted(snap.Id);
            bool isLong = string.Equals(style, DreamConfig.EntranceAlways, StringComparison.OrdinalIgnoreCase) ||
                          (isFirstTime && !string.Equals(style, DreamConfig.EntranceShort, StringComparison.OrdinalIgnoreCase));

            if (Game1.activeClickableMenu != null)
                Game1.exitActiveMenu();

            string author = !string.IsNullOrWhiteSpace(snap.HostSign?.AuthorDisplay) ? snap.HostSign.AuthorDisplay : snap.AuthorName;
            _entrance = new DreamEntranceMenu(
                _monitor,
                isLong,
                fallsAsleep: !IsInAnyTourLocation,
                title: snap.FarmName,
                author: _helper.Translation.Get("entrance.author", new { author }),
                hint: _helper.Translation.Get("entrance.skip"),
                season: snap.Season,
                build: () => BuildAndEnter(entry, isDreaming: true),
                findLand: () => IsInExteriorTour && ReferenceEquals(ActiveEntry, entry) && !Game1.isWarping ? Game1.currentLocation : null,
                arrive: () =>
                {
                    _entrance = null;
                    _catalog.MarkPainted(snap.Id);
                    GreetVisitor();
                });
            Game1.activeClickableMenu = _entrance;
            return true;
        }

        /// <summary>v2.0.0: the visitor says goodbye: they wake up at the bus stop, with a postcard of what they were looking at.</summary>
        private void WakeUp()
        {
            if (IsCurtainDown || _leavingInProgress)
                return;

            if (!OpenFarewell())
                LeaveTour();
        }

        private bool OpenFarewell()
        {
            bool isOff = string.Equals(_getConfig().DreamEntrance, DreamConfig.EntranceOff, StringComparison.OrdinalIgnoreCase);
            if (isOff || Journal == null || ActiveEntry == null || !IsInAnyTourLocation || Game1.eventUp || Game1.isWarping || Game1.fadeToBlack)
                return false;

            DreamFarmSnapshot snap = ActiveEntry.Snapshot;
            DreamPostcard card = Journal.Draft(snap, PaintTechnique.Watercolor, isPaintedByHand: false);
            bool isNew = !Journal.IsFull && !Journal.HasCardOf(card.DreamCode);
            if (Game1.activeClickableMenu != null)
                Game1.exitActiveMenu();

            _farewell = new DreamFarewellMenu(
                _monitor,
                _helper.Translation,
                card,
                keep: isNew ? painting => Journal.Keep(card, painting) : null,
                leave: () => LeaveTour(isWaking: true),
                hasLeft: () => !IsInAnyTourLocation && !Game1.isWarping,
                arrive: isKept =>
                {
                    _farewell = null;
                    string farewell = isKept
                        ? _helper.Translation.Get("journal.kept", new { farm = card.FarmName })
                        : _helper.Translation.Get("tour.returned");
                    DreamNotice.Show(farewell, HUDMessage.newQuest_type);
                });
            Game1.activeClickableMenu = _farewell;
            return true;
        }

        /// <summary>v2.0.0: someone closed the curtain in the middle (another menu, the end of the day): it leaves nothing behind.</summary>
        private void TidyCurtains()
        {
            if (_entrance != null && !ReferenceEquals(Game1.activeClickableMenu, _entrance))
            {
                _entrance.Release();
                _entrance = null;
                if (IsInAnyTourLocation && !_leavingInProgress)
                    GreetVisitor();
            }

            if (_farewell != null && !ReferenceEquals(Game1.activeClickableMenu, _farewell))
            {
                _farewell.Release();
                _farewell = null;
                if (IsInAnyTourLocation && !_leavingInProgress)
                    LeaveTour();
            }
        }

        /// <summary>The day ends or the game closes: no ceremony goes on.</summary>
        private void DropCurtains()
        {
            IClickableMenu? open = Game1.activeClickableMenu;
            if (open != null && (ReferenceEquals(open, _entrance) || ReferenceEquals(open, _farewell)))
                Game1.activeClickableMenu = null;

            _entrance?.Release();
            _entrance = null;
            _farewell?.Release();
            _farewell = null;
        }

        private void GreetVisitor()
        {
            if (!IsInAnyTourLocation || ActiveEntry == null)
                return;

            string cornerMsg = _helper.Translation.Get("tour.welcome_corner", new
            {
                author = ActiveHostAuthor,
                message = ActiveHostMessage
            });
            DreamNotice.ShowGreeting(cornerMsg);
            _hostCompanion.Greet();
        }

        private bool BuildAndEnter(DreamCatalogEntry entry, bool isDreaming)
        {
            try
            {
                // v1.3.2 (M2): dismount cleanly before entering an ephemeral tour so the horse never enters the temporary map.
                if (Game1.player != null && Game1.player.isRidingHorse() && Game1.player.mount != null)
                    Game1.player.mount.dismount();

                _tourSkipCount = 0;
                _hudCacheValid = false;
                if (!isDreaming)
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

                // Render the Dream Farm in the CREATOR'S saved season without mutating the visitor's Game1.season
                ApplyCreatorSeasonOverride(tourLoc, snap.Season);

                _houseDoorTile = DetectFarmHouseDoorTile(tourLoc);
                Point rawReturnPost = DetectBusExitReturnPostTile(tourLoc, _houseDoorTile);

                tourLoc.warps.Clear();
                tourLoc.buildings.Clear();
                tourLoc.objects.Clear();
                tourLoc.terrainFeatures.Clear();
                tourLoc.furniture.Clear();
                DreamFarmLife.ClearMapNature(tourLoc, snap);

                // Apply custom terraformed terrain patches BEFORE populating buildings, crops, trees, and spawn
                DreamTerrainBridgeService.ApplyTerrainPatchesToTourFarm(tourLoc, snap.TerrainPatches);
                DreamFarmLife.LayPatio(tourLoc, snap, _monitor);

                _shedDoors.Clear();
                PopulateTourLocation(tourLoc, snap);

                // Refresh all seasonal tilesheets & terrain visuals using the creator's overridden season
                tourLoc.seasonUpdate(onLoad: true);
                tourLoc.updateSeasonalTileSheets();
                DreamTerrainBridgeService.ReapplyWaterFlagsAfterWarp(tourLoc, snap.TerrainPatches);
                DreamFarmLife.AddLand(tourLoc, snap, () => _tourSkipCount++);

                ActiveEntry = entry;
                _activeInteriorSnapshot = null;
                ActiveReturnPostTile = EnsureOpenReturnPostTile(tourLoc, rawReturnPost);
                ActiveHostSignTile = ResolveHostSignTile(tourLoc, snap.HostSign);
                ActiveHostAuthor = !string.IsNullOrWhiteSpace(snap.HostSign?.AuthorDisplay)
                    ? snap.HostSign.AuthorDisplay
                    : snap.AuthorName;
                ActiveHostMessage = !string.IsNullOrWhiteSpace(snap.HostSign?.Message)
                    ? snap.HostSign.Message
                    : (!string.IsNullOrWhiteSpace(snap.WelcomeMessage)
                        ? snap.WelcomeMessage
                        : _helper.Translation.Get("hostsign.default_message").ToString());

                Point spawnTile = EnsureWalkableSpawnTile(tourLoc, ActiveReturnPostTile, _houseDoorTile);
                ClearTileObstacles(tourLoc, ActiveReturnPostTile);
                ClearTileObstacles(tourLoc, new Point(ActiveReturnPostTile.X, ActiveReturnPostTile.Y + 1));
                ClearTileObstacles(tourLoc, spawnTile);
                DreamFarmLife.AddCreatures(tourLoc, snap, () => _tourSkipCount++);

                Game1.locations.Add(tourLoc);
                _leavingInProgress = false;
                _isTransitioningInterior = false;
                _interiorWarpCooldownTicks = 45;
                _photoMode = false;

                _catalog.MarkVisited(snap.Id);

                if (Game1.activeClickableMenu != null && !isDreaming)
                    Game1.exitActiveMenu();

                WarpInto(tourLoc, spawnTile, 3);

                // Spawn ephemeral Host Companion near entrance
                _hostCompanion.SpawnForTour(snap, tourLoc, spawnTile);

                // Apply custom farm music track if specified
                DreamMusicCatalog.ApplyTrackSafely(snap.MusicTrackId);

                if (_getConfig().TourWalkSpeedBoost)
                    ApplyOrRefreshTourSpeedBuff();

                if (!isDreaming)
                    GreetVisitor();

                _monitor.Log($"[ValleyDreams] Started ephemeral tour '{snap.FarmName}' (@{snap.AuthorName}) on {mapPath} (music={snap.MusicTrackId}, spawn={spawnTile}).", LogLevel.Info);
                if (_tourSkipCount > 0)
                    _monitor.Log($"[ValleyDreams] Tour build skipped {_tourSkipCount} non-critical item/detail operation(s) in '{TourLocationName}'.", LogLevel.Trace);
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
                DreamNotice.Show(_helper.Translation.Get("tour.failed"), HUDMessage.error_type);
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
                DreamNotice.Show(_helper.Translation.Get("tour.no_other_farms"), HUDMessage.newQuest_type);
                return false;
            }

            DreamCatalogEntry? next = _catalog.FindByIdOrIndex(nextId);
            if (next == null)
                return false;

            return StartTour(next);
        }

        public bool LeaveTour(bool lateReturn = false, bool isWaking = false)
        {
            if (!Context.IsWorldReady)
                return false;

            RemoveTourSpeedBuff();
            _hostCompanion.Clear();

            if (Game1.player != null && Game1.player.isRidingHorse() && Game1.player.mount != null)
                Game1.player.mount.dismount();

            if (!IsInAnyTourLocation)
            {
                RemoveExistingTourLocations();
                ActiveEntry = null;
                _activeInteriorSnapshot = null;
                _photoMode = false;
                _hudCacheValid = false;
                return false;
            }

            if (_leavingInProgress)
                return true;

            _leavingInProgress = true;
            _isTransitioningInterior = false;
            _photoMode = false;
            _pendingHudReportCode = null;
            _hudCacheValid = false;
            if (!isWaking)
            {
                PlaySafeSound("busDriveOff", "wand");
                if (Game1.activeClickableMenu != null)
                    Game1.exitActiveMenu();
            }

            Point returnTile = ResolveWalkableBusStopReturnTile();
            Game1.warpFarmer("BusStop", returnTile.X, returnTile.Y, 2);
            if (!isWaking)
                DreamNotice.Show(_helper.Translation.Get(lateReturn ? "tour.late_return" : "tour.returned"), HUDMessage.newQuest_type);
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
            WarpInto(exterior, safeReturn, 2);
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
                DreamNotice.Show(_helper.Translation.Get("tour.interior.not_included"), HUDMessage.newQuest_type);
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

            bool isCabin = shedSnap.InteriorKey.StartsWith("Cabin_", StringComparison.OrdinalIgnoreCase);
            string mapPath = ResolveInteriorMapPath(shedSnap, isHouse: isCabin);
            return EnterEphemeralInterior(
                locationName: $"{TourShedLocationPrefix}{index}",
                mapPath: mapPath,
                snapshot: shedSnap,
                returnExteriorTile: new Point(exteriorDoor.X, exteriorDoor.Y + 1),
                enterToast: _helper.Translation.Get(isCabin ? "tour.interior.entered_house" : "tour.interior.entered_shed", new { farm = ActiveEntry?.Snapshot?.FarmName ?? string.Empty }));
        }

        private sealed class EphemeralDreamInterior : DecoratableLocation
        {
            private readonly DreamInteriorSnapshot _snapshot;
            private readonly List<Rectangle> _wallRects;
            private readonly List<Rectangle> _floorRects;
            private readonly IMonitor _log;
            private readonly Action _onBlockedWarp;
            private readonly Action _onSkip;
            private readonly HashSet<string> _installedWallpaperSets;
            // v1.3.3: sealed cellar stair opening tiles (solid collision) and the step just above them (interaction notice)
            private readonly HashSet<Point> _blockedStairTiles = new();
            private readonly HashSet<Point> _stairNotifyTiles = new();

            public EphemeralDreamInterior(string mapPath, string locationName, DreamInteriorSnapshot snapshot, bool isHouse, IMonitor monitor, Action onBlockedWarp, Action onSkip)
                : base(mapPath, locationName)
            {
                _snapshot = snapshot;
                _log = monitor;
                _onBlockedWarp = onBlockedWarp;
                _onSkip = onSkip;
                _installedWallpaperSets = FarmCopySafetyRules.LoadInstalledCustomWallpaperFloorSets();
                IsOutdoors = false;
                IsFarm = false;

                _wallRects = BuildAreaList(snapshot.WallAreas, "Wall_");
                _floorRects = BuildAreaList(snapshot.FloorAreas, "Floor_");

                if (isHouse && _wallRects.Count == 0)
                    _wallRects = BuildFallbackFarmHouseWalls(snapshot);

                if (isHouse && _floorRects.Count == 0)
                    _floorRects = BuildFallbackFarmHouseFloors(snapshot);
            }

#pragma warning disable CS0618, CS0672
            public override List<Rectangle> getWalls()
            {
                return _wallRects.Count > 0 ? new List<Rectangle>(_wallRects) : base.getWalls();
            }
#pragma warning restore CS0618, CS0672

            public override List<Rectangle> getFloors()
            {
                return _floorRects.Count > 0 ? new List<Rectangle>(_floorRects) : base.getFloors();
            }

            public void ApplySavedWallpapersAndFloors(bool countSkips = true)
            {
                try
                {
                    ReadWallpaperAndFloorTileData();

                    if (_snapshot.Wallpapers != null && _snapshot.Wallpapers.Count > 0)
                    {
                        foreach (KeyValuePair<string, string> wp in _snapshot.Wallpapers)
                        {
                            // v1.3.3: skip modded wallpaper sets not present in Data/AdditionalWallpaperFlooring (0 SMAPI errors)
                            if (!FarmCopySafetyRules.IsWallpaperOrFloorAvailable(wp.Value, _installedWallpaperSets))
                            {
                                if (countSkips)
                                    _onSkip();
                                continue;
                            }

                            try
                            {
                                appliedWallpaper[wp.Key] = wp.Value;
                                SetWallpaper(wp.Value, wp.Key);
                            }
                            catch (Exception)
                            {
                                if (countSkips)
                                    _onSkip();
                            }
                        }
                        setWallpapers();
                    }

                    if (_snapshot.Floors != null && _snapshot.Floors.Count > 0)
                    {
                        foreach (KeyValuePair<string, string> fl in _snapshot.Floors)
                        {
                            // v1.3.3: skip modded floor sets not present in Data/AdditionalWallpaperFlooring (0 SMAPI errors)
                            if (!FarmCopySafetyRules.IsWallpaperOrFloorAvailable(fl.Value, _installedWallpaperSets))
                            {
                                if (countSkips)
                                    _onSkip();
                                continue;
                            }

                            try
                            {
                                appliedFloor[fl.Key] = fl.Value;
                                SetFloor(fl.Value, fl.Key);
                            }
                            catch (Exception)
                            {
                                if (countSkips)
                                    _onSkip();
                            }
                        }
                        setFloors();
                    }
                }
                catch (Exception ex)
                {
                    _log.Log($"[ValleyDreams] Could not apply saved wallpapers/floors in '{Name}': {ex.Message}", LogLevel.Trace);
                }
            }

            // v1.3.3: register sealed stair tiles so players can never walk past the bottom of cellar stairs into the black void.
            public void AddBlockedStairTile(Point tile)
            {
                _blockedStairTiles.Add(tile);
            }

            public void AddStairNotifyTile(Point tile)
            {
                _stairNotifyTiles.Add(tile);
            }

            public void FinalizeSealedStairTiles()
            {
                if (_blockedStairTiles.Count == 0)
                    return;

                foreach (Point blocked in _blockedStairTiles)
                    _stairNotifyTiles.Remove(blocked);
            }

            public bool IsTargetingBlockedStair(Vector2 playerTile, Vector2 cursorTile, Vector2 grabTile)
            {
                if (_blockedStairTiles.Count == 0 && _stairNotifyTiles.Count == 0)
                    return false;

                var cursorPt = new Point((int)cursorTile.X, (int)cursorTile.Y);
                var grabPt = new Point((int)grabTile.X, (int)grabTile.Y);
                var playerPt = new Point((int)playerTile.X, (int)playerTile.Y);

                if ((_blockedStairTiles.Contains(cursorPt) || _stairNotifyTiles.Contains(cursorPt)) &&
                    Vector2.Distance(playerTile, cursorTile) <= 2.6f)
                    return true;

                if (_blockedStairTiles.Contains(grabPt) || _stairNotifyTiles.Contains(grabPt))
                    return true;

                return _stairNotifyTiles.Contains(playerPt) && Game1.player?.FacingDirection == 2;
            }

            public override bool isCollidingPosition(
                Rectangle position,
                xTile.Dimensions.Rectangle viewport,
                bool isFarmer,
                int damagesFarmer,
                bool glider,
                Character character,
                bool pathfinding,
                bool projectile = false,
                bool ignoreCharacterRequirement = false,
                bool skipCollisionEffects = false)
            {
                if (isFarmer && _blockedStairTiles.Count > 0)
                {
                    int minX = (int)Math.Floor(position.Left / (double)Game1.tileSize);
                    int maxX = position.Width > 0 ? (int)Math.Floor((position.Right - 1) / (double)Game1.tileSize) : minX;
                    int minY = (int)Math.Floor(position.Top / (double)Game1.tileSize);
                    int maxY = position.Height > 0 ? (int)Math.Floor((position.Bottom - 1) / (double)Game1.tileSize) : minY;

                    for (int tx = minX; tx <= maxX; tx++)
                    {
                        for (int ty = minY; ty <= maxY; ty++)
                        {
                            if (_blockedStairTiles.Contains(new Point(tx, ty)))
                            {
                                if (!skipCollisionEffects && !pathfinding && !projectile)
                                    _onBlockedWarp();
                                return true;
                            }
                        }
                    }
                }

                return base.isCollidingPosition(position, viewport, isFarmer, damagesFarmer, glider, character, pathfinding, projectile, ignoreCharacterRequirement, skipCollisionEffects);
            }

            // v1.3.1 (C1): map TouchAction warps (cellar stairs, MagicWarp) must never leave an ephemeral Dream interior.
            public override void performTouchAction(string[] action, Vector2 playerStandingPosition)
            {
                if (IsBlockedWarpAction(action))
                {
                    _onBlockedWarp();
                    return;
                }

                base.performTouchAction(action, playerStandingPosition);
            }

            public override bool performAction(string[] action, Farmer who, xTile.Dimensions.Location tileLocation)
            {
                if (IsBlockedWarpAction(action))
                {
                    _onBlockedWarp();
                    return true;
                }

                return base.performAction(action, who, tileLocation);
            }

            protected override void resetLocalState()
            {
                base.resetLocalState();
                ApplySavedWallpapersAndFloors(countSkips: false);

                foreach (Furniture furn in furniture)
                {
                    if (furn == null)
                        continue;

                    try
                    {
                        furn.RecalculateBoundingBox();
                        furn.updateDrawPosition();
                        furn.actionOnPlayerEntryOrPlacement(this, dropDown: false);
                    }
                    catch (Exception)
                    {
                        _onSkip();
                    }
                }
            }

            private static List<Rectangle> BuildAreaList(Dictionary<string, DreamRectDto>? source, string prefix)
            {
                var indexed = new List<(int Index, Rectangle Rect)>();
                if (source == null || source.Count == 0)
                    return new List<Rectangle>();

                int fallbackOrder = 1000;
                foreach (KeyValuePair<string, DreamRectDto> pair in source)
                {
                    DreamRectDto dto = pair.Value;
                    if (dto == null)
                        continue;

                    int idx = fallbackOrder++;
                    if (pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(pair.Key.Substring(prefix.Length), out int parsed))
                    {
                        idx = parsed;
                    }

                    indexed.Add((idx, new Rectangle(dto.X, dto.Y, dto.Width, dto.Height)));
                }

                indexed.Sort((a, b) => a.Index.CompareTo(b.Index));
                var result = new List<Rectangle>(indexed.Count);
                foreach (var item in indexed)
                    result.Add(item.Rect);
                return result;
            }

            // Exact SDV 1.6.15 FarmHouse.getWalls() fallback verified from Stardew Valley.dll (including +15,+10 shift on UpgradeLevel >= 2)
            private static List<Rectangle> BuildFallbackFarmHouseWalls(DreamInteriorSnapshot snap)
            {
                var list = new List<Rectangle>();
                if (snap.UpgradeLevel == 0)
                {
                    list.Add(new Rectangle(1, 1, 10, 3));
                    return list;
                }

                if (snap.UpgradeLevel == 1)
                {
                    list.Add(new Rectangle(1, 1, 17, 3));
                    list.Add(new Rectangle(18, 6, 2, 2));
                    list.Add(new Rectangle(20, 1, 9, 3));
                    return list;
                }

                var renoSet = new HashSet<string>(snap.AppliedRenovations ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                list.Add(new Rectangle(1, 1, 12, 3));
                list.Add(new Rectangle(15, 1, 13, 3));
                list.Add(new Rectangle(13, 3, 2, 2));
                list.Add(new Rectangle(1, 10, 10, 3));
                list.Add(new Rectangle(13, 10, 8, 3));

                if (renoSet.Contains("renovation_bedroom_open"))
                {
                    list.Add(new Rectangle(21, 15, 0, 2));
                    list.Add(new Rectangle(21, 10, 13, 3));
                }
                else
                {
                    list.Add(new Rectangle(21, 15, 2, 2));
                    list.Add(new Rectangle(23, 10, 11, 3));
                }

                if (renoSet.Contains("renovation_southern_open"))
                {
                    list.Add(new Rectangle(23, 24, 3, 3));
                    list.Add(new Rectangle(31, 24, 3, 3));
                }
                else
                {
                    list.Add(Rectangle.Empty);
                    list.Add(Rectangle.Empty);
                }

                if (renoSet.Contains("renovation_corner_open"))
                {
                    list.Add(new Rectangle(30, 1, 9, 3));
                    list.Add(new Rectangle(28, 3, 2, 2));
                }
                else
                {
                    list.Add(Rectangle.Empty);
                    list.Add(Rectangle.Empty);
                }

                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != Rectangle.Empty)
                    {
                        Rectangle r = list[i];
                        r.Offset(15, 10);
                        list[i] = r;
                    }
                }

                return list;
            }

            // Exact SDV 1.6.15 FarmHouse.getFloors() fallback verified from Stardew Valley.dll (including +15,+10 shift on UpgradeLevel >= 2)
            private static List<Rectangle> BuildFallbackFarmHouseFloors(DreamInteriorSnapshot snap)
            {
                var list = new List<Rectangle>();
                if (snap.UpgradeLevel == 0)
                {
                    list.Add(new Rectangle(1, 3, 10, 9));
                    return list;
                }

                if (snap.UpgradeLevel == 1)
                {
                    list.Add(new Rectangle(1, 3, 6, 9));
                    list.Add(new Rectangle(7, 3, 11, 9));
                    list.Add(new Rectangle(18, 8, 2, 2));
                    list.Add(new Rectangle(20, 3, 9, 8));
                    return list;
                }

                var renoSet = new HashSet<string>(snap.AppliedRenovations ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                list.Add(new Rectangle(1, 3, 12, 6));
                list.Add(new Rectangle(15, 3, 13, 6));
                list.Add(new Rectangle(13, 5, 2, 2));
                list.Add(new Rectangle(0, 12, 10, 11));
                list.Add(new Rectangle(10, 12, 11, 9));

                if (renoSet.Contains("renovation_bedroom_open"))
                {
                    list.Add(new Rectangle(21, 17, 0, 2));
                    list.Add(new Rectangle(21, 12, 14, 11));
                }
                else
                {
                    list.Add(new Rectangle(21, 17, 2, 2));
                    list.Add(new Rectangle(23, 12, 12, 11));
                }

                if (renoSet.Contains("renovation_southern_open"))
                    list.Add(new Rectangle(23, 26, 11, 8));
                else
                    list.Add(Rectangle.Empty);

                if (renoSet.Contains("renovation_corner_open"))
                {
                    list.Add(new Rectangle(28, 5, 2, 3));
                    list.Add(new Rectangle(30, 3, 9, 6));
                }
                else
                {
                    list.Add(Rectangle.Empty);
                    list.Add(Rectangle.Empty);
                }

                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != Rectangle.Empty)
                    {
                        Rectangle r = list[i];
                        r.Offset(15, 10);
                        list[i] = r;
                    }
                }

                return list;
            }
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
                _tourSkipCount = 0;
                _isTransitioningInterior = true;
                _interiorWarpCooldownTicks = 45;

                GameLocation? exterior = Game1.getLocationFromName(TourLocationName);
                Point safeExteriorReturn = exterior != null
                    ? FindWalkableExteriorReturnTile(exterior, returnExteriorTile)
                    : returnExteriorTile;

                for (int i = Game1.locations.Count - 1; i >= 0; i--)
                {
                    GameLocation? old = Game1.locations[i];
                    if (string.Equals(old?.Name, locationName, StringComparison.OrdinalIgnoreCase))
                    {
                        RescueHorsesFromTourLocation(old);
                        RemoveTourLocationAt(i);
                    }
                }

                bool isHouse = locationName == TourHouseLocationName ||
                               snapshot.InteriorKey.StartsWith("Cabin_", StringComparison.OrdinalIgnoreCase);

                var interior = new EphemeralDreamInterior(mapPath, locationName, snapshot, isHouse, _monitor, NotifyBlockedTourWarp, () => _tourSkipCount++);

                // Apply FarmHouse/Cabin structural map overrides (cellar stairs, crib, renovations, spouse room)
                // BEFORE rewriting warps, reading wall/floor areas, and placing furniture so every room renders accurately.
                if (isHouse)
                    ApplyFarmHouseMapOverrides(interior, snapshot);

                // Capture all original exit warps targeting Farm FIRST so stair sealing never touches the main exit door.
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

                var exitWarpSet = new HashSet<Point>(originalExitWarpTiles);

                // v1.3.1 (C1) + v1.3.3: purge Back-layer TouchAction warps (cellar stairs) AND seal their collision
                // (Passable="F" + EphemeralDreamInterior._blockedStairTiles) so visitors cannot walk into the black void.
                int strippedTileWarps = StripInteriorWarpTileProperties(interior, exitWarpSet);
                if (strippedTileWarps > 0)
                    _monitor.Log($"[ValleyDreams] Neutralized and sealed {strippedTileWarps} map tile warp(s) in '{locationName}' (cellar stairs blocked).", LogLevel.Trace);

                // Clear ALL GameLocation.warps and rewrite the exits to ValleyDreams_Tour. Cellar stairs are NOT warps entries:
                // they are Back-layer TouchAction tile properties, purged above by StripInteriorWarpTileProperties and
                // blocked again at runtime by EphemeralDreamInterior.performTouchAction.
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
                interior.terrainFeatures.Clear();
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

                _lastInteriorLocationName = locationName;
                _lastInteriorSpawnTile = new Point(primaryExitTile.X, spawnY);

                WarpInto(interior, new Point(primaryExitTile.X, spawnY), 0);
                DreamNotice.Show(enterToast, HUDMessage.newQuest_type);
                if (_tourSkipCount > 0)
                    _monitor.Log($"[ValleyDreams] Interior build skipped {_tourSkipCount} non-critical item/detail operation(s) in '{locationName}'.", LogLevel.Trace);
                return true;
            }
            catch (Exception ex)
            {
                _isTransitioningInterior = false;
                _monitor.Log($"[ValleyDreams] Could not build ephemeral interior '{locationName}': {ex.Message}", LogLevel.Warn);
                DreamNotice.Show(_helper.Translation.Get("tour.failed"), HUDMessage.error_type);
                return false;
            }
        }

        /// <summary>True for map actions that would teleport the player (Warp, MagicWarp, LockedDoorWarp, WarpCommunityCenter...).</summary>
        private static bool IsBlockedWarpAction(string[]? action)
        {
            if (action == null || action.Length == 0)
                return false;

            string verb = (action[0] ?? string.Empty).Trim();
            return verb.Equals(BlockedWarpPlaceholder, StringComparison.OrdinalIgnoreCase) ||
                   verb.StartsWith("Warp", StringComparison.OrdinalIgnoreCase) ||
                   verb.StartsWith("MagicWarp", StringComparison.OrdinalIgnoreCase) ||
                   verb.StartsWith("LockedDoorWarp", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBlockedWarpPropertyValue(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            return IsBlockedWarpAction(ArgUtility.SplitBySpace(value.Trim()));
        }

        /// <summary>
        /// Removes Back "TouchAction" and Buildings "Action" warp properties from every tile of an ephemeral interior map,
        /// and seals the cellar stair opening (Passable="F" + EphemeralDreamInterior blocked tiles) so players cannot step into the void.
        /// </summary>
        private int StripInteriorWarpTileProperties(GameLocation interior, HashSet<Point> exitWarpTiles)
        {
            if (interior.Map == null)
                return 0;

            int stripped = 0;
            EphemeralDreamInterior? ephemeral = interior as EphemeralDreamInterior;
            xTile.Layers.Layer? backLayer = interior.Map.GetLayer("Back");

            (string Layer, string Property)[] targets =
            {
                ("Back", "TouchAction"),
                ("Buildings", "Action")
            };

            foreach ((string layerName, string propertyName) in targets)
            {
                xTile.Layers.Layer? layer = interior.Map.GetLayer(layerName);
                if (layer == null)
                    continue;

                bool isBackTouchWarp = string.Equals(layerName, "Back", StringComparison.Ordinal);

                for (int x = 0; x < layer.LayerWidth; x++)
                {
                    for (int y = 0; y < layer.LayerHeight; y++)
                    {
                        try
                        {
                            xTile.Tiles.Tile? tile = layer.Tiles[x, y];
                            if (tile == null)
                                continue;

                            bool wasBlockedWarp = false;

                            if (tile.Properties.TryGetValue(propertyName, out xTile.ObjectModel.PropertyValue? own) &&
                                IsBlockedWarpPropertyValue(own?.ToString()))
                            {
                                tile.Properties.Remove(propertyName);
                                stripped++;
                                wasBlockedWarp = true;
                            }

                            // Tilesheet-level properties cannot be removed per tile: shadow them with a harmless no-op value.
                            if (!tile.Properties.ContainsKey(propertyName) &&
                                tile.TileIndexProperties.TryGetValue(propertyName, out xTile.ObjectModel.PropertyValue? sheet) &&
                                IsBlockedWarpPropertyValue(sheet?.ToString()))
                            {
                                tile.Properties[propertyName] = BlockedWarpPlaceholder;
                                stripped++;
                                wasBlockedWarp = true;
                            }

                            if (wasBlockedWarp && isBackTouchWarp)
                                SealCellarWarpStairTile(ephemeral, backLayer, x, y, exitWarpTiles);
                        }
                        catch (Exception ex)
                        {
                            _monitor.Log($"[ValleyDreams] Could not inspect tile ({x},{y}) on '{layerName}' in '{interior.Name}': {ex.Message}", LogLevel.Trace);
                        }
                    }
                }
            }

            ephemeral?.FinalizeSealedStairTiles();
            return stripped;
        }

        private static void SealCellarWarpStairTile(
            EphemeralDreamInterior? ephemeral,
            xTile.Layers.Layer? backLayer,
            int x,
            int y,
            HashSet<Point> exitWarpTiles)
        {
            Point[] solidTiles =
            {
                new Point(x, y),
                new Point(x, y + 1)
            };

            foreach (Point pt in solidTiles)
            {
                if (exitWarpTiles.Contains(pt))
                    continue;

                ephemeral?.AddBlockedStairTile(pt);

                if (backLayer != null && pt.X >= 0 && pt.Y >= 0 && pt.X < backLayer.LayerWidth && pt.Y < backLayer.LayerHeight)
                {
                    xTile.Tiles.Tile? backTile = backLayer.Tiles[pt.X, pt.Y];
                    if (backTile != null)
                        backTile.Properties["Passable"] = "F";
                }
            }

            Point abovePt = new(x, y - 1);
            if (!exitWarpTiles.Contains(abovePt) && abovePt.Y >= 0)
                ephemeral?.AddStairNotifyTile(abovePt);
        }

        /// <summary>Clean localized HUD notice when a map warp (cellar stairs) is blocked inside a Dream Tour (~4s cooldown).</summary>
        private void NotifyBlockedTourWarp()
        {
            if (_lastBlockedWarpHudTick != 0 && ModEntry.CurrentTick - _lastBlockedWarpHudTick < 240)
                return;

            _lastBlockedWarpHudTick = ModEntry.CurrentTick;
            PlaySafeSound("cancel", "smallSelect");
            DreamNotice.Show(_helper.Translation.Get("tour.cellar_closed"), HUDMessage.error_type);
        }

        private void ApplyFarmHouseMapOverrides(DecoratableLocation interior, DreamInteriorSnapshot snap)
        {
            if (interior.Map == null || interior.Map.Layers.Count == 0)
                return;

            int baseMapW = interior.Map.Layers[0].LayerWidth;
            int baseMapH = interior.Map.Layers[0].LayerHeight;

            bool RectFitsMap(Rectangle r) =>
                r.Width > 0 && r.Height > 0 &&
                r.X >= 0 && r.Y >= 0 &&
                r.X + r.Width <= baseMapW &&
                r.Y + r.Height <= baseMapH;

            // Applies full-map sparse FarmHouse2 overlay assets exactly as FarmHouse.AddCellarTiles() & FarmHouse._ApplyRenovations() do in SDV 1.6.15.
            void TryApplySparseFullOverlay(string mapAsset, string overrideKey)
            {
                try
                {
                    string assetPath = mapAsset.StartsWith("Maps\\", StringComparison.OrdinalIgnoreCase) ||
                                       mapAsset.StartsWith("Maps/", StringComparison.OrdinalIgnoreCase)
                        ? mapAsset
                        : "Maps\\" + mapAsset;

                    xTile.Map? patchMap = Game1.content.Load<xTile.Map>(assetPath);
                    if (patchMap == null || patchMap.Layers.Count == 0)
                        return;

                    int w = Math.Min(patchMap.Layers[0].LayerWidth, baseMapW);
                    int h = Math.Min(patchMap.Layers[0].LayerHeight, baseMapH);
                    if (w <= 0 || h <= 0)
                        return;

                    var fullRect = new Rectangle(0, 0, w, h);
                    interior.ApplyMapOverride(patchMap, overrideKey, fullRect, fullRect);
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Skipped FarmHouse sparse overlay '{mapAsset}': {ex.Message}", LogLevel.Trace);
                }
            }

            // Applies cropped patch map (such as FarmHouse_Crib_0/1) to its exact destination rectangle.
            void TryApplyCroppedPatch(string mapAsset, string overrideKey, Rectangle dstRect)
            {
                if (!RectFitsMap(dstRect))
                    return;

                try
                {
                    string assetPath = mapAsset.StartsWith("Maps\\", StringComparison.OrdinalIgnoreCase) ||
                                       mapAsset.StartsWith("Maps/", StringComparison.OrdinalIgnoreCase)
                        ? mapAsset
                        : "Maps\\" + mapAsset;

                    xTile.Map? patchMap = Game1.content.Load<xTile.Map>(assetPath);
                    if (patchMap == null || patchMap.Layers.Count == 0)
                        return;

                    int patchW = patchMap.Layers[0].LayerWidth;
                    int patchH = patchMap.Layers[0].LayerHeight;
                    var srcRect = new Rectangle(0, 0, Math.Min(patchW, dstRect.Width), Math.Min(patchH, dstRect.Height));
                    if (srcRect.Width <= 0 || srcRect.Height <= 0)
                        return;

                    interior.ApplyMapOverride(patchMap, overrideKey, srcRect, new Rectangle(dstRect.X, dstRect.Y, srcRect.Width, srcRect.Height));
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Skipped FarmHouse patch '{mapAsset}' -> {dstRect}: {ex.Message}", LogLevel.Trace);
                }
            }

            // 1. Cellar stairs (UpgradeLevel >= 3): FarmHouse_Cellar is a full-map sparse overlay in SDV 1.6.15 (FarmHouse.AddCellarTiles)
            if (snap.UpgradeLevel >= 3)
                TryApplySparseFullOverlay("FarmHouse_Cellar", "cellar");

            // 2. Crib + all 8 SDV 1.6.15 FarmHouse renovations (UpgradeLevel >= 2)
            if (snap.UpgradeLevel >= 2)
            {
                // Exact SDV 1.6.15 crib destination rect verified from FarmHouse.GetCribBounds() + FarmHouse.UpdateChildRoom(): (30, 12, 3, 4)
                TryApplyCroppedPatch(
                    snap.CribStyle == 0 ? "FarmHouse_Crib_0" : "FarmHouse_Crib_1",
                    "crib",
                    new Rectangle(30, 12, 3, 4));

                var renoSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (snap.AppliedRenovations != null)
                {
                    foreach (string r in snap.AppliedRenovations)
                    {
                        if (!string.IsNullOrWhiteSpace(r))
                            renoSet.Add(r.Trim());
                    }
                }

                // Exact mail flags & sparse full-map overlay assets verified from FarmHouse._ApplyRenovations() in Stardew Valley.dll 1.6.15
                if (renoSet.Contains("renovation_bedroom_open"))
                    TryApplySparseFullOverlay("FarmHouse_Bedroom_Open", "bedroom_open");

                if (renoSet.Contains("renovation_southern_open"))
                    TryApplySparseFullOverlay("FarmHouse_SouthernRoom_Add", "southernroom_open");

                if (renoSet.Contains("renovation_corner_open"))
                    TryApplySparseFullOverlay("FarmHouse_CornerRoom_Add", "cornerroom_open");

                if (renoSet.Contains("renovation_dining_open"))
                    TryApplySparseFullOverlay("FarmHouse_DiningRoom_Add", "diningroom_open");

                if (renoSet.Contains("renovation_cubby_open"))
                    TryApplySparseFullOverlay("FarmHouse_Cubby_Add", "cubby_open");

                if (renoSet.Contains("renovation_farupperroom_open"))
                    TryApplySparseFullOverlay("FarmHouse_FarUpperRoom_Add", "farupperroom_open");

                if (renoSet.Contains("renovation_extendedcorner_open"))
                    TryApplySparseFullOverlay("FarmHouse_ExtendedCornerRoom_Add", "extendedcorner_open");

                if (renoSet.Contains("renovation_diningroomwall_open"))
                    TryApplySparseFullOverlay("FarmHouse_DiningRoomWall_Add", "diningroomwall_open");
                else if (renoSet.Contains("renovation_dining_open"))
                    TryApplySparseFullOverlay("FarmHouse_DiningRoomWall_Remove", "diningroomwall_open");
            }

            // 3. Spouse room: stamp spouseMap cleanly once at (cornerX, cornerY, srcRect.Width, srcRect.Height)
            if (snap.UpgradeLevel >= 1 && !string.IsNullOrWhiteSpace(snap.SpouseName))
            {
                try
                {
                    if (Game1.characterData != null &&
                        Game1.characterData.TryGetValue(snap.SpouseName, out CharacterData? charData) &&
                        charData?.SpouseRoom != null)
                    {
                        string rawAsset = string.IsNullOrWhiteSpace(charData.SpouseRoom.MapAsset)
                            ? "Maps\\spouseRooms"
                            : charData.SpouseRoom.MapAsset;
                        if (!rawAsset.StartsWith("Maps\\", StringComparison.OrdinalIgnoreCase) &&
                            !rawAsset.StartsWith("Maps/", StringComparison.OrdinalIgnoreCase))
                            rawAsset = "Maps\\" + rawAsset;

                        Rectangle srcRect = charData.SpouseRoom.MapSourceRect;
                        if (srcRect.Width <= 0 || srcRect.Height <= 0)
                            srcRect = CharacterSpouseRoomData.DefaultMapSourceRect;
                        if (srcRect.Width <= 0 || srcRect.Height <= 0)
                            srcRect = new Rectangle(0, 0, 6, 9);

                        int cornerX = snap.SpouseRoomCornerX > 0
                            ? snap.SpouseRoomCornerX
                            : (snap.UpgradeLevel == 1 ? 29 : 50);
                        int cornerY = snap.SpouseRoomCornerY > 0
                            ? snap.SpouseRoomCornerY
                            : (snap.UpgradeLevel == 1 ? 1 : 20);

                        var dstRect = new Rectangle(cornerX, cornerY, srcRect.Width, srcRect.Height);
                        bool alreadyMarked = interior.Map.Properties.ContainsKey("ValleyDreams_SpouseRoomApplied");

                        if (!alreadyMarked && RectFitsMap(dstRect))
                        {
                            xTile.Map? spouseMap = Game1.content.Load<xTile.Map>(rawAsset);
                            if (spouseMap != null)
                            {
                                interior.ApplyMapOverride(spouseMap, "spouse_room", srcRect, dstRect);
                                interior.Map.Properties["ValleyDreams_SpouseRoomApplied"] = "1";
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Skipped spouse room override for '{snap.SpouseName}': {ex.Message}", LogLevel.Trace);
                }
            }
        }

        private void PopulateInteriorLocation(DecoratableLocation interior, DreamInteriorSnapshot snap)
        {
            if (interior is EphemeralDreamInterior ephemeral)
            {
                ephemeral.ApplySavedWallpapersAndFloors();
            }
            else
            {
                try
                {
                    interior.ReadWallpaperAndFloorTileData();
                    HashSet<string> installedSets = FarmCopySafetyRules.LoadInstalledCustomWallpaperFloorSets();

                    if (snap.Wallpapers != null)
                    {
                        foreach (KeyValuePair<string, string> wp in snap.Wallpapers)
                        {
                            if (!FarmCopySafetyRules.IsWallpaperOrFloorAvailable(wp.Value, installedSets))
                            {
                                _tourSkipCount++;
                                continue;
                            }

                            try
                            {
                                interior.appliedWallpaper[wp.Key] = wp.Value;
                                interior.SetWallpaper(wp.Value, wp.Key);
                            }
                            catch (Exception)
                            {
                                _tourSkipCount++;
                            }
                        }
                        interior.setWallpapers();
                    }

                    if (snap.Floors != null)
                    {
                        foreach (KeyValuePair<string, string> fl in snap.Floors)
                        {
                            if (!FarmCopySafetyRules.IsWallpaperOrFloorAvailable(fl.Value, installedSets))
                            {
                                _tourSkipCount++;
                                continue;
                            }

                            try
                            {
                                interior.appliedFloor[fl.Key] = fl.Value;
                                interior.SetFloor(fl.Value, fl.Key);
                            }
                            catch (Exception)
                            {
                                _tourSkipCount++;
                            }
                        }
                        interior.setFloors();
                    }
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Minor wallpaper/floor error in interior '{snap.InteriorKey}': {ex.Message}", LogLevel.Trace);
                }
            }

            if (snap.Flooring != null)
            {
                foreach (DreamFlooring fl in snap.Flooring)
                {
                    try
                    {
                        var tile = new Vector2(fl.TileX, fl.TileY);
                        if (interior.isTileOnMap(tile))
                            interior.terrainFeatures[tile] = new Flooring(string.IsNullOrWhiteSpace(fl.WhichFloor) ? "0" : fl.WhichFloor);
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
                }
            }

            if (snap.Furniture != null)
            {
                foreach (DreamFurniture f in snap.Furniture)
                    PlaceFurnitureOnLocation(interior, f, isInterior: true);
            }

            if (snap.Objects != null)
            {
                foreach (DreamObject o in snap.Objects)
                    PlaceObjectOnLocation(interior, o);
            }
        }

        private void PlaceFurnitureOnLocation(GameLocation loc, DreamFurniture f, bool isInterior = false)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(f.QualifiedItemId) || !ItemRegistry.Exists(f.QualifiedItemId))
                    return;

                var tile = new Vector2(f.TileX, f.TileY);
                if (f.TileX < 0 || f.TileY < 0 || !loc.isTileOnMap(tile))
                    return;

                Furniture? furn = ItemRegistry.Create<Furniture>(f.QualifiedItemId, allowNull: true);
                if (furn == null)
                    return;

                furn.Location = loc;
                furn.InitializeAtTile(tile);

                if (f.CurrentRotation != 0)
                {
                    furn.currentRotation.Value = f.CurrentRotation;
                    furn.updateRotation();
                }

                furn.RecalculateBoundingBox();
                furn.updateDrawPosition();

                if (f.IsOn)
                    furn.IsOn = true;

                try { furn.addLights(); } catch (Exception) { _tourSkipCount++; }

                if (!string.IsNullOrWhiteSpace(f.HeldObjectQualifiedId) && ItemRegistry.Exists(f.HeldObjectQualifiedId))
                {
                    try
                    {
                        StardewValley.Object? held = ItemRegistry.Create<StardewValley.Object>(f.HeldObjectQualifiedId, allowNull: true);
                        if (held != null)
                        {
                            held.Location = loc;
                            if (held is Furniture heldFurn)
                            {
                                heldFurn.InitializeAtTile(tile);
                                if (f.HeldObjectRotation != 0)
                                {
                                    heldFurn.currentRotation.Value = f.HeldObjectRotation;
                                    heldFurn.updateRotation();
                                }
                                heldFurn.RecalculateBoundingBox();
                                heldFurn.updateDrawPosition();
                            }
                            else
                            {
                                held.TileLocation = tile;
                            }

                            furn.SetHeldObject(held);
                        }
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
                }

                if (furn is FishTankFurniture tank && f.HeldItemIds != null && f.HeldItemIds.Count > 0)
                {
                    try
                    {
                        foreach (string itemQid in f.HeldItemIds)
                        {
                            if (string.IsNullOrWhiteSpace(itemQid) || !ItemRegistry.Exists(itemQid))
                                continue;

                            Item? tankItem = ItemRegistry.Create(itemQid, allowNull: true);
                            if (tankItem != null)
                                tank.heldItems.Add(tankItem);
                        }

                        tank.ResetFish();
                        tank.UpdateDecorAndFish();
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
                }

                loc.furniture.Add(furn);

                if (isInterior)
                {
                    try { furn.actionOnPlayerEntryOrPlacement(loc, dropDown: false); } catch (Exception) { _tourSkipCount++; }
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Skipped furniture '{f.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
            }
        }

        private void PlaceObjectOnLocation(GameLocation loc, DreamObject o)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(o.QualifiedItemId) || !ItemRegistry.Exists(o.QualifiedItemId))
                    return;

                var tile = new Vector2(o.TileX, o.TileY);
                if (o.TileX < 0 || o.TileY < 0 || !loc.isTileOnMap(tile))
                    return;

                StardewValley.Object? obj = PlacedObjects.Create(o.QualifiedItemId, tile);
                if (obj == null)
                    return;

                obj.Location = loc;
                obj.TileLocation = tile;
                obj.Flipped = o.Flipped;
                if (PlacedObjects.IsBrazier(obj))
                    obj.IsOn = o.IsLit ?? true;

                if (obj is Chest chest && !string.IsNullOrWhiteSpace(o.ChestColorHex))
                {
                    chest.playerChoiceColor.Value = DreamHostAppearance.ParseHexColor(o.ChestColorHex, Color.Black);
                }
                else if (obj is Sign sign && !string.IsNullOrWhiteSpace(o.SignDisplayItemId) && ItemRegistry.Exists(o.SignDisplayItemId))
                {
                    try
                    {
                        PlacedObjects.ShowOnSign(sign, ItemRegistry.Create(o.SignDisplayItemId, allowNull: true));
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
                }
                else if (obj is IndoorPot pot && pot.hoeDirt?.Value != null)
                {
                    try
                    {
                        HoeDirt dirt = pot.hoeDirt.Value;
                        dirt.Location = loc;
                        dirt.state.Value = o.PotWatered ? HoeDirt.watered : HoeDirt.dry;
                        if (!string.IsNullOrWhiteSpace(o.PotCropSeedId))
                        {
                            var crop = new Crop(o.PotCropSeedId, o.TileX, o.TileY, loc);
                            if (o.PotCropFullyGrown)
                                crop.growCompletely();
                            else if (crop.phaseDays != null && crop.phaseDays.Count > 0)
                            {
                                crop.currentPhase.Value = Math.Clamp(o.PotCropPhase, 0, crop.phaseDays.Count - 1);
                                crop.fullyGrown.Value = false;
                            }

                            crop.updateDrawMath(tile);
                            dirt.crop = crop;
                        }
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
                }
                else if (obj is Mannequin mannequin)
                {
                    mannequin.facing.Value = Math.Clamp(o.Facing ?? 2, 0, 3);
                    PlacedObjects.Dress(mannequin, o.Outfit);
                }
                else if (!string.IsNullOrWhiteSpace(o.HeldObjectQualifiedId) && ItemRegistry.Exists(o.HeldObjectQualifiedId))
                {
                    try
                    {
                        StardewValley.Object? held = ItemRegistry.Create<StardewValley.Object>(o.HeldObjectQualifiedId, allowNull: true);
                        if (held != null)
                            obj.heldObject.Value = held;
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
                }

                try { obj.reloadSprite(); } catch (Exception) { _tourSkipCount++; }
                try { obj.initializeLightSource(tile, false); } catch (Exception) { _tourSkipCount++; }

                loc.objects[tile] = obj;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Skipped object '{o.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
            }
        }

        /// <summary>
        /// A warp out of the tour is legitimate when the mod started it (LeaveTour / BusStop) or when it targets a
        /// normal escape destination (Totems, Return Scepter, Farm...). Only the real Cellar* and FarmHouse/Cabin interiors
        /// are blocked, since they can only be reached from inside a Dream house through leftover map warps.
        /// </summary>
        private bool IsUnauthorizedTourEscape(GameLocation? newLocation)
        {
            if (_leavingInProgress || ActiveEntry == null || newLocation == null || Game1.newDay)
                return false;

            string name = newLocation.Name ?? string.Empty;
            bool isCellarOrHouse = name.StartsWith("Cellar", StringComparison.OrdinalIgnoreCase) || newLocation is FarmHouse;
            if (!isCellarOrHouse)
                return false;

            return Game1.getLocationFromName(TourLocationName) != null;
        }

        private void ProcessPendingEscapeBounce()
        {
            if (!_pendingEscapeBounce)
                return;

            if (!Context.IsWorldReady || ActiveEntry == null)
            {
                _pendingEscapeBounce = false;
                return;
            }

            if (Game1.isWarping || Game1.fadeToBlack || Game1.eventUp)
                return;

            _pendingEscapeBounce = false;

            if (!string.IsNullOrEmpty(_lastInteriorLocationName) && Game1.getLocationFromName(_lastInteriorLocationName) != null)
            {
                _isTransitioningInterior = true;
                Game1.warpFarmer(_lastInteriorLocationName, _lastInteriorSpawnTile.X, _lastInteriorSpawnTile.Y, 0);
                return;
            }

            GameLocation? exterior = Game1.getLocationFromName(TourLocationName);
            if (exterior != null)
            {
                Point safeReturn = FindWalkableExteriorReturnTile(exterior, _interiorReturnExteriorTile);
                Game1.warpFarmer(TourLocationName, safeReturn.X, safeReturn.Y, 2);
                return;
            }

            LeaveTour();
        }

        public void OnUpdateTicked()
        {
            TidyCurtains();
            if (_interiorWarpCooldownTicks > 0)
                _interiorWarpCooldownTicks--;

            ProcessPendingEscapeBounce();

            if (!IsInAnyTourLocation)
            {
                if (Context.IsWorldReady && Game1.player != null && Game1.player.hasBuff(TourSpeedBuffId))
                    RemoveTourSpeedBuff();
                return;
            }

            DreamConfig cfg = _getConfig();
            if (cfg.PauseTimeDuringTour)
                Game1.gameTimeInterval = 0;

            // v1.3.2 (M1): prevent 2:00 AM pass-out inside an ephemeral tour location.
            if (!_leavingInProgress && !Game1.isWarping && !Game1.fadeToBlack && Game1.timeOfDay >= 2550)
            {
                _monitor.Log($"[ValleyDreams] Clock reached {Game1.timeOfDay} during tour; returning visitor to BusStop before 2:00 AM.", LogLevel.Info);
                LeaveTour(lateReturn: true);
                return;
            }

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
            _greeter.Update(IsInExteriorTour ? Game1.currentLocation : null);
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
                {
                    _activeInteriorSnapshot = null;
                    DreamTerrainBridgeService.ReapplyWaterFlagsAfterWarp(e.NewLocation, ActiveEntry?.Snapshot?.TerrainPatches);
                    if (ActiveEntry?.Snapshot != null)
                        DreamFarmLife.AddHorses(e.NewLocation, ActiveEntry.Snapshot);
                }

                // Keep custom farm music alive across exterior/interior transitions
                if (ActiveEntry?.Snapshot != null && !string.Equals(ActiveEntry.Snapshot.MusicTrackId, "auto", StringComparison.OrdinalIgnoreCase))
                    DreamMusicCatalog.ApplyTrackSafely(ActiveEntry.Snapshot.MusicTrackId);

                _hostCompanion.OnTourLocationChanged(e.NewLocation);
            }
            else if (oldWasTour && !newIsTour && IsUnauthorizedTourEscape(e.NewLocation))
            {
                // v1.3.1 (C1 safety net): any unexpected map warp into the real Cellar/FarmHouse while touring is undone.
                // The tour is NOT purged; OnUpdateTicked sends the visitor straight back inside the Dream.
                _pendingEscapeBounce = true;
                NotifyBlockedTourWarp();
                _monitor.Log($"[ValleyDreams] Blocked unauthorized tour exit to '{e.NewLocation?.Name}'; returning the visitor to the Dream.", LogLevel.Debug);
            }
            else if (oldWasTour && !newIsTour)
            {
                _pendingEscapeBounce = false;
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

            if (e.Button == SButton.P && OpenEasel != null)
            {
                _helper.Input.Suppress(e.Button);
                OpenEasel();
                return;
            }

            if (e.Button == SButton.Back)
            {
                _helper.Input.Suppress(e.Button);
                if (IsInInteriorTour)
                    ExitInteriorToTourFarm();
                else
                    WakeUp();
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

                // The guide walks right beside the visitor, so being close to them says nothing. First comes whatever the
                // cursor is on, then the guide if the cursor is on them, then what the visitor stands in front of and,
                // when there is nothing else around, the guide again.
                Vector2 facedSpot = grabTile * Game1.tileSize + new Vector2(32f, 32f);
                if (TryUseTourSpot(playerTile, cursorTile, grabTile, underCursor: true) ||
                    _hostCompanion.TryInteractAt(playerTile, e.Cursor.AbsolutePixels) ||
                    _greeter.TryGreet(Game1.currentLocation, e.Cursor.AbsolutePixels) ||
                    TryUseTourSpot(playerTile, cursorTile, grabTile, underCursor: false) ||
                    _greeter.TryGreet(Game1.currentLocation, facedSpot))
                    return;

                _hostCompanion.TryInteractAt(playerTile, cursor: null);
            }
        }

        /// <summary>Uses the door, the sign or the return post the visitor means, if any.</summary>
        /// <param name="underCursor">True for only what the cursor is on; false for what the visitor faces or stands next to.</param>
        private bool TryUseTourSpot(Vector2 playerTile, Vector2 cursorTile, Vector2 grabTile, bool underCursor)
        {
            if (IsInInteriorTour)
            {
                if (IsTargetingTile(playerTile, cursorTile, grabTile, _interiorExitDoorTile, underCursor))
                {
                    if (_interiorWarpCooldownTicks == 0)
                        ExitInteriorToTourFarm();
                    return true;
                }

                if (!underCursor &&
                    Game1.currentLocation is EphemeralDreamInterior ephemeralInterior &&
                    ephemeralInterior.IsTargetingBlockedStair(playerTile, cursorTile, grabTile))
                {
                    NotifyBlockedTourWarp();
                    return true;
                }
                return false;
            }

            if (IsTargetingTile(playerTile, cursorTile, grabTile, ActiveReturnPostTile, underCursor))
            {
                WakeUp();
                return true;
            }

            if (IsTargetingTile(playerTile, cursorTile, grabTile, ActiveHostSignTile, underCursor))
            {
                PlaySafeSound("bigSelect", "smallSelect");
                string text = _helper.Translation.Get("hostsign.dialogue", new
                {
                    author = ActiveHostAuthor,
                    message = ActiveHostMessage
                });
                Game1.drawObjectDialogue(text);
                return true;
            }

            if (IsTargetingDoorTile(playerTile, cursorTile, grabTile, _houseDoorTile, underCursor))
            {
                TryEnterHouseInterior();
                return true;
            }

            foreach (var (doorTile, shedSnap, idx) in _shedDoors)
            {
                if (IsTargetingDoorTile(playerTile, cursorTile, grabTile, doorTile, underCursor))
                {
                    TryEnterShedInterior(shedSnap, idx, doorTile);
                    return true;
                }
            }

            return TryUseGate(playerTile, underCursor ? cursorTile : grabTile);
        }

        /// <summary>v1.4.2: opens or closes a fence gate, so that a fenced farm never shuts its visitor in or out.</summary>
        private static bool TryUseGate(Vector2 playerTile, Vector2 tile)
        {
            if (Vector2.Distance(playerTile, tile) > 2.3f ||
                Game1.currentLocation == null ||
                !Game1.currentLocation.objects.TryGetValue(tile, out StardewValley.Object? obj) ||
                obj is not Fence { isGate.Value: true } gate)
            {
                return false;
            }

            return gate.checkForAction(Game1.player);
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

            if (IsInInteriorTour && !_btnExitInteriorBounds.IsEmpty && _btnExitInteriorBounds.Contains(mx, my))
            {
                ExitInteriorToTourFarm();
                return true;
            }

            if (ActiveEntry != null && !_btnFavBounds.IsEmpty && _btnFavBounds.Contains(mx, my))
            {
                bool nowFav = _catalog.ToggleFavorite(ActiveEntry);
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

            if (_btnPaintBounds.Contains(mx, my) && OpenEasel != null)
            {
                OpenEasel();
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
                !string.IsNullOrWhiteSpace(ActiveEntry.Snapshot.DreamCode) &&
                _toggleHeartCallback != null &&
                _btnHeartBounds.Contains(mx, my))
            {
                string code = ActiveEntry.Snapshot.DreamCode;
                string farmName = ActiveEntry.Snapshot.FarmName;
                PlaySafeSound("coin", "smallSelect");
                _toggleHeartCallback(code, res =>
                {
                    if (res.Success && res.Meta != null)
                    {
                        ActiveEntry?.Community.CopyFrom(res.Meta);
                        string msg = _helper.Translation.Get(
                            res.Meta.MyHearted ? "community.heart.added" : "community.heart.removed",
                            new { farm = farmName });
                        DreamNotice.Show(msg, HUDMessage.achievement_type);
                    }
                    else if (!string.IsNullOrWhiteSpace(res.Message))
                    {
                        DreamNotice.Show(res.Message, HUDMessage.error_type);
                    }
                });
                return true;
            }

            if (ActiveEntry != null &&
                ActiveEntry.IsCloudOrigin &&
                !ActiveEntry.IsOwnedByPlayer &&
                !ActiveEntry.IsLocalExport &&
                !string.IsNullOrWhiteSpace(ActiveEntry.Snapshot.DreamCode) &&
                _toggleVoteCallback != null &&
                _btnVoteBounds.Contains(mx, my))
            {
                string code = ActiveEntry.Snapshot.DreamCode;
                string farmName = ActiveEntry.Snapshot.FarmName;
                PlaySafeSound("reward", "coin");
                _toggleVoteCallback(code, res =>
                {
                    if (res.Success && res.Meta != null)
                    {
                        ActiveEntry?.Community.CopyFrom(res.Meta);
                        string msg = _helper.Translation.Get(
                            res.Meta.MyVoted ? "community.vote.added" : "community.vote.removed",
                            new { farm = farmName, rem = _catalog.RemainingWeeklyVotes, max = _catalog.MaxWeeklyVotes });
                        DreamNotice.Show(msg, HUDMessage.achievement_type);
                    }
                    else if (!string.IsNullOrWhiteSpace(res.Message))
                    {
                        DreamNotice.Show(res.Message, HUDMessage.error_type);
                    }
                });
                return true;
            }

            if (ActiveEntry != null &&
                ActiveEntry.IsCloudOrigin &&
                !string.IsNullOrWhiteSpace(ActiveEntry.Snapshot.DreamCode) &&
                _sendKudosCallback != null &&
                _btnKudosBounds.Contains(mx, my))
            {
                OpenKudosDialogue(ActiveEntry.Snapshot.DreamCode, ActiveEntry.Snapshot.FarmName);
                PlaySafeSound("bigSelect", "smallSelect");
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
                    DreamNotice.Show(hint, HUDMessage.newQuest_type);
                    PlaySafeSound("smallSelect", "shwip");
                }
                return true;
            }

            if (_btnLeaveBounds.Contains(mx, my))
            {
                WakeUp();
                return true;
            }

            return false;
        }

        /// <summary>Words over the land: not in photo mode, nor in the picture the game takes of the whole map.</summary>
        private bool ShowsLabels => !_photoMode && !ModEntry.IsMapPhoto && Context.IsPlayerFree;

        public void OnRenderedWorld(SpriteBatch b)
        {
            if (!IsInExteriorTour)
                return;

            EnsureTextures();
            Vector2 playerTile = Game1.player.Tile;

            DrawReturnPost(b, playerTile);
            DrawHostSign(b, playerTile);

            if (ShowsLabels)
            {
                EnsureFloatingLabelsCache();
                if (_greeter.LabelSpot is { } spot)
                    DrawFloatingLabel(b, Game1.GlobalToLocal(Game1.viewport, spot), _greeter.Label, _greeter.LabelSize, 0.985f);

                if (ActiveEntry?.Snapshot?.HouseInterior != null &&
                    Vector2.Distance(playerTile, new Vector2(_houseDoorTile.X, _houseDoorTile.Y)) <= 3.0f)
                {
                    Vector2 local = Game1.GlobalToLocal(Game1.viewport, new Vector2(_houseDoorTile.X * Game1.tileSize + 32f, (_houseDoorTile.Y - 1) * Game1.tileSize));
                    DrawFloatingLabel(b, local, _cachedHouseDoorLabel, _cachedHouseDoorLabelSize, 0.99f);
                }

                foreach (var (doorTile, _, _) in _shedDoors)
                {
                    if (Vector2.Distance(playerTile, new Vector2(doorTile.X, doorTile.Y)) <= 3.0f)
                    {
                        Vector2 local = Game1.GlobalToLocal(Game1.viewport, new Vector2(doorTile.X * Game1.tileSize + 32f, (doorTile.Y - 1) * Game1.tileSize));
                        DrawFloatingLabel(b, local, _cachedShedDoorLabel, _cachedShedDoorLabelSize, 0.99f);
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

        private void OpenKudosDialogue(string dreamCode, string farmName)
        {
            if (Game1.currentLocation == null || _sendKudosCallback == null)
                return;

            string title = _helper.Translation.Get("community.kudos.title", new { farm = farmName });
            var responses = new Response[]
            {
                new("cozy", _helper.Translation.Get("community.kudos.cozy")),
                new("interior", _helper.Translation.Get("community.kudos.interior")),
                new("creative", _helper.Translation.Get("community.kudos.creative")),
                new("detail", _helper.Translation.Get("community.kudos.detail")),
                new("cancel", _helper.Translation.Get("album.delete.cancel"))
            };

            Game1.currentLocation.createQuestionDialogue(title, responses, (who, answerKey) =>
            {
                if (string.IsNullOrWhiteSpace(answerKey) ||
                    string.Equals(answerKey, "cancel", StringComparison.OrdinalIgnoreCase))
                    return;

                _sendKudosCallback(dreamCode, answerKey, res =>
                {
                    if (res.Success && res.Meta != null)
                    {
                        ActiveEntry?.Community.CopyFrom(res.Meta);
                        string sentMsg = _helper.Translation.Get("community.kudos.sent", new { farm = farmName });
                        DreamNotice.Show(sentMsg, HUDMessage.achievement_type);
                    }
                    else if (!string.IsNullOrWhiteSpace(res.Message))
                    {
                        DreamNotice.Show(res.Message, HUDMessage.error_type);
                    }
                });
            });
        }

        private void DrawPhotoRestorePill(SpriteBatch b, int mx, int my)
        {
            if (string.IsNullOrEmpty(_cachedPhotoRestoreLabel) || _photoCacheLang != LocalizedContentManager.CurrentLanguageCode)
            {
                _photoCacheLang = LocalizedContentManager.CurrentLanguageCode;
                _cachedPhotoRestoreLabel = _helper.Translation.Get("tour.hud.photo_restore").ToString();
                Vector2 sz = Game1.smallFont.MeasureString(_cachedPhotoRestoreLabel);
                int w = (int)Math.Ceiling(sz.X) + 46;
                int h = 40;
                _photoRestoreBounds = new Rectangle(14, 14, w, h);
                int textY = (int)Math.Round(_photoRestoreBounds.Y + (_photoRestoreBounds.Height - sz.Y) / 2f) + DreamUiTheme.TextDrop;
                _cachedPhotoRestoreTextPos = new Vector2(46, textY);
            }

            bool hovered = _photoRestoreBounds.Contains(mx, my);
            float alpha = hovered ? 0.94f : 0.48f;

            b.Draw(Game1.staminaRect, new Rectangle(12, 12, _photoRestoreBounds.Width + 4, _photoRestoreBounds.Height + 4), new Color(34, 92, 98) * alpha);
            b.Draw(Game1.staminaRect, _photoRestoreBounds, DreamUiTheme.CardCream * alpha);
            DreamPixelIcons.Draw(b, DreamIconKind.Camera, new Rectangle(22, 25, 18, 18), new Color(36, 134, 142) * alpha);
            b.DrawString(Game1.smallFont, _cachedPhotoRestoreLabel, _cachedPhotoRestoreTextPos, DreamUiTheme.InkPrimary * alpha, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
        }

        private void EnsureTourHudLayout()
        {
            DreamFarmSnapshot snap = ActiveEntry!.Snapshot;
            bool isFav = _catalog.IsFavorite(ActiveEntry);
            bool paused = _getConfig().PauseTimeDuringTour;
            bool insideInterior = IsInInteriorTour;
            bool showReportBtn = ActiveEntry.IsCloudOrigin &&
                                 !ActiveEntry.IsOwnedByPlayer &&
                                 !ActiveEntry.IsLocalExport &&
                                 _reportCloudDreamCallback != null;
            bool alreadyReported = showReportBtn && _hasReportedCallback != null && _hasReportedCallback(snap.DreamCode);
            bool confirmReport = showReportBtn && !alreadyReported && string.Equals(_pendingHudReportCode, snap.DreamCode, StringComparison.OrdinalIgnoreCase);
            DreamCommunityMeta comm = ActiveEntry.Community;
            int viewportW = Game1.uiViewport.Width;
            LocalizedContentManager.LanguageCode lang = LocalizedContentManager.CurrentLanguageCode;

            if (_hudCacheValid &&
                _hudCacheViewportW == viewportW &&
                _hudCacheLang == lang &&
                string.Equals(_hudCacheDreamId, snap.Id, StringComparison.Ordinal) &&
                _hudCacheIsFav == isFav &&
                _hudCachePaused == paused &&
                _hudCacheInsideInterior == insideInterior &&
                _hudCacheHearts == comm.HeartsCount &&
                _hudCacheMyHearted == comm.MyHearted &&
                _hudCacheMyVoted == comm.MyVoted &&
                string.Equals(_hudCacheMyKudos, comm.MyKudos, StringComparison.Ordinal) &&
                _hudCacheRemVotes == _catalog.RemainingWeeklyVotes &&
                _hudCacheMaxVotes == _catalog.MaxWeeklyVotes &&
                _hudCacheAlreadyReported == alreadyReported &&
                _hudCacheConfirmReport == confirmReport &&
                _hudCacheHostFollowing == _hostCompanion.IsFollowing)
            {
                return;
            }

            _hudCacheValid = true;
            _hudCacheViewportW = viewportW;
            _hudCacheLang = lang;
            _hudCacheDreamId = snap.Id;
            _hudCacheIsFav = isFav;
            _hudCachePaused = paused;
            _hudCacheInsideInterior = insideInterior;
            _hudCacheHearts = comm.HeartsCount;
            _hudCacheMyHearted = comm.MyHearted;
            _hudCacheMyVoted = comm.MyVoted;
            _hudCacheMyKudos = comm.MyKudos;
            _hudCacheRemVotes = _catalog.RemainingWeeklyVotes;
            _hudCacheMaxVotes = _catalog.MaxWeeklyVotes;
            _hudCacheAlreadyReported = alreadyReported;
            _hudCacheConfirmReport = confirmReport;
            _hudCacheHostFollowing = _hostCompanion.IsFollowing;

            string seasonName = LocalizeSeason(snap.Season);
            string headerText = $"{snap.FarmName}  -  {snap.AuthorName}";

            bool showCommunity = ActiveEntry.IsCloudOrigin &&
                                 !string.IsNullOrWhiteSpace(snap.DreamCode) &&
                                 _toggleHeartCallback != null;
            bool showVoteBtn = showCommunity &&
                               !ActiveEntry.IsOwnedByPlayer &&
                               !ActiveEntry.IsLocalExport &&
                               _toggleVoteCallback != null;
            bool showKudosBtn = showCommunity && _sendKudosCallback != null;

            string favLabel = _helper.Translation.Get("tour.hud.favorite").ToString();
            string heartBase = _helper.Translation.Get("tour.hud.heart").ToString();
            string heartLabel = comm.HeartsCount > 0 ? $"{heartBase} ({comm.HeartsCount})" : heartBase;
            string voteLabel = _helper.Translation.Get(
                comm.MyVoted ? "tour.hud.vote_voted" : "tour.hud.vote",
                new { rem = _catalog.RemainingWeeklyVotes, max = _catalog.MaxWeeklyVotes }).ToString();
            string kudosLabel = _helper.Translation.Get("tour.hud.kudos").ToString();
            string nextLabel = _helper.Translation.Get("tour.hud.next").ToString();
            string albumLabel = _helper.Translation.Get("tour.hud.album").ToString();
            string hostLabel = _helper.Translation.Get("tour.hud.host").ToString();
            string photoLabel = _helper.Translation.Get("tour.hud.photo").ToString();
            string paintLabel = _helper.Translation.Get("tour.hud.paint").ToString();
            string reportLabel = alreadyReported
                ? _helper.Translation.Get("album.details.reported_button").ToString()
                : (confirmReport
                    ? _helper.Translation.Get("album.details.report_confirm").ToString()
                    : _helper.Translation.Get("tour.hud.report").ToString());
            string exitIntLabel = _helper.Translation.Get("tour.hud.exit_interior").ToString();
            string leaveLabel = _helper.Translation.Get("tour.hud.leave").ToString();

            // The tools of the visit, in order. Each one takes its place once the rows are shared out
            var tools = new List<(CachedHudButton Button, Action<Rectangle> Place)>(12);
            void AddTool(DreamIconKind icon, string label, Color fill, Color iconColor, string tooltipKey, Action<Rectangle> place)
            {
                tools.Add((new CachedHudButton
                {
                    Icon = icon,
                    FittedLabel = label,
                    BaseColor = fill,
                    IconColor = iconColor,
                    Tooltip = _helper.Translation.Get(tooltipKey).ToString()
                }, place));
            }

            _btnHeartBounds = _btnVoteBounds = _btnKudosBounds = _btnReportBounds = _btnExitInteriorBounds = Rectangle.Empty;

            AddTool(
                isFav ? DreamIconKind.StarFilled : DreamIconKind.StarOutline,
                favLabel,
                isFav ? new Color(228, 166, 36) : new Color(172, 128, 72),
                isFav ? new Color(255, 248, 200) : Color.White,
                "tour.hud.favorite_tooltip",
                r => _btnFavBounds = r);

            if (showCommunity)
            {
                AddTool(
                    comm.MyHearted ? DreamIconKind.HeartFilled : DreamIconKind.HeartOutline,
                    heartLabel,
                    comm.MyHearted ? DreamUiTheme.RoseHeart : new Color(164, 90, 108),
                    comm.MyHearted ? new Color(255, 224, 232) : Color.White,
                    "tour.hud.heart_tooltip",
                    r => _btnHeartBounds = r);
            }

            if (showVoteBtn)
            {
                AddTool(
                    DreamIconKind.Trophy,
                    voteLabel,
                    comm.MyVoted ? DreamUiTheme.AmberGold : new Color(156, 118, 48),
                    comm.MyVoted ? new Color(255, 248, 198) : Color.White,
                    "tour.hud.vote_tooltip",
                    r => _btnVoteBounds = r);
            }

            if (showKudosBtn)
            {
                bool hasKudos = !string.IsNullOrWhiteSpace(comm.MyKudos);
                AddTool(
                    DreamIconKind.Sparkle,
                    kudosLabel,
                    hasKudos ? DreamUiTheme.PurpleAccent : new Color(122, 92, 148),
                    hasKudos ? new Color(255, 242, 196) : Color.White,
                    "tour.hud.kudos_tooltip",
                    r => _btnKudosBounds = r);
            }

            AddTool(DreamIconKind.Next, nextLabel, new Color(44, 148, 156), Color.White, "tour.hud.next_tooltip", r => _btnNextBounds = r);
            AddTool(DreamIconKind.Album, albumLabel, new Color(78, 136, 94), Color.White, "tour.hud.album_tooltip", r => _btnAlbumBounds = r);
            AddTool(
                DreamIconKind.Check,
                hostLabel,
                _hostCompanion.IsFollowing ? new Color(142, 88, 174) : new Color(116, 96, 126),
                Color.White,
                "tour.hud.host_tooltip",
                r => _btnHostBounds = r);
            AddTool(DreamIconKind.Camera, photoLabel, new Color(98, 114, 152), Color.White, "tour.hud.photo_tooltip", r => _btnPhotoBounds = r);
            AddTool(DreamIconKind.Brush, paintLabel, new Color(188, 92, 132), Color.White, "tour.hud.paint_tooltip", r => _btnPaintBounds = r);

            if (showReportBtn)
            {
                Color repColor = alreadyReported
                    ? new Color(128, 118, 112)
                    : (confirmReport ? new Color(196, 52, 46) : new Color(162, 96, 66));
                AddTool(DreamIconKind.Flag, reportLabel, repColor, Color.White, "tour.hud.report_tooltip", r => _btnReportBounds = r);
            }

            if (insideInterior)
                AddTool(DreamIconKind.Door, exitIntLabel, new Color(204, 124, 38), Color.White, "tour.hud.exit_interior_tooltip", r => _btnExitInteriorBounds = r);

            AddTool(DreamIconKind.Bus, leaveLabel, DreamUiTheme.RedAlert, Color.White, "tour.hud.leave_tooltip", r => _btnLeaveBounds = r);

            SpriteFont font = Game1.smallFont;
            const int btnH = 38;
            const int gap = 8;
            const int rowGap = 8;
            const int iconPx = 16;
            const int iconGap = 5;
            const int barX = 16;
            const int barY = 14;
            const int clockMargin = 296; // the right side of the screen belongs to the game's clock
            int pillH = 30 + DreamUiTheme.TextDrop;

            string codeText = snap.DreamCode ?? string.Empty;
            string pausedText = paused ? _helper.Translation.Get("tour.time_paused_badge").ToString() : string.Empty;
            int PillW(string text) => string.IsNullOrWhiteSpace(text) ? 0 : (int)Math.Ceiling(font.MeasureString(text).X) + 18;
            int seasonPillW = PillW(seasonName);
            int pausedPillW = PillW(pausedText);
            int codePillW = PillW(codeText);
            int badgesW = seasonPillW + (pausedPillW > 0 ? pausedPillW + 8 : 0) + (codePillW > 0 ? codePillW + 8 : 0);

            int maxRowW = Math.Max(400, viewportW - clockMargin - barX - 28);

            // v2.0.0: on a small screen the names go first; the note about the paused time can wait
            int NamesW(string names) => (int)Math.Ceiling(DreamLettering.For(font, names).MeasureString(names).X) + 16;
            if (pausedPillW > 0 && NamesW(headerText) + badgesW > maxRowW)
            {
                badgesW -= pausedPillW + 8;
                pausedPillW = 0;
            }

            if (NamesW(headerText) + badgesW > maxRowW)
                headerText = snap.FarmName ?? string.Empty;

            int[] toolW = tools
                .Select(tool => Math.Min(maxRowW, Math.Max(72, (int)Math.Ceiling(font.MeasureString(tool.Button.FittedLabel).X) + iconPx + iconGap + 14)))
                .ToArray();
            int[] rowEnds = RowLayout.Split(toolW, gap, maxRowW, minRows: 1, maxRows: toolW.Length)!;
            int headerW = NamesW(headerText) + badgesW;
            int rowW = Math.Min(maxRowW, Math.Max(Math.Max(headerW, 600), RowLayout.WidestRow(toolW, rowEnds, gap)));
            int barW = rowW + 28;
            _cachedHudBarRect = new Rectangle(barX, barY, barW, 54 + rowEnds.Length * (btnH + rowGap) + 8);
            _hostCompanion.HudBar = _cachedHudBarRect;

            int infoX = barX + 14;
            int infoY = barY + 10;
            int PillTextY(Rectangle pill) => pill.Y + (pill.Height - font.LineSpacing) / 2 + DreamUiTheme.TextDrop;

            int badgeX = barX + barW - 14 - seasonPillW;
            _cachedSeasonPillRect = new Rectangle(badgeX, infoY, seasonPillW, pillH);
            _cachedSeasonPillText = seasonName;
            _cachedSeasonPillColor = GetSeasonColor(snap.Season);
            _cachedSeasonPillTextPos = new Vector2(badgeX + 9, PillTextY(_cachedSeasonPillRect));

            _cachedHasPausedPill = pausedPillW > 0;
            if (_cachedHasPausedPill)
            {
                badgeX -= pausedPillW + 8;
                _cachedPausedPillRect = new Rectangle(badgeX, infoY, pausedPillW, pillH);
                _cachedPausedPillText = pausedText;
                _cachedPausedPillTextPos = new Vector2(badgeX + 9, PillTextY(_cachedPausedPillRect));
            }

            _cachedHasCodePill = codePillW > 0;
            if (_cachedHasCodePill)
            {
                badgeX -= codePillW + 8;
                _cachedCodePillRect = new Rectangle(badgeX, infoY, codePillW, pillH);
                _cachedCodePillText = codeText;
                _cachedCodePillTextPos = new Vector2(badgeX + 9, PillTextY(_cachedCodePillRect));
            }

            _cachedHudHeaderText = DreamUiTheme.TrimEllipsis(font, headerText, Math.Max(80, badgeX - 12 - infoX));
            _cachedHudHeaderPos = new Vector2(infoX, PillTextY(_cachedSeasonPillRect) + 1);

            _cachedHudButtons.Clear();
            Rectangle[] places = RowLayout.Place(toolW, rowEnds, gap, rowW, btnH, rowGap);
            for (int i = 0; i < places.Length; i++)
            {
                Rectangle bounds = places[i];
                bounds.Offset(barX + 14, barY + 54);
                CachedHudButton button = tools[i].Button;
                button.Bounds = bounds;
                button.FittedLabel = DreamUiTheme.TrimEllipsis(font, button.FittedLabel, bounds.Width - iconPx - iconGap - 8);
                int groupW = iconPx + iconGap + (int)font.MeasureString(button.FittedLabel).X;
                int groupX = bounds.X + (bounds.Width - groupW) / 2;
                button.IconRect = new Rectangle(groupX, bounds.Y + (bounds.Height - iconPx) / 2, iconPx, iconPx);
                button.TextPos = new Vector2(groupX + iconPx + iconGap, bounds.Y + (bounds.Height - font.LineSpacing) / 2 + DreamUiTheme.TextDrop);
                _cachedHudButtons.Add(button);
                tools[i].Place(bounds);
            }
        }

        private void DrawInteractiveTourHudBar(SpriteBatch b, int mx, int my)
        {
            EnsureTourHudLayout();

            DreamUiTheme.DrawPanelBox(
                b,
                _cachedHudBarRect,
                DreamUiTheme.ParchmentMain * 0.96f,
                DreamUiTheme.WoodBorder,
                borderThickness: 3,
                withShadow: true);

            DreamUiTheme.DrawCrispText(b, Game1.smallFont, _cachedHudHeaderText, _cachedHudHeaderPos, DreamUiTheme.InkPrimary);
            DrawCachedPill(b, _cachedSeasonPillRect, _cachedSeasonPillText, _cachedSeasonPillTextPos, _cachedSeasonPillColor, Color.White);

            if (_cachedHasPausedPill)
                DrawCachedPill(b, _cachedPausedPillRect, _cachedPausedPillText, _cachedPausedPillTextPos, new Color(76, 112, 146), Color.White);

            if (_cachedHasCodePill)
                DrawCachedPill(b, _cachedCodePillRect, _cachedCodePillText, _cachedCodePillTextPos, DreamUiTheme.TealAction, Color.White);

            string? tooltip = null;
            for (int i = 0; i < _cachedHudButtons.Count; i++)
            {
                CachedHudButton btn = _cachedHudButtons[i];
                bool hovered = btn.Bounds.Contains(mx, my);
                if (hovered)
                    tooltip = btn.Tooltip;

                Color fill = hovered ? Color.Lerp(btn.BaseColor, Color.White, 0.18f) : btn.BaseColor;
                Color border = Color.Lerp(btn.BaseColor, Color.Black, 0.35f);

                b.Draw(Game1.staminaRect, new Rectangle(btn.Bounds.X - 2, btn.Bounds.Y - 2, btn.Bounds.Width + 4, btn.Bounds.Height + 4), border);
                b.Draw(Game1.staminaRect, btn.Bounds, fill);
                DreamPixelIcons.Draw(b, btn.Icon, btn.IconRect, btn.IconColor);
                DreamUiTheme.DrawCrispText(b, Game1.smallFont, btn.FittedLabel, btn.TextPos, Color.White, darkShadowForLightText: true);
            }

            if (!string.IsNullOrWhiteSpace(tooltip))
                DreamUiTheme.DrawTooltipBox(b, tooltip);
        }

        private static void DrawCachedPill(SpriteBatch b, Rectangle bounds, string text, Vector2 textPos, Color bg, Color fg)
        {
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X - 1, bounds.Y - 1, bounds.Width + 2, bounds.Height + 2), Color.Lerp(bg, Color.Black, 0.35f));
            b.Draw(Game1.staminaRect, bounds, bg);
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, text, textPos, fg, darkShadowForLightText: fg.R > 200 && fg.G > 200 && fg.B > 200);
        }

        public void ForceCleanupBeforeSave()
        {
            DropCurtains();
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

        private static Point DetectBusExitReturnPostTile(GameLocation tourLoc, Point houseDoorTile)
        {
            Warp? topBusWarp = null;
            foreach (Warp w in tourLoc.warps)
            {
                if (!string.Equals(w.TargetName, "BusStop", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (topBusWarp == null || w.Y < topBusWarp.Y)
                    topBusWarp = w;
            }

            if (topBusWarp != null)
            {
                int mapW = tourLoc.Map?.Layers[0]?.LayerWidth ?? 80;
                int x = Math.Clamp(topBusWarp.X - 3, 2, mapW - 2);
                int y = Math.Max(2, topBusWarp.Y - 1);
                return new Point(x, y);
            }

            // Fallback: right of the map near the house entrance road
            int fallbackW = tourLoc.Map?.Layers[0]?.LayerWidth ?? 80;
            return new Point(Math.Min(fallbackW - 4, houseDoorTile.X + 12), Math.Max(4, houseDoorTile.Y));
        }

        private static Point EnsureOpenReturnPostTile(GameLocation tourLoc, Point preferred)
        {
            Point[] offsets =
            {
                new(0, 0), new(-1, 0), new(0, 1), new(-2, 0), new(-1, 1), new(0, 2), new(-2, 1), new(1, 0)
            };

            foreach (Point off in offsets)
            {
                Point c = new(preferred.X + off.X, preferred.Y + off.Y);
                if (tourLoc.isTileOnMap(c) && !IsCoveredByBuilding(tourLoc, c) && tourLoc.isTileLocationOpen(new Vector2(c.X, c.Y)))
                    return c;
            }

            return preferred;
        }

        private void ApplyCreatorSeasonOverride(GameLocation tourLoc, string? rawSeason)
        {
            string seasonKey = (rawSeason ?? "spring").Trim().ToLowerInvariant();
            Season targetSeason = seasonKey switch
            {
                "summer" => Season.Summer,
                "fall" => Season.Fall,
                "winter" => Season.Winter,
                _ => Season.Spring
            };

            string normalizedKey = targetSeason.ToString().ToLowerInvariant();

            try
            {
                if (tourLoc.Map != null)
                    tourLoc.Map.Properties["SeasonOverride"] = normalizedKey;

                _helper.Reflection
                    .GetField<Lazy<Season?>>(tourLoc, "seasonOverride")
                    .SetValue(new Lazy<Season?>(() => targetSeason));

                tourLoc.updateSeasonalTileSheets();
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not apply creator season override '{normalizedKey}': {ex.Message}", LogLevel.Warn);
            }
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
                catch (Exception)
                {
                    _tourSkipCount++;
                }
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
                catch (Exception)
                {
                    _tourSkipCount++;
                }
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
                        Building instance = DreamFarmLife.CreateBuilding(b, tile, snap);

                        instance.daysOfConstructionLeft.Value = 0;
                        if (!string.IsNullOrWhiteSpace(b.SkinId))
                            instance.skinId.Value = b.SkinId;

                        ApplyPaint(instance, b);
                        instance.load();
                        instance.resetTexture();
                        DreamFarmLife.Dress(instance, b);
                        tourLoc.buildings.Add(instance);

                        if (string.Equals(b.BuildingType, "Farmhouse", StringComparison.OrdinalIgnoreCase))
                        {
                            Point door = instance.getPointForHumanDoor();
                            if (tourLoc.isTileOnMap(door))
                                _houseDoorTile = door;
                        }

                        bool isVisitableBuilding =
                            b.BuildingType.Contains("Shed", StringComparison.OrdinalIgnoreCase) ||
                            b.BuildingType.Contains("Cabin", StringComparison.OrdinalIgnoreCase);

                        if (isVisitableBuilding && snap.ShedInteriors != null && snap.ShedInteriors.Count > 0)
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

                            if (matched == null && b.BuildingType.Contains("Shed", StringComparison.OrdinalIgnoreCase) && shedCounter < snap.ShedInteriors.Count)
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
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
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
                        tree.hasMoss.Value = t.Moss == true;
                        tree.Location = tourLoc;
                        tree.seasonUpdate(onLoad: true);
                        tourLoc.terrainFeatures[tile] = tree;
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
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
                        {
                            var fruitTree = new FruitTree(ft.TreeId, Math.Clamp(ft.GrowthStage, 0, 4))
                            {
                                Location = tourLoc
                            };
                            tourLoc.terrainFeatures[tile] = fruitTree;
                            for (int n = Math.Clamp(ft.Fruit ?? 0, 0, 3); n > 0; n--)
                                fruitTree.TryAddFruit();
                        }
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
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
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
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

                        var grass = new Grass(g.GrassType, Math.Clamp(g.NumberOfWeeds, 1, 4))
                        {
                            Location = tourLoc
                        };
                        grass.loadSprite();
                        tourLoc.terrainFeatures[tile] = grass;
                    }
                    catch (Exception)
                    {
                        _tourSkipCount++;
                    }
                }
            }

            if (snap.Furniture != null)
            {
                foreach (DreamFurniture f in snap.Furniture)
                    PlaceFurnitureOnLocation(tourLoc, f);
            }

            if (snap.Objects != null)
            {
                foreach (DreamObject o in snap.Objects)
                    PlaceObjectOnLocation(tourLoc, o);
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
            Point defaultNearHouse = new(_houseDoorTile.X + 3, _houseDoorTile.Y + 2);
            Point candidate = hostSign != null
                ? new Point(hostSign.TileX, hostSign.TileY)
                : defaultNearHouse;

            bool blocksProtected =
                !tourLoc.isTileOnMap(candidate) ||
                (Math.Abs(candidate.X - _houseDoorTile.X) <= 1 && Math.Abs(candidate.Y - _houseDoorTile.Y) <= 1) ||
                candidate == ActiveReturnPostTile;

            if (blocksProtected)
                candidate = defaultNearHouse;

            ClearTileObstacles(tourLoc, candidate);
            return candidate;
        }

        private static Point EnsureWalkableSpawnTile(GameLocation tourLoc, Point returnPostTile, Point houseDoorTile)
        {
            Point[] candidates =
            {
                new Point(returnPostTile.X - 2, returnPostTile.Y + 1),
                new Point(returnPostTile.X - 1, returnPostTile.Y + 1),
                new Point(returnPostTile.X - 2, returnPostTile.Y + 2),
                new Point(returnPostTile.X, returnPostTile.Y + 2),
                new Point(houseDoorTile.X, houseDoorTile.Y + 2),
                new Point(houseDoorTile.X, houseDoorTile.Y + 3),
                DefaultSpawnTile,
                FallbackPorchSpawnTile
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

            // v2.0.0: a visit also has bushes and boulders now, and they can be in the way of the post, the sign or the visitor
            var center = new Point(tile.X * Game1.tileSize + 32, tile.Y * Game1.tileSize + 32);
            for (int i = location.largeTerrainFeatures.Count - 1; i >= 0; i--)
            {
                if (location.largeTerrainFeatures[i].getBoundingBox().Contains(center))
                    location.largeTerrainFeatures.RemoveAt(i);
            }

            for (int i = location.resourceClumps.Count - 1; i >= 0; i--)
            {
                if (location.resourceClumps[i].getBoundingBox().Contains(center))
                    location.resourceClumps.RemoveAt(i);
            }
        }

        private int RemoveExistingTourLocations()
        {
            int removed = 0;
            if (Game1.locations == null)
                return 0;

            for (int i = Game1.locations.Count - 1; i >= 0; i--)
            {
                GameLocation? loc = Game1.locations[i];
                string? name = loc?.Name;
                if (name != null && name.StartsWith(TourLocationName, StringComparison.OrdinalIgnoreCase))
                {
                    RescueHorsesFromTourLocation(loc);
                    RemoveTourLocationAt(i);
                    removed++;
                }
            }

            return removed;
        }

        /// <summary>
        /// v2.0.0: takes a map of the visit out of the game, and also out of the list where the game looks maps up by name.
        /// While it stayed there, every farm visited after the first one of the day was the first one again under another name.
        /// </summary>
        private static void RemoveTourLocationAt(int index)
        {
            GameLocation location = Game1.locations[index];
            Game1.locations.RemoveAt(index);
            Game1.removeLocationFromLocationLookup(location);
        }

        /// <summary>
        /// v2.0.0: goes to this very map, not to whichever answers to its name. All the farms of a visit share one name, and the
        /// game does not change maps when it is asked for the name of the one it is in: "Next" never left the first farm.
        /// </summary>
        private static void WarpInto(GameLocation target, Point tile, int facing)
        {
            bool sameName = !ReferenceEquals(Game1.currentLocation, target) &&
                            string.Equals(Game1.currentLocation?.Name, target.Name, StringComparison.OrdinalIgnoreCase);
            Game1.warpFarmer(new LocationRequest(target.Name, isStructure: sameName, target), tile.X, tile.Y, facing);
        }

        // v1.3.2 (M2): never purge an ephemeral tour location with a player's Horse inside; return it safely to the real Farm.
        private void RescueHorsesFromTourLocation(GameLocation? tourLoc)
        {
            if (tourLoc == null)
                return;

            Farm? farm = Game1.getFarm();
            if (Game1.player != null && Game1.player.isRidingHorse() && Game1.player.mount != null && Game1.player.mount.currentLocation == tourLoc)
                Game1.player.mount.dismount();

            if (tourLoc.characters == null || tourLoc.characters.Count == 0)
                return;

            for (int i = tourLoc.characters.Count - 1; i >= 0; i--)
            {
                if (tourLoc.characters[i] is not Horse horse)
                    continue;

                tourLoc.characters.RemoveAt(i);
                if (farm == null)
                    continue;

                Point targetTile = farm.GetMainFarmHouseEntry();
                targetTile = new Point(targetTile.X + 2, targetTile.Y + 1);
                foreach (Building b in farm.buildings)
                {
                    if (b is Stable stable && (stable.HorseId == horse.HorseId || stable.HorseId == Guid.Empty))
                    {
                        targetTile = new Point(stable.tileX.Value + 1, stable.tileY.Value + 1);
                        break;
                    }
                }

                horse.currentLocation = farm;
                horse.Position = new Vector2(targetTile.X * Game1.tileSize, targetTile.Y * Game1.tileSize);
                horse.Halt();
                if (!farm.characters.Contains(horse))
                    farm.characters.Add(horse);

                _monitor.Log($"[ValleyDreams] Safely relocated horse '{horse.Name}' back to Farm at ({targetTile.X},{targetTile.Y}) before purging '{tourLoc.Name}'.", LogLevel.Info);
            }
        }

        private static bool IsTargetingDoorTile(Vector2 playerTile, Vector2 cursorTile, Vector2 grabTile, Point doorTile, bool underCursor)
        {
            float dist = Vector2.Distance(playerTile, new Vector2(doorTile.X, doorTile.Y));
            if (underCursor)
                return dist <= 3.0f && IsCursorOn(cursorTile, doorTile);

            bool facing = (int)grabTile.X == doorTile.X && (int)grabTile.Y == doorTile.Y;
            return (facing && dist <= 3.0f) ||
                   (dist <= 1.75f && playerTile.Y >= doorTile.Y && Math.Abs(playerTile.X - doorTile.X) <= 1.0f);
        }

        private static bool IsTargetingTile(Vector2 playerTile, Vector2 cursorTile, Vector2 grabTile, Point targetTile, bool underCursor)
        {
            float dist = Vector2.Distance(playerTile, new Vector2(targetTile.X, targetTile.Y));
            if (underCursor)
                return dist <= 3.5f && IsCursorOn(cursorTile, targetTile);

            bool facing = (int)grabTile.X == targetTile.X && (int)grabTile.Y == targetTile.Y;
            return (facing && dist <= 3.5f) || dist <= 1.85f;
        }

        /// <summary>Whether the cursor is on a door, sign or post, which are drawn two tiles tall.</summary>
        private static bool IsCursorOn(Vector2 cursorTile, Point tile)
        {
            return (int)cursorTile.X == tile.X && ((int)cursorTile.Y == tile.Y || (int)cursorTile.Y == tile.Y - 1);
        }

        private void DrawReturnPost(SpriteBatch b, Vector2 playerTile)
        {
            if (_returnPostTexture == null)
                return;

            Vector2 worldPos = new(ActiveReturnPostTile.X * Game1.tileSize, (ActiveReturnPostTile.Y - 1) * Game1.tileSize);
            Vector2 localPos = Game1.GlobalToLocal(Game1.viewport, worldPos);
            float depth = ((ActiveReturnPostTile.Y + 1) * Game1.tileSize) / 10000f;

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

            if (ShowsLabels && Vector2.Distance(playerTile, new Vector2(ActiveReturnPostTile.X, ActiveReturnPostTile.Y)) <= 3.5f)
            {
                EnsureFloatingLabelsCache();
                DrawFloatingLabel(b, localPos + new Vector2(32f, -18f), _cachedReturnPostLabel, _cachedReturnPostLabelSize, depth + 0.01f);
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

            if (ShowsLabels && Vector2.Distance(playerTile, new Vector2(ActiveHostSignTile.X, ActiveHostSignTile.Y)) <= 3.5f)
            {
                EnsureFloatingLabelsCache();
                DrawFloatingLabel(b, localPos + new Vector2(32f, -16f), _cachedHostSignLabel, _cachedHostSignLabelSize, depth + 0.01f);
            }
        }

        private void EnsureFloatingLabelsCache()
        {
            LocalizedContentManager.LanguageCode lang = LocalizedContentManager.CurrentLanguageCode;
            if (!string.IsNullOrEmpty(_cachedReturnPostLabel) && _floatingLabelLang == lang)
                return;

            _floatingLabelLang = lang;
            _cachedHouseDoorLabel = _helper.Translation.Get("tour.interior.house_label").ToString();
            _cachedHouseDoorLabelSize = Game1.smallFont.MeasureString(_cachedHouseDoorLabel);
            _cachedShedDoorLabel = _helper.Translation.Get("tour.interior.shed_label").ToString();
            _cachedShedDoorLabelSize = Game1.smallFont.MeasureString(_cachedShedDoorLabel);
            _cachedReturnPostLabel = _helper.Translation.Get("busstop.return.label").ToString();
            _cachedReturnPostLabelSize = Game1.smallFont.MeasureString(_cachedReturnPostLabel);
            _cachedHostSignLabel = _helper.Translation.Get("hostsign.label").ToString();
            _cachedHostSignLabelSize = Game1.smallFont.MeasureString(_cachedHostSignLabel);
        }

        private void DrawFloatingLabel(SpriteBatch b, Vector2 centerTop, string label, Vector2 size, float depth)
        {
            SpriteFont font = Game1.smallFont;
            int padX = 12;
            int padY = 6;
            int boxW = (int)size.X + padX * 2;
            int boxH = (int)size.Y + padY * 2;
            int x = (int)(centerTop.X - boxW / 2f);
            int y = (int)(centerTop.Y - boxH);

            // The clock is drawn over the world: where it would hide the label, the label goes below its post or door
            float scale = Game1.options.uiScale / Game1.options.zoomLevel;
            if (x + boxW > Game1.viewport.Width - 300 * scale && y < 250 * scale)
                y = (int)centerTop.Y + 2 * Game1.tileSize + 24;

            // While the guide speaks right there, the words of the guide come first: the label waits
            if (_hostCompanion.SpeechBubble.Intersects(new Rectangle(x, y, boxW, boxH)))
                return;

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
