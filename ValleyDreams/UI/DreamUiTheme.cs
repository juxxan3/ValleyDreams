using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDreams.UI
{
    public enum ButtonStyle
    {
        Primary,
        Secondary,
        Action,
        Danger,
        Cloud,
        Accent,
        Tab,
        Chip,
        Neutral
    }

    public static class DreamUiTheme
    {
        // Warm native Stardew Valley parchment & wood palette (high contrast)
        public static readonly Color ParchmentMain = new(0xF8, 0xEB, 0xD2);
        public static readonly Color ParchmentSecondary = new(0xEE, 0xDB, 0xB5);
        public static readonly Color CardCream = new(0xFF, 0xF8, 0xEA);
        public static readonly Color WoodBorder = new(0x5C, 0x34, 0x19);
        public static readonly Color WoodBorderSoft = new(0x8C, 0x5B, 0x35);
        public static readonly Color GoldAccent = new(0xE8, 0xB3, 0x43);
        public static readonly Color GreenAction = new(0x3A, 0x86, 0x47);
        public static readonly Color TealAction = new(0x2B, 0x88, 0x96);
        public static readonly Color CloudBlue = new(0x2E, 0x82, 0xBF);
        public static readonly Color PurpleAccent = new(0x7E, 0x52, 0xA8);
        public static readonly Color RedAlert = new(0xC4, 0x3D, 0x3D);
        public static readonly Color RoseHeart = new(0xD4, 0x42, 0x62);
        public static readonly Color AmberGold = new(0xC8, 0x84, 0x1E);
        public static readonly Color InkPrimary = new(0x2A, 0x16, 0x0B);
        public static readonly Color InkSecondary = new(0x5A, 0x3C, 0x26);
        /// <summary>v1.3.1: neutral pill for unknown data (farm map not recorded / cloud stub not downloaded).</summary>
        public static readonly Color NeutralGray = new(0x7D, 0x77, 0x6E);

        /// <summary>v1.4.2: Korean letters hang high in their line; this many pixels put them back in the middle of a button.</summary>
        public static int TextDrop => LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.ko ? 3 : 0;

        /// <summary>v1.4.2: distance between two lines written one by one. The Korean font asks for 44 px and its letters take 32.</summary>
        public static int LineHeight => Math.Min(Game1.smallFont.LineSpacing, 36);

        /// <summary>v1.4.2: room for a caption, tails included, over the frame of its control.</summary>
        public static int CaptionHeight => LineHeight + 4;

        /// <summary>v1.4.2: the lines a text takes at this width, in any language (Chinese and Japanese have no spaces to split by).</summary>
        public static string[] WrapLines(SpriteFont font, string? text, int maxWidth)
        {
            font = DreamLettering.For(font, text);
            int room = Math.Max(40, maxWidth);
            string[] lines = SplitLines(font, text, room);

            // The game adds the letters up one by one, and in Chinese and Japanese a line may end some pixels past the limit
            for (int tries = 0; tries < 3; tries++)
            {
                float widest = 0f;
                foreach (string line in lines)
                    widest = Math.Max(widest, font.MeasureString(line).X);
                if (widest <= maxWidth || room <= 40)
                    break;

                room = Math.Max(40, room - (int)Math.Ceiling(widest - maxWidth) - 2);
                lines = SplitLines(font, text, room);
            }

            return lines;
        }

        private static string[] SplitLines(SpriteFont font, string? text, int width)
        {
            string[] lines = Game1.parseText(text ?? string.Empty, font, width).Replace("\r", string.Empty).Split('\n');
            for (int i = 0; i < lines.Length; i++)
                lines[i] = lines[i].TrimEnd();
            return lines;
        }

        /// <summary>v1.4.2: the lines of a list such as "Buildings: 4 - Crops: 0": no item is split between two of them.</summary>
        public static string[] WrapItems(SpriteFont font, string text, int maxWidth)
        {
            const string separator = " - ";
            font = DreamLettering.For(font, text);
            var lines = new List<string>();
            foreach (string item in text.Split(separator))
            {
                string joined = lines.Count > 0 ? lines[^1] + separator + item : item;
                if (lines.Count > 0 && font.MeasureString(joined).X <= maxWidth)
                    lines[^1] = joined;
                else
                    lines.Add(item);
            }

            return lines.ToArray();
        }

        public static int MeasureButtonWidth(SpriteFont font, string label, bool hasIcon, int height = 38, int horizontalPad = 24)
        {
            font = DreamLettering.For(font, label);
            int iconSize = height >= 34 ? 16 : 14;
            int textW = string.IsNullOrEmpty(label) ? 0 : (int)Math.Ceiling(font.MeasureString(label).X);
            int iconGap = hasIcon && textW > 0 ? 6 : 0;
            int iconW = hasIcon ? iconSize + iconGap : 0;
            return textW + iconW + horizontalPad;
        }

        public static void DrawCrispText(
            SpriteBatch b,
            SpriteFont font,
            string? text,
            Vector2 pos,
            Color color,
            bool darkShadowForLightText = false)
        {
            if (string.IsNullOrEmpty(text))
                return;

            bool isLarge = ReferenceEquals(font, Game1.dialogueFont);
            font = DreamLettering.For(font, text);
            var snapped = new Vector2((int)Math.Round(pos.X), (int)Math.Round(pos.Y));
            if (darkShadowForLightText || (color.R > 200 && color.G > 200 && color.B > 200))
            {
                b.DrawString(font, text, snapped + new Vector2(1f, 1f), Color.Black * (0.40f * (color.A / 255f)), 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
                b.DrawString(font, text, snapped, color, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
            }
            else if (isLarge && color.A >= 250)
            {
                Utility.drawTextWithShadow(b, text, font, snapped, color);
            }
            else
            {
                // Crisp 1:1 native pixel draw on light parchment backgrounds (zero blurry double-shadow)
                b.DrawString(font, text, snapped, color, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
            }
        }

        public static void DrawPanelBox(
            SpriteBatch b,
            Rectangle rect,
            Color bg,
            Color border,
            int borderThickness = 3,
            bool withShadow = true)
        {
            if (rect.Width <= 0 || rect.Height <= 0)
                return;

            if (withShadow)
            {
                b.Draw(
                    Game1.staminaRect,
                    new Rectangle(rect.X + 3, rect.Y + 4, rect.Width, rect.Height),
                    Color.Black * 0.22f);
            }

            if (borderThickness > 0)
            {
                b.Draw(
                    Game1.staminaRect,
                    new Rectangle(
                        rect.X - borderThickness,
                        rect.Y - borderThickness,
                        rect.Width + borderThickness * 2,
                        rect.Height + borderThickness * 2),
                    border);
            }

            b.Draw(Game1.staminaRect, rect, bg);

            // Subtle top inner sheen for crisp Stardew wood/parchment depth
            if (rect.Height >= 10)
            {
                b.Draw(
                    Game1.staminaRect,
                    new Rectangle(rect.X, rect.Y, rect.Width, 2),
                    Color.White * 0.22f);
            }
        }

        public static void DrawStyledButton(
            SpriteBatch b,
            Rectangle rect,
            string label,
            SpriteFont font,
            ButtonStyle style,
            bool isHovered,
            bool isSelected = false,
            bool isDisabled = false,
            DreamIconKind? icon = null,
            float textScale = 1f,
            bool iconOnRight = false,
            Color? iconTintOverride = null,
            int iconPixels = 0)
        {
            if (rect.Width <= 4 || rect.Height <= 4)
                return;

            float effectiveScale = Math.Max(1f, textScale);
            (Color bg, Color fg, Color border) = ResolveButtonColors(style, isSelected, isDisabled);

            if (!isDisabled && isHovered)
                bg = Color.Lerp(bg, Color.White, 0.16f);

            Color finalBorder = isDisabled
                ? new Color(138, 122, 108)
                : (isSelected || isHovered ? GoldAccent : border);

            int bThick = isSelected ? 3 : 2;

            // Subtle drop shadow
            if (!isDisabled)
            {
                b.Draw(
                    Game1.staminaRect,
                    new Rectangle(rect.X + 2, rect.Y + 3, rect.Width, rect.Height),
                    Color.Black * 0.18f);
            }

            // Outer border
            b.Draw(
                Game1.staminaRect,
                new Rectangle(rect.X - bThick, rect.Y - bThick, rect.Width + bThick * 2, rect.Height + bThick * 2),
                finalBorder);

            // Fill
            b.Draw(Game1.staminaRect, rect, bg);

            // Top highlight & bottom bevel
            if (rect.Height >= 14)
            {
                b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Y, rect.Width, 2), Color.White * (isDisabled ? 0.08f : 0.22f));
                b.Draw(Game1.staminaRect, new Rectangle(rect.X, rect.Bottom - 2, rect.Width, 2), Color.Black * 0.16f);
            }

            // Active golden underline bar for selected tabs
            if (style == ButtonStyle.Tab && isSelected && rect.Height >= 16)
            {
                b.Draw(Game1.staminaRect, new Rectangle(rect.X + 4, rect.Bottom - 4, rect.Width - 8, 4), GoldAccent);
            }

            int iconSize = iconPixels > 0 ? iconPixels : rect.Height >= 34 ? 16 : 14;
            int iconGap = icon.HasValue && !string.IsNullOrWhiteSpace(label) ? 6 : 0;
            int iconW = icon.HasValue ? iconSize + iconGap : 0;

            float availTextW = Math.Max(8f, (rect.Width - 8 - iconW) / effectiveScale);
            string fitted = TrimEllipsis(font, label, availTextW);
            Vector2 textSz = string.IsNullOrEmpty(fitted) ? Vector2.Zero : font.MeasureString(fitted) * effectiveScale;

            int totalW = (int)Math.Ceiling(textSz.X) + (icon.HasValue ? iconSize + (textSz.X > 0 ? iconGap : 0) : 0);
            int startX = rect.X + Math.Max(4, (rect.Width - totalW) / 2);

            if (icon.HasValue && !iconOnRight)
            {
                Color iconTint = ResolveIconTint(style, isSelected, isDisabled, icon.Value, fg, iconTintOverride);
                DreamPixelIcons.Draw(
                    b,
                    icon.Value,
                    new Rectangle(startX, rect.Y + (rect.Height - iconSize) / 2, iconSize, iconSize),
                    iconTint);
                startX += iconSize + iconGap;
            }

            if (!string.IsNullOrEmpty(fitted))
            {
                int textY = (int)Math.Round(rect.Y + (rect.Height - textSz.Y) / 2f) + TextDrop;
                bool lightFg = fg.R > 200 && fg.G > 200 && fg.B > 200;
                DrawCrispText(b, font, fitted, new Vector2(startX, textY), fg, darkShadowForLightText: lightFg);
                startX += (int)Math.Ceiling(textSz.X) + iconGap;
            }

            if (icon.HasValue && iconOnRight)
            {
                Color iconTint = ResolveIconTint(style, isSelected, isDisabled, icon.Value, fg, iconTintOverride);
                DreamPixelIcons.Draw(
                    b,
                    icon.Value,
                    new Rectangle(startX, rect.Y + (rect.Height - iconSize) / 2, iconSize, iconSize),
                    iconTint);
            }
        }

        private static Color ResolveIconTint(
            ButtonStyle style,
            bool isSelected,
            bool isDisabled,
            DreamIconKind icon,
            Color fg,
            Color? overrideTint)
        {
            if (isDisabled)
                return fg;
            if (overrideTint.HasValue)
                return overrideTint.Value;
            if (style == ButtonStyle.Chip && !isSelected)
            {
                return icon switch
                {
                    DreamIconKind.StarFilled => new Color(212, 148, 28),
                    DreamIconKind.Flame => new Color(212, 92, 36),
                    DreamIconKind.Trophy => AmberGold,
                    DreamIconKind.Crown => new Color(206, 142, 22),
                    DreamIconKind.HeartFilled => RoseHeart,
                    _ => fg
                };
            }
            return fg;
        }

        public static void DrawEllipsisText(
            SpriteBatch b,
            SpriteFont font,
            string? text,
            Vector2 pos,
            float maxWidth,
            Color color,
            float scale = 1f)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            float effectiveScale = Math.Max(1f, scale);
            string fitted = TrimEllipsis(font, text, maxWidth / effectiveScale);
            DrawCrispText(b, font, fitted, pos, color);
        }

        public static float DrawWrappedText(
            SpriteBatch b,
            SpriteFont font,
            string? text,
            Rectangle bounds,
            Color color,
            int maxLines = 4,
            float scale = 1f)
        {
            if (string.IsNullOrWhiteSpace(text) || bounds.Width <= 16 || bounds.Height <= 8)
                return 0f;

            font = DreamLettering.For(font, text);
            float effectiveScale = Math.Max(1f, scale);
            int wrapWidth = Math.Max(40, (int)(bounds.Width / effectiveScale));
            string parsed = Game1.parseText(text, font, wrapWidth);
            string[] lines = parsed.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            float lineHeight = font.LineSpacing * effectiveScale;
            int allowedByHeight = Math.Max(1, (int)(bounds.Height / Math.Max(1f, lineHeight)));
            int limit = Math.Max(1, Math.Min(maxLines, allowedByHeight));

            int drawCount = Math.Min(lines.Length, limit);
            float y = bounds.Y;

            for (int i = 0; i < drawCount; i++)
            {
                string line = lines[i];
                bool isLastTruncated = i == drawCount - 1 && lines.Length > drawCount;
                if (isLastTruncated)
                    line = TrimEllipsis(font, line.TrimEnd() + "...", wrapWidth);
                else
                    line = TrimEllipsis(font, line, wrapWidth);

                DrawCrispText(b, font, line, new Vector2(bounds.X, y), color);
                y += lineHeight;
            }

            return y - bounds.Y;
        }

        public static void DrawTooltipBox(SpriteBatch b, string title, string? subtitle = null)
        {
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(subtitle))
                return;

            const int maxInnerW = 380;
            const int padX = 14;
            const int padY = 10;

            string wrappedTitle = string.IsNullOrWhiteSpace(title)
                ? string.Empty
                : Game1.parseText(title, Game1.smallFont, maxInnerW);
            string wrappedSub = string.IsNullOrWhiteSpace(subtitle)
                ? string.Empty
                : Game1.parseText(subtitle, Game1.smallFont, maxInnerW);

            Vector2 tSize = string.IsNullOrEmpty(wrappedTitle) ? Vector2.Zero : Game1.smallFont.MeasureString(wrappedTitle);
            Vector2 sSize = string.IsNullOrEmpty(wrappedSub) ? Vector2.Zero : Game1.smallFont.MeasureString(wrappedSub);

            int gap = (!string.IsNullOrEmpty(wrappedTitle) && !string.IsNullOrEmpty(wrappedSub)) ? 6 : 0;
            int w = Math.Max(120, (int)Math.Ceiling(Math.Max(tSize.X, sSize.X)) + padX * 2);
            int h = (int)Math.Ceiling(tSize.Y + gap + sSize.Y) + padY * 2;

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);
            int vw = Game1.uiViewport.Width;
            int vh = Game1.uiViewport.Height;

            int x = mx + 22;
            int y = my + 24;
            if (x + w + 12 > vw)
                x = Math.Max(10, mx - w - 16);
            if (y + h + 12 > vh)
                y = Math.Max(10, my - h - 14);

            x = Math.Clamp(x, 10, Math.Max(10, vw - w - 10));
            y = Math.Clamp(y, 10, Math.Max(10, vh - h - 10));

            DrawPanelBox(b, new Rectangle(x, y, w, h), CardCream, WoodBorder, borderThickness: 3, withShadow: true);

            int curY = y + padY;
            if (!string.IsNullOrEmpty(wrappedTitle))
            {
                DrawCrispText(b, Game1.smallFont, wrappedTitle, new Vector2(x + padX, curY), InkPrimary);
                curY += (int)Math.Ceiling(tSize.Y) + gap;
            }

            if (!string.IsNullOrEmpty(wrappedSub))
            {
                DrawCrispText(b, Game1.smallFont, wrappedSub, new Vector2(x + padX, curY), InkSecondary);
            }
        }

        // v1.3.2 (B12): bounded O(1) cache + binary search for TrimEllipsis
        private const int TrimCacheMaxEntries = 256;
        private static readonly Dictionary<(SpriteFont Font, string Text, int Width), string> TrimCache = new();

        public static string TrimEllipsis(SpriteFont font, string? text, float maxWidth)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            if (maxWidth <= 18f)
                return text;

            font = DreamLettering.For(font, text);
            int quantizedWidth = (int)MathF.Floor(maxWidth);
            var key = (font, text, quantizedWidth);
            if (TrimCache.TryGetValue(key, out string? cached))
                return cached;

            string result;
            if (font.MeasureString(text).X <= maxWidth)
            {
                result = text;
            }
            else
            {
                const string ellipsis = "...";
                int lo = 1;
                int hi = text.Length;
                int best = 1;
                while (lo <= hi)
                {
                    int mid = lo + ((hi - lo) >> 1);
                    if (font.MeasureString(text.Substring(0, mid) + ellipsis).X <= maxWidth)
                    {
                        best = mid;
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }

                result = best <= 1 ? ellipsis : text.Substring(0, best).TrimEnd() + ellipsis;
            }

            if (TrimCache.Count >= TrimCacheMaxEntries)
                TrimCache.Clear();
            TrimCache[key] = result;
            return result;
        }

        private static (Color Bg, Color Fg, Color Border) ResolveButtonColors(ButtonStyle style, bool isSelected, bool isDisabled)
        {
            if (isDisabled)
                return (new Color(188, 174, 156), new Color(118, 104, 90), new Color(138, 122, 108));

            return style switch
            {
                ButtonStyle.Primary => (TealAction, Color.White, new Color(24, 84, 92)),
                ButtonStyle.Action => (GreenAction, Color.White, new Color(32, 86, 42)),
                ButtonStyle.Danger => (RedAlert, Color.White, new Color(120, 32, 32)),
                ButtonStyle.Cloud => (CloudBlue, Color.White, new Color(26, 78, 122)),
                ButtonStyle.Accent => (PurpleAccent, Color.White, new Color(76, 42, 108)),
                ButtonStyle.Tab => isSelected
                    ? (TealAction, Color.White, WoodBorder)
                    : (ParchmentSecondary, InkPrimary, WoodBorderSoft),
                ButtonStyle.Chip => isSelected
                    ? (TealAction, Color.White, WoodBorder)
                    : (CardCream, InkPrimary, WoodBorderSoft),
                ButtonStyle.Neutral => (new Color(238, 214, 168), InkPrimary, WoodBorderSoft),
                _ => (ParchmentSecondary, InkPrimary, WoodBorder)
            };
        }
    }
}
