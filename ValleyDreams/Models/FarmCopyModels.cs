using System.Collections.Generic;

namespace ValleyDreams.Models
{
    /// <summary>Layer toggles for Safe Farm Copy (v1.3.0).</summary>
    public sealed class FarmCopyOptions
    {
        public bool CopyFlooring { get; set; } = true;

        public bool CopyExteriorDecorAndFences { get; set; } = true;

        public bool CopyFreeDecor { get; set; } = true;

        public bool CopyTreesAndGrass { get; set; } = true;

        public bool CopyBuildings { get; set; } = true;

        /// <summary>Obelisks and Gold Clock are skipped by default so nobody skips the endgame by accident.</summary>
        public bool IncludeEndgameBuildings { get; set; } = false;

        public bool CopyFarmHouseInterior { get; set; } = true;

        public bool CopyShedInteriors { get; set; } = true;

        public bool CopyTerraforming { get; set; } = true;

        /// <summary>When farm types differ, still allow copying FarmHouse and Shed interiors.</summary>
        public bool AllowCrossFarmInteriorOnly { get; set; } = true;

        public bool AnyExteriorLayer =>
            CopyFlooring || CopyExteriorDecorAndFences || CopyFreeDecor || CopyTreesAndGrass || CopyBuildings || CopyTerraforming;

        public bool AnyInteriorLayer => CopyFarmHouseInterior || CopyShedInteriors;

        public static FarmCopyOptions InteriorsOnly() => new()
        {
            CopyFlooring = false,
            CopyExteriorDecorAndFences = false,
            CopyFreeDecor = true,
            CopyTreesAndGrass = false,
            CopyBuildings = false,
            IncludeEndgameBuildings = false,
            CopyFarmHouseInterior = true,
            CopyShedInteriors = true,
            CopyTerraforming = false,
            AllowCrossFarmInteriorOnly = true
        };

        /// <summary>Full restore used by the 1-click rollback (buildings are handled by the rollback ledger).</summary>
        public static FarmCopyOptions FullRestore() => new()
        {
            CopyFlooring = true,
            CopyExteriorDecorAndFences = true,
            CopyFreeDecor = true,
            CopyTreesAndGrass = true,
            CopyBuildings = false,
            IncludeEndgameBuildings = true,
            CopyFarmHouseInterior = true,
            CopyShedInteriors = true,
            CopyTerraforming = true,
            AllowCrossFarmInteriorOnly = true
        };
    }

    public static class MaterialCategories
    {
        public const string Flooring = "Flooring";
        public const string Building = "Building";
        public const string Furniture = "Furniture";
        public const string Craftable = "Craftable";
        public const string Tree = "Tree";
        public const string FreeDecor = "FreeDecor";
        public const string WallpaperFloor = "WallpaperFloor";
    }

    public sealed class MaterialRequirementEntry
    {
        public string QualifiedItemId { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        /// <summary>One of <see cref="MaterialCategories"/>.</summary>
        public string Category { get; set; } = MaterialCategories.Craftable;

        public int RequiredCount { get; set; }

        public int OwnedOrPlacedCount { get; set; }

        public bool IsMissingModItem { get; set; }

        public string SourceModId { get; set; } = string.Empty;

        /// <summary>Ghost Blueprint (Part 2): pieces of this material already placed at their exact target spot.</summary>
        public int PlacedCount { get; set; }

        /// <summary>Ghost Blueprint (Part 2): how many the player carries in the backpack right now.</summary>
        public int InInventoryCount { get; set; }

        /// <summary>Ghost Blueprint (Part 2): part of RequiredCount that belongs to the FarmHouse or Shed interiors.</summary>
        public int InteriorRequiredCount { get; set; }

        public int PendingCount => RequiredCount > PlacedCount ? RequiredCount - PlacedCount : 0;
    }

    public sealed class ModCompatibilityEntry
    {
        public string ModId { get; set; } = string.Empty;

        public string ModName { get; set; } = string.Empty;

        public bool IsInstalled { get; set; }

        public int AffectedItemCount { get; set; }
    }

    public sealed class FarmCopyPrecheckReport
    {
        public string DreamCode { get; set; } = string.Empty;

        public string FarmName { get; set; } = string.Empty;

        public bool CreatorAllowsCopy { get; set; }

        /// <summary>In Co-op only the Host may run a Direct Copy; farmhands get a clear warning.</summary>
        public bool IsHostPlayer { get; set; }

        public bool SameFarmType { get; set; }

        public string SourceFarmType { get; set; } = string.Empty;

        public string TargetFarmType { get; set; } = string.Empty;

        public bool CanCopyExterior { get; set; }

        public bool CanCopyInteriors { get; set; }

        public int ExistingAnimalsBuildingsCount { get; set; }

        public int ProtectedChestsOrMachinesCount { get; set; }

        public int MissingModItemCount { get; set; }

        public int EstimatedGoldCost { get; set; }

        public List<ModCompatibilityEntry> ModsReport { get; set; } = new();

        public List<MaterialRequirementEntry> MaterialsList { get; set; } = new();

        public List<string> Warnings { get; set; } = new();

        /// <summary>True when the copy is allowed to run at all (permission + host + at least one layer).</summary>
        public bool CanApply => CreatorAllowsCopy && IsHostPlayer && (CanCopyExterior || CanCopyInteriors);
    }

    public sealed class FarmCopyResult
    {
        public bool Success { get; set; }

