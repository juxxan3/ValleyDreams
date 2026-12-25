using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.Config;
using ValleyDreams.Models;
using ValleyDreams.UI;

namespace ValleyDreams.Services
{
    public sealed class CloudFetchResult
    {
        public bool Success { get; init; }
        public bool NotFound { get; init; }
        public bool OfflineDisabled { get; init; }
        public string DreamCode { get; init; } = string.Empty;
        public DreamCatalogEntry? Entry { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class CloudCatalogFetchResult
    {
        public bool Success { get; init; }
        public bool OfflineDisabled { get; init; }
        public int TotalApproved { get; init; }
        public int NewlyAddedStubs { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class CommunityActionResult
    {
        public bool Success { get; init; }
        public bool OfflineDisabled { get; init; }
        public bool SelfVoteBlocked { get; init; }
        public bool WeeklyLimitReached { get; init; }
        public string DreamCode { get; init; } = string.Empty;
        public DreamCommunityMeta? Meta { get; init; }
        public int? RemainingWeeklyVotes { get; init; }
        public int? MaxWeeklyVotes { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class DreamSubmissionClient
    {
        private const int CooldownSeconds = 10;
        private const int TargetMaxUploadBytes = 700_000;
        private const int MinAllowedPreviewBase64Chars = 12_000;
        private const int MaxPreviewRawBytes = 375_000;
        private const int MaxPreviewBase64Chars = 500_000;
        private const int MaxDownloadResponseBytes = 2_097_152;
        private const ulong ScreenshotWaitTimeoutTicks = 450;
        private const string PngBase64Signature = "iVBORw0KGgo";

        private static readonly HttpClient SharedHttp = new()
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        private static readonly JsonSerializerOptions UploadJsonOptions = new()
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly DreamCatalogService _catalog;
        private readonly DreamFarmExporter _exporter;
        private Func<string?>? _getActiveTourDreamCode;

        private readonly object _stateLock = new();
        private readonly object _lastSuccessLock = new();
        private readonly ConcurrentQueue<(string Message, int HudType)> _pendingToasts = new();
        private readonly ConcurrentQueue<Action> _pendingMainThreadActions = new();
        private readonly HashSet<string> _reportedCodesThisSession = new(StringComparer.OrdinalIgnoreCase);
        // v1.3.2 (M12): prevents double-click duplicate POSTs on heart/vote/kudos until callback completes
        private readonly HashSet<string> _inFlightReactions = new(StringComparer.OrdinalIgnoreCase);

        private PendingUploadWait? _pendingUploadWait;
        private bool _isSubmitting;
        private bool _isFetchingDream;
        private bool _isFetchingCatalog;
        private string _fetchingDreamCode = string.Empty;
        private string _lastStatusMessage = string.Empty;
        private bool _lastStatusSuccess;
        private string _lastReceiptId = string.Empty;
        private DateTime _lastSuccessUtc = DateTime.MinValue;

        private sealed class PendingUploadWait
        {
            public string BaseUrl { get; init; } = string.Empty;
            public string OutputFolder { get; init; } = string.Empty;
            public string DreamCode { get; init; } = string.Empty;
            public string EditToken { get; init; } = string.Empty;
            public string ZipDisplay { get; init; } = string.Empty;
            public bool ExpectPreview { get; init; }
            public ScreenshotCaptureState? ScreenshotState { get; init; }
            public ulong StartTick { get; init; }
        }

        public bool IsSubmitting
        {
            get { lock (_stateLock) return _isSubmitting; }
        }

        public bool IsFetchingDream
        {
            get { lock (_stateLock) return _isFetchingDream; }
        }

        public string FetchingDreamCode
        {
            get { lock (_stateLock) return _fetchingDreamCode; }
        }

        public bool IsFetchingCatalog
        {
            get { lock (_stateLock) return _isFetchingCatalog; }
        }

        public string LastStatusMessage
        {
            get { lock (_stateLock) return _lastStatusMessage; }
        }

        public bool LastStatusSuccess
        {
            get { lock (_stateLock) return _lastStatusSuccess; }
        }

        public string LastReceiptId
        {
            get { lock (_stateLock) return _lastReceiptId; }
        }

        public bool IsCloudOnlineEnabled => TryGetValidBaseUrl(out _);

        private readonly string _clientVersion;

        public DreamSubmissionClient(
            IModHelper helper,
            IMonitor monitor,
            Func<DreamConfig> getConfig,
            DreamCatalogService catalog,
            DreamFarmExporter exporter)
        {
            _helper = helper;
            _monitor = monitor;
            _getConfig = getConfig;
            _catalog = catalog;
            _exporter = exporter;
            _clientVersion = helper.ModRegistry.Get(helper.ModRegistry.ModID)?.Manifest.Version.ToString() ?? "unknown";

            if (DateTime.TryParse(
                    _catalog.Prefs.LastSubmittedAtUtc,
                    null,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                    out DateTime parsed))
            {
                lock (_lastSuccessLock)
                    _lastSuccessUtc = parsed;
            }
        }

        public bool IsReactionInFlight(string? dreamCode, string actionName)
        {
            if (string.IsNullOrWhiteSpace(dreamCode) || string.IsNullOrWhiteSpace(actionName))
                return false;

            string key = $"{DreamCardProfile.NormalizeDreamCode(dreamCode)}|{actionName}";
            lock (_stateLock)
                return _inFlightReactions.Contains(key);
        }

        public void SetActiveTourCodeProvider(Func<string?> provider)
        {
            _getActiveTourDreamCode = provider;
        }

        public bool HasReportedInSession(string? dreamCode)
        {
            if (string.IsNullOrWhiteSpace(dreamCode))
                return false;

            string norm = DreamCardProfile.NormalizeDreamCode(dreamCode);
            lock (_stateLock)
                return _reportedCodesThisSession.Contains(norm);
        }

        public void ProcessPendingToasts()
        {
            // Run queued main-thread callbacks (e.g. caching downloaded dreams, opening UI, starting tours)
            while (_pendingMainThreadActions.TryDequeue(out Action? action))
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Main-thread cloud callback error: {ex.Message}", LogLevel.Warn);
                }
            }

            // Wait non-blockingly up to ~6 seconds for async screenshot capture before compressing PNG on main thread & posting
            if (_pendingUploadWait != null)
            {
                PendingUploadWait pending = _pendingUploadWait;
                string previewPath = Path.Combine(pending.OutputFolder, "preview.png");
                bool captureDone = pending.ScreenshotState?.Completed == true;
                bool fileReady = TryVerifyReadablePng(previewPath);
                bool timedOut = ModEntry.CurrentTick - pending.StartTick >= ScreenshotWaitTimeoutTicks;
                bool ready = !pending.ExpectPreview || fileReady || captureDone || timedOut;

                if (ready)
                {
                    if (timedOut && !fileReady)
                        _monitor.Log($"[ValleyDreams] Screenshot wait timed out after {ScreenshotWaitTimeoutTicks} ticks for {pending.DreamCode}; proceeding with upload.", LogLevel.Warn);

                    _pendingUploadWait = null;
                    DispatchPreparedUploadOnMainThread(pending);
                }
            }

            if (!Context.IsWorldReady)
                return;

            while (_pendingToasts.TryDequeue(out var toast))
            {
                DreamNotice.Show(toast.Message, toast.HudType);
            }
        }

        public bool TryCopyDreamCodeToClipboard(string dreamCode)
        {
            if (string.IsNullOrWhiteSpace(dreamCode))
                return false;

            try
            {
                return DeviceClipboard.SetText(dreamCode);
            }
            catch
            {
                return false;
            }
        }

        public void SubmitCurrentFarm(
            string authorName,
            string welcomeMessage,
            string dreamCode,
            string cardThemeId,
            string cardStampId,
            List<string> cardTags,
            string? musicTrackId = null,
            string? hostArchetype = null,
            string? hostTourLine = null)
        {
            lock (_stateLock)
            {
                if (_isSubmitting)
                    return;

                _isSubmitting = true;
            }

            string normalizedCode;
            if (_catalog.HasActiveBoundDreamForCurrentSave(out string boundCode))
            {
                // Strict 1-farm-per-save: always update the save's bound Dream Code
                normalizedCode = boundCode;
            }
            else
            {
                string candidateCode = DreamCardProfile.LooksLikeDreamCode(dreamCode)
                    ? DreamCardProfile.NormalizeDreamCode(dreamCode)
                    : _catalog.EnsureMyDreamCode();
                normalizedCode = _catalog.BindDreamCodeToCurrentSave(candidateCode);
            }

            // Guarantee an EditToken is created and persisted in player_prefs.json BEFORE export/upload
            string resolvedFarmName = DreamFarmExporter.ResolveCurrentFarmName();
            string resolvedAuthor = string.IsNullOrWhiteSpace(authorName) ? (Game1.player?.Name ?? "Farmer") : authorName.Trim();
            OwnedDreamRecord ensuredRecord = _catalog.EnsureOwnedEditToken(normalizedCode, resolvedFarmName, resolvedAuthor);

            DreamExportResult exportResult = _exporter.ExportCurrentFarm(
                customMessage: welcomeMessage,
                customAuthor: authorName,
                dreamCode: normalizedCode,
                cardThemeId: cardThemeId,
                cardStampId: cardStampId,
                cardTags: cardTags,
                musicTrackId: musicTrackId,
                hostArchetype: hostArchetype,
                hostTourLine: hostTourLine,
                suppressHudToast: true);

            if (!exportResult.Success)
            {
                SetCompleted(false, exportResult.ErrorMessage ?? _helper.Translation.Get("export.failed").ToString(), string.Empty);
                return;
            }

            string zipDisplay = Path.Combine("Exports", Path.GetFileName(exportResult.ZipFilePath));

            if (!TryGetValidBaseUrl(out string baseUrl))
            {
                FinishLocalMode(normalizedCode, zipDisplay);
                return;
            }

            DateTime lastSuccessUtc;
            lock (_lastSuccessLock)
                lastSuccessUtc = _lastSuccessUtc;

            double elapsedSec = (DateTime.UtcNow - lastSuccessUtc).TotalSeconds;
            if (elapsedSec < CooldownSeconds)
            {
                int remaining = Math.Max(1, (int)Math.Ceiling(CooldownSeconds - elapsedSec));
                TryCopyDreamCodeToClipboard(normalizedCode);
                string coolMsg = _helper.Translation.Get("submit.cooldown", new { seconds = remaining, zip = zipDisplay });
                SetCompleted(true, coolMsg, normalizedCode);
                EnqueueToast(coolMsg, HUDMessage.newQuest_type);
                return;
            }

            string editToken = !string.IsNullOrWhiteSpace(exportResult.EditToken)
                ? exportResult.EditToken
                : ensuredRecord.EditToken;

            var pending = new PendingUploadWait
            {
                BaseUrl = baseUrl,
                OutputFolder = exportResult.OutputFolder,
                DreamCode = normalizedCode,
                EditToken = editToken,
                ZipDisplay = zipDisplay,
                ExpectPreview = exportResult.IncludesScreenshot,
                ScreenshotState = exportResult.ScreenshotState,
                StartTick = ModEntry.CurrentTick
            };

            string previewPath = Path.Combine(pending.OutputFolder, "preview.png");
            bool immediateReady = !pending.ExpectPreview ||
                                  TryVerifyReadablePng(previewPath) ||
                                  (pending.ScreenshotState?.Completed == true);

            if (immediateReady)
            {
                DispatchPreparedUploadOnMainThread(pending);
            }
            else
            {
                _pendingUploadWait = pending;
            }
        }

        private void DispatchPreparedUploadOnMainThread(PendingUploadWait pending)
        {
            // v1.3.1 (M10): a locked/deleted dream.json (OneDrive, antivirus) or a preview failure must never leave
            // _isSubmitting stuck at true until the game restarts.
            try
            {
                DispatchPreparedUploadCore(pending);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not prepare the online upload for {pending.DreamCode}: {ex}", LogLevel.Error);
                string msg = _helper.Translation.Get("submit.prepare_failed", new { zip = pending.ZipDisplay });
                SetCompleted(false, msg, string.Empty);
                EnqueueToast(msg, HUDMessage.error_type);
            }
        }

        private void DispatchPreparedUploadCore(PendingUploadWait pending)
        {
            string dreamJsonPath = Path.Combine(pending.OutputFolder, "dream.json");
            string minifiedSnapshotJson = BuildMinifiedSnapshotJson(dreamJsonPath);
            int snapshotBytes = Encoding.UTF8.GetByteCount(minifiedSnapshotJson);
            int maxAllowedPreviewB64 = Math.Min(MaxPreviewBase64Chars, TargetMaxUploadBytes - snapshotBytes - 4096);

            string previewPath = Path.Combine(pending.OutputFolder, "preview.png");
            string previewBase64 = PreparePreviewBase64OnMainThread(previewPath, maxAllowedPreviewB64, out bool omittedTooLarge);

            if (omittedTooLarge)
            {
                string warnMsg = _helper.Translation.Get("submit.preview_omitted");
                EnqueueToast(warnMsg, HUDMessage.newQuest_type);
                _monitor.Log($"[ValleyDreams] Preview PNG omitted to avoid HTTP 413 (snapshotBytes={snapshotBytes} B, previewBudget={maxAllowedPreviewB64} chars).", LogLevel.Warn);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await ExecuteOnlineUploadAsync(
                        pending.BaseUrl,
                        minifiedSnapshotJson,
                        pending.DreamCode,
                        pending.EditToken,
                        previewBase64,
                        pending.ZipDisplay).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Online submission fallback to local .zip: {ex.Message}", LogLevel.Warn);
                    FinishLocalMode(pending.DreamCode, pending.ZipDisplay);
                }
            });
        }

        private string BuildMinifiedSnapshotJson(string dreamJsonPath)
        {
            string rawSnapshotJson = File.ReadAllText(dreamJsonPath, Encoding.UTF8);
            try
            {
                DreamFarmSnapshot? parsed = JsonSerializer.Deserialize<DreamFarmSnapshot>(rawSnapshotJson, JsonOptions);
                if (parsed != null)
                    return JsonSerializer.Serialize(parsed, UploadJsonOptions);
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Snapshot re-serialization fallback to raw minification: {ex.Message}", LogLevel.Trace);
            }

            using JsonDocument doc = JsonDocument.Parse(rawSnapshotJson);
            return JsonSerializer.Serialize(doc.RootElement, UploadJsonOptions);
        }

        private string PreparePreviewBase64OnMainThread(string previewPath, int maxAllowedPreviewB64, out bool omittedTooLarge)
        {
            omittedTooLarge = false;
            if (string.IsNullOrWhiteSpace(previewPath) || !File.Exists(previewPath))
                return string.Empty;

            if (maxAllowedPreviewB64 < MinAllowedPreviewBase64Chars)
            {
                omittedTooLarge = true;
                return string.Empty;
            }

            try
            {
                byte[] rawBytes = File.ReadAllBytes(previewPath);
                if (!DreamCatalogService.HasPngMagicHeader(rawBytes))
                    return string.Empty;

                if (rawBytes.Length <= MaxPreviewRawBytes)
                {
                    string b64 = Convert.ToBase64String(rawBytes);
                    if (b64.Length <= maxAllowedPreviewB64)
                        return b64;
                }

                // Progressively downscale on main thread via MonoGame Texture2D to fit dynamic upload budget
                int[] targetWidths = { 420, 340, 280, 220, 180, 140 };
                foreach (int maxWidth in targetWidths)
                {
                    byte[]? resizedBytes = ResizePngBytesOnMainThread(rawBytes, maxWidth);
                    if (resizedBytes != null &&
                        DreamCatalogService.HasPngMagicHeader(resizedBytes) &&
                        resizedBytes.Length <= MaxPreviewRawBytes)
                    {
                        string b64 = Convert.ToBase64String(resizedBytes);
                        if (b64.Length <= maxAllowedPreviewB64)
                        {
                            _monitor.Log($"[ValleyDreams] Downscaled cloud preview.png from {rawBytes.Length} B to {resizedBytes.Length} B (maxWidth={maxWidth}px, b64={b64.Length}/{maxAllowedPreviewB64} chars).", LogLevel.Debug);
                            return b64;
                        }
                    }
                }

                omittedTooLarge = true;
                return string.Empty;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not prepare preview.png for cloud upload: {ex.Message}", LogLevel.Warn);
                return string.Empty;
            }
        }

        private static byte[]? ResizePngBytesOnMainThread(byte[] sourcePngBytes, int maxWidth)
        {
            GraphicsDevice? device = Game1.graphics?.GraphicsDevice;
            if (device == null)
                return null;

            using var inStream = new MemoryStream(sourcePngBytes, writable: false);
            using Texture2D srcTex = Texture2D.FromStream(device, inStream);

            int srcW = srcTex.Width;
            int srcH = srcTex.Height;
            if (srcW <= 0 || srcH <= 0)
                return null;

            int dstW = Math.Min(srcW, maxWidth);
            int dstH = Math.Max(1, (int)Math.Round(srcH * (dstW / (double)srcW)));

            var srcPixels = new Color[srcW * srcH];
            srcTex.GetData(srcPixels);

            var dstPixels = new Color[dstW * dstH];
            double scaleX = srcW / (double)dstW;
            double scaleY = srcH / (double)dstH;

            for (int y = 0; y < dstH; y++)
            {
                int sy0 = Math.Clamp((int)(y * scaleY), 0, srcH - 1);
                int sy1 = Math.Clamp((int)((y + 1) * scaleY), sy0 + 1, srcH);

                for (int x = 0; x < dstW; x++)
                {
                    int sx0 = Math.Clamp((int)(x * scaleX), 0, srcW - 1);
                    int sx1 = Math.Clamp((int)((x + 1) * scaleX), sx0 + 1, srcW);

                    long sumR = 0, sumG = 0, sumB = 0, sumA = 0;
                    int count = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                    {
                        int rowOffset = sy * srcW;
                        for (int sx = sx0; sx < sx1; sx++)
                        {
                            Color c = srcPixels[rowOffset + sx];
                            sumR += c.R;
                            sumG += c.G;
                            sumB += c.B;
                            sumA += c.A;
                            count++;
                        }
                    }

                    if (count > 0)
                    {
                        dstPixels[y * dstW + x] = new Color(
                            (byte)(sumR / count),
                            (byte)(sumG / count),
                            (byte)(sumB / count),
                            (byte)(sumA / count));
                    }
                }
            }

            using var dstTex = new Texture2D(device, dstW, dstH);
            dstTex.SetData(dstPixels);
            using var outStream = new MemoryStream();
            dstTex.SaveAsPng(outStream, dstW, dstH);
            return outStream.ToArray();
        }

        private async Task ExecuteOnlineUploadAsync(
            string baseUrl,
            string minifiedSnapshotJson,
            string dreamCode,
            string editToken,
            string previewBase64,
            string zipDisplay)
        {
            using JsonDocument snapDoc = JsonDocument.Parse(minifiedSnapshotJson);

            string submitUrl = baseUrl.EndsWith("/submit", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : $"{baseUrl}/submit";

            var payload = new
            {
                schemaVersion = "1.0",
                dreamCode,
                snapshot = snapDoc.RootElement,
                previewPngBase64 = previewBase64
            };

            string bodyJson = JsonSerializer.Serialize(payload, UploadJsonOptions);
            using var request = new HttpRequestMessage(HttpMethod.Post, submitUrl)
            {
                Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-ValleyDreams-Version", _clientVersion);
            if (!string.IsNullOrWhiteSpace(editToken))
                request.Headers.Add("X-Edit-Token", editToken);

            using HttpResponseMessage response = await SharedHttp.SendAsync(request).ConfigureAwait(false);
            int statusCode = (int)response.StatusCode;
            string responseBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (statusCode == (int)HttpStatusCode.Forbidden)
            {
                string err403 = _helper.Translation.Get("submit.error_403");
                SetCompleted(false, err403, string.Empty);
                EnqueueToast(err403, HUDMessage.error_type);
                _monitor.Log($"[ValleyDreams] Cloud submit HTTP 403 for {dreamCode}: ownership token mismatch.", LogLevel.Warn);
                return;
            }

            if (statusCode == (int)HttpStatusCode.RequestEntityTooLarge)
            {
                string err413 = _helper.Translation.Get("submit.error_413");
                SetCompleted(false, err413, string.Empty);
                EnqueueToast(err413, HUDMessage.error_type);
                _monitor.Log($"[ValleyDreams] Cloud submit HTTP 413 for {dreamCode}: payload too large ({bodyJson.Length} chars).", LogLevel.Warn);
                return;
            }

            if (statusCode == 429)
            {
                string err429 = _helper.Translation.Get("submit.error_429");
                SetCompleted(false, err429, string.Empty);
                EnqueueToast(err429, HUDMessage.error_type);
                _monitor.Log($"[ValleyDreams] Cloud submit HTTP 429 for {dreamCode}: rate limited.", LogLevel.Warn);
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                _monitor.Log($"[ValleyDreams] Cloud submit returned HTTP {statusCode}; falling back to local .zip.", LogLevel.Warn);
                FinishLocalMode(dreamCode, zipDisplay);
                return;
            }

            bool wasUpdated = ExtractBoolProperty(responseBody, "updated");
            string receiptId = ExtractStringProperty(responseBody, "receiptId") ?? dreamCode;

            lock (_lastSuccessLock)
                _lastSuccessUtc = DateTime.UtcNow;
            _pendingMainThreadActions.Enqueue(() => _catalog.MarkSubmittedNow());
            TryCopyDreamCodeToClipboard(dreamCode);

            // v1.4.2: the server may keep a new farm out of the public list until somebody approves it. The code works from the
            // first moment, so the player has to know both things instead of looking for a farm that is not in the album yet
            bool waitsForApproval = string.Equals(ExtractStringProperty(responseBody, "status"), "unlisted", StringComparison.OrdinalIgnoreCase);
            string successKey = waitsForApproval ? "submit.online_pending" : wasUpdated ? "submit.online_updated" : "submit.online_success";
            string successMsg = _helper.Translation.Get(successKey, new { code = dreamCode });
            SetCompleted(true, successMsg, receiptId);
            EnqueueToast(successMsg, HUDMessage.achievement_type);
            _monitor.Log($"[ValleyDreams] Cloud submit succeeded! HTTP {statusCode}, DreamCode={dreamCode}, Updated={wasUpdated}, ReceiptId={receiptId}", LogLevel.Info);
        }

        public void FetchDreamByCodeAsync(string rawCode, Action<CloudFetchResult>? onCompletedOnMainThread = null)
        {
            string normCode = DreamCardProfile.NormalizeDreamCode(rawCode);
            if (string.IsNullOrWhiteSpace(normCode))
            {
                string msg = _helper.Translation.Get("cloud.not_found", new { code = rawCode?.Trim() ?? string.Empty });
                var invalidRes = new CloudFetchResult { Success = false, NotFound = true, DreamCode = rawCode ?? string.Empty, Message = msg };
                onCompletedOnMainThread?.Invoke(invalidRes);
                return;
            }

            if (!TryGetValidBaseUrl(out string baseUrl))
            {
                string offMsg = _helper.Translation.Get("cloud.offline_disabled");
                var offRes = new CloudFetchResult { Success = false, OfflineDisabled = true, DreamCode = normCode, Message = offMsg };
                onCompletedOnMainThread?.Invoke(offRes);
                return;
            }

            lock (_stateLock)
            {
                if (_isFetchingDream)
                    return;

                _isFetchingDream = true;
                _fetchingDreamCode = normCode;
            }

            int maxCacheEntries = _getConfig().CloudCacheMaxEntries;
            string fetchUrl = $"{baseUrl}/dream/{Uri.EscapeDataString(normCode)}";

            _ = Task.Run(async () =>
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, fetchUrl);
                    req.Headers.Add("X-ValleyDreams-Version", _clientVersion);

                    using HttpResponseMessage resp = await SharedHttp.SendAsync(req).ConfigureAwait(false);
                    if (resp.StatusCode == HttpStatusCode.NotFound)
                    {
                        string notFoundMsg = _helper.Translation.Get("cloud.not_found", new { code = normCode });
                        _pendingMainThreadActions.Enqueue(() =>
                        {
                            _catalog.RemoveCachedCloudDream(normCode, _getActiveTourDreamCode?.Invoke());
                        });
                        CompleteFetchOnMainThread(
                            new CloudFetchResult { Success = false, NotFound = true, DreamCode = normCode, Message = notFoundMsg },
                            onCompletedOnMainThread);
                        return;
                    }

                    // v1.3.2 (B17): treat HTTP 403 as an access/permission error WITHOUT deleting an existing local Cache\ copy.
                    if (resp.StatusCode == HttpStatusCode.Forbidden)
                    {
                        _monitor.Log($"[ValleyDreams] Cloud GET {normCode} returned HTTP 403 (access denied); preserving any local cache copy.", LogLevel.Warn);
                        string deniedMsg = _helper.Translation.Get("cloud.fetch_failed", new { code = normCode });
                        CompleteFetchOnMainThread(
                            new CloudFetchResult { Success = false, DreamCode = normCode, Message = deniedMsg },
                            onCompletedOnMainThread);
                        return;
                    }

                    if (!resp.IsSuccessStatusCode)
                    {
                        _monitor.Log($"[ValleyDreams] Cloud GET {normCode} returned HTTP {(int)resp.StatusCode}.", LogLevel.Warn);
                        string failMsg = _helper.Translation.Get("cloud.fetch_failed", new { code = normCode });
                        CompleteFetchOnMainThread(
                            new CloudFetchResult { Success = false, DreamCode = normCode, Message = failMsg },
                            onCompletedOnMainThread);
                        return;
                    }

                    byte[] bodyBytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if (bodyBytes.Length == 0 || bodyBytes.Length > MaxDownloadResponseBytes)
                    {
                        _monitor.Log($"[ValleyDreams] Cloud GET {normCode} rejected: response size {bodyBytes.Length} B exceeds 2 MB limit.", LogLevel.Warn);
                        string failMsg = _helper.Translation.Get("cloud.fetch_failed", new { code = normCode });
                        CompleteFetchOnMainThread(
                            new CloudFetchResult { Success = false, DreamCode = normCode, Message = failMsg },
                            onCompletedOnMainThread);
                        return;
                    }

                    string jsonText = Encoding.UTF8.GetString(bodyBytes);
                    if (!TryParseCloudDreamResponse(
                            jsonText,
                            normCode,
                            out DreamFarmSnapshot? snapshot,
                            out byte[]? pngBytes,
                            out DreamCommunityMeta? communityMeta,
                            out int? remVotes,
                            out int? maxVotes) || snapshot == null)
                    {
                        string failMsg = _helper.Translation.Get("cloud.fetch_failed", new { code = normCode });
                        CompleteFetchOnMainThread(
                            new CloudFetchResult { Success = false, DreamCode = normCode, Message = failMsg },
                            onCompletedOnMainThread);
                        return;
                    }

                    _pendingMainThreadActions.Enqueue(() =>
                    {
                        lock (_stateLock)
                        {
                            _isFetchingDream = false;
                            _fetchingDreamCode = string.Empty;
                        }

                        if (remVotes.HasValue || maxVotes.HasValue)
                            _catalog.UpdateWeeklyCompetitionState(null, remVotes, maxVotes);

                        DreamCatalogEntry? entry = _catalog.UpsertCloudDream(snapshot, pngBytes, maxCacheEntries, communityMeta);
                        if (entry == null)
                        {
                            string errMsg = _helper.Translation.Get("cloud.fetch_failed", new { code = normCode });
                            onCompletedOnMainThread?.Invoke(new CloudFetchResult { Success = false, DreamCode = normCode, Message = errMsg });
                            return;
                        }

                        string okMsg = _helper.Translation.Get("cloud.fetched_ready", new { farm = entry.Snapshot.FarmName, code = entry.Snapshot.DreamCode });
                        _monitor.Log($"[ValleyDreams] Downloaded & cached cloud farm '{entry.Snapshot.FarmName}' ({entry.Snapshot.DreamCode}).", LogLevel.Info);
                        onCompletedOnMainThread?.Invoke(new CloudFetchResult
                        {
                            Success = true,
                            DreamCode = entry.Snapshot.DreamCode,
                            Entry = entry,
                            Message = okMsg
                        });
                    });
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Cloud GET {normCode} failed: {ex.Message}", LogLevel.Warn);
                    string failMsg = _helper.Translation.Get("cloud.fetch_failed", new { code = normCode });
                    CompleteFetchOnMainThread(
                        new CloudFetchResult { Success = false, DreamCode = normCode, Message = failMsg },
                        onCompletedOnMainThread);
                }
            });
        }

        private void CompleteFetchOnMainThread(CloudFetchResult result, Action<CloudFetchResult>? callback)
        {
            _pendingMainThreadActions.Enqueue(() =>
            {
                lock (_stateLock)
                {
                    _isFetchingDream = false;
                    _fetchingDreamCode = string.Empty;
                }

                callback?.Invoke(result);
            });
        }

        public void DeleteOnlineAsync(string dreamCode, string? editToken)
        {
            if (string.IsNullOrWhiteSpace(dreamCode) || string.IsNullOrWhiteSpace(editToken))
                return;

            if (!TryGetValidBaseUrl(out string baseUrl))
                return;

            string normCode = DreamCardProfile.NormalizeDreamCode(dreamCode);
            string deleteUrl = $"{baseUrl}/dream/{Uri.EscapeDataString(normCode)}";

            _ = Task.Run(async () =>
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Delete, deleteUrl);
                    req.Headers.Add("X-Edit-Token", editToken);
                    req.Headers.Add("X-ValleyDreams-Version", _clientVersion);

                    using HttpResponseMessage resp = await SharedHttp.SendAsync(req).ConfigureAwait(false);
                    _monitor.Log($"[ValleyDreams] Cloud DELETE {normCode} returned HTTP {(int)resp.StatusCode}.", LogLevel.Info);

                    if (resp.IsSuccessStatusCode)
                    {
                        string msg = _helper.Translation.Get("delete.online_synced", new { code = normCode });
                        EnqueueToast(msg, HUDMessage.achievement_type);
                    }
                    else
                    {
                        string msg = _helper.Translation.Get("delete.online_local_only", new { code = normCode });
                        EnqueueToast(msg, HUDMessage.newQuest_type);
                    }
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Cloud DELETE {normCode} skipped/offline: {ex.Message}", LogLevel.Debug);
                    string msg = _helper.Translation.Get("delete.online_local_only", new { code = normCode });
                    EnqueueToast(msg, HUDMessage.newQuest_type);
                }
            });
        }

        public void FetchApprovedCatalogAsync(Action<CloudCatalogFetchResult>? onCompletedOnMainThread = null)
        {
            if (!TryGetValidBaseUrl(out string baseUrl))
            {
                string offMsg = _helper.Translation.Get("cloud.offline_disabled");
                onCompletedOnMainThread?.Invoke(new CloudCatalogFetchResult { Success = false, OfflineDisabled = true, Message = offMsg });
                return;
            }

            lock (_stateLock)
            {
                if (_isFetchingCatalog)
                    return;

                _isFetchingCatalog = true;
            }

            string catalogUrl = $"{baseUrl}/catalog";

            _ = Task.Run(async () =>
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, catalogUrl);
                    req.Headers.Add("X-ValleyDreams-Version", _clientVersion);

                    using HttpResponseMessage resp = await SharedHttp.SendAsync(req).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        _monitor.Log($"[ValleyDreams] Cloud GET /catalog returned HTTP {(int)resp.StatusCode}.", LogLevel.Warn);
                        CompleteCatalogFetchOnMainThread(
                            new CloudCatalogFetchResult { Success = false, Message = _helper.Translation.Get("album.cloud.failed") },
                            onCompletedOnMainThread);
                        return;
                    }

                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    ParsedCloudCatalog parsed = ParseCatalogResponse(body);

                    // v1.3.1 (M8): a 200 with HTML (captive portal), {"ok":false}, invalid JSON or an unknown schema is a
                    // server error, never an "empty catalog": the local Cache\ folders must not be purged.
                    if (!parsed.ParseOk)
                    {
                        _monitor.Log($"[ValleyDreams] Cloud GET /catalog returned an unusable body ({parsed.ErrorReason}); local cache kept intact.", LogLevel.Warn);
                        CompleteCatalogFetchOnMainThread(
                            new CloudCatalogFetchResult { Success = false, Message = _helper.Translation.Get("album.cloud.invalid") },
                            onCompletedOnMainThread);
                        return;
                    }

                    _pendingMainThreadActions.Enqueue(() =>
                    {
                        lock (_stateLock)
                            _isFetchingCatalog = false;

                        _catalog.UpdateWeeklyCompetitionState(
                            parsed.WeekKey,
                            parsed.RemainingWeeklyVotes,
                            parsed.MaxWeeklyVotes,
                            parsed.HallOfFame);

                        string? activeTourCode = _getActiveTourDreamCode?.Invoke();
                        int added = _catalog.SyncCloudCatalogFromServer(parsed.Stubs, activeTourCode, out int purgedStale);
                        string msg = parsed.Stubs.Count == 0
                            ? _helper.Translation.Get("album.cloud.empty").ToString()
                            : _helper.Translation.Get("album.cloud.loaded", new { count = parsed.Stubs.Count }).ToString();

                        _monitor.Log($"[ValleyDreams] Cloud /catalog returned {parsed.Stubs.Count} approved farm(s), merged {added} remote listing(s), purged {purgedStale} removed cached farm(s).", LogLevel.Info);
                        onCompletedOnMainThread?.Invoke(new CloudCatalogFetchResult
                        {
                            Success = true,
                            TotalApproved = parsed.Stubs.Count,
                            NewlyAddedStubs = added,
                            Message = msg
                        });
                    });
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Cloud GET /catalog failed: {ex.Message}", LogLevel.Warn);
                    CompleteCatalogFetchOnMainThread(
                        new CloudCatalogFetchResult { Success = false, Message = _helper.Translation.Get("album.cloud.failed") },
                        onCompletedOnMainThread);
                }
            });
        }

        private void CompleteCatalogFetchOnMainThread(CloudCatalogFetchResult result, Action<CloudCatalogFetchResult>? callback)
        {
            _pendingMainThreadActions.Enqueue(() =>
            {
                lock (_stateLock)
                    _isFetchingCatalog = false;

                callback?.Invoke(result);
            });
        }

        public void ToggleHeartAsync(string dreamCode, Action<CommunityActionResult>? onDone = null)
        {
            SendReactionAsync(dreamCode, actionName: "heart", kudosType: null, sendEditToken: false, onDone);
        }

        public void ToggleWeeklyVoteAsync(string dreamCode, Action<CommunityActionResult>? onDone = null)
        {
            SendReactionAsync(dreamCode, actionName: "vote", kudosType: null, sendEditToken: true, onDone);
        }

        public void SendKudosAsync(string dreamCode, string kudosType, Action<CommunityActionResult>? onDone = null)
        {
            string normalizedType = (kudosType ?? string.Empty).Trim().ToLowerInvariant();
            if (normalizedType is not ("cozy" or "interior" or "creative" or "detail"))
                normalizedType = "cozy";

            SendReactionAsync(dreamCode, actionName: "kudos", kudosType: normalizedType, sendEditToken: false, onDone);
        }

        private void SendReactionAsync(
            string dreamCode,
            string actionName,
            string? kudosType,
            bool sendEditToken,
            Action<CommunityActionResult>? onDone)
        {
            string normCode = DreamCardProfile.NormalizeDreamCode(dreamCode);
            if (string.IsNullOrWhiteSpace(normCode))
            {
                onDone?.Invoke(new CommunityActionResult
                {
                    Success = false,
                    DreamCode = dreamCode ?? string.Empty,
                    Message = _helper.Translation.Get("community.action.failed")
                });
                return;
            }

            if (!TryGetValidBaseUrl(out string baseUrl))
            {
                onDone?.Invoke(new CommunityActionResult
                {
                    Success = false,
                    OfflineDisabled = true,
                    DreamCode = normCode,
                    Message = _helper.Translation.Get("community.action.offline")
                });
                return;
            }

            string inFlightKey = $"{normCode}|{actionName}";
            lock (_stateLock)
            {
                if (!_inFlightReactions.Add(inFlightKey))
                    return;
            }

            void CompleteOnMainThread(Action mainThreadAction)
            {
                _pendingMainThreadActions.Enqueue(() =>
                {
                    lock (_stateLock)
                        _inFlightReactions.Remove(inFlightKey);

                    mainThreadAction();
                });
            }

            string? editToken = sendEditToken ? _catalog.FindOwnedRecord(normCode)?.EditToken : null;
            DreamCommunityMeta baselineMeta = _catalog.FindEntryByCode(normCode)?.Community.Clone() ?? new DreamCommunityMeta();
            string reactUrl = $"{baseUrl}/react/{Uri.EscapeDataString(normCode)}";

            _ = Task.Run(async () =>
            {
                try
                {
                    string bodyJson = kudosType != null
                        ? JsonSerializer.Serialize(new { action = actionName, kudosType })
                        : JsonSerializer.Serialize(new { action = actionName });

                    using var req = new HttpRequestMessage(HttpMethod.Post, reactUrl)
                    {
                        Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
                    };
                    req.Headers.Add("X-ValleyDreams-Version", _clientVersion);
                    if (!string.IsNullOrWhiteSpace(editToken))
                        req.Headers.Add("X-Edit-Token", editToken);

                    using HttpResponseMessage resp = await SharedHttp.SendAsync(req).ConfigureAwait(false);
                    string respBody = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    int status = (int)resp.StatusCode;

                    if (status == (int)HttpStatusCode.Forbidden ||
                        respBody.Contains("self_vote", StringComparison.OrdinalIgnoreCase))
                    {
                        string selfMsg = _helper.Translation.Get("community.vote.self_error");
                        CompleteOnMainThread(() => onDone?.Invoke(new CommunityActionResult
                        {
                            Success = false,
                            SelfVoteBlocked = true,
                            DreamCode = normCode,
                            Message = selfMsg
                        }));
                        return;
                    }

                    if (status == 429 ||
                        respBody.Contains("weekly_limit", StringComparison.OrdinalIgnoreCase))
                    {
                        int maxV = _catalog.MaxWeeklyVotes;
                        string limMsg = _helper.Translation.Get("community.vote.limit_error", new { max = maxV });
                        CompleteOnMainThread(() =>
                        {
                            _catalog.UpdateWeeklyCompetitionState(null, 0, null);
                            onDone?.Invoke(new CommunityActionResult
                            {
                                Success = false,
                                WeeklyLimitReached = true,
                                DreamCode = normCode,
                                RemainingWeeklyVotes = 0,
                                MaxWeeklyVotes = maxV,
                                Message = limMsg
                            });
                        });
                        return;
                    }

                    if (!resp.IsSuccessStatusCode)
                    {
                        _monitor.Log($"[ValleyDreams] Cloud POST /react/{normCode} ({actionName}) returned HTTP {status}.", LogLevel.Warn);
                        string failMsg = _helper.Translation.Get("community.action.failed");
                        CompleteOnMainThread(() => onDone?.Invoke(new CommunityActionResult
                        {
                            Success = false,
                            DreamCode = normCode,
                            Message = failMsg
                        }));
                        return;
                    }

                    ParseCommunityResponsePayload(
                        respBody,
                        baselineMeta,
                        actionName,
                        kudosType,
                        out DreamCommunityMeta updatedMeta,
                        out int? remVotes,
                        out int? maxVotes);

                    CompleteOnMainThread(() =>
                    {
                        if (remVotes.HasValue || maxVotes.HasValue)
                            _catalog.UpdateWeeklyCompetitionState(null, remVotes, maxVotes);
                        else if (actionName == "vote")
                        {
                            int delta = updatedMeta.MyVoted ? -1 : 1;
                            _catalog.UpdateWeeklyCompetitionState(null, _catalog.RemainingWeeklyVotes + delta, null);
                        }

                        _catalog.UpdateCommunityMeta(normCode, updatedMeta);
                        onDone?.Invoke(new CommunityActionResult
                        {
                            Success = true,
                            DreamCode = normCode,
                            Meta = updatedMeta,
                            RemainingWeeklyVotes = _catalog.RemainingWeeklyVotes,
                            MaxWeeklyVotes = _catalog.MaxWeeklyVotes
                        });
                    });
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Cloud POST /react/{normCode} ({actionName}) failed: {ex.Message}", LogLevel.Warn);
                    string failMsg = _helper.Translation.Get("community.action.failed");
                    CompleteOnMainThread(() => onDone?.Invoke(new CommunityActionResult
                    {
                        Success = false,
                        DreamCode = normCode,
                        Message = failMsg
                    }));
                }
            });
        }

        public void FetchFarmStatsAsync(string dreamCode, Action<CommunityActionResult>? onDone = null)
        {
            string normCode = DreamCardProfile.NormalizeDreamCode(dreamCode);
            if (string.IsNullOrWhiteSpace(normCode))
            {
                onDone?.Invoke(new CommunityActionResult
                {
                    Success = false,
                    DreamCode = dreamCode ?? string.Empty,
                    Message = _helper.Translation.Get("community.stats.none_bound")
                });
                return;
            }

            if (!TryGetValidBaseUrl(out string baseUrl))
            {
                onDone?.Invoke(new CommunityActionResult
                {
                    Success = false,
                    OfflineDisabled = true,
                    DreamCode = normCode,
                    Message = _helper.Translation.Get("community.action.offline")
                });
                return;
            }

            DreamCommunityMeta baseline = _catalog.FindEntryByCode(normCode)?.Community.Clone() ?? new DreamCommunityMeta();
            string statsUrl = $"{baseUrl}/stats/{Uri.EscapeDataString(normCode)}";

            _ = Task.Run(async () =>
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, statsUrl);
                    req.Headers.Add("X-ValleyDreams-Version", _clientVersion);

                    using HttpResponseMessage resp = await SharedHttp.SendAsync(req).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        _monitor.Log($"[ValleyDreams] Cloud GET /stats/{normCode} returned HTTP {(int)resp.StatusCode}.", LogLevel.Warn);
                        string failMsg = _helper.Translation.Get("community.action.failed");
                        _pendingMainThreadActions.Enqueue(() => onDone?.Invoke(new CommunityActionResult
                        {
                            Success = false,
                            DreamCode = normCode,
                            Message = failMsg
                        }));
                        return;
                    }

                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    ParseCommunityResponsePayload(
                        body,
                        baseline,
                        actionName: null,
                        kudosType: null,
                        out DreamCommunityMeta statsMeta,
                        out int? remVotes,
                        out int? maxVotes);

                    _pendingMainThreadActions.Enqueue(() =>
                    {
                        if (remVotes.HasValue || maxVotes.HasValue)
                            _catalog.UpdateWeeklyCompetitionState(null, remVotes, maxVotes);
                        _catalog.UpdateCommunityMeta(normCode, statsMeta);
                        onDone?.Invoke(new CommunityActionResult
                        {
                            Success = true,
                            DreamCode = normCode,
                            Meta = statsMeta,
                            RemainingWeeklyVotes = _catalog.RemainingWeeklyVotes,
                            MaxWeeklyVotes = _catalog.MaxWeeklyVotes
                        });
                    });
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Cloud GET /stats/{normCode} failed: {ex.Message}", LogLevel.Warn);
                    string failMsg = _helper.Translation.Get("community.action.failed");
                    _pendingMainThreadActions.Enqueue(() => onDone?.Invoke(new CommunityActionResult
                    {
                        Success = false,
                        DreamCode = normCode,
                        Message = failMsg
                    }));
                }
            });
        }

        public void ReportDreamAsync(string dreamCode, Action<bool>? onCompletedOnMainThread = null)
        {
            string normCode = DreamCardProfile.NormalizeDreamCode(dreamCode);
            if (string.IsNullOrWhiteSpace(normCode))
                return;

            lock (_stateLock)
            {
                if (_reportedCodesThisSession.Contains(normCode))
                {
                    string alreadyMsg = _helper.Translation.Get("cloud.report.already", new { code = normCode });
                    EnqueueToast(alreadyMsg, HUDMessage.newQuest_type);
                    onCompletedOnMainThread?.Invoke(false);
                    return;
                }
            }

            if (!TryGetValidBaseUrl(out string baseUrl))
            {
                string offMsg = _helper.Translation.Get("cloud.offline_disabled");
                EnqueueToast(offMsg, HUDMessage.error_type);
                onCompletedOnMainThread?.Invoke(false);
                return;
            }

            string reportUrl = $"{baseUrl}/report/{Uri.EscapeDataString(normCode)}";

            _ = Task.Run(async () =>
            {
                try
                {
                    string payload = JsonSerializer.Serialize(new { dreamCode = normCode, reason = "inappropriate" });
                    using var req = new HttpRequestMessage(HttpMethod.Post, reportUrl)
                    {
                        Content = new StringContent(payload, Encoding.UTF8, "application/json")
                    };
                    req.Headers.Add("X-ValleyDreams-Version", _clientVersion);

                    using HttpResponseMessage resp = await SharedHttp.SendAsync(req).ConfigureAwait(false);
                    bool ok = resp.IsSuccessStatusCode;

                    if (ok)
                    {
                        lock (_stateLock)
                            _reportedCodesThisSession.Add(normCode);

                        string sentMsg = _helper.Translation.Get("cloud.report.sent", new { code = normCode });
                        EnqueueToast(sentMsg, HUDMessage.achievement_type);
                        _monitor.Log($"[ValleyDreams] Moderation report sent for {normCode} (HTTP {(int)resp.StatusCode}).", LogLevel.Info);
                    }
                    else
                    {
                        string failMsg = _helper.Translation.Get("cloud.report.failed", new { code = normCode });
                        EnqueueToast(failMsg, HUDMessage.error_type);
                        _monitor.Log($"[ValleyDreams] Moderation report for {normCode} returned HTTP {(int)resp.StatusCode}.", LogLevel.Warn);
                    }

                    if (onCompletedOnMainThread != null)
                        _pendingMainThreadActions.Enqueue(() => onCompletedOnMainThread(ok));
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams] Moderation report for {normCode} failed: {ex.Message}", LogLevel.Warn);
                    string failMsg = _helper.Translation.Get("cloud.report.failed", new { code = normCode });
                    EnqueueToast(failMsg, HUDMessage.error_type);
                    if (onCompletedOnMainThread != null)
                        _pendingMainThreadActions.Enqueue(() => onCompletedOnMainThread(false));
                }
            });
        }

        public void CheckCloudHealthAsync(Action<bool, string>? onCompletedOnMainThread = null)
        {
            if (!TryGetValidBaseUrl(out string baseUrl))
            {
                string msg = "Online cloud features are disabled or SubmissionEndpointUrl is not a valid HTTPS URL.";
                onCompletedOnMainThread?.Invoke(false, msg);
                return;
            }

            string healthUrl = $"{baseUrl}/health";
            _ = Task.Run(async () =>
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, healthUrl);
                    req.Headers.Add("X-ValleyDreams-Version", _clientVersion);

                    using HttpResponseMessage resp = await SharedHttp.SendAsync(req).ConfigureAwait(false);
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    string summary = $"GET {healthUrl} -> HTTP {(int)resp.StatusCode}: {body}";
                    if (onCompletedOnMainThread != null)
                        _pendingMainThreadActions.Enqueue(() => onCompletedOnMainThread(resp.IsSuccessStatusCode, summary));
                }
                catch (Exception ex)
                {
                    string summary = $"GET {healthUrl} -> FAILED: {ex.Message}";
                    if (onCompletedOnMainThread != null)
                        _pendingMainThreadActions.Enqueue(() => onCompletedOnMainThread(false, summary));
                }
            });
        }

        private static bool TryVerifyReadablePng(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    return false;

                using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (fs.Length < 33)
                    return false;

                byte[] bytes = new byte[fs.Length];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int read = fs.Read(bytes, offset, bytes.Length - offset);
                    if (read <= 0)
                        break;
                    offset += read;
                }

                return offset == bytes.Length && DreamCatalogService.IsCompletePng(bytes);
            }
            catch
            {
                return false;
            }
        }

        private bool TryGetValidBaseUrl(out string baseUrl)
        {
            baseUrl = string.Empty;
            DreamConfig cfg = _getConfig();
            if (!cfg.EnableOnlineSubmission || string.IsNullOrWhiteSpace(cfg.SubmissionEndpointUrl))
                return false;

            string trimmed = cfg.SubmissionEndpointUrl.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
                return false;

            baseUrl = trimmed.TrimEnd('/');
            return true;
        }

        private bool TryParseCloudDreamResponse(
            string jsonText,
            string expectedCode,
            out DreamFarmSnapshot? snapshot,
            out byte[]? pngBytes,
            out DreamCommunityMeta? communityMeta,
            out int? remainingWeeklyVotes,
            out int? maxWeeklyVotes)
        {
            snapshot = null;
            pngBytes = null;
            communityMeta = null;
            remainingWeeklyVotes = null;
            maxWeeklyVotes = null;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(jsonText);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return false;

                if (root.TryGetProperty("ok", out JsonElement okEl) && okEl.ValueKind == JsonValueKind.False)
                    return false;

                if (root.TryGetProperty("snapshot", out JsonElement snapEl))
                {
                    if (snapEl.ValueKind == JsonValueKind.Object)
                    {
                        snapshot = JsonSerializer.Deserialize<DreamFarmSnapshot>(snapEl.GetRawText(), JsonOptions);
                    }
                    else if (snapEl.ValueKind == JsonValueKind.String)
                    {
                        string? innerJson = snapEl.GetString();
                        if (!string.IsNullOrWhiteSpace(innerJson))
                            snapshot = JsonSerializer.Deserialize<DreamFarmSnapshot>(innerJson, JsonOptions);
                    }
                }
                else if (root.TryGetProperty("FarmName", out _) || root.TryGetProperty("farmName", out _))
                {
                    snapshot = JsonSerializer.Deserialize<DreamFarmSnapshot>(jsonText, JsonOptions);
                }

                if (snapshot == null)
                    return false;

                if (!DreamCardProfile.LooksLikeDreamCode(snapshot.DreamCode))
                    snapshot.DreamCode = expectedCode;

                remainingWeeklyVotes = TryGetIntAnyCase(root, "remainingWeeklyVotes", "remaining_weekly_votes");
                maxWeeklyVotes = TryGetIntAnyCase(root, "maxWeeklyVotes", "max_weekly_votes");

                if (root.TryGetProperty("community", out JsonElement commEl) && commEl.ValueKind == JsonValueKind.Object)
                {
                    communityMeta = ParseCommunityMetaFromElement(commEl, null);
                }
                else if (root.TryGetProperty("stats", out JsonElement statsEl) && statsEl.ValueKind == JsonValueKind.Object)
                {
                    communityMeta = ParseCommunityMetaFromElement(statsEl, null);
                }
                else
                {
                    DreamCommunityMeta candidate = ParseCommunityMetaFromElement(root, null);
                    if (candidate.HasAnyCommunityActivity)
                        communityMeta = candidate;
                }

                string? rawPreviewB64 = TryGetStringAnyCase(root, "previewPngBase64", "preview_png_base64");
                if (!string.IsNullOrWhiteSpace(rawPreviewB64))
                {
                    string cleaned = rawPreviewB64.Trim();
                    const string dataUriPrefix = "data:image/png;base64,";
                    if (cleaned.StartsWith(dataUriPrefix, StringComparison.OrdinalIgnoreCase))
                        cleaned = cleaned.Substring(dataUriPrefix.Length);

                    // Strict PNG Base64 magic prefix validation ("iVBORw0KGgo") before decoding
                    if (cleaned.StartsWith(PngBase64Signature, StringComparison.Ordinal) && cleaned.Length <= 750_000)
                    {
                        try
                        {
                            byte[] decoded = Convert.FromBase64String(cleaned);
                            if (DreamCatalogService.HasPngMagicHeader(decoded))
                                pngBytes = decoded;
                        }
                        catch
                        {
                            pngBytes = null;
                        }
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                _monitor.Log($"[ValleyDreams] Could not parse cloud dream payload for {expectedCode}: {ex.Message}", LogLevel.Warn);
                return false;
            }
        }

        private sealed class ParsedCloudCatalog
        {
            public List<CloudCatalogStub> Stubs { get; } = new();
            public List<WeeklyWinnerRecord> HallOfFame { get; } = new();
            public string? WeekKey { get; set; }
            public int? RemainingWeeklyVotes { get; set; }
            public int? MaxWeeklyVotes { get; set; }

            /// <summary>v1.3.1 (M8): true only when the body was valid JSON with an explicit farms array.</summary>
            public bool ParseOk { get; set; }

            public string? ErrorReason { get; set; }
        }

        private ParsedCloudCatalog ParseCatalogResponse(string jsonText)
        {
            var result = new ParsedCloudCatalog();
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                result.ErrorReason = "empty body";
                return result;
            }

            try
            {
                using JsonDocument doc = JsonDocument.Parse(jsonText);
                JsonElement root = doc.RootElement;
                JsonElement arrayEl = default;

                if (root.ValueKind == JsonValueKind.Array)
                {
                    arrayEl = root;
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("ok", out JsonElement okEl) && okEl.ValueKind == JsonValueKind.False)
                    {
                        result.ErrorReason = "server answered ok:false";
                        return result;
                    }

                    result.WeekKey = TryGetStringAnyCase(root, "weekKey", "week_key");
                    result.RemainingWeeklyVotes = TryGetIntAnyCase(root, "remainingWeeklyVotes", "remaining_weekly_votes");
                    result.MaxWeeklyVotes = TryGetIntAnyCase(root, "maxWeeklyVotes", "max_weekly_votes");

                    if ((root.TryGetProperty("hallOfFame", out JsonElement hofEl) ||
                         root.TryGetProperty("hall_of_fame", out hofEl)) &&
                        hofEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement h in hofEl.EnumerateArray())
                        {
                            if (h.ValueKind != JsonValueKind.Object)
                                continue;

                            string hCode = TryGetStringAnyCase(h, "dreamCode", "dream_code") ?? string.Empty;
                            string hFarm = TryGetStringAnyCase(h, "farmName", "farm_name") ?? hCode;
                            if (string.IsNullOrWhiteSpace(hFarm))
                                continue;

                            result.HallOfFame.Add(new WeeklyWinnerRecord
                            {
                                WeekKey = TryGetStringAnyCase(h, "weekKey", "week_key") ?? string.Empty,
                                DreamCode = string.IsNullOrWhiteSpace(hCode) ? string.Empty : DreamCardProfile.NormalizeDreamCode(hCode),
                                FarmName = hFarm.Trim(),
                                AuthorName = (TryGetStringAnyCase(h, "authorName", "author_name") ?? "Farmer").Trim(),
                                Votes = TryGetIntAnyCase(h, "votes", "weekly_votes", "weeklyVotes") ?? 0
                            });
                        }
                    }

                    if (!root.TryGetProperty("farms", out arrayEl) &&
                        !root.TryGetProperty("catalog", out arrayEl) &&
                        !root.TryGetProperty("items", out arrayEl) &&
                        !root.TryGetProperty("results", out arrayEl))
                    {
                        result.ErrorReason = "no farms/catalog/items/results array";
                        return result;
                    }
                }

                if (arrayEl.ValueKind != JsonValueKind.Array)
                {
                    result.ErrorReason = $"farms list is {arrayEl.ValueKind}, not an array";
                    return result;
                }

                // From here on the server explicitly sent a farms list (possibly empty): a purge is legitimate
                result.ParseOk = true;
                foreach (JsonElement item in arrayEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;

                    string? code = TryGetStringAnyCase(item, "dream_code", "dreamCode");
                    if (string.IsNullOrWhiteSpace(code))
                        continue;

                    DreamCommunityMeta comm = item.TryGetProperty("community", out JsonElement commEl) && commEl.ValueKind == JsonValueKind.Object
                        ? ParseCommunityMetaFromElement(commEl, ParseCommunityMetaFromElement(item, null))
                        : ParseCommunityMetaFromElement(item, null);

                    result.Stubs.Add(new CloudCatalogStub
                    {
                        DreamCode = DreamCardProfile.NormalizeDreamCode(code),
                        FarmName = TryGetStringAnyCase(item, "farm_name", "farmName") ?? code,
                        AuthorName = TryGetStringAnyCase(item, "author_name", "authorName") ?? "Farmer",
                        WelcomeMessage = TryGetStringAnyCase(item, "welcome_message", "welcomeMessage") ?? string.Empty,
                        CardThemeId = TryGetStringAnyCase(item, "card_theme", "cardThemeId", "cardTheme") ?? "parchment",
                        CardStampId = TryGetStringAnyCase(item, "card_stamp", "cardStampId", "cardStamp") ?? "star",
                        Season = TryGetStringAnyCase(item, "season") ?? "spring",
                        UpdatedAtUtc = TryGetStringAnyCase(item, "updated_at", "updatedAtUtc", "updatedAt") ?? string.Empty,
                        Community = comm
                    });
                }
            }
            catch (Exception ex)
            {
                // A body that is not valid JSON (or breaks mid-list) is a failed fetch: never purge the cache from it
                result.ParseOk = false;
                result.ErrorReason = ex.GetType().Name + ": " + ex.Message;
                _monitor.Log($"[ValleyDreams] Cloud catalog JSON could not be parsed: {ex.Message}", LogLevel.Warn);
            }

            return result;
        }

        private static void ParseCommunityResponsePayload(
            string jsonText,
            DreamCommunityMeta baseline,
            string? actionName,
            string? kudosType,
            out DreamCommunityMeta resultMeta,
            out int? remainingWeeklyVotes,
            out int? maxWeeklyVotes)
        {
            resultMeta = baseline.Clone();
            remainingWeeklyVotes = null;
            maxWeeklyVotes = null;

            if (!string.IsNullOrWhiteSpace(jsonText))
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(jsonText);
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind == JsonValueKind.Object)
                    {
                        remainingWeeklyVotes = TryGetIntAnyCase(root, "remainingWeeklyVotes", "remaining_weekly_votes");
                        maxWeeklyVotes = TryGetIntAnyCase(root, "maxWeeklyVotes", "max_weekly_votes");

                        JsonElement target = root;
                        bool hasNestedTarget = false;
                        if (root.TryGetProperty("community", out JsonElement cEl) && cEl.ValueKind == JsonValueKind.Object)
                        {
                            target = cEl;
                            hasNestedTarget = true;
                        }
                        else if (root.TryGetProperty("stats", out JsonElement sEl) && sEl.ValueKind == JsonValueKind.Object)
                        {
                            target = sEl;
                            hasNestedTarget = true;
                        }
                        else if (root.TryGetProperty("farm", out JsonElement fEl) && fEl.ValueKind == JsonValueKind.Object)
                        {
                            target = fEl;
                            hasNestedTarget = true;
                        }

                        resultMeta = ParseCommunityMetaFromElement(target, resultMeta);
                        if (hasNestedTarget)
                            resultMeta = ParseCommunityMetaFromElement(root, resultMeta);

                        // Handle explicit toggle flags returned by /react (e.g. hearted/voted/active/kudosType)
                        bool? explicitHearted = TryGetBoolAnyCase(root, "hearted", "myHearted", "my_hearted");
                        bool? explicitVoted = TryGetBoolAnyCase(root, "voted", "myVoted", "my_voted");
                        string? explicitKudos = TryGetStringAnyCase(root, "myKudos", "my_kudos", "kudosType", "kudos_type");

                        if (actionName == "heart" && explicitHearted.HasValue)
                            resultMeta.MyHearted = explicitHearted.Value;
                        if (actionName == "vote" && explicitVoted.HasValue)
                            resultMeta.MyVoted = explicitVoted.Value;
                        if (actionName == "kudos" && !string.IsNullOrWhiteSpace(explicitKudos))
                            resultMeta.MyKudos = explicitKudos.Trim().ToLowerInvariant();
                        return;
                    }
                }
                catch
                {
                    // Fall back to optimistic local toggle if response body was empty/plain
                }
            }

            // Optimistic fallback if server returned 200 OK without full JSON body
            if (actionName == "heart")
            {
                resultMeta.MyHearted = !resultMeta.MyHearted;
                resultMeta.HeartsCount = Math.Max(0, resultMeta.HeartsCount + (resultMeta.MyHearted ? 1 : -1));
            }
            else if (actionName == "vote")
            {
                resultMeta.MyVoted = !resultMeta.MyVoted;
                resultMeta.WeeklyVotes = Math.Max(0, resultMeta.WeeklyVotes + (resultMeta.MyVoted ? 1 : -1));
            }
            else if (actionName == "kudos" && !string.IsNullOrWhiteSpace(kudosType))
            {
                resultMeta.MyKudos = kudosType;
            }
        }

        private static DreamCommunityMeta ParseCommunityMetaFromElement(JsonElement obj, DreamCommunityMeta? seed)
        {
            DreamCommunityMeta meta = seed != null ? seed.Clone() : new DreamCommunityMeta();
            if (obj.ValueKind != JsonValueKind.Object)
                return meta;

            int? visits = TryGetIntAnyCase(obj, "visits_count", "visitsCount", "visits");
            if (visits.HasValue) meta.VisitsCount = Math.Max(0, visits.Value);

            int? hearts = TryGetIntAnyCase(obj, "hearts_count", "heartsCount", "hearts");
            if (hearts.HasValue) meta.HeartsCount = Math.Max(0, hearts.Value);

            int? votes = TryGetIntAnyCase(obj, "weekly_votes", "weeklyVotes", "votes");
            if (votes.HasValue) meta.WeeklyVotes = Math.Max(0, votes.Value);

            int? rank = TryGetIntAnyCase(obj, "weekly_rank", "weeklyRank", "rank");
            if (rank.HasValue) meta.WeeklyRank = Math.Max(0, rank.Value);

            int? wins = TryGetIntAnyCase(obj, "weekly_wins", "weeklyWins", "wins");
            if (wins.HasValue) meta.WeeklyWins = Math.Max(0, wins.Value);

            bool? mayorPick = TryGetBoolAnyCase(obj, "mayor_pick", "mayorPick", "isMayorPick", "is_mayor_pick");
            if (mayorPick.HasValue) meta.IsMayorPick = mayorPick.Value;

            double? trend = TryGetDoubleAnyCase(obj, "trend_score", "trendScore");
            if (trend.HasValue) meta.TrendScore = trend.Value;

            int? kCozy = TryGetIntAnyCase(obj, "kudos_cozy", "kudosCozy");
            if (kCozy.HasValue) meta.KudosCozy = Math.Max(0, kCozy.Value);

            int? kInterior = TryGetIntAnyCase(obj, "kudos_interior", "kudosInterior");
            if (kInterior.HasValue) meta.KudosInterior = Math.Max(0, kInterior.Value);

            int? kCreative = TryGetIntAnyCase(obj, "kudos_creative", "kudosCreative");
            if (kCreative.HasValue) meta.KudosCreative = Math.Max(0, kCreative.Value);

            int? kDetail = TryGetIntAnyCase(obj, "kudos_detail", "kudosDetail");
            if (kDetail.HasValue) meta.KudosDetail = Math.Max(0, kDetail.Value);

            if (obj.TryGetProperty("kudos", out JsonElement kudosObj) && kudosObj.ValueKind == JsonValueKind.Object)
            {
                int? kc = TryGetIntAnyCase(kudosObj, "cozy");
                if (kc.HasValue) meta.KudosCozy = Math.Max(0, kc.Value);
                int? ki = TryGetIntAnyCase(kudosObj, "interior");
                if (ki.HasValue) meta.KudosInterior = Math.Max(0, ki.Value);
                int? kcr = TryGetIntAnyCase(kudosObj, "creative");
                if (kcr.HasValue) meta.KudosCreative = Math.Max(0, kcr.Value);
                int? kd = TryGetIntAnyCase(kudosObj, "detail");
                if (kd.HasValue) meta.KudosDetail = Math.Max(0, kd.Value);
            }

            bool? myHearted = TryGetBoolAnyCase(obj, "my_hearted", "myHearted");
            if (myHearted.HasValue) meta.MyHearted = myHearted.Value;

            bool? myVoted = TryGetBoolAnyCase(obj, "my_voted", "myVoted");
            if (myVoted.HasValue) meta.MyVoted = myVoted.Value;

            string? myKudos = TryGetStringAnyCase(obj, "my_kudos", "myKudos");
            if (myKudos != null) meta.MyKudos = myKudos.Trim().ToLowerInvariant();

            return meta;
        }

        private static string? TryGetStringAnyCase(JsonElement obj, params string[] names)
        {
            foreach (string name in names)
            {
                if (obj.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.String)
                    return el.GetString();
            }

            return null;
        }

        private static int? TryGetIntAnyCase(JsonElement obj, params string[] names)
        {
            foreach (string name in names)
            {
                if (!obj.TryGetProperty(name, out JsonElement el))
                    continue;
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int val))
                    return val;
                if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out int parsed))
                    return parsed;
            }

            return null;
        }

        private static double? TryGetDoubleAnyCase(JsonElement obj, params string[] names)
        {
            foreach (string name in names)
            {
                if (!obj.TryGetProperty(name, out JsonElement el))
                    continue;
                if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double val))
                    return val;
                if (el.ValueKind == JsonValueKind.String &&
                    double.TryParse(el.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsed))
                    return parsed;
            }

            return null;
        }

        private static bool? TryGetBoolAnyCase(JsonElement obj, params string[] names)
        {
            foreach (string name in names)
            {
                if (!obj.TryGetProperty(name, out JsonElement el))
                    continue;
                if (el.ValueKind == JsonValueKind.True)
                    return true;
                if (el.ValueKind == JsonValueKind.False)
                    return false;
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int n))
                    return n != 0;
            }

            return null;
        }

        private void FinishLocalMode(string dreamCode, string zipDisplay)
        {
            TryCopyDreamCodeToClipboard(dreamCode);
            string msg = _helper.Translation.Get("submit.local_ready", new { zip = zipDisplay, code = dreamCode });
            SetCompleted(true, msg, dreamCode);
            EnqueueToast(msg, HUDMessage.achievement_type);
            _monitor.Log($"[ValleyDreams] Ready to share locally: {zipDisplay} (DreamCode={dreamCode})", LogLevel.Info);
        }

        private void SetCompleted(bool success, string statusMessage, string receiptId)
        {
            lock (_stateLock)
            {
                _isSubmitting = false;
                _lastStatusSuccess = success;
                _lastStatusMessage = statusMessage;
                _lastReceiptId = receiptId;
            }
        }

        private void EnqueueToast(string message, int hudType)
        {
            _pendingToasts.Enqueue((message, hudType));
        }

        private static string? ExtractStringProperty(string responseBody, string propertyName)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
                return null;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(propertyName, out JsonElement prop) &&
                    prop.ValueKind == JsonValueKind.String)
                {
                    return prop.GetString();
                }
            }
            catch
            {
                // Ignore non-JSON response
            }

            return null;
        }

        private static bool ExtractBoolProperty(string responseBody, string propertyName)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
                return false;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(propertyName, out JsonElement prop) &&
                    prop.ValueKind == JsonValueKind.True)
                {
                    return true;
                }
            }
            catch
            {
                // Ignore non-JSON response
            }

            return false;
        }
    }
}
