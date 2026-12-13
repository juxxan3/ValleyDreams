using System;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    /// <summary>
    /// 1-click rollback for Safe Farm Copy. The full pre-copy farm snapshot plus a ledger of what the copy changed
    /// lives in data/rollback_SAVE.dream.json (atomic .tmp + .bak). Nothing is ever written into the save XML.
    /// </summary>
    public sealed class DreamFarmRollbackService
    {
        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly DreamAtomicDataStore _store;
        private readonly DreamFarmExporter _exporter;
        private readonly FreeDecorService _freeDecor;
        private DreamFarmApplierService? _applier;

        public DreamFarmRollbackService(
            IModHelper helper,
            IMonitor monitor,
            DreamAtomicDataStore store,
            DreamFarmExporter exporter,
            FreeDecorService freeDecor)
        {
            _helper = helper;
            _monitor = monitor;
            _store = store;
            _exporter = exporter;
            _freeDecor = freeDecor;
        }

        public string? RollbackFilePath => _store.GetSaveScopedPath("rollback_", ".dream.json");

        public string? AppliedTerrainFilePath => _store.GetSaveScopedPath("applied_terrain_", ".json");

        public void AttachApplier(DreamFarmApplierService applier)
        {
            _applier = applier;
        }

        /// <summary>
        /// Captures the live farm (exterior, FarmHouse, Sheds, FreeDecor, TerrainPatches) and the previous
        /// applied_terrain file, then persists them atomically. Returns null if anything fails: the caller must abort.
        /// </summary>
        public RollbackSaveFile? SavePreCopyBackup(string appliedDreamCode, string appliedFarmName, out string error)
        {
            error = string.Empty;
            string? path = RollbackFilePath;
            if (!Context.IsWorldReady || string.IsNullOrWhiteSpace(path))
            {
                error = "World not ready or save folder unknown.";
                return null;
            }

            DreamFarmSnapshot? backup = _exporter.CaptureSnapshotForBackup();
            if (backup == null)
            {
                error = "Could not capture the current farm snapshot.";
                return null;
            }

            AppliedTerrainSaveFile? previousTerrain = _store.TryRead<AppliedTerrainSaveFile>(AppliedTerrainFilePath);
            var file = new RollbackSaveFile
            {
                Metadata = new RollbackMetadata
                {
                    CreatedAtUtc = DateTime.UtcNow.ToString("O"),
                    FarmName = DreamFarmExporter.ResolveCurrentFarmName(),
                    AppliedDreamCode = appliedDreamCode ?? string.Empty,
                    AppliedFarmName = appliedFarmName ?? string.Empty,
                    ApplyCompleted = false
                },
                Backup = backup,
                FreeDecorBackup = _freeDecor.GetAllPlacementsClone(),
                HadPreviousAppliedTerrain = previousTerrain != null,
                PreviousAppliedTerrain = previousTerrain
            };

            if (!_store.TryWrite(path, file, out error))
                return null;

            _monitor.Log($"[ValleyDreams] Pre-copy rollback backup saved ({backup.Buildings.Count} buildings, {backup.Objects.Count} objects, {backup.Furniture.Count} furniture, {backup.ShedInteriors.Count} interiors, {file.FreeDecorBackup.Count} FreeDecor).", LogLevel.Info);
            return file;
        }

        /// <summary>Persists the ledger filled during the copy (placed records, added buildings, moving chests).</summary>
        public bool UpdateLedger(RollbackSaveFile file, out string error)
        {
            error = string.Empty;
            string? path = RollbackFilePath;
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "Save folder unknown.";
                return false;
            }

            return _store.TryWrite(path, file, out error);
        }

        public bool HasRollbackForCurrentSave()
        {
            return Context.IsWorldReady && _store.Exists(RollbackFilePath);
        }

        public RollbackMetadata? GetRollbackMetadata()
        {
            if (!Context.IsWorldReady)
                return null;

            return _store.TryRead<RollbackSaveFile>(RollbackFilePath)?.Metadata;
        }

        /// <summary>
        /// Re-applies the backed-up farm through the applier in full-restore mode, restores or clears
        /// applied_terrain, and keeps every Moving Chest item the player still owns.
        /// </summary>
        public FarmCopyResult RestoreRollback()
        {
            if (_applier == null)
                return Fail("Applier not attached.");

            if (!Context.IsWorldReady)
                return Fail(_helper.Translation.Get("copy.hud.not_ready"));

            RollbackSaveFile? file = _store.TryRead<RollbackSaveFile>(RollbackFilePath);
            if (file?.Backup == null)
                return Fail(_helper.Translation.Get("copy.hud.no_rollback"));

            FarmCopyResult result = _applier.RestoreFromBackup(file);
            if (result.Success)
            {
                // A rollback is single-use: deleting it prevents restoring twice (which would duplicate items)
                _store.Delete(RollbackFilePath);
                result.RollbackSaved = false;
            }

            return result;
        }

        /// <summary>
        /// v1.3.1 (A3): the player keeps the copied design for good. Deletes the pre-copy backup (and its .bak/.tmp)
        /// so a new copy can be applied. Moving Chests, applied terrain and the farm itself are never touched.
        /// </summary>
        public bool DiscardRollback(out string message)
        {
            if (!Context.IsWorldReady)
            {
                message = _helper.Translation.Get("copy.hud.not_ready");
                return false;
            }

            if (!Context.IsMainPlayer)
            {
                message = _helper.Translation.Get("copy.hud.not_host");
                return false;
            }

            string? path = RollbackFilePath;
            if (string.IsNullOrWhiteSpace(path) || !_store.Exists(path))
            {
                message = _helper.Translation.Get("copy.hud.no_rollback");
                return false;
            }

            _store.Delete(path);
            if (_store.Exists(path))
            {
                message = _helper.Translation.Get("copy.hud.rollback_discard_failed");
                return false;
            }

            _monitor.Log("[ValleyDreams] Pre-copy rollback backup discarded by the player (current design kept).", LogLevel.Info);
            message = _helper.Translation.Get("copy.hud.rollback_discarded");
            return true;
        }

        private static FarmCopyResult Fail(string message)
        {
            return new FarmCopyResult { Success = false, SummaryMessage = message };
        }
    }
}
