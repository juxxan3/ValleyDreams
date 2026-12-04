using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.Services;
using ValleyDreams.UI;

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
        private DreamDeletionService _deletionService = null!;
        private BusStopTourPostService _busStopPost = null!;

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
            if (configChanged)
                helper.WriteConfig(_config);

            _catalog = new DreamCatalogService(helper, Monitor);
            _freeDecorCatalog = new FreeDecorCatalog();
            _freeDecorService = new FreeDecorService(helper, Monitor, () => _config, _freeDecorCatalog);
            _hostCompanion = new DreamHostCompanionService(helper, Monitor);
            _exporter = new DreamFarmExporter(helper, Monitor, () => _config, _freeDecorService, _catalog, () => _catalog.ReloadCatalog());
            _tourManager = new DreamTourManager(helper, Monitor, () => _config, _catalog, _hostCompanion, OpenAlbumMenu);
            _freeDecorRenderer = new FreeDecorRenderer(helper, _freeDecorService, _tourManager);
            _submissionClient = new DreamSubmissionClient(helper, Monitor, () => _config, _catalog, _exporter);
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

            helper.Events.GameLoop.GameLaunched += OnGameLaunched;
            helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
            helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
            helper.Events.GameLoop.Saving += OnSaving;
            helper.Events.GameLoop.DayEnding += OnDayEnding;
            helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;

            helper.Events.Player.Warped += OnWarped;
            helper.Events.Input.ButtonPressed += OnButtonPressed;
            helper.Events.Display.RenderedStep += OnRenderedStep;
            helper.Events.Display.RenderedWorld += OnRenderedWorld;
            helper.Events.Display.RenderedHud += OnRenderedHud;

            RegisterConsoleCommands(helper);
        }

        private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
        {
            _hostCompanion.InitializeIntegrationCheck();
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
        }

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            CurrentTick++;
            _tourManager.OnUpdateTicked();
            _exporter.ProcessPendingScreenshots();
            _submissionClient.ProcessPendingToasts();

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
        }

        private void OnWarped(object? sender, WarpedEventArgs e)
        {
            _tourManager.OnWarped(e);
            _freeDecorService.OnWarped(e);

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

            _busStopPost.OnButtonPressed(e);
        }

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
            _freeDecorRenderer.OnRenderedWorld(e.SpriteBatch);
            if (_tourManager.IsInAnyTourLocation)
                _hostCompanion.OnRenderedWorld(e.SpriteBatch, _tourManager.IsPhotoMode);
        }

        private void OnRenderedHud(object? sender, RenderedHudEventArgs e)
        {
            _tourManager.OnRenderedHud(e.SpriteBatch);
            _freeDecorService.OnRenderedHud(e.SpriteBatch);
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
                () => _freeDecorService.ToggleMode());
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
            Game1.addHUDMessage(new HUDMessage(Helper.Translation.Get("submit.warping_to_farm"), HUDMessage.newQuest_type));
            Game1.warpFarmer("Farm", entry.X, entry.Y + 1, 2);
        }

        private void RegisterGmcm()
        {
            IGenericModConfigMenuApi? gmcm = Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu");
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

            gmcm.AddTextOption(
                mod: ModManifest,
                getValue: () => _config.FreeDecorEconomyMode,
                setValue: value => _config.FreeDecorEconomyMode = value,
                name: () => Helper.Translation.Get("gmcm.decor_economy.name"),
                tooltip: () => Helper.Translation.Get("gmcm.decor_economy.tooltip"),
                allowedValues: new[] { "Creative", "GoldCost" });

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
        }

        private void RegisterConsoleCommands(IModHelper helper)
        {
            helper.ConsoleCommands.Add(
                "dreams_menu",
                "Opens the Valley Dreams Album from any map.",
                HandleMenuCommand);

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
            Monitor.Log("=== Valley Dreams v1.1.0 Status ===", LogLevel.Info);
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
                string fav = _catalog.IsFavorite(item.Snapshot.Id) ? "*" : "-";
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
