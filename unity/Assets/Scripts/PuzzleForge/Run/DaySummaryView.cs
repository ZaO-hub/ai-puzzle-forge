using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Run
{
    /// <summary>Daily settlement screen: score, five components, lives delta, survey echo.</summary>
    public class DaySummaryView : MonoBehaviour
    {
        public Action OnNext;
        public Action OnMenu;

        private Text _dayText;
        private Text _scoreText;
        private Text _componentsText;
        private Text _livesText;
        private Text _surveyText;
        private Button _nextButton;

        public void Build()
        {
            var root = (RectTransform)transform;
            var overlay = RunUi.FullPanel("Overlay", root, RunUi.Overlay);
            overlay.raycastTarget = true;
            var card = RunUi.CardBox("Card", overlay.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1040f, 680f), RunUi.Card);

            RunUi.Label(card.transform, "Title", "本夜结算", 48, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 266f), new Vector2(900f, 66f));
            _dayText = RunUi.Label(card.transform, "DayText", "", 28, RunUi.Dim, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 198f), new Vector2(900f, 46f));
            _scoreText = RunUi.Label(card.transform, "ScoreText", "", 76, RunUi.Gold, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 110f), new Vector2(900f, 96f));
            _componentsText = RunUi.Label(card.transform, "ComponentsText", "", 28, RunUi.Text,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 0f), new Vector2(920f, 120f));
            _livesText = RunUi.Label(card.transform, "LivesText", "", 30, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -100f), new Vector2(900f, 48f));
            _surveyText = RunUi.Label(card.transform, "SurveyText", "", 26, RunUi.Dim, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -150f), new Vector2(900f, 44f));

            _nextButton = RunUi.Button(card.transform, "NextButton", "进入下一夜", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -224f), new Vector2(400f, 72f), RunUi.Primary, 30,
                () => Fire(OnNext));
            RunUi.Button(card.transform, "MenuButton", "返回菜单", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -296f), new Vector2(260f, 52f),
                new Color(0.24f, 0.26f, 0.32f), 24, () => Fire(OnMenu));

            Hide();
        }

        public void Show(DayResult result, string nextLabel)
        {
            if (result == null)
            {
                return;
            }
            if (_dayText != null)
            {
                _dayText.text = "第 " + result.day + " 天 · 难度档 " + result.tier;
            }
            if (_scoreText != null)
            {
                _scoreText.text = result.score.ToString("0.0", CultureInfo.InvariantCulture) + " 分";
            }
            if (_componentsText != null)
            {
                var c = result.components ?? new DayComponents();
                _componentsText.text =
                    "完成度 " + Pct(c.completion) + "    速度 " + Pct(c.speed) +
                    "    提示 " + Pct(c.hint) + "\n" +
                    "失误 " + Pct(c.mistake) + "    调查 " + Pct(c.investigation);
            }
            if (_livesText != null)
            {
                var delta = result.lives_delta > 0 ? "+" + result.lives_delta : result.lives_delta.ToString();
                _livesText.text = "灯油 " + result.lives_before + " → " + result.lives_after +
                                  "（" + delta + "）";
            }
            if (_surveyText != null)
            {
                _surveyText.text = "问卷反馈：" + SurveyLabel(result.survey);
            }
            RunUi.SetButtonLabel(_nextButton, string.IsNullOrEmpty(nextLabel) ? "进入下一夜" : nextLabel);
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

        private static string Pct(float value)
        {
            return Mathf.RoundToInt(Mathf.Clamp01(value) * 100f) + "%";
        }

        private static string SurveyLabel(string survey)
        {
            switch (survey)
            {
                case "easy": return "简单";
                case "ok": return "适中";
                case "hard": return "困难";
                default: return "未作答";
            }
        }

        private static void Fire(Action action)
        {
            if (action != null)
            {
                action();
            }
        }
    }
}
