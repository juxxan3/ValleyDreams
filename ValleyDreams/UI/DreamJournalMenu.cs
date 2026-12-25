using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyDreams.Models;
using ValleyDreams.Services;
using ValleyDreams.Watercolor;

namespace ValleyDreams.UI
{
    /// <summary>
    /// v2.0.0: the travel journal: a sketchbook whose pages really turn, with a postcard on each one. From there one can dream
    /// of the same farm again, write a note, hang the painting at home or tear the page out.
    /// </summary>
    internal sealed class DreamJournalMenu : IClickableMenu
    {
        private const int ArtWidth = 1140;
        private const int ArtHeight = 652;
        private const float TurnLength = 460f;
        private const float TearLength = 700f;
        private const int ActionCount = 4;

        private static readonly Rectangle LeftPageArt = new(24, 22, 546, 604);
        private static readonly Rectangle RightPageArt = new(570, 22, 546, 604);
        private static readonly Color Ink = new(66, 60, 98);
        private static readonly Color SoftInk = new(150, 134, 134);
        private static readonly DreamIconKind[] ActionIcons = { DreamIconKind.Bus, DreamIconKind.Pencil, DreamIconKind.Frame, DreamIconKind.Scissors };
        private static readonly string[] ActionKeys = { "journal.visit", "journal.write", "journal.hang", "journal.tear" };

        private enum Act
        {
            Visit,
            Write,
            Hang,
            Tear
        }

        /// <summary>One side of the open book, ready to be drawn.</summary>
        private sealed class Page
        {
            public bool IsTitle;
            public DreamPostcard? Card;
            public PostcardPainter? Painter;
            public Texture2D? Picture;
            public Rectangle Area;
            public Vector2 CardCentre;
            public Rectangle NoteArea;
            public string[] Lines = Array.Empty<string>();
            public Vector2[] LineSpots = Array.Empty<Vector2>();
            public SpriteFont[] LineFonts = Array.Empty<SpriteFont>();
            public Color LineColor;
            public readonly Rectangle[] Actions = new Rectangle[ActionCount];
            public Rectangle PaintButton;
            public string Number = string.Empty;
            public Vector2 NumberSpot;
        }

        private readonly ITranslationHelper _texts;
        private readonly DreamJournalService _journal;
        private readonly Action<string>? _visit;
        private readonly Action<DreamPostcard>? _hang;
        private readonly Action? _paintHere;
        private readonly DreamTextBox _noteBox;
        private readonly string[] _actionNames = new string[ActionCount];

        private Rectangle _book;
        private float _scale;
        private int _spread;
        private Page? _left;
        private Page? _right;
        private Page? _nextLeft;
        private Page? _nextRight;
        private int _turn;
        private float _turned;
        private float _opened;
        private DreamPostcard? _writing;
        private DreamPostcard? _doubted;
        private DreamPostcard? _torn;
        private float _tornFor;
        private Rectangle _previousCorner;
        private Rectangle _nextCorner;
        private string _paintLabel = string.Empty;
        private string _sureLabel = string.Empty;

        /// <param name="visit">Dreams of the farm with that code again.</param>
        /// <param name="hang">Takes the painting home to hang it; null where nothing can be hung.</param>
        /// <param name="paintHere">Opens the easel right where the player stands.</param>
        /// <param name="openAt">The postcard to open the journal at; the last one if it is not given.</param>
        public DreamJournalMenu(
            ITranslationHelper texts,
            DreamJournalService journal,
            Action<string>? visit,
            Action<DreamPostcard>? hang,
            Action? paintHere,
            string? openAt = null)
            : base(0, 0, ArtWidth, ArtHeight, showUpperRightCloseButton: true)
        {
            _texts = texts;
            _journal = journal;
            _visit = visit;
            _hang = hang;
            _paintHere = paintHere;
            _noteBox = new DreamTextBox(Game1.content.Load<Texture2D>("LooseSprites\\textBox"), DreamJournalService.MaxNoteLength);
            _noteBox.OnEnterPressed += _ => StopWriting(save: true);

            DreamPostcard? first = journal.Find(openAt);
            int index = first != null ? IndexOf(first) : journal.Cards.Count - 1;
            _spread = (index + 1) / 2;
            Layout();
            DreamSounds.Play(DreamSounds.Page);
        }

