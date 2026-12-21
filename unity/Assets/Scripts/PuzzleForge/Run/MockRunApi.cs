using System;
using System.Globalization;
using System.Threading.Tasks;
using PuzzleForge.Core;
using PuzzleForge.Night;
using UnityEngine;

namespace PuzzleForge.Run
{
    /// <summary>Mock API configuration loaded from Resources/run_mock/mock_config.json.</summary>
    [Serializable]
    public class MockRunConfig
    {
        // auto | pass_all | force_end_1 | force_end_2 | force_end_3 | force_end_4
        public string mode = "auto";
        public string[] script_resources = new string[]
        {
            "night_scripts/night1",
            "night_scripts/example_multirooms"
        };
    }

    [Serializable]
    public class MockRunRecord
    {
        public RunState state = new RunState();
        public float[] day_scores = new float[0];
        public int[] day_tiers = new int[0];
        public string[] day_surveys = new string[0];
        public int cycles_passed;
        public int last_completed_day;
        public string last_response_json;
    }

    /// <summary>
    /// Local implementation of the Run API for development and tests. It mirrors the
    /// server rules (score, lives, cycle pass, Elo/tier, endings) closely enough to
    /// exercise the complete 15-day loop and all four endings without the backend.
    /// State is persisted in PlayerPrefs so a process restart can resume a mock run.
    /// </summary>
    public class MockRunApi : IRunApi
    {
        private const int LivesStart = 3;
        private const float Threshold = 60f;

        private readonly MockRunConfig _config;

        public MockRunConfig Config { get { return _config; } }

        public MockRunApi() : this("run_mock/mock_config", null)
        {
        }

        public MockRunApi(string configResourcePath) : this(configResourcePath, null)
        {
        }

        public MockRunApi(string configResourcePath, string modeOverride)
        {
            _config = LoadConfig(configResourcePath);
            if (!string.IsNullOrEmpty(modeOverride))
            {
                _config.mode = modeOverride;
            }
        }

        public static MockRunConfig LoadConfig(string resourcePath)
        {
            var config = new MockRunConfig();
            if (string.IsNullOrEmpty(resourcePath))
            {
                return config;
            }
            var asset = Resources.Load<TextAsset>(resourcePath);
            if (asset == null)
            {
                return config;
            }
            try
            {
                var parsed = JsonUtility.FromJson<MockRunConfig>(asset.text);
                if (parsed != null)
                {
                    config = parsed;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PuzzleForge] Invalid mock run config: " + exception.Message);
            }
            if (config.script_resources == null || config.script_resources.Length == 0)
            {
                config.script_resources = new[] { "night_scripts/night1" };
            }
            if (string.IsNullOrEmpty(config.mode))
            {
                config.mode = "auto";
            }
            return config;
        }

        // ------------------------------------------------------------------ IRunApi

        public Task<RunState> CreateRun(string playerId)
        {
            var now = NowIso();
            var record = new MockRunRecord
            {
                state = new RunState
                {
                    run_id = "mock_run_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                    player_id = string.IsNullOrEmpty(playerId) ? "player-local" : playerId,
                    status = "active",
                    ending_id = null,
                    day = 1,
                    cycle = 1,
                    lives = LivesStart,
                    tier = 1,
                    skill_rating = 1200f,
                    cycle_scores = new float[0],
                    tier_curve = new[] { 1 },
                    created_at = now,
                    updated_at = now
                },
                day_scores = new float[0],
                day_tiers = new int[0],
                day_surveys = new string[0],
                cycles_passed = 0,
                last_completed_day = 0,
                last_response_json = ""
            };
            SaveRecord(record);
            return Task.FromResult(record.state);
        }

        public Task<RunState> GetRun(string runId)
        {
            var record = LoadRecord(runId);
            return Task.FromResult(record.state);
        }

        public Task<DayPayload> GetDay(string runId, int day)
        {
            var record = RequireRecord(runId);
            var state = record.state;
            if (state.status != "active")
            {
                throw new PuzzleForgeException(409, "run_ended", "run has ended");
            }
            if (day != state.day)
            {
                throw new PuzzleForgeException(409, "day_mismatch",
                    "requested day " + day + " but run is on day " + state.day);
            }

            var script = LoadDayScript(day);
            script.day = day;
            script.cycle = state.cycle;
            script.tier = state.tier;
            return Task.FromResult(new DayPayload
            {
                run_id = runId,
                day = day,
                cycle = state.cycle,
                tier = state.tier,
                script = script,
                already_completed = false
            });
        }

