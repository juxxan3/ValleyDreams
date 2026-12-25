using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDreams.UI
{
    /// <summary>
    /// v2.0.0: farms come from all over the world. A name with letters that the font of this language does not have used to be
    /// a row of boxes; the game carries the fonts of its other languages, so the name is written with the one that has them.
    /// </summary>
    internal static class DreamLettering
    {
        private const char LastLatinLetter = '\u024F';
        private const int MaxRemembered = 600;

        private static readonly Dictionary<SpriteFont, HashSet<char>> Letters = new();
        private static readonly Dictionary<(SpriteFont Font, string Text), SpriteFont> Chosen = new();
        private static readonly Dictionary<string, SpriteFont?> Loaded = new();
        private static ContentManager? _content;

        /// <summary>The same font, or the one of another language if it has more of the letters of this text.</summary>
        public static SpriteFont For(SpriteFont font, string? text)
        {
            if (string.IsNullOrEmpty(text) || IsLatin(text))
                return font;

            if (Chosen.TryGetValue((font, text), out SpriteFont? known))
                return known;

            if (Chosen.Count >= MaxRemembered)
                Chosen.Clear();

            SpriteFont best = Choose(font, text);
            Chosen[(font, text)] = best;
            return best;
        }

        private static bool IsLatin(string text)
        {
            foreach (char letter in text)
            {
                if (letter > LastLatinLetter)
                    return false;
            }

            return true;
        }

        private static SpriteFont Choose(SpriteFont font, string text)
        {
            int missing = CountMissing(font, text);
            string? sheet = ReferenceEquals(font, Game1.smallFont) ? "SmallFont" : ReferenceEquals(font, Game1.dialogueFont) ? "SpriteFont1" : null;
            if (missing == 0 || sheet == null)
                return font;

            SpriteFont best = font;
            foreach (string language in LanguagesFor(text))
            {
                if (Load($"Fonts/{sheet}.{language}") is not { } other)
                    continue;

                int count = CountMissing(other, text);
                if (count < missing)
                {
                    best = other;
                    missing = count;
                }

                if (missing == 0)
                    break;
            }

            return best;
        }

        /// <summary>The likeliest language goes first, so that the big fonts are only read when they are needed.</summary>
        private static string[] LanguagesFor(string text)
        {
            foreach (char letter in text)
            {
                if (letter is >= '\uAC00' and <= '\uD7A3' or >= '\u1100' and <= '\u11FF' or >= '\u3130' and <= '\u318F')
                    return new[] { "ko-KR", "zh-CN" };
                if (letter is >= '\u3040' and <= '\u30FF')
                    return new[] { "ja-JP", "zh-CN" };
                if (letter is >= '\u0400' and <= '\u04FF')
                    return new[] { "ru-RU" };
            }

            return new[] { "zh-CN", "ja-JP", "ko-KR", "ru-RU" };
        }

        private static int CountMissing(SpriteFont font, string text)
        {
            if (!Letters.TryGetValue(font, out HashSet<char>? letters))
                Letters[font] = letters = new HashSet<char>(font.Characters);

            int missing = 0;
            foreach (char letter in text)
            {
                if (letter >= ' ' && !letters.Contains(letter))
                    missing++;
            }

            return missing;
        }

        private static SpriteFont? Load(string name)
        {
            if (Loaded.TryGetValue(name, out SpriteFont? font))
                return font;

            try
            {
                _content ??= new ContentManager(Game1.content.ServiceProvider, Game1.content.RootDirectory);
                font = _content.Load<SpriteFont>(name);
            }
            catch (Exception)
            {
                // This copy of the game does not carry that font: the name stays as it always was
                font = null;
            }

            Loaded[name] = font;
            return font;
        }
    }
}
