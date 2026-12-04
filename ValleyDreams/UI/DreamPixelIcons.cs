using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDreams.UI
{
    public enum DreamIconKind
    {
        StarFilled,
        StarOutline,
        Check,
        Refresh,
        Dice,
        Camera,
        Album,
        Next,
        Bus,
        Cloud,
        Flag,
        Home,
        Zoom,
        Trash,
        Target,
        Play,
        Stop,
        Brush,
        Music,
        Door
    }

    public static class DreamPixelIcons
    {
        private static readonly Texture2D?[] Cache = new Texture2D?[20];

        public static void Draw(SpriteBatch b, DreamIconKind kind, Rectangle dest, Color tint)
        {
            Texture2D? tex = GetOrCreate(kind);
            if (tex != null && !tex.IsDisposed)
                b.Draw(tex, dest, tint);
        }

        public static void DisposeAll()
        {
            for (int i = 0; i < Cache.Length; i++)
            {
                if (Cache[i] != null && !Cache[i]!.IsDisposed)
                    Cache[i]!.Dispose();
                Cache[i] = null;
            }
        }

        private static Texture2D? GetOrCreate(DreamIconKind kind)
        {
            int idx = (int)kind;
            if (Cache[idx] != null && !Cache[idx]!.IsDisposed)
                return Cache[idx];

            GraphicsDevice? device = Game1.graphics?.GraphicsDevice;
            if (device == null)
                return null;

            string[] pattern = kind switch
            {
                DreamIconKind.StarFilled => new[]
                {
                    "....##....",
                    "....##....",
                    "...####...",
                    "##########",
                    ".########.",
                    "..######..",
                    "..######..",
                    ".###..###.",
                    ".##....##.",
                    ".........."
                },
                DreamIconKind.StarOutline => new[]
                {
                    "....##....",
                    "...#..#...",
                    "...#..#...",
                    "####..####",
                    ".#......#.",
                    "..#....#..",
                    "..#....#..",
                    ".#..##..#.",
                    ".##....##.",
                    ".........."
                },
                DreamIconKind.Check => new[]
                {
                    "..........",
                    "........#.",
                    ".......##.",
                    "......###.",
                    ".#...###..",
                    ".##.###...",
                    "..####....",
                    "...##.....",
                    "..........",
                    ".........."
                },
                DreamIconKind.Refresh => new[]
                {
                    "...####...",
                    ".##....##.",
                    ".#......##",
                    ".#.....###",
                    ".#........",
                    "........#.",
                    "###.....#.",
                    "##......#.",
                    ".##....##.",
                    "...####..."
                },
                DreamIconKind.Dice => new[]
                {
                    ".########.",
                    "#........#",
                    "#.##..##.#",
                    "#.##..##.#",
                    "#...##...#",
                    "#...##...#",
                    "#.##..##.#",
                    "#.##..##.#",
                    "#........#",
                    ".########."
                },
                DreamIconKind.Camera => new[]
                {
                    "..........",
                    "...####...",
                    ".########.",
                    "###....###",
                    "##..##..##",
                    "##.#..#.##",
                    "##..##..##",
                    "###....###",
                    ".########.",
                    ".........."
                },
                DreamIconKind.Album => new[]
                {
                    ".########.",
                    ".##....##.",
                    ".##.##.##.",
                    ".##....##.",
                    ".##.##.##.",
                    ".##....##.",
                    ".##.##.##.",
                    ".##....##.",
                    ".########.",
                    ".........."
                },
                DreamIconKind.Next => new[]
                {
                    "..........",
                    ".#....#...",
                    ".##...##..",
                    ".###..###.",
                    ".####.####",
                    ".####.####",
                    ".###..###.",
                    ".##...##..",
                    ".#....#...",
                    ".........."
                },
                DreamIconKind.Bus => new[]
                {
                    "..######..",
                    ".########.",
                    ".#..##..#.",
                    ".#..##..#.",
                    ".########.",
                    ".########.",
                    ".##.##.##.",
                    ".########.",
                    "..##..##..",
                    ".........."
                },
                DreamIconKind.Cloud => new[]
                {
                    "..........",
                    "....###...",
                    "..#######.",
                    ".########.",
                    "##########",
                    "##########",
                    "##########",
                    ".########.",
                    "..........",
                    ".........."
                },
                DreamIconKind.Flag => new[]
                {
                    ".#........",
                    ".########.",
                    ".########.",
                    ".#######..",
                    ".########.",
                    ".#........",
                    ".#........",
                    ".#........",
                    ".#........",
                    "###......."
                },
                DreamIconKind.Home => new[]
                {
                    "....##....",
                    "...####...",
                    "..######..",
                    ".########.",
                    "##########",
                    ".########.",
                    ".###..###.",
                    ".###..###.",
                    ".###..###.",
                    ".........."
                },
                DreamIconKind.Zoom => new[]
                {
                    "..####....",
                    ".#....#...",
                    "#..##..#..",
                    "#..##..#..",
                    ".#....#...",
                    "..####....",
                    ".....##...",
                    "......##..",
                    ".......##.",
                    ".........."
                },
                DreamIconKind.Trash => new[]
                {
                    "...####...",
                    ".########.",
                    "..######..",
                    "..#.##.#..",
                    "..#.##.#..",
                    "..#.##.#..",
                    "..#.##.#..",
                    "..#.##.#..",
                    "...####...",
                    ".........."
                },
                DreamIconKind.Target => new[]
                {
                    "....##....",
                    "..######..",
                    ".##....##.",
                    ".#..##..#.",
                    "##.####.##",
                    "##.####.##",
                    ".#..##..#.",
                    ".##....##.",
                    "..######..",
                    "....##...."
                },
                DreamIconKind.Play => new[]
                {
                    "..#.......",
                    "..##......",
                    "..####....",
                    "..######..",
                    "..#######.",
                    "..######..",
                    "..####....",
                    "..##......",
                    "..#.......",
                    ".........."
                },
                DreamIconKind.Stop => new[]
                {
                    "..........",
                    ".########.",
                    ".########.",
                    ".########.",
                    ".########.",
                    ".########.",
                    ".########.",
                    ".########.",
                    ".########.",
                    ".........."
                },
                DreamIconKind.Brush => new[]
                {
                    ".......##.",
                    "......###.",
                    ".....###..",
                    "....###...",
                    "...###....",
                    "..###.....",
                    ".####.....",
                    "####......",
                    "###.......",
                    ".........."
                },
                DreamIconKind.Music => new[]
                {
                    "....#####.",
                    "....#####.",
                    "....#...#.",
                    "....#...#.",
                    "....#...#.",
                    "..###..##.",
                    ".####.###.",
                    ".####.###.",
                    "..##...#..",
                    ".........."
                },
                DreamIconKind.Door => new[]
                {
                    ".########.",
                    ".########.",
                    ".##....##.",
                    ".##....##.",
                    ".##...###.",
                    ".##...###.",
                    ".##....##.",
                    ".##....##.",
                    ".########.",
                    ".........."
                },
                _ => Array.Empty<string>()
            };

            const int size = 10;
            var pixels = new Color[size * size];
            for (int y = 0; y < size && y < pattern.Length; y++)
            {
                string row = pattern[y];
                for (int x = 0; x < size && x < row.Length; x++)
                {
                    pixels[y * size + x] = row[x] == '#' ? Color.White : Color.Transparent;
                }
            }

            var tex = new Texture2D(device, size, size);
            tex.SetData(pixels);
            Cache[idx] = tex;
            return tex;
        }
    }
}
