using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Mods;
using StardewValley.Objects;
using ValleyDreams.Models;
using ValleyDreams.UI;

namespace ValleyDreams.Services
{
    public sealed class DreamHostCompanionService
    {
        private const float FollowStopDistPx = 108f;     // ~1.7 tiles
        private const float FollowStartDistPx = 136f;    // ~2.1 tiles
        private const float TeleportCatchupPx = 704f;    // ~11 tiles
        private const float MaxMoveSpeedPx = 6.6f;
        private const float BreadcrumbStepPx = 12f;
        private const float BreadcrumbReachPx = 18f;
        private const int MaxBreadcrumbs = 60;
        private const float DirectionDominanceRatio = 1.25f;
        private const float IdleDirectionDeadzoneRatio = 1.15f;
        private const int DirectionHysteresisTicks = 6;
        private const int BubbleDurationTicks = 270;     // ~4.5s at 60 FPS

        private static readonly int[] WalkFramesDown = { 0, 1, 0, 2 };
        private static readonly int[] WalkFramesRight = { 6, 7, 6, 8 };
        private static readonly int[] WalkFramesUp = { 12, 13, 12, 14 };

        private int _lastAnimDirection = -1;
        private bool _lastAnimWalking;
        private int _pendingDirection = -1;
        private int _pendingDirectionTicks;

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Random _rng = new();
        private readonly Queue<Vector2> _breadcrumbs = new();

        private Farmer? _hostPuppet;
        private string _hostDisplayName = string.Empty;
        private string _greeting = string.Empty;
        private readonly List<string> _resolvedLines = new();

        private Vector2 _exactPosition;
        private Vector2 _lastRecordedPlayerPos;
        private Vector2 _prevPlayerPos;
        private bool _hasPlayerPosSample;
        private float _currentSpeed;
        private bool _isWalking;
        private int _facingDirection = 2;
        private int _nextLineIndex;

        private string? _activeBubbleText;
        private ulong _bubbleStartTick;
        private ulong _bubbleExpireTick;
        private ulong _nextAmbientChatTick;

        // v1.3.2 (B1): cached speech bubble wrapping & name tag measurement (zero parseText/Split/MeasureString per frame)
        private string? _cachedBubbleText;
        private string[] _cachedBubbleLines = Array.Empty<string>();
        private int _cachedBubbleLineCount;
        private int _cachedBubbleW;
        private int _cachedBubbleH;
        private int _cachedBubbleLineSpacing;
        private string? _cachedNameTagText;
        private Vector2 _cachedNameTagSize;

        public bool IsActive => _hostPuppet != null;

        public bool IsFollowing { get; private set; }

        public bool HasValleyBuddiesInstalled { get; private set; }

        public string HostDisplayName => _hostDisplayName;

        public Vector2 HostTile => _hostPuppet != null
            ? new Vector2(_hostPuppet.Position.X / Game1.tileSize, _hostPuppet.Position.Y / Game1.tileSize)
            : Vector2.Zero;

        public DreamHostCompanionService(IModHelper helper, IMonitor monitor)
        {
            _helper = helper;
            _monitor = monitor;
        }

        public void InitializeIntegrationCheck()
        {
            HasValleyBuddiesInstalled = _helper.ModRegistry.IsLoaded("Juxxan3.ValleyBuddies");
            if (HasValleyBuddiesInstalled)
                _monitor.Log("[ValleyDreams] Detected Valley Buddies (Juxxan3.ValleyBuddies); sharing archetype style for ephemeral Host Companion.", LogLevel.Info);
        }

        public void SpawnForTour(DreamFarmSnapshot snapshot, GameLocation tourLocation, Point spawnNearTile)
        {
            Clear();

            DreamHostAppearance app = snapshot.HostAppearance ?? BuildFallbackAppearance(snapshot);
            _hostDisplayName = !string.IsNullOrWhiteSpace(app.DisplayName)
                ? app.DisplayName
                : (!string.IsNullOrWhiteSpace(snapshot.AuthorName) ? snapshot.AuthorName : "Farmer");

            _resolvedLines.Clear();
            if (app.TourNiceLines != null)
            {
                foreach (string line in app.TourNiceLines)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        _resolvedLines.Add(line.Trim());
                }
            }

