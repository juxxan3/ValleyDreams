using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.UI;
using ValleyDreams.Watercolor;

namespace ValleyDreams.Services
{
    public sealed class ScreenshotCaptureState
    {
        public volatile bool Completed;
        public volatile bool Succeeded;
    }

    public sealed class DreamExportResult
    {
        public bool Success { get; init; }

        public string DreamCode { get; init; } = string.Empty;

        public string EditToken { get; init; } = string.Empty;

        public string OutputFolder { get; init; } = string.Empty;

        public string RelativeFolder { get; init; } = string.Empty;

        public string ZipFilePath { get; init; } = string.Empty;

        public string PostcardPngPath { get; init; } = string.Empty;

        public bool IncludesScreenshot { get; init; }

        public ScreenshotCaptureState? ScreenshotState { get; init; }

        public string? ErrorMessage { get; init; }
    }

    public sealed class LiveFarmPreviewStats
    {
        public string FarmName { get; init; } = "My Farm";
        public string Season { get; init; } = "spring";
        public string FarmTypeId { get; init; } = "0";
        public int BuildingsCount { get; init; }
        public int CropsCount { get; init; }
        public int TreesCount { get; init; }
        public int FurnitureCount { get; init; }
    }

    public sealed class DreamFarmExporter
    {
        private static readonly JsonSerializerOptions WriteJsonOptions = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private const ulong ScreenshotPollIntervalTicks = 6;
        private const ulong ScreenshotPollTimeoutTicks = 420;

        private sealed class PendingScreenshotJob
        {
            public string? ReturnedPath { get; set; }
            public string ScreenshotName { get; init; } = string.Empty;
            public string UniquePrefix { get; init; } = string.Empty;
            public DateTime CaptureStartUtc { get; init; }
            public string DestPreviewPath { get; init; } = string.Empty;
            public string OutputFolder { get; init; } = string.Empty;
            public string ZipPath { get; init; } = string.Empty;
            public string PostcardPath { get; init; } = string.Empty;
            public DreamFarmSnapshot Snapshot { get; init; } = null!;
            public ScreenshotCaptureState CaptureState { get; init; } = null!;
            public ulong StartTick { get; init; }
            public ulong NextPollTick { get; set; }
            public volatile bool CallbackFired;
        }

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly FreeDecorService _freeDecor;
        private readonly DreamCatalogService _catalog;
        private readonly Action? _onExportCompleted;
        private readonly List<PendingScreenshotJob> _pendingScreenshotJobs = new();

        public string ExportsRootDirectory => Path.Combine(_helper.DirectoryPath, "Exports");

        public DreamFarmExporter(
            IModHelper helper,
            IMonitor monitor,
            Func<DreamConfig> getConfig,
            FreeDecorService freeDecor,
            DreamCatalogService catalog,
            Action? onExportCompleted = null)
        {
            _helper = helper;
            _monitor = monitor;
            _getConfig = getConfig;
            _freeDecor = freeDecor;
            _catalog = catalog;
            _onExportCompleted = onExportCompleted;
        }

        public static string ResolveCurrentFarmName()
        {
            string? playerFarm = Game1.player?.farmName?.Value;
            if (!string.IsNullOrWhiteSpace(playerFarm))
                return playerFarm.Trim();

            string? masterFarm = Game1.MasterPlayer?.farmName?.Value;
            if (!string.IsNullOrWhiteSpace(masterFarm))
                return masterFarm.Trim();

            return "My Farm";
        }

        public LiveFarmPreviewStats GetLiveFarmPreviewStats()
        {
            if (!Context.IsWorldReady || Game1.getFarm() is not Farm farm)
                return new LiveFarmPreviewStats();

            int buildings = 0;
            foreach (Building b in farm.buildings)
            {
                if (b != null && b.daysOfConstructionLeft.Value <= 0)
                    buildings++;
            }

            int crops = 0;
            int trees = 0;
            foreach (KeyValuePair<Vector2, TerrainFeature> pair in farm.terrainFeatures.Pairs)
            {
                if (pair.Value is HoeDirt dirt && dirt.crop != null)
                    crops++;
                else if (pair.Value is Tree || pair.Value is FruitTree)
                    trees++;
            }

            return new LiveFarmPreviewStats
            {
                FarmName = ResolveCurrentFarmName(),
                Season = string.IsNullOrWhiteSpace(Game1.currentSeason) ? "spring" : Game1.currentSeason,
                FarmTypeId = Game1.GetFarmTypeID(),
                BuildingsCount = buildings,
                CropsCount = crops,
                TreesCount = trees,
                FurnitureCount = farm.furniture?.Count ?? 0
            };
        }

