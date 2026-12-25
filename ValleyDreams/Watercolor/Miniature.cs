using System;
using Microsoft.Xna.Framework;

namespace ValleyDreams.Watercolor
{
    /// <summary>v2.0.0: makes a picture small by averaging it, so that it keeps its look instead of losing rows of dots.</summary>
    internal static class Miniature
    {
        /// <param name="punch">How much contrast it gains: a small picture seen from afar needs a little.</param>
        public static Color[] Shrink(Color[] pixels, int width, int height, int newWidth, int newHeight, float punch = 0.10f)
        {
            var small = new Color[newWidth * newHeight];
            float stepX = width / (float)newWidth;
            float stepY = height / (float)newHeight;
            for (int y = 0; y < newHeight; y++)
            {
                int top = (int)(y * stepY);
                int bottom = Math.Clamp((int)MathF.Ceiling((y + 1) * stepY), top + 1, height);
                for (int x = 0; x < newWidth; x++)
                {
                    int left = (int)(x * stepX);
                    int right = Math.Clamp((int)MathF.Ceiling((x + 1) * stepX), left + 1, width);
                    int red = 0;
                    int green = 0;
                    int blue = 0;
                    for (int row = top; row < bottom; row++)
                    {
                        for (int column = left; column < right; column++)
                        {
                            Color dot = pixels[row * width + column];
                            red += dot.R;
                            green += dot.G;
                            blue += dot.B;
                        }
                    }

                    float count = (bottom - top) * (right - left) * 255f;
                    small[y * newWidth + x] = new Color(Punch(red / count), Punch(green / count), Punch(blue / count));
                }
            }

            return small;

            float Punch(float value)
            {
                return Math.Clamp(0.55f + (value - 0.55f) * (1f + punch * 2f), 0f, 1f);
            }
        }
    }
}
