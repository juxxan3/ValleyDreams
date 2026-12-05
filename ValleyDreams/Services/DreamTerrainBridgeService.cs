using System;
using System.Collections.Generic;
using StardewValley;
using xTile;
using xTile.Layers;
using xTile.ObjectModel;
using xTile.Tiles;

namespace ValleyDreams.Services
{
    public static class DreamTerrainBridgeService
    {
        public const int MaxTerrainPatches = 3500;

        // Layer encoding sentinel values
        private const int TileUnchanged = -1;
        private const int TileClear = -2;

        // Exact Flags bitmask
        private const int FlagBackOutdoors2 = 1 << 0;       // 1
        private const int FlagBuildingsOutdoors2 = 1 << 1;  // 2
        private const int FlagFrontOutdoors2 = 1 << 2;      // 4
        private const int FlagWaterIsWater = 1 << 3;        // 8
        private const int FlagWaterIsVisible = 1 << 4;      // 16
        private const int FlagBackWater = 1 << 5;           // 32
        private const int FlagBackPassableFalse = 1 << 6;   // 64
        private const int FlagBldgPassableTrue = 1 << 7;    // 128
        private const int FlagBldgPassableFalse = 1 << 8;   // 256
        private const int FlagBackTypeWood = 1 << 9;        // 512
        private const int FlagBackTypeStone = 1 << 10;      // 1024
        private const int FlagBldgTypeWood = 1 << 11;       // 2048
        private const int FlagBackDiggable = 1 << 12;       // 4096

        private enum SheetKind
        {
            Unknown,
            OutdoorsMain,
            Outdoors2
        }

        public static List<int[]> CaptureFarmTerrainPatches(Farm? liveFarm)
        {
            var patches = new List<int[]>();
            if (liveFarm?.Map == null || string.IsNullOrWhiteSpace(liveFarm.mapPath?.Value))
                return patches;

            try
            {
                using LocalizedContentManager tempContent = Game1.content.CreateTemporary();
                try
                {
                    Map? baseMap = tempContent.Load<Map>(liveFarm.mapPath.Value);
                    if (baseMap == null)
                        return patches;

                    Map liveMap = liveFarm.Map;
                    Layer? liveBack = liveMap.GetLayer("Back");
                    Layer? liveBldg = liveMap.GetLayer("Buildings");
                    Layer? liveFront = liveMap.GetLayer("Front");

                    Layer? baseBack = baseMap.GetLayer("Back");
                    Layer? baseBldg = baseMap.GetLayer("Buildings");
                    Layer? baseFront = baseMap.GetLayer("Front");

                    if (liveBack == null || baseBack == null)
                        return patches;

                    int minW = Math.Min(liveBack.LayerWidth, baseBack.LayerWidth);
                    int minH = Math.Min(liveBack.LayerHeight, baseBack.LayerHeight);
                    if (minW < 3 || minH < 3)
                        return patches;

                    WaterTiles.WaterTileData[,]? waterGrid = liveFarm.waterTiles?.waterTiles;
                    int waterW = waterGrid?.GetLength(0) ?? 0;
                    int waterH = waterGrid?.GetLength(1) ?? 0;

                    for (int y = 1; y <= minH - 2; y++)
                    {
                        for (int x = 1; x <= minW - 2; x++)
                        {
                            if (patches.Count >= MaxTerrainPatches)
                                return patches;

                            Tile? baseBackTile = GetTileSafe(baseBack, x, y);
                            Tile? baseBldgTile = GetTileSafe(baseBldg, x, y);
                            Tile? baseFrontTile = GetTileSafe(baseFront, x, y);

                            // Safety against false positives: never touch Grandpa's Shrine, signs, or interactive warps
                            if (HasPropertyKey(baseBldgTile, "Action") || HasPropertyKey(baseBackTile, "TouchAction"))
                                continue;

                            Tile? liveBackTile = GetTileSafe(liveBack, x, y);
                            Tile? liveBldgTile = GetTileSafe(liveBldg, x, y);
                            Tile? liveFrontTile = GetTileSafe(liveFront, x, y);

                            bool backChanged = TryEncodeLayerDiff(liveBackTile, baseBackTile, out int backId, out bool backOutdoors2);
                            bool bldgChanged = TryEncodeLayerDiff(liveBldgTile, baseBldgTile, out int bldgId, out bool bldgOutdoors2);
                            bool frontChanged = TryEncodeLayerDiff(liveFrontTile, baseFrontTile, out int frontId, out bool frontOutdoors2);

                            bool hasLiveWaterCell = waterGrid != null && x < waterW && y < waterH;
                            WaterTiles.WaterTileData liveWater = hasLiveWaterCell
                                ? waterGrid![x, y]
                                : new WaterTiles.WaterTileData(is_water: false, is_visible: false);

                            bool baseBackHasWater = HasPropertyKey(baseBackTile, "Water");
                            bool waterChanged = hasLiveWaterCell && (liveWater.isWater != baseBackHasWater);

                            if (!backChanged && !bldgChanged && !frontChanged && !waterChanged)
                                continue;

                            int flags = 0;
                            if (backOutdoors2)
                                flags |= FlagBackOutdoors2;
                            if (bldgOutdoors2)
                                flags |= FlagBuildingsOutdoors2;
                            if (frontOutdoors2)
                                flags |= FlagFrontOutdoors2;

                            if (liveWater.isWater)
                                flags |= FlagWaterIsWater;
                            if (liveWater.isVisible)
                                flags |= FlagWaterIsVisible;

                            if (liveBackTile != null)
                            {
                                if (liveWater.isWater && HasPropertyKey(liveBackTile, "Water") && !string.Equals(GetTileProperty(liveBackTile, "Water"), "F", StringComparison.OrdinalIgnoreCase))
                                    flags |= FlagBackWater;

                                string? backPass = GetTileProperty(liveBackTile, "Passable");
                                if (string.Equals(backPass, "F", StringComparison.OrdinalIgnoreCase))
                                    flags |= FlagBackPassableFalse;

                                string? backType = GetTileProperty(liveBackTile, "Type");
                                if (string.Equals(backType, "Wood", StringComparison.OrdinalIgnoreCase))
                                    flags |= FlagBackTypeWood;
                                else if (string.Equals(backType, "Stone", StringComparison.OrdinalIgnoreCase))
                                    flags |= FlagBackTypeStone;

                                string? backDiggable = GetTileProperty(liveBackTile, "Diggable");
                                if (string.Equals(backDiggable, "T", StringComparison.OrdinalIgnoreCase))
                                    flags |= FlagBackDiggable;
                            }

                            if (liveBldgTile != null)
                            {
                                string? bldgPass = GetTileProperty(liveBldgTile, "Passable");
                                if (string.Equals(bldgPass, "T", StringComparison.OrdinalIgnoreCase))
                                    flags |= FlagBldgPassableTrue;
                                else if (string.Equals(bldgPass, "F", StringComparison.OrdinalIgnoreCase))
                                    flags |= FlagBldgPassableFalse;

                                string? bldgType = GetTileProperty(liveBldgTile, "Type");
                                if (string.Equals(bldgType, "Wood", StringComparison.OrdinalIgnoreCase))
                                    flags |= FlagBldgTypeWood;
                            }

                            patches.Add(new[] { x, y, backId, bldgId, frontId, flags });
                        }
                    }
                }
                finally
                {
                    tempContent.Unload();
                }
            }
            catch
            {
                // Fail safely without blocking farm export
            }

            return patches;
        }

