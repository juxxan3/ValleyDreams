using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.UI;

namespace ValleyDreams.Services
{
    /// <summary>
    /// Atomic JSON persistence in the folder SMAPI keeps for this mod (.tmp write + .bak rotation).
    /// Never touches the game save XML.
    /// </summary>
    public sealed class DreamAtomicDataStore
    {
        private static readonly JsonSerializerOptions WriteOptions = new()
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private static readonly JsonSerializerOptions ReadOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;

        public DreamAtomicDataStore(IModHelper helper, IMonitor monitor)
        {
            _helper = helper;
            _monitor = monitor;
            DataDirectory = Path.Combine(Constants.DataPath, ".smapi", "mod-data", helper.ModRegistry.ModID.ToLowerInvariant());
            BringDataFromModFolder(Path.Combine(helper.DirectoryPath, "data"));
        }

        /// <summary>
        /// v1.4.2: the folder that SMAPI keeps for this mod beside the saves of the game. Until then the data were inside the
        /// folder of the mod, and whoever deleted it to install a new version lost ornaments, codes and the undo of a copied farm.
        /// </summary>
        public string DataDirectory { get; }

        /// <summary>
        /// Moves the data of older versions once. The old file stays where it was with another ending: as a spare copy, and so
        /// that it never comes back over newer data.
        /// </summary>
        private void BringDataFromModFolder(string oldFolder)
        {
            const string movedMark = ".moved";
            if (!Directory.Exists(oldFolder))
                return;

            int moved = 0;
            foreach (string oldFile in Directory.GetFiles(oldFolder))
            {
                string name = Path.GetFileName(oldFile);
                if (name.EndsWith(movedMark, StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    string newFile = Path.Combine(DataDirectory, name);
                    if (!File.Exists(newFile))
                    {
                        Directory.CreateDirectory(DataDirectory);
                        File.Copy(oldFile, newFile);
                        moved++;
                    }

                    File.Move(oldFile, oldFile + movedMark, overwrite: true);
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Could not move '{name}' out of the mod folder; it will be tried again next time: {ex.Message}", LogLevel.Warn);
                }
            }

            if (moved > 0)
                _monitor.Log($"[ValleyDreams] Moved {moved} data file(s) to '.smapi/mod-data', where they survive an update of the mod.", LogLevel.Info);
        }

        /// <summary>Save folder name reduced to [A-Za-z0-9_-], or null before a save is loaded.</summary>
        public static string? GetSanitizedSaveFolder()
        {
            string raw = Constants.SaveFolderName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var sb = new StringBuilder();
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
            }

            return sb.Length > 0 ? sb.ToString() : "default";
        }

        public string? GetSaveScopedPath(string prefix, string extension)
        {
            string? save = GetSanitizedSaveFolder();
            if (string.IsNullOrWhiteSpace(save))
                return null;

            return Path.Combine(DataDirectory, $"{prefix}{save}{extension}");
        }

        public bool Exists(string? fullPath)
        {
            return !string.IsNullOrWhiteSpace(fullPath) && (File.Exists(fullPath) || File.Exists(fullPath + ".bak"));
        }

        public bool TryWrite<T>(string fullPath, T value, out string error)
        {
            error = string.Empty;
            string tmpPath = fullPath + ".tmp";
            string bakPath = fullPath + ".bak";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath) ?? DataDirectory);
                string json = JsonSerializer.Serialize(value, WriteOptions);
                File.WriteAllText(tmpPath, json, new UTF8Encoding(false));

                // Verify the temp file round-trips before it replaces anything
                T? verify = JsonSerializer.Deserialize<T>(File.ReadAllText(tmpPath, Encoding.UTF8), ReadOptions);
                if (verify == null)
                    throw new InvalidDataException("Temporary JSON did not round-trip.");

                if (File.Exists(fullPath))
                    File.Replace(tmpPath, fullPath, bakPath, ignoreMetadataErrors: true);
                else
                    File.Move(tmpPath, fullPath);

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                _monitor.Log($"[ValleyDreams] Atomic write failed for '{Path.GetFileName(fullPath)}': {ex.Message}", LogLevel.Error);
                TryDeleteQuietly(tmpPath);
                return false;
            }
        }

        public T? TryRead<T>(string? fullPath) where T : class
        {
            if (string.IsNullOrWhiteSpace(fullPath))
                return null;

            string bakPath = fullPath + ".bak";
            bool primaryFailed = false;

            if (File.Exists(fullPath))
            {
                try
                {
                    T? value = JsonSerializer.Deserialize<T>(File.ReadAllText(fullPath, Encoding.UTF8), ReadOptions);
                    if (value != null)
                        return value;
                    primaryFailed = true;
                }
                catch (Exception ex)
                {
                    primaryFailed = true;
                    _monitor.Log($"[ValleyDreams] Could not read '{Path.GetFileName(fullPath)}', trying backup: {ex.Message}", LogLevel.Warn);
                }
            }

            if (File.Exists(bakPath))
            {
                try
                {
                    T? backupValue = JsonSerializer.Deserialize<T>(File.ReadAllText(bakPath, Encoding.UTF8), ReadOptions);
                    if (backupValue != null)
                    {
                        // v1.3.2 (B6): warn clearly when falling back to .bak so the player knows an older backup was loaded.
                        string fileName = Path.GetFileName(fullPath);
                        _monitor.Log($"[ValleyDreams] Recovered '{fileName}' from .bak backup (primary file {(primaryFailed ? "corrupted" : "missing")}).", LogLevel.Warn);
                        if (Context.IsWorldReady &&
                            (fileName.StartsWith("rollback_", StringComparison.OrdinalIgnoreCase) ||
                             fileName.StartsWith("decor_", StringComparison.OrdinalIgnoreCase) ||
                             fileName.StartsWith("applied_terrain_", StringComparison.OrdinalIgnoreCase)))
                        {
                            DreamNotice.Show(_helper.Translation.Get("data.bak_recovered", new { file = fileName }), HUDMessage.newQuest_type);
                        }
                        return backupValue;
                    }
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Could not read backup '{Path.GetFileName(bakPath)}': {ex.Message}", LogLevel.Warn);
                }
            }

            return null;
        }

        public void Delete(string? fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
                return;

            TryDeleteQuietly(fullPath);
            TryDeleteQuietly(fullPath + ".bak");
            TryDeleteQuietly(fullPath + ".tmp");
        }

        private void TryDeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not delete '{Path.GetFileName(path)}': {ex.Message}", LogLevel.Trace);
            }
        }
    }
}
