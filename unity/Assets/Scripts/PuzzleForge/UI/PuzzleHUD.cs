using System.Text;
using PuzzleForge.Core;
using PuzzleForge.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.UI
{
    /// <summary>
    /// uGUI presentation layer. Deliberately dumb: it renders whatever the
    /// controller gives it and exposes the answer field. Buttons are wired in
    /// the inspector to <see cref="GameSessionController"/> methods so the HUD
    /// holds no gameplay state.
    /// </summary>
    public class PuzzleHUD : MonoBehaviour
    {
        [Header("Puzzle")]
        [SerializeField] private Text titleText;
        [SerializeField] private Text metaText;
        [SerializeField] private Text narrativeText;
        [SerializeField] private Text cluesText;
        [SerializeField] private Text progressText;
        [SerializeField] private Text timerText;

        [Header("Feedback")]
        [SerializeField] private GameObject feedbackPanel;
        [SerializeField] private Text hintText;
        [SerializeField] private Text feedbackText;
        [SerializeField] private Text scoreText;

        [Header("Profile")]
        [SerializeField] private Text profileText;
        [SerializeField] private Text rankText;

        [Header("Input")]
        [SerializeField] private InputField answerInput;
        [SerializeField] private Button submitButton;
        [SerializeField] private Button hintButton;
        [SerializeField] private Button skipButton;
        [SerializeField] private Button continueButton;

        [Header("Panels")]
        [SerializeField] private GameObject sessionCompletePanel;
        [SerializeField] private Text sessionSummaryText;
        [SerializeField] private GameObject loadingPanel;
        [SerializeField] private Text loadingText;
        [SerializeField] private Text statusText;

        public void Render(PuzzleDto puzzle, PlayerProfileDto profile, int index, int total)
        {
            if (puzzle == null)
            {
                return;
            }
            if (titleText != null) titleText.text = puzzle.title;
            if (metaText != null)
            {
                var typeName = DifficultyDirector.TypeNames.TryGetValue(puzzle.type, out var name)
                    ? name
                    : puzzle.type;
                metaText.text = $"{typeName} · {DifficultyDirector.DifficultyLabel(puzzle.difficulty)} " +
                                $"· 预计 {Mathf.Max(1, puzzle.estimated_seconds / 60)} 分钟";
            }
            if (narrativeText != null) narrativeText.text = puzzle.narrative;
            if (cluesText != null)
            {
                var builder = new StringBuilder();
                for (var i = 0; i < puzzle.clues.Length; i++)
                {
                    builder.Append(i + 1).Append(". ").Append(puzzle.clues[i]).Append('\n');
                }
                cluesText.text = builder.ToString().TrimEnd();
            }
            if (progressText != null) progressText.text = $"第 {Mathf.Clamp(index + 1, 1, total)} / {total} 关";
            if (hintText != null) hintText.text = string.Empty;
            if (feedbackText != null) feedbackText.text = string.Empty;
            if (scoreText != null) scoreText.text = string.Empty;
            if (feedbackPanel != null) feedbackPanel.SetActive(false);
            if (sessionCompletePanel != null) sessionCompletePanel.SetActive(false);
            if (answerInput != null)
            {
                answerInput.text = string.Empty;
                answerInput.ActivateInputField();
            }
            if (submitButton != null) submitButton.interactable = true;
            if (hintButton != null) hintButton.interactable = true;
            if (skipButton != null) skipButton.interactable = true;
            if (continueButton != null) continueButton.gameObject.SetActive(false);
            if (statusText != null) statusText.text = string.Empty;
            RenderProfile(profile);
        }

        public void RenderProfile(PlayerProfileDto profile)
        {
            if (profile == null)
            {
                return;
            }
            if (profileText != null)
            {
                profileText.text = $"评分 {profile.rating:F0} · 成功率 {profile.solve_rate:P0} · " +
                                   $"连对 {profile.streak} · 已解 {profile.solved} 题";
            }
            if (rankText != null) rankText.text = profile.rank_label;
        }

        public void UpdateTimer(float seconds)
        {
            if (timerText == null)
            {
                return;
            }
            var minutes = Mathf.FloorToInt(seconds / 60f);
            var remainder = Mathf.FloorToInt(seconds % 60f);
            timerText.text = $"{minutes:00}:{remainder:00}";
            timerText.color = seconds > 600f ? new Color(0.95f, 0.45f, 0.35f) : Color.white;
        }

        public void ShowHint(HintResponseDto hint)
        {
            if (hintText == null || hint == null)
            {
                return;
            }
            hintText.text = $"提示 {hint.level}/3（本题累计扣分 {hint.total_penalty:P0}）\n{hint.text}";
            if (hintButton != null)
            {
                hintButton.interactable = hint.hints_used < hint.max_level;
            }
        }

        public void ShowResult(AttemptResultDto result)
        {
            if (result == null)
            {
                return;
            }
            if (feedbackPanel != null) feedbackPanel.SetActive(true);
            if (feedbackText != null) feedbackText.text = result.feedback;
            if (scoreText != null)
            {
                var delta = result.rating_delta >= 0 ? $"+{result.rating_delta:F1}" : $"{result.rating_delta:F1}";
                scoreText.text = $"本题得分 {result.score:F0} / 100 · 评分 {result.rating_after:F0} ({delta})";
            }
            if (submitButton != null) submitButton.interactable = false;

            if (result.correct)
            {
                if (hintButton != null) hintButton.interactable = false;
                if (skipButton != null) skipButton.interactable = false;
                if (continueButton != null) continueButton.gameObject.SetActive(true);
            }
            else
            {
                if (submitButton != null) submitButton.interactable = true;
                if (answerInput != null) answerInput.ActivateInputField();
            }
        }

        public void ShowSessionComplete(PlayerProfileDto profile)
        {
            if (sessionCompletePanel != null) sessionCompletePanel.SetActive(true);
            if (sessionSummaryText != null && profile != null)
            {
                sessionSummaryText.text = $"本局结束 · 当前评分 {profile.rating:F0}（{profile.rank_label}）\n" +
                                          $"连胜 {profile.best_streak} · 累计解题 {profile.solved}";
            }
            if (submitButton != null) submitButton.interactable = false;
            if (hintButton != null) hintButton.interactable = false;
            if (continueButton != null) continueButton.gameObject.SetActive(false);
        }

        public void ShowError(string message) => SetStatus(message, new Color(1f, 0.55f, 0.45f));

        public void ShowInfo(string message) => SetStatus(message, new Color(0.85f, 0.85f, 0.85f));

        public void SuggestHint()
        {
            ShowInfo("卡住了吗？一级提示只扣 20% 分数，却可能让你豁然开朗。");
            if (hintButton != null) hintButton.interactable = true;
        }

        public void SetBusy(bool busy, string message = null)
        {
            if (loadingPanel != null) loadingPanel.SetActive(busy);
            if (loadingText != null && !string.IsNullOrEmpty(message)) loadingText.text = message;
            if (submitButton != null) submitButton.interactable = !busy;
            if (hintButton != null) hintButton.interactable = !busy;
            if (skipButton != null) skipButton.interactable = !busy;
        }

        public string GetAnswer() => answerInput != null ? answerInput.text.Trim() : string.Empty;

        private void SetStatus(string message, Color color)
        {
            if (statusText == null)
            {
                return;
            }
            statusText.text = message;
            statusText.color = color;
        }
    }
}
