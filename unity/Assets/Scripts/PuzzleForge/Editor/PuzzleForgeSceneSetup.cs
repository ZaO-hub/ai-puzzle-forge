#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

using PuzzleForge.Core;
using PuzzleForge.Runtime;
using PuzzleForge.Telemetry;
using PuzzleForge.UI;

namespace PuzzleForge.Editor
{
    /// <summary>
    /// Builds a complete, runnable demo scene and an <see cref="ApiConfig"/> asset.
    /// This is intentionally a deterministic generator instead of a hand-authored
    /// .unity file, so the scene always matches the code.
    ///
    /// * Menu:  PuzzleForge > Setup Demo Scene
    /// * CLI:    Unity.exe -batchmode -nographics -quit
    ///           -projectPath <unity> -executeMethod PuzzleForge.Editor.PuzzleForgeSceneSetup.BuildDemoScene
    /// </summary>
    public static class PuzzleForgeSceneSetup
    {
        private const string ConfigPath = "Assets/PuzzleForge/ApiConfig.asset";
        private const string ScenePath = "Assets/Scenes/Main.unity";

        private static readonly Color Bg = new Color(0.07f, 0.09f, 0.13f, 1f);
        private static readonly Color PanelBg = new Color(0f, 0f, 0f, 0.85f);
        private static readonly Color ButtonBg = new Color(0.16f, 0.35f, 0.55f, 1f);
        private static readonly Color HintBg = new Color(0.22f, 0.42f, 0.28f, 1f);
        private static readonly Color Paper = new Color(0.96f, 0.94f, 0.86f, 1f);

