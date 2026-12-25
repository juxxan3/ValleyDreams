using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace ValleyDreams.Models
{
    public sealed class OwnedDreamRecord
    {
        public string DreamCode { get; set; } = string.Empty;

        public string EditToken { get; set; } = string.Empty;

        public string FarmName { get; set; } = string.Empty;

        public string AuthorName { get; set; } = string.Empty;

        public string ExportFolderName { get; set; } = string.Empty;

        public string ZipFileName { get; set; } = string.Empty;

        public string UpdatedAtUtc { get; set; } = string.Empty;

        public static string GenerateSecureEditToken()
        {
            byte[] bytes = RandomNumberGenerator.GetBytes(16);
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
    }

    public sealed class DreamUserPrefs
    {
        public HashSet<string> FavoriteIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> VisitedIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>v2.0.0: farms whose painting the player already saw being made from beginning to end.</summary>
        public HashSet<string> PaintedIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public string DefaultAuthorName { get; set; } = string.Empty;

        public string LastWelcomeMessage { get; set; } = string.Empty;

        public string MyDreamCode { get; set; } = string.Empty;

        public string MyCardThemeId { get; set; } = "parchment";

        public string MyCardStampId { get; set; } = "star";

        public List<string> MyCardTags { get; set; } = new() { "cozy" };

        public string MyMusicTrackId { get; set; } = "auto";

        public string MyHostArchetype { get; set; } = "BrightSocial";

        public string MyHostTourLine { get; set; } = string.Empty;

        public string LastSubmittedAtUtc { get; set; } = string.Empty;

        /// <summary>
        /// Player choice for Safe Farm Copy permission on exported cards. Null means
        /// "use DreamConfig.DefaultAllowFarmCopy" (default true).
        /// </summary>
        public bool? MyAllowFarmCopy { get; set; }

        public List<OwnedDreamRecord> OwnedDreams { get; set; } = new();

        public Dictionary<string, string> SaveBoundDreams { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