        public Task<DayCompleteResponse> CompleteDay(string runId, int day, DayMetrics metrics, string survey)
        {
            var record = RequireRecord(runId);
            var state = record.state;

            // Idempotency: repeating the last (run_id, day) returns the same response.
            if (record.last_completed_day == day && !string.IsNullOrEmpty(record.last_response_json))
            {
                var stored = JsonUtility.FromJson<DayCompleteResponse>(record.last_response_json);
                return Task.FromResult(NormalizeStoredResponse(stored));
            }
            if (state.status != "active")
            {
                throw new PuzzleForgeException(409, "run_ended", "run has ended");
            }
            if (day != state.day)
            {
                throw new PuzzleForgeException(409, "day_mismatch",
                    "requested day " + day + " but run is on day " + state.day);
            }
            if (metrics == null)
            {
                metrics = new DayMetrics();
            }

            var script = LoadDayScript(day);
            var expected = script.estimated_seconds > 0 ? script.estimated_seconds : 300;
            DayComponents components;
            var score = ComputeScore(metrics, expected, out components);
            score = ApplyForcedScore(day, metrics, score);

            var currentTier = state.tier;
            var livesBefore = state.lives;
            var lostLife = metrics.abandoned || score < 50f;
            var livesAfter = Mathf.Max(0, livesBefore + (lostLife ? -1 : 0));

            EnsureDayArrays(record, day);
            record.day_scores[day - 1] = score;
            record.day_tiers[day - 1] = currentTier;
            record.day_surveys[day - 1] = string.IsNullOrEmpty(survey) ? "" : survey;

            var nextTier = ComputeNextTier(state, record, day, score, survey);

            CycleResult cycle = null;
            if (day % 5 == 0 && day <= 15)
            {
                cycle = BuildCycleResult(record, day, currentTier);
            }

            EndingInfo ending = null;
            var cycleFailed = cycle != null && !cycle.passed;
            if (cycle != null && cycle.passed)
            {
                record.cycles_passed++;
            }
            if (cycleFailed)
            {
                ending = BuildEnding(record.cycles_passed, day);
            }
            else if (livesAfter <= 0)
            {
                ending = BuildEnding(record.cycles_passed, day);
            }

            var response = new DayCompleteResponse
            {
                day_result = new DayResult
                {
                    day = day,
                    score = score,
                    components = components,
                    lives_before = livesBefore,
                    lives_after = livesAfter,
                    lives_delta = livesAfter - livesBefore,
                    tier = currentTier,
                    next_tier = nextTier,
                    survey = string.IsNullOrEmpty(survey) ? null : survey
                },
                cycle = cycle,
                ending = ending,
                next = null
            };

            state.lives = livesAfter;
            state.updated_at = NowIso();
            if (cycle != null)
            {
                state.cycle_scores = Append(state.cycle_scores, cycle.average);
            }

            if (ending != null)
            {
                state.status = "ended";
                state.ending_id = ending.ending_id;
                state.day = day;
                state.tier = nextTier;
                state.tier_curve = BuildTierCurve(record, day, nextTier);
            }
            else
            {
                var nextDay = day + 1;
                var nextCycle = CycleOfDay(nextDay);
                response.next = new NextDay { day = nextDay, cycle = nextCycle };
                state.status = "active";
                state.day = nextDay;
                state.cycle = nextCycle;
                state.tier = nextTier;
                state.tier_curve = BuildTierCurve(record, day, nextTier);
            }

            record.last_completed_day = day;
            record.last_response_json = JsonUtility.ToJson(response);
            SaveRecord(record);
            return Task.FromResult(response);
        }

        // --------------------------------------------------------------- scoring

        public static float ComputeScore(DayMetrics m, int expectedSeconds, out DayComponents components)
        {
            components = new DayComponents();
            if (m == null)
            {
                return 0f;
            }
            if (m.abandoned)
            {
                return 0f;
            }

            var expected = Mathf.Max(1, expectedSeconds);
            var completion = Mathf.Clamp01(m.puzzle_solved / (float)Mathf.Max(1, m.puzzle_total));
            var speed = Mathf.Clamp01(1f - Mathf.Max(0f, m.duration_seconds - expected) / (2f * expected));
            var hint = Mathf.Clamp(1f - 0.15f * m.hint_levels_used, 0.3f, 1f);
            var mistake = Mathf.Clamp(1f - 0.08f * m.wrong_attempts, 0.3f, 1f);
            var investigation = m.investigations_total == 0
                ? 1f
                : Mathf.Clamp01(m.investigations_done / (float)m.investigations_total);

            components.completion = completion;
            components.speed = speed;
            components.hint = hint;
            components.mistake = mistake;
            components.investigation = investigation;

            var raw = 100f * (0.35f * completion + 0.25f * speed + 0.15f * hint +
                              0.15f * mistake + 0.10f * investigation);
            return (float)Math.Round(raw, 1, MidpointRounding.AwayFromZero);
        }

