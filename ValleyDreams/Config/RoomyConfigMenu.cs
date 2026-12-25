using System;
using StardewModdingAPI;
using StardewValley;

namespace ValleyDreams.Config
{
    /// <summary>
    /// Hands the options over to Generic Mod Config Menu with the names that are too long broken in two lines,
    /// because the menu would draw them under the checkbox. It makes the row taller by itself.
    /// </summary>
    internal sealed class RoomyConfigMenu : IGenericModConfigMenuApi
    {
        private readonly IGenericModConfigMenuApi _menu;

        private RoomyConfigMenu(IGenericModConfigMenuApi menu) => _menu = menu;

        public static IGenericModConfigMenuApi? Around(IGenericModConfigMenuApi? menu) =>
            menu is null ? null : new RoomyConfigMenu(menu);

        public void Register(IManifest mod, Action reset, Action save, bool titleScreenOnly = false) =>
            _menu.Register(mod, reset, save, titleScreenOnly);

        public void AddSectionTitle(IManifest mod, Func<string> text, Func<string>? tooltip = null) =>
            _menu.AddSectionTitle(mod, text, tooltip);

        public void AddKeybind(
            IManifest mod,
            Func<SButton> getValue,
            Action<SButton> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            string? fieldId = null) =>
            _menu.AddKeybind(mod, getValue, setValue, Fit(name), tooltip, fieldId);

        public void AddBoolOption(
            IManifest mod,
            Func<bool> getValue,
            Action<bool> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            string? fieldId = null) =>
            _menu.AddBoolOption(mod, getValue, setValue, Fit(name), tooltip, fieldId);

        public void AddNumberOption(
            IManifest mod,
            Func<int> getValue,
            Action<int> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            int? min = null,
            int? max = null,
            int? interval = null,
            Func<int, string>? formatValue = null,
            string? fieldId = null) =>
            _menu.AddNumberOption(mod, getValue, setValue, Fit(name), tooltip, min, max, interval, formatValue, fieldId);

        public void AddNumberOption(
            IManifest mod,
            Func<float> getValue,
            Action<float> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            float? min = null,
            float? max = null,
            float? interval = null,
            Func<float, string>? formatValue = null,
            string? fieldId = null) =>
            _menu.AddNumberOption(mod, getValue, setValue, Fit(name), tooltip, min, max, interval, formatValue, fieldId);

        public void AddTextOption(
            IManifest mod,
            Func<string> getValue,
            Action<string> setValue,
            Func<string> name,
            Func<string>? tooltip = null,
            string[]? allowedValues = null,
            Func<string, string>? formatAllowedValue = null,
            string? fieldId = null) =>
            _menu.AddTextOption(mod, getValue, setValue, Fit(name), tooltip, allowedValues, formatAllowedValue, fieldId);

        /// <summary>The menu puts its controls in the middle of a table that is 1200 pixels wide at most.</summary>
        private static Func<string> Fit(Func<string> name) => () =>
        {
            string text = name();
            int room = Math.Min(1200, Game1.uiViewport.Width - 200) / 2 - 20;
            return Game1.dialogueFont.MeasureString(text).X <= room
                ? text
                : Game1.parseText(text, Game1.dialogueFont, room).TrimEnd();
        };
    }
}
