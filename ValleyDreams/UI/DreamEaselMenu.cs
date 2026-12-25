using System;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyDreams.Models;
using ValleyDreams.Watercolor;

namespace ValleyDreams.UI
{
    /// <summary>
    /// v2.0.0: the easel. A frame to move over the view, a tin of paints with five techniques, and the picture gets drawn and
    /// painted right there. Dipping the brush in another pan paints the same view again; the one that is kept goes to the journal.
    /// </summary>
    internal sealed class DreamEaselMenu : IClickableMenu, IDisposable
    {
        private const float SketchLength = 620f;
        private const float PaintLength = 2300f;
        private const float MaxWaitForPainting = 3000f;
        private const int FrameArt = 31;
        private const int FrameCorner = 40;
        private const int SmallestFrame = 240;
        private const int PictureLongSide = 720;
        private const int TechniqueCount = 5;
        private const int BoxArtWidth = 640;
        private const int BoxArtHeight = 132;

        private enum Stage
        {
            Frame,
            Photograph,
            Sketch,
            Paint,
            Done,
            Keep
        }

        private enum Grip
        {
            None,
            Move,
            Resize
        }

        private readonly IMonitor _monitor;
        private readonly ITranslationHelper _texts;
        private readonly Func<PaintTechnique, DreamPostcard> _draft;
        private readonly Func<DreamPostcard, Painting, bool> _keep;
        private readonly string[] _panNames = new string[TechniqueCount];
        private readonly Vector2[] _panNameSizes = new Vector2[TechniqueCount];
        private readonly Rectangle[] _pans = new Rectangle[TechniqueCount];
        private readonly float[] _panLift = new float[TechniqueCount];

        private Stage _stage = Stage.Frame;
        private float _time;
        private int _technique;
        private int _touchesHeard;
        private int _paintings;
        private bool _isSlipped;
        private Rectangle _screen;
        private Rectangle _room;
        private Rectangle _box;
        private float _boxScale;
        private Rectangle _frame;
        private Rectangle _paintButton;
        private Rectangle _backButton;
        private string _paintLabel = string.Empty;
        private string _keepLabel = string.Empty;
        private string _backLabel = string.Empty;
        private string _againLabel = string.Empty;
        private string _hint = string.Empty;
        private Vector2 _hintSpot;
        private Grip _grip;
        private Point _gripOffset;
        private Point _anchor;
        private DreamCamera? _camera;
        private Task<Painting>? _task;
        private PaintingStage? _easel;
        private PostcardPainter? _painter;
        private bool _isHudHidden;

        /// <param name="draft">Writes the postcard of this place for that technique.</param>
        /// <param name="keep">Puts it in the journal; false if there is no room left.</param>
        public DreamEaselMenu(IMonitor monitor, ITranslationHelper texts, Func<PaintTechnique, DreamPostcard> draft, Func<DreamPostcard, Painting, bool> keep)
        {
            _monitor = monitor;
            _texts = texts;
            _draft = draft;
            _keep = keep;
            Layout();
            Game1.playSound("openBox");

            // Nothing but the view while one looks for it: the clock and the bars are not in the painting either
            _isHudHidden = Game1.displayHUD;
            Game1.displayHUD = false;
        }

        public void Dispose()
        {
            Release();
            GiveHudBack();
        }

        public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
        {
            Layout();
        }

        public override bool readyToClose()
        {
            return _stage == Stage.Frame;
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            if (_stage is Stage.Sketch or Stage.Paint)
            {
                // In a hurry: the paint dries at once
                FinishPainting();
                return;
            }

            if (_stage is not (Stage.Frame or Stage.Done))
                return;

            for (int i = 0; i < TechniqueCount; i++)
            {
                if (_pans[i].Contains(x, y))
                {
                    Dip(i);
                    return;
                }
            }

            if (_paintButton.Contains(x, y))
            {
                Accept();
                return;
            }

            if (_backButton.Contains(x, y))
            {
                GoBack();
                return;
            }

            if (_stage == Stage.Frame)
                Grab(x, y);
        }

