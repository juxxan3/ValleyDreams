using System;
using System.Threading.Tasks;

namespace ValleyDreams.Watercolor
{
    /// <summary>v2.0.0: soft random shapes: puddles of pigment, trembling edges, the grain of the paper.</summary>
    internal static class PaintNoise
    {
        /// <summary>A plane of values between 0 and 1 that change smoothly every <paramref name="step"/> pixels.</summary>
        public static float[] Field(int width, int height, int step, int seed, int octaves)
        {
            var field = new float[width * height];
            float amplitude = 1f;
            float total = 0f;
            for (int octave = 0; octave < octaves; octave++)
            {
                AddOctave(field, width, height, Math.Max(2, step >> octave), seed * 7919 + octave * 104729, amplitude);
                total += amplitude;
                amplitude *= 0.5f;
            }

            float scale = 1f / total;
            for (int i = 0; i < field.Length; i++)
                field[i] *= scale;
            return field;
        }

        public static float SmoothStep(float value, float from, float to)
        {
            float t = Math.Clamp((value - from) / (to - from), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        private static void AddOctave(float[] field, int width, int height, int step, int seed, float amplitude)
        {
            int columns = width / step + 3;
            int rows = height / step + 3;
            var random = new Random(seed);
            var lattice = new float[columns * rows];
            for (int i = 0; i < lattice.Length; i++)
                lattice[i] = (float)random.NextDouble();

            var cell = new int[width];
            var ease = new float[width];
            for (int x = 0; x < width; x++)
            {
                cell[x] = x / step;
                ease[x] = Ease(x % step / (float)step);
            }

            Parallel.For(0, height, y =>
            {
                int top = y / step * columns;
                int bottom = top + columns;
                float down = Ease(y % step / (float)step);
                int line = y * width;
                for (int x = 0; x < width; x++)
                {
                    int c = cell[x];
                    float across = ease[x];
                    float high = lattice[top + c] + (lattice[top + c + 1] - lattice[top + c]) * across;
                    float low = lattice[bottom + c] + (lattice[bottom + c + 1] - lattice[bottom + c]) * across;
                    field[line + x] += (high + (low - high) * down) * amplitude;
                }
            });
        }

        private static float Ease(float t)
        {
            return t * t * (3f - 2f * t);
        }
    }
}
