using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Buildings;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Menus;
using ValleyDreams.Models;
using ValleyDreams.Services;

namespace ValleyDreams.UI
{
    /// <summary>
    /// Ghost Blueprint Bill of Materials and progress (v1.3.0 Part 2). Mouse, wheel, keyboard, gamepad and touch.
    /// Every rectangle, string and icon is computed in RebuildLayout(); draw() only reads them.
    /// </summary>
    public sealed class BlueprintMaterialsMenu : IClickableMenu
    {
        private const int MenuW = 920;
        private const int MenuH = 680;
        private const int Pad = 24;
        private const int TabH = 40;
        private const int ActionH = 44;
        private const int Gap = 6;
        private const int TabCount = 8;
        private const int ActionCount = 5;
        private const int TabBaseId = 7100;
        private const int ArrowUpId = 7200;
        private const int ArrowDownId = 7201;
        private const int ActionBaseId = 7300;

        /// <summary>Two lines, name and kind: Korean ones are taller.</summary>
        private static int RowH => DreamUiTheme.LineHeight * 2 + 4;

        private sealed class RowView
        {
            public Texture2D? Icon;
            public Rectangle IconSource;
            public Rectangle IconDest;
            public bool IconMissing;
            public string Name = string.Empty;
            public string Detail = string.Empty;
            public string Placed = string.Empty;
            public string Bag = string.Empty;
            public Color StatusColor;
            public Color AccentColor;
            public int NameOffsetX;
            public int PlacedOffsetX;
            public int BagOffsetX;
        }

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly DreamBlueprintService _service;
        private readonly DreamBlueprintRenderer _renderer;

        private readonly List<RowView> _rows = new();
        private readonly ClickableComponent[] _tabs = new ClickableComponent[TabCount];
        private readonly string[] _tabLabels = new string[TabCount];
        private readonly Vector2[] _tabLabelPos = new Vector2[TabCount];
        private readonly ClickableComponent[] _actions = new ClickableComponent[ActionCount];
        private readonly string[] _actionLabels = new string[ActionCount];
        private readonly Vector2[] _actionLabelPos = new Vector2[ActionCount];
        private readonly bool[] _actionDisabled = new bool[ActionCount];
        private ClickableComponent _arrowUp = null!;
        private ClickableComponent _arrowDown = null!;

        private int _activeTab;
        private int _layoutVersion = -1;
        private Rectangle _panel;
        private Rectangle _backdropRect;
        private Rectangle _listArea;
        private Rectangle _progressTrack;
        private Rectangle _progressFill;
        private Rectangle _scrollTrack;
        private string _titleText = string.Empty;
        private Vector2 _titlePos;
        private string _progressText = string.Empty;
        private Vector2 _progressPos;
        private string _mapText = string.Empty;
        private Vector2 _mapPos;
        private Color _mapColor;
        private string _emptyText = string.Empty;
        private Vector2 _emptyPos;
        private Vector2 _arrowUpPos;
        private Vector2 _arrowDownPos;

        private float _scroll;
        private float _scrollTarget;
        private float _maxScroll;

        // Scratch structs reused by draw (never allocated per frame)
        private Rectangle _r;
        private Vector2 _v;

        public BlueprintMaterialsMenu(IModHelper helper, IMonitor monitor, DreamBlueprintService service, DreamBlueprintRenderer renderer)
            : base(0, 0, MenuW, MenuH, showUpperRightCloseButton: true)
        {
            _helper = helper;
            _monitor = monitor;
            _service = service;
            _renderer = renderer;
            RebuildLayout();

            if (Game1.options.SnappyMenus)
                snapToDefaultClickableComponent();
        }

        // ==================================================================
        // Layout
        // ==================================================================

        private void RebuildLayout()
        {
            _layoutVersion = _service.CacheVersion;
            SpriteFont font = Game1.smallFont;
            int menuW = Math.Min(MenuW, Game1.uiViewport.Width - 32);
            int menuH = Math.Min(MenuH, Game1.uiViewport.Height - 32);
            width = menuW;
            height = menuH;
            xPositionOnScreen = (Game1.uiViewport.Width - menuW) / 2;
            yPositionOnScreen = (Game1.uiViewport.Height - menuH) / 2;
            _backdropRect = new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height);
            _panel = new Rectangle(xPositionOnScreen, yPositionOnScreen, menuW, menuH);
            upperRightCloseButton = new ClickableTextureComponent(
                new Rectangle(_panel.Right - 52, _panel.Y - 8, 48, 48),
                Game1.mouseCursors,
                new Rectangle(337, 494, 12, 12),
                4f)
            {
                myID = upperRightCloseButton_ID,
                downNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                leftNeighborID = ClickableComponent.SNAP_AUTOMATIC
            };

