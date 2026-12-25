using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    /// <summary>
    /// v2.0.0: the paintings of the dream journal hung at home. Each one is an ornament of the free decoration whose item is the
    /// postcard itself, so it is placed, found and taken down with the same tools as the rest.
    /// </summary>
    public sealed class WallPaintingService
    {
        private const string Prefix = "VD:postcard:";

        /// <summary>The size of a dot of the game, and of a dot of the small painting.</summary>
        private const int Dot = 4;
        private const int PaintingDot = 2;

        /// <summary>The width of the painting itself at 100 %: two tiles and a half.</summary>
        private const int UsualWidth = 160;
        private const int WoodWidth = Dot * 3;
        private const int MatWidth = Dot;
        private const int FrameWidth = WoodWidth + MatWidth;

        private static readonly Color Mat = new(255, 249, 234);
        private static readonly Wood[] Woods =
        {
            // Watercolour: honey oak
            new(new Color(91, 43, 42), new Color(236, 168, 92), new Color(206, 118, 50), new Color(150, 74, 40)),
            // Ink: black lacquer
            new(new Color(26, 22, 32), new Color(104, 98, 118), new Color(62, 58, 76), new Color(42, 38, 52)),
            // Sunset: gold leaf
            new(new Color(106, 52, 28), new Color(255, 230, 130), new Color(238, 180, 62), new Color(190, 120, 36)),
            // Moonlight: old silver
            new(new Color(36, 40, 78), new Color(212, 222, 244), new Color(154, 168, 208), new Color(100, 112, 160)),
            // Sepia: walnut
            new(new Color(44, 26, 22), new Color(164, 110, 72), new Color(120, 74, 50), new Color(82, 48, 34))
        };

        private readonly ITranslationHelper _texts;
        private readonly DreamJournalService _journal;

        public WallPaintingService(ITranslationHelper texts, DreamJournalService journal)
        {
            _texts = texts;
            _journal = journal;
        }

        public static bool IsPainting(string? itemId)
        {
            return itemId != null && itemId.StartsWith(Prefix, StringComparison.Ordinal);
        }

        public static string ItemIdOf(DreamPostcard card)
        {
            return Prefix + card.Id;
        }

        public DreamPostcard? CardOf(string? itemId)
        {
            return IsPainting(itemId) ? _journal.Find(itemId![Prefix.Length..]) : null;
        }

        /// <summary>The name of any ornament, be it a painting or a thing of the game.</summary>
        public string NameOf(string itemId)
        {
            if (!IsPainting(itemId))
                return ItemRegistry.GetDataOrErrorItem(itemId)?.DisplayName ?? itemId;

            DreamPostcard? card = CardOf(itemId);
            string farm = card == null ? "?" : card.FarmName.Length > 0 ? card.FarmName : card.DreamCode;
            return _texts.Get("decor.painting.name", new { farm });
        }

        /// <summary>A tiny copy of the painting, for the lists.</summary>
        public Texture2D? IconOf(string itemId)
        {
            return CardOf(itemId) is { } card ? _journal.GetMiniature(card, 48) : null;
        }

        /// <summary>What it takes up on the map, frame included.</summary>
        public Rectangle AreaOf(FreeDecorPlacement hung)
        {
            Texture2D? painting = PaintingOf(hung);
            int width = (painting?.Width * PaintingDot ?? UsualWidth) + FrameWidth * 2;
            int height = (painting?.Height * PaintingDot ?? UsualWidth * 2 / 3) + FrameWidth * 2;
            return new Rectangle(
                (int)MathF.Round(hung.WorldX - width / 2f),
                (int)MathF.Round(hung.WorldY - hung.ElevationPx - height / 2f),
                width,
                height);
        }

        public void Draw(SpriteBatch b, FreeDecorPlacement hung, float alpha, bool isMarked, bool isFound)
        {
            DreamPostcard? card = CardOf(hung.QualifiedItemId);
            Texture2D? painting = PaintingOf(hung);
            if (card == null || painting == null)
                return;

            Rectangle area = AreaOf(hung);
            float depth = DepthOf(area);
            area.Offset(-Game1.viewport.X, -Game1.viewport.Y);
            Wood wood = Woods[Math.Clamp((int)TechniqueOf(card), 0, Woods.Length - 1)];

            Fill(b, new Rectangle(area.X + Dot, area.Y + Dot, area.Width, area.Height), Color.Black * (0.22f * alpha), depth);
            Fill(b, area, wood.Outline * alpha, depth + 0.000001f);
            var body = new Rectangle(area.X + Dot, area.Y + Dot, area.Width - Dot * 2, area.Height - Dot * 2);
            Fill(b, body, wood.Middle * alpha, depth + 0.000002f);
            Fill(b, new Rectangle(body.X, body.Y, body.Width, Dot), wood.Light * alpha, depth + 0.000003f);
            Fill(b, new Rectangle(body.X, body.Y, Dot, body.Height), wood.Light * alpha, depth + 0.000003f);
            Fill(b, new Rectangle(body.X, body.Bottom - Dot, body.Width, Dot), wood.Dark * alpha, depth + 0.000004f);
            Fill(b, new Rectangle(body.Right - Dot, body.Y, Dot, body.Height), wood.Dark * alpha, depth + 0.000004f);

            // The inner lip is lit the other way round: that is what makes the painting look set into the wood
            var lip = new Rectangle(area.X + WoodWidth - Dot, area.Y + WoodWidth - Dot, area.Width - (WoodWidth - Dot) * 2, area.Height - (WoodWidth - Dot) * 2);
            Fill(b, lip, wood.Dark * alpha, depth + 0.000005f);
            Fill(b, new Rectangle(lip.X + Dot, lip.Bottom - Dot, lip.Width - Dot, Dot), wood.Light * alpha, depth + 0.000006f);
            Fill(b, new Rectangle(lip.Right - Dot, lip.Y + Dot, Dot, lip.Height - Dot), wood.Light * alpha, depth + 0.000006f);

            var mat = new Rectangle(area.X + WoodWidth, area.Y + WoodWidth, area.Width - WoodWidth * 2, area.Height - WoodWidth * 2);
            Fill(b, mat, Mat * alpha, depth + 0.000007f);
            Color tint = (isMarked ? new Color(255, 148, 148) : Color.White) * alpha;
            b.Draw(
                painting,
                new Vector2(area.X + FrameWidth, area.Y + FrameWidth),
                null,
                tint,
                0f,
                Vector2.Zero,
                PaintingDot,
                hung.Flipped ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
                depth + 0.000008f);

            if (isFound || isMarked)
                Outline(b, area, isMarked ? new Color(242, 56, 52) : new Color(255, 224, 82), depth + 0.000009f);
        }

        /// <summary>The line around a painting that is still being placed.</summary>
        public void DrawOutline(SpriteBatch b, FreeDecorPlacement hung, Color color)
        {
            Rectangle area = AreaOf(hung);
            area.Offset(-Game1.viewport.X, -Game1.viewport.Y);
            area.Inflate(4, 4);
            Outline(b, area, color, 0.955f);
        }

        internal static Watercolor.PaintTechnique TechniqueOf(DreamPostcard card)
        {
            return Enum.TryParse(card.Technique, ignoreCase: true, out Watercolor.PaintTechnique technique) ? technique : Watercolor.PaintTechnique.Watercolor;
        }

        private Texture2D? PaintingOf(FreeDecorPlacement hung)
        {
            float scale = hung.Scale <= 0f ? 1f : Math.Clamp(hung.Scale, 0.5f, 1.5f);
            int width = (int)MathF.Round(UsualWidth * scale / Dot) * Dot;
            return CardOf(hung.QualifiedItemId) is { } card ? _journal.GetMiniature(card, width / PaintingDot) : null;
        }

        /// <summary>
        /// As the paintings of the game: whoever walks in front of the wall covers it. Outdoors it hangs from the wall of the
        /// building it is on, not behind it.
        /// </summary>
        private static float DepthOf(Rectangle area)
        {
            float depth = Math.Max(0.0001f, (area.Bottom - 48) / 10000f);
            if (Game1.currentLocation is not { IsOutdoors: true } outdoors)
                return depth;

            Point middle = area.Center;
            foreach (Building building in outdoors.buildings)
            {
                int left = building.tileX.Value * Game1.tileSize;
                int bottom = (building.tileY.Value + building.tilesHigh.Value) * Game1.tileSize;
                int height = building.getSourceRect().Height * Game1.pixelZoom;
                if (middle.X >= left && middle.X < left + building.tilesWide.Value * Game1.tileSize && middle.Y < bottom && middle.Y > bottom - height)
                    depth = Math.Max(depth, bottom / 10000f + 0.00002f);
            }

            return depth;
        }

        private static void Fill(SpriteBatch b, Rectangle area, Color color, float depth)
        {
            b.Draw(Game1.staminaRect, area, null, color, 0f, Vector2.Zero, SpriteEffects.None, depth);
        }

        private static void Outline(SpriteBatch b, Rectangle area, Color color, float depth)
        {
            const int thickness = 3;
            Fill(b, new Rectangle(area.X - thickness, area.Y - thickness, area.Width + thickness * 2, thickness), color, depth);
            Fill(b, new Rectangle(area.X - thickness, area.Bottom, area.Width + thickness * 2, thickness), color, depth);
            Fill(b, new Rectangle(area.X - thickness, area.Y, thickness, area.Height), color, depth);
            Fill(b, new Rectangle(area.Right, area.Y, thickness, area.Height), color, depth);
        }

        private readonly record struct Wood(Color Outline, Color Light, Color Middle, Color Dark);
    }
}