        public override void leftClickHeld(int x, int y)
        {
            if (_stage != Stage.Frame || _grip == Grip.None)
                return;

            if (_grip == Grip.Move)
            {
                Place(new Rectangle(x - _gripOffset.X, y - _gripOffset.Y, _frame.Width, _frame.Height));
                return;
            }

            // The opposite corner stays where it is, and the frame keeps its shape
            int width = Math.Max(Math.Abs(x + _gripOffset.X - _anchor.X), Math.Abs(y + _gripOffset.Y - _anchor.Y) * 3 / 2);
            int roomX = x >= _anchor.X ? _room.Right - _anchor.X : _anchor.X - _room.Left;
            int roomY = y >= _anchor.Y ? _room.Bottom - _anchor.Y : _anchor.Y - _room.Top;
            width = Math.Clamp(width, SmallestFrame, Math.Max(SmallestFrame, Math.Min(roomX, roomY * 3 / 2)));
            int height = width * 2 / 3;
            Place(new Rectangle(x >= _anchor.X ? _anchor.X : _anchor.X - width, y >= _anchor.Y ? _anchor.Y : _anchor.Y - height, width, height));
        }

        public override void releaseLeftClick(int x, int y)
        {
            _grip = Grip.None;
        }

        public override void receiveScrollWheelAction(int direction)
        {
            Resize(direction > 0 ? 1.09f : 1f / 1.09f);
        }

        public override void receiveKeyPress(Keys key)
        {
            if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
                GoBack();
            else if (key == Keys.Enter)
                Accept();
            else if (key is Keys.OemPlus or Keys.Add)
                Resize(1.09f);
            else if (key is Keys.OemMinus or Keys.Subtract)
                Resize(1f / 1.09f);
        }

        public override void receiveGamePadButton(Buttons button)
        {
            switch (button)
            {
                case Buttons.B:
                    GoBack();
                    break;
                case Buttons.X:
                    Accept();
                    break;
                case Buttons.LeftTrigger:
                    Resize(1f / 1.09f);
                    break;
                case Buttons.RightTrigger:
                    Resize(1.09f);
                    break;
                case Buttons.LeftShoulder:
                    Dip((_technique + TechniqueCount - 1) % TechniqueCount);
                    break;
                case Buttons.RightShoulder:
                    Dip((_technique + 1) % TechniqueCount);
                    break;
            }
        }

        public override void performHoverAction(int x, int y)
        {
            for (int i = 0; i < TechniqueCount; i++)
            {
                bool isUp = i == _technique || (_stage is Stage.Frame or Stage.Done && _pans[i].Contains(x, y));
                _panLift[i] = MathHelper.Lerp(_panLift[i], isUp ? 1f : 0f, 0.25f);
            }
        }

        public override void update(GameTime time)
        {
            base.update(time);
            _time += Math.Min(34f, (float)time.ElapsedGameTime.TotalMilliseconds);
            switch (_stage)
            {
                case Stage.Photograph:
                    UpdatePhotograph();
                    break;

                case Stage.Sketch:
                    if (_time >= SketchLength)
                        Go(Stage.Paint);
                    break;

                case Stage.Paint:
                    HearTheBrush();
                    if (_time >= PaintLength)
                        FinishPainting();
                    break;

                case Stage.Keep:
                    if (_time >= JournalSlip.Length * JournalSlip.SlipAt && !_isSlipped)
                    {
                        _isSlipped = true;
                        DreamSounds.Play(DreamSounds.Page);
                    }

                    if (_time >= JournalSlip.Length)
                    {
                        string farm = _painter!.Card.FarmName;
                        GiveHudBack();
                        exitThisMenuNoSound();
                        DreamNotice.Show(_texts.Get("journal.kept", new { farm }), HUDMessage.newQuest_type);
                    }

                    break;
            }
        }

