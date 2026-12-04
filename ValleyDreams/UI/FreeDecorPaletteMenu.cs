using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Menus;
using ValleyDreams.Services;

namespace ValleyDreams.UI
{
    public sealed class FreeDecorPaletteMenu : IClickableMenu
    {
        private static readonly (FreeDecorCategory Cat, string Key)[] Tabs =
        {
            (FreeDecorCategory.Books, "decor.palette.tab.books"),
            (FreeDecorCategory.Food, "decor.palette.tab.food"),
            (FreeDecorCategory.Nature, "decor.palette.tab.nature"),
            (FreeDecorCategory.Gems, "decor.palette.tab.gems"),
            (FreeDecorCategory.Home, "decor.palette.tab.home"),
            (FreeDecorCategory.All, "decor.palette.tab.all")
        };

        private readonly IModHelper _helper;
        private readonly FreeDecorCatalog _catalog;
        private readonly FreeDecorService _decorService;

        private FreeDecorCategory _activeCategory = FreeDecorCategory.Books;
        private readonly TextBox _searchBox;
        private string _lastQuery = string.Empty;

        private readonly List<FreeDecorCatalogItem> _filtered = new();
        private readonly List<(FreeDecorCatalogItem Item, Rectangle Bounds)> _cells = new();
        private readonly List<(FreeDecorCategory Cat, Rectangle Bounds)> _tabBounds = new();

        private Rectangle _countBadgeBounds;
        private Rectangle _footerInfoBounds;
        private Rectangle _prevPageBounds;
        private Rectangle _nextPageBounds;

        private int _cols = 10;
        private int _rows = 5;
        private int _currentPage;
        private FreeDecorCatalogItem? _hoveredItem;

        public FreeDecorPaletteMenu(IModHelper helper, FreeDecorCatalog catalog, FreeDecorService decorService)
            : base(0, 0, 980, 660, showUpperRightCloseButton: true)
        {
            _helper = helper;
            _catalog = catalog;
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

            RefreshFilter();
            RebuildLayout();
        }

        private int ItemsPerPage => Math.Max(1, _cols * _rows);

        private int TotalPages => Math.Max(1, (int)Math.Ceiling(_filtered.Count / (double)ItemsPerPage));

        protected override void cleanupBeforeExit()
        {
            _searchBox.Selected = false;
            if (Game1.keyboardDispatcher != null && Game1.keyboardDispatcher.Subscriber == _searchBox)
                Game1.keyboardDispatcher.Subscriber = null;

            base.cleanupBeforeExit();
        }

        private void RefreshFilter()
        {
            _filtered.Clear();
            string q = (_searchBox.Text ?? string.Empty).Trim();

            IReadOnlyList<FreeDecorCatalogItem> source = !string.IsNullOrEmpty(q)
                ? _catalog.GetItems(FreeDecorCategory.All)
                : _catalog.GetItems(_activeCategory);

            foreach (FreeDecorCatalogItem item in source)
            {
                if (!string.IsNullOrEmpty(q))
                {
                    bool match =
                        item.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        item.InternalName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        item.QualifiedItemId.Contains(q, StringComparison.OrdinalIgnoreCase);

                    if (!match)
                        continue;
                }

                _filtered.Add(item);
            }

            _currentPage = Math.Clamp(_currentPage, 0, TotalPages - 1);
        }

