using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    public sealed class DreamCommunityMeta
    {
        public int VisitsCount { get; set; }
        public int HeartsCount { get; set; }
        public int WeeklyVotes { get; set; }
        public int WeeklyRank { get; set; }
        public int WeeklyWins { get; set; }
        public bool IsMayorPick { get; set; }
        public double TrendScore { get; set; }
        public int KudosCozy { get; set; }
        public int KudosInterior { get; set; }
        public int KudosCreative { get; set; }
        public int KudosDetail { get; set; }
        public bool MyHearted { get; set; }
        public bool MyVoted { get; set; }
        public string MyKudos { get; set; } = string.Empty;

        public int TotalKudos => KudosCozy + KudosInterior + KudosCreative + KudosDetail;

        public bool HasAnyCommunityActivity =>
            VisitsCount > 0 || HeartsCount > 0 || WeeklyVotes > 0 || WeeklyRank > 0 ||
            WeeklyWins > 0 || IsMayorPick || TotalKudos > 0 || MyHearted || MyVoted ||
            !string.IsNullOrWhiteSpace(MyKudos);

        public DreamCommunityMeta Clone() => new()
        {
            VisitsCount = VisitsCount,
            HeartsCount = HeartsCount,
            WeeklyVotes = WeeklyVotes,
            WeeklyRank = WeeklyRank,
            WeeklyWins = WeeklyWins,
            IsMayorPick = IsMayorPick,
            TrendScore = TrendScore,
            KudosCozy = KudosCozy,
            KudosInterior = KudosInterior,
            KudosCreative = KudosCreative,
            KudosDetail = KudosDetail,
            MyHearted = MyHearted,
            MyVoted = MyVoted,
            MyKudos = MyKudos ?? string.Empty
        };

        public void CopyFrom(DreamCommunityMeta? other)
        {
            if (other == null)
                return;

            VisitsCount = other.VisitsCount;
            HeartsCount = other.HeartsCount;
            WeeklyVotes = other.WeeklyVotes;
            WeeklyRank = other.WeeklyRank;
            WeeklyWins = other.WeeklyWins;
            IsMayorPick = other.IsMayorPick;
            TrendScore = other.TrendScore;
            KudosCozy = other.KudosCozy;
            KudosInterior = other.KudosInterior;
            KudosCreative = other.KudosCreative;
            KudosDetail = other.KudosDetail;
            MyHearted = other.MyHearted;
            MyVoted = other.MyVoted;
            MyKudos = other.MyKudos ?? string.Empty;
        }
    }

    public sealed class WeeklyWinnerRecord
    {
        public string WeekKey { get; init; } = string.Empty;
        public string DreamCode { get; init; } = string.Empty;
        public string FarmName { get; init; } = string.Empty;
        public string AuthorName { get; init; } = string.Empty;
        public int Votes { get; init; }
    }

    public sealed class CloudCatalogStub
    {
        public string DreamCode { get; init; } = string.Empty;
        public string FarmName { get; init; } = string.Empty;
        public string AuthorName { get; init; } = string.Empty;
        public string WelcomeMessage { get; init; } = string.Empty;
        public string CardThemeId { get; init; } = "parchment";
        public string CardStampId { get; init; } = "star";
        public string Season { get; init; } = "spring";
        public string UpdatedAtUtc { get; init; } = string.Empty;
        public DreamCommunityMeta Community { get; init; } = new();
    }

    public sealed class DreamCatalogEntry : IDisposable
    {
        private Texture2D? _cachedPreview;
        private bool _previewLoadAttempted;
        private bool _compatibilityComputed;
        private int _compatibilityPercent = 100;
        private int _missingItemsCount;
        private int _totalCheckedItems;

        public DreamFarmSnapshot Snapshot { get; }

        public string FolderPath { get; }

        public string? PreviewImagePath { get; }

        public string SourceLabel { get; }

        public bool IsOwnExport { get; }

        public bool IsLocalExport => IsOwnExport;

        public bool IsOwnedByPlayer { get; }

        public bool IsCloudCached { get; }

        public bool IsCloudStub { get; }

        public bool IsCloudOrigin => IsCloudCached || IsCloudStub;

        public DreamCommunityMeta Community { get; } = new();

        public DateTime ExportedAtParsedUtc { get; }

        public int BuildingsCount { get; }

        public int CropsCount { get; }

        public int TreesCount { get; }

        public int FurnitureCount { get; }

        public int ObjectsCount { get; }

        public bool HasHouseInterior => Snapshot.HouseInterior != null;

        public int ShedsCount => Snapshot.ShedInteriors?.Count ?? 0;

        public bool HasTerraformedTerrain => Snapshot.TerrainPatches is { Count: > 0 };

        public int TerraformedTileCount => Snapshot.TerrainPatches?.Count ?? 0;

        public int CompatibilityPercent
        {
            get
            {
                EnsureCompatibilityComputed();
                return _compatibilityPercent;
            }
        }

        public int MissingItemsCount
        {
            get
            {
                EnsureCompatibilityComputed();
                return _missingItemsCount;
            }
        }

        public int TotalCheckedItems
        {
            get
            {
                EnsureCompatibilityComputed();
                return _totalCheckedItems;
            }
        }

        public DreamCatalogEntry(
            DreamFarmSnapshot snapshot,
            string folderPath,
            string? previewImagePath,
            string sourceLabel,
            bool isOwnExport = false,
            bool isOwnedByPlayer = false,
            bool isCloudCached = false,
            bool isCloudStub = false)
        {
            Snapshot = snapshot;
            FolderPath = folderPath;
            PreviewImagePath = previewImagePath;
            SourceLabel = sourceLabel;
            IsOwnExport = isOwnExport;
            IsOwnedByPlayer = isOwnedByPlayer || isOwnExport;
            IsCloudCached = isCloudCached;
            IsCloudStub = isCloudStub;

            BuildingsCount = snapshot.Buildings?.Count ?? 0;
            CropsCount = snapshot.Crops?.Count ?? 0;
            TreesCount = (snapshot.Trees?.Count ?? 0) + (snapshot.FruitTrees?.Count ?? 0);

            int furnCount = snapshot.Furniture?.Count ?? 0;
            if (snapshot.HouseInterior?.Furniture != null)
                furnCount += snapshot.HouseInterior.Furniture.Count;
            if (snapshot.ShedInteriors != null)
            {
                foreach (DreamInteriorSnapshot shed in snapshot.ShedInteriors)
                    furnCount += shed.Furniture?.Count ?? 0;
            }

            FurnitureCount = furnCount;
            ObjectsCount = snapshot.Objects?.Count ?? 0;

            if (!DateTime.TryParse(
                    snapshot.ExportedAtUtc,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                    out DateTime parsed))
            {
                try
                {
                    parsed = Directory.GetLastWriteTimeUtc(folderPath);
                }
                catch
                {
                    parsed = DateTime.MinValue;
                }
            }

            ExportedAtParsedUtc = parsed;
        }

        private void EnsureCompatibilityComputed()
        {
            if (_compatibilityComputed)
                return;

            if (Game1.buildingData == null)
                return;

            int total = 0;
            int missing = 0;

            void CheckItem(string? qid)
            {
                if (string.IsNullOrWhiteSpace(qid))
                    return;
                total++;
                if (!ItemRegistry.Exists(qid))
                    missing++;
            }

            if (Snapshot.Buildings != null)
            {
                foreach (DreamBuilding b in Snapshot.Buildings)
                {
                    if (string.IsNullOrWhiteSpace(b.BuildingType))
                        continue;

                    total++;
                    if (!Game1.buildingData.ContainsKey(b.BuildingType))
                        missing++;
                }
            }

            if (Snapshot.Objects != null)
                foreach (DreamObject o in Snapshot.Objects)
                    CheckItem(o.QualifiedItemId);

            if (Snapshot.Furniture != null)
            {
                foreach (DreamFurniture f in Snapshot.Furniture)
                {
                    CheckItem(f.QualifiedItemId);
                    CheckItem(f.HeldObjectQualifiedId);
                }
            }

            if (Snapshot.FreeDecor != null)
                foreach (FreeDecorPlacement fd in Snapshot.FreeDecor)
                    CheckItem(fd.QualifiedItemId);

            void CheckInterior(DreamInteriorSnapshot? interior)
            {
                if (interior == null)
                    return;

                if (interior.Objects != null)
                    foreach (DreamObject o in interior.Objects)
                        CheckItem(o.QualifiedItemId);

                if (interior.Furniture != null)
                {
                    foreach (DreamFurniture f in interior.Furniture)
                    {
                        CheckItem(f.QualifiedItemId);
                        CheckItem(f.HeldObjectQualifiedId);
                    }
                }

                if (interior.FreeDecor != null)
                    foreach (FreeDecorPlacement fd in interior.FreeDecor)
                        CheckItem(fd.QualifiedItemId);
            }

            CheckInterior(Snapshot.HouseInterior);
            if (Snapshot.ShedInteriors != null)
                foreach (DreamInteriorSnapshot shed in Snapshot.ShedInteriors)
                    CheckInterior(shed);

            _totalCheckedItems = total;
            _missingItemsCount = missing;
            _compatibilityPercent = total <= 0
                ? 100
                : Math.Clamp((int)Math.Round(100.0 * (total - missing) / total), 0, 100);
            _compatibilityComputed = true;
        }

        public Texture2D? GetPreviewTexture(IMonitor monitor)
        {
            if (_previewLoadAttempted)
                return _cachedPreview;

            _previewLoadAttempted = true;
            if (string.IsNullOrWhiteSpace(PreviewImagePath) || !File.Exists(PreviewImagePath))
                return null;

            try
            {
                if (Game1.graphics?.GraphicsDevice == null)
                    return null;

                using FileStream stream = File.OpenRead(PreviewImagePath);
                _cachedPreview = Texture2D.FromStream(Game1.graphics.GraphicsDevice, stream);
            }
            catch (Exception ex)
            {
                monitor.Log($"Failed to load preview image '{PreviewImagePath}': {ex.Message}", LogLevel.Warn);
                _cachedPreview = null;
            }

            return _cachedPreview;
        }

        public void Dispose()
        {
            if (_cachedPreview != null && !_cachedPreview.IsDisposed)
                _cachedPreview.Dispose();

            _cachedPreview = null;
            _previewLoadAttempted = false;
        }
    }

    public sealed class DreamCatalogService : IDisposable
    {
        private const string PrefsFileName = "player_prefs.json";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        private static readonly JsonSerializerOptions WriteCacheJsonOptions = new()
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly List<DreamCatalogEntry> _entries = new();
        private readonly List<WeeklyWinnerRecord> _hallOfFame = new();
        private readonly Random _rng = new();

        public IReadOnlyList<DreamCatalogEntry> Entries => _entries;

        public IReadOnlyList<WeeklyWinnerRecord> HallOfFame => _hallOfFame;

        public string CurrentWeekKey { get; private set; } = string.Empty;

        public int RemainingWeeklyVotes { get; private set; } = 3;

        public int MaxWeeklyVotes { get; private set; } = 3;

        public string CacheRootDirectory => Path.Combine(_helper.DirectoryPath, "Cache");

        public DreamUserPrefs Prefs { get; private set; } = new();

        public int ContentPackCount { get; private set; }

        private readonly DreamAtomicDataStore _dataStore;

        private string PrefsFilePath => Path.Combine(_dataStore.DataDirectory, PrefsFileName);

        public DreamCatalogService(IModHelper helper, IMonitor monitor, DreamAtomicDataStore dataStore)
        {
            _helper = helper;
            _monitor = monitor;
            _dataStore = dataStore;
            LoadPrefs();
        }

        public void ReloadCatalog()
        {
            DisposeEntries();
            LoadPrefs();

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string builtInRoot = Path.Combine(_helper.DirectoryPath, "assets", "Dreams");
            ScanDreamsRoot(builtInRoot, "Built-in", isOwnExport: false, isCloudCached: false, seenIds, seenCodes);

            int packCount = 0;
            foreach (IContentPack pack in _helper.ContentPacks.GetOwned())
            {
                packCount++;
                string packDreamsRoot = Path.Combine(pack.DirectoryPath, "Dreams");
                ScanDreamsRoot(packDreamsRoot, $"ContentPack:{pack.Manifest.Name}", isOwnExport: false, isCloudCached: false, seenIds, seenCodes);
            }

            string exportsRoot = Path.Combine(_helper.DirectoryPath, "Exports");
            ScanDreamsRoot(exportsRoot, "My Export", isOwnExport: true, isCloudCached: false, seenIds, seenCodes);

            ScanDreamsRoot(CacheRootDirectory, "Cloud Cache", isOwnExport: false, isCloudCached: true, seenIds, seenCodes);

            ContentPackCount = packCount;
            _monitor.Log($"Loaded {_entries.Count} Dream Farm(s) across {ContentPackCount} content pack(s), local exports, and cloud cache.", LogLevel.Info);
        }

        public static bool IsStrictlyInsideCache(string cacheRoot, string candidatePath)
        {
            if (string.IsNullOrWhiteSpace(cacheRoot) || string.IsNullOrWhiteSpace(candidatePath))
                return false;

            if (candidatePath.Contains("..", StringComparison.Ordinal))
                return false;

            try
            {
                string rootFull = Path.GetFullPath(cacheRoot)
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

        public static bool HasPngMagicHeader(byte[]? data)
        {
            return data != null &&
                   data.Length >= 8 &&
                   data[0] == 0x89 &&
                   data[1] == 0x50 &&
                   data[2] == 0x4E &&
                   data[3] == 0x47 &&
                   data[4] == 0x0D &&
                   data[5] == 0x0A &&
                   data[6] == 0x1A &&
                   data[7] == 0x0A;
        }

        public static bool IsCompletePng(byte[]? data)
        {
            if (!HasPngMagicHeader(data) || data!.Length < 33)
                return false;

            // Verify standard PNG IEND chunk type + CRC trailer: 49 45 4E 44 AE 42 60 82
            int n = data.Length;
            return data[n - 8] == 0x49 &&
                   data[n - 7] == 0x45 &&
                   data[n - 6] == 0x4E &&
                   data[n - 5] == 0x44 &&
                   data[n - 4] == 0xAE &&
                   data[n - 3] == 0x42 &&
                   data[n - 2] == 0x60 &&
                   data[n - 1] == 0x82;
        }

        public OwnedDreamRecord EnsureOwnedEditToken(string dreamCode, string farmName, string authorName)
        {
            string norm = DreamCardProfile.LooksLikeDreamCode(dreamCode)
                ? DreamCardProfile.NormalizeDreamCode(dreamCode)
                : EnsureMyDreamCode();

            Prefs.OwnedDreams ??= new List<OwnedDreamRecord>();
            OwnedDreamRecord? existing = FindOwnedRecord(norm);
            if (existing == null)
            {
                existing = new OwnedDreamRecord
                {
                    DreamCode = norm,
                    EditToken = OwnedDreamRecord.GenerateSecureEditToken(),
                    FarmName = farmName,
                    AuthorName = authorName,
                    UpdatedAtUtc = DateTime.UtcNow.ToString("O")
                };
                Prefs.OwnedDreams.Add(existing);
                SavePrefs();
            }
            else if (string.IsNullOrWhiteSpace(existing.EditToken))
            {
                existing.EditToken = OwnedDreamRecord.GenerateSecureEditToken();
                existing.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
                SavePrefs();
            }

            return existing;
        }

        public void UpdateWeeklyCompetitionState(
            string? weekKey,
            int? remainingVotes,
            int? maxVotes,
            IEnumerable<WeeklyWinnerRecord>? hallOfFame = null)
        {
            if (!string.IsNullOrWhiteSpace(weekKey))
                CurrentWeekKey = weekKey.Trim();

            if (maxVotes.HasValue && maxVotes.Value > 0)
                MaxWeeklyVotes = Math.Clamp(maxVotes.Value, 1, 20);

            if (remainingVotes.HasValue)
                RemainingWeeklyVotes = Math.Clamp(remainingVotes.Value, 0, MaxWeeklyVotes);

            if (hallOfFame != null)
            {
                _hallOfFame.Clear();
                foreach (WeeklyWinnerRecord rec in hallOfFame)
                {
                    if (rec != null && !string.IsNullOrWhiteSpace(rec.FarmName))
                        _hallOfFame.Add(rec);
                }
            }
        }

        public void UpdateCommunityMeta(string? dreamCode, DreamCommunityMeta? meta)
        {
            if (string.IsNullOrWhiteSpace(dreamCode) || meta == null)
                return;

            string norm = DreamCardProfile.NormalizeDreamCode(dreamCode);
            if (string.IsNullOrWhiteSpace(norm))
                return;

            foreach (DreamCatalogEntry entry in _entries)
            {
                if (string.Equals(DreamCardProfile.NormalizeDreamCode(entry.Snapshot.DreamCode), norm, StringComparison.OrdinalIgnoreCase))
                    entry.Community.CopyFrom(meta);
            }
        }

        public DreamCatalogEntry? FindEntryByCode(string? dreamCode)
        {
            if (string.IsNullOrWhiteSpace(dreamCode))
                return null;

            string norm = DreamCardProfile.NormalizeDreamCode(dreamCode);
            if (string.IsNullOrWhiteSpace(norm))
                return null;

            foreach (DreamCatalogEntry entry in _entries)
            {
                if (string.Equals(DreamCardProfile.NormalizeDreamCode(entry.Snapshot.DreamCode), norm, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }

            return null;
        }

        public DreamCatalogEntry? UpsertCloudDream(
            DreamFarmSnapshot snapshot,
            byte[]? pngBytes,
            int maxCacheEntries = 30,
            DreamCommunityMeta? communityMeta = null)
        {
            if (snapshot == null)
                return null;

            string normCode = DreamCardProfile.LooksLikeDreamCode(snapshot.DreamCode)
                ? DreamCardProfile.NormalizeDreamCode(snapshot.DreamCode)
                : DreamCardProfile.GenerateStableDreamCode(snapshot.Id ?? snapshot.FarmName ?? "cloud");

            NormalizeSnapshot(snapshot, normCode);
            snapshot.DreamCode = normCode;
            if (string.IsNullOrWhiteSpace(snapshot.Id))
                snapshot.Id = $"cloud_{normCode.ToLowerInvariant().Replace("-", "_")}";

            string cacheRoot = CacheRootDirectory;
            string safeFolderName = normCode;
            string targetDir = Path.Combine(cacheRoot, safeFolderName);

            if (!IsStrictlyInsideCache(cacheRoot, targetDir))
            {
                _monitor.Log($"[ValleyDreams] Blocked unsafe cloud cache path for '{normCode}'.", LogLevel.Warn);
                return null;
            }

            string dreamJsonPath = Path.Combine(targetDir, "dream.json");
            string previewPath = Path.Combine(targetDir, "preview.png");

            if (!IsStrictlyInsideCache(cacheRoot, dreamJsonPath) || !IsStrictlyInsideCache(cacheRoot, previewPath))
            {
                _monitor.Log($"[ValleyDreams] Blocked unsafe cloud cache file path for '{normCode}'.", LogLevel.Warn);
                return null;
            }

            try
            {
                Directory.CreateDirectory(targetDir);
                string serialized = JsonSerializer.Serialize(snapshot, WriteCacheJsonOptions);
                File.WriteAllText(dreamJsonPath, serialized, new UTF8Encoding(false));

                string? validPreviewPath = null;
                if (HasPngMagicHeader(pngBytes))
                {
                    File.WriteAllBytes(previewPath, pngBytes!);
                    validPreviewPath = previewPath;
                }
                else if (File.Exists(previewPath))
                {
                    File.Delete(previewPath);
                }

                PruneCloudCacheIfNeeded(cacheRoot, targetDir, Math.Clamp(maxCacheEntries, 5, 200));

                // Remove stale cached/stub entries with same code (preserve local Exports & prior community metadata)
                DreamCatalogEntry? existingLocalExport = null;
                DreamCommunityMeta? preservedMeta = communityMeta?.Clone();
                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    DreamCatalogEntry existing = _entries[i];
                    if (string.Equals(existing.Snapshot.DreamCode, normCode, StringComparison.OrdinalIgnoreCase))
                    {
                        if (preservedMeta == null && existing.Community.HasAnyCommunityActivity)
                            preservedMeta = existing.Community.Clone();

                        if (existing.IsLocalExport)
                        {
                            existingLocalExport = existing;
                        }
                        else
                        {
                            existing.Dispose();
                            _entries.RemoveAt(i);
                        }
                    }
                }

                // Avoid inserting a duplicate Cloud Cache card when the player already has this farm as a local Export
                if (existingLocalExport != null)
                {
                    if (preservedMeta != null)
                        existingLocalExport.Community.CopyFrom(preservedMeta);
                    return existingLocalExport;
                }

                bool isOwned = FindOwnedRecord(normCode) != null;
                var entry = new DreamCatalogEntry(
                    snapshot,
                    targetDir,
                    validPreviewPath,
                    "Cloud Cache",
                    isOwnExport: false,
                    isOwnedByPlayer: isOwned,
                    isCloudCached: true,
                    isCloudStub: false);
                if (preservedMeta != null)
                    entry.Community.CopyFrom(preservedMeta);

                _entries.Insert(0, entry);
                return entry;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Failed to cache cloud dream '{normCode}': {ex.Message}", LogLevel.Warn);
                return null;
            }
        }

        public int SyncCloudCatalogFromServer(
            IEnumerable<CloudCatalogStub> stubs,
            string? activeTourCode,
            out int purgedStaleCount)
        {
            purgedStaleCount = 0;

            var approvedStubs = new List<CloudCatalogStub>();
            var approvedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (stubs != null)
            {
                foreach (CloudCatalogStub stub in stubs)
                {
                    if (stub == null || string.IsNullOrWhiteSpace(stub.DreamCode))
                        continue;

                    string normCode = DreamCardProfile.NormalizeDreamCode(stub.DreamCode);
                    if (string.IsNullOrWhiteSpace(normCode))
                        continue;

                    if (approvedCodes.Add(normCode))
                        approvedStubs.Add(stub);
                }
            }

            string normalizedActiveTour = string.IsNullOrWhiteSpace(activeTourCode)
                ? string.Empty
                : DreamCardProfile.NormalizeDreamCode(activeTourCode);

            string cacheRoot = CacheRootDirectory;

            // 1. Remove previous remote-only stubs AND purge cached cloud farms no longer approved on server
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                DreamCatalogEntry entry = _entries[i];
                if (entry.IsCloudStub)
                {
                    entry.Dispose();
                    _entries.RemoveAt(i);
                    continue;
                }

                if (entry.IsCloudCached && !entry.IsLocalExport)
                {
                    string entryCode = DreamCardProfile.NormalizeDreamCode(entry.Snapshot.DreamCode);
                    bool isApproved = !string.IsNullOrWhiteSpace(entryCode) && approvedCodes.Contains(entryCode);
                    bool isActiveTour = !string.IsNullOrWhiteSpace(normalizedActiveTour) &&
                                        string.Equals(entryCode, normalizedActiveTour, StringComparison.OrdinalIgnoreCase);

                    if (!isApproved && !isActiveTour)
                    {
                        entry.Dispose();
                        _entries.RemoveAt(i);
                        TryDeleteCacheDirectorySafely(cacheRoot, entry.FolderPath);
                        purgedStaleCount++;
                    }
                }
            }

            // 2. Also sweep Cache\ on disk for any leftover unapproved directories (strictly jailed to Cache\)
            try
            {
                if (Directory.Exists(cacheRoot))
                {
                    foreach (string dir in Directory.GetDirectories(cacheRoot))
                    {
                        string folderName = Path.GetFileName(dir);
                        string normFolderCode = DreamCardProfile.NormalizeDreamCode(folderName);
                        bool isApproved = !string.IsNullOrWhiteSpace(normFolderCode) && approvedCodes.Contains(normFolderCode);
                        bool isActiveTour = !string.IsNullOrWhiteSpace(normalizedActiveTour) &&
                                            string.Equals(normFolderCode, normalizedActiveTour, StringComparison.OrdinalIgnoreCase);

                        if (!isApproved && !isActiveTour && TryDeleteCacheDirectorySafely(cacheRoot, dir))
                            purgedStaleCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Cloud cache sync sweep skipped safely: {ex.Message}", LogLevel.Trace);
            }

            // 3. Merge latest approved remote stubs AND refresh community metadata on existing entries
            var existingByCode = new Dictionary<string, List<DreamCatalogEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (DreamCatalogEntry e in _entries)
            {
                if (!string.IsNullOrWhiteSpace(e.Snapshot.DreamCode))
                {
                    string ec = DreamCardProfile.NormalizeDreamCode(e.Snapshot.DreamCode);
                    if (!existingByCode.TryGetValue(ec, out List<DreamCatalogEntry>? bucket))
                    {
                        bucket = new List<DreamCatalogEntry>();
                        existingByCode[ec] = bucket;
                    }
                    bucket.Add(e);
                }
            }

            int added = 0;
            foreach (CloudCatalogStub stub in approvedStubs)
            {
                string normCode = DreamCardProfile.NormalizeDreamCode(stub.DreamCode);
                if (string.IsNullOrWhiteSpace(normCode))
                    continue;

                if (existingByCode.TryGetValue(normCode, out List<DreamCatalogEntry>? existingList))
                {
                    foreach (DreamCatalogEntry existingEntry in existingList)
                        existingEntry.Community.CopyFrom(stub.Community);
                    continue;
                }

                var snap = new DreamFarmSnapshot
                {
                    SchemaVersion = "1.0",
                    Id = $"cloud_stub_{normCode.ToLowerInvariant().Replace("-", "_")}",
                    DreamCode = normCode,
                    FarmName = string.IsNullOrWhiteSpace(stub.FarmName) ? normCode : stub.FarmName.Trim(),
                    AuthorName = string.IsNullOrWhiteSpace(stub.AuthorName) ? "Farmer" : stub.AuthorName.Trim(),
                    WelcomeMessage = stub.WelcomeMessage?.Trim() ?? string.Empty,
                    CardThemeId = DreamCardProfile.NormalizeThemeId(stub.CardThemeId),
                    CardStampId = DreamCardProfile.NormalizeStampId(stub.CardStampId),
                    Season = string.IsNullOrWhiteSpace(stub.Season) ? "spring" : stub.Season.Trim().ToLowerInvariant(),
                    ExportedAtUtc = stub.UpdatedAtUtc ?? string.Empty
                };

                bool isOwned = FindOwnedRecord(normCode) != null;
                var stubEntry = new DreamCatalogEntry(
                    snap,
                    Path.Combine(cacheRoot, normCode),
                    previewImagePath: null,
                    sourceLabel: "Cloud Catalog",
                    isOwnExport: false,
                    isOwnedByPlayer: isOwned,
                    isCloudCached: false,
                    isCloudStub: true);
                stubEntry.Community.CopyFrom(stub.Community);
                _entries.Add(stubEntry);
                existingByCode[normCode] = new List<DreamCatalogEntry> { stubEntry };
                added++;
            }

            return added;
        }

        public bool RemoveCachedCloudDream(string dreamCode, string? activeTourCode = null)
        {
            if (string.IsNullOrWhiteSpace(dreamCode))
                return false;

            string normCode = DreamCardProfile.NormalizeDreamCode(dreamCode);
            if (string.IsNullOrWhiteSpace(normCode))
                return false;

            if (!string.IsNullOrWhiteSpace(activeTourCode) &&
                string.Equals(normCode, DreamCardProfile.NormalizeDreamCode(activeTourCode), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            bool removedAny = false;
            string cacheRoot = CacheRootDirectory;

            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                DreamCatalogEntry entry = _entries[i];
                if (entry.IsLocalExport)
                    continue;

                if (string.Equals(DreamCardProfile.NormalizeDreamCode(entry.Snapshot.DreamCode), normCode, StringComparison.OrdinalIgnoreCase))
                {
                    entry.Dispose();
                    _entries.RemoveAt(i);
                    if (entry.IsCloudCached)
                        TryDeleteCacheDirectorySafely(cacheRoot, entry.FolderPath);
                    removedAny = true;
                }
            }

            string candidateDir = Path.Combine(cacheRoot, normCode);
            if (TryDeleteCacheDirectorySafely(cacheRoot, candidateDir))
                removedAny = true;

            return removedAny;
        }

        private bool TryDeleteCacheDirectorySafely(string cacheRoot, string candidateDir)
        {
            try
            {
                if (!IsStrictlyInsideCache(cacheRoot, candidateDir))
                    return false;

                if (!Directory.Exists(candidateDir))
                    return false;

                Directory.Delete(candidateDir, recursive: true);
                return true;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not purge stale cache folder '{candidateDir}': {ex.Message}", LogLevel.Trace);
                return false;
            }
        }

        private void PruneCloudCacheIfNeeded(string cacheRoot, string protectedDir, int maxEntries)
        {
            try
            {
                if (!Directory.Exists(cacheRoot))
                    return;

                string[] dirs = Directory.GetDirectories(cacheRoot);
                if (dirs.Length <= maxEntries)
                    return;

                string protectedFull = Path.GetFullPath(protectedDir);
                Array.Sort(dirs, (a, b) => Directory.GetLastWriteTimeUtc(a).CompareTo(Directory.GetLastWriteTimeUtc(b)));

                int toRemove = dirs.Length - maxEntries;
                foreach (string dir in dirs)
                {
                    if (toRemove <= 0)
                        break;

                    if (string.Equals(Path.GetFullPath(dir), protectedFull, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (IsStrictlyInsideCache(cacheRoot, dir))
                    {
                        Directory.Delete(dir, recursive: true);
                        toRemove--;
                    }
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Cloud cache pruning skipped safely: {ex.Message}", LogLevel.Trace);
            }
        }

        public List<(string ModName, bool Installed)> GetDetectedModsStatus(DreamCatalogEntry entry)
        {
            var result = new List<(string, bool)>();
            if (entry?.Snapshot?.DetectedMods == null || entry.Snapshot.DetectedMods.Count == 0)
                return result;

            var installedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (IModInfo mod in _helper.ModRegistry.GetAll())
            {
                if (!string.IsNullOrWhiteSpace(mod.Manifest.UniqueID))
                    installedNames.Add(mod.Manifest.UniqueID);
                if (!string.IsNullOrWhiteSpace(mod.Manifest.Name))
                    installedNames.Add(mod.Manifest.Name);
            }

            foreach (string modLabel in entry.Snapshot.DetectedMods)
            {
                if (string.IsNullOrWhiteSpace(modLabel))
                    continue;
                result.Add((modLabel, installedNames.Contains(modLabel)));
            }

            return result;
        }

        public static string? GetCurrentSaveKey()
        {
            if (!Context.IsWorldReady)
                return null;

            if (Game1.uniqueIDForThisGame != 0)
                return $"save_{Game1.uniqueIDForThisGame}";

            string raw = Constants.SaveFolderName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var sb = new StringBuilder();
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
            }

            return sb.Length > 0 ? $"folder_{sb}" : null;
        }

        public bool HasActiveBoundDreamForCurrentSave(out string boundCode)
        {
            boundCode = string.Empty;
            string? saveKey = GetCurrentSaveKey();
            if (string.IsNullOrWhiteSpace(saveKey) || Prefs.SaveBoundDreams == null)
                return false;

            if (Prefs.SaveBoundDreams.TryGetValue(saveKey, out string? stored) &&
                DreamCardProfile.LooksLikeDreamCode(stored))
            {
                boundCode = DreamCardProfile.NormalizeDreamCode(stored);
                return true;
            }

            return false;
        }

        public string SyncActiveSaveDreamCode()
        {
            string? saveKey = GetCurrentSaveKey();
            if (string.IsNullOrWhiteSpace(saveKey))
                return EnsureMyDreamCode();

            Prefs.SaveBoundDreams ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (HasActiveBoundDreamForCurrentSave(out string boundCode))
            {
                if (!string.Equals(Prefs.MyDreamCode, boundCode, StringComparison.OrdinalIgnoreCase))
                {
                    Prefs.MyDreamCode = boundCode;
                    SavePrefs();
                }
                return boundCode;
            }

            // Smooth upgrade migration: if current draft code is already owned by this exact farm name, bind it
            string currentFarmName = !string.IsNullOrWhiteSpace(Game1.player?.farmName?.Value)
                ? Game1.player.farmName.Value.Trim()
                : (Game1.MasterPlayer?.farmName?.Value?.Trim() ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(currentFarmName) && DreamCardProfile.LooksLikeDreamCode(Prefs.MyDreamCode))
            {
                OwnedDreamRecord? existing = FindOwnedRecord(Prefs.MyDreamCode);
                if (existing != null &&
                    string.Equals(existing.FarmName, currentFarmName, StringComparison.OrdinalIgnoreCase))
                {
                    Prefs.SaveBoundDreams[saveKey] = existing.DreamCode;
                    SavePrefs();
                    return existing.DreamCode;
                }
            }

            // Ensure current save starts with an unused draft code (not belonging to another save)
            if (!DreamCardProfile.LooksLikeDreamCode(Prefs.MyDreamCode) || IsCodeBoundToDifferentSave(Prefs.MyDreamCode, saveKey))
            {
                Prefs.MyDreamCode = DreamCardProfile.GenerateRandomDreamCode();
                SavePrefs();
            }

            return Prefs.MyDreamCode;
        }

        public string BindDreamCodeToCurrentSave(string dreamCode)
        {
            string norm = DreamCardProfile.LooksLikeDreamCode(dreamCode)
                ? DreamCardProfile.NormalizeDreamCode(dreamCode)
                : EnsureMyDreamCode();

            string? saveKey = GetCurrentSaveKey();
            if (string.IsNullOrWhiteSpace(saveKey))
                return norm;

            Prefs.SaveBoundDreams ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Enforce strict 1-farm-per-save: never replace an already-bound code while active
            if (Prefs.SaveBoundDreams.TryGetValue(saveKey, out string? existingBound) &&
                DreamCardProfile.LooksLikeDreamCode(existingBound))
            {
                string locked = DreamCardProfile.NormalizeDreamCode(existingBound);
                if (!string.Equals(Prefs.MyDreamCode, locked, StringComparison.OrdinalIgnoreCase))
                {
                    Prefs.MyDreamCode = locked;
                    SavePrefs();
                }
                return locked;
            }

            Prefs.SaveBoundDreams[saveKey] = norm;
            Prefs.MyDreamCode = norm;
            SavePrefs();
            return norm;
        }

        private bool IsCodeBoundToDifferentSave(string dreamCode, string currentSaveKey)
        {
            if (Prefs.SaveBoundDreams == null || string.IsNullOrWhiteSpace(dreamCode))
                return false;

            string norm = DreamCardProfile.NormalizeDreamCode(dreamCode);
            foreach (var kv in Prefs.SaveBoundDreams)
            {
                if (!string.Equals(kv.Key, currentSaveKey, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(DreamCardProfile.NormalizeDreamCode(kv.Value), norm, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public string EnsureMyDreamCode()
        {
            if (HasActiveBoundDreamForCurrentSave(out string boundCode))
            {
                if (!string.Equals(Prefs.MyDreamCode, boundCode, StringComparison.OrdinalIgnoreCase))
                {
                    Prefs.MyDreamCode = boundCode;
                    SavePrefs();
                }
                return boundCode;
            }

            if (!DreamCardProfile.LooksLikeDreamCode(Prefs.MyDreamCode))
            {
                Prefs.MyDreamCode = DreamCardProfile.GenerateRandomDreamCode();
                SavePrefs();
            }

            return Prefs.MyDreamCode;
        }

        /// <summary>v1.3.0: creator choice written into exported cards (Copiable vs Visit only), stored in player_prefs.json.</summary>
        public void SetMyAllowFarmCopy(bool allow)
        {
            Prefs.MyAllowFarmCopy = allow;
            SavePrefs();
        }

        public string RegenerateMyDreamCode()
        {
            // Strict 1-farm-per-save rule: block rolling a new code while this save has an active farm
            if (HasActiveBoundDreamForCurrentSave(out string boundCode))
                return boundCode;

            Prefs.MyDreamCode = DreamCardProfile.GenerateRandomDreamCode();
            SavePrefs();
            return Prefs.MyDreamCode;
        }

        public void SaveCardProfile(
            string dreamCode,
            string themeId,
            string stampId,
            List<string> tags,
            string authorName,
            string welcomeMessage,
            string? musicTrackId = null,
            string? hostArchetype = null,
            string? hostTourLine = null)
        {
            Prefs.MyDreamCode = DreamCardProfile.LooksLikeDreamCode(dreamCode)
                ? DreamCardProfile.NormalizeDreamCode(dreamCode)
                : EnsureMyDreamCode();
            Prefs.MyCardThemeId = DreamCardProfile.NormalizeThemeId(themeId);
            Prefs.MyCardStampId = DreamCardProfile.NormalizeStampId(stampId);
            Prefs.MyCardTags = DreamCardProfile.NormalizeTags(tags);
            Prefs.DefaultAuthorName = authorName?.Trim() ?? string.Empty;
            Prefs.LastWelcomeMessage = welcomeMessage?.Trim() ?? string.Empty;
            if (musicTrackId != null)
                Prefs.MyMusicTrackId = DreamMusicCatalog.NormalizeTrackId(musicTrackId);
            if (hostArchetype != null)
                Prefs.MyHostArchetype = DreamHostAppearance.NormalizeArchetype(hostArchetype);
            if (hostTourLine != null)
                Prefs.MyHostTourLine = hostTourLine.Trim();
            SavePrefs();
        }

        public OwnedDreamRecord? FindOwnedRecord(string? dreamCode)
        {
            if (string.IsNullOrWhiteSpace(dreamCode) || Prefs.OwnedDreams == null)
                return null;

            string norm = DreamCardProfile.NormalizeDreamCode(dreamCode);
            foreach (OwnedDreamRecord rec in Prefs.OwnedDreams)
            {
                if (string.Equals(rec.DreamCode, norm, StringComparison.OrdinalIgnoreCase))
                    return rec;
            }

            return null;
        }

        public OwnedDreamRecord RegisterOrUpdateOwnedDream(
            string dreamCode,
            string farmName,
            string authorName,
            string exportFolderName,
            string zipFileName)
        {
            string norm = DreamCardProfile.LooksLikeDreamCode(dreamCode)
                ? DreamCardProfile.NormalizeDreamCode(dreamCode)
                : EnsureMyDreamCode();

            Prefs.OwnedDreams ??= new List<OwnedDreamRecord>();
            OwnedDreamRecord? existing = FindOwnedRecord(norm);
            if (existing == null)
            {
                existing = new OwnedDreamRecord
                {
                    DreamCode = norm,
                    EditToken = OwnedDreamRecord.GenerateSecureEditToken()
                };
                Prefs.OwnedDreams.Add(existing);
            }
            else if (string.IsNullOrWhiteSpace(existing.EditToken))
            {
                existing.EditToken = OwnedDreamRecord.GenerateSecureEditToken();
            }

            existing.FarmName = farmName;
            existing.AuthorName = authorName;
            existing.ExportFolderName = exportFolderName;
            existing.ZipFileName = zipFileName;
            existing.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            SavePrefs();
            return existing;
        }

        public void RemoveOwnedDreamReferences(string dreamCode, IEnumerable<string>? entryIdsToClear = null)
        {
            string norm = DreamCardProfile.NormalizeDreamCode(dreamCode);
            Prefs.OwnedDreams?.RemoveAll(r => string.Equals(r.DreamCode, norm, StringComparison.OrdinalIgnoreCase));

            // Release 1-farm-per-save binding so this save can create a brand-new farm code if desired
            if (Prefs.SaveBoundDreams != null && Prefs.SaveBoundDreams.Count > 0)
            {
                var keysToRelease = new List<string>();
                foreach (var kv in Prefs.SaveBoundDreams)
                {
                    if (string.Equals(DreamCardProfile.NormalizeDreamCode(kv.Value), norm, StringComparison.OrdinalIgnoreCase))
                        keysToRelease.Add(kv.Key);
                }

                foreach (string key in keysToRelease)
                    Prefs.SaveBoundDreams.Remove(key);
            }

            if (string.Equals(DreamCardProfile.NormalizeDreamCode(Prefs.MyDreamCode), norm, StringComparison.OrdinalIgnoreCase))
            {
                Prefs.MyDreamCode = DreamCardProfile.GenerateRandomDreamCode();
            }

            Prefs.FavoriteIds.Remove(norm);
            Prefs.VisitedIds.Remove(norm);
            Prefs.PaintedIds.Remove(norm);

            if (entryIdsToClear != null)
            {
                foreach (string id in entryIdsToClear)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        Prefs.FavoriteIds.Remove(id);
                        Prefs.VisitedIds.Remove(id);
                        Prefs.PaintedIds.Remove(id);
                    }
                }
            }

            SavePrefs();
        }

        public int CountMyOwnedFarms()
        {
            int count = 0;
            foreach (DreamCatalogEntry entry in _entries)
            {
                if (entry.IsOwnedByPlayer || entry.IsLocalExport)
                    count++;
            }
            return count;
        }

        public List<DreamCatalogEntry> FindAllEntriesByDreamCode(string? rawCode)
        {
            var matches = new List<DreamCatalogEntry>();
            if (string.IsNullOrWhiteSpace(rawCode))
                return matches;

            string norm = DreamCardProfile.NormalizeDreamCode(rawCode);
            if (string.IsNullOrWhiteSpace(norm))
                return matches;

            foreach (DreamCatalogEntry entry in _entries)
            {
                if (string.Equals(entry.Snapshot.DreamCode, norm, StringComparison.OrdinalIgnoreCase))
                    matches.Add(entry);
            }

            return matches;
        }

        public void MarkSubmittedNow()
        {
            Prefs.LastSubmittedAtUtc = DateTime.UtcNow.ToString("O");
            SavePrefs();
        }

        public Texture2D? GetLatestOwnExportPreviewTexture()
        {
            DreamCatalogEntry? newest = null;
            foreach (DreamCatalogEntry entry in _entries)
            {
                if (!entry.IsOwnExport || string.IsNullOrWhiteSpace(entry.PreviewImagePath))
                    continue;

                if (newest == null || entry.ExportedAtParsedUtc > newest.ExportedAtParsedUtc)
                    newest = entry;
            }

            return newest?.GetPreviewTexture(_monitor);
        }

        public bool IsFavorite(DreamCatalogEntry? entry)
        {
            if (entry?.Snapshot == null)
                return false;

            string code = DreamCardProfile.LooksLikeDreamCode(entry.Snapshot.DreamCode)
                ? DreamCardProfile.NormalizeDreamCode(entry.Snapshot.DreamCode)
                : string.Empty;
            string id = entry.Snapshot.Id ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(code) && Prefs.FavoriteIds.Contains(code))
                return true;

            return !string.IsNullOrWhiteSpace(id) && Prefs.FavoriteIds.Contains(id);
        }

        public bool ToggleFavorite(DreamCatalogEntry? entry)
        {
            if (entry?.Snapshot == null)
                return false;

            string code = DreamCardProfile.LooksLikeDreamCode(entry.Snapshot.DreamCode)
                ? DreamCardProfile.NormalizeDreamCode(entry.Snapshot.DreamCode)
                : string.Empty;
            string id = entry.Snapshot.Id ?? string.Empty;

            bool wasFavorite = IsFavorite(entry);
            bool isNowFavorite;
            if (wasFavorite)
            {
                if (!string.IsNullOrWhiteSpace(code))
                    Prefs.FavoriteIds.Remove(code);
                if (!string.IsNullOrWhiteSpace(id))
                    Prefs.FavoriteIds.Remove(id);
                isNowFavorite = false;
            }
            else
            {
                string canonicalKey = !string.IsNullOrWhiteSpace(code) ? code : id;
                if (string.IsNullOrWhiteSpace(canonicalKey))
                    return false;

                if (!string.IsNullOrWhiteSpace(id) && !string.Equals(id, canonicalKey, StringComparison.OrdinalIgnoreCase))
                    Prefs.FavoriteIds.Remove(id);
                Prefs.FavoriteIds.Add(canonicalKey);
                isNowFavorite = true;
            }

            SavePrefs();
            return isNowFavorite;
        }

        public bool IsFavorite(string? idOrCode)
        {
            if (string.IsNullOrWhiteSpace(idOrCode))
                return false;

            if (Prefs.FavoriteIds.Contains(idOrCode))
                return true;

            if (DreamCardProfile.LooksLikeDreamCode(idOrCode))
            {
                string norm = DreamCardProfile.NormalizeDreamCode(idOrCode);
                if (!string.IsNullOrWhiteSpace(norm) && Prefs.FavoriteIds.Contains(norm))
                    return true;
            }

            DreamCatalogEntry? matched = FindEntryByIdOrCode(idOrCode);
            return matched != null && IsFavorite(matched);
        }

        public bool ToggleFavorite(string? idOrCode)
        {
            if (string.IsNullOrWhiteSpace(idOrCode))
                return false;

            DreamCatalogEntry? matched = FindEntryByIdOrCode(idOrCode);
            if (matched != null)
                return ToggleFavorite(matched);

            string canonical = DreamCardProfile.LooksLikeDreamCode(idOrCode)
                ? DreamCardProfile.NormalizeDreamCode(idOrCode)
                : idOrCode.Trim();

            bool isNowFavorite;
            if (Prefs.FavoriteIds.Contains(canonical) || Prefs.FavoriteIds.Contains(idOrCode))
            {
                Prefs.FavoriteIds.Remove(canonical);
                Prefs.FavoriteIds.Remove(idOrCode);
                isNowFavorite = false;
            }
            else
            {
                Prefs.FavoriteIds.Add(canonical);
                isNowFavorite = true;
            }

            SavePrefs();
            return isNowFavorite;
        }

        private DreamCatalogEntry? FindEntryByIdOrCode(string idOrCode)
        {
            string normCode = DreamCardProfile.LooksLikeDreamCode(idOrCode)
                ? DreamCardProfile.NormalizeDreamCode(idOrCode)
                : string.Empty;

            foreach (DreamCatalogEntry entry in _entries)
            {
                if (!string.IsNullOrWhiteSpace(normCode) &&
                    string.Equals(DreamCardProfile.NormalizeDreamCode(entry.Snapshot.DreamCode), normCode, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }

                if (string.Equals(entry.Snapshot.Id, idOrCode, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }

            return null;
        }

        public bool IsVisited(string? id)
        {
            return !string.IsNullOrWhiteSpace(id) && Prefs.VisitedIds.Contains(id);
        }

        public void MarkVisited(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return;

            if (Prefs.VisitedIds.Add(id))
                SavePrefs();
        }

        /// <summary>v2.0.0: whether the player already saw this farm being painted from beginning to end.</summary>
        public bool IsPainted(string? id)
        {
            return !string.IsNullOrWhiteSpace(id) && Prefs.PaintedIds.Contains(id);
        }

        public void MarkPainted(string? id)
        {
            if (!string.IsNullOrWhiteSpace(id) && Prefs.PaintedIds.Add(id))
                SavePrefs();
        }

        public DreamCatalogEntry? FindByDreamCode(string? rawCode)
        {
            if (string.IsNullOrWhiteSpace(rawCode))
                return null;

            string normalized = DreamCardProfile.NormalizeDreamCode(rawCode);
            if (string.IsNullOrWhiteSpace(normalized))
                return null;

            foreach (DreamCatalogEntry entry in _entries)
            {
                if (string.Equals(entry.Snapshot.DreamCode, normalized, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }

            return null;
        }

        public string? GetNextDreamId(string? currentId)
        {
            var visitable = new List<DreamCatalogEntry>();
            foreach (DreamCatalogEntry e in _entries)
            {
                if (!e.IsCloudStub)
                    visitable.Add(e);
            }

            if (visitable.Count <= 1)
                return null;

            if (string.IsNullOrWhiteSpace(currentId))
                return visitable[0].Snapshot.Id;

            int currentIdx = -1;
            for (int i = 0; i < visitable.Count; i++)
            {
                if (string.Equals(visitable[i].Snapshot.Id, currentId, StringComparison.OrdinalIgnoreCase))
                {
                    currentIdx = i;
                    break;
                }
            }

            int nextIdx = (currentIdx + 1) % visitable.Count;
            return visitable[nextIdx].Snapshot.Id;
        }

        public DreamCatalogEntry? GetRandomDream(bool preferUnvisited = true, string? excludeId = null)
        {
            if (_entries.Count == 0)
                return null;

            var candidates = new List<DreamCatalogEntry>();
            if (preferUnvisited)
            {
                foreach (DreamCatalogEntry entry in _entries)
                {
                    if (!entry.IsCloudStub &&
                        !IsVisited(entry.Snapshot.Id) &&
                        !string.Equals(entry.Snapshot.Id, excludeId, StringComparison.OrdinalIgnoreCase))
                    {
                        candidates.Add(entry);
                    }
                }
            }

            if (candidates.Count == 0)
            {
                foreach (DreamCatalogEntry entry in _entries)
                {
                    if (!entry.IsCloudStub &&
                        !string.Equals(entry.Snapshot.Id, excludeId, StringComparison.OrdinalIgnoreCase))
                        candidates.Add(entry);
                }
            }

            if (candidates.Count == 0)
            {
                foreach (DreamCatalogEntry entry in _entries)
                {
                    if (!entry.IsCloudStub)
                        return entry;
                }

                // v1.3.2 (B16): never return an undownloaded cloud stub as a ready tour; return null (or a random cloud stub via dedicated helper).
                return null;
            }

            return candidates[_rng.Next(candidates.Count)];
        }

        /// <summary>v1.3.2 (B16): picks a random undownloaded cloud stub so Surprise Me can download it on demand.</summary>
        public DreamCatalogEntry? GetRandomCloudStub(string? excludeId = null)
        {
            var stubs = new List<DreamCatalogEntry>();
            foreach (DreamCatalogEntry entry in _entries)
            {
                if (entry.IsCloudStub &&
                    !string.IsNullOrWhiteSpace(entry.Snapshot.DreamCode) &&
                    !string.Equals(entry.Snapshot.Id, excludeId, StringComparison.OrdinalIgnoreCase))
                {
                    stubs.Add(entry);
                }
            }

            return stubs.Count > 0 ? stubs[_rng.Next(stubs.Count)] : null;
        }

        public DreamCatalogEntry? FindByIdOrIndex(string? query)
        {
            if (_entries.Count == 0)
                return null;

            if (string.IsNullOrWhiteSpace(query))
                return _entries[0];

            DreamCatalogEntry? byCode = FindByDreamCode(query);
            if (byCode != null)
                return byCode;

            string trimmed = query.Trim();
            if (int.TryParse(trimmed, out int idx) && idx >= 0 && idx < _entries.Count)
                return _entries[idx];

            foreach (DreamCatalogEntry entry in _entries)
            {
                if (string.Equals(entry.Snapshot.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }

            foreach (DreamCatalogEntry entry in _entries)
            {
                if (entry.Snapshot.FarmName.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }

            return null;
        }

        private void LoadPrefs()
        {
            try
            {
                DreamUserPrefs? loaded = _dataStore.TryRead<DreamUserPrefs>(PrefsFilePath);
                if (loaded != null)
                {
                    Prefs = new DreamUserPrefs
                    {
                        FavoriteIds = new HashSet<string>(loaded.FavoriteIds ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase),
                        VisitedIds = new HashSet<string>(loaded.VisitedIds ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase),
                        PaintedIds = new HashSet<string>(loaded.PaintedIds ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase),
                        DefaultAuthorName = loaded.DefaultAuthorName ?? string.Empty,
                        LastWelcomeMessage = loaded.LastWelcomeMessage ?? string.Empty,
                        MyDreamCode = DreamCardProfile.LooksLikeDreamCode(loaded.MyDreamCode)
                            ? DreamCardProfile.NormalizeDreamCode(loaded.MyDreamCode)
                            : DreamCardProfile.GenerateRandomDreamCode(),
                        MyCardThemeId = DreamCardProfile.NormalizeThemeId(loaded.MyCardThemeId),
                        MyCardStampId = DreamCardProfile.NormalizeStampId(loaded.MyCardStampId),
                        MyCardTags = DreamCardProfile.NormalizeTags(loaded.MyCardTags),
                        MyMusicTrackId = DreamMusicCatalog.NormalizeTrackId(loaded.MyMusicTrackId),
                        MyHostArchetype = DreamHostAppearance.NormalizeArchetype(loaded.MyHostArchetype),
                        MyHostTourLine = loaded.MyHostTourLine ?? string.Empty,
                        LastSubmittedAtUtc = loaded.LastSubmittedAtUtc ?? string.Empty,
                        MyAllowFarmCopy = loaded.MyAllowFarmCopy, // v1.4.2: "visit only" was forgotten on every reload of the album
                        OwnedDreams = loaded.OwnedDreams ?? new List<OwnedDreamRecord>(),
                        SaveBoundDreams = new Dictionary<string, string>(
                            loaded.SaveBoundDreams ?? new Dictionary<string, string>(),
                            StringComparer.OrdinalIgnoreCase)
                    };
                }
                else
                {
                    Prefs = new DreamUserPrefs
                    {
                        MyDreamCode = DreamCardProfile.GenerateRandomDreamCode()
                    };
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"Could not read '{PrefsFileName}', using defaults: {ex.Message}", LogLevel.Warn);
                Prefs = new DreamUserPrefs
                {
                    MyDreamCode = DreamCardProfile.GenerateRandomDreamCode()
                };
            }
        }

        private void SavePrefs()
        {
            if (!_dataStore.TryWrite(PrefsFilePath, Prefs, out string error))
                _monitor.Log($"Could not write '{PrefsFileName}': {error}", LogLevel.Warn);
        }

        private static void NormalizeSnapshot(DreamFarmSnapshot snapshot, string fallbackFolderName)
        {
            if (string.IsNullOrWhiteSpace(snapshot.Id))
                snapshot.Id = fallbackFolderName;

            if (string.IsNullOrWhiteSpace(snapshot.FarmName))
                snapshot.FarmName = fallbackFolderName;

            if (string.IsNullOrWhiteSpace(snapshot.AuthorName))
                snapshot.AuthorName = "Farmer";

            snapshot.DreamCode = DreamCardProfile.LooksLikeDreamCode(snapshot.DreamCode)
                ? DreamCardProfile.NormalizeDreamCode(snapshot.DreamCode)
                : DreamCardProfile.GenerateStableDreamCode(snapshot.Id);
            snapshot.CardThemeId = DreamCardProfile.NormalizeThemeId(snapshot.CardThemeId);
            snapshot.CardStampId = DreamCardProfile.NormalizeStampId(snapshot.CardStampId);
            snapshot.CardTags = DreamCardProfile.NormalizeTags(snapshot.CardTags);
            snapshot.ShedInteriors ??= new List<DreamInteriorSnapshot>();
            snapshot.FreeDecor ??= new List<FreeDecorPlacement>();
            snapshot.DetectedMods ??= new List<string>();
            snapshot.MusicTrackId = DreamMusicCatalog.NormalizeTrackId(snapshot.MusicTrackId);
        }

        private void ScanDreamsRoot(
            string rootPath,
            string sourceLabel,
            bool isOwnExport,
            bool isCloudCached,
            HashSet<string> seenIds,
            HashSet<string> seenCodes)
        {
            if (!Directory.Exists(rootPath))
                return;

            string[] folders;
            try
            {
                folders = Directory.GetDirectories(rootPath);
                Array.Sort(folders, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                _monitor.Log($"Could not scan Dreams directory '{rootPath}': {ex.Message}", LogLevel.Warn);
                return;
            }

            foreach (string folder in folders)
            {
                string dreamJsonPath = Path.Combine(folder, "dream.json");
                if (!File.Exists(dreamJsonPath))
                    continue;

                try
                {
                    string rawJson = File.ReadAllText(dreamJsonPath);
                    DreamFarmSnapshot? snapshot = JsonSerializer.Deserialize<DreamFarmSnapshot>(rawJson, JsonOptions);
                    if (snapshot == null)
                        continue;

                    string folderName = Path.GetFileName(folder);
                    NormalizeSnapshot(snapshot, folderName);

                    if (isCloudCached && seenCodes.Contains(snapshot.DreamCode))
                    {
                        _monitor.Log($"Skipping cached cloud farm '{snapshot.DreamCode}' because a local export/pack with the same code exists.", LogLevel.Trace);
                        continue;
                    }

                    if (!seenIds.Add(snapshot.Id))
                    {
                        _monitor.Log($"Skipping duplicate Dream Farm ID '{snapshot.Id}' in '{folder}'.", LogLevel.Trace);
                        continue;
                    }

                    seenCodes.Add(snapshot.DreamCode);

                    string previewCandidate = Path.Combine(folder, "preview.png");
                    string? previewPath = File.Exists(previewCandidate) ? previewCandidate : null;

                    bool isOwned = isOwnExport || FindOwnedRecord(snapshot.DreamCode) != null;
                    _entries.Add(new DreamCatalogEntry(snapshot, folder, previewPath, sourceLabel, isOwnExport, isOwned, isCloudCached, isCloudStub: false));
                }
                catch (Exception ex)
                {
                    _monitor.Log($"Invalid dream.json in '{folder}': {ex.Message}", LogLevel.Warn);
                }
            }
        }

        private void DisposeEntries()
        {
            foreach (DreamCatalogEntry entry in _entries)
                entry.Dispose();

            _entries.Clear();
        }

        public void Dispose()
        {
            DisposeEntries();
        }
    }
}