            string archetype = DreamHostAppearance.NormalizeArchetype(app.PersonalityArchetype);
            if (_resolvedLines.Count == 0)
            {
                _resolvedLines.Add(_helper.Translation.Get($"host.lines.{archetype}.1"));
                _resolvedLines.Add(_helper.Translation.Get($"host.lines.{archetype}.2"));
                _resolvedLines.Add(_helper.Translation.Get($"host.lines.{archetype}.3"));
            }

            Point startTile = new(Math.Max(1, spawnNearTile.X - 2), spawnNearTile.Y);
            Vector2 startPos = new(startTile.X * Game1.tileSize, startTile.Y * Game1.tileSize);

            _hostPuppet = CreateEphemeralFarmerPuppet(app, _hostDisplayName, startPos, tourLocation);
            _exactPosition = startPos;
            _currentSpeed = 0f;
            ResetBreadcrumbs();
            _facingDirection = 1; // Facing right toward arriving visitor
            _isWalking = false;
            IsFollowing = app.StartFollowingByDefault;
            _nextLineIndex = 0;

            _greeting = !string.IsNullOrWhiteSpace(app.FollowGreetingLine)
                ? app.FollowGreetingLine.Trim()
                : (!string.IsNullOrWhiteSpace(snapshot.WelcomeMessage)
                    ? snapshot.WelcomeMessage.Trim()
                    : _resolvedLines[0]);
            ScheduleNextAmbientChat();
        }

        /// <summary>v2.0.0: the owner of the farm says hello. The visitor may take some seconds to open their eyes.</summary>
        public void Greet()
        {
            if (_hostPuppet == null)
                return;

            ShowSpeechBubble(_greeting);
            ScheduleNextAmbientChat();
        }

