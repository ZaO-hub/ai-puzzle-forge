using System;
using System.IO;
using UnityEngine;

namespace PuzzleForge.Night
{
    /// <summary>
    /// Loads SceneScript v1 from Resources, raw JSON or a filesystem path.
    /// Runtime code uses Resources; editor tools may use the file overload.
    /// </summary>
    public static class SceneScriptLoader
    {
        public const int SupportedSchemaVersion = 1;

        public static SceneScript LoadFromResources(string resourcePath)
        {
            if (string.IsNullOrEmpty(resourcePath))
            {
                throw new ArgumentException("resources path is empty", nameof(resourcePath));
            }

            var normalized = resourcePath.Replace('\\', '/');
            var asset = Resources.Load<TextAsset>(normalized);
            if (asset == null)
            {
                throw new FileNotFoundException("SceneScript resource not found: Resources/" + normalized + ".json");
            }

            return LoadFromJson(asset.text);
        }

        public static SceneScript LoadFromFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("file path is empty", nameof(path));
            }
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("SceneScript file not found: " + path, path);
            }

            return LoadFromJson(File.ReadAllText(path));
        }

        public static SceneScript LoadFromJson(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
            {
                throw new FormatException("SceneScript JSON is empty.");
            }

            SceneScript script;
            try
            {
                script = JsonUtility.FromJson<SceneScript>(json);
            }
            catch (Exception ex)
            {
                throw new FormatException("SceneScript JSON could not be parsed: " + ex.Message, ex);
            }

            if (script == null)
            {
                throw new FormatException("SceneScript JSON produced no object.");
            }
            if (script.schema_version != SupportedSchemaVersion)
            {
                throw new FormatException("Unsupported SceneScript schema_version " + script.schema_version +
                                          " (expected " + SupportedSchemaVersion + ").");
            }

            return script;
        }

        public static bool TryLoadFromResources(string resourcePath, out SceneScript script, out string error)
        {
            try
            {
                script = LoadFromResources(resourcePath);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                script = null;
                error = ex.Message;
                return false;
            }
        }
    }
}
