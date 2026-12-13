using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Menus;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.Services;

namespace ValleyDreams.UI
{
    /// <summary>Services and callbacks the album and the copy modal share (v1.3.0 Part 3).</summary>
    public sealed class FarmCopyUiContext
    {
        public IModHelper Helper { get; init; } = null!;
        public IMonitor Monitor { get; init; } = null!;
        public Func<DreamConfig> GetConfig { get; init; } = null!;
        public DreamFarmCopyPrecheckService Precheck { get; init; } = null!;
        public DreamFarmApplierService Applier { get; init; } = null!;
        public DreamFarmRollbackService Rollback { get; init; } = null!;
        public DreamBlueprintService Blueprint { get; init; } = null!;
        public DreamTourManager Tour { get; init; } = null!;
        public FreeDecorService FreeDecor { get; init; } = null!;
        public Action OpenMaterialsMenu { get; init; } = null!;
    }

    /// <summary>
    /// Copy and Ghost Blueprint modal (v1.3.0 Part 3): tab 1 Ghost Blueprint (host and farmhands), tab 2 Safe Direct
    /// Copy (host only, 2-step confirmation, result view). Every string, line wrap, rectangle and color is computed in
    /// RebuildLayout(); draw() only reads fields. Mouse, wheel, keyboard, gamepad (automatic snapping) and touch.
    /// </summary>
    public sealed class FarmCopyModalMenu : IClickableMenu
    {
        private const int MenuMaxW = 920;
        private const int MenuMaxH = 680;
        private const int Pad = 22;
        private const int TabH = 44;
        private const int BtnH = 44;
        private const int CheckH = 40;
        private const int LineH = 26;
        private const int LayerCount = 9;

        private sealed class TextLine
        {
            public string Text = string.Empty;
            public Color Color;
            public Texture2D? Icon;
            public Rectangle IconSource;
            public int Indent;
        }

        private sealed class ActionButton
        {
            public ClickableComponent Component = null!;
            public string Label = string.Empty;
            public Vector2 LabelPos;
            public Color Background;
            public Color HoverBackground;
            public bool Disabled;
            public int Kind;
        }

        // Action kinds
        private const int ActActivate = 1;
        private const int ActMaterials = 2;
        private const int ActApply = 3;
        private const int ActConfirm = 4;
        private const int ActCancel = 5;
        private const int ActCopyMods = 6;
        private const int ActDone = 7;
        private const int ActUndoPrevious = 8;
        private const int ActKeepCurrent = 9;

        private readonly FarmCopyUiContext _ctx;
        private readonly DreamCatalogEntry _entry;
        private readonly DreamFarmSnapshot _snapshot;
        private readonly IClickableMenu? _parent;
        private readonly bool _ownsDream;
        private readonly bool _creatorAllows;
        private readonly FarmCopyOptions _options = new();
        private readonly bool[] _layerDisabled = new bool[LayerCount];
        private readonly ClickableComponent[] _layerBoxes = new ClickableComponent[LayerCount];
        private readonly string[] _layerLabels = new string[LayerCount];
        private readonly Vector2[] _layerLabelPos = new Vector2[LayerCount];
        private readonly List<TextLine> _lines = new();
        private readonly List<ActionButton> _buttons = new();

        private FarmCopyPrecheckReport _report = null!;
        private FarmCopyResult? _result;
        private int _activeTab;
        private bool _confirmStep;
        private int _rollbackConfirmKind;
        private int _lineScroll;
        private int _visibleLines;

        private ClickableComponent _tabBlueprint = null!;
        private ClickableComponent _tabCopy = null!;
        private string _tabBlueprintLabel = string.Empty;
        private string _tabCopyLabel = string.Empty;
        private Vector2 _tabBlueprintLabelPos;
        private Vector2 _tabCopyLabelPos;
        private Rectangle _panel;
        private Rectangle _backdropRect;
        private Rectangle _compatPill;
        private Color _compatColor;
        private string _titleText = string.Empty;
        private Vector2 _titlePos;
        private string _compatText = string.Empty;
        private Vector2 _compatPos;
        private Rectangle _linesArea;
        private Rectangle _checksArea;
        private bool _showChecks;
        private string _toastText = string.Empty;
        private Vector2 _toastPos;
        private int _toastTicks;

        // Scratch structs reused by draw (never allocated per frame)
        private Rectangle _r;
        private Vector2 _v;

        public FarmCopyModalMenu(FarmCopyUiContext ctx, DreamCatalogEntry entry, IClickableMenu? parent)
            : base(0, 0, MenuMaxW, MenuMaxH, showUpperRightCloseButton: true)
        {
            _ctx = ctx;
            _entry = entry;
            _snapshot = entry.Snapshot;
            _parent = parent;
            _ownsDream = entry.IsOwnedByPlayer || entry.IsLocalExport;
            _creatorAllows = _snapshot.AllowFarmCopy || _ownsDream;

            AnalyzeOptions();
            if (!_report.SameFarmType)
            {
                // Different farm map: exterior layers and terraforming are disabled, interiors stay available
                _options.CopyFlooring = false;
                _options.CopyExteriorDecorAndFences = false;
                _options.CopyFreeDecor = false;
                _options.CopyTreesAndGrass = false;
                _options.CopyBuildings = false;
                _options.IncludeEndgameBuildings = false;
                _options.CopyTerraforming = false;
                AnalyzeOptions();
            }

            RebuildLayout();
            if (Game1.options.SnappyMenus)
                snapToDefaultClickableComponent();
        }

