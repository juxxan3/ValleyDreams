using System;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyDreams.Watercolor;

namespace ValleyDreams.UI
{
    /// <summary>
    /// v2.0.0: how one gets into somebody's farm: by falling asleep. The eyes close, the clouds come, and on a sheet of paper
    /// the farm gets drawn and painted; then the visitor falls into the painting, and the painting is the farm.
    /// Any click takes them straight there.
    /// </summary>
    internal sealed class DreamEntranceMenu : IClickableMenu
    {
        private const float TouchGap = 250f;
        private const float LastTouchAt = 0.70f;
        private const int CloudCount = 22;
        private const float MaxWaitForPainting = 4000f;
        private static readonly Color CloudShade = new(196, 178, 220);

        private enum Stage
        {
            Lids,
            Clouds,
            Build,
            Sketch,
            Paint,
            Hold,
            Dive,
            Fade
        }

        private struct Cloud
        {
            public string Picture;
            public Vector2 Rest;
            public Vector2 Away;
            public float Size;
            public float Tilt;
            public float Delay;
            public bool IsFlipped;
        }

        private readonly IMonitor _monitor;
        private readonly bool _isLong;
        private readonly bool _fallsAsleep;
        private readonly string _title;
        private readonly string _author;
        private readonly string _hint;
        private readonly string _lullaby;
        private readonly Func<bool> _build;
        private readonly Func<GameLocation?> _findLand;
        private readonly Action _arrive;
        private readonly Cloud[] _clouds = new Cloud[CloudCount];
        private readonly DreamCurtain _curtain;

        private Stage _stage;
        private float _time;
        private bool _isBuilt;
        private bool _isSkipping;
        private bool _hasArrived;
        private int _ticksOnLand;
        private DreamCamera? _camera;
        private Rectangle _photographed;
        private Task<Painting>? _task;
        private Painting? _painting;
        private PaintingStage? _easel;
        private ICue? _song;
        private int _touchesHeard;

        private Rectangle _screen;
        private float _fitScale;
        private Vector2 _fitOrigin;
        private SpriteFont _titleFont = Game1.dialogueFont;
        private SpriteFont _authorFont = Game1.smallFont;
        private string[] _letters = Array.Empty<string>();
        private Vector2[] _letterSpots = Array.Empty<Vector2>();
        private Vector2 _authorSpot;
        private Vector2 _hintSpot;

        /// <param name="isLong">The whole ceremony, or the short one for farms one already knows.</param>
        /// <param name="fallsAsleep">False when the visitor goes from one dream to the next.</param>
        /// <param name="build">Makes the land and sends the visitor there. False if it cannot be done.</param>
        /// <param name="findLand">The land, once the visitor stands on it.</param>
        /// <param name="arrive">What happens when the eyes open: the greeting, the music.</param>
        public DreamEntranceMenu(
            IMonitor monitor,
            bool isLong,
            bool fallsAsleep,
            string title,
            string author,
            string hint,
            string? season,
            Func<bool> build,
            Func<GameLocation?> findLand,
            Action arrive)
        {
            _monitor = monitor;
            _isLong = isLong;
            _fallsAsleep = fallsAsleep;
            _title = title.Trim();
            _author = author.Trim();
            _hint = hint;
            _lullaby = DreamSounds.LullabyFor(season);
            _build = build;
            _findLand = findLand;
            _arrive = arrive;

            _curtain = new DreamCurtain(_title.Length * 31 + 7);
            Layout();
            if (_fallsAsleep)
            {
                Go(Stage.Lids);
                if (Game1.player is { IsEmoting: false } dreamer)
                    dreamer.doEmote(24);
            }
            else
            {
                Go(Stage.Clouds);
            }

            // Nobody falls asleep with the radio on
            Game1.changeMusicTrack("none", track_interruptable: false, StardewValley.GameData.MusicContext.MiniGame);
        }

        /// <summary>Whether the visitor is already on the land, even if they cannot see it yet.</summary>
        public bool IsBuilt => _isBuilt;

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

            // Building the land takes a moment: that moment does not count, or the clouds would jump
            float elapsed = Math.Min(34f, (float)time.ElapsedGameTime.TotalMilliseconds);
            _time += elapsed;
            _curtain.Update(elapsed);
            HurryTheFade();
            Photograph();