        public override void draw(SpriteBatch b)
        {
            if (_stage == Stage.Keep)
            {
                float t = Math.Min(1f, _time / JournalSlip.Length);
                b.Draw(Game1.staminaRect, _screen, DreamscapeArt.Night * (0.62f * (1f - DreamCurtain.Smooth((t - 0.86f) / 0.14f))));
                float scale = _frame.Width / (float)_painter!.PictureWidth;
                Vector2 from = new Vector2(_frame.X + _frame.Width / 2f, _frame.Y + _frame.Height / 2f) - _painter.PictureOffset * scale;
                JournalSlip.Draw(b, _screen, _painter, _easel!.Finished, from, scale, 0f, t);
                return;
            }

            DrawAroundTheFrame(b);
            var origin = new Vector2(_frame.X, _frame.Y);
            float fit = _easel == null ? 1f : _frame.Width / (float)_easel.Painting.Width;
            switch (_stage)
            {
                case Stage.Frame:
                    DrawThirds(b);
                    break;

                case Stage.Sketch:
                    _easel!.Draw(b, _frame, origin, fit, _time / SketchLength, 0f, 1f);
                    break;

                case Stage.Paint:
                    _easel!.Draw(b, _frame, origin, fit, 2f, _time / PaintLength, 1f);
                    break;

                case Stage.Done:
                case Stage.Photograph when _easel != null:
                    _easel!.Draw(b, _frame, origin, fit, 2f, 1f, 1f);
                    break;
            }

            DrawWood(b);
            DrawPaintBox(b);
            if (_stage == Stage.Sketch)
                PainterHand.DrawPencil(b, _easel!.Painting, origin, fit, _time / SketchLength);
            else if (_stage == Stage.Paint)
                PainterHand.DrawBrush(b, _easel!.Painting, origin, fit, _time / PaintLength);
            drawMouse(b);
        }

        protected override void cleanupBeforeExit()
        {
            Dispose();
        }

        public override void emergencyShutDown()
        {
            Dispose();
            base.emergencyShutDown();
        }

        private void GiveHudBack()
        {
            if (_isHudHidden)
                Game1.displayHUD = true;
            _isHudHidden = false;
        }

        private void Release()
        {
            _camera?.Dispose();
            _camera = null;
            _easel?.Dispose();
            _easel = null;
        }

        private void Go(Stage stage)
        {
            _stage = stage;
            _time = 0f;
            if (stage == Stage.Sketch)
                DreamSounds.Play(DreamSounds.Pencil);
            else if (stage == Stage.Paint)
                _touchesHeard = 0;
        }

        private void Dip(int technique)
        {
            if (_stage is not (Stage.Frame or Stage.Done))
                return;

            bool isOther = technique != _technique;
            _technique = technique;
            Game1.playSound("dropItemInWater");
            if (_stage == Stage.Done && isOther && _camera is { IsReady: true })
                StartPainting(_camera);
        }

        private void Accept()
        {
            if (_stage == Stage.Frame)
            {
                float toWorld = Game1.options.uiScale / Game1.options.zoomLevel;
                var area = new Rectangle(
                    Game1.viewport.X + (int)MathF.Round(_frame.X * toWorld),
                    Game1.viewport.Y + (int)MathF.Round(_frame.Y * toWorld),
                    (int)MathF.Round(_frame.Width * toWorld),
                    (int)MathF.Round(_frame.Height * toWorld));
                _camera = new DreamCamera(Game1.currentLocation, area, Math.Min(1f, PictureLongSide * 1.3f / area.Width), _monitor);
                _task = null;
                Go(Stage.Photograph);
            }
            else if (_stage == Stage.Done)
            {
                DreamPostcard card = _draft((PaintTechnique)_technique);
                if (!_keep(card, _easel!.Painting))
                {
                    Game1.playSound("cancel");
                    DreamNotice.Show(_texts.Get("journal.full"), HUDMessage.error_type);
                    return;
                }

                var picture = new Point(_easel.Painting.Width, _easel.Painting.Height);
                _painter = new PostcardPainter(card, _texts, picture, 560f, _screen.Height * 0.62f);
                _isSlipped = false;
                DreamSounds.Play(DreamSounds.Stamp);
                Go(Stage.Keep);
            }
        }

        private void GoBack()
        {
            if (_stage == Stage.Frame)
            {
                exitThisMenu();
            }
            else if (_stage == Stage.Done)
            {
                Release();
                Game1.playSound("shwip");
                Go(Stage.Frame);
            }
        }

