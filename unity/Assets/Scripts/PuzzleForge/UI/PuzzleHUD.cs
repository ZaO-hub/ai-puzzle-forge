using System.Text;
using PuzzleForge.Core;
using PuzzleForge.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.UI
{
    /// <summary>
    /// uGUI presentation layer. It renders whatever the controller gives it and
    /// exposes the answer field. Buttons are bound at runtime (to
    /// <see cref="GameSessionController"/>) so the scene needs no serialized
    /// listeners; the layout is also normalised here so an older scene keeps
    /// working after code updates.
    /// </summary>
    public class PuzzleHUD : MonoBehaviour
    {
        [Header("Puzzle")]
        [SerializeField] private Text titleText;
        [SerializeField] private Text metaText;
        [SerializeField] private Text narrativeText;
        [SerializeField] private Text diagramText;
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

        [Header("Wiring")]
        [SerializeField] private GameSessionController controller;

        private bool _bound;
        private static readonly Vector2 Mid = new Vector2(0.5f, 0.5f);

        private void Awake()
        {
            SetupLayout();
            EnsureDiagramText();
            BindButtons();
        }

        // ------------------------------------------------------------- binding
        public void Bind(GameSessionController sessionController)
        {
            controller = sessionController;
            BindButtons();
        }

        private void BindButtons()
        {
            if (_bound)
            {
                return;
            }
            if (controller == null)
            {
                controller = FindObjectOfType<GameSessionController>();
            }
            if (controller == null)
            {
                return;
            }
            if (submitButton != null) submitButton.onClick.AddListener(controller.SubmitAnswer);
            if (hintButton != null) hintButton.onClick.AddListener(controller.RequestHint);
            if (skipButton != null) skipButton.onClick.AddListener(controller.SkipPuzzle);
            if (continueButton != null) continueButton.onClick.AddListener(controller.Continue);
            _bound = true;
        }

        // -------------------------------------------------------------- layout
        private void SetupLayout()
        {
            // Centred blocks (anchor 0.5,0.5)
            SetCentre(titleText, new Vector2(0f, 455f), new Vector2(1200f, 60f), 38);
            SetCentre(metaText, new Vector2(0f, 415f), new Vector2(900f, 36f), 22);
            SetCentre(narrativeText, new Vector2(0f, 340f), new Vector2(1240f, 130f), 22);
            SetCentre(cluesText, new Vector2(0f, 120f), new Vector2(1240f, 270f), 23);
            SetCentre(hintText, new Vector2(-330f, -165f), new Vector2(760f, 110f), 22);
            SetCentre(statusText, new Vector2(0f, 505f), new Vector2(1100f, 34f), 21);

            // Top-left profile (anchor + pivot top-left so text is never clipped)
            if (profileText != null)
            {
                DockTopLeft(profileText.rectTransform, new Vector2(28f, -24f), new Vector2(700f, 34f));
                profileText.fontSize = 20;
            }
            if (rankText != null)
            {
                DockTopLeft(rankText.rectTransform, new Vector2(28f, -60f), new Vector2(260f, 38f));
                rankText.fontSize = 26;
            }
            // Top-right progress / timer
            if (progressText != null)
            {
                DockTopRight(progressText.rectTransform, new Vector2(-28f, -24f), new Vector2(320f, 34f));
                progressText.fontSize = 22;
            }
            if (timerText != null)
            {
                DockTopRight(timerText.rectTransform, new Vector2(-28f, -64f), new Vector2(200f, 42f));
                timerText.fontSize = 30;
            }

            if (narrativeText != null)
            {
                narrativeText.horizontalOverflow = HorizontalWrapMode.Wrap;
                narrativeText.verticalOverflow = VerticalWrapMode.Overflow;
                narrativeText.lineSpacing = 1.1f;
            }
            if (cluesText != null)
            {
                cluesText.horizontalOverflow = HorizontalWrapMode.Wrap;
                cluesText.verticalOverflow = VerticalWrapMode.Overflow;
                cluesText.lineSpacing = 1.15f;
            }
            if (hintText != null)
            {
                hintText.horizontalOverflow = HorizontalWrapMode.Wrap;
                hintText.verticalOverflow = VerticalWrapMode.Overflow;
            }
        }

        private static void SetCentre(Text text, Vector2 position, Vector2 size, int fontSize)
        {
            if (text == null)
            {
                return;
            }
            var rt = text.rectTransform;
            rt.anchorMin = Mid;
            rt.anchorMax = Mid;
            rt.pivot = Mid;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            text.fontSize = fontSize;
        }

        private static void DockTopLeft(RectTransform rt, Vector2 position, Vector2 size)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
        }

        private static void DockTopRight(RectTransform rt, Vector2 position, Vector2 size)
        {
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
        }

        private void EnsureDiagramText()
        {
            if (diagramText != null || cluesText == null)
            {
                return;
            }
            var go = new GameObject("DiagramText", typeof(RectTransform));
            go.transform.SetParent(cluesText.transform.parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Mid;
            rt.anchorMax = Mid;
            rt.pivot = Mid;
            rt.anchoredPosition = new Vector2(0f, 205f);
            rt.sizeDelta = new Vector2(1000f, 150f);

            var text = go.AddComponent<Text>();
            text.font = MonoFont();
            text.fontSize = 22;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(0.68f, 0.88f, 1f, 1f);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            diagramText = text;
        }

        private static Font MonoFont()
        {
            var font = Font.CreateDynamicFontFromOSFont(
                new[] { "Consolas", "Courier New", "Menlo", "Courier", "monospace" }, 22);
            return font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        // -------------------------------------------------------------- render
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

            EnsureDiagramText();
            var hasDiagram = diagramText != null && !string.IsNullOrEmpty(puzzle.diagram);
            if (diagramText != null)
            {
                diagramText.gameObject.SetActive(hasDiagram);
                if (hasDiagram)
                {
                    diagramText.text = puzzle.diagram;
                    var lines = puzzle.diagram.Split('\n').Length;
                    diagramText.fontSize = lines <= 5 ? 24 : (lines <= 8 ? 20 : 17);
                }
            }
            if (hasDiagram)
            {
                SetCentre(cluesText, new Vector2(0f, 35f), new Vector2(1240f, 170f), 23);
                if (diagramText != null)
                {
                    diagramText.rectTransform.anchoredPosition = new Vector2(0f, 205f);
                    diagramText.rectTransform.sizeDelta = new Vector2(1000f, 150f);
                }
            }
            else
            {
                SetCentre(cluesText, new Vector2(0f, 120f), new Vector2(1240f, 270f), 23);
            }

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
            BindButtons();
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
