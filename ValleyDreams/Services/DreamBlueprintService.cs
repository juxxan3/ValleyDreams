using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Buildings;
using StardewValley.GameData.FruitTrees;
using StardewValley.GameData.WildTrees;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyDreams.Config;
using ValleyDreams.Models;
using xTile.Layers;
using xTile.Tiles;

namespace ValleyDreams.Services
{
    /// <summary>
    /// Ghost Blueprint (v1.3.0 Part 2): a 100% legitimate, read-only visual guide of a Dream Farm drawn over your own
    /// farm. Nothing is placed for you; it only tracks what you already built. Usable by host and farmhands.
    /// All heavy work happens in RebuildForCurrentLocation(); the renderer only reads precomputed items.
    /// </summary>
    public sealed class DreamBlueprintService
    {
        public const int DebounceTicks = 15;
        public const float FreeDecorMatchRadiusPx = 10f;
        private static readonly float[] OpacitySteps = { 0.35f, 0.55f, 0.75f };

        private sealed class SpriteInfo
        {
            public Texture2D? Texture { get; init; }
            public Rectangle Source { get; init; }
            public string DisplayName { get; init; } = string.Empty;
            public bool Missing { get; init; }
            public int TilesWide { get; init; } = 1;
            public int TilesHigh { get; init; } = 1;
        }

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly DreamAtomicDataStore _store;
        private readonly DreamFarmCopyPrecheckService _precheck;
        private readonly FreeDecorService _freeDecor;

        private readonly List<GhostRenderItem> _currentItems = new();
        private readonly Dictionary<string, SpriteInfo> _spriteCache = new(StringComparer.OrdinalIgnoreCase);
        private List<MaterialRequirementEntry> _baseMaterials = new();
        private GhostBlueprintSaveFile? _save;
        private bool _dirty;
        private ulong _nextRebuildTick;

        public DreamBlueprintService(
            IModHelper helper,
            IMonitor monitor,
            Func<DreamConfig> getConfig,
            DreamAtomicDataStore store,
            DreamFarmCopyPrecheckService precheck,
            FreeDecorService freeDecor)
        {
            _helper = helper;
            _monitor = monitor;
            _getConfig = getConfig;
            _store = store;
            _precheck = precheck;
            _freeDecor = freeDecor;
        }

        public string? BlueprintFilePath => _store.GetSaveScopedPath("blueprint_", ".json");

        public bool IsActive => _save?.Snapshot != null;

        public bool IsVisible => _save?.IsVisible ?? false;

        public float Opacity => _save?.Opacity ?? _getConfig().BlueprintOpacity;

        public BlueprintLayerFilter ActiveFilter => _save?.ActiveFilter ?? BlueprintLayerFilter.All;

        public string DreamCode => _save?.DreamCode ?? string.Empty;

        public string FarmName => _save?.FarmName ?? string.Empty;

        public bool SameFarmType => _save?.SameFarmType ?? false;

        /// <summary>Precomputed, draw-ordered items for Game1.currentLocation (read-only for the renderer).</summary>
        public List<GhostRenderItem> CurrentItems => _currentItems;

        public bool CurrentLocationHasPlan { get; private set; }

        public BlueprintProgressSummary Summary { get; private set; } = new();

        public FarmCopyPrecheckReport? LastReport { get; private set; }

        /// <summary>Incremented after every rebuild so the HUD and menus know when to refresh their layout.</summary>
        public int CacheVersion { get; private set; }

        // ==================================================================
        // Activation and persistence
        // ==================================================================

        public bool ActivateBlueprint(DreamFarmSnapshot snapshot, out string message, FarmCopyOptions? options = null, bool requesterOwnsDream = false, string sourcePath = "")
        {
            message = string.Empty;
            if (!Context.IsWorldReady)
            {
                message = T("blueprint.msg.not_ready");
                return false;
            }

            if (!snapshot.AllowFarmCopy && !requesterOwnsDream)
            {
                message = T("blueprint.msg.creator_denied");
                return false;
            }

            FarmCopyOptions opts = options ?? new FarmCopyOptions();
            FarmCopyPrecheckReport report = _precheck.Analyze(snapshot, opts, requesterOwnsDream);
            LastReport = report;

            _save = new GhostBlueprintSaveFile
            {
                DreamCode = snapshot.DreamCode ?? string.Empty,
                FarmName = snapshot.FarmName ?? string.Empty,
                SourceFarmType = report.SourceFarmType,
                SameFarmType = report.SameFarmType,
                IsVisible = true,
                Opacity = Math.Clamp(_getConfig().BlueprintOpacity, 0.25f, 0.85f),
                ActiveFilter = BlueprintLayerFilter.All,
                IncludeEndgameBuildings = opts.IncludeEndgameBuildings,
                SnapshotCachePath = sourcePath ?? string.Empty,
                Snapshot = snapshot,
                ActivatedUtc = DateTime.UtcNow.ToString("O")
            };

            _baseMaterials = report.MaterialsList;
            if (!Persist(out string error))
            {
                message = T("blueprint.msg.save_failed", new { error });
                _save = null;
                return false;
            }

            _spriteCache.Clear();
            RebuildForCurrentLocation();
            message = report.SameFarmType
                ? T("blueprint.msg.activated", new { farm = FarmName, total = Summary.TotalItems, key = _getConfig().ToggleBlueprintKey.ToString() })
                : T("blueprint.msg.activated_interiors", new { farm = FarmName, total = Summary.TotalItems });
            return true;
        }

