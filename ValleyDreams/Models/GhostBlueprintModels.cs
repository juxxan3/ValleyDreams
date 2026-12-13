using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyDreams.Models
{
    /// <summary>Layer filter for the Ghost Blueprint overlay (v1.3.0 Part 2).</summary>
    public enum BlueprintLayerFilter
    {
        All,
        Buildings,
        Flooring,
        DecorAndFences,
        Trees,
        FreeDecor,
        Terraforming
    }

    /// <summary>Persisted atomically in data/blueprint_SAVE.json (never in the save XML).</summary>
    public sealed class GhostBlueprintSaveFile
    {
        public string SchemaVersion { get; set; } = "1.0";

        public string DreamCode { get; set; } = string.Empty;

        public string FarmName { get; set; } = string.Empty;

        public string SourceFarmType { get; set; } = "0";

        public bool SameFarmType { get; set; }

        public bool IsVisible { get; set; } = true;

        public float Opacity { get; set; } = 0.55f;

        public BlueprintLayerFilter ActiveFilter { get; set; } = BlueprintLayerFilter.All;

        public bool IncludeEndgameBuildings { get; set; } = false;

        /// <summary>Informational: where the snapshot came from (cache/export folder), if known.</summary>
        public string SnapshotCachePath { get; set; } = string.Empty;

        /// <summary>Embedded copy of the snapshot, so the blueprint survives cache cleanup or deleted exports.</summary>
        public DreamFarmSnapshot? Snapshot { get; set; }

        public string ActivatedUtc { get; set; } = string.Empty;
    }

    /// <summary>
    /// Fully precomputed draw item: the renderer only reads these fields (no lookups, no allocations at 60 FPS).
    /// </summary>
    public sealed class GhostRenderItem
    {
        public BlueprintLayerFilter Category { get; set; }

        public int TileX { get; set; }

        public int TileY { get; set; }

        /// <summary>World pixel position of the sprite's top-left corner.</summary>
        public float PixelX { get; set; }

        public float PixelY { get; set; }

        public int WidthTiles { get; set; } = 1;

        public int HeightTiles { get; set; } = 1;

        public Texture2D? Texture { get; set; }

        public Rectangle SourceRect { get; set; }

        public float Scale { get; set; } = 4f;

        public bool Flipped { get; set; }

        public bool IsTabletop { get; set; }

        public float LayerDepth { get; set; }

        public string QualifiedItemId { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public bool IsPlaced { get; set; }

        public bool IsBlockedByOther { get; set; }

        public bool IsMissingModItem { get; set; }

        /// <summary>World pixel bounds used for viewport culling and outlines (footprint for buildings).</summary>
        public Rectangle WorldBounds { get; set; }

        /// <summary>Building door marker in world pixels (Width 0 when none).</summary>
        public Rectangle DoorMarker { get; set; }

        /// <summary>Terraforming outline kind: 0 ground/bridge, 1 water, 2 cliff/stone.</summary>
        public int TerrainKind { get; set; }

        /// <summary>Material key (Category|QualifiedItemId) linking the piece to the Bill of Materials.</summary>
        public string MaterialKey { get; set; } = string.Empty;

        public bool IsInterior { get; set; }

        /// <summary>Summary-only items (wallpaper and room floors) have nothing to draw on a tile.</summary>
        public bool IsRenderable { get; set; } = true;
    }

    public sealed class BlueprintProgressSummary
    {
        public int TotalItems { get; set; }

        public int PlacedItems { get; set; }

        public int MissingModItems { get; set; }

        public float CompletionPercent { get; set; }

        public int BuildingsPlaced { get; set; }

        public int BuildingsTotal { get; set; }

        public int FlooringPlaced { get; set; }

        public int FlooringTotal { get; set; }

        public int DecorPlaced { get; set; }

        public int DecorTotal { get; set; }

        public int TreesPlaced { get; set; }

        public int TreesTotal { get; set; }

        public int FreeDecorPlaced { get; set; }

        public int FreeDecorTotal { get; set; }

        public int InteriorsPlaced { get; set; }

        public int InteriorsTotal { get; set; }

        public List<MaterialRequirementEntry> Materials { get; set; } = new();
    }
}
