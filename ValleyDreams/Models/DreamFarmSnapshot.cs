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

        /// <summary>
        /// v2.0.0: stumps, logs, boulders and giant crops still standing. Null in farms saved by older versions, which never
        /// wrote them down: then none is shown, since those of the empty map are the first thing a farmer clears.
        /// </summary>
        public List<DreamClump>? Clumps { get; set; }

        /// <summary>
        /// v2.0.0: bushes as [X, Y, size, sheet offset, flipped, days old]. Null in older farms: the map's own stay.
        /// </summary>
        public List<int[]>? Bushes { get; set; }

        /// <summary>v2.0.0: tilled soil with nothing planted, as [X, Y, watered].</summary>
        public List<int[]>? TilledSoil { get; set; }

        /// <summary>v2.0.0: whether the greenhouse stands or is still a ruin. Null in older farms: it stands.</summary>
        public bool? GreenhouseRepaired { get; set; }

        /// <summary>v2.0.0: the farm animals, wherever they were when the farm was saved.</summary>
        public List<DreamAnimal>? Animals { get; set; }

        /// <summary>v2.0.0: the cats, dogs and turtles of the farm.</summary>
        public List<DreamPet>? Pets { get; set; }
    }

    /// <summary>v2.0.0: something that takes several tiles: a stump, a boulder, a meteorite or a giant crop.</summary>
    public sealed class DreamClump
    {
        public int TileX { get; set; }

        public int TileY { get; set; }

        public int Width { get; set; } = 2;

        public int Height { get; set; } = 2;

        public int Sprite { get; set; }

        public string? Texture { get; set; }

        public string? GiantCropId { get; set; }
    }

    public sealed class DreamAnimal
    {
        public string Type { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string? SkinId { get; set; }

        public bool IsBaby { get; set; }

        public int TileX { get; set; }

        public int TileY { get; set; }
    }

    public sealed class DreamPet
    {
        public string PetType { get; set; } = string.Empty;

        public string Breed { get; set; } = "0";

        public string Name { get; set; } = string.Empty;

        public string? HatId { get; set; }

        public int TileX { get; set; }

        public int TileY { get; set; }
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

        /// <summary>v2.0.0: true when the animals' door stands open.</summary>
        public bool? AnimalDoorOpen { get; set; }

        /// <summary>v2.0.0: true when a horse lives in this stable.</summary>
        public bool? HasHorse { get; set; }

        /// <summary>v2.0.0: what swims in a fish pond, how many, and the net it wears.</summary>
        public string? PondFishId { get; set; }

        public int? PondFishCount { get; set; }

        public int? PondNetting { get; set; }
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

        /// <summary>v1.4.2: whether a brazier or campfire is burning; null for anything else and in older snapshots.</summary>
        public bool? IsLit { get; set; }

        /// <summary>v1.4.2: which way a mannequin looks.</summary>
        public int? Facing { get; set; }

        /// <summary>v1.4.2: what a mannequin wears, each piece as "(P)2" or, when it can be dyed, "(P)2|#RRGGBB".</summary>
        public List<string>? Outfit { get; set; }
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

        /// <summary>v2.0.0: true when moss grows on it.</summary>
        public bool? Moss { get; set; }
    }

    public sealed class DreamFruitTree
    {
        public int TileX { get; set; }

        public int TileY { get; set; }

        public string TreeId { get; set; } = "628";

        public int GrowthStage { get; set; } = 4;

        /// <summary>v2.0.0: how many fruits hang from it.</summary>
        public int? Fruit { get; set; }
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
