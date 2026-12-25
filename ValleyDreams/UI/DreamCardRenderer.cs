using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.Models;

namespace ValleyDreams.UI
{
    public sealed class DreamCardThemePalette
    {
        public string Id { get; init; } = "parchment";
        public Color Background { get; init; }
        public Color OuterFrame { get; init; }
        public Color InnerBorder { get; init; }
        public Color CornerAccent { get; init; }
        public Color TitleColor { get; init; }
        public Color BodyColor { get; init; }
        public Color AccentTextColor { get; init; }
        public Color CodeRibbonBg { get; init; }
        public Color CodeRibbonText { get; init; }
        public Color TagBg { get; init; }
        public Color TagText { get; init; }
        public Color StampMedallionBg { get; init; }
        public Color SwatchPrimary { get; init; }
    }

    public static class DreamCardRenderer
    {
        private static readonly Dictionary<string, DreamCardThemePalette> Palettes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["parchment"] = new DreamCardThemePalette
            {
                Id = "parchment",
                Background = new Color(252, 241, 214),
                OuterFrame = new Color(114, 72, 40),
                InnerBorder = new Color(218, 178, 108),
                CornerAccent = new Color(176, 122, 54),
                TitleColor = new Color(52, 30, 16),
                BodyColor = new Color(90, 62, 42),
                AccentTextColor = new Color(36, 120, 126),
                CodeRibbonBg = new Color(38, 134, 140),
                CodeRibbonText = Color.White,
                TagBg = new Color(236, 214, 168),
                TagText = new Color(68, 44, 24),
                StampMedallionBg = new Color(246, 232, 192),
                SwatchPrimary = new Color(236, 206, 152)
            },
            ["sunny_meadow"] = new DreamCardThemePalette
            {
                Id = "sunny_meadow",
                Background = new Color(244, 250, 224),
                OuterFrame = new Color(58, 118, 62),
                InnerBorder = new Color(232, 198, 84),
                CornerAccent = new Color(238, 184, 52),
                TitleColor = new Color(36, 74, 34),
                BodyColor = new Color(68, 96, 54),
                AccentTextColor = new Color(176, 112, 24),
                CodeRibbonBg = new Color(214, 146, 28),
                CodeRibbonText = Color.White,
                TagBg = new Color(214, 238, 186),
                TagText = new Color(38, 82, 40),
                StampMedallionBg = new Color(255, 248, 206),
                SwatchPrimary = new Color(122, 194, 96)
            },
            ["enchanted_forest"] = new DreamCardThemePalette
            {
                Id = "enchanted_forest",
                Background = new Color(228, 244, 234),
                OuterFrame = new Color(30, 84, 62),
                InnerBorder = new Color(98, 174, 134),
                CornerAccent = new Color(214, 182, 82),
                TitleColor = new Color(22, 62, 46),
                BodyColor = new Color(46, 86, 68),
                AccentTextColor = new Color(36, 128, 94),
                CodeRibbonBg = new Color(34, 116, 82),
                CodeRibbonText = new Color(246, 255, 242),
                TagBg = new Color(192, 228, 206),
                TagText = new Color(24, 72, 52),
                StampMedallionBg = new Color(240, 250, 236),
                SwatchPrimary = new Color(48, 136, 96)
            },
            ["coastal_breeze"] = new DreamCardThemePalette
            {
                Id = "coastal_breeze",
                Background = new Color(234, 248, 252),
                OuterFrame = new Color(34, 92, 132),
                InnerBorder = new Color(96, 194, 212),
                CornerAccent = new Color(240, 196, 102),
                TitleColor = new Color(24, 62, 92),
                BodyColor = new Color(52, 92, 116),
                AccentTextColor = new Color(26, 136, 152),
                CodeRibbonBg = new Color(32, 136, 162),
                CodeRibbonText = Color.White,
                TagBg = new Color(198, 234, 246),
                TagText = new Color(24, 74, 104),
                StampMedallionBg = new Color(248, 252, 255),
                SwatchPrimary = new Color(72, 182, 206)
            },
            ["starry_night"] = new DreamCardThemePalette
            {
                Id = "starry_night",
                Background = new Color(34, 40, 74),
                OuterFrame = new Color(216, 178, 76),
                InnerBorder = new Color(118, 110, 174),
                CornerAccent = new Color(255, 224, 112),
                TitleColor = new Color(255, 238, 172),
                BodyColor = new Color(212, 218, 244),
                AccentTextColor = new Color(142, 218, 242),
                CodeRibbonBg = new Color(218, 172, 54),
                CodeRibbonText = new Color(30, 26, 52),
                TagBg = new Color(62, 68, 116),
                TagText = new Color(244, 236, 196),
                StampMedallionBg = new Color(54, 62, 108),
                SwatchPrimary = new Color(46, 54, 102)
            },
            ["golden_sunset"] = new DreamCardThemePalette
            {
                Id = "golden_sunset",
                Background = new Color(255, 236, 216),
                OuterFrame = new Color(138, 52, 58),
                InnerBorder = new Color(238, 152, 86),
                CornerAccent = new Color(248, 196, 82),
                TitleColor = new Color(92, 32, 42),
                BodyColor = new Color(116, 62, 54),
                AccentTextColor = new Color(188, 76, 48),
                CodeRibbonBg = new Color(196, 78, 56),
                CodeRibbonText = Color.White,
                TagBg = new Color(248, 206, 172),
                TagText = new Color(96, 36, 38),
                StampMedallionBg = new Color(255, 244, 226),
                SwatchPrimary = new Color(232, 118, 74)
            }
        };

