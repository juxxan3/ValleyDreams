using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.Services;

namespace ValleyDreams.UI
{
    public sealed class DreamAlbumMenu : IClickableMenu
    {
        private enum FilterMode
        {
            All,
            Mine,
            Cloud,
            Favorites,
            Vanilla,
            Modded
        }

        private enum SortMode
        {
            Recent,
            Alphabetical,
            Favorites
        }

        private static readonly string[] SeasonCycle = { "", "spring", "summer", "fall", "winter" };

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly DreamCatalogService _catalog;
        private readonly DreamFarmExporter _exporter;
        private readonly DreamTourManager _tourManager;
        private readonly DreamSubmissionClient _submissionClient;
        private readonly DreamDeletionService _deletionService;
        private readonly DreamConfig _config;
        private readonly Action<string, string, string, string, string, List<string>> _warpToFarmAndSubmit;
        private readonly Action _toggleFreeDecor;

        private int _activeTab;
        private int _designerSubTab;
        private int _currentPage;
        private int _gridCols = 3;
        private int _gridRows = 2;
        private FilterMode _filterMode = FilterMode.All;
        private SortMode _sortMode = SortMode.Recent;
        private int _seasonFilterIdx;
        private string _lastSearchText = string.Empty;

        // Live card designer state (persisted to player_prefs.json)
        private string _myDreamCode;
        private string _myThemeId;
        private string _myStampId;
        private int _myMusicIdx;
        private int _myArchetypeIdx;
        private bool _previewedMusic;
        private readonly List<string> _myTags = new();

        private readonly List<DreamCatalogEntry> _filteredEntries = new();
        private readonly List<CardLayout> _cardLayouts = new();
        private DreamCatalogEntry? _selectedDetailEntry;
        private DreamCatalogEntry? _pendingDeleteEntry;
        private bool _isZoomingMap;
        private LiveFarmPreviewStats _liveStats = new();

        private readonly TextBox _searchBox;
        private readonly TextBox _authorBox;
        private readonly TextBox _welcomeBox;
        private readonly TextBox _tourLineBox;
        private readonly TextBox _deleteConfirmBox;

        // Shared header controls (Band 1)
        private Rectangle _exploreTabBounds;
        private Rectangle _exportTabBounds;
        private Rectangle _cloudCatalogBtnBounds;
        private Rectangle _refreshBtnBounds;
        private Rectangle _decorQuickBtnBounds;

        // Explore toolbar & pagination (Band 2)
        private Rectangle _findCodeBtnBounds;
        private Rectangle _sortBtnBounds;
        private Rectangle _surpriseBtnBounds;
        private readonly List<(FilterMode Mode, string Key, DreamIconKind? Icon, Rectangle Bounds)> _filterChips = new();
        private Rectangle _chipSeasonBounds;
        private Rectangle _prevPageBounds;
        private Rectangle _nextPageBounds;

        // Details modal layout & buttons
        private Rectangle _detailPhotoBounds;
        private Rectangle _detailZoomBtnBounds;
        private Rectangle _detailCopyCodeInlineBtnBounds;
        private Rectangle _detailBackBtnBounds;
        private Rectangle _detailFavBtnBounds;
        private Rectangle _detailSecondaryActionBtnBounds;
        private Rectangle _detailVisitBtnBounds;

        // Inline code-confirmed deletion modal
        private Rectangle _deleteModalBounds;
        private Rectangle _delCopyCodeBtnBounds;
        private Rectangle _delCancelBtnBounds;
        private Rectangle _delConfirmBtnBounds;

        // Tab 2 Designer controls (2 columns, left has 2 sub-tabs)
        private Rectangle _subTabCardBounds;
        private Rectangle _subTabHostBounds;
        private readonly List<(string ThemeId, Rectangle Bounds)> _themeSwatches = new();
        private readonly List<(string StampId, Rectangle Bounds)> _stampButtons = new();
        private readonly List<(string TagId, Rectangle Bounds)> _tagChips = new();
        private Rectangle _musicPrevBtnBounds;
        private Rectangle _musicNextBtnBounds;
        private Rectangle _musicTestBtnBounds;
        private Rectangle _musicLabelBounds;
        private readonly List<(int ArchetypeIdx, string ArchetypeId, Rectangle Bounds)> _archetypeButtons = new();
        private Rectangle _archetypeDescBounds;
        private Rectangle _liveCardBounds;
        private Rectangle _myCodePlaqueBounds;
        private Rectangle _copyMyCodeBtnBounds;
        private Rectangle _newCodeBtnBounds;
        private Rectangle _primarySubmitBtnBounds;
        private Rectangle _manageMyFarmsBtnBounds;
        private Rectangle _openExportsBtnBounds;

        private string? _pendingReportConfirmCode;
        private string? _cloudBannerText;
        private bool _cloudBannerIsError;
        private ulong _cloudBannerExpireTick;

        private string? _hoverTooltipTitle;
        private string? _hoverTooltipSubtitle;

        private sealed class CardLayout
        {
            public DreamCatalogEntry Entry { get; init; } = null!;
            public Rectangle CardBounds { get; init; }
            public Rectangle PreviewBounds { get; init; }
            public Rectangle StarButtonBounds { get; init; }
            public Rectangle VisitButtonBounds { get; init; }
        }

        public DreamAlbumMenu(
            IModHelper helper,
            IMonitor monitor,
            DreamCatalogService catalog,
            DreamFarmExporter exporter,
            DreamTourManager tourManager,
            DreamSubmissionClient submissionClient,
            DreamDeletionService deletionService,
            DreamConfig config,
            Action<string, string, string, string, string, List<string>> warpToFarmAndSubmit,
            Action toggleFreeDecor,
            int initialTab = 0)
            : base(0, 0, 1140, 720, showUpperRightCloseButton: true)
        {
            _helper = helper;
            _monitor = monitor;
            _catalog = catalog;
            _exporter = exporter;
            _tourManager = tourManager;
            _submissionClient = submissionClient;
            _deletionService = deletionService;
            _config = config;
            _warpToFarmAndSubmit = warpToFarmAndSubmit;
            _toggleFreeDecor = toggleFreeDecor;
            _activeTab = Math.Clamp(initialTab, 0, 1);

            _myDreamCode = _catalog.EnsureMyDreamCode();
            _myThemeId = DreamCardProfile.NormalizeThemeId(_catalog.Prefs.MyCardThemeId);
            _myStampId = DreamCardProfile.NormalizeStampId(_catalog.Prefs.MyCardStampId);
            _myMusicIdx = DreamMusicCatalog.IndexOf(_catalog.Prefs.MyMusicTrackId);
            _myArchetypeIdx = Math.Max(0, Array.IndexOf(DreamHostAppearance.ValidArchetypes, DreamHostAppearance.NormalizeArchetype(_catalog.Prefs.MyHostArchetype)));
            _myTags.AddRange(DreamCardProfile.NormalizeTags(_catalog.Prefs.MyCardTags));

            Texture2D? textBoxTex = null;
            try
            {
                textBoxTex = Game1.content.Load<Texture2D>("LooseSprites\\textBox");
            }
            catch
            {
                // Fallback safely if texture cannot be loaded
            }

            _searchBox = new TextBox(textBoxTex, null, Game1.smallFont, DreamUiTheme.InkPrimary)
            {
                textLimit = 48,
                limitWidth = false
            };

            string defaultAuthor = !string.IsNullOrWhiteSpace(_catalog.Prefs.DefaultAuthorName)
                ? _catalog.Prefs.DefaultAuthorName
                : (Game1.player?.Name ?? "Farmer");

            string defaultWelcome = !string.IsNullOrWhiteSpace(_catalog.Prefs.LastWelcomeMessage)
                ? _catalog.Prefs.LastWelcomeMessage
                : _helper.Translation.Get("hostsign.default_message").ToString();

            if (defaultWelcome.Length > DreamCardProfile.MaxWelcomeLength)
                defaultWelcome = defaultWelcome.Substring(0, DreamCardProfile.MaxWelcomeLength);

            _authorBox = new TextBox(textBoxTex, null, Game1.smallFont, DreamUiTheme.InkPrimary)
            {
                Text = defaultAuthor,
                textLimit = 32,
                limitWidth = false
            };

            _welcomeBox = new TextBox(textBoxTex, null, Game1.smallFont, DreamUiTheme.InkPrimary)
            {
                Text = defaultWelcome,
                textLimit = DreamCardProfile.MaxWelcomeLength,
                limitWidth = false
            };

            _tourLineBox = new TextBox(textBoxTex, null, Game1.smallFont, DreamUiTheme.InkPrimary)
            {
                Text = _catalog.Prefs.MyHostTourLine ?? string.Empty,
                textLimit = 100,
                limitWidth = false
            };

            _deleteConfirmBox = new TextBox(textBoxTex, null, Game1.smallFont, DreamUiTheme.InkPrimary)
            {
                Text = string.Empty,
                textLimit = 16,
                limitWidth = false
            };

            _liveStats = _exporter.GetLiveFarmPreviewStats();
            ApplyFilterAndSort();
            RebuildLayout();
        }

        private int CardsPerPage => Math.Max(1, _gridCols * _gridRows);

        private int TotalPages => Math.Max(1, (int)Math.Ceiling(_filteredEntries.Count / (double)CardsPerPage));

        private bool CanUseFreeDecorHere => FreeDecorService.GetEditableLocationKey(Game1.currentLocation) != null;

        private bool AnyTextBoxSelected() =>
            _searchBox.Selected || _authorBox.Selected || _welcomeBox.Selected || _tourLineBox.Selected || _deleteConfirmBox.Selected;

        private void UnselectAllTextBoxes()
        {
            _searchBox.Selected = false;
            _authorBox.Selected = false;
            _welcomeBox.Selected = false;
            _tourLineBox.Selected = false;
            _deleteConfirmBox.Selected = false;

            if (Game1.keyboardDispatcher != null &&
                (Game1.keyboardDispatcher.Subscriber == _searchBox ||
                 Game1.keyboardDispatcher.Subscriber == _authorBox ||
                 Game1.keyboardDispatcher.Subscriber == _welcomeBox ||
                 Game1.keyboardDispatcher.Subscriber == _tourLineBox ||
                 Game1.keyboardDispatcher.Subscriber == _deleteConfirmBox))
            {
                Game1.keyboardDispatcher.Subscriber = null;
            }
        }

        private string CurrentMusicTrackId => DreamMusicCatalog.TrackIds[_myMusicIdx];

        private string CurrentHostArchetype => DreamHostAppearance.ValidArchetypes[_myArchetypeIdx];

        private void PersistMyCardProfile()
        {
            _catalog.SaveCardProfile(
                _myDreamCode,
                _myThemeId,
                _myStampId,
                new List<string>(_myTags),
                _authorBox.Text ?? string.Empty,
                _welcomeBox.Text ?? string.Empty,
                CurrentMusicTrackId,
                CurrentHostArchetype,
                _tourLineBox.Text ?? string.Empty);
        }

        protected override void cleanupBeforeExit()
        {
            PersistMyCardProfile();
            UnselectAllTextBoxes();
            if (_previewedMusic && !_tourManager.IsInAnyTourLocation)
            {
                _previewedMusic = false;
                DreamMusicCatalog.RestoreLocationMusic();
            }
            base.cleanupBeforeExit();
        }

