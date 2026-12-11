using System;
using PuzzleForge.Core;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Runtime
{
    /// <summary>End-of-session results screen. Buttons are wired at runtime so the
    /// scene needs no serialized listeners; missing references are resolved by name.</summary>
    public class SummaryScreen : MonoBehaviour
    {
        [Header("Result")]
        [SerializeField] private Text titleText;
        [SerializeField] private Text statsText;
        [SerializeField] private Text ratingText;
        [SerializeField] private Text streakText;

        [Header("Actions")]
        [SerializeField] private Button replayButton;
        [SerializeField] private Button menuButton;

        public event Action ReplayRequested;
        public event Action MenuRequested;

        private void Awake()
        {
            if (replayButton == null) replayButton = FindButton("ReplayButton");
            if (menuButton == null) menuButton = FindButton("MenuButton");
            if (replayButton != null) replayButton.onClick.AddListener(() => { if (ReplayRequested != null) ReplayRequested(); });
            if (menuButton != null) menuButton.onClick.AddListener(() => { if (MenuRequested != null) MenuRequested(); });
        }

        private Button FindButton(string childName)
        {
            var child = transform.Find(childName);
            return child != null ? child.GetComponent<Button>() : null;
        }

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