        private static readonly Dictionary<string, Texture2D> StampCache = new(StringComparer.OrdinalIgnoreCase);

        public static DreamCardThemePalette GetPalette(string? themeId)
        {
            string normalized = DreamCardProfile.NormalizeThemeId(themeId);
            return Palettes.TryGetValue(normalized, out DreamCardThemePalette? palette)
                ? palette
                : Palettes["parchment"];
        }

        public static Texture2D? GetStampTexture(string? stampId)
        {
            string normalized = DreamCardProfile.NormalizeStampId(stampId);
            if (StampCache.TryGetValue(normalized, out Texture2D? existing) && !existing.IsDisposed)
                return existing;

            GraphicsDevice? device = Game1.graphics?.GraphicsDevice;
            if (device == null)
                return null;

            Texture2D created = BuildStampTexture16x16(device, normalized);
            StampCache[normalized] = created;
            return created;
        }

        public static void DrawCardFrame(
            SpriteBatch b,
            Rectangle bounds,
            DreamCardThemePalette palette,
            string? stampId,
            int stampSize = 32,
            bool isHovered = false)
        {
            // Soft drop shadow
            b.Draw(
                Game1.staminaRect,
                new Rectangle(bounds.X + 3, bounds.Y + (isHovered ? 6 : 4), bounds.Width, bounds.Height),
                Color.Black * (isHovered ? 0.30f : 0.20f));

            // Outer stylized frame (golden highlight on hover)
            Color outerBorder = isHovered ? DreamUiTheme.GoldAccent : palette.OuterFrame;
            int borderThick = isHovered ? 4 : 3;
            b.Draw(
                Game1.staminaRect,
                new Rectangle(bounds.X - borderThick, bounds.Y - borderThick, bounds.Width + borderThick * 2, bounds.Height + borderThick * 2),
                outerBorder);
            b.Draw(Game1.staminaRect, bounds, palette.Background);

            // Inner decorative postcard border
            Rectangle inner = new(bounds.X + 4, bounds.Y + 4, bounds.Width - 8, bounds.Height - 8);
            DrawRectOutline(b, inner, isHovered ? Color.Lerp(palette.InnerBorder, DreamUiTheme.GoldAccent, 0.45f) : palette.InnerBorder, 2);

            // Decorative pixel corners
            const int c = 6;
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X + 2, bounds.Y + 2, c, c), palette.CornerAccent);
            b.Draw(Game1.staminaRect, new Rectangle(bounds.Right - 2 - c, bounds.Y + 2, c, c), palette.CornerAccent);
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X + 2, bounds.Bottom - 2 - c, c, c), palette.CornerAccent);
            b.Draw(Game1.staminaRect, new Rectangle(bounds.Right - 2 - c, bounds.Bottom - 2 - c, c, c), palette.CornerAccent);

            // Postal stamp medallion in top-right corner
            if (stampSize > 0)
            {
                int medPad = 4;
                int medSize = stampSize + medPad * 2;
                Rectangle medRect = new(bounds.Right - medSize - 8, bounds.Y + 8, medSize, medSize);
                b.Draw(Game1.staminaRect, new Rectangle(medRect.X - 2, medRect.Y - 2, medRect.Width + 4, medRect.Height + 4), palette.InnerBorder);
                b.Draw(Game1.staminaRect, medRect, palette.StampMedallionBg);

                Texture2D? stampTex = GetStampTexture(stampId);
                if (stampTex != null && !stampTex.IsDisposed)
                {
                    b.Draw(stampTex, new Rectangle(medRect.X + medPad, medRect.Y + medPad, stampSize, stampSize), Color.White);
                }
            }
        }

        public static void DrawPolaroidPreview(
            SpriteBatch b,
            Rectangle bounds,
            Texture2D? preview,
            DreamCardThemePalette palette,
            string noPreviewText,
            bool preserveFullImage = false)
        {
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X - 3, bounds.Y - 3, bounds.Width + 6, bounds.Height + 6), palette.OuterFrame * 0.88f);
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X - 2, bounds.Y - 2, bounds.Width + 4, bounds.Height + 4), Color.White);

            if (preview != null && !preview.IsDisposed && preview.Width > 0 && preview.Height > 0)
            {
                b.Draw(Game1.staminaRect, bounds, new Color(24, 20, 18));

                if (preserveFullImage)
                {
                    // Aspect-fit (contain): shows 100% of the farm map cleanly without distortion
                    float scale = Math.Min(bounds.Width / (float)preview.Width, bounds.Height / (float)preview.Height);
                    int dw = Math.Max(1, (int)Math.Round(preview.Width * scale));
                    int dh = Math.Max(1, (int)Math.Round(preview.Height * scale));
                    var dest = new Rectangle(bounds.X + (bounds.Width - dw) / 2, bounds.Y + (bounds.Height - dh) / 2, dw, dh);
                    b.Draw(preview, dest, Color.White);
                }
                else
                {
                    // Aspect-fill (cover center-crop): crisp full-bleed polaroid with zero stretching
                    float targetAspect = bounds.Width / (float)Math.Max(1, bounds.Height);
                    float srcAspect = preview.Width / (float)preview.Height;

                    Rectangle srcRect;
                    if (srcAspect > targetAspect)
                    {
                        int cropW = Math.Max(1, (int)Math.Round(preview.Height * targetAspect));
                        int sx = Math.Max(0, (preview.Width - cropW) / 2);
                        srcRect = new Rectangle(sx, 0, Math.Min(cropW, preview.Width - sx), preview.Height);
                    }
                    else
                    {
                        int cropH = Math.Max(1, (int)Math.Round(preview.Width / targetAspect));
                        int sy = Math.Max(0, (preview.Height - cropH) / 2);
                        srcRect = new Rectangle(0, sy, preview.Width, Math.Min(cropH, preview.Height - sy));
                    }

                    b.Draw(preview, bounds, srcRect, Color.White);
                }
            }
            else
            {
                b.Draw(Game1.staminaRect, bounds, Color.Lerp(palette.Background, palette.OuterFrame, 0.22f));

                // A small photo has its badges above and below and no room for words in between
                if (bounds.Height < 124)
                {
                    int icon = Math.Clamp((bounds.Height - 8) / 10, 2, 5) * 10;
                    DreamPixelIcons.Draw(b, DreamIconKind.Camera, new Rectangle(bounds.Center.X - icon / 2, bounds.Center.Y - icon / 2, icon, icon), palette.BodyColor * 0.4f);
                    return;
                }

                var textBounds = new Rectangle(bounds.X + 10, bounds.Y + Math.Max(10, bounds.Height / 2 - 26), bounds.Width - 20, bounds.Height - 20);
                DreamUiTheme.DrawWrappedText(b, Game1.smallFont, noPreviewText, textBounds, palette.BodyColor, maxLines: 3, scale: 1f);
            }
        }

        public static void DrawCodePlaque(SpriteBatch b, Rectangle bounds, string dreamCode, DreamCardThemePalette palette, float scale = 1f)
        {
            float effectiveScale = Math.Max(1f, scale);
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X - 1, bounds.Y - 1, bounds.Width + 2, bounds.Height + 2), palette.OuterFrame);
            b.Draw(Game1.staminaRect, bounds, palette.CodeRibbonBg);

            // A code is there to be shared, so it is never cut: its letters come closer together where the font sets them far apart
            SpriteFont font = Game1.smallFont;
            float spacing = font.Spacing;
            float excess = font.MeasureString(dreamCode).X * effectiveScale - (bounds.Width - 10);
            if (excess > 0 && dreamCode.Length > 1)
                font.Spacing = spacing - Math.Min(6f, (float)Math.Ceiling(excess / (dreamCode.Length - 1)));

            try
            {
                Vector2 sz = font.MeasureString(dreamCode) * effectiveScale;
                int tx = (int)Math.Round(bounds.X + (bounds.Width - sz.X) / 2f);
                int ty = (int)Math.Round(bounds.Y + (bounds.Height - sz.Y) / 2f) + DreamUiTheme.TextDrop;
                DreamUiTheme.DrawCrispText(b, font, dreamCode, new Vector2(tx, ty), palette.CodeRibbonText);
            }
            finally
            {
                font.Spacing = spacing;
            }
        }

        public static int DrawTagChips(
            SpriteBatch b,
            int startX,
            int y,
            int maxWidth,
            IReadOnlyList<string>? tags,
            DreamCardThemePalette palette,
            Func<string, string> localizeTag,
            float scale = 1f)
        {
            if (tags == null || tags.Count == 0)
                return 0;

            float effectiveScale = Math.Max(1f, scale);
            int curX = startX;
            int h = 28;
            int drawn = 0;

            foreach (string tag in tags)
            {
                if (drawn >= DreamCardProfile.MaxTags)
                    break;

                string label = "#" + localizeTag(tag);
                Vector2 sz = Game1.smallFont.MeasureString(label) * effectiveScale;
                int chipW = (int)Math.Ceiling(sz.X) + 14;
                if (curX + chipW > startX + maxWidth)
                    break;

                var rect = new Rectangle(curX, y, chipW, h);
                b.Draw(Game1.staminaRect, new Rectangle(rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2), palette.InnerBorder * 0.8f);
                b.Draw(Game1.staminaRect, rect, palette.TagBg);

                int tx = (int)Math.Round(rect.X + (rect.Width - sz.X) / 2f);
                int ty = (int)Math.Round(rect.Y + (rect.Height - sz.Y) / 2f) + DreamUiTheme.TextDrop;
                DreamUiTheme.DrawCrispText(b, Game1.smallFont, label, new Vector2(tx, ty), palette.TagText);

                curX += chipW + 6;
                drawn++;
            }

            return drawn > 0 ? h : 0;
        }

        public static bool ExportPostcardPng(string? previewPngPath, DreamFarmSnapshot snapshot, string destPngPath, IMonitor monitor)
        {
            try
            {
                GraphicsDevice? device = Game1.graphics?.GraphicsDevice;
                if (device == null)
                    return false;

                const int outW = 400;
                const int outH = 280;
                DreamCardThemePalette palette = GetPalette(snapshot.CardThemeId);
                var canvas = new Color[outW * outH];

                void FillRect(int x0, int y0, int w, int h, Color c)
                {
                    int x1 = Math.Min(outW, x0 + w);
                    int y1 = Math.Min(outH, y0 + h);
                    for (int y = Math.Max(0, y0); y < y1; y++)
                        for (int x = Math.Max(0, x0); x < x1; x++)
                            canvas[y * outW + x] = c;
                }

                // Frame & themed background
                FillRect(0, 0, outW, outH, palette.OuterFrame);
                FillRect(6, 6, outW - 12, outH - 12, palette.Background);
                // Inner border
                FillRect(12, 12, outW - 24, 2, palette.InnerBorder);
                FillRect(12, outH - 14, outW - 24, 2, palette.InnerBorder);
                FillRect(12, 12, 2, outH - 24, palette.InnerBorder);
                FillRect(outW - 14, 12, 2, outH - 24, palette.InnerBorder);
                // Decorative corners
                FillRect(8, 8, 10, 10, palette.CornerAccent);
                FillRect(outW - 18, 8, 10, 10, palette.CornerAccent);
                FillRect(8, outH - 18, 10, 10, palette.CornerAccent);
                FillRect(outW - 18, outH - 18, 10, 10, palette.CornerAccent);

                // Polaroid photo slot
                const int photoX = 24;
                const int photoY = 22;
                const int photoW = 352;
                const int photoH = 192;
                FillRect(photoX - 4, photoY - 4, photoW + 8, photoH + 8, palette.OuterFrame);
                FillRect(photoX - 2, photoY - 2, photoW + 4, photoH + 4, Color.White);
                FillRect(photoX, photoY, photoW, photoH, Color.Lerp(palette.Background, palette.OuterFrame, 0.25f));

                // Blit preview.png nearest-neighbor into photo slot if available
                if (!string.IsNullOrWhiteSpace(previewPngPath) && File.Exists(previewPngPath))
                {
                    using FileStream fs = File.OpenRead(previewPngPath);
                    using Texture2D srcTex = Texture2D.FromStream(device, fs);
                    var srcData = new Color[srcTex.Width * srcTex.Height];
                    srcTex.GetData(srcData);

                    for (int dy = 0; dy < photoH; dy++)
                    {
                        int sy = Math.Clamp((int)((dy / (float)photoH) * srcTex.Height), 0, srcTex.Height - 1);
                        for (int dx = 0; dx < photoW; dx++)
                        {
                            int sx = Math.Clamp((int)((dx / (float)photoW) * srcTex.Width), 0, srcTex.Width - 1);
                            canvas[(photoY + dy) * outW + (photoX + dx)] = srcData[sy * srcTex.Width + sx];
                        }
                    }
                }

                // Bottom code ribbon banner + decorative stamp medallion
                FillRect(24, 224, 290, 34, palette.OuterFrame);
                FillRect(26, 226, 286, 30, palette.CodeRibbonBg);

                // Draw crisp 3x5 bitmap font DreamCode into bottom ribbon
                string codeText = string.IsNullOrWhiteSpace(snapshot.DreamCode)
                    ? DreamCardProfile.GenerateStableDreamCode(snapshot.Id)
                    : snapshot.DreamCode.ToUpperInvariant();
                DrawPixelBitmapText(canvas, outW, outH, codeText, 42, 234, 3, palette.CodeRibbonText);

                // Stamp medallion bottom-right (32x32 scaled 2x from 16x16)
                FillRect(334, 220, 42, 42, palette.InnerBorder);
                FillRect(336, 222, 38, 38, palette.StampMedallionBg);
                Color[] stampPixels = BuildStampPixels16x16(DreamCardProfile.NormalizeStampId(snapshot.CardStampId));
                for (int sy = 0; sy < 16; sy++)
                {
                    for (int sx = 0; sx < 16; sx++)
                    {
                        Color px = stampPixels[sy * 16 + sx];
                        if (px.A == 0)
                            continue;
                        FillRect(339 + sx * 2, 225 + sy * 2, 2, 2, px);
                    }
                }

                using var outTex = new Texture2D(device, outW, outH);
                outTex.SetData(canvas);
                using FileStream outStream = File.Create(destPngPath);
                outTex.SaveAsPng(outStream, outW, outH);
                return true;
            }
            catch (Exception ex)
            {
                monitor.Log($"[ValleyDreams] Could not export postcard PNG '{destPngPath}': {ex.Message}", LogLevel.Trace);
                return false;
            }
        }

        public static void DisposeAll()
        {
            foreach (Texture2D tex in StampCache.Values)
            {
                if (!tex.IsDisposed)
                    tex.Dispose();
            }

            StampCache.Clear();
        }

        private static void DrawRectOutline(SpriteBatch b, Rectangle r, Color color, int thickness)
        {
            b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, r.Width, thickness), color);
            b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Bottom - thickness, r.Width, thickness), color);
            b.Draw(Game1.staminaRect, new Rectangle(r.X, r.Y, thickness, r.Height), color);
            b.Draw(Game1.staminaRect, new Rectangle(r.Right - thickness, r.Y, thickness, r.Height), color);
        }

        private static Texture2D BuildStampTexture16x16(GraphicsDevice device, string stampId)
        {
            Color[] pixels = BuildStampPixels16x16(stampId);
            var tex = new Texture2D(device, 16, 16);
            tex.SetData(pixels);
            return tex;
        }

        private static Color[] BuildStampPixels16x16(string stampId)
        {
            // 16x16 pixel art patterns with palette map
            var (rows, map) = stampId switch
            {
                "coffee" => (
                    new[]
                    {
                        ".....s...s......",
                        "....s...s.......",
                        ".....s...s......",
                        "................",
                        "..oooooooooo....",
                        "..oCCCCCCCCo....",
                        "..owwwwwwwwwoo..",
                        "..owbbbbbbwwo.o.",
                        "..owwwwwwwwwo.o.",
                        "..owbbbbbbwwoo..",
                        "..owwwwwwwwwo...",
                        "...owwwwwwwo....",
                        "....ooooooo.....",
                        ".oooooooooooo...",
                        "..dddddddddd....",
                        "................"
                    },
                    new Dictionary<char, Color>
                    {
                        ['s'] = new Color(218, 224, 232),
                        ['o'] = new Color(72, 46, 32),
                        ['C'] = new Color(118, 66, 36),
                        ['w'] = new Color(248, 240, 222),
                        ['b'] = new Color(64, 168, 174),
                        ['d'] = new Color(214, 186, 138)
                    }
                ),
                "sunflower" => (
                    new[]
                    {
                        ".....yy..yy.....",
                        "...yyyyyyyyyy...",
                        "..yyYyyyyyyYyy..",
                        ".yyYooooooooYyy.",
                        ".yyoBBBBBBBBoYy.",
                        "..yoBbbBBbbBoy..",
                        ".yyoBBBBBBBBoYy.",
                        ".yyoBbbBBbbBoYy.",
                        "..yoBBBBBBBBoy..",
                        ".yyYooooooooYyy.",
                        "..yyYyyyyyyYyy..",
                        "...yyyyggyyyy...",
                        ".....yyggyy.....",
                        "....gg.gg.gg....",
                        ".....gggggg.....",
                        ".......gg......."
                    },
                    new Dictionary<char, Color>
                    {
                        ['y'] = new Color(248, 198, 44),
                        ['Y'] = new Color(255, 234, 108),
                        ['o'] = new Color(96, 54, 24),
                        ['B'] = new Color(122, 68, 32),
                        ['b'] = new Color(78, 42, 18),
                        ['g'] = new Color(68, 152, 62)
                    }
                ),
                "heart" => (
                    new[]
                    {
                        "................",
                        "..oooo....oooo..",
                        ".oRRRRo..oRRRRo.",
                        "oRhhRRRoORRRRRRo",
                        "oRhRRRRooRRRRRRo",
                        "oRRRRRRRRRRRRRRo",
                        "oRRRRRRRRRRRRRRo",
                        ".oRRRRRRRRRRRRo.",
                        "..oRRRRRRRRRRo..",
                        "...oRRRRRRRRo...",
                        "....oRRRRRRo....",
                        ".....oRRRRo.....",
                        "......oRRo......",
                        ".......oo.......",
                        "................",
                        "................"
                    },
                    new Dictionary<char, Color>
                    {
                        ['o'] = new Color(116, 26, 36),
                        ['O'] = new Color(116, 26, 36),
                        ['R'] = new Color(224, 52, 68),
                        ['h'] = new Color(255, 168, 178)
                    }
                ),
                "moon" => (
                    new[]
                    {
                        "......ooooo.....",
                        "....ooYYYYYo....",
                        "...oYYYYYYYo....",
                        "..oYYYYooo......",
                        ".oYYYYo.........",
                        ".oYYYo....s.....",
                        ".oYYYo...sss....",
                        ".oYYYo....s.....",
                        ".oYYYo..........",
                        ".oYYYYo.....s...",
                        "..oYYYYooo......",
                        "...oYYYYYYYo....",
                        "....ooYYYYYo....",
                        "......ooooo.....",
                        "................",
                        "................"
                    },
                    new Dictionary<char, Color>
                    {
                        ['o'] = new Color(128, 94, 34),
                        ['Y'] = new Color(255, 224, 106),
                        ['s'] = new Color(255, 248, 192)
                    }
                ),
                "sprout" => (
                    new[]
                    {
                        "................",
                        "..oooo....oooo..",
                        ".oGGGGoo.oGGGGoo",
                        ".oGhhGGooGGhhGGo",
                        "..oGGGGooGGGGo..",
                        "...ooGGooGGoo...",
                        ".....oGooGo.....",
                        "......oGGo......",
                        "......oGGo......",
                        "......oGGo......",
                        ".....ooGGoo.....",
                        "...oobbbbbboo...",
                        "..obBBBBBBBBbo..",
                        "..obbbbbbbbbbo..",
                        "...oooooooooo...",
                        "................"
                    },
                    new Dictionary<char, Color>
                    {
                        ['o'] = new Color(46, 86, 38),
                        ['G'] = new Color(82, 184, 72),
                        ['h'] = new Color(164, 236, 122),
                        ['b'] = new Color(112, 68, 38),
                        ['B'] = new Color(148, 94, 54)
                    }
                ),
                "gem" => (
                    new[]
                    {
                        "................",
                        "....oooooooo....",
                        "...oCccccccCo...",
                        "..oCchhhhhccCo..",
                        ".oCchhBBBBcccCo.",
                        ".oooooooooooooo.",
                        ".oBbbBBBBBBbbBo.",
                        "..oBbbBBBBbbBo..",
                        "...oBbbBBbbBo...",
                        "....oBbbbbBo....",
                        ".....oBbbBo.....",
                        "......oBBo......",
                        ".......oo.......",
                        "................",
                        "................",
                        "................"
                    },
                    new Dictionary<char, Color>
                    {
                        ['o'] = new Color(28, 62, 108),
                        ['C'] = new Color(92, 208, 242),
                        ['c'] = new Color(64, 174, 226),
                        ['h'] = new Color(204, 248, 255),
                        ['B'] = new Color(44, 128, 206),
                        ['b'] = new Color(66, 162, 228)
                    }
                ),
                "crown" => (
                    new[]
                    {
                        "................",
                        ".......oo.......",
                        "..oo..oYYo..oo..",
                        ".oYYo.oYYo.oYYo.",
                        ".oYYooYYYYooYYo.",
                        ".oYYYYYYYYYYYYo.",
                        ".oYYrYYbYYrYYYo.",
                        ".oYYYYYYYYYYYYo.",
                        "..oYYYYYYYYYYo..",
                        "..oGGGGGGGGGGoo.",
                        "..oooooooooooo..",
                        "................",
                        "................",
                        "................",
                        "................",
                        "................"
                    },
                    new Dictionary<char, Color>
                    {
                        ['o'] = new Color(118, 76, 18),
                        ['Y'] = new Color(255, 214, 62),
                        ['G'] = new Color(224, 162, 34),
                        ['r'] = new Color(222, 56, 66),
                        ['b'] = new Color(56, 172, 224)
                    }
                ),
                _ => ( // "star"
                    new[]
                    {
                        ".......oo.......",
                        "......oYYo......",
                        "......oYYo......",
                        ".....oYhYYo.....",
                        ".ooooOYhYYOoooo.",
                        "oYYYYYYhYYYYYYYo",
                        ".oYYYYYYYYYYYYo.",
                        "..ooYYYYYYYYoo..",
                        "...oYYYYYYYYo...",
                        "...oYYYYYYYYo...",
                        "..oYYYYooYYYYo..",
                        "..oYYYoo.oYYYo..",
                        ".oYYYoo...oYYYo.",
                        ".oooo......oooo.",
                        "................",
                        "................"
                    },
                    new Dictionary<char, Color>
                    {
                        ['o'] = new Color(142, 92, 22),
                        ['O'] = new Color(142, 92, 22),
                        ['Y'] = new Color(255, 214, 62),
                        ['h'] = new Color(255, 246, 172)
                    }
                )
            };

            var pixels = new Color[16 * 16];
            for (int y = 0; y < 16 && y < rows.Length; y++)
            {
                string row = rows[y];
                for (int x = 0; x < 16 && x < row.Length; x++)
                {
                    if (map.TryGetValue(row[x], out Color c))
                        pixels[y * 16 + x] = c;
                    else
                        pixels[y * 16 + x] = Color.Transparent;
                }
            }

            return pixels;
        }

        private static void DrawPixelBitmapText(Color[] canvas, int cw, int ch, string text, int startX, int startY, int scale, Color color)
        {
            int cursorX = startX;
            foreach (char chChar in text)
            {
                string[] glyph = GetMiniGlyph3x5(chChar);
                for (int gy = 0; gy < glyph.Length; gy++)
                {
                    for (int gx = 0; gx < glyph[gy].Length; gx++)
                    {
                        if (glyph[gy][gx] != '#')
                            continue;

                        for (int sy = 0; sy < scale; sy++)
                        {
                            for (int sx = 0; sx < scale; sx++)
                            {
                                int px = cursorX + gx * scale + sx;
                                int py = startY + gy * scale + sy;
                                if (px >= 0 && px < cw && py >= 0 && py < ch)
                                    canvas[py * cw + px] = color;
                            }
                        }
                    }
                }

                cursorX += 4 * scale;
            }
        }

        private static string[] GetMiniGlyph3x5(char c)
        {
            return char.ToUpperInvariant(c) switch
            {
                'V' => new[] { "#.#", "#.#", "#.#", "#.#", ".#." },
                'D' => new[] { "##.", "#.#", "#.#", "#.#", "##." },
                '-' => new[] { "...", "...", "###", "...", "..." },
                '0' => new[] { "###", "#.#", "#.#", "#.#", "###" },
                '1' => new[] { ".#.", "##.", ".#.", ".#.", "###" },
                '2' => new[] { "###", "..#", "###", "#..", "###" },
                '3' => new[] { "###", "..#", "###", "..#", "###" },
                '4' => new[] { "#.#", "#.#", "###", "..#", "..#" },
                '5' => new[] { "###", "#..", "###", "..#", "###" },
                '6' => new[] { "###", "#..", "###", "#.#", "###" },
                '7' => new[] { "###", "..#", "..#", ".#.", ".#." },
                '8' => new[] { "###", "#.#", "###", "#.#", "###" },
                '9' => new[] { "###", "#.#", "###", "..#", "###" },
                _ => new[] { "...", "...", "...", "...", "..." }
            };
        }

        private static string TrimText(SpriteFont font, string? text, int maxWidth)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            if (maxWidth <= 20 || font.MeasureString(text).X <= maxWidth)
                return text;

            const string ellipsis = "...";
            int len = text.Length;
            while (len > 3 && font.MeasureString(text.Substring(0, len) + ellipsis).X > maxWidth)
                len--;

            return text.Substring(0, len) + ellipsis;
        }
    }
}
