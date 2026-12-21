using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace PuzzleForge.Run
{
    /// <summary>
    /// Local cache for the current run: run_id (PlayerPrefs), current DayPayload,
    /// scene snapshot, run state and a pending completion request when offline.
    /// Only one run is kept; starting a new run or returning to the menu clears it.
    /// </summary>
    [Serializable]
    public class RunCacheData
    {
        public string run_id;
        public int day;
        public int cycle;
        public int tier;
        public string payload_json;
        public string snapshot_json;
        public string run_state_json;
        public string telemetry_json;
        public bool has_pending_completion;
        public string pending_metrics_json;
        public string pending_survey;
        public string ending_json;
    }

    public static class RunCache
    {
        private const string RunIdKey = "puzzleforge.run_id";
        private const string FileName = "run_cache.json";

        /// <summary>Test hook: point the cache at another directory.</summary>
        public static string DirectoryOverride;

        public static string FilePath
        {
            get
            {
                var directory = string.IsNullOrEmpty(DirectoryOverride)
                    ? Application.persistentDataPath
                    : DirectoryOverride;
                return Path.Combine(directory, FileName);
            }
        }

        public static string LoadRunId()
        {
            return PlayerPrefs.GetString(RunIdKey, "");
        }

        public static void SaveRunId(string runId)
        {
            PlayerPrefs.SetString(RunIdKey, runId ?? "");
            PlayerPrefs.Save();
        }

        public static void ClearRunId()
        {
            PlayerPrefs.DeleteKey(RunIdKey);
            PlayerPrefs.Save();
        }

        public static RunCacheData Load()
        {
            try
            {
                var path = FilePath;
                if (!File.Exists(path))
                {
                    return null;
                }
                var json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrEmpty(json))
                {
                    return null;
                }
                return JsonUtility.FromJson<RunCacheData>(json);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PuzzleForge] Could not read run cache: " + exception.Message);
                return null;
            }
        }

        public static void Save(RunCacheData data)
        {
            if (data == null)
            {
                return;
            }
            try
            {
                var path = FilePath;
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                File.WriteAllText(path, JsonUtility.ToJson(data), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PuzzleForge] Could not write run cache: " + exception.Message);
            }
        }

        public static void Clear()
        {
            try
            {
                var path = FilePath;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PuzzleForge] Could not delete run cache: " + exception.Message);
            }
        }

        public static void ClearAll()
        {
            Clear();
            ClearRunId();
        }
    }
}
