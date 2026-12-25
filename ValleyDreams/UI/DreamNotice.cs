using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Menus;

namespace ValleyDreams.UI
{
    /// <summary>
    /// v1.4.2: the notices of this mod. The game writes a notice on a single line however long it is, piles up as many as
    /// arrive and draws them behind an open window. Here a long one is folded inside the same frame made taller, it stays for
    /// as long as it takes to read, two at most share the screen, and while a window of this mod is open the last one stands
    /// on its upper edge like a ribbon, in sight.
    /// </summary>
    public sealed class DreamNotice : HUDMessage
    {
        private const int MaxTogether = 2;
        private const float Scale = 4f;
        private const int IconBoxWidth = 104, EndCapWidth = 24, ScreenMargin = 16;
        private const int EdgeRows = 8, FrameRows = 24;  // between both edges every row of the frame is alike, so it can stretch
        private const int TextInset = 28;                // from the outside of the frame to the first line
        private const float ComfortableWidth = 880f, ComfortableLargeWidth = 640f;
        private const float ReadingMsPerPixel = 5.5f;    // by width, not by letters: right for every language

        private readonly float _startTime;
        private string _folded = string.Empty;
        private float _foldedFor = -1f;
        private string[] _ribbonLines = Array.Empty<string>();
        private int _ribbonWidth;
        private int _ribbonFor = -1;

        private DreamNotice(string text, int whatType)
            : base(text, whatType)
        {
            timeLeft = _startTime = Math.Max(timeLeft, DreamLettering.For(Game1.smallFont, text).MeasureString(text).X * ReadingMsPerPixel);
        }

        public static void Show(string? text, int whatType = newQuest_type) => Add(text, whatType, large: false);

        /// <summary>The large box without an icon in which the owner of a farm greets the visitor.</summary>
        public static void ShowGreeting(string? text) => Add(text, 0, large: true);

        /// <summary>Takes the notices of this mod away: whoever opens the window they talked about has no more use for them.</summary>
        public static void DismissAll()
        {
            foreach (HUDMessage notice in Game1.hudMessages)
            {
                if (notice is DreamNotice)
                    notice.timeLeft = Math.Min(notice.timeLeft, 0f);
            }
        }

        private static void Add(string? text, int whatType, bool large)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            // What is said now matters more than what was said before: the oldest one leaves room for it
            int mine = 0;
            for (int i = Game1.hudMessages.Count - 1; i >= 0; i--)
            {
                if (Game1.hudMessages[i] is DreamNotice old && old.message != text && ++mine >= MaxTogether)
                    old.timeLeft = Math.Min(old.timeLeft, 0f);
            }

            Game1.addHUDMessage(new DreamNotice(text, whatType) { noIcon = large });
        }

        public override void draw(SpriteBatch b, int i, ref int heightUsed)
        {
            if (IsOwnWindow(Game1.activeClickableMenu))
                return; // it would be hidden behind it: DrawOnWindow shows it

            Rectangle screen = Game1.graphics.GraphicsDevice.Viewport.GetTitleSafeArea();
            float left = screen.Left + ScreenMargin;
            if (!noIcon && Game1.isOutdoorMapSmallerThanViewport())
                left = Math.Max(left, -Game1.uiViewport.X + ScreenMargin);

            float room = screen.Right - ScreenMargin - left;
            SpriteFont usual = noIcon ? Game1.dialogueFont : Game1.smallFont;
            SpriteFont font = DreamLettering.For(usual, message);
            string text = noIcon
                ? Fold(font, Math.Min(ComfortableLargeWidth, room - 32f))
                : Fold(font, Math.Min(ComfortableWidth, room - IconBoxWidth - EndCapWidth));
            bool isForeign = !ReferenceEquals(font, usual); // the game would write it with its own font

            if (noIcon && isForeign)
            {
                int height = (int)font.MeasureString(text).Y + 64;
                int above = Game1.uiViewport.Width < 1400 ? 64 : 0;
                IClickableMenu.drawHoverText(b, text, font, overrideX: (int)left, overrideY: screen.Bottom - height - heightUsed - 64 - above, alpha: transparency);
                heightUsed += height;
                return;
            }

            if (!noIcon && (isForeign || text.Contains('\n')))
            {
                DrawFoldedFrame(b, text, font, left, screen.Bottom, ref heightUsed);
                return;
            }

            string whole = message; // the game compares notices by their text: it must stay whole
            message = text;
            base.draw(b, i, ref heightUsed);
            message = whole;
        }

