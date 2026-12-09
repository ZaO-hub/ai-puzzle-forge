using System;
using System.Collections;
using System.Collections.Generic;
using PuzzleForge.Core;
using UnityEngine;

namespace PuzzleForge.Runtime
{
    /// <summary>
    /// Offline resilience for a mobile / unstable-network audience.
    ///
    /// * caches the last generated session so the game opens instantly even
    ///   without a network;
    /// * queues unsent answers and replays them once connectivity returns;
    /// * all state lives in PlayerPrefs (swap for a local SQLite if the queue
    ///   needs to grow beyond a few dozen entries).
    /// </summary>
    public class OfflineCache : MonoBehaviour
    {
        private const string SessionKey = "puzzleforge.cached_session";
        private const string AttemptsKey = "puzzleforge.pending_attempts";
        private const int MaxAttempts = 50;

        [SerializeField] private PuzzleForgeClient client;
        [SerializeField] private float retryIntervalSeconds = 30f;

        private readonly List<string> _pending = new List<string>();

        public int PendingAttempts => _pending.Count;

        private void Awake()
        {
            LoadPending();
        }

        private void Start()
        {
            StartCoroutine(FlushLoop());
        }

        // -------------------------------------------------------------- session
        public void SaveSession(SessionDto session)
        {
            if (session == null)
            {
                return;
            }
            try
            {
                PlayerPrefs.SetString(SessionKey, JsonUtility.ToJson(session));
                PlayerPrefs.Save();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[PuzzleForge] could not cache session: {exception.Message}");
            }
        }

        public SessionDto LoadSession()
        {
            var raw = PlayerPrefs.GetString(SessionKey, string.Empty);
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }
            try
            {
                return JsonUtility.FromJson<SessionDto>(raw);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public void CompletePuzzle(string puzzleId)
        {
            // The server is authoritative; the cache only needs to stop showing
            // an already solved puzzle after an offline restart.
            var session = LoadSession();
            if (session == null || session.puzzle_ids == null)
            {
                return;
            }
            var remaining = new List<string>();
            foreach (var id in session.puzzle_ids)
            {
                if (id != puzzleId)
                {
                    remaining.Add(id);
                }
            }
            session.puzzle_ids = remaining.ToArray();
            SaveSession(session);
        }

        // -------------------------------------------------------------- attempts
        public void QueueAttempt(string sessionId, string puzzleId, string answer, float seconds, int hintsUsed)
        {
            var entry = "{" +
                        $"\"session_id\":\"{Telemetry.TelemetryBuffer.JsonEscape(sessionId)}\"," +
                        $"\"puzzle_id\":\"{Telemetry.TelemetryBuffer.JsonEscape(puzzleId)}\"," +
                        $"\"answer\":\"{Telemetry.TelemetryBuffer.JsonEscape(answer)}\"," +
                        $"\"time_spent_seconds\":{Mathf.Max(0f, seconds):F1}," +
                        $"\"hints_used\":{Mathf.Clamp(hintsUsed, 0, 3)}" +
                        "}";
            _pending.Add(entry);
            while (_pending.Count > MaxAttempts)
            {
                _pending.RemoveAt(0);
            }
            Persist();
        }

        private IEnumerator FlushLoop()
        {
            while (true)
            {
                yield return new WaitForSecondsRealtime(Mathf.Max(5f, retryIntervalSeconds));
                yield return FlushPending();
            }
        }

        public IEnumerator FlushPending()
        {
            if (client == null || _pending.Count == 0)
            {
                yield break;
            }

            var remaining = new List<string>(_pending);
            foreach (var entry in _pending)
            {
                var sessionId = Extract(entry, "session_id");
                var body = StripSession(entry);
                if (string.IsNullOrEmpty(sessionId))
                {
                    remaining.Remove(entry);
                    continue;
                }

                var task = client.PostRaw($"/v1/sessions/{sessionId}/attempts", body);
                while (!task.IsCompleted)
                {
                    yield return null;
                }

                if (task.IsFaulted)
                {
                    // keep this and the rest queued for the next attempt
                    break;
                }
                remaining.Remove(entry);
            }

            _pending.Clear();
            _pending.AddRange(remaining);
            Persist();
        }

        // ------------------------------------------------------------ internals
        private static string StripSession(string entry)
        {
            var start = entry.IndexOf("\"session_id\":\"", StringComparison.Ordinal);
            if (start < 0)
            {
                return entry;
            }
            var valueStart = start + "\"session_id\":\"".Length;
            var valueEnd = entry.IndexOf('"', valueStart);
            if (valueEnd < 0)
            {
                return entry;
            }
            var after = valueEnd + 1;
            if (after < entry.Length && entry[after] == ',')
            {
                after++;
            }
            return entry.Substring(0, start) + entry.Substring(after);
        }

        private static string Extract(string entry, string key)
        {
            var marker = "\"" + key + "\":\"";
            var start = entry.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                return string.Empty;
            }
            start += marker.Length;
            var end = entry.IndexOf('"', start);
            return end > start ? entry.Substring(start, end - start) : string.Empty;
        }

        private void Persist()
        {
            PlayerPrefs.SetString(AttemptsKey, string.Join("\u241E", _pending));
            PlayerPrefs.Save();
        }

        private void LoadPending()
        {
            var raw = PlayerPrefs.GetString(AttemptsKey, string.Empty);
            if (string.IsNullOrEmpty(raw))
            {
                return;
            }
            _pending.Clear();
            _pending.AddRange(raw.Split('\u241E'));
        }
    }
}
