using System;

namespace PuzzleForge.Night
{
    /// <summary>
    /// Optional resource manifest listing interchangeable SceneScript variants.
    /// NightSceneBootstrap looks for Resources/night_catalogs/&lt;script name&gt;.
    /// </summary>
    [Serializable]
    public class NightVariantCatalog
    {
        // Flat list used by the standalone night bootstrap (random pick).
        public string[] variants = new string[0];

        // Optional tiered list used by the mock run loop.
        public NightVariantEntry[] entries = new NightVariantEntry[0];
    }

    [Serializable]
    public class NightVariantEntry
    {
        public string resource;
        public int tier_min;
        public int tier_max;
    }
}