        public static void ApplyTerrainPatchesToTourFarm(GameLocation? tourFarm, List<int[]>? patches)
        {
            if (tourFarm?.Map == null || patches == null || patches.Count == 0)
                return;

            Map map = tourFarm.Map;
            Layer? backLayer = map.GetLayer("Back");
            Layer? bldgLayer = map.GetLayer("Buildings");
            Layer? frontLayer = map.GetLayer("Front");
            if (backLayer == null)
                return;

            FindOutdoorsTileSheets(map, out TileSheet? outdoorsMain, out TileSheet? outdoors2);
            if (outdoorsMain == null && outdoors2 == null)
                return;

            TileSheet fallbackSheet = outdoorsMain ?? outdoors2!;
            TileSheet secondarySheet = outdoors2 ?? fallbackSheet;

            int layerW = backLayer.LayerWidth;
            int layerH = backLayer.LayerHeight;
            EnsureWaterTilesGrid(tourFarm, layerW, layerH);

            foreach (int[]? p in patches)
            {
                if (p == null || p.Length < 6)
                    continue;

                int x = p[0];
                int y = p[1];
                int backId = p[2];
                int bldgId = p[3];
                int frontId = p[4];
                int flags = p[5];

                if (x < 0 || y < 0 || x >= layerW || y >= layerH)
                    continue;

                // 1. Back layer (GOLDEN RULE SDV 1.6: NEVER write Properties["Passable"] = "T" on Back!)
                if (backId == TileClear)
                {
                    backLayer.Tiles[x, y] = null;
                }
                else if (backId >= 0)
                {
                    TileSheet sheet = (flags & FlagBackOutdoors2) != 0 ? secondarySheet : fallbackSheet;
                    if (backId < sheet.TileCount)
                    {
                        var tile = new StaticTile(backLayer, sheet, BlendMode.Alpha, backId);

                        if ((flags & FlagBackWater) != 0)
                            tile.Properties["Water"] = "T";
                        else
                            tile.Properties.Remove("Water");

                        if ((flags & FlagBackPassableFalse) != 0)
                            tile.Properties["Passable"] = "F";
                        else
                            tile.Properties.Remove("Passable");

                        if ((flags & FlagBackDiggable) != 0)
                            tile.Properties["Diggable"] = "T";
                        else
                            tile.Properties.Remove("Diggable");

                        if ((flags & FlagBackTypeWood) != 0)
                            tile.Properties["Type"] = "Wood";
                        else if ((flags & FlagBackTypeStone) != 0)
                            tile.Properties["Type"] = "Stone";
                        else if ((flags & FlagBackWater) == 0)
                            tile.Properties["Type"] = "Grass";

                        backLayer.Tiles[x, y] = tile;
                    }
                }

                // 2. Buildings layer (walkable wooden bridges Passable="T" & 2.5D cliff walls Passable="F")
                if (bldgLayer != null && x < bldgLayer.LayerWidth && y < bldgLayer.LayerHeight)
                {
                    if (bldgId == TileClear)
                    {
                        bldgLayer.Tiles[x, y] = null;
                    }
                    else if (bldgId >= 0)
                    {
                        TileSheet sheet = (flags & FlagBuildingsOutdoors2) != 0 ? secondarySheet : fallbackSheet;
                        if (bldgId < sheet.TileCount)
                        {
                            var tile = new StaticTile(bldgLayer, sheet, BlendMode.Alpha, bldgId);

                            if ((flags & FlagBldgPassableTrue) != 0)
                                tile.Properties["Passable"] = "T";
                            else if ((flags & FlagBldgPassableFalse) != 0)
                                tile.Properties["Passable"] = "F";

                            if ((flags & FlagBldgTypeWood) != 0)
                                tile.Properties["Type"] = "Wood";

                            bldgLayer.Tiles[x, y] = tile;
                        }
                    }
                }

                // 3. Front layer
                if (frontLayer != null && x < frontLayer.LayerWidth && y < frontLayer.LayerHeight)
                {
                    if (frontId == TileClear)
                    {
                        frontLayer.Tiles[x, y] = null;
                    }
                    else if (frontId >= 0)
                    {
                        TileSheet sheet = (flags & FlagFrontOutdoors2) != 0 ? secondarySheet : fallbackSheet;
                        if (frontId < sheet.TileCount)
                        {
                            frontLayer.Tiles[x, y] = new StaticTile(frontLayer, sheet, BlendMode.Alpha, frontId);
                        }
                    }
                }

                // 4. WaterTiles animated waves & water collision
                bool isWater = (flags & FlagWaterIsWater) != 0;
                bool isVisible = (flags & FlagWaterIsVisible) != 0;
                tourFarm.waterTiles.waterTiles[x, y] = new WaterTiles.WaterTileData(is_water: isWater, is_visible: isVisible);
            }
        }

