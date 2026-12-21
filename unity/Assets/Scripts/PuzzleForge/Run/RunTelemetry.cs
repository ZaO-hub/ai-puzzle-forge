using System;
using System.Collections.Generic;
using System.Text;
using PuzzleForge.Night;
using PuzzleForge.Telemetry;

namespace PuzzleForge.Run
{
    /// <summary>One emitted event, kept for tests / debugging even in Mock mode.</summary>
    public class RunEventRecord
    {
        public string name;
        public string run_id;
        public int day;
        public int cycle;
        public string payload_json;
    }

    /// <summary>
    /// Serializable subset of the per-day counters. Cached with the day so resuming
    /// the same day (including a completed snapshot) keeps the correct metrics.
    /// </summary>
    [Serializable]
    public class RunTelemetryState
    {
        public float duration_seconds;
        public bool duration_captured;
        public int puzzle_solved;
        public int hint_levels_used;
        public int wrong_attempts;
        public int item_interactions;
        public int investigations_done;
        public string[] solved_mechanisms = new string[0];
        public string[] clicked_inspect = new string[0];
    }

    /// <summary>
    /// M2 telemetry: maps Stage M1 SceneEvents to contract §7 events, computes the
    /// daily metrics from the same stream, and forwards events to TelemetryBuffer
    /// (15s / 20-event batches, offline persistence) when a backend client exists.
    /// </summary>
    public class RunTelemetry
    {
        private readonly List<RunEventRecord> _events = new List<RunEventRecord>();
        private TelemetryBuffer _buffer;
        private string _playerId = "player-local";

        private string _runId = "";
        private int _day;
        private int _cycle;
        private SceneScript _script;
        private SceneRuntime _runtime;

        private DayMetrics _metrics = new DayMetrics();
        private readonly HashSet<string> _solved = new HashSet<string>();
        private readonly HashSet<string> _clickedInspect = new HashSet<string>();
        private readonly Dictionary<string, string> _hotspotRoom = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _hotspotKind = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _mechanismType = new Dictionary<string, string>();

        private DateTime _dayStartedAtUtc;
        private float _elapsedBeforeResume;
        private bool _durationCaptured;
        private string _pendingAfterMechanismId;
        private DateTime _pendingSolvedAtUtc;

        public IList<RunEventRecord> Events { get { return _events; } }
        public DayMetrics Metrics { get { return _metrics; } }
        public string RunId { get { return _runId; } }
        public int Day { get { return _day; } }
        public int Cycle { get { return _cycle; } }

        public void Configure(TelemetryBuffer buffer, string playerId)
        {
            _buffer = buffer;
            if (!string.IsNullOrEmpty(playerId))
            {
                _playerId = playerId;
            }
        }

        /// <summary>Set the run id/day/cycle for events emitted before a day starts (e.g. ending recovery).</summary>
        public void SetRunContext(string runId, int day = 0, int cycle = 0)
        {
            if (!string.IsNullOrEmpty(runId))
            {
                _runId = runId;
            }
            if (day > 0)
            {
                _day = day;
            }
            if (cycle > 0)
            {
                _cycle = cycle;
            }
        }

        public void BeginDay(string runId, int day, int cycle, SceneScript script, SceneRuntime runtime)
        {
            _runId = runId ?? "";
            _day = day;
            _cycle = cycle;
            _script = script;
            _runtime = runtime;
            _metrics = new DayMetrics();
            _clickedInspect.Clear();
            _solved.Clear();
            _hotspotRoom.Clear();
            _hotspotKind.Clear();
            _mechanismType.Clear();

            _metrics.puzzle_total = script != null && script.mechanisms != null
                ? Math.Max(1, script.mechanisms.Length)
                : 1;
            _metrics.investigations_total = CountInspectHotspots(script);

            if (script != null)
            {
                if (script.rooms != null)
                {
                    for (var r = 0; r < script.rooms.Length; r++)
                    {
                        var room = script.rooms[r];
                        if (room == null || room.hotspots == null)
                        {
                            continue;
                        }
                        for (var h = 0; h < room.hotspots.Length; h++)
                        {
                            var hotspot = room.hotspots[h];
                            if (hotspot == null || string.IsNullOrEmpty(hotspot.id))
                            {
                                continue;
                            }
                            _hotspotRoom[hotspot.id] = room.id ?? "";
                            _hotspotKind[hotspot.id] = hotspot.kind ?? "";
                        }
                    }
                }
                if (script.mechanisms != null)
                {
                    for (var i = 0; i < script.mechanisms.Length; i++)
                    {
                        var mechanism = script.mechanisms[i];
                        if (mechanism != null && !string.IsNullOrEmpty(mechanism.id))
                        {
                            _mechanismType[mechanism.id] = mechanism.type ?? "";
                        }
                    }
                }
            }

            _dayStartedAtUtc = DateTime.UtcNow;
            _elapsedBeforeResume = 0f;
            _durationCaptured = false;
            _pendingAfterMechanismId = null;
            _pendingSolvedAtUtc = DateTime.MinValue;
        }

