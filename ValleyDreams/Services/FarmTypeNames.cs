using System;
using System.Text;
using StardewModdingAPI;
using StardewValley;

namespace ValleyDreams.Services
{
    /// <summary>Maps a FarmTypeId (0..6, MeadowlandsFarm or a custom mod farm id) to a friendly localized name (v1.3.0).</summary>
    public static class FarmTypeNames
    {
        /// <summary>Farm type of the loaded save, or empty when no save is loaded.</summary>
        public static string CurrentId => Context.IsWorldReady ? Normalize(Game1.GetFarmTypeID()) : string.Empty;

        /// <summary>v1.3.1 (M11): a missing id stays "" (unknown); it is never assumed to be the Standard farm ("0").</summary>
        public static string Normalize(string? farmTypeId)
        {
            return string.IsNullOrWhiteSpace(farmTypeId) ? string.Empty : farmTypeId.Trim();
        }

        /// <summary>False for cloud stubs (not downloaded yet) and old snapshots that never recorded their map.</summary>
        public static bool IsKnown(string? farmTypeId)
        {
            return !string.IsNullOrWhiteSpace(farmTypeId);
        }

        /// <summary>True when the given (known) farm type equals the farm type of the loaded save.</summary>
        public static bool MatchesCurrent(string? farmTypeId)
        {
            string current = CurrentId;
            return IsKnown(farmTypeId) && current.Length > 0 && string.Equals(Normalize(farmTypeId), current, StringComparison.OrdinalIgnoreCase);
        }

        public static string Localize(ITranslationHelper translation, string? farmTypeId)
        {
            if (!IsKnown(farmTypeId))
                return translation.Get("farmtype.unknown").ToString();

            string id = Normalize(farmTypeId);
            switch (id)
            {
                case "0":
                case "1":
                case "2":
                case "3":
                case "4":
                case "5":
                case "6":
                case "MeadowlandsFarm":
                    return translation.Get("farmtype." + id).ToString();
            }

            string clean = CleanCustomName(id);
            return string.IsNullOrWhiteSpace(clean) ? translation.Get("farmtype.custom").ToString() : clean;
        }

        /// <summary>"Author.ModName_CoolFarm" becomes "CoolFarm"-like readable text using only bitmap-safe characters.</summary>
        private static string CleanCustomName(string id)
        {
            string tail = id;
            int cut = Math.Max(tail.LastIndexOf('/'), tail.LastIndexOf('\\'));
            if (cut >= 0 && cut < tail.Length - 1)
                tail = tail.Substring(cut + 1);
            int dot = tail.LastIndexOf('.');
            if (dot >= 0 && dot < tail.Length - 1)
                tail = tail.Substring(dot + 1);

            var sb = new StringBuilder(tail.Length + 4);
            char prev = ' ';
            foreach (char c in tail)
            {
                char ch = c == '_' || c == '-' ? ' ' : c;
                if (!(char.IsLetterOrDigit(ch) || ch == ' '))
                    continue;
                if (ch != ' ' && char.IsUpper(ch) && char.IsLower(prev))
                    sb.Append(' ');
                if (ch == ' ' && prev == ' ')
                    continue;
                sb.Append(ch);
                prev = ch;
            }

            string result = sb.ToString().Trim();
            return result.Length > 28 ? result.Substring(0, 28).Trim() : result;
        }
    }
}