            BlueprintProgressSummary s = _service.Summary;
            int lineH = DreamUiTheme.LineHeight;
            int x = _panel.X + Pad;
            int y = _panel.Y + Pad;
            int innerW = menuW - Pad * 2;

            // Header
            _titleText = DreamUiTheme.TrimEllipsis(font, T("blueprint.menu.title", new { code = _service.DreamCode, farm = _service.FarmName }), innerW - 60);
            _titlePos = new Vector2(x, y);
            y += lineH + 8;

            _progressText = T("blueprint.menu.progress", new { placed = s.PlacedItems, total = s.TotalItems, percent = s.CompletionPercent.ToString("0") });
            int progressW = (int)Math.Ceiling(font.MeasureString(_progressText).X);
            _progressTrack = new Rectangle(x, y + 4, Math.Max(80, innerW - progressW - 16), 18);
            float fraction = s.TotalItems > 0 ? Math.Clamp(s.PlacedItems / (float)s.TotalItems, 0f, 1f) : 0f;
            _progressFill = new Rectangle(_progressTrack.X, _progressTrack.Y, (int)(_progressTrack.Width * fraction), _progressTrack.Height);
            _progressPos = new Vector2(_progressTrack.Right + 12, y);
            y += lineH + 6;

            _mapText = T(_service.SameFarmType ? "blueprint.menu.map_same" : "blueprint.menu.map_interiors");
            _mapColor = _service.SameFarmType ? DreamUiTheme.GreenAction : DreamUiTheme.AmberGold;
            _mapPos = new Vector2(x, y);
            y += lineH + 10;

            // Tabs: each as wide as its name asks for, in two rows at least so that a finger does not miss them
            List<MaterialRequirementEntry> materials = s.Materials;
            var tabWidths = new int[TabCount];
            for (int i = 0; i < TabCount; i++)
            {
                _tabLabels[i] = T("blueprint.tab." + TabKey(i), new { count = CountForTab(materials, i) });
                tabWidths[i] = DreamUiTheme.MeasureButtonWidth(font, _tabLabels[i], hasIcon: false, height: TabH, horizontalPad: 20);
            }

            int[] tabRows = RowLayout.Split(tabWidths, Gap, innerW, minRows: 2, maxRows: 3) ?? new[] { 3, 6, TabCount };
            Rectangle[] tabPlaces = RowLayout.Place(tabWidths, tabRows, Gap, innerW, TabH, Gap);
            for (int i = 0; i < TabCount; i++)
            {
                tabPlaces[i].Offset(x, y);
                _tabs[i] = Snapping(tabPlaces[i], "tab" + i, TabBaseId + i);
                _tabLabelPos[i] = Centered(font, _tabLabels[i], tabPlaces[i]);
            }

            y += tabRows.Length * (TabH + Gap) + 6;

            // Actions (bottom)
            _actionLabels[0] = T("blueprint.menu.btn_opacity", new { percent = (int)Math.Round(_service.Opacity * 100f) });
            _actionLabels[1] = T("blueprint.menu.btn_copy_materials");
            _actionLabels[2] = T("blueprint.menu.btn_copy_mods");
            _actionLabels[3] = T(_service.IsVisible ? "blueprint.hud.btn_hide" : "blueprint.hud.btn_show");
            _actionLabels[4] = T("blueprint.menu.btn_remove");
            _actionDisabled[2] = s.MissingModItems <= 0 && !HasMissingMods(_service.LastReport);

            var actionWidths = new int[ActionCount];
            for (int i = 0; i < ActionCount; i++)
                actionWidths[i] = DreamUiTheme.MeasureButtonWidth(font, _actionLabels[i], hasIcon: false, height: ActionH, horizontalPad: 20);

