using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using PuzzleForge.Core;
using UnityEngine;

namespace PuzzleForge.Telemetry
{
    /// <summary>
    /// Batches gameplay events and flushes them to POST /v1/events.
    ///
    /// * one HTTP request per <see cref="flushInterval"/> seconds, not per event;
    /// * events survive app restarts via PlayerPrefs (bounded queue);
    /// * telemetry is best-effort: a failure never blocks or breaks gameplay.
    ///
    /// Event names used by the game: session_started, puzzle_viewed, hint_viewed,
    /// answer_submitted, answer_correct, answer_wrong, session_completed,
    /// level_abandoned.
    /// </summary>
    public class TelemetryBuffer : MonoBehaviour
    {
        private const string PendingKey = "puzzleforge.pending_events";
        private const int MaxPending = 120;

        [SerializeField] private PuzzleForgeClient client;
        [SerializeField] private float flushInterval = 15f;
        [SerializeField] private int maxBatchSize = 20;

        private readonly List<string> _pending = new List<string>();
        private string _playerId = "player-local";
        private Coroutine _loop;

        public int PendingCount => _pending.Count;

        private void Awake()
        {
            LoadPending();
        }

        public void Configure(string playerId)
        {
            if (!string.IsNullOrEmpty(playerId))
            {
                _playerId = playerId;
            }
        }

        /// <summary>Allow runtime-created buffers (Run scene) to receive their client in code.</summary>
        public void BindClient(PuzzleForgeClient value)
        {
            client = value;
        }

        /// <summary>
        /// Track a Run-loop event (contract §7). run_id / day / cycle are top-level
        /// optional fields; payload is a pre-built JSON object string.
        /// </summary>
        public void TrackRunEvent(string name, string runId, int day, int cycle, string payloadJson)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }
            var builder = new StringBuilder(320);
            builder.Append('{');
            builder.Append("\"name\":\"").Append(JsonEscape(name)).Append("\",");
            builder.Append("\"player_id\":\"").Append(JsonEscape(_playerId)).Append("\",");
            if (!string.IsNullOrEmpty(runId))
            {
                builder.Append("\"run_id\":\"").Append(JsonEscape(runId)).Append("\",");
            }
            if (day > 0)
            {
                builder.Append("\"day\":").Append(day).Append(',');
            }
            if (cycle > 0)
            {
                builder.Append("\"cycle\":").Append(cycle).Append(',');
            }
            builder.Append("\"payload\":").Append(string.IsNullOrEmpty(payloadJson) ? "{}" : payloadJson);
            builder.Append('}');

            _pending.Add(builder.ToString());
            Trim();
            PersistPending();
            if (_pending.Count >= maxBatchSize && client != null && isActiveAndEnabled)
            {
                StartCoroutine(Flush());
            }
        }

        private void OnEnable()
        {
            if (_loop == null)
            {
                _loop = StartCoroutine(FlushLoop());
            }
        }

        private void OnDisable()
        {
            if (_loop != null)
            {
                StopCoroutine(_loop);
                _loop = null;
            }
            PersistPending();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                PersistPending();
            }
        }

        private void OnApplicationQuit()
        {
            PersistPending();
        }

        // ------------------------------------------------------------------ track
        public void Track(string name, string sessionId = null, string puzzleId = null,
            string payloadJson = "{}")
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }
            var builder = new StringBuilder(256);
            builder.Append('{');
            builder.Append("\"name\":\"").Append(JsonEscape(name)).Append("\",");
            builder.Append("\"player_id\":\"").Append(JsonEscape(_playerId)).Append("\",");
            if (!string.IsNullOrEmpty(sessionId))
            {
                builder.Append("\"session_id\":\"").Append(JsonEscape(sessionId)).Append("\",");
            }
            if (!string.IsNullOrEmpty(puzzleId))
            {
                builder.Append("\"puzzle_id\":\"").Append(JsonEscape(puzzleId)).Append("\",");
            }
            builder.Append("\"payload\":").Append(string.IsNullOrEmpty(payloadJson) ? "{}" : payloadJson);
            builder.Append('}');

            _pending.Add(builder.ToString());
            Trim();
            PersistPending();
        }

        public void TrackAnswer(string sessionId, string puzzleId, bool correct, float seconds, int hintsUsed)
        {
            var payload = $"{{\"correct\":{(correct ? "true" : "false")}," +
                          $"\"seconds\":{seconds:F1},\"hints_used\":{hintsUsed}}}";
            Track(correct ? "answer_correct" : "answer_wrong", sessionId, puzzleId, payload);
        }

        // ------------------------------------------------------------------ flush
        private IEnumerator FlushLoop()
        {
            while (true)
            {
                yield return new WaitForSecondsRealtime(Mathf.Max(3f, flushInterval));
                yield return Flush();
            }
        }

        public IEnumerator Flush()
        {
            if (_pending.Count == 0 || client == null)
            {
                yield break;
            }

            var batch = new List<string>();
            var take = Mathf.Min(maxBatchSize, _pending.Count);
            batch.AddRange(_pending.GetRange(0, take));

            var body = "{\"events\":[" + string.Join(",", batch) + "]}";
            var task = client.PostRaw("/v1/events", body);

            while (!task.IsCompleted)
            {
                yield return null;
            }

            if (task.IsFaulted)
            {
                Debug.LogWarning("[PuzzleForge] telemetry flush failed; keeping events buffered. " +
                                 task.Exception?.GetBaseException().Message);
                yield break;
            }

            _pending.RemoveRange(0, take);
            PersistPending();
        }

        // ------------------------------------------------------------ persistence
        private void Trim()
        {
            while (_pending.Count > MaxPending)
            {
                _pending.RemoveAt(0);
            }
        }

        private void PersistPending()
        {
            try
            {
                PlayerPrefs.SetString(PendingKey, string.Join("\u241E", _pending));
                PlayerPrefs.Save();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[PuzzleForge] could not persist telemetry: {exception.Message}");
            }
        }

        private void LoadPending()
        {
            var raw = PlayerPrefs.GetString(PendingKey, string.Empty);
            if (string.IsNullOrEmpty(raw))
            {
                return;
            }
            _pending.Clear();
            _pending.AddRange(raw.Split('\u241E'));
            Trim();
        }

        public static string JsonEscape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            return value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\n", "\\n")
                .Replace("\r", "\\r")
                .Replace("\t", "\\t");
        }
    }
}
