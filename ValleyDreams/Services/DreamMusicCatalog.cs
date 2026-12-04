using System;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData;

namespace ValleyDreams.Services
{
    public static class DreamMusicCatalog
    {
        public static readonly string[] TrackIds =
        {
            "auto",
            "none",
            "spring1",
            "spring2",
            "summer1",
            "summer2",
            "fall1",
            "fall2",
            "winter1",
            "CloudCountry",
            "distantBanjo",
            "grandpas_theme",
            "LibraryTheme",
            "WizardSong",
            "elliottPiano",
            "woodsTheme",
            "nightMarket",
            "breezy"
        };

        public static string NormalizeTrackId(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "auto";

            string trimmed = raw.Trim();
            foreach (string id in TrackIds)
            {
                if (string.Equals(id, trimmed, StringComparison.OrdinalIgnoreCase))
                    return id;
            }

            return "auto";
        }

        public static int IndexOf(string? trackId)
        {
            string norm = NormalizeTrackId(trackId);
            for (int i = 0; i < TrackIds.Length; i++)
            {
                if (string.Equals(TrackIds[i], norm, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return 0;
        }

        public static string GetDisplayName(IModHelper helper, string? trackId)
        {
            string norm = NormalizeTrackId(trackId);
            return helper.Translation.Get($"music.track.{norm}");
        }

        public static void ApplyTrackSafely(string? trackId)
        {
            string norm = NormalizeTrackId(trackId);
            if (norm == "auto")
            {
                RestoreLocationMusic();
                return;
            }

            if (norm == "none")
            {
                try
                {
                    Game1.changeMusicTrack("none", track_interruptable: false, MusicContext.Default);
                }
                catch
                {
                    // Ignore safe fallback
                }
                return;
            }

            try
            {
                if (Game1.soundBank != null && Game1.soundBank.Exists(norm))
                {
                    Game1.changeMusicTrack(norm, track_interruptable: false, MusicContext.Default);
                }
            }
            catch
            {
                // Ignore if sound cue unavailable
            }
        }

        public static void RestoreLocationMusic()
        {
            try
            {
                Game1.stopMusicTrack(MusicContext.Default);
                if (Game1.currentLocation != null && Game1.currentGameTime != null)
                    Game1.currentLocation.checkForMusic(Game1.currentGameTime);
            }
            catch
            {
                // Ignore safe fallback
            }
        }
    }
}
