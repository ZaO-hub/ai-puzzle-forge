using System;
using System.IO;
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

        // Optional explicit catalog. When empty, the bootstrap looks for
        // Resources/night_catalogs/<script name> so ordinary scenes stay
        // configuration-free.
        [SerializeField] private string variantCatalogResourcePath = "";

        public SceneRuntime Runtime { get; private set; }
        public SceneView View { get; private set; }
        public bool IsReady { get; private set; }
        public string LoadError { get; private set; }
        public string ResolvedResourcePath { get; private set; }

        public string ScriptResourcePath
        {
            get { return scriptResourcePath; }
            set { scriptResourcePath = value; }
        }

        private void Awake()
        {
            LoadFromResources(ResolveResourcePath(scriptResourcePath));
        }

        /// <summary>
        /// Pick one variant from an optional catalog so a replay does not show the
        /// exact same mirror layout. Explicit individual resource paths bypass the
        /// catalog because no matching catalog resource exists.
        /// </summary>
        private string ResolveResourcePath(string basePath)
        {
            if (string.IsNullOrEmpty(basePath))
            {
                return basePath;
            }

            var catalogPath = variantCatalogResourcePath;
            if (string.IsNullOrEmpty(catalogPath))
            {
                var baseName = Path.GetFileNameWithoutExtension(basePath);
                if (string.IsNullOrEmpty(baseName))
                {
                    return basePath;
                }
                catalogPath = "night_catalogs/" + baseName;
            }

            var asset = Resources.Load<TextAsset>(catalogPath);
            if (asset == null)
            {
                return basePath;
            }

            NightVariantCatalog catalog = null;
            try
            {
                catalog = JsonUtility.FromJson<NightVariantCatalog>(asset.text);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[PuzzleForge] Could not parse variant catalog '" + catalogPath +
                                 "': " + ex.Message);
            }

            if (catalog == null || catalog.variants == null || catalog.variants.Length == 0)
            {
                return basePath;
            }

            var count = catalog.variants.Length;
            var start = (int)(DateTime.UtcNow.Ticks % count);
            var preferenceKey = "puzzleforge.night.variant." + catalogPath;
            var lastIndex = PlayerPrefs.GetInt(preferenceKey, -1);
            if (count > 1 && lastIndex >= 0 && lastIndex < count && start == lastIndex)
            {
                // Avoid showing the exact same mirror layout twice in a row.
                start = (start + 1) % count;
            }

            for (var offset = 0; offset < count; offset++)
            {
                var index = (start + offset) % count;
                var candidate = catalog.variants[index];
                if (string.IsNullOrEmpty(candidate))
                {
                    continue;
                }
                SceneScript ignored;
                string error;
                if (SceneScriptLoader.TryLoadFromResources(candidate, out ignored, out error))
                {
                    PlayerPrefs.SetInt(preferenceKey, index);
                    PlayerPrefs.Save();
                    Debug.Log("[PuzzleForge] Selected night variant '" + candidate + "'.");
                    return candidate;
                }
                Debug.LogWarning("[PuzzleForge] Skipping invalid night variant '" + candidate + "': " + error);
            }
            return basePath;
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
                ResolvedResourcePath = resourcePath;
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
