using System;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ValleyDreams.Watercolor
{
    /// <summary>v2.0.0: the drawing paper: a square that repeats without a seam. Every painting is made on this very paper.</summary>
    internal static class PaperGrain
    {
        public const int Size = 512;

        public static readonly Color Cream = new(251, 245, 231);

        private static readonly Lazy<float[]> LazyGrain = new(Bake, LazyThreadSafetyMode.ExecutionAndPublication);
        private static Texture2D? _texture;

        /// <summary>0 in the hollows, 1 on the bumps.</summary>
        public static float[] Grain => LazyGrain.Value;

        /// <summary>How much light the paper gives back at that height of the grain.</summary>
        public static float Shade(float grain)
        {
            return 1f - 0.055f * (grain - 0.3f);
        }

        public static Texture2D GetTexture(GraphicsDevice device)
        {
            if (_texture is { IsDisposed: false })
                return _texture;

            float[] grain = Grain;
            var pixels = new Color[Size * Size];
            for (int i = 0; i < pixels.Length; i++)
            {
                float shade = Shade(grain[i]);
                pixels[i] = new Color((int)(Cream.R * shade), (int)(Cream.G * shade), (int)(Cream.B * shade));
            }

            _texture = new Texture2D(device, Size, Size);
            _texture.SetData(pixels);
            return _texture;
        }

        public static void Dispose()
        {
            _texture?.Dispose();
            _texture = null;
        }

        private static float[] Bake()
        {
            var random = new Random(41);
            float[] fine = Blur(Noise(random), 1);
            float[] coarse = Blur(Noise(random), 2);
            var grain = new float[Size * Size];
            for (int i = 0; i < grain.Length; i++)
                grain[i] = Math.Clamp(0.5f + ((fine[i] - 0.5f) * 3f + (coarse[i] - 0.5f) * 4f) * 0.55f, 0f, 1f);
            return grain;
        }

        private static float[] Noise(Random random)
        {
            var values = new float[Size * Size];
            for (int i = 0; i < values.Length; i++)
                values[i] = (float)random.NextDouble();
            return values;
        }

        private static float[] Blur(float[] values, int radius)
        {
            var result = new float[values.Length];
            float share = 1f / ((radius * 2 + 1) * (radius * 2 + 1));
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float sum = 0f;
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int line = ((y + dy) & (Size - 1)) * Size;
                        for (int dx = -radius; dx <= radius; dx++)
                            sum += values[line + ((x + dx) & (Size - 1))];
                    }

                    result[y * Size + x] = sum * share;
                }
            }

            return result;
        }
    }
}