        public void LoadForCurrentSave()
        {
            ClearMemory();
            GhostBlueprintSaveFile? loaded = _store.TryRead<GhostBlueprintSaveFile>(BlueprintFilePath);
            if (loaded?.Snapshot == null)
                return;

            try
            {
                var opts = new FarmCopyOptions { IncludeEndgameBuildings = loaded.IncludeEndgameBuildings };
                FarmCopyPrecheckReport report = _precheck.Analyze(loaded.Snapshot, opts, requesterOwnsDream: true);
                loaded.SameFarmType = report.SameFarmType;
                loaded.Opacity = Math.Clamp(loaded.Opacity, 0.25f, 0.85f);
                LastReport = report;
                _baseMaterials = report.MaterialsList;
                _save = loaded;
                RebuildForCurrentLocation();
                _monitor.Log($"[ValleyDreams] Ghost Blueprint restored for {loaded.DreamCode} ({Summary.PlacedItems}/{Summary.TotalItems} placed).", LogLevel.Debug);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Ghost Blueprint could not be restored: {ex.Message}", LogLevel.Warn);
                ClearMemory();
            }
        }

        /// <summary>Returned to title: drop memory only, the JSON stays for the next session.</summary>
        public void ClearMemory()
        {
            _save = null;
            LastReport = null;
            _baseMaterials = new List<MaterialRequirementEntry>();
            _currentItems.Clear();
            _spriteCache.Clear();
            Summary = new BlueprintProgressSummary();
            CurrentLocationHasPlan = false;
            _dirty = false;
            CacheVersion++;
        }

        public void ClearBlueprint()
        {
            _store.Delete(BlueprintFilePath);
            ClearMemory();
            ShowHud(T("blueprint.msg.cleared"), true);
        }

        private bool Persist(out string error)
        {
            error = string.Empty;
            string? path = BlueprintFilePath;
            if (_save == null || string.IsNullOrWhiteSpace(path))
            {
                error = "Save folder unknown.";
                return false;
            }

            return _store.TryWrite(path, _save, out error);
        }

        // ==================================================================
        // Quick actions
        // ==================================================================

        public bool ToggleVisibility()
        {
            if (_save == null)
                return false;

            _save.IsVisible = !_save.IsVisible;
            PersistQuietly();
            CacheVersion++;
            return _save.IsVisible;
        }

        public BlueprintLayerFilter CycleLayerFilter()
        {
            if (_save == null)
                return BlueprintLayerFilter.All;

            int next = ((int)_save.ActiveFilter + 1) % 7;
            if (!_save.SameFarmType)
            {
                // Interiors only: Buildings, Trees and Terraforming have nothing to show
                while (next == (int)BlueprintLayerFilter.Buildings || next == (int)BlueprintLayerFilter.Trees || next == (int)BlueprintLayerFilter.Terraforming)
                    next = (next + 1) % 7;
            }

            _save.ActiveFilter = (BlueprintLayerFilter)next;
            PersistQuietly();
            CacheVersion++;
            return _save.ActiveFilter;
        }

        public float CycleOpacity()
        {
            if (_save == null)
                return _getConfig().BlueprintOpacity;

            int index = 0;
            for (int i = 0; i < OpacitySteps.Length; i++)
            {
                if (Math.Abs(OpacitySteps[i] - _save.Opacity) < 0.05f)
                {
                    index = (i + 1) % OpacitySteps.Length;
                    break;
                }
            }

            _save.Opacity = OpacitySteps[index];
            PersistQuietly();
            CacheVersion++;
            return _save.Opacity;
        }

        public void SetOpacity(float opacity)
        {
            if (_save == null)
                return;

            _save.Opacity = Math.Clamp(opacity, 0.25f, 0.85f);
            PersistQuietly();
            CacheVersion++;
        }

        private void PersistQuietly()
        {
            if (!Persist(out string error))
                _monitor.Log($"[ValleyDreams] Ghost Blueprint settings not saved: {error}", LogLevel.Warn);
        }

        // ==================================================================
        // Debounced rebuild
        // ==================================================================

        public void MarkDirty()
        {
            if (IsActive)
                _dirty = true;
        }

        public void OnUpdateTicked()
        {
            if (!_dirty || !Context.IsWorldReady)
                return;

            if (ModEntry.CurrentTick < _nextRebuildTick)
                return;

            RebuildForCurrentLocation();
        }

        /// <summary>
        /// Recomputes every target location (Farm, your FarmHouse/Cabin, Sheds): placed vs pending pieces, sprites,
        /// progress and materials. Only called when something real changed (activation, warp, day start, filter,
        /// debounced world/inventory/FreeDecor events).
        /// </summary>
        public void RebuildForCurrentLocation()
        {
            _dirty = false;
            _nextRebuildTick = ModEntry.CurrentTick + DebounceTicks;
            _currentItems.Clear();
            CurrentLocationHasPlan = false;

            DreamFarmSnapshot? snap = _save?.Snapshot;
            if (snap == null || !Context.IsWorldReady || Game1.getFarm() is not Farm farm)
            {
                Summary = new BlueprintProgressSummary();
                CacheVersion++;
                return;
            }

            try
            {
                GameLocation? current = Game1.currentLocation;
                var all = new List<GhostRenderItem>(1024);

                if (_save!.SameFarmType)
                {
                    var farmItems = new List<GhostRenderItem>();
                    BuildFarmItems(farm, snap, farmItems);
                    all.AddRange(farmItems);
                    if (ReferenceEquals(current, farm))
                        UseAsCurrent(farmItems);
                }

                FarmHouse? home = Utility.getHomeOfFarmer(Game1.player);
                if (home != null && snap.HouseInterior != null)
                {
                    var homeItems = new List<GhostRenderItem>();
                    BuildInteriorItems(home, FreeDecorService.GetEditableLocationKey(home) ?? "FarmHouse", snap.HouseInterior, homeItems);
                    all.AddRange(homeItems);
                    if (ReferenceEquals(current, home))
                        UseAsCurrent(homeItems);
                }

                foreach ((Building shed, DreamInteriorSnapshot interior) in MatchSheds(farm, snap))
                {
                    if (shed.GetIndoors() is not DecoratableLocation indoors)
                        continue;

                    var shedItems = new List<GhostRenderItem>();
                    BuildInteriorItems(indoors, $"Shed_{shed.tileX.Value}_{shed.tileY.Value}", interior, shedItems);
                    all.AddRange(shedItems);
                    if (ReferenceEquals(current, indoors))
                        UseAsCurrent(shedItems);
                }

                Summary = BuildSummary(all);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Ghost Blueprint rebuild failed safely: {ex.Message}", LogLevel.Warn);
                _currentItems.Clear();
            }

            CacheVersion++;
        }

