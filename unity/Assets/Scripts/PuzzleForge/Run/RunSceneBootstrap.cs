using System.Threading.Tasks;
using PuzzleForge.Core;
using PuzzleForge.Telemetry;
using UnityEngine;

namespace PuzzleForge.Run
{
    /// <summary>
    /// Entry point for Assets/Scenes/Run.unity. Wires the chosen IRunApi (Mock by
    /// default), telemetry buffer and RunController; creates Camera/EventSystem if the
    /// scene does not provide them.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class RunSceneBootstrap : MonoBehaviour
    {
        [Header("API")]
        [Tooltip("Mock mode runs the full 15-day loop from Resources/run_mock without a backend.")]
        [SerializeField] private bool useMock = true;
        [SerializeField] private string playerId = "player-local";
        [SerializeField] private ApiConfig apiConfig;

        [Header("Cheat")]
        [Tooltip("Show the 'skip this night' button on the Day HUD. The button completes the day with full metrics and advances without losing a life.")]
        [SerializeField] private bool cheatMode = false;

        [Header("Mock")]
        [Tooltip("Resources path of the mock config (without .json).")]
        [SerializeField] private string mockConfigResource = "run_mock/mock_config";
        [Tooltip("Optional override: auto | pass_all | force_end_1 | force_end_2 | force_end_3 | force_end_4")]
        [SerializeField] private string mockOutcome = "";

        public const string SmokeMockSessionKey = "PuzzleForge.RunSmoke.UseMock";

        public RunController Controller { get; private set; }
        public bool IsReady { get; private set; }
        public string LoadError { get; private set; }
        public bool UseMock
        {
            get { return useMock; }
            set { useMock = value; }
        }
        private bool EffectiveUseMock
        {
            get
            {
#if UNITY_EDITOR
                if (UnityEditor.SessionState.GetBool(SmokeMockSessionKey, false))
                {
                    return true;
                }
#endif
                return useMock;
            }
        }

        private bool _starting;

        private async void Start()
        {
            await InitializeAsync();
        }

        public async Task InitializeAsync()
        {
            if (IsReady || _starting)
            {
                return;
            }
            _starting = true;
            try
            {
                var resolvedPlayer = string.IsNullOrEmpty(playerId)
                    ? (apiConfig != null && !string.IsNullOrEmpty(apiConfig.playerId) ? apiConfig.playerId : "player-local")
                    : playerId;

                IRunApi api;
                TelemetryBuffer buffer = null;
                if (EffectiveUseMock)
                {
                    // Mock mode is fully local: silence any TelemetryBuffer object left
                    // in the scene so no stray network flush happens.
                    var strayBuffer = FindObjectOfType<TelemetryBuffer>();
                    if (strayBuffer != null)
                    {
                        strayBuffer.enabled = false;
                    }
                    api = new MockRunApi(mockConfigResource, mockOutcome);
                }
                else
                {
                    var client = FindObjectOfType<PuzzleForgeClient>();
                    if (client == null)
                    {
                        client = new GameObject("PuzzleForgeClient").AddComponent<PuzzleForgeClient>();
                    }
                    if (apiConfig != null)
                    {
                        client.SetConfig(apiConfig);
                    }
                    buffer = FindObjectOfType<TelemetryBuffer>();
                    if (buffer == null)
                    {
                        buffer = gameObject.AddComponent<TelemetryBuffer>();
                    }
                    buffer.BindClient(client);
                    buffer.Configure(resolvedPlayer);
                    api = new HttpRunApi(client);
                }

                Controller = gameObject.GetComponent<RunController>();
                if (Controller == null)
                {
                    Controller = gameObject.AddComponent<RunController>();
                }
                Controller.CheatMode = cheatMode;
                Controller.Initialize(api, buffer, resolvedPlayer);
                IsReady = true;
                await Controller.StartupAsync();
            }
            catch (System.Exception exception)
            {
                LoadError = exception.Message;
                Debug.LogError("[PuzzleForge] Run bootstrap failed: " + exception);
            }
            finally
            {
                _starting = false;
            }
        }
    }
}