        [MenuItem("PuzzleForge/Setup Demo Scene")]
        public static void BuildDemoScene()
        {
            Build();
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

            var hud = BuildUi(controller);

            SetRef(telemetry, "client", client);
            SetRef(offlineCache, "client", client);
            SetRef(controller, "client", client);
            SetRef(controller, "telemetry", telemetry);
            SetRef(controller, "offlineCache", offlineCache);
            SetRef(controller, "hud", hud);
            SetBool(controller, "autoStart", true);

            EnsureFolder("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();

            Debug.Log("[PuzzleForge] demo scene saved to " + ScenePath + " — fill ApiConfig.apiKey then press Play.");
            Selection.activeGameObject = controller.gameObject;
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

        // -------------------------------------------------------------------- UI
        private static PuzzleHUD BuildUi(GameSessionController controller)
        {
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            if (UnityEngine.Object.FindObjectOfType<EventSystem>() == null)
            {
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            }

            var root = canvasGo.transform;
            var bg = Panel("Background", root, Bg);
            bg.raycastTarget = false;

            var title = Text("Title", root, 44, TextAnchor.MiddleCenter, Paper);
            Place(title.rectTransform, Mid, new Vector2(0f, 420f), new Vector2(1000f, 70f));

            var meta = Text("Meta", root, 24, TextAnchor.MiddleCenter, new Color(0.75f, 0.8f, 0.85f));
            Place(meta.rectTransform, Mid, new Vector2(0f, 375f), new Vector2(900f, 40f));

            var narrative = Text("Narrative", root, 26, TextAnchor.UpperCenter, Paper);
            Place(narrative.rectTransform, Mid, new Vector2(0f, 300f), new Vector2(1240f, 180f));

            var clues = Text("Clues", root, 28, TextAnchor.MiddleLeft, Paper);
            Place(clues.rectTransform, Mid, new Vector2(0f, 60f), new Vector2(1240f, 320f));

            var hint = Text("Hint", root, 24, TextAnchor.MiddleLeft, new Color(0.55f, 0.85f, 0.62f));
            Place(hint.rectTransform, Mid, new Vector2(-360f, -180f), new Vector2(760f, 130f));

            var status = Text("Status", root, 22, TextAnchor.MiddleCenter, Color.white);
            Place(status.rectTransform, Mid, new Vector2(0f, 490f), new Vector2(1000f, 40f));

            var profile = Text("Profile", root, 22, TextAnchor.MiddleLeft, Color.white);
            Place(profile.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(40f, -60f), new Vector2(620f, 40f));

            var rank = Text("Rank", root, 30, TextAnchor.MiddleLeft, new Color(1f, 0.8f, 0.35f));
            Place(rank.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(40f, -110f), new Vector2(300f, 50f));

            var progress = Text("Progress", root, 24, TextAnchor.MiddleRight, Color.white);
            Place(progress.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-40f, -60f), new Vector2(340f, 40f));

            var timer = Text("Timer", root, 32, TextAnchor.MiddleRight, Color.white);
            Place(timer.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-40f, -115f), new Vector2(240f, 50f));

            var answer = Input("AnswerInput", root, new Vector2(0f, -320f), new Vector2(720f, 72f));

            var submit = Button("SubmitButton", root, "提交答案", new Vector2(220f, 72f), new Vector2(430f, -320f), ButtonBg);
            var hintBtn = Button("HintButton", root, "提示", new Vector2(180f, 60f), new Vector2(-290f, -420f), HintBg);
            var skipBtn = Button("SkipButton", root, "跳过", new Vector2(180f, 60f), new Vector2(-70f, -420f), new Color(0.4f, 0.3f, 0.2f));
            var continueBtn = Button("ContinueButton", root, "下一题", new Vector2(230f, 72f), new Vector2(430f, -420f), new Color(0.55f, 0.4f, 0.2f));
            continueBtn.gameObject.SetActive(false);

            submit.onClick.AddListener(controller.SubmitAnswer);
            hintBtn.onClick.AddListener(controller.RequestHint);
            skipBtn.onClick.AddListener(controller.SkipPuzzle);
            continueBtn.onClick.AddListener(controller.Continue);

            // feedback overlay (rendered above gameplay text)
            var feedbackPanel = Panel("FeedbackPanel", root, PanelBg);
            var feedback = Text("Feedback", feedbackPanel.transform, 28, TextAnchor.MiddleCenter, Paper);
            Place(feedback.rectTransform, Mid, new Vector2(0f, -90f), new Vector2(1000f, 140f));
            var score = Text("Score", feedbackPanel.transform, 26, TextAnchor.MiddleCenter, new Color(1f, 0.8f, 0.35f));
            Place(score.rectTransform, Mid, new Vector2(0f, -200f), new Vector2(640f, 50f));
            feedbackPanel.gameObject.SetActive(false);

            // session complete overlay
            var completePanel = Panel("SessionCompletePanel", root, PanelBg);
            var summary = Text("SessionSummary", completePanel.transform, 34, TextAnchor.MiddleCenter, Paper);
            Place(summary.rectTransform, Mid, new Vector2(0f, 20f), new Vector2(900f, 200f));
            completePanel.gameObject.SetActive(false);

            // loading overlay
            var loadingPanel = Panel("LoadingPanel", root, new Color(0f, 0f, 0f, 0.6f));
            var loading = Text("Loading", loadingPanel.transform, 30, TextAnchor.MiddleCenter, Paper);
            Place(loading.rectTransform, Mid, new Vector2(0f, 0f), new Vector2(800f, 60f));
            loadingPanel.gameObject.SetActive(false);

            var hud = new GameObject("PuzzleHUD").AddComponent<PuzzleHUD>();
            var so = new SerializedObject(hud);
            so.FindProperty("titleText").objectReferenceValue = title;
            so.FindProperty("metaText").objectReferenceValue = meta;
            so.FindProperty("narrativeText").objectReferenceValue = narrative;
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
            so.FindProperty("sessionCompletePanel").objectReferenceValue = completePanel.gameObject;
            so.FindProperty("sessionSummaryText").objectReferenceValue = summary;
            so.FindProperty("loadingPanel").objectReferenceValue = loadingPanel.gameObject;
            so.FindProperty("loadingText").objectReferenceValue = loading;
            so.FindProperty("statusText").objectReferenceValue = status;
            so.ApplyModifiedPropertiesWithoutUndo();
            return hud;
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

        private static void SetBool<T>(T target, string field, bool value) where T : UnityEngine.Object
        {
            var so = new SerializedObject(target);
            var property = so.FindProperty(field);
            if (property != null)
            {
                property.boolValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
#endif