        private void UseAsCurrent(List<GhostRenderItem> items)
        {
            CurrentLocationHasPlan = true;
            foreach (GhostRenderItem it in items)
            {
                if (it.IsRenderable)
                    _currentItems.Add(it);
            }

            // Draw order: terrain, flooring, building footprints, then everything else by depth (Y)
            _currentItems.Sort(CompareDrawOrder);
        }

        private static int CompareDrawOrder(GhostRenderItem a, GhostRenderItem b)
        {
            int ra = DrawRank(a.Category);
            int rb = DrawRank(b.Category);
            if (ra != rb)
                return ra.CompareTo(rb);
            return a.WorldBounds.Bottom.CompareTo(b.WorldBounds.Bottom);
        }

        private static int DrawRank(BlueprintLayerFilter c) => c switch
        {
            BlueprintLayerFilter.Terraforming => 0,
            BlueprintLayerFilter.Flooring => 1,
            BlueprintLayerFilter.Buildings => 2,
            _ => 3
        };

        private List<(Building Shed, DreamInteriorSnapshot Interior)> MatchSheds(Farm farm, DreamFarmSnapshot snap)
        {
            var result = new List<(Building, DreamInteriorSnapshot)>();
            var sources = new List<DreamInteriorSnapshot>();
            foreach (DreamInteriorSnapshot s in snap.ShedInteriors)
            {
                if (DreamFarmCopyPrecheckService.IsShedInterior(s))
                    sources.Add(s);
            }

            var sheds = new List<Building>();
            foreach (Building b in farm.buildings)
            {
                if (b != null && !b.isUnderConstruction(ignoreUpgrades: true) && FreeDecorService.IsShedBuilding(b))
                    sheds.Add(b);
            }

            // v1.3.2 (B9): deterministic ordering matching DreamFarmApplierService (exact tile, then Big/regular size, then tile index).
            sources.Sort(CompareShedSources);
            sheds.Sort(CompareShedBuildings);

            if (_save!.SameFarmType)
            {
                for (int i = 0; i < sheds.Count;)
                {
                    int matchIdx = -1;
                    for (int j = 0; j < sources.Count; j++)
                    {
                        if (sources[j].SourceBuildingTileX == sheds[i].tileX.Value && sources[j].SourceBuildingTileY == sheds[i].tileY.Value)
                        {
                            matchIdx = j;
                            break;
                        }
                    }

                    if (matchIdx >= 0)
                    {
                        result.Add((sheds[i], sources[matchIdx]));
                        sources.RemoveAt(matchIdx);
                        sheds.RemoveAt(i);
                    }
                    else
                    {
                        i++;
                    }
                }
            }

            // Pair remaining sheds by size first (Big Shed -> Big Shed, then regular -> regular), then fallback by index.
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantBig = pass == 0;
                for (int j = 0; j < sources.Count;)
                {
                    if (IsBigShedInterior(sources[j]) != wantBig)
                    {
                        j++;
                        continue;
                    }

                    int targetIdx = -1;
                    for (int i = 0; i < sheds.Count; i++)
                    {
                        if (IsBigShedBuilding(sheds[i]) == wantBig)
                        {
                            targetIdx = i;
                            break;
                        }
                    }

                    if (targetIdx < 0 && sheds.Count > 0)
                        targetIdx = 0;

                    if (targetIdx < 0)
                        break;

                    result.Add((sheds[targetIdx], sources[j]));
                    sheds.RemoveAt(targetIdx);
                    sources.RemoveAt(j);
                }
            }

            return result;
        }

