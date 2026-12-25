using System;
using Microsoft.Xna.Framework;

namespace ValleyDreams.Watercolor
{
    /// <summary>v2.0.0: the ways of painting a view.</summary>
    public enum PaintTechnique
    {
        Watercolor,
        InkWash,
        Sunset,
        Moonlight,
        Sepia
    }

    /// <summary>v2.0.0: what the painter has to know before starting.</summary>
    internal sealed class PaintRequest
    {
        /// <summary>The long side of the finished painting, in pixels.</summary>
        public int LongSide { get; init; } = 1000;

        public int Seed { get; init; } = 5;

        public PaintTechnique Technique { get; init; }

        /// <summary>Where the brush touches the paper first, from 0 to 1 of the width and of the height.</summary>
        public Vector2 Focus { get; init; } = new(0.5f, 0.5f);

        /// <summary>How many times the brush touches the paper.</summary>
        public int Touches { get; init; } = 12;

        /// <summary>How much paper is left bare around the paint: 1 is what a big sheet takes.</summary>
        public float Margin { get; init; } = 1f;
    }

    /// <summary>v2.0.0: one touch of the brush: where, when (from 0 to 1 of the painting) and with which colour.</summary>
    internal readonly record struct PaintTouch(Vector2 Spot, float At, Color Tint);

    /// <summary>v2.0.0: a finished painting and the order in which it was made.</summary>
    internal sealed class Painting
    {
        /// <summary>In <see cref="Wash"/>, the alpha of the paper that never gets paint.</summary>
        public const byte Never = 255;

        public Painting(int width, int height, Color[] wash, Color[] pencil, PaintTouch[] touches)
        {
            Width = width;
            Height = height;
            Wash = wash;
            Pencil = pencil;
            Touches = touches;
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>The painting, paper included. The alpha is not transparency: it is when the paint gets there (0 first, 254 last).</summary>
        public Color[] Wash { get; }

        /// <summary>Only the pencil lines, ready to be drawn over the paper.</summary>
        public Color[] Pencil { get; }

        public PaintTouch[] Touches { get; }

        /// <summary>The finished painting as an ordinary picture, not bigger than that.</summary>
        public Color[] ToPicture(int longSide, out int width, out int height)
        {
            float fit = Math.Min(1f, longSide / (float)Math.Max(Width, Height));
            width = Math.Max(1, (int)MathF.Round(Width * fit));
            height = Math.Max(1, (int)MathF.Round(Height * fit));
            var picture = new Color[width * height];
            float stepX = Width / (float)width;
            float stepY = Height / (float)height;
            for (int y = 0; y < height; y++)
            {
                int top = (int)(y * stepY);
                int bottom = Math.Clamp((int)MathF.Ceiling((y + 1) * stepY), top + 1, Height);
                for (int x = 0; x < width; x++)
                {
                    int left = (int)(x * stepX);
                    int right = Math.Clamp((int)MathF.Ceiling((x + 1) * stepX), left + 1, Width);
                    int red = 0;
                    int green = 0;
                    int blue = 0;
                    for (int sy = top; sy < bottom; sy++)
                    {
                        for (int sx = left; sx < right; sx++)
                        {
                            Color paint = Wash[sy * Width + sx];
                            red += paint.R;
                            green += paint.G;
                            blue += paint.B;
                        }
                    }

                    int count = (bottom - top) * (right - left);
                    picture[y * width + x] = new Color(red / count, green / count, blue / count);
                }
            }

            return picture;
        }
    }
}
