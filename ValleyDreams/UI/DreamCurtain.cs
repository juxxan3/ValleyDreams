using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyDreams.Watercolor;

namespace ValleyDreams.UI
{
    /// <summary>v2.0.0: what one sees with the eyes closed: the eyelids, the night behind them and its stars.</summary>
    internal sealed class DreamCurtain
    {
        private const int StarCount = 46;
        private static readonly Color WarmStar = new(255, 236, 190);
        private static readonly Color ColdStar = new(206, 212, 255);

        private readonly Vector3[] _stars = new Vector3[StarCount];
        private float _clock;

        public DreamCurtain(int seed)
        {
            var random = new Random(seed);
            for (int i = 0; i < StarCount; i++)
                _stars[i] = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
            Layout();
        }

        /// <summary>The whole screen, in the units menus are drawn in.</summary>
        public Rectangle Screen { get; private set; }

        /// <summary>Milliseconds since the eyes closed.</summary>
        public float Clock => _clock;

        public static float Smooth(float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        /// <summary>The game goes black before it changes map. Behind the curtain nobody sees it: it can be black at once.</summary>
        public static void HurryGameFade()
        {
            Game1.fadeToBlackAlpha = 1.2f;
        }

        /// <summary>And on the other side there is no need to wait for the light to come back.</summary>
        public static void EndGameFade()
        {
            if (Game1.fadeToBlack && Game1.fadeToBlackAlpha > 0f)
                Game1.fadeToBlackAlpha = -0.2f;
        }

        public void Layout()
        {
            Screen = new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height);
        }

        public void Update(float elapsed)
        {
            _clock += elapsed;
        }

        /// <param name="closed">From 0 (wide awake) to 1 (asleep).</param>
        public void DrawLids(SpriteBatch b, float closed)
        {
            if (closed <= 0f)
                return;

            Texture2D? lid = DreamscapeArt.Get("eyelid");
            if (lid != null)
            {
                int height = (int)(Screen.Height * 1.3f);
                int hidden = (int)(height * 0.82f * (1f - closed));
                b.End();
                b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
                b.Draw(lid, new Rectangle(-20, -hidden, Screen.Width + 40, height), Color.White);
                b.Draw(lid, new Rectangle(-20, Screen.Height - height + hidden, Screen.Width + 40, height), null, Color.White, 0f, Vector2.Zero, SpriteEffects.FlipVertically, 0f);
                b.End();
                PaintingStage.BeginNormal(b);
            }

            float dark = lid == null ? closed : Smooth((closed - 0.72f) / 0.28f);
            b.Draw(Game1.staminaRect, Screen, DreamscapeArt.Night * dark);
        }

        public void DrawNight(SpriteBatch b, float alpha)
        {
            if (alpha <= 0f)
                return;

            b.Draw(Game1.staminaRect, Screen, DreamscapeArt.Night * alpha);
            for (int i = 0; i < StarCount; i++)
            {
                Vector3 star = _stars[i];
                float shine = 0.35f + 0.65f * MathF.Abs(MathF.Sin(_clock * 0.0021f + star.Z * 20f));
                int size = star.Z > 0.86f ? 4 : star.Z > 0.5f ? 3 : 2;
                b.Draw(
                    Game1.staminaRect,
                    new Rectangle((int)(star.X * Screen.Width), (int)(star.Y * Screen.Height), size, size),
                    (star.Z > 0.7f ? WarmStar : ColdStar) * (shine * alpha * 0.9f));
            }
        }
    }
}