        public DreamExportResult ExportCurrentFarm(
            string? customMessage = null,
            string? customAuthor = null,
            string? dreamCode = null,
            string? cardThemeId = null,
            string? cardStampId = null,
            List<string>? cardTags = null,
            string? musicTrackId = null,
            string? hostArchetype = null,
            string? hostTourLine = null,
            bool suppressHudToast = false)
        {
            if (!Context.IsWorldReady || Game1.getFarm() is not Farm farm)
            {
                string notReady = _helper.Translation.Get("export.not_ready");
                _monitor.Log(notReady, LogLevel.Warn);
                if (Context.IsWorldReady && !suppressHudToast)
                    DreamNotice.Show(notReady, HUDMessage.error_type);

                return new DreamExportResult { Success = false, ErrorMessage = notReady };
            }

            try
            {
                string farmName = ResolveCurrentFarmName();

                string authorName = !string.IsNullOrWhiteSpace(customAuthor)
                    ? customAuthor.Trim()
                    : (string.IsNullOrWhiteSpace(Game1.player?.Name) ? "Farmer" : Game1.player.Name.Trim());

                string welcomeMessage = string.IsNullOrWhiteSpace(customMessage)
                    ? _helper.Translation.Get("hostsign.default_message").ToString()
                    : customMessage.Trim();

                if (welcomeMessage.Length > DreamCardProfile.MaxWelcomeLength)
                    welcomeMessage = welcomeMessage.Substring(0, DreamCardProfile.MaxWelcomeLength);

                string safeSlug = BuildSafeSlug(farmName);
                string resolvedCode;
                if (_catalog.HasActiveBoundDreamForCurrentSave(out string boundSaveCode))
                {
                    // Strict 1-farm-per-save: always update the bound code for this save file
                    resolvedCode = boundSaveCode;
                }
                else
                {
                    string candidate = DreamCardProfile.LooksLikeDreamCode(dreamCode)
                        ? DreamCardProfile.NormalizeDreamCode(dreamCode)
                        : _catalog.EnsureMyDreamCode();
                    resolvedCode = _catalog.BindDreamCodeToCurrentSave(candidate);
                }

                string exportsRoot = ExportsRootDirectory;
                Directory.CreateDirectory(exportsRoot);

                // Anti-saturation: replace previous local export folder & .zip for this exact DreamCode
                CleanupPreviousExportsForDreamCode(exportsRoot, resolvedCode);

                string codeSuffix = resolvedCode.Replace("-", "_", StringComparison.Ordinal).ToLowerInvariant();
                string folderName = $"{safeSlug}_{codeSuffix}";
                string outputFolder = Path.Combine(exportsRoot, folderName);
                string zipFileName = $"{folderName}.zip";
                string zipPath = Path.Combine(exportsRoot, zipFileName);
                string postcardPath = Path.Combine(outputFolder, $"Postcard_{resolvedCode}.png");
                Directory.CreateDirectory(outputFolder);

                string farmTypeId = Game1.GetFarmTypeID();
                string mapPath = !string.IsNullOrWhiteSpace(farm.mapPath?.Value)
                    ? farm.mapPath.Value
                    : ResolveFallbackMapPath(farmTypeId);

                Point houseEntry = farm.GetMainFarmHouseEntry();
                var snapshot = new DreamFarmSnapshot
                {
                    SchemaVersion = "1.0",
                    Id = folderName,
                    DreamCode = resolvedCode,
                    CardThemeId = DreamCardProfile.NormalizeThemeId(cardThemeId),
                    CardStampId = DreamCardProfile.NormalizeStampId(cardStampId),
                    CardTags = DreamCardProfile.NormalizeTags(cardTags),
                    FarmName = farmName,
                    AuthorName = authorName,
                    WelcomeMessage = welcomeMessage,
                    Season = string.IsNullOrWhiteSpace(Game1.currentSeason) ? "spring" : Game1.currentSeason,
                    FarmTypeId = farmTypeId,
                    MapPath = mapPath,
                    ExportedAtUtc = DateTime.UtcNow.ToString("O"),
                    HostSign = new DreamHostSign
                    {
                        TileX = houseEntry.X + 3,
                        TileY = houseEntry.Y + 2,
                        AuthorDisplay = authorName,
                        Message = welcomeMessage
                    },
                    FreeDecor = _freeDecor.GetPlacementsForLocationKey("Farm"),
                    MusicTrackId = DreamMusicCatalog.NormalizeTrackId(musicTrackId),
                    HostAppearance = CapturePlayerHostAppearance(authorName, welcomeMessage, hostArchetype, hostTourLine),
                    AllowFarmCopy = ResolveAllowFarmCopyPreference()
                };

                ReadBuildings(farm, snapshot.Buildings);
                ReadObjects(farm, snapshot.Objects);
                ReadTerrainFeatures(farm, snapshot);
                ReadFurniture(farm, snapshot.Furniture);
                DreamFarmLife.Read(farm, snapshot);

                // Export FarmHouse & Shed/Big Shed interiors
                snapshot.HouseInterior = ReadFarmHouseInterior();
                ReadShedInteriors(farm, snapshot.ShedInteriors);

                // Capture compact terrain diff patches vs vanilla base farm (0 extra bytes if untouched)
                List<int[]> terrainPatches = DreamTerrainBridgeService.CaptureFarmTerrainPatches(farm, _monitor);
                snapshot.TerrainPatches = terrainPatches.Count > 0 ? terrainPatches : null;

                // Automatic detection of external mods used in farm + interiors
                snapshot.DetectedMods = DetectExternalMods(snapshot);

                string dreamJsonPath = Path.Combine(outputFolder, "dream.json");
                string serialized = JsonSerializer.Serialize(snapshot, WriteJsonOptions);
                File.WriteAllText(dreamJsonPath, serialized, new UTF8Encoding(false));

                string relativeFolder = Path.Combine("Exports", folderName);
                bool isOnFarm = Game1.currentLocation is Farm;
                bool screenshotRequested = false;
                ScreenshotCaptureState? screenshotState = null;

                if (isOnFarm && Game1.game1 != null)
                {
                    screenshotState = new ScreenshotCaptureState();
                    screenshotRequested = TryCaptureFarmPreview(codeSuffix, outputFolder, zipPath, snapshot, postcardPath, screenshotState);
                    if (!screenshotRequested)
                        screenshotState.Completed = true;
                }

                string previewPath = Path.Combine(outputFolder, "preview.png");
                DreamCardRenderer.ExportPostcardPng(File.Exists(previewPath) ? previewPath : null, snapshot, postcardPath, _monitor);

                TryCreateZipPackage(outputFolder, zipPath);
                OwnedDreamRecord ownedRecord = _catalog.RegisterOrUpdateOwnedDream(
                    resolvedCode,
                    farmName,
                    authorName,
                    folderName,
                    zipFileName);
                _onExportCompleted?.Invoke();

                if (!suppressHudToast)
                {
                    string hotkeyText = _getConfig().ExportHotkey.ToString();
                    string hudText = screenshotRequested
                        ? _helper.Translation.Get("export.success_with_photo", new { folder = relativeFolder }).ToString()
                        : _helper.Translation.Get("export.success_no_photo", new { folder = relativeFolder, hotkey = hotkeyText }).ToString();

                    DreamNotice.Show(hudText, HUDMessage.achievement_type);
                }

                _monitor.Log($"[ValleyDreams] Exported '{farmName}' ({resolvedCode}) with house={(snapshot.HouseInterior != null ? "yes" : "no")}, sheds={snapshot.ShedInteriors.Count}, freeDecor={snapshot.FreeDecor.Count}, terrainPatches={snapshot.TerrainPatches?.Count ?? 0}, detectedMods={snapshot.DetectedMods.Count}.", LogLevel.Info);

                return new DreamExportResult
                {
                    Success = true,
                    DreamCode = resolvedCode,
                    EditToken = ownedRecord.EditToken,
                    OutputFolder = outputFolder,
                    RelativeFolder = relativeFolder,
                    ZipFilePath = zipPath,
                    PostcardPngPath = postcardPath,
                    IncludesScreenshot = screenshotRequested,
                    ScreenshotState = screenshotState
                };
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Farm export failed: {ex}", LogLevel.Error);
                string failed = _helper.Translation.Get("export.failed");
                if (!suppressHudToast)
                    DreamNotice.Show(failed, HUDMessage.error_type);
                return new DreamExportResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        /// <summary>Creator permission for Safe Farm Copy: player prefs first, then DreamConfig.DefaultAllowFarmCopy (default true).</summary>
        public bool ResolveAllowFarmCopyPreference()
        {
            return _catalog.Prefs.MyAllowFarmCopy ?? _getConfig().DefaultAllowFarmCopy;
        }

        /// <summary>
        /// Captures a complete in-memory snapshot of the live farm (exterior, FarmHouse, Sheds, FreeDecor,
        /// TerrainPatches) for the pre-copy rollback backup. Writes no files, binds no Dream Code, takes no screenshot.
        /// </summary>
        public DreamFarmSnapshot? CaptureSnapshotForBackup()
        {
            if (!Context.IsWorldReady || Game1.getFarm() is not Farm farm)
                return null;

            try
            {
                string farmTypeId = Game1.GetFarmTypeID();
                var snapshot = new DreamFarmSnapshot
                {
                    SchemaVersion = "1.0",
                    Id = "rollback_backup",
                    DreamCode = string.Empty,
                    FarmName = ResolveCurrentFarmName(),
                    AuthorName = string.IsNullOrWhiteSpace(Game1.player?.Name) ? "Farmer" : Game1.player.Name.Trim(),
                    Season = string.IsNullOrWhiteSpace(Game1.currentSeason) ? "spring" : Game1.currentSeason,
                    FarmTypeId = farmTypeId,
                    MapPath = !string.IsNullOrWhiteSpace(farm.mapPath?.Value) ? farm.mapPath.Value : ResolveFallbackMapPath(farmTypeId),
                    ExportedAtUtc = DateTime.UtcNow.ToString("O"),
                    FreeDecor = _freeDecor.GetPlacementsForLocationKey("Farm"),
                    AllowFarmCopy = false
                };

                ReadBuildings(farm, snapshot.Buildings);
                ReadObjects(farm, snapshot.Objects);
                ReadTerrainFeatures(farm, snapshot);
                ReadFurniture(farm, snapshot.Furniture);
                DreamFarmLife.Read(farm, snapshot);
                snapshot.HouseInterior = ReadFarmHouseInterior();
                ReadShedInteriors(farm, snapshot.ShedInteriors);

                List<int[]> terrainPatches = DreamTerrainBridgeService.CaptureFarmTerrainPatches(farm, _monitor);
                snapshot.TerrainPatches = terrainPatches.Count > 0 ? terrainPatches : null;
                snapshot.DetectedMods = DetectExternalMods(snapshot);
                return snapshot;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Backup snapshot capture failed: {ex}", LogLevel.Error);
                return null;
            }
        }

        private void CleanupPreviousExportsForDreamCode(string exportsRoot, string dreamCode)
        {
            if (string.IsNullOrWhiteSpace(dreamCode) || !Directory.Exists(exportsRoot))
                return;

            // Remove tracked previous folder & zip for this code if present
            OwnedDreamRecord? prev = _catalog.FindOwnedRecord(dreamCode);
            if (prev != null)
            {
                if (!string.IsNullOrWhiteSpace(prev.ExportFolderName))
                    TryDeleteDirectoryInsideExports(exportsRoot, Path.Combine(exportsRoot, prev.ExportFolderName));
                if (!string.IsNullOrWhiteSpace(prev.ZipFileName))
                    TryDeleteFileInsideExports(exportsRoot, Path.Combine(exportsRoot, prev.ZipFileName));
            }

            // Also scan Exports/* for any legacy timestamped exports sharing this same DreamCode
            try
            {
                foreach (string dir in Directory.GetDirectories(exportsRoot))
                {
                    string jsonPath = Path.Combine(dir, "dream.json");
                    if (!File.Exists(jsonPath))
                        continue;

                    try
                    {
                        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                        if (doc.RootElement.TryGetProperty("DreamCode", out JsonElement codeEl) &&
                            codeEl.ValueKind == JsonValueKind.String &&
                            string.Equals(DreamCardProfile.NormalizeDreamCode(codeEl.GetString()), dreamCode, StringComparison.OrdinalIgnoreCase))
                        {
                            string dirName = Path.GetFileName(dir);
                            TryDeleteDirectoryInsideExports(exportsRoot, dir);
                            TryDeleteFileInsideExports(exportsRoot, Path.Combine(exportsRoot, dirName + ".zip"));
                        }
                    }
                    catch
                    {
                        // Ignore malformed folder
                    }
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Minor error cleaning previous exports for {dreamCode}: {ex.Message}", LogLevel.Trace);
            }
        }

        private void TryDeleteDirectoryInsideExports(string exportsRoot, string candidateDir)
        {
            try
            {
                if (!DreamDeletionService.IsStrictlyInsideExports(exportsRoot, candidateDir))
                    return;

                if (Directory.Exists(candidateDir))
                    Directory.Delete(candidateDir, recursive: true);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not replace old export folder '{candidateDir}': {ex.Message}", LogLevel.Trace);
            }
        }

        private void TryDeleteFileInsideExports(string exportsRoot, string candidateFile)
        {
            try
            {
                if (!DreamDeletionService.IsStrictlyInsideExports(exportsRoot, candidateFile))
                    return;

                if (File.Exists(candidateFile))
                    File.Delete(candidateFile);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not replace old export zip '{candidateFile}': {ex.Message}", LogLevel.Trace);
            }
        }

        private static DreamHostAppearance CapturePlayerHostAppearance(
            string authorName,
            string welcomeMessage,
            string? hostArchetype,
            string? hostTourLine)
        {
            Farmer p = Game1.player;
            var niceLines = new List<string>();
            if (!string.IsNullOrWhiteSpace(hostTourLine))
                niceLines.Add(hostTourLine.Trim());

            return new DreamHostAppearance
            {
                DisplayName = authorName,
                IsMale = p.IsMale,
                SkinIndex = p.skin.Value,
                HairIndex = p.hair.Value,
                AccessoryIndex = p.accessory.Value,
                HairColorHex = DreamHostAppearance.ColorToHex(p.hairstyleColor.Value),
                EyeColorHex = DreamHostAppearance.ColorToHex(p.newEyeColor.Value),
                PantsColorHex = DreamHostAppearance.ColorToHex(p.GetPantsColor()),
                ShirtColorHex = DreamHostAppearance.ColorToHex(p.GetShirtColor()),
                ShirtItemId = p.shirtItem?.Value?.QualifiedItemId,
                PantsItemId = p.pantsItem?.Value?.QualifiedItemId,
                HatItemId = p.hat?.Value?.QualifiedItemId,
                BootsItemId = p.boots?.Value?.QualifiedItemId,
                PersonalityArchetype = DreamHostAppearance.NormalizeArchetype(hostArchetype),
                FollowGreetingLine = welcomeMessage,
                TourNiceLines = niceLines,
                StartFollowingByDefault = true
            };
        }

        private DreamInteriorSnapshot? ReadFarmHouseInterior()
        {
            try
            {
                FarmHouse? home = Utility.getHomeOfFarmer(Game1.player);
                if (home == null)
                    return null;

                int upgrade = Math.Clamp(home.upgradeLevel, 0, 3);
                string mapPath = upgrade switch
                {
                    0 => "Maps\\FarmHouse",
                    1 => "Maps\\FarmHouse1",
                    _ => "Maps\\FarmHouse2"
                };

                Point frontDoor = home.getFrontDoorSpot();
                var snap = new DreamInteriorSnapshot
                {
                    InteriorKey = "FarmHouse",
                    MapPath = !string.IsNullOrWhiteSpace(home.mapPath?.Value) ? home.mapPath.Value : mapPath,
                    UpgradeLevel = upgrade,
                    SourceBuildingTileX = frontDoor.X,
                    SourceBuildingTileY = frontDoor.Y,
                    FreeDecor = _freeDecor.GetPlacementsForLocationKey("FarmHouse")
                };

                CaptureFarmHouseStructuralState(home, snap);
                CopyDecoratableContents(home, snap);
                return snap;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not export FarmHouse interior: {ex.Message}", LogLevel.Warn);
                return null;
            }
        }

        private static void CaptureFarmHouseStructuralState(FarmHouse home, DreamInteriorSnapshot snap)
        {
            snap.CribStyle = home.cribStyle.Value;

            Farmer? owner = home.owner ?? Game1.player;
            string? spouse = owner?.spouse;
            if (!string.IsNullOrWhiteSpace(spouse))
            {
                snap.SpouseName = spouse.Trim();
                try
                {
                    Point corner = home.GetSpouseRoomCorner();
                    snap.SpouseRoomCornerX = corner.X;
                    snap.SpouseRoomCornerY = corner.Y;
                }
                catch
                {
                    // Fallback coordinates resolved during tour build
                }
            }

            if (owner?.mailReceived != null)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string mailKey in owner.mailReceived)
                {
                    if (!string.IsNullOrWhiteSpace(mailKey) &&
                        mailKey.StartsWith("renovation_", StringComparison.OrdinalIgnoreCase) &&
                        seen.Add(mailKey))
                    {
                        snap.AppliedRenovations.Add(mailKey);
                    }
                }
            }
        }

        private void ReadShedInteriors(Farm farm, List<DreamInteriorSnapshot> target)
        {
            int idx = 0;
            foreach (Building b in farm.buildings)
            {
                if (b == null || b.daysOfConstructionLeft.Value > 0)
                    continue;

                bool isShed = FreeDecorService.IsShedBuilding(b);
                bool isCabin = !isShed && b.indoors?.Value is Cabin;
                if ((!isShed && !isCabin) || b.indoors?.Value is not DecoratableLocation interiorLoc)
                    continue;

                try
                {
                    string bType = b.buildingType?.Value ?? "Shed";
                    bool isBig = bType.Contains("Big", StringComparison.OrdinalIgnoreCase);
                    int upgradeLevel = isCabin && interiorLoc is FarmHouse cabinHome
                        ? Math.Clamp(cabinHome.upgradeLevel, 0, 3)
                        : (isBig ? 1 : 0);

                    string fallbackMap = isCabin
                        ? (upgradeLevel switch { 0 => "Maps\\FarmHouse", 1 => "Maps\\FarmHouse1", _ => "Maps\\FarmHouse2" })
                        : (isBig ? "Maps\\Shed2" : "Maps\\Shed");

                    string decorKey = isCabin
                        ? $"Cabin_{b.tileX.Value}_{b.tileY.Value}"
                        : $"Shed_{b.tileX.Value}_{b.tileY.Value}";

                    var snap = new DreamInteriorSnapshot
                    {
                        InteriorKey = isCabin ? $"Cabin_{idx}" : $"Shed_{idx}",
                        MapPath = !string.IsNullOrWhiteSpace(interiorLoc.mapPath?.Value) ? interiorLoc.mapPath.Value : fallbackMap,
                        UpgradeLevel = upgradeLevel,
                        SourceBuildingTileX = b.tileX.Value,
                        SourceBuildingTileY = b.tileY.Value,
                        FreeDecor = _freeDecor.GetPlacementsForLocationKey(decorKey)
                    };

                    if (interiorLoc is FarmHouse cabinHouse)
                        CaptureFarmHouseStructuralState(cabinHouse, snap);

                    CopyDecoratableContents(interiorLoc, snap);
                    target.Add(snap);
                    idx++;
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Could not export interior '{b.buildingType?.Value}' at ({b.tileX.Value},{b.tileY.Value}): {ex.Message}", LogLevel.Warn);
                }
            }
        }

        private void CopyDecoratableContents(DecoratableLocation loc, DreamInteriorSnapshot snap)
        {
            foreach (KeyValuePair<string, string> wp in loc.appliedWallpaper.Pairs)
            {
                if (!string.IsNullOrWhiteSpace(wp.Key) && !string.IsNullOrWhiteSpace(wp.Value))
                    snap.Wallpapers[wp.Key] = wp.Value;
            }

            foreach (KeyValuePair<string, string> fl in loc.appliedFloor.Pairs)
            {
                if (!string.IsNullOrWhiteSpace(fl.Key) && !string.IsNullOrWhiteSpace(fl.Value))
                    snap.Floors[fl.Key] = fl.Value;
            }

            try
            {
#pragma warning disable CS0618
                List<Rectangle>? walls = loc.getWalls();
#pragma warning restore CS0618
                if (walls != null)
                {
                    for (int i = 0; i < walls.Count; i++)
                    {
                        Rectangle r = walls[i];
                        snap.WallAreas[$"Wall_{i}"] = new DreamRectDto
                        {
                            X = r.X,
                            Y = r.Y,
                            Width = r.Width,
                            Height = r.Height
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Wall areas unavailable for '{loc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
            }

            try
            {
                List<Rectangle>? floors = loc.getFloors();
                if (floors != null)
                {
                    for (int i = 0; i < floors.Count; i++)
                    {
                        Rectangle r = floors[i];
                        snap.FloorAreas[$"Floor_{i}"] = new DreamRectDto
                        {
                            X = r.X,
                            Y = r.Y,
                            Width = r.Width,
                            Height = r.Height
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Floor areas unavailable for '{loc.NameOrUniqueName}': {ex.Message}", LogLevel.Trace);
            }

            foreach (KeyValuePair<Vector2, TerrainFeature> pair in loc.terrainFeatures.Pairs)
            {
                if (pair.Value is Flooring flooring)
                {
                    snap.Flooring.Add(new DreamFlooring
                    {
                        TileX = (int)pair.Key.X,
                        TileY = (int)pair.Key.Y,
                        WhichFloor = flooring.whichFloor.Value ?? "0"
                    });
                }
            }

            ReadFurniture(loc, snap.Furniture);
            ReadObjects(loc, snap.Objects);
        }

        private List<string> DetectExternalMods(DreamFarmSnapshot snap)
        {
            var modLookup = new List<(string UniqueId, string FriendlyName)>();
            foreach (IModInfo mod in _helper.ModRegistry.GetAll())
            {
                string uid = mod.Manifest.UniqueID;
                if (string.IsNullOrWhiteSpace(uid) ||
                    string.Equals(uid, "Juxxan3.ValleyDreams", StringComparison.OrdinalIgnoreCase))
                    continue;

                string name = string.IsNullOrWhiteSpace(mod.Manifest.Name) ? uid : mod.Manifest.Name.Trim();
                modLookup.Add((uid, name));
            }

            var detected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void InspectRawId(string? rawOrQualified)
            {
                if (detected.Count >= 20 || string.IsNullOrWhiteSpace(rawOrQualified))
                    return;

                string stripped = StripItemQualifier(rawOrQualified);
                if (string.IsNullOrWhiteSpace(stripped))
                    return;

                // Match against installed SMAPI mod UniqueIDs first
                foreach (var (uid, friendlyName) in modLookup)
                {
                    if (stripped.StartsWith(uid + "_", StringComparison.OrdinalIgnoreCase) ||
                        stripped.StartsWith(uid + ".", StringComparison.OrdinalIgnoreCase) ||
                        stripped.StartsWith(uid + "/", StringComparison.OrdinalIgnoreCase))
                    {
                        detected.Add(friendlyName);
                        return;
                    }
                }

                // Generic Content Patcher UniqueID prefix pattern: Author.ModName_ItemId
                int underscoreIdx = stripped.IndexOf('_');
                if (underscoreIdx > 3)
                {
                    string prefix = stripped.Substring(0, underscoreIdx);
                    if (prefix.Contains('.') && !prefix.StartsWith("StardewValley", StringComparison.OrdinalIgnoreCase))
                        detected.Add(prefix);
                }
            }

            foreach (DreamBuilding b in snap.Buildings)
                InspectRawId(b.BuildingType);

            foreach (DreamObject o in snap.Objects)
                InspectRawId(o.QualifiedItemId);

            foreach (DreamFurniture f in snap.Furniture)
            {
                InspectRawId(f.QualifiedItemId);
                InspectRawId(f.HeldObjectQualifiedId);
            }

            foreach (FreeDecorPlacement fd in snap.FreeDecor)
                InspectRawId(fd.QualifiedItemId);

            void InspectInterior(DreamInteriorSnapshot? interior)
            {
                if (interior == null)
                    return;

                foreach (DreamFurniture f in interior.Furniture)
                {
                    InspectRawId(f.QualifiedItemId);
                    InspectRawId(f.HeldObjectQualifiedId);
                }

                foreach (DreamObject o in interior.Objects)
                    InspectRawId(o.QualifiedItemId);

                foreach (FreeDecorPlacement fd in interior.FreeDecor)
                    InspectRawId(fd.QualifiedItemId);
            }

            InspectInterior(snap.HouseInterior);
            foreach (DreamInteriorSnapshot shed in snap.ShedInteriors)
                InspectInterior(shed);

            var list = new List<string>(detected);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        private static string StripItemQualifier(string id)
        {
            string trimmed = id.Trim();
            if (trimmed.StartsWith("(") && trimmed.IndexOf(')') is int closeIdx && closeIdx > 0 && closeIdx + 1 < trimmed.Length)
                return trimmed.Substring(closeIdx + 1);
            return trimmed;
        }

        public void ProcessPendingScreenshots()
        {
            if (_pendingScreenshotJobs.Count == 0)
                return;

            ulong nowTick = ModEntry.CurrentTick;
            for (int i = _pendingScreenshotJobs.Count - 1; i >= 0; i--)
            {
                PendingScreenshotJob job = _pendingScreenshotJobs[i];
                if (job.CaptureState.Completed)
                {
                    _pendingScreenshotJobs.RemoveAt(i);
                    continue;
                }

                if (nowTick < job.NextPollTick && !job.CallbackFired)
                    continue;

                job.CallbackFired = false;
                job.NextPollTick = nowTick + ScreenshotPollIntervalTicks;

                if (CopyScreenshotIfFound(job.ReturnedPath, job.ScreenshotName, job.UniquePrefix, job.CaptureStartUtc, job.DestPreviewPath))
                {
                    job.CaptureState.Succeeded = true;
                    job.CaptureState.Completed = true;
                    _pendingScreenshotJobs.RemoveAt(i);

                    DreamCardRenderer.ExportPostcardPng(job.DestPreviewPath, job.Snapshot, job.PostcardPath, _monitor);
                    TryCreateZipPackage(job.OutputFolder, job.ZipPath);
                    _onExportCompleted?.Invoke();
                    continue;
                }

                if (nowTick - job.StartTick >= ScreenshotPollTimeoutTicks)
                {
                    job.CaptureState.Succeeded = false;
                    job.CaptureState.Completed = true;
                    _pendingScreenshotJobs.RemoveAt(i);
                    _monitor.Log($"[ValleyDreams] Screenshot file '{job.ScreenshotName}.png' did not finish unlocking within {ScreenshotPollTimeoutTicks} ticks.", LogLevel.Warn);
                }
            }
        }

        private bool TryCaptureFarmPreview(
            string codeSuffix,
            string outputFolder,
            string zipPath,
            DreamFarmSnapshot snapshot,
            string postcardPath,
            ScreenshotCaptureState captureState)
        {
            string cleanSuffix = codeSuffix.StartsWith("vd_", StringComparison.OrdinalIgnoreCase)
                ? codeSuffix.Substring(3)
                : codeSuffix;
            string uniquePrefix = $"vd_{cleanSuffix}_";
            string screenshotName = $"{uniquePrefix}{DateTime.UtcNow:HHmmssfff}";
            string destPreviewPath = Path.Combine(outputFolder, "preview.png");
            if (TryPhotographFarm(destPreviewPath))
            {
                captureState.Succeeded = true;
                captureState.Completed = true;
                return true;
            }

            DateTime captureStartUtc = DateTime.UtcNow.AddSeconds(-2);

            var job = new PendingScreenshotJob
            {
                ScreenshotName = screenshotName,
                UniquePrefix = uniquePrefix,
                CaptureStartUtc = captureStartUtc,
                DestPreviewPath = destPreviewPath,
                OutputFolder = outputFolder,
                ZipPath = zipPath,
                PostcardPath = postcardPath,
                Snapshot = snapshot,
                CaptureState = captureState,
                StartTick = ModEntry.CurrentTick,
                NextPollTick = ModEntry.CurrentTick + ScreenshotPollIntervalTicks
            };

            try
            {
                job.ReturnedPath = Game1.game1.takeMapScreenshot(0.25f, screenshotName, () =>
                {
                    job.CallbackFired = true;
                });

                // SDV 1.6.15 saves the map screenshot asynchronously and keeps the file handle locked briefly.
                // Poll non-blockingly in ProcessPendingScreenshots() until the PNG is unlocked and IEND-complete.
                _pendingScreenshotJobs.Add(job);
                return true;
            }
            catch (Exception ex)
            {
                captureState.Succeeded = false;
                captureState.Completed = true;
                _monitor.Log($"[ValleyDreams] Automatic map screenshot failed: {ex.Message}", LogLevel.Warn);
                return false;
            }
        }

        /// <summary>
        /// v2.0.0: the mod takes the picture itself, at once and always in daylight. The one the game takes may stay locked for
        /// minutes, and the farm was left without its photo; it is still there in case this one fails.
        /// </summary>
        private bool TryPhotographFarm(string destPreviewPath)
        {
            try
            {
                if (Game1.currentLocation is not Farm farm)
                    return false;

                using DreamCamera camera = DreamCamera.Shoot(farm, DreamCamera.WholeMap(farm), 0.25f, _monitor);
                if (camera.HasFailed)
                    return false;

                PngWriter.Save(destPreviewPath, camera.Pixels, camera.Width, camera.Height);
                return true;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] The farm could not be photographed this way, the game will do it: {ex.Message}", LogLevel.Trace);
                return false;
            }
        }

        private bool CopyScreenshotIfFound(
            string? returnedPath,
            string screenshotName,
            string uniquePrefix,
            DateTime captureStartUtc,
            string destPreviewPath)
        {
            try
            {
                if (File.Exists(destPreviewPath))
                {
                    byte[] existing = File.ReadAllBytes(destPreviewPath);
                    if (DreamCatalogService.IsCompletePng(existing))
                        return true;
                }

                string appDataScreenshots = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "StardewValley",
                    "Screenshots");

                var candidates = new List<string>();
                if (!string.IsNullOrWhiteSpace(returnedPath))
                {
                    candidates.Add(returnedPath);
                    if (!Path.IsPathRooted(returnedPath))
                        candidates.Add(Path.Combine(appDataScreenshots, returnedPath));
                }

                candidates.Add(Path.Combine(appDataScreenshots, $"{screenshotName}.png"));

                if (Directory.Exists(appDataScreenshots))
                {
                    try
                    {
                        string[] recentMatches = Directory.GetFiles(appDataScreenshots, $"{uniquePrefix}*.png");
                        Array.Sort(recentMatches, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
                        foreach (string match in recentMatches)
                        {
                            if (File.GetLastWriteTimeUtc(match) >= captureStartUtc)
                                candidates.Add(match);
                        }
                    }
                    catch
                    {
                        // Ignore directory scan errors
                    }
                }

                foreach (string candidate in candidates)
                {
                    if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate))
                        continue;

                    byte[]? bytes = TryReadUnlockedFileBytes(candidate);
                    if (bytes == null || !DreamCatalogService.IsCompletePng(bytes))
                        continue;

                    // Atomic write via temp file so preview.png is never observed partially written or locked
                    string tempPath = destPreviewPath + ".tmp";
                    File.WriteAllBytes(tempPath, bytes);
                    File.Move(tempPath, destPreviewPath, overwrite: true);
                    _monitor.Log($"[ValleyDreams] Saved preview screenshot ({bytes.Length} B) to: {destPreviewPath}", LogLevel.Info);

                    // Clean up temporary vd_*.png screenshot from %AppData%\StardewValley\Screenshots
                    TryDeleteTempAppDataScreenshot(appDataScreenshots, candidate);
                    return true;
                }
            }
            catch (IOException ex)
            {
                // Expected transiently while Stardew Valley finishes flushing and closing the PNG stream
                _monitor.Log($"[ValleyDreams] Screenshot still flushing, will retry: {ex.Message}", LogLevel.Trace);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not copy preview.png: {ex.Message}", LogLevel.Warn);
            }

            return false;
        }

        private void TryDeleteTempAppDataScreenshot(string screenshotsRoot, string candidatePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(screenshotsRoot) || string.IsNullOrWhiteSpace(candidatePath))
                    return;

                string fileName = Path.GetFileName(candidatePath);
                if (!fileName.StartsWith("vd_", StringComparison.OrdinalIgnoreCase) ||
                    !fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string rootFull = Path.GetFullPath(screenshotsRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                string targetFull = Path.GetFullPath(candidatePath);

                if (targetFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) && File.Exists(targetFull))
                {
                    File.Delete(targetFull);
                    _monitor.Log($"[ValleyDreams] Cleaned temporary screenshot: {fileName}", LogLevel.Trace);
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not clean temporary screenshot '{candidatePath}': {ex.Message}", LogLevel.Trace);
            }
        }

        private static byte[]? TryReadUnlockedFileBytes(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (fs.Length < 33)
                    return null;

                var buffer = new byte[fs.Length];
                int offset = 0;
                while (offset < buffer.Length)
                {
                    int read = fs.Read(buffer, offset, buffer.Length - offset);
                    if (read <= 0)
                        break;
                    offset += read;
                }

                return offset == buffer.Length ? buffer : null;
            }
            catch (IOException)
            {
                // Still open for writing by Stardew Valley's async screenshot encoder; caller will retry cleanly
                return null;
            }
        }

        private void TryCreateZipPackage(string sourceFolder, string zipPath)
        {
            try
            {
                if (File.Exists(zipPath))
                    File.Delete(zipPath);

                ZipFile.CreateFromDirectory(sourceFolder, zipPath, CompressionLevel.Optimal, includeBaseDirectory: true);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not package ZIP '{zipPath}': {ex.Message}", LogLevel.Warn);
            }
        }

        private static void ReadBuildings(Farm farm, List<DreamBuilding> target)
        {
            foreach (Building building in farm.buildings)
            {
                if (building == null || building.daysOfConstructionLeft.Value > 0)
                    continue;

                string buildingType = building.buildingType.Value;
                if (string.IsNullOrWhiteSpace(buildingType))
                    continue;

                BuildingPaintColor? paint = building.netBuildingPaintColor?.Value;
                var dto = new DreamBuilding
                {
                    BuildingType = buildingType,
                    TileX = building.tileX.Value,
                    TileY = building.tileY.Value,
                    SkinId = string.IsNullOrWhiteSpace(building.skinId?.Value) ? null : building.skinId.Value,
                    PaintBuildingColor = paint != null && !paint.Color1Default.Value
                        ? new DreamPaintChannel
                        {
                            Hue = paint.Color1Hue.Value,
                            Saturation = paint.Color1Saturation.Value,
                            Lightness = paint.Color1Lightness.Value
                        }
                        : null,
                    PaintRoofColor = paint != null && !paint.Color2Default.Value
                        ? new DreamPaintChannel
                        {
                            Hue = paint.Color2Hue.Value,
                            Saturation = paint.Color2Saturation.Value,
                            Lightness = paint.Color2Lightness.Value
                        }
                        : null,
                    PaintTrimColor = paint != null && !paint.Color3Default.Value
                        ? new DreamPaintChannel
                        {
                            Hue = paint.Color3Hue.Value,
                            Saturation = paint.Color3Saturation.Value,
                            Lightness = paint.Color3Lightness.Value
                        }
                        : null
                };

                DreamFarmLife.Describe(building, dto);
                target.Add(dto);
            }
        }

        private static void ReadObjects(GameLocation loc, List<DreamObject> target)
        {
            foreach (KeyValuePair<Vector2, StardewValley.Object> pair in loc.objects.Pairs)
            {
                StardewValley.Object? obj = pair.Value;
                if (obj == null || string.IsNullOrWhiteSpace(obj.QualifiedItemId))
                    continue;

                var dto = new DreamObject
                {
                    QualifiedItemId = obj.QualifiedItemId,
                    TileX = (int)pair.Key.X,
                    TileY = (int)pair.Key.Y,
                    Flipped = obj.Flipped,
                    IsBigCraftable = obj.bigCraftable.Value
                };

                if (obj is Chest chest)
                {
                    Color c = chest.playerChoiceColor.Value;
                    if (c.A > 0 && !(c.R == 0 && c.G == 0 && c.B == 0))
                        dto.ChestColorHex = DreamHostAppearance.ColorToHex(c);
                }
                else if (obj is Sign sign && sign.displayItem?.Value != null && !string.IsNullOrWhiteSpace(sign.displayItem.Value.QualifiedItemId))
                {
                    dto.SignDisplayItemId = sign.displayItem.Value.QualifiedItemId;
                }
                else if (obj is IndoorPot pot && pot.hoeDirt?.Value != null)
                {
                    HoeDirt dirt = pot.hoeDirt.Value;
                    dto.PotWatered = dirt.state.Value == HoeDirt.watered;
                    if (dirt.crop != null && !string.IsNullOrWhiteSpace(dirt.crop.netSeedIndex.Value))
                    {
                        dto.PotCropSeedId = dirt.crop.netSeedIndex.Value;
                        dto.PotCropPhase = dirt.crop.currentPhase.Value;
                        dto.PotCropFullyGrown = dirt.crop.fullyGrown.Value;
                    }
                }
                else if (obj is Mannequin mannequin)
                {
                    dto.Facing = mannequin.facing.Value;
                    dto.Outfit = PlacedObjects.DescribeOutfit(mannequin);
                }
                else if (PlacedObjects.IsBrazier(obj))
                {
                    dto.IsLit = obj.IsOn;
                }
                else if (obj.heldObject?.Value != null && !string.IsNullOrWhiteSpace(obj.heldObject.Value.QualifiedItemId))
                {
                    dto.HeldObjectQualifiedId = obj.heldObject.Value.QualifiedItemId;
                }

                target.Add(dto);
            }
        }

        private static void ReadTerrainFeatures(Farm farm, DreamFarmSnapshot snapshot)
        {
            foreach (KeyValuePair<Vector2, TerrainFeature> pair in farm.terrainFeatures.Pairs)
            {
                int tx = (int)pair.Key.X;
                int ty = (int)pair.Key.Y;

                switch (pair.Value)
                {
                    case Flooring flooring:
                        snapshot.Flooring.Add(new DreamFlooring
                        {
                            TileX = tx,
                            TileY = ty,
                            WhichFloor = flooring.whichFloor.Value ?? "0"
                        });
                        break;

                    case Tree tree:
                        snapshot.Trees.Add(new DreamTree
                        {
                            TileX = tx,
                            TileY = ty,
                            TreeType = tree.treeType.Value ?? "1",
                            GrowthStage = tree.growthStage.Value,
                            Stump = tree.stump.Value,
                            Moss = tree.hasMoss.Value ? true : null
                        });
                        break;

                    case FruitTree fruitTree:
                        snapshot.FruitTrees.Add(new DreamFruitTree
                        {
                            TileX = tx,
                            TileY = ty,
                            TreeId = fruitTree.treeId.Value ?? "628",
                            GrowthStage = fruitTree.growthStage.Value,
                            Fruit = fruitTree.fruit.Count > 0 ? fruitTree.fruit.Count : null
                        });
                        break;

                    case HoeDirt dirt when dirt.crop != null:
                        string seedId = dirt.crop.netSeedIndex.Value ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(seedId))
                        {
                            snapshot.Crops.Add(new DreamCrop
                            {
                                TileX = tx,
                                TileY = ty,
                                SeedId = seedId,
                                CurrentPhase = dirt.crop.currentPhase.Value,
                                FullyGrown = dirt.crop.fullyGrown.Value,
                                Watered = dirt.state.Value == HoeDirt.watered
                            });
                        }
                        break;

                    case Grass grass:
                        snapshot.Grass.Add(new DreamGrass
                        {
                            TileX = tx,
                            TileY = ty,
                            GrassType = grass.grassType.Value,
                            NumberOfWeeds = grass.numberOfWeeds.Value
                        });
                        break;
                }
            }
        }

        private static void ReadFurniture(GameLocation loc, List<DreamFurniture> target)
        {
            foreach (Furniture furn in loc.furniture)
            {
                if (furn == null || string.IsNullOrWhiteSpace(furn.QualifiedItemId))
                    continue;

                string? heldId = furn.heldObject?.Value?.QualifiedItemId;
                int heldRotation = furn.heldObject?.Value is Furniture heldFurn
                    ? heldFurn.currentRotation.Value
                    : 0;

                List<string>? tankItemIds = null;
                if (furn is FishTankFurniture tank && tank.heldItems != null && tank.heldItems.Count > 0)
                {
                    tankItemIds = new List<string>();
                    foreach (Item? item in tank.heldItems)
                    {
                        if (item != null && !string.IsNullOrWhiteSpace(item.QualifiedItemId))
                            tankItemIds.Add(item.QualifiedItemId);
                    }

                    if (tankItemIds.Count == 0)
                        tankItemIds = null;
                }

                target.Add(new DreamFurniture
                {
                    QualifiedItemId = furn.QualifiedItemId,
                    TileX = (int)furn.TileLocation.X,
                    TileY = (int)furn.TileLocation.Y,
                    CurrentRotation = furn.currentRotation.Value,
                    HeldObjectQualifiedId = string.IsNullOrWhiteSpace(heldId) ? null : heldId,
                    HeldObjectRotation = heldRotation,
                    IsOn = furn.IsOn,
                    HeldItemIds = tankItemIds
                });
            }
        }

        private static string BuildSafeSlug(string farmName)
        {
            var sb = new StringBuilder();
            foreach (char ch in farmName.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                    sb.Append(ch);
                else if (ch == ' ' || ch == '-' || ch == '_')
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != '_')
                        sb.Append('_');
                }
            }

            string slug = sb.ToString().Trim('_');
            if (string.IsNullOrWhiteSpace(slug))
                slug = "dream_farm";

            return slug.Length > 32 ? slug.Substring(0, 32) : slug;
        }

        private static string ResolveFallbackMapPath(string farmTypeId)
        {
            return farmTypeId switch
            {
                "1" => "Maps\\Farm_Fishing",
                "2" => "Maps\\Farm_Foraging",
                "3" => "Maps\\Farm_Mining",
                "4" => "Maps\\Farm_Combat",
                "5" => "Maps\\Farm_FourCorners",
                "6" => "Maps\\Farm_Beach",
                "MeadowlandsFarm" => "Maps\\Farm_Meadowlands",
                _ => "Maps\\Farm"
            };
        }
    }
}
