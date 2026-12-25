using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.Models;
using ValleyDreams.Watercolor;

namespace ValleyDreams.Services
{
    /// <summary>
    /// v2.0.0: the travel journal: the paintings the player brings back from their dreams. It lives beside the other data of the
    /// mod, never in the save, and nothing of it leaves the computer.
    /// </summary>
    public sealed class DreamJournalService
    {
        public const int MaxCards = 80;
        public const int MaxNoteLength = 90;
        private const int PictureLongSide = 640;
        private const int MaxPicturesInMemory = 10;

        private readonly IMonitor _monitor;
        private readonly DreamAtomicDataStore _dataStore;
        private readonly string _folder;
        private readonly string _file;
        private readonly List<DreamPostcard> _cards = new();
        private readonly Dictionary<string, Texture2D?> _pictures = new();
        private readonly Dictionary<(string Id, int Width), Texture2D?> _miniatures = new();
        private readonly List<string> _recentPictures = new();
        private readonly List<(DreamPostcard Card, Task Saving)> _pending = new();

        public DreamJournalService(IMonitor monitor, DreamAtomicDataStore dataStore)
        {
            _monitor = monitor;
            _dataStore = dataStore;
            _folder = Path.Combine(dataStore.DataDirectory, "journal");
            _file = Path.Combine(_folder, "journal.json");
            Load();
        }

        /// <summary>A page has been torn out: whatever was made with its painting goes too.</summary>
        public event Action<DreamPostcard>? Torn;

        /// <summary>From the first dream to the last one.</summary>
        public IReadOnlyList<DreamPostcard> Cards => _cards;

        public bool IsFull => _cards.Count >= MaxCards;

        public DreamPostcard? Find(string? id)
        {
            return string.IsNullOrEmpty(id) ? null : _cards.Find(card => card.Id == id);
        }

