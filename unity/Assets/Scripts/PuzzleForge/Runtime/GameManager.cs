using System;
using System.Threading.Tasks;
using PuzzleForge.Core;
using UnityEngine;

namespace PuzzleForge.Runtime
{
    /// <summary>
    /// App-level coordinator: owns the three screens (menu / gameplay / summary)
    /// and drives <see cref="GameSessionController"/>. It is the only component
    /// that knows about screen transitions.
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        [Header("Wiring")]
        [SerializeField] private PuzzleForgeClient client;
        [SerializeField] private GameSessionController sessionController;
        [SerializeField] private MainMenuScreen menu;
        [SerializeField] private SummaryScreen summary;

        [Header("Screens")]
        [SerializeField] private GameObject menuRoot;
        [SerializeField] private GameObject gameplayRoot;
        [SerializeField] private GameObject summaryRoot;

        public PlayerProfileDto Profile { get; private set; }

        private string _lastTheme = "";
        private bool _daily = false;

        private string PlayerId => client != null && client.Config != null
            ? client.Config.playerId
            : "player-local";

        private void Awake()
        {
            Instance = this;
            if (sessionController != null)
            {
                sessionController.SessionCompleted += OnSessionCompleted;
            }
            if (menu != null)
            {
                menu.PlayRequested += PlayStory;
                menu.DailyRequested += PlayDaily;
                menu.QuitRequested += Quit;
            }
            if (summary != null)
            {
                summary.ReplayRequested += Replay;
                summary.MenuRequested += BackToMenu;
            }
            EnsureCamera();
            ShowMenu();
        }

        /// <summary>
        /// Guarantees a rendering camera exists. The generated scene starts from
        /// an empty scene (UI only), so a missing camera would show
        /// "No cameras rendering" in the Game view and leave the background black.
        /// </summary>
        private static void EnsureCamera()
        {
            if (Camera.main != null)
            {
                return;
            }
            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            var camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.07f, 0.09f, 0.13f, 1f);
            camera.orthographic = true;
            go.AddComponent<AudioListener>();
        }

        private async void Start()
        {
            try
            {
                Profile = await client.GetProfile(PlayerId);
                sessionController.SetProfile(Profile);
                menu.Render(Profile);
            }
            catch (PuzzleForgeException exception)
            {
                menu.ShowError(exception.IsAuthError
                    ? "API Key 无效，请先在 Assets/PuzzleForge/ApiConfig.asset 填写"
                    : $"无法连接服务：{exception.Message}");
            }
        }

        // -------------------------------------------------------------- actions
        public void PlayStory()
        {
            _daily = false;
            _lastTheme = menu != null ? menu.SelectedTheme : "";
            _ = RunSessionAsync(() => sessionController.StartSessionAsync(_lastTheme));
        }

        public void PlayDaily()
        {
            _daily = true;
            _lastTheme = "daily";
            _ = RunSessionAsync(() => sessionController.StartDailyAsync(client.Config.sessionSize));
        }

        public void BackToMenu()
        {
            sessionController.EndSession();
            ShowMenu();
            if (Profile != null)
            {
                menu.Render(Profile);
            }
        }

        public void Replay()
        {
            if (_daily)
            {
                PlayDaily();
            }
            else
            {
                PlayStory();
            }
        }

        public void Quit()
        {
            Application.Quit();
        }

        // -------------------------------------------------------------- screens
        private void OnSessionCompleted(SessionSummary result)
        {
            if (summary != null)
            {
                summary.Render(result, Profile);
            }
            ShowSummary();
            _ = RefreshProfileAsync();
        }

        private async Task RunSessionAsync(Func<Task> starter)
        {
            menu.SetBusy(true, "加载中…");
            try
            {
                await starter();
                ShowGameplay();
            }
            catch (PuzzleForgeException exception)
            {
                menu.ShowError(exception.IsAuthError
                    ? "API Key 无效，请先在 ApiConfig 填写"
                    : $"开局失败：{exception.Message}");
                ShowMenu();
            }
            catch (Exception exception)
            {
                menu.ShowError($"开局失败：{exception.Message}");
                ShowMenu();
            }
            finally
            {
                menu.SetBusy(false, null);
            }
        }

        private async Task RefreshProfileAsync()
        {
            try
            {
                Profile = await client.GetProfile(PlayerId);
                sessionController.SetProfile(Profile);
            }
            catch (PuzzleForgeException)
            {
                // profile refresh is best-effort
            }
        }

        private void ShowMenu()
        {
            SetActive(menuRoot, true);
            SetActive(gameplayRoot, false);
            SetActive(summaryRoot, false);
        }

        private void ShowGameplay()
        {
            SetActive(menuRoot, false);
            SetActive(gameplayRoot, true);
            SetActive(summaryRoot, false);
        }

        private void ShowSummary()
        {
            SetActive(menuRoot, false);
            SetActive(gameplayRoot, false);
            SetActive(summaryRoot, true);
        }

        private static void SetActive(GameObject go, bool active)
        {
            if (go != null)
            {
                go.SetActive(active);
            }
        }
    }
}
