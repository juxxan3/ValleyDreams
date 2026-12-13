using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Menus;
using ValleyDreams.Models;
using ValleyDreams.Services;

namespace ValleyDreams.UI
{
    public sealed class FreeDecorInspectorMenu : IClickableMenu
    {
        private readonly IModHelper _helper;
        private readonly FreeDecorService _decorService;
        private readonly TextBox _searchBox;
        private string _lastQuery = string.Empty;

        private readonly List<FreeDecorPlacement> _filtered = new();
        private readonly List<RowLayout> _rows = new();

        private Rectangle _prevPageBounds;
        private Rectangle _nextPageBounds;
        private int _rowsPerPage = 7;
        private int _currentPage;

        // v1.3.2 (B12): precomputed labels & positions (zero MeasureString / Translation.Get in draw)
        private string _cachedTitle = string.Empty;
        private Vector2 _cachedTitlePos;
        private string _cachedSearchPlaceholder = string.Empty;
        private string _cachedEmptyText = string.Empty;
        private Vector2 _cachedEmptyPos;
        private string _cachedLocateLabel = string.Empty;
        private string _cachedDeleteLabel = string.Empty;
        private string _cachedPrevLabel = string.Empty;
        private string _cachedNextLabel = string.Empty;
        private string _cachedPageText = string.Empty;
        private Vector2 _cachedPagePos;

        private sealed class RowLayout
        {
            public FreeDecorPlacement Placement { get; init; } = null!;
            public string DisplayName { get; init; } = string.Empty;
            public bool IsGround { get; init; }
            public string LayerLabel { get; init; } = string.Empty;
            public Rectangle LayerBadgeRect { get; init; }
            public Vector2 LayerLabelPos { get; init; }
            public string CoordsText { get; init; } = string.Empty;
            public Rectangle RowBounds { get; init; }
            public Rectangle LocateBtnBounds { get; init; }
            public Rectangle DeleteBtnBounds { get; init; }
        }

        public FreeDecorInspectorMenu(IModHelper helper, FreeDecorService decorService)
            : base(0, 0, 760, 600, showUpperRightCloseButton: true)
        {
            _helper = helper;
            _decorService = decorService;

            Texture2D? tbTex = null;
            try
            {
                tbTex = Game1.content.Load<Texture2D>("LooseSprites\\textBox");
            }
            catch
            {
                // Fallback safely
            }

            _searchBox = new TextBox(tbTex, null, Game1.smallFont, DreamUiTheme.InkPrimary)
            {
                limitWidth = false,
                textLimit = 40,
                Width = 360
            };

            RefreshList();
            RebuildLayout();
        }

        private int TotalPages => Math.Max(1, (int)Math.Ceiling(_filtered.Count / (double)Math.Max(1, _rowsPerPage)));

        protected override void cleanupBeforeExit()
        {
            _searchBox.Selected = false;
            if (Game1.keyboardDispatcher != null && Game1.keyboardDispatcher.Subscriber == _searchBox)
                Game1.keyboardDispatcher.Subscriber = null;

            base.cleanupBeforeExit();
        }

        private void RefreshList()
        {
            _filtered.Clear();
            string q = (_searchBox.Text ?? string.Empty).Trim();

            foreach (FreeDecorPlacement p in _decorService.EnumeratePlayerPlacements(Game1.currentLocation))
            {
                ParsedItemData data = ItemRegistry.GetDataOrErrorItem(p.QualifiedItemId);
                string displayName = data?.DisplayName ?? p.QualifiedItemId;

                if (!string.IsNullOrEmpty(q))
                {
                    bool match =
                        displayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        p.QualifiedItemId.Contains(q, StringComparison.OrdinalIgnoreCase);

                    if (!match)
                        continue;
                }

                _filtered.Add(p);
            }

            _currentPage = Math.Clamp(_currentPage, 0, TotalPages - 1);
        }

