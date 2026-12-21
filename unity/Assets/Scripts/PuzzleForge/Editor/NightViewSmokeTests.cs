#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PuzzleForge.Night;

namespace PuzzleForge.Editor
{
    /// <summary>
    /// Edit-mode construction smoke tests for the runtime uGUI layer. They do not
    /// enter Play Mode, but they execute the same build/interaction code paths.
    /// Menu: PuzzleForge > Run Night View Smoke Tests
    /// CLI:  -executeMethod PuzzleForge.Editor.NightViewSmokeTests.RunAll
    /// </summary>
    public static class NightViewSmokeTests
    {
        private static int _failures;
        private static int _assertions;

        [MenuItem("PuzzleForge/Run Night View Smoke Tests")]
        public static void RunAll()
        {
            _failures = 0;
            _assertions = 0;

            try
            {
                TestView("night1", true);
                TestView("example_multirooms", false);
                TestBootstrap();
                TestPanels();
            }
            catch (Exception ex)
            {
                _failures++;
                Debug.LogError("[NightViewSmoke] EXCEPTION: " + ex);
            }

            if (_failures > 0)
            {
                var message = "[NightViewSmoke] FAILED: " + _failures + " of " + _assertions + " assertion(s).";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }
            Debug.Log("[NightViewSmoke] PASS: " + _assertions + " assertion(s).");
        }

