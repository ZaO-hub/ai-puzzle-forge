#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

using PuzzleForge.Core;
using PuzzleForge.Night;
using PuzzleForge.Run;
using PuzzleForge.Runtime;
using PuzzleForge.Sandbox;
using PuzzleForge.Telemetry;
using PuzzleForge.UI;

namespace PuzzleForge.Editor
{
    /// <summary>
    /// Builds the complete game: managers, a menu screen, a gameplay HUD and a
    /// summary screen, all wired to <see cref="GameManager"/>.
    ///
    /// * Menu:  PuzzleForge > Setup Demo Scene
    /// * CLI:    Unity.exe -batchmode -nographics -quit
    ///           -projectPath <unity> -executeMethod PuzzleForge.Editor.PuzzleForgeSceneSetup.BuildDemoScene
    /// </summary>
    public static class PuzzleForgeSceneSetup
    {
        private const string ConfigPath = "Assets/PuzzleForge/ApiConfig.asset";
        private const string ScenePath = "Assets/Scenes/Main.unity";
        private const string NightScenePath = "Assets/Scenes/Night1.unity";
        private const string RunScenePath = "Assets/Scenes/Run.unity";
        private const string SandboxScenePath = "Assets/Scenes/Sandbox.unity";
        private const string SandboxConfigPath = "Assets/PuzzleForge/SandboxConfig.asset";

        private static readonly Color Bg = new Color(0.07f, 0.09f, 0.13f, 1f);
        private static readonly Color PanelBg = new Color(0f, 0f, 0f, 0.85f);
        private static readonly Color PrimaryBtn = new Color(0.16f, 0.35f, 0.55f, 1f);
        private static readonly Color HintBtn = new Color(0.22f, 0.42f, 0.28f, 1f);
        private static readonly Color WarmBtn = new Color(0.55f, 0.4f, 0.2f, 1f);
        private static readonly Color Paper = new Color(0.96f, 0.94f, 0.86f, 1f);
        private static readonly Color Gold = new Color(1f, 0.8f, 0.35f);

        [MenuItem("PuzzleForge/Setup Demo Scene")]
        public static void BuildDemoScene()
        {
            Build();
        }

        [MenuItem("PuzzleForge/Setup Night 1 Scene")]
        public static void BuildNightSceneMenu()
        {
            BuildNightScene();
        }

        [MenuItem("PuzzleForge/Setup Run Scene")]
        public static void BuildRunSceneMenu()
        {
            BuildRunScene();
        }

        /// <summary>
        /// M2 run loop entry: RunSceneBootstrap builds all M2 UI at runtime and uses
        /// MockRunApi by default. Uncheck Use Mock + assign Api Config to switch to M3.
        /// </summary>
        public static void BuildRunScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "Run";

            CreateCamera();
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var config = EnsureConfig();
            var client = new GameObject("PuzzleForgeClient").AddComponent<PuzzleForgeClient>();
            SetRef(client, "config", config);
            var telemetry = new GameObject("TelemetryBuffer").AddComponent<TelemetryBuffer>();
            SetRef(telemetry, "client", client);

            var bootstrap = new GameObject("RunScene", typeof(RunSceneBootstrap))
                .GetComponent<RunSceneBootstrap>();
            var so = new SerializedObject(bootstrap);
            so.FindProperty("useMock").boolValue = true;
            so.FindProperty("playerId").stringValue = config.playerId;
            so.FindProperty("apiConfig").objectReferenceValue = config;
            so.FindProperty("mockConfigResource").stringValue = "run_mock/mock_config";
            so.FindProperty("mockOutcome").stringValue = "";
            so.ApplyModifiedPropertiesWithoutUndo();