        public bool HasCardOf(string? dreamCode)
        {
            return !string.IsNullOrWhiteSpace(dreamCode) &&
                   _cards.Exists(card => string.Equals(card.DreamCode, dreamCode, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The last painting of that farm, if there is any.</summary>
        public DreamPostcard? LastCardOf(string? dreamCode)
        {
            return string.IsNullOrWhiteSpace(dreamCode)
                ? null
                : _cards.FindLast(card => string.Equals(card.DreamCode, dreamCode, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A postcard of that farm, dated today and without a picture yet.</summary>
        internal DreamPostcard Draft(DreamFarmSnapshot farm, PaintTechnique technique, bool isPaintedByHand)
        {
            string? author = !string.IsNullOrWhiteSpace(farm.HostSign?.AuthorDisplay) ? farm.HostSign.AuthorDisplay : farm.AuthorName;
            string code = !string.IsNullOrWhiteSpace(farm.DreamCode) ? farm.DreamCode : farm.Id ?? string.Empty;
            return Draft(farm.FarmName, author, code, farm.Season, technique, isPaintedByHand);
        }

        /// <summary>A postcard of the place of the valley where the player has set up the easel.</summary>
        internal DreamPostcard DraftHere(PaintTechnique technique)
        {
            GameLocation here = Game1.currentLocation;
            string? place = here.GetDisplayName() ?? here.GetParentLocation()?.GetDisplayName() ?? Game1.getFarm()?.GetDisplayName();
            return Draft(place, Game1.player.displayName, string.Empty, Game1.GetSeasonKeyForLocation(here), technique, isPaintedByHand: true);
        }

        private DreamPostcard Draft(string? name, string? author, string code, string? season, PaintTechnique technique, bool isPaintedByHand)
        {
            return new DreamPostcard
            {
                Id = $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{_cards.Count + _pending.Count:000}",
                DreamCode = code,
                FarmName = name?.Trim() ?? string.Empty,
                AuthorName = author?.Trim() ?? string.Empty,
                FarmSeason = season ?? "spring",
                VisitSeason = Game1.currentSeason ?? "spring",
                VisitDay = Game1.dayOfMonth,
                VisitYear = Game1.year,
                Technique = technique.ToString(),
                IsPaintedByHand = isPaintedByHand,
                MadeAtUtc = DateTime.UtcNow.ToString("O")
            };
        }

        /// <summary>Puts the painting in the journal. The file is written in the background and noted down when it is safe.</summary>
        internal bool Keep(DreamPostcard card, Painting painting)
        {
            if (IsFull)
                return false;

            Color[] pixels = painting.ToPicture(PictureLongSide, out int width, out int height);
            var picture = new Texture2D(Game1.graphics.GraphicsDevice, width, height);
            picture.SetData(pixels);
            Remember(card.Id, picture);
            _cards.Add(card);

            string path = PicturePath(card);
            string folder = _folder;
            _pending.Add((card, Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                PngWriter.Save(path, pixels, width, height);
            })));
            return true;
        }

        /// <summary>Call it every tick: it notes down the postcards whose picture has just been saved.</summary>
        public void Pump()
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                (DreamPostcard card, Task saving) = _pending[i];
                if (!saving.IsCompleted)
                    continue;

                _pending.RemoveAt(i);
                if (saving.IsCompletedSuccessfully)
                {
                    Save();
                    continue;
                }

                _cards.Remove(card);
                _monitor.Log($"[ValleyDreams] The postcard of '{card.FarmName}' could not be saved: {saving.Exception?.GetBaseException().Message}", LogLevel.Warn);
            }
        }

        public Texture2D? GetPicture(DreamPostcard card)
        {
            if (_pictures.TryGetValue(card.Id, out Texture2D? picture) && picture is not { IsDisposed: true })
            {
                Refresh(card.Id);
                return picture;
            }

            picture = null;
            try
            {
                string path = PicturePath(card);
                if (File.Exists(path))
                {
                    using FileStream stream = File.OpenRead(path);
                    picture = Texture2D.FromStream(Game1.graphics.GraphicsDevice, stream);
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] The picture of the postcard '{card.Id}' could not be read: {ex.Message}", LogLevel.Trace);
            }

            Remember(card.Id, picture);
            return picture;
        }

        /// <summary>The painting made small, that many dots wide.</summary>
        public Texture2D? GetMiniature(DreamPostcard card, int width)
        {
            if (_miniatures.TryGetValue((card.Id, width), out Texture2D? small) && small is not { IsDisposed: true })
                return small;

            small = null;
            if (GetPicture(card) is { } picture)
            {
                int height = Math.Max(1, (int)MathF.Round(width * picture.Height / (float)picture.Width));
                var pixels = new Color[picture.Width * picture.Height];
                picture.GetData(pixels);
                small = new Texture2D(Game1.graphics.GraphicsDevice, width, height);
                small.SetData(Miniature.Shrink(pixels, picture.Width, picture.Height, width, height));
            }

            _miniatures[(card.Id, width)] = small;
            return small;
        }

        public void WriteNote(DreamPostcard card, string note)
        {
            note = note.Trim();
            if (note.Length > MaxNoteLength)
                note = note[..MaxNoteLength];
            if (note == card.Note)
                return;

            card.Note = note;
            Save();
        }

        /// <summary>The player tore the page out: the postcard and its picture are gone for good.</summary>
        public void TearOut(DreamPostcard card)
        {
            if (!_cards.Remove(card))
                return;

            Save();
            Torn?.Invoke(card);
            if (_pictures.Remove(card.Id, out Texture2D? picture))
                picture?.Dispose();
            _recentPictures.Remove(card.Id);
            try
            {
                File.Delete(PicturePath(card));
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] The picture of a torn page stays on the disk: {ex.Message}", LogLevel.Trace);
            }
        }

        public void ForgetPictures()
        {
            foreach (Texture2D? picture in _pictures.Values)
                picture?.Dispose();
            _pictures.Clear();
            _recentPictures.Clear();
            foreach (Texture2D? miniature in _miniatures.Values)
                miniature?.Dispose();
            _miniatures.Clear();
        }

        private string PicturePath(DreamPostcard card)
        {
            // The name comes from a file that somebody may have edited: only its last part counts
            return Path.Combine(_folder, Path.GetFileName(card.Id) + ".png");
        }

        private void Remember(string id, Texture2D? picture)
        {
            _pictures[id] = picture;
            Refresh(id);
            while (_recentPictures.Count > MaxPicturesInMemory)
            {
                string oldest = _recentPictures[0];
                _recentPictures.RemoveAt(0);
                if (_pictures.Remove(oldest, out Texture2D? old))
                    old?.Dispose();
            }
        }

        private void Refresh(string id)
        {
            _recentPictures.Remove(id);
            _recentPictures.Add(id);
        }

        private void Load()
        {
            try
            {
                if (_dataStore.Exists(_file) && _dataStore.TryRead<DreamJournalFile>(_file) is { Cards: { } cards })
                {
                    foreach (DreamPostcard card in cards)
                    {
                        if (card != null && !string.IsNullOrWhiteSpace(card.Id) && Find(card.Id) == null)
                            _cards.Add(card);
                    }
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] The travel journal could not be opened: {ex.Message}", LogLevel.Warn);
            }
        }

        private void Save()
        {
            var file = new DreamJournalFile();
            foreach (DreamPostcard card in _cards)
            {
                if (!_pending.Exists(waiting => ReferenceEquals(waiting.Card, card)))
                    file.Cards.Add(card);
            }

            if (!_dataStore.TryWrite(_file, file, out string error))
                _monitor.Log($"[ValleyDreams] The travel journal could not be saved: {error}", LogLevel.Warn);
        }
    }
}
