using UnityEngine;

namespace PuzzleForge.Night
{
    /// <summary>Runtime-generated placeholder sprites (procedural silhouettes, no art assets).</summary>
    public static class UiSprites
    {
        private static Sprite _circle;
        private static Sprite _glow;
        private static Sprite _gradient;

        public static Sprite Circle
        {
            get
            {
                if (_circle == null) _circle = BuildCircle(128, 0.015f, false);
                return _circle;
            }
        }

        public static Sprite Glow
        {
            get
            {
                if (_glow == null) _glow = BuildCircle(256, 0.0f, true);
                return _glow;
            }
        }

        public static Sprite VerticalGradient
        {
            get
            {
                if (_gradient == null) _gradient = BuildGradient();
                return _gradient;
            }
        }

        private static Sprite BuildCircle(int size, float softEdge, bool glow)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color[size * size];
            var radius = size * 0.5f;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x + 0.5f - radius;
                    var dy = y + 0.5f - radius;
                    var d = Mathf.Sqrt(dx * dx + dy * dy) / radius;
                    float alpha;
                    if (glow)
                    {
                        var k = Mathf.Clamp01(1f - d);
                        alpha = Mathf.Pow(k, 2.4f);
                    }
                    else
                    {
                        alpha = Mathf.Clamp01((1f - d) / softEdge);
                    }
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        private static Sprite BuildGradient()
        {
            const int height = 64;
            var tex = new Texture2D(2, height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            var top = new Color(0.086f, 0.129f, 0.196f, 1f);
            var bottom = new Color(0.031f, 0.047f, 0.086f, 1f);
            for (var y = 0; y < height; y++)
            {
                var t = y / (float)(height - 1);
                var c = Color.Lerp(bottom, top, t);
                tex.SetPixel(0, y, c);
                tex.SetPixel(1, y, c);
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 2, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }
    }
}
