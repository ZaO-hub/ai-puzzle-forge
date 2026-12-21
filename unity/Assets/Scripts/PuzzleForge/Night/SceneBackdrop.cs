using UnityEngine;

namespace PuzzleForge.Night
{
    /// <summary>
    /// Procedural room silhouettes for the SceneScript background enum. No art assets.
    /// All elements are decorative and do not receive raycasts.
    /// </summary>
    public static class SceneBackdrop
    {
        public static void Build(Transform parent, string background)
        {
            BuildBase(parent);
            switch (background)
            {
                case "tool_room":
                    BuildToolRoom(parent);
                    break;
                case "tide_room":
                    BuildTideRoom(parent);
                    break;
                case "stairwell":
                    BuildStairwell(parent);
                    break;
                case "power_room":
                    BuildPowerRoom(parent);
                    break;
                case "signal_room":
                    BuildSignalRoom(parent);
                    break;
                case "lighthouse_hall":
                default:
                    BuildLighthouseHall(parent);
                    break;
            }
        }

        private static void BuildBase(Transform parent)
        {
            SceneUi.FullImage("Backdrop", parent, Color.white, UiSprites.VerticalGradient);
            SceneUi.Shape(parent, "Wall", new Vector2(0f, 150f), new Vector2(1920f, 800f), SceneUi.ColWall);
            SceneUi.Shape(parent, "Floor", new Vector2(0f, -340f), new Vector2(1920f, 240f), SceneUi.ColFloor);
            SceneUi.Shape(parent, "FloorLine", new Vector2(0f, -262f), new Vector2(1920f, 4f),
                new Color(0.12f, 0.15f, 0.20f));
            SceneUi.Shape(parent, "Wainscot", new Vector2(0f, -150f), new Vector2(1920f, 30f),
                new Color(0.08f, 0.11f, 0.15f));
        }

        private static void BuildWindow(Transform parent, Vector2 center, Vector2 size)
        {
            var frame = SceneUi.Shape(parent, "WindowFrame", center, size, SceneUi.ColFrame);
            SceneUi.Shape(frame.transform, "WindowGlass", Vector2.zero, size - new Vector2(56f, 56f),
                new Color(0.020f, 0.032f, 0.060f));
            SceneUi.Shape(frame.transform, "Moon", new Vector2(size.x * 0.24f, size.y * 0.26f),
                new Vector2(88f, 88f), new Color(0.86f, 0.84f, 0.74f), UiSprites.Circle);
            for (var i = 0; i < 5; i++)
            {
                SceneUi.Shape(frame.transform, "Fog" + i,
                    new Vector2(0f, -size.y * 0.30f + i * 44f),
                    new Vector2(size.x - 60f, 20f + (i % 2) * 8f),
                    new Color(0.70f, 0.78f, 0.86f, 0.055f + 0.02f * (i % 3)));
            }
            SceneUi.Shape(frame.transform, "MullionV", Vector2.zero, new Vector2(6f, size.y - 56f),
                SceneUi.ColFrame);
            SceneUi.Shape(frame.transform, "MullionH", new Vector2(0f, 20f), new Vector2(size.x - 56f, 6f),
                SceneUi.ColFrame);
        }

        private static void BuildLighthouseHall(Transform parent)
        {
            BuildWindow(parent, new Vector2(-580f, 245f), new Vector2(400f, 460f));

            SceneUi.Shape(parent, "Door", new Vector2(690f, -40f), new Vector2(230f, 420f),
                new Color(0.075f, 0.100f, 0.140f));
            SceneUi.Shape(parent, "DoorPanel", new Vector2(690f, -40f), new Vector2(180f, 350f),
                new Color(0.055f, 0.075f, 0.105f));
            SceneUi.Shape(parent, "DoorKnob", new Vector2(620f, -50f), new Vector2(18f, 18f),
                new Color(0.55f, 0.45f, 0.25f), UiSprites.Circle);
            for (var i = 0; i < 7; i++)
            {
                SceneUi.Shape(parent, "Railing" + i, new Vector2(520f + i * 32f, -230f), new Vector2(8f, 120f),
                    new Color(0.10f, 0.13f, 0.18f));
            }

            SceneUi.Shape(parent, "TableTop", new Vector2(0f, -120f), new Vector2(820f, 34f), SceneUi.ColWood);
            SceneUi.Shape(parent, "TableLegL", new Vector2(-330f, -195f), new Vector2(34f, 150f),
                SceneUi.ColWoodDark);
            SceneUi.Shape(parent, "TableLegR", new Vector2(330f, -195f), new Vector2(34f, 150f),
                SceneUi.ColWoodDark);
            SceneUi.Shape(parent, "TableShade", new Vector2(0f, -142f), new Vector2(760f, 10f),
                new Color(0.10f, 0.07f, 0.05f));

            // subtle hanging lamp silhouette, independent of the interactive lamp hotspot
            SceneUi.Shape(parent, "HangingCord", new Vector2(0f, 470f), new Vector2(4f, 180f),
                new Color(0.12f, 0.13f, 0.16f));
            SceneUi.Shape(parent, "HangingShade", new Vector2(0f, 370f), new Vector2(150f, 34f),
                new Color(0.14f, 0.14f, 0.16f));
        }