            int[] actionRows = RowLayout.Split(actionWidths, Gap, innerW, minRows: 1, maxRows: 2) ?? new[] { 2, ActionCount };
            Rectangle[] actionPlaces = RowLayout.Place(actionWidths, actionRows, Gap, innerW, ActionH, Gap);
            int actionsY = _panel.Bottom - Pad - actionRows.Length * (ActionH + Gap) + Gap;
            for (int i = 0; i < ActionCount; i++)
            {
                actionPlaces[i].Offset(x, actionsY);
                _actions[i] = Snapping(actionPlaces[i], "action" + i, ActionBaseId + i);
                _actionLabelPos[i] = Centered(font, _actionLabels[i], actionPlaces[i]);
            }

            // List + scroll arrows
            int listBottom = actionsY - 12;
            _listArea = new Rectangle(x, y, innerW - 52, Math.Max(RowH, listBottom - y));
            _scrollTrack = new Rectangle(_listArea.Right + 18, _listArea.Y + 48, 12, Math.Max(10, _listArea.Height - 96));
            _arrowUp = Snapping(new Rectangle(_listArea.Right + 6, _listArea.Y, 44, 44), "up", ArrowUpId);
            _arrowDown = Snapping(new Rectangle(_listArea.Right + 6, _listArea.Bottom - 44, 44, 44), "down", ArrowDownId);
            _arrowUpPos = new Vector2(_arrowUp.bounds.X + 2, _arrowUp.bounds.Y + 2);
            _arrowDownPos = new Vector2(_arrowDown.bounds.X + 2, _arrowDown.bounds.Y + 2);

            BuildRows(materials);
            _maxScroll = Math.Max(0, _rows.Count * RowH - _listArea.Height);
            _scrollTarget = Math.Clamp(_scrollTarget, 0, _maxScroll);
            _scroll = Math.Clamp(_scroll, 0, _maxScroll);

            _emptyText = T(_activeTab == 1 && s.TotalItems > 0 ? "blueprint.menu.all_done" : "blueprint.menu.empty");
            Vector2 esz = font.MeasureString(_emptyText);
            _emptyPos = new Vector2(_listArea.X + (_listArea.Width - (int)esz.X) / 2, _listArea.Y + 40);

            populateClickableComponentList();
        }

        /// <summary>A button that a gamepad reaches from whatever stands beside it, however many rows there are.</summary>
        private static ClickableComponent Snapping(Rectangle bounds, string name, int id) => new(bounds, name)
        {
            myID = id,
            leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
            rightNeighborID = ClickableComponent.SNAP_AUTOMATIC,
            upNeighborID = ClickableComponent.SNAP_AUTOMATIC,
            downNeighborID = ClickableComponent.SNAP_AUTOMATIC
        };

        private static Vector2 Centered(SpriteFont font, string text, Rectangle rect)
        {
            Vector2 size = font.MeasureString(text);
            return new Vector2(rect.X + (rect.Width - (int)size.X) / 2, rect.Y + (rect.Height - (int)size.Y) / 2 + DreamUiTheme.TextDrop);
        }

        private void BuildRows(List<MaterialRequirementEntry> materials)
        {
            const int nameX = 56;
            _rows.Clear();
            SpriteFont font = Game1.smallFont;

            // Both amounts keep their column from the first row to the last, and the names take all the rest
            int placedW = 0;
            int bagW = 0;
            foreach (MaterialRequirementEntry m in materials)
            {
                if (!MatchesTab(m, _activeTab))
                    continue;

                placedW = Math.Max(placedW, (int)Math.Ceiling(font.MeasureString(PlacedText(m)).X));
                bagW = Math.Max(bagW, (int)Math.Ceiling(font.MeasureString(BagText(m)).X));
            }

            int bagRight = _listArea.Width - 14;
            int placedRight = bagRight - bagW - 24;
            int nameMaxW = placedRight - placedW - 16 - nameX;

            foreach (MaterialRequirementEntry m in materials)
            {
                if (!MatchesTab(m, _activeTab))
                    continue;

                var row = new RowView();
                ResolveIcon(m, row);

                row.Name = DreamUiTheme.TrimEllipsis(font, string.IsNullOrWhiteSpace(m.DisplayName) ? m.QualifiedItemId : m.DisplayName, nameMaxW);
                string category = T("copy.category." + m.Category);
                row.Detail = m.IsMissingModItem
                    ? MissingModText(font, m.SourceModId, bagRight - nameX)
                    : DreamUiTheme.TrimEllipsis(font, category, nameMaxW);
                row.Placed = PlacedText(m);
                row.Bag = BagText(m);

                bool complete = m.PlacedCount >= m.RequiredCount;
                bool enoughInBag = !complete && m.InInventoryCount >= m.PendingCount && m.PendingCount > 0;
                if (m.IsMissingModItem)
                {
                    row.StatusColor = DreamUiTheme.RedAlert;
                    row.AccentColor = DreamUiTheme.AmberGold;
                }
                else if (complete || enoughInBag)
                {
                    row.StatusColor = DreamUiTheme.GreenAction;
                    row.AccentColor = DreamUiTheme.GreenAction;
                }
                else
                {
                    row.StatusColor = DreamUiTheme.InkSecondary;
                    row.AccentColor = DreamUiTheme.WoodBorderSoft;
                }

                row.NameOffsetX = nameX;
                row.BagOffsetX = bagRight - (int)Math.Ceiling(font.MeasureString(row.Bag).X);
                row.PlacedOffsetX = placedRight - (int)Math.Ceiling(font.MeasureString(row.Placed).X);
                _rows.Add(row);
            }
        }

