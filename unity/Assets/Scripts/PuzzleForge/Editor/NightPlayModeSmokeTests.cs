#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PuzzleForge.Night;

namespace PuzzleForge.Editor
{
    /// <summary>
    /// Play Mode smoke test for Night1.unity. It enters Play Mode, drives the real
    /// SceneView callbacks through the complete first-night flow, then leaves.
    /// Menu: PuzzleForge > Run Night Play Mode Smoke Test
    /// CLI:  -executeMethod PuzzleForge.Editor.NightPlayModeSmokeTests.RunBatch (no -quit)
    /// </summary>
    [InitializeOnLoad]
    public static class NightPlayModeSmokeTests
    {
        private const string RunKey = "PuzzleForge.NightPlaySmoke.Run";
        private const string BatchKey = "PuzzleForge.NightPlaySmoke.Batch";
        private const string FrameKey = "PuzzleForge.NightPlaySmoke.Frames";
        private const string DoneKey = "PuzzleForge.NightPlaySmoke.Done";
        private const string ScenePath = "Assets/Scenes/Night1.unity";

        private static int _failures;
        private static int _assertions;

        static NightPlayModeSmokeTests()
        {
            EditorApplication.update += OnUpdate;
        }

        [MenuItem("PuzzleForge/Run Night Play Mode Smoke Test")]
        public static void RunMenu()
        {
            Start(false);
        }

        /// <summary>Batchmode entry. The test itself calls EditorApplication.Exit.</summary>
        public static void RunBatch()
        {
            Start(true);
        }