        private void AnalyzeOptions()
        {
            _report = _ctx.Precheck.Analyze(_snapshot, _options, _ownsDream);
        }

        private string T(string key, object? tokens = null) => _ctx.Helper.Translation.Get(key, tokens).ToString();

        // ==================================================================
        // Layout (all measuring, wrapping and allocation happens here)
        // ==================================================================

        private void RebuildLayout()
        {
            SpriteFont font = Game1.smallFont;
            width = Math.Min(MenuMaxW, Game1.uiViewport.Width - 24);
            height = Math.Min(MenuMaxH, Game1.uiViewport.Height - 24);
            xPositionOnScreen = (Game1.uiViewport.Width - width) / 2;
            yPositionOnScreen = (Game1.uiViewport.Height - height) / 2;
            _backdropRect = new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height);
            _panel = new Rectangle(xPositionOnScreen, yPositionOnScreen, width, height);
            int innerX = _panel.X + Pad;
            int innerW = width - Pad * 2;
            int y = _panel.Y + Pad;

            upperRightCloseButton = new ClickableTextureComponent(
                new Rectangle(_panel.Right - 52, _panel.Y - 8, 48, 48),
                Game1.mouseCursors,
                new Rectangle(337, 494, 12, 12),
                4f)
            {
                myID = upperRightCloseButton_ID,
                leftNeighborID = ClickableComponent.SNAP_AUTOMATIC,
                downNeighborID = ClickableComponent.SNAP_AUTOMATIC
            };

            // Header: title + farm type compatibility pill
            _titleText = DreamUiTheme.TrimEllipsis(font, T("copymodal.title", new { farm = _snapshot.FarmName, code = _snapshot.DreamCode }), innerW - 60);
            _titlePos = new Vector2(innerX, y);
            y += LineH + 8;

            string source = FarmTypeNames.Localize(_ctx.Helper.Translation, _snapshot.FarmTypeId);
            string target = FarmTypeNames.Localize(_ctx.Helper.Translation, FarmTypeNames.CurrentId);
            string compat = _report.SameFarmType
                ? T("copymodal.compat.same", new { type = target })
                : T("copymodal.compat.diff", new { source, target });
            _compatColor = _report.SameFarmType ? DreamUiTheme.GreenAction : DreamUiTheme.AmberGold;
            List<string> compatLines = Wrap(font, compat, innerW - 24);
            _compatText = compatLines.Count > 1 ? compatLines[0] + "\n" + compatLines[1] : compat;
            int compatH = compatLines.Count > 1 ? LineH * 2 + 10 : LineH + 12;
            _compatPill = new Rectangle(innerX, y, innerW, compatH);
            _compatPos = new Vector2(innerX + 12, y + 6);
            y += compatH + 10;

            // Tabs
            int tabW = (innerW - 8) / 2;
            _tabBlueprint = new ClickableComponent(new Rectangle(innerX, y, tabW, TabH), "tab_bp") { myID = 8800 };
            _tabCopy = new ClickableComponent(new Rectangle(innerX + tabW + 8, y, innerW - tabW - 8, TabH), "tab_copy") { myID = 8801 };
            SetSnapAuto(_tabBlueprint);
            SetSnapAuto(_tabCopy);
            _tabBlueprintLabel = DreamUiTheme.TrimEllipsis(font, T("copymodal.tab.blueprint"), tabW - 16);
            _tabCopyLabel = DreamUiTheme.TrimEllipsis(font, T("copymodal.tab.copy"), _tabCopy.bounds.Width - 16);
            _tabBlueprintLabelPos = CenterText(font, _tabBlueprintLabel, _tabBlueprint.bounds);
            _tabCopyLabelPos = CenterText(font, _tabCopyLabel, _tabCopy.bounds);
            y += TabH + 12;

            int buttonsY = _panel.Bottom - Pad - BtnH;
            _buttons.Clear();
            _lines.Clear();
            _showChecks = false;

