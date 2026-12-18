using System.Collections.Generic;
using UnityEngine;

namespace PuzzleForge.Runtime
{
    /// <summary>
    /// Client-side mirror of the server's Elo model. The server is always the
    /// source of truth; this class exists so the UI can show a live success
    /// estimate and pre-empt frustration (offer a hint before the player quits).
    /// </summary>
    public static class DifficultyDirector
    {
        public const float TargetSuccess = 0.70f;

        /// <summary>P(solve) = 1 / (1 + 10^((puzzle - player) / 400)).</summary>
        public static float ExpectedSuccess(float playerRating, float puzzleRating)
        {
            var gap = Mathf.Clamp(puzzleRating - playerRating, -1200f, 1200f);
            return 1f / (1f + Mathf.Pow(10f, gap / 400f));
        }

        /// <summary>Rating the next puzzle should have to hit the target success rate.</summary>
        public static float TargetRating(float playerRating, float target = TargetSuccess)
        {
            var p = Mathf.Clamp(target, 0.05f, 0.95f);
            var offset = 400f * Mathf.Log10((1f - p) / p);
            return Mathf.Clamp(playerRating + offset, 400f, 2400f);
        }

        public static string RankLabel(float rating)
        {
            if (rating < 1000f) return "青铜";
            if (rating < 1120f) return "白银";
            if (rating < 1240f) return "黄金";
            if (rating < 1360f) return "铂金";
            if (rating < 1480f) return "钻石";
            return "大师";
        }

        /// <summary>
        /// Hint prompt heuristic: predicted success below 45 %, or a player who is
        /// taking twice the estimated time without using hints.
        /// </summary>
        public static bool ShouldPromptHint(
            float playerRating, float puzzleRating, float elapsedSeconds, int estimatedSeconds, int hintsUsed)
        {
            if (hintsUsed >= 3) return false;
            var probability = ExpectedSuccess(playerRating, puzzleRating);
            if (probability < 0.45f && elapsedSeconds > estimatedSeconds * 0.5f) return true;
            return elapsedSeconds > estimatedSeconds * 2f;
        }

        public static string DifficultyLabel(int difficulty)
        {
            if (difficulty <= 20) return "入门";
            if (difficulty <= 40) return "简单";
            if (difficulty <= 60) return "中等";
            if (difficulty <= 80) return "困难";
            return "专家";
        }

        public static readonly IReadOnlyDictionary<string, string> TypeNames =
            new Dictionary<string, string>
            {
                { "sequence", "数字机关" },
                { "cipher", "符号密码锁" },
                { "logic_order", "机关排序" },
                { "riddle", "场景谜语" },
                { "wordplay", "文字游戏" },
                { "pattern", "图案规律" },
                { "observation", "场景观察" },
                { "combination", "道具组合" }
            };
    }
}
