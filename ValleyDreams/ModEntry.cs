using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.Services;
using ValleyDreams.UI;
using ValleyDreams.Watercolor;

namespace ValleyDreams
{
    public sealed class ModEntry : Mod
    {
        public static ulong CurrentTick { get; private set; }

        private DreamConfig _config = new();
        private DreamCatalogService _catalog = null!;
        private FreeDecorCatalog _freeDecorCatalog = null!;
        private FreeDecorService _freeDecorService = null!;
        private FreeDecorRenderer _freeDecorRenderer = null!;
        private DreamHostCompanionService _hostCompanion = null!;
        private DreamFarmExporter _exporter = null!;
        private DreamTourManager _tourManager = null!;
        private DreamSubmissionClient _submissionClient = null!;
        private TravelRelayService _travelRelay = null!;
        private DreamDeletionService _deletionService = null!;
        private BusStopTourPostService _busStopPost = null!;
        private DreamAtomicDataStore _dataStore = null!;
        private DreamJournalService _journal = null!;
        private DreamFarmCopyPrecheckService _copyPrecheck = null!;
        private DreamFarmRollbackService _copyRollback = null!;
        private DreamFarmApplierService _copyApplier = null!;
        private DreamBlueprintService _blueprint = null!;
        private DreamBlueprintRenderer _blueprintRenderer = null!;
        private bool _terrainReapplyPending;

        private PendingFarmSubmit? _pendingFarmSubmit;

        private sealed class PendingFarmSubmit
        {
            public string Author { get; init; } = string.Empty;
            public string Message { get; init; } = string.Empty;
            public string DreamCode { get; init; } = string.Empty;
            public string ThemeId { get; init; } = "parchment";
            public string StampId { get; init; } = "star";
            public List<string> Tags { get; init; } = new();
            public string MusicTrackId { get; init; } = "auto";
            public string HostArchetype { get; init; } = "BrightSocial";
            public string HostTourLine { get; init; } = string.Empty;
            public bool ArrivedOnFarm { get; set; }
            public ulong ReadyAfterTick { get; set; }
        }

        public override void Entry(IModHelper helper)
        {
            _config = helper.ReadConfig<DreamConfig>();
            bool configChanged = false;
            if (string.IsNullOrWhiteSpace(_config.SubmissionEndpointUrl))
            {
                _config.SubmissionEndpointUrl = DreamConfig.DefaultEndpointUrl;
                configChanged = true;
            }
            if (_config.BusStopPostTileX == 19 && _config.BusStopPostTileY == 11)
            {
                _config.BusStopPostTileX = DreamConfig.DefaultBusStopPostTileX;
                _config.BusStopPostTileY = DreamConfig.DefaultBusStopPostTileY;
                configChanged = true;
            }
            // v1.4.2: Valley Architect opens with F8, the old key for the photo of the farm: with both mods that photo was never
            // taken. It moves once; whoever wants F8 back can choose it again in the settings
            if (_config.ExportHotkey == SButton.F8 && !_config.ExportHotkeyReviewed && helper.ModRegistry.IsLoaded("Juxxan3.ValleyArchitect"))
            {
                _config.ExportHotkey = DreamConfig.DefaultExportHotkey;
                _config.ExportHotkeyReviewed = true;
                configChanged = true;
            }
            if (configChanged)
                helper.WriteConfig(_config);

            DreamscapeArt.Initialize(helper, Monitor);
            _dataStore = new DreamAtomicDataStore(helper, Monitor);
            _catalog = new DreamCatalogService(helper, Monitor, _dataStore);
            _journal = new DreamJournalService(Monitor, _dataStore);
            _freeDecorCatalog = new FreeDecorCatalog();
            _freeDecorService = new FreeDecorService(helper, Monitor, () => _config, _freeDecorCatalog, _dataStore, new WallPaintingService(helper.Translation, _journal));
            _journal.Torn += _freeDecorService.TakeDown;
            _hostCompanion = new DreamHostCompanionService(helper, Monitor);
            _exporter = new DreamFarmExporter(helper, Monitor, () => _config, _freeDecorService, _catalog, () => _catalog.ReloadCatalog());
            _tourManager = new DreamTourManager(helper, Monitor, () => _config, _catalog, _hostCompanion, OpenAlbumMenu) { Journal = _journal, OpenEasel = OpenEasel };
            _freeDecorRenderer = new FreeDecorRenderer(helper, _freeDecorService, _tourManager);
            _submissionClient = new DreamSubmissionClient(helper, Monitor, () => _config, _catalog, _exporter);
            _travelRelay = new TravelRelayService(Monitor, () => _config);
            _submissionClient.SetActiveTourCodeProvider(() => _tourManager.IsInAnyTourLocation ? _tourManager.ActiveEntry?.Snapshot?.DreamCode : null);
            _tourManager.SetCloudReportHandlers(
                code => _submissionClient.ReportDreamAsync(code),
                code => _submissionClient.HasReportedInSession(code));
            _tourManager.SetCloudCommunityHandlers(
                (code, cb) => _submissionClient.ToggleHeartAsync(code, cb),
                (code, cb) => _submissionClient.ToggleWeeklyVoteAsync(code, cb),
                (code, kudosType, cb) => _submissionClient.SendKudosAsync(code, kudosType, cb));
            _deletionService = new DreamDeletionService(helper, Monitor, _catalog, _tourManager, _submissionClient);
            _busStopPost = new BusStopTourPostService(helper, () => _config, OpenAlbumMenu);

            // v1.3.0 Safe Farm Copy engine (custom data in files of its own, atomic .tmp + .bak, zero save XML edits)
            _copyPrecheck = new DreamFarmCopyPrecheckService(helper, Monitor);
            _copyRollback = new DreamFarmRollbackService(helper, Monitor, _dataStore, _exporter, _freeDecorService);
            _copyApplier = new DreamFarmApplierService(
                helper,
                Monitor,
                () => _config,
                _dataStore,
                _copyPrecheck,
                _copyRollback,
                _freeDecorService,
                () => _tourManager.IsInTour);
            _copyRollback.AttachApplier(_copyApplier);

            // v1.3.0 Part 2 Ghost Blueprint (read-only visual guide, host and farmhands, blueprint_SAVE.json)
            _blueprint = new DreamBlueprintService(helper, Monitor, () => _config, _dataStore, _copyPrecheck, _freeDecorService);
            _blueprintRenderer = new DreamBlueprintRenderer(helper, _blueprint, _freeDecorService, _tourManager, () => _config, OpenBlueprintMaterialsMenu);
            _freeDecorService.PlacementsChanged += _blueprint.MarkDirty;

            helper.Events.GameLoop.GameLaunched += OnGameLaunched;
            helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
            helper.Events.GameLoop.DayStarted += OnDayStarted;
            helper.Events.Content.AssetReady += OnAssetReady;
            helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
            helper.Events.GameLoop.Saving += OnSaving;
            helper.Events.GameLoop.DayEnding += OnDayEnding;
            helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
            helper.Events.Multiplayer.PeerConnected += OnPeerConnected;
            helper.Events.Multiplayer.ModMessageReceived += OnModMessageReceived;

            helper.Events.Player.Warped += OnWarped;
            helper.Events.Input.ButtonPressed += OnButtonPressed;
            helper.Events.Display.RenderedStep += OnRenderedStep;
            helper.Events.Display.RenderedWorld += OnRenderedWorld;
            helper.Events.Display.RenderedHud += OnRenderedHud;
            helper.Events.Display.RenderedActiveMenu += (_, e) => DreamNotice.DrawOnWindow(e.SpriteBatch);

            helper.Events.World.ObjectListChanged += (_, e) => MarkBlueprintDirty(e.Location);
            helper.Events.World.TerrainFeatureListChanged += (_, e) => MarkBlueprintDirty(e.Location);
            helper.Events.World.FurnitureListChanged += (_, e) => MarkBlueprintDirty(e.Location);
            helper.Events.World.BuildingListChanged += (_, e) => MarkBlueprintDirty(e.Location);
            helper.Events.Player.InventoryChanged += (_, e) =>
            {
                if (e.IsLocalPlayer)
                    _blueprint.MarkDirty();
            };

            RegisterConsoleCommands(helper);
        }