        private void ApplyFilterAndSort()
        {
            _filteredEntries.Clear();
            string query = (_searchBox.Text ?? string.Empty).Trim();
            string normalizedCodeQuery = DreamCardProfile.NormalizeDreamCode(query);
            string seasonFilter = SeasonCycle[_seasonFilterIdx];

            foreach (DreamCatalogEntry e in _catalog.Entries)
            {
                if (_filterMode == FilterMode.Mine && !e.IsOwnedByPlayer && !e.IsLocalExport)
                    continue;

                if (_filterMode == FilterMode.Cloud && !e.IsCloudOrigin)
                    continue;

                if (_filterMode == FilterMode.Favorites && !_catalog.IsFavorite(e.Snapshot.Id))
                    continue;

                if (_filterMode == FilterMode.Vanilla && (e.Snapshot.DetectedMods?.Count ?? 0) > 0)
                    continue;

                if (_filterMode == FilterMode.Modded && (e.Snapshot.DetectedMods?.Count ?? 0) == 0)
                    continue;

                if (!string.IsNullOrEmpty(seasonFilter) &&
                    !string.Equals(e.Snapshot.Season, seasonFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(query))
                {
                    bool match =
                        (e.Snapshot.FarmName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (e.Snapshot.AuthorName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (e.Snapshot.WelcomeMessage?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (e.Snapshot.DreamCode?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (!string.IsNullOrEmpty(normalizedCodeQuery) &&
                         string.Equals(e.Snapshot.DreamCode, normalizedCodeQuery, StringComparison.OrdinalIgnoreCase));

                    if (!match)
                        continue;
                }

                _filteredEntries.Add(e);
            }

            switch (_sortMode)
            {
                case SortMode.Alphabetical:
                    _filteredEntries.Sort((a, b) =>
                        string.Compare(a.Snapshot.FarmName, b.Snapshot.FarmName, StringComparison.OrdinalIgnoreCase));
                    break;

                case SortMode.Favorites:
                    _filteredEntries.Sort((a, b) =>
                    {
                        int favCmp = _catalog.IsFavorite(b.Snapshot.Id).CompareTo(_catalog.IsFavorite(a.Snapshot.Id));
                        if (favCmp != 0)
                            return favCmp;
                        return string.Compare(a.Snapshot.FarmName, b.Snapshot.FarmName, StringComparison.OrdinalIgnoreCase);
                    });
                    break;

                default:
                    _filteredEntries.Sort((a, b) => b.ExportedAtParsedUtc.CompareTo(a.ExportedAtParsedUtc));
                    break;
            }

            _currentPage = Math.Clamp(_currentPage, 0, TotalPages - 1);
        }

        private void RebuildLayout()
        {
            int vw = Game1.uiViewport.Width;
            int vh = Game1.uiViewport.Height;

            int desiredW = Math.Clamp(vw - 64, 880, 1240);
            int desiredH = Math.Clamp(vh - 56, 620, 780);
            width = Math.Min(Math.Max(640, vw - 24), desiredW);
            height = Math.Min(Math.Max(520, vh - 24), desiredH);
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

            int padX = 28;
            int innerX = xPositionOnScreen + padX;
            int innerW = width - padX * 2;

            // Band 1: Top Navigation Bar (2 big tabs left, 3 crisp action buttons right)
            int navY = yPositionOnScreen + 52;
            int navH = 44;
            int decorW = 136;
            int refreshW = 46;
            int cloudW = 104;
            int rightBlockW = cloudW + 8 + refreshW + 8 + decorW;
            int tabsAvailW = Math.Max(260, innerW - rightBlockW - 18);
            int tabW = Math.Min(270, (tabsAvailW - 10) / 2);

            _exploreTabBounds = new Rectangle(innerX, navY, tabW, navH);
            _exportTabBounds = new Rectangle(_exploreTabBounds.Right + 10, navY, tabW, navH);

            _decorQuickBtnBounds = new Rectangle(innerX + innerW - decorW, navY, decorW, navH);
            _refreshBtnBounds = new Rectangle(_decorQuickBtnBounds.X - 8 - refreshW, navY, refreshW, navH);
            _cloudCatalogBtnBounds = new Rectangle(_refreshBtnBounds.X - 8 - cloudW, navY, cloudW, navH);

            // Band 2 (Explore): Row 1 Search + Find Code + Sort + Surprise; Row 2 Filter Chips
            int searchY = navY + navH + 12;
            int findW = 148;
            int sortW = 152;
            int surpriseW = 148;
            int searchW = Math.Max(180, innerW - findW - sortW - surpriseW - 24);

            _searchBox.X = innerX;
            _searchBox.Y = searchY;
            _searchBox.Width = searchW;

            _findCodeBtnBounds = new Rectangle(innerX + searchW + 8, searchY + 2, findW, 42);
            _sortBtnBounds = new Rectangle(_findCodeBtnBounds.Right + 8, searchY + 2, sortW, 42);
            _surpriseBtnBounds = new Rectangle(_sortBtnBounds.Right + 8, searchY + 2, surpriseW, 42);

            // Filter Chips Row (All, My Farms, Cloud, Favorites, Vanilla, Mods, Season)
            _filterChips.Clear();
            int chipY = searchY + 52;
            int chipH = 32;
            int chipGap = 8;
            var chipSpecs = new (FilterMode Mode, string Key, DreamIconKind? Icon, int BaseW)[]
            {
                (FilterMode.All, "album.filter.all", null, 82),
                (FilterMode.Mine, "album.filter.mine", null, 126),
                (FilterMode.Cloud, "album.filter.cloud", DreamIconKind.Cloud, 98),
                (FilterMode.Favorites, "album.filter.favorites", DreamIconKind.StarFilled, 122),
                (FilterMode.Vanilla, "album.filter.vanilla", null, 92),
                (FilterMode.Modded, "album.filter.mods", null, 88)
            };

            int seasonMinW = 146;
            int sumChipBase = 0;
            foreach (var s in chipSpecs)
                sumChipBase += s.BaseW;

            int chipsTargetW = innerW - seasonMinW - chipGap * chipSpecs.Length;
            float chipRatio = sumChipBase > chipsTargetW ? chipsTargetW / (float)sumChipBase : 1f;
            int cx = innerX;

            foreach (var spec in chipSpecs)
            {
                int w = Math.Max(64, (int)(spec.BaseW * chipRatio));
                _filterChips.Add((spec.Mode, spec.Key, spec.Icon, new Rectangle(cx, chipY, w, chipH)));
                cx += w + chipGap;
            }

            int seasonW = Math.Clamp(innerX + innerW - cx, 110, 200);
            _chipSeasonBounds = new Rectangle(innerX + innerW - seasonW, chipY, seasonW, chipH);

            // Pagination footer
            int pageY = yPositionOnScreen + height - 52;
            int pageBtnW = 128;
            _prevPageBounds = new Rectangle(xPositionOnScreen + width / 2 - 150 - pageBtnW, pageY, pageBtnW, 38);
            _nextPageBounds = new Rectangle(xPositionOnScreen + width / 2 + 150, pageY, pageBtnW, 38);

            // Details View Layout (2 clean columns + bottom bar)
            int detailBtnY = yPositionOnScreen + height - 66;
            int backW = 132;
            int favW = 148;
            int secW = 138;
            int visitW = Math.Clamp(innerW - backW - favW - secW - 36, 176, 260);

            _detailBackBtnBounds = new Rectangle(innerX, detailBtnY, backW, 44);
            _detailVisitBtnBounds = new Rectangle(innerX + innerW - visitW, detailBtnY, visitW, 44);
            _detailSecondaryActionBtnBounds = new Rectangle(_detailVisitBtnBounds.X - 10 - secW, detailBtnY, secW, 44);
            _detailFavBtnBounds = new Rectangle(_detailSecondaryActionBtnBounds.X - 10 - favW, detailBtnY, favW, 44);

            // Inline Code-Confirmed Deletion Modal
            int delModalW = Math.Clamp(width - 160, 520, 640);
            int delModalH = 324;
            int delModalX = xPositionOnScreen + (width - delModalW) / 2;
            int delModalY = yPositionOnScreen + (height - delModalH) / 2;
            _deleteModalBounds = new Rectangle(delModalX, delModalY, delModalW, delModalH);
            _delCopyCodeBtnBounds = new Rectangle(delModalX + delModalW - 28 - 148, delModalY + 62, 148, 34);
            _deleteConfirmBox.X = delModalX + 28;
            _deleteConfirmBox.Y = delModalY + 182;
            _deleteConfirmBox.Width = delModalW - 56;
            int delBtnY = delModalY + delModalH - 64;
            int delCancelW = 158;
            _delCancelBtnBounds = new Rectangle(delModalX + 28, delBtnY, delCancelW, 44);
            _delConfirmBtnBounds = new Rectangle(_delCancelBtnBounds.Right + 14, delBtnY, delModalW - 56 - delCancelW - 14, 44);

            RebuildDesignerLayout(innerX, navY + navH + 14, innerW);
            RebuildCardGrid();
        }

        private void RebuildDesignerLayout(int innerX, int topY, int innerW)
        {
            int colGap = 20;
            int leftW = (int)(innerW * 0.52f);
            int rightX = innerX + leftW + colGap;
            int rightW = innerX + innerW - rightX;

            int lx = innerX + 14;
            int lw = leftW - 28;

            // Left column sub-tabs
            int subTabW = (lw - 10) / 2;
            int subTabY = topY + 12;
            _subTabCardBounds = new Rectangle(lx, subTabY, subTabW, 38);
            _subTabHostBounds = new Rectangle(_subTabCardBounds.Right + 10, subTabY, lw - subTabW - 10, 38);

            int formTopY = subTabY + 52;

            // Sub-tab 0: Card & Style
            _authorBox.X = lx;
            _authorBox.Y = formTopY + 22;
            _authorBox.Width = lw;

            _welcomeBox.X = lx;
            _welcomeBox.Y = _authorBox.Y + 74;
            _welcomeBox.Width = lw;

            _themeSwatches.Clear();
            int themeY = _welcomeBox.Y + 78;
            int swatchGap = 10;
            int swatchW = Math.Max(46, (lw - swatchGap * 5) / 6);
            int swatchH = 42;
            for (int i = 0; i < DreamCardProfile.ValidThemeIds.Length; i++)
            {
                _themeSwatches.Add((
                    DreamCardProfile.ValidThemeIds[i],
                    new Rectangle(lx + i * (swatchW + swatchGap), themeY, swatchW, swatchH)));
            }

            _stampButtons.Clear();
            int stampY = themeY + swatchH + 34;
            int stampGap = 8;
            int stampSize = Math.Clamp((lw - stampGap * 7) / 8, 38, 48);
            for (int i = 0; i < DreamCardProfile.ValidStampIds.Length; i++)
            {
                _stampButtons.Add((
                    DreamCardProfile.ValidStampIds[i],
                    new Rectangle(lx + i * (stampSize + stampGap), stampY, stampSize, stampSize)));
            }

            _tagChips.Clear();
            int tagStartY = stampY + stampSize + 30;
            int tagCols = 3;
            int tagGapX = 10;
            int tagGapY = 8;
            int tagW = (lw - tagGapX * (tagCols - 1)) / tagCols;
            int tagH = 34;
            for (int i = 0; i < DreamCardProfile.ValidTagIds.Length; i++)
            {
                int col = i % tagCols;
                int row = i / tagCols;
                _tagChips.Add((
                    DreamCardProfile.ValidTagIds[i],
                    new Rectangle(lx + col * (tagW + tagGapX), tagStartY + row * (tagH + tagGapY), tagW, tagH)));
            }

            // Sub-tab 1: Music & Host
            int musicRowY = formTopY + 26;
            int arrowW = 38;
            int testW = 104;
            _musicPrevBtnBounds = new Rectangle(lx, musicRowY, arrowW, 38);
            _musicTestBtnBounds = new Rectangle(lx + lw - testW, musicRowY, testW, 38);
            _musicNextBtnBounds = new Rectangle(_musicTestBtnBounds.X - 8 - arrowW, musicRowY, arrowW, 38);
            _musicLabelBounds = new Rectangle(_musicPrevBtnBounds.Right + 8, musicRowY, Math.Max(90, _musicNextBtnBounds.X - 8 - (_musicPrevBtnBounds.Right + 8)), 38);

            _archetypeButtons.Clear();
            int archStartY = musicRowY + 72;
            int archCols = 3;
            int archGapX = 10;
            int archGapY = 8;
            int archW = (lw - archGapX * (archCols - 1)) / archCols;
            int archH = 38;
            for (int i = 0; i < DreamHostAppearance.ValidArchetypes.Length; i++)
            {
                int col = i % archCols;
                int row = i / archCols;
                _archetypeButtons.Add((
                    i,
                    DreamHostAppearance.ValidArchetypes[i],
                    new Rectangle(lx + col * (archW + archGapX), archStartY + row * (archH + archGapY), archW, archH)));
            }

            int descY = archStartY + 2 * (archH + archGapY) + 8;
            _archetypeDescBounds = new Rectangle(lx, descY, lw, 72);

            _tourLineBox.X = lx;
            _tourLineBox.Y = _archetypeDescBounds.Bottom + 32;
            _tourLineBox.Width = lw;

            // Right Column: Live Card Preview + Code Plaque Row + Hero Submit + Bottom Utility Row
            int cardTopY = topY + 32;
            int panelBottom = yPositionOnScreen + height - 24;
            int belowCardH = 192;
            int cardH = Math.Clamp(panelBottom - cardTopY - belowCardH, 210, 310);
            _liveCardBounds = new Rectangle(rightX, cardTopY, rightW, cardH);

            int codeRowY = _liveCardBounds.Bottom + 14;
            int smallBtnW = 94;
            _newCodeBtnBounds = new Rectangle(rightX + rightW - smallBtnW, codeRowY, smallBtnW, 38);
            _copyMyCodeBtnBounds = new Rectangle(_newCodeBtnBounds.X - 8 - smallBtnW, codeRowY, smallBtnW, 38);
            _myCodePlaqueBounds = new Rectangle(rightX, codeRowY, Math.Max(130, _copyMyCodeBtnBounds.X - 8 - rightX), 38);

            int primaryY = codeRowY + 48;
            _primarySubmitBtnBounds = new Rectangle(rightX, primaryY, rightW, 52);

            int utilY = _primarySubmitBtnBounds.Bottom + 36;
            int halfUtilW = (rightW - 10) / 2;
            _manageMyFarmsBtnBounds = new Rectangle(rightX, utilY, halfUtilW, 38);
            _openExportsBtnBounds = new Rectangle(rightX + halfUtilW + 10, utilY, rightW - halfUtilW - 10, 38);
        }

        private void RebuildCardGrid()
        {
            _cardLayouts.Clear();
            _gridCols = width >= 1060 ? 3 : 2;
            _gridRows = 2;
            _currentPage = Math.Clamp(_currentPage, 0, TotalPages - 1);

            int startIdx = _currentPage * CardsPerPage;
            int count = Math.Min(CardsPerPage, _filteredEntries.Count - startIdx);
            if (count <= 0)
                return;

            int gridX = xPositionOnScreen + 28;
            int gridY = _chipSeasonBounds.Bottom + 14;
            int gridW = width - 56;
            int gridH = _prevPageBounds.Y - gridY - 14;

            int gapX = 16;
            int gapY = 14;
            int cardW = (gridW - gapX * (_gridCols - 1)) / _gridCols;
            int cardH = Math.Max(188, (gridH - gapY * (_gridRows - 1)) / _gridRows);

            for (int i = 0; i < count; i++)
            {
                int col = i % _gridCols;
                int row = i / _gridCols;
                int x = gridX + col * (cardW + gapX);
                int y = gridY + row * (cardH + gapY);

                var cardBounds = new Rectangle(x, y, cardW, cardH);
                int pad = 12;
                int previewH = Math.Clamp((int)(cardH * 0.50f), 92, 140);
                var previewBounds = new Rectangle(x + pad, y + pad, cardW - pad * 2, previewH);
                var starBounds = new Rectangle(previewBounds.Right - 30, previewBounds.Y + 6, 24, 24);

                int visitW = Math.Clamp(cardW / 3 + 12, 88, 118);
                int visitH = 28;
                var visitBounds = new Rectangle(x + cardW - pad - visitW, y + cardH - pad - visitH, visitW, visitH);

                _cardLayouts.Add(new CardLayout
                {
                    Entry = _filteredEntries[startIdx + i],
                    CardBounds = cardBounds,
                    PreviewBounds = previewBounds,
                    StarButtonBounds = starBounds,
                    VisitButtonBounds = visitBounds
                });
            }
        }

        private void TryFindByDreamCodeFromSearch()
        {
            string query = (_searchBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(query))
                return;

            DreamCatalogEntry? match = _catalog.FindByDreamCode(query);
            if (match != null)
            {
                UnselectAllTextBoxes();
                if (match.IsCloudStub)
                {
                    DownloadCloudDreamAndOpen(match.Snapshot.DreamCode, autoVisit: false);
                    return;
                }

                OpenDetailsFor(match);
                PlaySafeSound("coin");
                return;
            }

            if (DreamCardProfile.LooksLikeDreamCode(query) && _submissionClient.IsCloudOnlineEnabled)
            {
                UnselectAllTextBoxes();
                string normalized = DreamCardProfile.NormalizeDreamCode(query);
                DownloadCloudDreamAndOpen(normalized, autoVisit: false);
                return;
            }

            string displayCode = DreamCardProfile.LooksLikeDreamCode(query)
                ? DreamCardProfile.NormalizeDreamCode(query)
                : query.ToUpperInvariant();
            PlaySafeSound("cancel");
            Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("album.search.code_not_found", new { code = displayCode }), HUDMessage.error_type));
        }

        private void OpenDetailsFor(DreamCatalogEntry entry)
        {
            _selectedDetailEntry = entry;
            _pendingReportConfirmCode = null;
            _isZoomingMap = false;
        }

        private void DownloadCloudDreamAndOpen(string dreamCode, bool autoVisit)
        {
            string normCode = DreamCardProfile.NormalizeDreamCode(dreamCode);
            if (string.IsNullOrWhiteSpace(normCode))
                return;

            SetCloudBanner(_helper.Translation.Get("cloud.searching", new { code = normCode }), isError: false, durationTicks: 900);
            PlaySafeSound("smallSelect");

            _submissionClient.FetchDreamByCodeAsync(normCode, result =>
            {
                if (Game1.activeClickableMenu != this)
                {
                    if (result.Success && result.Entry != null)
                        Game1.addHUDMessage(new HUDMessage(result.Message, HUDMessage.achievement_type));
                    return;
                }

                if (result.Success && result.Entry != null)
                {
                    ClearCloudBanner();
                    ApplyFilterAndSort();
                    RebuildCardGrid();
                    Game1.addHUDMessage(new HUDMessage(result.Message, HUDMessage.achievement_type));

                    if (autoVisit)
                    {
                        UnselectAllTextBoxes();
                        exitThisMenu(playSound: false);
                        _tourManager.StartTour(result.Entry);
                    }
                    else
                    {
                        _activeTab = 0;
                        OpenDetailsFor(result.Entry);
                        PlaySafeSound("coin");
                    }
                }
                else
                {
                    SetCloudBanner(result.Message, isError: true, durationTicks: 240);
                    Game1.addHUDMessage(new HUDMessage(result.Message, HUDMessage.error_type));
                    PlaySafeSound("cancel");
                }
            });
        }

        private void FetchCloudCatalogFromButton()
        {
            if (_submissionClient.IsFetchingCatalog)
                return;

            if (!_submissionClient.IsCloudOnlineEnabled)
            {
                string offMsg = _helper.Translation.Get("cloud.offline_disabled");
                SetCloudBanner(offMsg, isError: true, durationTicks: 240);
                Game1.addHUDMessage(new HUDMessage(offMsg, HUDMessage.error_type));
                PlaySafeSound("cancel");
                return;
            }

            SetCloudBanner(_helper.Translation.Get("album.cloud.loading"), isError: false, durationTicks: 900);
            PlaySafeSound("shwip");

            _submissionClient.FetchApprovedCatalogAsync(result =>
            {
                if (Game1.activeClickableMenu != this)
                    return;

                if (result.Success)
                {
                    SetCloudBanner(result.Message, isError: false, durationTicks: 240);
                    _activeTab = 0;
                    _selectedDetailEntry = null;
                    _pendingReportConfirmCode = null;
                    _isZoomingMap = false;
                    _filterMode = FilterMode.All;
                    _currentPage = 0;
                    ApplyFilterAndSort();
                    RebuildCardGrid();
                    Game1.addHUDMessage(new HUDMessage(result.Message, HUDMessage.newQuest_type));
                    PlaySafeSound("coin");
                }
                else
                {
                    SetCloudBanner(result.Message, isError: true, durationTicks: 240);
                    Game1.addHUDMessage(new HUDMessage(result.Message, HUDMessage.error_type));
                    PlaySafeSound("cancel");
                }
            });
        }

        private void SetCloudBanner(string message, bool isError, ulong durationTicks)
        {
            _cloudBannerText = message;
            _cloudBannerIsError = isError;
            _cloudBannerExpireTick = ModEntry.CurrentTick + durationTicks;
        }

        private void ClearCloudBanner()
        {
            _cloudBannerText = null;
            _cloudBannerIsError = false;
            _cloudBannerExpireTick = 0;
        }

        public override void update(GameTime time)
        {
            base.update(time);

            string currentSearch = _searchBox.Text ?? string.Empty;
            if (!string.Equals(currentSearch, _lastSearchText, StringComparison.Ordinal))
            {
                _lastSearchText = currentSearch;
                _currentPage = 0;
                ApplyFilterAndSort();
                RebuildCardGrid();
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

            if (_isZoomingMap || _pendingDeleteEntry != null || _activeTab != 0 || _selectedDetailEntry != null || TotalPages <= 1)
                return;

            if (direction < 0 && _currentPage < TotalPages - 1)
            {
                _currentPage++;
                RebuildCardGrid();
                PlaySafeSound("shwip");
            }
            else if (direction > 0 && _currentPage > 0)
            {
                _currentPage--;
                RebuildCardGrid();
                PlaySafeSound("shwip");
            }
        }

        public override void performHoverAction(int x, int y)
        {
            base.performHoverAction(x, y);
            _hoverTooltipTitle = null;
            _hoverTooltipSubtitle = null;

            if (_isZoomingMap || _pendingDeleteEntry != null)
                return;

            if (_cloudCatalogBtnBounds.Contains(x, y))
            {
                _hoverTooltipTitle = _helper.Translation.Get("album.cloud.button");
                _hoverTooltipSubtitle = _helper.Translation.Get("album.cloud.tooltip");
                return;
            }

            if (_refreshBtnBounds.Contains(x, y))
            {
                _hoverTooltipTitle = _helper.Translation.Get("album.refresh.label");
                _hoverTooltipSubtitle = _helper.Translation.Get("album.refresh.tooltip");
                return;
            }

            if (_decorQuickBtnBounds.Contains(x, y))
            {
                _hoverTooltipTitle = _helper.Translation.Get("album.decor_quick.label");
                _hoverTooltipSubtitle = CanUseFreeDecorHere
                    ? _helper.Translation.Get("album.decor_quick.tooltip")
                    : _helper.Translation.Get("album.decor_quick.where_tooltip");
                return;
            }

            if (_activeTab == 0 && _selectedDetailEntry == null)
            {
                if (_surpriseBtnBounds.Contains(x, y))
                {
                    _hoverTooltipTitle = _helper.Translation.Get("album.surprise.button");
                    _hoverTooltipSubtitle = _helper.Translation.Get("album.surprise.tooltip");
                    return;
                }

                foreach (CardLayout card in _cardLayouts)
                {
                    if (card.CardBounds.Contains(x, y) && !card.StarButtonBounds.Contains(x, y) && !card.VisitButtonBounds.Contains(x, y))
                    {
                        _hoverTooltipTitle = $"{card.Entry.Snapshot.FarmName} ({card.Entry.Snapshot.DreamCode})";
                        _hoverTooltipSubtitle = _helper.Translation.Get("album.card.hover_hint");
                        return;
                    }
                }
            }
            else if (_activeTab == 1)
            {
                if (_newCodeBtnBounds.Contains(x, y) && _catalog.HasActiveBoundDreamForCurrentSave(out _))
                {
                    _hoverTooltipTitle = _helper.Translation.Get("album.designer.new_short");
                    _hoverTooltipSubtitle = _helper.Translation.Get("album.designer.new_code_locked_tooltip");
                    return;
                }

                if (_designerSubTab == 0)
                {
                    foreach (var (themeId, rect) in _themeSwatches)
                    {
                        if (rect.Contains(x, y))
                        {
                            _hoverTooltipTitle = _helper.Translation.Get($"card.theme.{themeId}");
                            return;
                        }
                    }

                    foreach (var (stampId, rect) in _stampButtons)
                    {
                        if (rect.Contains(x, y))
                        {
                            _hoverTooltipTitle = _helper.Translation.Get($"card.stamp.{stampId}");
                            return;
                        }
                    }
                }
            }
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            if (_isZoomingMap)
            {
                _isZoomingMap = false;
                PlaySafeSound("bigDeSelect");
                return;
            }

            if (_pendingDeleteEntry != null)
            {
                HandleDeleteConfirmModalClick(x, y);
                return;
            }

            base.receiveLeftClick(x, y, playSound);

            if (_exploreTabBounds.Contains(x, y))
            {
                PersistMyCardProfile();
                UnselectAllTextBoxes();
                if (_activeTab != 0 || _selectedDetailEntry != null)
                {
                    _activeTab = 0;
                    _selectedDetailEntry = null;
                    _pendingReportConfirmCode = null;
                    PlaySafeSound("smallSelect");
                }
                return;
            }

            if (_exportTabBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                if (_activeTab != 1)
                {
                    _activeTab = 1;
                    _selectedDetailEntry = null;
                    _pendingReportConfirmCode = null;
                    _liveStats = _exporter.GetLiveFarmPreviewStats();
                    PlaySafeSound("smallSelect");
                }
                return;
            }

            if (_cloudCatalogBtnBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                FetchCloudCatalogFromButton();
                return;
            }

            if (_refreshBtnBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                _catalog.ReloadCatalog();
                _liveStats = _exporter.GetLiveFarmPreviewStats();
                _selectedDetailEntry = null;
                _pendingReportConfirmCode = null;
                ApplyFilterAndSort();
                RebuildCardGrid();
                PlaySafeSound("shwip");
                return;
            }

            if (_decorQuickBtnBounds.Contains(x, y))
            {
                if (!CanUseFreeDecorHere)
                {
                    Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("album.decor_quick.where_tooltip"), HUDMessage.error_type));
                    PlaySafeSound("cancel");
                    return;
                }

                PersistMyCardProfile();
                UnselectAllTextBoxes();
                exitThisMenu(playSound: false);
                _toggleFreeDecor();
                return;
            }

            if (_activeTab == 0)
            {
                if (_selectedDetailEntry != null)
                    HandleDetailModalClick(x, y);
                else
                    HandleExploreTabClick(x, y);
            }
            else
            {
                HandleDesignerTabClick(x, y);
            }
        }

        private void HandleExploreTabClick(int x, int y)
        {
            Rectangle searchRect = new(_searchBox.X, _searchBox.Y, _searchBox.Width, 48);
            if (searchRect.Contains(x, y))
            {
                _searchBox.SelectMe();
                return;
            }
            else if (_searchBox.Selected)
            {
                UnselectAllTextBoxes();
            }

            if (_findCodeBtnBounds.Contains(x, y))
            {
                TryFindByDreamCodeFromSearch();
                return;
            }

            if (_sortBtnBounds.Contains(x, y))
            {
                _sortMode = (SortMode)(((int)_sortMode + 1) % 3);
                _currentPage = 0;
                ApplyFilterAndSort();
                RebuildCardGrid();
                PlaySafeSound("smallSelect");
                return;
            }

            if (_surpriseBtnBounds.Contains(x, y))
            {
                DreamCatalogEntry? randomEntry = _catalog.GetRandomDream(
                    preferUnvisited: true,
                    excludeId: _tourManager.ActiveEntry?.Snapshot.Id);
                if (randomEntry != null)
                {
                    UnselectAllTextBoxes();
                    exitThisMenu(playSound: false);
                    _tourManager.StartTour(randomEntry);
                }
                return;
            }

            foreach (var (mode, _, _, rect) in _filterChips)
            {
                if (rect.Contains(x, y))
                {
                    _filterMode = _filterMode == mode && mode != FilterMode.All ? FilterMode.All : mode;
                    _currentPage = 0;
                    ApplyFilterAndSort();
                    RebuildCardGrid();
                    PlaySafeSound("smallSelect");
                    return;
                }
            }

            if (_chipSeasonBounds.Contains(x, y))
            {
                _seasonFilterIdx = (_seasonFilterIdx + 1) % SeasonCycle.Length;
                _currentPage = 0;
                ApplyFilterAndSort();
                RebuildCardGrid();
                PlaySafeSound("smallSelect");
                return;
            }

            if (TotalPages > 1)
            {
                if (_prevPageBounds.Contains(x, y) && _currentPage > 0)
                {
                    _currentPage--;
                    RebuildCardGrid();
                    PlaySafeSound("shwip");
                    return;
                }

                if (_nextPageBounds.Contains(x, y) && _currentPage < TotalPages - 1)
                {
                    _currentPage++;
                    RebuildCardGrid();
                    PlaySafeSound("shwip");
                    return;
                }
            }

            foreach (CardLayout card in _cardLayouts)
            {
                if (card.StarButtonBounds.Contains(x, y))
                {
                    bool nowFav = _catalog.ToggleFavorite(card.Entry.Snapshot.Id);
                    PlaySafeSound(nowFav ? "coin" : "smallSelect");
                    if (_filterMode == FilterMode.Favorites || _sortMode == SortMode.Favorites)
                    {
                        ApplyFilterAndSort();
                        RebuildCardGrid();
                    }
                    return;
                }

                if (card.VisitButtonBounds.Contains(x, y))
                {
                    UnselectAllTextBoxes();
                    if (card.Entry.IsCloudStub)
                    {
                        DownloadCloudDreamAndOpen(card.Entry.Snapshot.DreamCode, autoVisit: true);
                        return;
                    }

                    exitThisMenu(playSound: false);
                    _tourManager.StartTour(card.Entry);
                    return;
                }

                if (card.CardBounds.Contains(x, y))
                {
                    UnselectAllTextBoxes();
                    if (card.Entry.IsCloudStub)
                    {
                        DownloadCloudDreamAndOpen(card.Entry.Snapshot.DreamCode, autoVisit: false);
                        return;
                    }

                    OpenDetailsFor(card.Entry);
                    PlaySafeSound("bigSelect");
                    return;
                }
            }
        }

        private void HandleDetailModalClick(int x, int y)
        {
            DreamCatalogEntry entry = _selectedDetailEntry!;

            if ((_detailZoomBtnBounds.Contains(x, y) || _detailPhotoBounds.Contains(x, y)) &&
                entry.GetPreviewTexture(_monitor) != null)
            {
                _isZoomingMap = true;
                PlaySafeSound("bigSelect");
                return;
            }

            if (_detailCopyCodeInlineBtnBounds.Contains(x, y))
            {
                _submissionClient.TryCopyDreamCodeToClipboard(entry.Snapshot.DreamCode);
                PlaySafeSound("coin");
                string toast = _helper.Translation.Get("album.details.code_copied", new { code = entry.Snapshot.DreamCode });
                Game1.addHUDMessage(new HUDMessage(toast, HUDMessage.newQuest_type));
                return;
            }

            if (_detailBackBtnBounds.Contains(x, y))
            {
                _selectedDetailEntry = null;
                _pendingReportConfirmCode = null;
                PlaySafeSound("bigDeSelect");
                return;
            }

            if (_detailFavBtnBounds.Contains(x, y))
            {
                bool nowFav = _catalog.ToggleFavorite(entry.Snapshot.Id);
                PlaySafeSound(nowFav ? "coin" : "smallSelect");
                return;
            }

            if ((entry.IsOwnedByPlayer || entry.IsLocalExport) && _detailSecondaryActionBtnBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                _pendingDeleteEntry = entry;
                _deleteConfirmBox.Text = string.Empty;
                _deleteConfirmBox.SelectMe();
                PlaySafeSound("bigSelect");
                return;
            }

            if (entry.IsCloudOrigin && !entry.IsOwnedByPlayer && !entry.IsLocalExport && _detailSecondaryActionBtnBounds.Contains(x, y))
            {
                string code = entry.Snapshot.DreamCode;
                if (_submissionClient.HasReportedInSession(code))
                {
                    PlaySafeSound("cancel");
                    return;
                }

                if (string.Equals(_pendingReportConfirmCode, code, StringComparison.OrdinalIgnoreCase))
                {
                    _pendingReportConfirmCode = null;
                    _submissionClient.ReportDreamAsync(code);
                    PlaySafeSound("coin");
                }
                else
                {
                    _pendingReportConfirmCode = code;
                    string hint = _helper.Translation.Get("cloud.report.confirm_hint", new { code });
                    Game1.addHUDMessage(new HUDMessage(hint, HUDMessage.newQuest_type));
                    PlaySafeSound("smallSelect");
                }
                return;
            }

            if (_detailVisitBtnBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                exitThisMenu(playSound: false);
                _tourManager.StartTour(entry);
            }
        }

        private void HandleDeleteConfirmModalClick(int x, int y)
        {
            DreamCatalogEntry? entry = _pendingDeleteEntry;
            if (entry == null)
                return;

            Rectangle confirmInputRect = new(_deleteConfirmBox.X, _deleteConfirmBox.Y, _deleteConfirmBox.Width, 48);
            if (confirmInputRect.Contains(x, y))
            {
                UnselectAllTextBoxes();
                _deleteConfirmBox.SelectMe();
                return;
            }

            if (_delCopyCodeBtnBounds.Contains(x, y))
            {
                _submissionClient.TryCopyDreamCodeToClipboard(entry.Snapshot.DreamCode);
                PlaySafeSound("coin");
                string toast = _helper.Translation.Get("album.details.code_copied", new { code = entry.Snapshot.DreamCode });
                Game1.addHUDMessage(new HUDMessage(toast, HUDMessage.newQuest_type));
                return;
            }

            if (_delCancelBtnBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                _pendingDeleteEntry = null;
                _deleteConfirmBox.Text = string.Empty;
                PlaySafeSound("bigDeSelect");
                return;
            }

            if (_delConfirmBtnBounds.Contains(x, y))
            {
                if (!DreamDeletionService.IsConfirmationMatch(entry.Snapshot.DreamCode, _deleteConfirmBox.Text))
                {
                    PlaySafeSound("cancel");
                    return;
                }

                ExecutePendingDeletion();
                return;
            }

            UnselectAllTextBoxes();
        }

        private void ExecutePendingDeletion()
        {
            DreamCatalogEntry? entry = _pendingDeleteEntry;
            if (entry == null)
                return;

            string code = entry.Snapshot.DreamCode;
            string entered = _deleteConfirmBox.Text ?? string.Empty;
            DreamDeletionResult result = _deletionService.DeleteOwnedDream(code, entered);

            UnselectAllTextBoxes();
            _deleteConfirmBox.Text = string.Empty;

            if (result.Success)
            {
                _pendingDeleteEntry = null;
                _selectedDetailEntry = null;
                _myDreamCode = _catalog.EnsureMyDreamCode();
                ApplyFilterAndSort();
                RebuildCardGrid();
                PlaySafeSound("dwop");
            }
            else
            {
                PlaySafeSound("cancel");
            }
        }

        private void HandleDesignerTabClick(int x, int y)
        {
            // Sub-tab switchers
            if (_subTabCardBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                if (_designerSubTab != 0)
                {
                    _designerSubTab = 0;
                    PlaySafeSound("smallSelect");
                }
                return;
            }

            if (_subTabHostBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                if (_designerSubTab != 1)
                {
                    _designerSubTab = 1;
                    PlaySafeSound("smallSelect");
                }
                return;
            }

            if (_designerSubTab == 0)
            {
                Rectangle authorRect = new(_authorBox.X, _authorBox.Y, _authorBox.Width, 48);
                Rectangle welcomeRect = new(_welcomeBox.X, _welcomeBox.Y, _welcomeBox.Width, 48);

                if (authorRect.Contains(x, y))
                {
                    UnselectAllTextBoxes();
                    _authorBox.SelectMe();
                    return;
                }

                if (welcomeRect.Contains(x, y))
                {
                    UnselectAllTextBoxes();
                    _welcomeBox.SelectMe();
                    return;
                }

                UnselectAllTextBoxes();

                foreach (var (themeId, rect) in _themeSwatches)
                {
                    if (rect.Contains(x, y))
                    {
                        _myThemeId = themeId;
                        PersistMyCardProfile();
                        PlaySafeSound("smallSelect");
                        return;
                    }
                }

                foreach (var (stampId, rect) in _stampButtons)
                {
                    if (rect.Contains(x, y))
                    {
                        _myStampId = stampId;
                        PersistMyCardProfile();
                        PlaySafeSound("smallSelect");
                        return;
                    }
                }

                foreach (var (tagId, rect) in _tagChips)
                {
                    if (rect.Contains(x, y))
                    {
                        if (_myTags.Contains(tagId))
                        {
                            _myTags.Remove(tagId);
                            PlaySafeSound("smallSelect");
                        }
                        else if (_myTags.Count < DreamCardProfile.MaxTags)
                        {
                            _myTags.Add(tagId);
                            PlaySafeSound("coin");
                        }
                        else
                        {
                            PlaySafeSound("cancel");
                        }

                        PersistMyCardProfile();
                        return;
                    }
                }
            }
            else
            {
                Rectangle tourLineRect = new(_tourLineBox.X, _tourLineBox.Y, _tourLineBox.Width, 48);
                if (tourLineRect.Contains(x, y))
                {
                    UnselectAllTextBoxes();
                    _tourLineBox.SelectMe();
                    return;
                }

                UnselectAllTextBoxes();

                if (_musicPrevBtnBounds.Contains(x, y))
                {
                    _myMusicIdx = (_myMusicIdx + DreamMusicCatalog.TrackIds.Length - 1) % DreamMusicCatalog.TrackIds.Length;
                    PersistMyCardProfile();
                    PlaySafeSound("shwip");
                    return;
                }

                if (_musicNextBtnBounds.Contains(x, y))
                {
                    _myMusicIdx = (_myMusicIdx + 1) % DreamMusicCatalog.TrackIds.Length;
                    PersistMyCardProfile();
                    PlaySafeSound("shwip");
                    return;
                }

                if (_musicTestBtnBounds.Contains(x, y))
                {
                    if (_previewedMusic)
                    {
                        _previewedMusic = false;
                        DreamMusicCatalog.RestoreLocationMusic();
                        PlaySafeSound("smallSelect");
                    }
                    else
                    {
                        _previewedMusic = true;
                        DreamMusicCatalog.ApplyTrackSafely(CurrentMusicTrackId);
                        PlaySafeSound("smallSelect");
                    }
                    return;
                }

                foreach (var (archIdx, _, rect) in _archetypeButtons)
                {
                    if (rect.Contains(x, y))
                    {
                        _myArchetypeIdx = archIdx;
                        PersistMyCardProfile();
                        PlaySafeSound("smallSelect");
                        return;
                    }
                }
            }

            // Right column actions (always active regardless of sub-tab)
            if (_newCodeBtnBounds.Contains(x, y))
            {
                if (_catalog.HasActiveBoundDreamForCurrentSave(out string lockedCode))
                {
                    _myDreamCode = lockedCode;
                    Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("album.designer.new_code_locked_tooltip"), HUDMessage.error_type));
                    PlaySafeSound("cancel");
                    return;
                }

                _myDreamCode = _catalog.RegenerateMyDreamCode();
                PersistMyCardProfile();
                PlaySafeSound("shwip");
                return;
            }

            if (_copyMyCodeBtnBounds.Contains(x, y))
            {
                _submissionClient.TryCopyDreamCodeToClipboard(_myDreamCode);
                PlaySafeSound("coin");
                string toast = _helper.Translation.Get("album.details.code_copied", new { code = _myDreamCode });
                Game1.addHUDMessage(new HUDMessage(toast, HUDMessage.newQuest_type));
                return;
            }

            if (_primarySubmitBtnBounds.Contains(x, y))
            {
                if (_submissionClient.IsSubmitting)
                    return;

                string author = (_authorBox.Text ?? string.Empty).Trim();
                string message = (_welcomeBox.Text ?? string.Empty).Trim();
                PersistMyCardProfile();

                bool isOnFarm = Game1.currentLocation is Farm;
                if (isOnFarm)
                {
                    PlaySafeSound("coin");
                    _submissionClient.SubmitCurrentFarm(
                        author,
                        message,
                        _myDreamCode,
                        _myThemeId,
                        _myStampId,
                        new List<string>(_myTags),
                        CurrentMusicTrackId,
                        CurrentHostArchetype,
                        (_tourLineBox.Text ?? string.Empty).Trim());
                }
                else
                {
                    PlaySafeSound("wand");
                    exitThisMenu(playSound: false);
                    _warpToFarmAndSubmit(author, message, _myDreamCode, _myThemeId, _myStampId, new List<string>(_myTags));
                }
                return;
            }

            if (_manageMyFarmsBtnBounds.Contains(x, y))
            {
                PersistMyCardProfile();
                UnselectAllTextBoxes();
                _activeTab = 0;
                _selectedDetailEntry = null;
                _pendingDeleteEntry = null;
                _filterMode = FilterMode.Mine;
                _seasonFilterIdx = 0;
                _searchBox.Text = string.Empty;
                _lastSearchText = string.Empty;
                _currentPage = 0;
                ApplyFilterAndSort();
                RebuildCardGrid();
                PlaySafeSound("smallSelect");
                return;
            }

            if (_openExportsBtnBounds.Contains(x, y))
            {
                PlaySafeSound("smallSelect");
                OpenExportsFolderSafely();
            }
        }