        private float ApplyForcedScore(int day, DayMetrics metrics, float actual)
        {
            if (metrics.abandoned)
            {
                return actual;
            }
            switch (_config.mode)
            {
                case "pass_all":
                    return Mathf.Max(actual, 85f);
                case "force_end_1":
                    if (day <= 4) return 55f;
                    if (day == 5) return 20f;
                    return actual;
                case "force_end_2":
                    if (day <= 5) return 85f;
                    if (day <= 9) return 55f;
                    if (day == 10) return 20f;
                    return actual;
                case "force_end_3":
                    if (day <= 10) return 85f;
                    if (day <= 14) return 55f;
                    if (day == 15) return 20f;
                    return actual;
                case "force_end_4":
                    if (day <= 15) return 85f;
                    return 20f;
                default:
                    return actual;
            }
        }

        public int ComputeNextTier(RunState state, MockRunRecord record, int dayCompleted, float score, string survey)
        {
            var nextDay = dayCompleted + 1;
            var currentTier = state.tier;

            // Day 16+ (fog tide): no Elo adaptation; freeze day-15 curve and slowly raise.
            if (nextDay >= 16)
            {
                var baseTier = currentTier;
                if (record.day_tiers != null && record.day_tiers.Length >= 15 && record.day_tiers[14] > 0)
                {
                    baseTier = record.day_tiers[14];
                }
                var fogTier = baseTier + (int)Math.Floor((nextDay - 15) * 0.2);
                return Mathf.Clamp(fogTier, 1, 6);
            }

            // Elo update after the day is settled.
            var difficulty = 1000f + (currentTier - 1) * 100f;
            var expected = 1f / (1f + Mathf.Pow(10f, (difficulty - state.skill_rating) / 400f));
            var newSkill = Mathf.Clamp(state.skill_rating + 32f * (score / 100f - expected), 800f, 1600f);
            state.skill_rating = newSkill;

            var target = Mathf.RoundToInt((newSkill - 147f - 1000f) / 100f) + 1;
            var nextCycle = CycleOfDay(nextDay);
            var minTier = 1;
            var maxTier = 3;
            if (nextCycle == 2) { minTier = 2; maxTier = 4; }
            else if (nextCycle == 3) { minTier = 3; maxTier = 5; }
            else if (nextCycle >= 4) { minTier = 4; maxTier = 6; }

            var behaviour = Mathf.Clamp(target, minTier, maxTier);
            if (CycleOfDay(dayCompleted) == nextCycle)
            {
                behaviour = Mathf.Clamp(target, currentTier - 1, currentTier + 1);
                behaviour = Mathf.Clamp(behaviour, minTier, maxTier);
            }

            if (!string.IsNullOrEmpty(survey))
            {
                var sign = survey == "easy" ? 1 : survey == "hard" ? -1 : 0;
                var surveyTier = currentTier + sign;
                behaviour = Mathf.Clamp(Mathf.RoundToInt((behaviour + surveyTier) / 2f), minTier, maxTier);
            }
            return Mathf.Clamp(behaviour, 1, 6);
        }

        private static CycleResult BuildCycleResult(MockRunRecord record, int day, int currentTier)
        {
            var scores = new float[5];
            var tiers = new int[5];
            for (var i = 0; i < 5; i++)
            {
                var index = day - 5 + i;
                scores[i] = index >= 0 && index < record.day_scores.Length ? record.day_scores[index] : 0f;
                tiers[i] = index >= 0 && index < record.day_tiers.Length ? record.day_tiers[index] : currentTier;
            }
            var sum = 0f;
            for (var i = 0; i < scores.Length; i++)
            {
                sum += scores[i];
            }
            var average = (float)Math.Round(sum / 5f, 1, MidpointRounding.AwayFromZero);
            var passed = average >= Threshold;
            return new CycleResult
            {
                cycle = day / 5,
                scores = scores,
                average = average,
                threshold = Threshold,
                passed = passed,
                tier_curve = tiers,
                summary_text = passed
                    ? "灯火在第五夜交出了答卷：周期通过，雾暂时退了一步。"
                    : "五夜的努力没能撑住灯油，周期未通过，雾潮漫过了灯塔。"
            };
        }