        public static void ReapplyWaterFlagsAfterWarp(GameLocation? tourFarm, List<int[]>? patches)
        {
            if (tourFarm?.Map == null || patches == null || patches.Count == 0)
                return;

            Layer? backLayer = tourFarm.Map.GetLayer("Back");
            if (backLayer == null)
                return;

            int layerW = backLayer.LayerWidth;
            int layerH = backLayer.LayerHeight;
            EnsureWaterTilesGrid(tourFarm, layerW, layerH);

            WaterTiles.WaterTileData[,] grid = tourFarm.waterTiles.waterTiles;
            int gridW = grid.GetLength(0);
            int gridH = grid.GetLength(1);

            foreach (int[]? p in patches)
            {
                if (p == null || p.Length < 6)
                    continue;

                int x = p[0];
                int y = p[1];
                int flags = p[5];

                if (x < 0 || y < 0 || x >= gridW || y >= gridH)
                    continue;

                bool isWater = (flags & FlagWaterIsWater) != 0;
                bool isVisible = (flags & FlagWaterIsVisible) != 0;
                grid[x, y] = new WaterTiles.WaterTileData(is_water: isWater, is_visible: isVisible);
            }
        }

        private static bool TryEncodeLayerDiff(Tile? liveTile, Tile? baseTile, out int encodedId, out bool isOutdoors2)
        {
            encodedId = TileUnchanged;
            isOutdoors2 = false;

            if (liveTile == null && baseTile == null)
                return false;

            if (liveTile == null)
            {
                encodedId = TileClear;
                return true;
            }

            SheetKind liveSheet = ClassifyTileSheet(liveTile.TileSheet);
            if (liveSheet == SheetKind.Unknown)
            {
                // Ignore tiles from unknown external tilesheets so Vanilla visitors never see broken tiles
                return false;
            }

            isOutdoors2 = liveSheet == SheetKind.Outdoors2;

            if (baseTile == null)
            {
                encodedId = liveTile.TileIndex;
                return true;
            }

            SheetKind baseSheet = ClassifyTileSheet(baseTile.TileSheet);
            bool sameIndex;
            if (liveTile is AnimatedTile liveAnim && baseTile is AnimatedTile baseAnim)
            {
                sameIndex = liveAnim.TileFrames.Length == baseAnim.TileFrames.Length
                    && liveAnim.TileFrames.Length > 0
                    && liveAnim.TileFrames[0].TileIndex == baseAnim.TileFrames[0].TileIndex;
            }
            else
            {
                sameIndex = liveTile.TileIndex == baseTile.TileIndex;
            }
            bool sameSheet = liveSheet == baseSheet;
            bool sameWater = HasPropertyKey(liveTile, "Water") == HasPropertyKey(baseTile, "Water");
            bool samePassable = string.Equals(
                GetTileProperty(liveTile, "Passable") ?? string.Empty,
                GetTileProperty(baseTile, "Passable") ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);

            if (sameIndex && sameSheet && sameWater && samePassable)
                return false;

            encodedId = liveTile.TileIndex;
            return true;
        }

