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
        private const float FollowStopDistPx = 116f;   // ~1.8 tiles
        private const float FollowStartDistPx = 152f;  // ~2.4 tiles
        private const float TeleportCatchupPx = 704f;  // ~11 tiles
        private const float MoveSpeedPx = 4.3f;
        private const int BubbleDurationTicks = 270;   // ~4.5s at 60 FPS

        private static readonly int[] WalkFramesDown = { 0, 1, 0, 2 };
        private static readonly int[] WalkFramesRight = { 6, 7, 6, 8 };
        private static readonly int[] WalkFramesUp = { 12, 13, 12, 14 };

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Random _rng = new();

        private Farmer? _hostPuppet;
        private DreamHostAppearance? _appearance;
        private string _hostDisplayName = string.Empty;
        private readonly List<string> _resolvedLines = new();

        private bool _isWalking;
        private int _facingDirection = 2;
        private int _nextLineIndex;

        private string? _activeBubbleText;
        private ulong _bubbleStartTick;
        private ulong _bubbleExpireTick;
        private ulong _nextAmbientChatTick;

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
            _appearance = app;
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
            _facingDirection = 1; // Facing right toward arriving visitor
            _isWalking = false;
            IsFollowing = app.StartFollowingByDefault;
            _nextLineIndex = 0;

            string greeting = !string.IsNullOrWhiteSpace(app.FollowGreetingLine)
                ? app.FollowGreetingLine.Trim()
                : (!string.IsNullOrWhiteSpace(snapshot.WelcomeMessage)
                    ? snapshot.WelcomeMessage.Trim()
                    : _resolvedLines[0]);

            ShowSpeechBubble(greeting);
            ScheduleNextAmbientChat();
        }

        public void OnTourLocationChanged(GameLocation newTourLocation)
        {
            if (_hostPuppet == null || Game1.player == null)
                return;

            _hostPuppet.currentLocation = newTourLocation;

            if (IsFollowing)
            {
                PlaceBehindPlayer(newTourLocation);
                _isWalking = false;
                UpdateSpriteFrame();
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
                Game1.addHUDMessage(new HUDMessage(msg, HUDMessage.newQuest_type));
                ShowSpeechBubble(PickNextNiceLine());
            }
            else
            {
                _isWalking = false;
                string msg = _helper.Translation.Get("host.status.waiting", new { name = _hostDisplayName });
                Game1.addHUDMessage(new HUDMessage(msg, HUDMessage.newQuest_type));
            }
        }

        public bool TryInteractAt(Vector2 playerTile, Vector2 cursorTile)
        {
            if (_hostPuppet == null || Game1.currentLocation == null || _hostPuppet.currentLocation != Game1.currentLocation)
                return false;

            Vector2 hostTile = HostTile;
            float distToPlayer = Vector2.Distance(playerTile, hostTile);
            bool cursorNearHost = Vector2.Distance(cursorTile, hostTile) <= 1.8f;

            if (distToPlayer > 2.4f && !(cursorNearHost && distToPlayer <= 3.2f))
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
                Vector2 target = Game1.player.Position;
                Vector2 delta = target - _hostPuppet.Position;
                float dist = delta.Length();

                if (dist > TeleportCatchupPx)
                {
                    PlaceBehindPlayer(Game1.currentLocation);
                    _isWalking = false;
                }
                else if (dist > FollowStartDistPx || (_isWalking && dist > FollowStopDistPx))
                {
                    _isWalking = true;
                    Vector2 step = Vector2.Normalize(delta) * MoveSpeedPx;
                    _hostPuppet.Position += step;
                    _facingDirection = VectorToDirection(delta);
                }
                else
                {
                    _isWalking = false;
                    _facingDirection = VectorToDirection(delta);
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
                return;
            }

            if (photoMode || Game1.activeClickableMenu != null)
                return;

            Vector2 localHead = Game1.GlobalToLocal(
                Game1.viewport,
                new Vector2(_hostPuppet.Position.X + 32f, _hostPuppet.Position.Y - 96f));

            if (!string.IsNullOrWhiteSpace(_activeBubbleText) && ModEntry.CurrentTick <= _bubbleExpireTick)
            {
                float alpha = ComputeBubbleAlpha();
                DrawSpeechBubble(b, localHead, _activeBubbleText!, alpha);
            }
            else if (Game1.player != null && Vector2.Distance(Game1.player.Tile, HostTile) <= 3.5f)
            {
                DrawNameTag(b, localHead + new Vector2(0f, 18f), _hostDisplayName);
            }
        }

        public void Clear()
        {
            _hostPuppet = null;
            _appearance = null;
            _hostDisplayName = string.Empty;
            _resolvedLines.Clear();
            _activeBubbleText = null;
            _bubbleExpireTick = 0;
            IsFollowing = false;
            _isWalking = false;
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

            _hostPuppet.Position = candidateTile * Game1.tileSize;
            _hostPuppet.currentLocation = loc;
        }

        private void UpdateSpriteFrame()
        {
            if (_hostPuppet == null)
                return;

            _hostPuppet.FacingDirection = _facingDirection;
            int step = _isWalking ? (int)((ModEntry.CurrentTick / 8) % 4) : 0;

            int frame;
            bool flip = false;
            switch (_facingDirection)
            {
                case 0: // Up
                    frame = WalkFramesUp[step];
                    break;
                case 1: // Right
                    frame = WalkFramesRight[step];
                    break;
                case 3: // Left
                    frame = WalkFramesRight[step];
                    flip = true;
                    break;
                default: // Down
                    frame = WalkFramesDown[step];
                    break;
            }

            _hostPuppet.FarmerSprite.setCurrentSingleFrame(frame, 32000, secondaryArm: false, flip: flip);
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
            _bubbleExpireTick = ModEntry.CurrentTick + BubbleDurationTicks;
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

        private static void DrawSpeechBubble(SpriteBatch b, Vector2 centerTop, string rawText, float alpha)
        {
            if (alpha <= 0.02f)
                return;

            const float sc = 0.80f;
            const int maxTextW = 248;
            string wrapped = Game1.parseText(rawText, Game1.smallFont, (int)(maxTextW / sc));
            string[] lines = wrapped.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            int lineCount = Math.Min(lines.Length, 4);

            float maxLineW = 0f;
            for (int i = 0; i < lineCount; i++)
                maxLineW = Math.Max(maxLineW, Game1.smallFont.MeasureString(lines[i]).X * sc);

            int padX = 14;
            int padY = 9;
            int w = Math.Clamp((int)Math.Ceiling(maxLineW) + padX * 2, 110, maxTextW + padX * 2);
            int h = (int)Math.Ceiling(lineCount * Game1.smallFont.LineSpacing * sc) + padY * 2;
            int x = (int)(centerTop.X - w / 2f);
            int y = (int)(centerTop.Y - h - 12);

            // Soft drop shadow
            b.Draw(Game1.staminaRect, new Rectangle(x + 2, y + 3, w, h), Color.Black * (0.18f * alpha));
            // Crisp wood border & warm cream parchment fill
            b.Draw(Game1.staminaRect, new Rectangle(x - 2, y - 2, w + 4, h + 4), DreamUiTheme.WoodBorder * (0.94f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(x, y, w, h), DreamUiTheme.CardCream * (0.97f * alpha));

            // Stepped pixel-art triangular tail pointing toward host avatar
            int tx = (int)centerTop.X;
            int ty = y + h;
            b.Draw(Game1.staminaRect, new Rectangle(tx - 7, ty, 14, 3), DreamUiTheme.WoodBorder * (0.94f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 5, ty, 10, 3), DreamUiTheme.CardCream * (0.97f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 5, ty + 3, 10, 3), DreamUiTheme.WoodBorder * (0.94f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 3, ty + 3, 6, 3), DreamUiTheme.CardCream * (0.97f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 3, ty + 6, 6, 3), DreamUiTheme.WoodBorder * (0.94f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(tx - 1, ty + 6, 2, 2), DreamUiTheme.CardCream * (0.97f * alpha));

            DreamUiTheme.DrawWrappedText(
                b,
                Game1.smallFont,
                rawText,
                new Rectangle(x + padX, y + padY, w - padX * 2, h - padY * 2 + 4),
                DreamUiTheme.InkPrimary * alpha,
                maxLines: 4,
                scale: sc);
        }

        private static void DrawNameTag(SpriteBatch b, Vector2 centerTop, string name)
        {
            const float sc = 0.76f;
            Vector2 sz = Game1.smallFont.MeasureString(name) * sc;
            int padX = 8;
            int padY = 4;
            int w = (int)sz.X + padX * 2;
            int h = (int)sz.Y + padY * 2;
            int x = (int)(centerTop.X - w / 2f);
            int y = (int)(centerTop.Y - h);

            b.Draw(Game1.staminaRect, new Rectangle(x - 1, y - 1, w + 2, h + 2), new Color(36, 114, 120) * 0.90f);
            b.Draw(Game1.staminaRect, new Rectangle(x, y, w, h), new Color(252, 244, 218) * 0.94f);
            b.DrawString(Game1.smallFont, name, new Vector2(x + padX, y + padY), new Color(56, 34, 18), 0f, Vector2.Zero, sc, SpriteEffects.None, 0f);
        }
    }
}
