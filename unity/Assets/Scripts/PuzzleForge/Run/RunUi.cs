using System;
using PuzzleForge.Night;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Run
{
    /// <summary>Shared colors + uGUI helpers for the Run screens (built at runtime).</summary>
    public static class RunUi
    {
        public static readonly Color Bg = new Color(0.035f, 0.055f, 0.095f, 1f);
        public static readonly Color Overlay = new Color(0.02f, 0.03f, 0.05f, 0.86f);
        public static readonly Color Card = new Color(0.075f, 0.100f, 0.145f, 1f);
        public static readonly Color CardLight = new Color(0.105f, 0.140f, 0.200f, 1f);
        public static readonly Color Primary = new Color(0.16f, 0.35f, 0.55f, 1f);
        public static readonly Color Warm = new Color(0.55f, 0.40f, 0.20f, 1f);
        public static readonly Color Green = new Color(0.20f, 0.42f, 0.28f, 1f);
        public static readonly Color Red = new Color(0.42f, 0.20f, 0.20f, 1f);
        public static readonly Color Gold = new Color(1f, 0.80f, 0.35f, 1f);
        public static readonly Color Text = new Color(0.93f, 0.90f, 0.84f, 1f);
        public static readonly Color Dim = new Color(0.64f, 0.69f, 0.73f, 1f);

        public static Image FullPanel(string name, Transform parent, Color color, bool raycast = true)
        {
            var image = SceneUi.FullImage(name, parent, color, null, raycast);
            return image;
        }

        public static Image CardBox(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos,
            Vector2 size, Color color)
        {
            var rt = SceneUi.Anchored(name, parent, anchor, pivot, pos, size);
            return SceneUi.AddImage(rt, color);
        }

        public static Text Label(Transform parent, string name, string content, int fontSize, Color color,
            TextAnchor align, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, bool outline = false)
        {
            var rt = SceneUi.Anchored(name, parent, anchor, pivot, pos, size);
            return SceneUi.Label(rt, content, fontSize, color, align, outline);
        }

        public static Button Button(Transform parent, string name, string label, Vector2 anchor, Vector2 pivot,
            Vector2 pos, Vector2 size, Color color, int fontSize, Action onClick)
        {
            return SceneUi.MakeButton((RectTransform)parent, name, label, anchor, pos, size, color, fontSize, onClick);
        }

        public static void SetButtonLabel(Button button, string label)
        {
            if (button == null)
            {
                return;
            }
            var text = button.GetComponentInChildren<Text>(true);
            if (text != null)
            {
                text.text = label ?? "";
            }
        }
    }
}