        private static void BuildToolRoom(Transform parent)
        {
            // pegboard
            SceneUi.Shape(parent, "Pegboard", new Vector2(-500f, 250f), new Vector2(620f, 390f),
                new Color(0.10f, 0.13f, 0.15f));
            for (var i = 0; i < 6; i++)
            {
                SceneUi.Shape(parent, "Peg" + i, new Vector2(-760f + i * 104f, 360f), new Vector2(8f, 8f),
                    new Color(0.35f, 0.38f, 0.38f), UiSprites.Circle);
            }
            for (var i = 0; i < 5; i++)
            {
                SceneUi.Shape(parent, "Tool" + i, new Vector2(-760f + i * 110f, 280f - (i % 2) * 50f),
                    new Vector2(18f, 150f - (i % 3) * 28f), new Color(0.34f, 0.38f, 0.40f));
            }

            // shelves on the right
            for (var i = 0; i < 3; i++)
            {
                SceneUi.Shape(parent, "Shelf" + i, new Vector2(570f, 380f - i * 130f), new Vector2(520f, 16f),
                    SceneUi.ColWoodDark);
                SceneUi.Shape(parent, "ShelfBox" + i, new Vector2(410f - i * 40f, 420f - i * 130f),
                    new Vector2(120f - i * 14f, 78f - i * 10f), new Color(0.22f, 0.16f, 0.12f));
            }

            // workbench
            SceneUi.Shape(parent, "Workbench", new Vector2(0f, -110f), new Vector2(1000f, 46f), SceneUi.ColWood);
            SceneUi.Shape(parent, "BenchLegL", new Vector2(-400f, -220f), new Vector2(44f, 180f),
                SceneUi.ColWoodDark);
            SceneUi.Shape(parent, "BenchLegR", new Vector2(400f, -220f), new Vector2(44f, 180f),
                SceneUi.ColWoodDark);
            SceneUi.Shape(parent, "Vise", new Vector2(-270f, -50f), new Vector2(90f, 56f),
                new Color(0.28f, 0.31f, 0.34f));
            SceneUi.Shape(parent, "LampCone", new Vector2(280f, 70f), new Vector2(70f, 70f),
                new Color(1f, 0.76f, 0.35f, 0.20f), UiSprites.Glow);
        }

        private static void BuildTideRoom(Transform parent)
        {
            // tall arched window drawn from rectangles and a circle cap
            SceneUi.Shape(parent, "TideWindow", new Vector2(0f, 220f), new Vector2(720f, 480f),
                new Color(0.09f, 0.12f, 0.17f));
            SceneUi.Shape(parent, "TideGlass", new Vector2(0f, 220f), new Vector2(640f, 400f),
                new Color(0.018f, 0.035f, 0.070f));
            SceneUi.Shape(parent, "TideArch", new Vector2(0f, 420f), new Vector2(640f, 180f),
                new Color(0.018f, 0.035f, 0.070f));
            SceneUi.Shape(parent, "TideMoon", new Vector2(160f, 310f), new Vector2(110f, 110f),
                new Color(0.88f, 0.86f, 0.75f), UiSprites.Circle);
            for (var i = 0; i < 5; i++)
            {
                SceneUi.Shape(parent, "Wave" + i, new Vector2(0f, 30f + i * 48f),
                    new Vector2(640f, 14f + (i % 2) * 8f),
                    new Color(0.24f, 0.42f, 0.56f, 0.12f + i * 0.02f));
            }
            for (var i = 0; i < 3; i++)
            {
                SceneUi.Shape(parent, "MullionV" + i, new Vector2(-200f + i * 200f, 220f),
                    new Vector2(8f, 400f), new Color(0.09f, 0.12f, 0.17f));
            }
            SceneUi.Shape(parent, "BarrelL", new Vector2(-690f, -200f), new Vector2(150f, 220f),
                SceneUi.ColWoodDark);
            SceneUi.Shape(parent, "BarrelR", new Vector2(700f, -220f), new Vector2(130f, 180f),
                SceneUi.ColWoodDark);
            SceneUi.Shape(parent, "Rope", new Vector2(-350f, -240f), new Vector2(300f, 16f),
                new Color(0.38f, 0.31f, 0.22f));
        }