        private void RebuildLayout()
        {
            int vw = Game1.uiViewport.Width;
            int vh = Game1.uiViewport.Height;

            int desiredW = Math.Clamp(vw - 96, 700, 820);
            int desiredH = Math.Clamp(vh - 96, 540, 640);
            width = Math.Min(Math.Max(580, vw - 24), desiredW);
            height = Math.Min(Math.Max(460, vh - 24), desiredH);
            xPositionOnScreen = (vw - width) / 2;
            yPositionOnScreen = (vh - height) / 2;

            if (upperRightCloseButton != null)
            {
                upperRightCloseButton.bounds = new Rectangle(
                    xPositionOnScreen + width - 20,
                    yPositionOnScreen - 16,
                    48,
                    48);
            }

            _searchBox.X = xPositionOnScreen + 28;
            _searchBox.Y = yPositionOnScreen + 58;
            _searchBox.Width = width - 56;

            int pageY = yPositionOnScreen + height - 54;
            _cachedPrevLabel = _helper.Translation.Get("album.prev").ToString();
            _cachedNextLabel = _helper.Translation.Get("album.next").ToString();
            string pageSample = _helper.Translation.Get("album.page", new { current = 99, total = 99 }).ToString();
            int prevBtnW = Math.Max(110, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _cachedPrevLabel, hasIcon: true, height: 38, horizontalPad: 24));
            int nextBtnW = Math.Max(110, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _cachedNextLabel, hasIcon: true, height: 38, horizontalPad: 24));
            int centerGap = Math.Max(130, (int)Math.Ceiling(Game1.smallFont.MeasureString(pageSample).X) + 32);
            int totalPageW = prevBtnW + centerGap + nextBtnW;
            int pageStartX = xPositionOnScreen + (width - totalPageW) / 2;
            _prevPageBounds = new Rectangle(pageStartX, pageY, prevBtnW, 38);
            _nextPageBounds = new Rectangle(pageStartX + prevBtnW + centerGap, pageY, nextBtnW, 38);

            _cachedSearchPlaceholder = _helper.Translation.Get("decor.inspector.search").ToString();
            _cachedEmptyText = _helper.Translation.Get("decor.inspector.empty").ToString();
            Vector2 esz = Game1.dialogueFont.MeasureString(_cachedEmptyText);
            _cachedEmptyPos = new Vector2(xPositionOnScreen + (width - esz.X) / 2f, yPositionOnScreen + height / 2f - 16);
            _cachedLocateLabel = _helper.Translation.Get("decor.inspector.locate").ToString();
            _cachedDeleteLabel = _helper.Translation.Get("decor.inspector.delete").ToString();

