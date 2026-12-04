using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;

namespace ValleyDreams.Models
{
    public sealed class DreamHostAppearance
    {
        public static readonly string[] ValidArchetypes =
        {
            "BrightSocial",
            "GentleShy",
            "CalmWise",
            "ArtisticDreamer",
            "PracticalWorker",
            "ReservedArcane"
        };

        public string DisplayName { get; set; } = "Farmer";

        public bool IsMale { get; set; } = true;

        public int SkinIndex { get; set; }

        public int HairIndex { get; set; }

        public int AccessoryIndex { get; set; } = -1;

        public string HairColorHex { get; set; } = "#8B4513";

        public string EyeColorHex { get; set; } = "#4A7C59";

        public string PantsColorHex { get; set; } = "#2E4A7D";

        public string ShirtColorHex { get; set; } = "#FFFFFF";

        public string? ShirtItemId { get; set; }

        public string? PantsItemId { get; set; }

        public string? HatItemId { get; set; }

        public string? BootsItemId { get; set; }

        public string PersonalityArchetype { get; set; } = "BrightSocial";

        public string FollowGreetingLine { get; set; } = string.Empty;

        public List<string> TourNiceLines { get; set; } = new();

        public bool StartFollowingByDefault { get; set; } = true;

        public static string NormalizeArchetype(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "BrightSocial";

            string trimmed = raw.Trim();
            foreach (string valid in ValidArchetypes)
            {
                if (string.Equals(valid, trimmed, StringComparison.OrdinalIgnoreCase))
                    return valid;
            }

            return "BrightSocial";
        }

        public static string ColorToHex(Color c)
        {
            return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }

        public static Color ParseHexColor(string? hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex))
                return fallback;

            string clean = hex.Trim().TrimStart('#');
            if (clean.Length != 6)
                return fallback;

            if (byte.TryParse(clean.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
                byte.TryParse(clean.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
                byte.TryParse(clean.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            {
                return new Color(r, g, b);
            }

            return fallback;
        }
    }
}