            if (!_creatorAllows)
            {
                AddWrapped(font, T("copymodal.denied.title"), DreamUiTheme.RedAlert, innerW - 16, 0);
                AddWrapped(font, T("copymodal.denied.body"), DreamUiTheme.InkPrimary, innerW - 16, 0);
                AddButtons(innerX, buttonsY, innerW, (ActDone, T("copymodal.btn.close"), false, false));
            }
            else if (_result != null)
            {
                BuildResultLines(font, innerW - 16);
                AddButtons(innerX, buttonsY, innerW, (ActDone, T("copymodal.btn.done"), false, false));
            }
            else if (_activeTab == 0)
            {
                BuildBlueprintLines(font, innerW - 16);
                AddButtons(innerX, buttonsY, innerW,
                    (ActActivate, T("copymodal.bp.btn_activate"), false, false),
                    (ActMaterials, T("copymodal.bp.btn_materials"), false, false));
            }
            else if (!Context.IsMainPlayer)
            {
                AddWrapped(font, T("copymodal.copy.host_only"), DreamUiTheme.AmberGold, innerW - 16, 0);
                AddButtons(innerX, buttonsY, innerW, (ActDone, T("copymodal.btn.close"), false, false));
            }
            else if (_ctx.Rollback.HasRollbackForCurrentSave())
            {
                // v1.3.1 (A3): a previous copy still has its pre-copy backup. Applying again would overwrite the
                // original farm backup, so the player must first undo it or keep it for good (both 2-step).
                BuildRollbackPendingLines(font, innerW - 16);
                bool inTour = _ctx.Tour.IsInTour;
                if (_rollbackConfirmKind == ActUndoPrevious)
                {
                    AddButtons(innerX, buttonsY, innerW,
                        (ActCancel, T("copymodal.btn.cancel"), false, false),
                        (ActUndoPrevious, T("copymodal.rollback.btn_undo_confirm"), inTour, true));
                }
                else if (_rollbackConfirmKind == ActKeepCurrent)
                {
                    AddButtons(innerX, buttonsY, innerW,
                        (ActCancel, T("copymodal.btn.cancel"), false, false),
                        (ActKeepCurrent, T("copymodal.rollback.btn_keep_confirm"), false, true));
                }
                else
                {
                    AddButtons(innerX, buttonsY, innerW,
                        (ActKeepCurrent, T("copymodal.rollback.btn_keep"), false, false),
                        (ActUndoPrevious, T("copymodal.rollback.btn_undo"), inTour, false));
                }
            }
            else
            {
                _showChecks = true;
                int checksH = ((LayerCount + 1) / 2) * CheckH;
                _checksArea = new Rectangle(innerX, y, innerW, checksH);
                BuildLayerChecks(font, innerX, y, innerW);
                y += checksH + 8;

                BuildSafetyLines(font, innerW - 16);
                bool anyLayer = _options.AnyExteriorLayer || _options.AnyInteriorLayer;
                bool goldOk = !_ctx.GetConfig().CopyUseGoldCost || Game1.player.Money >= _report.EstimatedGoldCost;
                bool canApply = _report.CanApply && anyLayer && goldOk && !_ctx.Tour.IsInTour;
                bool missingMods = HasMissingMods();

                if (_confirmStep)
                {
                    AddWrapped(font, T("copymodal.confirm.warning"), DreamUiTheme.RedAlert, innerW - 16, 0);
                    if (missingMods)
                    {
                        AddButtons(innerX, buttonsY, innerW,
                            (ActCancel, T("copymodal.btn.cancel"), false, false),
                            (ActCopyMods, T("copymodal.btn.copy_mods"), false, false),
                            (ActConfirm, T("copymodal.btn.confirm"), !canApply, true));
                    }
                    else
                    {
                        AddButtons(innerX, buttonsY, innerW,
                            (ActCancel, T("copymodal.btn.cancel"), false, false),
                            (ActConfirm, T("copymodal.btn.confirm"), !canApply, true));
                    }
                }
                else if (missingMods)
                {
                    AddButtons(innerX, buttonsY, innerW,
                        (ActCopyMods, T("copymodal.btn.copy_mods"), false, false),
                        (ActApply, T("copymodal.btn.apply"), !canApply, false));
                }
                else
                {
                    AddButtons(innerX, buttonsY, innerW, (ActApply, T("copymodal.btn.apply"), !canApply, false));
                }
            }

            _linesArea = new Rectangle(innerX, y, innerW, Math.Max(LineH, buttonsY - 12 - LineH - y));
            _visibleLines = Math.Max(1, _linesArea.Height / LineH);
            _lineScroll = Math.Clamp(_lineScroll, 0, Math.Max(0, _lines.Count - _visibleLines));
            _toastPos = new Vector2(innerX, buttonsY - LineH - 4);

            populateClickableComponentList();
        }

        private void BuildBlueprintLines(SpriteFont font, int maxW)
        {
            string key = _ctx.GetConfig().ToggleBlueprintKey.ToString();
            AddWrapped(font, T("copymodal.bp.body", new { key }), DreamUiTheme.InkPrimary, maxW, 0);

            // Pieces the blueprint would project (same rules as the Ghost Blueprint service)
            var bpOptions = new FarmCopyOptions();
            FarmCopyPrecheckReport bpReport = _ctx.Precheck.Analyze(_snapshot, bpOptions, _ownsDream);
            int pieces = 0;
            foreach (MaterialRequirementEntry m in bpReport.MaterialsList)
                pieces += m.RequiredCount;

            AddWrapped(font, T(bpReport.SameFarmType ? "copymodal.bp.pieces" : "copymodal.bp.pieces_interiors", new { count = pieces }), DreamUiTheme.TealAction, maxW, 0);
            if (bpReport.MissingModItemCount > 0)
                AddWrapped(font, T("copymodal.bp.missing", new { count = bpReport.MissingModItemCount }), DreamUiTheme.AmberGold, maxW, 0);

            if (bpReport.MaterialsList.Count > 0)
            {
                AddWrapped(font, T("copymodal.bp.top_title"), DreamUiTheme.InkSecondary, maxW, 0);
                var top = new List<MaterialRequirementEntry>(bpReport.MaterialsList);
                top.Sort((a, b) => b.RequiredCount.CompareTo(a.RequiredCount));
                for (int i = 0; i < top.Count && i < 8; i++)
                {
                    MaterialRequirementEntry m = top[i];
                    string name = string.IsNullOrWhiteSpace(m.DisplayName) ? m.QualifiedItemId : m.DisplayName;
                    var line = new TextLine
                    {
                        Text = DreamUiTheme.TrimEllipsis(font, T("copymodal.bp.top_line", new { name, count = m.RequiredCount }), maxW - 40),
                        Color = m.IsMissingModItem ? DreamUiTheme.AmberGold : DreamUiTheme.InkPrimary,
                        Indent = 34
                    };
                    ResolveIcon(m.QualifiedItemId, line);
                    _lines.Add(line);
                }
            }
        }