        public string SummaryMessage { get; set; } = string.Empty;

        public int AppliedCount { get; set; }

        public int SkippedMissingModCount { get; set; }

        public int EvacuatedItemsCount { get; set; }

        public int MovingChestsSpawned { get; set; }

        public bool RollbackSaved { get; set; }

        public List<string> Notes { get; set; } = new();
    }

    /// <summary>Terrain patches applied on the real farm, persisted in data/applied_terrain_SAVE.json (never in the save XML).</summary>
    public sealed class AppliedTerrainSaveFile
    {
        public string SchemaVersion { get; set; } = "1.0";

        public string SourceDreamCode { get; set; } = string.Empty;

        public string FarmTypeId { get; set; } = "0";

        public string AppliedAtUtc { get; set; } = string.Empty;

        public List<int[]> Patches { get; set; } = new();
    }

    /// <summary>Something the copy placed, so the rollback removes it instead of handing it back as a free item.</summary>
    public sealed class CopyPlacedRecord
    {
        public string LocationKey { get; set; } = "Farm";

        /// <summary>Object, Furniture, Flooring, Tree or FruitTree.</summary>
        public string Kind { get; set; } = "Object";

        public int TileX { get; set; }

        public int TileY { get; set; }

        public string QualifiedItemId { get; set; } = string.Empty;
    }

    public sealed class ReturnedItemRecord
    {
        public string QualifiedItemId { get; set; } = string.Empty;

        public int Count { get; set; }
    }

    public sealed class MovingChestRecord
    {
        public string LocationName { get; set; } = "Farm";

        public int TileX { get; set; }

        public int TileY { get; set; }
    }

    /// <summary>v1.4.2: a weed, stone or twig of the farm.</summary>
    public sealed class ClearedNatureRecord
    {
        public string QualifiedItemId { get; set; } = string.Empty;

        public int TileX { get; set; }

        public int TileY { get; set; }

        public bool Flipped { get; set; }

        public int Stack { get; set; } = 1;

        /// <summary>How much a stone can still take: an ore vein needs several blows of the pickaxe.</summary>
        public int Toughness { get; set; }
    }

    /// <summary>v1.4.2: what one chest, machine, piece of furniture or mannequin held, and what the player had set on it, before the copy removed it.</summary>
    public sealed class ContainerContentsRecord
    {
        public string LocationKey { get; set; } = "Farm";

        /// <summary>Object or Furniture.</summary>
        public string Kind { get; set; } = "Object";

        public int TileX { get; set; }

        public int TileY { get; set; }

        public string QualifiedItemId { get; set; } = string.Empty;

        /// <summary>A machine whose product was finished and waiting to be picked up.</summary>
        public bool Ready { get; set; }

        public string? LastInputItemId { get; set; }

        public string? LastOutputRuleId { get; set; }

        /// <summary>What was written on a text sign.</summary>
        public string? Text { get; set; }

        /// <summary>Notes other mods keep on it, such as the name given to a chest.</summary>
        public Dictionary<string, string>? ModData { get; set; }

        public List<StoredItemRecord> Items { get; set; } = new();
    }

    /// <summary>A note about an item, never the item itself: that one waits in a Moving Chest.</summary>
    public sealed class StoredItemRecord
    {
        public string Slot { get; set; } = "items";

        public string Key { get; set; } = string.Empty;

        public int Stack { get; set; } = 1;
    }

    public sealed class MovingChestRegistryFile
    {
        public string SchemaVersion { get; set; } = "1.0";

        public List<MovingChestRecord> Chests { get; set; } = new();
    }

    public sealed class RollbackMetadata
    {
        public string CreatedAtUtc { get; set; } = string.Empty;

        public string FarmName { get; set; } = string.Empty;

        public string AppliedDreamCode { get; set; } = string.Empty;

        public string AppliedFarmName { get; set; } = string.Empty;

        public bool ApplyCompleted { get; set; }
    }

    /// <summary>Full pre-copy backup + ledger of what the copy changed, stored in data/rollback_SAVE.dream.json.</summary>
    public sealed class RollbackSaveFile
    {
        public string SchemaVersion { get; set; } = "1.0";

        /// <summary>v1.3.1+: 2 = ReturnedPlacedItems is trustworthy (0/missing = legacy v1.3.0 ledger, list was always empty).</summary>
        public int LedgerVersion { get; set; }

        public RollbackMetadata Metadata { get; set; } = new();

        public DreamFarmSnapshot Backup { get; set; } = new();

        public List<FreeDecorPlacement> FreeDecorBackup { get; set; } = new();

        public bool HadPreviousAppliedTerrain { get; set; }

        public AppliedTerrainSaveFile? PreviousAppliedTerrain { get; set; }

        public List<CopyPlacedRecord> PlacedByCopy { get; set; } = new();

        public List<DreamBuilding> AddedBuildings { get; set; } = new();

        public List<ReturnedItemRecord> ReturnedPlacedItems { get; set; } = new();

        public List<MovingChestRecord> MovingChests { get; set; } = new();

        /// <summary>v1.4.2: what every emptied container held, so the undo can put it back.</summary>
        public List<ContainerContentsRecord> Contents { get; set; } = new();

        /// <summary>v1.4.2: weeds, stones and twigs the copy cleared away.</summary>
        public List<ClearedNatureRecord> ClearedNature { get; set; } = new();
    }
}
