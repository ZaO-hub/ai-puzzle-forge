using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>
    /// P0 prototype: Night 1 of "Mist Harbor Lighthouse" (雾港灯塔).
    /// Everything is built at runtime from code: procedural silhouette scene,
    /// hotspot interaction, inventory, symbol lock, hints and the memory ending.
    /// No backend, no art assets required.
    /// </summary>
    public class Night1Controller : MonoBehaviour
    {
        // ------------------------------------------------------------- palette
        private static readonly Color Ink = new Color(0.043f, 0.071f, 0.125f);
        private static readonly Color ColWall = new Color(0.055f, 0.078f, 0.114f);
        private static readonly Color ColFloor = new Color(0.035f, 0.047f, 0.071f);
        private static readonly Color ColWood = new Color(0.190f, 0.129f, 0.090f);
        private static readonly Color ColWoodDark = new Color(0.125f, 0.086f, 0.062f);
        private static readonly Color ColMetal = new Color(0.353f, 0.408f, 0.451f);
        private static readonly Color ColFrame = new Color(0.090f, 0.118f, 0.173f);
        private static readonly Color ColPaper = new Color(0.906f, 0.878f, 0.784f);
        private static readonly Color ColLamp = new Color(1f, 0.760f, 0.350f);
        private static readonly Color ColText = new Color(0.929f, 0.902f, 0.839f);
        private static readonly Color ColDim = new Color(0.640f, 0.690f, 0.730f);
        private static readonly Color ColAccent = new Color(0.160f, 0.350f, 0.550f);

        private static readonly Vector2 Mid = new Vector2(0.5f, 0.5f);
        private static readonly Vector2 BottomLeft = new Vector2(0f, 0f);
        private static readonly Vector2 TopLeft = new Vector2(0f, 1f);

        private static readonly string[] LockSymbols = { "○", "△", "□", "◇" };
        private static readonly int[] LockAnswer = { 1, 0, 2 }; // △ ○ □

        private static readonly string[] Hints =
        {
            "墙角那根锈铁条，也许能撬开什么东西。",
            "工具箱打开后，试试拆下墙上那张钉得有点松的图。",
            "按便条上的顺序（△ ○ □）拨动抽屉的符号锁。"
        };

        // --------------------------------------------------------------- state
        private readonly List<string> _inventory = new List<string>();
        private string _selected;
        private bool _toolboxOpen;
        private bool _mapRemoved;
        private bool _drawerOpen;
        private bool _wickInLamp;
        private bool _keroseneInLamp;
        private bool _lampLit;
        private bool _completed;
        private int _hintIndex;

        // ------------------------------------------------------------ ui refs
        private Canvas _canvas;
        private Text _statusText;
        private Text _lockMessage;
        private GameObject _introPanel;
        private GameObject _victoryPanel;
        private Text _victoryBody;
        private GameObject _lockPanel;
        private GameObject _lampGlow;
        private GameObject _beamGlow;
        private GameObject _warmOverlay;
        private GameObject _crowbarView;
        private GameObject _mapView;
        private GameObject _recessView;
        private GameObject _toolboxInner;
        private GameObject _drawerInner;
        private RectTransform _sceneRoot;

        private readonly Image[] _slotImages = new Image[5];
        private readonly Text[] _slotGlyphs = new Text[5];
        private readonly Text[] _slotLabels = new Text[5];
        private readonly Text[] _lockSlotTexts = new Text[3];
        private readonly int[] _lockValues = new int[3];

        private readonly List<RectTransform> _fog = new List<RectTransform>();
        private readonly List<Vector2> _fogBase = new List<Vector2>();

        // ----------------------------------------------------------- item data
        private static readonly Dictionary<string, string> ItemNames = new Dictionary<string, string>
        {
            { "crowbar", "撬棍" },
            { "screwdriver", "螺丝刀" },
            { "matches", "火柴" },
            { "lamp_wick", "灯芯" },
            { "symbol_note", "符号便条" },
            { "kerosene", "煤油" },
            { "lantern", "提灯" }
        };

        private static readonly Dictionary<string, string> ItemGlyphs = new Dictionary<string, string>
        {
            { "crowbar", "撬" },
            { "screwdriver", "刀" },
            { "matches", "火" },
            { "lamp_wick", "芯" },
            { "symbol_note", "条" },
            { "kerosene", "油" },
            { "lantern", "灯" }
        };

        private static readonly Dictionary<string, string> ItemDescriptions = new Dictionary<string, string>
        {
            { "crowbar", "一根铁撬棍，能撬开箱子或松动的钉子。" },
            { "screwdriver", "一把旧螺丝刀，拧螺丝很方便。" },
            { "matches", "一盒受潮的火柴，不知道还能不能划着。" },
            { "lamp_wick", "一卷棉灯芯。" },
            { "symbol_note", "便条上画着三个符号，从左到右：△ ○ □。" },
            { "kerosene", "一小罐煤油。" },
            { "lantern", "一盏点亮的提灯，暖得惊人。" }
        };

        // ------------------------------------------------------------- lifecycle
        private void Awake()
        {
            EnsureInfrastructure();
            BuildScene();
            BuildHud();
            BuildIntro();
            BuildLockPanel();
            BuildVictory();
            RefreshInventory();
            Say("点击场景里的东西看看。");
        }

        private void Update()
        {
            if (_lampGlow != null && _lampGlow.activeSelf)
            {
                var img = _lampGlow.GetComponent<Image>();
                if (img != null)
                {
                    var c = img.color;
                    c.a = 0.80f + 0.07f * Mathf.Sin(Time.time * 5.3f);
                    img.color = c;
                }
            }
            for (var i = 0; i < _fog.Count; i++)
            {
                _fog[i].anchoredPosition = _fogBase[i] + new Vector2(Mathf.Sin(Time.time * 0.35f + i * 1.3f) * 28f, 0f);
            }
        }

        // ------------------------------------------------------------- helpers
        private static Font BuiltinFont()
        {
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void AnchorCenter(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = Mid;
            rt.anchorMax = Mid;
            rt.pivot = Mid;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private static void AnchorTo(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private Image Shape(Transform parent, string name, Vector2 center, Vector2 size, Color color,
            Sprite sprite = null, float rotation = 0f)
        {
            var rt = NewRect(name, parent);
            AnchorCenter(rt, center, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.sprite = sprite;
            img.raycastTarget = false;
            rt.localEulerAngles = new Vector3(0f, 0f, rotation);
            return img;
        }

        private Text AddText(RectTransform rt, string content, int size, Color color, TextAnchor align, bool outline = false)
        {
            var text = rt.gameObject.AddComponent<Text>();
            text.font = BuiltinFont();
            text.text = content;
            text.fontSize = size;
            text.color = color;
            text.alignment = align;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            if (outline)
            {
                var o = rt.gameObject.AddComponent<Outline>();
                o.effectColor = new Color(0f, 0f, 0f, 0.85f);
                o.effectDistance = new Vector2(2f, -2f);
            }
            return text;
        }

        private Button MakeButton(RectTransform parent, string name, string label, Vector2 anchor, Vector2 pos,
            Vector2 size, Color color, int fontSize, Action onClick)
        {
            var rt = NewRect(name, parent);
            AnchorTo(rt, anchor, anchor, pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => { if (onClick != null) onClick(); });
            var labelRt = NewRect("Text", rt);
            Stretch(labelRt);
            AddText(labelRt, label, fontSize, Color.white, TextAnchor.MiddleCenter);
            return btn;
        }

        // ---------------------------------------------------------- infrastructure
        private void EnsureInfrastructure()
        {
            if (Camera.main == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Ink;
                cam.orthographic = true;
                camGo.AddComponent<AudioListener>();
            }

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            if (FindObjectOfType<EventSystem>() == null)
            {
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            }
        }

        // ---------------------------------------------------------------- scene
        private void BuildScene()
        {
            _sceneRoot = NewRect("Scene", _canvas.transform);
            Stretch(_sceneRoot);

            var bgRt = NewRect("Backdrop", _sceneRoot);
            Stretch(bgRt);
            var bg = bgRt.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.VerticalGradient;
            bg.color = Color.white;
            bg.raycastTarget = false;

            Shape(_sceneRoot, "Wall", new Vector2(0f, 150f), new Vector2(1920f, 800f), ColWall);
            Shape(_sceneRoot, "Floor", new Vector2(0f, -340f), new Vector2(1920f, 240f), ColFloor);
            Shape(_sceneRoot, "FloorLine", new Vector2(0f, -262f), new Vector2(1920f, 4f), new Color(0.12f, 0.15f, 0.20f));
            Shape(_sceneRoot, "Wainscot", new Vector2(0f, -150f), new Vector2(1920f, 30f), new Color(0.08f, 0.11f, 0.15f));

            BuildWindow();
            BuildDoor();
            BuildTable();
            BuildLamp();
            BuildTideMap();
            BuildToolbox();
            BuildCrowbar();
            BuildDrawer();
            BuildSignalStand();
        }

        private void BuildWindow()
        {
            var frame = Shape(_sceneRoot, "WindowFrame", new Vector2(-580f, 245f), new Vector2(400f, 460f), ColFrame);
            Shape(frame.transform, "WindowGlass", new Vector2(0f, 0f), new Vector2(344f, 404f), new Color(0.020f, 0.032f, 0.060f));
            Shape(frame.transform, "Moon", new Vector2(96f, 120f), new Vector2(92f, 92f), new Color(0.86f, 0.84f, 0.74f), UiSprites.Circle);
            for (var i = 0; i < 6; i++)
            {
                var band = Shape(frame.transform, "Fog" + i, new Vector2(0f, -150f + i * 60f),
                    new Vector2(344f, 22f + (i % 2) * 8f), new Color(0.70f, 0.78f, 0.86f, 0.055f + 0.02f * (i % 3)));
                _fog.Add(band.rectTransform);
                _fogBase.Add(band.rectTransform.anchoredPosition);
            }
            Shape(frame.transform, "MullionV", new Vector2(0f, 0f), new Vector2(6f, 404f), ColFrame);
            Shape(frame.transform, "MullionH", new Vector2(0f, 20f), new Vector2(344f, 6f), ColFrame);
        }

        private void BuildDoor()
        {
            Shape(_sceneRoot, "Door", new Vector2(690f, -40f), new Vector2(230f, 420f), new Color(0.075f, 0.100f, 0.140f));
            Shape(_sceneRoot, "DoorPanel", new Vector2(690f, -40f), new Vector2(180f, 350f), new Color(0.055f, 0.075f, 0.105f));
            Shape(_sceneRoot, "DoorKnob", new Vector2(620f, -50f), new Vector2(18f, 18f), new Color(0.55f, 0.45f, 0.25f), UiSprites.Circle);
            for (var i = 0; i < 7; i++)
            {
                Shape(_sceneRoot, "Railing" + i, new Vector2(520f + i * 32f, -230f), new Vector2(8f, 120f), new Color(0.10f, 0.13f, 0.18f));
            }
        }

        private void BuildTable()
        {
            Shape(_sceneRoot, "TableTop", new Vector2(0f, -120f), new Vector2(820f, 34f), ColWood);
            Shape(_sceneRoot, "TableLegL", new Vector2(-330f, -195f), new Vector2(34f, 150f), ColWoodDark);
            Shape(_sceneRoot, "TableLegR", new Vector2(330f, -195f), new Vector2(34f, 150f), ColWoodDark);
            Shape(_sceneRoot, "TableShade", new Vector2(0f, -142f), new Vector2(760f, 10f), new Color(0.10f, 0.07f, 0.05f));
        }

        private void BuildLamp()
        {
            var root = HotspotRoot("Lamp", new Vector2(60f, -45f), new Vector2(260f, 300f), OnLamp);
            _lampGlow = Shape(root, "LampGlow", new Vector2(0f, 40f), new Vector2(460f, 460f),
                new Color(1f, 0.76f, 0.35f, 0.85f), UiSprites.Glow).gameObject;
            _lampGlow.SetActive(false);
            Shape(root, "LampShade", new Vector2(0f, 88f), new Vector2(168f, 54f), new Color(0.22f, 0.20f, 0.16f));
            Shape(root, "LampBody", new Vector2(0f, 26f), new Vector2(50f, 88f), new Color(0.17f, 0.19f, 0.23f));
            Shape(root, "LampBase", new Vector2(0f, -68f), new Vector2(104f, 16f), new Color(0.16f, 0.17f, 0.20f));
            AddSceneLabel(root, "煤油灯");
        }

        private void BuildTideMap()
        {
            var root = HotspotRoot("TideMap", new Vector2(120f, 250f), new Vector2(330f, 260f), OnTideMap);
            _mapView = root.gameObject;
            Shape(root, "MapPaper", Vector2.zero, new Vector2(290f, 215f), ColPaper);
            Shape(root, "MapLine1", new Vector2(0f, 60f), new Vector2(210f, 4f), new Color(0.3f, 0.26f, 0.2f, 0.55f));
            Shape(root, "MapLine2", new Vector2(0f, 10f), new Vector2(230f, 4f), new Color(0.3f, 0.26f, 0.2f, 0.55f));
            Shape(root, "MapLine3", new Vector2(0f, -40f), new Vector2(180f, 4f), new Color(0.3f, 0.26f, 0.2f, 0.55f));
            Shape(root, "MapCircle", new Vector2(60f, -80f), new Vector2(40f, 40f), new Color(0.35f, 0.3f, 0.22f, 0.6f), UiSprites.Circle);
            Shape(root, "MapPin", new Vector2(-120f, 90f), new Vector2(14f, 14f), new Color(0.45f, 0.38f, 0.28f), UiSprites.Circle);
            AddSceneLabel(root, "潮汐图");

            var recess = NewRect("Recess", _sceneRoot);
            AnchorCenter(recess, new Vector2(120f, 250f), new Vector2(260f, 180f));
            var recessImg = recess.gameObject.AddComponent<Image>();
            recessImg.color = new Color(0.02f, 0.025f, 0.04f);
            recessImg.raycastTarget = false;
            Shape(recess, "RecessNote", new Vector2(60f, -40f), new Vector2(70f, 50f), ColPaper, null, -8f);
            _recessView = recess.gameObject;
            _recessView.SetActive(false);
        }

        private void BuildToolbox()
        {
            var root = HotspotRoot("Toolbox", new Vector2(560f, -195f), new Vector2(280f, 180f), OnToolbox);
            Shape(root, "BoxBody", new Vector2(0f, 0f), new Vector2(230f, 120f), new Color(0.20f, 0.14f, 0.10f));
            Shape(root, "BoxLid", new Vector2(0f, 62f), new Vector2(246f, 26f), new Color(0.25f, 0.18f, 0.12f));
            Shape(root, "BoxHandle", new Vector2(0f, 78f), new Vector2(80f, 12f), ColMetal);
            Shape(root, "BoxBrace1", new Vector2(-90f, 0f), new Vector2(10f, 120f), new Color(0.28f, 0.21f, 0.15f));
            Shape(root, "BoxBrace2", new Vector2(90f, 0f), new Vector2(10f, 120f), new Color(0.28f, 0.21f, 0.15f));
            var inner = Shape(root, "BoxInner", new Vector2(0f, 16f), new Vector2(190f, 70f), new Color(0.02f, 0.02f, 0.03f));
            _toolboxInner = inner.gameObject;
            _toolboxInner.SetActive(false);
            AddSceneLabel(root, "工具箱");
        }

        private void BuildCrowbar()
        {
            var root = HotspotRoot("Crowbar", new Vector2(-640f, -200f), new Vector2(120f, 220f), OnCrowbar);
            _crowbarView = root.gameObject;
            Shape(root, "Bar", new Vector2(0f, 0f), new Vector2(26f, 180f), ColMetal, null, 18f);
            Shape(root, "BarTip", new Vector2(26f, 86f), new Vector2(50f, 22f), ColMetal, null, 60f);
            AddSceneLabel(root, "撬棍");
        }

        private void BuildDrawer()
        {
            var root = HotspotRoot("Drawer", new Vector2(440f, -60f), new Vector2(300f, 200f), OnDrawer);
            Shape(root, "Cabinet", new Vector2(0f, 0f), new Vector2(250f, 150f), ColWoodDark);
            Shape(root, "CabinetTop", new Vector2(0f, 80f), new Vector2(270f, 20f), ColWood);
            Shape(root, "CabinetInner", new Vector2(0f, -8f), new Vector2(200f, 90f), new Color(0.025f, 0.02f, 0.02f));
            var plate = Shape(root, "LockPlate", new Vector2(0f, 10f), new Vector2(96f, 70f), new Color(0.08f, 0.09f, 0.11f));
            Shape(plate.transform, "Dot1", new Vector2(-24f, 0f), new Vector2(16f, 16f), new Color(0.55f, 0.45f, 0.25f), UiSprites.Circle);
            Shape(plate.transform, "Dot2", new Vector2(0f, 0f), new Vector2(16f, 16f), new Color(0.55f, 0.45f, 0.25f), UiSprites.Circle);
            Shape(plate.transform, "Dot3", new Vector2(24f, 0f), new Vector2(16f, 16f), new Color(0.55f, 0.45f, 0.25f), UiSprites.Circle);
            var inner = Shape(root, "DrawerInner", new Vector2(0f, -10f), new Vector2(190f, 76f), new Color(0.02f, 0.02f, 0.03f));
            _drawerInner = inner.gameObject;
            _drawerInner.SetActive(false);
            AddSceneLabel(root, "抽屉");
        }

        private void BuildSignalStand()
        {
            var root = HotspotRoot("SignalStand", new Vector2(-720f, -80f), new Vector2(200f, 280f), OnSignalStand);
            Shape(root, "StandPole", new Vector2(0f, -30f), new Vector2(46f, 190f), new Color(0.16f, 0.19f, 0.23f));
            Shape(root, "StandPlate", new Vector2(0f, 96f), new Vector2(170f, 26f), new Color(0.22f, 0.26f, 0.31f));
            Shape(root, "StandBase", new Vector2(0f, -128f), new Vector2(120f, 22f), new Color(0.14f, 0.17f, 0.21f));
            _beamGlow = Shape(root, "BeamGlow", new Vector2(0f, 96f), new Vector2(420f, 420f),
                new Color(1f, 0.80f, 0.42f, 0.55f), UiSprites.Glow).gameObject;
            _beamGlow.SetActive(false);
            AddSceneLabel(root, "信号台");
        }

        private RectTransform HotspotRoot(string name, Vector2 center, Vector2 size, Action onClick)
        {
            var root = NewRect(name, _sceneRoot);
            AnchorCenter(root, center, size);
            var hit = root.gameObject.AddComponent<Image>();
            hit.color = new Color(1f, 1f, 1f, 0.001f);
            hit.raycastTarget = true;
            var hb = root.gameObject.AddComponent<HotspotBehaviour>();
            hb.onClick = onClick;

            var hlRt = NewRect("Highlight", root);
            Stretch(hlRt);
            var hl = hlRt.gameObject.AddComponent<Image>();
            hl.color = new Color(1f, 0.82f, 0.45f, 0.16f);
            hl.raycastTarget = false;
            hl.enabled = false;
            hb.highlight = hl;
            return root;
        }

        private void AddSceneLabel(RectTransform root, string label)
        {
            var rt = NewRect("Label", root);
            var y = -root.sizeDelta.y * 0.5f - 22f;
            AnchorCenter(rt, new Vector2(0f, y), new Vector2(Mathf.Max(180f, root.sizeDelta.x + 60f), 36f));
            AddText(rt, label, 24, ColDim, TextAnchor.MiddleCenter, true);
        }

        // ------------------------------------------------------------------ hud
        private void BuildHud()
        {
            var warmRt = NewRect("WarmOverlay", _canvas.transform);
            Stretch(warmRt);
            var warm = warmRt.gameObject.AddComponent<Image>();
            warm.color = new Color(1f, 0.72f, 0.32f, 0.07f);
            warm.raycastTarget = false;
            _warmOverlay = warmRt.gameObject;
            _warmOverlay.SetActive(false);

            var titleRt = NewRect("NightTitle", _canvas.transform);
            AnchorTo(titleRt, TopLeft, TopLeft, new Vector2(36f, -24f), new Vector2(900f, 52f));
            AddText(titleRt, "第一夜 · 熄灭的灯", 34, ColText, TextAnchor.MiddleLeft, true);

            var bottom = NewRect("BottomBar", _canvas.transform);
            bottom.anchorMin = new Vector2(0f, 0f);
            bottom.anchorMax = new Vector2(1f, 0f);
            bottom.pivot = new Vector2(0.5f, 0f);
            bottom.anchoredPosition = Vector2.zero;
            bottom.sizeDelta = new Vector2(0f, 250f);
            var bimg = bottom.gameObject.AddComponent<Image>();
            bimg.color = new Color(0.02f, 0.03f, 0.05f, 0.78f);
            bimg.raycastTarget = false;

            var statusRt = NewRect("Status", bottom);
            AnchorTo(statusRt, BottomLeft, BottomLeft, new Vector2(40f, 100f), new Vector2(1260f, 110f));
            _statusText = AddText(statusRt, "", 28, ColText, TextAnchor.UpperLeft);
            _statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _statusText.verticalOverflow = VerticalWrapMode.Overflow;

            MakeButton(bottom, "HintButton", "提示", BottomLeft, new Vector2(40f, 26f), new Vector2(150f, 58f),
                new Color(0.16f, 0.36f, 0.24f), 26, OnHint);
            MakeButton(bottom, "RestartButton", "重开", BottomLeft, new Vector2(206f, 26f), new Vector2(150f, 58f),
                new Color(0.30f, 0.26f, 0.20f), 26, Restart);

            var inv = NewRect("Inventory", bottom);
            AnchorTo(inv, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-36f, 58f), new Vector2(640f, 130f));
            for (var i = 0; i < 5; i++)
            {
                var idx = i;
                var slotRt = NewRect("Slot" + i, inv);
                AnchorTo(slotRt, BottomLeft, BottomLeft, new Vector2(i * 128f, 0f), new Vector2(112f, 118f));
                var bg = slotRt.gameObject.AddComponent<Image>();
                bg.color = new Color(1f, 1f, 1f, 0.05f);
                bg.raycastTarget = true;
                var btn = slotRt.gameObject.AddComponent<Button>();
                btn.targetGraphic = bg;
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() => OnSlotClicked(idx));
                _slotImages[i] = bg;

                var glyphRt = NewRect("Glyph", slotRt);
                AnchorCenter(glyphRt, new Vector2(0f, 16f), new Vector2(100f, 56f));
                _slotGlyphs[i] = AddText(glyphRt, "", 40, ColText, TextAnchor.MiddleCenter);

                var labelRt = NewRect("Label", slotRt);
                AnchorTo(labelRt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(108f, 28f));
                _slotLabels[i] = AddText(labelRt, "", 18, ColDim, TextAnchor.MiddleCenter);
            }
        }

        // -------------------------------------------------------------- overlays
        private void BuildIntro()
        {
            var rt = NewRect("Intro", _canvas.transform);
            Stretch(rt);
            var bg = rt.gameObject.AddComponent<Image>();
            bg.color = new Color(0.02f, 0.03f, 0.05f, 0.94f);
            bg.raycastTarget = true;

            var titleRt = NewRect("Title", rt);
            AnchorCenter(titleRt, new Vector2(0f, 220f), new Vector2(1200f, 100f));
            AddText(titleRt, "雾港灯塔", 72, ColText, TextAnchor.MiddleCenter);

            var subRt = NewRect("Subtitle", rt);
            AnchorCenter(subRt, new Vector2(0f, 130f), new Vector2(1000f, 50f));
            AddText(subRt, "第一夜 · 熄灭的灯", 34, ColDim, TextAnchor.MiddleCenter);

            var bodyRt = NewRect("Body", rt);
            AnchorCenter(bodyRt, new Vector2(0f, -20f), new Vector2(1100f, 260f));
            AddText(bodyRt,
                "雾港。十月。\n老守夜人失踪的第七天，村里人把钥匙塞进你手里。\n\n「灯不能灭。」",
                32, ColText, TextAnchor.MiddleCenter);

            MakeButton(rt, "EnterButton", "推开门", Mid, new Vector2(0f, -240f), new Vector2(320f, 78f),
                ColAccent, 32, () => _introPanel.SetActive(false));
            _introPanel = rt.gameObject;
        }

        private void BuildVictory()
        {
            var rt = NewRect("Victory", _canvas.transform);
            Stretch(rt);
            var bg = rt.gameObject.AddComponent<Image>();
            bg.color = new Color(0.02f, 0.03f, 0.05f, 0.94f);
            bg.raycastTarget = true;

            var titleRt = NewRect("Title", rt);
            AnchorCenter(titleRt, new Vector2(0f, 250f), new Vector2(1200f, 100f));
            AddText(titleRt, "第一夜 · 完", 64, ColLamp, TextAnchor.MiddleCenter);

            var bodyRt = NewRect("Body", rt);
            AnchorCenter(bodyRt, new Vector2(0f, 20f), new Vector2(1150f, 320f));
            _victoryBody = AddText(bodyRt, "", 32, ColText, TextAnchor.MiddleCenter);

            MakeButton(rt, "AgainButton", "再守一夜", Mid, new Vector2(0f, -250f), new Vector2(340f, 78f),
                ColAccent, 32, Restart);
            _victoryPanel = rt.gameObject;
            _victoryPanel.SetActive(false);
        }

        private void BuildLockPanel()
        {
            var rt = NewRect("LockPanel", _canvas.transform);
            Stretch(rt);
            var bg = rt.gameObject.AddComponent<Image>();
            bg.color = new Color(0.02f, 0.03f, 0.05f, 0.90f);
            bg.raycastTarget = true;

            var panel = NewRect("Panel", rt);
            AnchorCenter(panel, Vector2.zero, new Vector2(860f, 540f));
            var pimg = panel.gameObject.AddComponent<Image>();
            pimg.color = new Color(0.075f, 0.100f, 0.145f, 1f);
            pimg.raycastTarget = true;

            var titleRt = NewRect("Title", panel);
            AnchorCenter(titleRt, new Vector2(0f, 200f), new Vector2(700f, 60f));
            AddText(titleRt, "抽屉 · 三位符号锁", 40, ColText, TextAnchor.MiddleCenter);

            var hintRt = NewRect("Hint", panel);
            AnchorCenter(hintRt, new Vector2(0f, 140f), new Vector2(700f, 40f));
            AddText(hintRt, "点击每个符号可以循环切换", 22, ColDim, TextAnchor.MiddleCenter);

            for (var i = 0; i < 3; i++)
            {
                var idx = i;
                var slot = MakeButton(panel, "LockSlot" + i, "○", Mid, new Vector2(-180f + i * 180f, 50f),
                    new Vector2(130f, 130f), new Color(0.14f, 0.19f, 0.26f), 60, () => OnLockSlotClicked(idx));
                _lockSlotTexts[i] = slot.GetComponentInChildren<Text>();
            }

            var msgRt = NewRect("Message", panel);
            AnchorCenter(msgRt, new Vector2(0f, -70f), new Vector2(700f, 48f));
            _lockMessage = AddText(msgRt, "", 26, new Color(1f, 0.68f, 0.58f), TextAnchor.MiddleCenter);

            MakeButton(panel, "ConfirmButton", "确认", Mid, new Vector2(-130f, -170f), new Vector2(230f, 70f),
                new Color(0.16f, 0.42f, 0.24f), 30, OnLockConfirm);
            MakeButton(panel, "CancelButton", "取消", Mid, new Vector2(130f, -170f), new Vector2(230f, 70f),
                new Color(0.30f, 0.32f, 0.40f), 30, CloseLockPanel);
            _lockPanel = rt.gameObject;
            _lockPanel.SetActive(false);
        }

        // --------------------------------------------------------------- logic
        private string ItemName(string id)
        {
            return ItemNames.ContainsKey(id) ? ItemNames[id] : id;
        }

        private void Say(string message)
        {
            if (_statusText != null) _statusText.text = message;
        }

        private void AddItem(string id)
        {
            if (_inventory.Contains(id)) return;
            _inventory.Add(id);
            RefreshInventory();
        }

        private void RemoveItem(string id)
        {
            _inventory.Remove(id);
            if (_selected == id) _selected = null;
            RefreshInventory();
        }

        private void RefreshInventory()
        {
            for (var i = 0; i < 5; i++)
            {
                var filled = i < _inventory.Count;
                if (filled)
                {
                    var id = _inventory[i];
                    _slotImages[i].color = _selected == id
                        ? new Color(0.95f, 0.75f, 0.30f, 0.35f)
                        : new Color(1f, 1f, 1f, 0.08f);
                    _slotGlyphs[i].text = ItemGlyphs.ContainsKey(id) ? ItemGlyphs[id] : "?";
                    _slotLabels[i].text = ItemName(id);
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

        private void OnSlotClicked(int index)
        {
            if (index >= _inventory.Count) return;
            var id = _inventory[index];
            if (_selected == id)
            {
                _selected = null;
                Say(ItemDescriptions.ContainsKey(id) ? ItemDescriptions[id] : ItemName(id));
            }
            else
            {
                _selected = id;
                Say("选中了「" + ItemName(id) + "」，再点场景里的东西试试。");
            }
            RefreshInventory();
        }

        private void OnHint()
        {
            if (_hintIndex >= Hints.Length)
            {
                Say("提示已经全部给过了。");
                return;
            }
            Say("提示：" + Hints[_hintIndex]);
            _hintIndex++;
        }

        private void OnCrowbar()
        {
            AddItem("crowbar");
            _crowbarView.SetActive(false);
            Say("你从墙角捡起一根撬棍。");
        }

        private void OnToolbox()
        {
            if (!_toolboxOpen)
            {
                if (_selected == "crowbar")
                {
                    _toolboxOpen = true;
                    RemoveItem("crowbar");
                    AddItem("screwdriver");
                    AddItem("matches");
                    _toolboxInner.SetActive(true);
                    Say("你撬开了工具箱：一把螺丝刀，一盒火柴。");
                }
                else
                {
                    Say("工具箱被锈死了，得找东西撬开。");
                }
            }
            else
            {
                Say("工具箱里已经空了。");
            }
        }

        private void OnTideMap()
        {
            if (!_mapRemoved)
            {
                if (_selected == "screwdriver")
                {
                    _mapRemoved = true;
                    RemoveItem("screwdriver");
                    AddItem("lamp_wick");
                    AddItem("symbol_note");
                    _mapView.SetActive(false);
                    _recessView.SetActive(true);
                    Say("螺丝松动，潮汐图后露出暗格：灯芯，还有一张画着三个符号的便条。");
                }
                else
                {
                    Say("潮汐图钉在墙上，边角的钉子有点松了。");
                }
            }
            else
            {
                Say("墙后的暗格是空的。");
            }
        }

        private void OnDrawer()
        {
            if (_drawerOpen)
            {
                Say("抽屉里已经空了。");
                return;
            }
            _lockValues[0] = 0;
            _lockValues[1] = 0;
            _lockValues[2] = 0;
            RefreshLockSlots();
            if (_lockMessage != null) _lockMessage.text = "";
            _lockPanel.SetActive(true);
        }

        private void OnLockSlotClicked(int index)
        {
            _lockValues[index] = (_lockValues[index] + 1) % LockSymbols.Length;
            RefreshLockSlots();
        }

        private void RefreshLockSlots()
        {
            for (var i = 0; i < 3; i++)
            {
                if (_lockSlotTexts[i] != null) _lockSlotTexts[i].text = LockSymbols[_lockValues[i]];
            }
        }

        private void OnLockConfirm()
        {
            var ok = true;
            for (var i = 0; i < 3; i++)
            {
                if (_lockValues[i] != LockAnswer[i])
                {
                    ok = false;
                    break;
                }
            }
            if (ok)
            {
                _drawerOpen = true;
                AddItem("kerosene");
                _drawerInner.SetActive(true);
                CloseLockPanel();
                Say("符号对上了，抽屉滑开——里面是一小罐煤油。");
            }
            else if (_lockMessage != null)
            {
                _lockMessage.text = "锁没有动，符号顺序不对。";
            }
        }

        private void CloseLockPanel()
        {
            _lockPanel.SetActive(false);
        }

        private void OnLamp()
        {
            if (!_wickInLamp)
            {
                if (_selected == "lamp_wick")
                {
                    _wickInLamp = true;
                    RemoveItem("lamp_wick");
                    Say("你把灯芯装进了煤油灯。");
                }
                else
                {
                    Say("煤油灯里空空的，没有灯芯。");
                }
            }
            else if (!_keroseneInLamp)
            {
                if (_selected == "kerosene")
                {
                    _keroseneInLamp = true;
                    RemoveItem("kerosene");
                    Say("煤油倒进了灯座，屋里飘起油味。");
                }
                else
                {
                    Say("灯芯是干的，需要煤油。");
                }
            }
            else if (!_lampLit)
            {
                if (_selected == "matches")
                {
                    _lampLit = true;
                    RemoveItem("matches");
                    AddItem("lantern");
                    _lampGlow.SetActive(true);
                    Say("火柴一划，灯芯亮了起来。你提起这盏灯，屋里暖了。");
                }
                else
                {
                    Say("灯芯和煤油都齐了，还差一点火光。");
                }
            }
            else
            {
                Say("灯已经点亮。");
            }
        }

        private void OnSignalStand()
        {
            if (_completed)
            {
                return;
            }
            if (!_lampLit)
            {
                Say("信号台空着，需要一盏点亮的灯。");
                return;
            }
            if (_selected != "lantern")
            {
                Say("把提灯放上去——先在物品栏选中它。");
                return;
            }
            _completed = true;
            RemoveItem("lantern");
            _beamGlow.SetActive(true);
            _warmOverlay.SetActive(true);
            if (_lockPanel != null) _lockPanel.SetActive(false);
            _victoryBody.text =
                "老秦的日志（第 1 页）\n\n「灯灭的第一夜，我在雾里听见了自己的名字。\n如果有一天我回不来，请替我守着这盏灯。」\n\n（第一夜原型 · 完）";
            _victoryPanel.SetActive(true);
        }

        private void Restart()
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }
    }
}