        private int SpreadCount => _journal.Cards.Count / 2 + 1;

        public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
        {
            Layout();
        }

        public override bool readyToClose()
        {
            return _writing == null && _torn == null;
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            if (_torn != null || _turn != 0)
                return;

            if (_writing != null)
            {
                if (_noteBox.Bounds.Contains(x, y))
                    return;
                StopWriting(save: true);
            }

            if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
            {
                exitThisMenu();
                return;
            }

            if (_nextCorner.Contains(x, y) && _spread < SpreadCount - 1)
            {
                TurnPage(1);
                return;
            }

            if (_previousCorner.Contains(x, y) && _spread > 0)
            {
                TurnPage(-1);
                return;
            }

            if (!ClickPage(_left, x, y) && !ClickPage(_right, x, y))
                _doubted = null;
        }

        public override void receiveScrollWheelAction(int direction)
        {
            TurnPage(direction > 0 ? -1 : 1);
        }

        public override void receiveKeyPress(Keys key)
        {
            if (_writing != null)
            {
                if (key == Keys.Escape)
                    StopWriting(save: false);
                return;
            }

            if (key == Keys.Right)
                TurnPage(1);
            else if (key == Keys.Left)
                TurnPage(-1);
            else if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
                exitThisMenu();
        }

        public override void receiveGamePadButton(Buttons button)
        {
            if (button is Buttons.RightShoulder or Buttons.RightTrigger)
                TurnPage(1);
            else if (button is Buttons.LeftShoulder or Buttons.LeftTrigger)
                TurnPage(-1);
            else if (button == Buttons.B && _writing != null)
                StopWriting(save: true);
        }

        public override void update(GameTime time)
        {
            base.update(time);
            float elapsed = Math.Min(34f, (float)time.ElapsedGameTime.TotalMilliseconds);
            _opened = Math.Min(1f, _opened + elapsed / 260f);
            if (_turn != 0)
            {
                _turned += elapsed / TurnLength;
                if (_turned >= 1f)
                {
                    _spread += _turn;
                    _turn = 0;
                    _left = _nextLeft;
                    _right = _nextRight;
                }
            }

            if (_torn != null)
            {
                _tornFor += elapsed;
                if (_tornFor >= TearLength)
                {
                    _journal.TearOut(_torn);
                    _torn = null;
                    _spread = Math.Min(_spread, SpreadCount - 1);
                    BuildSpread();
                }
            }
        }

        public override void draw(SpriteBatch b)
        {
            float shown = DreamCurtain.Smooth(_opened);
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), DreamscapeArt.Night * (0.62f * shown));
            if (_opened < 1f)
            {
                // The journal is put on the table
                Matrix coming = Matrix.CreateTranslation(0f, (1f - shown) * 70f, 0f);
                DrawBook(b, coming, shown);
                DrawPage(b, _left, coming);
                DrawPage(b, _right, coming);
                drawMouse(b);
                return;
            }

            DrawBook(b, null, 1f);
            if (_turn == 0)
            {
                DrawPage(b, _left, null);
                DrawPage(b, _right, null);
                DrawTearing(b);
                DrawCorners(b);
                DrawPointed(b);
                if (_writing != null)
                    _noteBox.Draw(b);
            }
            else
            {
                DrawTurning(b);
            }

