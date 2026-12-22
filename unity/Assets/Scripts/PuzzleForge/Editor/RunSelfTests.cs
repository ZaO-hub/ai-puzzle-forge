#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using PuzzleForge.Night;
using PuzzleForge.Run;

namespace PuzzleForge.Editor
{
    /// <summary>
    /// Edit-mode self tests for M2: mock Run API (15 days + four endings), scoring,
    /// telemetry mapping from M1 events, metrics, and cache round-trip.
    /// Menu: PuzzleForge > Run M2 Run-Loop Self Tests
    /// CLI:  -executeMethod PuzzleForge.Editor.RunSelfTests.RunAll
    /// </summary>
    public static class RunSelfTests
    {
        private static int _failures;
        private static int _assertions;

        [MenuItem("PuzzleForge/Run M2 Run-Loop Self Tests")]
        public static void RunAll()
        {
            _failures = 0;
            _assertions = 0;
            try
            {
                TestScoreFormula();
                TestMockFullLoop();
                TestMockTierVariants();
                TestMockEndings();
                TestMockAbandonLives();
                TestTelemetryMapping();
                TestTelemetryResume();
                TestTelemetryUiEvents();
                TestCacheRoundTrip();
            }
            catch (Exception ex)
            {
                _failures++;
                Debug.LogError("[RunSelfTests] EXCEPTION: " + ex);
            }

            if (_failures > 0)
            {
                var message = "[RunSelfTests] FAILED: " + _failures + " of " + _assertions + " assertion(s).";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }
            Debug.Log("[RunSelfTests] PASS: " + _assertions + " assertion(s).");
        }

        // ---------------------------------------------------------------- scoring

        private static void TestScoreFormula()
        {
            DayComponents components;
            var perfect = new DayMetrics
            {
                duration_seconds = 300f,
                puzzle_total = 1,
                puzzle_solved = 1,
                hint_levels_used = 0,
                wrong_attempts = 0,
                item_interactions = 0,
                investigations_total = 3,
                investigations_done = 3
            };
            var score = MockRunApi.ComputeScore(perfect, 300, out components);
            Check(score == 100f, "perfect day score = 100, got " + score);
            Check(components.completion == 1f && components.speed == 1f && components.hint == 1f &&
                  components.mistake == 1f && components.investigation == 1f, "perfect components are 1");

            var mixed = new DayMetrics
            {
                duration_seconds = 450f,
                puzzle_total = 2,
                puzzle_solved = 1,
                hint_levels_used = 2,
                wrong_attempts = 2,
                item_interactions = 1,
                investigations_total = 3,
                investigations_done = 1
            };
            score = MockRunApi.ComputeScore(mixed, 300, out components);
            Check(Mathf.Abs(components.completion - 0.5f) < 0.001f, "C = solved/total");
            Check(Mathf.Abs(components.speed - 0.75f) < 0.001f, "T = 1 - 150/600");
            Check(Mathf.Abs(components.hint - 0.7f) < 0.001f, "H = 1 - 0.15*2");
            Check(Mathf.Abs(components.mistake - 0.84f) < 0.001f, "M = 1 - 0.08*2");
            Check(Mathf.Abs(components.investigation - (1f / 3f)) < 0.001f, "I = done/total");
            var expected = 100f * (0.35f * 0.5f + 0.25f * 0.75f + 0.15f * 0.7f + 0.15f * 0.84f + 0.10f * (1f / 3f));
            Check(Mathf.Abs(score - (float)Math.Round(expected, 1)) < 0.001f,
                "mixed score follows formula, got " + score + " expected " + expected);

            var abandoned = new DayMetrics { abandoned = true, puzzle_total = 1, puzzle_solved = 1 };
            score = MockRunApi.ComputeScore(abandoned, 300, out components);
            Check(score == 0f, "abandoned day score = 0");

            var noInspect = new DayMetrics { puzzle_total = 1, puzzle_solved = 1, duration_seconds = 300 };
            score = MockRunApi.ComputeScore(noInspect, 300, out components);
            Check(components.investigation == 1f, "I = 1 when no inspect hotspots");
        }

        // ------------------------------------------------------------ mock loops

