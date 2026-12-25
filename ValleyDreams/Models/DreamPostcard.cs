using System.Collections.Generic;

namespace ValleyDreams.Models
{
    /// <summary>v2.0.0: a painting brought back from a dream, with what is written on it.</summary>
    public sealed class DreamPostcard
    {
        /// <summary>Also the name of its picture, without the ending.</summary>
        public string Id { get; set; } = string.Empty;

        public string DreamCode { get; set; } = string.Empty;

        public string FarmName { get; set; } = string.Empty;

        public string AuthorName { get; set; } = string.Empty;

        /// <summary>The season of the farm: it chooses the stamp.</summary>
        public string FarmSeason { get; set; } = "spring";

        /// <summary>The day of the visit, by the calendar of whoever visited.</summary>
        public string VisitSeason { get; set; } = "spring";

        public int VisitDay { get; set; } = 1;

        public int VisitYear { get; set; } = 1;

        public string Technique { get; set; } = "Watercolor";

        /// <summary>True if the player chose the view at the easel, false if it was painted when they woke up.</summary>
        public bool IsPaintedByHand { get; set; }

        public string Note { get; set; } = string.Empty;

        public string MadeAtUtc { get; set; } = string.Empty;
    }

    public sealed class DreamJournalFile
    {
        public string SchemaVersion { get; set; } = "1.0";

        public List<DreamPostcard> Cards { get; set; } = new();
    }
}
