#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using PuzzleForge.Night;
using PuzzleForge.Run;

namespace PuzzleForge.Editor
{
    /// <summary>
    /// Play Mode smoke test for Assets/Scenes/Run.unity in Mock mode: menu -> day 1
    /// (M1 view + telemetry) -> survey -> DaySummary -> day 2 -> abandon confirm ->
    /// DaySummary -> menu -> continue. It drives the real uGUI buttons.
    /// Menu: PuzzleForge > Run M2 Play Mode Smoke Test
    /// CLI:  -executeMethod PuzzleForge.Editor.RunPlayModeSmokeTests.RunBatch (no -quit)
    /// </summary>
    [InitializeOnLoad]
    public static class RunPlayModeSmokeTests
    {
        private const string RunKey = "PuzzleForge.RunPlaySmoke.Run";
        private const string BatchKey = "PuzzleForge.RunPlaySmoke.Batch";
        private const string FrameKey = "PuzzleForge.RunPlaySmoke.Frames";
        private const string DoneKey = "PuzzleForge.RunPlaySmoke.Done";
        private const string ScenePath = "Assets/Scenes/Run.unity";

        private static int _failures;
        private static int _assertions;

        static RunPlayModeSmokeTests()
        {
            EditorApplication.update += OnUpdate;
        }

        [MenuItem("PuzzleForge/Run M2 Play Mode Smoke Test")]
        public static void RunMenu()
        {
            Start(false);
        }

        public static void RunBatch()
        {
            Start(true);
        }