        private void UpdatePhotograph()
        {
            if (_camera is { IsReady: false, HasFailed: false })
            {
                _camera.Step();
                if (_camera.IsReady)
                    StartPainting(_camera);
            }

            if (_task is { IsCompletedSuccessfully: true })
            {
                _easel?.Dispose();
                _easel = new PaintingStage(Game1.graphics.GraphicsDevice, _task.Result);
                _task = null;
                Go(Stage.Sketch);
            }
            else if (_camera is { HasFailed: true } || _task is { IsCompleted: true } || _time > MaxWaitForPainting)
            {
                if (_task?.Exception != null)
                    _monitor.Log($"[ValleyDreams] The view could not be painted: {_task.Exception.GetBaseException().Message}", LogLevel.Trace);
                Release();
                Game1.playSound("cancel");
                Go(Stage.Frame);
            }
        }

        private void StartPainting(DreamCamera camera)
        {
            var request = new PaintRequest
            {
                LongSide = PictureLongSide,
                Technique = (PaintTechnique)_technique,
                Seed = 11 + _paintings++ * 7,
                Touches = 9,
                Margin = 0.8f
            };
            Color[] pixels = camera.Pixels;
            int width = camera.Width;
            int height = camera.Height;
            _task = Task.Run(() => WatercolorFilter.Paint(pixels, width, height, request));
            Go(Stage.Photograph);
        }

        private void FinishPainting()
        {
            Go(Stage.Done);
        }

        private void HearTheBrush()
        {
            PaintTouch[] touches = _easel!.Painting.Touches;
            while (_touchesHeard < touches.Length && _time >= touches[_touchesHeard].At * PaintLength)
            {
                DreamSounds.Play(DreamSounds.BrushFor(_touchesHeard));
                _touchesHeard++;
            }
        }

        private void Grab(int x, int y)
        {
            const int reach = 34;
            Rectangle wood = _frame;
            wood.Inflate(FrameArt, FrameArt);
            bool isLeft = Math.Abs(x - _frame.Left) <= reach;
            bool isRight = Math.Abs(x - _frame.Right) <= reach;
            bool isTop = Math.Abs(y - _frame.Top) <= reach;
            bool isBottom = Math.Abs(y - _frame.Bottom) <= reach;
            if ((isLeft || isRight) && (isTop || isBottom))
            {
                _grip = Grip.Resize;
                _anchor = new Point(isLeft ? _frame.Right : _frame.Left, isTop ? _frame.Bottom : _frame.Top);
                _gripOffset = new Point((isLeft ? _frame.Left : _frame.Right) - x, (isTop ? _frame.Top : _frame.Bottom) - y);
            }
            else if (wood.Contains(x, y))
            {
                _grip = Grip.Move;
                _gripOffset = new Point(x - _frame.X, y - _frame.Y);
            }
            else
            {
                // A click anywhere else brings the frame there
                Place(new Rectangle(x - _frame.Width / 2, y - _frame.Height / 2, _frame.Width, _frame.Height));
                _grip = Grip.Move;
                _gripOffset = new Point(x - _frame.X, y - _frame.Y);
            }
        }

        private void Resize(float times)
        {
            if (_stage != Stage.Frame)
                return;

            int width = (int)(_frame.Width * times);
            Place(new Rectangle(_frame.Center.X - width / 2, _frame.Center.Y - width / 3, width, width * 2 / 3));
        }

        private void Place(Rectangle frame)
        {
            int width = Math.Clamp(frame.Width, SmallestFrame, Math.Min(_room.Width, _room.Height * 3 / 2));
            int height = width * 2 / 3;
            int x = Math.Clamp(frame.X, _room.Left, _room.Right - width);
            int y = Math.Clamp(frame.Y, _room.Top, _room.Bottom - height);
            _frame = new Rectangle(x, y, width, height);
        }

        private void Layout()
        {
            Rectangle before = _screen;
            _screen = new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height);
            initialize(0, 0, _screen.Width, _screen.Height);

            _paintLabel = _texts.Get("easel.paint");
            _keepLabel = _texts.Get("easel.keep");
            _backLabel = _texts.Get("easel.close");
            _againLabel = _texts.Get("easel.again");
            _hint = _texts.Get("easel.hint");
            for (int i = 0; i < TechniqueCount; i++)
            {
                _panNames[i] = _texts.Get("easel.pan." + ((PaintTechnique)i).ToString().ToLowerInvariant());
                _panNameSizes[i] = Game1.smallFont.MeasureString(_panNames[i]);
            }

