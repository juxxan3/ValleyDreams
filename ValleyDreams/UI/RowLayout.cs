using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyDreams.UI
{
    /// <summary>
    /// v1.4.2: shares labels of different widths out in as few rows as they need to be read whole, with the rows as even as
    /// possible, and stretches every row to the same width.
    /// </summary>
    public static class RowLayout
    {
        /// <returns>Where each row ends, or null when the labels do not fit in <paramref name="maxRows"/> rows.</returns>
        public static int[]? Split(IReadOnlyList<int> widths, int gap, int maxRowWidth, int minRows, int maxRows)
        {
            for (int rows = Math.Min(minRows, widths.Count); rows <= Math.Min(maxRows, widths.Count); rows++)
            {
                (int widest, List<int> ends) = Best(widths, gap, 0, rows);
                if (widest <= maxRowWidth)
                    return ends.ToArray();
            }

            return null;
        }

        /// <returns>The width of the widest of these rows.</returns>
        public static int WidestRow(IReadOnlyList<int> widths, IReadOnlyList<int> ends, int gap)
        {
            int widest = 0;
            for (int row = 0; row < ends.Count; row++)
                widest = Math.Max(widest, RowWidth(widths, gap, row == 0 ? 0 : ends[row - 1], ends[row]));
            return widest;
        }

        /// <returns>The place of each label, counted from 0,0.</returns>
        public static Rectangle[] Place(IReadOnlyList<int> widths, IReadOnlyList<int> ends, int gap, int rowWidth, int rowHeight, int rowGap)
        {
            var places = new Rectangle[widths.Count];
            for (int row = 0; row < ends.Count; row++)
            {
                int from = row == 0 ? 0 : ends[row - 1];
                int count = ends[row] - from;
                int spare = Math.Max(0, rowWidth - RowWidth(widths, gap, from, ends[row]));
                int x = 0;
                for (int k = 0; k < count; k++)
                {
                    int w = widths[from + k] + spare / count + (k < spare % count ? 1 : 0);
                    places[from + k] = new Rectangle(x, row * (rowHeight + rowGap), w, rowHeight);
                    x += w + gap;
                }
            }

            return places;
        }

        private static int RowWidth(IReadOnlyList<int> widths, int gap, int from, int to)
        {
            int width = gap * (to - from - 1);
            for (int i = from; i < to; i++)
                width += widths[i];
            return width;
        }

        private static (int Widest, List<int> Ends) Best(IReadOnlyList<int> widths, int gap, int from, int rows)
        {
            if (rows <= 1)
                return (RowWidth(widths, gap, from, widths.Count), new List<int> { widths.Count });

            (int Widest, List<int> Ends) best = (int.MaxValue, new List<int>());
            for (int end = from + 1; end <= widths.Count - rows + 1; end++)
            {
                (int widest, List<int> ends) = Best(widths, gap, end, rows - 1);
                widest = Math.Max(widest, RowWidth(widths, gap, from, end));
                if (widest >= best.Widest)
                    continue;

                ends.Insert(0, end);
                best = (widest, ends);
            }

            return best;
        }
    }
}
