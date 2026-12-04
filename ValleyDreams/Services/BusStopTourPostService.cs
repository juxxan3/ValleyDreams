using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using ValleyDreams.Config;

namespace ValleyDreams.Services
{
    public sealed class BusStopTourPostService : IDisposable
    {
        private readonly IModHelper _helper;
        private readonly Func<DreamConfig> _getConfig;
        private readonly Action _openAlbumCallback;

        private Texture2D? _postTexture;

        public BusStopTourPostService(IModHelper helper, Func<DreamConfig> getConfig, Action openAlbumCallback)
        {
            _helper = helper;
            _getConfig = getConfig;
            _openAlbumCallback = openAlbumCallback;
        }

        public Point GetPostTile()
        {
            DreamConfig cfg = _getConfig();
            return new Point(cfg.BusStopPostTileX, cfg.BusStopPostTileY);
        }

        public void OnRenderedWorld(SpriteBatch b)
        {
            if (!Context.IsWorldReady || Game1.currentLocation?.Name != "BusStop")
                return;

            EnsureTexture();
            if (_postTexture == null)
                return;

            Point postTile = GetPostTile();
            Vector2 worldPos = new(postTile.X * Game1.tileSize, (postTile.Y - 1) * Game1.tileSize);
            Vector2 localPos = Game1.GlobalToLocal(Game1.viewport, worldPos);
            float depth = ((postTile.Y + 1) * Game1.tileSize) / 10000f;

            DreamConfig cfg = _getConfig();
            if (cfg.ShowBusStopBeacon)
            {
                float wave = (float)(0.5 + 0.5 * Math.Sin(ModEntry.CurrentTick * 0.055));
                Color warmGlow = Color.Lerp(new Color(62, 214, 206), new Color(255, 224, 118), wave) * (0.20f + 0.14f * wave);
                Color coreGlow = Color.Lerp(new Color(255, 238, 152), new Color(118, 240, 234), wave) * (0.24f + 0.14f * wave);

                int pad = (int)(3 * wave);
                b.Draw(
                    Game1.staminaRect,
                    new Rectangle((int)localPos.X + 6 - pad, (int)localPos.Y + 6 - pad, 52 + pad * 2, 52 + pad * 2),
                    null,
                    warmGlow,
                    0f,
                    Vector2.Zero,
                    SpriteEffects.None,
                    Math.Max(0f, depth - 0.002f));

                b.Draw(
                    Game1.staminaRect,
                    new Rectangle((int)localPos.X + 14, (int)localPos.Y + 12, 36, 36),
                    null,
                    coreGlow,
                    0f,
                    Vector2.Zero,
                    SpriteEffects.None,
                    Math.Max(0f, depth - 0.001f));
            }

            // 16x32 pixel-art scaled cleanly 4x -> 64x128 px
            b.Draw(
                _postTexture,
                localPos,
                null,
                Color.White,
                0f,
                Vector2.Zero,
                4f,
                SpriteEffects.None,
                depth);

            if (cfg.ShowBusStopBeacon && Context.IsPlayerFree && Game1.activeClickableMenu == null)
            {
                float dist = Vector2.Distance(Game1.player.Tile, new Vector2(postTile.X, postTile.Y));
                if (dist <= 3.5f)
                {
                    float bob = (float)(Math.Sin(ModEntry.CurrentTick * 0.075) * 2.5);
                    string label = _helper.Translation.Get("busstop.post.label");
                    DrawFloatingLabel(b, localPos + new Vector2(32f, -12f + bob), label, depth + 0.01f);
                }
            }
        }

        public void OnButtonPressed(ButtonPressedEventArgs e)
        {
            if (!Context.IsWorldReady || !Context.IsPlayerFree || Game1.currentLocation?.Name != "BusStop")
                return;

            if (!e.Button.IsActionButton())
                return;

            Point postTile = GetPostTile();
            Vector2 playerTile = Game1.player.Tile;
            Vector2 postVec = new(postTile.X, postTile.Y);
            float dist = Vector2.Distance(playerTile, postVec);

            Vector2 cursorTile = e.Cursor.Tile;
            Vector2 grabTile = e.Cursor.GrabTile;

            bool clickedMailbox =
                ((int)cursorTile.X == postTile.X && ((int)cursorTile.Y == postTile.Y || (int)cursorTile.Y == postTile.Y - 1)) ||
                ((int)grabTile.X == postTile.X && ((int)grabTile.Y == postTile.Y || (int)grabTile.Y == postTile.Y - 1));

            bool facingMailbox = IsPlayerFacingTarget(playerTile, Game1.player.FacingDirection, postVec);

            bool trigger = (clickedMailbox && dist <= 3.6f) || (dist <= 2.6f && facingMailbox) || dist <= 1.35f;
            if (!trigger)
                return;

            _helper.Input.Suppress(e.Button);

            if (Game1.soundBank != null && Game1.soundBank.Exists("bigSelect"))
                Game1.playSound("bigSelect");

            _openAlbumCallback();
        }

