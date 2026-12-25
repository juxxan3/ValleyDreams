using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDreams.UI
{
    /// <summary>
    /// v1.4.2: the game's text box, with its letters always inside the frame (the original one measures them against the
    /// whole box, frame included) and as many lines tall as wanted, so that a phrase is seen whole while it is written.
    /// </summary>
    public sealed class DreamTextBox : TextBox
    {
        private const int OneLineHeight = 48;
        private const int SidePad = 16;
        private const int FrameMargin = 6;

        private readonly Texture2D? _frame;
        private int _lineCount = 1;
        private string? _arrangedText;
        private int _arrangedWidth;
        private string[] _arranged = { string.Empty };
        private int _caretX;

        /// <summary>Shown in a soft ink while the box is empty and nobody is writing in it.</summary>
        public string Placeholder { get; set; } = string.Empty;

        public Rectangle Bounds => new(X, Y, Width, Height);

        /// <summary>Left edge of the visible frame, for whatever has to line up with it.</summary>
        public int FrameLeft => X + FrameMargin;

        public DreamTextBox(Texture2D? frame, int textLimit)
            : base(frame, null, Game1.smallFont, DreamUiTheme.InkPrimary)
        {
            _frame = frame;
            this.textLimit = textLimit;
            limitWidth = false;
            Width = 360;
            Height = OneLineHeight;
        }

        public static int HeightFor(int lines) => lines <= 1 ? OneLineHeight : 24 + lines * DreamUiTheme.LineHeight;

        /// <summary>Puts the visible frame at this spot: the drawing of the game has a margin of its own on both sides.</summary>
        public void Place(int x, int y, int width, int lines = 1)
        {
            X = x - FrameMargin;
            Y = y;
            Width = width + 10;
            _lineCount = Math.Max(1, lines);
            Height = HeightFor(_lineCount);
            _arrangedText = null;
        }

        public override void Draw(SpriteBatch b, bool drawShadow = true)
        {
            DrawFrame(b);

            bool hint = string.IsNullOrEmpty(Text) && !Selected;
            Arrange(hint ? Placeholder : Text, hint);

            int lineH = DreamUiTheme.LineHeight;
            int top = _lineCount == 1
                ? Y + (OneLineHeight - Game1.smallFont.LineSpacing) / 2 + DreamUiTheme.TextDrop + 1
                : Y + 10;
            for (int i = 0; i < _arranged.Length; i++)
                b.DrawString(Font, _arranged[i], new Vector2(X + SidePad, top + i * lineH), hint ? DreamUiTheme.InkSecondary : TextColor);

            if (Selected && Game1.currentGameTime.TotalGameTime.TotalMilliseconds % 1000.0 >= 500.0)
            {
                int caretY = top + (_arranged.Length - 1) * lineH + (Math.Min(lineH, 30) - 26) / 2 + DreamUiTheme.TextDrop;
                b.Draw(Game1.staminaRect, new Rectangle(X + SidePad + _caretX + 2, caretY, 3, 26), TextColor);
            }
        }

        /// <summary>The game's frame in nine pieces, so that a taller box keeps its corners.</summary>
        private void DrawFrame(SpriteBatch b)
        {
            if (_frame == null || _frame.IsDisposed)
            {
                DreamUiTheme.DrawPanelBox(b, Bounds, DreamUiTheme.CardCream, DreamUiTheme.WoodBorder, borderThickness: 3, withShadow: false);
                return;
            }

            const int side = 16;
            const int cap = 12;
            int srcRight = _frame.Width - side;
            for (int row = 0; row < 3; row++)
            {
                int srcY = row == 0 ? 0 : row == 1 ? cap : OneLineHeight - cap;
                int srcH = row == 1 ? OneLineHeight - cap * 2 : cap;
                int y = row == 0 ? Y : row == 1 ? Y + cap : Y + Height - cap;
                int h = row == 1 ? Height - cap * 2 : cap;
                b.Draw(_frame, new Rectangle(X, y, side, h), new Rectangle(0, srcY, side, srcH), Color.White);
                b.Draw(_frame, new Rectangle(X + side, y, Width - side * 2, h), new Rectangle(side, srcY, 4, srcH), Color.White);
                b.Draw(_frame, new Rectangle(X + Width - side, y, side, h), new Rectangle(srcRight, srcY, side, srcH), Color.White);
            }
        }

        /// <summary>
        /// Splits the text into the lines of the box. When there is more than fits, what is being written now stays in sight
        /// and a hint keeps its beginning.
        /// </summary>
        private void Arrange(string text, bool hint)
        {
            if (text == _arrangedText && Width == _arrangedWidth)
                return;

            _arrangedText = text;
            _arrangedWidth = Width;
            int room = Width - SidePad * 2 - 4;
            string[] lines = _lineCount == 1 ? new[] { text } : DreamUiTheme.WrapLines(Font, text, room);
            if (hint)
            {
                if (lines.Length > _lineCount)
                {
                    lines = lines[.._lineCount];
                    lines[^1] += "...";
                }

                lines[^1] = DreamUiTheme.TrimEllipsis(Font, lines[^1], room);
            }
            else if (lines.Length > _lineCount)
            {
                lines = lines[^_lineCount..];
            }

            for (int i = 0; i < lines.Length; i++)
            {
                while (lines[i].Length > 1 && Font.MeasureString(lines[i]).X > room)
                    lines[i] = lines[i][1..];
            }

            _arranged = lines;
            _caretX = (int)Font.MeasureString(lines[^1]).X;
            if (_lineCount > 1 && text.EndsWith(' ') && !lines[^1].EndsWith(' '))
                _caretX += (int)Font.MeasureString(" ").X;
        }
    }
}
