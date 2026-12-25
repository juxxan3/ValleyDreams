using System;
using StardewValley;

namespace ValleyDreams.Services
{
    /// <summary>
    /// The clipboard of the device, looked for by its name. A phone may not have that piece of the game, and SMAPI does not
    /// load a mod that mentions a piece that is not there: this way only copying would say no.
    /// </summary>
    internal static class DeviceClipboard
    {
        private static readonly Type? Source = typeof(Game1).Assembly.GetType("StardewValley.DesktopClipboard");

        /// <summary>Puts a text on the clipboard. False when there is none or it does not take it.</summary>
        internal static bool SetText(string text) =>
            Source?.GetMethod("SetText", new[] { typeof(string) })?.Invoke(null, new object[] { text }) is true;
    }
}