        private void BuildSafetyLines(SpriteFont font, int maxW)
        {
            AddWrapped(font, T("copymodal.safety.title"), DreamUiTheme.InkSecondary, maxW, 0);

            if (!_options.AnyExteriorLayer && !_options.AnyInteriorLayer)
                AddWrapped(font, T("copymodal.safety.nothing"), DreamUiTheme.RedAlert, maxW, 12);

            if (_report.ModsReport.Count == 0)
            {
                AddWrapped(font, T("copymodal.safety.mods_none"), DreamUiTheme.GreenAction, maxW, 12);
            }
            else
            {
                int shown = 0;
                foreach (ModCompatibilityEntry mod in _report.ModsReport)
                {
                    if (shown >= 6)
                    {
                        AddWrapped(font, T("copymodal.safety.mods_more", new { count = _report.ModsReport.Count - shown }), DreamUiTheme.InkSecondary, maxW, 12);
                        break;
                    }

                    string name = string.IsNullOrWhiteSpace(mod.ModName) ? mod.ModId : mod.ModName;
                    AddWrapped(font,
                        mod.IsInstalled ? T("copymodal.safety.mod_ok", new { name }) : T("copymodal.safety.mod_missing", new { name, count = mod.AffectedItemCount }),
                        mod.IsInstalled ? DreamUiTheme.GreenAction : DreamUiTheme.AmberGold, maxW, 12);
                    shown++;
                }
            }

            AddWrapped(font, T("copymodal.safety.backup"), DreamUiTheme.GreenAction, maxW, 12);
            AddWrapped(font, T("copymodal.safety.animals", new { count = _report.ExistingAnimalsBuildingsCount }), DreamUiTheme.InkPrimary, maxW, 12);
            AddWrapped(font, T("copymodal.safety.chests", new { count = _report.ProtectedChestsOrMachinesCount }), DreamUiTheme.InkPrimary, maxW, 12);

            if (_ctx.GetConfig().CopyUseGoldCost)
            {
                bool enough = Game1.player.Money >= _report.EstimatedGoldCost;
                AddWrapped(font, T(enough ? "copymodal.safety.gold" : "copymodal.safety.gold_short", new { cost = _report.EstimatedGoldCost, money = Game1.player.Money }),
                    enough ? DreamUiTheme.GreenAction : DreamUiTheme.RedAlert, maxW, 12);
            }
            else
            {
                AddWrapped(font, T("copymodal.safety.free"), DreamUiTheme.GreenAction, maxW, 12);
            }

            if (_ctx.Tour.IsInTour)
                AddWrapped(font, T("copymodal.safety.in_tour"), DreamUiTheme.RedAlert, maxW, 12);

            if (Context.IsMultiplayer)
                AddWrapped(font, T("copymodal.safety.coop_terrain"), DreamUiTheme.TealAction, maxW, 12);
        }

        private void BuildRollbackPendingLines(SpriteFont font, int maxW)
        {
            RollbackMetadata? meta = _ctx.Rollback.GetRollbackMetadata();
            AddWrapped(font, T("copymodal.rollback.title"), DreamUiTheme.AmberGold, maxW, 0);
            AddWrapped(font, T("copymodal.rollback.body", new
            {
                code = string.IsNullOrWhiteSpace(meta?.AppliedDreamCode) ? "?" : meta!.AppliedDreamCode,
                farm = meta?.AppliedFarmName ?? string.Empty
            }), DreamUiTheme.InkPrimary, maxW, 0);
            AddWrapped(font, T("copymodal.rollback.option_undo"), DreamUiTheme.InkPrimary, maxW, 12);
            AddWrapped(font, T("copymodal.rollback.option_keep"), DreamUiTheme.InkPrimary, maxW, 12);

            if (_rollbackConfirmKind == ActUndoPrevious)
                AddWrapped(font, T("copymodal.rollback.confirm_undo"), DreamUiTheme.RedAlert, maxW, 0);
            else if (_rollbackConfirmKind == ActKeepCurrent)
                AddWrapped(font, T("copymodal.rollback.confirm_keep"), DreamUiTheme.RedAlert, maxW, 0);

            if (_ctx.Tour.IsInTour)
                AddWrapped(font, T("copymodal.safety.in_tour"), DreamUiTheme.RedAlert, maxW, 12);
        }

        private void RunRollbackDecision(int kind)
        {
            if (_rollbackConfirmKind != kind)
            {
                // Step 1 of 2: arm the confirmation
                _rollbackConfirmKind = kind;
                Game1.playSound("bigSelect");
                return;
            }

            _rollbackConfirmKind = 0;
            _confirmStep = false;
            _lineScroll = 0;
            if (kind == ActUndoPrevious)
            {
                _ctx.FreeDecor.Deactivate();
                FarmCopyResult undo;
                try
                {
                    undo = _ctx.Rollback.RestoreRollback();
                }
                catch (Exception ex)
                {
                    _ctx.Monitor.Log($"[ValleyDreams] Undo of the previous copy failed from the modal: {ex}", LogLevel.Error);
                    undo = new FarmCopyResult { Success = false, SummaryMessage = ex.Message };
                }

                Game1.playSound(undo.Success ? "reward" : "cancel");
                ShowToast(undo.SummaryMessage);
            }
            else
            {
                bool ok = _ctx.Rollback.DiscardRollback(out string message);
                Game1.addHUDMessage(new HUDMessage(DreamFarmCopyPrecheckService.SanitizePlain(message), ok ? HUDMessage.newQuest_type : HUDMessage.error_type));
                Game1.playSound(ok ? "coin" : "cancel");
                ShowToast(message);
            }

            // The farm (or the backup state) changed: refresh the precheck before showing the copy layers again
            AnalyzeOptions();
        }