        /// <summary>
        /// Snapshot the counters for the save cache. Duration is the accumulated
        /// active play time for this day (downtime between sessions is not counted).
        /// </summary>
        public RunTelemetryState ExportState()
        {
            return new RunTelemetryState
            {
                duration_seconds = _durationCaptured ? _metrics.duration_seconds : Round1(ElapsedSeconds()),
                duration_captured = _durationCaptured,
                puzzle_solved = _solved.Count,
                hint_levels_used = _metrics.hint_levels_used,
                wrong_attempts = _metrics.wrong_attempts,
                item_interactions = _metrics.item_interactions,
                investigations_done = _clickedInspect.Count,
                solved_mechanisms = new List<string>(_solved).ToArray(),
                clicked_inspect = new List<string>(_clickedInspect).ToArray()
            };
        }

        /// <summary>
        /// Restore counters after BeginDay when the same day is resumed from cache.
        /// Does not emit any events; M1's SceneState restore is separate.
        /// </summary>
        public void ImportState(RunTelemetryState state)
        {
            if (state == null)
            {
                return;
            }
            _dayStartedAtUtc = DateTime.UtcNow;
            _elapsedBeforeResume = Math.Max(0f, state.duration_seconds);
            _durationCaptured = state.duration_captured;
            _metrics.duration_seconds = state.duration_captured ? state.duration_seconds : 0f;
            _metrics.hint_levels_used = state.hint_levels_used;
            _metrics.wrong_attempts = state.wrong_attempts;
            _metrics.item_interactions = state.item_interactions;

            _solved.Clear();
            if (state.solved_mechanisms != null)
            {
                for (var i = 0; i < state.solved_mechanisms.Length; i++)
                {
                    if (!string.IsNullOrEmpty(state.solved_mechanisms[i]))
                    {
                        _solved.Add(state.solved_mechanisms[i]);
                    }
                }
            }
            _metrics.puzzle_solved = _solved.Count;

            _clickedInspect.Clear();
            if (state.clicked_inspect != null)
            {
                for (var i = 0; i < state.clicked_inspect.Length; i++)
                {
                    if (!string.IsNullOrEmpty(state.clicked_inspect[i]))
                    {
                        _clickedInspect.Add(state.clicked_inspect[i]);
                    }
                }
            }
            _pendingAfterMechanismId = null;
            _pendingSolvedAtUtc = DateTime.MinValue;
        }

        // --------------------------------------------------------- lifecycle events

        public void TrackRunStarted(string runId, string playerId)
        {
            var payload = "{\"player_id\":" + RunJson.Quote(string.IsNullOrEmpty(playerId) ? _playerId : playerId) + "}";
            EmitFor("run_started", string.IsNullOrEmpty(runId) ? _runId : runId, 0, 0, payload);
        }

        public void TrackDayStarted(DayPayload payload)
        {
            if (payload == null)
            {
                return;
            }
            var script = payload.script;
            var payloadJson = "{\"tier\":" + payload.tier +
                              ",\"script_id\":" + RunJson.Quote(script == null ? "" : script.script_id) +
                              ",\"template_id\":" + RunJson.Quote(script == null ? "" : script.template_id) + "}";
            Emit("day_started", payloadJson);
        }

