using System;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Run
{
    /// <summary>
    /// "This night is complete" modal shown before /complete: optional one-tap survey
    /// (easy/ok/hard, skippable), then the confirm button. Also displays retry errors.
    /// </summary>
    public class DayCompleteView : MonoBehaviour
    {
        /// <summary>Fired for the three real survey buttons only (easy/ok/hard).</summary>
        public Action<string> OnSurveyClicked;
        public Action<string> OnComplete;

        private Text _subtitleText;
        private Text _selectionText;
        private Text _errorText;
        private Button _completeButton;
        private Button _easyButton;
        private Button _okButton;
        private Button _hardButton;
        private Button _skipButton;
        private string _selectedSurvey;

        public string SelectedSurvey { get { return _selectedSurvey; } }

        public void Build()
        {
            var root = (RectTransform)transform;
            var overlay = RunUi.FullPanel("Overlay", root, RunUi.Overlay);
            overlay.raycastTarget = true;
            var card = RunUi.CardBox("Card", overlay.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(980f, 560f), RunUi.Card);

            RunUi.Label(card.transform, "Title", "本夜完成", 50, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 210f), new Vector2(860f, 70f));
            _subtitleText = RunUi.Label(card.transform, "Subtitle", "", 26, RunUi.Dim, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 140f), new Vector2(860f, 50f));
            RunUi.Label(card.transform, "SurveyPrompt", "这一夜感觉如何？（可不答）", 28, RunUi.Text,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 70f), new Vector2(860f, 50f));

            _easyButton = RunUi.Button(card.transform, "EasyButton", "简单", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(-250f, -6f), new Vector2(200f, 64f), RunUi.CardLight, 28,
                () => Select("easy", true));
            _okButton = RunUi.Button(card.transform, "OkButton", "适中", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -6f), new Vector2(200f, 64f), RunUi.CardLight, 28,
                () => Select("ok", true));
            _hardButton = RunUi.Button(card.transform, "HardButton", "困难", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(250f, -6f), new Vector2(200f, 64f), RunUi.CardLight, 28,
                () => Select("hard", true));

            _skipButton = RunUi.Button(card.transform, "SkipSurveyButton", "跳过问卷", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -86f), new Vector2(240f, 52f),
                new Color(0.24f, 0.26f, 0.32f), 24, () => Select(null, false));

            _selectionText = RunUi.Label(card.transform, "SelectionText", "未选择", 24, RunUi.Gold,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -136f), new Vector2(700f, 42f));

            _errorText = RunUi.Label(card.transform, "ErrorText", "", 24, new Color(1f, 0.60f, 0.52f),
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -180f), new Vector2(860f, 44f));

            _completeButton = RunUi.Button(card.transform, "CompleteButton", "完成本夜", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -232f), new Vector2(340f, 72f), RunUi.Primary, 30,
                () => FireComplete());

            Hide();
        }

        public void Show(string scriptTitle, string dayLabel)
        {
            _selectedSurvey = null;
            RefreshSelection();
            if (_subtitleText != null)
            {
                _subtitleText.text = string.IsNullOrEmpty(dayLabel)
                    ? (scriptTitle ?? "")
                    : dayLabel + (string.IsNullOrEmpty(scriptTitle) ? "" : " · " + scriptTitle);
            }
            SetBusy(false, "");
            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }
        }

        public void Hide()
        {
            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        public void Select(string survey, bool notify)
        {
            _selectedSurvey = survey;
            RefreshSelection();
            if (notify && !string.IsNullOrEmpty(survey) && OnSurveyClicked != null)
            {
                OnSurveyClicked(survey);
            }
        }

        public void SetBusy(bool busy, string error)
        {
            if (_completeButton != null)
            {
                _completeButton.interactable = !busy;
            }
            if (_errorText != null)
            {
                _errorText.text = error ?? "";
            }
        }

        public void SetError(string error)
        {
            if (_errorText != null)
            {
                _errorText.text = error ?? "";
            }
        }

        private void RefreshSelection()
        {
            if (_selectionText != null)
            {
                _selectionText.text = string.IsNullOrEmpty(_selectedSurvey)
                    ? "未选择（可跳过）"
                    : "已选择：" + SurveyLabel(_selectedSurvey);
            }
            SetColor(_easyButton, _selectedSurvey == "easy");
            SetColor(_okButton, _selectedSurvey == "ok");
            SetColor(_hardButton, _selectedSurvey == "hard");
        }

        private static void SetColor(Button button, bool selected)
        {
            if (button == null)
            {
                return;
            }
            var image = button.GetComponent<Image>();
            if (image != null)
            {
                image.color = selected ? new Color(0.55f, 0.42f, 0.18f, 1f) : RunUi.CardLight;
            }
        }

        private static string SurveyLabel(string value)
        {
            switch (value)
            {
                case "easy": return "简单";
                case "ok": return "适中";
                case "hard": return "困难";
                default: return value ?? "";
            }
        }

        private void FireComplete()
        {
            if (OnComplete != null)
            {
                OnComplete(_selectedSurvey);
            }
        }
    }
}
