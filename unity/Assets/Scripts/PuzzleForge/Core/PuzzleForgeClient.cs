using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace PuzzleForge.Core
{
    /// <summary>Typed transport error so UI can react to 401 / 429 / 503 differently.</summary>
    public class PuzzleForgeException : Exception
    {
        public long StatusCode { get; }
        public string Code { get; }

        public PuzzleForgeException(long statusCode, string code, string message) : base(message)
        {
            StatusCode = statusCode;
            Code = code;
        }

        public bool IsAuthError => StatusCode == 401 || StatusCode == 403;
        public bool IsRateLimited => StatusCode == 429;
    }

    /// <summary>
    /// Thin async wrapper over UnityWebRequest.
    ///
    /// Design notes:
    /// * one MonoBehaviour singleton, no static web calls from gameplay code;
    /// * every request carries the API key and a request id for log correlation;
    /// * 429 / 5xx / network failures are retried with linear backoff, 4xx never are;
    /// * JSON is produced/parsed with JsonUtility so the project needs no extra package.
    /// </summary>
    public class PuzzleForgeClient : MonoBehaviour
    {
        public static PuzzleForgeClient Instance { get; private set; }

        [SerializeField] private ApiConfig config;
        public ApiConfig Config => config;

        public string LastRequestId { get; private set; } = "";

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            if (config == null)
            {
                Debug.LogError("[PuzzleForge] ApiConfig is not assigned on PuzzleForgeClient.");
            }
        }

        // ------------------------------------------------------------- public API
        public Task<HealthDto> Health(CancellationToken ct = default)
            => GetAsync<HealthDto>("/v1/health", ct);

        public Task<SessionDto> StartSession(
            string playerId, string theme, int size = 5, string mode = "story", CancellationToken ct = default)
        {
            var body = new StartSessionRequest
            {
                player_id = playerId,
                mode = mode,
                size = size,
                theme = theme
            };
            return PostAsync<SessionDto>("/v1/sessions", JsonUtility.ToJson(body), ct);
        }

        public Task<SessionDto> GetSession(string sessionId, CancellationToken ct = default)
            => GetAsync<SessionDto>($"/v1/sessions/{sessionId}", ct);

        public Task<SessionDto> GetDaily(string playerId, int size = 5, CancellationToken ct = default)
            => GetAsync<SessionDto>(
                $"/v1/sessions/daily?player_id={Uri.EscapeDataString(playerId)}&size={size}", ct);

        public Task<AttemptResultDto> SubmitAnswer(
            string sessionId, string puzzleId, string answer, float timeSpentSeconds, int hintsUsed,
            CancellationToken ct = default)
        {
            var body = new AnswerSubmissionRequest
            {
                puzzle_id = puzzleId,
                answer = answer,
                time_spent_seconds = Mathf.Max(0f, timeSpentSeconds),
                hints_used = Mathf.Clamp(hintsUsed, 0, 3)
            };
            return PostAsync<AttemptResultDto>(
                $"/v1/sessions/{sessionId}/attempts", JsonUtility.ToJson(body), ct);
        }

        public Task<HintResponseDto> RequestHint(
            string sessionId, string puzzleId, int level = 0, CancellationToken ct = default)
        {
            var json = level > 0
                ? $"{{\"puzzle_id\":\"{Escape(puzzleId)}\",\"level\":{level}}}"
                : $"{{\"puzzle_id\":\"{Escape(puzzleId)}\"}}";
            return PostAsync<HintResponseDto>($"/v1/sessions/{sessionId}/hints", json, ct);
        }

        public Task<PlayerProfileDto> GetProfile(string playerId, CancellationToken ct = default)
            => GetAsync<PlayerProfileDto>($"/v1/players/{playerId}/profile", ct);

        public Task<RecommendationResponseDto> GetRecommendations(
            string playerId, int limit = 5, CancellationToken ct = default)
            => GetAsync<RecommendationResponseDto>(
                $"/v1/players/{playerId}/recommendations?limit={limit}", ct);

        /// <summary>Used by the telemetry buffer, which builds its own JSON payloads.</summary>
        public Task<string> PostRaw(string path, string json, CancellationToken ct = default)
            => SendAsync("POST", path, json, ct);

        /// <summary>Raw GET for callers that parse the response themselves (e.g. HttpRunApi).</summary>
        public Task<string> GetRaw(string path, CancellationToken ct = default)
            => SendAsync("GET", path, null, ct);

        /// <summary>Allow runtime-created clients (Run scene) to receive their config in code.</summary>
        public void SetConfig(ApiConfig value)
        {
            config = value;
        }

        // ------------------------------------------------------------- internals
        private Task<T> GetAsync<T>(string path, CancellationToken ct)
            => SendAndParse<T>("GET", path, null, ct);

        private Task<T> PostAsync<T>(string path, string json, CancellationToken ct)
            => SendAndParse<T>("POST", path, json, ct);

        private async Task<T> SendAndParse<T>(string method, string path, string body, CancellationToken ct)
        {
            var text = await SendAsync(method, path, body, ct);
            try
            {
                return JsonUtility.FromJson<T>(text);
            }
            catch (Exception exception)
            {
                throw new PuzzleForgeException(200, "parse_error",
                    $"failed to parse response for {path}: {exception.Message}");
            }
        }

        private async Task<string> SendAsync(string method, string path, string body, CancellationToken ct)
        {
            if (config == null)
            {
                throw new PuzzleForgeException(0, "no_config", "ApiConfig is missing");
            }
            if (string.IsNullOrWhiteSpace(config.apiKey))
            {
                throw new PuzzleForgeException(401, "missing_key", "ApiConfig.apiKey is empty");
            }

            var url = config.Url(path);
            var retries = Mathf.Max(0, config.maxRetries);
            for (var attempt = 0; attempt <= retries; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                using (var request = new UnityWebRequest(url, method))
                {
                    request.downloadHandler = new DownloadHandlerBuffer();
                    request.timeout = config.timeoutSeconds;
                    request.SetRequestHeader("Accept", "application/json");
                    request.SetRequestHeader("X-API-Key", config.apiKey);
                    request.SetRequestHeader("X-Request-ID", Guid.NewGuid().ToString("N").Substring(0, 16));

                    if (!string.IsNullOrEmpty(body))
                    {
                        var bytes = Encoding.UTF8.GetBytes(body);
                        request.uploadHandler = new UploadHandlerRaw(bytes);
                        request.SetRequestHeader("Content-Type", "application/json");
                    }

                    var operation = request.SendWebRequest();
                    while (!operation.isDone)
                    {
                        ct.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }

                    LastRequestId = request.GetResponseHeader("X-Request-ID") ?? "";
                    var text = request.downloadHandler != null ? request.downloadHandler.text : "";
                    var status = request.responseCode;

                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        return text;
                    }

                    var retryable = request.result == UnityWebRequest.Result.ConnectionError
                                    || status == 429
                                    || status >= 500;
                    var error = ParseError(text, status);

                    if (!retryable || attempt == retries)
                    {
                        throw error;
                    }

                    Debug.LogWarning($"[PuzzleForge] {method} {path} failed ({status}), retrying " +
                                     $"{attempt + 1}/{retries}");
                    await Task.Delay(400 * (attempt + 1), ct);
                }
            }

            throw new PuzzleForgeException(0, "unreachable", "request loop exhausted");
        }

        private static PuzzleForgeException ParseError(string text, long status)
        {
            try
            {
                var envelope = JsonUtility.FromJson<ApiErrorEnvelope>(text);
                if (envelope != null && envelope.error != null)
                {
                    return new PuzzleForgeException(status, envelope.error.code, envelope.error.message);
                }
            }
            catch (Exception)
            {
                // fall through to a generic error
            }
            var message = string.IsNullOrEmpty(text) ? "request failed" : text;
            return new PuzzleForgeException(status, "http_error", message);
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
