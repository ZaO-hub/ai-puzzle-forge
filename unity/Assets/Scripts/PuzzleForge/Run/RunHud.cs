using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Run
{
    /// <summary>
    /// Top bar for the Day screen: day/cycle, lives, tier, hint/abandon/exit.
    /// Also owns the "abandon this night" confirmation modal.
    /// </summary>
    public class RunHud : MonoBehaviour
    {
        public Action OnHintClicked;
        public Action OnAbandonClicked;
        public Action OnExitClicked;
        public Action OnAbandonConfirmed;
        public Action OnAbandonCancelled;
        public Action OnCheatSkipClicked;

        private Text _titleText;
        private Text _livesText;
        private Text _tierText;
        private Text _hintText;
        private Button _hintButton;
        private Button _abandonButton;
        private Button _exitButton;
        private Button _cheatButton;
        private GameObject _confirmRoot;

        public bool IsConfirmOpen
        {
            get { return _confirmRoot != null && _confirmRoot.activeSelf; }
        }

        public void Build()
        {
            if (_titleText != null)
            {
                return;
            }

            var root = (RectTransform)transform;
            var top = RunUi.CardBox("TopBar", root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(1920f, 84f), new Color(0.05f, 0.075f, 0.12f, 0.92f));
            top.raycastTarget = false;

            _titleText = RunUi.Label(top.transform, "DayTitle", "", 28, RunUi.Text, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(32f, -20f), new Vector2(760f, 44f), true);
            _tierText = RunUi.Label(top.transform, "TierText", "", 24, RunUi.Dim, TextAnchor.MiddleRight,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-680f, -20f), new Vector2(200f, 44f));
            _livesText = RunUi.Label(top.transform, "LivesText", "", 26, RunUi.Gold, TextAnchor.MiddleRight,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-448f, -20f), new Vector2(240f, 44f));

            _hintButton = RunUi.Button(top.transform, "HintButton", "提示", new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-310f, -16f), new Vector2(120f, 50f), RunUi.Green, 24, () => Fire(OnHintClicked));
            _abandonButton = RunUi.Button(top.transform, "AbandonButton", "放弃本夜", new Vector2(1f, 1f),
                new Vector2(1f, 1f), new Vector2(-150f, -16f), new Vector2(156f, 50f), RunUi.Warm, 24,
                () => Fire(OnAbandonClicked));
            _exitButton = RunUi.Button(top.transform, "ExitButton", "退出", new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-24f, -16f), new Vector2(112f, 50f), new Color(0.24f, 0.26f, 0.32f), 24,
                () => Fire(OnExitClicked));
            _cheatButton = RunUi.Button(top.transform, "CheatSkipButton", "跳过本夜", new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(800f, -16f), new Vector2(170f, 50f),
                new Color(0.45f, 0.20f, 0.20f), 24, () => Fire(OnCheatSkipClicked));
            _cheatButton.gameObject.SetActive(false);

            _hintText = RunUi.Label(root, "HintText", "", 24, RunUi.Gold, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -100f), new Vector2(1400f, 52f), true);

            BuildConfirm(root);
            SetHint("");
        }

        private void BuildConfirm(RectTransform root)
        {
            var overlay = RunUi.FullPanel("AbandonConfirm", root, RunUi.Overlay);
            _confirmRoot = overlay.gameObject;
            var card = RunUi.CardBox("Card", overlay.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(780f, 360f), RunUi.Card);
            RunUi.Label(card.transform, "Title", "放弃本夜？", 40, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 96f), new Vector2(660f, 64f));
            RunUi.Label(card.transform, "Body", "放弃后本夜记 0 分，并消耗 1 格灯油。\n确认要放弃吗？", 26,
                RunUi.Dim, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 6f), new Vector2(680f, 96f));

            RunUi.Button(card.transform, "ConfirmAbandonButton", "确认放弃", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(-160f, -104f), new Vector2(260f, 64f), RunUi.Red, 28,
                () => Fire(OnAbandonConfirmed));
            RunUi.Button(card.transform, "CancelAbandonButton", "取消", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(160f, -104f), new Vector2(260f, 64f),
                new Color(0.24f, 0.26f, 0.32f), 28, () => Fire(OnAbandonCancelled));

            _confirmRoot.SetActive(false);
        }

        public void SetVisible(bool visible)
        {
            if (gameObject.activeSelf != visible)
            {
                gameObject.SetActive(visible);
            }
        }

        public void Refresh(RunState state)
        {
            if (state == null)
            {
                return;
            }
            if (_titleText != null)
            {
                _titleText.text = "第 " + state.day + " 天 · 第 " + state.cycle + " 周期";
            }
            if (_livesText != null)
            {
                var lives = Mathf.Clamp(state.lives, 0, 3);
                var builder = new StringBuilder();
                builder.Append("灯油 ");
                for (var i = 0; i < 3; i++)
                {
                    builder.Append(i < lives ? "●" : "○");
                    if (i < 2) builder.Append(' ');
                }
                _livesText.text = builder.ToString();
            }
            if (_tierText != null)
            {
                _tierText.text = "灯纹 " + state.tier;
            }
        }

        public void SetHint(string message)
        {
            if (_hintText == null)
            {
                return;
            }
            _hintText.text = string.IsNullOrEmpty(message) ? "" : message;
        }

        public void SetButtonsEnabled(bool enabled)
        {
            if (_hintButton != null) _hintButton.interactable = enabled;
            if (_abandonButton != null) _abandonButton.interactable = enabled;
            if (_exitButton != null) _exitButton.interactable = enabled;
            if (_cheatButton != null) _cheatButton.interactable = enabled;
        }

        public void SetCheatVisible(bool visible)
        {
            if (_cheatButton != null)
            {
                _cheatButton.gameObject.SetActive(visible);
            }
        }

        public void ShowAbandonConfirm()
        {
            if (_confirmRoot != null)
            {
                _confirmRoot.SetActive(true);
            }
        }

        public void HideAbandonConfirm()
        {
            if (_confirmRoot != null)
            {
                _confirmRoot.SetActive(false);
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