        private static bool IsPlayerFacingTarget(Vector2 playerTile, int facingDirection, Vector2 targetTile)
        {
            Vector2 delta = targetTile - playerTile;
            return facingDirection switch
            {
                0 => delta.Y <= 0.35f && Math.Abs(delta.X) <= 1.35f,  // Up
                1 => delta.X >= -0.35f && Math.Abs(delta.Y) <= 1.35f, // Right
                2 => delta.Y >= -0.35f && Math.Abs(delta.X) <= 1.35f, // Down
                3 => delta.X <= 0.35f && Math.Abs(delta.Y) <= 1.35f,  // Left
                _ => false
            };
        }

        private static void DrawFloatingLabel(SpriteBatch b, Vector2 centerTop, string label, float depth)
        {
            SpriteFont font = Game1.smallFont;
            Vector2 size = font.MeasureString(label);
            int padX = 14;
            int padY = 6;
            int boxW = (int)size.X + padX * 2;
            int boxH = (int)size.Y + padY * 2;
            int x = (int)(centerTop.X - boxW / 2f);
            int y = (int)(centerTop.Y - boxH);

            b.Draw(Game1.staminaRect, new Rectangle(x - 2, y - 2, boxW + 4, boxH + 4), null, new Color(32, 114, 120) * 0.94f, 0f, Vector2.Zero, SpriteEffects.None, depth);
            b.Draw(Game1.staminaRect, new Rectangle(x, y, boxW, boxH), null, new Color(255, 246, 214) * 0.96f, 0f, Vector2.Zero, SpriteEffects.None, depth + 0.0005f);
            b.DrawString(font, label, new Vector2(x + padX, y + padY), new Color(56, 36, 20), 0f, Vector2.Zero, 1f, SpriteEffects.None, depth + 0.001f);
        }

        private void EnsureTexture()
        {
            if (Game1.graphics?.GraphicsDevice == null)
                return;

            if (_postTexture == null || _postTexture.IsDisposed)
                _postTexture = BuildPostcardMailboxTexture(Game1.graphics.GraphicsDevice);
        }

        private static Texture2D BuildPostcardMailboxTexture(GraphicsDevice device)
        {
            const int w = 16;
            const int h = 32;
            var pixels = new Color[w * h];

            void Plot(int x, int y, Color c)
            {
                if (x >= 0 && x < w && y >= 0 && y < h)
                    pixels[y * w + x] = c;
            }

            void Fill(int x0, int y0, int x1, int y1, Color c)
            {
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        Plot(x, y, c);
            }

            // Elliptical ground shadow
            Fill(4, 28, 11, 31, new Color(0, 0, 0, 58));
            Fill(2, 29, 13, 30, new Color(0, 0, 0, 74));
            Fill(5, 29, 10, 30, new Color(0, 0, 0, 92));

            // Wooden post with stone collar & wood grain
            Fill(5, 27, 10, 29, new Color(84, 52, 30));
            Fill(6, 28, 9, 28, new Color(118, 76, 44));
            Fill(6, 16, 9, 27, new Color(92, 54, 28));
            Fill(7, 16, 8, 27, new Color(138, 86, 48));
            // Subtle wood grain streaks
            Plot(7, 18, new Color(158, 104, 62));
            Plot(7, 21, new Color(112, 68, 36));
            Plot(8, 20, new Color(156, 102, 60));
            Plot(8, 24, new Color(108, 64, 34));
            // Support bracket under mailbox
            Fill(4, 16, 11, 17, new Color(76, 46, 24));
            Fill(5, 16, 10, 16, new Color(122, 76, 42));

            // Golden roof cap with bright trim
            Fill(2, 4, 13, 6, new Color(158, 102, 28));
            Fill(2, 3, 13, 5, new Color(238, 184, 62));
            Fill(3, 2, 12, 3, new Color(255, 224, 118));
            Fill(5, 1, 10, 2, new Color(255, 238, 158));

            // Turquoise & cream postcard mailbox housing
            Fill(2, 6, 13, 15, new Color(46, 36, 28));        // dark outline
            Fill(3, 6, 12, 14, new Color(34, 148, 156));      // turquoise body
            Fill(4, 6, 11, 13, new Color(56, 186, 192));      // bright turquoise front
            Fill(4, 12, 11, 14, new Color(246, 232, 196));    // warm cream lower trim
            Fill(4, 11, 11, 11, new Color(224, 178, 74));     // gold band

            // Mail slot + peeking postcard corner
            Fill(4, 7, 10, 9, new Color(26, 88, 96));         // dark slot recess
            // White/cream postcard sticking out slightly on left-top
            Fill(5, 6, 9, 9, new Color(255, 248, 230));
            Plot(6, 7, new Color(214, 172, 104));
            Plot(7, 7, new Color(214, 172, 104));
            Plot(8, 7, new Color(44, 162, 172));              // tiny stamp
            Plot(9, 6, new Color(238, 224, 192));             // folded corner highlight

            // Raised red flag on right side
            Fill(13, 5, 13, 11, new Color(118, 42, 36));
            Fill(13, 5, 15, 7, new Color(224, 62, 56));
            Fill(14, 5, 15, 6, new Color(252, 108, 94));
            Plot(13, 11, new Color(234, 186, 74));            // brass pivot

            var tex = new Texture2D(device, w, h);
            tex.SetData(pixels);
            return tex;
        }

        public void Dispose()
        {
            if (_postTexture != null && !_postTexture.IsDisposed)
                _postTexture.Dispose();

            _postTexture = null;
        }
    }
}