        private void BuildResultLines(SpriteFont font, int maxW)
        {
            FarmCopyResult r = _result!;
            AddWrapped(font, T(r.Success ? "copymodal.result.title_ok" : "copymodal.result.title_fail"), r.Success ? DreamUiTheme.GreenAction : DreamUiTheme.RedAlert, maxW, 0);
            if (!string.IsNullOrWhiteSpace(r.SummaryMessage))
                AddWrapped(font, DreamFarmCopyPrecheckService.SanitizePlain(r.SummaryMessage), DreamUiTheme.InkPrimary, maxW, 0);

            AddWrapped(font, T("copymodal.result.applied", new { count = r.AppliedCount }), DreamUiTheme.InkPrimary, maxW, 12);
            AddWrapped(font, T("copymodal.result.skipped", new { count = r.SkippedMissingModCount }), r.SkippedMissingModCount > 0 ? DreamUiTheme.AmberGold : DreamUiTheme.InkPrimary, maxW, 12);
            AddWrapped(font, T("copymodal.result.evacuated", new { count = r.EvacuatedItemsCount }), DreamUiTheme.InkPrimary, maxW, 12);
            AddWrapped(font, T("copymodal.result.chests", new { count = r.MovingChestsSpawned }), DreamUiTheme.InkPrimary, maxW, 12);
            if (r.RollbackSaved)
                AddWrapped(font, T("copymodal.result.undo_hint"), DreamUiTheme.GreenAction, maxW, 12);

            foreach (string note in r.Notes)
                AddWrapped(font, DreamFarmCopyPrecheckService.SanitizePlain(note), DreamUiTheme.InkSecondary, maxW, 12);
        }

        private void BuildLayerChecks(SpriteFont font, int x, int y, int innerW)
        {
            string[] keys =
            {
                "copymodal.layer.flooring", "copymodal.layer.decor", "copymodal.layer.freedecor",
                "copymodal.layer.trees", "copymodal.layer.buildings", "copymodal.layer.endgame",
                "copymodal.layer.house", "copymodal.layer.sheds", "copymodal.layer.terraform"
            };

            int colW = (innerW - 12) / 2;
            string diffSuffix = T("copymodal.layer.diff_map");
            for (int i = 0; i < LayerCount; i++)
            {
                int col = i % 2;
                int row = i / 2;
                var rect = new Rectangle(x + col * (colW + 12), y + row * CheckH, colW, CheckH - 4);
                bool exterior = i != 6 && i != 7;
                _layerDisabled[i] = (exterior && !_report.SameFarmType) || (i == 5 && !_options.CopyBuildings);
                string label = T(keys[i]);
                if (exterior && !_report.SameFarmType)
                    label += " " + diffSuffix;
                _layerLabels[i] = DreamUiTheme.TrimEllipsis(font, label, colW - 52);
                _layerLabelPos[i] = new Vector2(rect.X + 46, rect.Y + (rect.Height - (int)font.MeasureString("Ag").Y) / 2);
                _layerBoxes[i] = new ClickableComponent(rect, "layer" + i) { myID = 8810 + i };
                SetSnapAuto(_layerBoxes[i]);
            }
        }

        private bool GetLayer(int i) => i switch
        {
            0 => _options.CopyFlooring,
            1 => _options.CopyExteriorDecorAndFences,
            2 => _options.CopyFreeDecor,
            3 => _options.CopyTreesAndGrass,
            4 => _options.CopyBuildings,
            5 => _options.IncludeEndgameBuildings,
            6 => _options.CopyFarmHouseInterior,
            7 => _options.CopyShedInteriors,
            _ => _options.CopyTerraforming
        };

        private void ToggleLayer(int i)
        {
            bool v = !GetLayer(i);
            switch (i)
            {
                case 0: _options.CopyFlooring = v; break;
                case 1: _options.CopyExteriorDecorAndFences = v; break;
                case 2: _options.CopyFreeDecor = v; break;
                case 3: _options.CopyTreesAndGrass = v; break;
                case 4:
                    _options.CopyBuildings = v;
                    if (!v)
                        _options.IncludeEndgameBuildings = false;
                    break;
                case 5: _options.IncludeEndgameBuildings = v; break;
                case 6: _options.CopyFarmHouseInterior = v; break;
                case 7: _options.CopyShedInteriors = v; break;
                default: _options.CopyTerraforming = v; break;
            }
        }

