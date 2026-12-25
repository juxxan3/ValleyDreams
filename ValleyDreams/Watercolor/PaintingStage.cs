using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDreams.Watercolor
{
    /// <summary>
    /// v2.0.0: puts a painting on the screen while it is being made. The wash holds in its alpha when the paint gets to each
    /// spot, so the graphics card can uncover it by itself: only what is due by now is drawn.
    /// </summary>
    internal sealed class PaintingStage : IDisposable
    {
        private const int CellSize = 25;

        // Three passes make the front of a wash: water that runs ahead, a rim of thick pigment and the colour itself
        private const float WaterAhead = 0.045f;
        private const float RimAhead = 0.014f;
        private static readonly Color RimTint = new(226, 222, 232);

        /// <summary>Ignores the alpha of the painting, which is time, and keeps the one of the screen.</summary>
        private static readonly BlendState OpaquePaint = new()
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.Zero,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One
        };

        private static readonly BlendState ThinPaint = new()
        {
            ColorSourceBlend = Blend.BlendFactor,
            ColorDestinationBlend = Blend.InverseBlendFactor,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One,
            BlendFactor = new Color(96, 96, 96, 96)
        };

        private readonly GraphicsDevice _device;
        private readonly Texture2D _paper;
        private readonly Texture2D _wash;
        private readonly Texture2D _pencil;
        private readonly Texture2D _finished;
        private readonly AlphaTestEffect? _uncover;
        private readonly Rectangle[] _cells;
        private readonly float[] _cellTimes;

        public PaintingStage(GraphicsDevice device, Painting painting)
        {
            _device = device;
            Painting = painting;
            _paper = PaperGrain.GetTexture(device);
            _wash = Upload(device, painting.Width, painting.Height, painting.Wash);
            _pencil = Upload(device, painting.Width, painting.Height, painting.Pencil);

            var finished = new Color[painting.Wash.Length];
            for (int i = 0; i < finished.Length; i++)
            {
                finished[i] = painting.Wash[i];
                finished[i].A = 255;
            }

            _finished = Upload(device, painting.Width, painting.Height, finished);
            _uncover = CreateEffect(device);

            int columns = (painting.Width + CellSize - 1) / CellSize;
            int rows = (painting.Height + CellSize - 1) / CellSize;
            var random = new Random(9);
            _cells = new Rectangle[columns * rows];
            _cellTimes = new float[_cells.Length];
            for (int i = 0; i < _cells.Length; i++)
            {
                int x = i % columns * CellSize;
                int y = i / columns * CellSize;
                _cells[i] = new Rectangle(x, y, Math.Min(CellSize, painting.Width - x), Math.Min(CellSize, painting.Height - y));
                _cellTimes[i] = x / (float)painting.Width * 0.84f + (float)random.NextDouble() * 0.09f;
            }
        }

        public Painting Painting { get; }

        /// <summary>Opens the batch the way the menus of the game expect it.</summary>
        public static void BeginNormal(SpriteBatch b)
        {
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        }

        /// <summary>Fills the area with drawing paper; its grain goes along with a painting at that place and size.</summary>
        public static void DrawPaper(SpriteBatch b, Rectangle area, Vector2 origin, float scale, float alpha)
        {
            Texture2D paper = PaperGrain.GetTexture(b.GraphicsDevice);
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearWrap);
            FillWithPaper(b, paper, area, origin, scale, Color.White * alpha);
            b.End();
            BeginNormal(b);
        }

        /// <summary>The paper around the painting and, on it, what has been drawn and painted so far.</summary>
        /// <param name="origin">Where the corner of the painting is.</param>
        /// <param name="sketched">From 0 to 1, how much of the drawing is done.</param>
        /// <param name="painted">From 0 to 1, how much of the painting is done.</param>
        public void Draw(SpriteBatch b, Rectangle area, Vector2 origin, float scale, float sketched, float painted, float alpha)
        {
            b.End();
            if (painted >= 1f)
            {
                DrawFinished(b, area, origin, scale, alpha);
                BeginNormal(b);
                return;
            }

            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearWrap);
            FillWithPaper(b, _paper, area, origin, scale, Color.White * alpha);
            b.End();

            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            for (int i = 0; i < _cells.Length; i++)
            {
                float strength = Math.Clamp((sketched - _cellTimes[i]) * 14f, 0f, 1f) * alpha;
                if (strength <= 0f)
                    continue;

                Rectangle cell = _cells[i];
                b.Draw(_pencil, origin + new Vector2(cell.X, cell.Y) * scale, cell, Color.White * strength, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }

            b.End();
            if (painted > 0f)
            {
                if (_uncover != null)
                {
                    DrawUncovered(b, origin, scale, painted + WaterAhead, ThinPaint, Color.White);
                    DrawUncovered(b, origin, scale, painted + RimAhead, OpaquePaint, RimTint);
                    DrawUncovered(b, origin, scale, painted, OpaquePaint, Color.White);
                }
                else
                {
                    b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
                    b.Draw(_finished, origin, null, Color.White * painted, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                    b.End();
                }
            }

            BeginNormal(b);
        }

        /// <summary>
        /// Only the painted part, over what the caller has just drawn there: it has to be opaque, because the paint covers the
        /// colours but knows nothing of transparency.
        /// </summary>
        public void DrawFlood(SpriteBatch b, Rectangle target, float painted)
        {
            if (_uncover == null)
            {
                b.Draw(_finished, target, Color.White * painted);
                return;
            }

            var origin = new Vector2(target.X, target.Y);
            float scale = target.Width / (float)Painting.Width;
            b.End();
            DrawUncovered(b, origin, scale, painted + RimAhead, OpaquePaint, RimTint);
            DrawUncovered(b, origin, scale, painted, OpaquePaint, Color.White);
            BeginNormal(b);
        }

        /// <summary>The finished painting as a picture. The batch has to be open.</summary>
        public Texture2D Finished => _finished;

        public void Dispose()
        {
            _wash.Dispose();
            _pencil.Dispose();
            _finished.Dispose();
            _uncover?.Dispose();
        }

        private void DrawFinished(SpriteBatch b, Rectangle area, Vector2 origin, float scale, float alpha)
        {
            // The paper goes around the painting and not under it: with both half gone, it would show through
            Color tint = Color.White * alpha;
            int width = Painting.Width;
            int height = Painting.Height;
            Rectangle sheet = InPaper(area, origin, scale);
            int upper = Math.Clamp(0, sheet.Top, sheet.Bottom);
            int lower = Math.Clamp(height, sheet.Top, sheet.Bottom);
            int before = Math.Clamp(0, sheet.Left, sheet.Right);
            int after = Math.Clamp(width, sheet.Left, sheet.Right);

            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearWrap);
            LayPaper(b, _paper, new Rectangle(sheet.Left, sheet.Top, sheet.Width, upper - sheet.Top), origin, scale, tint);
            LayPaper(b, _paper, new Rectangle(sheet.Left, lower, sheet.Width, sheet.Bottom - lower), origin, scale, tint);
            LayPaper(b, _paper, new Rectangle(sheet.Left, upper, before - sheet.Left, lower - upper), origin, scale, tint);
            LayPaper(b, _paper, new Rectangle(after, upper, sheet.Right - after, lower - upper), origin, scale, tint);
            b.End();

            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            LayPaper(b, _finished, new Rectangle(0, 0, width, height), origin, scale, tint);
            b.End();
        }

        private static void FillWithPaper(SpriteBatch b, Texture2D paper, Rectangle area, Vector2 origin, float scale, Color tint)
        {
            LayPaper(b, paper, InPaper(area, origin, scale), origin, scale, tint);
        }

        /// <summary>The same area, in whole pixels of the painting and counted from its corner.</summary>
        private static Rectangle InPaper(Rectangle area, Vector2 origin, float scale)
        {
            int left = (int)MathF.Floor((area.Left - origin.X) / scale);
            int top = (int)MathF.Floor((area.Top - origin.Y) / scale);
            int right = (int)MathF.Ceiling((area.Right - origin.X) / scale);
            int bottom = (int)MathF.Ceiling((area.Bottom - origin.Y) / scale);
            return new Rectangle(left, top, right - left, bottom - top);
        }

        /// <summary>Draws that piece of a picture. Two pieces that touch in the picture also touch on the screen.</summary>
        private static void LayPaper(SpriteBatch b, Texture2D texture, Rectangle piece, Vector2 origin, float scale, Color tint)
        {
            if (piece.Width <= 0 || piece.Height <= 0)
                return;

            int left = (int)MathF.Round(origin.X + piece.Left * scale);
            int top = (int)MathF.Round(origin.Y + piece.Top * scale);
            int right = (int)MathF.Round(origin.X + piece.Right * scale);
            int bottom = (int)MathF.Round(origin.Y + piece.Bottom * scale);
            b.Draw(texture, new Rectangle(left, top, right - left, bottom - top), piece, tint);
        }

        private void DrawUncovered(SpriteBatch b, Vector2 origin, float scale, float painted, BlendState blend, Color tint)
        {
            AlphaTestEffect uncover = _uncover!;
            Viewport viewport = _device.Viewport;
            uncover.Projection = Matrix.CreateOrthographicOffCenter(0f, viewport.Width, viewport.Height, 0f, 0f, 1f);
            uncover.ReferenceAlpha = Math.Clamp((int)(painted * 254f), 0, 254);
            b.Begin(SpriteSortMode.Deferred, blend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, uncover);
            b.Draw(_wash, origin, null, tint, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            b.End();
        }

        private static AlphaTestEffect? CreateEffect(GraphicsDevice device)
        {
            try
            {
                return new AlphaTestEffect(device)
                {
                    AlphaFunction = CompareFunction.LessEqual,
                    VertexColorEnabled = true,
                    World = Matrix.Identity,
                    View = Matrix.Identity
                };
            }
            catch (Exception)
            {
                // Some phones may not have this effect: there the colours simply come up little by little
                return null;
            }
        }

        private static Texture2D Upload(GraphicsDevice device, int width, int height, Color[] pixels)
        {
            var texture = new Texture2D(device, width, height);
            texture.SetData(pixels);
            return texture;
        }
    }
}