        private void OpenExportsFolderSafely()
        {
            string dir = _exporter.ExportsRootDirectory;
            try
            {
                Directory.CreateDirectory(dir);
                if (Constants.TargetPlatform == GamePlatform.Android)
                {
                    string toast = _helper.Translation.Get("album.export.folder_opened_toast", new { path = dir });
                    Game1.addHUDMessage(new HUDMessage(toast, HUDMessage.newQuest_type));
                    return;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                _monitor.Log($"Could not open Exports folder in file manager: {ex.Message}", LogLevel.Trace);
                string toast = _helper.Translation.Get("album.export.folder_opened_toast", new { path = dir });
                Game1.addHUDMessage(new HUDMessage(toast, HUDMessage.newQuest_type));
            }
        }

        public override void receiveKeyPress(Keys key)
        {
            if (_isZoomingMap)
            {
                if (key == Keys.Escape || key == Keys.Enter || key == Keys.Space)
                {
                    _isZoomingMap = false;
                    PlaySafeSound("bigDeSelect");
                }
                return;
            }

            if (AnyTextBoxSelected())
            {
                if (key == Keys.Escape)
                {
                    UnselectAllTextBoxes();
                    return;
                }

                if (key == Keys.Enter && _deleteConfirmBox.Selected && _pendingDeleteEntry != null)
                {
                    if (DreamDeletionService.IsConfirmationMatch(_pendingDeleteEntry.Snapshot.DreamCode, _deleteConfirmBox.Text))
                        ExecutePendingDeletion();
                    else
                        PlaySafeSound("cancel");
                    return;
                }

                if (key == Keys.Enter && _searchBox.Selected)
                {
                    TryFindByDreamCodeFromSearch();
                    return;
                }

                if (key == Keys.Tab && _activeTab == 1 && _designerSubTab == 0)
                {
                    if (_authorBox.Selected)
                    {
                        _authorBox.Selected = false;
                        _welcomeBox.SelectMe();
                    }
                    else
                    {
                        _welcomeBox.Selected = false;
                        _authorBox.SelectMe();
                    }
                }

                return;
            }

            if (key == Keys.Escape)
            {
                if (_pendingDeleteEntry != null)
                {
                    UnselectAllTextBoxes();
                    _pendingDeleteEntry = null;
                    _deleteConfirmBox.Text = string.Empty;
                    PlaySafeSound("bigDeSelect");
                    return;
                }

                if (_selectedDetailEntry != null)
                {
                    _selectedDetailEntry = null;
                    _pendingReportConfirmCode = null;
                    PlaySafeSound("bigDeSelect");
                    return;
                }

                exitThisMenu();
                return;
            }

            if (_pendingDeleteEntry != null)
                return;

            if (key == Keys.E)
            {
                exitThisMenu();
                return;
            }

            if (key == Keys.Tab)
            {
                PersistMyCardProfile();
                _selectedDetailEntry = null;
                _pendingReportConfirmCode = null;
                _activeTab = _activeTab == 0 ? 1 : 0;
                if (_activeTab == 1)
                    _liveStats = _exporter.GetLiveFarmPreviewStats();
                PlaySafeSound("smallSelect");
                return;
            }

            if (_activeTab == 0 && _selectedDetailEntry == null && TotalPages > 1)
            {
                if (key == Keys.Left && _currentPage > 0)
                {
                    _currentPage--;
                    RebuildCardGrid();
                    PlaySafeSound("shwip");
                }
                else if (key == Keys.Right && _currentPage < TotalPages - 1)
                {
                    _currentPage++;
                    RebuildCardGrid();
                    PlaySafeSound("shwip");
                }
            }
        }

        public override void receiveGamePadButton(Buttons b)
        {
            if (_isZoomingMap)
            {
                if (b == Buttons.B || b == Buttons.A)
                {
                    _isZoomingMap = false;
                    PlaySafeSound("bigDeSelect");
                }
                return;
            }

            if (_pendingDeleteEntry != null)
            {
                if (b == Buttons.B)
                {
                    UnselectAllTextBoxes();
                    _pendingDeleteEntry = null;
                    _deleteConfirmBox.Text = string.Empty;
                    PlaySafeSound("bigDeSelect");
                }
                return;
            }

            if (b == Buttons.B)
            {
                if (_selectedDetailEntry != null)
                {
                    _selectedDetailEntry = null;
                    _pendingReportConfirmCode = null;
                    PlaySafeSound("bigDeSelect");
                    return;
                }

                exitThisMenu();
                return;
            }

            if (b == Buttons.LeftShoulder || b == Buttons.RightShoulder)
            {
                PersistMyCardProfile();
                UnselectAllTextBoxes();
                _selectedDetailEntry = null;
                _pendingReportConfirmCode = null;
                _activeTab = _activeTab == 0 ? 1 : 0;
                if (_activeTab == 1)
                    _liveStats = _exporter.GetLiveFarmPreviewStats();
                PlaySafeSound("smallSelect");
                return;
            }

            if (_activeTab == 0 && _selectedDetailEntry == null && TotalPages > 1)
            {
                if (b == Buttons.DPadLeft && _currentPage > 0)
                {
                    _currentPage--;
                    RebuildCardGrid();
                    PlaySafeSound("shwip");
                }
                else if (b == Buttons.DPadRight && _currentPage < TotalPages - 1)
                {
                    _currentPage++;
                    RebuildCardGrid();
                    PlaySafeSound("shwip");
                }
            }
        }

        public override void draw(SpriteBatch b)
        {
            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.66f);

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

            // Title banner
            string title = _helper.Translation.Get("album.title");
            Vector2 titleSize = Game1.dialogueFont.MeasureString(title);
            Utility.drawTextWithShadow(
                b,
                title,
                Game1.dialogueFont,
                new Vector2(xPositionOnScreen + (width - titleSize.X) / 2f, yPositionOnScreen + 8),
                DreamUiTheme.InkPrimary);

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);