        private static EndingInfo BuildEnding(int cyclesPassed, int day)
        {
            var count = Mathf.Clamp(cyclesPassed, 0, 3);
            string id;
            string title;
            string text;
            switch (count)
            {
                case 0:
                    id = "end_1";
                    title = "灯灭";
                    text = "雾吞没了最后一格灯油。灯塔暗下去，海面上只剩下潮声。";
                    break;
                case 1:
                    id = "end_2";
                    title = "回声";
                    text = "你守住了一个周期。灯的余温还在，雾里却传来不属于你的回声。";
                    break;
                case 2:
                    id = "end_3";
                    title = "雾潮";
                    text = "两个周期的光撑住了堤岸。潮水仍在上涨，灯塔的墙开始渗出水痕。";
                    break;
                default:
                    id = "end_4";
                    title = "长明";
                    text = "三个周期过去，灯火没有熄灭。雾港的轮廓重新浮出海面，灯塔长明。";
                    break;
            }
            return new EndingInfo
            {
                ending_id = id,
                title = title,
                text = text,
                cycles_passed = count,
                day = day
            };
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        /// JsonUtility serialises null nested objects as empty objects; turn those
        /// back into null when replaying a stored completion response for idempotency.
        /// </summary>
        private static DayCompleteResponse NormalizeStoredResponse(DayCompleteResponse response)
        {
            if (response == null)
            {
                return null;
            }
            if (response.cycle != null && response.cycle.cycle == 0)
            {
                response.cycle = null;
            }
            if (response.ending != null && string.IsNullOrEmpty(response.ending.ending_id))
            {
                response.ending = null;
            }
            if (response.next != null && response.next.day == 0)
            {
                response.next = null;
            }
            if (response.day_result != null && string.IsNullOrEmpty(response.day_result.survey))
            {
                response.day_result.survey = null;
            }
            return response;
        }

        public static string EndingTitle(string endingId)
        {
            switch (endingId)
            {
                case "end_1": return "灯灭";
                case "end_2": return "回声";
                case "end_3": return "雾潮";
                case "end_4": return "长明";
                default: return endingId ?? "";
            }
        }

        private static int CycleOfDay(int day)
        {
            return day <= 15 ? (day - 1) / 5 + 1 : 4;
        }

        private static void EnsureDayArrays(MockRunRecord record, int day)
        {
            if (record.day_scores == null)
            {
                record.day_scores = new float[0];
            }
            if (record.day_tiers == null)
            {
                record.day_tiers = new int[0];
            }
            if (record.day_surveys == null)
            {
                record.day_surveys = new string[0];
            }
            if (record.day_scores.Length < day)
            {
                Array.Resize(ref record.day_scores, day);
            }
            if (record.day_tiers.Length < day)
            {
                Array.Resize(ref record.day_tiers, day);
            }
            if (record.day_surveys.Length < day)
            {
                Array.Resize(ref record.day_surveys, day);
            }
        }

        private static int[] BuildTierCurve(MockRunRecord record, int dayCompleted, int nextTier)
        {
            var curve = new int[dayCompleted + 1];
            for (var i = 0; i < dayCompleted; i++)
            {
                curve[i] = i < record.day_tiers.Length ? record.day_tiers[i] : 1;
            }
            curve[dayCompleted] = nextTier;
            return curve;
        }

        private static float[] Append(float[] source, float value)
        {
            var list = new float[(source == null ? 0 : source.Length) + 1];
            if (source != null && source.Length > 0)
            {
                Array.Copy(source, list, source.Length);
            }
            list[list.Length - 1] = value;
            return list;
        }

        private static string NowIso()
        {
            return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }

        private SceneScript LoadDayScript(int day)
        {
            var resources = _config.script_resources;
            var index = Mathf.Abs(day - 1) % resources.Length;
            return SceneScriptLoader.LoadFromResources(resources[index]);
        }

        private static string RecordKey(string runId)
        {
            return "puzzleforge.mock_run." + runId;
        }

        private static MockRunRecord RequireRecord(string runId)
        {
            if (string.IsNullOrEmpty(runId))
            {
                throw new PuzzleForgeException(400, "bad_request", "run_id is required");
            }
            var record = LoadRecord(runId);
            if (record == null || record.state == null)
            {
                throw new PuzzleForgeException(404, "not_found", "run not found: " + runId);
            }
            return record;
        }

        private static MockRunRecord LoadRecord(string runId)
        {
            if (string.IsNullOrEmpty(runId))
            {
                return null;
            }
            var json = PlayerPrefs.GetString(RecordKey(runId), "");
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }
            try
            {
                return JsonUtility.FromJson<MockRunRecord>(json);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PuzzleForge] Could not parse mock run: " + exception.Message);
                return null;
            }
        }

        private static void SaveRecord(MockRunRecord record)
        {
            if (record == null || record.state == null)
            {
                return;
            }
            PlayerPrefs.SetString(RecordKey(record.state.run_id), JsonUtility.ToJson(record));
            PlayerPrefs.Save();
        }

        /// <summary>Remove a persisted mock run (used by tests and cleanup).</summary>
        public static void DeleteRecord(string runId)
        {
            if (string.IsNullOrEmpty(runId))
            {
                return;
            }
            PlayerPrefs.DeleteKey(RecordKey(runId));
            PlayerPrefs.Save();
        }
    }
}
