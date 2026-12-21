using System;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Run
{
    /// <summary>Title screen: start a new run or continue the saved active run.</summary>
    public class RunMenuView : MonoBehaviour
    {
        public Action OnStart;
        public Action OnContinue;
        public Action OnQuit;

        private Text _infoText;
        private Text _errorText;
        private GameObject _busyRoot;
        private Text _busyText;
        private Button _continueButton;

        public void Build()
        {
            var root = (RectTransform)transform;
            var bg = RunUi.FullPanel("Background", root, RunUi.Bg);
            bg.raycastTarget = true;

            RunUi.Label(root, "Title", "雾港灯塔 · 无尽守夜", 68, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 250f), new Vector2(1400f, 96f), true);
            RunUi.Label(root, "Subtitle", "第 1–15 天 · 每 5 天一周期 · 灯油 3 格", 28, RunUi.Dim,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 172f), new Vector2(1200f, 48f));

            _infoText = RunUi.Label(root, "RunInfo", "尚无进行中的周目", 28, RunUi.Gold,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 80f), new Vector2(1100f, 56f));

            RunUi.Button(root, "StartButton", "开始守夜", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -60f), new Vector2(420f, 82f), RunUi.Primary, 32, () => Fire(OnStart));
            _continueButton = RunUi.Button(root, "ContinueButton", "继续守夜", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -170f), new Vector2(420f, 82f), RunUi.Green, 32,
                () => Fire(OnContinue));
            RunUi.Button(root, "QuitButton", "退出", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -270f), new Vector2(220f, 60f), new Color(0.24f, 0.26f, 0.32f), 26,
                () => Fire(OnQuit));

            _errorText = RunUi.Label(root, "ErrorText", "", 24, new Color(1f, 0.60f, 0.52f),
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -360f), new Vector2(1200f, 60f));

            var busy = RunUi.FullPanel("BusyOverlay", root, new Color(0f, 0f, 0f, 0.62f));
            _busyRoot = busy.gameObject;
            _busyText = RunUi.Label(busy.transform, "BusyText", "加载中…", 32, RunUi.Text,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(900f, 60f));
            _busyRoot.SetActive(false);

            _continueButton.gameObject.SetActive(false);
        }

        public void Show(string info, bool canContinue, string error = "")
        {
            if (_infoText != null)
            {
                _infoText.text = string.IsNullOrEmpty(info) ? "尚无进行中的周目" : info;
            }
            if (_continueButton != null)
            {
                _continueButton.gameObject.SetActive(canContinue);
            }
            if (_errorText != null)
            {
                _errorText.text = error ?? "";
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

        public void SetBusy(bool busy, string message)
        {
            if (_busyRoot == null)
            {
                return;
            }
            if (_busyRoot.activeSelf != busy)
            {
                _busyRoot.SetActive(busy);
            }
            if (busy && _busyText != null)
            {
                _busyText.text = string.IsNullOrEmpty(message) ? "加载中…" : message;
            }
        }

        public void SetError(string error)
        {
            if (_errorText != null)
            {
                _errorText.text = error ?? "";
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