            RebuildRows();
        }

        private void RebuildRows()
        {
            _rows.Clear();

            int listX = xPositionOnScreen + 28;
            int listY = _searchBox.Y + 58;
            int listW = width - 56;
            int listH = _prevPageBounds.Y - listY - 12;

            const int rowH = 68;
            const int gap = 7;

            _rowsPerPage = Math.Max(3, (listH + gap) / (rowH + gap));
            _currentPage = Math.Clamp(_currentPage, 0, TotalPages - 1);

            int start = _currentPage * _rowsPerPage;
            int count = Math.Min(_rowsPerPage, _filtered.Count - start);

            string groundLabel = _helper.Translation.Get("decor.inspector.layer_ground").ToString();
            string tabletopLabel = _helper.Translation.Get("decor.inspector.layer_tabletop").ToString();
            Vector2 groundSz = Game1.smallFont.MeasureString(groundLabel);
            Vector2 tabletopSz = Game1.smallFont.MeasureString(tabletopLabel);

            for (int i = 0; i < count; i++)
            {
                FreeDecorPlacement p = _filtered[start + i];
                ParsedItemData data = ItemRegistry.GetDataOrErrorItem(p.QualifiedItemId);
                string name = data?.DisplayName ?? p.QualifiedItemId;

                int y = listY + i * (rowH + gap);
                var rowRect = new Rectangle(listX, y, listW, rowH);
                int delW = 128;
                int locW = 138;
                var delRect = new Rectangle(rowRect.Right - 10 - delW, y + 10, delW, rowH - 20);
                var locRect = new Rectangle(delRect.X - 10 - locW, y + 10, locW, rowH - 20);

                bool isGround = string.Equals(p.LayerMode, "ground", StringComparison.OrdinalIgnoreCase);
                string layerLabel = isGround ? groundLabel : tabletopLabel;
                Vector2 lsz = isGround ? groundSz : tabletopSz;
                int infoX = rowRect.X + 8 + 38 + 12;
                int badgeW = (int)Math.Ceiling(lsz.X) + 16;
                var badgeRect = new Rectangle(infoX, rowRect.Y + 34, badgeW, 28);
                var labelPos = new Vector2(badgeRect.X + 8, badgeRect.Y + (badgeRect.Height - lsz.Y) / 2f);
                int tileX = (int)Math.Round(p.WorldX / Game1.tileSize);
                int tileY = (int)Math.Round(p.WorldY / Game1.tileSize);

                _rows.Add(new RowLayout
                {
                    Placement = p,
                    DisplayName = name,
                    IsGround = isGround,
                    LayerLabel = layerLabel,
                    LayerBadgeRect = badgeRect,
                    LayerLabelPos = labelPos,
                    CoordsText = $"({tileX}, {tileY}) - {p.Scale:0.##}x",
                    RowBounds = rowRect,
                    LocateBtnBounds = locRect,
                    DeleteBtnBounds = delRect
                });
            }

            _cachedTitle = _helper.Translation.Get("decor.inspector.title", new { count = _filtered.Count }).ToString();
            Vector2 tsz = Game1.dialogueFont.MeasureString(_cachedTitle);
            _cachedTitlePos = new Vector2(xPositionOnScreen + (width - tsz.X) / 2f, yPositionOnScreen + 8);

            _cachedPageText = _helper.Translation.Get("album.page", new { current = _currentPage + 1, total = TotalPages }).ToString();
            Vector2 psz = Game1.smallFont.MeasureString(_cachedPageText);
            int midX = (_prevPageBounds.Right + _nextPageBounds.Left) / 2;
            _cachedPagePos = new Vector2(midX - psz.X / 2f, _prevPageBounds.Y + (_prevPageBounds.Height - psz.Y) / 2f);
        }

        public override void update(GameTime time)
        {
            base.update(time);
            string q = _searchBox.Text ?? string.Empty;
            if (!string.Equals(q, _lastQuery, StringComparison.Ordinal))
            {
                _lastQuery = q;
                _currentPage = 0;
                RefreshList();
                RebuildRows();
            }
        }

        public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
        {
            base.gameWindowSizeChanged(oldBounds, newBounds);
            RebuildLayout();
        }

        public override void receiveScrollWheelAction(int direction)
        {
            base.receiveScrollWheelAction(direction);
            if (TotalPages <= 1)
                return;

            if (direction < 0 && _currentPage < TotalPages - 1)
            {
                _currentPage++;
                RebuildRows();
                PlaySafeSound("shwip");
            }
            else if (direction > 0 && _currentPage > 0)
            {
                _currentPage--;
                RebuildRows();
                PlaySafeSound("shwip");
            }
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            base.receiveLeftClick(x, y, playSound);

            Rectangle searchRect = new(_searchBox.X, _searchBox.Y, _searchBox.Width, 48);
            if (searchRect.Contains(x, y))
            {
                _searchBox.SelectMe();
                return;
            }
            else if (_searchBox.Selected)
            {
                _searchBox.Selected = false;
                if (Game1.keyboardDispatcher?.Subscriber == _searchBox)
                    Game1.keyboardDispatcher.Subscriber = null;
            }

            if (TotalPages > 1)
            {
                if (_prevPageBounds.Contains(x, y) && _currentPage > 0)
                {
                    _currentPage--;
                    RebuildRows();
                    PlaySafeSound("shwip");
                    return;
                }

                if (_nextPageBounds.Contains(x, y) && _currentPage < TotalPages - 1)
                {
                    _currentPage++;
                    RebuildRows();
                    PlaySafeSound("shwip");
                    return;
                }
            }

            foreach (RowLayout row in _rows)
            {
                if (row.LocateBtnBounds.Contains(x, y))
                {
                    _decorService.HighlightPlacementForLocator(row.Placement.Id);
                    PlaySafeSound("coin");
                    string toast = _helper.Translation.Get("decor.inspector.located_toast", new { name = row.DisplayName });
                    Game1.addHUDMessage(new HUDMessage(toast, HUDMessage.newQuest_type));
                    exitThisMenu(playSound: false);
                    return;
                }

                if (row.DeleteBtnBounds.Contains(x, y))
                {
                    if (_decorService.RemovePlacementById(row.Placement.Id))
                    {
                        RefreshList();
                        RebuildRows();
                    }
                    return;
                }
            }
        }

        public override void receiveKeyPress(Keys key)
        {
            if (_searchBox.Selected)
            {
                if (key == Keys.Escape)
                {
                    _searchBox.Selected = false;
                    if (Game1.keyboardDispatcher?.Subscriber == _searchBox)
                        Game1.keyboardDispatcher.Subscriber = null;
                }
                return;
            }

            if (key == Keys.Escape || key == Keys.L)
            {
                exitThisMenu();
                return;
            }

            if (TotalPages > 1)
            {
                if (key == Keys.Left && _currentPage > 0)
                {
                    _currentPage--;
                    RebuildRows();
                    PlaySafeSound("shwip");
                }
                else if (key == Keys.Right && _currentPage < TotalPages - 1)
                {
                    _currentPage++;
                    RebuildRows();
                    PlaySafeSound("shwip");
                }
            }
        }

        public override void receiveGamePadButton(Buttons b)
        {
            if (b == Buttons.B)
                exitThisMenu();
        }

        public override void draw(SpriteBatch b)
        {
            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.64f);

            IClickableMenu.drawTextureBox(
                b,
                Game1.menuTexture,
                new Rectangle(0, 256, 60, 60),
                xPositionOnScreen,
                yPositionOnScreen,
                width,
                height,
                Color.White,
                1f,
                drawShadow: true);

            Utility.drawTextWithShadow(
                b,
                _cachedTitle,
                Game1.dialogueFont,
                _cachedTitlePos,
                DreamUiTheme.InkPrimary);

            _searchBox.Draw(b, drawShadow: false);
            if (string.IsNullOrEmpty(_searchBox.Text) && !_searchBox.Selected)
            {
                DreamUiTheme.DrawEllipsisText(
                    b, Game1.smallFont, _cachedSearchPlaceholder,
                    new Vector2(_searchBox.X + 12, _searchBox.Y + 10),
                    _searchBox.Width - 24, DreamUiTheme.InkSecondary, scale: 1f);
            }

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);

            if (_rows.Count == 0)
            {
                Utility.drawTextWithShadow(b, _cachedEmptyText, Game1.dialogueFont, _cachedEmptyPos, DreamUiTheme.InkSecondary);
            }
            else
            {
                foreach (RowLayout row in _rows)
                {
                    Rectangle r = row.RowBounds;
                    bool rowHovered = r.Contains(mx, my);
                    DreamUiTheme.DrawPanelBox(
                        b, r,
                        rowHovered ? Color.White : DreamUiTheme.CardCream,
                        rowHovered ? DreamUiTheme.GoldAccent : DreamUiTheme.WoodBorderSoft,
                        borderThickness: 2,
                        withShadow: false);

                    var iconSlot = new Rectangle(r.X + 8, r.Y + 8, 38, 38);
                    b.Draw(Game1.staminaRect, iconSlot, DreamUiTheme.ParchmentSecondary);
                    ParsedItemData data = ItemRegistry.GetDataOrErrorItem(row.Placement.QualifiedItemId);
                    Texture2D? tex = data?.GetTexture();
                    if (data != null && !data.IsErrorItem && tex != null && !tex.IsDisposed)
                        b.Draw(tex, new Rectangle(iconSlot.X + 3, iconSlot.Y + 3, 32, 32), data.GetSourceRect(), Color.White);

                    int infoX = iconSlot.Right + 12;
                    int maxInfoW = Math.Max(120, row.LocateBtnBounds.X - infoX - 10);

                    DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, row.DisplayName, new Vector2(infoX, r.Y + 5), maxInfoW, DreamUiTheme.InkPrimary, scale: 1f);

                    b.Draw(Game1.staminaRect, row.LayerBadgeRect, row.IsGround ? DreamUiTheme.GreenAction : new Color(184, 118, 36));
                    DreamUiTheme.DrawCrispText(b, Game1.smallFont, row.LayerLabel, row.LayerLabelPos, Color.White, darkShadowForLightText: true);

                    DreamUiTheme.DrawEllipsisText(
                        b, Game1.smallFont, row.CoordsText,
                        new Vector2(row.LayerBadgeRect.Right + 10, r.Y + 35),
                        Math.Max(60, row.LocateBtnBounds.X - row.LayerBadgeRect.Right - 16),
                        DreamUiTheme.InkSecondary, scale: 1f);

                    DreamUiTheme.DrawStyledButton(
                        b, row.LocateBtnBounds, _cachedLocateLabel, Game1.smallFont, ButtonStyle.Primary,
                        row.LocateBtnBounds.Contains(mx, my), icon: DreamIconKind.Target, textScale: 1f);

                    DreamUiTheme.DrawStyledButton(
                        b, row.DeleteBtnBounds, _cachedDeleteLabel, Game1.smallFont, ButtonStyle.Danger,
                        row.DeleteBtnBounds.Contains(mx, my), icon: DreamIconKind.Trash, textScale: 1f);
                }
            }

            DreamUiTheme.DrawStyledButton(
                b, _prevPageBounds, _cachedPrevLabel,
                Game1.smallFont, ButtonStyle.Neutral, _currentPage > 0 && _prevPageBounds.Contains(mx, my),
                isDisabled: _currentPage <= 0, icon: DreamIconKind.ArrowLeft, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _nextPageBounds, _cachedNextLabel,
                Game1.smallFont, ButtonStyle.Neutral, _currentPage < TotalPages - 1 && _nextPageBounds.Contains(mx, my),
                isDisabled: _currentPage >= TotalPages - 1, icon: DreamIconKind.ArrowRight, textScale: 1f, iconOnRight: true);

            DreamUiTheme.DrawCrispText(b, Game1.smallFont, _cachedPageText, _cachedPagePos, DreamUiTheme.InkPrimary);

            base.draw(b);
            drawMouse(b);
        }

        private static void PlaySafeSound(string cue)
        {
            if (Game1.soundBank != null && Game1.soundBank.Exists(cue))
                Game1.playSound(cue);
        }
    }
}
