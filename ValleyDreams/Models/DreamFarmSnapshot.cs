using System.Collections.Generic;

namespace ValleyDreams.Models
{
    public sealed class DreamFarmSnapshot
    {
        public string SchemaVersion { get; set; } = "1.0";

        public string Id { get; set; } = string.Empty;

        public string DreamCode { get; set; } = string.Empty;

        public string CardThemeId { get; set; } = "parchment";

        public string CardStampId { get; set; } = "star";

        public List<string> CardTags { get; set; } = new();

        public string FarmName { get; set; } = string.Empty;

        public string AuthorName { get; set; } = string.Empty;

        public string WelcomeMessage { get; set; } = string.Empty;

        public string Season { get; set; } = "spring";

        /// <summary>v1.3.1 (M11): "" = unknown (cloud stub or pre-1.3.0 snapshot), never silently Standard.</summary>
        public string FarmTypeId { get; set; } = string.Empty;

        public string MapPath { get; set; } = "Maps\\Farm";

        public string ExportedAtUtc { get; set; } = string.Empty;

        public List<DreamBuilding> Buildings { get; set; } = new();

        public List<DreamObject> Objects { get; set; } = new();

        public List<DreamFlooring> Flooring { get; set; } = new();

        public List<DreamTree> Trees { get; set; } = new();

        public List<DreamFruitTree> FruitTrees { get; set; } = new();

        public List<DreamCrop> Crops { get; set; } = new();

        public List<DreamFurniture> Furniture { get; set; } = new();

        public List<DreamGrass> Grass { get; set; } = new();

        public DreamHostSign? HostSign { get; set; }

        public DreamInteriorSnapshot? HouseInterior { get; set; }

        public List<DreamInteriorSnapshot> ShedInteriors { get; set; } = new();

        public List<FreeDecorPlacement> FreeDecor { get; set; } = new();

        public List<string> DetectedMods { get; set; } = new();

        public string MusicTrackId { get; set; } = "auto";

        public DreamHostAppearance? HostAppearance { get; set; }

        /// <summary>
        /// Compact terrain diff patches vs vanilla base farm map: [X, Y, BackId, BuildingsId, FrontId, Flags].
        /// Null when the farm has no custom terraformed tiles (0 extra JSON bytes).
        /// </summary>
        public List<int[]>? TerrainPatches { get; set; }

        /// <summary>
        /// Creator permission for Safe Farm Copy (v1.3.0). Defaults to true so farms uploaded
        /// before v1.3.0 (field absent in JSON) stay copyable, keeping full backward compatibility.
        /// </summary>
        public bool AllowFarmCopy { get; set; } = true;
    }

    public sealed class DreamRectDto
    {
        public int X { get; set; }

        public int Y { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }
    }

    public sealed class DreamInteriorSnapshot
    {
        public string InteriorKey { get; set; } = "FarmHouse";

        public string MapPath { get; set; } = "Maps\\FarmHouse";

        public int UpgradeLevel { get; set; }

        public int SourceBuildingTileX { get; set; }

        public int SourceBuildingTileY { get; set; }

        public Dictionary<string, string> Wallpapers { get; set; } = new();

        public Dictionary<string, string> Floors { get; set; } = new();

        public Dictionary<string, DreamRectDto> WallAreas { get; set; } = new();

        public Dictionary<string, DreamRectDto> FloorAreas { get; set; } = new();

        public List<DreamFurniture> Furniture { get; set; } = new();

        public List<DreamObject> Objects { get; set; } = new();

        public List<DreamFlooring> Flooring { get; set; } = new();

        public List<FreeDecorPlacement> FreeDecor { get; set; } = new();

        public List<string> AppliedRenovations { get; set; } = new();

        public string? SpouseName { get; set; }

        public int SpouseRoomCornerX { get; set; }

        public int SpouseRoomCornerY { get; set; }

        public int CribStyle { get; set; } = 1;
    }

    public sealed class DreamPaintChannel
    {
        public int Hue { get; set; }

        public int Saturation { get; set; }

        public int Lightness { get; set; }
    }

    public sealed class DreamBuilding
    {
        public string BuildingType { get; set; } = string.Empty;

        public int TileX { get; set; }

        public int TileY { get; set; }

        public string? SkinId { get; set; }

        public DreamPaintChannel? PaintBuildingColor { get; set; }

        public DreamPaintChannel? PaintRoofColor { get; set; }

        public DreamPaintChannel? PaintTrimColor { get; set; }
    }

    public sealed class DreamObject
    {
        public string QualifiedItemId { get; set; } = string.Empty;

        public int TileX { get; set; }

        public int TileY { get; set; }

        public bool Flipped { get; set; }

        public bool IsBigCraftable { get; set; }

        public string? ChestColorHex { get; set; }

        public string? SignDisplayItemId { get; set; }

        public string? HeldObjectQualifiedId { get; set; }

        public string? PotCropSeedId { get; set; }

        public int PotCropPhase { get; set; }

        public bool PotCropFullyGrown { get; set; }

        public bool PotWatered { get; set; }
    }

    public sealed class DreamFlooring
    {
        public int TileX { get; set; }

        public int TileY { get; set; }

        public string WhichFloor { get; set; } = "0";
    }

    public sealed class DreamTree
    {
        public int TileX { get; set; }

        public int TileY { get; set; }

        public string TreeType { get; set; } = "1";

        public int GrowthStage { get; set; } = 5;

        public bool Stump { get; set; }
    }

    public sealed class DreamFruitTree
    {
        public int TileX { get; set; }

        public int TileY { get; set; }

        public string TreeId { get; set; } = "628";

        public int GrowthStage { get; set; } = 4;
    }

    public sealed class DreamCrop
    {
        public int TileX { get; set; }

        public int TileY { get; set; }

        public string SeedId { get; set; } = string.Empty;

        public int CurrentPhase { get; set; }

        public bool FullyGrown { get; set; }

        public bool Watered { get; set; }
    }

    public sealed class DreamFurniture
    {
        public string QualifiedItemId { get; set; } = string.Empty;

        public int TileX { get; set; }

        public int TileY { get; set; }

        public int CurrentRotation { get; set; }

        public string? HeldObjectQualifiedId { get; set; }

        public int HeldObjectRotation { get; set; }

        public bool IsOn { get; set; }

        public List<string>? HeldItemIds { get; set; }
    }

    public sealed class DreamGrass
    {
        public int TileX { get; set; }

        public int TileY { get; set; }

        public byte GrassType { get; set; } = 1;

        public int NumberOfWeeds { get; set; } = 4;
    }

    public sealed class DreamHostSign
    {
        public int TileX { get; set; }

        public int TileY { get; set; }

        public string AuthorDisplay { get; set; } = string.Empty;

        public string Message { get; set; } = string.Empty;
    }
}