        private string MissingModText(SpriteFont font, string? modId, int maxW)
        {
            string id = string.IsNullOrWhiteSpace(modId) ? "?" : modId;
            string text = T("blueprint.row.missing_mod", new { mod = id });
            int authorEnd = id.IndexOf('.');
            if (authorEnd > 0 && font.MeasureString(text).X > maxW)
                text = T("blueprint.row.missing_mod", new { mod = id[(authorEnd + 1)..] }); // "Author.ModName": the name says more
            return DreamUiTheme.TrimEllipsis(font, text, maxW);
        }

        private string PlacedText(MaterialRequirementEntry m) => T("blueprint.row.placed", new { placed = m.PlacedCount, total = m.RequiredCount });

        private string BagText(MaterialRequirementEntry m) => T("blueprint.row.bag", new { count = m.InInventoryCount });

        private void ResolveIcon(MaterialRequirementEntry m, RowView row)
        {
            try
            {
                if (m.Category == MaterialCategories.Building)
                {
                    string type = m.QualifiedItemId.StartsWith(DreamFarmCopyPrecheckService.BuildingIdPrefix, StringComparison.Ordinal)
                        ? m.QualifiedItemId.Substring(DreamFarmCopyPrecheckService.BuildingIdPrefix.Length)
                        : m.QualifiedItemId;
                    if (Game1.buildingData != null && Game1.buildingData.TryGetValue(type, out BuildingData? data) && data != null && !string.IsNullOrWhiteSpace(data.Texture))
                    {
                        Texture2D tex = Game1.content.Load<Texture2D>(data.Texture);
                        Rectangle src = data.SourceRect.IsEmpty ? tex.Bounds : data.SourceRect;
                        SetIcon(row, tex, src);
                        return;
                    }
                }
                else if (!m.IsMissingModItem && ItemRegistry.Exists(m.QualifiedItemId))
                {
                    ParsedItemData data = ItemRegistry.GetDataOrErrorItem(m.QualifiedItemId);
                    Texture2D? tex = data.GetTexture();
                    if (tex != null && !data.IsErrorItem)
                    {
                        SetIcon(row, tex, data.GetSourceRect());
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Materials icon unavailable for '{m.QualifiedItemId}': {ex.Message}", LogLevel.Trace);
            }

            row.IconMissing = true;
            row.IconDest = new Rectangle(8, (RowH - 32) / 2, 32, 32);
        }

        private static void SetIcon(RowView row, Texture2D tex, Rectangle src)
        {
            row.Icon = tex;
            row.IconSource = src;
            // Fit into 32x32 keeping the aspect ratio (positions relative to the row)
            float scale = Math.Min(32f / Math.Max(1, src.Width), 32f / Math.Max(1, src.Height));
            int w = Math.Max(1, (int)(src.Width * scale));
            int h = Math.Max(1, (int)(src.Height * scale));
            row.IconDest = new Rectangle(8 + (32 - w) / 2, (RowH - h) / 2, w, h);
        }

        private static bool HasMissingMods(FarmCopyPrecheckReport? report)
        {
            if (report == null)
                return false;
            if (report.MissingModItemCount > 0)
                return true;

            foreach (ModCompatibilityEntry mod in report.ModsReport)
            {
                if (!mod.IsInstalled)
                    return true;
            }

            return false;
        }

        private static string TabKey(int tab) => tab switch
        {
            0 => "all",
            1 => "pending",
            2 => "buildings",
            3 => "flooring",
            4 => "decor",
            5 => "freedecor",
            6 => "interiors",
            _ => "missing"
        };

        private static bool MatchesTab(MaterialRequirementEntry m, int tab) => tab switch
        {
            0 => true,
            1 => m.PendingCount > 0,
            2 => m.Category == MaterialCategories.Building,
            3 => m.Category == MaterialCategories.Flooring,
            4 => m.Category == MaterialCategories.Furniture || m.Category == MaterialCategories.Craftable || m.Category == MaterialCategories.Tree,
            5 => m.Category == MaterialCategories.FreeDecor,
            6 => m.InteriorRequiredCount > 0 || m.Category == MaterialCategories.WallpaperFloor,
            _ => m.IsMissingModItem
        };

        private static int CountForTab(List<MaterialRequirementEntry> materials, int tab)
        {
            int count = 0;
            foreach (MaterialRequirementEntry m in materials)
            {
                if (MatchesTab(m, tab))
                    count++;
            }

            return count;
        }

        // ==================================================================
        // Gamepad
        // ==================================================================

        public override void populateClickableComponentList()
        {
            allClickableComponents = new List<ClickableComponent>(TabCount + ActionCount + 3);
            for (int i = 0; i < TabCount; i++)
            {
                if (_tabs[i] != null)
                    allClickableComponents.Add(_tabs[i]);
            }

            if (_arrowUp != null)
                allClickableComponents.Add(_arrowUp);
            if (_arrowDown != null)
                allClickableComponents.Add(_arrowDown);
            for (int i = 0; i < ActionCount; i++)
            {
                if (_actions[i] != null)
                    allClickableComponents.Add(_actions[i]);
            }

            if (upperRightCloseButton != null)
                allClickableComponents.Add(upperRightCloseButton);
        }

        public override void snapToDefaultClickableComponent()
        {
            currentlySnappedComponent = getComponentWithID(TabBaseId + _activeTab);
            snapCursorToCurrentSnappedComponent();
        }

        public override void receiveGamePadButton(Buttons b)
        {
            base.receiveGamePadButton(b);
            switch (b)
            {
                case Buttons.LeftShoulder:
                    SelectTab((_activeTab + TabCount - 1) % TabCount);
                    break;
                case Buttons.RightShoulder:
                    SelectTab((_activeTab + 1) % TabCount);
                    break;
                case Buttons.LeftTrigger:
                    ScrollBy(-RowH * 4);
                    break;
                case Buttons.RightTrigger:
                    ScrollBy(RowH * 4);
                    break;
            }
        }

        // ==================================================================
        // Input
        // ==================================================================

        public override void receiveScrollWheelAction(int direction)
        {
            base.receiveScrollWheelAction(direction);
            ScrollBy(direction > 0 ? -RowH * 2 : RowH * 2);
        }

        public override void receiveKeyPress(Keys key)
        {
            if (key == Keys.Escape)
            {
                exitThisMenu();
                return;
            }

            if (key == Keys.PageDown)
            {
                ScrollBy(_listArea.Height);
                return;
            }

            if (key == Keys.PageUp)
            {
                ScrollBy(-_listArea.Height);
                return;
            }

            base.receiveKeyPress(key);
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
            {
                exitThisMenu();
                return;
            }

            for (int i = 0; i < TabCount; i++)
            {
                if (_tabs[i].containsPoint(x, y))
                {
                    SelectTab(i);
                    return;
                }
            }

            if (_arrowUp.containsPoint(x, y))
            {
                ScrollBy(-RowH * 3);
                Game1.playSound("shwip");
                return;
            }

            if (_arrowDown.containsPoint(x, y))
            {
                ScrollBy(RowH * 3);
                Game1.playSound("shwip");
                return;
            }

            for (int i = 0; i < ActionCount; i++)
            {
                if (_actions[i].containsPoint(x, y))
                {
                    RunAction(i);
                    return;
                }
            }
        }

        private void SelectTab(int tab)
        {
            if (tab == _activeTab)
                return;

            _activeTab = tab;
            _scroll = 0;
            _scrollTarget = 0;
            Game1.playSound("smallSelect");
            RebuildLayout();
        }

        private void ScrollBy(float delta)
        {
            _scrollTarget = Math.Clamp(_scrollTarget + delta, 0, _maxScroll);
        }

        private void RunAction(int index)
        {
            if (_actionDisabled[index])
            {
                Game1.playSound("cancel");
                return;
            }

            Game1.playSound("smallSelect");
            switch (index)
            {
                case 0:
                    _service.CycleOpacity();
                    break;
                case 1:
                    CopyToClipboard(_service.BuildMaterialsClipboardText(), "blueprint.menu.copied_materials");
                    break;
                case 2:
                    CopyToClipboard(_service.BuildMissingModsClipboardText(), "blueprint.menu.copied_mods");
                    break;
                case 3:
                    _service.ToggleVisibility();
                    break;
                case 4:
                    _renderer.AskRemoveBlueprint();
                    return;
            }

            RebuildLayout();
        }

        private void CopyToClipboard(string text, string successKey)
        {
            bool ok = false;
            try
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    ok = DeviceClipboard.SetText(text);
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Clipboard unavailable on this platform: {ex.Message}", LogLevel.Debug);
            }

            if (!ok)
                _monitor.Log(text, LogLevel.Info);

            DreamNotice.Show(T(ok ? successKey : "blueprint.menu.copy_failed"), ok ? HUDMessage.newQuest_type : HUDMessage.error_type);
        }

        public override void update(GameTime time)
        {
            base.update(time);

            if (_layoutVersion != _service.CacheVersion)
            {
                if (!_service.IsActive)
                {
                    exitThisMenu(playSound: false);
                    return;
                }

                RebuildLayout();
            }

            // Smooth scroll easing
            float diff = _scrollTarget - _scroll;
            _scroll = Math.Abs(diff) < 0.5f ? _scrollTarget : _scroll + diff * 0.25f;
        }

        public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds)
        {
            base.gameWindowSizeChanged(oldBounds, newBounds);
            RebuildLayout();
        }

