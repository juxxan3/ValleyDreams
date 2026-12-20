using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using StardewModdingAPI;
using ValleyDreams.Config;

namespace ValleyDreams.Services
{
    /// <summary>
    /// What Valley Dreams offers to other mods of the same author (Valley Buddies: travelling children).
    /// Valley Dreams is the only one that talks to the internet; the other mod never does.
    /// </summary>
    public interface IValleyDreamsTravelApi
    {
        /// <summary>True when online features are enabled in Valley Dreams and its server address is valid.</summary>
        bool IsTravelOnlineAvailable { get; }

        /// <summary>
        /// Sends one small JSON request of the travelling children. Nothing is ever sent on its own: the caller only
        /// uses this after an explicit action of the player. <paramref name="onAnswer"/> runs on the game thread with
        /// the JSON answer, or with an empty text when the request could not be made or was not accepted.
        /// Returns false when the request is refused before leaving (online off, unknown route, wrong key or size).
        /// </summary>
        bool PostTravel(string route, string farmKey, string jsonBody, Action<string> onAnswer);
    }

    /// <summary>Relay for the travelling children: a closed list of routes, small bodies, and the player's own online switch.</summary>
    public sealed class TravelRelayService : IValleyDreamsTravelApi
    {
        private const int MaxBodyBytes = 4096;
        private const int MaxAnswerBytes = 262_144;

        private static readonly HashSet<string> Routes = new(StringComparer.Ordinal)
        {
            "send", "claim", "finish", "refuse", "status", "ack", "forget"
        };

        private static readonly HttpClient Http = new()
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = MaxAnswerBytes
        };

        private readonly IMonitor _monitor;
        private readonly Func<DreamConfig> _getConfig;
        private readonly ConcurrentQueue<Action> _answers = new();

        public TravelRelayService(IMonitor monitor, Func<DreamConfig> getConfig)
        {
            _monitor = monitor;
            _getConfig = getConfig;
        }

        public bool IsTravelOnlineAvailable => TryGetBaseUrl(out _);

        public bool PostTravel(string route, string farmKey, string jsonBody, Action<string> onAnswer)
        {
            if (onAnswer == null || route == null || !Routes.Contains(route) || !IsFarmKey(farmKey) || string.IsNullOrEmpty(jsonBody)
                || Encoding.UTF8.GetByteCount(jsonBody) > MaxBodyBytes || !TryGetBaseUrl(out string baseUrl))
            {
                return false;
            }

            string url = $"{baseUrl}/trips/{route}";
            _ = Task.Run(async () =>
            {
                string answer = string.Empty;
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, url)
                    {
                        Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
                    };
                    request.Headers.TryAddWithoutValidation("X-Traveler-Token", farmKey);
                    request.Headers.TryAddWithoutValidation("User-Agent", "ValleyDreams");
                    using HttpResponseMessage response = await Http.SendAsync(request).ConfigureAwait(false);
                    string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                        answer = text;
                    else
                        _monitor.Log($"[ValleyDreams][Travel] '{route}' was not accepted ({(int)response.StatusCode}).", LogLevel.Trace);
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams][Travel] '{route}' has no connection: {ex.Message}", LogLevel.Trace);
                }
                _answers.Enqueue(() => onAnswer(answer));
            });
            return true;
        }

        /// <summary>Hands the answers over on the game thread.</summary>
        public void Pump()
        {
            while (_answers.TryDequeue(out Action? run))
            {
                try
                {
                    run();
                }
                catch (Exception ex)
                {
                    _monitor.Log($"[ValleyDreams][Travel] A mod could not use the server answer: {ex.Message}", LogLevel.Warn);
                }
            }
        }

        private static bool IsFarmKey(string? key)
        {
            if (key == null || key.Length != 64)
                return false;
            foreach (char c in key)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    return false;
            }
            return true;
        }

        /// <summary>Same rule as the rest of Valley Dreams: online enabled and an HTTPS address (plain HTTP only for this same computer, for testing).</summary>
        private bool TryGetBaseUrl(out string baseUrl)
        {
            baseUrl = string.Empty;
            DreamConfig cfg = _getConfig();
            if (!cfg.EnableOnlineSubmission || string.IsNullOrWhiteSpace(cfg.SubmissionEndpointUrl))
                return false;

            string trimmed = cfg.SubmissionEndpointUrl.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
                return false;
            if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
                return false;

            baseUrl = trimmed.TrimEnd('/');
            return true;
        }
    }
}
