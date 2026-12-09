using UnityEngine;

namespace PuzzleForge.Core
{
    /// <summary>
    /// Connection settings for the PuzzleForge backend.
    /// Create one asset via Assets > Create > PuzzleForge > Api Config and
    /// assign it to <see cref="PuzzleForgeClient"/> in the scene.
    /// </summary>
    [CreateAssetMenu(menuName = "PuzzleForge/Api Config", fileName = "ApiConfig")]
    public class ApiConfig : ScriptableObject
    {
        [Header("Backend")]
        [Tooltip("No trailing slash. Local dev: http://127.0.0.1:8077")]
        public string baseUrl = "http://127.0.0.1:8077";

        [Tooltip("Unity client key issued by /v1/admin/keys (role: unity-client).")]
        public string apiKey = "";

        [Header("Networking")]
        [Range(5, 120)] public int timeoutSeconds = 30;
        [Range(0, 5)] public int maxRetries = 2;

        [Header("Product")]
        public string playerId = "player-local";
        public string defaultTheme = "古墓探险";
        [Range(1, 10)] public int sessionSize = 5;

        /// <summary>Queue telemetry locally and flush it when the network allows.</summary>
        public bool bufferTelemetryOffline = true;

        public string Url(string path)
        {
            return baseUrl.TrimEnd('/') + path;
        }
    }
}