            switch (_stage)
            {
                case Stage.Lids:
                    if (_time >= LidsLength)
                        Go(Stage.Build);
                    break;

                case Stage.Clouds:
                    if (_time >= CloudsLength)
                        Go(_isBuilt ? AfterClouds : Stage.Build);
                    break;

                case Stage.Build:
                    UpdateBuild();
                    break;

                case Stage.Sketch:
                    if (_time >= SketchLength)
                        Go(Stage.Paint);
                    break;

                case Stage.Paint:
                    HearTheBrush();
                    if (_time >= PaintLength)
                        Go(Stage.Hold);
                    break;

                case Stage.Hold:
                    if (_time >= HoldLength)
                        Go(Stage.Dive);
                    break;

                case Stage.Dive:
                    if (_time >= DiveLength)
                        Finish();
                    break;

                case Stage.Fade:
                    if (_time >= FadeLength)
                        Finish();
                    break;
            }
        }

        public override void draw(SpriteBatch b)
        {
            switch (_stage)
            {
                case Stage.Lids:
                    _curtain.DrawLids(b, LidsAt(_time / LidsLength));
                    break;

                case Stage.Build:
                    if (_fallsAsleep)
                        _curtain.DrawNight(b, 1f);
                    else
                        DrawClouds(b, 1f, 1f);
                    break;

                case Stage.Clouds:
                    if (_fallsAsleep)
                        _curtain.DrawNight(b, 1f);
                    DrawClouds(b, _time / CloudsLength, 1f);
                    break;

                case Stage.Sketch:
                    DrawSheet(b, _time / SketchLength, 0f, 1f);
                    PainterHand.DrawPencil(b, _painting!, _fitOrigin, _fitScale, _time / SketchLength);
                    DrawClouds(b, 1f - _time / 620f, Fading(_time, 120f, 620f));
                    DrawHint(b, Math.Clamp((_time - 500f) / 400f, 0f, 1f));
                    break;

                case Stage.Paint:
                    DrawSheet(b, 2f, _time / PaintLength, 1f);
                    DrawCaption(b, (_time - 500f) / 1400f, 1f);
                    PainterHand.DrawBrush(b, _painting!, _fitOrigin, _fitScale, _time / PaintLength);
                    DrawHint(b, 1f);
                    break;

                case Stage.Hold:
                    DrawSheet(b, 2f, 1f, 1f);
                    DrawCaption(b, _isLong ? 1f : _time / HoldLength * 1.6f, 1f);
                    if (!_isLong)
                        DrawClouds(b, 1f - _time / 560f, Fading(_time, 60f, 560f));
                    break;

                case Stage.Dive:
                    DrawDive(b);
                    break;

                case Stage.Fade:
                    b.Draw(Game1.staminaRect, _screen, (_fallsAsleep ? DreamscapeArt.Night : PaperGrain.Cream) * (1f - _time / FadeLength));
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
            Game1.stopMusicTrack(StardewValley.GameData.MusicContext.MiniGame);
            _camera?.Dispose();
            _camera = null;
            _easel?.Dispose();
            _easel = null;
            if (_song is { IsPlaying: true } && _isSkipping)
                _song.Stop(AudioStopOptions.AsAuthored);
            _song = null;
        }

        private float LidsLength => _isLong ? 1050f : 460f;

        private float CloudsLength => _isLong ? 950f : 620f;

        private float SketchLength => 1000f;

        private float PaintLength => TouchGap * (_painting!.Touches.Length - 1) / LastTouchAt;

        private float HoldLength => _isLong ? 520f : 1100f;

        private float DiveLength => _isLong ? 1700f : 1300f;

        private float FadeLength => 300f;

        private Stage AfterClouds => _painting == null ? Stage.Fade : _isLong ? Stage.Sketch : Stage.Hold;

        private void Go(Stage stage)
        {
            // Paper is for painting: with nothing to paint, the eyes just open
            if (stage is Stage.Sketch or Stage.Hold or Stage.Paint or Stage.Dive && _easel == null)
                stage = Stage.Fade;

            _stage = stage;
            _time = 0f;
            switch (stage)
            {
                case Stage.Clouds:
                    DreamSounds.Play(DreamSounds.Clouds);
                    break;

                case Stage.Sketch:
                    _song = DreamSounds.Play(_lullaby);
                    DreamSounds.Play(DreamSounds.Pencil);
                    break;

                case Stage.Dive:
                    DreamSounds.Play(DreamSounds.Dive);
                    break;
            }
        }

        private void Skip()
        {
            if (_isSkipping || _stage == Stage.Fade)
                return;

            _isSkipping = true;
            if (_song is { IsPlaying: true })
                _song.Stop(AudioStopOptions.AsAuthored);
            if (_isBuilt && _ticksOnLand > 2)
                Go(Stage.Fade);
            else if (_stage != Stage.Build)
                Go(Stage.Build);
        }

        private void UpdateBuild()
        {
            // One picture with everything covered, and then the work
            if (_time < 40f)
                return;

            if (!_isBuilt)
            {
                if (!_build())
                {
                    _hasArrived = true;
                    Go(Stage.Fade);
                    return;
                }

                _isBuilt = true;
                DreamCurtain.HurryGameFade();
                return;
            }

            bool isStanding = _ticksOnLand > 2;
            if (_isSkipping && isStanding)
            {
                Go(Stage.Fade);
                return;
            }

            bool hasPainting = _easel != null || _task is { IsFaulted: true } || _camera is { HasFailed: true };
            if (isStanding && hasPainting && _time >= (_fallsAsleep ? 420f : 0f))
                Go(_fallsAsleep ? Stage.Clouds : AfterClouds);
            else if (_time > MaxWaitForPainting)
                Go(Stage.Fade);
        }

        /// <summary>The game fades to black between two maps. Nobody sees it, so there is no need to wait for it.</summary>
        private void HurryTheFade()
        {
            if (!_isBuilt || _findLand() == null)
                return;

            _ticksOnLand++;
            DreamCurtain.EndGameFade();
        }

        private void Photograph()
        {
            if (_easel != null || _isSkipping || _ticksOnLand < 4)
                return;

            if (_camera == null && _task == null && _findLand() is { } land)
            {
                _photographed = DreamCamera.WholeMap(land);
                _camera = new DreamCamera(land, _photographed, 0.25f, _monitor);
            }

            if (_camera is { IsReady: false, HasFailed: false })
            {
                _camera.Step();
                if (_camera.IsReady)
                    StartPainting(_camera);
            }

            if (_task is { IsCompleted: true })
            {
                if (_task.IsCompletedSuccessfully)
                {
                    _painting = _task.Result;
                    _easel = new PaintingStage(Game1.graphics.GraphicsDevice, _painting);
                    Layout();
                }
                else if (_task.Exception != null)
                {
                    _monitor.Log($"[ValleyDreams] The farm could not be painted: {_task.Exception.GetBaseException().Message}", LogLevel.Trace);
                }

                _task = _easel == null ? _task : null;
            }
        }

        private void StartPainting(DreamCamera camera)
        {
            Vector2 eye = Game1.player.getStandingPosition();
            var request = new PaintRequest
            {
                Seed = 5 + _title.Length * 13,
                Focus = new Vector2((eye.X - _photographed.X) / _photographed.Width, (eye.Y - _photographed.Y) / _photographed.Height)
            };
            Color[] pixels = camera.Pixels;
            int width = camera.Width;
            int height = camera.Height;
            _task = Task.Run(() => WatercolorFilter.Paint(pixels, width, height, request));
        }

        private void HearTheBrush()
        {
            while (_touchesHeard < _painting!.Touches.Length && _time >= _painting.Touches[_touchesHeard].At * PaintLength)
            {
                DreamSounds.Play(DreamSounds.BrushFor(_touchesHeard));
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
            _arrive();
        }

        private void Layout()
        {
            _curtain.Layout();
            _screen = _curtain.Screen;
            initialize(0, 0, _screen.Width, _screen.Height);
            PlaceClouds();

            _titleFont = DreamLettering.For(Game1.dialogueFont, _title);
            _authorFont = DreamLettering.For(Game1.smallFont, _author);
            Vector2 titleSize = _titleFont.MeasureString(_title.Length > 0 ? _title : " ");
            Vector2 authorSize = _authorFont.MeasureString(_author.Length > 0 ? _author : " ");
            float captionHeight = titleSize.Y + authorSize.Y + 6f;
            float bottomMargin = 12f;
            float centre = _screen.Width / 2f;
            float paintingBottom = _screen.Height - captionHeight - bottomMargin;
            if (_painting != null)
            {
                // The sheet has a bare border of its own, so the caption can go over the last of it
                float room = paintingBottom + 14f;
                _fitScale = Math.Min(_screen.Width * 0.94f / _painting.Width, room / _painting.Height);
                _fitOrigin = new Vector2(centre - _painting.Width * _fitScale / 2f, (room - _painting.Height * _fitScale) / 2f);
                paintingBottom = _fitOrigin.Y + _painting.Height * _fitScale - 14f * Math.Min(1f, _fitScale);
            }

            _letters = SplitLetters(_title);
            _letterSpots = new Vector2[_letters.Length];
            float x = centre - titleSize.X / 2f;
            for (int i = 0; i < _letters.Length; i++)
            {
                _letterSpots[i] = new Vector2(MathF.Round(x), MathF.Round(paintingBottom));
                x += _titleFont.MeasureString(_letters[i]).X;
            }

            // Letter by letter the title may take more room than in one go
            float drift = MathF.Round((x - centre - titleSize.X / 2f) / 2f);
            for (int i = 0; i < _letterSpots.Length; i++)
                _letterSpots[i].X -= drift;

            _authorSpot = new Vector2(MathF.Round(centre - authorSize.X / 2f), MathF.Round(paintingBottom + titleSize.Y + 2f));
            Vector2 hintSize = Game1.smallFont.MeasureString(_hint.Length > 0 ? _hint : " ");
            _hintSpot = new Vector2(MathF.Round(_screen.Width - hintSize.X - 22f), MathF.Round(_screen.Height - hintSize.Y - 12f));
        }

        private static string[] SplitLetters(string text)
        {
            var letters = new string[text.Length];
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                bool isPair = char.IsHighSurrogate(text[i]) && i + 1 < text.Length;
                letters[count++] = isPair ? text.Substring(i, 2) : text.Substring(i, 1);
                if (isPair)
                    i++;
            }

            Array.Resize(ref letters, count);
            return letters;
        }

        private void PlaceClouds()
        {
            var random = new Random(23);
            const int columns = 4;
            const float rows = CloudCount / (float)columns;
            for (int i = 0; i < CloudCount; i++)
            {
                // Each column of clouds hangs at its own height: in rows they would look like stairs
                int row = i / columns;
                int column = i % columns;
                float across = (column + 0.5f + ((row & 1) == 0 ? -0.24f : 0.24f) + ((float)random.NextDouble() - 0.5f) * 0.44f) / columns;
                float down = (row + 0.30f + 0.62f * ((column * 5 + row * 3) % 4 / 3f) + ((float)random.NextDouble() - 0.5f) * 0.40f) / rows;
                var rest = new Vector2(across * _screen.Width, down * _screen.Height);
                float side = _fallsAsleep ? (across < 0.5f ? -1f : 1f) : 1f;
                float distance = _screen.Width * (0.62f + 0.35f * (float)random.NextDouble());
                _clouds[i] = new Cloud
                {
                    Picture = DreamscapeArt.Clouds[(i * 2 + row) % DreamscapeArt.Clouds.Length],
                    Rest = rest,
                    Away = new Vector2(rest.X + side * distance, rest.Y + (_fallsAsleep ? _screen.Height * 0.12f * (row - 1.5f) : 0f)),
                    Size = _screen.Width / (float)columns * (1.35f + 1.05f * (float)random.NextDouble()),
                    Tilt = ((float)random.NextDouble() - 0.5f) * 0.16f,
                    Delay = 0.28f * (float)random.NextDouble(),
                    IsFlipped = random.Next(2) == 0
                };
            }

            // The nearest ones are in front
            Array.Sort(_clouds, (one, other) => one.Rest.Y.CompareTo(other.Rest.Y));
        }

        private static float Fading(float time, float from, float to)
        {
            return 1f - DreamCurtain.Smooth((time - from) / (to - from));
        }

        /// <summary>Heavy eyelids: they fall, open again a little, and close.</summary>
        private float LidsAt(float t)
        {
            if (!_isLong)
                return DreamCurtain.Smooth(t);
            if (t < 0.34f)
                return 0.62f * DreamCurtain.Smooth(t / 0.34f);
            if (t < 0.56f)
                return 0.62f - 0.30f * DreamCurtain.Smooth((t - 0.34f) / 0.22f);
            return 0.32f + 0.68f * DreamCurtain.Smooth((t - 0.56f) / 0.44f);
        }

        /// <param name="closed">From 0 (all away) to 1 (they cover everything).</param>
        private void DrawClouds(SpriteBatch b, float closed, float alpha)
        {
            if (alpha <= 0f)
                return;

            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            float cover = DreamCurtain.Smooth((closed - 0.58f) / 0.42f);
            b.Draw(Game1.staminaRect, _screen, Color.Lerp(CloudShade, PaperGrain.Cream, cover) * (cover * alpha));
            for (int i = 0; i < CloudCount; i++)
            {
                Cloud cloud = _clouds[i];
                Texture2D? picture = DreamscapeArt.Get(cloud.Picture);
                if (picture == null)
                    continue;

                float t = Math.Clamp((closed - cloud.Delay) / (1f - cloud.Delay), 0f, 1f);
                float arrived = 1f - (1f - t) * (1f - t) * (1f - t);
                Vector2 spot = Vector2.Lerp(cloud.Away, cloud.Rest, arrived);
                spot.Y += MathF.Sin(_curtain.Clock * 0.0013f + i) * 5f;
                float scale = cloud.Size / picture.Width;
                b.Draw(
                    picture,
                    spot,
                    null,
                    Color.White * (alpha * Math.Min(1f, t * 5f)),
                    cloud.Tilt,
                    new Vector2(picture.Width / 2f, picture.Height / 2f),
                    scale,
                    cloud.IsFlipped ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
                    0f);
            }

            b.End();
            PaintingStage.BeginNormal(b);
        }

        private void DrawSheet(SpriteBatch b, float sketched, float painted, float alpha)
        {
            _easel?.Draw(b, _screen, _fitOrigin, _fitScale, sketched, painted, alpha);
        }

        private void DrawCaption(SpriteBatch b, float written, float alpha)
        {
            if (written <= 0f)
                return;

            float pace = 1f / Math.Max(1, _letters.Length);
            for (int i = 0; i < _letters.Length; i++)
            {
                float strength = Math.Clamp((written * 0.8f - i * pace * 0.7f) * 9f, 0f, 1f) * alpha;
                if (strength > 0f)
                    b.DrawString(_titleFont, _letters[i], _letterSpots[i], new Color(84, 70, 78) * (strength * 0.92f));
            }

            float late = Math.Clamp((written - 0.62f) * 3f, 0f, 1f) * alpha;
            if (late > 0f)
                b.DrawString(_authorFont, _author, _authorSpot, new Color(128, 108, 112) * late);
        }

        private void DrawHint(SpriteBatch b, float alpha)
        {
            if (alpha > 0f)
                b.DrawString(Game1.smallFont, _hint, _hintSpot, new Color(150, 134, 130) * (alpha * 0.75f));
        }

        /// <summary>The fall into the painting: when it ends, each painted roof is exactly over its own roof.</summary>
        private void DrawDive(SpriteBatch b)
        {
            // The fall ends before the painting melts, so for a moment both are in the same place
            float t = Math.Clamp(_time / DiveLength, 0f, 1f);
            float way = Math.Min(1f, t / 0.72f);
            float fall = way * way * way * (way * (way * 6f - 15f) + 10f);
            float worldPerPixel = _photographed.Width / (float)_painting!.Width;
            float screenPerWorld = Game1.options.zoomLevel / Game1.options.uiScale;
            float endScale = worldPerPixel * screenPerWorld;
            float scale = _fitScale * MathF.Pow(endScale / _fitScale, fall);

            Vector2 eye = Game1.player.getStandingPosition();
            Vector2 inPainting = new Vector2(eye.X - _photographed.X, eye.Y - _photographed.Y) / worldPerPixel;
            Vector2 start = _fitOrigin + inPainting * _fitScale;
            Vector2 end = new Vector2(eye.X - Game1.viewport.X, eye.Y - Game1.viewport.Y) * screenPerWorld;
            Vector2 origin = Vector2.Lerp(start, end, fall) - inPainting * scale;

            _easel?.Draw(b, _screen, origin, scale, 2f, 1f, 1f - DreamCurtain.Smooth((t - 0.62f) / 0.38f));
            DrawCaption(b, 1f, 1f - DreamCurtain.Smooth(t / 0.20f));
        }
    }
}
