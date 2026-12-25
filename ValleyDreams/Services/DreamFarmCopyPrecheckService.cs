using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Buildings;
using StardewValley.GameData.FloorsAndPaths;
using StardewValley.GameData.WildTrees;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.TokenizableStrings;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    /// <summary>
    /// Read-only analysis before a Safe Farm Copy: permission, host, farm type, mods, protected content
    /// and the grouped Bill of Materials (reused by the Ghost Blueprint mode in Part 2).
    /// </summary>
    public sealed class DreamFarmCopyPrecheckService
    {
        public const int FreeDecorGoldPerItem = 25;
        public const string BuildingIdPrefix = "Building:";
        public const string WildTreeIdPrefix = "WildTree:";
        private const string UnknownModId = "Unknown";

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;

        public DreamFarmCopyPrecheckService(IModHelper helper, IMonitor monitor)
        {
            _helper = helper;
            _monitor = monitor;
        }

        public FarmCopyPrecheckReport Analyze(DreamFarmSnapshot snapshot, FarmCopyOptions options, bool requesterOwnsDream = false)
        {
            var report = new FarmCopyPrecheckReport
            {
                DreamCode = snapshot.DreamCode ?? string.Empty,
                FarmName = snapshot.FarmName ?? string.Empty,
                CreatorAllowsCopy = snapshot.AllowFarmCopy || requesterOwnsDream,
                IsHostPlayer = Context.IsMainPlayer,
                // v1.3.1 (M11): an old snapshot without FarmTypeId is "unknown", never assumed to be Standard ("0")
                SourceFarmType = FarmTypeNames.Normalize(snapshot.FarmTypeId),
                TargetFarmType = Context.IsWorldReady ? Game1.GetFarmTypeID() : string.Empty
            };

            // 1. Permission and Co-op host
            if (!report.CreatorAllowsCopy)
                report.Warnings.Add(T("copy.warn.creator_denied"));
            if (!report.IsHostPlayer)
                report.Warnings.Add(T("copy.warn.farmhand"));

            // 2. Farm type gate: exteriors only on the same map, interiors always allowed if the option is on
            bool sourceKnown = FarmTypeNames.IsKnown(report.SourceFarmType);
            report.SameFarmType = sourceKnown && string.Equals(report.SourceFarmType, report.TargetFarmType, StringComparison.OrdinalIgnoreCase);
            report.CanCopyExterior = report.SameFarmType;
            report.CanCopyInteriors = report.SameFarmType || options.AllowCrossFarmInteriorOnly || !sourceKnown;
            if (!sourceKnown)
            {
                // Old snapshot that never recorded its map: exteriors could land on a different layout, interiors are safe
                report.Warnings.Add(T("copy.warn.unknown_farm_type"));
            }
            else if (!report.SameFarmType)
            {
                report.Warnings.Add(T("copy.warn.different_farm_type", new
                {
                    source = DescribeFarmType(report.SourceFarmType),
                    target = DescribeFarmType(report.TargetFarmType)
                }));
            }

            try
            {
                // 5. Bill of Materials (only layers that will really be applied)
                bool exterior = report.CanCopyExterior;
                bool interiors = report.CanCopyInteriors;
                report.MaterialsList = BuildMaterialsList(snapshot, options, exterior, interiors);

                // 3. Mods report + missing item count
                report.MissingModItemCount = report.MaterialsList.Where(m => m.IsMissingModItem).Sum(m => m.RequiredCount);
                report.ModsReport = BuildModsReport(snapshot, report.MaterialsList);
                if (report.MissingModItemCount > 0)
                    report.Warnings.Add(T("copy.warn.missing_mods", new { count = report.MissingModItemCount }));

                // 4. Protected content on the live farm
                if (Context.IsWorldReady && Game1.getFarm() is Farm farm)
                {
                    report.ExistingAnimalsBuildingsCount = CountBuildingsWithLivingOccupants(farm);
                    report.ProtectedChestsOrMachinesCount = CountContainersToEvacuate(
                        farm,
                        includeFarm: exterior && options.CopyExteriorDecorAndFences,
                        includeHouse: interiors && options.CopyFarmHouseInterior,
                        includeSheds: interiors && options.CopyShedInteriors);
                }

                if (report.ExistingAnimalsBuildingsCount > 0)
                    report.Warnings.Add(T("copy.warn.animals_protected", new { count = report.ExistingAnimalsBuildingsCount }));
                if (report.ProtectedChestsOrMachinesCount > 0)
                    report.Warnings.Add(T("copy.warn.chests_evacuated", new { count = report.ProtectedChestsOrMachinesCount }));
                if (!options.IncludeEndgameBuildings && exterior && options.CopyBuildings &&
                    snapshot.Buildings.Any(b => FarmCopySafetyRules.IsEndgameBuildingType(b.BuildingType)))
                {
                    report.Warnings.Add(T("copy.warn.endgame_skipped"));
                }

                report.EstimatedGoldCost = EstimateGoldCost(report.MaterialsList);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Copy precheck partial failure: {ex}", LogLevel.Warn);
                report.Warnings.Add(T("copy.warn.analysis_partial"));
            }

            return report;
        }

        /// <summary>Plain text (no emoji, no bitmap-unsafe glyphs) ready to paste on Nexus Mods.</summary>
        public string BuildMissingModsClipboardText(FarmCopyPrecheckReport report)
        {
            var sb = new StringBuilder();
            sb.AppendLine(T("copy.clipboard.header", new { code = report.DreamCode, farm = report.FarmName }));

            List<ModCompatibilityEntry> missingMods = report.ModsReport.Where(m => !m.IsInstalled).ToList();
            if (missingMods.Count == 0 && report.MissingModItemCount == 0)
            {
                sb.AppendLine(T("copy.clipboard.none_missing"));
                return SanitizePlain(sb.ToString());
            }

            sb.AppendLine(T("copy.clipboard.mods_title"));
            foreach (ModCompatibilityEntry mod in missingMods)
                sb.AppendLine(T("copy.clipboard.mod_line", new { name = mod.ModName, id = mod.ModId, count = mod.AffectedItemCount }));

            List<MaterialRequirementEntry> missingItems = report.MaterialsList.Where(m => m.IsMissingModItem).ToList();
            if (missingItems.Count > 0)
            {
                sb.AppendLine(T("copy.clipboard.items_title"));
                foreach (MaterialRequirementEntry item in missingItems)
                    sb.AppendLine(T("copy.clipboard.item_line", new { id = item.QualifiedItemId, count = item.RequiredCount }));
            }

            return SanitizePlain(sb.ToString());
        }

        // ------------------------------------------------------------------
        // Bill of Materials
        // ------------------------------------------------------------------

        public List<MaterialRequirementEntry> BuildMaterialsList(DreamFarmSnapshot snapshot, FarmCopyOptions options, bool exterior, bool interiors)
        {
            var map = new Dictionary<string, MaterialRequirementEntry>(StringComparer.OrdinalIgnoreCase);

            void Add(string? qid, string category, int count = 1)
            {
                if (string.IsNullOrWhiteSpace(qid) || count <= 0)
                    return;

                string key = category + "|" + qid;
                if (!map.TryGetValue(key, out MaterialRequirementEntry? entry))
                {
                    entry = new MaterialRequirementEntry
                    {
                        QualifiedItemId = qid,
                        Category = category
                    };
                    map[key] = entry;
                }

                entry.RequiredCount += count;
            }

            if (exterior)
            {
                if (options.CopyBuildings)
                {
                    foreach (DreamBuilding b in snapshot.Buildings)
                    {
                        if (FarmCopySafetyRules.IsVitalBuildingType(b.BuildingType))
                            continue;
                        if (!options.IncludeEndgameBuildings && FarmCopySafetyRules.IsEndgameBuildingType(b.BuildingType))
                            continue;
                        Add(BuildingIdPrefix + b.BuildingType, MaterialCategories.Building);
                    }
                }

                if (options.CopyFlooring)
                {
                    foreach (DreamFlooring fl in snapshot.Flooring)
                        Add(ResolveFlooringItemId(fl.WhichFloor), MaterialCategories.Flooring);
                }

                if (options.CopyTreesAndGrass)
                {
                    foreach (DreamTree t in snapshot.Trees)
                        Add(ResolveWildTreeSeedId(t.TreeType), MaterialCategories.Tree);
                    foreach (DreamFruitTree ft in snapshot.FruitTrees)
                        Add(QualifyObjectId(ft.TreeId), MaterialCategories.Tree);
                }

                if (options.CopyExteriorDecorAndFences)
                {
                    foreach (DreamObject o in snapshot.Objects)
                        Add(o.QualifiedItemId, ClassifyObject(o));
                    foreach (DreamFurniture f in snapshot.Furniture)
                        Add(f.QualifiedItemId, MaterialCategories.Furniture);
                }

                if (options.CopyFreeDecor)
                {
                    foreach (FreeDecorPlacement fd in snapshot.FreeDecor)
                        Add(fd.QualifiedItemId, MaterialCategories.FreeDecor);
                }
            }

            if (interiors)
            {
                if (options.CopyFarmHouseInterior && snapshot.HouseInterior != null)
                {
                    // v1.3.2 (B8): only count wallpapers/floors for rooms available at the player's current FarmHouse upgrade level.
                    FarmHouse? home = Context.IsWorldReady ? Utility.getHomeOfFarmer(Game1.player) : null;
                    AddInterior(snapshot.HouseInterior, options, Add, home);
                }

                if (options.CopyShedInteriors)
                {
                    foreach (DreamInteriorSnapshot shed in snapshot.ShedInteriors)
                    {
                        if (IsShedInterior(shed))
                            AddInterior(shed, options, Add, targetLocation: null);
                    }
                }
            }

            Dictionary<string, int> owned = Context.IsWorldReady ? CountOwnedOrPlaced() : new Dictionary<string, int>();
            foreach (MaterialRequirementEntry entry in map.Values)
            {
                ResolveDisplay(entry);
                entry.OwnedOrPlacedCount = owned.TryGetValue(entry.QualifiedItemId, out int c) ? c : 0;
            }

            return map.Values
                .OrderBy(e => CategoryOrder(e.Category))
                .ThenByDescending(e => e.RequiredCount)
                .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void AddInterior(DreamInteriorSnapshot interior, FarmCopyOptions options, Action<string?, string, int> add, DecoratableLocation? targetLocation)
        {
            foreach (KeyValuePair<string, string> wp in interior.Wallpapers)
            {
                if (targetLocation != null && !targetLocation.appliedWallpaper.ContainsKey(wp.Key))
                    continue;
                add("(WP)" + wp.Value, MaterialCategories.WallpaperFloor, 1);
            }
            foreach (KeyValuePair<string, string> fl in interior.Floors)
            {
                if (targetLocation != null && !targetLocation.appliedFloor.ContainsKey(fl.Key))
                    continue;
                add("(FL)" + fl.Value, MaterialCategories.WallpaperFloor, 1);
            }
            foreach (DreamFurniture f in interior.Furniture)
                add(f.QualifiedItemId, MaterialCategories.Furniture, 1);
            foreach (DreamObject o in interior.Objects)
                add(o.QualifiedItemId, ClassifyObject(o), 1);
            foreach (DreamFlooring fl in interior.Flooring)
                add(ResolveFlooringItemId(fl.WhichFloor), MaterialCategories.Flooring, 1);
            if (options.CopyFreeDecor)
            {
                foreach (FreeDecorPlacement fd in interior.FreeDecor)
                    add(fd.QualifiedItemId, MaterialCategories.FreeDecor, 1);
            }
        }

        public static bool IsShedInterior(DreamInteriorSnapshot interior)
        {
            return interior.InteriorKey.StartsWith("Shed", StringComparison.OrdinalIgnoreCase);
        }

        public static string ClassifyObject(DreamObject o)
        {
            return o.QualifiedItemId.StartsWith("(F)", StringComparison.OrdinalIgnoreCase)
                ? MaterialCategories.Furniture
                : MaterialCategories.Craftable;
        }

        private static int CategoryOrder(string category) => category switch
        {
            MaterialCategories.Building => 0,
            MaterialCategories.Flooring => 1,
            MaterialCategories.Craftable => 2,
            MaterialCategories.Furniture => 3,
            MaterialCategories.Tree => 4,
            MaterialCategories.WallpaperFloor => 5,
            _ => 6
        };

        private void ResolveDisplay(MaterialRequirementEntry entry)
        {
            string qid = entry.QualifiedItemId;
            if (qid.StartsWith(BuildingIdPrefix, StringComparison.Ordinal))
            {
                string type = qid.Substring(BuildingIdPrefix.Length);
                bool exists = Game1.buildingData != null && Game1.buildingData.TryGetValue(type, out BuildingData? data) && data != null;
                entry.IsMissingModItem = !exists;
                entry.DisplayName = exists ? ParseTokenized(Game1.buildingData![type].Name, type) : ReadableId(type);
                entry.SourceModId = exists ? string.Empty : GuessSourceModId(type);
                return;
            }

            if (qid.StartsWith(WildTreeIdPrefix, StringComparison.Ordinal))
            {
                entry.IsMissingModItem = true;
                string treeId = qid.Substring(WildTreeIdPrefix.Length);
                entry.DisplayName = ReadableId(treeId);
                entry.SourceModId = GuessSourceModId(treeId);
                return;
            }

            bool itemExists = ItemRegistry.Exists(qid);
            entry.IsMissingModItem = !itemExists;
            ParsedItemData? parsed = itemExists ? ItemRegistry.GetData(qid) : null;
            entry.DisplayName = parsed?.DisplayName ?? ReadableId(qid);
            entry.SourceModId = itemExists ? string.Empty : GuessSourceModId(qid);
        }

        /// <summary>Counts items in the host inventory plus objects/furniture/flooring/buildings already on the farm and house.</summary>
        private static Dictionary<string, int> CountOwnedOrPlaced()
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void Bump(string? qid, int n = 1)
            {
                if (string.IsNullOrWhiteSpace(qid) || n <= 0)
                    return;
                counts[qid] = counts.TryGetValue(qid, out int c) ? c + n : n;
            }

            if (Game1.player?.Items != null)
            {
                foreach (Item? item in Game1.player.Items)
                    Bump(item?.QualifiedItemId, item?.Stack ?? 0);
            }

            if (Game1.getFarm() is not Farm farm)
                return counts;

            foreach (Building b in farm.buildings)
                Bump(BuildingIdPrefix + b.buildingType.Value);

            foreach (GameLocation loc in FarmCopySafetyRules.EnumerateCopyTargetLocations(farm, true, true, true))
            {
                foreach (StardewValley.Object obj in loc.objects.Values)
                    Bump(obj?.QualifiedItemId);
                foreach (Furniture furn in loc.furniture)
                    Bump(furn?.QualifiedItemId);
                foreach (TerrainFeature tf in loc.terrainFeatures.Values)
                {
                    if (tf is Flooring flooring)
                        Bump(ResolveFlooringItemId(flooring.whichFloor.Value));
                    else if (tf is FruitTree fruitTree)
                        Bump(QualifyObjectId(fruitTree.treeId.Value));
                    else if (tf is Tree tree)
                        Bump(ResolveWildTreeSeedId(tree.treeType.Value));
                }
            }

            return counts;
        }

        // ------------------------------------------------------------------
        // Mods
        // ------------------------------------------------------------------

        private List<ModCompatibilityEntry> BuildModsReport(DreamFarmSnapshot snapshot, List<MaterialRequirementEntry> materials)
        {
            var result = new Dictionary<string, ModCompatibilityEntry>(StringComparer.OrdinalIgnoreCase);

            ModCompatibilityEntry GetOrAdd(string label)
            {
                if (result.TryGetValue(label, out ModCompatibilityEntry? existing))
                    return existing;

                IModInfo? mod = FindInstalledMod(label);
                var entry = new ModCompatibilityEntry
                {
                    ModId = mod?.Manifest.UniqueID ?? label,
                    ModName = mod?.Manifest.Name ?? label,
                    IsInstalled = mod != null
                };
                result[label] = entry;
                return entry;
            }

            foreach (string label in snapshot.DetectedMods)
            {
                if (!string.IsNullOrWhiteSpace(label))
                    GetOrAdd(label.Trim());
            }

            foreach (MaterialRequirementEntry item in materials)
            {
                if (!item.IsMissingModItem)
                    continue;

                string modId = string.IsNullOrWhiteSpace(item.SourceModId) ? UnknownModId : item.SourceModId;
                ModCompatibilityEntry entry = GetOrAdd(modId);
                entry.AffectedItemCount += item.RequiredCount;
            }

            return result.Values
                .OrderBy(e => e.IsInstalled)
                .ThenByDescending(e => e.AffectedItemCount)
                .ThenBy(e => e.ModName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private IModInfo? FindInstalledMod(string label)
        {
            if (string.IsNullOrWhiteSpace(label) || string.Equals(label, UnknownModId, StringComparison.OrdinalIgnoreCase))
                return null;

            IModInfo? byId = _helper.ModRegistry.Get(label);
            if (byId != null)
                return byId;

            foreach (IModInfo mod in _helper.ModRegistry.GetAll())
            {
                if (string.Equals(mod.Manifest.Name, label, StringComparison.OrdinalIgnoreCase))
                    return mod;
            }

            return null;
        }

        /// <summary>v1.4.2: "Author.ModName_Fir_Tree" of a mod that is not installed has no name to show: "Fir Tree" says more than its id.</summary>
        private static string ReadableId(string rawId)
        {
            string id = StripQualifier(rawId);
            int modEnd = id.LastIndexOf('.');
            int nameStart = id.IndexOf('_', modEnd + 1);
            string name = modEnd >= 0 && nameStart > 0 && nameStart < id.Length - 1 ? id[(nameStart + 1)..] : id;
            return name.Replace('_', ' ').Replace('.', ' ').Trim();
        }

        /// <summary>Content Patcher convention: Author.ModName_ItemId. Falls back to installed UniqueID prefixes.</summary>
        private string GuessSourceModId(string rawId)
        {
            string stripped = StripQualifier(rawId);
            foreach (IModInfo mod in _helper.ModRegistry.GetAll())
            {
                string uid = mod.Manifest.UniqueID;
                if (!string.IsNullOrWhiteSpace(uid) &&
                    (stripped.StartsWith(uid + "_", StringComparison.OrdinalIgnoreCase) ||
                     stripped.StartsWith(uid + ".", StringComparison.OrdinalIgnoreCase)))
                {
                    return uid;
                }
            }

            int underscore = stripped.IndexOf('_');
            if (underscore > 3)
            {
                string prefix = stripped.Substring(0, underscore);
                if (prefix.Contains('.'))
                    return prefix;
            }

            return UnknownModId;
        }

        // ------------------------------------------------------------------
        // Live farm counters
        // ------------------------------------------------------------------

        public static int CountBuildingsWithLivingOccupants(Farm farm)
        {
            int count = 0;
            foreach (Building b in farm.buildings)
            {
                if (FarmCopySafetyRules.HasLivingOccupants(b))
                    count++;
            }

            return count;
        }

        public static int CountContainersToEvacuate(Farm farm, bool includeFarm, bool includeHouse, bool includeSheds)
        {
            int count = 0;
            foreach (GameLocation loc in FarmCopySafetyRules.EnumerateCopyTargetLocations(farm, includeFarm, includeHouse, includeSheds))
            {
                foreach (StardewValley.Object obj in loc.objects.Values)
                {
                    if (FarmCopySafetyRules.HoldsPlayerItems(obj) || FarmCopySafetyRules.IsInProgressMachine(obj))
                        count++;
                }

                foreach (Furniture furn in loc.furniture)
                {
                    if (FarmCopySafetyRules.HoldsPlayerItems(furn))
                        count++;
                }
            }

            return count;
        }

        // ------------------------------------------------------------------
        // Gold estimate
        // ------------------------------------------------------------------

        public static int EstimateGoldCost(IEnumerable<MaterialRequirementEntry> materials)
        {
            long total = 0;
            foreach (MaterialRequirementEntry m in materials)
            {
                if (m.IsMissingModItem || m.RequiredCount <= 0)
                    continue;

                total += (long)EstimateUnitPrice(m) * m.RequiredCount;
                if (total >= int.MaxValue)
                    return int.MaxValue;
            }

            return (int)Math.Max(0, total);
        }

        private static int EstimateUnitPrice(MaterialRequirementEntry m)
        {
            try
            {
                if (m.Category == MaterialCategories.FreeDecor)
                    return FreeDecorGoldPerItem;

                if (m.QualifiedItemId.StartsWith(BuildingIdPrefix, StringComparison.Ordinal))
                {
                    string type = m.QualifiedItemId.Substring(BuildingIdPrefix.Length);
                    if (Game1.buildingData == null || !Game1.buildingData.TryGetValue(type, out BuildingData? data) || data == null)
                        return 0;

                    long cost = Math.Max(0, data.BuildCost);
                    if (data.BuildMaterials != null)
                    {
                        foreach (BuildingMaterial mat in data.BuildMaterials)
                        {
                            if (mat == null || string.IsNullOrWhiteSpace(mat.ItemId))
                                continue;
                            Item? matItem = ItemRegistry.Create(mat.ItemId, allowNull: true);
                            if (matItem != null)
                                cost += (long)Math.Max(0, matItem.salePrice()) * Math.Max(0, mat.Amount);
                        }
                    }

                    return (int)Math.Min(int.MaxValue, cost);
                }

                Item? item = ItemRegistry.Create(m.QualifiedItemId, allowNull: true);
                return item == null ? 0 : Math.Max(0, item.salePrice());
            }
            catch (Exception)
            {
                // Price lookup is best-effort; unpriced items count as free in the estimate
                return 0;
            }
        }

        // ------------------------------------------------------------------
        // Id helpers (shared with the applier)
        // ------------------------------------------------------------------

        public static string? ResolveFlooringItemId(string? whichFloor)
        {
            if (string.IsNullOrWhiteSpace(whichFloor))
                return null;

            if (Game1.floorPathData != null &&
                Game1.floorPathData.TryGetValue(whichFloor, out FloorPathData? data) &&
                data != null &&
                !string.IsNullOrWhiteSpace(data.ItemId))
            {
                return ItemRegistry.QualifyItemId(data.ItemId) ?? data.ItemId;
            }

            return "Floor:" + whichFloor;
        }

        public static string ResolveWildTreeSeedId(string? treeType)
        {
            string type = string.IsNullOrWhiteSpace(treeType) ? "1" : treeType;
            try
            {
                Dictionary<string, WildTreeData>? all = Tree.GetWildTreeDataDictionary();
                if (all != null && all.TryGetValue(type, out WildTreeData? data) && data != null && !string.IsNullOrWhiteSpace(data.SeedItemId))
                    return ItemRegistry.QualifyItemId(data.SeedItemId) ?? data.SeedItemId;
            }
            catch (Exception)
            {
                // Unknown wild tree data: reported as a WildTree id below
                return WildTreeIdPrefix + type;
            }

            return WildTreeIdPrefix + type;
        }

        public static string? QualifyObjectId(string? rawId)
        {
            if (string.IsNullOrWhiteSpace(rawId))
                return null;

            return ItemRegistry.QualifyItemId(rawId) ?? ("(O)" + rawId);
        }

        private static string StripQualifier(string id)
        {
            string trimmed = id.Trim();
            int close = trimmed.IndexOf(')');
            if (trimmed.StartsWith("(", StringComparison.Ordinal) && close > 0 && close + 1 < trimmed.Length)
                return trimmed.Substring(close + 1);
            return trimmed;
        }

        private static string ParseTokenized(string? raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;

            string parsed = TokenParser.ParseText(raw);
            return string.IsNullOrWhiteSpace(parsed) ? fallback : parsed;
        }

        private string DescribeFarmType(string farmTypeId)
        {
            return string.IsNullOrWhiteSpace(farmTypeId) ? "?" : FarmTypeNames.Localize(_helper.Translation, farmTypeId);
        }

        /// <summary>Removes glyphs the bitmap font cannot draw (and that the clipboard text should never carry).</summary>
        public static string SanitizePlain(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                switch (ch)
                {
                    case '—':
                    case '–':
                        sb.Append('-');
                        break;
                    case '…':
                        sb.Append("...");
                        break;
                    case '·':
                        sb.Append('-');
                        break;
                    case '“':
                    case '”':
                        sb.Append('"');
                        break;
                    case '‘':
                    case '’':
                        sb.Append('\'');
                        break;
                    case '@':
                    case '<':
                    case '>':
                        break;
                    default:
                        if (!char.IsSurrogate(ch))
                            sb.Append(ch);
                        break;
                }
            }

            return sb.ToString();
        }

        private string T(string key, object? tokens = null)
        {
            return _helper.Translation.Get(key, tokens).ToString();
        }
    }
}
