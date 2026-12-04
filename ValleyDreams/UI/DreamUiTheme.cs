using System;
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
        // Warm native Stardew Valley parchment & wood palette
        public static readonly Color ParchmentMain = new(0xF8, 0xEB, 0xD2);
        public static readonly Color ParchmentSecondary = new(0xEE, 0xDB, 0xB5);
        public static readonly Color CardCream = new(0xFF, 0xF7, 0xE6);
        public static readonly Color WoodBorder = new(0x5C, 0x34, 0x19);
        public static readonly Color WoodBorderSoft = new(0x8C, 0x5B, 0x35);
        public static readonly Color GoldAccent = new(0xE8, 0xB3, 0x43);
        public static readonly Color GreenAction = new(0x3A, 0x86, 0x47);
        public static readonly Color TealAction = new(0x2B, 0x88, 0x96);
        public static readonly Color CloudBlue = new(0x2E, 0x82, 0xBF);
        public static readonly Color PurpleAccent = new(0x7E, 0x52, 0xA8);
        public static readonly Color RedAlert = new(0xC4, 0x3D, 0x3D);
        public static readonly Color InkPrimary = new(0x3A, 0x23, 0x14);
        public static readonly Color InkSecondary = new(0x70, 0x52, 0x3B);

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
            float textScale = 0.84f)
        {
            if (rect.Width <= 4 || rect.Height <= 4)
                return;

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

            int iconSize = rect.Height >= 34 ? 16 : 14;
            int iconGap = icon.HasValue && !string.IsNullOrWhiteSpace(label) ? 6 : 0;
            int iconW = icon.HasValue ? iconSize + iconGap : 0;

            float availTextW = Math.Max(8f, (rect.Width - 12 - iconW) / Math.Max(0.4f, textScale));
            string fitted = TrimEllipsis(font, label, availTextW);
            Vector2 textSz = string.IsNullOrEmpty(fitted) ? Vector2.Zero : font.MeasureString(fitted) * textScale;

            int totalW = (int)textSz.X + (icon.HasValue ? iconSize + (textSz.X > 0 ? iconGap : 0) : 0);
            int startX = rect.X + Math.Max(4, (rect.Width - totalW) / 2);

            if (icon.HasValue)
            {
                Color iconTint = style == ButtonStyle.Chip && !isSelected && icon == DreamIconKind.StarFilled
                    ? new Color(212, 148, 28)
                    : fg;
                DreamPixelIcons.Draw(
                    b,
                    icon.Value,
                    new Rectangle(startX, rect.Y + (rect.Height - iconSize) / 2, iconSize, iconSize),
                    iconTint);
                startX += iconSize + iconGap;
            }

            if (!string.IsNullOrEmpty(fitted))
            {
                b.DrawString(
                    font,
                    fitted,
                    new Vector2(startX, rect.Y + (rect.Height - textSz.Y) / 2f),
                    fg,
                    0f,
                    Vector2.Zero,
                    textScale,
                    SpriteEffects.None,
                    0f);
            }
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

            string fitted = TrimEllipsis(font, text, maxWidth / Math.Max(0.3f, scale));
            b.DrawString(font, fitted, pos, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        public static float DrawWrappedText(
            SpriteBatch b,
            SpriteFont font,
            string? text,
            Rectangle bounds,
            Color color,
            int maxLines = 4,
            float scale = 0.84f)
        {
            if (string.IsNullOrWhiteSpace(text) || bounds.Width <= 16 || bounds.Height <= 8)
                return 0f;

            int wrapWidth = Math.Max(40, (int)(bounds.Width / Math.Max(0.3f, scale)));
            string parsed = Game1.parseText(text, font, wrapWidth);
            string[] lines = parsed.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            float lineHeight = font.LineSpacing * scale;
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

                b.DrawString(font, line, new Vector2(bounds.X, y), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                y += lineHeight;
            }

            return y - bounds.Y;
        }

        public static void DrawTooltipBox(SpriteBatch b, string title, string? subtitle = null)
        {
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(subtitle))
                return;

            const float titleScale = 0.86f;
            const float subScale = 0.78f;
            const int maxInnerW = 340;
            const int padX = 14;
            const int padY = 10;

            string wrappedTitle = string.IsNullOrWhiteSpace(title)
                ? string.Empty
                : Game1.parseText(title, Game1.smallFont, (int)(maxInnerW / titleScale));
            string wrappedSub = string.IsNullOrWhiteSpace(subtitle)
                ? string.Empty
                : Game1.parseText(subtitle, Game1.smallFont, (int)(maxInnerW / subScale));

            Vector2 tSize = string.IsNullOrEmpty(wrappedTitle) ? Vector2.Zero : Game1.smallFont.MeasureString(wrappedTitle) * titleScale;
            Vector2 sSize = string.IsNullOrEmpty(wrappedSub) ? Vector2.Zero : Game1.smallFont.MeasureString(wrappedSub) * subScale;

            int gap = (!string.IsNullOrEmpty(wrappedTitle) && !string.IsNullOrEmpty(wrappedSub)) ? 5 : 0;
            int w = Math.Max(110, (int)Math.Ceiling(Math.Max(tSize.X, sSize.X)) + padX * 2);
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

            float curY = y + padY;
            if (!string.IsNullOrEmpty(wrappedTitle))
            {
                b.DrawString(Game1.smallFont, wrappedTitle, new Vector2(x + padX, curY), InkPrimary, 0f, Vector2.Zero, titleScale, SpriteEffects.None, 0f);
                curY += tSize.Y + gap;
            }

            if (!string.IsNullOrEmpty(wrappedSub))
            {
                b.DrawString(Game1.smallFont, wrappedSub, new Vector2(x + padX, curY), InkSecondary, 0f, Vector2.Zero, subScale, SpriteEffects.None, 0f);
            }
        }

        public static string TrimEllipsis(SpriteFont font, string? text, float maxWidth)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            if (maxWidth <= 18f || font.MeasureString(text).X <= maxWidth)
                return text;

            const string ellipsis = "...";
            int len = text.Length;
            while (len > 1 && font.MeasureString(text.Substring(0, len) + ellipsis).X > maxWidth)
                len--;

            return len <= 1 ? ellipsis : text.Substring(0, len).TrimEnd() + ellipsis;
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