        private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
        {
            _hostCompanion.InitializeIntegrationCheck();
            DreamSounds.Register(Helper, Monitor);
            _catalog.ReloadCatalog();
            RegisterGmcm();
        }

        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            _pendingFarmSubmit = null;
            _catalog.ReloadCatalog();
            _catalog.SyncActiveSaveDreamCode();
            _freeDecorService.LoadForCurrentSave();
            _tourManager.ForceCleanupBeforeSave();
            ReapplyCopiedTerrain("save loaded");
            // v1.3.2 (M4): when a Farmhand finishes loading into a co-op session, ask the Host for any active terrain patches.
            if (Context.IsMultiplayer && !Context.IsMainPlayer)
            {
                Helper.Multiplayer.SendMessage(
                    true,
                    DreamTerrainBridgeService.CoopTerrainRequestMessageType,
                    modIDs: new[] { ModManifest.UniqueID },
                    playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID });
            }
            _blueprint.LoadForCurrentSave();
        }

        private void OnPeerConnected(object? sender, PeerConnectedEventArgs e)
        {
            if (Context.IsWorldReady && Context.IsMainPlayer)
                _copyApplier.BroadcastTerrainStateToPeers(new[] { e.Peer.PlayerID }, sendClearIfNone: false);
        }

        private void OnModMessageReceived(object? sender, ModMessageReceivedEventArgs e)
        {
            if (!string.Equals(e.FromModID, ModManifest.UniqueID, StringComparison.OrdinalIgnoreCase))
                return;

            if (string.Equals(e.Type, DreamTerrainBridgeService.CoopTerrainMessageType, StringComparison.Ordinal))
            {
                _copyApplier.HandleCoopTerrainMessage(e.ReadAs<CoopTerrainSyncMessage>());
            }
            else if (string.Equals(e.Type, DreamTerrainBridgeService.CoopTerrainRequestMessageType, StringComparison.Ordinal) &&
                     Context.IsWorldReady && Context.IsMainPlayer)
            {
                _copyApplier.BroadcastTerrainStateToPeers(new[] { e.FromPlayerID }, sendClearIfNone: false);
            }
        }

        private void OnDayStarted(object? sender, DayStartedEventArgs e)
        {
            ReapplyCopiedTerrain("day started");
            if (_blueprint.IsActive)
                _blueprint.RebuildForCurrentLocation();
        }

        private void MarkBlueprintDirty(GameLocation? location)
        {
            // Farm, FarmHouse/Cabin and Shed interiors are all the blueprint can target
            if (location is Farm || location is StardewValley.Locations.DecoratableLocation)
                _blueprint.MarkDirty();
        }

        private void OpenBlueprintMaterialsMenu()
        {
            if (!Context.IsWorldReady || !_blueprint.IsActive)
                return;

            _blueprint.RebuildForCurrentLocation();
            Game1.activeClickableMenu = new BlueprintMaterialsMenu(Helper, Monitor, _blueprint, _blueprintRenderer);
        }

        private void OnAssetReady(object? sender, AssetReadyEventArgs e)
        {
            // Another mod (or SMAPI propagation) reloaded the farm map: re-apply copied terrain on the next tick
            if (!Context.IsWorldReady || Game1.getFarm() is not Farm farm || string.IsNullOrWhiteSpace(farm.mapPath?.Value))
                return;

            if (e.NameWithoutLocale.IsEquivalentTo(farm.mapPath.Value))
                _terrainReapplyPending = true;
        }

        private void ReapplyCopiedTerrain(string reason)
        {
            _terrainReapplyPending = false;
            int applied = _copyApplier.ReapplyPersistedTerrain();
            if (applied > 0)
                Monitor.Log($"[ValleyDreams] Re-applied {applied} copied terrain patch(es) from data/ ({reason}).", LogLevel.Trace);
        }

        /// <summary>For other mods of the same author: the relay of the travelling children (see <see cref="IValleyDreamsTravelApi"/>).</summary>
        public override object GetApi() => _travelRelay;

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            CurrentTick++;
            if (_terrainReapplyPending && Context.IsWorldReady)
                ReapplyCopiedTerrain("farm map reloaded");
            _blueprint.OnUpdateTicked();
            _tourManager.OnUpdateTicked();
            _exporter.ProcessPendingScreenshots();
            _submissionClient.ProcessPendingToasts();
            _travelRelay.Pump();
            _journal.Pump();
            if (Context.IsPlayerFree && !_freeDecorService.IsActive && _freeDecorService.FindPaintingInReach() != null)
                Game1.mouseCursor = Game1.cursor_look;

            if (_pendingFarmSubmit != null &&
                _pendingFarmSubmit.ArrivedOnFarm &&
                Context.IsWorldReady &&
                Game1.currentLocation is Farm &&
                !Game1.isWarping &&
                !Game1.fadeToBlack &&
                Context.IsPlayerFree &&
                CurrentTick >= _pendingFarmSubmit.ReadyAfterTick)
            {
                PendingFarmSubmit pending = _pendingFarmSubmit;
                _pendingFarmSubmit = null;

                _submissionClient.SubmitCurrentFarm(
                    pending.Author,
                    pending.Message,
                    pending.DreamCode,
                    pending.ThemeId,
                    pending.StampId,
                    pending.Tags,
                    pending.MusicTrackId,
                    pending.HostArchetype,
                    pending.HostTourLine);
            }
        }

        private void OnSaving(object? sender, SavingEventArgs e)
        {
            _pendingFarmSubmit = null;
            _freeDecorService.Deactivate();
            _tourManager.ForceCleanupBeforeSave();
        }

        private void OnDayEnding(object? sender, DayEndingEventArgs e)
        {
            _pendingFarmSubmit = null;
            _freeDecorService.Deactivate();
            _tourManager.ForceCleanupBeforeSave();
        }

        private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
        {
            _pendingFarmSubmit = null;
            _freeDecorService.UnloadOnTitle();
            _tourManager.ForceCleanupBeforeSave();
            _copyApplier.ClearClientCoopTerrainCache();
            _blueprint.ClearMemory();
            _journal.ForgetPictures();
        }

        private void OnWarped(object? sender, WarpedEventArgs e)
        {
            // v1.3.2 (B3): guard explicitly for local player before notifying tour and visual services.
            if (!e.IsLocalPlayer)
                return;

            _tourManager.OnWarped(e);
            _freeDecorService.OnWarped(e);
            if (_blueprint.IsActive)
                _blueprint.RebuildForCurrentLocation();

            if (_pendingFarmSubmit != null && e.NewLocation is Farm)
            {
                // Wait ~20 ticks after warp fade finishes so takeMapScreenshot captures a crisp, settled frame
                _pendingFarmSubmit.ArrivedOnFarm = true;
                _pendingFarmSubmit.ReadyAfterTick = CurrentTick + 20;
            }
        }

        private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
        {
            if (!Context.IsWorldReady)
                return;

            if (Context.IsPlayerFree && _config.JournalHotkey != SButton.None && e.Button == _config.JournalHotkey)
            {
                Helper.Input.Suppress(e.Button);
                OpenJournal();
                return;
            }

            if (_tourManager.IsInAnyTourLocation)
            {
                _tourManager.OnButtonPressed(e);
                return;
            }

            if (Context.IsPlayerFree && _config.FreeDecorHotkey != SButton.None && e.Button == _config.FreeDecorHotkey)
            {
                Helper.Input.Suppress(e.Button);
                _freeDecorService.ToggleMode();
                return;
            }

            if (Context.IsPlayerFree && _config.ToggleBlueprintKey != SButton.None && e.Button == _config.ToggleBlueprintKey && _blueprint.IsActive)
            {
                Helper.Input.Suppress(e.Button);
                bool visible = _blueprint.ToggleVisibility();
                Game1.playSound("smallSelect");
                DreamNotice.Show(Helper.Translation.Get(visible ? "blueprint.msg.shown" : "blueprint.msg.hidden"), HUDMessage.newQuest_type);
                return;
            }

            // Ghost Blueprint HUD bar taps (sits below the F7 bar, so both never overlap)
            if (_blueprintRenderer.OnButtonPressed(e))
                return;

            if (_freeDecorService.IsActive)
            {
                if (_freeDecorService.OnButtonPressed(e))
                    return;
            }

            if (Context.IsPlayerFree && _config.ExportHotkey != SButton.None && e.Button == _config.ExportHotkey)
            {
                Helper.Input.Suppress(e.Button);
                _exporter.ExportCurrentFarm(
                    customMessage: string.IsNullOrWhiteSpace(_catalog.Prefs.LastWelcomeMessage) ? null : _catalog.Prefs.LastWelcomeMessage,
                    customAuthor: string.IsNullOrWhiteSpace(_catalog.Prefs.DefaultAuthorName) ? null : _catalog.Prefs.DefaultAuthorName,
                    dreamCode: _catalog.EnsureMyDreamCode(),
                    cardThemeId: _catalog.Prefs.MyCardThemeId,
                    cardStampId: _catalog.Prefs.MyCardStampId,
                    cardTags: _catalog.Prefs.MyCardTags,
                    musicTrackId: _catalog.Prefs.MyMusicTrackId,
                    hostArchetype: _catalog.Prefs.MyHostArchetype,
                    hostTourLine: _catalog.Prefs.MyHostTourLine);
                return;
            }

            if (Context.IsPlayerFree && e.Button.IsActionButton() && _freeDecorService.FindPaintingInReach() is { } painting)
            {
                Helper.Input.Suppress(e.Button);
                OpenJournal(painting.Id);
                return;
            }

            _busStopPost.OnButtonPressed(e);
        }

        /// <summary>v2.0.0: the dream journal, at the page of that postcard or at the last one.</summary>
        private void OpenJournal(string? openAt = null)
        {
            if (!Context.IsWorldReady)
                return;

            _freeDecorService.Deactivate();
            bool canHang = FreeDecorService.GetEditableLocationKey(Game1.currentLocation) != null;
            Game1.activeClickableMenu = new DreamJournalMenu(
                Helper.Translation,
                _journal,
                DreamAgain,
                canHang ? _freeDecorService.StartHanging : null,
                OpenEasel,
                openAt);
        }

        /// <summary>v2.0.0: the easel, to paint whatever is in front of the player: a farm they dream of or a corner of their valley.</summary>
        private void OpenEasel()
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null || Game1.eventUp)
                return;

            _freeDecorService.Deactivate();
            DreamNotice.DismissAll();
            Game1.activeClickableMenu = new DreamEaselMenu(
                Monitor,
                Helper.Translation,
                technique => _tourManager.IsInAnyTourLocation && _tourManager.ActiveEntry is { } dreamt
                    ? _journal.Draft(dreamt.Snapshot, technique, isPaintedByHand: true)
                    : _journal.DraftHere(technique),
                _journal.Keep);
        }

        /// <summary>v2.0.0: back to a farm of the journal; if it is no longer in this computer, it is asked of the cloud.</summary>
        private void DreamAgain(string code)
        {
            string wanted = DreamCardProfile.NormalizeDreamCode(code);
            DreamCatalogEntry? entry = _catalog.FindByDreamCode(wanted);
            if (entry is { IsCloudStub: false })
            {
                _tourManager.StartTour(entry);
                return;
            }

            if (!_submissionClient.IsCloudOnlineEnabled)
            {
                DreamNotice.Show(Helper.Translation.Get("album.search.code_not_found", new { code = wanted }), HUDMessage.error_type);
                return;
            }

            DreamNotice.Show(Helper.Translation.Get("cloud.searching", new { code = wanted }), HUDMessage.newQuest_type);
            _submissionClient.FetchDreamByCodeAsync(wanted, result =>
            {
                if (result.Success && result.Entry != null && Context.IsPlayerFree)
                    _tourManager.StartTour(result.Entry);
                else
                    DreamNotice.Show(result.Message, result.Success ? HUDMessage.newQuest_type : HUDMessage.error_type);
            });
        }

        /// <summary>
        /// v2.0.0: true while the game photographs a whole map, piece by piece. What belongs to the screen and not to the land
        /// (bars, labels, plans) came out repeated in every piece of the farm's photo.
        /// </summary>
        internal static bool IsMapPhoto => Game1.game1 is { takingMapScreenshot: true };

        private void OnRenderedStep(object? sender, RenderedStepEventArgs e)
        {
            _freeDecorRenderer.OnRenderedStep(e);
            if (_tourManager.IsInAnyTourLocation)
                _hostCompanion.OnRenderedStep(e, _tourManager.IsPhotoMode);
        }

        private void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
        {
            _busStopPost.OnRenderedWorld(e.SpriteBatch);
            _tourManager.OnRenderedWorld(e.SpriteBatch);
            if (IsMapPhoto)
                return;

            _blueprintRenderer.OnRenderedWorld(e.SpriteBatch);
            _freeDecorRenderer.OnRenderedWorld(e.SpriteBatch);
            if (_tourManager.IsInAnyTourLocation)
                _hostCompanion.OnRenderedWorld(e.SpriteBatch, _tourManager.IsPhotoMode);
        }

        private void OnRenderedHud(object? sender, RenderedHudEventArgs e)
        {
            if (IsMapPhoto)
                return;

            _tourManager.OnRenderedHud(e.SpriteBatch);
            _freeDecorService.OnRenderedHud(e.SpriteBatch);
            _blueprintRenderer.OnRenderedHud(e.SpriteBatch);
        }

        private void OpenAlbumMenu()
        {
            if (!Context.IsWorldReady)
                return;

            _freeDecorService.Deactivate();
            Game1.activeClickableMenu = new DreamAlbumMenu(
                Helper,
                Monitor,
                _catalog,
                _exporter,
                _tourManager,
                _submissionClient,
                _deletionService,
                _config,
                WarpToFarmAndAutoSubmit,
                () => _freeDecorService.ToggleMode(),
                initialTab: 0,
                copyUi: BuildCopyUiContext(),
                journal: _journal,
                openJournal: () => OpenJournal());
        }

        /// <summary>v1.3.0 Part 3: services the album and the Copy / Blueprint modal share.</summary>
        private FarmCopyUiContext BuildCopyUiContext()
        {
            return new FarmCopyUiContext
            {
                Helper = Helper,
                Monitor = Monitor,
                GetConfig = () => _config,
                Precheck = _copyPrecheck,
                Applier = _copyApplier,
                Rollback = _copyRollback,
                Blueprint = _blueprint,
                Tour = _tourManager,
                FreeDecor = _freeDecorService,
                OpenMaterialsMenu = OpenBlueprintMaterialsMenu
            };
        }

        private void WarpToFarmAndAutoSubmit(
            string author,
            string message,
            string dreamCode,
            string themeId,
            string stampId,
            List<string> tags)
        {
            if (!Context.IsWorldReady || Game1.getFarm() is not Farm farm)
                return;

            _pendingFarmSubmit = new PendingFarmSubmit
            {
                Author = author,
                Message = message,
                DreamCode = dreamCode,
                ThemeId = themeId,
                StampId = stampId,
                Tags = tags,
                MusicTrackId = _catalog.Prefs.MyMusicTrackId,
                HostArchetype = _catalog.Prefs.MyHostArchetype,
                HostTourLine = _catalog.Prefs.MyHostTourLine
            };

            Point entry = farm.GetMainFarmHouseEntry();
            DreamNotice.Show(Helper.Translation.Get("submit.warping_to_farm"), HUDMessage.newQuest_type);
            Game1.warpFarmer("Farm", entry.X, entry.Y + 1, 2);
        }

        private void RegisterGmcm()
        {
            IGenericModConfigMenuApi? gmcm = RoomyConfigMenu.Around(Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu"));
            if (gmcm == null)
                return;

            gmcm.Register(
                mod: ModManifest,
                reset: () => _config = new DreamConfig(),
                save: () => Helper.WriteConfig(_config));

            gmcm.AddSectionTitle(
                mod: ModManifest,
                text: () => Helper.Translation.Get("gmcm.section.general"));

            gmcm.AddKeybind(
                mod: ModManifest,
                getValue: () => _config.ExportHotkey,
                setValue: value => _config.ExportHotkey = value,
                name: () => Helper.Translation.Get("gmcm.export_hotkey.name"),
                tooltip: () => Helper.Translation.Get("gmcm.export_hotkey.tooltip"));

            gmcm.AddKeybind(
                mod: ModManifest,
                getValue: () => _config.FreeDecorHotkey,
                setValue: value => _config.FreeDecorHotkey = value,
                name: () => Helper.Translation.Get("gmcm.decor_hotkey.name"),
                tooltip: () => Helper.Translation.Get("gmcm.decor_hotkey.tooltip"));

            gmcm.AddKeybind(
                mod: ModManifest,
                getValue: () => _config.JournalHotkey,
                setValue: value => _config.JournalHotkey = value,
                name: () => Helper.Translation.Get("gmcm.journal_key.name"),
                tooltip: () => Helper.Translation.Get("gmcm.journal_key.tooltip"));

            gmcm.AddTextOption(
                mod: ModManifest,
                getValue: () => _config.FreeDecorEconomyMode,
                setValue: value => _config.FreeDecorEconomyMode = value,
                name: () => Helper.Translation.Get("gmcm.decor_economy.name"),
                tooltip: () => Helper.Translation.Get("gmcm.decor_economy.tooltip"),
                allowedValues: new[] { "Creative", "GoldCost" },
                formatAllowedValue: value => Helper.Translation.Get("gmcm.decor_economy.value." + value));

            gmcm.AddNumberOption(
                mod: ModManifest,
                getValue: () => _config.MaxFreeDecorPerLocation,
                setValue: value => _config.MaxFreeDecorPerLocation = value,
                name: () => Helper.Translation.Get("gmcm.decor_max.name"),
                tooltip: () => Helper.Translation.Get("gmcm.decor_max.tooltip"),
                min: 20,
                max: 500,
                interval: 10);

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.PauseTimeDuringTour,
                setValue: value => _config.PauseTimeDuringTour = value,
                name: () => Helper.Translation.Get("gmcm.pause_time.name"),
                tooltip: () => Helper.Translation.Get("gmcm.pause_time.tooltip"));

            gmcm.AddTextOption(
                mod: ModManifest,
                getValue: () => _config.DreamEntrance,
                setValue: value => _config.DreamEntrance = value,
                name: () => Helper.Translation.Get("gmcm.dream_entrance.name"),
                tooltip: () => Helper.Translation.Get("gmcm.dream_entrance.tooltip"),
                allowedValues: new[] { DreamConfig.EntranceFirstTime, DreamConfig.EntranceAlways, DreamConfig.EntranceShort, DreamConfig.EntranceOff },
                formatAllowedValue: value => Helper.Translation.Get("gmcm.dream_entrance.value." + value));

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.TourWalkSpeedBoost,
                setValue: value => _config.TourWalkSpeedBoost = value,
                name: () => Helper.Translation.Get("gmcm.tour_speed_boost.name"),
                tooltip: () => Helper.Translation.Get("gmcm.tour_speed_boost.tooltip"));

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.ShowBusStopBeacon,
                setValue: value => _config.ShowBusStopBeacon = value,
                name: () => Helper.Translation.Get("gmcm.show_beacon.name"),
                tooltip: () => Helper.Translation.Get("gmcm.show_beacon.tooltip"));

            gmcm.AddNumberOption(
                mod: ModManifest,
                getValue: () => _config.BusStopPostTileX,
                setValue: value => _config.BusStopPostTileX = value,
                name: () => Helper.Translation.Get("gmcm.post_tile_x.name"),
                tooltip: () => Helper.Translation.Get("gmcm.post_tile_x.tooltip"),
                min: 0,
                max: 45,
                interval: 1);

            gmcm.AddNumberOption(
                mod: ModManifest,
                getValue: () => _config.BusStopPostTileY,
                setValue: value => _config.BusStopPostTileY = value,
                name: () => Helper.Translation.Get("gmcm.post_tile_y.name"),
                tooltip: () => Helper.Translation.Get("gmcm.post_tile_y.tooltip"),
                min: 0,
                max: 29,
                interval: 1);

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.EnableOnlineSubmission,
                setValue: value => _config.EnableOnlineSubmission = value,
                name: () => Helper.Translation.Get("gmcm.enable_online_submit.name"),
                tooltip: () => Helper.Translation.Get("gmcm.enable_online_submit.tooltip"));

            gmcm.AddTextOption(
                mod: ModManifest,
                getValue: () => _config.SubmissionEndpointUrl,
                setValue: value => _config.SubmissionEndpointUrl = value?.Trim() ?? string.Empty,
                name: () => Helper.Translation.Get("gmcm.submit_endpoint.name"),
                tooltip: () => Helper.Translation.Get("gmcm.submit_endpoint.tooltip"));

            gmcm.AddNumberOption(
                mod: ModManifest,
                getValue: () => _config.CloudCacheMaxEntries,
                setValue: value => _config.CloudCacheMaxEntries = value,
                name: () => Helper.Translation.Get("gmcm.cloud_cache_max.name"),
                tooltip: () => Helper.Translation.Get("gmcm.cloud_cache_max.tooltip"),
                min: 5,
                max: 100,
                interval: 5);

            gmcm.AddSectionTitle(
                mod: ModManifest,
                text: () => Helper.Translation.Get("gmcm.section.copy"));

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.DefaultAllowFarmCopy,
                setValue: value => _config.DefaultAllowFarmCopy = value,
                name: () => Helper.Translation.Get("gmcm.default_allow_copy.name"),
                tooltip: () => Helper.Translation.Get("gmcm.default_allow_copy.tooltip"));

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.CopyUseGoldCost,
                setValue: value => _config.CopyUseGoldCost = value,
                name: () => Helper.Translation.Get("gmcm.copy_gold_cost.name"),
                tooltip: () => Helper.Translation.Get("gmcm.copy_gold_cost.tooltip"));

            gmcm.AddSectionTitle(
                mod: ModManifest,
                text: () => Helper.Translation.Get("gmcm.section.blueprint"));

            gmcm.AddKeybind(
                mod: ModManifest,
                getValue: () => _config.ToggleBlueprintKey,
                setValue: value => _config.ToggleBlueprintKey = value,
                name: () => Helper.Translation.Get("gmcm.blueprint_key.name"),
                tooltip: () => Helper.Translation.Get("gmcm.blueprint_key.tooltip"));

            gmcm.AddNumberOption(
                mod: ModManifest,
                getValue: () => _config.BlueprintOpacity,
                setValue: value => _config.BlueprintOpacity = Math.Clamp(value, 0.25f, 0.85f),
                name: () => Helper.Translation.Get("gmcm.blueprint_opacity.name"),
                tooltip: () => Helper.Translation.Get("gmcm.blueprint_opacity.tooltip"),
                min: 0.25f,
                max: 0.85f,
                interval: 0.05f,
                formatValue: value => ((int)Math.Round(value * 100f)).ToString() + "%");

            gmcm.AddBoolOption(
                mod: ModManifest,
                getValue: () => _config.ShowBlueprintHudBar,
                setValue: value => _config.ShowBlueprintHudBar = value,
                name: () => Helper.Translation.Get("gmcm.blueprint_hud.name"),
                tooltip: () => Helper.Translation.Get("gmcm.blueprint_hud.tooltip"));
        }

        private void RegisterConsoleCommands(IModHelper helper)
        {
            helper.ConsoleCommands.Add(
                "dreams_menu",
                "Opens the Valley Dreams Album from any map.",
                HandleMenuCommand);

            helper.ConsoleCommands.Add(
                "dreams_journal",
                "Opens the dream journal, with the postcards of the farms you have visited and your own paintings.",
                (_, _) => OpenJournal());

            helper.ConsoleCommands.Add(
                "dreams_easel",
                "Sets up the easel to paint what is in front of you, in a dream or in your own valley.",
                (_, _) => OpenEasel());

            helper.ConsoleCommands.Add(
                "dreams_export",
                "Exports your current farm snapshot (interiors + FreeDecor + Music + Host Avatar + .zip). Usage: dreams_export [optional welcome message]",
                HandleExportCommand);

            helper.ConsoleCommands.Add(
                "dreams_visit",
                "Visits a Dream Farm from the catalog by ID, code, or index. Usage: dreams_visit <id|code|0>",
                HandleVisitCommand);

            helper.ConsoleCommands.Add(
                "dreams_code",
                "Jumps directly to a Dream Farm by its VD-XXXX-XXXX Dream Code (downloads from cloud if not cached locally). Usage: dreams_code <VD-XXXX-XXXX>",
                HandleCodeCommand);

            helper.ConsoleCommands.Add(
                "dreams_fetch",
                "Downloads a Dream Farm from Cloudflare by its VD-XXXX-XXXX code into local Cache\\. Usage: dreams_fetch <VD-XXXX-XXXX>",
                HandleFetchCommand);

            helper.ConsoleCommands.Add(
                "dreams_cloud_health",
                "Checks connectivity against GET <SubmissionEndpointUrl>/health and prints the response.",
                HandleCloudHealthCommand);

            helper.ConsoleCommands.Add(
                "dreams_leave",
                "Immediately leaves the current Dream Farm tour and purges all ephemeral maps.",
                HandleLeaveCommand);

            helper.ConsoleCommands.Add(
                "dreams_reload",
                "Reloads the Dream Farms catalog live from assets, Content Packs, and local Exports.",
                HandleReloadCommand);

            helper.ConsoleCommands.Add(
                "dreams_decor",
                "Toggles Free Decor Mode (pixel-precise tiny object placement, Eraser [X], List [L]).",
                HandleDecorCommand);

            helper.ConsoleCommands.Add(
                "dreams_decor_clear",
                "Clears all Free Decor items from the current editable location.",
                HandleDecorClearCommand);

            helper.ConsoleCommands.Add(
                "dreams_delete",
                "Safely deletes one of your own exported Dream Farms by its VD-XXXX-XXXX code (Exports\\ only). Usage: dreams_delete <VD-XXXX-XXXX>",
                HandleDeleteCommand);

            helper.ConsoleCommands.Add(
                "dreams_status",
                "Prints Valley Dreams diagnostics (loaded farms, owned farms, Dream Codes, music, host companion, FreeDecor, tour state).",
                HandleStatusCommand);

            helper.ConsoleCommands.Add(
                "dreams_copy_precheck",
                "Safe Farm Copy analysis: farm type, installed vs missing mods, protected animal buildings, chests to evacuate and top 10 materials. Usage: dreams_copy_precheck <VD-XXXX-XXXX> [interiors_only]",
                HandleCopyPrecheckCommand);

            helper.ConsoleCommands.Add(
                "dreams_copy_apply",
                "Runs a Safe Direct Copy of a Dream Farm onto your real farm (host only, rollback saved first, Moving Chests for your items). Usage: dreams_copy_apply <VD-XXXX-XXXX> [interiors_only]",
                HandleCopyApplyCommand);

            helper.ConsoleCommands.Add(
                "dreams_copy_rollback",
                "Restores your farm exactly as it was before the last Safe Farm Copy (single use, Moving Chest items are kept).",
                HandleCopyRollbackCommand);

            helper.ConsoleCommands.Add(
                "dreams_copy_clear_terrain",
                "Removes copied terrain (data/applied_terrain_SAVE.json) and reloads the vanilla farm map.",
                HandleCopyClearTerrainCommand);

            helper.ConsoleCommands.Add(
                "dreams_blueprint_set",
                "Activates the Ghost Blueprint (read-only visual guide) of a Dream Farm on your farm. Usage: dreams_blueprint_set <VD-XXXX-XXXX>",
                HandleBlueprintSetCommand);

            helper.ConsoleCommands.Add(
                "dreams_blueprint_toggle",
                "Shows or hides the active Ghost Blueprint (same as the F6 key).",
                HandleBlueprintToggleCommand);

            helper.ConsoleCommands.Add(
                "dreams_blueprint_materials",
                "Opens the Ghost Blueprint materials and progress menu and prints pending materials.",
                HandleBlueprintMaterialsCommand);

            helper.ConsoleCommands.Add(
                "dreams_blueprint_clear",
                "Removes the active Ghost Blueprint and deletes data/blueprint_SAVE.json.",
                HandleBlueprintClearCommand);
        }

        private void HandleBlueprintSetCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before activating a Ghost Blueprint.", LogLevel.Warn);
                return;
            }

            if (args.Length == 0)
            {
                Monitor.Log("Usage: dreams_blueprint_set <VD-XXXX-XXXX>", LogLevel.Warn);
                return;
            }

            ResolveDreamForCopy(args, entry =>
            {
                if (entry?.Snapshot == null)
                {
                    Monitor.Log($"[ValleyDreams] No Dream Farm found for '{string.Join(" ", args)}'.", LogLevel.Warn);
                    return;
                }

                bool ok = _blueprint.ActivateBlueprint(
                    entry.Snapshot,
                    out string message,
                    requesterOwnsDream: entry.IsOwnedByPlayer || entry.IsLocalExport,
                    sourcePath: entry.SourceLabel + "/" + System.IO.Path.GetFileName((entry.FolderPath ?? string.Empty).TrimEnd('/', '\\')));
                Monitor.Log($"[ValleyDreams] {message}", ok ? LogLevel.Info : LogLevel.Warn);
                DreamNotice.Show(message, ok ? HUDMessage.newQuest_type : HUDMessage.error_type);
                if (ok)
                    LogBlueprintSummary();
            });
        }

        private void HandleBlueprintToggleCommand(string command, string[] args)
        {
            if (!_blueprint.IsActive)
            {
                Monitor.Log("[ValleyDreams] No Ghost Blueprint is active. Use dreams_blueprint_set <VD-XXXX-XXXX>.", LogLevel.Warn);
                return;
            }

            bool visible = _blueprint.ToggleVisibility();
            Monitor.Log($"[ValleyDreams] Ghost Blueprint {(visible ? "shown" : "hidden")}.", LogLevel.Info);
        }

        private void HandleBlueprintMaterialsCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady || !_blueprint.IsActive)
            {
                Monitor.Log("[ValleyDreams] No Ghost Blueprint is active. Use dreams_blueprint_set <VD-XXXX-XXXX>.", LogLevel.Warn);
                return;
            }

            _blueprint.RebuildForCurrentLocation();
            LogBlueprintSummary();
            OpenBlueprintMaterialsMenu();
        }

        private void HandleBlueprintClearCommand(string command, string[] args)
        {
            if (!_blueprint.IsActive && !Context.IsWorldReady)
            {
                Monitor.Log("[ValleyDreams] Load a save first.", LogLevel.Warn);
                return;
            }

            _blueprint.ClearBlueprint();
            Monitor.Log("[ValleyDreams] Ghost Blueprint cleared (data/blueprint_SAVE.json deleted).", LogLevel.Info);
        }

        private void LogBlueprintSummary()
        {
            BlueprintProgressSummary s = _blueprint.Summary;
            Monitor.Log($"=== Ghost Blueprint {_blueprint.DreamCode} '{_blueprint.FarmName}' ({(_blueprint.SameFarmType ? "same map" : "interiors only")}) ===", LogLevel.Info);
            Monitor.Log($"Progress   : {s.PlacedItems}/{s.TotalItems} ({s.CompletionPercent:0.#}%), missing mod items={s.MissingModItems}", LogLevel.Info);
            Monitor.Log($"Buildings {s.BuildingsPlaced}/{s.BuildingsTotal} - Flooring {s.FlooringPlaced}/{s.FlooringTotal} - Decor {s.DecorPlaced}/{s.DecorTotal} - Trees {s.TreesPlaced}/{s.TreesTotal} - FreeDecor {s.FreeDecorPlaced}/{s.FreeDecorTotal} - Interiors {s.InteriorsPlaced}/{s.InteriorsTotal}", LogLevel.Info);

            int shown = 0;
            foreach (MaterialRequirementEntry m in s.Materials)
            {
                if (m.PendingCount <= 0)
                    continue;

                Monitor.Log($"  [{m.Category}] {m.DisplayName} ({m.QualifiedItemId}) placed {m.PlacedCount}/{m.RequiredCount}, in backpack {m.InInventoryCount}{(m.IsMissingModItem ? " MISSING-MOD " + m.SourceModId : string.Empty)}", LogLevel.Info);
                if (++shown >= 25)
                {
                    Monitor.Log("  ... (open the menu for the full list)", LogLevel.Info);
                    break;
                }
            }

            if (shown == 0)
                Monitor.Log("  All pieces placed. Blueprint complete!", LogLevel.Info);
        }

        private void ResolveDreamForCopy(string[] args, Action<DreamCatalogEntry?> onResolved)
        {
            string raw = string.Join("", args.Where(a => !string.Equals(a, "interiors_only", StringComparison.OrdinalIgnoreCase))).Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                onResolved(null);
                return;
            }

            DreamCatalogEntry? entry = _catalog.FindByDreamCode(raw);
            if (entry != null && !entry.IsCloudStub)
            {
                onResolved(entry);
                return;
            }

            // Network only because the player typed this command (opt-in): never automatic
            if (DreamCardProfile.LooksLikeDreamCode(raw) && _submissionClient.IsCloudOnlineEnabled)
            {
                string norm = DreamCardProfile.NormalizeDreamCode(raw);
                Monitor.Log($"[ValleyDreams] '{norm}' not cached locally; downloading from Cloudflare...", LogLevel.Info);
                _submissionClient.FetchDreamByCodeAsync(norm, result =>
                {
                    if (!result.Success)
                        Monitor.Log($"[ValleyDreams] {result.Message}", LogLevel.Warn);
                    onResolved(result.Success ? result.Entry : null);
                });
                return;
            }

            onResolved(null);
        }

        private static FarmCopyOptions ParseCopyOptions(string[] args)
        {
            bool interiorsOnly = args.Any(a => string.Equals(a, "interiors_only", StringComparison.OrdinalIgnoreCase));
            return interiorsOnly ? FarmCopyOptions.InteriorsOnly() : new FarmCopyOptions();
        }

        private void HandleCopyPrecheckCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before running a copy precheck.", LogLevel.Warn);
                return;
            }

            if (args.Length == 0)
            {
                Monitor.Log("Usage: dreams_copy_precheck <VD-XXXX-XXXX> [interiors_only]", LogLevel.Warn);
                return;
            }

            FarmCopyOptions options = ParseCopyOptions(args);
            ResolveDreamForCopy(args, entry =>
            {
                if (entry?.Snapshot == null)
                {
                    Monitor.Log($"[ValleyDreams] No Dream Farm found for '{string.Join(" ", args)}'.", LogLevel.Warn);
                    return;
                }

                FarmCopyPrecheckReport r = _copyPrecheck.Analyze(entry.Snapshot, options, entry.IsOwnedByPlayer || entry.IsLocalExport);
                Monitor.Log($"=== Safe Farm Copy Precheck: {r.DreamCode} '{r.FarmName}' ===", LogLevel.Info);
                Monitor.Log($"Creator allows copy : {r.CreatorAllowsCopy}", LogLevel.Info);
                Monitor.Log($"Host player         : {r.IsHostPlayer}", LogLevel.Info);
                Monitor.Log($"Farm type           : source={r.SourceFarmType} target={r.TargetFarmType} same={r.SameFarmType}", LogLevel.Info);
                Monitor.Log($"Can copy            : exterior={r.CanCopyExterior} interiors={r.CanCopyInteriors} canApply={r.CanApply}", LogLevel.Info);
                Monitor.Log($"Protected           : animalBuildings={r.ExistingAnimalsBuildingsCount} chestsOrMachines={r.ProtectedChestsOrMachinesCount}", LogLevel.Info);
                Monitor.Log($"Missing mod items   : {r.MissingModItemCount}", LogLevel.Info);
                Monitor.Log($"Estimated gold      : {r.EstimatedGoldCost}g (charged only if CopyUseGoldCost={_config.CopyUseGoldCost})", LogLevel.Info);

                Monitor.Log($"Mods ({r.ModsReport.Count}):", LogLevel.Info);
                foreach (ModCompatibilityEntry mod in r.ModsReport)
                    Monitor.Log($"  [{(mod.IsInstalled ? "installed" : "MISSING")}] {mod.ModName} ({mod.ModId}) affectedItems={mod.AffectedItemCount}", LogLevel.Info);

                Monitor.Log($"Materials ({r.MaterialsList.Count} distinct, top 10):", LogLevel.Info);
                foreach (MaterialRequirementEntry m in r.MaterialsList.OrderByDescending(x => x.RequiredCount).Take(10))
                    Monitor.Log($"  [{m.Category}] {m.DisplayName} ({m.QualifiedItemId}) x{m.RequiredCount} owned/placed={m.OwnedOrPlacedCount}{(m.IsMissingModItem ? " MISSING-MOD " + m.SourceModId : string.Empty)}", LogLevel.Info);

                foreach (string w in r.Warnings)
                    Monitor.Log($"  Warning: {w}", LogLevel.Warn);

                if (r.MissingModItemCount > 0)
                    Monitor.Log("Clipboard text for Nexus:\n" + _copyPrecheck.BuildMissingModsClipboardText(r), LogLevel.Info);
            });
        }

        private void HandleCopyApplyCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before applying a Safe Farm Copy.", LogLevel.Warn);
                return;
            }

            if (args.Length == 0)
            {
                Monitor.Log("Usage: dreams_copy_apply <VD-XXXX-XXXX> [interiors_only]", LogLevel.Warn);
                return;
            }

            FarmCopyOptions options = ParseCopyOptions(args);
            ResolveDreamForCopy(args, entry =>
            {
                if (entry?.Snapshot == null)
                {
                    Monitor.Log($"[ValleyDreams] No Dream Farm found for '{string.Join(" ", args)}'.", LogLevel.Warn);
                    return;
                }

                _freeDecorService.Deactivate();
                FarmCopyResult result = _copyApplier.ApplyCopy(entry.Snapshot, options, entry.IsOwnedByPlayer || entry.IsLocalExport);
                LogCopyResult("Safe Farm Copy", result);
            });
        }

        private void HandleCopyRollbackCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before restoring a rollback.", LogLevel.Warn);
                return;
            }

            RollbackMetadata? meta = _copyRollback.GetRollbackMetadata();
            if (meta != null)
                Monitor.Log($"[ValleyDreams] Rollback found: created {meta.CreatedAtUtc}, farm '{meta.FarmName}', copy of {meta.AppliedDreamCode} '{meta.AppliedFarmName}' (completed={meta.ApplyCompleted}).", LogLevel.Info);

            _freeDecorService.Deactivate();
            FarmCopyResult result = _copyRollback.RestoreRollback();
            LogCopyResult("Rollback", result);
        }

        private void HandleCopyClearTerrainCommand(string command, string[] args)
        {
            bool ok = _copyApplier.ClearPersistedTerrain(out string message);
            Monitor.Log($"[ValleyDreams] {message}", ok ? LogLevel.Info : LogLevel.Warn);
        }

        private void LogCopyResult(string label, FarmCopyResult result)
        {
            LogLevel level = result.Success ? LogLevel.Info : LogLevel.Warn;
            Monitor.Log($"=== {label} Result ===", level);
            Monitor.Log($"Success            : {result.Success}", level);
            Monitor.Log($"Summary            : {result.SummaryMessage}", level);
            Monitor.Log($"Applied            : {result.AppliedCount}", level);
            Monitor.Log($"Skipped (mods)     : {result.SkippedMissingModCount}", level);
            Monitor.Log($"Evacuated items    : {result.EvacuatedItemsCount}", level);
            Monitor.Log($"Moving Chests      : {result.MovingChestsSpawned}", level);
            Monitor.Log($"Rollback saved     : {result.RollbackSaved}", level);
            foreach (string note in result.Notes)
                Monitor.Log($"  Note: {note}", level);
        }

        private void HandleMenuCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before opening the Valley Dreams Album.", LogLevel.Warn);
                return;
            }

            OpenAlbumMenu();
            Monitor.Log("Opened Valley Dreams Album menu.", LogLevel.Info);
        }

        private void HandleExportCommand(string command, string[] args)
        {
            string? customMessage = args.Length > 0 ? string.Join(" ", args) : null;
            string? customAuthor = string.IsNullOrWhiteSpace(_catalog.Prefs.DefaultAuthorName) ? null : _catalog.Prefs.DefaultAuthorName;
            _exporter.ExportCurrentFarm(
                customMessage: customMessage,
                customAuthor: customAuthor,
                dreamCode: _catalog.EnsureMyDreamCode(),
                cardThemeId: _catalog.Prefs.MyCardThemeId,
                cardStampId: _catalog.Prefs.MyCardStampId,
                cardTags: _catalog.Prefs.MyCardTags,
                musicTrackId: _catalog.Prefs.MyMusicTrackId,
                hostArchetype: _catalog.Prefs.MyHostArchetype,
                hostTourLine: _catalog.Prefs.MyHostTourLine);
        }

        private void HandleVisitCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before visiting a Dream Farm.", LogLevel.Warn);
                return;
            }

            string query = args.Length > 0 ? string.Join(" ", args) : "0";
            DreamCatalogEntry? entry = _catalog.FindByIdOrIndex(query);
            if (entry == null)
            {
                Monitor.Log($"No Dream Farm matched '{query}'. Loaded count: {_catalog.Entries.Count}.", LogLevel.Warn);
                return;
            }

            _freeDecorService.Deactivate();
            _tourManager.StartTour(entry);
        }

        private void HandleCodeCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before visiting a Dream Farm by code.", LogLevel.Warn);
                return;
            }

            if (args.Length == 0)
            {
                Monitor.Log("Usage: dreams_code <VD-XXXX-XXXX>", LogLevel.Warn);
                return;
            }

            string raw = string.Join("", args);
            DreamCatalogEntry? entry = _catalog.FindByDreamCode(raw);
            if (entry != null && !entry.IsCloudStub)
            {
                _freeDecorService.Deactivate();
                _tourManager.StartTour(entry);
                return;
            }

            if (DreamCardProfile.LooksLikeDreamCode(raw) && _submissionClient.IsCloudOnlineEnabled)
            {
                string norm = DreamCardProfile.NormalizeDreamCode(raw);
                Monitor.Log($"[ValleyDreams] '{norm}' not found locally; downloading from Cloudflare...", LogLevel.Info);
                _submissionClient.FetchDreamByCodeAsync(norm, result =>
                {
                    if (result.Success && result.Entry != null)
                    {
                        Monitor.Log($"[ValleyDreams] {result.Message} Boarding bus...", LogLevel.Info);
                        _freeDecorService.Deactivate();
                        _tourManager.StartTour(result.Entry);
                    }
                    else
                    {
                        Monitor.Log($"[ValleyDreams] {result.Message}", LogLevel.Warn);
                    }
                });
                return;
            }

            string display = DreamCardProfile.LooksLikeDreamCode(raw) ? DreamCardProfile.NormalizeDreamCode(raw) : raw.ToUpperInvariant();
            Monitor.Log($"No Dream Farm matched code '{display}'. Loaded count: {_catalog.Entries.Count}.", LogLevel.Warn);
        }

        private void HandleFetchCommand(string command, string[] args)
        {
            if (args.Length == 0)
            {
                Monitor.Log("Usage: dreams_fetch <VD-XXXX-XXXX>", LogLevel.Warn);
                return;
            }

            string raw = string.Join("", args).Trim();
            Monitor.Log($"[ValleyDreams] Requesting '{raw}' from cloud...", LogLevel.Info);
            _submissionClient.FetchDreamByCodeAsync(raw, result =>
            {
                Monitor.Log($"[ValleyDreams] {result.Message}", result.Success ? LogLevel.Info : LogLevel.Warn);
            });
        }

        private void HandleCloudHealthCommand(string command, string[] args)
        {
            Monitor.Log("[ValleyDreams] Checking cloud endpoint health...", LogLevel.Info);
            _submissionClient.CheckCloudHealthAsync((ok, summary) =>
            {
                Monitor.Log($"[ValleyDreams] {summary}", ok ? LogLevel.Info : LogLevel.Warn);
            });
        }

        private void HandleLeaveCommand(string command, string[] args)
        {
            if (!_tourManager.LeaveTour())
                Monitor.Log(Helper.Translation.Get("tour.not_in_tour"), LogLevel.Info);
        }

        private void HandleReloadCommand(string command, string[] args)
        {
            _catalog.ReloadCatalog();
            Monitor.Log($"[ValleyDreams] Live catalog reloaded: {_catalog.Entries.Count} farm(s), {_catalog.ContentPackCount} content pack(s).", LogLevel.Info);
        }

        private void HandleDecorCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before using Free Decor Mode.", LogLevel.Warn);
                return;
            }

            bool on = _freeDecorService.ToggleMode();
            Monitor.Log($"[ValleyDreams] Free Decor Mode is now {(on ? "ON" : "OFF")}.", LogLevel.Info);
        }

        private void HandleDecorClearCommand(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                Monitor.Log("Load a save first before clearing Free Decor.", LogLevel.Warn);
                return;
            }

            int removed = _freeDecorService.ClearCurrentLocation();
            Monitor.Log($"[ValleyDreams] Cleared {removed} Free Decor placement(s) from current location.", LogLevel.Info);
        }

        private void HandleDeleteCommand(string command, string[] args)
        {
            if (args.Length == 0)
            {
                Monitor.Log("Usage: dreams_delete <VD-XXXX-XXXX>", LogLevel.Warn);
                return;
            }

            string rawCode = string.Join("", args).Trim();
            DreamDeletionResult result = _deletionService.DeleteOwnedDream(rawCode, rawCode);
            Monitor.Log($"[ValleyDreams] {result.Message}", result.Success ? LogLevel.Info : LogLevel.Warn);
        }

        private void HandleStatusCommand(string command, string[] args)
        {
            Monitor.Log($"=== Valley Dreams v{ModManifest.Version} Status ===", LogLevel.Info);
            bool hasBound = _catalog.HasActiveBoundDreamForCurrentSave(out string boundCode);
            Monitor.Log($"My Dream Code      : {_catalog.EnsureMyDreamCode()} (SaveBound={(hasBound ? boundCode : "none")}, theme={_catalog.Prefs.MyCardThemeId}, music={_catalog.Prefs.MyMusicTrackId}, host={_catalog.Prefs.MyHostArchetype})", LogLevel.Info);
            Monitor.Log($"Cloud Endpoint     : {(_submissionClient.IsCloudOnlineEnabled ? _config.SubmissionEndpointUrl : "Offline/Disabled")} (CacheMax={_config.CloudCacheMaxEntries})", LogLevel.Info);
            Monitor.Log($"Loaded Dream Farms : {_catalog.Entries.Count} (Owned/Exports={_catalog.CountMyOwnedFarms()}, RegistryRecords={_catalog.Prefs.OwnedDreams.Count})", LogLevel.Info);
            Monitor.Log($"Content Packs      : {_catalog.ContentPackCount}", LogLevel.Info);
            Monitor.Log($"Valley Buddies Mod : {(_hostCompanion.HasValleyBuddiesInstalled ? "Detected" : "Autonomous Mode")}", LogLevel.Info);
            Monitor.Log($"In Tour            : {_tourManager.IsInAnyTourLocation} (loc={Game1.currentLocation?.Name ?? "none"}, hostFollowing={_hostCompanion.IsFollowing})", LogLevel.Info);
            Monitor.Log($"Return Post Tile   : ({_tourManager.ActiveReturnPostTile.X}, {_tourManager.ActiveReturnPostTile.Y})", LogLevel.Info);
            Monitor.Log($"BusStop Mailbox    : ({_config.BusStopPostTileX}, {_config.BusStopPostTileY})", LogLevel.Info);
            Monitor.Log($"Free Decor Mode    : Active={_freeDecorService.IsActive}, Eraser={_freeDecorService.IsEraserMode}, Economy={_config.FreeDecorEconomyMode}", LogLevel.Info);

            for (int i = 0; i < _catalog.Entries.Count; i++)
            {
                DreamCatalogEntry item = _catalog.Entries[i];
                string fav = _catalog.IsFavorite(item) ? "*" : "-";
                string vis = _catalog.IsVisited(item.Snapshot.Id) ? "visited" : "new";
                string origin = (item.IsOwnedByPlayer || item.IsLocalExport)
                    ? "mine"
                    : (item.IsCloudStub ? "cloud-stub" : (item.IsCloudCached ? "cloud-cache" : "pack"));
                Monitor.Log($"  [{i}] [{fav}|{vis}|{origin}] code='{item.Snapshot.DreamCode}' name='{item.Snapshot.FarmName}' music='{item.Snapshot.MusicTrackId}' host={(item.Snapshot.HostAppearance != null ? "yes" : "fallback")} house={(item.HasHouseInterior ? "yes" : "no")} sheds={item.ShedsCount}", LogLevel.Info);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _catalog?.Dispose();
                _tourManager?.Dispose();
                _busStopPost?.Dispose();
                _freeDecorRenderer?.Dispose();
                DreamPixelIcons.DisposeAll();
                DreamCardRenderer.DisposeAll();
            }

            base.Dispose(disposing);
        }
    }
}
