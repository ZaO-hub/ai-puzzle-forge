using System;
using System.Globalization;
using System.Text;
using PuzzleForge.Night;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Run
{
    /// <summary>Cycle summary shown after days 5/10/15: five day scores, average, pass, tier curve.</summary>
    public class CycleSummaryView : MonoBehaviour
    {
        public Action OnNext;
        public Action OnMenu;

        private Text _subtitleText;
        private readonly Text[] _dayLabels = new Text[5];
        private readonly Image[] _barFills = new Image[5];
        private readonly Text[] _dayScores = new Text[5];
        private Text _averageText;
        private Text _passText;
        private Text _tierText;
        private Text _summaryText;
        private Button _nextButton;

        public void Build()
        {
            var root = (RectTransform)transform;
            var overlay = RunUi.FullPanel("Overlay", root, RunUi.Overlay);
            overlay.raycastTarget = true;
            var card = RunUi.CardBox("Card", overlay.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1100f, 860f), RunUi.Card);

            RunUi.Label(card.transform, "Title", "周期总结", 48, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 370f), new Vector2(960f, 66f));
            _subtitleText = RunUi.Label(card.transform, "Subtitle", "", 28, RunUi.Dim, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 312f), new Vector2(960f, 46f));

            for (var i = 0; i < 5; i++)
            {
                var y = 240f - i * 60f;
                _dayLabels[i] = RunUi.Label(card.transform, "DayLabel" + i, "第 " + (i + 1) + " 天", 26,
                    RunUi.Text, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(-470f, y), new Vector2(120f, 40f));
                var barBg = RunUi.CardBox("BarBg" + i, card.transform, new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f), new Vector2(-180f, y), new Vector2(440f, 24f),
                    new Color(1f, 1f, 1f, 0.08f));
                var fillRt = SceneUi.Anchored("BarFill" + i, barBg.transform, new Vector2(0f, 0.5f),
                    new Vector2(0f, 0.5f), Vector2.zero, new Vector2(0f, 20f));
                _barFills[i] = SceneUi.AddImage(fillRt, RunUi.Green);
                _dayScores[i] = RunUi.Label(card.transform, "DayScore" + i, "0.0", 26, RunUi.Gold,
                    TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(120f, y), new Vector2(120f, 40f));
            }

            _averageText = RunUi.Label(card.transform, "AverageText", "", 34, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -78f), new Vector2(900f, 50f));
            _passText = RunUi.Label(card.transform, "PassText", "", 34, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -124f), new Vector2(900f, 48f));
            _tierText = RunUi.Label(card.transform, "TierCurveText", "", 28, RunUi.Dim, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -170f), new Vector2(980f, 44f));
            _summaryText = RunUi.Label(card.transform, "SummaryText", "", 26, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -224f), new Vector2(980f, 62f));

            _nextButton = RunUi.Button(card.transform, "ContinueButton", "进入下个周期", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -310f), new Vector2(400f, 72f), RunUi.Primary, 30,
                () => Fire(OnNext));
            RunUi.Button(card.transform, "MenuButton", "返回菜单", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -386f), new Vector2(260f, 50f),
                new Color(0.24f, 0.26f, 0.32f), 24, () => Fire(OnMenu));

            Hide();
        }

        public void Show(CycleResult cycle, string nextLabel)
        {
            if (cycle == null)
            {
                return;
            }
            if (_subtitleText != null)
            {
                _subtitleText.text = "第 " + cycle.cycle + " 周期 · 灯火验收";
            }
            for (var i = 0; i < 5; i++)
            {
                var score = cycle.scores != null && i < cycle.scores.Length ? cycle.scores[i] : 0f;
                if (_dayLabels[i] != null)
                {
                    _dayLabels[i].text = "第 " + (cycle.cycle * 5 - 5 + i + 1) + " 天";
                }
                if (_dayScores[i] != null)
                {
                    _dayScores[i].text = score.ToString("0.0", CultureInfo.InvariantCulture);
                    _dayScores[i].color = score >= cycle.threshold ? RunUi.Gold : RunUi.Dim;
                }
                if (_barFills[i] != null)
                {
                    var rt = _barFills[i].rectTransform;
                    rt.sizeDelta = new Vector2(440f * Mathf.Clamp01(score / 100f), 20f);
                    _barFills[i].color = score >= cycle.threshold ? RunUi.Green : RunUi.Warm;
                }
            }
            if (_averageText != null)
            {
                _averageText.text = "周期平均分 " + cycle.average.ToString("0.0", CultureInfo.InvariantCulture) +
                                    "（阈值 " + cycle.threshold.ToString("0", CultureInfo.InvariantCulture) + "）";
            }
            if (_passText != null)
            {
                _passText.text = cycle.passed ? "周期通过" : "周期未通过";
                _passText.color = cycle.passed ? new Color(0.55f, 0.88f, 0.62f) : new Color(1f, 0.60f, 0.52f);
            }
            if (_tierText != null)
            {
                var builder = new StringBuilder("难度曲线 ");
                var curve = cycle.tier_curve ?? new int[0];
                for (var i = 0; i < curve.Length; i++)
                {
                    builder.Append(i == 0 ? "Ⅰ" : " → " + Roman(curve[i]));
                }
                _tierText.text = builder.ToString();
            }
            if (_summaryText != null)
            {
                _summaryText.text = string.IsNullOrEmpty(cycle.summary_text)
                    ? (cycle.passed ? "灯火稳住了，继续守夜。" : "灯火没能撑过这个周期。")
                    : cycle.summary_text;
            }
            RunUi.SetButtonLabel(_nextButton, string.IsNullOrEmpty(nextLabel) ? "进入下个周期" : nextLabel);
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

        private static string Roman(int tier)
        {
            switch (tier)
            {
                case 1: return "Ⅰ";
                case 2: return "Ⅱ";
                case 3: return "Ⅲ";
                case 4: return "Ⅳ";
                case 5: return "Ⅴ";
                case 6: return "Ⅵ";
                default: return tier.ToString();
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
