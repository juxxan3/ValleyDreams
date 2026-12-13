using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using StardewModdingAPI;
using StardewValley;

namespace ValleyDreams.Services
{
    /// <summary>
    /// Atomic JSON persistence inside the mod's own data/ folder (.tmp write + .bak rotation).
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
        }

        public string DataDirectory => Path.Combine(_helper.DirectoryPath, "data");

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
                            Game1.addHUDMessage(new HUDMessage(_helper.Translation.Get("data.bak_recovered", new { file = fileName }), HUDMessage.newQuest_type));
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
