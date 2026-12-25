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
    /// v2.0.0: how one wakes up. What the visitor was looking at floods with paint and turns out to be a postcard; it gets its
    /// postmark, goes into the travel journal, and the eyes open at the bus stop. Any click takes them straight there.
    /// </summary>
    internal sealed class DreamFarewellMenu : IClickableMenu
    {
        private const float MaxWaitForPainting = 2500f;
        private const float MaxWaitForTheBus = 4000f;
        private const float CardAngle = -0.055f;
        private const int PaintTouches = 7;

        private enum Stage
        {
            Photograph,
            Flood,
            Shrink,
            Postmark,
            Keep,
            Vanish,
            Asleep,
            Lids
        }

        private readonly IMonitor _monitor;
        private readonly ITranslationHelper _texts;
        private readonly DreamCurtain _curtain = new(31);
        private readonly DreamPostcard _card;
        private readonly Func<Painting, bool>? _keep;
        private readonly Action _leave;
        private readonly Func<bool> _hasLeft;
        private readonly Action<bool> _arrive;

        private Stage _stage = Stage.Photograph;
        private float _time;
        private bool _isLeaving;
        private bool _isKept;
        private bool _isSkipping;
        private bool _hasArrived;
        private bool _isStamped;
        private bool _isSlipped;
        private int _touchesHeard;
        private Rectangle _seen;
        private Rectangle _target;
        private DreamCamera? _camera;
        private Task<Painting>? _task;
        private Texture2D? _photograph;
        private PaintingStage? _easel;
        private PostcardPainter? _painter;

        /// <param name="card">The postcard, written but without its picture.</param>
        /// <param name="keep">Puts it in the journal; null if this farm already has one there.</param>
        /// <param name="leave">Sends the visitor back to the valley.</param>
        /// <param name="hasLeft">Whether they are already there.</param>
        /// <param name="arrive">What happens when the eyes open; it is told whether there is a new postcard.</param>
        public DreamFarewellMenu(
            IMonitor monitor,
            ITranslationHelper texts,
            DreamPostcard card,
            Func<Painting, bool>? keep,
            Action leave,
            Func<bool> hasLeft,
            Action<bool> arrive)
        {
            _monitor = monitor;
            _texts = texts;
            _card = card;
            _keep = keep;
            _leave = leave;
            _hasLeft = hasLeft;
            _arrive = arrive;
            Layout();
            LookAround();
        }

        public override bool readyToClose()
        {
            return false;
        }

        public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
        {
            Layout();
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            Skip();
        }

        public override void receiveRightClick(int x, int y, bool playSound = true)
        {
            Skip();
        }

        public override void receiveKeyPress(Keys key)
        {
            if (key != Keys.None)
                Skip();
        }

        public override void receiveGamePadButton(Buttons button)
        {
            Skip();
        }

        public override void update(GameTime time)
        {
            base.update(time);
            float elapsed = Math.Min(34f, (float)time.ElapsedGameTime.TotalMilliseconds);
            _time += elapsed;
            _curtain.Update(elapsed);
            if (_isLeaving && _hasLeft())
                DreamCurtain.EndGameFade();

            switch (_stage)
            {
                case Stage.Photograph:
                    UpdatePhotograph();
                    break;

                case Stage.Flood:
                    HearTheBrush();
                    if (_time >= FloodLength)
                        Go(Stage.Shrink);
                    break;

                case Stage.Shrink:
                    if (_time > 260f)
                        Leave();
                    if (_time >= ShrinkLength)
                        Go(_isKept ? Stage.Postmark : Stage.Vanish);
                    break;

                case Stage.Postmark:
                    if (_time > PostmarkLandsAt && !_isStamped)
                    {
                        _isStamped = true;
                        DreamSounds.Play(DreamSounds.Stamp);
                    }

                    if (_time >= PostmarkLength)
                        Go(Stage.Keep);
                    break;

                case Stage.Keep:
                    if (_time >= JournalSlip.Length * JournalSlip.SlipAt && !_isSlipped)
                    {
                        _isSlipped = true;
                        DreamSounds.Play(DreamSounds.Page);
                    }

                    if (_time >= JournalSlip.Length)
                        Go(Stage.Lids);
                    break;

                case Stage.Vanish:
                    if (_time >= VanishLength)
                        Go(Stage.Lids);
                    break;

                case Stage.Asleep:
                    // No painting this time: the eyes close, and that is all
                    if (_time >= AsleepLength)
                    {
                        Leave();
                        Go(Stage.Lids);
                    }

                    break;

                case Stage.Lids:
                    if (_time <= 60f && !_hasLeft() && _curtain.Clock < _lidsSince + MaxWaitForTheBus)
                        _time = 0f;
                    if (_time >= LidsLength)
                        Finish();
                    break;
            }
        }

        public override void draw(SpriteBatch b)
        {
            Rectangle screen = _curtain.Screen;
            var middle = new Vector2(screen.Width / 2f, screen.Height * 0.47f);
            switch (_stage)
            {
                case Stage.Flood:
                    // First the moment freezes, and then the paint runs over it
                    b.Draw(_photograph ?? _easel!.Finished, _target, Color.White * Math.Min(1f, _time / 110f));
                    if (_time > 110f)
                        _easel!.DrawFlood(b, _target, DreamCurtain.Smooth((_time - 110f) / (FloodLength - 110f)));
                    break;

                case Stage.Shrink:
                {
                    float t = DreamCurtain.Smooth(_time / ShrinkLength);
                    float full = _target.Width / (float)_painter!.PictureWidth;
                    float scale = full * MathF.Pow(1f / full, t);
                    var start = new Vector2(_target.X + _target.Width / 2f, _target.Y + _target.Height / 2f) - _painter.PictureOffset * full;
                    _curtain.DrawNight(b, Math.Min(1f, _time / 220f));
                    _painter.Draw(b, _easel!.Finished, Vector2.Lerp(start, middle, t), scale, CardAngle * t, 1f, 0f, 0f);
                    break;
                }

                case Stage.Postmark:
                {
                    float landing = Math.Clamp((_time - PostmarkLandsAt + 170f) / 170f, 0f, 1f);
                    float shake = _isStamped ? MathF.Exp(-(_time - PostmarkLandsAt) / 60f) : 0f;
                    _curtain.DrawNight(b, 1f);
                    _painter!.Draw(b, _easel!.Finished, middle + new Vector2(0f, shake * 5f), 1f - shake * 0.018f, CardAngle, 1f, landing, Math.Clamp((_time - 60f) / 700f, 0f, 1f));
                    break;
                }

                case Stage.Keep:
                    _curtain.DrawNight(b, 1f);
                    JournalSlip.Draw(b, screen, _painter!, _easel!.Finished, middle, 1f, CardAngle, Math.Min(1f, _time / JournalSlip.Length));
                    break;

                case Stage.Vanish:
                {
                    // It goes away among the stars, and it is one of them
                    float t = Math.Clamp(_time / VanishLength, 0f, 1f);
                    float fly = t * t * (3f - 2f * t);
                    Vector2 star = new(screen.Width * 0.74f, screen.Height * 0.20f);
                    Vector2 spot = Vector2.Lerp(middle, star, fly) - new Vector2(0f, MathF.Sin(fly * MathF.PI) * 50f);
                    _curtain.DrawNight(b, 1f);
                    _painter!.Draw(b, _easel!.Finished, spot, MathF.Pow(0.02f, fly), CardAngle * (1f + fly * 16f), 1f - DreamCurtain.Smooth((t - 0.8f) / 0.2f), 0f, 0f);
                    float shine = MathF.Sin(Math.Clamp((t - 0.72f) / 0.28f, 0f, 1f) * MathF.PI);
                    DrawTwinkle(b, star, shine);
                    break;
                }

                case Stage.Asleep:
                    _curtain.DrawLids(b, DreamCurtain.Smooth(_time / AsleepLength));
                    break;

                case Stage.Lids:
                    if (_time <= 0f)
                        _curtain.DrawNight(b, 1f);
                    else
                        _curtain.DrawLids(b, WakingAt(_time / LidsLength));
                    break;
            }
        }

        protected override void cleanupBeforeExit()
        {
            Release();
        }

        public override void emergencyShutDown()
        {
            Release();
            base.emergencyShutDown();
        }

        /// <summary>Gives back what the ceremony borrowed. It can be called at any moment, and twice.</summary>
        public void Release()
        {
            _camera?.Dispose();
            _camera = null;
            _photograph?.Dispose();
            _photograph = null;
            _easel?.Dispose();
            _easel = null;
        }

        private float _lidsSince;

        private float FloodLength => 1050f;

        private float ShrinkLength => 950f;

        private float PostmarkLandsAt => 620f;

        private float PostmarkLength => 1350f;

        private float VanishLength => 850f;

        private float AsleepLength => 380f;

        private float LidsLength => _isSkipping ? 320f : 820f;

        private void Go(Stage stage)
        {
            _stage = stage;
            _time = 0f;
            if (stage == Stage.Lids)
            {
                Leave();
                _lidsSince = _curtain.Clock;
            }
        }

        private void Skip()
        {
            if (_isSkipping || _stage == Stage.Lids)
                return;

            _isSkipping = true;
            Go(_isLeaving ? Stage.Lids : Stage.Asleep);
        }

        private void Leave()
        {
            if (_isLeaving)
                return;

            _isLeaving = true;
            _leave();
            DreamCurtain.HurryGameFade();
        }

        private void LookAround()
        {
            GameLocation here = Game1.currentLocation;
            var view = new Rectangle(Game1.viewport.X, Game1.viewport.Y, Game1.viewport.Width, Game1.viewport.Height);
            _seen = Rectangle.Intersect(view, new Rectangle(0, 0, here.Map.DisplayWidth, here.Map.DisplayHeight));
            if (_seen.Width < 320 || _seen.Height < 256)
            {
                Go(Stage.Asleep);
                return;
            }

            float toScreen = Game1.options.zoomLevel / Game1.options.uiScale;
            _target = new Rectangle(
                (int)MathF.Round((_seen.X - view.X) * toScreen),
                (int)MathF.Round((_seen.Y - view.Y) * toScreen),
                (int)MathF.Round(_seen.Width * toScreen),
                (int)MathF.Round(_seen.Height * toScreen));
            _camera = new DreamCamera(here, _seen, Math.Min(1f, Game1.options.zoomLevel), _monitor);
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
                Painting painting = _task.Result;
                _easel = new PaintingStage(Game1.graphics.GraphicsDevice, painting);
                _isKept = _keep != null && _keep(painting);
                Layout();
                Go(Stage.Flood);
            }
            else if (_camera is { HasFailed: true } || _task is { IsCompleted: true } || _time > MaxWaitForPainting)
            {
                if (_task?.Exception != null)
                    _monitor.Log($"[ValleyDreams] The farewell could not be painted: {_task.Exception.GetBaseException().Message}", LogLevel.Trace);
                Go(Stage.Asleep);
            }
        }

        private void StartPainting(DreamCamera camera)
        {
            Vector2 eye = Game1.player.getStandingPosition();
            var request = new PaintRequest
            {
                Seed = 7 + _card.VisitDay * 3 + _card.VisitYear,
                Margin = 0f,
                Touches = PaintTouches,
                Focus = new Vector2(
                    Math.Clamp((eye.X - _seen.X) / _seen.Width, 0f, 1f),
                    Math.Clamp((eye.Y - _seen.Y) / _seen.Height, 0f, 1f))
            };
            Color[] pixels = camera.Pixels;
            int width = camera.Width;
            int height = camera.Height;
            _photograph = new Texture2D(Game1.graphics.GraphicsDevice, width, height);
            _photograph.SetData(pixels);
            _task = Task.Run(() => WatercolorFilter.Paint(pixels, width, height, request));
        }

        private void HearTheBrush()
        {
            if (110f + _touchesHeard * 240f <= _time && _touchesHeard < 4)
            {
                DreamSounds.Play(DreamSounds.BrushFor(_touchesHeard + 2));
                _touchesHeard++;
            }
        }

        private void Finish()
        {
            if (Game1.activeClickableMenu == this)
                exitThisMenuNoSound();
            else
                Release();

            if (_hasArrived)
                return;

            _hasArrived = true;
            _arrive(_isKept);
        }

        private void Layout()
        {
            _curtain.Layout();
            Rectangle screen = _curtain.Screen;
            initialize(0, 0, screen.Width, screen.Height);
            if (_easel != null)
            {
                var picture = new Point(_easel.Painting.Width, _easel.Painting.Height);
                _painter = new PostcardPainter(_card, _texts, picture, Math.Min(620f, screen.Width * 0.62f), screen.Height * 0.72f);
            }
        }

        /// <summary>One does not wake up in one go: the eyes open, close a little and open for good.</summary>
        private static float WakingAt(float t)
        {
            if (t < 0.36f)
                return 1f - 0.50f * DreamCurtain.Smooth(t / 0.36f);
            if (t < 0.54f)
                return 0.50f + 0.22f * DreamCurtain.Smooth((t - 0.36f) / 0.18f);
            return 0.72f * (1f - DreamCurtain.Smooth((t - 0.54f) / 0.46f));
        }

        private static void DrawTwinkle(SpriteBatch b, Vector2 spot, float shine)
        {
            if (shine <= 0f)
                return;

            var color = new Color(255, 240, 200) * shine;
            int arm = (int)(26f * shine);
            b.Draw(Game1.staminaRect, new Rectangle((int)spot.X - arm, (int)spot.Y - 1, arm * 2, 2), color);
            b.Draw(Game1.staminaRect, new Rectangle((int)spot.X - 1, (int)spot.Y - arm, 2, arm * 2), color);
            b.Draw(Game1.staminaRect, new Rectangle((int)spot.X - 3, (int)spot.Y - 3, 6, 6), color);
        }
    }
}
