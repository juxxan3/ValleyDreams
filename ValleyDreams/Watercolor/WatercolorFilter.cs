using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace ValleyDreams.Watercolor
{
    /// <summary>
    /// v2.0.0: turns a picture into a watercolour: flat washes that tremble at the edges, puddles of pigment, blooms of clean
    /// water, the grain of the paper and some pencil under it all. It knows nothing about the game: it can work in the background.
    /// </summary>
    internal static class WatercolorFilter
    {
        private const int CellSize = 8;
        private static readonly Vector3 Graphite = new(88f / 255f, 76f / 255f, 80f / 255f);
        private static readonly Vector3 InkBlack = new(38f / 255f, 36f / 255f, 58f / 255f);
        private static readonly Vector3 SepiaInk = new(74f / 255f, 46f / 255f, 30f / 255f);

        public static Painting Paint(Color[] source, int sourceWidth, int sourceHeight, PaintRequest request)
        {
            float fit = Math.Min(1f, request.LongSide / (float)Math.Max(sourceWidth, sourceHeight));
            int width = Math.Max(16, (int)MathF.Round(sourceWidth * fit));
            int height = Math.Max(16, (int)MathF.Round(sourceHeight * fit));
            int count = width * height;
            int seed = request.Seed;
            float unit = Math.Clamp(Math.Max(width, height) / 1000f, 0.55f, 1.2f);

            var red = new byte[count];
            var green = new byte[count];
            var blue = new byte[count];
            Resize(source, sourceWidth, sourceHeight, red, green, blue, width, height);

            Flatten(red, green, blue, width, height, 4);
            float[] pencil = SketchLines(red, green, blue, width, height, seed, unit);
            Flatten(red, green, blue, width, height, 3);
            Flatten(red, green, blue, width, height, 2);

            // The hand trembles: every wash ends a little away from where it should
            float[] driftX = Drift(width, height, seed, unit);
            float[] driftY = Drift(width, height, seed + 1, unit);
            float[] r = Move(red, driftX, driftY, width, height);
            float[] g = Move(green, driftX, driftY, width, height);
            float[] b = Move(blue, driftX, driftY, width, height);
            r = Blur(r, width, height, 1);
            g = Blur(g, width, height, 1);
            b = Blur(b, width, height, 1);
            pencil = Move(pencil, driftX, driftY, width, height, 0.5f);

            float[] edge = Edges(r, g, b, width, height);
            float[] water = Water(edge, width, height, seed, unit);
            float[] gaps = PaintNoise.Field(width, height, Scaled(18, unit), seed + 9, 3);
            float[] shoreWide = PaintNoise.Field(width, height, Scaled(70, unit), seed + 7, 3);
            float[] shoreFine = PaintNoise.Field(width, height, Scaled(8, unit), seed + 8, 2);
            float[] grain = PaperGrain.Grain;
            float[] arrival = Arrival(edge, width, height, request, r, g, b, out PaintTouch[] touches);
            float[] ripple = PaintNoise.Field(width, height, Scaled(11, unit), seed + 13, 2);

            var wash = new Color[count];
            var lines = new Color[count];
            float margin = request.Margin * unit;
            Vector3 lead = request.Technique switch
            {
                PaintTechnique.InkWash => InkBlack,
                PaintTechnique.Moonlight => InkBlack,
                PaintTechnique.Sepia => SepiaInk,
                _ => Graphite
            };
            bool isPenDrawing = request.Technique is PaintTechnique.InkWash or PaintTechnique.Sepia;
            float underPaint = isPenDrawing ? 0.80f : 0.46f;
            var cream = new Vector3(PaperGrain.Cream.R / 255f, PaperGrain.Cream.G / 255f, PaperGrain.Cream.B / 255f);

            Parallel.For(0, height, y =>
            {
                int grainLine = (y & (PaperGrain.Size - 1)) * PaperGrain.Size;
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    float bump = grain[grainLine + (x & (PaperGrain.Size - 1))];
                    Vector3 paper = cream * PaperGrain.Shade(bump);

                    int toSide = Math.Min(Math.Min(x, width - 1 - x), Math.Min(y, height - 1 - y));
                    float corner = Math.Min(x, width - 1 - x) / (float)width * (Math.Min(y, height - 1 - y) / (float)height);
                    float shore = (14f + 52f * shoreWide[i] + 14f * (shoreFine[i] - 0.5f) + 26f * MathF.Exp(-corner * 160f)) * margin;
                    float inside = toSide - shore;
                    float cover = PaintNoise.SmoothStep(inside, 0f, 3.2f);

                    var colour = new Vector3(r[i], g[i], b[i]);
                    colour = Tint(colour, request.Technique, x / (float)width, y / (float)height);
                    float light = Light(colour);
                    float density = water[i] * (1f + 0.62f * edge[i]) * (1f + (bump - 0.5f) * (0.30f + 0.35f * (1f - light)));
                    density = Math.Clamp(density, 0f, 1.6f);
                    Vector3 pigment = Soak(colour, light, density);

                    float gap = PaintNoise.SmoothStep(edge[i], 0.20f, 0.55f) * PaintNoise.SmoothStep(gaps[i], 0.56f, 0.70f) * 0.8f;
                    pigment += (Vector3.One - pigment) * gap;
                    float rim = (inside - 4f) / 3.2f;
                    pigment *= 1f - 0.20f * MathF.Exp(-rim * rim) * cover;

                    Vector3 result = paper * (1f - cover) + paper * pigment * cover;

                    // The drawing goes a little further than the paint, and the paint hides part of it
                    float reach = Math.Max(cover, Math.Clamp(1f + inside / (20f * unit), 0f, 1f)) * PaintNoise.SmoothStep(toSide, 6f, 16f);
                    float line = pencil[i] * reach * (0.62f + 0.38f * bump);
                    result = Vector3.Lerp(result, lead, line * underPaint);
                    line *= 0.88f;
                    lines[i] = new Color(lead.X * line, lead.Y * line, lead.Z * line, line);

                    byte when = Painting.Never;
                    if (cover > 0.004f)
                    {
                        // Watercolours are painted from light to dark: first the ground, then the roofs and the trees over it
                        float at = arrival[i] * 0.80f + (1f - light) * 0.20f + (ripple[i] - 0.5f) * 0.05f + (bump - 0.5f) * 0.014f;
                        when = (byte)Math.Clamp((int)(at * 250f), 0, 254);
                    }

                    wash[i] = ToColor(result, when);
                }
            });

            Splash(wash, r, g, b, width, height, request, unit, cream, grain);
            if (request.Technique == PaintTechnique.Moonlight)
                LightFireflies(wash, width, height, seed, unit);

            return new Painting(width, height, wash, lines, touches);
        }

        private static int Scaled(int step, float unit)
        {
            return Math.Max(2, (int)MathF.Round(step * unit));
        }

        private static float Light(Vector3 colour)
        {
            return colour.X * 0.30f + colour.Y * 0.59f + colour.Z * 0.11f;
        }

        private static Color ToColor(Vector3 colour, byte alpha)
        {
            return new Color(
                (byte)Math.Clamp((int)(colour.X * 255f + 0.5f), 0, 255),
                (byte)Math.Clamp((int)(colour.Y * 255f + 0.5f), 0, 255),
                (byte)Math.Clamp((int)(colour.Z * 255f + 0.5f), 0, 255),
                alpha);
        }

        /// <summary>What light gets back through that much pigment: thin washes let the paper through, thick ones are darker.</summary>
        private static Vector3 Soak(Vector3 colour, float light, float density)
        {
            return new Vector3(
                MathF.Pow(Math.Clamp(light + (colour.X - light) * 1.10f, 0.03f, 1f), density),
                MathF.Pow(Math.Clamp(light + (colour.Y - light) * 1.10f, 0.03f, 1f), density),
                MathF.Pow(Math.Clamp(light + (colour.Z - light) * 1.10f, 0.03f, 1f), density));
        }

        private static Vector3 Tint(Vector3 colour, PaintTechnique technique, float across, float down)
        {
            float light = Light(colour);
            switch (technique)
            {
                case PaintTechnique.InkWash:
                {
                    // Ink for everything, except what is red: roofs, berries, a heart on a mailbox
                    float warmth = Math.Clamp((colour.X - Math.Max(colour.Y, colour.Z * 1.05f) - 0.10f) * 4.2f, 0f, 1f);
                    Vector3 ink = Vector3.Lerp(new Vector3(0.12f, 0.15f, 0.25f), Vector3.One, MathF.Pow(light, 0.72f));
                    return Vector3.Lerp(ink, colour, warmth);
                }

                case PaintTechnique.Sunset:
                {
                    Vector3 dusk = Ramp(light, new Vector3(0.24f, 0.13f, 0.34f), new Vector3(0.84f, 0.38f, 0.38f), new Vector3(1f, 0.87f, 0.58f));
                    Vector3 glow = Vector3.Lerp(dusk, colour * new Vector3(1.12f, 0.86f, 0.80f), 0.36f);
                    float late = across * 0.55f + down * 0.45f;
                    glow = Vector3.Lerp(glow, new Vector3(1f, 0.80f, 0.42f), 0.34f * Math.Clamp(1f - late * 1.9f, 0f, 1f));
                    return Vector3.Lerp(glow, glow * new Vector3(0.70f, 0.52f, 0.86f), Math.Clamp(late * 1.7f - 0.75f, 0f, 0.62f));
                }

                case PaintTechnique.Moonlight:
                {
                    Vector3 night = Ramp(light, new Vector3(0.05f, 0.07f, 0.21f), new Vector3(0.24f, 0.34f, 0.60f), new Vector3(0.80f, 0.89f, 0.98f));
                    float lamp = Math.Clamp((Math.Min(colour.X, colour.Y) - colour.Z - 0.28f) * 2.2f, 0f, 1f) * Math.Clamp((light - 0.55f) * 3f, 0f, 1f);
                    night = Vector3.Lerp(night, colour * 0.62f, 0.07f);
                    return Vector3.Lerp(night, new Vector3(0.98f, 0.88f, 0.55f), lamp * 0.34f);
                }

                case PaintTechnique.Sepia:
                {
                    Vector3 old = Ramp(light, new Vector3(0.23f, 0.14f, 0.09f), new Vector3(0.64f, 0.47f, 0.31f), new Vector3(0.98f, 0.92f, 0.79f));
                    return Vector3.Lerp(old, colour, 0.08f);
                }

                default:
                    return colour;
            }
        }

        private static Vector3 Ramp(float light, Vector3 dark, Vector3 middle, Vector3 bright)
        {
            return light < 0.5f ? Vector3.Lerp(dark, middle, light * 2f) : Vector3.Lerp(middle, bright, light * 2f - 1f);
        }

        private static void Resize(Color[] source, int sourceWidth, int sourceHeight, byte[] red, byte[] green, byte[] blue, int width, int height)
        {
            Parallel.For(0, height, y =>
            {
                int top = (int)((long)y * sourceHeight / height);
                int bottom = Math.Max(top + 1, (int)(((long)y + 1) * sourceHeight / height));
                for (int x = 0; x < width; x++)
                {
                    int left = (int)((long)x * sourceWidth / width);
                    int right = Math.Max(left + 1, (int)(((long)x + 1) * sourceWidth / width));
                    int r = 0;
                    int g = 0;
                    int b = 0;
                    for (int sy = top; sy < bottom; sy++)
                    {
                        for (int sx = left; sx < right; sx++)
                        {
                            Color pixel = source[sy * sourceWidth + sx];
                            r += pixel.R;
                            g += pixel.G;
                            b += pixel.B;
                        }
                    }

                    int area = (bottom - top) * (right - left);
                    int i = y * width + x;
                    red[i] = (byte)(r / area);
                    green[i] = (byte)(g / area);
                    blue[i] = (byte)(b / area);
                }
            });
        }

        /// <summary>Keeps shapes and drops detail: each point takes the colour of the calmest of the four squares around it.</summary>
        private static void Flatten(byte[] red, byte[] green, byte[] blue, int width, int height, int radius)
        {
            int stride = width + 1;
            var sumR = new int[stride * (height + 1)];
            var sumG = new int[sumR.Length];
            var sumB = new int[sumR.Length];
            var sumL = new int[sumR.Length];
            var sumLL = new long[sumR.Length];
            for (int y = 0; y < height; y++)
            {
                int r = 0;
                int g = 0;
                int b = 0;
                int l = 0;
                long ll = 0;
                int above = y * stride + 1;
                int here = above + stride;
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    int light = (red[i] * 77 + green[i] * 151 + blue[i] * 28) >> 8;
                    r += red[i];
                    g += green[i];
                    b += blue[i];
                    l += light;
                    ll += light * light;
                    sumR[here + x] = sumR[above + x] + r;
                    sumG[here + x] = sumG[above + x] + g;
                    sumB[here + x] = sumB[above + x] + b;
                    sumL[here + x] = sumL[above + x] + l;
                    sumLL[here + x] = sumLL[above + x] + ll;
                }
            }

            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    float calmest = float.MaxValue;
                    int bestA = 0;
                    int bestB = 0;
                    int bestC = 0;
                    int bestD = 0;
                    int bestArea = 1;
                    for (int square = 0; square < 4; square++)
                    {
                        int x0 = Math.Max(0, (square & 1) == 0 ? x - radius : x);
                        int x1 = Math.Min(width, (square & 1) == 0 ? x + 1 : x + radius + 1);
                        int y0 = Math.Max(0, (square & 2) == 0 ? y - radius : y);
                        int y1 = Math.Min(height, (square & 2) == 0 ? y + 1 : y + radius + 1);
                        int a = y0 * stride + x0;
                        int b = y0 * stride + x1;
                        int c = y1 * stride + x0;
                        int d = y1 * stride + x1;
                        int area = (x1 - x0) * (y1 - y0);
                        float mean = (sumL[d] - sumL[b] - sumL[c] + sumL[a]) / (float)area;
                        float variance = (sumLL[d] - sumLL[b] - sumLL[c] + sumLL[a]) / (float)area - mean * mean;
                        if (variance >= calmest)
                            continue;

                        calmest = variance;
                        bestA = a;
                        bestB = b;
                        bestC = c;
                        bestD = d;
                        bestArea = area;
                    }

                    int i = y * width + x;
                    red[i] = (byte)((sumR[bestD] - sumR[bestB] - sumR[bestC] + sumR[bestA]) / bestArea);
                    green[i] = (byte)((sumG[bestD] - sumG[bestB] - sumG[bestC] + sumG[bestA]) / bestArea);
                    blue[i] = (byte)((sumB[bestD] - sumB[bestB] - sumB[bestC] + sumB[bestA]) / bestArea);
                }
            });
        }

        private static float[] Drift(int width, int height, int seed, float unit)
        {
            float[] wide = PaintNoise.Field(width, height, Scaled(30, unit), seed, 3);
            float[] fine = PaintNoise.Field(width, height, Scaled(9, unit), seed + 11, 2);
            for (int i = 0; i < wide.Length; i++)
                wide[i] = (wide[i] - 0.5f) * 8f * unit + (fine[i] - 0.5f) * 2.4f;
            return wide;
        }

        private static float[] Move(byte[] plane, float[] driftX, float[] driftY, int width, int height)
        {
            var moved = new float[plane.Length];
            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    int sx = Math.Clamp(x + (int)MathF.Round(driftX[i]), 0, width - 1);
                    int sy = Math.Clamp(y + (int)MathF.Round(driftY[i]), 0, height - 1);
                    moved[i] = plane[sy * width + sx] / 255f;
                }
            });
            return moved;
        }

        private static float[] Move(float[] plane, float[] driftX, float[] driftY, int width, int height, float share)
        {
            var moved = new float[plane.Length];
            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    int sx = Math.Clamp(x + (int)MathF.Round(driftX[i] * share), 0, width - 1);
                    int sy = Math.Clamp(y + (int)MathF.Round(driftY[i] * share), 0, height - 1);
                    moved[i] = plane[sy * width + sx];
                }
            });
            return moved;
        }

        private static float[] Blur(float[] plane, int width, int height, int radius)
        {
            var across = new float[plane.Length];
            float share = 1f / (radius * 2 + 1);
            Parallel.For(0, height, y =>
            {
                int line = y * width;
                for (int x = 0; x < width; x++)
                {
                    float sum = 0f;
                    for (int d = -radius; d <= radius; d++)
                        sum += plane[line + Math.Clamp(x + d, 0, width - 1)];
                    across[line + x] = sum * share;
                }
            });

            var result = new float[plane.Length];
            Parallel.For(0, height, y =>
            {
                int line = y * width;
                for (int d = -radius; d <= radius; d++)
                {
                    int from = Math.Clamp(y + d, 0, height - 1) * width;
                    for (int x = 0; x < width; x++)
                        result[line + x] += across[from + x] * share;
                }
            });
            return result;
        }

        /// <summary>Where one wash ends and the next begins, in light or in colour.</summary>
        private static float[] Edges(float[] r, float[] g, float[] b, int width, int height)
        {
            var edge = new float[r.Length];
            Parallel.For(1, height - 1, y =>
            {
                for (int x = 1; x < width - 1; x++)
                {
                    int i = y * width + x;
                    float sum = Square(r[i + 1] - r[i - 1]) + Square(g[i + 1] - g[i - 1]) + Square(b[i + 1] - b[i - 1]) +
                                Square(r[i + width] - r[i - width]) + Square(g[i + width] - g[i - width]) + Square(b[i + width] - b[i - width]);
                    edge[i] = MathF.Sqrt(sum);
                }
            });

            edge = Blur(edge, width, height, 1);
            for (int i = 0; i < edge.Length; i++)
                edge[i] = Math.Min(1f, edge[i] * 2.1f);
            return edge;
        }

        private static float Square(float value)
        {
            return value * value;
        }

        /// <summary>How much pigment every spot got: puddles, veils, and drops of clean water that pushed it away.</summary>
        private static float[] Water(float[] edge, int width, int height, int seed, float unit)
        {
            float[] puddle = PaintNoise.Field(width, height, Scaled(120, unit), seed + 2, 4);
            float[] veil = PaintNoise.Field(width, height, Scaled(34, unit), seed + 3, 3);
            var density = new float[puddle.Length];
            for (int i = 0; i < density.Length; i++)
                density[i] = 0.66f * (0.62f + 0.76f * puddle[i]) * (0.86f + 0.28f * veil[i]);

            var random = new Random(seed + 20);
            for (int drop = 0; drop < 11; drop++)
            {
                // The drops fall on open ground: over a roof or the crops they would wash the drawing away
                float centreX = 0f;
                float centreY = 0f;
                float calmest = float.MaxValue;
                for (int tries = 0; tries < 9; tries++)
                {
                    int x = random.Next(width);
                    int y = random.Next(height);
                    float busy = Busyness(edge, width, height, x, y, (int)(44f * unit));
                    if (busy >= calmest)
                        continue;

                    calmest = busy;
                    centreX = x;
                    centreY = y;
                }

                float size = (18f + 40f * (float)random.NextDouble()) * unit;
                int left = Math.Max(0, (int)(centreX - size * 1.6f));
                int right = Math.Min(width, (int)(centreX + size * 1.6f));
                int top = Math.Max(0, (int)(centreY - size * 1.6f));
                int bottom = Math.Min(height, (int)(centreY + size * 1.6f));
                for (int y = top; y < bottom; y++)
                {
                    for (int x = left; x < right; x++)
                    {
                        int i = y * width + x;
                        float away = MathF.Sqrt(Square(x - centreX) + Square(y - centreY)) / size + (veil[i] - 0.5f) * 0.9f;
                        float ring = (away - 1f) / 0.07f;
                        density[i] *= 1f - 0.27f * (1f - PaintNoise.SmoothStep(away, 0.7f, 1f)) + 0.26f * MathF.Exp(-ring * ring);
                    }
                }
            }

            return density;
        }

        private static float Busyness(float[] edge, int width, int height, int centreX, int centreY, int radius)
        {
            float sum = 0f;
            int taken = 0;
            for (int y = Math.Max(0, centreY - radius); y < Math.Min(height, centreY + radius); y += 6)
            {
                for (int x = Math.Max(0, centreX - radius); x < Math.Min(width, centreX + radius); x += 6)
                {
                    sum += edge[y * width + x];
                    taken++;
                }
            }

            return sum / Math.Max(1, taken);
        }

        /// <summary>The outlines of the shapes, one pencil line wide, pressed more here than there.</summary>
        private static float[] SketchLines(byte[] red, byte[] green, byte[] blue, int width, int height, int seed, float unit)
        {
            int count = red.Length;
            var slopeX = new float[count];
            var slopeY = new float[count];
            var steep = new float[count];
            Parallel.For(1, height - 1, y =>
            {
                for (int x = 1; x < width - 1; x++)
                {
                    int i = y * width + x;
                    float best = 0f;
                    for (int channel = 0; channel < 3; channel++)
                    {
                        byte[] plane = channel == 0 ? red : channel == 1 ? green : blue;
                        float across = plane[i + 1] * 2 + plane[i + 1 - width] + plane[i + 1 + width] - plane[i - 1] * 2 - plane[i - 1 - width] - plane[i - 1 + width];
                        float down = plane[i + width] * 2 + plane[i + width - 1] + plane[i + width + 1] - plane[i - width] * 2 - plane[i - width - 1] - plane[i - width + 1];
                        float size = across * across + down * down;
                        if (size <= best)
                            continue;

                        best = size;
                        slopeX[i] = across;
                        slopeY[i] = down;
                    }

                    steep[i] = MathF.Sqrt(best) / 1020f;
                }
            });

            var line = new float[count];
            float[] hand = PaintNoise.Field(width, height, Scaled(22, unit), seed + 6, 3);
            Parallel.For(1, height - 1, y =>
            {
                for (int x = 1; x < width - 1; x++)
                {
                    int i = y * width + x;
                    float here = steep[i];
                    if (here < 0.07f)
                        continue;

                    // Only the crest of each edge leaves a mark
                    int side = Math.Abs(slopeX[i]) > Math.Abs(slopeY[i]) * 2.4f ? 1
                        : Math.Abs(slopeY[i]) > Math.Abs(slopeX[i]) * 2.4f ? width
                        : slopeX[i] * slopeY[i] > 0f ? width + 1 : width - 1;
                    if (here < steep[i - side] || here <= steep[i + side])
                        continue;

                    line[i] = PaintNoise.SmoothStep(here, 0.07f, 0.26f) * (0.25f + 0.75f * PaintNoise.SmoothStep(hand[i], 0.36f, 0.62f));
                }
            });

            float[] soft = Blur(line, width, height, 1);
            for (int i = 0; i < count; i++)
                soft[i] = Math.Min(1f, line[i] * 0.55f + soft[i] * 1.35f);
            return soft;
        }

        /// <summary>
        /// When the paint gets to every spot. The brush touches the paper in a few places, one after another, and from each of
        /// them the water runs fast inside a shape and slowly across its edge, so roofs, ponds and trees fill up one by one.
        /// </summary>
        private static float[] Arrival(
            float[] edge,
            int width,
            int height,
            PaintRequest request,
            float[] r,
            float[] g,
            float[] b,
            out PaintTouch[] touches)
        {
            int columns = (width + CellSize - 1) / CellSize;
            int rows = (height + CellSize - 1) / CellSize;
            var cost = new float[columns * rows];
            var random = new Random(request.Seed + 77);
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    float sum = 0f;
                    int taken = 0;
                    for (int y = row * CellSize; y < Math.Min(height, (row + 1) * CellSize); y += 2)
                    {
                        for (int x = column * CellSize; x < Math.Min(width, (column + 1) * CellSize); x += 2)
                        {
                            sum += edge[y * width + x];
                            taken++;
                        }
                    }

                    float busy = sum / Math.Max(1, taken);
                    cost[row * columns + column] = (0.35f + 26f * busy * busy + 5f * busy) * (0.66f + 0.68f * (float)random.NextDouble());
                }
            }

            int[] seeds = ChooseTouches(columns, rows, request, random);
            var starts = new float[seeds.Length];
            for (int i = 0; i < seeds.Length; i++)
                starts[i] = i * 0.70f / Math.Max(1, seeds.Length - 1);

            // The slowest patch has to be ready when the painting is: water runs as fast as it takes
            float[] reach = Spread(cost, columns, rows, seeds, new float[seeds.Length], 1f);
            float farthest = 0.001f;
            foreach (float distance in reach)
                farthest = Math.Max(farthest, distance);

            float pace = 0.52f / farthest;
            float[] times = Spread(cost, columns, rows, seeds, starts, pace);
            for (int attempt = 0; attempt < 4 && Highest(times) > 0.985f; attempt++)
            {
                pace *= 0.8f;
                times = Spread(cost, columns, rows, seeds, starts, pace);
            }

            touches = new PaintTouch[seeds.Length];
            for (int i = 0; i < seeds.Length; i++)
            {
                int x = Math.Min(width - 1, seeds[i] % columns * CellSize + CellSize / 2);
                int y = Math.Min(height - 1, seeds[i] / columns * CellSize + CellSize / 2);
                int at = y * width + x;
                Vector3 tint = Tint(new Vector3(r[at], g[at], b[at]), request.Technique, x / (float)width, y / (float)height);
                touches[i] = new PaintTouch(new Vector2(x, y), starts[i], ToColor(tint, 255));
            }

            return Enlarge(times, columns, rows, width, height);
        }

        private static float Highest(float[] values)
        {
            float highest = 0f;
            foreach (float value in values)
                highest = Math.Max(highest, value);
            return highest;
        }

        /// <summary>The first touch goes where the eye is; each of the others, far from all the rest. Then, the shortest walk.</summary>
        private static int[] ChooseTouches(int columns, int rows, PaintRequest request, Random random)
        {
            int count = Math.Max(1, request.Touches);
            var chosen = new List<int>(count)
            {
                Math.Clamp((int)(request.Focus.Y * rows), 2, Math.Max(2, rows - 3)) * columns +
                Math.Clamp((int)(request.Focus.X * columns), 2, Math.Max(2, columns - 3))
            };

            while (chosen.Count < count)
            {
                float best = -1f;
                int bestCell = 0;
                for (int tries = 0; tries < 240; tries++)
                {
                    int column = random.Next(Math.Min(6, columns / 4), Math.Max(columns / 2 + 1, columns - 6));
                    int row = random.Next(Math.Min(6, rows / 4), Math.Max(rows / 2 + 1, rows - 6));
                    float nearest = float.MaxValue;
                    foreach (int cell in chosen)
                        nearest = Math.Min(nearest, Square(cell % columns - column) + Square(cell / columns - row));
                    if (nearest <= best)
                        continue;

                    best = nearest;
                    bestCell = row * columns + column;
                }

                chosen.Add(bestCell);
            }

            for (int i = 1; i < chosen.Count - 1; i++)
            {
                int next = i;
                float shortest = float.MaxValue;
                for (int k = i; k < chosen.Count; k++)
                {
                    float walk = Square(chosen[k] % columns - chosen[i - 1] % columns) + Square(chosen[k] / columns - chosen[i - 1] / columns);
                    if (walk >= shortest)
                        continue;

                    shortest = walk;
                    next = k;
                }

                (chosen[i], chosen[next]) = (chosen[next], chosen[i]);
            }

            return chosen.ToArray();
        }

        private static float[] Spread(float[] cost, int columns, int rows, int[] seeds, float[] starts, float pace)
        {
            var times = new float[cost.Length];
            Array.Fill(times, float.MaxValue);
            var queue = new PriorityQueue<int, float>();
            for (int i = 0; i < seeds.Length; i++)
            {
                times[seeds[i]] = Math.Min(times[seeds[i]], starts[i]);
                queue.Enqueue(seeds[i], starts[i]);
            }

            while (queue.TryDequeue(out int cell, out float time))
            {
                if (time > times[cell])
                    continue;

                int column = cell % columns;
                int row = cell / columns;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = column + dx;
                        int y = row + dy;
                        if ((dx == 0 && dy == 0) || x < 0 || y < 0 || x >= columns || y >= rows)
                            continue;

                        int next = y * columns + x;
                        float later = time + (cost[cell] + cost[next]) * 0.5f * (dx != 0 && dy != 0 ? 1.4142f : 1f) * pace;
                        if (later >= times[next])
                            continue;

                        times[next] = later;
                        queue.Enqueue(next, later);
                    }
                }
            }

            return times;
        }

        private static float[] Enlarge(float[] cells, int columns, int rows, int width, int height)
        {
            var plane = new float[width * height];
            Parallel.For(0, height, y =>
            {
                float down = Math.Clamp((y + 0.5f) / CellSize - 0.5f, 0f, rows - 1);
                int top = Math.Min(rows - 1, (int)down);
                int bottom = Math.Min(rows - 1, top + 1);
                down -= top;
                for (int x = 0; x < width; x++)
                {
                    float across = Math.Clamp((x + 0.5f) / CellSize - 0.5f, 0f, columns - 1);
                    int left = Math.Min(columns - 1, (int)across);
                    int right = Math.Min(columns - 1, left + 1);
                    across -= left;
                    float high = cells[top * columns + left] * (1f - across) + cells[top * columns + right] * across;
                    float low = cells[bottom * columns + left] * (1f - across) + cells[bottom * columns + right] * across;
                    plane[y * width + x] = high + (low - high) * down;
                }
            });
            return plane;
        }

        /// <summary>By moonlight there are fireflies: dots of yellow left on the dark.</summary>
        private static void LightFireflies(Color[] wash, int width, int height, int seed, float unit)
        {
            var random = new Random(seed + 55);
            for (int fly = 0; fly < 46; fly++)
            {
                int centreX = random.Next(width);
                int centreY = random.Next(height);
                Color under = wash[centreY * width + centreX];
                if (under.A == Painting.Never || under.R + under.G + under.B > 420)
                    continue;

                float size = (8f + 8f * (float)random.NextDouble()) * unit;
                for (int y = Math.Max(0, (int)(centreY - size)); y <= Math.Min(height - 1, (int)(centreY + size)); y++)
                {
                    for (int x = Math.Max(0, (int)(centreX - size)); x <= Math.Min(width - 1, (int)(centreX + size)); x++)
                    {
                        float away = MathF.Sqrt(Square(x - centreX) + Square(y - centreY)) / size;
                        if (away >= 1f)
                            continue;

                        int i = y * width + x;
                        float glow = Square(1f - away) * 0.66f + (away < 0.26f ? 0.34f : 0f);
                        var colour = new Vector3(wash[i].R / 255f, wash[i].G / 255f, wash[i].B / 255f);
                        wash[i] = ToColor(Vector3.Lerp(colour, new Vector3(1f, 0.93f, 0.60f), glow), wash[i].A);
                    }
                }
            }
        }

        /// <summary>The drops that always end up on the bare paper.</summary>
        private static void Splash(
            Color[] wash,
            float[] r,
            float[] g,
            float[] b,
            int width,
            int height,
            PaintRequest request,
            float unit,
            Vector3 cream,
            float[] grain)
        {
            var random = new Random(request.Seed + 33);
            float band = 40f * unit * Math.Max(0.5f, request.Margin);
            for (int drop = 0; drop < 46; drop++)
            {
                int from = random.Next(wash.Length);
                Vector3 tint = Tint(new Vector3(r[from], g[from], b[from]), request.Technique, 0.5f, 0.5f);
                int side = random.Next(4);
                float along = (float)random.NextDouble();
                float into = 4f + (float)random.NextDouble() * band;
                float centreX = side switch { 0 => along * width, 1 => along * width, 2 => into, _ => width - into };
                float centreY = side switch { 0 => into, 1 => height - into, 2 => along * height, _ => along * height };
                float size = (0.8f + 2.8f * (float)random.NextDouble()) * unit;
                byte when = (byte)random.Next(60, 250);
                for (int y = Math.Max(0, (int)(centreY - size - 1f)); y < Math.Min(height, (int)(centreY + size + 2f)); y++)
                {
                    for (int x = Math.Max(0, (int)(centreX - size - 1f)); x < Math.Min(width, (int)(centreX + size + 2f)); x++)
                    {
                        int i = y * width + x;
                        if (wash[i].A != Painting.Never)
                            continue;

                        float away = MathF.Sqrt(Square(x - centreX) + Square(y - centreY));
                        float amount = Math.Clamp(size - away + 0.5f, 0f, 1f) * 0.62f;
                        if (amount <= 0f)
                            continue;

                        float ring = (away - size + 0.8f) / 0.8f;
                        amount = Math.Min(1f, amount * (1f + 0.4f * MathF.Exp(-ring * ring)));
                        Vector3 paper = cream * PaperGrain.Shade(grain[(y & (PaperGrain.Size - 1)) * PaperGrain.Size + (x & (PaperGrain.Size - 1))]);
                        wash[i] = ToColor(Vector3.Lerp(paper, paper * Soak(tint, Light(tint), 0.7f), amount), when);
                    }
                }
            }
        }
    }
}