            const int buttonHeight = 48;
            int rightWidth = Math.Max(
                DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _paintLabel, hasIcon: true, buttonHeight),
                DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _keepLabel, hasIcon: true, buttonHeight));
            int leftWidth = Math.Max(
                DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _backLabel, hasIcon: true, buttonHeight),
                DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _againLabel, hasIcon: true, buttonHeight));
            int side = Math.Max(rightWidth, leftWidth);
            _boxScale = Math.Clamp((_screen.Width - side * 2 - 72) / (float)BoxArtWidth, 0.55f, 1f);
            int boxWidth = (int)(BoxArtWidth * _boxScale);
            int boxHeight = (int)(BoxArtHeight * _boxScale);
            _box = new Rectangle((_screen.Width - boxWidth) / 2, _screen.Height - boxHeight - 8, boxWidth, boxHeight);
            for (int i = 0; i < TechniqueCount; i++)
            {
                int width = (int)(100 * _boxScale);
                int height = (int)(72 * _boxScale);
                int centreX = _box.Center.X + (int)((i - 2) * 118 * _boxScale);
                _pans[i] = new Rectangle(centreX - width / 2, _box.Center.Y - height / 2, width, height);
            }

            int buttonY = _box.Center.Y - buttonHeight / 2;
            _backButton = new Rectangle(_box.Left - 18 - side, buttonY, side, buttonHeight);
            _paintButton = new Rectangle(_box.Right + 18, buttonY, side, buttonHeight);

            Vector2 hintSize = Game1.smallFont.MeasureString(_hint);
            _hintSpot = new Vector2(MathF.Round((_screen.Width - hintSize.X) / 2f), 16f);
            int top = (int)(_hintSpot.Y + DreamUiTheme.LineHeight) + FrameArt + 14;
            int bottom = _box.Top - DreamUiTheme.LineHeight - FrameArt - 22;
            _room = new Rectangle(FrameArt + 10, top, _screen.Width - (FrameArt + 10) * 2, Math.Max(SmallestFrame * 2 / 3, bottom - top));

            if (before.Width == 0)
            {
                // It starts around whoever holds the brush
                float toScreen = Game1.options.zoomLevel / Game1.options.uiScale;
                Vector2 eye = Game1.player.getStandingPosition();
                int width = (int)Math.Min(_room.Width * 0.62f, _room.Height * 1.5f * 0.94f);
                var centre = new Point((int)((eye.X - Game1.viewport.X) * toScreen), (int)((eye.Y - 48f - Game1.viewport.Y) * toScreen));
                Place(new Rectangle(centre.X - width / 2, centre.Y - width / 3, width, width * 2 / 3));
            }
            else
            {
                Place(_frame);
            }
        }

        private void DrawAroundTheFrame(SpriteBatch b)
        {
            Color dim = DreamscapeArt.Night * 0.46f;
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, _screen.Width, _frame.Top), dim);
            b.Draw(Game1.staminaRect, new Rectangle(0, _frame.Bottom, _screen.Width, _screen.Height - _frame.Bottom), dim);
            b.Draw(Game1.staminaRect, new Rectangle(0, _frame.Top, _frame.Left, _frame.Height), dim);
            b.Draw(Game1.staminaRect, new Rectangle(_frame.Right, _frame.Top, _screen.Width - _frame.Right, _frame.Height), dim);
        }

        private void DrawThirds(SpriteBatch b)
        {
            Color line = Color.White * 0.30f;
            for (int i = 1; i < 3; i++)
            {
                b.Draw(Game1.staminaRect, new Rectangle(_frame.X + _frame.Width * i / 3, _frame.Y, 1, _frame.Height), line);
                b.Draw(Game1.staminaRect, new Rectangle(_frame.X, _frame.Y + _frame.Height * i / 3, _frame.Width, 1), line);
            }

            DrawSoftLabel(b, _hint, _hintSpot, 1f);
        }

        /// <summary>The wooden frame in eight pieces around the opening.</summary>
        private void DrawWood(SpriteBatch b)
        {
            Texture2D? wood = DreamscapeArt.Get("frame");
            Rectangle outer = _frame;
            outer.Inflate(FrameArt, FrameArt);
            if (wood == null)
            {
                b.Draw(Game1.staminaRect, new Rectangle(outer.X, outer.Y, outer.Width, FrameArt), DreamUiTheme.WoodBorder);
                b.Draw(Game1.staminaRect, new Rectangle(outer.X, _frame.Bottom, outer.Width, FrameArt), DreamUiTheme.WoodBorder);
                b.Draw(Game1.staminaRect, new Rectangle(outer.X, _frame.Y, FrameArt, _frame.Height), DreamUiTheme.WoodBorder);
                b.Draw(Game1.staminaRect, new Rectangle(_frame.Right, _frame.Y, FrameArt, _frame.Height), DreamUiTheme.WoodBorder);
                return;
            }

            const int c = FrameCorner;
            int middle = wood.Width - c * 2;
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    if (row == 1 && column == 1)
                        continue;

                    var source = new Rectangle(
                        column == 0 ? 0 : column == 1 ? c : wood.Width - c,
                        row == 0 ? 0 : row == 1 ? c : wood.Height - c,
                        column == 1 ? middle : c,
                        row == 1 ? middle : c);
                    var piece = new Rectangle(
                        column == 0 ? outer.X : column == 1 ? outer.X + c : outer.Right - c,
                        row == 0 ? outer.Y : row == 1 ? outer.Y + c : outer.Bottom - c,
                        column == 1 ? outer.Width - c * 2 : c,
                        row == 1 ? outer.Height - c * 2 : c);
                    b.Draw(wood, piece, source, Color.White);
                }
            }
        }

        private void DrawPaintBox(SpriteBatch b)
        {
            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            if (DreamscapeArt.Get("paintbox") is { } tin)
                b.Draw(tin, _box, Color.White);
            for (int i = 0; i < TechniqueCount; i++)
            {
                if (DreamscapeArt.Get("pan" + i) is not { } pan)
                    continue;

                float lift = _panLift[i];
                Rectangle spot = _pans[i];
                spot.Inflate((int)(5f * lift), (int)(4f * lift));
                spot.Y -= (int)(9f * lift);
                b.Draw(Game1.staminaRect, new Rectangle(_pans[i].X + 6, _pans[i].Bottom - 6, _pans[i].Width - 12, 7), new Color(20, 14, 34) * (0.35f * lift));
                b.Draw(pan, spot, Color.White);
            }

            b.End();
            PaintingStage.BeginNormal(b);

            int named = _technique;
            int mouseX = Game1.getMouseX(ui_scale: true);
            int mouseY = Game1.getMouseY(ui_scale: true);
            bool canChoose = _stage is Stage.Frame or Stage.Done;
            for (int i = 0; canChoose && i < TechniqueCount; i++)
            {
                if (_pans[i].Contains(mouseX, mouseY))
                    named = i;
            }

            float nameX = Math.Clamp(_pans[named].Center.X - _panNameSizes[named].X / 2f, 12f, _screen.Width - _panNameSizes[named].X - 12f);
            DrawSoftLabel(b, _panNames[named], new Vector2(MathF.Round(nameX), _box.Top - DreamUiTheme.LineHeight - 8), 1f);

            if (!canChoose)
                return;

            bool isDone = _stage == Stage.Done;
            DreamUiTheme.DrawStyledButton(b, _backButton, isDone ? _againLabel : _backLabel, Game1.smallFont, ButtonStyle.Secondary, _backButton.Contains(mouseX, mouseY), icon: isDone ? DreamIconKind.Refresh : DreamIconKind.ArrowLeft);
            DreamUiTheme.DrawStyledButton(b, _paintButton, isDone ? _keepLabel : _paintLabel, Game1.smallFont, ButtonStyle.Action, _paintButton.Contains(mouseX, mouseY), icon: isDone ? DreamIconKind.Album : DreamIconKind.Brush);
        }

        private static void DrawSoftLabel(SpriteBatch b, string text, Vector2 spot, float alpha)
        {
            Vector2 size = Game1.smallFont.MeasureString(text);
            var area = new Rectangle((int)spot.X - 12, (int)spot.Y - 4, (int)size.X + 24, DreamUiTheme.LineHeight + 8);
            b.Draw(Game1.staminaRect, area, DreamscapeArt.Night * (0.72f * alpha));
            b.DrawString(Game1.smallFont, text, new Vector2(spot.X, spot.Y + DreamUiTheme.TextDrop), new Color(250, 240, 222) * alpha);
        }
    }
}
