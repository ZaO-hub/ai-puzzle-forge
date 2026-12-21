using System;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>
    /// Scene entry point for the data-driven night scene. It loads one SceneScript
    /// resource, creates the SceneRuntime and attaches SceneView. M2 can use
    /// <see cref="Runtime"/> for Load/OnEvent/Snapshot/Restore/Completed.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class NightSceneBootstrap : MonoBehaviour
    {
        [SerializeField] private string scriptResourcePath = "night_scripts/night1";

        public SceneRuntime Runtime { get; private set; }
        public SceneView View { get; private set; }
        public bool IsReady { get; private set; }
        public string LoadError { get; private set; }

        public string ScriptResourcePath
        {
            get { return scriptResourcePath; }
            set { scriptResourcePath = value; }
        }

        private void Awake()
        {
            LoadFromResources(scriptResourcePath);
        }

        /// <summary>Load and start a script resource (without the .json extension).</summary>
        public bool LoadFromResources(string resourcePath)
        {
            if (IsReady)
            {
                Debug.LogWarning("[PuzzleForge] NightSceneBootstrap is already running; call SceneRuntime.Load/Reset instead.");
                return false;
            }

            try
            {
                var script = SceneScriptLoader.LoadFromResources(resourcePath);
                StartWithScript(script);
                LoadError = null;
                return true;
            }
            catch (Exception ex)
            {
                LoadError = ex.Message;
                Debug.LogError("[PuzzleForge] Failed to load night script '" + resourcePath + "': " + ex);
                ShowFatalError(ex.Message);
                return false;
            }
        }

        private void StartWithScript(SceneScript script)
        {
            Runtime = new SceneRuntime();
            Runtime.Load(script);

            View = gameObject.GetComponent<SceneView>();
            if (View == null)
            {
                View = gameObject.AddComponent<SceneView>();
            }
            View.Initialize(Runtime, script);
            IsReady = true;
        }

        private void ShowFatalError(string message)
        {
            var canvasGo = new GameObject("NightErrorCanvas", typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var background = SceneUi.FullImage("Background", canvasGo.transform,
                new Color(0.02f, 0.03f, 0.05f, 1f));
            var titleRt = SceneUi.Centered("Title", background.transform, new Vector2(0f, 140f),
                new Vector2(1200f, 80f));
            SceneUi.Label(titleRt, "场景脚本加载失败", 54, SceneUi.ColText, TextAnchor.MiddleCenter);

            var bodyRt = SceneUi.Centered("Body", background.transform, new Vector2(0f, -10f),
                new Vector2(1300f, 260f));
            SceneUi.Label(bodyRt, message ?? "未知错误", 28, new Color(1f, 0.68f, 0.58f),
                TextAnchor.MiddleCenter);

            var hintRt = SceneUi.Centered("Hint", background.transform, new Vector2(0f, -220f),
                new Vector2(1300f, 80f));
            SceneUi.Label(hintRt, "检查 Assets/Resources/night_scripts/ 下的 JSON，或运行 PuzzleForge > Validate Night Scripts。",
                22, SceneUi.ColDim, TextAnchor.MiddleCenter);
        }
    }
}
