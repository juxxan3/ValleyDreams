using System;
using System.Collections.Generic;
using System.Linq;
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
            Trending,
            TopWeek,
            Winners,
            Mine,
            Cloud,
            Favorites,
            Vanilla,
            Modded,
            MyMap
        }

        private enum SortMode
        {
            Recent,
            Trending,
            TopWeek,
            Hearts,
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
        private readonly FarmCopyUiContext? _copyUi;

        // v1.3.0 Part 3: copy / blueprint / rollback controls (labels and widths precomputed in RebuildLayout)
        private Rectangle _blueprintActiveBtnBounds;
        private Rectangle _undoCopyBtnBounds;
        private Rectangle _detailCopyBtnBounds;
        private Rectangle _allowCopyCheckBounds;
        private bool _headerButtonsCompact;
        private bool _headerRightCompact;
        private bool _undoConfirmPending;
        private string _blueprintActiveLabel = string.Empty;
        private string _undoCopyLabel = string.Empty;
        private string _undoConfirmLabel = string.Empty;
        private string _detailCopyLabel = string.Empty;
        private int _detailCopyBtnW;
        private string _allowCopyLabel = string.Empty;
        private Vector2 _allowCopyLabelPos;
        private Vector2 _allowCopyCheckPos;
        private string _detailTypeLabel = string.Empty;
        private int _detailTypeW;
        private Color _detailTypeColor = DreamUiTheme.NeutralGray;
        private string _detailCopyBadgeLabel = string.Empty;
        private int _detailCopyBadgeW;
        private bool _detailCopyable;

        // v1.3.2 (M9): precomputed Detail Modal data (computed in OpenDetailsFor / RebuildLayout, zero GetDetectedModsStatus/parseText in draw)
        private Rectangle _detailPanelRect;
        private Rectangle _detailMsgBoxRect;
        private Rectangle _detailCodePlaqueRect;
        private Rectangle _detailHostBoxRect;
        private Rectangle _detailModsBoxRect;
        private string _detailSeasonLabel = string.Empty;
        private int _detailSeasonW;
        private string _detailTerraLabel = string.Empty;
        private int _detailTerraW;
        private string _detailNoPreviewLabel = string.Empty;
        private string _detailZoomLabel = string.Empty;
        private string _detailCopyShortLabel = string.Empty;
        private string _detailBackLabel = string.Empty;
        private string _detailVisitLabel = string.Empty;
        private string _detailDeleteLabel = string.Empty;
        private string _detailHostLine1 = string.Empty;
        private string _detailHostLine2 = string.Empty;
        private string _detailSummaryTitle = string.Empty;
        private readonly string[] _detailSummaryPills = new string[6];
        private string[] _detailWelcomeLines = Array.Empty<string>();
        private string[] _detailModsLines = Array.Empty<string>();
        private string[] _detailMissingModsLines = Array.Empty<string>();
        private bool _detailModsIsVanilla;
        private int _detailLineSpacing = 24;

        // v1.3.2 (B12): precomputed Designer Tab data (zero state mutation / disk scan / CountMyOwnedFarms in draw)
        private bool _cachedHasBoundFarm;
        private string _cachedMyFarmsBtnText = string.Empty;
        private Texture2D? _cachedLatestOwnPreviewTex;
        private bool _cachedDesignerCloudOn;
        private string _cachedSrvLabel = string.Empty;
        private Rectangle _cachedSrvRect;
        private Vector2 _cachedSrvTextPos;
        private string _cachedLivePreviewLabel = string.Empty;
        private string _cachedSubTabCardLabel = string.Empty;
        private string _cachedSubTabHostLabel = string.Empty;
        private string _cachedNewShortLabel = string.Empty;
        private string _cachedMyStatsLabel = string.Empty;
        private string _cachedOpenExportsLabel = string.Empty;
        private string _cachedDefaultWelcome = string.Empty;
        private string _cachedPreviewSeasonFarm = string.Empty;
        private string[] _cachedPreviewStatsLines = Array.Empty<string>();

        private int _activeTab;
        private int _designerSubTab;
        private int _currentPage;
        private int _gridCols = 3;
        private int _gridRows = 2;

        // v1.4.2: "My Card" page, laid out by what the texts measure in each language
        private int _captionH = 28;
        private string _authorLabel = string.Empty;
        private Vector2 _authorLabelPos;
        private string[][] _archetypeDescLines = Array.Empty<string[]>();
        private Rectangle[] _detailPillPlaces = Array.Empty<Rectangle>();
        private bool _codeButtonsCompact;
        private bool _serverBadgeCompact;
        private bool _statsButtonCompact;
        private bool _exportsButtonCompact;
        private string? _statusText;
        private int _statusWidth;
        private string[] _statusLines = Array.Empty<string>();
        private string? _livePhrase;
        private int _livePhraseWidth;
        private string[] _livePhraseLines = Array.Empty<string>();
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

        private readonly DreamTextBox _searchBox;
        private readonly DreamTextBox _authorBox;
        private readonly DreamTextBox _welcomeBox;
        private readonly DreamTextBox _tourLineBox;
        private readonly DreamTextBox _deleteConfirmBox;

        // Shared header controls (Band 1)
        private Rectangle _exploreTabBounds;
        private Rectangle _exportTabBounds;
        private Rectangle _cloudCatalogBtnBounds;
        private Rectangle _refreshBtnBounds;
        private Rectangle _decorQuickBtnBounds;
        private Rectangle _journalBtnBounds;
        private bool _isJournalCompact;
        private string _journalLabel = string.Empty;
        private readonly DreamJournalService? _journal;
        private readonly Action? _openJournal;

        // Explore toolbar & pagination (Band 2)
        private Rectangle _findCodeBtnBounds;
        private Rectangle _sortBtnBounds;
        private Rectangle _surpriseBtnBounds;
        private readonly List<(FilterMode Mode, string Key, DreamIconKind? Icon, Rectangle Bounds)> _filterChips = new();
        private Rectangle _chipSeasonBounds;
        private int _chipsBottomY;
        private Rectangle _hallOfFameBannerBounds;
        private Rectangle _prevPageBounds;
        private Rectangle _nextPageBounds;

        // Details modal layout & buttons
        private Rectangle _detailPhotoBounds;
        private Rectangle _detailZoomBtnBounds;
        private Rectangle _detailCopyCodeInlineBtnBounds;
        private Rectangle _detailBackBtnBounds;
        private Rectangle _detailFavBtnBounds;
        private Rectangle _detailHeartBtnBounds;
        private Rectangle _detailVoteBtnBounds;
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
        private Rectangle _myStatsBtnBounds;
        private Rectangle _openExportsBtnBounds;

        private bool _isLoadingMyStats;
        private DreamCommunityMeta? _myLiveStatsMeta;
        private string? _myLiveStatsError;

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
            public bool IsVisitCompact { get; init; }
            public string SeasonLabel { get; init; } = string.Empty;
            public int SeasonBadgeW { get; init; }
            public int VisitedBadgeW { get; init; }
            public string FarmTypeLabel { get; init; } = string.Empty;
            public int FarmTypeBadgeW { get; init; }
            public bool FarmTypeMatches { get; init; }
            public Color FarmTypeColor { get; init; }
            public string CopyLabel { get; init; } = string.Empty;
            public int CopyBadgeW { get; init; }
            public bool Copyable { get; init; }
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
            int initialTab = 0,
            FarmCopyUiContext? copyUi = null,
            DreamJournalService? journal = null,
            Action? openJournal = null)
            : base(0, 0, 1140, 720, showUpperRightCloseButton: true)
        {
            _copyUi = copyUi;
            _journal = journal;
            _openJournal = openJournal;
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

            _searchBox = new DreamTextBox(textBoxTex, textLimit: 48) { Placeholder = _helper.Translation.Get("album.search.placeholder") };

            string defaultAuthor = !string.IsNullOrWhiteSpace(_catalog.Prefs.DefaultAuthorName)
                ? _catalog.Prefs.DefaultAuthorName
                : (Game1.player?.Name ?? "Farmer");

            string defaultWelcome = !string.IsNullOrWhiteSpace(_catalog.Prefs.LastWelcomeMessage)
                ? _catalog.Prefs.LastWelcomeMessage
                : _helper.Translation.Get("hostsign.default_message").ToString();

            if (defaultWelcome.Length > DreamCardProfile.MaxWelcomeLength)
                defaultWelcome = defaultWelcome.Substring(0, DreamCardProfile.MaxWelcomeLength);

            _authorBox = new DreamTextBox(textBoxTex, textLimit: 32) { Text = defaultAuthor };
            _welcomeBox = new DreamTextBox(textBoxTex, textLimit: DreamCardProfile.MaxWelcomeLength) { Text = defaultWelcome };
            _tourLineBox = new DreamTextBox(textBoxTex, textLimit: 100)
            {
                Text = _catalog.Prefs.MyHostTourLine ?? string.Empty,
                Placeholder = _helper.Translation.Get("album.designer.tour_line_placeholder")
            };
            _deleteConfirmBox = new DreamTextBox(textBoxTex, textLimit: 16) { Placeholder = _helper.Translation.Get("album.delete.placeholder") };

            _liveStats = _exporter.GetLiveFarmPreviewStats();
            ApplyFilterAndSort();
            RebuildLayout();
        }

        private int LivePhotoWidth => Math.Clamp((int)(_liveCardBounds.Width * (_liveCardBounds.Height > 330 ? 0.52f : 0.39f)), 124, 400);

        private int CardsPerPage => Math.Max(1, _gridCols * _gridRows);

        private int TotalPages => Math.Max(1, (int)Math.Ceiling(_filteredEntries.Count / (double)CardsPerPage));

        private bool CanUseFreeDecorHere => FreeDecorService.GetEditableLocationKey(Game1.currentLocation) != null;

        private bool ShowBlueprintHeaderButton => _copyUi != null && _copyUi.Blueprint.IsActive;

        private bool ShowUndoHeaderButton =>
            _copyUi != null && Context.IsMainPlayer && !_tourManager.IsInTour && _copyUi.Rollback.HasRollbackForCurrentSave();

        /// <summary>v1.3.0: copy / blueprint is possible for this entry (not in a tour, creator allows it or it is yours).</summary>
        private bool CanOpenCopyFor(DreamCatalogEntry entry) =>
            _copyUi != null && !_tourManager.IsInTour && IsCopyable(entry);

        private static bool IsCopyable(DreamCatalogEntry entry) =>
            entry.IsCloudStub || entry.Snapshot.AllowFarmCopy || entry.IsOwnedByPlayer || entry.IsLocalExport;

        private void PrepareDetailCopyLabels(DreamCatalogEntry? entry)
        {
            _detailCopyLabel = _helper.Translation.Get("album.details.copy_button");
            _detailCopyBtnW = _copyUi == null ? 0 : Math.Max(128, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _detailCopyLabel, hasIcon: true, height: 44, horizontalPad: 20));
            if (entry == null)
                return;

            _detailTypeLabel = FarmTypeNames.Localize(_helper.Translation, entry.Snapshot.FarmTypeId);
            _detailTypeW = (int)Math.Ceiling(Game1.smallFont.MeasureString(_detailTypeLabel).X) + 18;
            _detailTypeColor = FarmTypePillColor(entry.Snapshot.FarmTypeId);
            _detailCopyable = IsCopyable(entry);
            _detailCopyBadgeLabel = _helper.Translation.Get(_detailCopyable ? "album.badge.copyable" : "album.badge.visit_only");
            _detailCopyBadgeW = (int)Math.Ceiling(Game1.smallFont.MeasureString(_detailCopyBadgeLabel).X) + 18;
        }

        private void RefreshDetailModalCache(DreamCatalogEntry? entry)
        {
            PrepareDetailCopyLabels(entry);
            LayoutDetailBottomBar(entry);

            _detailNoPreviewLabel = _helper.Translation.Get("album.card.no_preview").ToString();
            _detailZoomLabel = _helper.Translation.Get("album.details.zoom_button").ToString();
            _detailCopyShortLabel = _helper.Translation.Get("album.designer.copy_short").ToString();
            _detailBackLabel = _helper.Translation.Get("album.details.back").ToString();
            _detailVisitLabel = _helper.Translation.Get("album.card.board_button").ToString();
            _detailDeleteLabel = _helper.Translation.Get("album.details.delete_button").ToString();
            _detailSummaryTitle = _helper.Translation.Get("album.details.section_summary").ToString();
            _detailLineSpacing = DreamUiTheme.LineHeight;

            if (entry == null)
            {
                _detailWelcomeLines = Array.Empty<string>();
                _detailModsLines = Array.Empty<string>();
                _detailMissingModsLines = Array.Empty<string>();
                return;
            }

            DreamFarmSnapshot snap = entry.Snapshot;
            int panelX = xPositionOnScreen + 28;
            int panelY = _exploreTabBounds.Bottom + 14;
            int panelW = width - 56;
            int panelH = _detailBackBtnBounds.Y - panelY - 14;
            _detailPanelRect = new Rectangle(panelX, panelY, panelW, panelH);

            const int innerPad = 18;
            const int colGap = 20;
            int leftW = (int)((panelW - innerPad * 2 - colGap) * 0.54f);
            int rightX = panelX + innerPad + leftW + colGap;
            int rightW = panelX + panelW - innerPad - rightX;

            int lx = panelX + innerPad;
            int ly = panelY + innerPad;
            int photoH = Math.Clamp(panelH - 168, 180, Math.Max(310, (int)(leftW * 0.62f)));
            _detailPhotoBounds = new Rectangle(lx, ly, leftW, photoH);

            _detailSeasonLabel = LocalizeSeason(snap.Season);
            _detailSeasonW = (int)Math.Ceiling(Game1.smallFont.MeasureString(_detailSeasonLabel).X) + 18;
            if (entry.HasTerraformedTerrain)
            {
                _detailTerraLabel = _helper.Translation.Get("badge.terraformed").ToString();
                _detailTerraW = (int)Math.Ceiling(Game1.smallFont.MeasureString(_detailTerraLabel).X) + 18;
            }
            else
            {
                _detailTerraLabel = string.Empty;
                _detailTerraW = 0;
            }

            const int zoomW = 166;
            _detailZoomBtnBounds = new Rectangle(_detailPhotoBounds.Right - zoomW - 8, _detailPhotoBounds.Bottom - 40, zoomW, 34);

            int msgY = _detailPhotoBounds.Bottom + 14;
            int msgH = Math.Max(66, panelY + panelH - innerPad - 48 - msgY);
            _detailMsgBoxRect = new Rectangle(lx, msgY, leftW, msgH);
            string welcomeWrapped = Game1.parseText($"\"{snap.WelcomeMessage}\"", Game1.smallFont, Math.Max(40, _detailMsgBoxRect.Width - 24));
            _detailWelcomeLines = welcomeWrapped.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            int codeY = _detailMsgBoxRect.Bottom + 10;
            int copyBtnW = Math.Max(142, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _detailCopyShortLabel, hasIcon: true, height: 36, horizontalPad: 16));
            _detailCopyCodeInlineBtnBounds = new Rectangle(lx + leftW - copyBtnW, codeY, copyBtnW, 36);
            _detailCodePlaqueRect = new Rectangle(lx, codeY, leftW - copyBtnW - 10, 36);

            string archKey = $"host.archetype.{DreamHostAppearance.NormalizeArchetype(snap.HostAppearance?.PersonalityArchetype)}";
            string hostAuthor = _helper.Translation.Get("album.card.author", new { author = snap.AuthorName }).ToString();
            _detailHostLine1 = $"{hostAuthor}  -  {LocalizeFarmType(snap.FarmTypeId)}";
            _detailHostLine2 = $"{_helper.Translation.Get("album.details.section_host")}: {_helper.Translation.Get(archKey)}";
            _detailHostBoxRect = new Rectangle(rightX, panelY + 14 + 46, rightW, _detailLineSpacing * 2 + 8);

            int decorTotal = (snap.FreeDecor?.Count ?? 0) + (snap.HouseInterior?.FreeDecor?.Count ?? 0);
            if (snap.ShedInteriors != null)
            {
                foreach (DreamInteriorSnapshot shed in snap.ShedInteriors)
                    decorTotal += shed.FreeDecor?.Count ?? 0;
            }

            string houseShort = entry.HasHouseInterior ? "OK" : "-";
            string musicName = DreamMusicCatalog.GetDisplayName(_helper, snap.MusicTrackId);
            _detailSummaryPills[0] = _helper.Translation.Get("album.details.stats_buildings", new { count = entry.BuildingsCount }).ToString();
            _detailSummaryPills[1] = _helper.Translation.Get("album.details.stats_crops", new { count = entry.CropsCount }).ToString();
            _detailSummaryPills[2] = _helper.Translation.Get("album.details.stat_interiors", new { house = houseShort, sheds = entry.ShedsCount }).ToString();
            _detailSummaryPills[3] = _helper.Translation.Get("album.details.stat_decor", new { count = decorTotal }).ToString();
            _detailSummaryPills[4] = _helper.Translation.Get("album.details.stat_music", new { track = musicName }).ToString();
            _detailSummaryPills[5] = _helper.Translation.Get("album.details.stat_compat", new { percent = entry.CompatibilityPercent }).ToString();

            const int pillGap = 8;
            int[] pillW = _detailSummaryPills.Select(pill => Math.Min(rightW, (int)Math.Ceiling(Game1.smallFont.MeasureString(pill).X) + 18)).ToArray();
            int[] pillRows = RowLayout.Split(pillW, pillGap, rightW, minRows: 3, maxRows: 6)!;
            _detailPillPlaces = RowLayout.Place(pillW, pillRows, pillGap, rightW, rowHeight: 32, rowGap: 7);

            List<(string ModName, bool Installed)> detectedMods = _catalog.GetDetectedModsStatus(entry);
            int modsWrapW = Math.Max(60, rightW - 20);
            _detailModsIsVanilla = detectedMods.Count == 0;
            if (_detailModsIsVanilla)
            {
                string vanillaLine = $"{_helper.Translation.Get("album.details.mods_label")} {_helper.Translation.Get("album.details.mods_vanilla")}";
                _detailModsLines = DreamUiTheme.WrapLines(Game1.smallFont, vanillaLine, modsWrapW);
                _detailMissingModsLines = Array.Empty<string>();
            }
            else
            {
                string[] ModLines(bool installed, string key)
                {
                    string[] names = detectedMods.Where(mod => mod.Installed == installed).Select(mod => mod.ModName).ToArray();
                    return names.Length == 0
                        ? Array.Empty<string>()
                        : DreamUiTheme.WrapLines(Game1.smallFont, _helper.Translation.Get(key, new { names = string.Join(", ", names) }).ToString(), modsWrapW);
                }

                _detailMissingModsLines = ModLines(installed: false, "album.details.mods_missing");
                _detailModsLines = ModLines(installed: true, "album.details.mods_owned");
            }
        }

        private void RefreshDesignerCache()
        {
            _cachedHasBoundFarm = _catalog.HasActiveBoundDreamForCurrentSave(out string boundCode);
            if (_cachedHasBoundFarm)
                _myDreamCode = boundCode;

            _cachedMyFarmsBtnText = _helper.Translation.Get("album.designer.my_farms_short", new { count = _catalog.CountMyOwnedFarms() }).ToString();
            _cachedLatestOwnPreviewTex = _catalog.GetLatestOwnExportPreviewTexture();

            _cachedDesignerCloudOn = _submissionClient.IsCloudOnlineEnabled;
            _cachedSrvLabel = _helper.Translation.Get(_cachedDesignerCloudOn ? "album.designer.server_connected" : "album.designer.server_offline").ToString();
            Vector2 srvSz = Game1.smallFont.MeasureString(_cachedSrvLabel);
            int srvW = (int)Math.Ceiling(srvSz.X) + 32;
            _serverBadgeCompact = Game1.smallFont.MeasureString(_helper.Translation.Get("album.designer.live_preview")).X + srvW + 10 > _liveCardBounds.Width;
            if (_serverBadgeCompact)
                srvW = 28;
            _cachedSrvRect = new Rectangle(_liveCardBounds.Right - srvW, _liveCardBounds.Y - 30, srvW, 26);
            _cachedSrvTextPos = new Vector2(_cachedSrvRect.X + 24, _cachedSrvRect.Y + (_cachedSrvRect.Height - srvSz.Y) / 2f + DreamUiTheme.TextDrop);

            _cachedLivePreviewLabel = _helper.Translation.Get("album.designer.live_preview").ToString();
            _cachedSubTabCardLabel = _helper.Translation.Get("album.designer.subtab_card").ToString();
            _cachedSubTabHostLabel = _helper.Translation.Get("album.designer.subtab_host").ToString();
            _cachedNewShortLabel = _helper.Translation.Get("album.designer.new_short").ToString();
            _cachedMyStatsLabel = _helper.Translation.Get("community.stats.button").ToString();
            _cachedOpenExportsLabel = _helper.Translation.Get("album.export.open_folder").ToString();
            _cachedDefaultWelcome = _helper.Translation.Get("hostsign.default_message").ToString();

            _cachedPreviewSeasonFarm = $"{LocalizeSeason(_liveStats.Season)} - {LocalizeFarmType(_liveStats.FarmTypeId)}";
            int pad = 14;
            int photoW = LivePhotoWidth;
            int tw = Math.Max(40, _liveCardBounds.Width - pad * 2 - photoW - 14);
            string statsShort = _helper.Translation.Get("album.export.preview_stats", new
            {
                buildings = _liveStats.BuildingsCount,
                crops = _liveStats.CropsCount,
                trees = _liveStats.TreesCount,
                furniture = _liveStats.FurnitureCount
            }).ToString();
            _cachedPreviewStatsLines = DreamUiTheme.WrapItems(Game1.smallFont, statsShort, tw);
        }

        private void OpenCopyModal(DreamCatalogEntry entry)
        {
            if (_copyUi == null)
                return;

            if (_tourManager.IsInTour)
            {
                DreamNotice.Show(_helper.Translation.Get("album.details.copy_disabled_tour"), HUDMessage.error_type);
                PlaySafeSound("cancel");
                return;
            }

            if (entry.IsCloudStub)
            {
                DownloadCloudDreamAndOpen(entry.Snapshot.DreamCode, autoVisit: false, openCopyModal: true);
                return;
            }

            UnselectAllTextBoxes();
            PersistMyCardProfile();
            _undoConfirmPending = false;
            PlaySafeSound("bigSelect");
            Game1.activeClickableMenu = new FarmCopyModalMenu(_copyUi, entry, this);
        }

        private void RunUndoCopy()
        {
            if (_copyUi == null)
                return;

            _copyUi.FreeDecor.Deactivate();
            FarmCopyResult result = _copyUi.Rollback.RestoreRollback();
            _undoConfirmPending = false;
            DreamNotice.Show(
                DreamFarmCopyPrecheckService.SanitizePlain(result.SummaryMessage),
                result.Success ? HUDMessage.newQuest_type : HUDMessage.error_type);
            PlaySafeSound(result.Success ? "reward" : "cancel");
            if (result.Success)
            {
                UnselectAllTextBoxes();
                exitThisMenu(playSound: false);
            }
            else
            {
                RebuildLayout();
            }
        }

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
            string authorToSave = (_authorBox.Width <= 0 && string.IsNullOrWhiteSpace(_authorBox.Text))
                ? (_catalog.Prefs.DefaultAuthorName ?? string.Empty)
                : (_authorBox.Text ?? string.Empty);

            string welcomeToSave = (_welcomeBox.Width <= 0 && string.IsNullOrWhiteSpace(_welcomeBox.Text))
                ? (_catalog.Prefs.LastWelcomeMessage ?? string.Empty)
                : (_welcomeBox.Text ?? string.Empty);

            string tourLineToSave = (_tourLineBox.Width <= 0 && string.IsNullOrWhiteSpace(_tourLineBox.Text))
                ? (_catalog.Prefs.MyHostTourLine ?? string.Empty)
                : (_tourLineBox.Text ?? string.Empty);

            _catalog.SaveCardProfile(
                _myDreamCode,
                _myThemeId,
                _myStampId,
                new List<string>(_myTags),
                authorToSave,
                welcomeToSave,
                CurrentMusicTrackId,
                CurrentHostArchetype,
                tourLineToSave);
        }

        /// <summary>v1.3.2 (B11): restores location music if the player previewed a track before opening a child modal and exiting directly.</summary>
        public void RestorePreviewedMusicIfNeeded()
        {
            if (_previewedMusic && !_tourManager.IsInAnyTourLocation)
            {
                _previewedMusic = false;
                DreamMusicCatalog.RestoreLocationMusic();
            }
        }

        protected override void cleanupBeforeExit()
        {
            PersistMyCardProfile();
            UnselectAllTextBoxes();
            RestorePreviewedMusicIfNeeded();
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
                if (_filterMode == FilterMode.Trending && !e.IsCloudOrigin)
                    continue;

                if (_filterMode == FilterMode.TopWeek && !e.IsCloudOrigin)
                    continue;

                if (_filterMode == FilterMode.Winners)
                {
                    bool isWinner = e.Community.WeeklyWins > 0 || e.Community.IsMayorPick || IsCodeInHallOfFame(e.Snapshot.DreamCode);
                    if (!isWinner)
                        continue;
                }

                if (_filterMode == FilterMode.Mine && !e.IsOwnedByPlayer && !e.IsLocalExport)
                    continue;

                if (_filterMode == FilterMode.Cloud && !e.IsCloudOrigin)
                    continue;

                if (_filterMode == FilterMode.Favorites && !_catalog.IsFavorite(e))
                    continue;

                if (_filterMode == FilterMode.Vanilla && (e.Snapshot.DetectedMods?.Count ?? 0) > 0)
                    continue;

                if (_filterMode == FilterMode.Modded && (e.Snapshot.DetectedMods?.Count ?? 0) == 0)
                    continue;

                // v1.3.1 (M11): unknown map (cloud stub / old snapshot) is excluded instead of being disguised as Standard
                if (_filterMode == FilterMode.MyMap &&
                    (!FarmTypeNames.IsKnown(e.Snapshot.FarmTypeId) || !FarmTypeNames.MatchesCurrent(e.Snapshot.FarmTypeId)))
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

            SortMode effectiveSort = _sortMode;
            if (_filterMode == FilterMode.Trending && _sortMode == SortMode.Recent)
                effectiveSort = SortMode.Trending;
            else if (_filterMode == FilterMode.TopWeek && _sortMode == SortMode.Recent)
                effectiveSort = SortMode.TopWeek;

            switch (effectiveSort)
            {
                case SortMode.Trending:
                    _filteredEntries.Sort((a, b) =>
                    {
                        int tCmp = b.Community.TrendScore.CompareTo(a.Community.TrendScore);
                        if (tCmp != 0) return tCmp;
                        int hCmp = b.Community.HeartsCount.CompareTo(a.Community.HeartsCount);
                        if (hCmp != 0) return hCmp;
                        int vCmp = b.Community.WeeklyVotes.CompareTo(a.Community.WeeklyVotes);
                        if (vCmp != 0) return vCmp;
                        return b.ExportedAtParsedUtc.CompareTo(a.ExportedAtParsedUtc);
                    });
                    break;

                case SortMode.TopWeek:
                    _filteredEntries.Sort((a, b) =>
                    {
                        int vCmp = b.Community.WeeklyVotes.CompareTo(a.Community.WeeklyVotes);
                        if (vCmp != 0) return vCmp;
                        int rA = a.Community.WeeklyRank > 0 ? a.Community.WeeklyRank : int.MaxValue;
                        int rB = b.Community.WeeklyRank > 0 ? b.Community.WeeklyRank : int.MaxValue;
                        int rCmp = rA.CompareTo(rB);
                        if (rCmp != 0) return rCmp;
                        int hCmp = b.Community.HeartsCount.CompareTo(a.Community.HeartsCount);
                        if (hCmp != 0) return hCmp;
                        return b.ExportedAtParsedUtc.CompareTo(a.ExportedAtParsedUtc);
                    });
                    break;

                case SortMode.Hearts:
                    _filteredEntries.Sort((a, b) =>
                    {
                        int hCmp = b.Community.HeartsCount.CompareTo(a.Community.HeartsCount);
                        if (hCmp != 0) return hCmp;
                        int vCmp = b.Community.WeeklyVotes.CompareTo(a.Community.WeeklyVotes);
                        if (vCmp != 0) return vCmp;
                        return b.ExportedAtParsedUtc.CompareTo(a.ExportedAtParsedUtc);
                    });
                    break;

                case SortMode.Alphabetical:
                    _filteredEntries.Sort((a, b) =>
                        string.Compare(a.Snapshot.FarmName, b.Snapshot.FarmName, StringComparison.OrdinalIgnoreCase));
                    break;

                case SortMode.Favorites:
                    _filteredEntries.Sort((a, b) =>
                    {
                        int favCmp = _catalog.IsFavorite(b).CompareTo(_catalog.IsFavorite(a));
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

        private bool IsCodeInHallOfFame(string? dreamCode)
        {
            if (string.IsNullOrWhiteSpace(dreamCode) || _catalog.HallOfFame.Count == 0)
                return false;

            string norm = DreamCardProfile.NormalizeDreamCode(dreamCode);
            foreach (WeeklyWinnerRecord rec in _catalog.HallOfFame)
            {
                if (!string.IsNullOrWhiteSpace(rec.DreamCode) &&
                    string.Equals(DreamCardProfile.NormalizeDreamCode(rec.DreamCode), norm, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private void RebuildLayout()
        {
            int vw = Game1.uiViewport.Width;
            int vh = Game1.uiViewport.Height;

            // v1.4.2: the album grows with the screen instead of staying a small window in the middle of a big one
            int desiredW = Math.Clamp(vw - 64, 880, 1560);
            int desiredH = Math.Clamp(vh - 56, 620, 940);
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

            // Band 1: Top Navigation Bar (dynamically measured tabs & action buttons -> 0 truncated text, 0 overlap at < 900px)
            int navY = yPositionOnScreen + 52;
            int navH = 44;
            string exploreSample = _helper.Translation.Get("album.tab.explore", new { count = Math.Max(99, _catalog.Entries.Count) });
            string exportSample = _helper.Translation.Get("album.tab.export");
            string cloudSample = _helper.Translation.Get("album.cloud.button");
            string decorSample = _helper.Translation.Get("album.decor_quick.label");

            int decorFullW = Math.Max(136, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, decorSample, hasIcon: true, height: navH, horizontalPad: 24));
            int refreshW = 46;
            int cloudFullW = Math.Max(104, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, cloudSample, hasIcon: true, height: navH, horizontalPad: 24));

            int exploreW = Math.Max(160, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, exploreSample, hasIcon: true, height: navH, horizontalPad: 28));
            int exportW = Math.Max(148, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, exportSample, hasIcon: true, height: navH, horizontalPad: 28));

            // v1.3.0/v1.3.2 (B19): compact right action buttons to icon-only on narrow viewports (< 900 px) or when space is tight
            bool showBlueprintBtn = ShowBlueprintHeaderButton;
            bool showUndoBtn = ShowUndoHeaderButton;
            _blueprintActiveLabel = _helper.Translation.Get("album.header.blueprint_active");
            _undoCopyLabel = _helper.Translation.Get("album.header.undo_copy");
            _undoConfirmLabel = _helper.Translation.Get("album.header.undo_confirm");
            int bpFullW = showBlueprintBtn ? DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _blueprintActiveLabel, hasIcon: true, height: navH, horizontalPad: 22) : 0;
            int undoFullW = showUndoBtn
                ? Math.Max(
                    DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _undoCopyLabel, hasIcon: true, height: navH, horizontalPad: 22),
                    DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _undoConfirmLabel, hasIcon: true, height: navH, horizontalPad: 22))
                : 0;
            int extrasFullW = (showBlueprintBtn ? bpFullW + 8 : 0) + (showUndoBtn ? undoFullW + 8 : 0);
            const int journalSmallW = 46;
            int fullRightBlockW = cloudFullW + 8 + refreshW + 8 + decorFullW + journalSmallW + 8;
            int tabsNeededW = exploreW + 10 + exportW + 18;

            _headerRightCompact = vw < 900 || (innerW - fullRightBlockW < 240);
            int decorW = _headerRightCompact ? 46 : decorFullW;
            int cloudW = _headerRightCompact ? 46 : cloudFullW;
            int rightBlockW = cloudW + 8 + refreshW + 8 + decorW + journalSmallW + 8;

            _headerButtonsCompact = _headerRightCompact || (extrasFullW > 0 && innerW - rightBlockW - extrasFullW < tabsNeededW);
            int bpW = showBlueprintBtn ? (_headerButtonsCompact ? 46 : bpFullW) : 0;
            int undoW = showUndoBtn ? (_headerButtonsCompact ? 46 : undoFullW) : 0;
            rightBlockW += (showBlueprintBtn ? bpW + 8 : 0) + (showUndoBtn ? undoW + 8 : 0);

            // v2.0.0: the dream journal says its name whenever the rest of the bar leaves it room
            _journalLabel = _helper.Translation.Get("album.journal.button");
            int journalW = Math.Max(journalSmallW, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _journalLabel, hasIcon: true, height: navH, horizontalPad: 24));
            _isJournalCompact = _headerRightCompact || innerW - rightBlockW - (journalW - journalSmallW) < tabsNeededW;
            if (_isJournalCompact)
                journalW = journalSmallW;
            rightBlockW += journalW - journalSmallW;

            int tabsAvailW = Math.Max(140, innerW - rightBlockW - 14);
            if (exploreW + 10 + exportW > tabsAvailW)
            {
                float ratio = Math.Max(0.25f, (tabsAvailW - 10) / (float)(exploreW + exportW));
                exploreW = Math.Max(68, (int)(exploreW * ratio));
                exportW = Math.Max(64, tabsAvailW - 10 - exploreW);
                if (exploreW + 10 + exportW > tabsAvailW)
                    exploreW = Math.Max(64, tabsAvailW - 10 - exportW);
            }

            _exploreTabBounds = new Rectangle(innerX, navY, exploreW, navH);
            _exportTabBounds = new Rectangle(_exploreTabBounds.Right + 10, navY, exportW, navH);

            _decorQuickBtnBounds = new Rectangle(innerX + innerW - decorW, navY, decorW, navH);
            _refreshBtnBounds = new Rectangle(_decorQuickBtnBounds.X - 8 - refreshW, navY, refreshW, navH);
            _cloudCatalogBtnBounds = new Rectangle(_refreshBtnBounds.X - 8 - cloudW, navY, cloudW, navH);
            _journalBtnBounds = new Rectangle(_cloudCatalogBtnBounds.X - 8 - journalW, navY, journalW, navH);
            int extraRight = _journalBtnBounds.X - 8;
            _undoCopyBtnBounds = showUndoBtn ? new Rectangle(extraRight - undoW, navY, undoW, navH) : Rectangle.Empty;
            if (showUndoBtn)
                extraRight = _undoCopyBtnBounds.X - 8;
            _blueprintActiveBtnBounds = showBlueprintBtn ? new Rectangle(extraRight - bpW, navY, bpW, navH) : Rectangle.Empty;

            // Band 2 (Explore): Search + Find + Sort + Random (dynamically measured so ZERO "..." truncation)
            int searchY = navY + navH + 12;
            string findLabel = _helper.Translation.Get("album.search.code_button");
            string surpriseLabel = _helper.Translation.Get("album.surprise.button");
            string[] allSortLabels =
            {
                _helper.Translation.Get("album.sort.recent"),
                _helper.Translation.Get("album.sort.trending"),
                _helper.Translation.Get("album.sort.top_week"),
                _helper.Translation.Get("album.sort.hearts"),
                _helper.Translation.Get("album.sort.az"),
                _helper.Translation.Get("album.sort.favorites")
            };
            int maxSortW = 148;
            foreach (string sl in allSortLabels)
                maxSortW = Math.Max(maxSortW, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, sl, hasIcon: false, height: 42, horizontalPad: 24));

            int findW = Math.Max(104, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, findLabel, hasIcon: true, height: 42, horizontalPad: 24));
            int surpriseW = Math.Max(118, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, surpriseLabel, hasIcon: true, height: 42, horizontalPad: 24));
            int sortW = maxSortW;
            int searchW = Math.Max(200, innerW - findW - sortW - surpriseW - 24);

            // Keep search >= 200px even on very narrow screens by gracefully clamping right buttons only if needed
            int rightControlsW = findW + sortW + surpriseW + 24;
            if (innerW - rightControlsW < 200)
            {
                int excess = 200 - (innerW - rightControlsW);
                sortW = Math.Max(136, sortW - excess);
                searchW = Math.Max(180, innerW - findW - sortW - surpriseW - 24);
            }

            _searchBox.Place(innerX, searchY, searchW);

            _findCodeBtnBounds = new Rectangle(innerX + searchW + 8, searchY + 2, findW, 42);
            _sortBtnBounds = new Rectangle(_findCodeBtnBounds.Right + 8, searchY + 2, sortW, 42);
            _surpriseBtnBounds = new Rectangle(_sortBtnBounds.Right + 8, searchY + 2, surpriseW, 42);

            // Band 3: Filter Chips + Season (dynamically measured & auto-wrapped into 1 or 2 crisp rows, ZERO "...")
            _filterChips.Clear();
            int chipStartY = searchY + 52;
            int chipH = 34;
            int chipGapX = 8;
            int chipGapY = 6;

            var chipSpecs = new (FilterMode Mode, string Key, DreamIconKind? Icon)[]
            {
                (FilterMode.All, "album.filter.all", null),
                (FilterMode.Trending, "album.filter.trending", DreamIconKind.Flame),
                (FilterMode.TopWeek, "album.filter.top_week", DreamIconKind.Trophy),
                (FilterMode.Winners, "album.filter.winners", DreamIconKind.Crown),
                (FilterMode.Mine, "album.filter.mine", null),
                (FilterMode.Cloud, "album.filter.cloud", DreamIconKind.Cloud),
                (FilterMode.Favorites, "album.filter.favorites", DreamIconKind.StarFilled),
                (FilterMode.Vanilla, "album.filter.vanilla", null),
                (FilterMode.Modded, "album.filter.mods", null),
                (FilterMode.MyMap, "album.filter.my_map", DreamIconKind.Home)
            };

            string[] seasonSamples =
            {
                _helper.Translation.Get("album.filter.season_all"),
                _helper.Translation.Get("album.filter.season_value", new { season = LocalizeSeason("spring") }),
                _helper.Translation.Get("album.filter.season_value", new { season = LocalizeSeason("summer") }),
                _helper.Translation.Get("album.filter.season_value", new { season = LocalizeSeason("fall") }),
                _helper.Translation.Get("album.filter.season_value", new { season = LocalizeSeason("winter") })
            };
            int seasonW = 148;
            foreach (string ss in seasonSamples)
                seasonW = Math.Max(seasonW, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, ss, hasIcon: false, height: chipH, horizontalPad: 22));

            int cx = innerX;
            int cy = chipStartY;
            int maxChipRight = innerX + innerW;

            foreach (var spec in chipSpecs)
            {
                string label = _helper.Translation.Get(spec.Key);
                int w = Math.Max(70, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, label, hasIcon: spec.Icon.HasValue, height: chipH, horizontalPad: 20));
                if (cx > innerX && cx + w > maxChipRight)
                {
                    cx = innerX;
                    cy += chipH + chipGapY;
                }

                _filterChips.Add((spec.Mode, spec.Key, spec.Icon, new Rectangle(cx, cy, w, chipH)));
                cx += w + chipGapX;
            }

            if (cx + seasonW <= maxChipRight)
            {
                _chipSeasonBounds = new Rectangle(maxChipRight - seasonW, cy, seasonW, chipH);
            }
            else
            {
                cy += chipH + chipGapY;
                _chipSeasonBounds = new Rectangle(innerX, cy, Math.Min(seasonW, innerW), chipH);
            }
            _chipsBottomY = _chipSeasonBounds.Bottom;

            // Pagination footer (dynamically measured to eliminate overlap & clipping)
            int pageY = yPositionOnScreen + height - 52;
            string prevLabel = _helper.Translation.Get("album.prev");
            string nextLabel = _helper.Translation.Get("album.next");
            string pageSample = _helper.Translation.Get("album.page_full", new { current = Math.Max(10, TotalPages), total = Math.Max(10, TotalPages), count = Math.Max(99, _catalog.Entries.Count) });
            int prevBtnW = Math.Max(118, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, prevLabel, hasIcon: true, height: 40, horizontalPad: 26));
            int nextBtnW = Math.Max(118, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, nextLabel, hasIcon: true, height: 40, horizontalPad: 26));
            int centerGap = Math.Max(220, (int)Math.Ceiling(Game1.smallFont.MeasureString(pageSample).X) + 36);
            int totalPageW = prevBtnW + centerGap + nextBtnW;
            int pageStartX = xPositionOnScreen + (width - totalPageW) / 2;
            _prevPageBounds = new Rectangle(pageStartX, pageY, prevBtnW, 40);
            _nextPageBounds = new Rectangle(pageStartX + prevBtnW + centerGap, pageY, nextBtnW, 40);

            // Details View Bottom Bar & precomputed detail modal layout
            RefreshDetailModalCache(_selectedDetailEntry);

            // Inline Code-Confirmed Deletion Modal
            int delModalW = Math.Clamp(width - 160, 520, 640);
            int delModalH = 324;
            int delModalX = xPositionOnScreen + (width - delModalW) / 2;
            int delModalY = yPositionOnScreen + (height - delModalH) / 2;
            _deleteModalBounds = new Rectangle(delModalX, delModalY, delModalW, delModalH);
            _delCopyCodeBtnBounds = new Rectangle(delModalX + delModalW - 28 - 148, delModalY + 62, 148, 34);
            _deleteConfirmBox.Place(delModalX + 28, delModalY + 182, delModalW - 56);
            int delBtnY = delModalY + delModalH - 64;
            int delCancelW = 158;
            _delCancelBtnBounds = new Rectangle(delModalX + 28, delBtnY, delCancelW, 44);
            _delConfirmBtnBounds = new Rectangle(_delCancelBtnBounds.Right + 14, delBtnY, delModalW - 56 - delCancelW - 14, 44);

            RebuildDesignerLayout(innerX, navY + navH + 14, innerW);
            RefreshDesignerCache();
            RebuildCardGrid();
        }

        private void RebuildDesignerLayout(int innerX, int topY, int innerW)
        {
            const int colGap = 20;
            int leftW = (int)(innerW * 0.52f);
            int rightX = innerX + leftW + colGap;
            int panelBottom = yPositionOnScreen + height - 24;
            _captionH = DreamUiTheme.CaptionHeight;

            int lx = innerX + 14;
            int lw = leftW - 28;

            // Left column sub-tabs
            int subTabW = (lw - 10) / 2;
            int subTabY = topY + 12;
            _subTabCardBounds = new Rectangle(lx, subTabY, subTabW, 38);
            _subTabHostBounds = new Rectangle(_subTabCardBounds.Right + 10, subTabY, lw - subTabW - 10, 38);

            int formTop = subTabY + 38 + 10;
            int formBottom = panelBottom - 12;
            LayOutCardForm(lx, lw, formTop, formBottom);
            LayOutHostForm(lx, lw, formTop, formBottom);
            LayOutPreviewColumn(rightX, innerX + innerW - rightX, topY, panelBottom);
        }

        /// <summary>
        /// v1.4.2: shares the height of a form out. The phrase gets as many lines (three at most) as the other blocks leave
        /// room for, and what is left over goes between the blocks.
        /// </summary>
        private static (int Lines, int Gap) ShareForm(int room, int fixedH, int gaps)
        {
            int lines = 3;
            while (lines > 1 && fixedH + DreamTextBox.HeightFor(lines) + gaps * 4 > room)
                lines--;

            return (lines, Math.Clamp((room - fixedH - DreamTextBox.HeightFor(lines)) / gaps, 2, 40));
        }

        /// <summary>Three chips per row when even the longest one can be read whole, otherwise two.</summary>
        private static int ChipColumns(IEnumerable<string> labels, int width, int gap)
        {
            int widest = 0;
            foreach (string label in labels)
                widest = Math.Max(widest, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, label, hasIcon: false, horizontalPad: 14));

            return widest <= (width - gap * 2) / 3 ? 3 : 2;
        }

        /// <summary>Sub-tab 1: author, welcome phrase, colors, stamp and tags.</summary>
        private void LayOutCardForm(int x, int w, int top, int bottom)
        {
            const int swatchGap = 10;
            const int stampGap = 8;
            const int tagGap = 8;
            bool roomy = bottom - top >= 600;
            int swatchH = roomy ? 60 : 42;
            int tagH = roomy ? 42 : 34;
            int stampSize = Math.Clamp((w - stampGap * 7) / 8, 38, roomy ? 68 : 48);
            string[] tags = DreamCardProfile.ValidTagIds;
            int tagCols = ChipColumns(tags.Select(tag => "#" + LocalizeTag(tag)), w, tagGap);
            int tagRows = (tags.Length + tagCols - 1) / tagCols;
            int tagsH = tagRows * tagH + (tagRows - 1) * tagGap;

            int authorH = DreamTextBox.HeightFor(1);
            int fixedH = authorH + _captionH + (_captionH + swatchH) + (_captionH + stampSize) + tagsH;
            (int lines, int gap) = ShareForm(bottom - top, fixedH, gaps: 4);

            _authorLabel = _helper.Translation.Get("album.export.author_label");
            int authorLabelW = Math.Min(w / 3, (int)Math.Ceiling(Game1.smallFont.MeasureString(_authorLabel).X) + 12);
            _authorLabelPos = new Vector2(x, top + (authorH - Game1.smallFont.LineSpacing) / 2 + DreamUiTheme.TextDrop);
            _authorBox.Place(x + authorLabelW, top, w - authorLabelW);

            int y = top + authorH + gap + _captionH;
            _welcomeBox.Place(x, y, w, lines);

            y = _welcomeBox.Bounds.Bottom + gap + _captionH;
            _themeSwatches.Clear();
            int swatchW = Math.Max(46, (w - swatchGap * 5) / 6);
            for (int i = 0; i < DreamCardProfile.ValidThemeIds.Length; i++)
                _themeSwatches.Add((DreamCardProfile.ValidThemeIds[i], new Rectangle(x + i * (swatchW + swatchGap), y, swatchW, swatchH)));

            y += swatchH + gap + _captionH;
            _stampButtons.Clear();
            for (int i = 0; i < DreamCardProfile.ValidStampIds.Length; i++)
                _stampButtons.Add((DreamCardProfile.ValidStampIds[i], new Rectangle(x + i * (stampSize + stampGap), y, stampSize, stampSize)));

            y += stampSize + gap;
            _tagChips.Clear();
            int tagW = (w - tagGap * (tagCols - 1)) / tagCols;
            for (int i = 0; i < tags.Length; i++)
                _tagChips.Add((tags[i], new Rectangle(x + i % tagCols * (tagW + tagGap), y + i / tagCols * (tagH + tagGap), tagW, tagH)));
        }

        /// <summary>Sub-tab 2: music, personality of the host and the phrase they say during the walk.</summary>
        private void LayOutHostForm(int x, int w, int top, int bottom)
        {
            int rowH = bottom - top >= 600 ? 46 : 38;
            const int gapX = 10;
            const int gapY = 8;
            string[] hosts = DreamHostAppearance.ValidArchetypes;
            int cols = ChipColumns(hosts.Select(id => _helper.Translation.Get($"host.archetype.{id}").ToString()), w, gapX);
            int rows = (hosts.Length + cols - 1) / cols;
            int hostsH = rows * rowH + (rows - 1) * gapY;

            // As tall as the longest description, so that the box never jumps when the personality changes
            _archetypeDescLines = hosts.Select(id => DreamUiTheme.WrapLines(Game1.smallFont, _helper.Translation.Get($"host.archetype.desc.{id}"), w - 24)).ToArray();
            int descH = Math.Min(4, _archetypeDescLines.Max(lines => lines.Length)) * DreamUiTheme.LineHeight + 16;

            int fixedH = (_captionH + rowH) + (_captionH + hostsH) + descH + _captionH;
            (int phraseLines, int gap) = ShareForm(bottom - top, fixedH, gaps: 3);

            int y = top + _captionH;
            const int arrowW = 38;
            int testW = Math.Max(
                DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _helper.Translation.Get("album.designer.music_test"), hasIcon: true, height: rowH, horizontalPad: 20),
                DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _helper.Translation.Get("album.designer.music_stop"), hasIcon: true, height: rowH, horizontalPad: 20));
            _musicPrevBtnBounds = new Rectangle(x, y, arrowW, rowH);
            _musicTestBtnBounds = new Rectangle(x + w - testW, y, testW, rowH);
            _musicNextBtnBounds = new Rectangle(_musicTestBtnBounds.X - 8 - arrowW, y, arrowW, rowH);
            _musicLabelBounds = new Rectangle(_musicPrevBtnBounds.Right + 8, y, Math.Max(90, _musicNextBtnBounds.X - 16 - _musicPrevBtnBounds.Right), rowH);

            y += rowH + gap + _captionH;
            _archetypeButtons.Clear();
            int hostW = (w - gapX * (cols - 1)) / cols;
            for (int i = 0; i < hosts.Length; i++)
                _archetypeButtons.Add((i, hosts[i], new Rectangle(x + i % cols * (hostW + gapX), y + i / cols * (rowH + gapY), hostW, rowH)));

            y += hostsH + gap;
            _archetypeDescBounds = new Rectangle(x, y, w, descH);
            _tourLineBox.Place(x, y + descH + gap + _captionH, w, phraseLines);
        }

        /// <summary>Right column: live card, code, big button, permission, news and utilities.</summary>
        private void LayOutPreviewColumn(int x, int w, int topY, int panelBottom)
        {
            const int gap = 8;
            SpriteFont font = Game1.smallFont;
            int cardTopY = topY + _captionH + 2;
            int belowCardH = 198 + DreamUiTheme.LineHeight * 2; // two lines of news
            _liveCardBounds = new Rectangle(x, cardTopY, w, Math.Clamp(panelBottom - cardTopY - belowCardH, 196, 440));

            int Fit(string key, object? tokens = null) =>
                DreamUiTheme.MeasureButtonWidth(font, _helper.Translation.Get(key, tokens), hasIcon: true, height: 38, horizontalPad: 14);

            // Buttons that would not be read whole keep their icon and say their name when pointed at
            const int iconOnlyW = 46;
            int codeRowY = _liveCardBounds.Bottom + 12;
            int copyW = Fit("album.designer.copy_short");
            int newW = Fit("album.designer.new_short");
            _codeButtonsCompact = w - copyW - newW - gap * 2 < 170;
            if (_codeButtonsCompact)
                copyW = newW = iconOnlyW;
            _newCodeBtnBounds = new Rectangle(x + w - newW, codeRowY, newW, 38);
            _copyMyCodeBtnBounds = new Rectangle(_newCodeBtnBounds.X - gap - copyW, codeRowY, copyW, 38);
            _myCodePlaqueBounds = new Rectangle(x, codeRowY, _copyMyCodeBtnBounds.X - gap - x, 38);

            _primarySubmitBtnBounds = new Rectangle(x, codeRowY + 46, w, 48);

            // v1.3.0 creator control: full label when it fits, short label otherwise (never "...")
            _allowCopyCheckBounds = new Rectangle(x, _primarySubmitBtnBounds.Bottom + 6, w, 36);
            _allowCopyLabel = _helper.Translation.Get("album.designer.allow_copy");
            if (font.MeasureString(_allowCopyLabel).X > w - 48)
                _allowCopyLabel = _helper.Translation.Get("album.designer.allow_copy_short");
            _allowCopyCheckPos = new Vector2(x + 4, _allowCopyCheckBounds.Y);
            _allowCopyLabelPos = new Vector2(x + 44, _allowCopyCheckBounds.Y + (36 - font.LineSpacing) / 2 + DreamUiTheme.TextDrop);

            int utilY = panelBottom - 38;
            int farmsW = Fit("album.designer.my_farms_short", new { count = Math.Max(10, _catalog.CountMyOwnedFarms()) });
            int statsW = Fit("community.stats.button");
            int exportsW = Fit("album.export.open_folder");
            _exportsButtonCompact = farmsW + statsW + exportsW + gap * 2 > w;
            if (_exportsButtonCompact)
                exportsW = iconOnlyW;
            _statsButtonCompact = farmsW + statsW + exportsW + gap * 2 > w;
            if (_statsButtonCompact)
                statsW = iconOnlyW;

            int spare = Math.Max(0, w - farmsW - statsW - exportsW - gap * 2);
            farmsW += _statsButtonCompact ? spare : spare / 2;
            statsW += _statsButtonCompact ? 0 : spare - spare / 2;
            _manageMyFarmsBtnBounds = new Rectangle(x, utilY, farmsW, 38);
            _myStatsBtnBounds = new Rectangle(_manageMyFarmsBtnBounds.Right + gap, utilY, statsW, 38);
            _openExportsBtnBounds = new Rectangle(_myStatsBtnBounds.Right + gap, utilY, exportsW, 38);
        }

        private void RebuildCardGrid()
        {
            _cardLayouts.Clear();
            int gridX = xPositionOnScreen + 28;
            int gridW = width - 56;
            int gridY = (_chipsBottomY > 0 ? _chipsBottomY : _chipSeasonBounds.Bottom) + 10;

            bool showHallBanner = (_filterMode == FilterMode.Winners || _filterMode == FilterMode.TopWeek) &&
                                  _catalog.HallOfFame.Count > 0;
            if (showHallBanner)
            {
                _hallOfFameBannerBounds = new Rectangle(gridX, gridY, gridW, 34);
                gridY = _hallOfFameBannerBounds.Bottom + 10;
            }
            else
            {
                _hallOfFameBannerBounds = Rectangle.Empty;
            }

            int gridH = _prevPageBounds.Y - gridY - 12;
            int gapX = 16;
            int gapY = 12;

            // v2.0.0: a card needs at least its photo, the name of the farm and the row of the code. On a small screen two rows
            // of them covered each other's names and ran out of the album: then there is only one, with one more column
            int minCardH = 10 + 74 + 6 + DreamUiTheme.LineHeight + 4 + 34 + 10;
            _gridRows = gridH >= minCardH * 2 + gapY ? 2 : 1;

            // With three farms or fewer there is no fourth column to leave empty
            _gridCols = width >= 1400 && _filteredEntries.Count > 3 ? 4 : width >= 1060 || (_gridRows == 1 && width >= 900) ? 3 : 2;
            _currentPage = Math.Clamp(_currentPage, 0, TotalPages - 1);

            int startIdx = _currentPage * CardsPerPage;
            int count = Math.Min(CardsPerPage, _filteredEntries.Count - startIdx);
            if (count <= 0)
                return;

            int cardW = (gridW - gapX * (_gridCols - 1)) / _gridCols;

            // A single row of farms takes the room of the row that is missing, and its photos grow with it
            int rows = TotalPages == 1 ? (count + _gridCols - 1) / _gridCols : _gridRows;
            int cardH = Math.Max(minCardH, Math.Min((gridH - gapY * (rows - 1)) / rows, cardW));

            // Under the photo: name, author, tags and the row of the code
            int captionsH = DreamUiTheme.LineHeight * 2 + 96;

            for (int i = 0; i < count; i++)
            {
                int col = i % _gridCols;
                int row = i / _gridCols;
                int x = gridX + col * (cardW + gapX);
                int y = gridY + row * (cardH + gapY);

                var cardBounds = new Rectangle(x, y, cardW, cardH);
                int pad = 10;
                int previewH = Math.Max(cardH - captionsH - pad, Math.Clamp((int)(cardH * 0.42f), 74, 118));
                var previewBounds = new Rectangle(x + pad, y + pad, cardW - pad * 2, previewH);
                var starBounds = new Rectangle(previewBounds.Right - 36, previewBounds.Y + 4, 32, 32);

                int visitW = Math.Max(84, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, _helper.Translation.Get("album.card.visit_button"), hasIcon: true, height: 34, horizontalPad: 16));
                int visitH = 34;

                // The whole code matters more than the word beside the bus
                int codeW = (int)Math.Ceiling(Game1.smallFont.MeasureString(_filteredEntries[startIdx + i].Snapshot.DreamCode ?? string.Empty).X) + 16;
                bool isVisitCompact = codeW > cardW - pad * 2 - visitW - 8;
                if (isVisitCompact)
                    visitW = 46;
                var visitBounds = new Rectangle(x + cardW - pad - visitW, y + cardH - pad - visitH, visitW, visitH);

                DreamCatalogEntry cardEntry = _filteredEntries[startIdx + i];
                string seasonLabel = LocalizeSeason(cardEntry.Snapshot.Season);
                string typeLabel = LocalizeFarmType(cardEntry.Snapshot.FarmTypeId);
                bool copyable = IsCopyable(cardEntry);
                string copyLabel = _helper.Translation.Get(copyable ? "album.badge.copyable" : "album.badge.visit_only");
                int visitedW = _catalog.IsVisited(cardEntry.Snapshot.Id)
                    ? (int)Math.Ceiling(Game1.smallFont.MeasureString(_helper.Translation.Get("album.card.visited_badge")).X) + 24
                    : 0;

                _cardLayouts.Add(new CardLayout
                {
                    Entry = cardEntry,
                    CardBounds = cardBounds,
                    PreviewBounds = previewBounds,
                    StarButtonBounds = starBounds,
                    VisitButtonBounds = visitBounds,
                    IsVisitCompact = isVisitCompact,
                    SeasonLabel = seasonLabel,
                    SeasonBadgeW = (int)Math.Ceiling(Game1.smallFont.MeasureString(seasonLabel).X) + 14,
                    VisitedBadgeW = visitedW,
                    FarmTypeLabel = typeLabel,
                    FarmTypeBadgeW = (int)Math.Ceiling(Game1.smallFont.MeasureString(typeLabel).X) + 14,
                    FarmTypeMatches = FarmTypeNames.MatchesCurrent(cardEntry.Snapshot.FarmTypeId),
                    FarmTypeColor = FarmTypePillColor(cardEntry.Snapshot.FarmTypeId),
                    CopyLabel = copyLabel,
                    CopyBadgeW = (int)Math.Ceiling(Game1.smallFont.MeasureString(copyLabel).X) + 14,
                    Copyable = copyable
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
            DreamNotice.Show(_helper.Translation.Get("album.search.code_not_found", new { code = displayCode }), HUDMessage.error_type);
        }

        private void LayoutDetailBottomBar(DreamCatalogEntry? entry)
        {
            int padX = 28;
            int innerX = xPositionOnScreen + padX;
            int innerW = Math.Max(420, width - padX * 2);
            int detailBtnY = yPositionOnScreen + height - 66;
            const int btnH = 44;
            const int gap = 8;

            bool isCloud = entry?.IsCloudOrigin == true;
            bool isOwned = entry != null && (entry.IsOwnedByPlayer || entry.IsLocalExport);
            bool showSecondary = entry != null && (isOwned || isCloud);

            string backLbl = _helper.Translation.Get("album.details.back");
            string favLbl = _helper.Translation.Get("album.details.favorited");
            string heartLbl = _helper.Translation.Get("community.heart.hearted");
            string voteLbl = _helper.Translation.Get("community.vote.voted", new { rem = _catalog.RemainingWeeklyVotes, max = _catalog.MaxWeeklyVotes });
            string secLbl = isOwned
                ? _helper.Translation.Get("album.details.delete_button").ToString()
                : _helper.Translation.Get("album.details.report_button").ToString();
            string visitLbl = _helper.Translation.Get("album.card.board_button");

            int backW = Math.Max(92, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, backLbl, hasIcon: false, height: btnH, horizontalPad: 22));
            int favW = Math.Max(124, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, favLbl, hasIcon: true, height: btnH, horizontalPad: 20));
            int heartW = isCloud ? Math.Max(114, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, heartLbl, hasIcon: true, height: btnH, horizontalPad: 20)) : 0;
            int voteW = isCloud ? Math.Max(136, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, voteLbl, hasIcon: true, height: btnH, horizontalPad: 20)) : 0;
            int secW = showSecondary ? Math.Max(108, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, secLbl, hasIcon: true, height: btnH, horizontalPad: 20)) : 0;
            int visitW = Math.Max(158, DreamUiTheme.MeasureButtonWidth(Game1.smallFont, visitLbl, hasIcon: true, height: btnH, horizontalPad: 24));
            bool showCopy = entry != null && _detailCopyBtnW > 0;
            int copyW = showCopy ? _detailCopyBtnW : 0;

            // Count active buttons to guarantee zero overlap even on narrow viewports
            int activeCount = 3 + (isCloud ? 2 : 0) + (showSecondary ? 1 : 0) + (showCopy ? 1 : 0);
            int totalGap = (activeCount - 1) * gap;
            int sumW = backW + favW + heartW + voteW + secW + visitW + copyW;
            int maxContentW = Math.Max(320, innerW - totalGap);

            if (sumW > maxContentW)
            {
                float ratio = maxContentW / (float)sumW;
                backW = Math.Max(68, (int)Math.Floor(backW * ratio));
                favW = Math.Max(84, (int)Math.Floor(favW * ratio));
                if (isCloud)
                {
                    heartW = Math.Max(78, (int)Math.Floor(heartW * ratio));
                    voteW = Math.Max(88, (int)Math.Floor(voteW * ratio));
                }
                if (showSecondary)
                    secW = Math.Max(76, (int)Math.Floor(secW * ratio));
                if (showCopy)
                    copyW = Math.Max(96, (int)Math.Floor(copyW * ratio));

                int usedWithoutVisit = backW + favW + heartW + voteW + secW + copyW;
                visitW = Math.Max(96, maxContentW - usedWithoutVisit);
            }

            _detailBackBtnBounds = new Rectangle(innerX, detailBtnY, backW, btnH);

            int rightCursor = innerX + innerW;
            _detailVisitBtnBounds = new Rectangle(rightCursor - visitW, detailBtnY, visitW, btnH);
            rightCursor = _detailVisitBtnBounds.X - gap;

            if (showCopy)
            {
                _detailCopyBtnBounds = new Rectangle(rightCursor - copyW, detailBtnY, copyW, btnH);
                rightCursor = _detailCopyBtnBounds.X - gap;
            }
            else
            {
                _detailCopyBtnBounds = Rectangle.Empty;
            }

            if (showSecondary)
            {
                _detailSecondaryActionBtnBounds = new Rectangle(rightCursor - secW, detailBtnY, secW, btnH);
                rightCursor = _detailSecondaryActionBtnBounds.X - gap;
            }
            else
            {
                _detailSecondaryActionBtnBounds = Rectangle.Empty;
            }

            if (isCloud)
            {
                _detailVoteBtnBounds = new Rectangle(rightCursor - voteW, detailBtnY, voteW, btnH);
                rightCursor = _detailVoteBtnBounds.X - gap;

                _detailHeartBtnBounds = new Rectangle(rightCursor - heartW, detailBtnY, heartW, btnH);
                rightCursor = _detailHeartBtnBounds.X - gap;
            }
            else
            {
                _detailVoteBtnBounds = Rectangle.Empty;
                _detailHeartBtnBounds = Rectangle.Empty;
            }

            // Guarantee Favorite button never overlaps Back button and is never Rectangle.Empty
            int favX = Math.Max(_detailBackBtnBounds.Right + gap, rightCursor - favW);
            int clampedFavW = Math.Max(64, Math.Min(favW, rightCursor - favX));
            _detailFavBtnBounds = new Rectangle(favX, detailBtnY, clampedFavW, btnH);
        }

        private void OpenDetailsFor(DreamCatalogEntry entry)
        {
            _selectedDetailEntry = entry;
            _pendingReportConfirmCode = null;
            _isZoomingMap = false;
            RefreshDetailModalCache(entry);
        }

        private void DownloadCloudDreamAndOpen(string dreamCode, bool autoVisit, bool openCopyModal = false)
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
                        DreamNotice.Show(result.Message, HUDMessage.achievement_type);
                    return;
                }

                if (result.Success && result.Entry != null)
                {
                    ClearCloudBanner();
                    ApplyFilterAndSort();
                    RebuildCardGrid();
                    DreamNotice.Show(result.Message, HUDMessage.achievement_type);

                    if (autoVisit)
                    {
                        UnselectAllTextBoxes();
                        exitThisMenu(playSound: false);
                        _tourManager.StartTour(result.Entry);
                    }
                    else if (openCopyModal)
                    {
                        // On-demand download for "Apply / Blueprint": open the copy modal as soon as it arrives
                        _activeTab = 0;
                        OpenDetailsFor(result.Entry);
                        OpenCopyModal(result.Entry);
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
                    DreamNotice.Show(result.Message, HUDMessage.error_type);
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
                DreamNotice.Show(offMsg, HUDMessage.error_type);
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
                    DreamNotice.Show(result.Message, HUDMessage.newQuest_type);
                    PlaySafeSound("coin");
                }
                else
                {
                    SetCloudBanner(result.Message, isError: true, durationTicks: 240);
                    DreamNotice.Show(result.Message, HUDMessage.error_type);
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

            if (_journalBtnBounds.Contains(x, y))
            {
                _hoverTooltipTitle = _journalLabel;
                _hoverTooltipSubtitle = _helper.Translation.Get("album.journal.tooltip");
                return;
            }

            if (_refreshBtnBounds.Contains(x, y))
            {
                _hoverTooltipTitle = _helper.Translation.Get("album.refresh.label");
                _hoverTooltipSubtitle = _helper.Translation.Get("album.refresh.tooltip");
                return;
            }

            if (!_blueprintActiveBtnBounds.IsEmpty && _blueprintActiveBtnBounds.Contains(x, y))
            {
                _hoverTooltipTitle = _blueprintActiveLabel;
                _hoverTooltipSubtitle = _helper.Translation.Get("album.header.blueprint_tooltip", new { code = _copyUi?.Blueprint.DreamCode ?? string.Empty });
                return;
            }

            if (!_undoCopyBtnBounds.IsEmpty && _undoCopyBtnBounds.Contains(x, y))
            {
                _hoverTooltipTitle = _undoConfirmPending ? _undoConfirmLabel : _undoCopyLabel;
                _hoverTooltipSubtitle = _helper.Translation.Get("album.header.undo_tooltip");
                return;
            }

            if (_activeTab == 0 && _selectedDetailEntry != null && !_detailCopyBtnBounds.IsEmpty && _detailCopyBtnBounds.Contains(x, y))
            {
                _hoverTooltipTitle = _detailCopyLabel;
                _hoverTooltipSubtitle = _tourManager.IsInTour
                    ? _helper.Translation.Get("album.details.copy_disabled_tour")
                    : (IsCopyable(_selectedDetailEntry)
                        ? _helper.Translation.Get("album.details.copy_tooltip")
                        : _helper.Translation.Get("album.details.copy_disabled_creator"));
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
                    Rectangle starHit = new(card.StarButtonBounds.X, card.StarButtonBounds.Y - 3, card.StarButtonBounds.Width, card.StarButtonBounds.Height + 3);
                    if (card.CardBounds.Contains(x, y) && !starHit.Contains(x, y) && !card.VisitButtonBounds.Contains(x, y))
                    {
                        _hoverTooltipTitle = $"{card.Entry.Snapshot.FarmName} ({card.Entry.Snapshot.DreamCode})";
                        _hoverTooltipSubtitle = _helper.Translation.Get("album.card.hover_hint");
                        return;
                    }
                }
            }
            else if (_activeTab == 0 && _selectedDetailEntry != null)
            {
                DreamCatalogEntry dEntry = _selectedDetailEntry;
                if (dEntry.IsCloudOrigin && _detailVoteBtnBounds.Contains(x, y))
                {
                    bool isOwn = dEntry.IsOwnedByPlayer || dEntry.IsLocalExport;
                    bool isVisited = _catalog.IsVisited(dEntry.Snapshot.Id);
                    if (isOwn)
                    {
                        _hoverTooltipTitle = _helper.Translation.Get("community.vote.button", new { rem = _catalog.RemainingWeeklyVotes, max = _catalog.MaxWeeklyVotes });
                        _hoverTooltipSubtitle = _helper.Translation.Get("community.vote.own_tooltip");
                        return;
                    }
                    if (!isVisited)
                    {
                        _hoverTooltipTitle = _helper.Translation.Get("community.vote.button", new { rem = _catalog.RemainingWeeklyVotes, max = _catalog.MaxWeeklyVotes });
                        _hoverTooltipSubtitle = _helper.Translation.Get("community.vote.visit_first");
                        return;
                    }
                }
            }
            else if (_activeTab == 1)
            {
                if (_myStatsBtnBounds.Contains(x, y))
                {
                    _hoverTooltipTitle = _helper.Translation.Get("community.stats.button");
                    _hoverTooltipSubtitle = _helper.Translation.Get("community.stats.tooltip");
                    return;
                }

                if (_newCodeBtnBounds.Contains(x, y) && _catalog.HasActiveBoundDreamForCurrentSave(out _))
                {
                    _hoverTooltipTitle = _helper.Translation.Get("album.designer.new_short");
                    _hoverTooltipSubtitle = _helper.Translation.Get("album.designer.new_code_locked_tooltip");
                    return;
                }

                // Buttons without letters say their name
                if (_codeButtonsCompact && _newCodeBtnBounds.Contains(x, y))
                    _hoverTooltipTitle = _cachedNewShortLabel;
                else if (_codeButtonsCompact && _copyMyCodeBtnBounds.Contains(x, y))
                    _hoverTooltipTitle = _detailCopyShortLabel;
                else if (_exportsButtonCompact && _openExportsBtnBounds.Contains(x, y))
                    _hoverTooltipTitle = _cachedOpenExportsLabel;
                else if (_serverBadgeCompact && _cachedSrvRect.Contains(x, y))
                    _hoverTooltipTitle = _cachedSrvLabel;
                if (_hoverTooltipTitle != null)
                    return;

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

            // v1.3.0 header: Blueprint Active + Undo Copy (2-step confirmation)
            if (!_undoCopyBtnBounds.IsEmpty && _undoCopyBtnBounds.Contains(x, y))
            {
                if (_undoConfirmPending)
                {
                    RunUndoCopy();
                }
                else
                {
                    _undoConfirmPending = true;
                    RollbackMetadata? meta = _copyUi?.Rollback.GetRollbackMetadata();
                    string hint = _helper.Translation.Get("album.header.undo_hint", new
                    {
                        code = meta?.AppliedDreamCode ?? "?",
                        farm = meta?.AppliedFarmName ?? string.Empty
                    });
                    DreamNotice.Show(DreamFarmCopyPrecheckService.SanitizePlain(hint), HUDMessage.newQuest_type);
                    PlaySafeSound("bigSelect");
                }
                return;
            }

            _undoConfirmPending = false;

            if (!_blueprintActiveBtnBounds.IsEmpty && _blueprintActiveBtnBounds.Contains(x, y) && _copyUi != null)
            {
                PersistMyCardProfile();
                UnselectAllTextBoxes();
                exitThisMenu(playSound: false);
                _copyUi.OpenMaterialsMenu();
                return;
            }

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
                    RefreshDesignerCache();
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

            if (_journalBtnBounds.Contains(x, y) && _openJournal != null)
            {
                PersistMyCardProfile();
                UnselectAllTextBoxes();
                exitThisMenu(playSound: false);
                _openJournal();
                return;
            }

            if (_refreshBtnBounds.Contains(x, y))
            {
                UnselectAllTextBoxes();
                _catalog.ReloadCatalog();
                _liveStats = _exporter.GetLiveFarmPreviewStats();
                RefreshDesignerCache();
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
                    DreamNotice.Show(_helper.Translation.Get("album.decor_quick.where_tooltip"), HUDMessage.error_type);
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
            Rectangle searchRect = _searchBox.Bounds;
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
                _sortMode = (SortMode)(((int)_sortMode + 1) % 6);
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
                    return;
                }

                // v1.3.2 (B16): if only undownloaded cloud stubs exist, download a random stub on demand instead of opening an empty tour.
                DreamCatalogEntry? randomStub = _catalog.GetRandomCloudStub(_tourManager.ActiveEntry?.Snapshot.Id);
                if (randomStub != null && _submissionClient.IsCloudOnlineEnabled)
                {
                    UnselectAllTextBoxes();
                    DownloadCloudDreamAndOpen(randomStub.Snapshot.DreamCode, autoVisit: true);
                }
                else
                {
                    PlaySafeSound("cancel");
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
                // Tolerate the -3px visual hover lift on StarButtonBounds BEFORE checking CardBounds
                Rectangle starHit = new(card.StarButtonBounds.X, card.StarButtonBounds.Y - 3, card.StarButtonBounds.Width, card.StarButtonBounds.Height + 3);
                if (starHit.Contains(x, y))
                {
                    bool nowFav = _catalog.ToggleFavorite(card.Entry);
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
                PreviewOf(entry) != null)
            {
                _isZoomingMap = true;
                PlaySafeSound("bigSelect");
                return;
            }

            if (_detailCopyCodeInlineBtnBounds.Contains(x, y))
            {
                CopyCode(entry.Snapshot.DreamCode);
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
                bool nowFav = _catalog.ToggleFavorite(entry);
                PlaySafeSound(nowFav ? "coin" : "smallSelect");
                if (_filterMode == FilterMode.Favorites || _sortMode == SortMode.Favorites)
                {
                    ApplyFilterAndSort();
                    RebuildCardGrid();
                }
                return;
            }

            if (entry.IsCloudOrigin && _detailHeartBtnBounds.Contains(x, y))
            {
                string code = entry.Snapshot.DreamCode;
                if (_submissionClient.IsReactionInFlight(code, "heart"))
                    return;

                string farmName = entry.Snapshot.FarmName;
                PlaySafeSound("coin");
                _submissionClient.ToggleHeartAsync(code, res =>
                {
                    if (res.Success && res.Meta != null)
                    {
                        entry.Community.CopyFrom(res.Meta);
                        string msg = _helper.Translation.Get(
                            res.Meta.MyHearted ? "community.heart.added" : "community.heart.removed",
                            new { farm = farmName });
                        DreamNotice.Show(msg, HUDMessage.achievement_type);
                    }
                    else if (!string.IsNullOrWhiteSpace(res.Message))
                    {
                        DreamNotice.Show(res.Message, HUDMessage.error_type);
                    }
                });
                return;
            }

            if (entry.IsCloudOrigin && _detailVoteBtnBounds.Contains(x, y))
            {
                bool isOwn = entry.IsOwnedByPlayer || entry.IsLocalExport;
                bool isVisited = _catalog.IsVisited(entry.Snapshot.Id);
                if (isOwn)
                {
                    DreamNotice.Show(_helper.Translation.Get("community.vote.self_error"), HUDMessage.error_type);
                    PlaySafeSound("cancel");
                    return;
                }

                if (!isVisited)
                {
                    DreamNotice.Show(_helper.Translation.Get("community.vote.visit_first"), HUDMessage.newQuest_type);
                    PlaySafeSound("cancel");
                    return;
                }

                string code = entry.Snapshot.DreamCode;
                if (_submissionClient.IsReactionInFlight(code, "vote"))
                    return;

                string farmName = entry.Snapshot.FarmName;
                PlaySafeSound("reward");
                _submissionClient.ToggleWeeklyVoteAsync(code, res =>
                {
                    if (res.Success && res.Meta != null)
                    {
                        entry.Community.CopyFrom(res.Meta);
                        string msg = _helper.Translation.Get(
                            res.Meta.MyVoted ? "community.vote.added" : "community.vote.removed",
                            new { farm = farmName, rem = _catalog.RemainingWeeklyVotes, max = _catalog.MaxWeeklyVotes });
                        DreamNotice.Show(msg, HUDMessage.achievement_type);
                    }
                    else if (!string.IsNullOrWhiteSpace(res.Message))
                    {
                        DreamNotice.Show(res.Message, HUDMessage.error_type);
                    }
                });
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
                    DreamNotice.Show(hint, HUDMessage.newQuest_type);
                    PlaySafeSound("smallSelect");
                }
                return;
            }

            if (!_detailCopyBtnBounds.IsEmpty && _detailCopyBtnBounds.Contains(x, y))
            {
                if (!CanOpenCopyFor(entry))
                {
                    string why = _tourManager.IsInTour ? "album.details.copy_disabled_tour" : "album.details.copy_disabled_creator";
                    DreamNotice.Show(_helper.Translation.Get(why), HUDMessage.error_type);
                    PlaySafeSound("cancel");
                    return;
                }

                OpenCopyModal(entry);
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

            Rectangle confirmInputRect = _deleteConfirmBox.Bounds;
            if (confirmInputRect.Contains(x, y))
            {
                UnselectAllTextBoxes();
                _deleteConfirmBox.SelectMe();
                return;
            }

            if (_delCopyCodeBtnBounds.Contains(x, y))
            {
                CopyCode(entry.Snapshot.DreamCode);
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
                RefreshDesignerCache();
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
            if (_allowCopyCheckBounds.Contains(x, y))
            {
                bool current = _catalog.Prefs.MyAllowFarmCopy ?? _config.DefaultAllowFarmCopy;
                _catalog.SetMyAllowFarmCopy(!current);
                PlaySafeSound("drumkit6");
                DreamNotice.Show(
                    _helper.Translation.Get(!current ? "album.designer.allow_copy_on" : "album.designer.allow_copy_off"),
                    HUDMessage.newQuest_type);
                return;
            }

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
                if (_authorBox.Bounds.Contains(x, y))
                {
                    UnselectAllTextBoxes();
                    _authorBox.SelectMe();
                    return;
                }

                if (_welcomeBox.Bounds.Contains(x, y))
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
                if (_tourLineBox.Bounds.Contains(x, y))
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
                    DreamNotice.Show(_helper.Translation.Get("album.designer.new_code_locked_tooltip"), HUDMessage.error_type);
                    PlaySafeSound("cancel");
                    return;
                }

                _myDreamCode = _catalog.RegenerateMyDreamCode();
                PersistMyCardProfile();
                RefreshDesignerCache();
                PlaySafeSound("shwip");
                return;
            }

            if (_copyMyCodeBtnBounds.Contains(x, y))
            {
                CopyCode(_myDreamCode);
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
                    exitThisMenu(playSound: false);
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

            if (_myStatsBtnBounds.Contains(x, y))
            {
                if (_isLoadingMyStats)
                    return;

                bool hasBound = _catalog.HasActiveBoundDreamForCurrentSave(out string statsCode);
                string targetCode = hasBound ? statsCode : _myDreamCode;
                if (string.IsNullOrWhiteSpace(targetCode) || (!hasBound && _catalog.FindOwnedRecord(targetCode) == null))
                {
                    _myLiveStatsMeta = null;
                    _myLiveStatsError = _helper.Translation.Get("community.stats.none_bound");
                    DreamNotice.Show(_myLiveStatsError, HUDMessage.newQuest_type);
                    PlaySafeSound("cancel");
                    return;
                }

                _isLoadingMyStats = true;
                _myLiveStatsError = null;
                PlaySafeSound("shwip");
                _submissionClient.FetchFarmStatsAsync(targetCode, res =>
                {
                    _isLoadingMyStats = false;
                    if (res.Success && res.Meta != null)
                    {
                        _myLiveStatsMeta = res.Meta.Clone();
                        _myLiveStatsError = null;
                        PlaySafeSound("coin");
                    }
                    else
                    {
                        _myLiveStatsMeta = null;
                        _myLiveStatsError = res.Message;
                        if (!string.IsNullOrWhiteSpace(res.Message))
                            DreamNotice.Show(res.Message, HUDMessage.error_type);
                    }
                });
                return;
            }

            if (_openExportsBtnBounds.Contains(x, y))
            {
                PlaySafeSound("smallSelect");
                OpenExportsFolderSafely();
            }
        }

        /// <summary>Copies a Dream Code. Where there is no clipboard it only shows the code, to write it down.</summary>
        private void CopyCode(string code)
        {
            bool copied = _submissionClient.TryCopyDreamCodeToClipboard(code);
            PlaySafeSound(copied ? "coin" : "cancel");
            DreamNotice.Show(copied ? _helper.Translation.Get("album.details.code_copied", new { code }) : code, HUDMessage.newQuest_type);
        }

        /// <summary>
        /// Never launches anything outside the game: the folder path is copied to the clipboard and shown on screen,
        /// so the player can paste it into their own file manager.
        /// </summary>
        private void OpenExportsFolderSafely()
        {
            string dir = _exporter.ExportsRootDirectory;
            bool copied = false;
            try
            {
                Directory.CreateDirectory(dir);
                if (Constants.TargetPlatform != GamePlatform.Android)
                    copied = DeviceClipboard.SetText(dir);
            }
            catch (Exception ex)
            {
                _monitor.Log($"Could not copy the Exports folder path: {ex.Message}", LogLevel.Trace);
            }

            string toast = _helper.Translation.Get(copied ? "album.export.folder_copied_toast" : "album.export.folder_opened_toast", new { path = dir });
            DreamNotice.Show(toast, HUDMessage.newQuest_type);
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
                {
                    _liveStats = _exporter.GetLiveFarmPreviewStats();
                    RefreshDesignerCache();
                }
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
                {
                    _liveStats = _exporter.GetLiveFarmPreviewStats();
                    RefreshDesignerCache();
                }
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
                new Vector2(xPositionOnScreen + (width - titleSize.X) / 2f, yPositionOnScreen + 8 + Math.Min(0, (50 - Game1.dialogueFont.LineSpacing) / 2)),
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

        /// <summary>The photo of the farm or, if it came without one, what the player painted there.</summary>
        private Texture2D? PreviewOf(DreamCatalogEntry entry)
        {
            Texture2D? photo = entry.GetPreviewTexture(_monitor);
            if (photo == null && _journal?.LastCardOf(entry.Snapshot.DreamCode) is { } card)
                photo = _journal.GetPicture(card);
            return photo;
        }

        private void DrawHeaderControls(SpriteBatch b, int mx, int my)
        {
            string exploreLabel = _helper.Translation.Get("album.tab.explore", new { count = _catalog.Entries.Count });
            string exportLabel = _helper.Translation.Get("album.tab.export");

            DreamUiTheme.DrawStyledButton(
                b, _exploreTabBounds, exploreLabel, Game1.smallFont, ButtonStyle.Tab,
                _exploreTabBounds.Contains(mx, my), isSelected: _activeTab == 0, icon: DreamIconKind.Album, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _exportTabBounds, exportLabel, Game1.smallFont, ButtonStyle.Tab,
                _exportTabBounds.Contains(mx, my), isSelected: _activeTab == 1, icon: DreamIconKind.StarFilled, textScale: 1f);

            bool cloudBusy = _submissionClient.IsFetchingCatalog;
            DreamUiTheme.DrawStyledButton(
                b,
                _cloudCatalogBtnBounds,
                _headerRightCompact ? string.Empty : _helper.Translation.Get("album.cloud.button").ToString(),
                Game1.smallFont,
                _submissionClient.IsCloudOnlineEnabled ? ButtonStyle.Cloud : ButtonStyle.Neutral,
                !cloudBusy && _cloudCatalogBtnBounds.Contains(mx, my),
                isDisabled: cloudBusy,
                icon: DreamIconKind.Cloud,
                textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b,
                _journalBtnBounds,
                _isJournalCompact ? string.Empty : _journalLabel,
                Game1.smallFont,
                ButtonStyle.Action,
                _journalBtnBounds.Contains(mx, my),
                icon: DreamIconKind.Pencil,
                textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b,
                _refreshBtnBounds,
                string.Empty,
                Game1.smallFont,
                ButtonStyle.Neutral,
                _refreshBtnBounds.Contains(mx, my),
                icon: DreamIconKind.Refresh,
                textScale: 1f);

            if (!_blueprintActiveBtnBounds.IsEmpty)
            {
                DreamUiTheme.DrawStyledButton(
                    b,
                    _blueprintActiveBtnBounds,
                    _headerButtonsCompact ? string.Empty : _blueprintActiveLabel,
                    Game1.smallFont,
                    ButtonStyle.Primary,
                    _blueprintActiveBtnBounds.Contains(mx, my),
                    icon: DreamIconKind.Target,
                    textScale: 1f);
            }

            if (!_undoCopyBtnBounds.IsEmpty)
            {
                DreamUiTheme.DrawStyledButton(
                    b,
                    _undoCopyBtnBounds,
                    _headerButtonsCompact ? string.Empty : (_undoConfirmPending ? _undoConfirmLabel : _undoCopyLabel),
                    Game1.smallFont,
                    _undoConfirmPending ? ButtonStyle.Danger : ButtonStyle.Secondary,
                    _undoCopyBtnBounds.Contains(mx, my),
                    isSelected: _undoConfirmPending,
                    icon: DreamIconKind.ArrowLeft,
                    textScale: 1f);
            }

            bool canDecor = CanUseFreeDecorHere;
            DreamUiTheme.DrawStyledButton(
                b,
                _decorQuickBtnBounds,
                _headerRightCompact ? string.Empty : _helper.Translation.Get("album.decor_quick.label").ToString(),
                Game1.smallFont,
                ButtonStyle.Accent,
                canDecor && _decorQuickBtnBounds.Contains(mx, my),
                isDisabled: !canDecor,
                icon: DreamIconKind.Brush,
                textScale: 1f);
        }

        private void DrawExploreTab(SpriteBatch b, int mx, int my)
        {
            // Band 2 Row 1: Search Box + Find Code + Sort + Surprise Me
            _searchBox.Draw(b, drawShadow: false);
            DreamUiTheme.DrawStyledButton(
                b, _findCodeBtnBounds, _helper.Translation.Get("album.search.code_button"),
                Game1.smallFont, ButtonStyle.Primary, _findCodeBtnBounds.Contains(mx, my), icon: DreamIconKind.Zoom, textScale: 1f);

            string sortText = _sortMode switch
            {
                SortMode.Trending => _helper.Translation.Get("album.sort.trending"),
                SortMode.TopWeek => _helper.Translation.Get("album.sort.top_week"),
                SortMode.Hearts => _helper.Translation.Get("album.sort.hearts"),
                SortMode.Alphabetical => _helper.Translation.Get("album.sort.az"),
                SortMode.Favorites => _helper.Translation.Get("album.sort.favorites"),
                _ => _helper.Translation.Get("album.sort.recent")
            };
            DreamUiTheme.DrawStyledButton(
                b, _sortBtnBounds, sortText,
                Game1.smallFont, ButtonStyle.Neutral, _sortBtnBounds.Contains(mx, my), textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _surpriseBtnBounds, _helper.Translation.Get("album.surprise.button"),
                Game1.smallFont, ButtonStyle.Accent, _surpriseBtnBounds.Contains(mx, my), icon: DreamIconKind.Dice, textScale: 1f);

            // Band 3: Filter chips + Season
            foreach (var (mode, key, icon, rect) in _filterChips)
            {
                DreamUiTheme.DrawStyledButton(
                    b, rect, _helper.Translation.Get(key),
                    Game1.smallFont, ButtonStyle.Chip, rect.Contains(mx, my), isSelected: _filterMode == mode, icon: icon, textScale: 1f);
            }

            string seasonChipText = _seasonFilterIdx == 0
                ? _helper.Translation.Get("album.filter.season_all").ToString()
                : _helper.Translation.Get("album.filter.season_value", new { season = LocalizeSeason(SeasonCycle[_seasonFilterIdx]) }).ToString();
            DreamUiTheme.DrawStyledButton(
                b, _chipSeasonBounds, seasonChipText,
                Game1.smallFont, ButtonStyle.Chip, _chipSeasonBounds.Contains(mx, my), isSelected: _seasonFilterIdx != 0, textScale: 1f);

            // Hall of Fame Banner (shown on Winners / Top Week when available)
            if (!_hallOfFameBannerBounds.IsEmpty && _catalog.HallOfFame.Count > 0)
            {
                WeeklyWinnerRecord latest = _catalog.HallOfFame[0];
                DreamUiTheme.DrawPanelBox(
                    b, _hallOfFameBannerBounds, new Color(255, 245, 206), DreamUiTheme.GoldAccent, borderThickness: 2, withShadow: false);
                DreamPixelIcons.Draw(
                    b, DreamIconKind.Crown,
                    new Rectangle(_hallOfFameBannerBounds.X + 10, _hallOfFameBannerBounds.Y + (_hallOfFameBannerBounds.Height - 16) / 2, 16, 16),
                    DreamUiTheme.AmberGold);
                string hofText = _helper.Translation.Get("community.hall_of_fame_banner", new
                {
                    farm = latest.FarmName,
                    author = latest.AuthorName,
                    votes = latest.Votes
                });
                DreamUiTheme.DrawEllipsisText(
                    b, Game1.smallFont, hofText,
                    new Vector2(_hallOfFameBannerBounds.X + 34, _hallOfFameBannerBounds.Y + 4),
                    _hallOfFameBannerBounds.Width - 46, DreamUiTheme.InkPrimary, scale: 1f);
            }

            if (_cardLayouts.Count == 0)
            {
                var emptyRect = new Rectangle(xPositionOnScreen + 80, yPositionOnScreen + height / 2 - 20, width - 160, 110);
                DreamUiTheme.DrawWrappedText(b, Game1.dialogueFont, _helper.Translation.Get("album.empty"), emptyRect, DreamUiTheme.InkSecondary, maxLines: 3, scale: 1f);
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
                PreviewOf(entry),
                palette,
                placeholderText,
                preserveFullImage: false);

            // Top-left photo badges (Top 3 Rank / Crown / Mayor Pick / House / Mine / Cloud)
            DreamCommunityMeta comm = entry.Community;
            int bx = drawPreview.X + 5;
            int by = drawPreview.Y + 5;
            int maxBadgeRight = drawStar.X - 6;

            if (comm.WeeklyRank is >= 1 and <= 3)
            {
                string rankText = $"#{comm.WeeklyRank}";
                Color rankBg = comm.WeeklyRank switch
                {
                    1 => new Color(214, 152, 22),
                    2 => new Color(130, 142, 156),
                    _ => new Color(172, 102, 48)
                };
                Vector2 rsz = Game1.smallFont.MeasureString(rankText);
                int rW = (int)Math.Ceiling(rsz.X) + 26;
                if (bx + rW <= maxBadgeRight)
                {
                    var rRect = new Rectangle(bx, by, rW, 26);
                    b.Draw(Game1.staminaRect, rRect, rankBg * 0.96f);
                    DreamPixelIcons.Draw(b, DreamIconKind.Trophy, new Rectangle(rRect.X + 5, rRect.Y + 6, 14, 14), Color.White);
                    DreamUiTheme.DrawCrispText(b, Game1.smallFont, rankText, new Vector2(rRect.X + 21, rRect.Y + (rRect.Height - rsz.Y) / 2f), Color.White, darkShadowForLightText: true);
                    bx += rW + 4;
                }
            }

            if (comm.WeeklyWins > 0 && bx + 26 <= maxBadgeRight)
            {
                var wRect = new Rectangle(bx, by, 26, 26);
                b.Draw(Game1.staminaRect, wRect, new Color(202, 138, 18) * 0.96f);
                DreamPixelIcons.Draw(b, DreamIconKind.Crown, new Rectangle(wRect.X + 5, wRect.Y + 5, 16, 16), new Color(255, 246, 188));
                bx += 30;
            }

            if (comm.IsMayorPick)
            {
                string mayorText = _helper.Translation.Get("community.badge.mayor_pick");
                int mW = (int)Math.Ceiling(Game1.smallFont.MeasureString(mayorText).X) + 14;
                if (bx + mW <= maxBadgeRight)
                {
                    DrawBadge(b, new Rectangle(bx, by, mW, 26), mayorText, DreamUiTheme.PurpleAccent * 0.95f, Color.White, 1f);
                    bx += mW + 4;
                }
            }

            if (entry.HasHouseInterior && bx + 26 <= maxBadgeRight)
            {
                var hRect = new Rectangle(bx, by, 26, 26);
                b.Draw(Game1.staminaRect, hRect, DreamUiTheme.GreenAction * 0.94f);
                DreamPixelIcons.Draw(b, DreamIconKind.Home, new Rectangle(hRect.X + 5, hRect.Y + 5, 16, 16), Color.White);
                bx += 30;
            }

            if (entry.IsOwnedByPlayer || entry.IsLocalExport)
            {
                string mineText = _helper.Translation.Get("album.card.mine_badge");
                int mW = (int)Math.Ceiling(Game1.smallFont.MeasureString(mineText).X) + 14;
                if (bx + mW <= maxBadgeRight)
                {
                    DrawBadge(b, new Rectangle(bx, by, mW, 26), mineText, new Color(186, 114, 30), Color.White, 1f);
                    bx += mW + 4;
                }
            }
            else if (entry.IsCloudOrigin)
            {
                string cloudText = _helper.Translation.Get("cloud.badge");
                Vector2 csz = Game1.smallFont.MeasureString(cloudText);
                int cW = (int)Math.Ceiling(csz.X) + 28;
                if (bx + cW <= maxBadgeRight)
                {
                    var cRect = new Rectangle(bx, by, cW, 26);
                    b.Draw(Game1.staminaRect, cRect, DreamUiTheme.CloudBlue * 0.95f);
                    DreamPixelIcons.Draw(b, DreamIconKind.Cloud, new Rectangle(cRect.X + 5, cRect.Y + 6, 14, 14), Color.White);
                    DreamUiTheme.DrawCrispText(b, Game1.smallFont, cloudText, new Vector2(cRect.X + 22, cRect.Y + (cRect.Height - csz.Y) / 2f), Color.White, darkShadowForLightText: true);
                }
            }

            // Favorite star top-right of photo (32x32 crisp hitbox)
            bool isFav = _catalog.IsFavorite(entry);
            Rectangle starHit = new(card.StarButtonBounds.X, card.StarButtonBounds.Y - 3, card.StarButtonBounds.Width, card.StarButtonBounds.Height + 3);
            bool starHover = starHit.Contains(mx, my);
            Color starBorder = (isFav || starHover) ? DreamUiTheme.GoldAccent : new Color(96, 74, 52);
            b.Draw(Game1.staminaRect, new Rectangle(drawStar.X - 1, drawStar.Y - 1, drawStar.Width + 2, drawStar.Height + 2), starBorder * 0.92f);
            b.Draw(Game1.staminaRect, drawStar, new Color(30, 22, 16) * (starHover ? 0.94f : 0.78f));
            DreamPixelIcons.Draw(
                b,
                isFav ? DreamIconKind.StarFilled : DreamIconKind.StarOutline,
                new Rectangle(drawStar.X + 5, drawStar.Y + 5, 22, 22),
                isFav ? new Color(255, 218, 66) : new Color(244, 236, 220));

            // Season pill bottom-left of photo
            int sW = card.SeasonBadgeW;
            DrawBadge(b, new Rectangle(drawPreview.X + 5, drawPreview.Bottom - 29, sW, 25), card.SeasonLabel, GetSeasonColor(snap.Season), Color.White, 1f);

            // v1.3.0: farm type pill (green = same map as your save) + Copiable / Visit only pill (never truncated: dropped if no room)
            int pillX = drawPreview.X + 5 + sW + 4;
            int pillLimit = drawPreview.Right - 5 - (card.VisitedBadgeW > 0 ? card.VisitedBadgeW + 4 : 0);
            if (pillX + card.FarmTypeBadgeW <= pillLimit)
            {
                DrawBadge(b, new Rectangle(pillX, drawPreview.Bottom - 29, card.FarmTypeBadgeW, 25), card.FarmTypeLabel,
                    card.FarmTypeColor, Color.White, 1f);
                pillX += card.FarmTypeBadgeW + 4;
            }

            if (pillX + card.CopyBadgeW <= pillLimit)
            {
                DrawBadge(b, new Rectangle(pillX, drawPreview.Bottom - 29, card.CopyBadgeW, 25), card.CopyLabel,
                    card.Copyable ? DreamUiTheme.TealAction : DreamUiTheme.InkSecondary, Color.White, 1f);
            }

            // Visited stamp bottom-right of photo
            if (_catalog.IsVisited(snap.Id))
            {
                string visitedText = _helper.Translation.Get("album.card.visited_badge");
                Vector2 vsz = Game1.smallFont.MeasureString(visitedText);
                int vW = (int)Math.Ceiling(vsz.X) + 24;
                var vRect = new Rectangle(drawPreview.Right - vW - 5, drawPreview.Bottom - 29, vW, 25);
                b.Draw(Game1.staminaRect, vRect, DreamUiTheme.GreenAction * 0.94f);
                DreamPixelIcons.Draw(b, DreamIconKind.Check, new Rectangle(vRect.X + 4, vRect.Y + 6, 14, 14), Color.White);
                DreamUiTheme.DrawCrispText(b, Game1.smallFont, visitedText, new Vector2(vRect.X + 20, vRect.Y + (vRect.Height - vsz.Y) / 2f), Color.White, darkShadowForLightText: true);
            }

            // Bottom info zone inside card (clean 10px padding + stamp medallion right, zero overlap with footer)
            int infoX = drawCard.X + 10;
            int infoW = drawCard.Width - 20;
            int curY = drawPreview.Bottom + 6;

            // Small crisp postal stamp medallion aligned top-right of text zone
            int stampBox = 26;
            Rectangle stampMed = new(drawCard.Right - 10 - stampBox, curY, stampBox, stampBox);
            b.Draw(Game1.staminaRect, new Rectangle(stampMed.X - 1, stampMed.Y - 1, stampMed.Width + 2, stampMed.Height + 2), palette.InnerBorder);
            b.Draw(Game1.staminaRect, stampMed, palette.StampMedallionBg);
            Texture2D? stampTex = DreamCardRenderer.GetStampTexture(snap.CardStampId);
            if (stampTex != null && !stampTex.IsDisposed)
                b.Draw(stampTex, new Rectangle(stampMed.X + 3, stampMed.Y + 3, stampBox - 6, stampBox - 6), Color.White);

            int textMaxW = Math.Max(80, infoW - stampBox - 8);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, snap.FarmName, new Vector2(infoX, curY), textMaxW, palette.TitleColor, scale: 1f);
            curY += DreamUiTheme.LineHeight - 3;

            if (curY + 22 <= drawVisit.Y - 4)
            {
                string authorLabel = _helper.Translation.Get("album.card.author", new { author = snap.AuthorName });
                string authorMeta = $"{authorLabel} - {card.FarmTypeLabel}";

                // Draw compact community counters right-aligned on author row when present
                int rightStatsW = 0;
                if (entry.IsCloudOrigin && (comm.HeartsCount > 0 || comm.WeeklyVotes > 0))
                {
                    int sx = drawCard.Right - 10;
                    if (comm.WeeklyVotes > 0)
                    {
                        string vStr = comm.WeeklyVotes.ToString();
                        int vw = (int)Math.Ceiling(Game1.smallFont.MeasureString(vStr).X);
                        sx -= vw;
                        DreamUiTheme.DrawCrispText(b, Game1.smallFont, vStr, new Vector2(sx, curY), DreamUiTheme.AmberGold);
                        sx -= 17;
                        DreamPixelIcons.Draw(b, DreamIconKind.Trophy, new Rectangle(sx, curY + 5, 14, 14), DreamUiTheme.AmberGold);
                        sx -= 8;
                    }
                    if (comm.HeartsCount > 0)
                    {
                        string hStr = comm.HeartsCount.ToString();
                        int hw = (int)Math.Ceiling(Game1.smallFont.MeasureString(hStr).X);
                        sx -= hw;
                        DreamUiTheme.DrawCrispText(b, Game1.smallFont, hStr, new Vector2(sx, curY), DreamUiTheme.RoseHeart);
                        sx -= 17;
                        DreamPixelIcons.Draw(b, DreamIconKind.HeartFilled, new Rectangle(sx, curY + 5, 14, 14), DreamUiTheme.RoseHeart);
                        sx -= 6;
                    }
                    rightStatsW = (drawCard.Right - 10) - sx;
                }

                // The kind of farm is also written on the photo: without room for both, better a whole name than two halves
                int authorMaxW = Math.Max(80, infoW - rightStatsW);
                if (DreamUiTheme.TrimEllipsis(Game1.smallFont, authorMeta, authorMaxW) != authorMeta)
                    authorMeta = authorLabel;
                if (DreamUiTheme.TrimEllipsis(Game1.smallFont, authorMeta, authorMaxW) != authorMeta)
                    authorMeta = snap.AuthorName;
                DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, authorMeta, new Vector2(infoX, curY), authorMaxW, palette.AccentTextColor, scale: 1f);
                curY += DreamUiTheme.LineHeight - 1;
            }

            if (drawCard.Height >= 225 && curY + 28 <= drawVisit.Y - 4)
            {
                // A little air, so the chips do not cover the tails of the line above
                DreamCardRenderer.DrawTagChips(b, infoX, Math.Min(curY + 6, drawVisit.Y - 32), infoW, snap.CardTags, palette, LocalizeTag, 1f);
            }

            // Bottom row: High-contrast DreamCode plaque left + Visit button right
            int plaqueW = Math.Max(118, drawVisit.X - infoX - 8);
            DreamCardRenderer.DrawCodePlaque(b, new Rectangle(infoX, drawVisit.Y, plaqueW, drawVisit.Height), snap.DreamCode, palette, 1f);

            DreamUiTheme.DrawStyledButton(
                b,
                drawVisit,
                card.IsVisitCompact ? string.Empty : _helper.Translation.Get("album.card.visit_button").ToString(),
                Game1.smallFont,
                ButtonStyle.Action,
                card.VisitButtonBounds.Contains(mx, my),
                icon: DreamIconKind.Bus,
                textScale: 1f);
        }

        private void DrawDetailModal(SpriteBatch b, DreamCatalogEntry entry, int mx, int my)
        {
            DreamFarmSnapshot snap = entry.Snapshot;
            DreamCardThemePalette palette = DreamCardRenderer.GetPalette(snap.CardThemeId);

            int panelX = _detailPanelRect.X;
            int panelY = _detailPanelRect.Y;
            int panelW = _detailPanelRect.Width;
            int panelH = _detailPanelRect.Height;

            DreamCardRenderer.DrawCardFrame(b, _detailPanelRect, palette, snap.CardStampId, stampSize: 36);

            const int innerPad = 18;
            int rightX = _detailHostBoxRect.X;
            int rightW = _detailHostBoxRect.Width;

            Texture2D? previewTex = PreviewOf(entry);
            DreamCardRenderer.DrawPolaroidPreview(
                b,
                _detailPhotoBounds,
                previewTex,
                palette,
                _detailNoPreviewLabel,
                preserveFullImage: true);

            // Season & Terraformed badges top-left of big photo
            DrawBadge(b, new Rectangle(_detailPhotoBounds.X + 8, _detailPhotoBounds.Y + 8, _detailSeasonW, 28), _detailSeasonLabel, GetSeasonColor(snap.Season), Color.White, 1f);

            if (entry.HasTerraformedTerrain && _detailTerraW > 0)
            {
                int tx = _detailPhotoBounds.X + 8 + _detailSeasonW + 6;
                if (tx + _detailTerraW <= _detailPhotoBounds.Right - 8)
                    DrawBadge(b, new Rectangle(tx, _detailPhotoBounds.Y + 8, _detailTerraW, 28), _detailTerraLabel, new Color(46, 134, 96), Color.White, 1f);
            }

            // v1.3.0: farm type pill (green = same map as your save) + Copiable / Visit only pill, bottom-left of the photo
            if (_detailTypeW > 0)
            {
                int py = _detailPhotoBounds.Bottom - 36;
                int px = _detailPhotoBounds.X + 8;
                int limit = _detailPhotoBounds.Right - 166 - 14;
                if (px + _detailTypeW <= limit)
                {
                    DrawBadge(b, new Rectangle(px, py, _detailTypeW, 28), _detailTypeLabel,
                        _detailTypeColor, Color.White, 1f);
                    px += _detailTypeW + 6;
                }

                if (px + _detailCopyBadgeW <= limit)
                {
                    DrawBadge(b, new Rectangle(px, py, _detailCopyBadgeW, 28), _detailCopyBadgeLabel,
                        _detailCopyable ? DreamUiTheme.TealAction : DreamUiTheme.InkSecondary, Color.White, 1f);
                }
            }

            // Overlay Zoom button bottom-right of photo
            if (previewTex != null && !previewTex.IsDisposed)
            {
                DreamUiTheme.DrawStyledButton(
                    b,
                    _detailZoomBtnBounds,
                    _detailZoomLabel,
                    Game1.smallFont,
                    ButtonStyle.Primary,
                    _detailZoomBtnBounds.Contains(mx, my),
                    icon: DreamIconKind.Zoom,
                    textScale: 1f);
            }

            // Welcome message parchment card below photo (pre-wrapped lines -> zero parseText per frame)
            DreamUiTheme.DrawPanelBox(b, _detailMsgBoxRect, DreamUiTheme.CardCream, palette.InnerBorder, borderThickness: 2, withShadow: false);
            DrawLines(b, _detailWelcomeLines, new Vector2(_detailMsgBoxRect.X + 12, _detailMsgBoxRect.Y + 6), Math.Max(1, (_detailMsgBoxRect.Height - 6) / _detailLineSpacing), _detailMsgBoxRect.Width - 24, DreamUiTheme.InkPrimary);

            // Large DreamCode plaque + Copy button at bottom of left column
            DreamCardRenderer.DrawCodePlaque(b, _detailCodePlaqueRect, snap.DreamCode, palette, 1f);
            DreamUiTheme.DrawStyledButton(
                b,
                _detailCopyCodeInlineBtnBounds,
                _detailCopyShortLabel,
                Game1.smallFont,
                ButtonStyle.Cloud,
                _detailCopyCodeInlineBtnBounds.Contains(mx, my),
                icon: DreamIconKind.Album,
                textScale: 1f);

            // RIGHT COLUMN (~46%): Title + Host/Style Block + 2x3 Summary Grid + Mods Box
            int curY = panelY + 14;
            DreamUiTheme.DrawEllipsisText(b, Game1.dialogueFont, snap.FarmName, new Vector2(rightX, curY), Math.Max(140, rightW - 56), palette.TitleColor, scale: 1f);
            curY += 46;

            // Block 1: Host & Style (precomputed strings)
            DreamUiTheme.DrawPanelBox(b, _detailHostBoxRect, DreamUiTheme.CardCream, palette.InnerBorder, borderThickness: 2, withShadow: false);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _detailHostLine1, new Vector2(_detailHostBoxRect.X + 10, _detailHostBoxRect.Y + 4), _detailHostBoxRect.Width - 20, DreamUiTheme.InkPrimary, scale: 1f);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _detailHostLine2, new Vector2(_detailHostBoxRect.X + 10, _detailHostBoxRect.Y + 4 + _detailLineSpacing), _detailHostBoxRect.Width - 20, DreamUiTheme.InkSecondary, scale: 1f);
            curY = _detailHostBoxRect.Bottom + 8;

            // Community Strip (Visits, Hearts, Weekly Votes & Kudos Badges for Cloud Farms)
            if (entry.IsCloudOrigin)
            {
                DreamCommunityMeta comm = entry.Community;
                bool hasKudos = comm.TotalKudos > 0;
                int commBoxH = hasKudos ? 62 : 34;
                var commBox = new Rectangle(rightX, curY, rightW, commBoxH);
                DreamUiTheme.DrawPanelBox(b, commBox, DreamUiTheme.CardCream, palette.InnerBorder, borderThickness: 2, withShadow: false);

                int cx = commBox.X + 10;
                int row1Y = commBox.Y + 4;

                void DrawCommCounter(DreamIconKind icon, Color tint, string text)
                {
                    Vector2 sz = Game1.smallFont.MeasureString(text);
                    if (cx + 20 + sz.X > commBox.Right - 8)
                        return;
                    DreamPixelIcons.Draw(b, icon, new Rectangle(cx, row1Y + 5, 14, 14), tint);
                    DreamUiTheme.DrawCrispText(b, Game1.smallFont, text, new Vector2(cx + 18, row1Y), DreamUiTheme.InkPrimary);
                    cx += 18 + (int)Math.Ceiling(sz.X) + 14;
                }

                DrawCommCounter(DreamIconKind.Eye, DreamUiTheme.TealAction, comm.VisitsCount.ToString());
                DrawCommCounter(DreamIconKind.HeartFilled, DreamUiTheme.RoseHeart, comm.HeartsCount.ToString());
                DrawCommCounter(DreamIconKind.Trophy, DreamUiTheme.AmberGold, comm.WeeklyVotes.ToString());
                if (comm.WeeklyRank > 0)
                    DrawCommCounter(DreamIconKind.Crown, DreamUiTheme.AmberGold, $"#{comm.WeeklyRank}");

                if (hasKudos)
                {
                    int kx = commBox.X + 10;
                    int ky = commBox.Y + 32;
                    var kudosList = new (string Key, int Count)[]
                    {
                        ("community.kudos.short.cozy", comm.KudosCozy),
                        ("community.kudos.short.interior", comm.KudosInterior),
                        ("community.kudos.short.creative", comm.KudosCreative),
                        ("community.kudos.short.detail", comm.KudosDetail)
                    };
                    foreach (var (kKey, kCount) in kudosList)
                    {
                        if (kCount <= 0) continue;
                        string kText = $"{_helper.Translation.Get(kKey)} {kCount}";
                        int kw = (int)Math.Ceiling(Game1.smallFont.MeasureString(kText).X) + 14;
                        if (kx + kw > commBox.Right - 8) break;
                        DrawBadge(b, new Rectangle(kx, ky, kw, 24), kText, DreamUiTheme.PurpleAccent * 0.90f, Color.White, 1f);
                        kx += kw + 6;
                    }
                }

                curY = commBox.Bottom + 8;
            }

            int tagsH = DreamCardRenderer.DrawTagChips(b, rightX, curY, rightW, snap.CardTags, palette, LocalizeTag, 1f);
            if (tagsH > 0)
                curY += tagsH + 8;

            // Block 2: 2x3 Visual Summary Pills (precomputed labels)
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _detailSummaryTitle, new Vector2(rightX, curY), rightW, palette.AccentTextColor, scale: 1f);
            curY += DreamUiTheme.CaptionHeight + 2;

            int pillsBottom = curY;
            for (int i = 0; i < _detailPillPlaces.Length; i++)
            {
                Rectangle pillRect = _detailPillPlaces[i];
                pillRect.Offset(rightX, curY);
                DrawThemedStatChip(b, pillRect, _detailSummaryPills[i], palette);
                pillsBottom = pillRect.Bottom;
            }

            curY = pillsBottom + 13;

            // Block 3: Detected Mods box (v1.3.2 M9: precomputed lines, zero ModRegistry/HashSet/parseText per frame)
            int modsBoxH = Math.Max(54, panelY + panelH - innerPad - curY);
            _detailModsBoxRect = new Rectangle(rightX, curY, rightW, modsBoxH);
            DreamUiTheme.DrawPanelBox(b, _detailModsBoxRect, DreamUiTheme.CardCream, palette.InnerBorder, borderThickness: 2, withShadow: false);

            // What the player lacks goes first; what they already have, in the room that is left
            var modsPos = new Vector2(_detailModsBoxRect.X + 10, _detailModsBoxRect.Y + 6);
            int modsRoom = Math.Max(1, (_detailModsBoxRect.Height - 8) / _detailLineSpacing);
            int missingShown = Math.Min(modsRoom, _detailMissingModsLines.Length);
            DrawLines(b, _detailMissingModsLines, modsPos, missingShown, _detailModsBoxRect.Width - 20, DreamUiTheme.AmberGold);
            modsPos.Y += missingShown * _detailLineSpacing;
            DrawLines(b, _detailModsLines, modsPos, modsRoom - missingShown, _detailModsBoxRect.Width - 20, DreamUiTheme.GreenAction);

            // BOTTOM ACTION BAR (zero overlap)
            DreamUiTheme.DrawStyledButton(
                b, _detailBackBtnBounds, _detailBackLabel,
                Game1.smallFont, ButtonStyle.Neutral, _detailBackBtnBounds.Contains(mx, my), textScale: 1f);

            bool isFav = _catalog.IsFavorite(entry);
            DreamUiTheme.DrawStyledButton(
                b, _detailFavBtnBounds,
                _helper.Translation.Get(isFav ? "album.details.favorited" : "album.details.favorite"),
                Game1.smallFont, isFav ? ButtonStyle.Primary : ButtonStyle.Secondary,
                _detailFavBtnBounds.Contains(mx, my), isSelected: isFav,
                icon: isFav ? DreamIconKind.StarFilled : DreamIconKind.StarOutline, textScale: 1f);

            if (entry.IsCloudOrigin)
            {
                DreamCommunityMeta comm = entry.Community;
                DreamUiTheme.DrawStyledButton(
                    b, _detailHeartBtnBounds,
                    _helper.Translation.Get(comm.MyHearted ? "community.heart.hearted" : "community.heart.button"),
                    Game1.smallFont, comm.MyHearted ? ButtonStyle.Danger : ButtonStyle.Secondary,
                    _detailHeartBtnBounds.Contains(mx, my), isSelected: comm.MyHearted,
                    icon: comm.MyHearted ? DreamIconKind.HeartFilled : DreamIconKind.HeartOutline,
                    textScale: 1f,
                    iconTintOverride: comm.MyHearted ? Color.White : DreamUiTheme.RoseHeart);

                bool isOwnFarm = entry.IsOwnedByPlayer || entry.IsLocalExport;
                bool canVote = !isOwnFarm && _catalog.IsVisited(snap.Id);
                string voteText = _helper.Translation.Get(
                    comm.MyVoted ? "community.vote.voted" : "community.vote.button",
                    new { rem = _catalog.RemainingWeeklyVotes, max = _catalog.MaxWeeklyVotes });
                DreamUiTheme.DrawStyledButton(
                    b, _detailVoteBtnBounds, voteText,
                    Game1.smallFont, comm.MyVoted ? ButtonStyle.Accent : ButtonStyle.Primary,
                    canVote && _detailVoteBtnBounds.Contains(mx, my), isSelected: comm.MyVoted,
                    isDisabled: !canVote, icon: DreamIconKind.Trophy, textScale: 1f);
            }

            if (entry.IsOwnedByPlayer || entry.IsLocalExport)
            {
                DreamUiTheme.DrawStyledButton(
                    b, _detailSecondaryActionBtnBounds, _detailDeleteLabel,
                    Game1.smallFont, ButtonStyle.Danger, _detailSecondaryActionBtnBounds.Contains(mx, my),
                    icon: DreamIconKind.Trash, textScale: 1f);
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
                    isDisabled: alreadyReported, icon: DreamIconKind.Flag, textScale: 1f);
            }

            if (!_detailCopyBtnBounds.IsEmpty)
            {
                bool canCopy = CanOpenCopyFor(entry);
                DreamUiTheme.DrawStyledButton(
                    b, _detailCopyBtnBounds, _detailCopyLabel,
                    Game1.smallFont, ButtonStyle.Primary, canCopy && _detailCopyBtnBounds.Contains(mx, my),
                    isDisabled: !canCopy, icon: DreamIconKind.Home, textScale: 1f);
            }

            DreamUiTheme.DrawStyledButton(
                b, _detailVisitBtnBounds, _detailVisitLabel,
                Game1.smallFont, ButtonStyle.Action, _detailVisitBtnBounds.Contains(mx, my),
                icon: DreamIconKind.Bus, textScale: 1f);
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

            string header = $"{entry.Snapshot.FarmName}  -  {entry.Snapshot.AuthorName}  -  {entry.Snapshot.DreamCode}";
            DreamUiTheme.DrawEllipsisText(b, Game1.dialogueFont, header, new Vector2(boxX + 20, boxY + 10), boxW - 40, DreamUiTheme.InkPrimary, scale: 1f);

            var imgRect = new Rectangle(boxX + 18, boxY + 58, boxW - 36, boxH - 100);
            DreamCardThemePalette pal = DreamCardRenderer.GetPalette(entry.Snapshot.CardThemeId);
            DreamCardRenderer.DrawPolaroidPreview(
                b, imgRect, PreviewOf(entry), pal,
                _helper.Translation.Get("album.card.no_preview"), preserveFullImage: true);

            string hint = _helper.Translation.Get("album.details.zoom_hint");
            Vector2 hsz = Game1.smallFont.MeasureString(hint);
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, hint, new Vector2(boxX + (boxW - hsz.X) / 2f, boxY + boxH - 34), DreamUiTheme.InkSecondary);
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
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, farmHeader, new Vector2(innerX, curY + 4), Math.Max(160, innerW - _delCopyCodeBtnBounds.Width - 14), DreamUiTheme.InkPrimary, scale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _delCopyCodeBtnBounds, _helper.Translation.Get("album.details.copy_code"),
                Game1.smallFont, ButtonStyle.Cloud, _delCopyCodeBtnBounds.Contains(mx, my), icon: DreamIconKind.Album, textScale: 1f);

            curY += 44;

            DreamUiTheme.DrawWrappedText(
                b, Game1.smallFont,
                _helper.Translation.Get("album.delete.prompt", new { code = entry.Snapshot.DreamCode }),
                new Rectangle(innerX, curY, innerW, 74),
                DreamUiTheme.InkSecondary, maxLines: 3, scale: 1f);

            _deleteConfirmBox.Draw(b, drawShadow: false);
            bool isMatch = DreamDeletionService.IsConfirmationMatch(entry.Snapshot.DreamCode, _deleteConfirmBox.Text);

            DreamUiTheme.DrawStyledButton(
                b, _delCancelBtnBounds, _helper.Translation.Get("album.delete.cancel"),
                Game1.smallFont, ButtonStyle.Neutral, _delCancelBtnBounds.Contains(mx, my), textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _delConfirmBtnBounds, _helper.Translation.Get("album.delete.confirm"),
                Game1.smallFont, ButtonStyle.Danger, isMatch && _delConfirmBtnBounds.Contains(mx, my),
                isDisabled: !isMatch, icon: DreamIconKind.Trash, textScale: 1f);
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
                b, _subTabCardBounds, _cachedSubTabCardLabel,
                Game1.smallFont, ButtonStyle.Tab, _subTabCardBounds.Contains(mx, my), isSelected: _designerSubTab == 0, icon: DreamIconKind.Album, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _subTabHostBounds, _cachedSubTabHostLabel,
                Game1.smallFont, ButtonStyle.Tab, _subTabHostBounds.Contains(mx, my), isSelected: _designerSubTab == 1, icon: DreamIconKind.Music, textScale: 1f);

            if (_designerSubTab == 0)
                DrawDesignerCardSubTab(b, mx, my);
            else
                DrawDesignerHostSubTab(b, mx, my);

            // RIGHT COLUMN: Live Preview + Code Plaque Row + Hero Submit + Bottom Utility Row (v1.3.2 B12: cached, zero state mutation in draw)
            bool cloudOn = _cachedDesignerCloudOn;
            DreamUiTheme.DrawEllipsisText(
                b, Game1.smallFont, _cachedLivePreviewLabel,
                new Vector2(_liveCardBounds.X, _liveCardBounds.Y - _captionH - 3),
                Math.Max(120, _cachedSrvRect.X - _liveCardBounds.X - 10), DreamUiTheme.TealAction, scale: 1f);

            b.Draw(Game1.staminaRect, _cachedSrvRect, cloudOn ? DreamUiTheme.GreenAction : DreamUiTheme.InkSecondary);
            DreamPixelIcons.Draw(b, DreamIconKind.Cloud, new Rectangle(_cachedSrvRect.X + (_serverBadgeCompact ? 4 : 5), _cachedSrvRect.Y + (_serverBadgeCompact ? 3 : 5), _serverBadgeCompact ? 20 : 16, _serverBadgeCompact ? 20 : 16), Color.White);
            if (!_serverBadgeCompact)
                DreamUiTheme.DrawCrispText(b, Game1.smallFont, _cachedSrvLabel, _cachedSrvTextPos, Color.White, darkShadowForLightText: true);

            DrawLivePreviewCard(b);

            // Code plaque + Copy + New (1-farm-per-save lock; _myDreamCode updated only in RefreshDesignerCache, never in draw)
            bool hasBoundFarm = _cachedHasBoundFarm;

            DreamCardThemePalette myPal = DreamCardRenderer.GetPalette(_myThemeId);
            DreamCardRenderer.DrawCodePlaque(b, _myCodePlaqueBounds, _myDreamCode, myPal, 1f);

            DreamUiTheme.DrawStyledButton(
                b, _copyMyCodeBtnBounds, _codeButtonsCompact ? string.Empty : _detailCopyShortLabel,
                Game1.smallFont, ButtonStyle.Cloud, _copyMyCodeBtnBounds.Contains(mx, my), icon: DreamIconKind.Album, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _newCodeBtnBounds, _codeButtonsCompact ? string.Empty : _cachedNewShortLabel,
                Game1.smallFont, ButtonStyle.Accent, !hasBoundFarm && _newCodeBtnBounds.Contains(mx, my),
                isDisabled: hasBoundFarm, icon: DreamIconKind.Dice, textScale: 1f);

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
                !submitting && _primarySubmitBtnBounds.Contains(mx, my), isDisabled: submitting, icon: primaryIcon, textScale: 1f);

            // v1.3.0: "Allow copying my design" checkbox (player_prefs.json, default from config)
            bool allowCopy = _catalog.Prefs.MyAllowFarmCopy ?? _config.DefaultAllowFarmCopy;
            if (_allowCopyCheckBounds.Contains(mx, my))
                b.Draw(Game1.staminaRect, _allowCopyCheckBounds, DreamUiTheme.CardCream);
            b.Draw(
                Game1.mouseCursors,
                _allowCopyCheckPos,
                allowCopy ? OptionsCheckbox.sourceRectChecked : OptionsCheckbox.sourceRectUnchecked,
                Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
            b.DrawString(Game1.smallFont, _allowCopyLabel, _allowCopyLabelPos, DreamUiTheme.InkPrimary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);

            // Live My Stats panel OR discrete status line below primary submit button
            int infoBoxY = _allowCopyCheckBounds.Bottom + 6;
            int infoBoxH = Math.Max(30, _manageMyFarmsBtnBounds.Y - infoBoxY - 6);
            if (_isLoadingMyStats)
            {
                DreamUiTheme.DrawEllipsisText(
                    b, Game1.smallFont, _helper.Translation.Get("community.stats.loading"),
                    new Vector2(_liveCardBounds.X, infoBoxY + 4), _liveCardBounds.Width, DreamUiTheme.TealAction, scale: 1f);
            }
            else if (_myLiveStatsMeta != null)
            {
                var statsBox = new Rectangle(_liveCardBounds.X, infoBoxY, _liveCardBounds.Width, infoBoxH);
                DreamUiTheme.DrawPanelBox(b, statsBox, DreamUiTheme.CardCream, DreamUiTheme.GoldAccent, borderThickness: 2, withShadow: false);
                string summary = _helper.Translation.Get("community.stats.summary", new
                {
                    visits = _myLiveStatsMeta.VisitsCount,
                    hearts = _myLiveStatsMeta.HeartsCount,
                    votes = _myLiveStatsMeta.WeeklyVotes,
                    kudos = _myLiveStatsMeta.TotalKudos
                });
                string rankPart = _myLiveStatsMeta.WeeklyRank > 0
                    ? _helper.Translation.Get("community.stats.rank", new { rank = _myLiveStatsMeta.WeeklyRank }).ToString()
                    : _helper.Translation.Get("community.stats.unranked").ToString();
                if (_myLiveStatsMeta.WeeklyWins > 0)
                    rankPart += " - " + _helper.Translation.Get("community.stats.wins", new { wins = _myLiveStatsMeta.WeeklyWins });

                DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, summary, new Vector2(statsBox.X + 8, statsBox.Y + 4), statsBox.Width - 16, DreamUiTheme.InkPrimary, scale: 1f);
                if (statsBox.Height >= 50)
                    DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, rankPart, new Vector2(statsBox.X + 8, statsBox.Y + 28), statsBox.Width - 16, DreamUiTheme.AmberGold, scale: 1f);
            }
            else
            {
                string statusLine = !string.IsNullOrWhiteSpace(_myLiveStatsError)
                    ? _myLiveStatsError!
                    : (!string.IsNullOrWhiteSpace(_submissionClient.LastStatusMessage)
                        ? _submissionClient.LastStatusMessage
                        : (hasBoundFarm
                            ? _helper.Translation.Get("album.designer.one_per_save_hint").ToString()
                            : (isOnFarm
                                ? _helper.Translation.Get("album.designer.one_per_save_hint").ToString()
                                : _helper.Translation.Get("album.designer.warp_hint").ToString())));
                Color stColor = !string.IsNullOrWhiteSpace(_submissionClient.LastStatusMessage) && _submissionClient.LastStatusSuccess && string.IsNullOrWhiteSpace(_myLiveStatsError)
                    ? DreamUiTheme.GreenAction
                    : DreamUiTheme.InkSecondary;
                if (statusLine != _statusText || _statusWidth != _liveCardBounds.Width)
                {
                    _statusText = statusLine;
                    _statusWidth = _liveCardBounds.Width;
                    _statusLines = DreamUiTheme.WrapLines(Game1.smallFont, statusLine, _statusWidth);
                }

                DrawLines(b, _statusLines, new Vector2(_liveCardBounds.X, infoBoxY), Math.Max(1, (infoBoxH + 4) / DreamUiTheme.LineHeight), _liveCardBounds.Width, stColor);
            }

            // Bottom utility row: My Farms (N) + My Stats (opt-in) + Open Exports
            DreamUiTheme.DrawStyledButton(
                b, _manageMyFarmsBtnBounds, _cachedMyFarmsBtnText, Game1.smallFont, ButtonStyle.Secondary,
                _manageMyFarmsBtnBounds.Contains(mx, my), icon: DreamIconKind.Trash, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _myStatsBtnBounds, _statsButtonCompact ? string.Empty : _cachedMyStatsLabel,
                Game1.smallFont, ButtonStyle.Primary, !_isLoadingMyStats && _myStatsBtnBounds.Contains(mx, my),
                isDisabled: _isLoadingMyStats, icon: DreamIconKind.Trophy, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _openExportsBtnBounds, _exportsButtonCompact ? string.Empty : _cachedOpenExportsLabel,
                Game1.smallFont, ButtonStyle.Neutral, _openExportsBtnBounds.Contains(mx, my), icon: DreamIconKind.Album, textScale: 1f);
        }

        private void DrawDesignerCardSubTab(SpriteBatch b, int mx, int my)
        {
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, _authorLabel, _authorLabelPos, DreamUiTheme.InkPrimary);
            _authorBox.Draw(b, drawShadow: false);

            int msgLen = _welcomeBox.Text?.Length ?? 0;
            DrawCaption(b, _helper.Translation.Get("album.export.message_label", new { count = msgLen, max = DreamCardProfile.MaxWelcomeLength }), _welcomeBox.FrameLeft, _welcomeBox.Y, _welcomeBox.Width, DreamUiTheme.InkPrimary);
            _welcomeBox.Draw(b, drawShadow: false);

            if (_themeSwatches.Count > 0)
            {
                Rectangle first = _themeSwatches[0].Bounds;
                DrawCaption(b, _helper.Translation.Get("album.designer.theme_label", new { theme = _helper.Translation.Get($"card.theme.{_myThemeId}") }), first.X, first.Y, _welcomeBox.Width, DreamUiTheme.TealAction);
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
                DrawCaption(b, _helper.Translation.Get("album.designer.stamp_label"), _stampButtons[0].Bounds.X, _stampButtons[0].Bounds.Y, _welcomeBox.Width, DreamUiTheme.TealAction);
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
                    rect.Contains(mx, my), isSelected: active, textScale: 1f);
            }
        }

        private void DrawDesignerHostSubTab(SpriteBatch b, int mx, int my)
        {
            // Music selector
            DrawCaption(b, _helper.Translation.Get("album.designer.music_label"), _musicPrevBtnBounds.X, _musicPrevBtnBounds.Y, _tourLineBox.Width, DreamUiTheme.TealAction);

            DreamUiTheme.DrawStyledButton(b, _musicPrevBtnBounds, string.Empty, Game1.smallFont, ButtonStyle.Neutral, _musicPrevBtnBounds.Contains(mx, my), icon: DreamIconKind.ArrowLeft, textScale: 1f);
            DreamUiTheme.DrawStyledButton(b, _musicNextBtnBounds, string.Empty, Game1.smallFont, ButtonStyle.Neutral, _musicNextBtnBounds.Contains(mx, my), icon: DreamIconKind.ArrowRight, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _musicTestBtnBounds,
                _helper.Translation.Get(_previewedMusic ? "album.designer.music_stop" : "album.designer.music_test"),
                Game1.smallFont, _previewedMusic ? ButtonStyle.Danger : ButtonStyle.Primary,
                _musicTestBtnBounds.Contains(mx, my),
                icon: _previewedMusic ? DreamIconKind.Stop : DreamIconKind.Play,
                textScale: 1f);

            DreamUiTheme.DrawPanelBox(b, _musicLabelBounds, DreamUiTheme.CardCream, DreamUiTheme.WoodBorderSoft, borderThickness: 2, withShadow: false);
            DreamPixelIcons.Draw(b, DreamIconKind.Music, new Rectangle(_musicLabelBounds.X + 8, _musicLabelBounds.Center.Y - 8, 16, 16), DreamUiTheme.TealAction);
            DreamUiTheme.DrawEllipsisText(
                b, Game1.smallFont, DreamMusicCatalog.GetDisplayName(_helper, CurrentMusicTrackId),
                new Vector2(_musicLabelBounds.X + 30, _musicLabelBounds.Y + (_musicLabelBounds.Height - Game1.smallFont.LineSpacing) / 2 + DreamUiTheme.TextDrop),
                _musicLabelBounds.Width - 38, DreamUiTheme.InkPrimary, scale: 1f);

            // Host Personality 2x3 Archetype Grid
            if (_archetypeButtons.Count > 0)
            {
                DrawCaption(b, _helper.Translation.Get("album.designer.host_personality_label"), _archetypeButtons[0].Bounds.X, _archetypeButtons[0].Bounds.Y, _tourLineBox.Width, DreamUiTheme.TealAction);
            }

            foreach (var (archIdx, archId, rect) in _archetypeButtons)
            {
                bool selected = archIdx == _myArchetypeIdx;
                DreamUiTheme.DrawStyledButton(
                    b, rect, _helper.Translation.Get($"host.archetype.{archId}"),
                    Game1.smallFont, ButtonStyle.Chip, rect.Contains(mx, my), isSelected: selected, textScale: 1f);
            }

            // Personality description card
            DreamUiTheme.DrawPanelBox(b, _archetypeDescBounds, DreamUiTheme.CardCream, DreamUiTheme.WoodBorderSoft, borderThickness: 2, withShadow: false);
            if (_myArchetypeIdx < _archetypeDescLines.Length)
                DrawLines(b, _archetypeDescLines[_myArchetypeIdx], new Vector2(_archetypeDescBounds.X + 12, _archetypeDescBounds.Y + 8), 4, _archetypeDescBounds.Width - 24, DreamUiTheme.InkSecondary);

            // Optional phrase of the host during the walk
            DrawCaption(b, _helper.Translation.Get("album.designer.tour_line_label"), _tourLineBox.FrameLeft, _tourLineBox.Y, _tourLineBox.Width, DreamUiTheme.InkPrimary);
            _tourLineBox.Draw(b, drawShadow: false);
        }

        /// <summary>Caption of a control, whole and right above it.</summary>
        private void DrawCaption(SpriteBatch b, string text, int x, int controlY, int maxW, Color color)
        {
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, text, new Vector2(x, controlY - _captionH - 2), maxW, color, scale: 1f);
        }

        /// <summary>Lines already split; if there are more than fit, the last one says so.</summary>
        private static void DrawLines(SpriteBatch b, string[] lines, Vector2 pos, int maxLines, int maxW, Color color)
        {
            int count = Math.Min(maxLines, lines.Length);
            for (int i = 0; i < count; i++)
            {
                string line = i == count - 1 && lines.Length > count ? lines[i] + " " + lines[i + 1] : lines[i];
                DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, line, new Vector2(pos.X, pos.Y + i * DreamUiTheme.LineHeight), maxW, color, scale: 1f);
            }
        }

        private void DrawLivePreviewCard(SpriteBatch b)
        {
            DreamCardThemePalette pal = DreamCardRenderer.GetPalette(_myThemeId);
            DreamCardRenderer.DrawCardFrame(b, _liveCardBounds, pal, _myStampId, stampSize: 32);

            const int pad = 14;
            int photoW = LivePhotoWidth;
            int fullW = _liveCardBounds.Width - pad * 2;
            string livePhrase = string.IsNullOrWhiteSpace(_welcomeBox.Text) ? _cachedDefaultWelcome : _welcomeBox.Text.Trim();
            if (livePhrase != _livePhrase || _livePhraseWidth != fullW)
            {
                _livePhrase = livePhrase;
                _livePhraseWidth = fullW;
                _livePhraseLines = DreamUiTheme.WrapLines(Game1.smallFont, $"\"{livePhrase}\"", fullW);
            }

            int lineH = DreamUiTheme.LineHeight;
            int phraseLines = Math.Clamp(_livePhraseLines.Length, 1, Math.Max(1, (_liveCardBounds.Height - 62 - 100) / lineH));
            int photoH = Math.Clamp(_liveCardBounds.Height - 62 - phraseLines * lineH, 92, (int)(photoW * 0.8f));
            var photoRect = new Rectangle(_liveCardBounds.X + pad, _liveCardBounds.Y + pad, photoW, photoH);

            Texture2D? latestOwn = _cachedLatestOwnPreviewTex != null && !_cachedLatestOwnPreviewTex.IsDisposed ? _cachedLatestOwnPreviewTex : null;
            DreamCardRenderer.DrawPolaroidPreview(b, photoRect, latestOwn, pal, _detailNoPreviewLabel);

            int tx = photoRect.Right + 14;
            int tw = _liveCardBounds.Right - pad - tx;
            int topW = Math.Max(70, tw - 48);
            int cy = _liveCardBounds.Y + 8;
            int rowH = lineH - 2;

            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _liveStats.FarmName, new Vector2(tx, cy), topW, pal.TitleColor, scale: 1f);
            cy += rowH;

            string liveAuthor = string.IsNullOrWhiteSpace(_authorBox.Text) ? (Game1.player?.Name ?? "Farmer") : _authorBox.Text.Trim();
            string liveAuthorDisplay = _helper.Translation.Get("album.card.author", new { author = liveAuthor });
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, liveAuthorDisplay, new Vector2(tx, cy), topW, pal.AccentTextColor, scale: 1f);
            cy += rowH;

            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, _cachedPreviewSeasonFarm, new Vector2(tx, cy), tw, pal.BodyColor, scale: 1f);
            cy += rowH;

            int previewStatsCount = Math.Min(Math.Max(0, (photoRect.Bottom + 6 - cy) / _detailLineSpacing), _cachedPreviewStatsLines.Length);
            for (int i = 0; i < previewStatsCount; i++)
            {
                DreamUiTheme.DrawCrispText(b, Game1.smallFont, _cachedPreviewStatsLines[i], new Vector2(tx, cy + i * _detailLineSpacing), pal.BodyColor);
            }

            DrawLines(b, _livePhraseLines, new Vector2(_liveCardBounds.X + pad, photoRect.Bottom + 6), phraseLines, fullW, pal.BodyColor);

            int tagRowY = _liveCardBounds.Bottom - 38;
            int plaqueW = Math.Clamp((int)Game1.smallFont.MeasureString(_myDreamCode).X + 14, 188, fullW * 3 / 5);
            DreamCardRenderer.DrawTagChips(b, _liveCardBounds.X + pad, tagRowY, Math.Max(40, fullW - plaqueW - 8), _myTags, pal, LocalizeTag, 1f);
            DreamCardRenderer.DrawCodePlaque(b, new Rectangle(_liveCardBounds.Right - pad - plaqueW, tagRowY, plaqueW, 28), _myDreamCode, pal, 1f);
        }

        private void DrawPagination(SpriteBatch b, int mx, int my)
        {
            DreamUiTheme.DrawStyledButton(
                b, _prevPageBounds, _helper.Translation.Get("album.prev"),
                Game1.smallFont, ButtonStyle.Neutral, _currentPage > 0 && _prevPageBounds.Contains(mx, my),
                isDisabled: _currentPage <= 0, icon: DreamIconKind.ArrowLeft, textScale: 1f);

            DreamUiTheme.DrawStyledButton(
                b, _nextPageBounds, _helper.Translation.Get("album.next"),
                Game1.smallFont, ButtonStyle.Neutral, _currentPage < TotalPages - 1 && _nextPageBounds.Contains(mx, my),
                isDisabled: _currentPage >= TotalPages - 1, icon: DreamIconKind.ArrowRight, textScale: 1f, iconOnRight: true);

            string pageText = _helper.Translation.Get("album.page_full", new { current = _currentPage + 1, total = TotalPages, count = _filteredEntries.Count });
            Vector2 psz = Game1.smallFont.MeasureString(pageText);
            int midX = (_prevPageBounds.Right + _nextPageBounds.Left) / 2;
            DreamUiTheme.DrawCrispText(
                b,
                Game1.smallFont,
                pageText,
                new Vector2(midX - psz.X / 2f, _prevPageBounds.Y + (_prevPageBounds.Height - psz.Y) / 2f),
                DreamUiTheme.InkPrimary);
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

            int pillW = Math.Min(width - 96, (int)Math.Ceiling(Game1.smallFont.MeasureString(activeBanner).X) + 48);
            var pillRect = new Rectangle(xPositionOnScreen + (width - pillW) / 2, _prevPageBounds.Y - 40, pillW, 34);
            Color pillBg = bannerIsErr ? DreamUiTheme.RedAlert : DreamUiTheme.CloudBlue;
            DreamUiTheme.DrawPanelBox(b, pillRect, pillBg, Color.Lerp(pillBg, Color.Black, 0.35f), borderThickness: 2, withShadow: true);
            DreamPixelIcons.Draw(b, DreamIconKind.Cloud, new Rectangle(pillRect.X + 8, pillRect.Y + 9, 16, 16), Color.White);
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, activeBanner, new Vector2(pillRect.X + 30, pillRect.Y + 4), pillRect.Width - 38, Color.White, scale: 1f);
        }

        private static void DrawThemedStatChip(SpriteBatch b, Rectangle bounds, string text, DreamCardThemePalette pal)
        {
            b.Draw(Game1.staminaRect, new Rectangle(bounds.X - 1, bounds.Y - 1, bounds.Width + 2, bounds.Height + 2), pal.InnerBorder);
            b.Draw(Game1.staminaRect, bounds, pal.TagBg);
            Vector2 sz = Game1.smallFont.MeasureString(text);
            int ty = (int)Math.Round(bounds.Y + (bounds.Height - sz.Y) / 2f) + DreamUiTheme.TextDrop;
            DreamUiTheme.DrawEllipsisText(b, Game1.smallFont, text, new Vector2(bounds.X + 8, ty), bounds.Width - 16, pal.TagText, scale: 1f);
        }

        private static void DrawBadge(SpriteBatch b, Rectangle bounds, string text, Color bg, Color fg, float scale)
        {
            float effectiveScale = Math.Max(1f, scale);
            b.Draw(Game1.staminaRect, bounds, bg * 0.94f);
            Vector2 sz = Game1.smallFont.MeasureString(text) * effectiveScale;
            int tx = (int)Math.Round(bounds.X + (bounds.Width - sz.X) / 2f);
            int ty = (int)Math.Round(bounds.Y + (bounds.Height - sz.Y) / 2f) + DreamUiTheme.TextDrop;
            DreamUiTheme.DrawCrispText(b, Game1.smallFont, text, new Vector2(tx, ty), fg, darkShadowForLightText: fg.R > 200 && fg.G > 200 && fg.B > 200);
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

        private string LocalizeFarmType(string? farmTypeId) => FarmTypeNames.Localize(_helper.Translation, farmTypeId);

        /// <summary>v1.3.1 (M11): green = same map as your save, amber = different map, gray = unknown map (stub / old snapshot).</summary>
        private static Color FarmTypePillColor(string? farmTypeId)
        {
            if (!FarmTypeNames.IsKnown(farmTypeId))
                return DreamUiTheme.NeutralGray;

            return FarmTypeNames.MatchesCurrent(farmTypeId) ? DreamUiTheme.GreenAction : DreamUiTheme.AmberGold;
        }

        private static void PlaySafeSound(string cue)
        {
            if (Game1.soundBank != null && Game1.soundBank.Exists(cue))
                Game1.playSound(cue);
        }
    }
}