            DrawHeaderControls(b, mx, my);

            if (_activeTab == 0)
            {
                if (_selectedDetailEntry != null)
                    DrawDetailModal(b, _selectedDetailEntry, mx, my);
                else
                    DrawExploreTab(b, mx, my);
            }
            else
            {
                DrawDesignerTab(b, mx, my);
            }

            base.draw(b);

            if (_pendingDeleteEntry != null)
                DrawDeleteConfirmModal(b, _pendingDeleteEntry, mx, my);

            if (_isZoomingMap && _selectedDetailEntry != null)
                DrawMapZoomOverlay(b, _selectedDetailEntry);

            if (!_isZoomingMap && _pendingDeleteEntry == null &&
                (!string.IsNullOrWhiteSpace(_hoverTooltipTitle) || !string.IsNullOrWhiteSpace(_hoverTooltipSubtitle)))
            {
                DreamUiTheme.DrawTooltipBox(b, _hoverTooltipTitle ?? string.Empty, _hoverTooltipSubtitle);
            }

            drawMouse(b);
        }

        private void DrawHeaderControls(SpriteBatch b, int mx, int my)
        {
            string exploreLabel = _helper.Translation.Get("album.tab.explore", new { count = _catalog.Entries.Count });
            string exportLabel = _helper.Translation.Get("album.tab.export");

            DreamUiTheme.DrawStyledButton(
                b, _exploreTabBounds, exploreLabel, Game1.smallFont, ButtonStyle.Tab,
                _exploreTabBounds.Contains(mx, my), isSelected: _activeTab == 0, icon: DreamIconKind.Album, textScale: 0.86f);

            DreamUiTheme.DrawStyledButton(
                b, _exportTabBounds, exportLabel, Game1.smallFont, ButtonStyle.Tab,
                _exportTabBounds.Contains(mx, my), isSelected: _activeTab == 1, icon: DreamIconKind.StarFilled, textScale: 0.86f);

            bool cloudBusy = _submissionClient.IsFetchingCatalog;
            DreamUiTheme.DrawStyledButton(
                b,
                _cloudCatalogBtnBounds,
                _helper.Translation.Get("album.cloud.button"),
                Game1.smallFont,
                _submissionClient.IsCloudOnlineEnabled ? ButtonStyle.Cloud : ButtonStyle.Neutral,
                !cloudBusy && _cloudCatalogBtnBounds.Contains(mx, my),
                isDisabled: cloudBusy,
                icon: DreamIconKind.Cloud,
                textScale: 0.82f);

            DreamUiTheme.DrawStyledButton(
                b,
                _refreshBtnBounds,
                string.Empty,
                Game1.smallFont,
                ButtonStyle.Neutral,
                _refreshBtnBounds.Contains(mx, my),
                icon: DreamIconKind.Refresh,
                textScale: 0.82f);

            bool canDecor = CanUseFreeDecorHere;
            DreamUiTheme.DrawStyledButton(
                b,
                _decorQuickBtnBounds,
                _helper.Translation.Get("album.decor_quick.label"),
                Game1.smallFont,
                ButtonStyle.Accent,
                canDecor && _decorQuickBtnBounds.Contains(mx, my),
                isDisabled: !canDecor,
                icon: DreamIconKind.Brush,
                textScale: 0.80f);
        }