        private static bool IsOwnWindow(IClickableMenu? menu) => menu != null && menu.GetType().Assembly == typeof(DreamNotice).Assembly;

        /// <summary>Shows the last notice on the open window of this mod, if there is one.</summary>
        public static void DrawOnWindow(SpriteBatch b)
        {
            IClickableMenu? window = Game1.activeClickableMenu;
            if (!IsOwnWindow(window))
                return;

            for (int i = Game1.hudMessages.Count - 1; i >= 0; i--)
            {
                if (Game1.hudMessages[i] is not DreamNotice notice || notice.noIcon || notice.timeLeft <= 0f)
                    continue;

                notice.DrawRibbon(b, window!);
                return;
            }
        }

        private void DrawRibbon(SpriteBatch b, IClickableMenu window)
        {
            const int iconBox = 44;
            if (_ribbonFor != window.width)
            {
                _ribbonFor = window.width;
                SpriteFont font = DreamLettering.For(Game1.smallFont, message);
                string text = Fold(font, Math.Min(ComfortableWidth, window.width - 160));
                _ribbonLines = text.Split('\n');
                _ribbonWidth = (int)font.MeasureString(text).X + iconBox + 32;
            }

            string[] lines = _ribbonLines;
            int textHeight = lines.Length * DreamUiTheme.LineHeight;
            int height = Math.Max(iconBox, textHeight + 12);

            // It stands on the upper edge and grows upwards, so that it covers as little of the window as the screen allows
            int top = Math.Max(6, window.yPositionOnScreen + 12 - height);
            var frame = new Rectangle(window.xPositionOnScreen + (window.width - _ribbonWidth) / 2, top, _ribbonWidth, height);

            Color ink = whatType switch
            {
                error_type => DreamUiTheme.RedAlert,
                achievement_type => DreamUiTheme.GreenAction,
                _ => DreamUiTheme.TealAction
            };
            var shadow = new Rectangle(frame.X - 2, frame.Y + 5, frame.Width + 4, frame.Height);
            b.Draw(Game1.staminaRect, shadow, Color.Black * 0.35f * transparency);
            var border = frame;
            border.Inflate(3, 3);
            b.Draw(Game1.staminaRect, border, DreamUiTheme.WoodBorder * transparency);
            b.Draw(Game1.staminaRect, frame, DreamUiTheme.CardCream * transparency);
            b.Draw(Game1.staminaRect, new Rectangle(frame.X, frame.Y, iconBox, frame.Height), ink * transparency);
            if (IconFor(whatType) is { } icon)
            {
                float scale = icon.Source.Width > 10 ? 2f : 2.5f;
                b.Draw(icon.Sheet, new Vector2(frame.X + iconBox / 2f, frame.Center.Y), icon.Source, Color.White * transparency, 0f,
                    new Vector2(icon.Source.Width / 2f, icon.Source.Height / 2f), scale, SpriteEffects.None, 1f);
            }

            for (int i = 0; i < lines.Length; i++)
            {
                var at = new Vector2(frame.X + iconBox + 14, frame.Center.Y - textHeight / 2 + i * DreamUiTheme.LineHeight);
                DreamUiTheme.DrawCrispText(b, Game1.smallFont, lines[i], at, DreamUiTheme.InkPrimary * transparency);
            }
        }