        // ==================================================================
        // Draw (reads precomputed data only)
        // ==================================================================

        public override void draw(SpriteBatch b)
        {
            b.Draw(Game1.fadeToBlackRect, _backdropRect, Color.Black * 0.55f);

            _r = _panel;
            _r.Inflate(5, 5);
            b.Draw(Game1.staminaRect, _r, DreamUiTheme.WoodBorder);
            b.Draw(Game1.staminaRect, _panel, DreamUiTheme.ParchmentMain);

            SpriteFont font = Game1.smallFont;
            b.DrawString(font, _titleText, _titlePos, DreamUiTheme.InkPrimary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            b.Draw(Game1.staminaRect, _progressTrack, DreamUiTheme.ParchmentSecondary);
            if (_progressFill.Width > 0)
                b.Draw(Game1.staminaRect, _progressFill, DreamUiTheme.GreenAction);
            b.DrawString(font, _progressText, _progressPos, DreamUiTheme.InkSecondary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            b.DrawString(font, _mapText, _mapPos, _mapColor, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);

            for (int i = 0; i < TabCount; i++)
            {
                Rectangle tr = _tabs[i].bounds;
                bool selected = i == _activeTab;
                bool hover = tr.Contains(mx, my);
                b.Draw(Game1.staminaRect, tr, selected ? DreamUiTheme.TealAction : (hover ? DreamUiTheme.CardCream : DreamUiTheme.ParchmentSecondary));
                _r = tr;
                _r.Y = tr.Bottom - 3;
                _r.Height = 3;
                b.Draw(Game1.staminaRect, _r, selected ? DreamUiTheme.GoldAccent : DreamUiTheme.WoodBorderSoft);
                b.DrawString(font, _tabLabels[i], _tabLabelPos[i], selected ? Color.White : DreamUiTheme.InkPrimary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            }

            // List
            b.Draw(Game1.staminaRect, _listArea, DreamUiTheme.CardCream);
            if (_rows.Count == 0)
            {
                b.DrawString(font, _emptyText, _emptyPos, DreamUiTheme.InkSecondary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            }
            else
            {
                int scroll = (int)_scroll;
                int first = Math.Max(0, scroll / RowH);
                for (int i = first; i < _rows.Count; i++)
                {
                    int rowY = _listArea.Y + i * RowH - scroll;
                    if (rowY + RowH > _listArea.Bottom)
                        break;
                    if (rowY < _listArea.Y)
                        continue;

                    DrawRow(b, font, _rows[i], rowY, (i & 1) == 1);
                }
            }

            // Scroll arrows + thumb
            DrawArrow(b, _arrowUp.bounds, _arrowUpPos, up: true, mx, my);
            DrawArrow(b, _arrowDown.bounds, _arrowDownPos, up: false, mx, my);
            b.Draw(Game1.staminaRect, _scrollTrack, DreamUiTheme.ParchmentSecondary);
            if (_maxScroll > 0)
            {
                int thumbH = Math.Max(24, (int)(_scrollTrack.Height * (_listArea.Height / (float)(_listArea.Height + _maxScroll))));
                _r = _scrollTrack;
                _r.Height = thumbH;
                _r.Y = _scrollTrack.Y + (int)((_scrollTrack.Height - thumbH) * (_scroll / _maxScroll));
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.WoodBorderSoft);
            }

            // Actions
            for (int i = 0; i < ActionCount; i++)
            {
                Rectangle ar = _actions[i].bounds;
                bool hover = ar.Contains(mx, my) && !_actionDisabled[i];
                _r = ar;
                _r.Inflate(2, 2);
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.WoodBorder);
                Color bg = _actionDisabled[i]
                    ? DreamUiTheme.ParchmentSecondary
                    : (i == 4 ? (hover ? DreamUiTheme.RedAlert : DreamUiTheme.RoseHeart) : (hover ? DreamUiTheme.CloudBlue : DreamUiTheme.TealAction));
                b.Draw(Game1.staminaRect, ar, bg);
                b.DrawString(font, _actionLabels[i], _actionLabelPos[i], _actionDisabled[i] ? DreamUiTheme.InkSecondary : Color.White, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            }

            base.draw(b);
            drawMouse(b);
        }

        private void DrawRow(SpriteBatch b, SpriteFont font, RowView row, int rowY, bool odd)
        {
            _r.X = _listArea.X;
            _r.Y = rowY;
            _r.Width = _listArea.Width;
            _r.Height = RowH;
            if (odd)
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.ParchmentMain);

            _r.Width = 4;
            b.Draw(Game1.staminaRect, _r, row.AccentColor);

            _r.X = _listArea.X + row.IconDest.X;
            _r.Y = rowY + row.IconDest.Y;
            _r.Width = row.IconDest.Width;
            _r.Height = row.IconDest.Height;
            if (row.Icon != null && !row.Icon.IsDisposed && !row.IconMissing)
            {
                b.Draw(row.Icon, _r, row.IconSource, Color.White);
            }
            else
            {
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.ParchmentSecondary);
                _r.Height = 2;
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.AmberGold);
                _r.Y = rowY + row.IconDest.Y + row.IconDest.Height - 2;
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.AmberGold);
            }