        private static void Start(bool batch)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[NightPlaySmoke] Cannot start while already entering/playing.");
                return;
            }
            SessionState.SetBool(RunKey, true);
            SessionState.SetBool(BatchKey, batch);
            SessionState.SetBool(DoneKey, false);
            SessionState.SetInt(FrameKey, 0);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorApplication.EnterPlaymode();
        }

        private static void OnUpdate()
        {
            if (!SessionState.GetBool(RunKey, false) || !EditorApplication.isPlaying)
            {
                return;
            }

            var frames = SessionState.GetInt(FrameKey, 0);
            if (frames < 6)
            {
                SessionState.SetInt(FrameKey, frames + 1);
                return;
            }

            if (SessionState.GetBool(DoneKey, false))
            {
                return;
            }
            SessionState.SetBool(DoneKey, true);

            _failures = 0;
            _assertions = 0;
            try
            {
                RunScenario();
            }
            catch (Exception ex)
            {
                _failures++;
                Debug.LogError("[NightPlaySmoke] EXCEPTION: " + ex);
            }

            var batch = SessionState.GetBool(BatchKey, false);
            SessionState.SetBool(RunKey, false);
            SessionState.SetBool(BatchKey, false);
            SessionState.SetInt(FrameKey, 0);
            SessionState.SetBool(DoneKey, false);

            if (_failures > 0)
            {
                Debug.LogError("[NightPlaySmoke] FAILED: " + _failures + " of " + _assertions + " assertion(s).");
            }
            else
            {
                Debug.Log("[NightPlaySmoke] PASS: " + _assertions + " assertion(s).");
            }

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

        private static void RunScenario()
        {
            var bootstrap = UnityEngine.Object.FindObjectOfType<NightSceneBootstrap>();
            Check(bootstrap != null, "NightSceneBootstrap exists in the scene");
            if (bootstrap == null)
            {
                return;
            }
            Check(bootstrap.IsReady, "bootstrap is ready after Awake");
            Check(bootstrap.Runtime != null && bootstrap.View != null, "runtime and view exist");
            Check(bootstrap.Runtime.Script.script_id.StartsWith("ns_night1_v"), "night1 variant loaded");
            Check(Camera.main != null, "camera exists");
            Check(UnityEngine.Object.FindObjectOfType<EventSystem>() != null, "event system exists");
            Check(UnityEngine.Object.FindObjectsOfType<Canvas>().Length == 1, "one runtime canvas");

            var runtime = bootstrap.Runtime;
            var view = bootstrap.View;
            var events = new List<SceneEvent>();
            runtime.OnEvent += events.Add;

            var intro = GetField<GameObject>(view, "_introOverlay");
            Check(intro != null && intro.activeSelf, "intro overlay is visible on Play");
            var enter = GameObject.Find("EnterButton");
            Check(enter != null, "intro enter button exists");
            if (enter != null)
            {
                enter.GetComponent<Button>().onClick.Invoke();
            }
            Check(intro != null && !intro.activeSelf, "intro overlay closes");

            Invoke(view, "OnHotspotClicked", "crowbar");
            Check(runtime.HasItem("crowbar"), "click crowbar");
            SelectInventory(view, runtime, "crowbar");
            Invoke(view, "OnHotspotClicked", "toolbox");
            Check(runtime.HasFlag("toolbox_open"), "open toolbox with crowbar");

            SelectInventory(view, runtime, "screwdriver");
            Invoke(view, "OnHotspotClicked", "tide_map");
            Check(runtime.HasFlag("map_removed"), "remove tide map");

            Invoke(view, "OnHotspotClicked", "drawer");
            var panel = GetField<MechanismPanel>(view, "_activePanel");
            Check(panel != null && panel.MechanismId == "drawer_lock", "mirror panel opened");
            if (panel != null)
            {
                Invoke(panel, "Submit");
                Check(!runtime.IsMechanismSolved("drawer_lock"), "wrong mirror answer rejected");
                var mirrorAnswer = runtime.Script.mechanisms[0].answer;
                for (var i = 0; i < mirrorAnswer.Length; i++)
                {
                    if (mirrorAnswer[i] == "\\")
                    {
                        Invoke(panel, "Rotate", i);
                    }
                }
                Invoke(panel, "Submit");
                Check(runtime.IsMechanismSolved("drawer_lock"), "correct mirror answer accepted");
                Check(runtime.HasItem("kerosene"), "drawer gives kerosene");
                Check(GetField<MechanismPanel>(view, "_activePanel") == null, "panel closes after success");
            }

            SelectInventory(view, runtime, "lamp_wick");
            Invoke(view, "OnHotspotClicked", "lamp");
            SelectInventory(view, runtime, "kerosene");
            Invoke(view, "OnHotspotClicked", "lamp");
            SelectInventory(view, runtime, "matches");
            Invoke(view, "OnHotspotClicked", "lamp");
            Check(runtime.HasFlag("lamp_lit"), "lamp is lit");

            SelectInventory(view, runtime, "lantern");
            Invoke(view, "OnHotspotClicked", "signal_stand");
            Check(runtime.Completed, "night completes through the real view callbacks");

            var ending = GetField<GameObject>(view, "_endingOverlay");
            Check(ending != null && ending.activeSelf, "ending overlay is shown");

            var completedCount = 0;
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].type == "day_completed")
                {
                    completedCount++;
                }
            }
            Check(completedCount == 1, "day_completed emitted once");
        }

        private static void SelectInventory(object view, SceneRuntime runtime, string itemId)
        {
            var inventory = runtime.Snapshot().inventory;
            for (var i = 0; i < inventory.Length; i++)
            {
                if (inventory[i] == itemId)
                {
                    Invoke(view, "OnInventorySlotClicked", i);
                    Check(runtime.SelectedItem == itemId, "selected inventory item " + itemId);
                    return;
                }
            }
            Check(false, "inventory item not found: " + itemId);
        }

        private static T GetField<T>(object target, string field) where T : class
        {
            var type = target.GetType();
            while (type != null)
            {
                var info = type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic |
                                                BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (info != null)
                {
                    return info.GetValue(target) as T;
                }
                type = type.BaseType;
            }
            throw new MissingFieldException(target.GetType().Name, field);
        }

        private static object Invoke(object target, string method, params object[] args)
        {
            var type = target.GetType();
            MethodInfo info = null;
            while (type != null && info == null)
            {
                info = type.GetMethod(method, BindingFlags.Instance | BindingFlags.Public |
                                              BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                type = type.BaseType;
            }
            if (info == null)
            {
                throw new MissingMethodException(target.GetType().Name, method);
            }
            return info.Invoke(target, args);
        }

        private static void Check(bool condition, string message)
        {
            _assertions++;
            if (!condition)
            {
                _failures++;
                Debug.LogError("[NightPlaySmoke] FAIL: " + message);
            }
        }
    }
}
#endif