        private void DrawExploreTab(SpriteBatch b, int mx, int my)
        {
            // Band 2 Row 1: Search Box + Find Code + Sort + Surprise Me
            _searchBox.Draw(b, drawShadow: false);
            if (string.IsNullOrEmpty(_searchBox.Text) && !_searchBox.Selected)
            {
                DreamUiTheme.DrawEllipsisText(
                    b,
                    Game1.smallFont,
                    _helper.Translation.Get("album.search.placeholder"),
                    new Vector2(_searchBox.X + 14, _searchBox.Y + 12),
                    _searchBox.Width - 28,
                    DreamUiTheme.InkSecondary,
                    scale: 0.84f);
            }

            DreamUiTheme.DrawStyledButton(
                b, _findCodeBtnBounds, _helper.Translation.Get("album.search.code_button"),
                Game1.smallFont, ButtonStyle.Primary, _findCodeBtnBounds.Contains(mx, my), icon: DreamIconKind.Zoom, textScale: 0.80f);

            string sortText = _sortMode switch
            {
                SortMode.Alphabetical => _helper.Translation.Get("album.sort.az"),
                SortMode.Favorites => _helper.Translation.Get("album.sort.favorites"),
                _ => _helper.Translation.Get("album.sort.recent")
            };
            DreamUiTheme.DrawStyledButton(
                b, _sortBtnBounds, sortText,
                Game1.smallFont, ButtonStyle.Neutral, _sortBtnBounds.Contains(mx, my), textScale: 0.78f);

            DreamUiTheme.DrawStyledButton(
                b, _surpriseBtnBounds, _helper.Translation.Get("album.surprise.button"),
                Game1.smallFont, ButtonStyle.Accent, _surpriseBtnBounds.Contains(mx, my), icon: DreamIconKind.Dice, textScale: 0.78f);

            // Band 2 Row 2: Filter chips
            foreach (var (mode, key, icon, rect) in _filterChips)
            {
                DreamUiTheme.DrawStyledButton(
                    b, rect, _helper.Translation.Get(key),
                    Game1.smallFont, ButtonStyle.Chip, rect.Contains(mx, my), isSelected: _filterMode == mode, icon: icon, textScale: 0.78f);
            }

            string seasonChipText = _seasonFilterIdx == 0
                ? _helper.Translation.Get("album.filter.season_all").ToString()
                : _helper.Translation.Get("album.filter.season_value", new { season = LocalizeSeason(SeasonCycle[_seasonFilterIdx]) }).ToString();
            DreamUiTheme.DrawStyledButton(
                b, _chipSeasonBounds, seasonChipText,
                Game1.smallFont, ButtonStyle.Chip, _chipSeasonBounds.Contains(mx, my), isSelected: _seasonFilterIdx != 0, textScale: 0.76f);

            if (_cardLayouts.Count == 0)
            {
                var emptyRect = new Rectangle(xPositionOnScreen + 80, yPositionOnScreen + height / 2 - 20, width - 160, 100);
                DreamUiTheme.DrawWrappedText(b, Game1.dialogueFont, _helper.Translation.Get("album.empty"), emptyRect, DreamUiTheme.InkSecondary, maxLines: 3, scale: 0.90f);
                DrawCloudBannerIfActive(b);
                return;
            }

            foreach (CardLayout card in _cardLayouts)
                DrawThemedPostcard(b, card, mx, my);

            DrawPagination(b, mx, my);
            DrawCloudBannerIfActive(b);
        }

        private void DrawThemedPostcard(SpriteBatch b, CardLayout card, int mx, int my)
        {
            DreamCatalogEntry entry = card.Entry;
            DreamFarmSnapshot snap = entry.Snapshot;
            DreamCardThemePalette palette = DreamCardRenderer.GetPalette(snap.CardThemeId);

            bool isHovered = card.CardBounds.Contains(mx, my);
            int liftY = isHovered ? -3 : 0;

            Rectangle drawCard = new(card.CardBounds.X, card.CardBounds.Y + liftY, card.CardBounds.Width, card.CardBounds.Height);
            Rectangle drawPreview = new(card.PreviewBounds.X, card.PreviewBounds.Y + liftY, card.PreviewBounds.Width, card.PreviewBounds.Height);
            Rectangle drawStar = new(card.StarButtonBounds.X, card.StarButtonBounds.Y + liftY, card.StarButtonBounds.Width, card.StarButtonBounds.Height);
            Rectangle drawVisit = new(card.VisitButtonBounds.X, card.VisitButtonBounds.Y + liftY, card.VisitButtonBounds.Width, card.VisitButtonBounds.Height);

            DreamCardRenderer.DrawCardFrame(b, drawCard, palette, stampId: null, stampSize: 0, isHovered: isHovered);

            string placeholderText = entry.IsCloudStub
                ? _helper.Translation.Get("album.cloud.tap_to_download").ToString()
                : _helper.Translation.Get("album.card.no_preview").ToString();

            DreamCardRenderer.DrawPolaroidPreview(
                b,
                drawPreview,
                entry.GetPreviewTexture(_monitor),
                palette,
                placeholderText,
                preserveFullImage: false);

            // Top-left photo badges (House / Cloud / Mine)
            int bx = drawPreview.X + 5;
            int by = drawPreview.Y + 5;

            if (entry.HasHouseInterior)
            {
                var hRect = new Rectangle(bx, by, 22, 20);
                b.Draw(Game1.staminaRect, hRect, DreamUiTheme.GreenAction * 0.94f);
                DreamPixelIcons.Draw(b, DreamIconKind.Home, new Rectangle(hRect.X + 4, hRect.Y + 3, 14, 14), Color.White);
                bx += 25;
            }

            if (entry.IsOwnedByPlayer || entry.IsLocalExport)
            {
                string mineText = _helper.Translation.Get("album.card.mine_badge");
                int mW = (int)(Game1.smallFont.MeasureString(mineText).X * 0.70f) + 12;
                DrawBadge(b, new Rectangle(bx, by, mW, 20), mineText, new Color(186, 114, 30), Color.White, 0.70f);
                bx += mW + 4;
            }
            else if (entry.IsCloudOrigin)
            {
                string cloudText = _helper.Translation.Get("cloud.badge");
                int cW = (int)(Game1.smallFont.MeasureString(cloudText).X * 0.70f) + 24;
                var cRect = new Rectangle(bx, by, cW, 20);
                b.Draw(Game1.staminaRect, cRect, DreamUiTheme.CloudBlue * 0.95f);
                DreamPixelIcons.Draw(b, DreamIconKind.Cloud, new Rectangle(cRect.X + 4, cRect.Y + 3, 13, 13), Color.White);
                b.DrawString(Game1.smallFont, cloudText, new Vector2(cRect.X + 20, cRect.Y + 1), Color.White, 0f, Vector2.Zero, 0.70f, SpriteEffects.None, 0f);
            }

            // Favorite star top-right of photo
            bool isFav = _catalog.IsFavorite(snap.Id);
            bool starHover = card.StarButtonBounds.Contains(mx, my);
            b.Draw(Game1.staminaRect, drawStar, new Color(30, 22, 16) * (starHover ? 0.92f : 0.72f));
            DreamPixelIcons.Draw(
                b,
                isFav ? DreamIconKind.StarFilled : DreamIconKind.StarOutline,
                new Rectangle(drawStar.X + 3, drawStar.Y + 3, 18, 18),
                isFav ? new Color(255, 218, 66) : new Color(240, 232, 216));

            // Season pill bottom-left of photo
            string seasonLabel = LocalizeSeason(snap.Season);
            int sW = (int)(Game1.smallFont.MeasureString(seasonLabel).X * 0.70f) + 12;
            DrawBadge(b, new Rectangle(drawPreview.X + 5, drawPreview.Bottom - 23, sW, 19), seasonLabel, GetSeasonColor(snap.Season), Color.White, 0.70f);

            // Visited stamp bottom-right of photo
            if (_catalog.IsVisited(snap.Id))
            {
                string visitedText = _helper.Translation.Get("album.card.visited_badge");
                int vW = (int)(Game1.smallFont.MeasureString(visitedText).X * 0.68f) + 20;
                var vRect = new Rectangle(drawPreview.Right - vW - 5, drawPreview.Bottom - 23, vW, 19);
                b.Draw(Game1.staminaRect, vRect, DreamUiTheme.GreenAction * 0.94f);
                DreamPixelIcons.Draw(b, DreamIconKind.Check, new Rectangle(vRect.X + 3, vRect.Y + 3, 13, 13), Color.White);
                b.DrawString(Game1.smallFont, visitedText, new Vector2(vRect.X + 18, vRect.Y + 1), Color.White, 0f, Vector2.Zero, 0.68f, SpriteEffects.None, 0f);
            }

            // Bottom info zone inside card (generous 12px padding + stamp medallion right)
            int infoX = drawCard.X + 12;
            int infoW = drawCard.Width - 24;
            int curY = drawPreview.Bottom + 8;

            // Small crisp postal stamp medallion aligned top-right of text zone
            int stampBox = 26;
            Rectangle stampMed = new(drawCard.Right - 12 - stampBox, curY, stampBox, stampBox);
            b.Draw(Game1.staminaRect, new Rectangle(stampMed.X - 1, stampMed.Y - 1, stampMed.Width + 2, stampMed.Height + 2), palette.InnerBorder);
            b.Draw(Game1.staminaRect, stampMed, palette.StampMedallionBg);
            Texture2D? stampTex = DreamCardRenderer.GetStampTexture(snap.CardStampId);
            if (stampTex != null && !stampTex.IsDisposed)
                b.Draw(stampTex, new Rectangle(stampMed.X + 3, stampMed.Y + 3, stampBox - 6, stampBox - 6), Color.White);

            int textMaxW = Math.Max(80, infoW - stampBox - 10);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, snap.FarmName, new Vector2(infoX, curY - 1), textMaxW, palette.TitleColor, scale: 0.92f);
            curY += 23;

