using System;
using PuzzleForge.Core;
using UnityEngine;
using UnityEngine.UI;

namespace PuzzleForge.Runtime
{
    /// <summary>
    /// Main menu: shows the player profile, lets the player cycle the theme and
    /// start a story or daily session. Wired to <see cref="GameManager"/> in the
    /// inspector (buttons call GameManager methods; theme cycle calls here).
    /// </summary>
    public class MainMenuScreen : MonoBehaviour
    {
        public static readonly string[] Themes =
        {
            "失落文明", "深海遗迹", "蒸汽朋克", "星际拓荒", "古墓探险", "赛博都市"
        };

        [Header("Player")]
        [SerializeField] private Text ratingText;
        [SerializeField] private Text rankText;
        [SerializeField] private Text streakText;

        [Header("Theme")]
        [SerializeField] private Text themeText;
        [SerializeField] private Button themeButton;

        [Header("Actions")]
        [SerializeField] private Button playButton;
        [SerializeField] private Button dailyButton;
        [SerializeField] private Button quitButton;

        [Header("Busy / Error")]
        [SerializeField] private GameObject busyOverlay;
        [SerializeField] private Text busyText;
        [SerializeField] private Text errorText;

        private int _themeIndex;

        /// <summary>Raised when the player presses a menu action. Wired at runtime
        /// in <see cref="Awake"/> so the scene needs no serialized listeners.</summary>
        public event Action PlayRequested;
        public event Action DailyRequested;
        public event Action QuitRequested;

        public string SelectedTheme => Themes[Mathf.Clamp(_themeIndex, 0, Themes.Length - 1)];

        private void Awake()
        {
            _themeIndex = 0;
            if (themeText != null)
            {
                themeText.text = "主题：" + SelectedTheme;
            }
            SetBusy(false, null);
            if (errorText != null)
            {
                errorText.text = "";
            }
            if (themeButton != null) themeButton.onClick.AddListener(CycleTheme);
            if (playButton != null) playButton.onClick.AddListener(() => Raise(PlayRequested));
            if (dailyButton != null) dailyButton.onClick.AddListener(() => Raise(DailyRequested));
            if (quitButton != null) quitButton.onClick.AddListener(() => Raise(QuitRequested));
        }

        private static void Raise(Action action)
        {
            if (action != null)
            {
                action();
            }
        }

        public void CycleTheme()
        {
            _themeIndex = (_themeIndex + 1) % Themes.Length;
            if (themeText != null)
            {
                themeText.text = "主题：" + SelectedTheme;
            }
        }

        public void Render(PlayerProfileDto profile)
        {
            if (profile == null)
            {
                return;
            }
            if (ratingText != null) ratingText.text = $"评分 {profile.rating:F0}";
            if (rankText != null) rankText.text = profile.rank_label;
            if (streakText != null) streakText.text = $"连胜 {profile.streak} · 已解 {profile.solved} 题";
        }

        public void ShowError(string message)
        {
            if (errorText != null)
            {
                errorText.text = message;
            }
            else
            {
                Debug.LogWarning(message);
            }
        }

        public void SetBusy(bool busy, string message)
        {
            if (busyOverlay != null)
            {
                busyOverlay.SetActive(busy);
            }
            if (busyText != null && message != null)
            {
                busyText.text = message;
            }
            if (playButton != null) playButton.interactable = !busy;
            if (dailyButton != null) dailyButton.interactable = !busy;
        }
    }
}
