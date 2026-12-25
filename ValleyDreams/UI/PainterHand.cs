using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyDreams.Watercolor;

namespace ValleyDreams.UI
{
    /// <summary>v2.0.0: the pencil and the brush over a painting that is being made.</summary>
    internal static class PainterHand
    {
        /// <summary>It hatches up and down while it crosses the sheet; the lines come out just behind it.</summary>
        /// <param name="t">From 0 to 1 of the drawing.</param>
        public static void DrawPencil(SpriteBatch b, Painting painting, Vector2 origin, float scale, float t)
        {
            Texture2D? pencil = DreamscapeArt.Get("pencil");
            if (pencil == null || t >= 1.12f)
                return;

            float across = Math.Clamp(t * 1.12f, 0f, 1.06f);
            float down = 0.5f + 0.34f * MathF.Sin(t * 24f) * (0.7f + 0.3f * MathF.Sin(t * 9f));
            var tip = new Vector2(origin.X + across * painting.Width * scale, origin.Y + down * painting.Height * scale);
            DrawTool(b, pencil, tip, MathF.Cos(t * 24f) * 0.10f, Color.White);
        }

        /// <summary>It goes from touch to touch: rubs a little where it is, and jumps to the next spot.</summary>
        /// <param name="at">From 0 to 1 of the painting.</param>
        public static void DrawBrush(SpriteBatch b, Painting painting, Vector2 origin, float scale, float at)
        {
            Texture2D? brush = DreamscapeArt.Get("brush");
            if (brush == null)
                return;

            PaintTouch[] touches = painting.Touches;
            int next = 0;
            while (next < touches.Length && touches[next].At <= at)
                next++;

            Vector2 from = next > 0 ? touches[next - 1].Spot : new Vector2(painting.Width * 1.1f, painting.Height * 0.2f);
            Vector2 to = next < touches.Length ? touches[next].Spot : new Vector2(painting.Width * 1.25f, painting.Height * 1.1f);
            float started = next > 0 ? touches[next - 1].At : -0.06f;
            float ends = next < touches.Length ? touches[next].At : started + 0.16f;

            float t = Math.Clamp((at - started) / Math.Max(0.001f, ends - started), 0f, 1f);
            float jump = DreamCurtain.Smooth((t - 0.38f) / 0.62f);
            Vector2 spot = Vector2.Lerp(from, to, jump);
            float rub = next > 0 ? 1f - DreamCurtain.Smooth(t / 0.45f) : 0f;
            spot += new Vector2(MathF.Cos(t * 16f), MathF.Sin(t * 16f)) * (9f * rub);
            float height = MathF.Sin(jump * MathF.PI) * 34f;
            Vector2 tip = origin + spot * scale;
            Color paint = next < touches.Length ? touches[jump > 0.4f || next == 0 ? next : next - 1].Tint : touches[^1].Tint;

            if (rub <= 0f)
                b.Draw(Game1.shadowTexture, tip + new Vector2(6f, 4f), null, Color.White * 0.35f, 0f, new Vector2(6f, 4f), 3f, SpriteEffects.None, 0f);
            float lean = Math.Clamp((to.X - from.X) / painting.Width, -0.6f, 0.6f) * 0.5f * MathF.Sin(jump * MathF.PI);
            tip.Y -= height;
            DrawTool(b, brush, tip, lean, Color.White);
            if (DreamscapeArt.Get("brush_paint") is { } dipped)
                DrawTool(b, dipped, tip, lean, paint);
        }

        private static void DrawTool(SpriteBatch b, Texture2D tool, Vector2 tip, float lean, Color tint)
        {
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            var origin = new Vector2(tool.Width * DreamscapeArt.Tip.X, tool.Height * DreamscapeArt.Tip.Y);
            b.Draw(tool, tip, null, tint, lean, origin, 1f, SpriteEffects.None, 0f);
            b.End();
            PaintingStage.BeginNormal(b);
        }
    }
}