        private static void TestView(string resourceName, bool interact)
        {
            var hadCamera = Camera.main != null;
            var hadEventSystem = UnityEngine.Object.FindObjectOfType<EventSystem>() != null;
            var root = new GameObject("NightViewSmoke_" + resourceName);
            try
            {
                var script = LoadScript(resourceName);
                var runtime = new SceneRuntime();
                runtime.Load(script);
                var view = root.AddComponent<PuzzleForge.Night.SceneView>();
                view.Initialize(runtime, script);

                Check(view.Runtime == runtime, resourceName + ": view has runtime");
                Check(root.GetComponentsInChildren<Canvas>(true).Length == 1,
                    resourceName + ": one canvas built");
                Check(root.GetComponentsInChildren<HotspotBehaviour>(true).Length > 0,
                    resourceName + ": hotspots built");
                if (resourceName == "night1")
                {
                    Check(CountTransformsStartingWith(root.transform, "Part") >= 50,
                        "night1: multi-part hotspot visuals built");
                }

                if (interact)
                {
                    // Exercise the real UI callbacks, not just the runtime.
                    Invoke(view, "OnHotspotClicked", "crowbar");
                    Check(runtime.HasItem("crowbar"), "view click picks up crowbar");
                    Invoke(view, "OnInventorySlotClicked", 0);
                    Check(runtime.SelectedItem == "crowbar", "view slot click selects crowbar");
                    Invoke(view, "OnHotspotClicked", "toolbox");
                    Check(runtime.HasFlag("toolbox_open"), "view click uses crowbar on toolbox");
                    Invoke(view, "OnHint");
                    Check(runtime.HintsUsed == 1, "view hint button opens a hint");

                    // M2 handoff controls: hide local hint/restart and lock M1 input.
                    view.SetBottomActionButtonsVisible(false);
                    view.SetInputEnabled(false);
                    view.SetNarrativeEndingEnabled(false);
                    Check(!view.BottomActionButtonsVisible && !view.InputEnabled &&
                          !view.NarrativeEndingEnabled, "view exposes M2 control states");
                    Check(GameObject.Find("HintButton") == null && GameObject.Find("RestartButton") == null,
                        "M1 bottom action buttons hidden");
                    Invoke(view, "ShowEnding");
                    var endingOverlay = FindInactive(root.transform, "EndingOverlay");
                    Check(endingOverlay != null && !endingOverlay.activeSelf,
                        "M1 narrative ending overlay is suppressed for M2");

                    // M2 handoff: loading a different script replaces the rendered scene.
                    runtime.Load(LoadScript("example_multirooms"));
                    Check(runtime.Script.rooms.Length == 2, "runtime loaded a second script");
                    Check(root.GetComponentsInChildren<Canvas>(true).Length == 1,
                        "view rebuilt exactly one canvas after Load");
                    Check(CountTransformsStartingWith(root.transform, "RoomTab") == 2,
                        "rebuilt view has a tab for each room");
                    Check(!runtime.HasItem("crowbar"), "Load reset the old state");
                    Check(!view.InputEnabled && !view.BottomActionButtonsVisible &&
                          !view.NarrativeEndingEnabled,
                        "M2 view controls survive a Load-driven rebuild");
                    var raycaster = root.GetComponentInChildren<Canvas>(true).GetComponent<GraphicRaycaster>();
                    Check(raycaster != null && !raycaster.enabled, "M1 input remains locked after rebuild");
                    Check(GameObject.Find("HintButton") == null && GameObject.Find("RestartButton") == null,
                        "bottom action buttons stay hidden after rebuild");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                if (!hadCamera && Camera.main != null)
                {
                    UnityEngine.Object.DestroyImmediate(Camera.main.gameObject);
                }
                if (!hadEventSystem)
                {
                    var eventSystem = UnityEngine.Object.FindObjectOfType<EventSystem>();
                    if (eventSystem != null)
                    {
                        UnityEngine.Object.DestroyImmediate(eventSystem.gameObject);
                    }
                }
            }
        }

        private static void TestBootstrap()
        {
            var hadCamera = Camera.main != null;
            var hadEventSystem = UnityEngine.Object.FindObjectOfType<EventSystem>() != null;
            var root = new GameObject("NightBootstrapSmoke");
            try
            {
                var bootstrap = root.AddComponent<NightSceneBootstrap>();
                if (!bootstrap.IsReady)
                {
                    Check(bootstrap.LoadFromResources("night_scripts/night1"),
                        "bootstrap loads night1 from Resources");
                }
                Check(bootstrap.IsReady, "bootstrap is ready");
                Check(bootstrap.Runtime != null && bootstrap.View != null, "bootstrap exposes runtime and view");
                Check(bootstrap.Runtime.Script.script_id == "ns_night1_v1", "bootstrap loaded the expected script");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                if (!hadCamera && Camera.main != null)
                {
                    UnityEngine.Object.DestroyImmediate(Camera.main.gameObject);
                }
                if (!hadEventSystem)
                {
                    var eventSystem = UnityEngine.Object.FindObjectOfType<EventSystem>();
                    if (eventSystem != null)
                    {
                        UnityEngine.Object.DestroyImmediate(eventSystem.gameObject);
                    }
                }
            }
        }

        private static GameObject FindInactive(Transform root, string name)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].name == name)
                {
                    return all[i].gameObject;
                }
            }
            return null;
        }

        private static int CountTransformsStartingWith(Transform root, string prefix)
        {
            var count = 0;
            var all = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].name.StartsWith(prefix, StringComparison.Ordinal) &&
                    all[i].name.Length > prefix.Length && char.IsDigit(all[i].name[prefix.Length]))
                {
                    count++;
                }
            }
            return count;
        }

        private static void TestPanels()
        {
            var overlay = new GameObject("PanelOverlay", typeof(RectTransform));
            try
            {
                var night = LoadScript("night1");
                var symbolPanel = MechanismPanelFactory.Create(night.mechanisms[0], overlay.transform, "抽屉",
                    answer => { }, () => { });
                Check(symbolPanel != null, "symbol panel created");
                Invoke(symbolPanel, "Cycle", 0);
                Invoke(symbolPanel, "Cycle", 2);
                Invoke(symbolPanel, "Cycle", 2);
                var symbolAnswer = symbolPanel.CollectAnswer();
                Check(symbolAnswer.Length == 3 && symbolAnswer[0] == "△" && symbolAnswer[1] == "○" &&
                      symbolAnswer[2] == "□", "symbol panel cycles to the configured answer");
                UnityEngine.Object.DestroyImmediate(symbolPanel.gameObject);

                var example = LoadScript("example_multirooms");
                var submitted = new string[0];
                var switchPanel = MechanismPanelFactory.Create(example.mechanisms[0], overlay.transform, "闸刀",
                    answer => submitted = answer, () => { });
                Check(switchPanel != null, "switch panel created");
                Invoke(switchPanel, "Toggle", "blue");
                Invoke(switchPanel, "Toggle", "red");
                Check(submitted.Length == 0, "switch panel waits for the full sequence");
                Invoke(switchPanel, "Toggle", "green");
                Check(submitted.Length == 3 && submitted[0] == "blue" && submitted[1] == "red" &&
                      submitted[2] == "green", "switch panel auto-submits the full sequence");
                UnityEngine.Object.DestroyImmediate(switchPanel.gameObject);

                var sliderPanel = MechanismPanelFactory.Create(example.mechanisms[1], overlay.transform, "阀门",
                    answer => { }, () => { });
                Check(sliderPanel != null, "slider panel created");
                for (var i = 0; i < 4; i++)
                {
                    Invoke(sliderPanel, "Adjust", 1f);
                }
                var sliderAnswer = sliderPanel.CollectAnswer();
                Check(sliderAnswer.Length == 1 && sliderAnswer[0] == "4", "slider panel reaches step 4");
                sliderPanel.ShowFeedback("测试反馈", false);
                UnityEngine.Object.DestroyImmediate(sliderPanel.gameObject);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(overlay);
            }
        }

        private static SceneScript LoadScript(string resourceName)
        {
            var path = Path.Combine(Application.dataPath, "Resources", "night_scripts", resourceName + ".json");
            return SceneScriptLoader.LoadFromFile(path);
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
                Debug.LogError("[NightViewSmoke] FAIL: " + message);
            }
        }
    }
}
#endif