        public void OnTourLocationChanged(GameLocation newTourLocation)
        {
            if (_hostPuppet == null || Game1.player == null)
                return;

            // v1.3.2 (M3): only relocate the host companion when actively following; if waiting, keep it in its original location.
            if (IsFollowing)
            {
                _hostPuppet.currentLocation = newTourLocation;
                PlaceBehindPlayer(newTourLocation);
                _currentSpeed = 0f;
                _isWalking = false;
                UpdateSpriteFrame();
            }
            else
            {
                // If the visitor re-entered the same ephemeral location name where the host was left waiting, rebind the fresh instance.
                if (_hostPuppet.currentLocation != null &&
                    string.Equals(_hostPuppet.currentLocation.Name, newTourLocation.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _hostPuppet.currentLocation = newTourLocation;
                }

                ResetBreadcrumbs();
            }
        }

        public void ToggleFollowFromHud()
        {
            if (_hostPuppet == null)
                return;

            IsFollowing = !IsFollowing;
            if (IsFollowing && Game1.currentLocation != null)
            {
                if (_hostPuppet.currentLocation != Game1.currentLocation)
                    PlaceBehindPlayer(Game1.currentLocation);
                else if (Vector2.Distance(_hostPuppet.Position, Game1.player.Position) > TeleportCatchupPx)
                    PlaceBehindPlayer(Game1.currentLocation);

                string msg = _helper.Translation.Get("host.status.following", new { name = _hostDisplayName });
                DreamNotice.Show(msg, HUDMessage.newQuest_type);
                ShowSpeechBubble(PickNextNiceLine());
            }
            else
            {
                _isWalking = false;
                string msg = _helper.Translation.Get("host.status.waiting", new { name = _hostDisplayName });
                DreamNotice.Show(msg, HUDMessage.newQuest_type);
            }
        }

        /// <param name="cursor">Where the cursor is on the map, to answer only when it is on the guide; null to answer for being close.</param>
        public bool TryInteractAt(Vector2 playerTile, Vector2? cursor)
        {
            if (_hostPuppet == null || Game1.currentLocation == null || _hostPuppet.currentLocation != Game1.currentLocation)
                return false;

            float distToPlayer = Vector2.Distance(playerTile, HostTile);
            Rectangle body = new((int)_hostPuppet.Position.X, (int)_hostPuppet.Position.Y - 64, 64, 128);
            bool answers = cursor.HasValue
                ? distToPlayer <= 3.2f && body.Contains(cursor.Value)
                : distToPlayer <= 2.4f;
            if (!answers)
                return false;

            if (Game1.soundBank != null && Game1.soundBank.Exists("bigSelect"))
                Game1.playSound("bigSelect");

            string title = _helper.Translation.Get("host.question.title", new { name = _hostDisplayName });
            string followText = IsFollowing
                ? _helper.Translation.Get("host.question.stay").ToString()
                : _helper.Translation.Get("host.question.follow").ToString();
            string chatText = _helper.Translation.Get("host.question.chat", new { name = _hostDisplayName });

            Response[] choices =
            {
                new("toggle_follow", followText),
                new("chat", chatText)
            };

            Game1.currentLocation.createQuestionDialogue(title, choices, (_, answerKey) =>
            {
                if (answerKey == "toggle_follow")
                {
                    ToggleFollowFromHud();
                }
                else if (answerKey == "chat")
                {
                    string line = PickNextNiceLine();
                    ShowSpeechBubble(line);
                    Game1.drawObjectDialogue($"{_hostDisplayName}: \"{line}\"");
                }
            });

            return true;
        }

        public void OnUpdateTicked(bool inAnyTourLocation)
        {
            if (!inAnyTourLocation || _hostPuppet == null || Game1.player == null)
                return;

            if (Game1.currentLocation == null)
                return;

            if (_hostPuppet.currentLocation != Game1.currentLocation)
            {
                if (IsFollowing)
                    OnTourLocationChanged(Game1.currentLocation);
                else
                    return;
            }

            if (IsFollowing && Context.IsPlayerFree && !Game1.isWarping && !Game1.fadeToBlack)
            {
                Vector2 playerPos = Game1.player.Position;
                float playerStepSpeed = _hasPlayerPosSample
                    ? Vector2.Distance(playerPos, _prevPlayerPos)
                    : 0f;
                _prevPlayerPos = playerPos;

                if (!_hasPlayerPosSample)
                {
                    _lastRecordedPlayerPos = playerPos;
                    _hasPlayerPosSample = true;
                }
                else if (Vector2.Distance(playerPos, _lastRecordedPlayerPos) >= BreadcrumbStepPx)
                {
                    _breadcrumbs.Enqueue(playerPos);
                    _lastRecordedPlayerPos = playerPos;
                    while (_breadcrumbs.Count > MaxBreadcrumbs)
                        _breadcrumbs.Dequeue();
                }

                float distToPlayer = Vector2.Distance(playerPos, _exactPosition);

                if (distToPlayer > TeleportCatchupPx)
                {
                    PlaceBehindPlayer(Game1.currentLocation);
                    _currentSpeed = 0f;
                    _isWalking = false;
                }
                else
                {
                    bool shouldMove = distToPlayer > FollowStartDistPx || (_isWalking && distToPlayer > FollowStopDistPx);

                    if (shouldMove)
                    {
                        // Trim reached waypoints while keeping a natural trail behind the visitor
                        while (_breadcrumbs.Count > 1 && Vector2.Distance(_breadcrumbs.Peek(), _exactPosition) <= BreadcrumbReachPx)
                            _breadcrumbs.Dequeue();

                        Vector2 waypoint = _breadcrumbs.Count > 0 ? _breadcrumbs.Peek() : playerPos;
                        Vector2 moveDelta = waypoint - _exactPosition;
                        float moveDist = moveDelta.Length();

                        if (moveDist < 4f && _breadcrumbs.Count > 0)
                        {
                            _breadcrumbs.Dequeue();
                            waypoint = _breadcrumbs.Count > 0 ? _breadcrumbs.Peek() : playerPos;
                            moveDelta = waypoint - _exactPosition;
                            moveDist = moveDelta.Length();
                        }

                        if (moveDist > 2f)
                        {
                            // Smoothly match player's tour-buffed pace (with gentle catch-up & progressive braking)
                            float catchupBoost = distToPlayer > 220f ? 0.85f : 0f;
                            float desiredSpeed = Math.Clamp(
                                Math.Max(playerStepSpeed, 4.2f) + catchupBoost,
                                2.8f,
                                MaxMoveSpeedPx);

                            if (distToPlayer < FollowStopDistPx + 48f)
                            {
                                float t = Math.Clamp((distToPlayer - FollowStopDistPx) / 48f, 0.28f, 1f);
                                desiredSpeed *= t;
                            }

                            _currentSpeed = MathHelper.Lerp(_currentSpeed, desiredSpeed, 0.26f);
                            float stepLen = Math.Min(_currentSpeed, moveDist);
                            Vector2 dir = moveDelta / moveDist;
                            _exactPosition += dir * stepLen;
                            _hostPuppet.Position = new Vector2(MathF.Round(_exactPosition.X), MathF.Round(_exactPosition.Y));

                            UpdateFacingWithHysteresis(moveDelta);
                            _isWalking = _currentSpeed >= 0.45f;
                        }
                        else
                        {
                            _currentSpeed = MathHelper.Lerp(_currentSpeed, 0f, 0.35f);
                            _isWalking = _currentSpeed >= 0.45f;
                        }
                    }
                    else
                    {
                        // Smooth braking to natural idle facing visitor
                        _currentSpeed = MathHelper.Lerp(_currentSpeed, 0f, 0.35f);
                        if (_currentSpeed < 0.2f)
                            _currentSpeed = 0f;

                        _isWalking = false;
                        _hostPuppet.Position = new Vector2(MathF.Round(_exactPosition.X), MathF.Round(_exactPosition.Y));
                        UpdateFacingWithHysteresis(playerPos - _exactPosition, allowImmediateIdleFace: true);
                    }
                }

                // Ambient cozy speech bubble every ~18-25s while walking together
                if (ModEntry.CurrentTick >= _nextAmbientChatTick &&
                    Game1.activeClickableMenu == null &&
                    ModEntry.CurrentTick > _bubbleExpireTick)
                {
                    ShowSpeechBubble(PickNextNiceLine());
                    ScheduleNextAmbientChat();
                }
            }
            else
            {
                _currentSpeed = MathHelper.Lerp(_currentSpeed, 0f, 0.35f);
                if (_currentSpeed < 0.2f)
                    _currentSpeed = 0f;
                _isWalking = false;
            }

            UpdateSpriteFrame();
        }

        public void OnRenderedStep(RenderedStepEventArgs e, bool photoMode)
        {
            if (e.Step != RenderSteps.World_Sorted ||
                _hostPuppet == null ||
                Game1.currentLocation == null ||
                _hostPuppet.currentLocation != Game1.currentLocation)
                return;

            SpriteBatch b = e.SpriteBatch;

            try
            {
                _hostPuppet.DrawShadow(b);
                _hostPuppet.draw(b);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Host companion draw error: {ex.Message}", LogLevel.Trace);
            }
        }

        public void OnRenderedWorld(SpriteBatch b, bool photoMode)
        {
            if (photoMode ||
                Game1.activeClickableMenu != null ||
                _hostPuppet == null ||
                Game1.currentLocation == null ||
                _hostPuppet.currentLocation != Game1.currentLocation)
                return;

            Vector2 localHead = HeadOnScreen(_hostPuppet);
            if (SpeechBubble is { IsEmpty: false } bubble)
            {
                DrawSpeechBubble(b, localHead, bubble, ComputeBubbleAlpha());
            }
            else if (Game1.player != null && Vector2.Distance(Game1.player.Tile, HostTile) <= 4.0f)
            {
                DrawNameTag(b, localHead + new Vector2(0f, 12f), _hostDisplayName);
            }
        }

        public void Clear()
        {
            _hostPuppet = null;
            _hostDisplayName = string.Empty;
            _resolvedLines.Clear();
            _breadcrumbs.Clear();
            _hasPlayerPosSample = false;
            _currentSpeed = 0f;
            _activeBubbleText = null;
            _bubbleExpireTick = 0;
            _cachedBubbleText = null;
            _cachedBubbleLines = Array.Empty<string>();
            _cachedBubbleLineCount = 0;
            _cachedNameTagText = null;
            IsFollowing = false;
            _isWalking = false;
            _lastAnimDirection = -1;
            _lastAnimWalking = false;
            _pendingDirection = -1;
            _pendingDirectionTicks = 0;
        }

        private Farmer CreateEphemeralFarmerPuppet(DreamHostAppearance app, string name, Vector2 startPos, GameLocation loc)
        {
            var sprite = new FarmerSprite(null);
            var puppet = new Farmer(sprite, startPos, 2, name, new List<Item>(), app.IsMale)
            {
                currentLocation = loc
            };

            try
            {
                puppet.changeGender(app.IsMale);
                puppet.changeSkinColor(app.SkinIndex, force: true);
                puppet.changeHairStyle(app.HairIndex);
                puppet.changeAccessory(app.AccessoryIndex);
                puppet.changeHairColor(DreamHostAppearance.ParseHexColor(app.HairColorHex, new Color(139, 69, 19)));
                puppet.changeEyeColor(DreamHostAppearance.ParseHexColor(app.EyeColorHex, new Color(74, 124, 89)));

                Color pantsColor = DreamHostAppearance.ParseHexColor(app.PantsColorHex, new Color(46, 74, 125));
                Color shirtColor = DreamHostAppearance.ParseHexColor(app.ShirtColorHex, Color.White);
                puppet.changePantsColor(pantsColor);

                if (!string.IsNullOrWhiteSpace(app.ShirtItemId) && ItemRegistry.Exists(app.ShirtItemId))
                {
                    Clothing? shirt = ItemRegistry.Create<Clothing>(app.ShirtItemId, allowNull: true);
                    if (shirt != null)
                    {
                        shirt.clothesColor.Value = shirtColor;
                        puppet.shirtItem.Value = shirt;
                    }
                }

                if (!string.IsNullOrWhiteSpace(app.PantsItemId) && ItemRegistry.Exists(app.PantsItemId))
                {
                    Clothing? pants = ItemRegistry.Create<Clothing>(app.PantsItemId, allowNull: true);
                    if (pants != null)
                    {
                        pants.clothesColor.Value = pantsColor;
                        puppet.pantsItem.Value = pants;
                    }
                }

                if (!string.IsNullOrWhiteSpace(app.HatItemId) && ItemRegistry.Exists(app.HatItemId))
                {
                    Hat? hat = ItemRegistry.Create<Hat>(app.HatItemId, allowNull: true);
                    if (hat != null)
                        puppet.hat.Value = hat;
                }

                if (!string.IsNullOrWhiteSpace(app.BootsItemId) && ItemRegistry.Exists(app.BootsItemId))
                {
                    Boots? boots = ItemRegistry.Create<Boots>(app.BootsItemId, allowNull: true);
                    if (boots != null)
                        puppet.boots.Value = boots;
                }

                puppet.FarmerRenderer.MarkSpriteDirty();
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Partial fallback styling host companion: {ex.Message}", LogLevel.Trace);
            }

            return puppet;
        }

        private void PlaceBehindPlayer(GameLocation loc)
        {
            if (_hostPuppet == null || Game1.player == null)
                return;

            Vector2 offset = Game1.player.FacingDirection switch
            {
                0 => new Vector2(0, 1.5f),
                1 => new Vector2(-1.5f, 0),
                2 => new Vector2(0, -1.5f),
                _ => new Vector2(1.5f, 0)
            };

            Vector2 candidateTile = Game1.player.Tile + offset;
            if (!loc.isTileOnMap(candidateTile))
                candidateTile = Game1.player.Tile;

            _exactPosition = candidateTile * Game1.tileSize;
            _hostPuppet.Position = new Vector2(MathF.Round(_exactPosition.X), MathF.Round(_exactPosition.Y));
            _hostPuppet.currentLocation = loc;
            ResetBreadcrumbs();
        }

        private void ResetBreadcrumbs()
        {
            _breadcrumbs.Clear();
            _pendingDirection = -1;
            _pendingDirectionTicks = 0;
            if (Game1.player != null)
            {
                _lastRecordedPlayerPos = Game1.player.Position;
                _prevPlayerPos = Game1.player.Position;
                _hasPlayerPosSample = true;
            }
            else
            {
                _hasPlayerPosSample = false;
            }
        }

        private void UpdateFacingWithHysteresis(Vector2 delta, bool allowImmediateIdleFace = false)
        {
            float absX = Math.Abs(delta.X);
            float absY = Math.Abs(delta.Y);
            if (absX < 2f && absY < 2f)
                return;

            int candidate = VectorToDirection(delta);
            if (candidate == _facingDirection)
            {
                _pendingDirection = -1;
                _pendingDirectionTicks = 0;
                return;
            }

            bool clearAxisLead = candidate is 1 or 3
                ? absX > absY * DirectionDominanceRatio
                : absY > absX * DirectionDominanceRatio;

            if (allowImmediateIdleFace)
            {
                bool outsideIdleDeadzone = absX > absY * IdleDirectionDeadzoneRatio || absY > absX * IdleDirectionDeadzoneRatio;
                if (outsideIdleDeadzone)
                {
                    _facingDirection = candidate;
                    _pendingDirection = -1;
                    _pendingDirectionTicks = 0;
                }
                return;
            }

            if (clearAxisLead)
            {
                _facingDirection = candidate;
                _pendingDirection = -1;
                _pendingDirectionTicks = 0;
                return;
            }

            if (_pendingDirection == candidate)
            {
                _pendingDirectionTicks++;
                if (_pendingDirectionTicks >= DirectionHysteresisTicks)
                {
                    _facingDirection = candidate;
                    _pendingDirection = -1;
                    _pendingDirectionTicks = 0;
                }
            }
            else
            {
                _pendingDirection = candidate;
                _pendingDirectionTicks = 1;
            }
        }

        private void UpdateSpriteFrame()
        {
            if (_hostPuppet == null)
                return;

            _hostPuppet.FacingDirection = _facingDirection;
            // Keep running=true consistently while walking so FarmerSprite.Animate* never resets stride frames mid-step
            _hostPuppet.running = _isWalking;

            if (_isWalking && Game1.currentGameTime != null)
            {
                // Never restart the FarmerSprite cycle while continuing in the same direction
                if (!_lastAnimWalking || _lastAnimDirection != _facingDirection)
                    _hostPuppet.FarmerSprite.StopAnimation();

                switch (_facingDirection)
                {
                    case 0:
                        _hostPuppet.FarmerSprite.AnimateUp(Game1.currentGameTime, 0, "");
                        break;
                    case 1:
                        _hostPuppet.FarmerSprite.AnimateRight(Game1.currentGameTime, 0, "");
                        break;
                    case 3:
                        _hostPuppet.FarmerSprite.AnimateLeft(Game1.currentGameTime, 0, "");
                        break;
                    default:
                        _hostPuppet.FarmerSprite.AnimateDown(Game1.currentGameTime, 0, "");
                        break;
                }

                _lastAnimWalking = true;
                _lastAnimDirection = _facingDirection;
                return;
            }

            int idleFrame;
            bool flip = false;
            switch (_facingDirection)
            {
                case 0:
                    idleFrame = WalkFramesUp[0];
                    break;
                case 1:
                    idleFrame = WalkFramesRight[0];
                    break;
                case 3:
                    idleFrame = WalkFramesRight[0];
                    flip = true;
                    break;
                default:
                    idleFrame = WalkFramesDown[0];
                    break;
            }

            _hostPuppet.running = false;
            _hostPuppet.Position = new Vector2(MathF.Round(_exactPosition.X), MathF.Round(_exactPosition.Y));
            if (_lastAnimWalking || _lastAnimDirection != _facingDirection)
                _hostPuppet.FarmerSprite.setCurrentSingleFrame(idleFrame, 32000, secondaryArm: false, flip: flip);
            _lastAnimWalking = false;
            _lastAnimDirection = _facingDirection;
        }

        private string PickNextNiceLine()
        {
            if (_resolvedLines.Count == 0)
                return "...";

            string line = _resolvedLines[_nextLineIndex % _resolvedLines.Count];
            _nextLineIndex++;
            return line;
        }

        private void ShowSpeechBubble(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            _activeBubbleText = text.Trim();
            _bubbleStartTick = ModEntry.CurrentTick;

            // A long welcome needs more time than a greeting. By width, not by letters: right for every language
            float readingTicks = DreamLettering.For(Game1.smallFont, _activeBubbleText).MeasureString(_activeBubbleText).X * 0.33f;
            _bubbleExpireTick = ModEntry.CurrentTick + (ulong)Math.Max(BubbleDurationTicks, readingTicks);
        }

        private float ComputeBubbleAlpha()
        {
            const float fadeInTicks = 14f;
            const float fadeOutTicks = 28f;
            float elapsed = ModEntry.CurrentTick >= _bubbleStartTick ? ModEntry.CurrentTick - _bubbleStartTick : 0f;
            float remaining = _bubbleExpireTick >= ModEntry.CurrentTick ? _bubbleExpireTick - ModEntry.CurrentTick : 0f;

            float inAlpha = Math.Clamp(elapsed / fadeInTicks, 0f, 1f);
            float outAlpha = Math.Clamp(remaining / fadeOutTicks, 0f, 1f);
            return Math.Min(inAlpha, outAlpha);
        }

        private void ScheduleNextAmbientChat()
        {
            // ~18 to 25 seconds at 60 FPS
            int ticks = _rng.Next(1080, 1500);
            _nextAmbientChatTick = ModEntry.CurrentTick + (ulong)ticks;
        }

        private static int VectorToDirection(Vector2 delta)
        {
            if (Math.Abs(delta.X) > Math.Abs(delta.Y))
                return delta.X >= 0 ? 1 : 3;
            return delta.Y >= 0 ? 2 : 0;
        }

        private static DreamHostAppearance BuildFallbackAppearance(DreamFarmSnapshot snap)
        {
            return new DreamHostAppearance
            {
                DisplayName = string.IsNullOrWhiteSpace(snap.AuthorName) ? "Farmer" : snap.AuthorName,
                IsMale = true,
                SkinIndex = 0,
                HairIndex = 4,
                AccessoryIndex = -1,
                PersonalityArchetype = "BrightSocial",
                FollowGreetingLine = snap.WelcomeMessage,
                StartFollowingByDefault = true
            };
        }

        private static Vector2 HeadOnScreen(Character host)
        {
            return Game1.GlobalToLocal(Game1.viewport, new Vector2(MathF.Round(host.Position.X) + 32f, MathF.Round(host.Position.Y) - 106f));
        }

        /// <summary>v1.4.2: the bar of the visit, in interface pixels: the words of the guide keep clear of it.</summary>
        public Rectangle HudBar { get; set; }

        /// <summary>v1.4.2: where the words of the guide are on the screen; empty while the guide is silent.</summary>
        public Rectangle SpeechBubble
        {
            get
            {
                if (_hostPuppet == null || string.IsNullOrWhiteSpace(_activeBubbleText) || ModEntry.CurrentTick > _bubbleExpireTick)
                    return Rectangle.Empty;

                LayOutBubble(_activeBubbleText);
                Vector2 head = HeadOnScreen(_hostPuppet);
                var bubble = new Rectangle((int)Math.Round(head.X - _cachedBubbleW / 2f), (int)Math.Round(head.Y - _cachedBubbleH - 12), _cachedBubbleW, _cachedBubbleH);

                // The clock and the bar are drawn over the world: at the edge of the map where the bus stops they hid the welcome
                float scale = Game1.options.uiScale / Game1.options.zoomLevel;
                int clockLeft = Game1.viewport.Width - (int)(ClockWidth * scale);
                if (bubble.Right > clockLeft && bubble.Y < (int)(ClockHeight * scale))
                    bubble.X = clockLeft - bubble.Width - 8;

                var bar = new Rectangle((int)(HudBar.X * scale), (int)(HudBar.Y * scale), (int)(HudBar.Width * scale), (int)(HudBar.Height * scale));
                if (bubble.Intersects(bar))
                    bubble.Y = bar.Bottom + 10;

                bubble.X = Math.Max(8, bubble.X);
                return bubble;
            }
        }

        private const int ClockWidth = 300, ClockHeight = 250;

        private void LayOutBubble(string text)
        {
            if (string.Equals(_cachedBubbleText, text, StringComparison.Ordinal))
                return;

            const int maxTextW = 380;
            const int maxLines = 8;
            _cachedBubbleText = text;
            _cachedBubbleLines = DreamUiTheme.WrapLines(Game1.smallFont, text, maxTextW);
            _cachedBubbleLineCount = Math.Min(_cachedBubbleLines.Length, maxLines);

            float maxLineW = 0f;
            for (int i = 0; i < _cachedBubbleLineCount; i++)
                maxLineW = Math.Max(maxLineW, DreamLettering.For(Game1.smallFont, _cachedBubbleLines[i]).MeasureString(_cachedBubbleLines[i]).X);

            _cachedBubbleLineSpacing = DreamUiTheme.LineHeight;
            _cachedBubbleW = Math.Max((int)Math.Ceiling(maxLineW) + BubblePadX * 2, 124);
            _cachedBubbleH = _cachedBubbleLineCount * _cachedBubbleLineSpacing + BubblePadY * 2;
        }

        private const int BubblePadX = 14, BubblePadY = 10;

        private void DrawSpeechBubble(SpriteBatch b, Vector2 centerTop, Rectangle bubble, float alpha)
        {
            if (alpha <= 0.02f)
                return;

            int x = bubble.X;
            int y = bubble.Y;
            int w = bubble.Width;
            int h = bubble.Height;

            // Soft drop shadow
            b.Draw(Game1.staminaRect, new Rectangle(x + 2, y + 3, w, h), Color.Black * (0.18f * alpha));
            // Crisp wood border & warm cream parchment fill
            b.Draw(Game1.staminaRect, new Rectangle(x - 2, y - 2, w + 4, h + 4), DreamUiTheme.WoodBorder * (0.94f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(x, y, w, h), DreamUiTheme.CardCream * (0.98f * alpha));

            // Stepped pixel-art triangular tail pointing toward host avatar
            int tx = Math.Clamp((int)Math.Round(centerTop.X), x + 14, x + w - 14);
            int ty = y + h;
            b.Draw(Game1.staminaRect, new Rectangle(tx - 7, ty, 14, 3), DreamUiTheme.WoodBorder * (0.94f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 5, ty, 10, 3), DreamUiTheme.CardCream * (0.98f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 5, ty + 3, 10, 3), DreamUiTheme.WoodBorder * (0.94f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 3, ty + 3, 6, 3), DreamUiTheme.CardCream * (0.98f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 3, ty + 6, 6, 3), DreamUiTheme.WoodBorder * (0.94f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 1, ty + 6, 2, 2), DreamUiTheme.CardCream * (0.98f * alpha));

            Color textColor = DreamUiTheme.InkPrimary * alpha;
            for (int i = 0; i < _cachedBubbleLineCount; i++)
            {
                DreamUiTheme.DrawCrispText(
                    b,
                    Game1.smallFont,
                    _cachedBubbleLines[i],
                    new Vector2(x + BubblePadX, y + BubblePadY + i * _cachedBubbleLineSpacing),
                    textColor);
            }
        }

        private void DrawNameTag(SpriteBatch b, Vector2 centerTop, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            if (!string.Equals(_cachedNameTagText, name, StringComparison.Ordinal))
            {
                _cachedNameTagText = name;
                _cachedNameTagSize = DreamLettering.For(Game1.smallFont, name).MeasureString(name);
            }

            Vector2 sz = _cachedNameTagSize;
            int padX = 12;
            int padY = 6;
            int w = (int)Math.Ceiling(sz.X) + padX * 2;
            int h = (int)Math.Ceiling(sz.Y) + padY * 2;
            int x = (int)Math.Round(centerTop.X - w / 2f);
            int y = (int)Math.Round(centerTop.Y - h);

            b.Draw(Game1.staminaRect, new Rectangle(x + 2, y + 2, w, h), Color.Black * 0.22f);
            b.Draw(Game1.staminaRect, new Rectangle(x - 2, y - 2, w + 4, h + 4), DreamUiTheme.WoodBorder * 0.96f);
            b.Draw(Game1.staminaRect, new Rectangle(x, y, w, h), DreamUiTheme.CardCream * 0.98f);
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, name, new Vector2(x + padX, y + padY), DreamUiTheme.InkPrimary);
        }
    }
}