        private void AddButtons(int x, int y, int innerW, params (int Kind, string Label, bool Disabled, bool Danger)[] specs)
        {
            SpriteFont font = Game1.smallFont;
            int gap = 10;
            int w = (innerW - gap * (specs.Length - 1)) / specs.Length;
            for (int i = 0; i < specs.Length; i++)
            {
                var rect = new Rectangle(x + i * (w + gap), y, w, BtnH);
                string label = DreamUiTheme.TrimEllipsis(font, specs[i].Label, w - 16);
                bool primary = i == specs.Length - 1;
                var btn = new ActionButton
                {
                    Component = new ClickableComponent(rect, "btn" + specs[i].Kind) { myID = 8830 + i },
                    Label = label,
                    LabelPos = CenterText(font, label, rect),
                    Disabled = specs[i].Disabled,
                    Kind = specs[i].Kind,
                    Background = specs[i].Danger ? DreamUiTheme.RoseHeart : (primary ? DreamUiTheme.GreenAction : DreamUiTheme.TealAction),
                    HoverBackground = specs[i].Danger ? DreamUiTheme.RedAlert : (primary ? DreamUiTheme.TealAction : DreamUiTheme.CloudBlue)
                };
                SetSnapAuto(btn.Component);
                _buttons.Add(btn);
            }
        }

        private void AddWrapped(SpriteFont font, string text, Color color, int maxW, int indent)
        {
            foreach (string part in Wrap(font, text, maxW - indent))
                _lines.Add(new TextLine { Text = part, Color = color, Indent = indent });
        }

        private static List<string> Wrap(SpriteFont font, string text, int maxW)
        {
            var result = new List<string>();
            foreach (string paragraph in (text ?? string.Empty).Replace("\r", string.Empty).Split('\n'))
            {
                string current = string.Empty;
                foreach (string word in paragraph.Split(' '))
                {
                    string candidate = current.Length == 0 ? word : current + " " + word;
                    if (current.Length > 0 && font.MeasureString(candidate).X > maxW)
                    {
                        result.Add(current);
                        current = word;
                    }
                    else
                    {
                        current = candidate;
                    }
                }

                result.Add(DreamUiTheme.TrimEllipsis(font, current, maxW));
            }

            return result;
        }