        private static void BuildStairwell(Transform parent)
        {
            for (var i = 0; i < 7; i++)
            {
                SceneUi.Shape(parent, "Step" + i, new Vector2(-700f + i * 170f, -250f + i * 54f),
                    new Vector2(190f, 46f), new Color(0.10f, 0.10f, 0.12f));
            }
            for (var i = 0; i < 8; i++)
            {
                SceneUi.Shape(parent, "RailPost" + i, new Vector2(-700f + i * 170f, -40f + i * 54f),
                    new Vector2(10f, 160f), new Color(0.17f, 0.18f, 0.20f));
            }
            SceneUi.Shape(parent, "RailTop", new Vector2(0f, 160f), new Vector2(1440f, 12f),
                new Color(0.17f, 0.18f, 0.20f)).rectTransform.localEulerAngles = new Vector3(0f, 0f, 16f);
            SceneUi.Shape(parent, "StairLamp", new Vector2(520f, 380f), new Vector2(90f, 90f),
                new Color(1f, 0.76f, 0.35f, 0.35f), UiSprites.Glow);
            SceneUi.Shape(parent, "SmallWindow", new Vector2(560f, 250f), new Vector2(240f, 320f),
                new Color(0.06f, 0.08f, 0.12f));
            SceneUi.Shape(parent, "SmallWindowGlass", new Vector2(560f, 250f), new Vector2(190f, 270f),
                new Color(0.02f, 0.035f, 0.065f));
        }

        private static void BuildPowerRoom(Transform parent)
        {
            for (var i = 0; i < 4; i++)
            {
                var x = -650f + i * 430f;
                SceneUi.Shape(parent, "Panel" + i, new Vector2(x, 200f), new Vector2(360f, 420f),
                    new Color(0.075f, 0.095f, 0.12f));
                for (var g = 0; g < 3; g++)
                {
                    SceneUi.Shape(parent, "Gauge" + i + "_" + g, new Vector2(x - 95f + g * 95f, 310f),
                        new Vector2(68f, 68f), new Color(0.12f, 0.16f, 0.20f), UiSprites.Circle);
                    SceneUi.Shape(parent, "Needle" + i + "_" + g, new Vector2(x - 95f + g * 95f, 310f),
                        new Vector2(3f, 38f), new Color(0.80f, 0.52f, 0.22f),
                        null, -30f + g * 30f);
                }
                SceneUi.Shape(parent, "PanelBar" + i, new Vector2(x, 120f), new Vector2(300f, 12f),
                    new Color(0.17f, 0.20f, 0.23f));
                SceneUi.Shape(parent, "PanelBox" + i, new Vector2(x, 30f), new Vector2(300f, 130f),
                    new Color(0.05f, 0.06f, 0.08f));
            }
            SceneUi.Shape(parent, "PipeH", new Vector2(0f, 470f), new Vector2(1920f, 22f),
                new Color(0.20f, 0.22f, 0.25f));
            SceneUi.Shape(parent, "PipeV", new Vector2(-880f, 100f), new Vector2(22f, 760f),
                new Color(0.20f, 0.22f, 0.25f));
            SceneUi.Shape(parent, "PipeV2", new Vector2(880f, 100f), new Vector2(22f, 760f),
                new Color(0.20f, 0.22f, 0.25f));
            SceneUi.Shape(parent, "Glow", new Vector2(0f, 40f), new Vector2(560f, 260f),
                new Color(1f, 0.55f, 0.24f, 0.06f), UiSprites.Glow);
        }

        private static void BuildSignalRoom(Transform parent)
        {
            BuildWindow(parent, new Vector2(0f, 240f), new Vector2(760f, 460f));
            for (var i = 0; i < 4; i++)
            {
                SceneUi.Shape(parent, "Console" + i, new Vector2(-480f + i * 320f, -120f), new Vector2(260f, 150f),
                    new Color(0.07f, 0.09f, 0.12f));
                SceneUi.Shape(parent, "ConsoleLight" + i, new Vector2(-480f + i * 320f, -70f), new Vector2(28f, 28f),
                    new Color(1f, 0.70f, 0.30f, 0.50f), UiSprites.Circle);
            }
            SceneUi.Shape(parent, "Mast", new Vector2(860f, 140f), new Vector2(34f, 620f),
                new Color(0.12f, 0.15f, 0.19f));
            SceneUi.Shape(parent, "MastArm", new Vector2(760f, 350f), new Vector2(260f, 22f),
                new Color(0.12f, 0.15f, 0.19f));
            SceneUi.Shape(parent, "MastLamp", new Vector2(620f, 350f), new Vector2(86f, 86f),
                new Color(1f, 0.76f, 0.35f, 0.65f), UiSprites.Glow);
        }
    }
}