            _v.X = _listArea.X + row.NameOffsetX;
            _v.Y = rowY + 1;
            b.DrawString(font, row.Name, _v, DreamUiTheme.InkPrimary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            _v.Y = rowY + 1 + DreamUiTheme.LineHeight;
            b.DrawString(font, row.Detail, _v, row.IconMissing ? DreamUiTheme.AmberGold : DreamUiTheme.InkSecondary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);

            _v.X = _listArea.X + row.PlacedOffsetX;
            _v.Y = row.IconMissing ? rowY + 1 : rowY + (RowH - DreamUiTheme.LineHeight) / 2; // the name of a missing mod needs the whole second line
            b.DrawString(font, row.Placed, _v, row.StatusColor, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            _v.X = _listArea.X + row.BagOffsetX;
            b.DrawString(font, row.Bag, _v, row.StatusColor, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
        }

        private void DrawArrow(SpriteBatch b, Rectangle bounds, Vector2 pos, bool up, int mx, int my)
        {
            b.Draw(Game1.staminaRect, bounds, bounds.Contains(mx, my) ? DreamUiTheme.CardCream : DreamUiTheme.ParchmentSecondary);
            _r.X = 421;
            _r.Y = up ? 459 : 472;
            _r.Width = 11;
            _r.Height = 12;
            _v.X = pos.X + 2;
            _v.Y = pos.Y + 2;
            b.Draw(Game1.mouseCursors, _v, _r, Color.White, 0f, Vector2.Zero, 3.5f, SpriteEffects.None, 1f);
        }

        private string T(string key, object? tokens = null)
        {
            return _helper.Translation.Get(key, tokens).ToString();
        }
    }
}
