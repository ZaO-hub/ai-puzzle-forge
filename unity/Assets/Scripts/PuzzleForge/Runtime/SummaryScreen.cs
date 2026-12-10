using PuzzleForge.Core;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Runtime
{
    /// <summary>End-of-session results screen. Wired to <see cref="GameManager"/>.</summary>
    public class SummaryScreen : MonoBehaviour
    {
        [Header("Result")]
        [SerializeField] private Text titleText;
        [SerializeField] private Text statsText;
        [SerializeField] private Text ratingText;
        [SerializeField] private Text streakText;

        public void Render(SessionSummary result, PlayerProfileDto profile)
        {
            if (result == null)
            {
                return;
            }
            if (titleText != null)
            {
                titleText.text = result.solved >= result.total ? "全部通关！" : "本局结束";
            }
            if (statsText != null)
            {
                statsText.text = $"答对 {result.solved} / {result.total} 题 · 总分 {result.total_score:F0}";
            }
            var delta = result.end_rating - result.start_rating;
            if (ratingText != null)
            {
                ratingText.text =
                    $"评分 {result.start_rating:F0} → {result.end_rating:F0}（{(delta >= 0f ? "+" : "")}{delta:F1}）";
            }
            if (streakText != null)
            {
                streakText.text = $"当前连胜 {result.streak}";
            }
        }
    }
}