        private static bool IsBigShedBuilding(Building b)
        {
            return (b.buildingType.Value ?? string.Empty).Contains("Big", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBigShedInterior(DreamInteriorSnapshot s)
        {
            return s.UpgradeLevel >= 1 || (s.MapPath ?? string.Empty).Contains("Shed2", StringComparison.OrdinalIgnoreCase);
        }

        private static int CompareShedBuildings(Building a, Building b)
        {
            int cmp = a.tileX.Value.CompareTo(b.tileX.Value);
            return cmp != 0 ? cmp : a.tileY.Value.CompareTo(b.tileY.Value);
        }

        private static int CompareShedSources(DreamInteriorSnapshot a, DreamInteriorSnapshot b)
        {
            int cmp = a.SourceBuildingTileX.CompareTo(b.SourceBuildingTileX);
            if (cmp != 0)
                return cmp;
            cmp = a.SourceBuildingTileY.CompareTo(b.SourceBuildingTileY);
            return cmp != 0 ? cmp : string.Compare(a.InteriorKey, b.InteriorKey, StringComparison.OrdinalIgnoreCase);
        }

        // v1.3.2 (B7): accept upgraded tiers of the same building family (Coop -> Big/Deluxe Coop, Barn -> Big/Deluxe Barn, Shed -> Big Shed).
        private static bool BuildingSatisfiesBlueprint(string? existingType, string? requiredType)
        {
            if (string.IsNullOrWhiteSpace(existingType) || string.IsNullOrWhiteSpace(requiredType))
                return false;

            if (string.Equals(existingType, requiredType, StringComparison.OrdinalIgnoreCase))
                return true;

            if (string.Equals(requiredType, "Coop", StringComparison.OrdinalIgnoreCase))
                return string.Equals(existingType, "Big Coop", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(existingType, "Deluxe Coop", StringComparison.OrdinalIgnoreCase);

            if (string.Equals(requiredType, "Big Coop", StringComparison.OrdinalIgnoreCase))
                return string.Equals(existingType, "Deluxe Coop", StringComparison.OrdinalIgnoreCase);

            if (string.Equals(requiredType, "Barn", StringComparison.OrdinalIgnoreCase))
                return string.Equals(existingType, "Big Barn", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(existingType, "Deluxe Barn", StringComparison.OrdinalIgnoreCase);

            if (string.Equals(requiredType, "Big Barn", StringComparison.OrdinalIgnoreCase))
                return string.Equals(existingType, "Deluxe Barn", StringComparison.OrdinalIgnoreCase);

            if (string.Equals(requiredType, "Shed", StringComparison.OrdinalIgnoreCase))
                return string.Equals(existingType, "Big Shed", StringComparison.OrdinalIgnoreCase);

            return false;
        }

        // ==================================================================
        // Item builders
        // ==================================================================

        private void BuildFarmItems(Farm farm, DreamFarmSnapshot snap, List<GhostRenderItem> target)
        {
            bool includeEndgame = _save!.IncludeEndgameBuildings;

            foreach (DreamBuilding b in snap.Buildings)
            {
                if (string.IsNullOrWhiteSpace(b.BuildingType) || FarmCopySafetyRules.IsVitalBuildingType(b.BuildingType))
                    continue;
                if (!includeEndgame && FarmCopySafetyRules.IsEndgameBuildingType(b.BuildingType))
                    continue;
                target.Add(BuildBuildingItem(farm, b));
            }

            foreach (DreamFlooring fl in snap.Flooring)
                target.Add(BuildFlooringItem(farm, fl, interior: false));

            foreach (DreamTree t in snap.Trees)
                target.Add(BuildTreeItem(farm, t));

            foreach (DreamFruitTree ft in snap.FruitTrees)
                target.Add(BuildFruitTreeItem(farm, ft));

            foreach (DreamObject o in snap.Objects)
            {
                if (!string.IsNullOrWhiteSpace(o.QualifiedItemId))
                    target.Add(BuildObjectItem(farm, o, interior: false));
            }

            foreach (DreamFurniture f in snap.Furniture)
                target.Add(BuildFurnitureItem(farm, f, interior: false));

            AddFreeDecorItems(farm, "Farm", snap.FreeDecor, interior: false, target);

            if (snap.TerrainPatches != null)
                AddTerrainItems(farm, snap.TerrainPatches, target);
        }

        private void BuildInteriorItems(DecoratableLocation loc, string locKey, DreamInteriorSnapshot snap, List<GhostRenderItem> target)
        {
            foreach (KeyValuePair<string, string> wp in snap.Wallpapers)
            {
                if (loc.appliedWallpaper.TryGetValue(wp.Key, out string? current))
                    target.Add(BuildSummaryOnlyItem("(WP)" + wp.Value, string.Equals(current, wp.Value, StringComparison.OrdinalIgnoreCase)));
            }

            foreach (KeyValuePair<string, string> fl in snap.Floors)
            {
                if (loc.appliedFloor.TryGetValue(fl.Key, out string? current))
                    target.Add(BuildSummaryOnlyItem("(FL)" + fl.Value, string.Equals(current, fl.Value, StringComparison.OrdinalIgnoreCase)));
            }

            foreach (DreamFlooring fl in snap.Flooring)
                target.Add(BuildFlooringItem(loc, fl, interior: true));

            foreach (DreamFurniture f in snap.Furniture)
                target.Add(BuildFurnitureItem(loc, f, interior: true));

            foreach (DreamObject o in snap.Objects)
            {
                if (!string.IsNullOrWhiteSpace(o.QualifiedItemId))
                    target.Add(BuildObjectItem(loc, o, interior: true));
            }

            AddFreeDecorItems(loc, locKey, snap.FreeDecor, interior: true, target);
        }

        private GhostRenderItem BuildSummaryOnlyItem(string qid, bool placed)
        {
            SpriteInfo sprite = GetItemSprite(qid);
            return new GhostRenderItem
            {
                Category = BlueprintLayerFilter.DecorAndFences,
                QualifiedItemId = qid,
                DisplayName = sprite.DisplayName,
                IsMissingModItem = sprite.Missing,
                IsPlaced = placed,
                IsInterior = true,
                IsRenderable = false,
                MaterialKey = MaterialCategories.WallpaperFloor + "|" + qid
            };
        }

        private GhostRenderItem BuildBuildingItem(Farm farm, DreamBuilding b)
        {
            BuildingData? data = null;
            bool exists = Game1.buildingData != null && Game1.buildingData.TryGetValue(b.BuildingType, out data) && data != null;
            int w = exists ? Math.Max(1, data!.Size.X) : 1;
            int h = exists ? Math.Max(1, data!.Size.Y) : 1;

            var item = new GhostRenderItem
            {
                Category = BlueprintLayerFilter.Buildings,
                TileX = b.TileX,
                TileY = b.TileY,
                WidthTiles = w,
                HeightTiles = h,
                QualifiedItemId = DreamFarmCopyPrecheckService.BuildingIdPrefix + b.BuildingType,
                DisplayName = b.BuildingType,
                IsMissingModItem = !exists,
                WorldBounds = new Rectangle(b.TileX * 64, b.TileY * 64, w * 64, h * 64),
                MaterialKey = MaterialCategories.Building + "|" + DreamFarmCopyPrecheckService.BuildingIdPrefix + b.BuildingType
            };

            foreach (Building existing in farm.buildings)
            {
                if (existing != null && existing.tileX.Value == b.TileX && existing.tileY.Value == b.TileY &&
                    BuildingSatisfiesBlueprint(existing.buildingType.Value, b.BuildingType))
                {
                    item.IsPlaced = true;
                    break;
                }
            }

            if (!item.IsPlaced)
            {
                for (int x = b.TileX; x < b.TileX + w && !item.IsBlockedByOther; x++)
                {
                    for (int y = b.TileY; y < b.TileY + h; y++)
                    {
                        if (IsTileOccupied(farm, new Vector2(x, y), ignoreFlooring: true))
                        {
                            item.IsBlockedByOther = true;
                            break;
                        }
                    }
                }
            }

            if (exists)
            {
                string texturePath = data!.Texture;
                if (!string.IsNullOrWhiteSpace(b.SkinId) && data.Skins != null)
                {
                    foreach (BuildingSkin skin in data.Skins)
                    {
                        if (skin != null && string.Equals(skin.Id, b.SkinId, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(skin.Texture))
                        {
                            texturePath = skin.Texture;
                            break;
                        }
                    }
                }

                Texture2D? tex = LoadTextureSafe(texturePath);
                if (tex != null)
                {
                    Rectangle src = data.SourceRect.IsEmpty ? tex.Bounds : data.SourceRect;
                    item.Texture = tex;
                    item.SourceRect = src;
                    item.PixelX = b.TileX * 64;
                    item.PixelY = (b.TileY + h) * 64 - src.Height * 4;
                }

                item.DisplayName = string.IsNullOrWhiteSpace(data.Name) ? b.BuildingType : StardewValley.TokenizableStrings.TokenParser.ParseText(data.Name);
                if (data.HumanDoor.X >= 0 && data.HumanDoor.Y >= 0)
                    item.DoorMarker = new Rectangle((b.TileX + data.HumanDoor.X) * 64 + 20, (b.TileY + data.HumanDoor.Y) * 64 + 20, 24, 24);
            }

            return item;
        }

        private GhostRenderItem BuildFlooringItem(GameLocation loc, DreamFlooring fl, bool interior)
        {
            string which = string.IsNullOrWhiteSpace(fl.WhichFloor) ? "0" : fl.WhichFloor;
            string qid = DreamFarmCopyPrecheckService.ResolveFlooringItemId(which) ?? ("Floor:" + which);
            SpriteInfo sprite = GetItemSprite(qid);
            var tile = new Vector2(fl.TileX, fl.TileY);

            var item = NewTileItem(BlueprintLayerFilter.Flooring, fl.TileX, fl.TileY, qid, sprite, interior, MaterialCategories.Flooring);
            item.IsMissingModItem = sprite.Missing || Game1.floorPathData == null || !Game1.floorPathData.ContainsKey(which);

            if (loc.terrainFeatures.TryGetValue(tile, out TerrainFeature? tf) && tf is Flooring existing && string.Equals(existing.whichFloor.Value, which, StringComparison.OrdinalIgnoreCase))
                item.IsPlaced = true;
            else
                item.IsBlockedByOther = loc.getBuildingAt(tile) != null || (tf != null && tf is not Grass);

            return item;
        }

        private GhostRenderItem BuildTreeItem(Farm farm, DreamTree t)
        {
            string type = string.IsNullOrWhiteSpace(t.TreeType) ? "1" : t.TreeType;
            string qid = DreamFarmCopyPrecheckService.ResolveWildTreeSeedId(type);
            var tile = new Vector2(t.TileX, t.TileY);
            var item = new GhostRenderItem
            {
                Category = BlueprintLayerFilter.Trees,
                TileX = t.TileX,
                TileY = t.TileY,
                QualifiedItemId = qid,
                DisplayName = GetItemSprite(qid).DisplayName,
                MaterialKey = MaterialCategories.Tree + "|" + qid,
                Scale = 4f,
                PixelX = t.TileX * 64 + 32 - 96,
                PixelY = t.TileY * 64 + 64 - 384,
                WorldBounds = new Rectangle(t.TileX * 64 - 64, t.TileY * 64 - 320, 192, 384)
            };

            Dictionary<string, WildTreeData>? all = Tree.GetWildTreeDataDictionary();
            if (all != null && all.TryGetValue(type, out WildTreeData? data) && data?.Textures != null && data.Textures.Count > 0)
            {
                item.Texture = LoadTextureSafe(data.Textures[0].Texture);
                item.SourceRect = new Rectangle(0, 0, 48, 96);
            }
            else
            {
                item.IsMissingModItem = true;
                item.WorldBounds = new Rectangle(t.TileX * 64, t.TileY * 64, 64, 64);
            }

            if (farm.terrainFeatures.TryGetValue(tile, out TerrainFeature? tf) && tf is Tree tree && string.Equals(tree.treeType.Value, type, StringComparison.OrdinalIgnoreCase))
                item.IsPlaced = true;
            else
                item.IsBlockedByOther = IsTileOccupied(farm, tile, ignoreFlooring: false);

            return item;
        }

        private GhostRenderItem BuildFruitTreeItem(Farm farm, DreamFruitTree ft)
        {
            string qid = DreamFarmCopyPrecheckService.QualifyObjectId(ft.TreeId) ?? ("(O)" + ft.TreeId);
            var tile = new Vector2(ft.TileX, ft.TileY);
            var item = new GhostRenderItem
            {
                Category = BlueprintLayerFilter.Trees,
                TileX = ft.TileX,
                TileY = ft.TileY,
                QualifiedItemId = qid,
                DisplayName = GetItemSprite(qid).DisplayName,
                MaterialKey = MaterialCategories.Tree + "|" + qid,
                Scale = 4f,
                PixelX = ft.TileX * 64 + 32 - 96,
                PixelY = ft.TileY * 64 + 64 - 320,
                WorldBounds = new Rectangle(ft.TileX * 64 - 64, ft.TileY * 64 - 256, 192, 320)
            };

            if (!string.IsNullOrWhiteSpace(ft.TreeId) && FruitTree.TryGetData(ft.TreeId, out FruitTreeData? data) && data != null)
            {
                item.Texture = LoadTextureSafe(data.Texture);
                item.SourceRect = new Rectangle(192, data.TextureSpriteRow * 80, 48, 80);
            }
            else
            {
                item.IsMissingModItem = true;
                item.WorldBounds = new Rectangle(ft.TileX * 64, ft.TileY * 64, 64, 64);
            }

            if (farm.terrainFeatures.TryGetValue(tile, out TerrainFeature? tf) && tf is FruitTree existing && string.Equals(existing.treeId.Value, ft.TreeId, StringComparison.OrdinalIgnoreCase))
                item.IsPlaced = true;
            else
                item.IsBlockedByOther = IsTileOccupied(farm, tile, ignoreFlooring: false);

            return item;
        }

        private GhostRenderItem BuildObjectItem(GameLocation loc, DreamObject o, bool interior)
        {
            string qid = o.QualifiedItemId;
            SpriteInfo sprite = GetItemSprite(qid);
            string category = DreamFarmCopyPrecheckService.ClassifyObject(o);
            var item = NewTileItem(BlueprintLayerFilter.DecorAndFences, o.TileX, o.TileY, qid, sprite, interior, category);
            item.Flipped = o.Flipped;

            if (sprite.Source.Height > sprite.Source.Width)
            {
                // Big craftables are 16x32: draw one tile taller
                item.PixelY = o.TileY * 64 - 64;
                item.WorldBounds = new Rectangle(o.TileX * 64, o.TileY * 64 - 64, 64, 128);
            }

            var tile = new Vector2(o.TileX, o.TileY);
            if (loc.objects.TryGetValue(tile, out StardewValley.Object? existing) && existing != null)
            {
                if (string.Equals(existing.QualifiedItemId, qid, StringComparison.OrdinalIgnoreCase))
                    item.IsPlaced = true;
                else
                    item.IsBlockedByOther = !FarmCopySafetyRules.IsDebris(existing);
            }
            else
            {
                item.IsBlockedByOther = loc.getBuildingAt(tile) != null || loc.GetFurnitureAt(tile) != null;
            }

            return item;
        }

        private GhostRenderItem BuildFurnitureItem(GameLocation loc, DreamFurniture f, bool interior)
        {
            string qid = f.QualifiedItemId;
            SpriteInfo sprite = GetFurnitureSprite(qid, f.CurrentRotation);
            var item = NewTileItem(BlueprintLayerFilter.DecorAndFences, f.TileX, f.TileY, qid, sprite, interior, MaterialCategories.Furniture);
            item.WidthTiles = sprite.TilesWide;
            item.HeightTiles = sprite.TilesHigh;
            item.PixelY = f.TileY * 64 + sprite.TilesHigh * 64 - sprite.Source.Height * 4;
            int top = Math.Min(f.TileY * 64, (int)item.PixelY);
            item.WorldBounds = new Rectangle(f.TileX * 64, top, Math.Max(64, sprite.Source.Width * 4), Math.Max(64, f.TileY * 64 + sprite.TilesHigh * 64 - top));

            var tile = new Vector2(f.TileX, f.TileY);
            foreach (Furniture existing in loc.furniture)
            {
                if (existing != null &&
                    (int)existing.TileLocation.X == f.TileX &&
                    (int)existing.TileLocation.Y == f.TileY &&
                    string.Equals(existing.QualifiedItemId, qid, StringComparison.OrdinalIgnoreCase))
                {
                    item.IsPlaced = true;
                    break;
                }
            }

            if (!item.IsPlaced)
            {
                Furniture? other = loc.GetFurnitureAt(tile);
                item.IsBlockedByOther = other != null || loc.getBuildingAt(tile) != null ||
                                        (loc.objects.TryGetValue(tile, out StardewValley.Object? obj) && obj != null && !FarmCopySafetyRules.IsDebris(obj));
            }

            return item;
        }

        private void AddFreeDecorItems(GameLocation loc, string locKey, List<FreeDecorPlacement> source, bool interior, List<GhostRenderItem> target)
        {
            if (source == null || source.Count == 0)
                return;

            var existing = new List<FreeDecorPlacement>();
            foreach (FreeDecorPlacement p in _freeDecor.EnumeratePlayerPlacements(loc))
                existing.Add(p);

            foreach (FreeDecorPlacement p in source)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.QualifiedItemId))
                    continue;

                SpriteInfo sprite = GetItemSprite(p.QualifiedItemId);
                float scale = 3f * Math.Clamp(p.Scale <= 0f ? 1f : p.Scale, 0.5f, 1.5f);
                float w = sprite.Source.Width * scale;
                float h = sprite.Source.Height * scale;
                float cx = p.WorldX;
                float cy = p.WorldY - p.ElevationPx;

                var item = new GhostRenderItem
                {
                    Category = BlueprintLayerFilter.FreeDecor,
                    TileX = (int)(p.WorldX / 64f),
                    TileY = (int)(p.WorldY / 64f),
                    PixelX = cx - w / 2f,
                    PixelY = cy - h / 2f,
                    Texture = sprite.Texture,
                    SourceRect = sprite.Source,
                    Scale = scale,
                    Flipped = p.Flipped,
                    IsTabletop = !string.Equals(p.LayerMode, "ground", StringComparison.OrdinalIgnoreCase),
                    QualifiedItemId = p.QualifiedItemId,
                    DisplayName = sprite.DisplayName,
                    IsMissingModItem = sprite.Missing,
                    IsInterior = interior,
                    WorldBounds = new Rectangle((int)(cx - Math.Max(w, 24f) / 2f), (int)(cy - Math.Max(h, 24f) / 2f), (int)Math.Max(w, 24f), (int)Math.Max(h, 24f)),
                    MaterialKey = MaterialCategories.FreeDecor + "|" + p.QualifiedItemId
                };

                foreach (FreeDecorPlacement mine in existing)
                {
                    if (string.Equals(mine.QualifiedItemId, p.QualifiedItemId, StringComparison.OrdinalIgnoreCase) &&
                        Math.Abs(mine.WorldX - p.WorldX) <= FreeDecorMatchRadiusPx &&
                        Math.Abs((mine.WorldY - mine.ElevationPx) - cy) <= FreeDecorMatchRadiusPx)
                    {
                        item.IsPlaced = true;
                        break;
                    }
                }

                target.Add(item);
            }
        }

        private static void AddTerrainItems(Farm farm, List<int[]> patches, List<GhostRenderItem> target)
        {
            Layer? back = farm.Map?.GetLayer("Back");
            Layer? buildings = farm.Map?.GetLayer("Buildings");
            foreach (int[]? p in patches)
            {
                if (p == null || p.Length < 6)
                    continue;

                int x = p[0];
                int y = p[1];
                bool makesWater = DreamTerrainBridgeService.PatchMakesWater(p);
                int kind = makesWater ? 1 : (DreamTerrainBridgeService.PatchBlocksWalking(p) ? 2 : 0);

                bool placed;
                if (makesWater)
                {
                    placed = farm.isWaterTile(x, y);
                }
                else
                {
                    // Patch layout: [x, y, back, buildings, front, flags]; -1 unchanged, -2 cleared
                    placed = !farm.isWaterTile(x, y) && LayerMatches(back, x, y, p[2]) && LayerMatches(buildings, x, y, p[3]);
                }

                target.Add(new GhostRenderItem
                {
                    Category = BlueprintLayerFilter.Terraforming,
                    TileX = x,
                    TileY = y,
                    TerrainKind = kind,
                    IsPlaced = placed,
                    WorldBounds = new Rectangle(x * 64, y * 64, 64, 64)
                });
            }
        }

        private static bool LayerMatches(Layer? layer, int x, int y, int expected)
        {
            if (expected == -1)
                return true;
            if (layer == null || x < 0 || y < 0 || x >= layer.LayerWidth || y >= layer.LayerHeight)
                return false;

            Tile? live = layer.Tiles[x, y];
            return expected == -2 ? live == null : live != null && live.TileIndex == expected;
        }

        private static GhostRenderItem NewTileItem(BlueprintLayerFilter category, int tileX, int tileY, string qid, SpriteInfo sprite, bool interior, string materialCategory)
        {
            return new GhostRenderItem
            {
                Category = category,
                TileX = tileX,
                TileY = tileY,
                PixelX = tileX * 64,
                PixelY = tileY * 64,
                Texture = sprite.Texture,
                SourceRect = sprite.Source,
                Scale = 4f,
                QualifiedItemId = qid,
                DisplayName = sprite.DisplayName,
                IsMissingModItem = sprite.Missing,
                IsInterior = interior,
                WorldBounds = new Rectangle(tileX * 64, tileY * 64, 64, 64),
                MaterialKey = materialCategory + "|" + qid
            };
        }

        private static bool IsTileOccupied(GameLocation loc, Vector2 tile, bool ignoreFlooring)
        {
            if (loc.getBuildingAt(tile) != null || loc.GetFurnitureAt(tile) != null)
                return true;

            if (loc.objects.TryGetValue(tile, out StardewValley.Object? obj) && obj != null && !FarmCopySafetyRules.IsDebris(obj))
                return true;

            if (loc.terrainFeatures.TryGetValue(tile, out TerrainFeature? tf) && tf != null && tf is not Grass)
                return !(ignoreFlooring && tf is Flooring);

            return false;
        }

        // ==================================================================
        // Sprites (cached per id; built only during rebuilds)
        // ==================================================================

        private SpriteInfo GetItemSprite(string qid)
        {
            if (_spriteCache.TryGetValue(qid, out SpriteInfo? cached))
                return cached;

            SpriteInfo info;
            try
            {
                if (string.IsNullOrWhiteSpace(qid) || !ItemRegistry.Exists(qid))
                {
                    info = new SpriteInfo { DisplayName = qid ?? string.Empty, Missing = true };
                }
                else
                {
                    ParsedItemData data = ItemRegistry.GetDataOrErrorItem(qid);
                    Texture2D? tex = data.GetTexture();
                    info = new SpriteInfo
                    {
                        Texture = tex != null && !tex.IsDisposed ? tex : null,
                        Source = data.GetSourceRect(),
                        DisplayName = data.DisplayName ?? qid,
                        Missing = data.IsErrorItem
                    };
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Blueprint sprite unavailable for '{qid}': {ex.Message}", LogLevel.Trace);
                info = new SpriteInfo { DisplayName = qid ?? string.Empty, Missing = true };
            }

            _spriteCache[qid ?? string.Empty] = info;
            return info;
        }

        private SpriteInfo GetFurnitureSprite(string qid, int rotation)
        {
            string key = qid + "#rot" + rotation;
            if (_spriteCache.TryGetValue(key, out SpriteInfo? cached))
                return cached;

            SpriteInfo info = GetItemSprite(qid);
            if (!info.Missing)
            {
                try
                {
                    Furniture? furn = ItemRegistry.Create<Furniture>(qid, allowNull: true);
                    if (furn != null)
                    {
                        if (rotation != 0)
                        {
                            furn.currentRotation.Value = rotation;
                            furn.updateRotation();
                        }

                        info = new SpriteInfo
                        {
                            Texture = info.Texture,
                            Source = furn.sourceRect.Value,
                            DisplayName = info.DisplayName,
                            Missing = false,
                            TilesWide = Math.Max(1, furn.getTilesWide()),
                            TilesHigh = Math.Max(1, furn.getTilesHigh())
                        };
                    }
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Blueprint furniture sprite fallback for '{qid}': {ex.Message}", LogLevel.Trace);
                }
            }

            _spriteCache[key] = info;
            return info;
        }

        private Texture2D? LoadTextureSafe(string? assetName)
        {
            if (string.IsNullOrWhiteSpace(assetName))
                return null;

            try
            {
                Texture2D tex = Game1.content.Load<Texture2D>(assetName);
                return tex.IsDisposed ? null : tex;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Blueprint texture '{assetName}' unavailable: {ex.Message}", LogLevel.Trace);
                return null;
            }
        }

        // ==================================================================
        // Progress summary and materials
        // ==================================================================

        private BlueprintProgressSummary BuildSummary(List<GhostRenderItem> all)
        {
            var s = new BlueprintProgressSummary();
            var placedByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var interiorByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (GhostRenderItem it in all)
            {
                if (it.Category == BlueprintLayerFilter.Terraforming)
                    continue;

                s.TotalItems++;
                if (it.IsPlaced)
                    s.PlacedItems++;
                if (it.IsMissingModItem)
                    s.MissingModItems++;

                if (it.IsInterior)
                {
                    s.InteriorsTotal++;
                    if (it.IsPlaced)
                        s.InteriorsPlaced++;
                    interiorByKey[it.MaterialKey] = (interiorByKey.TryGetValue(it.MaterialKey, out int ic) ? ic : 0) + 1;
                }
                else
                {
                    switch (it.Category)
                    {
                        case BlueprintLayerFilter.Buildings:
                            s.BuildingsTotal++;
                            if (it.IsPlaced) s.BuildingsPlaced++;
                            break;
                        case BlueprintLayerFilter.Flooring:
                            s.FlooringTotal++;
                            if (it.IsPlaced) s.FlooringPlaced++;
                            break;
                        case BlueprintLayerFilter.Trees:
                            s.TreesTotal++;
                            if (it.IsPlaced) s.TreesPlaced++;
                            break;
                        case BlueprintLayerFilter.FreeDecor:
                            s.FreeDecorTotal++;
                            if (it.IsPlaced) s.FreeDecorPlaced++;
                            break;
                        default:
                            s.DecorTotal++;
                            if (it.IsPlaced) s.DecorPlaced++;
                            break;
                    }
                }

                if (it.IsPlaced && !string.IsNullOrEmpty(it.MaterialKey))
                    placedByKey[it.MaterialKey] = (placedByKey.TryGetValue(it.MaterialKey, out int pc) ? pc : 0) + 1;
            }

            s.CompletionPercent = s.TotalItems > 0 ? (float)Math.Round(s.PlacedItems * 100.0 / s.TotalItems, 1) : 0f;

            var inventory = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (Game1.player?.Items != null)
            {
                foreach (Item? item in Game1.player.Items)
                {
                    if (item != null && !string.IsNullOrWhiteSpace(item.QualifiedItemId))
                        inventory[item.QualifiedItemId] = (inventory.TryGetValue(item.QualifiedItemId, out int c) ? c : 0) + item.Stack;
                }
            }

            foreach (MaterialRequirementEntry baseEntry in _baseMaterials)
            {
                string key = baseEntry.Category + "|" + baseEntry.QualifiedItemId;
                s.Materials.Add(new MaterialRequirementEntry
                {
                    QualifiedItemId = baseEntry.QualifiedItemId,
                    DisplayName = baseEntry.DisplayName,
                    Category = baseEntry.Category,
                    RequiredCount = baseEntry.RequiredCount,
                    OwnedOrPlacedCount = baseEntry.OwnedOrPlacedCount,
                    IsMissingModItem = baseEntry.IsMissingModItem,
                    SourceModId = baseEntry.SourceModId,
                    PlacedCount = Math.Min(baseEntry.RequiredCount, placedByKey.TryGetValue(key, out int placed) ? placed : 0),
                    InteriorRequiredCount = interiorByKey.TryGetValue(key, out int inner) ? inner : 0,
                    InInventoryCount = inventory.TryGetValue(baseEntry.QualifiedItemId, out int inv) ? inv : 0
                });
            }

            return s;
        }

        /// <summary>Plain-text shopping list of what is still pending (bitmap and clipboard safe).</summary>
        public string BuildMaterialsClipboardText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(T("blueprint.clipboard.header", new { code = DreamCode, farm = FarmName }));
            sb.AppendLine(T("blueprint.clipboard.progress", new { placed = Summary.PlacedItems, total = Summary.TotalItems, percent = Summary.CompletionPercent }));

            int lines = 0;
            foreach (MaterialRequirementEntry m in Summary.Materials)
            {
                if (m.PendingCount <= 0 || m.IsMissingModItem)
                    continue;

                sb.AppendLine(T("blueprint.clipboard.line", new { name = m.DisplayName, pending = m.PendingCount, bag = m.InInventoryCount }));
                lines++;
            }

            if (lines == 0)
                sb.AppendLine(T("blueprint.clipboard.all_done"));

            return DreamFarmCopyPrecheckService.SanitizePlain(sb.ToString());
        }

        public string BuildMissingModsClipboardText()
        {
            return LastReport == null ? string.Empty : _precheck.BuildMissingModsClipboardText(LastReport);
        }

        private string T(string key, object? tokens = null)
        {
            return _helper.Translation.Get(key, tokens).ToString();
        }

        private static void ShowHud(string message, bool success)
        {
            if (Context.IsWorldReady && !string.IsNullOrWhiteSpace(message))
                Game1.addHUDMessage(new HUDMessage(message, success ? HUDMessage.newQuest_type : HUDMessage.error_type));
        }
    }
}
