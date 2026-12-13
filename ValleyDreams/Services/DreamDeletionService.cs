using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    public sealed class DreamDeletionResult
    {
        public bool Success { get; init; }

        public string Message { get; init; } = string.Empty;
    }

    public sealed class DreamDeletionService
    {
        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly DreamCatalogService _catalog;
        private readonly DreamTourManager _tourManager;
        private readonly DreamSubmissionClient _submissionClient;

        private string ExportsRootDirectory => Path.Combine(_helper.DirectoryPath, "Exports");

        public DreamDeletionService(
            IModHelper helper,
            IMonitor monitor,
            DreamCatalogService catalog,
            DreamTourManager tourManager,
            DreamSubmissionClient submissionClient)
        {
            _helper = helper;
            _monitor = monitor;
            _catalog = catalog;
            _tourManager = tourManager;
            _submissionClient = submissionClient;
        }

        public static bool IsConfirmationMatch(string? targetDreamCode, string? enteredConfirmation)
        {
            if (string.IsNullOrWhiteSpace(targetDreamCode) || string.IsNullOrWhiteSpace(enteredConfirmation))
                return false;

            string normTarget = DreamCardProfile.NormalizeDreamCode(targetDreamCode);
            if (string.IsNullOrWhiteSpace(normTarget))
                return false;

            string normEntered = DreamCardProfile.NormalizeDreamCode(enteredConfirmation);
            if (!string.IsNullOrWhiteSpace(normEntered) &&
                string.Equals(normEntered, normTarget, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Accept exact last 4 alphanumeric digits for fast typo-free confirmation
            string compactEntered = StripNonAlphaNum(enteredConfirmation);
            string compactTarget = StripNonAlphaNum(normTarget);
            if (compactEntered.Length == 4 && compactTarget.Length >= 4)
            {
                string last4 = compactTarget.Substring(compactTarget.Length - 4);
                return string.Equals(compactEntered, last4, StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        public static bool IsStrictlyInsideExports(string exportsRoot, string candidatePath)
        {
            if (string.IsNullOrWhiteSpace(exportsRoot) || string.IsNullOrWhiteSpace(candidatePath))
                return false;

            if (candidatePath.Contains("..", StringComparison.Ordinal))
                return false;

            try
            {
                string rootFull = Path.GetFullPath(exportsRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                string targetFull = Path.GetFullPath(candidatePath);

                return targetFull.Length > rootFull.Length &&
                       targetFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public DreamDeletionResult DeleteOwnedDream(string dreamCode, string enteredConfirmationCode)
        {
            string normCode = DreamCardProfile.NormalizeDreamCode(dreamCode);
            if (string.IsNullOrWhiteSpace(normCode))
            {
                string notFound = _helper.Translation.Get("delete.not_found", new { code = dreamCode });
                return new DreamDeletionResult { Success = false, Message = notFound };
            }

            if (!IsConfirmationMatch(normCode, enteredConfirmationCode))
            {
                string mismatch = _helper.Translation.Get("delete.code_mismatch", new { code = normCode });
                return new DreamDeletionResult { Success = false, Message = mismatch };
            }

            List<DreamCatalogEntry> catalogMatches = _catalog.FindAllEntriesByDreamCode(normCode);
            OwnedDreamRecord? ownedRecord = _catalog.FindOwnedRecord(normCode);

            bool hasLocalExport = false;
            bool hasNonDeletablePackEntry = false;
            var entryIdsToClear = new List<string>();

            foreach (DreamCatalogEntry entry in catalogMatches)
            {
                if (entry.IsLocalExport)
                {
                    hasLocalExport = true;
                    entryIdsToClear.Add(entry.Snapshot.Id);
                }
                else
                {
                    hasNonDeletablePackEntry = true;
                }
            }

            if (!hasLocalExport && ownedRecord == null)
            {
                string msg = hasNonDeletablePackEntry
                    ? _helper.Translation.Get("delete.not_owned").ToString()
                    : _helper.Translation.Get("delete.not_found", new { code = normCode }).ToString();

                if (Context.IsWorldReady)
                    Game1.addHUDMessage(new HUDMessage(msg, HUDMessage.error_type));

                return new DreamDeletionResult { Success = false, Message = msg };
            }

            // If player is currently visiting this exact farm, safely return to BusStop first
            if (_tourManager.IsInAnyTourLocation &&
                string.Equals(_tourManager.ActiveEntry?.Snapshot?.DreamCode, normCode, StringComparison.OrdinalIgnoreCase))
            {
                _tourManager.LeaveTour();
            }

            string exportsRoot = ExportsRootDirectory;
            string? editToken = ownedRecord?.EditToken;

            try
            {
                // 1. Delete tracked folder & zip from OwnedDreamRecord (strictly inside Exports\)
                if (ownedRecord != null)
                {
                    if (!string.IsNullOrWhiteSpace(ownedRecord.ExportFolderName))
                        DeleteDirectorySafely(exportsRoot, Path.Combine(exportsRoot, ownedRecord.ExportFolderName));
                    if (!string.IsNullOrWhiteSpace(ownedRecord.ZipFileName))
                        DeleteFileSafely(exportsRoot, Path.Combine(exportsRoot, ownedRecord.ZipFileName));
                }

                // 2. Delete catalog-discovered local export folders & matching zips (strictly inside Exports\)
                foreach (DreamCatalogEntry entry in catalogMatches)
                {
                    if (!entry.IsLocalExport)
                        continue;

                    string folderPath = entry.FolderPath;
                    string folderName = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    DeleteDirectorySafely(exportsRoot, folderPath);
                    if (!string.IsNullOrWhiteSpace(folderName))
                        DeleteFileSafely(exportsRoot, Path.Combine(exportsRoot, folderName + ".zip"));
                }

                // 3. Sweep any remaining folders inside Exports\ whose dream.json carries this DreamCode
                if (Directory.Exists(exportsRoot))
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
                                string.Equals(DreamCardProfile.NormalizeDreamCode(codeEl.GetString()), normCode, StringComparison.OrdinalIgnoreCase))
                            {
                                string dirName = Path.GetFileName(dir);
                                DeleteDirectorySafely(exportsRoot, dir);
                                DeleteFileSafely(exportsRoot, Path.Combine(exportsRoot, dirName + ".zip"));
                            }
                        }
                        catch
                        {
                            // Skip unreadable json
                        }
                    }
                }

                // 4. Remove from OwnedDreams, FavoriteIds & VisitedIds in player_prefs.json
                _catalog.RemoveOwnedDreamReferences(normCode, entryIdsToClear);

                // 5. Trigger opt-in async Cloudflare DELETE if configured
                _submissionClient.DeleteOnlineAsync(normCode, editToken);

                string successMsg = _helper.Translation.Get("delete.success", new { code = normCode });
                if (Context.IsWorldReady)
                    Game1.addHUDMessage(new HUDMessage(successMsg, HUDMessage.achievement_type));

                _monitor.Log($"[ValleyDreams] Safely deleted owned farm '{normCode}' from Exports.", LogLevel.Info);
                return new DreamDeletionResult { Success = true, Message = successMsg };
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Failed to delete owned farm '{normCode}': {ex}", LogLevel.Error);
                string failedMsg = _helper.Translation.Get("delete.failed", new { code = normCode });
                if (Context.IsWorldReady)
                    Game1.addHUDMessage(new HUDMessage(failedMsg, HUDMessage.error_type));

                return new DreamDeletionResult { Success = false, Message = failedMsg };
            }
            finally
            {
                // v1.3.2 (B18): always reload catalog even on partial failure so no card points at a deleted folder.
                _catalog.ReloadCatalog();
            }
        }

        private void DeleteDirectorySafely(string exportsRoot, string targetDir)
        {
            if (!IsStrictlyInsideExports(exportsRoot, targetDir))
            {
                _monitor.Log($"[ValleyDreams] Blocked unsafe directory deletion outside Exports: '{targetDir}'", LogLevel.Warn);
                return;
            }

            if (Directory.Exists(targetDir))
                Directory.Delete(targetDir, recursive: true);
        }

        private void DeleteFileSafely(string exportsRoot, string targetFile)
        {
            if (!IsStrictlyInsideExports(exportsRoot, targetFile))
            {
                _monitor.Log($"[ValleyDreams] Blocked unsafe file deletion outside Exports: '{targetFile}'", LogLevel.Warn);
                return;
            }

            if (File.Exists(targetFile))
                File.Delete(targetFile);
        }

        private static string StripNonAlphaNum(string raw)
        {
            var sb = new StringBuilder();
            foreach (char c in raw.Trim().ToUpperInvariant())
            {
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