            EnsureFolder("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, RunScenePath);

            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == RunScenePath))
            {
                scenes.Insert(0, new EditorBuildSettingsScene(RunScenePath, true));
            }
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[PuzzleForge] run scene saved to " + RunScenePath +
                      " — open it and press Play (Mock mode by default).");
        }

        [MenuItem("PuzzleForge/Setup Sandbox Scene")]
        public static void BuildSandboxSceneMenu()
        {
            BuildSandboxScene();
        }

        /// <summary>
        /// M6 isolated realtime-generation sandbox. The admin/sandbox key is left
        /// empty in SandboxConfig.asset and must be filled locally, never committed.
        /// </summary>
        public static void BuildSandboxScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "Sandbox";

            CreateCamera();
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var config = EnsureSandboxConfig();
            var go = new GameObject("SandboxScene", typeof(SandboxController));
            var controller = go.GetComponent<SandboxController>();
            SetRef(controller, "config", config);

            EnsureFolder("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, SandboxScenePath);

            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == SandboxScenePath))
            {
                scenes.Insert(0, new EditorBuildSettingsScene(SandboxScenePath, true));
            }
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[PuzzleForge] sandbox scene saved to " + SandboxScenePath +
                      " — enable PUZZLEFORGE_SANDBOX_ENABLED=true on the backend and fill SandboxConfig key locally.");
        }

        private static SandboxConfig EnsureSandboxConfig()
        {
            var config = AssetDatabase.LoadAssetAtPath<SandboxConfig>(SandboxConfigPath);
            if (config != null)
            {
                return config;
            }
            EnsureFolder("Assets/PuzzleForge");
            config = ScriptableObject.CreateInstance<SandboxConfig>();
            config.baseUrl = "http://127.0.0.1:8077";
            config.sandboxApiKey = "";
            config.timeoutSeconds = 60;
            config.defaultTier = 1;
            config.defaultTheme = "雾港灯塔 · 门厅";
            AssetDatabase.CreateAsset(config, SandboxConfigPath);
            AssetDatabase.SaveAssets();
            return config;
        }

        /// <summary>
        /// Data-driven night scene: NightSceneBootstrap loads Resources/night_scripts/night1.json
        /// and SceneView builds the whole silhouette scene and UI at runtime.
        /// No backend / API key is needed for this local single-player scene.
        /// </summary>
        public static void BuildNightScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "Night1";

            CreateCamera();
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            var bootstrap = new GameObject("NightScene", typeof(NightSceneBootstrap)).GetComponent<NightSceneBootstrap>();
            var bootstrapSo = new SerializedObject(bootstrap);
            var pathProperty = bootstrapSo.FindProperty("scriptResourcePath");
            if (pathProperty != null)
            {
                pathProperty.stringValue = "night_scripts/night1";
                bootstrapSo.ApplyModifiedPropertiesWithoutUndo();
            }

            EnsureFolder("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, NightScenePath);

            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == NightScenePath))
            {
                scenes.Insert(0, new EditorBuildSettingsScene(NightScenePath, true));
            }
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[PuzzleForge] night 1 scene saved to " + NightScenePath +
                      " — open it and press Play. Script: Resources/night_scripts/night1.json");
        }

        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "Main";

            var config = EnsureConfig();
            var client = new GameObject("PuzzleForgeClient").AddComponent<PuzzleForgeClient>();
            SetRef(client, "config", config);

            var telemetry = new GameObject("TelemetryBuffer").AddComponent<TelemetryBuffer>();
            var offlineCache = new GameObject("OfflineCache").AddComponent<OfflineCache>();
            var controller = new GameObject("GameSessionController").AddComponent<GameSessionController>();

            SetRef(telemetry, "client", client);
            SetRef(offlineCache, "client", client);
            SetRef(controller, "client", client);
            SetRef(controller, "telemetry", telemetry);
            SetRef(controller, "offlineCache", offlineCache);

            var gameManager = new GameObject("GameManager").AddComponent<GameManager>();
            var canvas = BuildCanvas();
            CreateCamera();

            var menuRoot = BuildMenu(canvas.transform, gameManager, out var menu);
            var gameplayRoot = BuildGameplay(canvas.transform, controller, out var hud);
            var summaryRoot = BuildSummary(canvas.transform, gameManager, out var summary);

            SetRef(controller, "hud", hud);
            SetRef(gameManager, "client", client);
            SetRef(gameManager, "sessionController", controller);
            SetRef(gameManager, "menu", menu);
            SetRef(gameManager, "summary", summary);
            SetRef(gameManager, "menuRoot", menuRoot.gameObject);
            SetRef(gameManager, "gameplayRoot", gameplayRoot.gameObject);
            SetRef(gameManager, "summaryRoot", summaryRoot.gameObject);

            menuRoot.gameObject.SetActive(true);
            gameplayRoot.gameObject.SetActive(false);
            summaryRoot.gameObject.SetActive(false);

            EnsureFolder("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();

            Debug.Log("[PuzzleForge] game scene saved to " + ScenePath + " — fill ApiConfig.apiKey then press Play.");
            Selection.activeGameObject = gameManager.gameObject;
        }

        // ---------------------------------------------------------------- config
        private static ApiConfig EnsureConfig()
        {
            var config = AssetDatabase.LoadAssetAtPath<ApiConfig>(ConfigPath);
            if (config != null)
            {
                return config;
            }
            EnsureFolder("Assets/PuzzleForge");
            config = ScriptableObject.CreateInstance<ApiConfig>();
            AssetDatabase.CreateAsset(config, ConfigPath);
            AssetDatabase.SaveAssets();
            return config;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }
            var parent = path.Substring(0, path.LastIndexOf('/'));
            var leaf = path.Substring(path.LastIndexOf('/') + 1);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        // ------------------------------------------------------------------ root
        private static Canvas BuildCanvas()
        {
            var go = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            if (Object.FindObjectOfType<EventSystem>() == null)
            {
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            }
            return canvas;
        }

        private static void CreateCamera()
        {
            var go = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            go.tag = "MainCamera";
            var camera = go.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Bg;
            camera.orthographic = true;
        }

        private static Image BuildMenu(Transform parent, GameManager gameManager, out MainMenuScreen screen)
        {
            var root = Panel("MenuPanel", parent, Bg);
            root.raycastTarget = false;

            var title = Text("Title", root.transform, 72, TextAnchor.MiddleCenter, Paper);
            Place(title.rectTransform, Mid, new Vector2(0f, 300f), new Vector2(1000f, 90f));
            title.text = "谜境工坊";

            var subtitle = Text("Subtitle", root.transform, 26, TextAnchor.MiddleCenter, new Color(0.7f, 0.76f, 0.82f));
            Place(subtitle.rectTransform, Mid, new Vector2(0f, 240f), new Vector2(800f, 40f));
            subtitle.text = "AI 生成 · 难度自适应 · 每日挑战";

            var rating = Text("Rating", root.transform, 30, TextAnchor.MiddleCenter, Color.white);
            Place(rating.rectTransform, Mid, new Vector2(0f, 140f), new Vector2(600f, 44f));
            rating.text = "评分 —";

            var rank = Text("Rank", root.transform, 60, TextAnchor.MiddleCenter, Gold);
            Place(rank.rectTransform, Mid, new Vector2(0f, 78f), new Vector2(400f, 70f));
            rank.text = "—";

            var streak = Text("Streak", root.transform, 24, TextAnchor.MiddleCenter, Color.white);
            Place(streak.rectTransform, Mid, new Vector2(0f, 20f), new Vector2(600f, 40f));
            streak.text = "连胜 — · 已解 — 题";

            var theme = Text("Theme", root.transform, 28, TextAnchor.MiddleCenter, Paper);
            Place(theme.rectTransform, Mid, new Vector2(0f, -80f), new Vector2(500f, 50f));
            theme.text = "主题：古墓探险";

            var themeBtn = Button("ThemeButton", root.transform, "切换主题", new Vector2(300f, 60f), new Vector2(0f, -160f), new Color(0.3f, 0.32f, 0.4f));
            var play = Button("PlayButton", root.transform, "开始游戏", new Vector2(380f, 80f), new Vector2(0f, -270f), PrimaryBtn);
            var daily = Button("DailyButton", root.transform, "每日挑战", new Vector2(380f, 80f), new Vector2(0f, -370f), HintBtn);
            var quit = Button("QuitButton", root.transform, "退出", new Vector2(200f, 56f), new Vector2(0f, -470f), new Color(0.35f, 0.2f, 0.2f));

            var error = Text("Error", root.transform, 24, TextAnchor.MiddleCenter, new Color(1f, 0.55f, 0.5f));
            Place(error.rectTransform, Mid, new Vector2(0f, -560f), new Vector2(1100f, 44f));
            error.text = "";

            var busy = Panel("BusyOverlay", root.transform, new Color(0f, 0f, 0f, 0.6f));
            var busyText = Text("BusyText", busy.transform, 30, TextAnchor.MiddleCenter, Paper);
            Place(busyText.rectTransform, Mid, new Vector2(0f, 0f), new Vector2(600f, 50f));
            busyText.text = "加载中…";
            busy.gameObject.SetActive(false);

            screen = root.gameObject.AddComponent<MainMenuScreen>();
            var so = new SerializedObject(screen);
            so.FindProperty("ratingText").objectReferenceValue = rating;
            so.FindProperty("rankText").objectReferenceValue = rank;
            so.FindProperty("streakText").objectReferenceValue = streak;
            so.FindProperty("themeText").objectReferenceValue = theme;
            so.FindProperty("themeButton").objectReferenceValue = themeBtn;
            so.FindProperty("playButton").objectReferenceValue = play;
            so.FindProperty("dailyButton").objectReferenceValue = daily;
            so.FindProperty("quitButton").objectReferenceValue = quit;
            so.FindProperty("busyOverlay").objectReferenceValue = busy.gameObject;
            so.FindProperty("busyText").objectReferenceValue = busyText;
            so.FindProperty("errorText").objectReferenceValue = error;
            so.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        private static Image BuildGameplay(Transform parent, GameSessionController controller, out PuzzleHUD hud)
        {
            var root = Panel("GameplayPanel", parent, Bg);
            root.raycastTarget = false;

            var title = Text("Title", root.transform, 40, TextAnchor.MiddleCenter, Paper);
            Place(title.rectTransform, Mid, new Vector2(0f, 430f), new Vector2(1000f, 64f));

            var meta = Text("Meta", root.transform, 24, TextAnchor.MiddleCenter, new Color(0.75f, 0.8f, 0.85f));
            Place(meta.rectTransform, Mid, new Vector2(0f, 388f), new Vector2(900f, 40f));

            var narrative = Text("Narrative", root.transform, 26, TextAnchor.UpperCenter, Paper);
            Place(narrative.rectTransform, Mid, new Vector2(0f, 310f), new Vector2(1240f, 170f));

            var clues = Text("Clues", root.transform, 28, TextAnchor.MiddleLeft, Paper);
            Place(clues.rectTransform, Mid, new Vector2(0f, 70f), new Vector2(1240f, 310f));

            var hint = Text("Hint", root.transform, 24, TextAnchor.MiddleLeft, new Color(0.55f, 0.85f, 0.62f));
            Place(hint.rectTransform, Mid, new Vector2(-360f, -180f), new Vector2(760f, 130f));

            var status = Text("Status", root.transform, 22, TextAnchor.MiddleCenter, Color.white);
            Place(status.rectTransform, Mid, new Vector2(0f, 495f), new Vector2(1000f, 40f));

            var profile = Text("Profile", root.transform, 22, TextAnchor.MiddleLeft, Color.white);
            Place(profile.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(40f, -60f), new Vector2(620f, 40f));

            var rank = Text("Rank", root.transform, 30, TextAnchor.MiddleLeft, Gold);
            Place(rank.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(40f, -110f), new Vector2(300f, 50f));

            var progress = Text("Progress", root.transform, 24, TextAnchor.MiddleRight, Color.white);
            Place(progress.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-40f, -60f), new Vector2(340f, 40f));

            var timer = Text("Timer", root.transform, 32, TextAnchor.MiddleRight, Color.white);
            Place(timer.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-40f, -115f), new Vector2(240f, 50f));

            var answer = Input("AnswerInput", root.transform, new Vector2(0f, -320f), new Vector2(720f, 72f));

            var submit = Button("SubmitButton", root.transform, "提交答案", new Vector2(220f, 72f), new Vector2(430f, -320f), PrimaryBtn);
            var hintBtn = Button("HintButton", root.transform, "提示", new Vector2(180f, 60f), new Vector2(-290f, -420f), HintBtn);
            var skipBtn = Button("SkipButton", root.transform, "跳过", new Vector2(180f, 60f), new Vector2(-70f, -420f), new Color(0.4f, 0.3f, 0.2f));
            var continueBtn = Button("ContinueButton", root.transform, "下一题", new Vector2(230f, 72f), new Vector2(430f, -420f), WarmBtn);
            continueBtn.gameObject.SetActive(false);

            // diagram: ASCII/Unicode scene sketch rendered in a monospace font
            var diagram = Text("Diagram", root.transform, 22, TextAnchor.MiddleCenter, new Color(0.68f, 0.88f, 1f));
            Place(diagram.rectTransform, Mid, new Vector2(0f, 205f), new Vector2(1000f, 150f));
            diagram.horizontalOverflow = HorizontalWrapMode.Overflow;
            diagram.font = Font.CreateDynamicFontFromOSFont(
                new[] { "Consolas", "Courier New", "Menlo", "Courier", "monospace" }, 22) ?? BuiltinFont();
            diagram.gameObject.SetActive(false);

            // NOTE: gameplay buttons are bound at runtime by PuzzleHUD.Bind(controller);
            // edit-time AddListener calls are NOT serialized into the scene.

            var feedbackPanel = Panel("FeedbackPanel", root.transform, PanelBg);
            var feedback = Text("Feedback", feedbackPanel.transform, 28, TextAnchor.MiddleCenter, Paper);
            Place(feedback.rectTransform, Mid, new Vector2(0f, -90f), new Vector2(1000f, 140f));
            var score = Text("Score", feedbackPanel.transform, 26, TextAnchor.MiddleCenter, Gold);
            Place(score.rectTransform, Mid, new Vector2(0f, -200f), new Vector2(640f, 50f));
            feedbackPanel.gameObject.SetActive(false);

            var loadingPanel = Panel("LoadingPanel", root.transform, new Color(0f, 0f, 0f, 0.6f));
            var loading = Text("Loading", loadingPanel.transform, 30, TextAnchor.MiddleCenter, Paper);
            Place(loading.rectTransform, Mid, new Vector2(0f, 0f), new Vector2(800f, 60f));
            loadingPanel.gameObject.SetActive(false);

            hud = root.gameObject.AddComponent<PuzzleHUD>();
            var so = new SerializedObject(hud);
            so.FindProperty("titleText").objectReferenceValue = title;
            so.FindProperty("metaText").objectReferenceValue = meta;
            so.FindProperty("narrativeText").objectReferenceValue = narrative;
            so.FindProperty("diagramText").objectReferenceValue = diagram;
            so.FindProperty("controller").objectReferenceValue = controller;
            so.FindProperty("cluesText").objectReferenceValue = clues;
            so.FindProperty("progressText").objectReferenceValue = progress;
            so.FindProperty("timerText").objectReferenceValue = timer;
            so.FindProperty("feedbackPanel").objectReferenceValue = feedbackPanel.gameObject;
            so.FindProperty("hintText").objectReferenceValue = hint;
            so.FindProperty("feedbackText").objectReferenceValue = feedback;
            so.FindProperty("scoreText").objectReferenceValue = score;
            so.FindProperty("profileText").objectReferenceValue = profile;
            so.FindProperty("rankText").objectReferenceValue = rank;
            so.FindProperty("answerInput").objectReferenceValue = answer;
            so.FindProperty("submitButton").objectReferenceValue = submit;
            so.FindProperty("hintButton").objectReferenceValue = hintBtn;
            so.FindProperty("skipButton").objectReferenceValue = skipBtn;
            so.FindProperty("continueButton").objectReferenceValue = continueBtn;
            so.FindProperty("loadingPanel").objectReferenceValue = loadingPanel.gameObject;
            so.FindProperty("loadingText").objectReferenceValue = loading;
            so.FindProperty("statusText").objectReferenceValue = status;
            so.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        private static Image BuildSummary(Transform parent, GameManager gameManager, out SummaryScreen screen)
        {
            var root = Panel("SummaryPanel", parent, Bg);
            root.raycastTarget = false;

            var title = Text("Title", root.transform, 64, TextAnchor.MiddleCenter, Paper);
            Place(title.rectTransform, Mid, new Vector2(0f, 220f), new Vector2(900f, 80f));
            title.text = "本局结束";

            var stats = Text("Stats", root.transform, 40, TextAnchor.MiddleCenter, Paper);
            Place(stats.rectTransform, Mid, new Vector2(0f, 120f), new Vector2(900f, 60f));

            var rating = Text("Rating", root.transform, 34, TextAnchor.MiddleCenter, Color.white);
            Place(rating.rectTransform, Mid, new Vector2(0f, 40f), new Vector2(900f, 50f));

            var streak = Text("Streak", root.transform, 30, TextAnchor.MiddleCenter, Gold);
            Place(streak.rectTransform, Mid, new Vector2(0f, -30f), new Vector2(600f, 44f));

            var replay = Button("ReplayButton", root.transform, "再来一局", new Vector2(380f, 76f), new Vector2(0f, -170f), PrimaryBtn);
            var menu = Button("MenuButton", root.transform, "返回主菜单", new Vector2(380f, 76f), new Vector2(0f, -270f), new Color(0.3f, 0.32f, 0.4f));

            screen = root.gameObject.AddComponent<SummaryScreen>();
            var so = new SerializedObject(screen);
            so.FindProperty("titleText").objectReferenceValue = title;
            so.FindProperty("statsText").objectReferenceValue = stats;
            so.FindProperty("ratingText").objectReferenceValue = rating;
            so.FindProperty("streakText").objectReferenceValue = streak;
            so.FindProperty("replayButton").objectReferenceValue = replay;
            so.FindProperty("menuButton").objectReferenceValue = menu;
            so.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        // -------------------------------------------------------------- helpers
        private static readonly Vector2 Mid = new Vector2(0.5f, 0.5f);

        private static Font BuiltinFont()
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return font != null ? font : Resources.GetBuiltinResource<Font>("Arial.ttf");
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void Place(RectTransform rt, Vector2 anchor, Vector2 anchoredPosition, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPosition;
            rt.sizeDelta = size;
        }

        private static void Place(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPosition, Vector2 size)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPosition;
            rt.sizeDelta = size;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static Image Panel(string name, Transform parent, Color color)
        {
            var rt = Rect(name, parent);
            Stretch(rt);
            var image = rt.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Text Text(string name, Transform parent, int size, TextAnchor align, Color color)
        {
            var rt = Rect(name, parent);
            var text = rt.gameObject.AddComponent<Text>();
            text.font = BuiltinFont();
            text.fontSize = size;
            text.alignment = align;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        private static Button Button(string name, Transform parent, string label, Vector2 size, Vector2 position, Color color)
        {
            var rt = Rect(name, parent);
            Place(rt, Mid, position, size);
            var image = rt.gameObject.AddComponent<Image>();
            image.color = color;
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = image;

            var labelRt = Rect("Text", rt);
            Stretch(labelRt);
            var text = labelRt.gameObject.AddComponent<Text>();
            text.font = BuiltinFont();
            text.fontSize = 28;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.text = label;
            text.raycastTarget = false;
            return button;
        }

        private static InputField Input(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var rt = Rect(name, parent);
            Place(rt, Mid, position, size);
            var image = rt.gameObject.AddComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0.95f);

            var input = rt.gameObject.AddComponent<InputField>();
            input.lineType = InputField.LineType.SingleLine;

            var textRt = Rect("Text", rt);
            Stretch(textRt);
            var text = textRt.gameObject.AddComponent<Text>();
            text.font = BuiltinFont();
            text.fontSize = 30;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(0.1f, 0.1f, 0.1f);
            text.supportRichText = false;
            text.raycastTarget = false;
            input.textComponent = text;

            var placeholderRt = Rect("Placeholder", rt);
            Stretch(placeholderRt);
            var placeholder = placeholderRt.gameObject.AddComponent<Text>();
            placeholder.font = BuiltinFont();
            placeholder.fontSize = 30;
            placeholder.alignment = TextAnchor.MiddleCenter;
            placeholder.color = new Color(0.5f, 0.5f, 0.5f);
            placeholder.fontStyle = FontStyle.Italic;
            placeholder.text = "输入你的答案…";
            placeholder.raycastTarget = false;
            input.placeholder = placeholder;
            return input;
        }

        private static void WireButton<T>(T target, string buttonField, UnityEngine.Events.UnityAction handler) where T : Object
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(buttonField);
            if (prop == null || prop.objectReferenceValue == null)
            {
                return;
            }
            var button = prop.objectReferenceValue as Button;
            if (button != null)
            {
                button.onClick.AddListener(handler);
            }
        }

        private static void SetRef<T>(T target, string field, UnityEngine.Object value) where T : UnityEngine.Object
        {
            var so = new SerializedObject(target);
            var property = so.FindProperty(field);
            if (property != null)
            {
                property.objectReferenceValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
#endif