        private void ResolveIcon(string qid, TextLine line)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(qid) && ItemRegistry.Exists(qid))
                {
                    ParsedItemData data = ItemRegistry.GetDataOrErrorItem(qid);
                    Texture2D? tex = data.GetTexture();
                    if (tex != null && !data.IsErrorItem)
                    {
                        line.Icon = tex;
                        line.IconSource = data.GetSourceRect();
                    }
                }
            }
            catch (Exception ex)
            {
                _ctx.Monitor.Log($"[ValleyDreams] Copy modal icon unavailable for '{qid}': {ex.Message}", LogLevel.Trace);
            }
        }

        private bool HasMissingMods()
        {
            if (_report.MissingModItemCount > 0)
                return true;
            foreach (ModCompatibilityEntry mod in _report.ModsReport)
            {
                if (!mod.IsInstalled)
                    return true;
            }

            return false;
        }

        private static Vector2 CenterText(SpriteFont font, string text, Rectangle rect)
        {
            Vector2 sz = font.MeasureString(text);
            return new Vector2(rect.X + (rect.Width - (int)sz.X) / 2, rect.Y + (rect.Height - (int)sz.Y) / 2);
        }

        private static void SetSnapAuto(ClickableComponent c)
        {
            c.leftNeighborID = ClickableComponent.SNAP_AUTOMATIC;
            c.rightNeighborID = ClickableComponent.SNAP_AUTOMATIC;
            c.upNeighborID = ClickableComponent.SNAP_AUTOMATIC;
            c.downNeighborID = ClickableComponent.SNAP_AUTOMATIC;
        }

        // ==================================================================
        // Gamepad
        // ==================================================================

        public override void populateClickableComponentList()
        {
            allClickableComponents = new List<ClickableComponent>(LayerCount + 8);
            if (_creatorAllows && _result == null)
            {
                allClickableComponents.Add(_tabBlueprint);
                allClickableComponents.Add(_tabCopy);
            }

            if (_showChecks)
            {
                for (int i = 0; i < LayerCount; i++)
                    allClickableComponents.Add(_layerBoxes[i]);
            }

            foreach (ActionButton btn in _buttons)
                allClickableComponents.Add(btn.Component);
            if (upperRightCloseButton != null)
                allClickableComponents.Add(upperRightCloseButton);
        }

        public override void snapToDefaultClickableComponent()
        {
            currentlySnappedComponent = _buttons.Count > 0 ? _buttons[_buttons.Count - 1].Component : upperRightCloseButton;
            snapCursorToCurrentSnappedComponent();
        }

        public override void receiveGamePadButton(Buttons b)
        {
            if (b == Buttons.B)
            {
                Close(backToParent: true);
                return;
            }

            if (b == Buttons.LeftShoulder || b == Buttons.RightShoulder)
            {
                SelectTab(_activeTab == 0 ? 1 : 0);
                return;
            }

            if (b == Buttons.LeftTrigger)
                ScrollLines(-3);
            else if (b == Buttons.RightTrigger)
                ScrollLines(3);

            base.receiveGamePadButton(b);
        }

        // ==================================================================
        // Input
        // ==================================================================

        public override void receiveKeyPress(Keys key)
        {
            if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
            {
                Close(backToParent: true);
                return;
            }

            base.receiveKeyPress(key);
        }

        public override void receiveScrollWheelAction(int direction)
        {
            base.receiveScrollWheelAction(direction);
            ScrollLines(direction > 0 ? -2 : 2);
        }

        private void ScrollLines(int delta)
        {
            _lineScroll = Math.Clamp(_lineScroll + delta, 0, Math.Max(0, _lines.Count - _visibleLines));
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            if (upperRightCloseButton != null && upperRightCloseButton.containsPoint(x, y))
            {
                Close(backToParent: true);
                return;
            }

            if (_creatorAllows && _result == null)
            {
                if (_tabBlueprint.containsPoint(x, y))
                {
                    SelectTab(0);
                    return;
                }

                if (_tabCopy.containsPoint(x, y))
                {
                    SelectTab(1);
                    return;
                }
            }

            if (_showChecks)
            {
                for (int i = 0; i < LayerCount; i++)
                {
                    if (!_layerBoxes[i].containsPoint(x, y))
                        continue;

                    if (_layerDisabled[i])
                    {
                        Game1.playSound("cancel");
                        return;
                    }

                    ToggleLayer(i);
                    _confirmStep = false;
                    AnalyzeOptions();
                    Game1.playSound("drumkit6");
                    RebuildLayout();
                    return;
                }
            }

            foreach (ActionButton btn in _buttons)
            {
                if (btn.Component.containsPoint(x, y))
                {
                    RunAction(btn);
                    return;
                }
            }
        }

        private void SelectTab(int tab)
        {
            if (tab == _activeTab || !_creatorAllows || _result != null)
                return;

            _activeTab = tab;
            _confirmStep = false;
            _rollbackConfirmKind = 0;
            _lineScroll = 0;
            Game1.playSound("smallSelect");
            RebuildLayout();
        }

        private void RunAction(ActionButton btn)
        {
            if (btn.Disabled)
            {
                Game1.playSound("cancel");
                return;
            }

            switch (btn.Kind)
            {
                case ActActivate:
                    ActivateBlueprint(openMaterials: false);
                    return;
                case ActMaterials:
                    if (_ctx.Blueprint.IsActive && string.Equals(_ctx.Blueprint.DreamCode, _snapshot.DreamCode, StringComparison.OrdinalIgnoreCase))
                    {
                        Close(backToParent: false);
                        _ctx.OpenMaterialsMenu();
                    }
                    else
                    {
                        ActivateBlueprint(openMaterials: true);
                    }

                    return;
                case ActApply:
                    _confirmStep = true;
                    Game1.playSound("bigSelect");
                    break;
                case ActCancel:
                    _confirmStep = false;
                    _rollbackConfirmKind = 0;
                    Game1.playSound("bigDeSelect");
                    break;
                case ActUndoPrevious:
                case ActKeepCurrent:
                    RunRollbackDecision(btn.Kind);
                    break;
                case ActConfirm:
                    RunCopy();
                    break;
                case ActCopyMods:
                    CopyMissingMods();
                    break;
                case ActDone:
                    Close(backToParent: _result == null);
                    return;
            }

            RebuildLayout();
        }

        private void ActivateBlueprint(bool openMaterials)
        {
            string source = (_entry.SourceLabel ?? string.Empty) + "/" + System.IO.Path.GetFileName((_entry.FolderPath ?? string.Empty).TrimEnd('/', '\\'));
            bool ok = _ctx.Blueprint.ActivateBlueprint(_snapshot, out string message, new FarmCopyOptions(), _ownsDream, source);
            Game1.addHUDMessage(new HUDMessage(message, ok ? HUDMessage.newQuest_type : HUDMessage.error_type));
            if (!ok)
            {
                Game1.playSound("cancel");
                ShowToast(message);
                return;
            }

            Game1.playSound("coin");
            Close(backToParent: false);
            if (openMaterials)
                _ctx.OpenMaterialsMenu();
        }

        private void RunCopy()
        {
            _ctx.FreeDecor.Deactivate();
            try
            {
                _result = _ctx.Applier.ApplyCopy(_snapshot, _options, _ownsDream);
            }
            catch (Exception ex)
            {
                _ctx.Monitor.Log($"[ValleyDreams] Safe Farm Copy failed from the modal: {ex}", LogLevel.Error);
                _result = new FarmCopyResult { Success = false, SummaryMessage = ex.Message };
            }

            _confirmStep = false;
            _lineScroll = 0;
            Game1.playSound(_result.Success ? "reward" : "cancel");
        }

        private void CopyMissingMods()
        {
            string text = _ctx.Precheck.BuildMissingModsClipboardText(_report);
            bool ok = false;
            try
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    DesktopClipboard.SetText(text);
                    ok = true;
                }
            }
            catch (Exception ex)
            {
                _ctx.Monitor.Log($"[ValleyDreams] Clipboard unavailable on this platform: {ex.Message}", LogLevel.Debug);
            }

            if (!ok)
                _ctx.Monitor.Log(text, LogLevel.Info);

            Game1.playSound(ok ? "coin" : "cancel");
            ShowToast(T(ok ? "blueprint.menu.copied_mods" : "blueprint.menu.copy_failed"));
        }

        private void ShowToast(string text)
        {
            _toastText = DreamUiTheme.TrimEllipsis(Game1.smallFont, DreamFarmCopyPrecheckService.SanitizePlain(text), width - Pad * 2);
            _toastTicks = 200;
        }

        private void Close(bool backToParent)
        {
            Game1.playSound("bigDeSelect");
            if (!backToParent && _parent is DreamAlbumMenu album)
                album.RestorePreviewedMusicIfNeeded();
            Game1.activeClickableMenu = backToParent && _parent != null ? _parent : null;
        }

        public override void update(GameTime time)
        {
            base.update(time);
            if (_toastTicks > 0)
                _toastTicks--;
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
            b.Draw(Game1.fadeToBlackRect, _backdropRect, Color.Black * 0.6f);

            _r = _panel;
            _r.Inflate(5, 5);
            b.Draw(Game1.staminaRect, _r, DreamUiTheme.WoodBorder);
            b.Draw(Game1.staminaRect, _panel, DreamUiTheme.ParchmentMain);

            SpriteFont font = Game1.smallFont;
            b.DrawString(font, _titleText, _titlePos, DreamUiTheme.InkPrimary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);

            b.Draw(Game1.staminaRect, _compatPill, _compatColor);
            b.DrawString(font, _compatText, _compatPos, Color.White, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);

            int mx = Game1.getMouseX(ui_scale: true);
            int my = Game1.getMouseY(ui_scale: true);

            if (_creatorAllows && _result == null)
            {
                DrawTab(b, font, _tabBlueprint.bounds, _tabBlueprintLabel, _tabBlueprintLabelPos, _activeTab == 0, mx, my);
                DrawTab(b, font, _tabCopy.bounds, _tabCopyLabel, _tabCopyLabelPos, _activeTab == 1, mx, my);
            }

            if (_showChecks)
                DrawLayerChecks(b, font, mx, my);

            DrawLines(b, font);

            for (int i = 0; i < _buttons.Count; i++)
            {
                ActionButton btn = _buttons[i];
                Rectangle br = btn.Component.bounds;
                bool hover = !btn.Disabled && br.Contains(mx, my);
                _r = br;
                _r.Inflate(2, 2);
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.WoodBorder);
                b.Draw(Game1.staminaRect, br, btn.Disabled ? DreamUiTheme.ParchmentSecondary : (hover ? btn.HoverBackground : btn.Background));
                b.DrawString(font, btn.Label, btn.LabelPos, btn.Disabled ? DreamUiTheme.InkSecondary : Color.White, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            }

            if (_toastTicks > 0)
                b.DrawString(font, _toastText, _toastPos, DreamUiTheme.TealAction, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);

            base.draw(b);
            drawMouse(b);
        }

        private void DrawTab(SpriteBatch b, SpriteFont font, Rectangle bounds, string label, Vector2 pos, bool selected, int mx, int my)
        {
            b.Draw(Game1.staminaRect, bounds, selected ? DreamUiTheme.TealAction : (bounds.Contains(mx, my) ? DreamUiTheme.CardCream : DreamUiTheme.ParchmentSecondary));
            _r = bounds;
            _r.Y = bounds.Bottom - 3;
            _r.Height = 3;
            b.Draw(Game1.staminaRect, _r, selected ? DreamUiTheme.GoldAccent : DreamUiTheme.WoodBorderSoft);
            b.DrawString(font, label, pos, selected ? Color.White : DreamUiTheme.InkPrimary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
        }

        private void DrawLayerChecks(SpriteBatch b, SpriteFont font, int mx, int my)
        {
            for (int i = 0; i < LayerCount; i++)
            {
                Rectangle rect = _layerBoxes[i].bounds;
                bool disabled = _layerDisabled[i];
                if (!disabled && rect.Contains(mx, my))
                    b.Draw(Game1.staminaRect, rect, DreamUiTheme.CardCream);

                _r.X = 227 + (GetLayer(i) ? 9 : 0);
                _r.Y = 425;
                _r.Width = 9;
                _r.Height = 9;
                _v.X = rect.X + 4;
                _v.Y = rect.Y + (rect.Height - 36) / 2;
                b.Draw(Game1.mouseCursors, _v, _r, disabled ? Color.White * 0.4f : Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
                b.DrawString(font, _layerLabels[i], _layerLabelPos[i], disabled ? DreamUiTheme.InkSecondary : DreamUiTheme.InkPrimary, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
            }
        }

        private void DrawLines(SpriteBatch b, SpriteFont font)
        {
            b.Draw(Game1.staminaRect, _linesArea, DreamUiTheme.CardCream);
            int end = Math.Min(_lines.Count, _lineScroll + _visibleLines);
            int y = _linesArea.Y + 4;
            for (int i = _lineScroll; i < end; i++)
            {
                TextLine line = _lines[i];
                if (line.Icon != null && !line.Icon.IsDisposed)
                {
                    _r.X = _linesArea.X + 8;
                    _r.Y = y;
                    _r.Width = 22;
                    _r.Height = 22;
                    b.Draw(line.Icon, _r, line.IconSource, Color.White);
                }

                _v.X = _linesArea.X + 8 + line.Indent;
                _v.Y = y;
                b.DrawString(font, line.Text, _v, line.Color, 0f, Vector2.Zero, 1f, SpriteEffects.None, 1f);
                y += LineH;
            }

            if (_lines.Count > _visibleLines)
            {
                // Simple scroll indicator on the right edge
                _r.X = _linesArea.Right - 6;
                _r.Width = 4;
                _r.Height = Math.Max(16, _linesArea.Height * _visibleLines / _lines.Count);
                _r.Y = _linesArea.Y + (_linesArea.Height - _r.Height) * _lineScroll / Math.Max(1, _lines.Count - _visibleLines);
                b.Draw(Game1.staminaRect, _r, DreamUiTheme.WoodBorderSoft);
            }
        }
    }
}
