using System;
using System.IO;
using Microsoft.Xna.Framework.Audio;
using StardewModdingAPI;
using StardewValley;

namespace ValleyDreams.Watercolor
{
    /// <summary>v2.0.0: the sounds of the painter, and a short lullaby for each season (harp and cello, recorded for the mod).</summary>
    internal static class DreamSounds
    {
        public const string Clouds = Prefix + "clouds";
        public const string Pencil = Prefix + "pencil";
        public const string Dive = Prefix + "dive";
        public const string Stamp = Prefix + "stamp";
        public const string Page = Prefix + "page";

        private const string Prefix = "Juxxan3.ValleyDreams_";
        private const string LullabyPrefix = Prefix + "lullaby_";
        private static readonly string[] Effects = { "clouds", "pencil", "dive", "stamp", "page", "brush1", "brush2", "brush3" };
        private static readonly string[] BrushCues = { Prefix + "brush1", Prefix + "brush2", Prefix + "brush3" };
        private static readonly string[] Seasons = { "spring", "summer", "fall", "winter" };

        /// <summary>Hands the recordings to the game. Call it once, when the game has started.</summary>
        public static void Register(IModHelper helper, IMonitor monitor)
        {
            foreach (string effect in Effects)
                Add(helper, monitor, Prefix + effect, effect, "Sound");
            foreach (string season in Seasons)
                Add(helper, monitor, LullabyPrefix + season, "lullaby_" + season, "Music");
        }

        public static string LullabyFor(string? season)
        {
            foreach (string known in Seasons)
            {
                if (string.Equals(known, season, StringComparison.OrdinalIgnoreCase))
                    return LullabyPrefix + known;
            }

            return LullabyPrefix + Seasons[0];
        }

        public static string BrushFor(int touch)
        {
            return BrushCues[Math.Abs(touch * 7 + touch / 3) % BrushCues.Length];
        }

        /// <summary>Plays the sound if this computer has it. The cue is only needed to cut it short.</summary>
        public static ICue? Play(string cueName)
        {
            try
            {
                if (Game1.soundBank != null && Game1.soundBank.Exists(cueName) && Game1.playSound(cueName, out ICue cue))
                    return cue;
            }
            catch (Exception)
            {
                // A computer without sound still gets to see the painting
                return null;
            }

            return null;
        }

        private static void Add(IModHelper helper, IMonitor monitor, string cueName, string fileName, string category)
        {
            try
            {
                string path = Path.Combine(helper.DirectoryPath, "assets", "Sounds", fileName + ".ogg");
                if (!File.Exists(path) || Game1.soundBank is null || Game1.audioEngine is null)
                    return;

                Game1.soundBank.AddCue(new CueDefinition(cueName, Read(path), Game1.audioEngine.GetCategoryIndex(category)));
            }
            catch (Exception ex)
            {
                monitor.Log($"[ValleyDreams] The dream will be silent: {fileName} could not be loaded ({ex.Message}).", LogLevel.Trace);
            }
        }

        private static SoundEffect Read(string path)
        {
            using FileStream stream = File.OpenRead(path);
            return SoundEffect.FromStream(stream, vorbis: true);
        }
    }
}