        private void RebuildLayout()
        {
            int vw = Game1.uiViewport.Width;
            int vh = Game1.uiViewport.Height;

            int desiredW = Math.Clamp(vw - 96, 820, 1060);
            int desiredH = Math.Clamp(vh - 96, 560, 700);
            width = Math.Min(Math.Max(620, vw - 24), desiredW);
            height = Math.Min(Math.Max(480, vh - 24), desiredH);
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

            int innerX = xPositionOnScreen + 28;
            int innerW = width - 56;

            // 6 evenly spaced category tabs
            _tabBounds.Clear();
            int tabY = yPositionOnScreen + 54;
            int tabGap = 8;
            int tabW = (innerW - tabGap * (Tabs.Length - 1)) / Tabs.Length;
            for (int i = 0; i < Tabs.Length; i++)
            {
                _tabBounds.Add((
                    Tabs[i].Cat,
                    new Rectangle(innerX + i * (tabW + tabGap), tabY, tabW, 40)));
            }

            // Wide search box + item count badge on right
            int searchY = tabY + 50;
            int countW = 148;
            _searchBox.X = innerX;
            _searchBox.Y = searchY;
            _searchBox.Width = Math.Max(180, innerW - countW - 10);
            _countBadgeBounds = new Rectangle(_searchBox.X + _searchBox.Width + 10, searchY + 4, countW, 40);

            // Live info footer bar + pagination at bottom (dynamically measured to avoid clipping)
            int footerH = 64;
            int footerY = yPositionOnScreen + height - footerH - 18;
            string prevLabel = _helper.Translation.Get("album.prev").ToString();
            string nextLabel = _helper.Translation.Get("album.next").ToString();
            int prevBtnW = Math.Max(104, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, prevLabel, hasIcon: true, height: 38, horizontalPad: 22));
            int nextBtnW = Math.Max(104, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, nextLabel, hasIcon: true, height: 38, horizontalPad: 22));
            int pageTextW = (int)Math.Ceiling(Game1.smallFont.MeasureString("99 / 99").X) + 20;
            int pageControlsW = prevBtnW + pageTextW + nextBtnW;
            _footerInfoBounds = new Rectangle(innerX, footerY, Math.Max(200, innerW - pageControlsW - 14), footerH);

            int pageAreaX = _footerInfoBounds.Right + 14;
            int pageY = footerY + (footerH - 38) / 2;
            _prevPageBounds = new Rectangle(pageAreaX, pageY, prevBtnW, 38);
            _nextPageBounds = new Rectangle(innerX + innerW - nextBtnW, pageY, nextBtnW, 38);

