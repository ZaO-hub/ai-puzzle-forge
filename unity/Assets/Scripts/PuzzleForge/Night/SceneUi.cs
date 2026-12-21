using System;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>Small procedural uGUI helpers shared by SceneView, backgrounds and panels.</summary>
    public static class SceneUi
    {
        public static readonly Color Ink = new Color(0.043f, 0.071f, 0.125f);
        public static readonly Color ColWall = new Color(0.055f, 0.078f, 0.114f);
        public static readonly Color ColFloor = new Color(0.035f, 0.047f, 0.071f);
        public static readonly Color ColWood = new Color(0.190f, 0.129f, 0.090f);
        public static readonly Color ColWoodDark = new Color(0.125f, 0.086f, 0.062f);
        public static readonly Color ColMetal = new Color(0.353f, 0.408f, 0.451f);
        public static readonly Color ColFrame = new Color(0.090f, 0.118f, 0.173f);
        public static readonly Color ColPaper = new Color(0.906f, 0.878f, 0.784f);
        public static readonly Color ColLamp = new Color(1f, 0.760f, 0.350f);
        public static readonly Color ColText = new Color(0.929f, 0.902f, 0.839f);
        public static readonly Color ColDim = new Color(0.640f, 0.690f, 0.730f);
        public static readonly Color ColAccent = new Color(0.160f, 0.350f, 0.550f);
        public static readonly Color ColPanel = new Color(0.075f, 0.100f, 0.145f, 1f);

        public static Font BuiltinFont()
        {
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        public static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        public static RectTransform Centered(string name, Transform parent, Vector2 center, Vector2 size)
        {
            var rt = NewRect(name, parent);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = center;
            rt.sizeDelta = size;
            return rt;
        }

        public static RectTransform Anchored(string name, Transform parent, Vector2 anchor, Vector2 pivot,
            Vector2 position, Vector2 size)
        {
            var rt = NewRect(name, parent);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            return rt;
        }

        public static Image AddImage(RectTransform rt, Color color, Sprite sprite = null, bool raycast = false)
        {
            var image = rt.gameObject.AddComponent<Image>();
            image.color = color;
            image.sprite = sprite;
            image.raycastTarget = raycast;
            return image;
        }

        public static Image FullImage(string name, Transform parent, Color color, Sprite sprite = null,
            bool raycast = false)
        {
            var rt = NewRect(name, parent);
            Stretch(rt);
            return AddImage(rt, color, sprite, raycast);
        }

        public static Image Shape(Transform parent, string name, Vector2 center, Vector2 size, Color color,
            Sprite sprite = null, float rotation = 0f)
        {
            var rt = Centered(name, parent, center, size);
            var image = AddImage(rt, color, sprite);
            rt.localEulerAngles = new Vector3(0f, 0f, rotation);
            return image;
        }

        public static Text Label(RectTransform rt, string content, int fontSize, Color color, TextAnchor align,
            bool outline = false)
        {
            var text = rt.gameObject.AddComponent<Text>();
            text.font = BuiltinFont();
            text.text = content ?? "";
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = align;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            if (outline)
            {
                var shadow = rt.gameObject.AddComponent<Outline>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
                shadow.effectDistance = new Vector2(2f, -2f);
            }
            return text;
        }

        public static Button MakeButton(RectTransform parent, string name, string label, Vector2 anchor,
            Vector2 position, Vector2 size, Color color, int fontSize, Action onClick)
        {
            var rt = Anchored(name, parent, anchor, anchor, position, size);
            var image = AddImage(rt, color, null, true);
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            if (onClick != null)
            {
                button.onClick.AddListener(() => onClick());
            }

            var labelRt = NewRect("Label", rt);
            Stretch(labelRt);
            Label(labelRt, label, fontSize, Color.white, TextAnchor.MiddleCenter);
            return button;
        }

        public static Color ParseColor(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex))
            {
                return fallback;
            }
            var value = hex.Trim();
            if (value.Length > 0 && value[0] != '#')
            {
                value = "#" + value;
            }
            Color color;
            if (ColorUtility.TryParseHtmlString(value, out color))
            {
                return color;
            }
            return fallback;
        }

        public static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }
    }
}
