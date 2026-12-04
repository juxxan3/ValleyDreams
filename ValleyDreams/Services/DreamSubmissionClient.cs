using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.Config;
using ValleyDreams.Models;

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

    public sealed class DreamSubmissionClient
    {
        private const int CooldownSeconds = 10;
        private const string ClientVersionHeaderValue = "1.0.0";
        private const int MaxPreviewRawBytes = 375_000;
        private const int MaxPreviewBase64Chars = 500_000;
        private const int MaxDownloadResponseBytes = 1_048_576;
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

        private readonly IModHelper _helper;
        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly DreamCatalogService _catalog;
        private readonly DreamFarmExporter _exporter;

        private readonly object _stateLock = new();
        private readonly ConcurrentQueue<(string Message, int HudType)> _pendingToasts = new();
        private readonly ConcurrentQueue<Action> _pendingMainThreadActions = new();
        private readonly HashSet<string> _reportedCodesThisSession = new(StringComparer.OrdinalIgnoreCase);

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

            if (DateTime.TryParse(
                    _catalog.Prefs.LastSubmittedAtUtc,
                    null,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                    out DateTime parsed))
            {
                _lastSuccessUtc = parsed;
            }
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

            // Wait non-blockingly for async screenshot capture before compressing PNG on main thread & posting
            if (_pendingUploadWait != null)
            {
                PendingUploadWait pending = _pendingUploadWait;
                string previewPath = Path.Combine(pending.OutputFolder, "preview.png");
                bool ready = !pending.ExpectPreview ||
                             File.Exists(previewPath) ||
                             ModEntry.CurrentTick - pending.StartTick >= 90;

                if (ready)
                {
                    _pendingUploadWait = null;
                    DispatchPreparedUploadOnMainThread(pending);
                }
            }

            if (!Context.IsWorldReady)
                return;

            while (_pendingToasts.TryDequeue(out var toast))
            {
                Game1.addHUDMessage(new HUDMessage(toast.Message, toast.HudType));
            }
        }

        public bool TryCopyDreamCodeToClipboard(string dreamCode)
        {
            if (string.IsNullOrWhiteSpace(dreamCode))
                return false;

            try
            {
                return DesktopClipboard.SetText(dreamCode);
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
            string resolvedFarmName = Game1.player?.farmName?.Value ?? "Dream Farm";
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

            double elapsedSec = (DateTime.UtcNow - _lastSuccessUtc).TotalSeconds;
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
                StartTick = ModEntry.CurrentTick
            };

            string previewPath = Path.Combine(pending.OutputFolder, "preview.png");
            if (!pending.ExpectPreview || File.Exists(previewPath))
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
            string previewPath = Path.Combine(pending.OutputFolder, "preview.png");
            string previewBase64 = PreparePreviewBase64OnMainThread(previewPath, out bool omittedTooLarge);

            if (omittedTooLarge)
            {
                string warnMsg = _helper.Translation.Get("submit.preview_omitted");
                EnqueueToast(warnMsg, HUDMessage.newQuest_type);
                _monitor.Log("[ValleyDreams] Preview PNG exceeded 500 KB Base64 even after downscaling; uploading snapshot without photo.", LogLevel.Warn);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await ExecuteOnlineUploadAsync(
                        pending.BaseUrl,
                        pending.OutputFolder,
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

        private string PreparePreviewBase64OnMainThread(string previewPath, out bool omittedTooLarge)
        {
            omittedTooLarge = false;
            if (string.IsNullOrWhiteSpace(previewPath) || !File.Exists(previewPath))
                return string.Empty;

            try
            {
                byte[] rawBytes = File.ReadAllBytes(previewPath);
                if (!DreamCatalogService.HasPngMagicHeader(rawBytes))
                    return string.Empty;

                if (rawBytes.Length <= MaxPreviewRawBytes)
                {
                    string b64 = Convert.ToBase64String(rawBytes);
                    if (b64.Length <= MaxPreviewBase64Chars)
                        return b64;
                }

                // Downscale cleanly on the main thread via MonoGame Texture2D to stay well under Worker 550 KB PNG limit
                int[] targetWidths = { 480, 320 };
                foreach (int maxWidth in targetWidths)
                {
                    byte[]? resizedBytes = ResizePngBytesOnMainThread(rawBytes, maxWidth);
                    if (resizedBytes != null &&
                        DreamCatalogService.HasPngMagicHeader(resizedBytes) &&
                        resizedBytes.Length <= MaxPreviewRawBytes)
                    {
                        string b64 = Convert.ToBase64String(resizedBytes);
                        if (b64.Length <= MaxPreviewBase64Chars)
                        {
                            _monitor.Log($"[ValleyDreams] Downscaled cloud preview.png from {rawBytes.Length} B to {resizedBytes.Length} B (maxWidth={maxWidth}px).", LogLevel.Debug);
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
            string outputFolder,
            string dreamCode,
            string editToken,
            string previewBase64,
            string zipDisplay)
        {
            string dreamJsonPath = Path.Combine(outputFolder, "dream.json");
            string rawSnapshotJson = await File.ReadAllTextAsync(dreamJsonPath, Encoding.UTF8).ConfigureAwait(false);
            using JsonDocument snapDoc = JsonDocument.Parse(rawSnapshotJson);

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

            string bodyJson = JsonSerializer.Serialize(payload);
            using var request = new HttpRequestMessage(HttpMethod.Post, submitUrl)
            {
                Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-ValleyDreams-Version", ClientVersionHeaderValue);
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

            _lastSuccessUtc = DateTime.UtcNow;
            _pendingMainThreadActions.Enqueue(() => _catalog.MarkSubmittedNow());
            TryCopyDreamCodeToClipboard(dreamCode);

            string successKey = wasUpdated ? "submit.online_updated" : "submit.online_success";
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
                    req.Headers.Add("X-ValleyDreams-Version", ClientVersionHeaderValue);

                    using HttpResponseMessage resp = await SharedHttp.SendAsync(req).ConfigureAwait(false);
                    if (resp.StatusCode == HttpStatusCode.NotFound)
                    {
                        string notFoundMsg = _helper.Translation.Get("cloud.not_found", new { code = normCode });
                        CompleteFetchOnMainThread(
                            new CloudFetchResult { Success = false, NotFound = true, DreamCode = normCode, Message = notFoundMsg },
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
                        _monitor.Log($"[ValleyDreams] Cloud GET {normCode} rejected: response size {bodyBytes.Length} B exceeds 1 MB limit.", LogLevel.Warn);
                        string failMsg = _helper.Translation.Get("cloud.fetch_failed", new { code = normCode });
                        CompleteFetchOnMainThread(
                            new CloudFetchResult { Success = false, DreamCode = normCode, Message = failMsg },
                            onCompletedOnMainThread);
                        return;
                    }

                    string jsonText = Encoding.UTF8.GetString(bodyBytes);
                    if (!TryParseCloudDreamResponse(jsonText, normCode, out DreamFarmSnapshot? snapshot, out byte[]? pngBytes) || snapshot == null)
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

                        DreamCatalogEntry? entry = _catalog.UpsertCloudDream(snapshot, pngBytes, maxCacheEntries);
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
                    req.Headers.Add("X-ValleyDreams-Version", ClientVersionHeaderValue);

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
                    req.Headers.Add("X-ValleyDreams-Version", ClientVersionHeaderValue);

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
                    List<CloudCatalogStub> stubs = ParseCatalogResponse(body);

                    _pendingMainThreadActions.Enqueue(() =>
                    {
                        lock (_stateLock)
                            _isFetchingCatalog = false;

                        int added = _catalog.MergeCloudCatalogStubs(stubs);
                        string msg = stubs.Count == 0
                            ? _helper.Translation.Get("album.cloud.empty").ToString()
                            : _helper.Translation.Get("album.cloud.loaded", new { count = stubs.Count }).ToString();

                        _monitor.Log($"[ValleyDreams] Cloud /catalog returned {stubs.Count} approved farm(s), merged {added} remote listing(s).", LogLevel.Info);
                        onCompletedOnMainThread?.Invoke(new CloudCatalogFetchResult
                        {
                            Success = true,
                            TotalApproved = stubs.Count,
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
                    req.Headers.Add("X-ValleyDreams-Version", ClientVersionHeaderValue);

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
                    req.Headers.Add("X-ValleyDreams-Version", ClientVersionHeaderValue);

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

        private bool TryParseCloudDreamResponse(string jsonText, string expectedCode, out DreamFarmSnapshot? snapshot, out byte[]? pngBytes)
        {
            snapshot = null;
            pngBytes = null;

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

        private static List<CloudCatalogStub> ParseCatalogResponse(string jsonText)
        {
            var list = new List<CloudCatalogStub>();
            if (string.IsNullOrWhiteSpace(jsonText))
                return list;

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
                    if (!root.TryGetProperty("farms", out arrayEl) &&
                        !root.TryGetProperty("catalog", out arrayEl) &&
                        !root.TryGetProperty("items", out arrayEl) &&
                        !root.TryGetProperty("results", out arrayEl))
                    {
                        return list;
                    }
                }

                if (arrayEl.ValueKind != JsonValueKind.Array)
                    return list;

                foreach (JsonElement item in arrayEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;

                    string? code = TryGetStringAnyCase(item, "dream_code", "dreamCode");
                    if (string.IsNullOrWhiteSpace(code))
                        continue;

                    list.Add(new CloudCatalogStub
                    {
                        DreamCode = DreamCardProfile.NormalizeDreamCode(code),
                        FarmName = TryGetStringAnyCase(item, "farm_name", "farmName") ?? code,
                        AuthorName = TryGetStringAnyCase(item, "author_name", "authorName") ?? "Farmer",
                        WelcomeMessage = TryGetStringAnyCase(item, "welcome_message", "welcomeMessage") ?? string.Empty,
                        CardThemeId = TryGetStringAnyCase(item, "card_theme", "cardThemeId", "cardTheme") ?? "parchment",
                        CardStampId = TryGetStringAnyCase(item, "card_stamp", "cardStampId", "cardStamp") ?? "star",
                        Season = TryGetStringAnyCase(item, "season") ?? "spring",
                        UpdatedAtUtc = TryGetStringAnyCase(item, "updated_at", "updatedAtUtc", "updatedAt") ?? string.Empty
                    });
                }
            }
            catch
            {
                // Return partial/empty list safely
            }

            return list;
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
