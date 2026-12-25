using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyDreams.Watercolor;

namespace ValleyDreams.UI
{
    /// <summary>v2.0.0: the journal comes up, the postcard slips in between its pages, and it leaves with it.</summary>
    internal static class JournalSlip
    {
        public const float Length = 1350f;

        /// <summary>The moment when the card touches the bottom of the pages.</summary>
        public const float SlipAt = 0.60f;

        private const float InsideScale = 0.56f;

        /// <param name="t">From 0 to 1 of <see cref="Length"/>.</param>
        /// <param name="from">Where the card was resting.</param>
        public static void Draw(SpriteBatch b, Rectangle screen, PostcardPainter card, Texture2D? picture, Vector2 from, float fromScale, float fromAngle, float t)
        {
            Texture2D? cover = DreamscapeArt.Get("journal_cover");
            Texture2D? back = DreamscapeArt.Get("journal_back");
            float alpha = 1f - DreamCurtain.Smooth((t - 0.84f) / 0.16f);
            if (cover == null || back == null)
            {
                card.Draw(b, picture, from, fromScale, fromAngle, alpha);
                return;
            }

            float rise = DreamCurtain.Smooth(t / 0.24f);
            float bump = t > SlipAt ? MathF.Sin(Math.Min(1f, (t - SlipAt) / 0.14f) * MathF.PI) * 0.045f : 0f;
            float sink = DreamCurtain.Smooth((t - 0.80f) / 0.20f);
            float restY = screen.Height * 0.66f;
            var centre = new Vector2(screen.Width / 2f, restY + (1f - rise) * (screen.Height * 0.34f + cover.Height) + sink * 60f);
            float size = 1f + bump;

            DrawPart(b, back, centre, size, alpha);

            // First up and smaller, then down between the pages: the opening of the journal is its upper edge
            float lift = DreamCurtain.Smooth(t / 0.30f);
            float drop = Math.Clamp((t - 0.32f) / (SlipAt - 0.32f), 0f, 1f);
            drop *= drop;
            float scale = MathHelper.Lerp(fromScale, InsideScale * Math.Min(1f, 560f / card.Width), lift);
            float above = restY - cover.Height / 2f - card.Height * scale / 2f - 34f;
            var over = new Vector2(centre.X, above);
            var inside = new Vector2(centre.X, restY + 4f);
            Vector2 spot = drop > 0f ? Vector2.Lerp(over, inside, drop) : Vector2.Lerp(from, over, lift);
            if (t > SlipAt)
                spot = centre + new Vector2(0f, 4f);
            card.Draw(b, picture, spot, scale, fromAngle * (1f - lift), alpha);

            DrawPart(b, cover, centre, size, alpha);
        }

        private static void DrawPart(SpriteBatch b, Texture2D part, Vector2 centre, float scale, float alpha)
        {
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            b.Draw(part, centre, null, Color.White * alpha, 0f, new Vector2(part.Width / 2f, part.Height / 2f), scale, SpriteEffects.None, 0f);
            b.End();
            PaintingStage.BeginNormal(b);
        }
    }
}
