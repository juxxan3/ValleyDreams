using System;
using StardewModdingAPI;

namespace ValleyDreams.Config
{
    public sealed class DreamConfig
    {
        public const string DefaultEndpointUrl = "https://still-surf-42c3.juxxan1.workers.dev";

        /// <summary>Beside F6 (blueprint) and F7 (ornaments). F8 belongs to Valley Architect.</summary>
        public const SButton DefaultExportHotkey = SButton.F5;

        public SButton ExportHotkey { get; set; } = DefaultExportHotkey;

        /// <summary>v1.4.2: whether the old F8 was already moved out of the way of Valley Architect. Nobody has to touch this.</summary>
        public bool ExportHotkeyReviewed { get; set; } = false;

        public SButton FreeDecorHotkey { get; set; } = SButton.F7;

        /// <summary>v2.0.0: opens the dream journal from anywhere. It is also in the album, so no key is taken by default.</summary>
        public SButton JournalHotkey { get; set; } = SButton.None;

        public string FreeDecorEconomyMode { get; set; } = "Creative";

        public int MaxFreeDecorPerLocation { get; set; } = 250;

        public bool PauseTimeDuringTour { get; set; } = true;

        public bool ShowBusStopBeacon { get; set; } = true;

        public const int DefaultBusStopPostTileX = 26;

        public const int DefaultBusStopPostTileY = 22;

        public int BusStopPostTileX { get; set; } = DefaultBusStopPostTileX;

        public int BusStopPostTileY { get; set; } = DefaultBusStopPostTileY;

        public bool TourWalkSpeedBoost { get; set; } = true;

        public bool EnableOnlineSubmission { get; set; } = true;

        public string SubmissionEndpointUrl { get; set; } = DefaultEndpointUrl;

        public int CloudCacheMaxEntries { get; set; } = 30;

        /// <summary>Safe Farm Copy is free by default; when true, the estimated gold cost is charged on apply.</summary>
        public bool CopyUseGoldCost { get; set; } = false;

        /// <summary>Default creator permission written into exported cards (AllowFarmCopy).</summary>
        public bool DefaultAllowFarmCopy { get; set; } = true;

        /// <summary>Ghost Blueprint (v1.3.0 Part 2): show / hide the active blueprint overlay.</summary>
        public SButton ToggleBlueprintKey { get; set; } = SButton.F6;

        /// <summary>Default overlay opacity for newly activated blueprints (0.25 to 0.85).</summary>
        public float BlueprintOpacity { get; set; } = 0.55f;

        /// <summary>Show the compact touch-friendly blueprint bar on the HUD.</summary>
        public bool ShowBlueprintHudBar { get; set; } = true;

        public const string EntranceFirstTime = "FirstTime";
        public const string EntranceAlways = "Always";
        public const string EntranceShort = "Short";
        public const string EntranceOff = "Off";

        /// <summary>v2.0.0: how one falls asleep to visit a farm: the whole painting the first time each farm is visited and a
        /// short one afterwards, always whole, always short, or straight in as before.</summary>
        public string DreamEntrance { get; set; } = EntranceFirstTime;
    }

    public interface IGenericModConfigMenuApi
    {
        void Register(IManifest mod, Action reset, Action save, bool titleScreenOnly = false);

        void AddSectionTitle(IManifest mod, Func<string> text, Func<string>? tooltip = null);

        void AddKeybind(
            IManifest mod,
            Func<SButton> getValue,
            Action<SButton> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            string? fieldId = null);

        void AddBoolOption(
            IManifest mod,
            Func<bool> getValue,
            Action<bool> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            string? fieldId = null);

        void AddNumberOption(
            IManifest mod,
            Func<int> getValue,
            Action<int> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            int? min = null,
            int? max = null,
            int? interval = null,
            Func<int, string>? formatValue = null,
            string? fieldId = null);

        void AddNumberOption(
            IManifest mod,
            Func<float> getValue,
            Action<float> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            float? min = null,
            float? max = null,
            float? interval = null,
            Func<float, string>? formatValue = null,
            string? fieldId = null);

        void AddTextOption(
            IManifest mod,
            Func<string> getValue,
            Action<string> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            string[]? allowedValues = null,
            Func<string, string>? formatAllowedValue = null,
            string? fieldId = null);
    }
}
