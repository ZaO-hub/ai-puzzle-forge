#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using PuzzleForge.Night;

namespace PuzzleForge.Editor
{
    /// <summary>
    /// Editor entry points for local SceneScript validation.
    /// Menu: PuzzleForge > Validate Night Scripts.
    /// CLI:  -executeMethod PuzzleForge.Editor.NightScriptValidationMenu.ValidateNightScriptsBatch
    /// </summary>
    public static class NightScriptValidationMenu
    {
        private const string ScriptFolder = "Assets/Resources/night_scripts";

        [MenuItem("PuzzleForge/Validate Night Scripts")]
        public static void ValidateAll()
        {
            var errors = ValidateAllInternal();
            if (errors > 0)
            {
                Debug.LogError("[PuzzleForge] Night script validation failed with " + errors + " error(s).");
            }
            else
            {
                Debug.Log("[PuzzleForge] All night scripts are valid.");
            }
        }

        /// <summary>Batchmode-friendly wrapper. Throws when errors exist so CI can fail.</summary>
        public static void ValidateNightScriptsBatch()
        {
            var errors = ValidateAllInternal();
            if (errors > 0)
            {
                throw new InvalidOperationException("Night script validation failed with " + errors + " error(s).");
            }
        }

        public static int ValidateAllInternal()
        {
            var folder = Path.GetFullPath(Path.Combine(Application.dataPath, "Resources/night_scripts"));
            if (!Directory.Exists(folder))
            {
                Debug.LogWarning("[PuzzleForge] Night script folder not found: " + folder);
                return 0;
            }

            var files = Directory.GetFiles(folder, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);
            var totalErrors = 0;

            for (var i = 0; i < files.Length; i++)
            {
                var file = files[i];
                var display = "Assets/Resources/night_scripts/" + Path.GetFileName(file);
                try
                {
                    var script = SceneScriptLoader.LoadFromFile(file);
                    var report = SceneScriptValidator.Validate(script, true);
                    totalErrors += report.ErrorCount;

                    var header = "[PuzzleForge] " + display + " — " + report.Summary +
                                 " (rooms=" + (script.rooms == null ? 0 : script.rooms.Length) +
                                 ", hotspots=" + CountHotspots(script) +
                                 ", mechanisms=" + (script.mechanisms == null ? 0 : script.mechanisms.Length) + ")";
                    if (report.ErrorCount > 0)
                    {
                        Debug.LogError(header + "\n" + report);
                    }
                    else if (report.WarningCount > 0)
                    {
                        Debug.LogWarning(header + "\n" + report);
                    }
                    else
                    {
                        Debug.Log(header);
                    }
                }
                catch (Exception ex)
                {
                    totalErrors++;
                    Debug.LogError("[PuzzleForge] " + display + " — load failed: " + ex.Message);
                }
            }

            Debug.Log("[PuzzleForge] Validated " + files.Length + " night script(s), " + totalErrors + " error(s).");
            return totalErrors;
        }

        private static int CountHotspots(SceneScript script)
        {
            var count = 0;
            if (script.rooms == null)
            {
                return count;
            }
            for (var r = 0; r < script.rooms.Length; r++)
            {
                var room = script.rooms[r];
                if (room != null && room.hotspots != null)
                {
                    count += room.hotspots.Length;
                }
            }
            return count;
        }
    }
}
#endif