        private void DrawFoldedFrame(SpriteBatch b, string text, SpriteFont font, float left, int screenBottom, ref int heightUsed)
        {
            Vector2 textSize = font.MeasureString(text);
            int frameHeight = Math.Max((int)(FrameRows * Scale), (int)Math.Ceiling(textSize.Y) + TextInset * 2);
            float top = screenBottom - frameHeight - 16 - heightUsed - 64;
            if (Game1.uiViewport.Width < 1400)
                top -= 48f;
            heightUsed += frameHeight + 16;

            DrawTall(b, new Rectangle(293, 360, 26, FrameRows), left, top, IconBoxWidth, frameHeight);
            DrawTall(b, new Rectangle(319, 360, 1, FrameRows), left + IconBoxWidth, top, textSize.X, frameHeight);
            DrawTall(b, new Rectangle(323, 360, 6, FrameRows), left + IconBoxWidth + textSize.X, top, EndCapWidth, frameHeight);

            if (IconFor(whatType) is { } icon)
            {
                var origin = new Vector2((icon.Source.Width + 1) / 2, icon.Source.Height / 2);
                float pop = Math.Max(0f, (timeLeft - _startTime + 2250f) / 900f); // it lands with the same bounce as the game's
                b.Draw(icon.Sheet, new Vector2(left + 48f, top + frameHeight / 2f), icon.Source, Color.White * transparency,
                    0f, origin, Scale + pop, SpriteEffects.None, 1f);
            }

            Utility.drawTextWithShadow(b, text, font, new Vector2(left + 99f, top + (frameHeight - textSize.Y) / 2f),
                Game1.textColor * transparency, 1f, 1f, -1, -1, transparency);
        }

        /// <summary>One column of the game's frame, with its top and bottom edges intact and the middle stretched.</summary>
        private void DrawTall(SpriteBatch b, Rectangle source, float x, float y, float width, float height)
        {
            Color color = Color.White * transparency;
            float edge = EdgeRows * Scale, stretchX = width / source.Width;
            var slice = new Rectangle(source.X, source.Y, source.Width, EdgeRows);
            b.Draw(Game1.mouseCursors, new Vector2(x, y), slice, color, 0f, Vector2.Zero, new Vector2(stretchX, Scale), SpriteEffects.None, 1f);
            slice.Y += EdgeRows;
            b.Draw(Game1.mouseCursors, new Vector2(x, y + edge), slice, color, 0f, Vector2.Zero,
                new Vector2(stretchX, (height - edge * 2f) / EdgeRows), SpriteEffects.None, 1f);
            slice.Y += EdgeRows;
            b.Draw(Game1.mouseCursors, new Vector2(x, y + height - edge), slice, color, 0f, Vector2.Zero, new Vector2(stretchX, Scale), SpriteEffects.None, 1f);
        }

        private static (Texture2D Sheet, Rectangle Source)? IconFor(int type) => type switch
        {
            achievement_type => (Game1.mouseCursors, new Rectangle(294, 392, 16, 16)),
            newQuest_type => (Game1.mouseCursors, new Rectangle(403, 496, 5, 14)),
            error_type => (Game1.mouseCursors, new Rectangle(268, 470, 16, 16)),
            _ => null
        };

        /// <summary>The text in as few lines as it needs, all of about the same length instead of a full one and a lonely word.</summary>
        private string Fold(SpriteFont font, float width)
        {
            if (Math.Abs(width - _foldedFor) < 1f)
                return _folded;

            _foldedFor = width;
            float whole = font.MeasureString(message).X;
            if (whole <= width && !message.Contains('\n'))
                return _folded = message;

            string[] tight = DreamUiTheme.WrapLines(font, message, (int)width);
            for (float even = whole / tight.Length; even < width; even *= 1.05f)
            {
                string[] balanced = DreamUiTheme.WrapLines(font, message, (int)even);
                if (balanced.Length <= tight.Length)
                    return _folded = string.Join('\n', balanced);
            }

            return _folded = string.Join('\n', tight);
        }
    }
}