        private static DayMetrics GoodMetrics(DayPayload payload)
        {
            var inspect = CountInspect(payload.script);
            var mechanisms = payload.script.mechanisms == null ? 0 : payload.script.mechanisms.Length;
            return new DayMetrics
            {
                duration_seconds = 100f,
                puzzle_total = Math.Max(1, mechanisms),
                puzzle_solved = mechanisms,
                hint_levels_used = 0,
                wrong_attempts = 0,
                item_interactions = 2,
                investigations_total = inspect,
                investigations_done = inspect,
                abandoned = false
            };
        }

        private static void TestMockFullLoop()
        {
            var api = new MockRunApi("run_mock/mock_config", "pass_all");
            var run = api.CreateRun("player-test").GetAwaiter().GetResult();
            Check(!string.IsNullOrEmpty(run.run_id), "mock create run returns run_id");
            Check(run.day == 1 && run.cycle == 1 && run.lives == 3 && run.tier == 1,
                "new run starts at day1/cycle1/lives3/tier1");
            try
            {
                var day = run.day;
                var seenScripts = new HashSet<string>();
                var seenTemplates = new HashSet<string>();
                for (var guard = 0; guard < 16; guard++)
                {
                    var payload = api.GetDay(run.run_id, day).GetAwaiter().GetResult();
                    Check(payload.day == day && payload.script != null, "day payload " + day + " loaded");
                    Check(payload.script.day == day, "mock payload script.day matches day " + day);
                    Check(seenScripts.Add(payload.script.script_id),
                        "mock day " + day + " does not repeat a previous script");
                    seenTemplates.Add(payload.script.template_id);
                    var metrics = GoodMetrics(payload);
                    var response = api.CompleteDay(run.run_id, day, metrics, "ok").GetAwaiter().GetResult();
                    Check(response.day_result != null && response.day_result.day == day, "day_result for " + day);

                    if (day == 1)
                    {
                        var repeat = api.CompleteDay(run.run_id, 1, metrics, "ok").GetAwaiter().GetResult();
                        Check(repeat.day_result.score == response.day_result.score &&
                              repeat.next != null && response.next != null &&
                              repeat.next.day == response.next.day,
                            "/complete is idempotent for the same (run_id, day)");
                        Check(repeat.cycle == null && repeat.ending == null,
                            "stored idempotent response keeps null cycle/ending on a normal day");
                    }

                    if (day == 5 || day == 10 || day == 15)
                    {
                        Check(response.cycle != null, "cycle summary present on day " + day);
                        Check(response.cycle != null && response.cycle.scores.Length == 5,
                            "cycle has 5 day scores on day " + day);
                        Check(response.cycle != null && response.cycle.passed, "pass_all passes cycle on day " + day);
                        Check(response.cycle != null && response.cycle.tier_curve.Length == 5,
                            "cycle tier_curve has 5 entries on day " + day);
                        Check(response.ending == null && response.next != null, "no ending after passed cycle " + day);
                        var cycleRepeat = api.CompleteDay(run.run_id, day, metrics, "ok").GetAwaiter().GetResult();
                        Check(cycleRepeat.cycle != null && cycleRepeat.cycle.passed &&
                              cycleRepeat.ending == null && cycleRepeat.next != null,
                            "stored idempotent cycle response restores cycle and null ending");
                    }
                    else if (day >= 16)
                    {
                        Check(response.cycle == null, "no cycle summary from day 16 (day " + day + ")");
                        Check(response.ending == null, "pass_all does not end on day " + day);
                    }
                    else
                    {
                        Check(response.cycle == null, "no cycle summary on day " + day);
                    }

                    Check(response.ending == null && response.next != null, "run continues after day " + day);
                    Check(response.day_result.lives_delta == 0, "high score does not consume lives on day " + day);
                    day = response.next.day;
                }

                Check(seenTemplates.Count >= 3,
                    "mock 16-day run uses at least three templates, got " + seenTemplates.Count);
                var state = api.GetRun(run.run_id).GetAwaiter().GetResult();
                Check(state.status == "active" && state.day == 17,
                    "pass_all reaches day 17 without ending, got day " + state.day + " status " + state.status);
                Check(state.lives == 3, "pass_all keeps 3 lives");
            }
            finally
            {
                MockRunApi.DeleteRecord(run.run_id);
            }
        }

