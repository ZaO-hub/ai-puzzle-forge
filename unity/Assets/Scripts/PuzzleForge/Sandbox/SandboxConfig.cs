using UnityEngine;

namespace PuzzleForge.Sandbox
{
    /// <summary>
    /// M6 sandbox connection settings. The admin/sandbox key is deliberately left
    /// empty in the committed asset; fill it locally (never commit a real key).
    /// </summary>
    [CreateAssetMenu(menuName = "PuzzleForge/Sandbox Config", fileName = "SandboxConfig")]
    public class SandboxConfig : ScriptableObject
    {
        [Header("Sandbox backend")]
        [Tooltip("No trailing slash. Local dev: http://127.0.0.1:8077")]
        public string baseUrl = "http://127.0.0.1:8077";

        [Tooltip("Admin/sandbox key. Fill locally only; do not commit a real key.")]
        public string sandboxApiKey = "";

        [Range(5, 180)] public int timeoutSeconds = 60;

        [Header("Defaults")]
        [Range(1, 6)] public int defaultTier = 1;
        public string defaultTheme = "雾港灯塔 · 门厅";
    }
}
