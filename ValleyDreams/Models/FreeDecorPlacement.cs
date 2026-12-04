using System.Collections.Generic;

namespace ValleyDreams.Models
{
    public sealed class FreeDecorPlacement
    {
        public string Id { get; set; } = string.Empty;

        public string LocationKey { get; set; } = "Farm";

        public string QualifiedItemId { get; set; } = "(O)395";

        public float WorldX { get; set; }

        public float WorldY { get; set; }

        public float Scale { get; set; } = 1.0f;

        public bool Flipped { get; set; }

        public string LayerMode { get; set; } = "tabletop";

        public int ElevationPx { get; set; }
    }

    public sealed class FreeDecorSaveFile
    {
        public string SchemaVersion { get; set; } = "1.0";

        public List<FreeDecorPlacement> Placements { get; set; } = new();
    }
}
