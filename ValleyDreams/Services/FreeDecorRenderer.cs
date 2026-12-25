using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Mods;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    public sealed class FreeDecorRenderer : IDisposable
    {
        private readonly IModHelper _helper;
        private readonly FreeDecorService _decorService;
        private readonly DreamTourManager _tourManager;

        private Texture2D? _shadowOvalTexture;

        public FreeDecorRenderer(IModHelper helper, FreeDecorService decorService, DreamTourManager tourManager)
        {
            _helper = helper;
            _decorService = decorService;
            _tourManager = tourManager;
        }

        public void OnRenderedStep(RenderedStepEventArgs e)
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            if (e.Step == RenderSteps.World_Background)
            {
                DrawLayer(e.SpriteBatch, "ground");
            }
            else if (e.Step == RenderSteps.World_Sorted)
            {
                DrawLayer(e.SpriteBatch, "tabletop");

                if (_decorService.IsActive && Game1.activeClickableMenu == null && !ModEntry.IsMapPhoto)
                    DrawEditingOverlay(e.SpriteBatch);
            }
        }

        private void DrawLayer(SpriteBatch b, string targetLayer)
        {
            IEnumerable<FreeDecorPlacement> source = GetActivePlacementsForCurrentLocation();
            var list = new List<FreeDecorPlacement>();

            foreach (FreeDecorPlacement p in source)
            {
                string mode = string.Equals(p.LayerMode, "ground", StringComparison.OrdinalIgnoreCase)
                    ? "ground"
                    : "tabletop";
                if (mode == targetLayer)
                    list.Add(p);
            }

            if (list.Count == 0)
                return;

            list.Sort((a, c) => a.WorldY.CompareTo(c.WorldY));
            EnsureShadowTexture();

            FreeDecorPlacement? hoveredForRemoval = _decorService.IsActive && Game1.activeClickableMenu == null && !ModEntry.IsMapPhoto
                ? _decorService.FindHoveredPlacement(Game1.currentLocation)
                : null;

            string? locatedId = ModEntry.IsMapPhoto ? null : _decorService.ActiveLocatedPlacementId;

            foreach (FreeDecorPlacement p in list)
            {
                bool highlightRed = hoveredForRemoval != null && hoveredForRemoval.Id == p.Id;
                bool highlightGold = !string.IsNullOrEmpty(locatedId) && locatedId == p.Id;
                DrawSinglePlacement(b, p, alpha: 1.0f, highlightRed: highlightRed, highlightGold: highlightGold);
            }
        }

        public void OnRenderedWorld(SpriteBatch b)
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null)
                return;

            if (!_decorService.IsActive || !_decorService.IsEraserMode || Game1.activeClickableMenu != null)
                return;

            FreeDecorPlacement? hovered = _decorService.FindHoveredPlacement(Game1.currentLocation);
            if (hovered == null)
                return;

            string name = _decorService.Paintings.NameOf(hovered.QualifiedItemId);
            string label = _helper.Translation.Get("decor.eraser.hover_label", new { name });

            float top = WallPaintingService.IsPainting(hovered.QualifiedItemId)
                ? _decorService.Paintings.AreaOf(hovered).Top - 8f
                : hovered.WorldY - hovered.ElevationPx - 36f;
            Vector2 local = Game1.GlobalToLocal(Game1.viewport, new Vector2(hovered.WorldX, top));
            DrawWorldFloatingTag(b, local, label, new Color(188, 42, 38), Color.White);
        }

        private void DrawEditingOverlay(SpriteBatch b)
        {
            EnsureShadowTexture();

            if (_decorService.IsEraserMode)
            {
                // Eraser hover label is drawn in OnRenderedWorld (Deferred, scale 1.0f) to prevent Z-fighting
                return;
            }

            if (_decorService.IsCursorOnHudBar)
                return;

            Vector2 cursorWorld = _decorService.GetCursorWorldPosition();
            var ghost = new FreeDecorPlacement
            {
                QualifiedItemId = _decorService.SelectedQualifiedItemId,
                WorldX = cursorWorld.X,
                WorldY = cursorWorld.Y,
                Scale = _decorService.CurrentScale,
                Flipped = _decorService.Flipped,
                LayerMode = _decorService.LayerMode,
                ElevationPx = _decorService.ElevationPx
            };

            DrawSinglePlacement(b, ghost, alpha: 0.62f, highlightRed: false, highlightGold: false);
            if (WallPaintingService.IsPainting(ghost.QualifiedItemId))
            {
                _decorService.Paintings.DrawOutline(b, ghost, new Color(62, 218, 214) * 0.78f);
                return;
            }

            Vector2 localGhost = Game1.GlobalToLocal(Game1.viewport, new Vector2(ghost.WorldX, ghost.WorldY - ghost.ElevationPx));
            int boxSize = (int)(48f * ghost.Scale);
            Rectangle frame = new((int)MathF.Round(localGhost.X - boxSize / 2f), (int)MathF.Round(localGhost.Y - boxSize / 2f), boxSize, boxSize);
            Color reticle = new Color(62, 218, 214) * 0.78f;
            DrawOutline(b, frame, reticle, 2, 0.955f);
        }

        private void DrawSinglePlacement(SpriteBatch b, FreeDecorPlacement p, float alpha, bool highlightRed, bool highlightGold)
        {
            if (WallPaintingService.IsPainting(p.QualifiedItemId))
            {
                _decorService.Paintings.Draw(b, p, alpha, highlightRed, highlightGold);
                return;
            }

            ParsedItemData data = ItemRegistry.GetDataOrErrorItem(p.QualifiedItemId);
            if (data == null || data.IsErrorItem)
                return;

            Texture2D? tex = data.GetTexture();
            if (tex == null || tex.IsDisposed)
                return;

            Rectangle src = data.GetSourceRect();
            float scale = Math.Clamp(p.Scale <= 0f ? 1.0f : p.Scale, 0.5f, 1.5f);
            float drawScale = 3.0f * scale;

            Vector2 worldDrawPos = new(p.WorldX, p.WorldY - p.ElevationPx);
            Vector2 localPos = Game1.GlobalToLocal(Game1.viewport, worldDrawPos);

            // Pulsing golden locator beacon (from FreeDecorInspectorMenu Locate button)
            if (highlightGold)
            {
                float pulse = (float)(0.5 + 0.5 * Math.Sin(ModEntry.CurrentTick * 0.16));
                int haloSize = (int)(58 + 16 * pulse);
                Rectangle haloRect = new((int)MathF.Round(localPos.X - haloSize / 2f), (int)MathF.Round(localPos.Y - haloSize / 2f), haloSize, haloSize);
                b.Draw(Game1.staminaRect, haloRect, null, new Color(255, 218, 72) * (0.28f + 0.24f * pulse), 0f, Vector2.Zero, SpriteEffects.None, 0.945f);
                DrawOutline(b, haloRect, new Color(255, 234, 112), 3, 0.955f);

                // Bouncing golden pointer chevron above item
                int bob = (int)(Math.Sin(ModEntry.CurrentTick * 0.18) * 6);
                int arrowY = (int)MathF.Round(localPos.Y) - 46 + bob;
                int lx = (int)MathF.Round(localPos.X);
                b.Draw(Game1.staminaRect, new Rectangle(lx - 10, arrowY, 20, 6), null, new Color(255, 224, 82), 0f, Vector2.Zero, SpriteEffects.None, 0.955f);
                b.Draw(Game1.staminaRect, new Rectangle(lx - 6, arrowY + 6, 12, 5), null, new Color(255, 224, 82), 0f, Vector2.Zero, SpriteEffects.None, 0.955f);
                b.Draw(Game1.staminaRect, new Rectangle(lx - 2, arrowY + 11, 4, 5), null, new Color(255, 224, 82), 0f, Vector2.Zero, SpriteEffects.None, 0.955f);
            }

            if (_shadowOvalTexture != null && !_shadowOvalTexture.IsDisposed)
            {
                int shW = (int)(38f * scale);
                int shH = (int)(14f * scale);
                Rectangle shadowRect = new(
                    (int)MathF.Round(localPos.X - shW / 2f),
                    (int)MathF.Round(localPos.Y + (14f * scale)),
                    shW,
                    shH);
                b.Draw(_shadowOvalTexture, shadowRect, null, Color.Black * (0.25f * alpha), 0f, Vector2.Zero, SpriteEffects.None, 0.945f);
            }

            Vector2 origin = new(src.Width / 2f, src.Height / 2f);
            SpriteEffects fx = p.Flipped ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            b.Draw(
                tex,
                new Vector2(MathF.Round(localPos.X), MathF.Round(localPos.Y)),
                src,
                (highlightRed ? new Color(255, 148, 148) : Color.White) * alpha,
                0f,
                origin,
                drawScale,
                fx,
                0.95f);

            if (highlightRed)
            {
                int box = (int)(50f * scale);
                Rectangle r = new((int)MathF.Round(localPos.X - box / 2f), (int)MathF.Round(localPos.Y - box / 2f), box, box);
                DrawOutline(b, r, new Color(242, 56, 52) * 0.96f, 3, 0.955f);
            }
        }

        private static void DrawOutline(SpriteBatch b, Rectangle r, Color col, int t, float layerDepth)
        {
            b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, r.Width, t), null, col, 0f, Vector2.Zero, SpriteEffects.None, layerDepth);
            b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Bottom - t, r.Width, t), null, col, 0f, Vector2.Zero, SpriteEffects.None, layerDepth);
            b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, t, r.Height), null, col, 0f, Vector2.Zero, SpriteEffects.None, layerDepth);
            b.Draw(Game1.staminaRect, new Rectangle(r.Right - t, r.Y, t, r.Height), null, col, 0f, Vector2.Zero, SpriteEffects.None, layerDepth);
        }

        private static void DrawWorldFloatingTag(SpriteBatch b, Vector2 centerTop, string label, Color bg, Color fg)
        {
            Vector2 sz = Game1.smallFont.MeasureString(label);
            int padX = 12;
            int padY = 6;
            int w = (int)Math.Ceiling(sz.X) + padX * 2;
            int h = (int)Math.Ceiling(sz.Y) + padY * 2;
            int x = (int)Math.Round(centerTop.X - w / 2f);
            int y = (int)Math.Round(centerTop.Y - h);

            b.Draw(Game1.staminaRect, new Rectangle(x - 2, y - 2, w + 4, h + 4), Color.Black * 0.78f);
            b.Draw(Game1.staminaRect, new Rectangle(x, y, w, h), bg * 0.95f);
            b.DrawString(Game1.smallFont, label, new Vector2(x + padX + 1, y + padY + 1), Color.Black * 0.45f, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
            b.DrawString(Game1.smallFont, label, new Vector2(x + padX, y + padY), fg, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
        }

        private IEnumerable<FreeDecorPlacement> GetActivePlacementsForCurrentLocation()
        {
            if (_tourManager.IsInAnyTourLocation)
                return _tourManager.GetActiveTourFreeDecor();

            return _decorService.EnumeratePlayerPlacements(Game1.currentLocation);
        }

        private void EnsureShadowTexture()
        {
            if (_shadowOvalTexture != null && !_shadowOvalTexture.IsDisposed)
                return;

            GraphicsDevice? device = Game1.graphics?.GraphicsDevice;
            if (device == null)
                return;

            const int w = 16;
            const int h = 8;
            var pixels = new Color[w * h];
            float rx = w / 2f;
            float ry = h / 2f;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dx = (x + 0.5f - rx) / rx;
                    float dy = (y + 0.5f - ry) / ry;
                    float d2 = dx * dx + dy * dy;
                    if (d2 <= 1f)
                    {
                        float a = Math.Clamp(1f - d2 * 0.65f, 0.25f, 1f);
                        pixels[y * w + x] = new Color(255, 255, 255, (int)(a * 255));
                    }
                    else
                    {
                        pixels[y * w + x] = Color.Transparent;
                    }
                }
            }

            _shadowOvalTexture = new Texture2D(device, w, h);
            _shadowOvalTexture.SetData(pixels);
        }

        public void Dispose()
        {
            if (_shadowOvalTexture != null && !_shadowOvalTexture.IsDisposed)
                _shadowOvalTexture.Dispose();

            _shadowOvalTexture = null;
        }
    }
}
