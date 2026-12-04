using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace ValleyDreams.Models
{
    public static class DreamCardProfile
    {
        public static readonly string[] ValidThemeIds =
        {
            "parchment",
            "sunny_meadow",
            "enchanted_forest",
            "coastal_breeze",
            "starry_night",
            "golden_sunset"
        };

        public static readonly string[] ValidStampIds =
        {
            "star",
            "coffee",
            "sunflower",
            "heart",
            "moon",
            "sprout",
            "gem",
            "crown"
        };

        public static readonly string[] ValidTagIds =
        {
            "cozy",
            "aesthetic",
            "vanilla",
            "modded",
            "mega_farm",
            "themed"
        };

        public const int MaxTags = 3;
        public const int MaxWelcomeLength = 120;

        public static string NormalizeThemeId(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return "parchment";

            string clean = id.Trim().ToLowerInvariant();
            foreach (string valid in ValidThemeIds)
            {
                if (valid == clean)
                    return valid;
            }

            return "parchment";
        }

        public static string NormalizeStampId(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return "star";

            string clean = id.Trim().ToLowerInvariant();
            foreach (string valid in ValidStampIds)
            {
                if (valid == clean)
                    return valid;
            }

            return "star";
        }

        public static List<string> NormalizeTags(IEnumerable<string>? tags)
        {
            var result = new List<string>();
            if (tags == null)
                return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in tags)
            {
                if (result.Count >= MaxTags)
                    break;

                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                string clean = raw.Trim().ToLowerInvariant();
                bool isValid = false;
                foreach (string valid in ValidTagIds)
                {
                    if (valid == clean)
                    {
                        isValid = true;
                        break;
                    }
                }

                if (isValid && seen.Add(clean))
                    result.Add(clean);
            }

            return result;
        }

        public static string GenerateStableDreamCode(string? seed)
        {
            string input = string.IsNullOrWhiteSpace(seed) ? "valley_dreams_default" : seed.Trim().ToLowerInvariant();
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            uint partA = (BitConverter.ToUInt32(hash, 0) % 9000u) + 1000u;
            uint partB = (BitConverter.ToUInt32(hash, 4) % 9000u) + 1000u;
            return $"VD-{partA:D4}-{partB:D4}";
        }

        public static string GenerateRandomDreamCode()
        {
            int partA = RandomNumberGenerator.GetInt32(1000, 10000);
            int partB = RandomNumberGenerator.GetInt32(1000, 10000);
            return $"VD-{partA:D4}-{partB:D4}";
        }

        public static string NormalizeDreamCode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            var sb = new StringBuilder();
            foreach (char c in raw.Trim().ToUpperInvariant())
            {
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
            }

            string compact = sb.ToString();
            if (compact.StartsWith("VD", StringComparison.Ordinal))
                compact = compact.Substring(2);

            if (compact.Length == 8)
                return $"VD-{compact.Substring(0, 4)}-{compact.Substring(4, 4)}";

            string upper = raw.Trim().ToUpperInvariant();
            return upper.StartsWith("VD-", StringComparison.Ordinal) ? upper : string.Empty;
        }

        public static bool LooksLikeDreamCode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string normalized = NormalizeDreamCode(raw);
            return normalized.Length == 12 &&
                   normalized.StartsWith("VD-", StringComparison.Ordinal) &&
                   normalized[7] == '-';
        }
    }
}