        private static void Start(bool batch)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[RunPlaySmoke] Cannot start while already entering/playing.");
                return;
            }
            RunCache.ClearAll();
            SessionState.SetBool(RunKey, true);
            SessionState.SetBool(BatchKey, batch);
            SessionState.SetBool(DoneKey, false);
            SessionState.SetInt(FrameKey, 0);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            // The shipped scene points at the real API; SessionState survives
            // the play-mode domain reload so this smoke test remains offline.
            SessionState.SetBool(RunSceneBootstrap.SmokeMockSessionKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static void OnUpdate()
        {
            if (!SessionState.GetBool(RunKey, false) || !EditorApplication.isPlaying)
            {
                return;
            }

            var frames = SessionState.GetInt(FrameKey, 0);
            if (frames < 8)
            {
                SessionState.SetInt(FrameKey, frames + 1);
                return;
            }

            if (SessionState.GetBool(DoneKey, false))
            {
                return;
            }

            var bootstrap = UnityEngine.Object.FindObjectOfType<RunSceneBootstrap>();
            if (bootstrap == null || !bootstrap.IsReady || bootstrap.Controller == null ||
                !bootstrap.Controller.IsInitialized)
            {
                if (frames > 180)
                {
                    SessionState.SetBool(DoneKey, true);
                    Debug.LogError("[RunPlaySmoke] FAILED: bootstrap did not become ready.");
                    Finish(true);
                }
                else
                {
                    SessionState.SetInt(FrameKey, frames + 1);
                }
                return;
            }
            SessionState.SetBool(DoneKey, true);

            _failures = 0;
            _assertions = 0;
            try
            {
                RunScenario(bootstrap);
            }
            catch (Exception ex)
            {
                _failures++;
                Debug.LogError("[RunPlaySmoke] EXCEPTION: " + ex);
            }

            var batch = SessionState.GetBool(BatchKey, false);
            SessionState.SetBool(RunKey, false);
            SessionState.SetBool(BatchKey, false);
            SessionState.SetInt(FrameKey, 0);
            SessionState.SetBool(DoneKey, false);

            if (_failures > 0)
            {
                Debug.LogError("[RunPlaySmoke] FAILED: " + _failures + " of " + _assertions + " assertion(s).");
            }
            else
            {
                Debug.Log("[RunPlaySmoke] PASS: " + _assertions + " assertion(s).");
            }
            Finish(batch);
        }

        private static void Finish(bool batch)
        {
            SessionState.SetBool(RunSceneBootstrap.SmokeMockSessionKey, false);
            if (batch)
            {
                EditorApplication.update -= OnUpdate;
                EditorApplication.Exit(_failures > 0 ? 1 : 0);
            }
            else
            {
                EditorApplication.isPlaying = false;
            }
        }

        private static void RunScenario(RunSceneBootstrap bootstrap)
        {
            var controller = bootstrap.Controller;
            Check(controller.Screen == RunScreen.Menu, "starts on the menu screen");
            Check(controller.MenuView.gameObject.activeSelf, "menu view is visible at startup");
            Check(controller.View == null || !controller.View.InputEnabled, "M1 input stays locked on the menu");

            // --- start a new run -------------------------------------------------
            var start = FindButton("StartButton");
            Check(start != null && start.gameObject.activeInHierarchy, "StartButton exists on the menu");
            if (start == null)
            {
                return;
            }
            start.onClick.Invoke();
            Check(controller.Screen == RunScreen.Day, "Start button enters Day");
            Check(controller.CurrentRun != null && controller.CurrentRun.day == 1, "new run starts at day 1");
            Check(controller.Runtime != null && controller.Runtime.Loaded, "M1 runtime loaded the day script");
            Check(controller.View != null, "M1 SceneView exists after the first day");
            Check(controller.CurrentPayload != null && controller.CurrentPayload.script != null &&
                  controller.CurrentPayload.script.script_id.StartsWith("ns_night1_"),
                "day 1 uses a night1 variant");
            Check(controller.Hud.gameObject.activeSelf, "HUD is visible on the Day screen");
            Check(controller.View != null && !controller.View.BottomActionButtonsVisible,
                "M1 bottom hint/restart buttons are hidden");
            Check(controller.View != null && !controller.View.NarrativeEndingEnabled,
                "M1 automatic narrative ending is disabled");
            Check(controller.View != null && controller.View.InputEnabled, "M1 input is enabled during the day");
            Check(RunCache.LoadRunId() == controller.CurrentRun.run_id, "run_id is persisted");
            Check(RunCache.Load() != null && RunCache.Load().day == 1, "day payload is cached");

            // --- HUD hint --------------------------------------------------------
            var hint = FindButton("HintButton");
            Check(hint != null, "HintButton exists");
            if (hint != null)
            {
                hint.onClick.Invoke();
            }
            Check(CountTelemetry(controller, "hint_opened") == 1, "HUD hint emits hint_opened");

            // --- complete night 1 through the real runtime ----------------------
            var runtime = controller.Runtime;
            runtime.Interact("crowbar");
            runtime.SelectItem("crowbar");
            runtime.Interact("toolbox");
            runtime.SelectItem("screwdriver");
            runtime.Interact("tide_map");
            runtime.Interact("recess");
            runtime.Interact("drawer");
            runtime.SubmitMechanism("drawer_lock", new[] { "/", "/", "/" });
            runtime.SubmitMechanism("drawer_lock", runtime.Script.mechanisms[0].answer);
            runtime.SelectItem("lamp_wick");
            runtime.Interact("lamp");
            runtime.SelectItem("kerosene");
            runtime.Interact("lamp");
            runtime.SelectItem("matches");
            runtime.Interact("lamp");
            runtime.SelectItem("lantern");
            runtime.Interact("signal_stand");

            Check(runtime.Completed, "night 1 completes");
            var cacheAtCompletion = RunCache.Load();
            Check(cacheAtCompletion != null && !string.IsNullOrEmpty(cacheAtCompletion.telemetry_json),
                "telemetry counters are cached when the night completes");
            var savedTelemetry = cacheAtCompletion == null || string.IsNullOrEmpty(cacheAtCompletion.telemetry_json)
                ? null
                : JsonUtility.FromJson<RunTelemetryState>(cacheAtCompletion.telemetry_json);
            Check(savedTelemetry != null && savedTelemetry.puzzle_solved == 1 &&
                  savedTelemetry.investigations_done == 1,
                "cached telemetry keeps solved/investigation counters (resume-safe)");
            Check(controller.Screen == RunScreen.Day, "screen stays Day while the completion modal is open");
            Check(controller.IsDayCompleteModalOpen, "completion modal opens on Completed");
            Check(controller.View != null && !controller.View.InputEnabled, "M1 input locked while modal is open");
            Check(!controller.Hud.gameObject.activeSelf, "HUD hidden behind the completion modal");

            // --- survey + complete ----------------------------------------------
            var ok = FindButton("OkButton");
            Check(ok != null, "OkButton exists");
            if (ok != null)
            {
                ok.onClick.Invoke();
            }
            Check(CountTelemetry(controller, "survey_answered") == 1, "survey click emits survey_answered");
            var complete = FindButton("CompleteButton");
            Check(complete != null, "CompleteButton exists");
            if (complete != null)
            {
                complete.onClick.Invoke();
            }
            Check(controller.Screen == RunScreen.DaySummary, "Complete button shows DaySummary");
            Check(controller.LastResponse != null && controller.LastResponse.day_result != null,
                "completion response stored");
            Check(controller.LastResponse != null && controller.LastResponse.day_result.survey == "ok",
                "survey is sent with /complete and echoed");
            Check(controller.LastResponse != null && controller.LastResponse.day_result.score > 0f,
                "DaySummary has a positive score");
            Check(controller.LastResponse != null && controller.LastResponse.day_result.lives_after == 3,
                "lives stay at 3 after a strong day");
            Check(controller.DaySummaryView.gameObject.activeSelf, "DaySummary view is visible");
            Check(controller.IsDayCompleteModalOpen == false, "completion modal closes after settle");
            Check(CountTelemetry(controller, "day_completed") == 1, "day_completed event emitted after /complete");

            var required = new[]
            {
                "run_started", "day_started", "hotspot_clicked", "item_picked", "item_used",
                "mechanism_attempt", "mechanism_solved", "hint_opened", "post_solve_investigation",
                "survey_answered", "day_completed"
            };
            for (var i = 0; i < required.Length; i++)
            {
                Check(CountTelemetry(controller, required[i]) > 0,
                    "telemetry covers " + required[i]);
            }

            // --- next day --------------------------------------------------------
            var next = FindButton("NextButton");
            Check(next != null, "DaySummary NextButton exists");
            if (next != null)
            {
                next.onClick.Invoke();
            }
            Check(controller.Screen == RunScreen.Day, "Next enters day 2");
            Check(controller.CurrentRun != null && controller.CurrentRun.day == 2, "run advanced to day 2");
            Check(controller.CurrentPayload != null && controller.CurrentPayload.day == 2,
                "day 2 payload loaded");
            Check(controller.Hud.gameObject.activeSelf, "HUD visible again on day 2");
            Check(controller.View != null && controller.View.InputEnabled, "M1 input enabled on day 2");
            Check(CountTelemetry(controller, "day_started") == 2, "day_started emitted for each day");

            // --- abandon flow ----------------------------------------------------
            var abandon = FindButton("AbandonButton");
            Check(abandon != null, "AbandonButton exists");
            if (abandon != null)
            {
                abandon.onClick.Invoke();
            }
            Check(controller.Hud.IsConfirmOpen, "abandon opens the confirmation modal");
            Check(controller.View != null && !controller.View.InputEnabled,
                "M1 input locked while the abandon confirm is open");
            var cancel = FindButton("CancelAbandonButton");
            Check(cancel != null, "CancelAbandonButton exists");
            if (cancel != null)
            {
                cancel.onClick.Invoke();
            }
            Check(!controller.Hud.IsConfirmOpen, "cancel closes the abandon confirm");
            Check(controller.View != null && controller.View.InputEnabled,
                "cancel restores M1 input");

            if (abandon != null)
            {
                abandon.onClick.Invoke();
            }
            var confirm = FindButton("ConfirmAbandonButton");
            Check(confirm != null, "ConfirmAbandonButton exists");
            var livesBefore = controller.CurrentRun == null ? -1 : controller.CurrentRun.lives;
            if (confirm != null)
            {
                confirm.onClick.Invoke();
            }
            Check(controller.Screen == RunScreen.DaySummary, "abandon settles into DaySummary");
            Check(controller.LastResponse != null && controller.LastResponse.day_result.score == 0f,
                "abandoned day scores 0");
            Check(controller.LastResponse != null && controller.LastResponse.day_result.lives_delta == -1,
                "abandon consumes one life");
            Check(controller.CurrentRun != null && controller.CurrentRun.lives == livesBefore - 1,
                "run lives decreased after abandon");

            // --- return to menu + continue --------------------------------------
            var menuButton = FindButton("MenuButton");
            Check(menuButton != null, "DaySummary MenuButton exists");
            if (menuButton != null)
            {
                menuButton.onClick.Invoke();
            }
            Check(controller.Screen == RunScreen.Menu, "summary returns to the menu");
            Check(controller.MenuView.gameObject.activeSelf, "menu visible after returning");
            var continueButton = FindButton("ContinueButton");
            Check(continueButton != null && continueButton.gameObject.activeInHierarchy,
                "ContinueButton is available for the active run");
            var dayBeforeContinue = controller.CurrentRun == null ? -1 : controller.CurrentRun.day;
            if (continueButton != null)
            {
                continueButton.onClick.Invoke();
            }
            Check(controller.Screen == RunScreen.Day, "Continue enters the current day");
            Check(controller.CurrentRun != null && controller.CurrentRun.day == dayBeforeContinue,
                "Continue resumes the same day");
            Check(controller.Runtime != null && controller.Runtime.Loaded, "resumed day loads a script");
            Check(controller.View != null && controller.View.InputEnabled, "M1 input enabled after resume");

            // Cleanup so repeated runs start fresh.
            if (controller.CurrentRun != null)
            {
                MockRunApi.DeleteRecord(controller.CurrentRun.run_id);
            }
            RunCache.ClearAll();
        }

        private static Button FindButton(string name)
        {
            var go = GameObject.Find(name);
            return go == null ? null : go.GetComponent<Button>();
        }

        private static int CountTelemetry(RunController controller, string name)
        {
            if (controller == null || controller.Telemetry == null)
            {
                return 0;
            }
            var count = 0;
            var events = controller.Telemetry.Events;
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].name == name)
                {
                    count++;
                }
            }
            return count;
        }

        private static void Check(bool condition, string message)
        {
            _assertions++;
            if (!condition)
            {
                _failures++;
                Debug.LogError("[RunPlaySmoke] FAIL: " + message);
            }
        }
    }
}
#endif
