using System;
using System.Collections;
using System.Globalization;
using System.Text;
using PuzzleForge.Night;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace PuzzleForge.Sandbox
{
    [Serializable]
    public class SandboxValidationDto
    {
        public bool schema_ok;
        public bool solver_ok;
        public bool spoiler_ok;
        public string[] errors = new string[0];
    }

    [Serializable]
    public class SandboxMetaDto
    {
        public string model;
        public string prompt_variant;
        public int latency_ms;
        public int prompt_tokens;
        public int completion_tokens;
        public float cost_usd;
        public SandboxValidationDto validation;
        public bool cached;
    }

    [Serializable]
    public class SandboxGenerateResponse
    {
        public string sandbox_id;
        public SceneScript script;
        public SandboxMetaDto meta;
    }

    [Serializable]
    public class SandboxErrorBody
    {
        public string code;
        public string message;
        public SandboxErrorDetails details;
    }

    [Serializable]
    public class SandboxErrorDetails
    {
        public string[] errors = new string[0];
    }

    [Serializable]
    public class SandboxErrorEnvelope
    {
        public SandboxErrorBody error;
    }

    /// <summary>
    /// M6 sandbox screen: generates a free-form SceneScript through the isolated
    /// sandbox endpoint and plays it with the M1 SceneRuntime/SceneView.
    /// The sandbox admin key lives only in the local SandboxConfig asset.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class SandboxController : MonoBehaviour
    {
        [SerializeField] private SandboxConfig config;

        private SceneRuntime _runtime;
        private SceneView _view;
        private bool _viewInitialized;
        private bool _busy;
        private int _tier = 1;

        private Canvas _canvas;
        private InputField _themeInput;
        private Text _tierText;
        private Text _metaText;
        private Text _errorText;
        private Text _busyText;
        private GameObject _busyOverlay;
        private Button _generateButton;
        private Button _regenerateButton;
        private readonly Button[] _tierButtons = new Button[6];

        public SceneRuntime Runtime { get { return _runtime; } }
        public SceneView View { get { return _view; } }
        public int Tier { get { return _tier; } }
        public SandboxGenerateResponse LastResponse { get; private set; }
        public string LastError { get; private set; }

        private void Awake()
        {
            _tier = config != null ? Mathf.Clamp(config.defaultTier, 1, 6) : 1;
            EnsureInfrastructure();
            BuildUi();
            if (config == null)
            {
                ShowError("SandboxConfig 未赋值：请在场景的 SandboxController 上指定 SandboxConfig。");
            }
            else if (string.IsNullOrEmpty(config.sandboxApiKey))
            {
                ShowError("SandboxConfig.sandboxApiKey 为空：请在本地填入 admin/sandbox key 后再生成。");
            }
        }

        private void EnsureInfrastructure()
        {
            if (Camera.main == null)
            {
                var cameraGo = new GameObject("Main Camera");
                cameraGo.tag = "MainCamera";
                var camera = cameraGo.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.035f, 0.055f, 0.095f, 1f);
                camera.orthographic = true;
                cameraGo.AddComponent<AudioListener>();
            }
            if (FindObjectOfType<EventSystem>() == null)
            {
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            }
        }

        private void BuildUi()
        {
            var canvasGo = new GameObject("SandboxCanvas", typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 10;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var top = SceneUi.Anchored("TopBar", _canvas.transform, new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f), Vector2.zero, new Vector2(1920f, 210f));
            var barImage = SceneUi.AddImage(top, new Color(0.05f, 0.075f, 0.12f, 0.94f));
            barImage.raycastTarget = true;

            var titleRt = SceneUi.Anchored("Title", top.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(28f, -14f), new Vector2(720f, 40f));
            SceneUi.Label(titleRt, "M6 · AI 实时生成沙盒（隔离实验，不影响正式周目）", 24, SceneUi.ColText,
                TextAnchor.MiddleLeft, true);

            _tierText = SceneUi.Label(
                SceneUi.Anchored("TierText", top.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(28f, -62f), new Vector2(130f, 40f)),
                "难度档 " + _tier, 22, SceneUi.ColLamp, TextAnchor.MiddleLeft);
            for (var i = 0; i < 6; i++)
            {
                var tier = i + 1;
                var button = SceneUi.MakeButton((RectTransform)top.transform, "Tier" + tier + "Button", tier.ToString(),
                    new Vector2(0f, 1f), new Vector2(164f + i * 62f, -62f), new Vector2(54f, 40f),
                    new Color(0.24f, 0.26f, 0.32f), 22, () => SelectTier(tier));
                _tierButtons[i] = button;
            }
            RefreshTierButtons();

            _themeInput = CreateInput(top.transform, new Vector2(28f, -120f), new Vector2(620f, 46f),
                config != null ? config.defaultTheme : "雾港灯塔 · 门厅");

            _generateButton = SceneUi.MakeButton((RectTransform)top.transform, "GenerateButton", "生成并试玩",
                new Vector2(0f, 1f), new Vector2(680f, -120f), new Vector2(200f, 46f),
                new Color(0.16f, 0.35f, 0.55f), 24, OnGenerateClicked);
            _regenerateButton = SceneUi.MakeButton((RectTransform)top.transform, "RegenerateButton", "重新生成",
                new Vector2(0f, 1f), new Vector2(895f, -120f), new Vector2(180f, 46f),
                new Color(0.20f, 0.42f, 0.28f), 24, OnGenerateClicked);

            _metaText = SceneUi.Label(
                SceneUi.Anchored("MetaText", top.transform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                    new Vector2(-24f, -14f), new Vector2(900f, 170f)),
                "尚未生成。", 21, SceneUi.ColDim, TextAnchor.UpperRight);

            _errorText = SceneUi.Label(
                SceneUi.Anchored("ErrorText", _canvas.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(0f, -226f), new Vector2(1680f, 70f)),
                "", 23, new Color(1f, 0.62f, 0.52f), TextAnchor.MiddleCenter, true);

            var overlay = SceneUi.FullImage("BusyOverlay", _canvas.transform,
                new Color(0f, 0f, 0f, 0.62f), null, true);
            _busyOverlay = overlay.gameObject;
            _busyText = SceneUi.Label(
                SceneUi.Anchored("BusyText", overlay.transform, new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1000f, 70f)),
                "正在请求 AI 实时生成…", 30, SceneUi.ColText, TextAnchor.MiddleCenter);
            _busyOverlay.SetActive(false);
        }

        private InputField CreateInput(Transform parent, Vector2 position, Vector2 size, string initial)
        {
            var rt = SceneUi.Anchored("ThemeInput", parent, new Vector2(0f, 1f), new Vector2(0f, 1f),
                position, size);
            var image = SceneUi.AddImage(rt, new Color(1f, 1f, 1f, 0.95f), null, true);
            var input = rt.gameObject.AddComponent<InputField>();
            input.lineType = InputField.LineType.SingleLine;
            input.textComponent = CreateLabel(input, "Text", new Color(0.1f, 0.1f, 0.1f),
                TextAnchor.MiddleLeft, false);
            var placeholder = CreateLabel(input, "Placeholder", new Color(0.45f, 0.45f, 0.45f),
                TextAnchor.MiddleLeft, true);
            placeholder.text = "主题（例如：雾港灯塔 · 门厅）";
            input.placeholder = placeholder;
            input.text = initial ?? "";
            return input;
        }

        private static Text CreateLabel(InputField input, string name, Color color, TextAnchor align, bool italic)
        {
            var labelRt = SceneUi.NewRect(name, input.transform);
            SceneUi.Stretch(labelRt);
            var text = SceneUi.Label(labelRt, "", 24, color, align);
            text.supportRichText = false;
            text.fontStyle = italic ? FontStyle.Italic : FontStyle.Normal;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            return text;
        }

        private void SelectTier(int tier)
        {
            _tier = Mathf.Clamp(tier, 1, 6);
            RefreshTierButtons();
            if (_tierText != null)
            {
                _tierText.text = "难度档 " + _tier;
            }
        }

        private void RefreshTierButtons()
        {
            for (var i = 0; i < _tierButtons.Length; i++)
            {
                if (_tierButtons[i] == null) continue;
                var image = _tierButtons[i].GetComponent<Image>();
                if (image != null)
                {
                    image.color = (i + 1) == _tier
                        ? new Color(0.55f, 0.42f, 0.18f, 1f)
                        : new Color(0.24f, 0.26f, 0.32f, 1f);
                }
            }
        }

        private void OnGenerateClicked()
        {
            if (_busy)
            {
                return;
            }
            if (config == null)
            {
                ShowError("SandboxConfig 未赋值。");
                return;
            }
            if (string.IsNullOrEmpty(config.sandboxApiKey))
            {
                ShowError("SandboxConfig.sandboxApiKey 为空：请先在本地填入沙盒 admin key。");
                return;
            }
            var theme = _themeInput != null ? _themeInput.text : "";
            if (string.IsNullOrEmpty(theme))
            {
                theme = "雾港灯塔 · 门厅";
            }
            var body = "{\"theme\":\"" + Escape(theme) + "\",\"tier\":" + _tier +
                       ",\"prompt_variant\":\"free_v1\"}";
            StartCoroutine(GenerateRequest(body));
        }

        private IEnumerator GenerateRequest(string body)
        {
            SetBusy(true);
            var url = config.baseUrl.TrimEnd('/') + "/v1/sandbox/generate";
            using (var request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = Mathf.Max(5, config.timeoutSeconds);
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Accept", "application/json");
                request.SetRequestHeader("X-API-Key", config.sandboxApiKey);
                yield return request.SendWebRequest();
                var text = request.downloadHandler != null ? request.downloadHandler.text : "";
                if (request.result != UnityWebRequest.Result.Success)
                {
                    HandleError(request.responseCode, text);
                }
                else
                {
                    SandboxGenerateResponse response = null;
                    try
                    {
                        response = JsonUtility.FromJson<SandboxGenerateResponse>(text);
                    }
                    catch (Exception exception)
                    {
                        ShowError("响应解析失败：" + exception.Message);
                    }
                    if (response != null)
                    {
                        if (response.script == null)
                        {
                            ShowError("响应缺少 script。");
                        }
                        else
                        {
                            ApplyScript(response);
                        }
                    }
                }
            }
            SetBusy(false);
            yield break;
        }

        private void ApplyScript(SandboxGenerateResponse response)
        {
            LastResponse = response;
            LastError = "";
            if (_runtime == null)
            {
                _runtime = new SceneRuntime();
            }
            if (_view == null)
            {
                _view = gameObject.AddComponent<SceneView>();
            }
            if (!_viewInitialized)
            {
                _runtime.Load(response.script);
                _view.Initialize(_runtime, response.script);
                _viewInitialized = true;
            }
            else
            {
                _runtime.Load(response.script);
            }
            ShowError("");
            if (_metaText != null)
            {
                var meta = response.meta;
                var validation = meta != null && meta.validation != null ? meta.validation : null;
                var validationText = validation == null
                    ? "n/a"
                    : "schema=" + validation.schema_ok + " solver=" + validation.solver_ok +
                      " spoiler=" + validation.spoiler_ok;
                _metaText.text =
                    "sandbox_id: " + (response.sandbox_id ?? "") + "\n" +
                    "模型: " + (meta != null ? meta.model : "") +
                    "  变体: " + (meta != null ? meta.prompt_variant : "") + "\n" +
                    "校验: " + validationText + "\n" +
                    "延迟: " + (meta != null ? meta.latency_ms : 0) + " ms   " +
                    "tokens: " + (meta != null ? meta.prompt_tokens : 0) + "/" +
                    (meta != null ? meta.completion_tokens : 0) + "   " +
                    "成本: $" + (meta != null ? meta.cost_usd.ToString("0.000000", CultureInfo.InvariantCulture) : "0") +
                    "   缓存: " + (meta != null && meta.cached);
            }
        }

        private void HandleError(long statusCode, string text)
        {
            var message = "生成失败（HTTP " + statusCode + "）";
            try
            {
                var envelope = JsonUtility.FromJson<SandboxErrorEnvelope>(text);
                if (envelope != null && envelope.error != null)
                {
                    message = "生成失败（" + statusCode + " / " + envelope.error.code + "）：" +
                              envelope.error.message;
                    if (envelope.error.details != null && envelope.error.details.errors != null &&
                        envelope.error.details.errors.Length > 0)
                    {
                        message += "\n" + string.Join("\n", envelope.error.details.errors);
                    }
                }
            }
            catch (Exception)
            {
                if (!string.IsNullOrEmpty(text))
                {
                    message += "\n" + text;
                }
            }
            ShowError(message);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            if (_busyOverlay != null)
            {
                _busyOverlay.SetActive(busy);
            }
            if (_generateButton != null) _generateButton.interactable = !busy;
            if (_regenerateButton != null) _regenerateButton.interactable = !busy;
            for (var i = 0; i < _tierButtons.Length; i++)
            {
                if (_tierButtons[i] != null) _tierButtons[i].interactable = !busy;
            }
        }

        private void ShowError(string message)
        {
            LastError = message ?? "";
            if (_errorText != null)
            {
                _errorText.text = LastError;
            }
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r");
        }
    }
}
