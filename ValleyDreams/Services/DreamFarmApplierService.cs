using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Buildings;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyDreams.Config;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    /// <summary>
    /// Safe layered applier for Safe Farm Copy (v1.3.0) and its 1-click rollback.
    /// Golden rules: host only, rollback first, every removed player item ends in a Moving Chest,
    /// animals/vital buildings/in-progress machines are never touched, terrain lives in data/ only.
    /// </summary>
    public sealed class DreamFarmApplierService
    {
        public const string MovingChestItemId = "130";
        public static readonly Color MovingChestTint = new(232, 196, 96);

        private const string KindObject = "Object";
        private const string KindFurniture = "Furniture";
        private const string KindFurnitureHeld = "FurnitureHeld";
        private const string KindTankItem = "TankItem";
        private const string KindFlooring = "Flooring";
        private const string KindTree = "Tree";
        private const string KindFruitTree = "FruitTree";
        private const string FarmKey = "Farm";
        private const string HouseKey = "FarmHouse";

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly DreamAtomicDataStore _store;
        private readonly DreamFarmCopyPrecheckService _precheck;
        private readonly DreamFarmRollbackService _rollback;
        private readonly FreeDecorService _freeDecor;
        private readonly Func<bool> _isInTour;
        // v1.3.2 (M4): farmhand-only cache of patches synced from the Host so clear/day-start re-applies cleanly
        private List<int[]>? _lastSyncedClientPatches;

        private sealed class ApplyContext
        {
            public bool IsRestore { get; init; }
            public RollbackSaveFile? Ledger { get; init; }
            public HashSet<string> SilentKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> MovingChestKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
            public List<Item> Evacuated { get; } = new();
            public List<Item> Returned { get; } = new();
            public FarmCopyResult Result { get; } = new();
            public int ProtectedKept { get; set; }
            // v1.3.2 (M6): reserved safe-zone tiles on Farm (doors, warps, mailbox, farmers) never blocked by objects/fences/trees
            public HashSet<Point>? FarmReservedTiles { get; set; }

            // v1.3.1 rollback accounting (restore mode only)
            /// <summary>Backup records (loc|kind|x|y|qid) whose original item is still in place: never cleared, never re-created.</summary>
            public HashSet<string> BackupKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> KeptInPlace { get; } = new(StringComparer.OrdinalIgnoreCase);
            /// <summary>Per QualifiedItemId: originals actually re-placed from the backup (A1: consume exactly this many).</summary>
            public Dictionary<string, int> RestoredCounts { get; } = new(StringComparer.OrdinalIgnoreCase);
            public int HeldItemsLeftInChests { get; set; }
        }

        public DreamFarmApplierService(
            IModHelper helper,
            IMonitor monitor,
            Func<DreamConfig> getConfig,
            DreamAtomicDataStore store,
            DreamFarmCopyPrecheckService precheck,
            DreamFarmRollbackService rollback,
            FreeDecorService freeDecor,
            Func<bool> isInTour)
        {
            _helper = helper;
            _monitor = monitor;
            _getConfig = getConfig;
            _store = store;
            _precheck = precheck;
            _rollback = rollback;
            _freeDecor = freeDecor;
            _isInTour = isInTour;
        }

        public string? AppliedTerrainFilePath => _store.GetSaveScopedPath("applied_terrain_", ".json");

        public string? MovingChestRegistryPath => _store.GetSaveScopedPath("moving_chests_", ".json");

        // ==================================================================
        // Public entry points
        // ==================================================================

        public FarmCopyResult ApplyCopy(DreamFarmSnapshot snapshot, FarmCopyOptions options, bool requesterOwnsDream = false)
        {
            if (!CheckGuards(out string guardError))
                return Fail(guardError);

            // v1.3.1 (A3): never overwrite the original pre-copy backup with an already-modified farm
            if (_rollback.HasRollbackForCurrentSave())
                return Fail(T("copy.hud.rollback_pending"));

            FarmCopyPrecheckReport report = _precheck.Analyze(snapshot, options, requesterOwnsDream);
            if (!report.CreatorAllowsCopy)
                return Fail(T("copy.hud.not_allowed"));
            if (!report.SameFarmType && !options.AllowCrossFarmInteriorOnly && FarmTypeNames.IsKnown(report.SourceFarmType))
                return Fail(T("copy.hud.farm_type_blocked"));
            if (!report.CanCopyExterior && !(report.CanCopyInteriors && options.AnyInteriorLayer))
                return Fail(T("copy.hud.nothing_to_apply"));

            int goldCost = _getConfig().CopyUseGoldCost ? Math.Max(0, report.EstimatedGoldCost) : 0;
            if (goldCost > 0 && Game1.player.Money < goldCost)
                return Fail(T("copy.hud.not_enough_gold", new { cost = goldCost }));

            // Golden rule 2: rollback first, abort without touching a single tile if it fails
            RollbackSaveFile? ledger = _rollback.SavePreCopyBackup(snapshot.DreamCode, snapshot.FarmName, out string backupError);
            if (ledger == null)
                return Fail(T("copy.hud.backup_failed", new { error = backupError }));

            ledger.LedgerVersion = 2;
            var ctx = new ApplyContext { IsRestore = false, Ledger = ledger };
            ctx.Result.RollbackSaved = true;
            LoadMovingChestKeys(ctx);

            Farm farm = Game1.getFarm();
            bool exterior = report.CanCopyExterior;
            bool interiors = report.CanCopyInteriors;
            try
            {
                if (exterior)
                    ApplyExteriorLayers(farm, snapshot, options, ctx);

                if (interiors && options.CopyFarmHouseInterior && snapshot.HouseInterior != null)
                    ApplyFarmHouseInterior(snapshot.HouseInterior, options.CopyFreeDecor, ctx);

                if (interiors && options.CopyShedInteriors)
                    ApplyShedInteriors(farm, snapshot.ShedInteriors, options.CopyFreeDecor, exactTileOnly: false, preferExactTile: exterior, ctx);

                ctx.Result.Success = true;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Safe Farm Copy stopped early: {ex}", LogLevel.Error);
                ctx.Result.Success = false;
                ctx.Result.Notes.Add(T("copy.note.stopped_early"));
            }
            finally
            {
                // Never lose an item: whatever happened above, evacuated and returned items go to Moving Chests.
                // v1.3.1 (C2): FinalizeMovingChests already stores ledger.ReturnedPlacedItems with the real counts BEFORE
                // clearing ctx.Returned; re-aggregating here used to overwrite it with an empty list (undo duplicated items).
                FinalizeMovingChests(farm, ctx);
                ledger.Metadata.ApplyCompleted = ctx.Result.Success;
                if (!_rollback.UpdateLedger(ledger, out string ledgerError))
                    ctx.Result.Notes.Add(T("copy.note.ledger_failed", new { error = ledgerError }));
            }

            if (ctx.Result.Success && goldCost > 0)
            {
                Game1.player.Money = Math.Max(0, Game1.player.Money - goldCost);
                ctx.Result.Notes.Add(T("copy.note.gold_charged", new { cost = goldCost }));
            }

            if (!report.SameFarmType)
                ctx.Result.Notes.Add(T("copy.note.interiors_only_farm_type"));
            if (ctx.ProtectedKept > 0)
                ctx.Result.Notes.Add(T("copy.note.protected_kept", new { count = ctx.ProtectedKept }));

            ctx.Result.SummaryMessage = ctx.Result.Success
                ? T("copy.hud.applied", new { farm = snapshot.FarmName, count = ctx.Result.AppliedCount, chests = ctx.Result.MovingChestsSpawned })
                : T("copy.hud.failed");
            ShowHud(ctx.Result.SummaryMessage, ctx.Result.Success);
            return ctx.Result;
        }

        /// <summary>Full-restore mode used by DreamFarmRollbackService.RestoreRollback().</summary>
        internal FarmCopyResult RestoreFromBackup(RollbackSaveFile file)
        {
            if (!CheckGuards(out string guardError))
                return Fail(guardError);

            var ctx = new ApplyContext { IsRestore = true, Ledger = file };
            foreach (CopyPlacedRecord rec in file.PlacedByCopy)
                ctx.SilentKeys.Add(RecordKey(rec.LocationKey, rec.Kind, rec.TileX, rec.TileY, rec.QualifiedItemId));
            LoadMovingChestKeys(ctx);
            foreach (MovingChestRecord mc in file.MovingChests)
                ctx.MovingChestKeys.Add(ChestKey(mc.LocationName, mc.TileX, mc.TileY));

            Farm farm = Game1.getFarm();
            DreamFarmSnapshot backup = file.Backup;
            FarmCopyOptions options = FarmCopyOptions.FullRestore();
            BuildBackupKeys(backup, ctx);
            try
            {
                RemoveBuildingsAddedByCopy(farm, file.AddedBuildings, ctx);
                RestoreTerrainFromLedger(farm, file, ctx);
                ApplyExteriorLayers(farm, backup, options, ctx);

                if (backup.HouseInterior != null)
                    ApplyFarmHouseInterior(backup.HouseInterior, includeFreeDecor: false, ctx);

                ApplyShedInteriors(farm, backup.ShedInteriors, includeFreeDecor: false, exactTileOnly: true, preferExactTile: true, ctx);

                _freeDecor.ReplaceAllPlacements(file.FreeDecorBackup);
                int consumed = ConsumeReturnedItemsFromMovingChests(farm, file, ctx.RestoredCounts);
                if (consumed > 0)
                    ctx.Result.Notes.Add(T("copy.note.returned_consumed", new { count = consumed }));
                if (ctx.HeldItemsLeftInChests > 0)
                    ctx.Result.Notes.Add(T("copy.note.rollback_held_in_chests", new { count = ctx.HeldItemsLeftInChests }));

                ctx.Result.Success = true;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Rollback stopped early: {ex}", LogLevel.Error);
                ctx.Result.Success = false;
                ctx.Result.Notes.Add(T("copy.note.stopped_early"));
            }
            finally
            {
                FinalizeMovingChests(farm, ctx);
            }

            if (ctx.ProtectedKept > 0)
                ctx.Result.Notes.Add(T("copy.note.protected_kept", new { count = ctx.ProtectedKept }));

            ctx.Result.SummaryMessage = ctx.Result.Success
                ? T("copy.hud.rollback_done", new { farm = file.Metadata.FarmName })
                : T("copy.hud.rollback_failed");
            ShowHud(ctx.Result.SummaryMessage, ctx.Result.Success);
            return ctx.Result;
        }

        /// <summary>Re-applies data/applied_terrain_SAVE.json on the real farm (SaveLoaded, DayStarted, map reloads).</summary>
        public int ReapplyPersistedTerrain()
        {
            if (!Context.IsWorldReady || Game1.getFarm() is not Farm farm)
                return 0;

            // v1.3.2 (M4): on a Farmhand, re-apply whatever terrain the Host synced to us during this session.
            if (Context.IsMultiplayer && !Context.IsMainPlayer)
            {
                if (_lastSyncedClientPatches == null || _lastSyncedClientPatches.Count == 0)
                    return 0;

                try
                {
                    return DreamTerrainBridgeService.ApplyTerrainPatchesToLocation(farm, _lastSyncedClientPatches);
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Could not re-apply synced co-op terrain on farmhand: {ex.Message}", LogLevel.Warn);
                    return 0;
                }
            }

            AppliedTerrainSaveFile? applied = _store.TryRead<AppliedTerrainSaveFile>(AppliedTerrainFilePath);
            if (applied?.Patches == null || applied.Patches.Count == 0)
                return 0;

            if (!string.Equals(applied.FarmTypeId, Game1.GetFarmTypeID(), StringComparison.OrdinalIgnoreCase))
            {
                _monitor.Log($"[ValleyDreams] Applied terrain skipped: farm type changed ({applied.FarmTypeId} vs {Game1.GetFarmTypeID()}).", LogLevel.Warn);
                return 0;
            }

            try
            {
                return DreamTerrainBridgeService.ApplyTerrainPatchesToLocation(farm, applied.Patches);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not re-apply copied terrain: {ex.Message}", LogLevel.Warn);
                return 0;
            }
        }

        /// <summary>v1.3.2 (M4): Host broadcasts applied terrain patches (or a clear signal) to connected Farmhands.</summary>
        public void BroadcastTerrainStateToPeers(long[]? targetPlayerIds = null, bool sendClearIfNone = false)
        {
            if (!Context.IsWorldReady || !Context.IsMultiplayer || !Context.IsMainPlayer)
                return;

            try
            {
                AppliedTerrainSaveFile? applied = _store.TryRead<AppliedTerrainSaveFile>(AppliedTerrainFilePath);
                bool hasPatches = applied?.Patches != null &&
                                  applied.Patches.Count > 0 &&
                                  string.Equals(applied.FarmTypeId, Game1.GetFarmTypeID(), StringComparison.OrdinalIgnoreCase);

                if (!hasPatches && !sendClearIfNone)
                    return;

                var payload = new CoopTerrainSyncMessage
                {
                    FarmTypeId = Game1.GetFarmTypeID(),
                    Clear = !hasPatches,
                    Patches = hasPatches ? applied!.Patches : new List<int[]>()
                };

                _helper.Multiplayer.SendMessage(
                    payload,
                    DreamTerrainBridgeService.CoopTerrainMessageType,
                    modIDs: new[] { _helper.ModRegistry.ModID },
                    playerIDs: targetPlayerIds);

                _monitor.Log($"[ValleyDreams] Synced co-op terrain to peers (clear={payload.Clear}, patches={payload.Patches.Count}).", LogLevel.Trace);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not sync co-op terrain to peers: {ex.Message}", LogLevel.Trace);
            }
        }

        /// <summary>v1.3.2 (M4): Farmhand applies or clears terrain patches synced from the Host.</summary>
        public void HandleCoopTerrainMessage(CoopTerrainSyncMessage? msg)
        {
            if (msg == null || !Context.IsWorldReady || !Context.IsMultiplayer || Context.IsMainPlayer)
                return;

            if (Game1.getFarm() is not Farm farm)
                return;

            try
            {
                if (_lastSyncedClientPatches != null && _lastSyncedClientPatches.Count > 0)
                    DreamTerrainBridgeService.ResetLocationTerrainToBaseMap(farm, out _, _lastSyncedClientPatches);

                if (msg.Clear || msg.Patches == null || msg.Patches.Count == 0 ||
                    !string.Equals(msg.FarmTypeId, Game1.GetFarmTypeID(), StringComparison.OrdinalIgnoreCase))
                {
                    _lastSyncedClientPatches = null;
                    return;
                }

                DreamTerrainBridgeService.ApplyTerrainPatchesToLocation(farm, msg.Patches);
                _lastSyncedClientPatches = msg.Patches;
                _monitor.Log($"[ValleyDreams] Applied {msg.Patches.Count} co-op terrain patch(es) synced from Host.", LogLevel.Trace);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not apply co-op terrain message: {ex.Message}", LogLevel.Warn);
            }
        }

        /// <summary>Clears farmhand session-only terrain cache when returning to title.</summary>
        public void ClearClientCoopTerrainCache()
        {
            _lastSyncedClientPatches = null;
        }

        /// <summary>Deletes applied_terrain_SAVE.json and surgically restores the patched tiles on the farm map.</summary>
        public bool ClearPersistedTerrain(out string message)
        {
            if (!Context.IsWorldReady || Game1.getFarm() is not Farm farm)
            {
                message = T("copy.hud.not_ready");
                return false;
            }

            if (!Context.IsMainPlayer)
            {
                message = T("copy.hud.not_host");
                return false;
            }

            string? path = AppliedTerrainFilePath;
            if (!_store.Exists(path))
            {
                message = T("copy.hud.no_terrain");
                return false;
            }

            AppliedTerrainSaveFile? existing = _store.TryRead<AppliedTerrainSaveFile>(path);
            _store.Delete(path);
            if (!DreamTerrainBridgeService.ResetLocationTerrainToBaseMap(farm, out string error, existing?.Patches))
            {
                message = T("copy.hud.terrain_reset_failed", new { error });
                return false;
            }

            BroadcastTerrainStateToPeers(targetPlayerIds: null, sendClearIfNone: true);
            message = T("copy.hud.terrain_cleared");
            ShowHud(message, true);
            return true;
        }

        // ==================================================================
        // Guards
        // ==================================================================

        private bool CheckGuards(out string error)
        {
            error = string.Empty;
            if (!Context.IsWorldReady || Game1.getFarm() == null)
            {
                error = T("copy.hud.not_ready");
                return false;
            }

            if (!Context.IsMainPlayer)
            {
                error = T("copy.hud.not_host");
                return false;
            }

            if (_isInTour())
            {
                error = T("copy.hud.in_tour");
                return false;
            }

            return true;
        }

        // ==================================================================
        // Exterior pipeline (Clear -> A Terrain -> B Buildings -> C Flooring -> D Trees -> E Decor -> F FreeDecor)
        // ==================================================================

        private void ApplyExteriorLayers(Farm farm, DreamFarmSnapshot snap, FarmCopyOptions options, ApplyContext ctx)
        {
            // Clear the selected layers first; every removed player item is returned via Moving Chests
            ClearLocation(farm, FarmKey, options.CopyExteriorDecorAndFences, options.CopyExteriorDecorAndFences, options.CopyFlooring, ctx);

            if (ctx.IsRestore && options.CopyTreesAndGrass)
                RemoveTreesPlacedByCopy(farm, ctx);

            if (!ctx.IsRestore && options.CopyTerraforming)
                ApplyTerrainStep(farm, snap, ctx);

            if (!ctx.IsRestore && options.CopyBuildings)
                ApplyBuildingsStep(farm, snap, options, ctx);

            // v1.3.2 (M6): compute reserved safe zone AFTER buildings exist so doors, warps, mailbox and farmers are never trapped.
            if (!ctx.IsRestore)
                ctx.FarmReservedTiles = BuildReservedSafeZone(farm);

            if (options.CopyFlooring)
            {
                foreach (DreamFlooring fl in snap.Flooring)
                    PlaceFlooring(farm, FarmKey, fl, ctx);
            }

            if (options.CopyTreesAndGrass)
                ApplyTreesAndGrass(farm, snap, ctx);

            if (options.CopyExteriorDecorAndFences)
            {
                foreach (DreamObject o in snap.Objects)
                    PlaceObject(farm, FarmKey, o, ctx);
                foreach (DreamFurniture f in snap.Furniture)
                    PlaceFurniture(farm, FarmKey, f, ctx);
            }

            if (!ctx.IsRestore && options.CopyFreeDecor)
            {
                int imported = _freeDecor.ReplacePlacementsForLocationKey(FarmKey, snap.FreeDecor, out int skipped);
                ctx.Result.AppliedCount += imported;
                ctx.Result.SkippedMissingModCount += skipped;
            }
        }

        // ---------------- Step A: terrain ----------------

        private void ApplyTerrainStep(Farm farm, DreamFarmSnapshot snap, ApplyContext ctx)
        {
            string? path = AppliedTerrainFilePath;
            if (string.IsNullOrWhiteSpace(path))
                return;

            bool hadApplied = _store.Exists(path);
            AppliedTerrainSaveFile? previousApplied = hadApplied ? _store.TryRead<AppliedTerrainSaveFile>(path) : null;
            if (hadApplied && !DreamTerrainBridgeService.ResetLocationTerrainToBaseMap(farm, out string resetError, previousApplied?.Patches))
            {
                ctx.Result.Notes.Add(T("copy.hud.terrain_reset_failed", new { error = resetError }));
                return;
            }

            if (snap.TerrainPatches == null || snap.TerrainPatches.Count == 0)
            {
                if (hadApplied)
                {
                    _store.Delete(path);
                    BroadcastTerrainStateToPeers(targetPlayerIds: null, sendClearIfNone: true);
                }
                return;
            }

            // Protect real content: never turn an occupied tile into water/cliff, never touch building footprints
            var safePatches = new List<int[]>();
            int skipped = 0;
            foreach (int[]? p in snap.TerrainPatches)
            {
                if (p == null || p.Length < 6)
                    continue;

                var tile = new Vector2(p[0], p[1]);
                bool blocked = farm.getBuildingAt(tile) != null || IsFarmerOnTile(farm, tile);
                if (!blocked && DreamTerrainBridgeService.PatchBlocksWalking(p))
                {
                    blocked = farm.objects.ContainsKey(tile) ||
                              farm.terrainFeatures.ContainsKey(tile) ||
                              farm.GetFurnitureAt(tile) != null ||
                              IsBlockedByLargeFeature(farm, tile);
                }

                if (blocked)
                {
                    skipped++;
                    continue;
                }

                safePatches.Add(p);
            }

            int applied = DreamTerrainBridgeService.ApplyTerrainPatchesToLocation(farm, safePatches);
            ctx.Result.AppliedCount += applied;
            if (skipped > 0)
                ctx.Result.Notes.Add(T("copy.note.terrain_protected", new { count = skipped }));

            var file = new AppliedTerrainSaveFile
            {
                SourceDreamCode = snap.DreamCode ?? string.Empty,
                FarmTypeId = Game1.GetFarmTypeID(),
                AppliedAtUtc = DateTime.UtcNow.ToString("O"),
                Patches = safePatches
            };

            if (!_store.TryWrite(path, file, out string error))
                ctx.Result.Notes.Add(T("copy.note.terrain_not_saved", new { error }));
            else
                BroadcastTerrainStateToPeers(targetPlayerIds: null, sendClearIfNone: false);
        }

        private void RestoreTerrainFromLedger(Farm farm, RollbackSaveFile file, ApplyContext ctx)
        {
            string? path = AppliedTerrainFilePath;
            if (string.IsNullOrWhiteSpace(path))
                return;

            bool currentlyApplied = _store.Exists(path);
            if (!currentlyApplied && !file.HadPreviousAppliedTerrain)
                return;

            AppliedTerrainSaveFile? currentApplied = currentlyApplied ? _store.TryRead<AppliedTerrainSaveFile>(path) : null;
            if (!DreamTerrainBridgeService.ResetLocationTerrainToBaseMap(farm, out string error, currentApplied?.Patches))
            {
                ctx.Result.Notes.Add(T("copy.hud.terrain_reset_failed", new { error }));
                return;
            }

            if (file.HadPreviousAppliedTerrain && file.PreviousAppliedTerrain?.Patches != null && file.PreviousAppliedTerrain.Patches.Count > 0)
            {
                DreamTerrainBridgeService.ApplyTerrainPatchesToLocation(farm, file.PreviousAppliedTerrain.Patches);
                if (!_store.TryWrite(path, file.PreviousAppliedTerrain, out string writeError))
                    ctx.Result.Notes.Add(T("copy.note.terrain_not_saved", new { error = writeError }));
                else
                    BroadcastTerrainStateToPeers(targetPlayerIds: null, sendClearIfNone: false);
            }
            else
            {
                _store.Delete(path);
                BroadcastTerrainStateToPeers(targetPlayerIds: null, sendClearIfNone: true);
            }
        }

        // ---------------- Step B: buildings ----------------

        private void ApplyBuildingsStep(Farm farm, DreamFarmSnapshot snap, FarmCopyOptions options, ApplyContext ctx)
        {
            int collisions = 0;
            foreach (DreamBuilding b in snap.Buildings)
            {
                if (string.IsNullOrWhiteSpace(b.BuildingType) || FarmCopySafetyRules.IsVitalBuildingType(b.BuildingType))
                    continue;

                if (!options.IncludeEndgameBuildings && FarmCopySafetyRules.IsEndgameBuildingType(b.BuildingType))
                    continue;

                if (Game1.buildingData == null || !Game1.buildingData.TryGetValue(b.BuildingType, out BuildingData? data) || data == null)
                {
                    ctx.Result.SkippedMissingModCount++;
                    continue;
                }

                try
                {
                    var tile = new Vector2(b.TileX, b.TileY);
                    ClearSoftObstaclesInRect(farm, b.TileX, b.TileY, Math.Max(1, data.Size.X), Math.Max(1, data.Size.Y));

                    if (!farm.buildStructure(b.BuildingType, tile, Game1.player, out Building constructed, magicalConstruction: true, skipSafetyChecks: false) ||
                        constructed == null)
                    {
                        collisions++;
                        continue;
                    }

                    constructed.daysOfConstructionLeft.Value = 0;
                    if (!string.IsNullOrWhiteSpace(b.SkinId))
                        constructed.skinId.Value = b.SkinId;
                    ApplyPaint(constructed, b);
                    constructed.resetTexture();
                    constructed.updateInteriorWarps();

                    ctx.Ledger?.AddedBuildings.Add(new DreamBuilding
                    {
                        BuildingType = b.BuildingType,
                        TileX = b.TileX,
                        TileY = b.TileY,
                        SkinId = b.SkinId
                    });
                    ctx.Result.AppliedCount++;
                }
                catch (Exception ex)
                {
                    collisions++;
                    _monitor.Log($"[ValleyDreams] Copy skipped building '{b.BuildingType}' at ({b.TileX},{b.TileY}): {ex.Message}", LogLevel.Trace);
                }
            }

            if (collisions > 0)
                ctx.Result.Notes.Add(T("copy.note.buildings_skipped", new { count = collisions }));
        }

        private void RemoveBuildingsAddedByCopy(Farm farm, List<DreamBuilding> added, ApplyContext ctx)
        {
            foreach (DreamBuilding rec in added)
            {
                Building? b = farm.buildings.FirstOrDefault(x =>
                    x != null &&
                    x.tileX.Value == rec.TileX &&
                    x.tileY.Value == rec.TileY &&
                    string.Equals(x.buildingType.Value, rec.BuildingType, StringComparison.OrdinalIgnoreCase));
                if (b == null)
                    continue;

                if (FarmCopySafetyRules.IsProtectedBuilding(b) || WouldLoseHay(farm, b))
                {
                    ctx.ProtectedKept++;
                    continue;
                }

                try
                {
                    // Evacuate everything the player stored inside before demolishing
                    GameLocation? indoors = b.GetIndoors();
                    if (indoors != null)
                    {
                        string key = indoors is DecoratableLocation ? ShedKey(b) : indoors.NameOrUniqueName;
                        ClearLocation(indoors, key, clearObjects: true, clearFurniture: true, clearFlooring: true, ctx);
                        if (indoors.objects.Pairs.Any() || indoors.furniture.Count > 0)
                        {
                            // Protected leftovers (in-progress machines, beds): keep the building
                            ctx.ProtectedKept++;
                            continue;
                        }
                    }

                    if (b is JunimoHut hut)
                        MoveAllItems(hut.GetOutputChest()?.Items, ctx.Evacuated);

                    foreach (Chest chest in b.buildingChests)
                        MoveAllItems(chest?.Items, ctx.Evacuated);

                    farm.destroyStructure(b);
                    ctx.Result.AppliedCount++;
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Rollback kept building '{rec.BuildingType}': {ex.Message}", LogLevel.Warn);
                    ctx.ProtectedKept++;
                }
            }
        }

        private static bool WouldLoseHay(Farm farm, Building b)
        {
            if (!string.Equals(b.buildingType.Value, "Silo", StringComparison.OrdinalIgnoreCase))
                return false;

            int capacityAfter = Math.Max(0, farm.GetHayCapacity() - 240);
            return farm.piecesOfHay.Value > capacityAfter;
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

        // ---------------- Step C: flooring ----------------

        private void PlaceFlooring(GameLocation loc, string locKey, DreamFlooring fl, ApplyContext ctx)
        {
            string which = string.IsNullOrWhiteSpace(fl.WhichFloor) ? "0" : fl.WhichFloor;
            if (Game1.floorPathData == null || !Game1.floorPathData.ContainsKey(which))
            {
                ctx.Result.SkippedMissingModCount++;
                return;
            }

            var tile = new Vector2(fl.TileX, fl.TileY);
            string? floorItemId = DreamFarmCopyPrecheckService.ResolveFlooringItemId(which);
            if (ctx.IsRestore && ctx.KeptInPlace.Contains(RecordKey(locKey, KindFlooring, fl.TileX, fl.TileY, floorItemId)))
                return;

            if (!PrepareTile(loc, tile, allowExistingObject: false, allowExistingFlooring: false) || !loc.isTilePassable(tile))
                return;

            try
            {
                loc.terrainFeatures[tile] = new Flooring(which);
                RecordPlaced(ctx, locKey, KindFlooring, tile, floorItemId);
                CountRestored(ctx, floorItemId);
                ctx.Result.AppliedCount++;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Copy skipped flooring at ({fl.TileX},{fl.TileY}): {ex.Message}", LogLevel.Trace);
            }
        }

        // ---------------- Step D: trees and grass ----------------

        private void ApplyTreesAndGrass(Farm farm, DreamFarmSnapshot snap, ApplyContext ctx)
        {
            foreach (DreamTree t in snap.Trees)
            {
                var tile = new Vector2(t.TileX, t.TileY);
                string type = string.IsNullOrWhiteSpace(t.TreeType) ? "1" : t.TreeType;
                if (!Tree.GetWildTreeDataDictionary().ContainsKey(type))
                {
                    ctx.Result.SkippedMissingModCount++;
                    continue;
                }

                if (!IsTreeTileAllowed(farm, tile) ||
                    (!ctx.IsRestore && ctx.FarmReservedTiles != null && ctx.FarmReservedTiles.Contains(new Point(t.TileX, t.TileY))) ||
                    !PrepareTile(farm, tile, allowExistingObject: false, allowExistingFlooring: false))
                    continue;

                try
                {
                    var tree = new Tree(type, Math.Clamp(t.GrowthStage, 0, 5), false)
                    {
                        Location = farm
                    };
                    tree.stump.Value = t.Stump;
                    farm.terrainFeatures[tile] = tree;
                    RecordPlaced(ctx, FarmKey, KindTree, tile, DreamFarmCopyPrecheckService.ResolveWildTreeSeedId(type));
                    ctx.Result.AppliedCount++;
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Copy skipped tree at ({t.TileX},{t.TileY}): {ex.Message}", LogLevel.Trace);
                }
            }

            foreach (DreamFruitTree ft in snap.FruitTrees)
            {
                var tile = new Vector2(ft.TileX, ft.TileY);
                if (string.IsNullOrWhiteSpace(ft.TreeId) || !FruitTree.TryGetData(ft.TreeId, out _))
                {
                    ctx.Result.SkippedMissingModCount++;
                    continue;
                }

                if (!IsTreeTileAllowed(farm, tile) ||
                    (!ctx.IsRestore && ctx.FarmReservedTiles != null && ctx.FarmReservedTiles.Contains(new Point(ft.TileX, ft.TileY))) ||
                    !PrepareTile(farm, tile, allowExistingObject: false, allowExistingFlooring: false))
                    continue;

                try
                {
                    var fruitTree = new FruitTree(ft.TreeId, Math.Clamp(ft.GrowthStage, 0, 4))
                    {
                        Location = farm
                    };
                    farm.terrainFeatures[tile] = fruitTree;
                    RecordPlaced(ctx, FarmKey, KindFruitTree, tile, DreamFarmCopyPrecheckService.QualifyObjectId(ft.TreeId));
                    ctx.Result.AppliedCount++;
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Copy skipped fruit tree at ({ft.TileX},{ft.TileY}): {ex.Message}", LogLevel.Trace);
                }
            }

            foreach (DreamGrass g in snap.Grass)
            {
                var tile = new Vector2(g.TileX, g.TileY);
                if (!IsTreeTileAllowed(farm, tile) ||
                    farm.terrainFeatures.ContainsKey(tile) ||
                    farm.objects.ContainsKey(tile) ||
                    farm.getBuildingAt(tile) != null ||
                    IsBlockedByLargeFeature(farm, tile))
                {
                    continue;
                }

                try
                {
                    var grass = new Grass(g.GrassType, Math.Clamp(g.NumberOfWeeds, 1, 4))
                    {
                        Location = farm
                    };
                    farm.terrainFeatures[tile] = grass;
                    ctx.Result.AppliedCount++;
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Copy skipped grass at ({g.TileX},{g.TileY}): {ex.Message}", LogLevel.Trace);
                }
            }
        }

        private static bool IsTreeTileAllowed(GameLocation loc, Vector2 tile)
        {
            int x = (int)tile.X;
            int y = (int)tile.Y;
            if (!loc.isTileOnMap(tile) || loc.isWaterTile(x, y) || !loc.isTilePassable(tile))
                return false;

            string? noSpawn = loc.doesTileHaveProperty(x, y, "NoSpawn", "Back");
            return noSpawn == null || string.Equals(noSpawn, "Grass", StringComparison.OrdinalIgnoreCase);
        }

        private void RemoveTreesPlacedByCopy(Farm farm, ApplyContext ctx)
        {
            if (ctx.Ledger == null)
                return;

            foreach (CopyPlacedRecord rec in ctx.Ledger.PlacedByCopy)
            {
                if (!string.Equals(rec.LocationKey, FarmKey, StringComparison.OrdinalIgnoreCase))
                    continue;

                var tile = new Vector2(rec.TileX, rec.TileY);
                if (!farm.terrainFeatures.TryGetValue(tile, out TerrainFeature? tf))
                    continue;

                bool matches =
                    (rec.Kind == KindTree && tf is Tree tree && string.Equals(DreamFarmCopyPrecheckService.ResolveWildTreeSeedId(tree.treeType.Value), rec.QualifiedItemId, StringComparison.OrdinalIgnoreCase)) ||
                    (rec.Kind == KindFruitTree && tf is FruitTree ft && string.Equals(DreamFarmCopyPrecheckService.QualifyObjectId(ft.treeId.Value), rec.QualifiedItemId, StringComparison.OrdinalIgnoreCase));

                if (matches)
                    farm.terrainFeatures.Remove(tile);
            }
        }

        // ---------------- Step E: objects and furniture ----------------

        private void PlaceObject(GameLocation loc, string locKey, DreamObject o, ApplyContext ctx)
        {
            if (string.IsNullOrWhiteSpace(o.QualifiedItemId))
                return;

            if (!ItemRegistry.Exists(o.QualifiedItemId))
            {
                ctx.Result.SkippedMissingModCount++;
                return;
            }

            var tile = new Vector2(o.TileX, o.TileY);
            if (ctx.IsRestore && ctx.KeptInPlace.Contains(RecordKey(locKey, KindObject, o.TileX, o.TileY, o.QualifiedItemId)))
                return;

            try
            {
                StardewValley.Object? obj = ItemRegistry.Create<StardewValley.Object>(o.QualifiedItemId, allowNull: true);
                if (obj == null || !(obj.bigCraftable.Value || obj.isPlaceable()) || FarmCopySafetyRules.IsDebris(obj))
                    return;

                // v1.3.2 (M6): never trap doors, warps, mailbox, or farmers with blocking exterior objects/fences.
                if (!ctx.IsRestore && loc is Farm && !obj.isPassable() &&
                    ctx.FarmReservedTiles != null && ctx.FarmReservedTiles.Contains(new Point(o.TileX, o.TileY)))
                {
                    return;
                }

                if (!PrepareTile(loc, tile, allowExistingObject: false, allowExistingFlooring: true) ||
                    !loc.CanItemBePlacedHere(tile, obj.isPassable()))
                {
                    return;
                }

                // Vanilla placement creates the right subclass (Fence, Chest, Torch, Sign, Sprinkler...)
                if (!obj.placementAction(loc, (int)tile.X * Game1.tileSize, (int)tile.Y * Game1.tileSize, Game1.player))
                    return;

                if (!loc.objects.TryGetValue(tile, out StardewValley.Object? placed) || placed == null)
                    return;

                placed.Flipped = o.Flipped;
                if (placed is Chest chest && !string.IsNullOrWhiteSpace(o.ChestColorHex))
                    chest.playerChoiceColor.Value = DreamHostAppearance.ParseHexColor(o.ChestColorHex, Color.Black);
                else if (placed is Sign sign && !string.IsNullOrWhiteSpace(o.SignDisplayItemId) && ItemRegistry.Exists(o.SignDisplayItemId))
                    sign.displayItem.Value = ItemRegistry.Create(o.SignDisplayItemId, allowNull: true);

                RecordPlaced(ctx, locKey, KindObject, tile, placed.QualifiedItemId);
                CountRestored(ctx, o.QualifiedItemId);
                ctx.Result.AppliedCount++;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Copy skipped object '{o.QualifiedItemId}' at ({o.TileX},{o.TileY}): {ex.Message}", LogLevel.Trace);
            }
        }

        private void PlaceFurniture(GameLocation loc, string locKey, DreamFurniture f, ApplyContext ctx)
        {
            if (string.IsNullOrWhiteSpace(f.QualifiedItemId))
                return;

            if (!ItemRegistry.Exists(f.QualifiedItemId))
            {
                ctx.Result.SkippedMissingModCount++;
                return;
            }

            var tile = new Vector2(f.TileX, f.TileY);
            if (!loc.isTileOnMap(tile))
                return;

            if (ctx.IsRestore && ctx.KeptInPlace.Contains(RecordKey(locKey, KindFurniture, f.TileX, f.TileY, f.QualifiedItemId)))
                return;

            try
            {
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

                if (!ctx.IsRestore && loc is Farm && !furn.isPassable() && ctx.FarmReservedTiles != null &&
                    OverlapsReservedTiles(ctx.FarmReservedTiles, f.TileX, f.TileY, Math.Max(1, furn.getTilesWide()), Math.Max(1, furn.getTilesHigh())))
                {
                    return;
                }

                ClearSoftObstaclesInRect(loc, f.TileX, f.TileY, Math.Max(1, furn.getTilesWide()), Math.Max(1, furn.getTilesHigh()));
                if (!furn.canBePlacedHere(loc, tile, CollisionMask.All, false))
                    return;

                furn.updateDrawPosition();
                if (f.IsOn)
                    furn.IsOn = true;

                // v1.3.1 (A2): on rollback the ORIGINAL held objects and fish-tank items (exact stack and quality) were
                // evacuated to the Moving Chests during the copy. Re-creating them from the backup would duplicate them.
                if (ctx.IsRestore)
                {
                    if (!string.IsNullOrWhiteSpace(f.HeldObjectQualifiedId))
                        ctx.HeldItemsLeftInChests++;
                    if (f.HeldItemIds != null)
                        ctx.HeldItemsLeftInChests += f.HeldItemIds.Count(id => !string.IsNullOrWhiteSpace(id));
                }
                else if (!string.IsNullOrWhiteSpace(f.HeldObjectQualifiedId) && ItemRegistry.Exists(f.HeldObjectQualifiedId))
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
                        RecordPlaced(ctx, locKey, KindFurnitureHeld, tile, held.QualifiedItemId);
                    }
                }

                if (!ctx.IsRestore && furn is FishTankFurniture tank && f.HeldItemIds != null)
                {
                    foreach (string itemQid in f.HeldItemIds)
                    {
                        if (string.IsNullOrWhiteSpace(itemQid) || !ItemRegistry.Exists(itemQid))
                            continue;

                        Item? tankItem = ItemRegistry.Create(itemQid, allowNull: true);
                        if (tankItem == null)
                            continue;

                        tank.heldItems.Add(tankItem);
                        RecordPlaced(ctx, locKey, KindTankItem, tile, tankItem.QualifiedItemId);
                    }

                    tank.ResetFish();
                    tank.UpdateDecorAndFish();
                }

                loc.furniture.Add(furn);
                furn.addLights();
                RecordPlaced(ctx, locKey, KindFurniture, tile, furn.QualifiedItemId);
                CountRestored(ctx, f.QualifiedItemId);
                ctx.Result.AppliedCount++;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Copy skipped furniture '{f.QualifiedItemId}' at ({f.TileX},{f.TileY}): {ex.Message}", LogLevel.Trace);
            }
        }

        // ==================================================================
        // Interiors (Step G FarmHouse, Step H Sheds)
        // ==================================================================

        private void ApplyFarmHouseInterior(DreamInteriorSnapshot interior, bool includeFreeDecor, ApplyContext ctx)
        {
            FarmHouse? home = Utility.getHomeOfFarmer(Game1.player);
            if (home == null)
                return;

            ApplyInteriorTo(home, HouseKey, interior, includeFreeDecor, ctx);
        }

        private void ApplyShedInteriors(Farm farm, List<DreamInteriorSnapshot> sources, bool includeFreeDecor, bool exactTileOnly, bool preferExactTile, ApplyContext ctx)
        {
            // v1.3.2 (B9): deterministic ordering aligned 1:1 with DreamBlueprintService.MatchSheds.
            List<DreamInteriorSnapshot> pendingSources = sources
                .Where(DreamFarmCopyPrecheckService.IsShedInterior)
                .OrderBy(s => s.SourceBuildingTileX)
                .ThenBy(s => s.SourceBuildingTileY)
                .ThenBy(s => s.InteriorKey, StringComparer.OrdinalIgnoreCase)
                .ToList();
            List<Building> targets = farm.buildings
                .Where(b => b != null && !b.isUnderConstruction(ignoreUpgrades: true) && FreeDecorService.IsShedBuilding(b) && b.GetIndoors() is DecoratableLocation)
                .OrderBy(b => b.tileX.Value)
                .ThenBy(b => b.tileY.Value)
                .ToList();

            var assignments = new List<(Building Target, DreamInteriorSnapshot Source)>();

            if (preferExactTile || exactTileOnly)
            {
                foreach (Building target in targets.ToList())
                {
                    DreamInteriorSnapshot? exact = pendingSources.FirstOrDefault(s => s.SourceBuildingTileX == target.tileX.Value && s.SourceBuildingTileY == target.tileY.Value);
                    if (exact == null)
                        continue;

                    assignments.Add((target, exact));
                    pendingSources.Remove(exact);
                    targets.Remove(target);
                }
            }

            if (!exactTileOnly)
            {
                // Pair remaining interiors by size first (Big Shed to Big Shed), then in order
                foreach (bool wantBig in new[] { true, false })
                {
                    foreach (DreamInteriorSnapshot src in pendingSources.Where(s => IsBigShedInterior(s) == wantBig).ToList())
                    {
                        Building? target = targets.FirstOrDefault(t => IsBigShed(t) == wantBig) ?? targets.FirstOrDefault();
                        if (target == null)
                            break;

                        assignments.Add((target, src));
                        pendingSources.Remove(src);
                        targets.Remove(target);
                    }
                }
            }

            foreach ((Building target, DreamInteriorSnapshot src) in assignments)
            {
                if (target.GetIndoors() is DecoratableLocation interior)
                    ApplyInteriorTo(interior, ShedKey(target), src, includeFreeDecor, ctx);
            }

            if (!ctx.IsRestore && pendingSources.Count > 0)
                ctx.Result.Notes.Add(T("copy.note.sheds_unmatched", new { count = pendingSources.Count }));
        }

        private void ApplyInteriorTo(DecoratableLocation interior, string locKey, DreamInteriorSnapshot snap, bool includeFreeDecor, ApplyContext ctx)
        {
            ClearLocation(interior, locKey, clearObjects: true, clearFurniture: true, clearFlooring: true, ctx);

            // Wallpapers and floors only for rooms that exist at the player's current upgrade level,
            // and v1.3.3: only for vanilla IDs or installed Data/AdditionalWallpaperFlooring sets (0 SMAPI errors / clean save).
            HashSet<string> installedWallpaperSets = FarmCopySafetyRules.LoadInstalledCustomWallpaperFloorSets();
            var existingWallRooms = new HashSet<string>(interior.appliedWallpaper.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> wp in snap.Wallpapers)
            {
                if (!existingWallRooms.Contains(wp.Key) || string.IsNullOrWhiteSpace(wp.Value))
                    continue;

                if (!FarmCopySafetyRules.IsWallpaperOrFloorAvailable(wp.Value, installedWallpaperSets))
                {
                    ctx.Result.SkippedMissingModCount++;
                    continue;
                }

                try
                {
                    interior.SetWallpaper(wp.Value, wp.Key);
                    ctx.Result.AppliedCount++;
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Copy skipped wallpaper '{wp.Value}' in room '{wp.Key}': {ex.Message}", LogLevel.Trace);
                }
            }

            var existingFloorRooms = new HashSet<string>(interior.appliedFloor.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> fl in snap.Floors)
            {
                if (!existingFloorRooms.Contains(fl.Key) || string.IsNullOrWhiteSpace(fl.Value))
                    continue;

                if (!FarmCopySafetyRules.IsWallpaperOrFloorAvailable(fl.Value, installedWallpaperSets))
                {
                    ctx.Result.SkippedMissingModCount++;
                    continue;
                }

                try
                {
                    interior.SetFloor(fl.Value, fl.Key);
                    ctx.Result.AppliedCount++;
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Copy skipped floor '{fl.Value}' in room '{fl.Key}': {ex.Message}", LogLevel.Trace);
                }
            }

            foreach (DreamFlooring fl in snap.Flooring)
                PlaceFlooring(interior, locKey, fl, ctx);
            foreach (DreamFurniture f in snap.Furniture)
                PlaceFurniture(interior, locKey, f, ctx);
            foreach (DreamObject o in snap.Objects)
                PlaceObject(interior, locKey, o, ctx);

            if (includeFreeDecor)
            {
                int imported = _freeDecor.ReplacePlacementsForLocationKey(locKey, snap.FreeDecor, out int skipped);
                ctx.Result.AppliedCount += imported;
                ctx.Result.SkippedMissingModCount += skipped;
            }
        }

        private static bool IsBigShed(Building b)
        {
            return (b.buildingType.Value ?? string.Empty).Contains("Big", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBigShedInterior(DreamInteriorSnapshot s)
        {
            return s.UpgradeLevel >= 1 || (s.MapPath ?? string.Empty).Contains("Shed2", StringComparison.OrdinalIgnoreCase);
        }

        private static string ShedKey(Building b) => $"Shed_{b.tileX.Value}_{b.tileY.Value}";

        // ==================================================================
        // Clear phase + evacuation
        // ==================================================================

        /// <summary>
        /// Removes the player's placeable objects, furniture and flooring from a location. Container contents go to
        /// ctx.Evacuated; the removed items themselves go to ctx.Returned (or are deleted silently in restore mode
        /// when the copy placed them). Quest items, in-progress machines, mini shipping bins, beds and Moving Chests stay.
        /// </summary>
        private void ClearLocation(GameLocation loc, string locKey, bool clearObjects, bool clearFurniture, bool clearFlooring, ApplyContext ctx)
        {
            if (clearObjects)
            {
                foreach (KeyValuePair<Vector2, StardewValley.Object> pair in loc.objects.Pairs.ToList())
                {
                    StardewValley.Object? obj = pair.Value;
                    Vector2 tile = pair.Key;
                    if (obj == null || ctx.MovingChestKeys.Contains(ChestKey(loc.NameOrUniqueName, (int)tile.X, (int)tile.Y)))
                        continue;

                    if (obj.questItem.Value || !(obj.bigCraftable.Value || obj.isPlaceable()) || FarmCopySafetyRules.IsDebris(obj))
                        continue;

                    if (FarmCopySafetyRules.IsInProgressMachine(obj) || FarmCopySafetyRules.IsUnmovableSpecialChest(obj))
                    {
                        ctx.ProtectedKept++;
                        continue;
                    }

                    try
                    {
                        string objKey = RecordKey(locKey, KindObject, (int)tile.X, (int)tile.Y, obj.QualifiedItemId);
                        bool silent = ctx.IsRestore && ctx.SilentKeys.Contains(objKey);
                        if (TryKeepBackupItemInPlace(ctx, objKey, obj.QualifiedItemId, silent))
                            continue;

                        EvacuateObjectContents(obj, ctx.Evacuated);
                        obj.performRemoveAction();
                        loc.objects.Remove(tile);
                        if (!silent)
                            ctx.Returned.Add(obj);
                    }
                    catch (Exception ex)
                    {
                        _monitor.Log($"[ValleyDreams] Kept object '{obj.QualifiedItemId}' at ({tile.X},{tile.Y}): {ex.Message}", LogLevel.Trace);
                        ctx.ProtectedKept++;
                    }
                }
            }

            if (clearFurniture)
            {
                foreach (Furniture furn in loc.furniture.ToList())
                {
                    if (furn == null)
                        continue;

                    if (furn is BedFurniture)
                    {
                        ctx.ProtectedKept++;
                        continue;
                    }

                    try
                    {
                        int tx = (int)furn.TileLocation.X;
                        int ty = (int)furn.TileLocation.Y;
                        string furnKey = RecordKey(locKey, KindFurniture, tx, ty, furn.QualifiedItemId);
                        bool silent = ctx.IsRestore && ctx.SilentKeys.Contains(furnKey);
                        if (TryKeepBackupItemInPlace(ctx, furnKey, furn.QualifiedItemId, silent))
                        {
                            // Same furniture the copy re-placed on its original tile: drop only the copy-created held/tank items
                            if (silent)
                                RemoveCopyCreatedFurnitureContents(furn, locKey, tx, ty, ctx);
                            continue;
                        }

                        EvacuateFurnitureContents(furn, locKey, tx, ty, silent, ctx);
                        furn.performRemoveAction();
                        loc.furniture.Remove(furn);
                        if (!silent)
                            ctx.Returned.Add(furn);
                    }
                    catch (Exception ex)
                    {
                        _monitor.Log($"[ValleyDreams] Kept furniture '{furn.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
                        ctx.ProtectedKept++;
                    }
                }
            }

            if (clearFlooring)
            {
                var returnedFloors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<Vector2, TerrainFeature> pair in loc.terrainFeatures.Pairs.ToList())
                {
                    if (pair.Value is not Flooring flooring)
                        continue;

                    string? itemId = DreamFarmCopyPrecheckService.ResolveFlooringItemId(flooring.whichFloor.Value);
                    string floorKey = RecordKey(locKey, KindFlooring, (int)pair.Key.X, (int)pair.Key.Y, itemId);
                    bool silent = ctx.IsRestore && ctx.SilentKeys.Contains(floorKey);
                    if (TryKeepBackupItemInPlace(ctx, floorKey, itemId, silent))
                        continue;

                    loc.terrainFeatures.Remove(pair.Key);
                    if (!silent && !string.IsNullOrWhiteSpace(itemId) && ItemRegistry.Exists(itemId))
                        returnedFloors[itemId] = returnedFloors.TryGetValue(itemId, out int c) ? c + 1 : 1;
                }

                foreach (KeyValuePair<string, int> floor in returnedFloors)
                    AddStacks(floor.Key, floor.Value, ctx.Returned);
            }
        }

        private static void EvacuateObjectContents(StardewValley.Object obj, List<Item> evacuated)
        {
            if (obj is Chest chest)
            {
                if (chest.SpecialChestType != Chest.SpecialChestTypes.JunimoChest)
                    MoveAllItems(chest.Items, evacuated);
                return;
            }

            StardewValley.Object? held = obj.heldObject.Value;
            if (held == null)
                return;

            if (held is Chest heldChest)
            {
                // Auto-Grabber / internal storage: keep the chest instance, move its items out
                MoveAllItems(heldChest.Items, evacuated);
                return;
            }

            // Ready product or sprinkler attachment (enricher keeps fertilizer in its own chest)
            if (held.heldObject.Value is Chest attachmentChest)
                MoveAllItems(attachmentChest.Items, evacuated);

            obj.heldObject.Value = null;
            obj.readyForHarvest.Value = false;
            obj.MinutesUntilReady = 0;
            evacuated.Add(held);
        }

        private static void EvacuateFurnitureContents(Furniture furn, string locKey, int tx, int ty, bool silentFurniture, ApplyContext ctx)
        {
            StardewValley.Object? held = furn.heldObject.Value;
            if (held != null)
            {
                furn.heldObject.Value = null;
                bool silentHeld = silentFurniture && ctx.SilentKeys.Contains(RecordKey(locKey, KindFurnitureHeld, tx, ty, held.QualifiedItemId));
                if (!silentHeld)
                    ctx.Evacuated.Add(held);
            }

            if (furn is StorageFurniture storage)
                MoveAllItems(storage.heldItems, ctx.Evacuated);

            if (furn is FishTankFurniture tank)
            {
                foreach (Item? item in tank.heldItems.ToList())
                {
                    if (item == null)
                        continue;

                    bool silentTank = silentFurniture && ctx.SilentKeys.Contains(RecordKey(locKey, KindTankItem, tx, ty, item.QualifiedItemId));
                    if (!silentTank)
                        ctx.Evacuated.Add(item);
                }

                tank.heldItems.Clear();
            }
        }

        private static void MoveAllItems(IList<Item?>? source, List<Item> target)
        {
            if (source == null)
                return;

            foreach (Item? item in source)
            {
                if (item != null)
                    target.Add(item);
            }

            source.Clear();
        }

        private static void AddStacks(string qualifiedId, int count, List<Item> target)
        {
            while (count > 0)
            {
                Item? item = ItemRegistry.Create(qualifiedId, 1, 0, allowNull: true);
                if (item == null)
                    return;

                int stack = Math.Min(count, Math.Max(1, item.maximumStackSize()));
                item.Stack = stack;
                target.Add(item);
                count -= stack;
            }
        }

        // ==================================================================
        // Moving Chests
        // ==================================================================

        private void FinalizeMovingChests(Farm farm, ApplyContext ctx)
        {
            var all = new List<Item>(ctx.Evacuated.Count + ctx.Returned.Count);
            all.AddRange(ctx.Evacuated);
            all.AddRange(ctx.Returned);
            ctx.Result.EvacuatedItemsCount = all.Count;
            if (!ctx.IsRestore && ctx.Ledger != null)
                ctx.Ledger.ReturnedPlacedItems = AggregateReturned(ctx.Returned);

            ctx.Evacuated.Clear();
            ctx.Returned.Clear();
            if (all.Count == 0)
                return;

            List<MovingChestRecord> spawned = SpawnMovingChests(farm, all, out List<Item> overflow);
            ctx.Result.MovingChestsSpawned = spawned.Count;

            if (overflow.Count > 0)
            {
                // Last resort, still lossless: the Lost and Found box at the Mayor's house
                foreach (Item item in overflow)
                    Game1.player.team.returnedDonations.Add(item);
                Game1.player.team.newLostAndFoundItems.Value = true;
                ctx.Result.Notes.Add(T("copy.note.lost_and_found", new { count = overflow.Count }));
            }

            if (spawned.Count > 0)
            {
                ctx.Ledger?.MovingChests.AddRange(spawned);
                RegisterMovingChests(spawned);
                ctx.Result.Notes.Add(T("copy.hud.moving_chests", new { count = spawned.Count }));
            }
        }

        private List<MovingChestRecord> SpawnMovingChests(Farm farm, List<Item> items, out List<Item> overflow)
        {
            var records = new List<MovingChestRecord>();
            overflow = new List<Item>();
            var pending = new List<Item>(items);
            int index = 0;

            IEnumerator<Vector2> tiles = EnumerateMovingChestTiles(farm).GetEnumerator();
            while (index < pending.Count)
            {
                if (!tiles.MoveNext())
                {
                    for (int i = index; i < pending.Count; i++)
                        overflow.Add(pending[i]);
                    break;
                }

                Vector2 tile = tiles.Current;
                var chest = new Chest(true, tile, MovingChestItemId);
                chest.playerChoiceColor.Value = MovingChestTint;

                while (index < pending.Count)
                {
                    Item? leftover = chest.addItem(pending[index]);
                    if (leftover == null)
                    {
                        index++;
                        continue;
                    }

                    // Chest full: the remainder (possibly a partial stack) waits for the next chest
                    pending[index] = leftover;
                    break;
                }

                if (FarmCopySafetyRules.CountNonNull(chest.Items) == 0)
                {
                    // Item that does not fit even in an empty chest: never loop forever, send it to Lost and Found
                    overflow.Add(pending[index]);
                    index++;
                    continue;
                }

                ClearSoftObstaclesInRect(farm, (int)tile.X, (int)tile.Y, 1, 1);
                farm.objects[tile] = chest;
                records.Add(new MovingChestRecord { LocationName = farm.NameOrUniqueName, TileX = (int)tile.X, TileY = (int)tile.Y });
            }

            return records;
        }

        /// <summary>Spiral around the porch first, then a wider farm scan; door column and warp spots are avoided.</summary>
        private static IEnumerable<Vector2> EnumerateMovingChestTiles(Farm farm)
        {
            Point entry = farm.GetMainFarmHouseEntry();
            var anchor = new Point(entry.X, entry.Y + 2);
            var seen = new HashSet<Vector2>();

            for (int radius = 1; radius <= 40; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                            continue;

                        var tile = new Vector2(anchor.X + dx, anchor.Y + dy);
                        if (!seen.Add(tile))
                            continue;

                        // Keep the path from the front door clear
                        if ((int)tile.X == entry.X && tile.Y >= entry.Y && tile.Y <= entry.Y + 3)
                            continue;

                        if (IsMovingChestTileFree(farm, tile))
                            yield return tile;
                    }
                }
            }
        }

        private static bool IsMovingChestTileFree(Farm farm, Vector2 tile)
        {
            int x = (int)tile.X;
            int y = (int)tile.Y;
            if (!farm.isTileOnMap(tile) || farm.isWaterTile(x, y) || !farm.isTilePassable(tile))
                return false;

            if (farm.getBuildingAt(tile) != null || farm.objects.ContainsKey(tile) || farm.GetFurnitureAt(tile) != null || IsBlockedByLargeFeature(farm, tile))
                return false;

            if (farm.terrainFeatures.TryGetValue(tile, out TerrainFeature? tf) && tf is not Grass && tf is not Flooring)
                return false;

            if (farm.doesTileHaveProperty(x, y, "NoFurniture", "Back") != null || farm.isTileOccupiedByFarmer(tile) != null)
                return false;

            return farm.CanItemBePlacedHere(tile) || (tf is Grass);
        }

        private void LoadMovingChestKeys(ApplyContext ctx)
        {
            MovingChestRegistryFile? registry = _store.TryRead<MovingChestRegistryFile>(MovingChestRegistryPath);
            if (registry?.Chests == null)
                return;

            foreach (MovingChestRecord rec in registry.Chests)
                ctx.MovingChestKeys.Add(ChestKey(rec.LocationName, rec.TileX, rec.TileY));
        }

        private void RegisterMovingChests(List<MovingChestRecord> spawned)
        {
            string? path = MovingChestRegistryPath;
            if (string.IsNullOrWhiteSpace(path))
                return;

            MovingChestRegistryFile registry = _store.TryRead<MovingChestRegistryFile>(path) ?? new MovingChestRegistryFile();

            // Drop stale entries (chest moved or emptied and picked up by the player)
            Farm farm = Game1.getFarm();
            registry.Chests.RemoveAll(r =>
                !farm.objects.TryGetValue(new Vector2(r.TileX, r.TileY), out StardewValley.Object? o) || o is not Chest);
            registry.Chests.AddRange(spawned);

            if (!_store.TryWrite(path, registry, out string error))
                _monitor.Log($"[ValleyDreams] Moving Chest registry not saved: {error}", LogLevel.Warn);
        }

        // ==================================================================
        // v1.3.1 rollback accounting (no duplication, no loss)
        // ==================================================================

        /// <summary>Indexes every placed item of the pre-copy backup as loc|kind|x|y|qid (Farm, FarmHouse, Sheds).</summary>
        private static void BuildBackupKeys(DreamFarmSnapshot backup, ApplyContext ctx)
        {
            void AddInterior(string locKey, IEnumerable<DreamObject>? objects, IEnumerable<DreamFurniture>? furniture, IEnumerable<DreamFlooring>? flooring)
            {
                if (objects != null)
                {
                    foreach (DreamObject o in objects)
                    {
                        if (!string.IsNullOrWhiteSpace(o?.QualifiedItemId))
                            ctx.BackupKeys.Add(RecordKey(locKey, KindObject, o.TileX, o.TileY, o.QualifiedItemId));
                    }
                }

                if (furniture != null)
                {
                    foreach (DreamFurniture f in furniture)
                    {
                        if (!string.IsNullOrWhiteSpace(f?.QualifiedItemId))
                            ctx.BackupKeys.Add(RecordKey(locKey, KindFurniture, f.TileX, f.TileY, f.QualifiedItemId));
                    }
                }

                if (flooring != null)
                {
                    foreach (DreamFlooring fl in flooring)
                    {
                        if (fl == null)
                            continue;
                        string which = string.IsNullOrWhiteSpace(fl.WhichFloor) ? "0" : fl.WhichFloor;
                        string? qid = DreamFarmCopyPrecheckService.ResolveFlooringItemId(which);
                        if (!string.IsNullOrWhiteSpace(qid))
                            ctx.BackupKeys.Add(RecordKey(locKey, KindFlooring, fl.TileX, fl.TileY, qid));
                    }
                }
            }

            if (backup == null)
                return;

            AddInterior(FarmKey, backup.Objects, backup.Furniture, backup.Flooring);
            if (backup.HouseInterior != null)
                AddInterior(HouseKey, backup.HouseInterior.Objects, backup.HouseInterior.Furniture, backup.HouseInterior.Flooring);

            if (backup.ShedInteriors != null)
            {
                foreach (DreamInteriorSnapshot shed in backup.ShedInteriors)
                {
                    if (shed != null)
                        AddInterior($"Shed_{shed.SourceBuildingTileX}_{shed.SourceBuildingTileY}", shed.Objects, shed.Furniture, shed.Flooring);
                }
            }
        }

        /// <summary>
        /// Restore mode: an item that sits exactly where the backup recorded it (same tile and id) is left in place
        /// instead of being sent to a Moving Chest and re-created (which duplicated every original the copy never
        /// touched). When the copy itself placed that same item there (silent), the original is still in a Moving
        /// Chest, so it counts as restored and exactly one is consumed from the chest.
        /// </summary>
        private static bool TryKeepBackupItemInPlace(ApplyContext ctx, string key, string? qid, bool silent)
        {
            if (!ctx.IsRestore || !ctx.BackupKeys.Contains(key) || !ctx.KeptInPlace.Add(key))
                return false;

            if (silent)
                CountRestored(ctx, qid);
            return true;
        }

        private static void RemoveCopyCreatedFurnitureContents(Furniture furn, string locKey, int tx, int ty, ApplyContext ctx)
        {
            StardewValley.Object? held = furn.heldObject.Value;
            if (held != null && ctx.SilentKeys.Contains(RecordKey(locKey, KindFurnitureHeld, tx, ty, held.QualifiedItemId)))
            {
                furn.heldObject.Value = null;
                ctx.HeldItemsLeftInChests++;
            }

            if (furn is FishTankFurniture tank)
            {
                int before = tank.heldItems.Count;
                for (int i = tank.heldItems.Count - 1; i >= 0; i--)
                {
                    Item? item = tank.heldItems[i];
                    if (item != null && ctx.SilentKeys.Contains(RecordKey(locKey, KindTankItem, tx, ty, item.QualifiedItemId)))
                        tank.heldItems.RemoveAt(i);
                }

                if (tank.heldItems.Count != before)
                {
                    ctx.HeldItemsLeftInChests += before - tank.heldItems.Count;
                    tank.ResetFish();
                    tank.UpdateDecorAndFish();
                }
            }
        }

        private static void CountRestored(ApplyContext ctx, string? qid)
        {
            if (!ctx.IsRestore || string.IsNullOrWhiteSpace(qid))
                return;

            ctx.RestoredCounts[qid] = (ctx.RestoredCounts.TryGetValue(qid, out int c) ? c : 0) + 1;
        }

        /// <summary>
        /// Rollback re-creates the player's original objects, so the copies of those same items handed back in
        /// Moving Chests are taken out again. v1.3.1 (A1): only what was REALLY re-placed is consumed, capped by what the
        /// ledger says the copy returned for that id; an original that could not be re-placed stays in the chest.
        /// </summary>
        private int ConsumeReturnedItemsFromMovingChests(Farm farm, RollbackSaveFile file, Dictionary<string, int> restoredCounts)
        {
            if (restoredCounts.Count == 0 || file.MovingChests.Count == 0)
                return 0;

            var ledgerCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (ReturnedItemRecord r in file.ReturnedPlacedItems)
            {
                if (!string.IsNullOrWhiteSpace(r.QualifiedItemId) && r.Count > 0)
                    ledgerCounts[r.QualifiedItemId] = (ledgerCounts.TryGetValue(r.QualifiedItemId, out int c) ? c : 0) + r.Count;
            }

            // Legacy v1.3.0 ledgers always stored an empty list (C2): fall back to the exact re-placed counts
            bool legacyLedger = file.LedgerVersion < 2 && ledgerCounts.Count == 0;

            var remaining = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, int> restored in restoredCounts)
            {
                int cap = legacyLedger ? restored.Value : (ledgerCounts.TryGetValue(restored.Key, out int l) ? l : 0);
                int need = Math.Min(restored.Value, cap);
                if (need > 0)
                    remaining[restored.Key] = need;
            }

            if (remaining.Count == 0)
                return 0;

            int consumed = 0;
            foreach (MovingChestRecord rec in file.MovingChests)
            {
                if (!farm.objects.TryGetValue(new Vector2(rec.TileX, rec.TileY), out StardewValley.Object? o) || o is not Chest chest)
                    continue;

                for (int i = chest.Items.Count - 1; i >= 0; i--)
                {
                    Item? item = chest.Items[i];
                    if (item == null || !remaining.TryGetValue(item.QualifiedItemId, out int need) || need <= 0)
                        continue;

                    int take = Math.Min(need, item.Stack);
                    remaining[item.QualifiedItemId] = need - take;
                    consumed += take;
                    if (take >= item.Stack)
                        chest.Items.RemoveAt(i);
                    else
                        item.Stack -= take;
                }

                chest.clearNulls();
            }

            return consumed;
        }

        private static List<ReturnedItemRecord> AggregateReturned(List<Item> returned)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (Item item in returned)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.QualifiedItemId))
                    continue;
                map[item.QualifiedItemId] = (map.TryGetValue(item.QualifiedItemId, out int c) ? c : 0) + Math.Max(1, item.Stack);
            }

            return map.Select(kv => new ReturnedItemRecord { QualifiedItemId = kv.Key, Count = kv.Value }).ToList();
        }

        // ==================================================================
        // Tile helpers
        // ==================================================================

        /// <summary>v1.3.2 (M6): builds the set of Farm tiles that blocking objects/fences/trees must never occupy.</summary>
        private static HashSet<Point> BuildReservedSafeZone(Farm farm)
        {
            var reserved = new HashSet<Point>();

            Point houseDoor = farm.GetMainFarmHouseEntry();
            reserved.Add(houseDoor);
            reserved.Add(new Point(houseDoor.X, houseDoor.Y + 1));
            reserved.Add(new Point(houseDoor.X, houseDoor.Y + 2));

            Point mailbox = farm.GetMainMailboxPosition();
            reserved.Add(mailbox);
            reserved.Add(new Point(mailbox.X, mailbox.Y + 1));

            foreach (Building b in farm.buildings)
            {
                if (b == null)
                    continue;

                Point door = b.getPointForHumanDoor();
                if (door.X >= 0 && door.Y >= 0)
                {
                    reserved.Add(door);
                    reserved.Add(new Point(door.X, door.Y + 1));
                }

                if (b.animalDoor.X >= 0 && b.animalDoor.Y >= 0)
                {
                    Point aDoor = new(b.tileX.Value + b.animalDoor.X, b.tileY.Value + b.animalDoor.Y);
                    reserved.Add(aDoor);
                    reserved.Add(new Point(aDoor.X, aDoor.Y + 1));
                }
            }

            foreach (Warp w in farm.warps)
                reserved.Add(new Point(w.X, w.Y));

            foreach (Farmer f in farm.farmers)
            {
                if (f != null)
                    reserved.Add(f.TilePoint);
            }

            if (Game1.player != null && Game1.player.currentLocation == farm)
                reserved.Add(Game1.player.TilePoint);

            return reserved;
        }

        private static bool OverlapsReservedTiles(HashSet<Point> reserved, int x0, int y0, int w, int h)
        {
            for (int x = x0; x < x0 + w; x++)
            {
                for (int y = y0; y < y0 + h; y++)
                {
                    if (reserved.Contains(new Point(x, y)))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when the tile can receive new content. Grass and debris on it are cleared; anything else
        /// (crops, trees, protected objects, buildings, water, boulders, bushes) blocks the tile.
        /// </summary>
        private static bool PrepareTile(GameLocation loc, Vector2 tile, bool allowExistingObject, bool allowExistingFlooring)
        {
            int x = (int)tile.X;
            int y = (int)tile.Y;
            if (!loc.isTileOnMap(tile) || loc.isWaterTile(x, y) || loc.getBuildingAt(tile) != null || IsBlockedByLargeFeature(loc, tile))
                return false;

            if (loc.GetFurnitureAt(tile) != null)
                return false;

            if (loc.objects.TryGetValue(tile, out StardewValley.Object? obj) && obj != null)
            {
                if (!FarmCopySafetyRules.IsDebris(obj) && !allowExistingObject)
                    return false;
            }

            if (loc.terrainFeatures.TryGetValue(tile, out TerrainFeature? tf) && tf != null)
            {
                bool ok = tf is Grass || (allowExistingFlooring && tf is Flooring);
                if (!ok)
                    return false;
            }

            if (obj != null && FarmCopySafetyRules.IsDebris(obj))
                loc.objects.Remove(tile);
            if (tf is Grass)
                loc.terrainFeatures.Remove(tile);

            return true;
        }

        private static void ClearSoftObstaclesInRect(GameLocation loc, int x0, int y0, int w, int h)
        {
            for (int x = x0; x < x0 + w; x++)
            {
                for (int y = y0; y < y0 + h; y++)
                {
                    var tile = new Vector2(x, y);
                    if (loc.objects.TryGetValue(tile, out StardewValley.Object? obj) && FarmCopySafetyRules.IsDebris(obj))
                        loc.objects.Remove(tile);
                    if (loc.terrainFeatures.TryGetValue(tile, out TerrainFeature? tf) && tf is Grass)
                        loc.terrainFeatures.Remove(tile);
                }
            }
        }

        private static bool IsBlockedByLargeFeature(GameLocation loc, Vector2 tile)
        {
            int x = (int)tile.X;
            int y = (int)tile.Y;
            foreach (ResourceClump clump in loc.resourceClumps)
            {
                if (clump != null && clump.occupiesTile(x, y))
                    return true;
            }

            return loc.getLargeTerrainFeatureAt(x, y) != null;
        }

        private static bool IsFarmerOnTile(GameLocation loc, Vector2 tile)
        {
            foreach (Farmer f in loc.farmers)
            {
                if (f != null && f.Tile == tile)
                    return true;
            }

            return false;
        }

        // ==================================================================
        // Records and messages
        // ==================================================================

        private static void RecordPlaced(ApplyContext ctx, string locKey, string kind, Vector2 tile, string? qid)
        {
            if (ctx.IsRestore || ctx.Ledger == null || string.IsNullOrWhiteSpace(qid))
                return;

            ctx.Ledger.PlacedByCopy.Add(new CopyPlacedRecord
            {
                LocationKey = locKey,
                Kind = kind,
                TileX = (int)tile.X,
                TileY = (int)tile.Y,
                QualifiedItemId = qid
            });
        }

        private static string RecordKey(string locKey, string kind, int x, int y, string? qid)
        {
            return $"{locKey}|{kind}|{x}|{y}|{qid}";
        }

        private static string ChestKey(string locationName, int x, int y)
        {
            return $"{locationName}|{x}|{y}";
        }

        private static FarmCopyResult Fail(string message)
        {
            return new FarmCopyResult { Success = false, SummaryMessage = message };
        }

        private static void ShowHud(string message, bool success)
        {
            if (!Context.IsWorldReady || string.IsNullOrWhiteSpace(message))
                return;

            Game1.addHUDMessage(new HUDMessage(message, success ? HUDMessage.achievement_type : HUDMessage.error_type));
        }

        private string T(string key, object? tokens = null)
        {
            return _helper.Translation.Get(key, tokens).ToString();
        }
    }
}