            RebuildCells();
        }

        private void RebuildCells()
        {
            _cells.Clear();

            int gridX = xPositionOnScreen + 28;
            int gridY = _searchBox.Y + 56;
            int gridW = width - 56;
            int gridH = _footerInfoBounds.Y - gridY - 12;

            const int cellSize = 68;
            const int gap = 10;

            _cols = Math.Max(4, (gridW + gap) / (cellSize + gap));
            _rows = Math.Max(2, (gridH + gap) / (cellSize + gap));
            _currentPage = Math.Clamp(_currentPage, 0, TotalPages - 1);

            int start = _currentPage * ItemsPerPage;
            int count = Math.Min(ItemsPerPage, _filtered.Count - start);

            int usedW = _cols * cellSize + (_cols - 1) * gap;
            int offsetX = gridX + (gridW - usedW) / 2;

            for (int i = 0; i < count; i++)
            {
                int col = i % _cols;
                int row = i / _cols;
                _cells.Add((
                    _filtered[start + i],
                    new Rectangle(offsetX + col * (cellSize + gap), gridY + row * (cellSize + gap), cellSize, cellSize)));
            }
        }

        public override void update(GameTime time)
        {
            base.update(time);
            string q = _searchBox.Text ?? string.Empty;
            if (!string.Equals(q, _lastQuery, StringComparison.Ordinal))
            {
                _lastQuery = q;
                _currentPage = 0;
                RefreshFilter();
                RebuildCells();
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
                RebuildCells();
                PlaySafeSound("shwip");
            }
            else if (direction > 0 && _currentPage > 0)
            {
                _currentPage--;
                RebuildCells();
                PlaySafeSound("shwip");
            }
        }

        public override void performHoverAction(int x, int y)
        {
            base.performHoverAction(x, y);
            _hoveredItem = null;

            foreach (var (item, rect) in _cells)
            {
                if (rect.Contains(x, y))
                {
                    _hoveredItem = item;
                    return;
                }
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

            foreach (var (cat, rect) in _tabBounds)
            {
                if (rect.Contains(x, y))
                {
                    _activeCategory = cat;
                    _currentPage = 0;
                    RefreshFilter();
                    RebuildCells();
                    PlaySafeSound("smallSelect");
                    return;
                }
            }

            if (TotalPages > 1)
            {
                if (_prevPageBounds.Contains(x, y) && _currentPage > 0)
                {
                    _currentPage--;
                    RebuildCells();
                    PlaySafeSound("shwip");
                    return;
                }

                if (_nextPageBounds.Contains(x, y) && _currentPage < TotalPages - 1)
                {
                    _currentPage++;
                    RebuildCells();
                    PlaySafeSound("shwip");
                    return;
                }
            }

            foreach (var (item, rect) in _cells)
            {
                if (rect.Contains(x, y))
                {
                    _decorService.SelectedQualifiedItemId = item.QualifiedItemId;
                    PlaySafeSound("coin");
                    exitThisMenu(playSound: false);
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

            if (key == Keys.Escape || key == Keys.Tab)
            {
                exitThisMenu();
                return;
            }

            if (TotalPages > 1)
            {
                if (key == Keys.Left && _currentPage > 0)
                {
                    _currentPage--;
                    RebuildCells();
                    PlaySafeSound("shwip");
                }
                else if (key == Keys.Right && _currentPage < TotalPages - 1)
                {
                    _currentPage++;
                    RebuildCells();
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

            string title = _helper.Translation.Get("decor.palette.title");
            Vector2 tsz = Game1.dialogueFont.MeasureString(title);
            Utility.drawTextWithShadow(
                b,
                title,
                Game1.dialogueFont,
                new Vector2(xPositionOnScreen + (width - tsz.X) / 2f, yPositionOnScreen + 8),
                DreamUiTheme.InkPrimary);

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);

            for (int i = 0; i < _tabBounds.Count; i++)
            {
                var (cat, rect) = _tabBounds[i];
                DreamUiTheme.DrawStyledButton(
                    b, rect, _helper.Translation.Get(Tabs[i].Key), Game1.smallFont,
                    ButtonStyle.Tab, rect.Contains(mx, my), isSelected: cat == _activeCategory, textScale: 1f);
            }

            _searchBox.Draw(b, drawShadow: false);
            if (string.IsNullOrEmpty(_searchBox.Text) && !_searchBox.Selected)
            {
                DreamUiTheme.DrawEllipsisText(
                    b, Game1.smallFont, _helper.Translation.Get("decor.palette.search"),
                    new Vector2(_searchBox.X + 12, _searchBox.Y + 10),
                    _searchBox.Width - 24, DreamUiTheme.InkSecondary, scale: 1f);
            }

            // Results counter badge (crisp 1.0f)
            DreamUiTheme.DrawPanelBox(b, _countBadgeBounds, DreamUiTheme.CardCream, DreamUiTheme.WoodBorderSoft, borderThickness: 2, withShadow: false);
            string countText = _helper.Translation.Get("decor.palette.count", new { count = _filtered.Count });
            Vector2 csz = Game1.smallFont.MeasureString(countText);
            DreamUiTheme.DrawCrispText(
                b, Game1.smallFont, countText,
                new Vector2(_countBadgeBounds.X + (_countBadgeBounds.Width - csz.X) / 2f, _countBadgeBounds.Y + (_countBadgeBounds.Height - csz.Y) / 2f),
                DreamUiTheme.InkPrimary);

            if (_cells.Count == 0)
            {
                string empty = _helper.Translation.Get("decor.palette.empty");
                Vector2 esz = Game1.dialogueFont.MeasureString(empty);
                Utility.drawTextWithShadow(b, empty, Game1.dialogueFont, new Vector2(xPositionOnScreen + (width - esz.X) / 2f, yPositionOnScreen + height / 2f - 16), DreamUiTheme.InkSecondary);
            }
            else
            {
                foreach (var (item, rect) in _cells)
                {
                    bool selected = string.Equals(item.QualifiedItemId, _decorService.SelectedQualifiedItemId, StringComparison.OrdinalIgnoreCase);
                    bool hovered = rect.Contains(mx, my);

                    Color border = selected || hovered ? DreamUiTheme.GoldAccent : DreamUiTheme.WoodBorderSoft;
                    Color bg = selected ? new Color(255, 245, 196) : (hovered ? Color.White : DreamUiTheme.CardCream);

                    DreamUiTheme.DrawPanelBox(b, rect, bg, border, borderThickness: (selected || hovered) ? 3 : 2, withShadow: false);

                    ParsedItemData data = ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId);
                    Texture2D? tex = data?.GetTexture();
                    if (data != null && !data.IsErrorItem && tex != null && !tex.IsDisposed)
                    {
                        // Centered crisp 48x48 (3x native 16x16 sprite scale)
                        b.Draw(tex, new Rectangle(rect.X + (rect.Width - 48) / 2, rect.Y + (rect.Height - 48) / 2, 48, 48), data.GetSourceRect(), Color.White);
                    }
                }
            }

            // Live info footer panel (hovered item, or currently selected item)
            DrawFooterInfoPanel(b);

            // Pagination (native pixel arrows, zero broken < / > glyphs)
            DreamUiTheme.DrawStyledButton(
                b, _prevPageBounds, _helper.Translation.Get("album.prev"),
                Game1.smallFont, ButtonStyle.Neutral, _currentPage > 0 && _prevPageBounds.Contains(mx, my),
                isDisabled: _currentPage <= 0, icon: DreamIconKind.ArrowLeft, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _nextPageBounds, _helper.Translation.Get("album.next"),
                Game1.smallFont, ButtonStyle.Neutral, _currentPage < TotalPages - 1 && _nextPageBounds.Contains(mx, my),
                isDisabled: _currentPage >= TotalPages - 1, icon: DreamIconKind.ArrowRight, textScale: 1f, iconOnRight: true);

            string pageText = $"{_currentPage + 1} / {TotalPages}";
            Vector2 psz = Game1.smallFont.MeasureString(pageText);
            int midX = (_prevPageBounds.Right + _nextPageBounds.Left) / 2;
            DreamUiTheme.DrawCrispText(
                b, Game1.smallFont, pageText,
                new Vector2(midX - psz.X / 2f, _prevPageBounds.Y + (_prevPageBounds.Height - psz.Y) / 2f),
                DreamUiTheme.InkPrimary);

            base.draw(b);

            if (_hoveredItem != null)
                DreamUiTheme.DrawTooltipBox(b, _hoveredItem.DisplayName, GetCategoryLabel(_hoveredItem.PrimaryCategory));

            drawMouse(b);
        }

        private void DrawFooterInfoPanel(SpriteBatch b)
        {
            DreamUiTheme.DrawPanelBox(b, _footerInfoBounds, DreamUiTheme.CardCream, DreamUiTheme.WoodBorder, borderThickness: 2, withShadow: false);

            FreeDecorCatalogItem? focusItem = _hoveredItem;
            string qid = focusItem?.QualifiedItemId ?? _decorService.SelectedQualifiedItemId;
            ParsedItemData data = ItemRegistry.GetDataOrErrorItem(qid);
            Texture2D? tex = data?.GetTexture();

            var iconRect = new Rectangle(_footerInfoBounds.X + 10, _footerInfoBounds.Y + 8, 48, 48);
            DreamUiTheme.DrawPanelBox(b, iconRect, DreamUiTheme.ParchmentSecondary, DreamUiTheme.WoodBorderSoft, borderThickness: 1, withShadow: false);
            if (data != null && !data.IsErrorItem && tex != null && !tex.IsDisposed)
                b.Draw(tex, new Rectangle(iconRect.X + 3, iconRect.Y + 3, 42, 42), data.GetSourceRect(), Color.White);

            int textX = iconRect.Right + 14;
            int maxW = Math.Max(80, _footerInfoBounds.Right - textX - 12);
            string name = focusItem?.DisplayName ?? data?.DisplayName ?? qid;
            string sub = focusItem != null
                ? GetCategoryLabel(focusItem.PrimaryCategory)
                : $"{_helper.Translation.Get("decor.palette.selected_hint")} · {GetCategoryLabel(_activeCategory)}";

            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, name, new Vector2(textX, _footerInfoBounds.Y + 6), maxW, DreamUiTheme.InkPrimary, scale: 1f);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, sub, new Vector2(textX, _footerInfoBounds.Y + 34), maxW, DreamUiTheme.InkSecondary, scale: 1f);
        }

        private string GetCategoryLabel(FreeDecorCategory cat)
        {
            foreach (var (c, key) in Tabs)
            {
                if (c == cat)
                    return _helper.Translation.Get(key);
            }

            return _helper.Translation.Get("decor.palette.tab.all");
        }

        private static void PlaySafeSound(string cue)
        {
            if (Game1.soundBank != null && Game1.soundBank.Exists(cue))
                Game1.playSound(cue);
        }
    }
}
