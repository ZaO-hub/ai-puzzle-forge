using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>
    /// Runtime uGUI renderer for SceneScript v1. Every room, hotspot, inventory
    /// slot and overlay is generated from data; there are no night-specific branches.
    /// </summary>
    public class SceneView : MonoBehaviour
    {
        private const float SceneWidth = 1920f;
        private const float SceneHeight = 1080f;

        private sealed class HotspotView
        {
            public Hotspot hotspot;
            public GameObject root;
        }

        private SceneRuntime _runtime;
        private SceneScript _script;
        private Canvas _canvas;
        private GraphicRaycaster _raycaster;
        private RectTransform _sceneRoot;
        private Text _statusText;
        private GameObject _introOverlay;
        private GameObject _endingOverlay;
        private GameObject _mechanismOverlay;
        private GameObject _notebookOverlay;
        private Text _endingBodyText;
        private Text _endingTitleText;
        private Text _notebookBody;

        private readonly List<RectTransform> _roomRoots = new List<RectTransform>();
        private readonly List<Image> _roomTabImages = new List<Image>();
        private readonly List<HotspotView> _hotspotViews = new List<HotspotView>();

        private readonly Image[] _slotImages = new Image[5];
        private readonly Text[] _slotGlyphs = new Text[5];
        private readonly Text[] _slotLabels = new Text[5];

        private MechanismPanel _activePanel;
        private string _activeMechanismId;
        private Button _hintButton;
        private Button _restartButton;
        private Button _notebookButton;
        private Text _notebookButtonLabel;
        private bool _inputEnabled = true;
        private bool _bottomActionButtonsVisible = true;
        private bool _narrativeEndingEnabled = true;

        public SceneRuntime Runtime { get { return _runtime; } }
        public bool InputEnabled { get { return _inputEnabled; } }
        public bool BottomActionButtonsVisible { get { return _bottomActionButtonsVisible; } }
        public bool NarrativeEndingEnabled { get { return _narrativeEndingEnabled; } }

        /// <summary>
        /// M2 can lock all M1 pointer input while its own modal/summary is open.
        /// The state survives SceneRuntime.Load-driven view rebuilds.
        /// </summary>
        public void SetInputEnabled(bool enabled)
        {
            _inputEnabled = enabled;
            if (_raycaster != null)
            {
                _raycaster.enabled = enabled;
            }
            if (!enabled)
            {
                CloseNotebook();
            }
        }

        /// <summary>
        /// Hide/show M1's built-in hint and local-restart buttons. M2 can hide them
        /// when its own top bar owns hints/abandon and local restart would desync the run.
        /// </summary>
        public void SetBottomActionButtonsVisible(bool visible)
        {
            _bottomActionButtonsVisible = visible;
            if (_hintButton != null)
            {
                _hintButton.gameObject.SetActive(visible);
            }
            if (_restartButton != null)
            {
                _restartButton.gameObject.SetActive(visible);
            }
        }

        /// <summary>
        /// M2 can suppress M1's automatic memory/outro overlay on completion and
        /// show its own DaySummary instead. The script narrative stays available
        /// through SceneRuntime.Script. The state survives Load-driven rebuilds.
        /// </summary>
        public void SetNarrativeEndingEnabled(bool enabled)
        {
            _narrativeEndingEnabled = enabled;
            if (!enabled && _endingOverlay != null)
            {
                _endingOverlay.SetActive(false);
            }
        }

        // ------------------------------------------------------------- lifecycle

        public void Initialize(SceneRuntime runtime, SceneScript script)
        {
            if (runtime == null)
            {
                throw new System.ArgumentNullException("runtime");
            }
            if (script == null)
            {
                throw new System.ArgumentNullException("script");
            }

            if (_runtime != null)
            {
                _runtime.OnScriptLoaded -= OnScriptLoaded;
                _runtime.OnStateChanged -= OnStateChanged;
            }

            _runtime = runtime;
            _runtime.OnScriptLoaded += OnScriptLoaded;
            _runtime.OnStateChanged += OnStateChanged;

            BuildAll(script);
        }

        private void OnDestroy()
        {
            if (_runtime != null)
            {
                _runtime.OnScriptLoaded -= OnScriptLoaded;
                _runtime.OnStateChanged -= OnStateChanged;
            }
        }

        private void OnScriptLoaded(SceneScript script)
        {
            Rebuild(script);
        }

        private void OnStateChanged()
        {
            if (_runtime != null)
            {
                RefreshView(false);
            }
        }

        private void BuildAll(SceneScript script)
        {
            _script = script;

            EnsureInfrastructure();
            BuildSceneAndRooms();
            BuildHud();
            BuildIntroOverlay();
            BuildEndingOverlay();
            BuildMechanismOverlay();
            BuildNotebookOverlay();

            ShowRoom(0);
            RefreshView(false);
            SetStatus("点击场景里的东西看看。");

            if (_script.narrative != null && !string.IsNullOrEmpty(_script.narrative.intro))
            {
                _introOverlay.SetActive(true);
            }
        }

        /// <summary>
        /// Rebuild all generated UI after M2 calls SceneRuntime.Load with a different
        /// script. The runtime state has already been reset by Load.
        /// </summary>
        private void Rebuild(SceneScript script)
        {
            CloseMechanismPanel();

            if (_canvas != null)
            {
                DestroyObject(_canvas.gameObject);
            }
            _canvas = null;
            _raycaster = null;
            _sceneRoot = null;
            _statusText = null;
            _introOverlay = null;
            _endingOverlay = null;
            _mechanismOverlay = null;
            _notebookOverlay = null;
            _endingBodyText = null;
            _endingTitleText = null;
            _notebookBody = null;
            _activePanel = null;
            _activeMechanismId = null;
            _hintButton = null;
            _restartButton = null;
            _notebookButton = null;
            _notebookButtonLabel = null;

            _roomRoots.Clear();
            _roomTabImages.Clear();
            _hotspotViews.Clear();
            for (var i = 0; i < 5; i++)
            {
                _slotImages[i] = null;
                _slotGlyphs[i] = null;
                _slotLabels[i] = null;
            }

            BuildAll(script);
        }

        private static void DestroyObject(UnityEngine.Object target)
        {
            if (target == null)
            {
                return;
            }
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(target);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(target);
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
                camera.backgroundColor = SceneUi.Ink;
                camera.orthographic = true;
                cameraGo.AddComponent<AudioListener>();
            }

            var canvasGo = new GameObject("NightCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 0;
            _raycaster = canvasGo.GetComponent<GraphicRaycaster>();
            _raycaster.enabled = _inputEnabled;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(SceneWidth, SceneHeight);
            scaler.matchWidthOrHeight = 0.5f;

            if (FindObjectOfType<EventSystem>() == null)
            {
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            }
        }

        // ----------------------------------------------------------- scene + rooms

        private void BuildSceneAndRooms()
        {
            _sceneRoot = SceneUi.NewRect("Scene", _canvas.transform);
            SceneUi.Stretch(_sceneRoot);

            if (_script.rooms == null)
            {
                return;
            }

            for (var r = 0; r < _script.rooms.Length; r++)
            {
                var room = _script.rooms[r];
                var roomRoot = SceneUi.NewRect("Room_" + (room == null || string.IsNullOrEmpty(room.id) ? r.ToString() : room.id),
                    _sceneRoot);
                SceneUi.Stretch(roomRoot);
                _roomRoots.Add(roomRoot);
                if (room == null)
                {
                    continue;
                }

                SceneBackdrop.Build(roomRoot, room.background);
                var hotspotsRoot = SceneUi.NewRect("Hotspots", roomRoot);
                SceneUi.Stretch(hotspotsRoot);

                if (room.hotspots != null)
                {
                    for (var h = 0; h < room.hotspots.Length; h++)
                    {
                        var hotspot = room.hotspots[h];
                        if (hotspot == null || string.IsNullOrEmpty(hotspot.id))
                        {
                            continue;
                        }
                        var root = BuildHotspot(hotspotsRoot, hotspot);
                        _hotspotViews.Add(new HotspotView { hotspot = hotspot, root = root });
                    }
                }
            }
        }

        private GameObject BuildHotspot(Transform parent, Hotspot hotspot)
        {
            var root = SceneUi.NewRect("Hotspot_" + hotspot.id, parent);
            ApplyHotspotRect(root, hotspot.rect);

            var hit = root.gameObject.AddComponent<Image>();
            hit.color = new Color(1f, 1f, 1f, 0.001f);
            hit.raycastTarget = true;

            var behaviour = root.gameObject.AddComponent<HotspotBehaviour>();
            behaviour.onClick = () => OnHotspotClicked(hotspot.id);

            BuildHotspotVisual(root, hotspot);
            if (!string.IsNullOrEmpty(hotspot.label))
            {
                AddHotspotLabel(root, hotspot.label);
            }

            // Last child so the hover tint is visible above the artwork.
            var highlightRt = SceneUi.NewRect("Highlight", root);
            SceneUi.Stretch(highlightRt);
            var highlight = SceneUi.AddImage(highlightRt, new Color(1f, 0.82f, 0.45f, 0.16f));
            highlight.enabled = false;
            behaviour.highlight = highlight;

            return root.gameObject;
        }

        private void BuildHotspotVisual(RectTransform root, Hotspot hotspot)
        {
            var visual = hotspot.visual;
            var rootSize = root.sizeDelta;
            var fallback = DefaultVisualColor(hotspot.kind);

            if (visual == null)
            {
                var fallbackColor = fallback;
                fallbackColor.a = 0.32f;
                SceneUi.Shape(root, "Visual", Vector2.zero, rootSize, fallbackColor);
                return;
            }

            var topColor = SceneUi.ParseColor(visual.color, fallback);

            // parts[] is a complete recipe. The single shape/color fields are ignored
            // whenever parts is non-empty, keeping old single-shape JSON compatible.
            if (visual.parts != null && visual.parts.Length > 0)
            {
                for (var i = 0; i < visual.parts.Length; i++)
                {
                    var part = visual.parts[i];
                    if (part == null)
                    {
                        continue;
                    }
                    var color = SceneUi.ParseColor(part.color, topColor);
                    BuildVisualPrimitive(root, "Part" + i, part.shape, color, part.rotation, part.glyph,
                        part.glyph_size, ReadOffset(part.offset), ReadSize(part.size, rootSize));
                }
                return;
            }

            BuildVisualPrimitive(root, "Visual", visual.shape, topColor, visual.rotation, visual.glyph,
                visual.glyph_size, Vector2.zero, rootSize);
        }

        private static void BuildVisualPrimitive(RectTransform root, string name, string shape, Color color,
            float rotation, string glyph, int glyphSize, Vector2 offset, Vector2 size)
        {
            var resolvedShape = string.IsNullOrEmpty(shape) ? "rect" : shape;
            if (resolvedShape == "glyph")
            {
                var glyphRt = SceneUi.Centered(name, root, offset, size);
                var fontSize = glyphSize > 0 ? glyphSize : 56;
                SceneUi.Label(glyphRt, string.IsNullOrEmpty(glyph) ? "?" : glyph, fontSize, color,
                    TextAnchor.MiddleCenter, true);
                glyphRt.localEulerAngles = new Vector3(0f, 0f, rotation);
                return;
            }

            Sprite sprite = null;
            if (resolvedShape == "circle")
            {
                sprite = UiSprites.Circle;
            }
            else if (resolvedShape == "glow")
            {
                sprite = UiSprites.Glow;
            }
            SceneUi.Shape(root, name, offset, size, color, sprite, rotation);
        }

        private static Vector2 ReadOffset(float[] offset)
        {
            if (offset != null && offset.Length == 2)
            {
                return new Vector2(offset[0], offset[1]);
            }
            return Vector2.zero;
        }

        private static Vector2 ReadSize(float[] size, Vector2 fallback)
        {
            if (size != null && size.Length == 2 && size[0] > 0f && size[1] > 0f)
            {
                return new Vector2(size[0], size[1]);
            }
            return fallback;
        }

        private static Color DefaultVisualColor(string kind)
        {
            switch (kind)
            {
                case "pickup": return new Color(0.78f, 0.64f, 0.35f);
                case "mechanism": return new Color(0.69f, 0.42f, 0.29f);
                case "inspect": return new Color(0.49f, 0.54f, 0.48f);
                case "goal": return new Color(0.85f, 0.65f, 0.25f);
                case "use_target":
                default: return new Color(0.42f, 0.50f, 0.60f);
            }
        }

        /// <summary>
        /// rect = [x, y, w, h] in a 1920x1080 area with a top-left origin.
        /// uGUI is centred with a bottom-left origin, hence:
        ///   x_px = (x + w/2 - 0.5) * 1920
        ///   y_px = (0.5 - (y + h/2)) * 1080
        /// </summary>
        private static void ApplyHotspotRect(RectTransform rt, float[] rect)
        {
            if (rect == null || rect.Length != 4)
            {
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(120f, 120f);
                return;
            }

            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(
                (rect[0] + rect[2] * 0.5f - 0.5f) * SceneWidth,
                (0.5f - (rect[1] + rect[3] * 0.5f)) * SceneHeight);
            rt.sizeDelta = new Vector2(Mathf.Max(1f, rect[2] * SceneWidth), Mathf.Max(1f, rect[3] * SceneHeight));
        }

        private void AddHotspotLabel(RectTransform root, string label)
        {
            var labelRt = SceneUi.Centered("Label", root,
                new Vector2(0f, -root.sizeDelta.y * 0.5f - 22f),
                new Vector2(Mathf.Max(180f, root.sizeDelta.x + 60f), 36f));
            SceneUi.Label(labelRt, label, 24, SceneUi.ColDim, TextAnchor.MiddleCenter, true);
        }

        private void ShowRoom(int index)
        {
            if (index < 0 || index >= _roomRoots.Count)
            {
                return;
            }
            for (var i = 0; i < _roomRoots.Count; i++)
            {
                _roomRoots[i].gameObject.SetActive(i == index);
            }
            for (var i = 0; i < _roomTabImages.Count; i++)
            {
                _roomTabImages[i].color = i == index
                    ? new Color(0.20f, 0.40f, 0.58f)
                    : new Color(0.12f, 0.16f, 0.22f);
            }
        }

        // ------------------------------------------------------------------- hud

        private void BuildHud()
        {
            BuildTitle();
            BuildRoomTabs();
            BuildBottomBar();
        }

        private void BuildTitle()
        {
            var titleRt = SceneUi.Anchored("NightTitle", _canvas.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(36f, -20f), new Vector2(1100f, 52f));
            SceneUi.Label(titleRt, BuildTitleText(), 34, SceneUi.ColText, TextAnchor.MiddleLeft, true);
        }

        private string BuildTitleText()
        {
            if (_script == null)
            {
                return "";
            }
            var title = _script.title ?? "";
            if (_script.day > 0)
            {
                return "第 " + _script.day + " 夜 · " + title;
            }
            return title;
        }

        private void BuildRoomTabs()
        {
            var roomTabsRoot = SceneUi.Anchored("RoomTabs", _canvas.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(36f, -78f), new Vector2(1000f, 46f));

            if (_script.rooms == null || _script.rooms.Length <= 1)
            {
                return;
            }

            for (var i = 0; i < _script.rooms.Length; i++)
            {
                var index = i;
                var room = _script.rooms[i];
                var label = room == null || string.IsNullOrEmpty(room.name)
                    ? "房间 " + (i + 1)
                    : room.name;
                var button = SceneUi.MakeButton(roomTabsRoot, "RoomTab" + i, label,
                    new Vector2(0f, 1f), new Vector2(i * 154f, 0f), new Vector2(140f, 40f),
                    new Color(0.12f, 0.16f, 0.22f), 22, () => ShowRoom(index));
                _roomTabImages.Add(button.GetComponent<Image>());
            }
        }

        private void BuildBottomBar()
        {
            var bottom = SceneUi.NewRect("BottomBar", _canvas.transform);
            bottom.anchorMin = new Vector2(0f, 0f);
            bottom.anchorMax = new Vector2(1f, 0f);
            bottom.pivot = new Vector2(0.5f, 0f);
            bottom.anchoredPosition = Vector2.zero;
            bottom.sizeDelta = new Vector2(0f, 250f);
            SceneUi.AddImage(bottom, new Color(0.02f, 0.03f, 0.05f, 0.78f));

            var statusRt = SceneUi.Anchored("Status", bottom, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(40f, 88f), new Vector2(1160f, 145f));
            _statusText = SceneUi.Label(statusRt, "", 28, SceneUi.ColText, TextAnchor.UpperLeft);

            _hintButton = SceneUi.MakeButton(bottom, "HintButton", "提示",
                new Vector2(0f, 0f), new Vector2(40f, 26f), new Vector2(150f, 58f),
                new Color(0.16f, 0.36f, 0.24f), 26, OnHint);
            _restartButton = SceneUi.MakeButton(bottom, "RestartButton", "重开",
                new Vector2(0f, 0f), new Vector2(206f, 26f), new Vector2(150f, 58f),
                new Color(0.30f, 0.26f, 0.20f), 26, RestartNight);
            _notebookButton = SceneUi.MakeButton(bottom, "NotebookButton", "手记",
                new Vector2(0f, 0f), new Vector2(372f, 26f), new Vector2(150f, 58f),
                new Color(0.24f, 0.22f, 0.36f), 26, OnNotebook);
            _notebookButtonLabel = _notebookButton.GetComponentInChildren<Text>();
            _hintButton.gameObject.SetActive(_bottomActionButtonsVisible);
            _restartButton.gameObject.SetActive(_bottomActionButtonsVisible);

            var inventory = SceneUi.Anchored("Inventory", bottom, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-36f, 58f), new Vector2(640f, 130f));
            for (var i = 0; i < 5; i++)
            {
                var index = i;
                var slot = SceneUi.Anchored("Slot" + i, inventory, Vector2.zero, Vector2.zero,
                    new Vector2(i * 128f, 0f), new Vector2(112f, 118f));
                var background = SceneUi.AddImage(slot, new Color(1f, 1f, 1f, 0.05f), null, true);
                var button = slot.gameObject.AddComponent<Button>();
                button.targetGraphic = background;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => OnInventorySlotClicked(index));
                _slotImages[i] = background;

                var glyphRt = SceneUi.Centered("Glyph", slot, new Vector2(0f, 16f), new Vector2(100f, 56f));
                _slotGlyphs[i] = SceneUi.Label(glyphRt, "", 40, SceneUi.ColText, TextAnchor.MiddleCenter);

                var labelRt = SceneUi.Anchored("Label", slot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 6f), new Vector2(108f, 28f));
                _slotLabels[i] = SceneUi.Label(labelRt, "", 18, SceneUi.ColDim, TextAnchor.MiddleCenter);
            }
        }

        private void BuildIntroOverlay()
        {
            var rt = SceneUi.FullImage("IntroOverlay", _canvas.transform,
                new Color(0.02f, 0.03f, 0.05f, 0.94f), null, true);
            _introOverlay = rt.gameObject;

            var titleRt = SceneUi.Centered("Title", rt.rectTransform, new Vector2(0f, 220f),
                new Vector2(1200f, 100f));
            SceneUi.Label(titleRt, _script.title ?? "", 72, SceneUi.ColText, TextAnchor.MiddleCenter);

            var subRt = SceneUi.Centered("Subtitle", rt.rectTransform, new Vector2(0f, 130f),
                new Vector2(1000f, 50f));
            SceneUi.Label(subRt, _script.day > 0 ? "第 " + _script.day + " 夜" : "", 34, SceneUi.ColDim,
                TextAnchor.MiddleCenter);

            var bodyRt = SceneUi.Centered("Body", rt.rectTransform, new Vector2(0f, -20f),
                new Vector2(1200f, 310f));
            SceneUi.Label(bodyRt, _script.narrative == null ? "" : _script.narrative.intro ?? "",
                32, SceneUi.ColText, TextAnchor.MiddleCenter);

            SceneUi.MakeButton(rt.rectTransform, "EnterButton", "推开门", new Vector2(0.5f, 0.5f),
                new Vector2(0f, -250f), new Vector2(320f, 78f), SceneUi.ColAccent, 32,
                () => _introOverlay.SetActive(false));

            _introOverlay.SetActive(false);
        }

        private void BuildEndingOverlay()
        {
            var rt = SceneUi.FullImage("EndingOverlay", _canvas.transform,
                new Color(0.02f, 0.03f, 0.05f, 0.94f), null, true);
            _endingOverlay = rt.gameObject;

            var titleRt = SceneUi.Centered("Title", rt.rectTransform, new Vector2(0f, 300f),
                new Vector2(1200f, 100f));
            _endingTitleText = SceneUi.Label(titleRt, "", 64, SceneUi.ColLamp, TextAnchor.MiddleCenter);

            var bodyRt = SceneUi.Centered("Body", rt.rectTransform, new Vector2(0f, 30f),
                new Vector2(1200f, 420f));
            _endingBodyText = SceneUi.Label(bodyRt, "", 31, SceneUi.ColText, TextAnchor.MiddleCenter);

            SceneUi.MakeButton(rt.rectTransform, "AgainButton", "再守一夜", new Vector2(0.5f, 0.5f),
                new Vector2(0f, -290f), new Vector2(340f, 78f), SceneUi.ColAccent, 32, RestartNight);

            _endingOverlay.SetActive(false);
        }

        private void BuildMechanismOverlay()
        {
            var rt = SceneUi.FullImage("MechanismOverlay", _canvas.transform,
                new Color(0.02f, 0.03f, 0.05f, 0.88f), null, true);
            _mechanismOverlay = rt.gameObject;
            _mechanismOverlay.SetActive(false);
        }

        private void BuildNotebookOverlay()
        {
            var rt = SceneUi.FullImage("NotebookOverlay", _canvas.transform,
                new Color(0.02f, 0.03f, 0.05f, 0.94f), null, true);
            _notebookOverlay = rt.gameObject;

            var panelRt = SceneUi.Centered("NotebookPanel", rt.rectTransform, Vector2.zero,
                new Vector2(1240f, 780f));
            SceneUi.AddImage(panelRt, new Color(0.09f, 0.11f, 0.15f, 1f), null, true);
            SceneUi.Shape(panelRt, "NotebookBorder", new Vector2(0f, 386f),
                new Vector2(1240f, 5f), new Color(0.24f, 0.34f, 0.46f));

            var titleRt = SceneUi.Centered("Title", panelRt, new Vector2(0f, 330f),
                new Vector2(1120f, 70f));
            SceneUi.Label(titleRt, "守夜手记", 44, SceneUi.ColLamp, TextAnchor.MiddleCenter);

            var subRt = SceneUi.Centered("Subtitle", panelRt, new Vector2(0f, 280f),
                new Vector2(1120f, 42f));
            SceneUi.Label(subRt, "本夜写下来的线索、图例和刻痕", 22, SceneUi.ColDim,
                TextAnchor.MiddleCenter);

            var bodyRt = SceneUi.Centered("Body", panelRt, new Vector2(0f, -30f),
                new Vector2(1120f, 500f));
            _notebookBody = SceneUi.Label(bodyRt, "", 25, SceneUi.ColText, TextAnchor.UpperLeft);

            SceneUi.MakeButton(panelRt, "CloseNotebookButton", "合上",
                new Vector2(0.5f, 0.5f), new Vector2(0f, -330f), new Vector2(220f, 62f),
                new Color(0.30f, 0.32f, 0.40f), 26, CloseNotebook);

            _notebookOverlay.SetActive(false);
        }

        private void OnNotebook()
        {
            if (_notebookOverlay == null || _runtime == null)
            {
                return;
            }
            RefreshNotebookText();
            _notebookOverlay.SetActive(true);
        }

        private void CloseNotebook()
        {
            if (_notebookOverlay != null)
            {
                _notebookOverlay.SetActive(false);
            }
        }

        private void RefreshNotebookText()
        {
            if (_notebookBody == null || _runtime == null || _runtime.Script == null)
            {
                return;
            }
            var clues = _runtime.Script.clues;
            if (clues == null || clues.Length == 0)
            {
                _notebookBody.text = "手记还是空的。\n\n这一夜没有可以抄下来的文字线索。";
                return;
            }
            var lines = new List<string>();
            for (var i = 0; i < clues.Length; i++)
            {
                var clue = clues[i];
                if (clue == null || string.IsNullOrEmpty(clue.id) || !_runtime.HasClue(clue.id))
                {
                    continue;
                }
                var line = "【" + (string.IsNullOrEmpty(clue.title) ? "线索" : clue.title) + "】\n" +
                           (clue.text ?? "");
                var usage = MechanismDisplayName(clue.mechanism_id);
                if (!string.IsNullOrEmpty(usage))
                {
                    line += "\n用于机关：" + usage;
                }
                if (!string.IsNullOrEmpty(clue.source))
                {
                    line += "\n—— " + clue.source;
                }
                lines.Add(line);
            }
            _notebookBody.text = lines.Count > 0
                ? string.Join("\n\n", lines.ToArray())
                : "还没有记下任何线索。\n\n继续查看场景里的墙面、纸张和旧物。";
        }

        private string MechanismDisplayName(string mechanismId)
        {
            if (string.IsNullOrEmpty(mechanismId) || _runtime == null || _runtime.Script == null)
            {
                return "";
            }
            var script = _runtime.Script;
            if (script.rooms != null)
            {
                for (var r = 0; r < script.rooms.Length; r++)
                {
                    var room = script.rooms[r];
                    if (room == null || room.hotspots == null)
                    {
                        continue;
                    }
                    for (var h = 0; h < room.hotspots.Length; h++)
                    {
                        var hotspot = room.hotspots[h];
                        if (hotspot != null && hotspot.mechanism_id == mechanismId)
                        {
                            return string.IsNullOrEmpty(hotspot.label) ? mechanismId : hotspot.label;
                        }
                    }
                }
            }
            return mechanismId;
        }

        // ------------------------------------------------------------- visibility

        private void RefreshView(bool syncMessage)
        {
            if (_runtime == null)
            {
                return;
            }

            for (var i = 0; i < _hotspotViews.Count; i++)
            {
                var view = _hotspotViews[i];
                var visible = _runtime.IsVisible(view.hotspot);
                if (view.root.activeSelf != visible)
                {
                    view.root.SetActive(visible);
                }
            }

            RefreshInventory();
            RefreshNotebookButton();
            if (syncMessage && !string.IsNullOrEmpty(_runtime.LastMessage))
            {
                SetStatus(_runtime.LastMessage);
            }
        }

        private void RefreshInventory()
        {
            var state = _runtime.Snapshot();
            var inventory = state.inventory ?? new string[0];
            for (var i = 0; i < 5; i++)
            {
                var filled = i < inventory.Length;
                if (filled)
                {
                    var id = inventory[i];
                    var model = _runtime.GetItemModel(id);
                    _slotImages[i].color = state.selected_item == id
                        ? new Color(0.95f, 0.75f, 0.30f, 0.35f)
                        : new Color(1f, 1f, 1f, 0.08f);
                    _slotGlyphs[i].text = model == null || string.IsNullOrEmpty(model.glyph) ? "?" : model.glyph;
                    _slotLabels[i].text = model == null || string.IsNullOrEmpty(model.label) ? id : model.label;
                    _slotGlyphs[i].gameObject.SetActive(true);
                    _slotLabels[i].gameObject.SetActive(true);
                }
                else
                {
                    _slotImages[i].color = new Color(1f, 1f, 1f, 0.04f);
                    _slotGlyphs[i].gameObject.SetActive(false);
                    _slotLabels[i].gameObject.SetActive(false);
                }
            }
        }

        private void RefreshNotebookButton()
        {
            if (_notebookButtonLabel == null || _runtime == null)
            {
                return;
            }
            var total = _runtime.ClueTotal;
            _notebookButtonLabel.text = total > 0
                ? "手记 " + _runtime.CollectedClueCount + "/" + total
                : "手记";
        }

        private void SetStatus(string message)
        {
            if (_statusText != null)
            {
                _statusText.text = message ?? "";
            }
        }

        // ---------------------------------------------------------------- input

        private void OnHotspotClicked(string hotspotId)
        {
            if (_runtime == null)
            {
                return;
            }

            var result = _runtime.Interact(hotspotId);
            if (!result.Handled)
            {
                return;
            }
            if (result.MechanismOpened)
            {
                var hotspot = _runtime.FindHotspot(hotspotId);
                OpenMechanism(result.Mechanism, hotspot == null ? "" : hotspot.label);
                return;
            }

            RefreshView(false);
            if (!string.IsNullOrEmpty(result.Message))
            {
                SetStatus(result.Message);
            }
            if (result.CompletedNow)
            {
                ShowEnding();
            }
        }

        private void OnInventorySlotClicked(int index)
        {
            var state = _runtime.Snapshot();
            var inventory = state.inventory ?? new string[0];
            if (index < 0 || index >= inventory.Length)
            {
                return;
            }

            var id = inventory[index];
            var model = _runtime.GetItemModel(id);
            if (state.selected_item == id)
            {
                _runtime.ClearSelection();
                RefreshView(false);
                SetStatus(model == null || string.IsNullOrEmpty(model.description)
                    ? (model == null ? id : model.label)
                    : model.description);
            }
            else
            {
                _runtime.SelectItem(id);
                RefreshView(false);
                SetStatus("选中了「" + (model == null || string.IsNullOrEmpty(model.label) ? id : model.label) +
                          "」，再点场景里的东西试试。");
            }
        }

        private void OnHint()
        {
            if (_runtime == null)
            {
                return;
            }
            var hint = _runtime.RequestHint();
            if (hint == null)
            {
                SetStatus(_runtime.HintsTotal == 0 ? "这个场景没有提示。" : "提示已经全部给过了。");
                return;
            }
            RefreshView(false);
            SetStatus("提示：" + hint);
        }

        // ------------------------------------------------------------ mechanisms

        private void OpenMechanism(Mechanism mechanism, string displayName)
        {
            if (mechanism == null)
            {
                return;
            }

            CloseNotebook();
            CloseMechanismPanel();
            _activeMechanismId = mechanism.id;
            _activePanel = MechanismPanelFactory.Create(mechanism, _mechanismOverlay.transform, displayName,
                OnMechanismSubmit, CloseMechanismPanel);
            _mechanismOverlay.SetActive(true);
        }

        private void OnMechanismSubmit(string[] answer)
        {
            if (_activePanel == null || string.IsNullOrEmpty(_activeMechanismId))
            {
                return;
            }

            var panel = _activePanel;
            var result = _runtime.SubmitMechanism(_activeMechanismId, answer);
            if (result.Correct)
            {
                CloseMechanismPanel();
                RefreshView(false);
                if (!string.IsNullOrEmpty(result.Message))
                {
                    SetStatus(result.Message);
                }
                if (result.CompletedNow)
                {
                    ShowEnding();
                }
            }
            else
            {
                panel.ShowFeedback(result.Message, false);
                RefreshView(false);
                if (!string.IsNullOrEmpty(result.Message))
                {
                    SetStatus(result.Message);
                }
                panel.OnRejected();
            }
        }

        private void CloseMechanismPanel()
        {
            if (_activePanel != null)
            {
                DestroyObject(_activePanel.gameObject);
            }
            _activePanel = null;
            _activeMechanismId = null;
            if (_mechanismOverlay != null)
            {
                _mechanismOverlay.SetActive(false);
            }
        }

        // ---------------------------------------------------------- narrative end

        private void ShowEnding()
        {
            if (!_narrativeEndingEnabled || _endingOverlay == null)
            {
                return;
            }
            CloseNotebook();
            if (_endingTitleText != null)
            {
                _endingTitleText.text = _script.day > 0 ? "第 " + _script.day + " 夜 · 完" : "完";
            }
            if (_endingBodyText != null)
            {
                var memory = _script.narrative == null ? "" : _script.narrative.memory ?? "";
                var outro = _script.narrative == null ? "" : _script.narrative.outro ?? "";
                if (!string.IsNullOrEmpty(memory) && !string.IsNullOrEmpty(outro))
                {
                    _endingBodyText.text = memory + "\n\n" + outro;
                }
                else if (!string.IsNullOrEmpty(memory) || !string.IsNullOrEmpty(outro))
                {
                    _endingBodyText.text = string.IsNullOrEmpty(memory) ? outro : memory;
                }
                else
                {
                    _endingBodyText.text = "这一夜结束了。";
                }
            }
            _endingOverlay.SetActive(true);
        }

        private void RestartNight()
        {
            if (_runtime == null)
            {
                return;
            }
            _runtime.Reset();
            CloseNotebook();
            CloseMechanismPanel();
            if (_endingOverlay != null)
            {
                _endingOverlay.SetActive(false);
            }
            RefreshView(false);
            SetStatus("点击场景里的东西看看。");
            if (_introOverlay != null &&
                _script.narrative != null && !string.IsNullOrEmpty(_script.narrative.intro))
            {
                _introOverlay.SetActive(true);
            }
        }
    }
}