        private static void TestMockTierVariants()
        {
            var api = new MockRunApi();
            var load = typeof(MockRunApi).GetMethod("LoadDayScript",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Check(load != null, "mock LoadDayScript exists");
            if (load == null)
            {
                return;
            }
            var tiers = new SceneScript[7];
            for (var tier = 1; tier <= 6; tier++)
            {
                var record = new MockRunRecord
                {
                    state = new RunState { run_id = "seed-tier-" + tier }
                };
                tiers[tier] = (SceneScript)load.Invoke(api, new object[]
                {
                    record, 1, tier, 1, "seed-tier-" + tier
                });
            }
            var tier1 = tiers[1];
            var tier2 = tiers[2];
            var tier3 = tiers[3];
            var tier4 = tiers[4];
            var tier5 = tiers[5];
            var tier6 = tiers[6];
            for (var tier = 1; tier <= 6; tier++)
            {
                MockRunApi.DeleteRecord("seed-tier-" + tier);
            }
            Check(tier1 != null && tier1.mechanisms[0].type == "mirror_light",
                "mock tier 1 uses mirror_light");
            Check(tier2 != null && tier2.mechanisms[0].@params.mirrors.Length == 4,
                "mock tier 2 selects a 4-mirror layout");
            Check(tier3 != null && tier3.mechanisms[0].@params.mirrors.Length == 5,
                "mock tier 3 selects a 5-mirror layout");
            Check(tier4 != null && tier4.mechanisms[0].@params.mirrors.Length == 6,
                "mock tier 4 selects a 6-mirror layout");
            Check(tier5 != null && tier5.mechanisms[0].@params.mirrors.Length == 7,
                "mock tier 5 selects a 7-mirror layout");
            Check(tier6 != null && tier6.mechanisms[0].@params.mirrors.Length == 8,
                "mock tier 6 selects an 8-mirror layout");
            Check(tier1.script_id.StartsWith("ns_night1_") &&
                  tier2.script_id.StartsWith("ns_night1_") &&
                  tier3.script_id.StartsWith("ns_night1_") &&
                  tier4.script_id.StartsWith("ns_night1_") &&
                  tier5.script_id.StartsWith("ns_night1_") &&
                  tier6.script_id.StartsWith("ns_night1_"),
                "mock variants all belong to night1");

            var runA = api.CreateRun("player-variant-a").GetAwaiter().GetResult();
            var dayA = api.GetDay(runA.run_id, 1).GetAwaiter().GetResult();
            var runB = api.CreateRun("player-variant-b").GetAwaiter().GetResult();
            var dayB = api.GetDay(runB.run_id, 1).GetAwaiter().GetResult();
            Check(dayA.script.script_id != dayB.script.script_id,
                "a fresh mock run selects a different night1 variant");
        }

        private static void TestMockEndings()
        {
            var cases = new[]
            {
                new[] { "force_end_1", "end_1", "0", "5" },
                new[] { "force_end_2", "end_2", "1", "10" },
                new[] { "force_end_3", "end_3", "2", "15" },
                new[] { "force_end_4", "end_4", "3", "18" }
            };

            for (var i = 0; i < cases.Length; i++)
            {
                var mode = cases[i][0];
                var expectedId = cases[i][1];
                var expectedCycles = int.Parse(cases[i][2]);
                var expectedDay = int.Parse(cases[i][3]);
                var api = new MockRunApi("run_mock/mock_config", mode);
                var run = api.CreateRun("player-test").GetAwaiter().GetResult();
                try
                {
                    EndingInfo ending = null;
                    var day = run.day;
                    for (var guard = 0; guard < 25 && ending == null; guard++)
                    {
                        var payload = api.GetDay(run.run_id, day).GetAwaiter().GetResult();
                        var metrics = GoodMetrics(payload);
                        var response = api.CompleteDay(run.run_id, day, metrics, null).GetAwaiter().GetResult();
                        if (response.ending != null)
                        {
                            ending = response.ending;
                            Check(response.next == null, mode + ": next is null when ending is present");
                        }
                        else
                        {
                            Check(response.next != null, mode + ": next present while active");
                            day = response.next.day;
                        }
                    }

                    Check(ending != null, mode + ": reached an ending");
                    if (ending != null)
                    {
                        Check(ending.ending_id == expectedId, mode + ": ending id " + ending.ending_id +
                              " expected " + expectedId);
                        Check(ending.cycles_passed == expectedCycles,
                            mode + ": cycles_passed " + ending.cycles_passed + " expected " + expectedCycles);
                        Check(ending.day == expectedDay, mode + ": ending day " + ending.day +
                              " expected " + expectedDay);
                        Check(!string.IsNullOrEmpty(ending.title) && !string.IsNullOrEmpty(ending.text),
                            mode + ": ending has title and text");
                    }

                    var state = api.GetRun(run.run_id).GetAwaiter().GetResult();
                    Check(state.status == "ended" && state.ending_id == expectedId,
                        mode + ": run state is ended with ending_id");
                }
                finally
                {
                    MockRunApi.DeleteRecord(run.run_id);
                }
            }
        }

        private static void TestMockAbandonLives()
        {
            var api = new MockRunApi("run_mock/mock_config", "auto");
            var run = api.CreateRun("player-test").GetAwaiter().GetResult();
            try
            {
                var day = run.day;
                for (var i = 0; i < 3; i++)
                {
                    var payload = api.GetDay(run.run_id, day).GetAwaiter().GetResult();
                    var metrics = new DayMetrics { abandoned = true };
                    var response = api.CompleteDay(run.run_id, day, metrics, null).GetAwaiter().GetResult();
                    Check(response.day_result.score == 0f, "abandoned day score is 0 on day " + day);
                    Check(response.day_result.lives_delta == -1, "abandon consumes 1 life on day " + day);
                    Check(response.day_result.lives_before - response.day_result.lives_after == 1,
                        "lives_before/after reflect abandon on day " + day);
                    if (i < 2)
                    {
                        Check(response.ending == null && response.next != null,
                            "no ending until lives reach 0 (abandon " + (i + 1) + ")");
                        day = response.next.day;
                    }
                    else
                    {
                        Check(response.ending != null && response.ending.ending_id == "end_1",
                            "lives 0 on day 3 triggers end_1");
                        Check(response.ending != null && response.ending.cycles_passed == 0,
                            "end_1 has 0 passed cycles");
                        Check(response.next == null, "ending has no next day");
                    }
                }
                var state = api.GetRun(run.run_id).GetAwaiter().GetResult();
                Check(state.status == "ended" && state.lives == 0, "abandon ending marks run ended and lives 0");
            }
            finally
            {
                MockRunApi.DeleteRecord(run.run_id);
            }
        }

        // ------------------------------------------------------------- telemetry

        private static void TestTelemetryMapping()
        {
            var script = SceneScriptLoader.LoadFromResources("night_scripts/night1");
            var runtime = new SceneRuntime();
            runtime.Load(script);
            var telemetry = new RunTelemetry();
            telemetry.BeginDay("run_telemetry", 1, 1, script, runtime);
            runtime.OnEvent += telemetry.HandleSceneEvent;

            Check(runtime.RequestHint() != null, "hint requested");
            runtime.Interact("crowbar");
            runtime.SelectItem("crowbar");
            runtime.Interact("toolbox");
            runtime.SelectItem("screwdriver");
            runtime.Interact("tide_map");
            runtime.Interact("recess");
            runtime.Interact("drawer");
            runtime.SubmitMechanism("drawer_lock", new[] { "/", "/", "/" });
            runtime.SubmitMechanism("drawer_lock", new[] { "\\", "\\", "/" });
            runtime.Interact("drawer_empty");
            runtime.SelectItem("lamp_wick");
            runtime.Interact("lamp");
            runtime.SelectItem("kerosene");
            runtime.Interact("lamp");
            runtime.SelectItem("matches");
            runtime.Interact("lamp");
            runtime.Interact("lamp_glow");
            runtime.SelectItem("lantern");
            runtime.Interact("signal_stand");
            Check(runtime.Completed, "night1 completes in telemetry test");

            var names = new HashSet<string>();
            for (var i = 0; i < telemetry.Events.Count; i++)
            {
                names.Add(telemetry.Events[i].name);
            }
            Check(names.Contains("hotspot_clicked"), "telemetry emits hotspot_clicked");
            Check(names.Contains("item_picked"), "telemetry emits item_picked");
            Check(names.Contains("item_used"), "telemetry emits item_used");
            Check(names.Contains("mechanism_attempt"), "telemetry emits mechanism_attempt");
            Check(names.Contains("mechanism_solved"), "telemetry emits mechanism_solved");
            Check(names.Contains("hint_opened"), "telemetry emits hint_opened");
            Check(names.Contains("post_solve_investigation"), "telemetry emits post_solve_investigation");
            Check(!names.Contains("day_completed"), "day_completed is emitted only after /complete");

            var metrics = telemetry.BuildMetrics();
            Check(metrics.puzzle_total == 1, "metrics puzzle_total = max(1, mechanisms)");
            Check(metrics.puzzle_solved == 1, "metrics puzzle_solved = 1");
            Check(metrics.hint_levels_used == 1, "metrics hint_levels_used = 1");
            Check(metrics.wrong_attempts == 1, "metrics wrong_attempts = 1");
            Check(metrics.item_interactions == 6, "metrics item_interactions = 6, got " + metrics.item_interactions);
            Check(metrics.investigations_total == 4, "metrics investigations_total = 4, got " +
                                                     metrics.investigations_total);
            Check(metrics.investigations_done == 3, "metrics investigations_done = 3, got " +
                                                    metrics.investigations_done);
            Check(!metrics.abandoned, "metrics not abandoned");

            var clickPayload = FirstPayload(telemetry, "hotspot_clicked");
            Check(clickPayload.Contains("\"room_id\":\"hall\""), "hotspot_clicked payload has room_id");
            Check(clickPayload.Contains("\"kind\":\"pickup\""), "hotspot_clicked payload has kind");
            var attemptPayload = FirstPayload(telemetry, "mechanism_attempt");
            Check(attemptPayload.Contains("\"type\":\"mirror_light\""),
                "mechanism_attempt payload has mechanism type");
            Check(attemptPayload.Contains("\"attempt_no\":1"), "mechanism_attempt payload has attempt_no");
            var hintPayload = FirstPayload(telemetry, "hint_opened");
            Check(hintPayload.Contains("\"level\":1"), "hint_opened payload has level");
            var postPayload = FirstPayload(telemetry, "post_solve_investigation");
            Check(postPayload.Contains("\"after_mechanism_id\":\"drawer_lock\""),
                "post_solve_investigation has after_mechanism_id");

            var abandoned = telemetry.BuildAbandonedMetrics();
            Check(abandoned.abandoned && abandoned.puzzle_total == 0 && abandoned.puzzle_solved == 0 &&
                  abandoned.item_interactions == 0 && abandoned.investigations_done == 0 &&
                  abandoned.duration_seconds == 0f, "abandoned metrics have only the flag set");
        }

        private static void TestTelemetryResume()
        {
            // Same-day resume must keep counts even though M1's SceneState restore
            // does not replay events (a completed snapshot would otherwise score 55).
            var script = SceneScriptLoader.LoadFromResources("night_scripts/night1");
            var first = new RunTelemetry();
            first.BeginDay("run_resume", 1, 1, script, null);
            first.HandleSceneEvent(new SceneEvent { type = "hotspot_clicked", hotspot_id = "recess" });
            first.HandleSceneEvent(new SceneEvent { type = "item_used", hotspot_id = "toolbox", item_id = "crowbar", correct = true });
            first.HandleSceneEvent(new SceneEvent { type = "item_used", hotspot_id = "lamp", item_id = "matches", correct = true });
            first.HandleSceneEvent(new SceneEvent { type = "mechanism_attempt", mechanism_id = "drawer_lock", correct = false, value = 1 });
            first.HandleSceneEvent(new SceneEvent { type = "mechanism_solved", mechanism_id = "drawer_lock", correct = true, value = 2, seconds = 3f });
            first.HandleSceneEvent(new SceneEvent { type = "hint_opened", value = 2 });
            first.HandleSceneEvent(new SceneEvent { type = "day_completed", seconds = 42f });

            var before = first.BuildMetrics();
            Check(before.puzzle_solved == 1 && before.investigations_done == 1 && before.hint_levels_used == 2 &&
                  before.wrong_attempts == 1 && before.item_interactions == 2,
                "telemetry counts before export");

            var stateJson = JsonUtility.ToJson(first.ExportState());
            var state = JsonUtility.FromJson<RunTelemetryState>(stateJson);
            Check(state != null && state.duration_captured, "telemetry state serialises duration_captured");
            Check(state != null && Array.IndexOf(state.solved_mechanisms, "drawer_lock") >= 0,
                "telemetry state stores solved mechanisms");
            Check(state != null && Array.IndexOf(state.clicked_inspect, "recess") >= 0,
                "telemetry state stores clicked inspect hotspots");

            var second = new RunTelemetry();
            second.BeginDay("run_resume", 1, 1, script, null);
            second.ImportState(state);
            var after = second.BuildMetrics();
            Check(after.puzzle_total == before.puzzle_total && after.puzzle_solved == before.puzzle_solved,
                "resume keeps puzzle totals/solved");
            Check(after.hint_levels_used == before.hint_levels_used &&
                  after.wrong_attempts == before.wrong_attempts &&
                  after.item_interactions == before.item_interactions,
                "resume keeps hint/wrong/item counters");
            Check(after.investigations_total == before.investigations_total &&
                  after.investigations_done == before.investigations_done,
                "resume keeps investigation counters");
            Check(Mathf.Abs(after.duration_seconds - before.duration_seconds) < 0.001f,
                "resume keeps captured duration");
            Check(second.Events.Count == 0, "importing telemetry emits no duplicate events");
        }

        private static void TestTelemetryUiEvents()
        {
            var telemetry = new RunTelemetry();
            telemetry.Configure(null, "player-test");
            telemetry.SetRunContext("run_ui", 1, 1);
            telemetry.TrackRunStarted("run_ui", "player-test");
            telemetry.TrackDayStarted(new DayPayload
            {
                run_id = "run_ui",
                day = 1,
                cycle = 1,
                tier = 1,
                script = new SceneScript { script_id = "ns_test", template_id = "tpl_test" }
            });
            telemetry.TrackSurveyAnswered("ok");
            telemetry.TrackDayCompleted(new DayResult { score = 78.4f, lives_after = 2, tier = 1 }, 12.34f);
            telemetry.TrackCycleSummaryViewed(new CycleResult { cycle = 1, average = 72.1f, passed = true });
            telemetry.TrackEndingTriggered(new EndingInfo
            {
                ending_id = "end_4", cycles_passed = 3, day = 18
            });

            var expected = new[]
            {
                "run_started", "day_started", "survey_answered", "day_completed",
                "cycle_summary_viewed", "ending_triggered"
            };
            for (var i = 0; i < expected.Length; i++)
            {
                Check(CountEvents(telemetry, expected[i]) == 1, "UI telemetry event " + expected[i] + " emitted once");
            }
            Check(FirstPayload(telemetry, "survey_answered").Contains("\"value\":\"ok\""),
                "survey_answered payload value");
            Check(FirstPayload(telemetry, "day_completed").Contains("\"score\":78.4"),
                "day_completed payload score");
            Check(FirstPayload(telemetry, "day_completed").Contains("\"lives_after\":2"),
                "day_completed payload lives_after");
            Check(FirstPayload(telemetry, "cycle_summary_viewed").Contains("\"passed\":true"),
                "cycle_summary_viewed payload passed");
            Check(FirstPayload(telemetry, "ending_triggered").Contains("\"ending_id\":\"end_4\""),
                "ending_triggered payload ending_id");
            var dayStarted = FindEvent(telemetry, "day_started");
            Check(dayStarted != null && dayStarted.run_id == "run_ui" && dayStarted.day == 1 &&
                  dayStarted.cycle == 1, "events carry run_id/day/cycle");
        }

        // ----------------------------------------------------------------- cache

        private static void TestCacheRoundTrip()
        {
            var oldDirectory = RunCache.DirectoryOverride;
            var oldRunId = RunCache.LoadRunId();
            var directory = Path.Combine(Application.temporaryCachePath, "m2_selftest_cache");
            RunCache.DirectoryOverride = directory;
            try
            {
                RunCache.ClearAll();
                var script = SceneScriptLoader.LoadFromResources("night_scripts/night1");
                var payload = new DayPayload
                {
                    run_id = "run_cache", day = 3, cycle = 1, tier = 2, script = script, already_completed = false
                };
                var data = new RunCacheData
                {
                    run_id = "run_cache",
                    day = 3,
                    cycle = 1,
                    tier = 2,
                    payload_json = JsonUtility.ToJson(payload),
                    snapshot_json = JsonUtility.ToJson(new SceneState
                    {
                        flags = new[] { "crowbar_taken" },
                        inventory = new[] { "screwdriver" },
                        selected_item = "screwdriver",
                        solved_mechanisms = new string[0]
                    }),
                    run_state_json = JsonUtility.ToJson(new RunState
                    {
                        run_id = "run_cache", player_id = "p", status = "active", day = 3, cycle = 1,
                        lives = 2, tier = 2, skill_rating = 1234.5f, tier_curve = new[] { 1, 2 }
                    }),
                    has_pending_completion = true,
                    pending_metrics_json = JsonUtility.ToJson(new DayMetrics { abandoned = true }),
                    pending_survey = "hard",
                    telemetry_json = JsonUtility.ToJson(new RunTelemetryState
                    {
                        puzzle_solved = 1, investigations_done = 2, solved_mechanisms = new[] { "drawer_lock" }
                    }),
                    ending_json = ""
                };
                RunCache.SaveRunId("run_cache");
                RunCache.Save(data);

                Check(RunCache.LoadRunId() == "run_cache", "cache keeps run_id in PlayerPrefs");
                var loaded = RunCache.Load();
                Check(loaded != null && loaded.run_id == "run_cache" && loaded.day == 3, "cache round-trip run/day");
                Check(loaded.has_pending_completion && loaded.pending_survey == "hard",
                    "cache round-trip pending completion");
                var loadedPayload = JsonUtility.FromJson<DayPayload>(loaded.payload_json);
                Check(loadedPayload != null && loadedPayload.script != null &&
                      loadedPayload.script.script_id == script.script_id, "cache round-trip payload/script");
                var snapshot = JsonUtility.FromJson<SceneState>(loaded.snapshot_json);
                Check(snapshot != null && snapshot.selected_item == "screwdriver", "cache round-trip snapshot");
                var telemetryState = JsonUtility.FromJson<RunTelemetryState>(loaded.telemetry_json);
                Check(telemetryState != null && telemetryState.puzzle_solved == 1 &&
                      telemetryState.investigations_done == 2, "cache round-trip telemetry counters");

                RunCache.ClearAll();
                Check(RunCache.Load() == null, "cache clear removes the file");
                Check(RunCache.LoadRunId() == "", "cache clear removes run_id");
            }
            finally
            {
                RunCache.ClearAll();
                RunCache.DirectoryOverride = oldDirectory;
                if (!string.IsNullOrEmpty(oldRunId))
                {
                    RunCache.SaveRunId(oldRunId);
                }
                try
                {
                    if (Directory.Exists(directory))
                    {
                        Directory.Delete(directory, true);
                    }
                }
                catch (Exception)
                {
                    // best effort cleanup
                }
            }
        }

        // --------------------------------------------------------------- helpers

        private static int CountInspect(SceneScript script)
        {
            if (script == null || script.rooms == null)
            {
                return 0;
            }
            var count = 0;
            for (var r = 0; r < script.rooms.Length; r++)
            {
                var room = script.rooms[r];
                if (room == null || room.hotspots == null) continue;
                for (var h = 0; h < room.hotspots.Length; h++)
                {
                    if (room.hotspots[h] != null && room.hotspots[h].kind == "inspect") count++;
                }
            }
            return count;
        }

        private static RunEventRecord FindEvent(RunTelemetry telemetry, string name)
        {
            for (var i = 0; i < telemetry.Events.Count; i++)
            {
                if (telemetry.Events[i].name == name)
                {
                    return telemetry.Events[i];
                }
            }
            return null;
        }

        private static int CountEvents(RunTelemetry telemetry, string name)
        {
            var count = 0;
            for (var i = 0; i < telemetry.Events.Count; i++)
            {
                if (telemetry.Events[i].name == name) count++;
            }
            return count;
        }

        private static string FirstPayload(RunTelemetry telemetry, string name)
        {
            var record = FindEvent(telemetry, name);
            return record == null ? "" : record.payload_json ?? "";
        }

        private static void Check(bool condition, string message)
        {
            _assertions++;
            if (!condition)
            {
                _failures++;
                Debug.LogError("[RunSelfTests] FAIL: " + message);
            }
        }
    }
}
#endif