            upperRightCloseButton?.draw(b);
            DreamNotice.DrawOnWindow(b);
            drawMouse(b);
        }

        protected override void cleanupBeforeExit()
        {
            StopWriting(save: true);
        }

        private int IndexOf(DreamPostcard card)
        {
            for (int i = 0; i < _journal.Cards.Count; i++)
            {
                if (ReferenceEquals(_journal.Cards[i], card))
                    return i;
            }

            return -1;
        }

        private void TurnPage(int direction)
        {
            if (_turn != 0 || _torn != null || _writing != null || _spread + direction < 0 || _spread + direction >= SpreadCount)
                return;

            _doubted = null;
            _turn = direction;
            _turned = 0f;
            _nextLeft = BuildPage((_spread + direction) * 2, isRight: false);
            _nextRight = BuildPage((_spread + direction) * 2 + 1, isRight: true);
            DreamSounds.Play(DreamSounds.Page);
        }

        private bool ClickPage(Page? page, int x, int y)
        {
            if (page == null)
                return false;

            if (page.IsTitle)
            {
                if (_paintHere == null || !page.PaintButton.Contains(x, y))
                    return false;

                exitThisMenuNoSound();
                _paintHere();
                return true;
            }

            if (page.Card == null)
                return false;

            if (page.NoteArea.Contains(x, y))
            {
                StartWriting(page);
                return true;
            }

            for (int i = 0; i < ActionCount; i++)
            {
                if (!page.Actions[i].Contains(x, y) || !CanDo((Act)i))
                    continue;

                Do((Act)i, page);
                return true;
            }

            return false;
        }

        private bool CanDo(Act act)
        {
            return act != Act.Hang || _hang != null;
        }

        private void Do(Act act, Page page)
        {
            DreamPostcard card = page.Card!;
            switch (act)
            {
                case Act.Visit:
                    exitThisMenuNoSound();
                    _visit!(card.DreamCode);
                    break;

                case Act.Write:
                    StartWriting(page);
                    break;

                case Act.Hang:
                    exitThisMenuNoSound();
                    _hang!(card);
                    break;

                case Act.Tear:
                    if (!ReferenceEquals(_doubted, card))
                    {
                        _doubted = card;
                        Game1.playSound("smallSelect");
                        return;
                    }

                    _doubted = null;
                    _torn = card;
                    _tornFor = 0f;
                    Game1.playSound("scissors");
                    DreamSounds.Play(DreamSounds.Page);
                    break;
            }

            if (act != Act.Tear)
                _doubted = null;
        }

        private void StartWriting(Page page)
        {
            _writing = page.Card;
            _noteBox.Text = page.Card!.Note;
            _noteBox.Place(page.NoteArea.X, page.NoteArea.Y - 6, page.NoteArea.Width, lines: 2);
            _noteBox.Selected = true;
            Game1.keyboardDispatcher.Subscriber = _noteBox;
            DreamSounds.Play(DreamSounds.Pencil);
        }

        private void StopWriting(bool save)
        {
            if (_writing == null)
                return;

            if (save)
                _journal.WriteNote(_writing, _noteBox.Text ?? string.Empty);
            _writing = null;
            _noteBox.Selected = false;
            if (Game1.keyboardDispatcher.Subscriber == _noteBox)
                Game1.keyboardDispatcher.Subscriber = null;
            BuildSpread();
        }

        private void Layout()
        {
            int viewWidth = Game1.uiViewport.Width;
            int viewHeight = Game1.uiViewport.Height;
            _scale = Math.Min(1.15f, Math.Min((viewWidth - 24) / (float)ArtWidth, (viewHeight - 24) / (float)ArtHeight));
            width = (int)(ArtWidth * _scale);
            height = (int)(ArtHeight * _scale);
            xPositionOnScreen = (viewWidth - width) / 2;
            yPositionOnScreen = (viewHeight - height) / 2;
            _book = new Rectangle(xPositionOnScreen, yPositionOnScreen, width, height);
            initializeUpperRightCloseButton();
            if (upperRightCloseButton != null)
            {
                upperRightCloseButton.bounds.X = Math.Min(viewWidth - 52, _book.Right - 40);
                upperRightCloseButton.bounds.Y = Math.Max(4, _book.Y - 4);
            }

            for (int i = 0; i < ActionCount; i++)
                _actionNames[i] = _texts.Get(i == (int)Act.Hang && _hang == null ? "journal.hang_where" : ActionKeys[i]);
            _actionNames[(int)Act.Hang] = Game1.parseText(_actionNames[(int)Act.Hang], Game1.smallFont, 380);
            _paintLabel = _texts.Get("journal.paint_here");
            _sureLabel = Game1.parseText(_texts.Get("journal.tear_sure"), Game1.smallFont, 380);
            int corner = (int)(58 * _scale);
            _previousCorner = new Rectangle(_book.X + (int)(30 * _scale), _book.Bottom - corner - (int)(24 * _scale), corner, corner);
            _nextCorner = new Rectangle(_book.Right - (int)(30 * _scale) - corner, _previousCorner.Y, corner, corner);
            BuildSpread();
        }

        private void BuildSpread()
        {
            _spread = Math.Clamp(_spread, 0, SpreadCount - 1);
            _left = BuildPage(_spread * 2, isRight: false);
            _right = BuildPage(_spread * 2 + 1, isRight: true);
        }

        /// <summary>Page 0 is the title; page n carries the postcard n.</summary>
        private Page BuildPage(int number, bool isRight)
        {
            Rectangle art = isRight ? RightPageArt : LeftPageArt;
            const int outer = 42;
            const int gutter = 46;
            int left = _book.X + (int)((art.X + (isRight ? gutter : outer)) * _scale);
            int right = _book.X + (int)((art.Right - (isRight ? outer : gutter)) * _scale);
            int top = _book.Y + (int)((art.Y + 26) * _scale);
            int bottom = _book.Y + (int)((art.Bottom - 24) * _scale);
            var page = new Page { Area = new Rectangle(left, top, right - left, bottom - top) };
            if (number == 0)
            {
                BuildTitle(page);
                return page;
            }

            if (number > _journal.Cards.Count)
            {
                if (number == 1)
                    WriteCentred(page, _texts.Get("journal.empty"), SoftInk);
                return page;
            }

            DreamPostcard card = _journal.Cards[number - 1];
            page.Card = card;
            page.Picture = _journal.GetPicture(card);
            page.Number = number.ToString();
            page.NumberSpot = new Vector2(page.Area.Center.X - Game1.smallFont.MeasureString(page.Number).X / 2f, page.Area.Bottom - DreamUiTheme.LineHeight + 10);

            // What the player painted in their own valley is no dream to go back to
            const int buttonHeight = 40;
            bool isDream = _visit != null && DreamCardProfile.LooksLikeDreamCode(card.DreamCode);
            int shown = isDream ? ActionCount : ActionCount - 1;
            int buttonWidth = Math.Min(62, (page.Area.Width - 150) / ActionCount);
            int buttonsTop = page.Area.Bottom - buttonHeight - 26;
            int buttonX = page.Area.Center.X - (buttonWidth * shown + 14 * (shown - 1)) / 2;
            for (int i = 0; i < ActionCount; i++)
            {
                if (i == (int)Act.Visit && !isDream)
                    continue;

                page.Actions[i] = new Rectangle(buttonX, buttonsTop, buttonWidth, buttonHeight);
                buttonX += buttonWidth + 14;
            }

            int noteHeight = DreamUiTheme.LineHeight * 2 + 12;
            page.NoteArea = new Rectangle(page.Area.X + 8, buttonsTop - noteHeight - 14, page.Area.Width - 16, noteHeight);
            bool hasNote = card.Note.Length > 0;
            page.Lines = DreamUiTheme.WrapLines(Game1.smallFont, hasNote ? card.Note : _texts.Get("journal.note_hint"), page.NoteArea.Width - 12);
            if (page.Lines.Length > 2)
                page.Lines = new[] { page.Lines[0], DreamUiTheme.TrimEllipsis(Game1.smallFont, string.Join(" ", page.Lines[1..]), page.NoteArea.Width - 12) };
            page.LineColor = hasNote ? Ink : SoftInk;
            page.LineSpots = new Vector2[page.Lines.Length];
            page.LineFonts = new SpriteFont[page.Lines.Length];
            for (int i = 0; i < page.Lines.Length; i++)
            {
                page.LineFonts[i] = DreamLettering.For(Game1.smallFont, page.Lines[i]);
                page.LineSpots[i] = new Vector2(page.NoteArea.X + 6, page.NoteArea.Y + 4 + i * (DreamUiTheme.LineHeight + 2));
            }

            var picture = new Point(page.Picture?.Width ?? 640, page.Picture?.Height ?? 400);
            float room = page.NoteArea.Y - page.Area.Y - 26;
            page.Painter = new PostcardPainter(card, _texts, picture, page.Area.Width - 14, room);
            page.CardCentre = new Vector2(page.Area.Center.X, page.Area.Y + 14 + room / 2f);
            return page;
        }

        private void BuildTitle(Page page)
        {
            page.IsTitle = true;
            string title = _texts.Get("journal.title");
            string owner = _texts.Get("journal.owner", new { player = Game1.player?.displayName ?? string.Empty });
            string count = _journal.Cards.Count == 0 ? string.Empty : _texts.Get("journal.count", new { count = _journal.Cards.Count });
            string[] titleLines = DreamUiTheme.WrapLines(Game1.dialogueFont, title, page.Area.Width - 20);
            int lines = titleLines.Length + 2;
            page.Lines = new string[lines];
            page.LineSpots = new Vector2[lines];
            page.LineFonts = new SpriteFont[lines];
            page.LineColor = Ink;
            float y = page.Area.Y + page.Area.Height * 0.44f;
            for (int i = 0; i < lines; i++)
            {
                bool isTitle = i < titleLines.Length;
                string line = isTitle ? titleLines[i] : i == titleLines.Length ? owner : count;
                SpriteFont usual = isTitle ? Game1.dialogueFont : Game1.smallFont;
                line = DreamUiTheme.TrimEllipsis(usual, line, page.Area.Width - 10);
                page.Lines[i] = line;
                page.LineFonts[i] = DreamLettering.For(usual, line);
                page.LineSpots[i] = new Vector2(MathF.Round(page.Area.Center.X - page.LineFonts[i].MeasureString(line).X / 2f), MathF.Round(y));
                y += isTitle ? Math.Min(usual.LineSpacing, 50) : DreamUiTheme.LineHeight + 6;
            }

            if (_paintHere != null)
            {
                int buttonWidth = Math.Min(page.Area.Width - 8, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _paintLabel, hasIcon: true, 46) + 8);
                page.PaintButton = new Rectangle(page.Area.Center.X - buttonWidth / 2, page.Area.Bottom - 74, buttonWidth, 46);
            }
        }

        private static void WriteCentred(Page page, string text, Color color)
        {
            page.Lines = DreamUiTheme.WrapLines(Game1.smallFont, text, page.Area.Width - 60);
            page.LineSpots = new Vector2[page.Lines.Length];
            page.LineFonts = new SpriteFont[page.Lines.Length];
            page.LineColor = color;
            float y = page.Area.Center.Y - page.Lines.Length * (DreamUiTheme.LineHeight + 4) / 2f;
            for (int i = 0; i < page.Lines.Length; i++)
            {
                page.LineFonts[i] = Game1.smallFont;
                page.LineSpots[i] = new Vector2(MathF.Round(page.Area.Center.X - Game1.smallFont.MeasureString(page.Lines[i]).X / 2f), MathF.Round(y + i * (DreamUiTheme.LineHeight + 4)));
            }
        }

        private void DrawBook(SpriteBatch b, Matrix? world, float alpha)
        {
            Texture2D? art = DreamscapeArt.Get("journal_open");
            if (art == null)
            {
                DreamUiTheme.DrawPanelBox(b, _book, PaperGrain.Cream, DreamUiTheme.WoodBorder);
                return;
            }

            Begin(b, world, isSmooth: true);
            b.Draw(art, _book, Color.White * alpha);
            End(b);
        }

        private void DrawPage(SpriteBatch b, Page? page, Matrix? world)
        {
            if (page == null)
                return;

            if (page.IsTitle)
                DrawTitleArt(b, page, world);

            bool isTorn = _torn != null && ReferenceEquals(page.Card, _torn);
            bool isWriting = _writing != null && ReferenceEquals(page.Card, _writing);
            Begin(b, world, isSmooth: false);
            if (page.Card != null)
            {
                Color rule = new Color(150, 170, 200) * 0.45f;
                for (int i = 1; i <= 2; i++)
                    b.Draw(Game1.staminaRect, new Rectangle(page.NoteArea.X, page.NoteArea.Y + i * (DreamUiTheme.LineHeight + 2) + 2, page.NoteArea.Width, 1), rule);
                b.DrawString(Game1.smallFont, page.Number, page.NumberSpot, SoftInk * 0.8f);
            }

            for (int i = 0; !isWriting && !isTorn && i < page.Lines.Length; i++)
                b.DrawString(page.LineFonts[i], page.Lines[i], page.LineSpots[i], page.IsTitle && i > 0 && page.LineFonts[i] != page.LineFonts[0] ? SoftInk : page.LineColor);
            End(b);

            if (page.Painter == null || isTorn)
                return;

            page.Painter.Draw(b, page.Picture, page.CardCentre, world: world);
            if (DreamscapeArt.Get("tape") is { } tape)
            {
                Begin(b, world, isSmooth: true);
                var spot = new Vector2(page.CardCentre.X - page.Painter.Width * 0.30f, page.CardCentre.Y - page.Painter.Height / 2f);
                b.Draw(tape, spot, null, Color.White, -0.10f, new Vector2(tape.Width / 2f, tape.Height / 2f), 1f, SpriteEffects.None, 0f);
                End(b);
            }

            if (world == null)
                DrawActions(b, page);
        }

        private void DrawTitleArt(SpriteBatch b, Page page, Matrix? world)
        {
            Begin(b, world, isSmooth: true);
            var middle = new Vector2(page.Area.Center.X, page.Area.Y + page.Area.Height * 0.24f);
            if (DreamscapeArt.Get("postmark") is { } mark)
                b.Draw(mark, middle, null, new Color(60, 92, 120) * 0.78f, -0.12f, new Vector2(66f, 66f), 1.12f * Math.Min(1.1f, _scale), SpriteEffects.None, 0f);
            End(b);
            if (world == null && _paintHere != null)
            {
                bool isPointed = page.PaintButton.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
                DreamUiTheme.DrawStyledButton(b, page.PaintButton, _paintLabel, Game1.smallFont, ButtonStyle.Action, isPointed, icon: DreamIconKind.Brush);
            }
        }

        private void DrawActions(SpriteBatch b, Page page)
        {
            int mouseX = Game1.getMouseX(ui_scale: true);
            int mouseY = Game1.getMouseY(ui_scale: true);
            for (int i = 0; i < ActionCount; i++)
            {
                if (page.Actions[i].IsEmpty)
                    continue;

                bool isDoubted = i == (int)Act.Tear && ReferenceEquals(_doubted, page.Card);
                ButtonStyle style = i switch
                {
                    (int)Act.Visit => ButtonStyle.Primary,
                    (int)Act.Tear => isDoubted ? ButtonStyle.Danger : ButtonStyle.Neutral,
                    _ => ButtonStyle.Neutral
                };
                DreamUiTheme.DrawStyledButton(
                    b,
                    page.Actions[i],
                    string.Empty,
                    Game1.smallFont,
                    style,
                    page.Actions[i].Contains(mouseX, mouseY),
                    isDisabled: !CanDo((Act)i),
                    icon: ActionIcons[i],
                    iconPixels: 20);
            }
        }

        /// <summary>The name of the button under the mouse.</summary>
        private void DrawPointed(SpriteBatch b)
        {
            int mouseX = Game1.getMouseX(ui_scale: true);
            int mouseY = Game1.getMouseY(ui_scale: true);
            for (int side = 0; side < 2; side++)
            {
                Page? page = side == 0 ? _left : _right;
                if (page?.Card == null || ReferenceEquals(page.Card, _torn))
                    continue;

                for (int i = 0; i < ActionCount; i++)
                {
                    bool isDoubted = i == (int)Act.Tear && ReferenceEquals(_doubted, page.Card);
                    if (isDoubted || page.Actions[i].Contains(mouseX, mouseY))
                        drawHoverText(b, isDoubted ? _sureLabel : _actionNames[i], Game1.smallFont, overrideX: isDoubted ? page.Actions[i].X - 20 : -1, overrideY: isDoubted ? page.Actions[i].Y - 74 : -1);
                }
            }
        }

        private void DrawCorners(SpriteBatch b)
        {
            int mouseX = Game1.getMouseX(ui_scale: true);
            int mouseY = Game1.getMouseY(ui_scale: true);
            if (_spread > 0)
                DrawArrow(b, _previousCorner, new Rectangle(352, 495, 12, 11), _previousCorner.Contains(mouseX, mouseY));
            if (_spread < SpreadCount - 1)
                DrawArrow(b, _nextCorner, new Rectangle(365, 495, 12, 11), _nextCorner.Contains(mouseX, mouseY));
        }

        private static void DrawArrow(SpriteBatch b, Rectangle area, Rectangle source, bool isPointed)
        {
            b.Draw(Game1.mouseCursors, new Vector2(area.Center.X, area.Center.Y), source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), isPointed ? 4f : 3.4f, SpriteEffects.None, 0f);
        }

        private void DrawTurning(SpriteBatch b)
        {
            float angle = DreamCurtain.Smooth(_turned) * MathF.PI;
            float fold = MathF.Cos(angle);
            float spine = _book.X + _book.Width / 2f;
            bool isForward = _turn > 0;
            bool isFirstHalf = fold > 0f;

            // What stays flat on the table: the side that is being left behind and the one that is being uncovered
            DrawPage(b, isForward ? _left : _nextLeft, Matrix.Identity);
            DrawPage(b, isForward ? _nextRight : _right, Matrix.Identity);

            Page? leaf = isForward ? (isFirstHalf ? _right : _nextLeft) : (isFirstHalf ? _left : _nextRight);
            bool isLeafRight = isForward == isFirstHalf;
            float squeeze = Math.Max(0.001f, Math.Abs(fold));
            Matrix world = Matrix.CreateTranslation(-spine, 0f, 0f) * Matrix.CreateScale(squeeze, 1f, 1f) * Matrix.CreateTranslation(spine, 0f, 0f);
            Rectangle art = isLeafRight ? RightPageArt : LeftPageArt;
            var place = new Rectangle(_book.X + (int)(art.X * _scale), _book.Y + (int)(art.Y * _scale), (int)(art.Width * _scale), (int)(art.Height * _scale));
            float shade = MathF.Sin(angle);

            Begin(b, null, isSmooth: true);
            int shadow = (int)(place.Width * squeeze + 46f * shade);
            b.Draw(Game1.staminaRect, new Rectangle(isLeafRight ? (int)spine : (int)spine - shadow, place.Y + 4, shadow, place.Height - 8), new Color(30, 20, 40) * (0.16f * shade));
            End(b);

            if (DreamscapeArt.Get("journal_open") is { } book)
            {
                Begin(b, world, isSmooth: true);
                b.Draw(book, place, art, Color.White);
                End(b);
            }

            DrawPage(b, leaf, world);
            Begin(b, world, isSmooth: true);
            b.Draw(Game1.staminaRect, new Rectangle(place.X + 6, place.Y + 4, place.Width - 12, place.Height - 8), new Color(40, 26, 50) * (0.20f * shade));
            End(b);
        }

        /// <summary>The page falls off the table.</summary>
        private void DrawTearing(SpriteBatch b)
        {
            Page? page = _torn == null ? null : ReferenceEquals(_left?.Card, _torn) ? _left : _right;
            if (page?.Painter == null || !ReferenceEquals(page.Card, _torn))
                return;

            float t = Math.Clamp(_tornFor / TearLength, 0f, 1f);
            var spot = page.CardCentre + new Vector2(MathF.Sin(t * 5f) * 26f, t * t * (Game1.uiViewport.Height * 0.95f) - MathF.Sin(t * MathF.PI) * 40f);
            page.Painter.Draw(b, page.Picture, spot, 1f - t * 0.12f, t * 0.55f, 1f - DreamCurtain.Smooth((t - 0.72f) / 0.28f));
        }

        private static void Begin(SpriteBatch b, Matrix? world, bool isSmooth)
        {
            b.End();
            b.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                isSmooth || (world.HasValue && world.Value != Matrix.Identity) ? SamplerState.LinearClamp : SamplerState.PointClamp,
                null,
                RasterizerState.CullNone,
                null,
                world ?? Matrix.Identity);
        }

        private static void End(SpriteBatch b)
        {
            b.End();
            PaintingStage.BeginNormal(b);
        }
    }
}
