using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;

namespace ValleyDreams.Watercolor
{
    /// <summary>v2.0.0: the pictures of the dream itself (clouds, eyelids, brush, pencil, the travel journal).</summary>
    internal static class DreamscapeArt
    {
        /// <summary>The colour behind closed eyes.</summary>
        public static readonly Color Night = new(24, 19, 48);

        /// <summary>Where the tip of the brush and of the pencil is, from 0 to 1 of their picture.</summary>
        public static readonly Vector2 Tip = new(0.06f, 0.94f);

        public static readonly string[] Clouds = { "cloud1", "cloud2", "cloud3" };

        private static readonly Dictionary<string, Texture2D?> Loaded = new();
        private static IModHelper? _helper;
        private static IMonitor? _monitor;

        public static void Initialize(IModHelper helper, IMonitor monitor)
        {
            _helper = helper;
            _monitor = monitor;
        }

        /// <summary>The picture with that name, or null if its file is missing: whoever draws it does without.</summary>
        public static Texture2D? Get(string name)
        {
            if (Loaded.TryGetValue(name, out Texture2D? texture) && texture is not { IsDisposed: true })
                return texture;

            texture = null;
            try
            {
                texture = _helper?.ModContent.Load<Texture2D>($"assets/Painting/{name}.png");
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[ValleyDreams] A picture of the dream is missing ({name}): {ex.Message}", LogLevel.Trace);
            }

            Loaded[name] = texture;
            return texture;
        }
    }
}
