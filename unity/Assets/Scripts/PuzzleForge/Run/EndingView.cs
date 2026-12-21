using System;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Run
{
    /// <summary>One of the four endings; rendered purely from the server response.</summary>
    public class EndingView : MonoBehaviour
    {
        public Action OnRestart;
        public Action OnMenu;

        private Text _idText;
        private Text _titleText;
        private Text _bodyText;
        private Text _cyclesText;
        private Text _errorText;
        private GameObject _busyRoot;
        private Text _busyText;

        public void Build()
        {
            var root = (RectTransform)transform;
            var bg = RunUi.FullPanel("Background", root, RunUi.Bg);
            bg.raycastTarget = true;
            var card = RunUi.CardBox("Card", bg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(1120f, 780f), RunUi.Card);

            _idText = RunUi.Label(card.transform, "EndingIdText", "", 24, RunUi.Dim, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 320f), new Vector2(900f, 40f));
            _titleText = RunUi.Label(card.transform, "TitleText", "", 84, RunUi.Gold, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 230f), new Vector2(960f, 110f), true);
            _bodyText = RunUi.Label(card.transform, "BodyText", "", 30, RunUi.Text, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(940f, 240f));
            _cyclesText = RunUi.Label(card.transform, "CyclesText", "", 26, RunUi.Dim, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -130f), new Vector2(900f, 44f));
            _errorText = RunUi.Label(card.transform, "ErrorText", "", 24, new Color(1f, 0.60f, 0.52f),
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -180f), new Vector2(940f, 44f));

            RunUi.Button(card.transform, "RestartButton", "重新开始", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -248f), new Vector2(380f, 72f), RunUi.Primary, 30,
                () => Fire(OnRestart));
            RunUi.Button(card.transform, "MenuButton", "返回菜单", new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(0f, -330f), new Vector2(260f, 54f),
                new Color(0.24f, 0.26f, 0.32f), 24, () => Fire(OnMenu));

            var busy = RunUi.FullPanel("BusyOverlay", bg.transform, new Color(0f, 0f, 0f, 0.6f));
            _busyRoot = busy.gameObject;
            _busyText = RunUi.Label(busy.transform, "BusyText", "处理中…", 32, RunUi.Text,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(900f, 60f));
            _busyRoot.SetActive(false);

            Hide();
        }

        public void Show(EndingInfo ending)
        {
            if (ending == null)
            {
                return;
            }
            if (_idText != null)
            {
                _idText.text = ending.ending_id ?? "";
            }
            if (_titleText != null)
            {
                _titleText.text = string.IsNullOrEmpty(ending.title)
                    ? MockRunApi.EndingTitle(ending.ending_id)
                    : ending.title;
            }
            if (_bodyText != null)
            {
                _bodyText.text = string.IsNullOrEmpty(ending.text) ? "灯火在雾中熄灭了。" : ending.text;
            }
            if (_cyclesText != null)
            {
                _cyclesText.text = "已通过周期：" + ending.cycles_passed + " · 终局于第 " + ending.day + " 天";
            }
            SetBusy(false);
            SetError("");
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

        public void SetBusy(bool busy)
        {
            if (_busyRoot != null && _busyRoot.activeSelf != busy)
            {
                _busyRoot.SetActive(busy);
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