        private static SheetKind ClassifyTileSheet(TileSheet? sheet)
        {
            if (sheet == null)
                return SheetKind.Unknown;

            string src = sheet.ImageSource ?? string.Empty;
            if (src.Contains("outdoorsTileSheet2", StringComparison.OrdinalIgnoreCase))
                return SheetKind.Outdoors2;

            if (src.Contains("outdoorsTileSheet", StringComparison.OrdinalIgnoreCase))
                return SheetKind.OutdoorsMain;

            return SheetKind.Unknown;
        }

        private static void FindOutdoorsTileSheets(Map map, out TileSheet? outdoorsMain, out TileSheet? outdoors2)
        {
            outdoorsMain = null;
            outdoors2 = null;

            foreach (TileSheet sheet in map.TileSheets)
            {
                SheetKind kind = ClassifyTileSheet(sheet);
                if (kind == SheetKind.OutdoorsMain && outdoorsMain == null)
                    outdoorsMain = sheet;
                else if (kind == SheetKind.Outdoors2 && outdoors2 == null)
                    outdoors2 = sheet;
            }
        }

        private static void EnsureWaterTilesGrid(GameLocation loc, int width, int height)
        {
            if (width <= 0 || height <= 0)
                return;

            if (loc.waterTiles?.waterTiles != null &&
                loc.waterTiles.waterTiles.GetLength(0) >= width &&
                loc.waterTiles.waterTiles.GetLength(1) >= height)
            {
                return;
            }

            var fresh = new WaterTiles(width, height);
            WaterTiles.WaterTileData[,]? existing = loc.waterTiles?.waterTiles;
            if (existing != null)
            {
                int copyW = Math.Min(width, existing.GetLength(0));
                int copyH = Math.Min(height, existing.GetLength(1));
                for (int x = 0; x < copyW; x++)
                {
                    for (int y = 0; y < copyH; y++)
                        fresh.waterTiles[x, y] = existing[x, y];
                }
            }
            else
            {
                Layer? back = loc.Map?.GetLayer("Back");
                if (back != null)
                {
                    int bw = Math.Min(width, back.LayerWidth);
                    int bh = Math.Min(height, back.LayerHeight);
                    for (int x = 0; x < bw; x++)
                    {
                        for (int y = 0; y < bh; y++)
                        {
                            bool isW = HasPropertyKey(back.Tiles[x, y], "Water");
                            fresh.waterTiles[x, y] = new WaterTiles.WaterTileData(is_water: isW, is_visible: isW);
                        }
                    }
                }
            }

            loc.waterTiles = fresh;
        }

        private static Tile? GetTileSafe(Layer? layer, int x, int y)
        {
            if (layer == null || x < 0 || y < 0 || x >= layer.LayerWidth || y >= layer.LayerHeight)
                return null;

            return layer.Tiles[x, y];
        }

        private static bool HasPropertyKey(Tile? tile, string key)
        {
            if (tile == null)
                return false;

            if (tile.Properties != null && tile.Properties.ContainsKey(key))
                return true;

            if (tile.TileSheet != null && tile.TileIndexProperties != null && tile.TileIndexProperties.ContainsKey(key))
                return true;

            return false;
        }

        private static string? GetTileProperty(Tile? tile, string key)
        {
            if (tile == null)
                return null;

            if (tile.Properties != null && tile.Properties.TryGetValue(key, out PropertyValue? val) && val != null)
                return val.ToString();

            if (tile.TileSheet != null && tile.TileIndexProperties != null && tile.TileIndexProperties.TryGetValue(key, out PropertyValue? idxVal) && idxVal != null)
                return idxVal.ToString();

            return null;
        }
    }
}