        public void TrackSurveyAnswered(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }
            Emit("survey_answered", "{\"value\":" + RunJson.Quote(value) + "}");
        }

        public void TrackDayCompleted(DayResult result, float durationSeconds)
        {
            if (result == null)
            {
                return;
            }
            var payload = "{\"score\":" + RunJson.Num1(result.score) +
                          ",\"duration_seconds\":" + RunJson.Num1(durationSeconds) +
                          ",\"lives_after\":" + result.lives_after +
                          ",\"tier\":" + result.tier + "}";
            Emit("day_completed", payload);
        }

        public void TrackCycleSummaryViewed(CycleResult cycle)
        {
            if (cycle == null)
            {
                return;
            }
            var payload = "{\"cycle\":" + cycle.cycle +
                          ",\"average\":" + RunJson.Num1(cycle.average) +
                          ",\"passed\":" + RunJson.Bool(cycle.passed) + "}";
            Emit("cycle_summary_viewed", payload);
        }

        public void TrackEndingTriggered(EndingInfo ending)
        {
            if (ending == null)
            {
                return;
            }
            var payload = "{\"ending_id\":" + RunJson.Quote(ending.ending_id) +
                          ",\"cycles_passed\":" + ending.cycles_passed +
                          ",\"day\":" + ending.day + "}";
            Emit("ending_triggered", payload);
        }

        // ------------------------------------------------------------ scene events

        public void HandleSceneEvent(SceneEvent ev)
        {
            if (ev == null || string.IsNullOrEmpty(ev.type))
            {
                return;
            }

            switch (ev.type)
            {
                case "hotspot_clicked":
                {
                    var room = Get(_hotspotRoom, ev.hotspot_id);
                    var kind = Get(_hotspotKind, ev.hotspot_id);
                    var payload = "{\"room_id\":" + RunJson.Quote(room) +
                                  ",\"hotspot_id\":" + RunJson.Quote(ev.hotspot_id) +
                                  ",\"kind\":" + RunJson.Quote(kind) +
                                  ",\"selected_item\":" + RunJson.Quote(ev.item_id) + "}";
                    Emit("hotspot_clicked", payload);
                    if (kind == "inspect" && !string.IsNullOrEmpty(ev.hotspot_id))
                    {
                        _clickedInspect.Add(ev.hotspot_id);
                    }
                    if (!string.IsNullOrEmpty(_pendingAfterMechanismId))
                    {
                        var seconds = (float)(DateTime.UtcNow - _pendingSolvedAtUtc).TotalSeconds;
                        if (seconds < 0f) seconds = 0f;
                        var after = _pendingAfterMechanismId;
                        _pendingAfterMechanismId = null;
                        Emit("post_solve_investigation",
                            "{\"after_mechanism_id\":" + RunJson.Quote(after) +
                            ",\"hotspot_id\":" + RunJson.Quote(ev.hotspot_id) +
                            ",\"seconds_on_hotspot\":" + RunJson.Num1(seconds) + "}");
                    }
                    break;
                }
                case "item_picked":
                {
                    Emit("item_picked",
                        "{\"item_id\":" + RunJson.Quote(ev.item_id) +
                        ",\"hotspot_id\":" + RunJson.Quote(ev.hotspot_id) + "}");
                    break;
                }
                case "item_used":
                {
                    _metrics.item_interactions++;
                    Emit("item_used",
                        "{\"item_id\":" + RunJson.Quote(ev.item_id) +
                        ",\"hotspot_id\":" + RunJson.Quote(ev.hotspot_id) +
                        ",\"accepted\":" + RunJson.Bool(ev.correct) + "}");
                    break;
                }
                case "mechanism_attempt":
                {
                    if (!ev.correct)
                    {
                        _metrics.wrong_attempts++;
                    }
                    var type = Get(_mechanismType, ev.mechanism_id);
                    Emit("mechanism_attempt",
                        "{\"mechanism_id\":" + RunJson.Quote(ev.mechanism_id) +
                        ",\"type\":" + RunJson.Quote(type) +
                        ",\"correct\":" + RunJson.Bool(ev.correct) +
                        ",\"attempt_no\":" + ev.value + "}");
                    break;
                }
                case "mechanism_solved":
                {
                    if (!string.IsNullOrEmpty(ev.mechanism_id))
                    {
                        _solved.Add(ev.mechanism_id);
                    }
                    _metrics.puzzle_solved = _solved.Count;
                    _pendingAfterMechanismId = ev.mechanism_id;
                    _pendingSolvedAtUtc = DateTime.UtcNow;
                    var type = Get(_mechanismType, ev.mechanism_id);
                    var hintsSoFar = _runtime != null ? _runtime.HintsUsed : _metrics.hint_levels_used;
                    var payload = "{\"mechanism_id\":" + RunJson.Quote(ev.mechanism_id) +
                                  ",\"type\":" + RunJson.Quote(type) +
                                  ",\"duration_seconds\":" + RunJson.Num1(ev.seconds) +
                                  ",\"hints_used\":" + hintsSoFar +
                                  ",\"wrong_attempts\":" + Math.Max(0, ev.value - 1) + "}";
                    Emit("mechanism_solved", payload);
                    break;
                }
                case "hint_opened":
                {
                    if (ev.value > _metrics.hint_levels_used)
                    {
                        _metrics.hint_levels_used = ev.value;
                    }
                    Emit("hint_opened", "{\"level\":" + ev.value + "}");
                    break;
                }
                case "day_completed":
                {
                    _durationCaptured = true;
                    _metrics.duration_seconds = Round1(ElapsedSeconds());
                    // The public day_completed event (score/lives) is emitted after
                    // /complete returns; see TrackDayCompleted.
                    break;
                }
            }
        }