            string authorMeta = $"@{snap.AuthorName} · {LocalizeFarmType(snap.FarmTypeId)}";
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, authorMeta, new Vector2(infoX, curY), infoW, palette.AccentTextColor, scale: 0.76f);
            curY += 21;

            if (curY + 22 < drawVisit.Y - 4)
            {
                DreamCardRenderer.DrawTagChips(b, infoX, curY, infoW, snap.CardTags, palette, LocalizeTag, 0.68f);
            }

            // Bottom row: High-contrast DreamCode plaque left + Visit button right
            int plaqueW = Math.Max(108, drawVisit.X - infoX - 8);
            DreamCardRenderer.DrawCodePlaque(b, new Rectangle(infoX, drawVisit.Y + 1, plaqueW, drawVisit.Height - 2), snap.DreamCode, palette, 0.76f);

            DreamUiTheme.DrawStyledButton(
                b,
                drawVisit,
                _helper.Translation.Get("album.card.visit_button"),
                Game1.smallFont,
                ButtonStyle.Action,
                card.VisitButtonBounds.Contains(mx, my),
                icon: DreamIconKind.Bus,
                textScale: 0.76f);
        }

        private void DrawDetailModal(SpriteBatch b, DreamCatalogEntry entry, int mx, int my)
        {
            DreamFarmSnapshot snap = entry.Snapshot;
            DreamCardThemePalette palette = DreamCardRenderer.GetPalette(snap.CardThemeId);

            int panelX = xPositionOnScreen + 28;
            int panelY = _exploreTabBounds.Bottom + 14;
            int panelW = width - 56;
            int panelH = _detailBackBtnBounds.Y - panelY - 14;

            DreamCardRenderer.DrawCardFrame(b, new Rectangle(panelX, panelY, panelW, panelH), palette, snap.CardStampId, stampSize: 36);

            int innerPad = 18;
            int colGap = 20;
            int leftW = (int)((panelW - innerPad * 2 - colGap) * 0.54f);
            int rightX = panelX + innerPad + leftW + colGap;
            int rightW = panelX + panelW - innerPad - rightX;

            // LEFT COLUMN (~54%): Large aerial photo + Zoom button + Welcome message parchment + Code plaque + Copy
            int lx = panelX + innerPad;
            int ly = panelY + innerPad;
            int photoH = Math.Clamp(panelH - 168, 180, 310);
            _detailPhotoBounds = new Rectangle(lx, ly, leftW, photoH);

            Texture2D? previewTex = entry.GetPreviewTexture(_monitor);
            DreamCardRenderer.DrawPolaroidPreview(
                b,
                _detailPhotoBounds,
                previewTex,
                palette,
                _helper.Translation.Get("album.card.no_preview"),
                preserveFullImage: true);

            // Season & Cloud/Mine badges top-left of big photo
            string seasonLabel = LocalizeSeason(snap.Season);
            int sw = (int)(Game1.smallFont.MeasureString(seasonLabel).X * 0.80f) + 16;
            DrawBadge(b, new Rectangle(_detailPhotoBounds.X + 8, _detailPhotoBounds.Y + 8, sw, 24), seasonLabel, GetSeasonColor(snap.Season), Color.White, 0.80f);

            // Overlay Zoom button bottom-right of photo
            int zoomW = 148;
            _detailZoomBtnBounds = new Rectangle(_detailPhotoBounds.Right - zoomW - 8, _detailPhotoBounds.Bottom - 36, zoomW, 30);
            if (previewTex != null && !previewTex.IsDisposed)
            {
                DreamUiTheme.DrawStyledButton(
                    b,
                    _detailZoomBtnBounds,
                    _helper.Translation.Get("album.details.zoom_button"),
                    Game1.smallFont,
                    ButtonStyle.Primary,
                    _detailZoomBtnBounds.Contains(mx, my),
                    icon: DreamIconKind.Zoom,
                    textScale: 0.76f);
            }

            // Welcome message parchment card below photo
            int msgY = _detailPhotoBounds.Bottom + 14;
            int msgH = Math.Max(62, panelY + panelH - innerPad - 46 - msgY);
            var msgBox = new Rectangle(lx, msgY, leftW, msgH);
            DreamUiTheme.DrawPanelBox(b, msgBox, DreamUiTheme.CardCream, palette.InnerBorder, borderThickness: 2, withShadow: false);
            DreamUiTheme.DrawWrappedText(
                b,
                Game1.smallFont,
                $"\"{snap.WelcomeMessage}\"",
                new Rectangle(msgBox.X + 12, msgBox.Y + 8, msgBox.Width - 24, msgBox.Height - 14),
                DreamUiTheme.InkPrimary,
                maxLines: 3,
                scale: 0.84f);

            // Large DreamCode plaque + Copy button at bottom of left column
            int codeY = msgBox.Bottom + 10;
            int copyBtnW = 128;
            _detailCopyCodeInlineBtnBounds = new Rectangle(lx + leftW - copyBtnW, codeY, copyBtnW, 34);
            var plaqueRect = new Rectangle(lx, codeY, leftW - copyBtnW - 10, 34);
            DreamCardRenderer.DrawCodePlaque(b, plaqueRect, snap.DreamCode, palette, 0.90f);
            DreamUiTheme.DrawStyledButton(
                b,
                _detailCopyCodeInlineBtnBounds,
                _helper.Translation.Get("album.designer.copy_short"),
                Game1.smallFont,
                ButtonStyle.Cloud,
                _detailCopyCodeInlineBtnBounds.Contains(mx, my),
                icon: DreamIconKind.Album,
                textScale: 0.80f);

            // RIGHT COLUMN (~46%): Title + Host/Style Block + 2x3 Summary Grid + Mods Box
            int curY = panelY + 14;
            DreamUiTheme.DrawEllipsisText(b, Game1.dialogueFont, snap.FarmName, new Vector2(rightX, curY), Math.Max(140, rightW - 56), palette.TitleColor, scale: 0.92f);
            curY += 42;

            // Block 1: Host & Style
            string archKey = $"host.archetype.{DreamHostAppearance.NormalizeArchetype(snap.HostAppearance?.PersonalityArchetype)}";
            string hostBlockLine1 = $"@{snap.AuthorName}  ·  {LocalizeFarmType(snap.FarmTypeId)}";
            string hostBlockLine2 = $"{_helper.Translation.Get("album.details.section_host")}: {_helper.Translation.Get(archKey)}";

            var hostBox = new Rectangle(rightX, curY, rightW, 64);
            DreamUiTheme.DrawPanelBox(b, hostBox, DreamUiTheme.CardCream, palette.InnerBorder, borderThickness: 2, withShadow: false);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, hostBlockLine1, new Vector2(hostBox.X + 10, hostBox.Y + 7), hostBox.Width - 20, DreamUiTheme.InkPrimary, scale: 0.84f);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, hostBlockLine2, new Vector2(hostBox.X + 10, hostBox.Y + 34), hostBox.Width - 20, DreamUiTheme.InkSecondary, scale: 0.78f);
            curY = hostBox.Bottom + 10;

            int tagsH = DreamCardRenderer.DrawTagChips(b, rightX, curY, rightW, snap.CardTags, palette, LocalizeTag, 0.74f);
            if (tagsH > 0)
                curY += tagsH + 10;

            // Block 2: 2x3 Visual Summary Pills
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _helper.Translation.Get("album.details.section_summary"), new Vector2(rightX, curY), rightW, palette.AccentTextColor, scale: 0.80f);
            curY += 22;

            int pillGapX = 8;
            int pillGapY = 7;
            int pillW = (rightW - pillGapX) / 2;
            int pillH = 29;

            int decorTotal = (snap.FreeDecor?.Count ?? 0) + (snap.HouseInterior?.FreeDecor?.Count ?? 0);
            if (snap.ShedInteriors != null)
            {
                foreach (DreamInteriorSnapshot shed in snap.ShedInteriors)
                    decorTotal += shed.FreeDecor?.Count ?? 0;
            }

            string houseShort = entry.HasHouseInterior ? "OK" : "-";
            string musicName = DreamMusicCatalog.GetDisplayName(_helper, snap.MusicTrackId);

            string[] summaryPills =
            {
                _helper.Translation.Get("album.details.stats_buildings", new { count = entry.BuildingsCount }),
                _helper.Translation.Get("album.details.stats_crops", new { count = entry.CropsCount }),
                _helper.Translation.Get("album.details.stat_interiors", new { house = houseShort, sheds = entry.ShedsCount }),
                _helper.Translation.Get("album.details.stat_decor", new { count = decorTotal }),
                _helper.Translation.Get("album.details.stat_music", new { track = musicName }),
                _helper.Translation.Get("album.details.stat_compat", new { percent = entry.CompatibilityPercent })
            };

            for (int i = 0; i < summaryPills.Length; i++)
            {
                int col = i % 2;
                int row = i / 2;
                var pillRect = new Rectangle(rightX + col * (pillW + pillGapX), curY + row * (pillH + pillGapY), pillW, pillH);
                DrawThemedStatChip(b, pillRect, summaryPills[i], palette);
            }

            curY += 3 * (pillH + pillGapY) + 6;

            // Block 3: Detected Mods box
            int modsBoxH = Math.Max(54, panelY + panelH - innerPad - curY);
            var modsBox = new Rectangle(rightX, curY, rightW, modsBoxH);
            DreamUiTheme.DrawPanelBox(b, modsBox, DreamUiTheme.CardCream, palette.InnerBorder, borderThickness: 2, withShadow: false);

            List<(string ModName, bool Installed)> detectedMods = _catalog.GetDetectedModsStatus(entry);
            string modsPrefix = _helper.Translation.Get("album.details.mods_label");
            if (detectedMods.Count == 0)
            {
                string vanillaLine = $"{modsPrefix} {_helper.Translation.Get("album.details.mods_vanilla")}";
                DreamUiTheme.DrawWrappedText(
                    b, Game1.smallFont, vanillaLine,
                    new Rectangle(modsBox.X + 10, modsBox.Y + 8, modsBox.Width - 20, modsBox.Height - 14),
                    DreamUiTheme.GreenAction, maxLines: 3, scale: 0.78f);
            }
            else
            {
                var parts = new List<string>();
                foreach (var (modName, installed) in detectedMods)
                    parts.Add((installed ? "[OK] " : "[opt] ") + modName);

                string modsSummary = $"{modsPrefix} {string.Join(", ", parts)}";
                DreamUiTheme.DrawWrappedText(
                    b, Game1.smallFont, modsSummary,
                    new Rectangle(modsBox.X + 10, modsBox.Y + 8, modsBox.Width - 20, modsBox.Height - 14),
                    DreamUiTheme.InkPrimary, maxLines: 3, scale: 0.75f);
            }

            // BOTTOM ACTION BAR (zero overlap)
            DreamUiTheme.DrawStyledButton(
                b, _detailBackBtnBounds, _helper.Translation.Get("album.details.back"),
                Game1.smallFont, ButtonStyle.Neutral, _detailBackBtnBounds.Contains(mx, my), textScale: 0.84f);

            bool isFav = _catalog.IsFavorite(snap.Id);
            DreamUiTheme.DrawStyledButton(
                b, _detailFavBtnBounds,
                _helper.Translation.Get(isFav ? "album.details.favorited" : "album.details.favorite"),
                Game1.smallFont, isFav ? ButtonStyle.Primary : ButtonStyle.Secondary,
                _detailFavBtnBounds.Contains(mx, my), isSelected: isFav,
                icon: isFav ? DreamIconKind.StarFilled : DreamIconKind.StarOutline, textScale: 0.82f);

            if (entry.IsOwnedByPlayer || entry.IsLocalExport)
            {
                DreamUiTheme.DrawStyledButton(
                    b, _detailSecondaryActionBtnBounds, _helper.Translation.Get("album.details.delete_button"),
                    Game1.smallFont, ButtonStyle.Danger, _detailSecondaryActionBtnBounds.Contains(mx, my),
                    icon: DreamIconKind.Trash, textScale: 0.82f);
            }
            else if (entry.IsCloudOrigin)
            {
                bool alreadyReported = _submissionClient.HasReportedInSession(snap.DreamCode);
                bool awaitingConfirm = !alreadyReported && string.Equals(_pendingReportConfirmCode, snap.DreamCode, StringComparison.OrdinalIgnoreCase);
                string repLabel = alreadyReported
                    ? _helper.Translation.Get("album.details.reported_button").ToString()
                    : (awaitingConfirm
                        ? _helper.Translation.Get("album.details.report_confirm").ToString()
                        : _helper.Translation.Get("album.details.report_button").ToString());

                DreamUiTheme.DrawStyledButton(
                    b, _detailSecondaryActionBtnBounds, repLabel,
                    Game1.smallFont, awaitingConfirm ? ButtonStyle.Danger : ButtonStyle.Secondary,
                    !alreadyReported && _detailSecondaryActionBtnBounds.Contains(mx, my),
                    isDisabled: alreadyReported, icon: DreamIconKind.Flag, textScale: 0.80f);
            }

            DreamUiTheme.DrawStyledButton(
                b, _detailVisitBtnBounds, _helper.Translation.Get("album.card.board_button"),
                Game1.smallFont, ButtonStyle.Action, _detailVisitBtnBounds.Contains(mx, my),
                icon: DreamIconKind.Bus, textScale: 0.88f);
        }

        private void DrawMapZoomOverlay(SpriteBatch b, DreamCatalogEntry entry)
        {
            int vw = Game1.uiViewport.Width;
            int vh = Game1.uiViewport.Height;

            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, vw, vh), Color.Black * 0.86f);

            int boxW = Math.Clamp((int)(vw * 0.86f), 600, vw - 48);
            int boxH = Math.Clamp((int)(vh * 0.86f), 440, vh - 48);
            int boxX = (vw - boxW) / 2;
            int boxY = (vh - boxH) / 2;

            DreamUiTheme.DrawPanelBox(b, new Rectangle(boxX, boxY, boxW, boxH), DreamUiTheme.ParchmentMain, DreamUiTheme.WoodBorder, borderThickness: 4, withShadow: true);

            string header = $"{entry.Snapshot.FarmName}  ·  @{entry.Snapshot.AuthorName}  ·  {entry.Snapshot.DreamCode}";
            DreamUiTheme.DrawEllipsisText(b, Game1.dialogueFont, header, new Vector2(boxX + 20, boxY + 10), boxW - 40, DreamUiTheme.InkPrimary, scale: 0.86f);

            var imgRect = new Rectangle(boxX + 18, boxY + 54, boxW - 36, boxH - 94);
            DreamCardThemePalette pal = DreamCardRenderer.GetPalette(entry.Snapshot.CardThemeId);
            DreamCardRenderer.DrawPolaroidPreview(
                b, imgRect, entry.GetPreviewTexture(_monitor), pal,
                _helper.Translation.Get("album.card.no_preview"), preserveFullImage: true);

            string hint = _helper.Translation.Get("album.details.zoom_hint");
            Vector2 hsz = Game1.smallFont.MeasureString(hint) * 0.82f;
            b.DrawString(Game1.smallFont, hint, new Vector2(boxX + (boxW - hsz.X) / 2f, boxY + boxH - 32), DreamUiTheme.InkSecondary, 0f, Vector2.Zero, 0.82f, SpriteEffects.None, 0f);
        }

        private void DrawDeleteConfirmModal(SpriteBatch b, DreamCatalogEntry entry, int mx, int my)
        {
            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.72f);

            IClickableMenu.drawTextureBox(
                b,
                Game1.menuTexture,
                new Rectangle(0, 256, 60, 60),
                _deleteModalBounds.X,
                _deleteModalBounds.Y,
                _deleteModalBounds.Width,
                _deleteModalBounds.Height,
                Color.White,
                1f,
                drawShadow: true);

            int innerX = _deleteModalBounds.X + 28;
            int innerW = _deleteModalBounds.Width - 56;
            int curY = _deleteModalBounds.Y + 20;

            string title = _helper.Translation.Get("album.delete.title");
            Utility.drawTextWithShadow(b, title, Game1.dialogueFont, new Vector2(innerX, curY), DreamUiTheme.RedAlert);
            curY += 44;

            string farmHeader = $"{entry.Snapshot.FarmName}  [{entry.Snapshot.DreamCode}]";
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, farmHeader, new Vector2(innerX, curY + 5), Math.Max(160, innerW - _delCopyCodeBtnBounds.Width - 14), DreamUiTheme.InkPrimary, scale: 0.90f);

            DreamUiTheme.DrawStyledButton(
                b, _delCopyCodeBtnBounds, _helper.Translation.Get("album.details.copy_code"),
                Game1.smallFont, ButtonStyle.Cloud, _delCopyCodeBtnBounds.Contains(mx, my), icon: DreamIconKind.Album, textScale: 0.78f);

            curY += 44;

            DreamUiTheme.DrawWrappedText(
                b, Game1.smallFont,
                _helper.Translation.Get("album.delete.prompt", new { code = entry.Snapshot.DreamCode }),
                new Rectangle(innerX, curY, innerW, 64),
                DreamUiTheme.InkSecondary, maxLines: 3, scale: 0.84f);

            _deleteConfirmBox.Draw(b, drawShadow: false);
            if (string.IsNullOrEmpty(_deleteConfirmBox.Text) && !_deleteConfirmBox.Selected)
            {
                DreamUiTheme.DrawEllipsisText(
                    b, Game1.smallFont, _helper.Translation.Get("album.delete.placeholder"),
                    new Vector2(_deleteConfirmBox.X + 12, _deleteConfirmBox.Y + 12),
                    _deleteConfirmBox.Width - 24, DreamUiTheme.InkSecondary, scale: 0.82f);
            }

            bool isMatch = DreamDeletionService.IsConfirmationMatch(entry.Snapshot.DreamCode, _deleteConfirmBox.Text);

            DreamUiTheme.DrawStyledButton(
                b, _delCancelBtnBounds, _helper.Translation.Get("album.delete.cancel"),
                Game1.smallFont, ButtonStyle.Neutral, _delCancelBtnBounds.Contains(mx, my), textScale: 0.84f);

            DreamUiTheme.DrawStyledButton(
                b, _delConfirmBtnBounds, _helper.Translation.Get("album.delete.confirm"),
                Game1.smallFont, ButtonStyle.Danger, isMatch && _delConfirmBtnBounds.Contains(mx, my),
                isDisabled: !isMatch, icon: DreamIconKind.Trash, textScale: 0.84f);
        }

        private void DrawDesignerTab(SpriteBatch b, int mx, int my)
        {
            int innerX = xPositionOnScreen + 28;
            int innerW = width - 56;
            int panelY = _exploreTabBounds.Bottom + 14;
            int panelH = yPositionOnScreen + height - 22 - panelY;
            int leftW = (int)(innerW * 0.52f);

            // Left Column Parchment Panel
            var leftPanel = new Rectangle(innerX, panelY, leftW, panelH);
            DreamUiTheme.DrawPanelBox(b, leftPanel, DreamUiTheme.ParchmentMain, DreamUiTheme.WoodBorder, borderThickness: 3, withShadow: false);

            // Sub-tab buttons inside left column
            DreamUiTheme.DrawStyledButton(
                b, _subTabCardBounds, _helper.Translation.Get("album.designer.subtab_card"),
                Game1.smallFont, ButtonStyle.Tab, _subTabCardBounds.Contains(mx, my), isSelected: _designerSubTab == 0, icon: DreamIconKind.Album, textScale: 0.82f);

            DreamUiTheme.DrawStyledButton(
                b, _subTabHostBounds, _helper.Translation.Get("album.designer.subtab_host"),
                Game1.smallFont, ButtonStyle.Tab, _subTabHostBounds.Contains(mx, my), isSelected: _designerSubTab == 1, icon: DreamIconKind.Music, textScale: 0.82f);

            if (_designerSubTab == 0)
                DrawDesignerCardSubTab(b, mx, my);
            else
                DrawDesignerHostSubTab(b, mx, my);

            // RIGHT COLUMN: Live Preview + Code Plaque Row + Hero Submit + Bottom Utility Row
            DreamUiTheme.DrawEllipsisText(
                b, Game1.smallFont, _helper.Translation.Get("album.designer.live_preview"),
                new Vector2(_liveCardBounds.X, _liveCardBounds.Y - 26),
                Math.Max(140, _liveCardBounds.Width - 190), DreamUiTheme.TealAction, scale: 0.88f);

            bool cloudOn = _submissionClient.IsCloudOnlineEnabled;
            string srvLabel = _helper.Translation.Get(cloudOn ? "album.designer.server_connected" : "album.designer.server_offline");
            int srvW = (int)(Game1.smallFont.MeasureString(srvLabel).X * 0.72f) + 28;
            var srvRect = new Rectangle(_liveCardBounds.Right - srvW, _liveCardBounds.Y - 26, srvW, 22);
            b.Draw(Game1.staminaRect, srvRect, cloudOn ? DreamUiTheme.GreenAction : DreamUiTheme.InkSecondary);
            DreamPixelIcons.Draw(b, DreamIconKind.Cloud, new Rectangle(srvRect.X + 5, srvRect.Y + 4, 14, 14), Color.White);
            b.DrawString(Game1.smallFont, srvLabel, new Vector2(srvRect.X + 23, srvRect.Y + 2), Color.White, 0f, Vector2.Zero, 0.72f, SpriteEffects.None, 0f);

            DrawLivePreviewCard(b);

            // Code plaque + Copy + New (1-farm-per-save lock)
            bool hasBoundFarm = _catalog.HasActiveBoundDreamForCurrentSave(out string boundCode);
            if (hasBoundFarm)
                _myDreamCode = boundCode;

            DreamCardThemePalette myPal = DreamCardRenderer.GetPalette(_myThemeId);
            DreamCardRenderer.DrawCodePlaque(b, _myCodePlaqueBounds, _myDreamCode, myPal, 0.90f);

            DreamUiTheme.DrawStyledButton(
                b, _copyMyCodeBtnBounds, _helper.Translation.Get("album.designer.copy_short"),
                Game1.smallFont, ButtonStyle.Cloud, _copyMyCodeBtnBounds.Contains(mx, my), icon: DreamIconKind.Album, textScale: 0.78f);

            DreamUiTheme.DrawStyledButton(
                b, _newCodeBtnBounds, _helper.Translation.Get("album.designer.new_short"),
                Game1.smallFont, ButtonStyle.Accent, !hasBoundFarm && _newCodeBtnBounds.Contains(mx, my),
                isDisabled: hasBoundFarm, icon: DreamIconKind.Dice, textScale: 0.78f);

            // Giant Hero Submit / Update Button
            bool isOnFarm = Game1.currentLocation is Farm;
            bool submitting = _submissionClient.IsSubmitting;

            string primaryLabel;
            ButtonStyle primaryStyle;
            DreamIconKind primaryIcon;
            if (submitting)
            {
                int dots = (int)((ModEntry.CurrentTick / 20) % 4);
                primaryLabel = _helper.Translation.Get("album.designer.submitting").ToString().TrimEnd('.') + new string('.', dots);
                primaryStyle = ButtonStyle.Neutral;
                primaryIcon = DreamIconKind.Cloud;
            }
            else if (isOnFarm)
            {
                primaryLabel = _helper.Translation.Get(hasBoundFarm ? "album.designer.update_farm" : "album.designer.upload_1click");
                primaryStyle = hasBoundFarm ? ButtonStyle.Primary : ButtonStyle.Action;
                primaryIcon = cloudOn ? DreamIconKind.Cloud : DreamIconKind.Camera;
            }
            else
            {
                primaryLabel = _helper.Translation.Get("album.designer.warp_and_submit");
                primaryStyle = ButtonStyle.Primary;
                primaryIcon = DreamIconKind.Bus;
            }

            DreamUiTheme.DrawStyledButton(
                b, _primarySubmitBtnBounds, primaryLabel, Game1.smallFont, primaryStyle,
                !submitting && _primarySubmitBtnBounds.Contains(mx, my), isDisabled: submitting, icon: primaryIcon, textScale: 0.88f);

            // Discrete 1-farm-per-save info / live status line below primary button
            string statusLine = !string.IsNullOrWhiteSpace(_submissionClient.LastStatusMessage)
                ? _submissionClient.LastStatusMessage
                : (hasBoundFarm
                    ? _helper.Translation.Get("album.designer.one_per_save_hint").ToString()
                    : (isOnFarm
                        ? _helper.Translation.Get("album.designer.one_per_save_hint").ToString()
                        : _helper.Translation.Get("album.designer.warp_hint").ToString()));
            Color stColor = !string.IsNullOrWhiteSpace(_submissionClient.LastStatusMessage) && _submissionClient.LastStatusSuccess
                ? DreamUiTheme.GreenAction
                : DreamUiTheme.InkSecondary;
            DreamUiTheme.DrawEllipsisText(
                b, Game1.smallFont, statusLine,
                new Vector2(_liveCardBounds.X, _primarySubmitBtnBounds.Bottom + 9),
                _liveCardBounds.Width, stColor, scale: 0.76f);

            // Bottom utility row: My Farms (N) + Open Exports
            string myFarmsText = _helper.Translation.Get("album.designer.my_farms_short", new { count = _catalog.CountMyOwnedFarms() });
            DreamUiTheme.DrawStyledButton(
                b, _manageMyFarmsBtnBounds, myFarmsText, Game1.smallFont, ButtonStyle.Secondary,
                _manageMyFarmsBtnBounds.Contains(mx, my), icon: DreamIconKind.Trash, textScale: 0.80f);

            DreamUiTheme.DrawStyledButton(
                b, _openExportsBtnBounds, _helper.Translation.Get("album.export.open_folder"),
                Game1.smallFont, ButtonStyle.Neutral, _openExportsBtnBounds.Contains(mx, my), icon: DreamIconKind.Album, textScale: 0.80f);
        }

        private void DrawDesignerCardSubTab(SpriteBatch b, int mx, int my)
        {
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _helper.Translation.Get("album.export.author_label"), new Vector2(_authorBox.X, _authorBox.Y - 22), _authorBox.Width, DreamUiTheme.InkPrimary, scale: 0.80f);
            _authorBox.Draw(b, drawShadow: false);

            int msgLen = _welcomeBox.Text?.Length ?? 0;
            string msgLabel = _helper.Translation.Get("album.export.message_label", new { count = msgLen, max = DreamCardProfile.MaxWelcomeLength });
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, msgLabel, new Vector2(_welcomeBox.X, _welcomeBox.Y - 22), _welcomeBox.Width, DreamUiTheme.InkPrimary, scale: 0.80f);
            _welcomeBox.Draw(b, drawShadow: false);

            if (_themeSwatches.Count > 0)
            {
                DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _helper.Translation.Get("album.designer.step2"), new Vector2(_themeSwatches[0].Bounds.X, _themeSwatches[0].Bounds.Y - 24), _authorBox.Width, DreamUiTheme.TealAction, scale: 0.82f);
            }

            foreach (var (themeId, rect) in _themeSwatches)
            {
                DreamCardThemePalette pal = DreamCardRenderer.GetPalette(themeId);
                bool selected = string.Equals(_myThemeId, themeId, StringComparison.OrdinalIgnoreCase);
                bool hovered = rect.Contains(mx, my);

                Color borderCol = selected ? DreamUiTheme.GoldAccent : (hovered ? Color.White : pal.OuterFrame);
                int pad = selected ? 3 : 2;
                b.Draw(Game1.staminaRect, new Rectangle(rect.X - pad, rect.Y - pad, rect.Width + pad * 2, rect.Height + pad * 2), borderCol);
                b.Draw(Game1.staminaRect, rect, pal.SwatchPrimary);
                b.Draw(Game1.staminaRect, new Rectangle(rect.X + 4, rect.Bottom - 9, rect.Width - 8, 6), pal.CodeRibbonBg);
            }

            if (_stampButtons.Count > 0)
            {
                DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _helper.Translation.Get("album.designer.step3"), new Vector2(_stampButtons[0].Bounds.X, _stampButtons[0].Bounds.Y - 24), _authorBox.Width, DreamUiTheme.TealAction, scale: 0.82f);
            }

            foreach (var (stampId, rect) in _stampButtons)
            {
                bool selected = string.Equals(_myStampId, stampId, StringComparison.OrdinalIgnoreCase);
                bool hovered = rect.Contains(mx, my);
                Color border = selected ? DreamUiTheme.GoldAccent : DreamUiTheme.WoodBorderSoft;
                Color bg = selected ? new Color(255, 246, 198) : (hovered ? DreamUiTheme.CardCream : DreamUiTheme.ParchmentSecondary);

                DreamUiTheme.DrawPanelBox(b, rect, bg, border, borderThickness: selected ? 3 : 2, withShadow: false);

                Texture2D? stampTex = DreamCardRenderer.GetStampTexture(stampId);
                if (stampTex != null && !stampTex.IsDisposed)
                {
                    int iconPad = 6;
                    b.Draw(stampTex, new Rectangle(rect.X + iconPad, rect.Y + iconPad, rect.Width - iconPad * 2, rect.Height - iconPad * 2), Color.White);
                }
            }

            foreach (var (tagId, rect) in _tagChips)
            {
                bool active = _myTags.Contains(tagId);
                DreamUiTheme.DrawStyledButton(
                    b, rect, "#" + LocalizeTag(tagId), Game1.smallFont, ButtonStyle.Chip,
                    rect.Contains(mx, my), isSelected: active, textScale: 0.78f);
            }
        }

        private void DrawDesignerHostSubTab(SpriteBatch b, int mx, int my)
        {
            // Music selector
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _helper.Translation.Get("album.designer.music_label"), new Vector2(_musicPrevBtnBounds.X, _musicPrevBtnBounds.Y - 24), _tourLineBox.Width, DreamUiTheme.TealAction, scale: 0.84f);

            DreamUiTheme.DrawStyledButton(b, _musicPrevBtnBounds, "<", Game1.smallFont, ButtonStyle.Neutral, _musicPrevBtnBounds.Contains(mx, my), textScale: 0.90f);
            DreamUiTheme.DrawStyledButton(b, _musicNextBtnBounds, ">", Game1.smallFont, ButtonStyle.Neutral, _musicNextBtnBounds.Contains(mx, my), textScale: 0.90f);

            DreamUiTheme.DrawStyledButton(
                b, _musicTestBtnBounds,
                _helper.Translation.Get(_previewedMusic ? "album.designer.music_stop" : "album.designer.music_test"),
                Game1.smallFont, _previewedMusic ? ButtonStyle.Danger : ButtonStyle.Primary,
                _musicTestBtnBounds.Contains(mx, my),
                icon: _previewedMusic ? DreamIconKind.Stop : DreamIconKind.Play,
                textScale: 0.80f);

            DreamUiTheme.DrawPanelBox(b, _musicLabelBounds, DreamUiTheme.CardCream, DreamUiTheme.WoodBorderSoft, borderThickness: 2, withShadow: false);
            DreamPixelIcons.Draw(b, DreamIconKind.Music, new Rectangle(_musicLabelBounds.X + 8, _musicLabelBounds.Y + 11, 16, 16), DreamUiTheme.TealAction);
            DreamUiTheme.DrawEllipsisText(
                b, Game1.smallFont, DreamMusicCatalog.GetDisplayName(_helper, CurrentMusicTrackId),
                new Vector2(_musicLabelBounds.X + 30, _musicLabelBounds.Y + 8),
                _musicLabelBounds.Width - 38, DreamUiTheme.InkPrimary, scale: 0.84f);

            // Host Personality 2x3 Archetype Grid
            if (_archetypeButtons.Count > 0)
            {
                DreamUiTheme.DrawEllipsisText(
                    b, Game1.smallFont, _helper.Translation.Get("album.designer.host_personality_label"),
                    new Vector2(_archetypeButtons[0].Bounds.X, _archetypeButtons[0].Bounds.Y - 24),
                    _tourLineBox.Width, DreamUiTheme.TealAction, scale: 0.84f);
            }

            foreach (var (archIdx, archId, rect) in _archetypeButtons)
            {
                bool selected = archIdx == _myArchetypeIdx;
                DreamUiTheme.DrawStyledButton(
                    b, rect, _helper.Translation.Get($"host.archetype.{archId}"),
                    Game1.smallFont, ButtonStyle.Chip, rect.Contains(mx, my), isSelected: selected, textScale: 0.78f);
            }

            // Personality description card
            DreamUiTheme.DrawPanelBox(b, _archetypeDescBounds, DreamUiTheme.CardCream, DreamUiTheme.WoodBorderSoft, borderThickness: 2, withShadow: false);
            string descKey = $"host.archetype.desc.{CurrentHostArchetype}";
            DreamUiTheme.DrawWrappedText(
                b, Game1.smallFont, _helper.Translation.Get(descKey),
                new Rectangle(_archetypeDescBounds.X + 12, _archetypeDescBounds.Y + 8, _archetypeDescBounds.Width - 24, _archetypeDescBounds.Height - 14),
                DreamUiTheme.InkSecondary, maxLines: 3, scale: 0.80f);

            // Optional Host Tour Line input
            DreamUiTheme.DrawEllipsisText(
                b, Game1.smallFont, _helper.Translation.Get("album.designer.tour_line_placeholder"),
                new Vector2(_tourLineBox.X, _tourLineBox.Y - 24),
                _tourLineBox.Width, DreamUiTheme.InkPrimary, scale: 0.80f);

            _tourLineBox.Draw(b, drawShadow: false);
            if (string.IsNullOrEmpty(_tourLineBox.Text) && !_tourLineBox.Selected)
            {
                DreamUiTheme.DrawEllipsisText(
                    b, Game1.smallFont, _helper.Translation.Get("album.designer.tour_line_placeholder"),
                    new Vector2(_tourLineBox.X + 12, _tourLineBox.Y + 12),
                    _tourLineBox.Width - 24, DreamUiTheme.InkSecondary, scale: 0.78f);
            }
        }

        private void DrawLivePreviewCard(SpriteBatch b)
        {
            DreamCardThemePalette pal = DreamCardRenderer.GetPalette(_myThemeId);
            DreamCardRenderer.DrawCardFrame(b, _liveCardBounds, pal, _myStampId, stampSize: 32);

            int pad = 14;
            int photoW = Math.Clamp((int)(_liveCardBounds.Width * 0.44f), 130, 210);
            int photoH = Math.Clamp(_liveCardBounds.Height - 96, 100, 152);
            var photoRect = new Rectangle(_liveCardBounds.X + pad, _liveCardBounds.Y + pad, photoW, photoH);

            Texture2D? latestOwn = _catalog.GetLatestOwnExportPreviewTexture();
            DreamCardRenderer.DrawPolaroidPreview(b, photoRect, latestOwn, pal, _helper.Translation.Get("album.card.no_preview"));

            int tx = photoRect.Right + 14;
            int tw = _liveCardBounds.Right - pad - tx;
            int topW = Math.Max(70, tw - 48);
            int cy = _liveCardBounds.Y + 12;

            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _liveStats.FarmName, new Vector2(tx, cy), topW, pal.TitleColor, scale: 0.94f);
            cy += 26;

            string liveAuthor = string.IsNullOrWhiteSpace(_authorBox.Text) ? (Game1.player?.Name ?? "Farmer") : _authorBox.Text.Trim();
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, $"@{liveAuthor}", new Vector2(tx, cy), topW, pal.AccentTextColor, scale: 0.84f);
            cy += 24;

            string seasonFarm = $"{LocalizeSeason(_liveStats.Season)} · {LocalizeFarmType(_liveStats.FarmTypeId)}";
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, seasonFarm, new Vector2(tx, cy), tw, pal.BodyColor, scale: 0.78f);
            cy += 24;

            string statsShort = _helper.Translation.Get("album.export.preview_stats", new
            {
                buildings = _liveStats.BuildingsCount,
                crops = _liveStats.CropsCount,
                trees = _liveStats.TreesCount,
                furniture = _liveStats.FurnitureCount
            });
            DreamUiTheme.DrawWrappedText(b, Game1.smallFont, statsShort, new Rectangle(tx, cy, tw, Math.Max(40, photoRect.Bottom - cy)), pal.BodyColor, maxLines: 3, scale: 0.74f);

            int bottomY = photoRect.Bottom + 10;
            int fullW = _liveCardBounds.Width - pad * 2;
            string liveMsg = string.IsNullOrWhiteSpace(_welcomeBox.Text)
                ? _helper.Translation.Get("hostsign.default_message").ToString()
                : _welcomeBox.Text.Trim();
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, $"\"{liveMsg}\"", new Vector2(_liveCardBounds.X + pad, bottomY), fullW, pal.BodyColor, scale: 0.80f);

            int tagRowY = _liveCardBounds.Bottom - 36;
            int plaqueW = 152;
            DreamCardRenderer.DrawTagChips(b, _liveCardBounds.X + pad, tagRowY + 2, fullW - plaqueW - 8, _myTags, pal, LocalizeTag, 0.72f);
            DreamCardRenderer.DrawCodePlaque(b, new Rectangle(_liveCardBounds.Right - pad - plaqueW, tagRowY, plaqueW, 24), _myDreamCode, pal, 0.80f);
        }

        private void DrawPagination(SpriteBatch b, int mx, int my)
        {
            DreamUiTheme.DrawStyledButton(
                b, _prevPageBounds, "< " + _helper.Translation.Get("album.prev"),
                Game1.smallFont, ButtonStyle.Neutral, _currentPage > 0 && _prevPageBounds.Contains(mx, my),
                isDisabled: _currentPage <= 0, textScale: 0.80f);

            DreamUiTheme.DrawStyledButton(
                b, _nextPageBounds, _helper.Translation.Get("album.next") + " >",
                Game1.smallFont, ButtonStyle.Neutral, _currentPage < TotalPages - 1 && _nextPageBounds.Contains(mx, my),
                isDisabled: _currentPage >= TotalPages - 1, textScale: 0.80f);

            string pageText = _helper.Translation.Get("album.page_full", new { current = _currentPage + 1, total = TotalPages, count = _filteredEntries.Count });
            Vector2 psz = Game1.smallFont.MeasureString(pageText) * 0.86f;
            b.DrawString(
                Game1.smallFont,
                pageText,
                new Vector2(xPositionOnScreen + (width - psz.X) / 2f, _prevPageBounds.Y + (_prevPageBounds.Height - psz.Y) / 2f),
                DreamUiTheme.InkPrimary,
                0f,
                Vector2.Zero,
                0.86f,
                SpriteEffects.None,
                0f);
        }

        private void DrawCloudBannerIfActive(SpriteBatch b)
        {
            string? activeBanner = null;
            bool bannerIsErr = false;
            if (_submissionClient.IsFetchingDream)
            {
                int dots = (int)((ModEntry.CurrentTick / 18) % 4);
                string baseText = _helper.Translation.Get("cloud.searching", new { code = _submissionClient.FetchingDreamCode }).ToString().TrimEnd('.');
                activeBanner = baseText + new string('.', dots);
            }
            else if (_submissionClient.IsFetchingCatalog)
            {
                int dots = (int)((ModEntry.CurrentTick / 18) % 4);
                string baseText = _helper.Translation.Get("album.cloud.loading").ToString().TrimEnd('.');
                activeBanner = baseText + new string('.', dots);
            }
            else if (!string.IsNullOrWhiteSpace(_cloudBannerText) && ModEntry.CurrentTick < _cloudBannerExpireTick)
            {
                activeBanner = _cloudBannerText;
                bannerIsErr = _cloudBannerIsError;
            }

            if (string.IsNullOrWhiteSpace(activeBanner))
                return;

            int pillW = Math.Min(width - 96, (int)(Game1.smallFont.MeasureString(activeBanner).X * 0.82f) + 44);
            var pillRect = new Rectangle(xPositionOnScreen + (width - pillW) / 2, _prevPageBounds.Y - 36, pillW, 30);
            Color pillBg = bannerIsErr ? DreamUiTheme.RedAlert : DreamUiTheme.CloudBlue;
            DreamUiTheme.DrawPanelBox(b, pillRect, pillBg, Color.Lerp(pillBg, Color.Black, 0.35f), borderThickness: 2, withShadow: true);
            DreamPixelIcons.Draw(b, DreamIconKind.Cloud, new Rectangle(pillRect.X + 8, pillRect.Y + 7, 16, 16), Color.White);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, activeBanner, new Vector2(pillRect.X + 30, pillRect.Y + 5), pillRect.Width - 38, Color.White, scale: 0.82f);
        }

        private static void DrawThemedStatChip(SpriteBatch b, Rectangle bounds, string text, DreamCardThemePalette pal)
        {
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X - 1, bounds.Y - 1, bounds.Width + 2, bounds.Height + 2), pal.InnerBorder);
            b.Draw(Game1.staminaRect, bounds, pal.TagBg);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, text, new Vector2(bounds.X + 8, bounds.Y + 5), bounds.Width - 16, pal.TagText, scale: 0.78f);
        }

        private static void DrawBadge(SpriteBatch b, Rectangle bounds, string text, Color bg, Color fg, float scale)
        {
            b.Draw(Game1.staminaRect, bounds, bg * 0.94f);
            Vector2 sz = Game1.smallFont.MeasureString(text) * scale;
            b.DrawString(Game1.smallFont, text, new Vector2(bounds.X + (bounds.Width - sz.X) / 2f, bounds.Y + (bounds.Height - sz.Y) / 2f), fg, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        private string LocalizeTag(string tagId) => _helper.Translation.Get($"card.tag.{tagId}");

        private string LocalizeSeason(string? season)
        {
            string key = (season ?? "spring").Trim().ToLowerInvariant() switch
            {
                "summer" => "season.summer",
                "fall" => "season.fall",
                "winter" => "season.winter",
                _ => "season.spring"
            };
            return _helper.Translation.Get(key);
        }

        private static Color GetSeasonColor(string? season)
        {
            return (season ?? "spring").Trim().ToLowerInvariant() switch
            {
                "summer" => new Color(218, 134, 34),
                "fall" => new Color(182, 86, 42),
                "winter" => new Color(62, 136, 192),
                _ => new Color(64, 152, 82)
            };
        }

        private string LocalizeFarmType(string? farmTypeId)
        {
            string key = farmTypeId switch
            {
                "0" => "farmtype.0",
                "1" => "farmtype.1",
                "2" => "farmtype.2",
                "3" => "farmtype.3",
                "4" => "farmtype.4",
                "5" => "farmtype.5",
                "6" => "farmtype.6",
                "MeadowlandsFarm" => "farmtype.MeadowlandsFarm",
                _ => "farmtype.custom"
            };
            return _helper.Translation.Get(key);
        }

        private static void PlaySafeSound(string cue)
        {
            if (Game1.soundBank != null && Game1.soundBank.Exists(cue))
                Game1.playSound(cue);
        }
    }
}