        // ---------------------------------------------------------------- metrics

        public DayMetrics BuildMetrics()
        {
            var result = new DayMetrics
            {
                duration_seconds = _durationCaptured
                    ? _metrics.duration_seconds
                    : Round1(ElapsedSeconds()),
                puzzle_total = _metrics.puzzle_total,
                puzzle_solved = _solved.Count,
                hint_levels_used = _metrics.hint_levels_used,
                wrong_attempts = _metrics.wrong_attempts,
                item_interactions = _metrics.item_interactions,
                investigations_total = _metrics.investigations_total,
                investigations_done = _clickedInspect.Count,
                abandoned = false
            };
            return result;
        }

        /// <summary>Abandoned night: only the flag is set, every other metric is 0.</summary>
        public DayMetrics BuildAbandonedMetrics()
        {
            return new DayMetrics { abandoned = true };
        }

        // ----------------------------------------------------------------- helpers

        private void Emit(string name, string payloadJson)
        {
            EmitFor(name, _runId, _day, _cycle, payloadJson);
        }

        private void EmitFor(string name, string runId, int day, int cycle, string payloadJson)
        {
            _events.Add(new RunEventRecord
            {
                name = name,
                run_id = runId ?? "",
                day = day,
                cycle = cycle,
                payload_json = payloadJson ?? "{}"
            });
            if (_buffer != null)
            {
                _buffer.TrackRunEvent(name, runId, day, cycle, payloadJson);
            }
        }

        private static string Get(Dictionary<string, string> map, string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return "";
            }
            string value;
            return map.TryGetValue(key, out value) ? value : "";
        }

        private static int CountInspectHotspots(SceneScript script)
        {
            if (script == null || script.rooms == null)
            {
                return 0;
            }
            var count = 0;
            for (var r = 0; r < script.rooms.Length; r++)
            {
                var room = script.rooms[r];
                if (room == null || room.hotspots == null)
                {
                    continue;
                }
                for (var h = 0; h < room.hotspots.Length; h++)
                {
                    var hotspot = room.hotspots[h];
                    if (hotspot != null && hotspot.kind == "inspect")
                    {
                        count++;
                    }
                }
            }
            return count;
        }

        private float ElapsedSeconds()
        {
            var elapsed = _elapsedBeforeResume + (float)(DateTime.UtcNow - _dayStartedAtUtc).TotalSeconds;
            return elapsed < 0f ? 0f : elapsed;
        }

        private static float Round1(float value)
        {
            return (float)Math.Round(value, 1, MidpointRounding.AwayFromZero);
        }
    }
}
