using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using PuzzleForge.Night;
using PuzzleForge.Telemetry;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PuzzleForge.Run
{
    public enum RunScreen
    {
        Menu,
        Day,
        DaySummary,
        CycleSummary,
        Ending
    }

    /// <summary>
    /// M2 run loop state machine. Owns the M1 SceneRuntime + SceneView, the
    /// sortingOrder=10 HUD canvas, all summary/menu screens, telemetry and cache.
    /// </summary>
    public class RunController : MonoBehaviour
    {
        private const float SceneWidth = 1920f;
        private const float SceneHeight = 1080f;

        private IRunApi _api;
        private TelemetryBuffer _buffer;
        private RunTelemetry _telemetry;
        private string _playerId = "player-local";

        private Canvas _canvas;
        private RunHud _hud;
        private RunMenuView _menu;
        private DayCompleteView _dayComplete;
        private DaySummaryView _daySummary;
        private CycleSummaryView _cycleSummary;
        private EndingView _ending;

        private SceneRuntime _runtime;
        private SceneView _view;
        private bool _viewInitialized;

        private RunState _currentRun;
        private DayPayload _currentPayload;
        private DayCompleteResponse _lastResponse;

        private RunScreen _screen = RunScreen.Menu;
        private bool _initialized;
        private bool _offlineStartup;
        private bool _loadingDay;
        private bool _suppressStateCache;
        private bool _completionRequestInFlight;
        private bool _dayModalShown;
        private string _lastSurveyEmitted;
        private string _lastEndingKey = "";
        private int _daySession;

        public RunScreen Screen { get { return _screen; } }
        public RunState CurrentRun { get { return _currentRun; } }
        public DayPayload CurrentPayload { get { return _currentPayload; } }
        public DayCompleteResponse LastResponse { get { return _lastResponse; } }
        public SceneRuntime Runtime { get { return _runtime; } }
        public SceneView View { get { return _view; } }
        public RunTelemetry Telemetry { get { return _telemetry; } }
        public RunHud Hud { get { return _hud; } }
        public RunMenuView MenuView { get { return _menu; } }
        public DayCompleteView DayCompleteView { get { return _dayComplete; } }
        public DaySummaryView DaySummaryView { get { return _daySummary; } }
        public CycleSummaryView CycleSummaryView { get { return _cycleSummary; } }
        public EndingView EndingView { get { return _ending; } }
        public bool IsInitialized { get { return _initialized; } }
        public bool IsDayCompleteModalOpen
        {
            get { return _dayComplete != null && _dayComplete.gameObject.activeSelf; }
        }
        public bool IsCompletionInFlight { get { return _completionRequestInFlight; } }
        public bool CheatMode { get; set; }

        // ------------------------------------------------------------- lifecycle

        public void Initialize(IRunApi api, TelemetryBuffer buffer, string playerId)
        {
            if (_initialized)
            {
                return;
            }
            if (api == null)
            {
                throw new ArgumentNullException("api");
            }
            _api = api;
            _buffer = buffer;
            if (!string.IsNullOrEmpty(playerId))
            {
                _playerId = playerId;
            }

            EnsureInfrastructure();
            BuildUi();

            _runtime = new SceneRuntime();
            _runtime.OnEvent += OnRuntimeEvent;
            _runtime.OnStateChanged += OnRuntimeStateChanged;

            _telemetry = new RunTelemetry();
            _telemetry.Configure(_buffer, _playerId);

            _initialized = true;
            _screen = RunScreen.Menu;
            _hud.SetVisible(false);
            _menu.Hide();
            _dayComplete.Hide();
            _daySummary.Hide();
            _cycleSummary.Hide();
            _ending.Hide();
        }

        private void EnsureInfrastructure()
        {
            if (Camera.main == null)
            {
                var cameraGo = new GameObject("Main Camera");
                cameraGo.tag = "MainCamera";
                var camera = cameraGo.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = RunUi.Bg;
                camera.orthographic = true;
                cameraGo.AddComponent<AudioListener>();
            }
            if (FindObjectOfType<EventSystem>() == null)
            {
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            }
        }

        private void BuildUi()
        {
            var canvasGo = new GameObject("RunCanvas", typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 10;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(SceneWidth, SceneHeight);
            scaler.matchWidthOrHeight = 0.5f;

            _hud = CreateView<RunHud>("RunHud");
            _hud.Build();
            _hud.OnHintClicked = OnHintClicked;
            _hud.OnAbandonClicked = OnAbandonClicked;
            _hud.OnExitClicked = OnExitClicked;
            _hud.OnAbandonConfirmed = OnAbandonConfirmed;
            _hud.OnAbandonCancelled = OnAbandonCancelled;
            _hud.OnCheatSkipClicked = OnCheatSkipClicked;
            _hud.SetCheatVisible(CheatMode);

            _menu = CreateView<RunMenuView>("RunMenu");
            _menu.Build();
            _menu.OnStart = () => { var task = StartNewRunAsync(); };
            _menu.OnContinue = () => { var task = ContinueAsync(); };
            _menu.OnQuit = () => Application.Quit();

            _dayComplete = CreateView<DayCompleteView>("DayComplete");
            _dayComplete.Build();
            _dayComplete.OnSurveyClicked = OnSurveyClicked;
            _dayComplete.OnComplete = OnDayCompleteRequested;

            _daySummary = CreateView<DaySummaryView>("DaySummary");
            _daySummary.Build();
            _daySummary.OnNext = OnDaySummaryNext;
            _daySummary.OnMenu = ReturnToMenu;

            _cycleSummary = CreateView<CycleSummaryView>("CycleSummary");
            _cycleSummary.Build();
            _cycleSummary.OnNext = OnCycleNext;
            _cycleSummary.OnMenu = ReturnToMenu;

            _ending = CreateView<EndingView>("Ending");
            _ending.Build();
            _ending.OnRestart = () => { var task = StartNewRunAsync(); };
            _ending.OnMenu = ReturnToMenuFromEnding;
        }

        private T CreateView<T>(string name) where T : MonoBehaviour
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(_canvas.transform, false);
            SceneUi.Stretch((RectTransform)go.transform);
            return go.AddComponent<T>();
        }

        private void OnDestroy()
        {
            if (_runtime != null)
            {
                _runtime.OnEvent -= OnRuntimeEvent;
                _runtime.OnStateChanged -= OnRuntimeStateChanged;
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                SaveSnapshotToCache();
            }
        }

        private void OnApplicationQuit()
        {
            SaveSnapshotToCache();
        }

        // --------------------------------------------------------------- startup

        /// <summary>Called by RunSceneBootstrap after Initialize. Loads the saved run if any.</summary>
        public async Task StartupAsync()
        {
            if (!_initialized)
            {
                return;
            }
            ShowMenuBusy(true, "正在连接灯塔…");
            _offlineStartup = false;
            var runId = RunCache.LoadRunId();
            if (!string.IsNullOrEmpty(runId))
            {
                try
                {
                    _currentRun = await _api.GetRun(runId);
                    _telemetry.SetRunContext(_currentRun.run_id, _currentRun.day, _currentRun.cycle);
                    SaveRunStateToCache(_currentRun);
                }
                catch (Exception exception)
                {
                    var forge = exception as PuzzleForge.Core.PuzzleForgeException;
                    if (forge != null && forge.StatusCode == 404)
                    {
                        RunCache.ClearAll();
                        _currentRun = null;
                    }
                    else
                    {
                        var cached = RunCache.Load();
                        if (cached != null && cached.run_id == runId &&
                            !string.IsNullOrEmpty(cached.run_state_json))
                        {
                            try
                            {
                                _currentRun = JsonUtility.FromJson<RunState>(cached.run_state_json);
                                _offlineStartup = true;
                                if (_currentRun != null)
                                {
                                    _telemetry.SetRunContext(_currentRun.run_id, _currentRun.day, _currentRun.cycle);
                                }
                            }
                            catch (Exception)
                            {
                                _currentRun = null;
                            }
                        }
                        else
                        {
                            _currentRun = null;
                        }
                    }
                }
            }

            ShowMenuBusy(false, "");
            if (_currentRun != null && _currentRun.IsEnded)
            {
                ShowEnding(ResolveCachedEnding(), true);
                return;
            }
            ShowMenuState(_offlineStartup ? "离线模式：将使用本地缓存继续当前周目。" : "");
        }

        private void ShowMenuBusy(bool busy, string message)
        {
            if (_menu == null)
            {
                return;
            }
            if (busy)
            {
                _menu.SetBusy(true, message);
            }
            else
            {
                _menu.SetBusy(false, "");
            }
        }

        private void ShowMenuState(string error = "")
        {
            _screen = RunScreen.Menu;
            _dayComplete.Hide();
            _daySummary.Hide();
            _cycleSummary.Hide();
            _ending.Hide();
            if (_view != null)
            {
                _view.SetInputEnabled(false);
            }
            _hud.HideAbandonConfirm();
            _hud.SetVisible(false);
            var info = "尚无进行中的周目";
            var canContinue = false;
            if (_currentRun != null && _currentRun.IsActive)
            {
                info = "当前周目：第 " + _currentRun.day + " 天 · 第 " + _currentRun.cycle +
                       " 周期 · 灯油 " + _currentRun.lives + " · 灯纹 " + _currentRun.tier;
                canContinue = true;
                var cache = RunCache.Load();
                if (cache != null && cache.run_id == _currentRun.run_id && cache.has_pending_completion)
                {
                    info += "\n有一笔待补交的本夜结算，继续后将先尝试提交。";
                }
            }
            _menu.Show(info, canContinue, error);
        }

        // ------------------------------------------------------------ menu actions

        public async Task StartNewRunAsync()
        {
            if (!_initialized || (_screen != RunScreen.Menu && _screen != RunScreen.Ending))
            {
                return;
            }
            if (_completionRequestInFlight)
            {
                return;
            }
            var fromEnding = _screen == RunScreen.Ending;
            if (fromEnding)
            {
                _ending.SetBusy(true);
                _ending.SetError("");
            }
            else
            {
                _menu.SetBusy(true, "正在点亮第一盏灯…");
            }
            try
            {
                var run = await _api.CreateRun(_playerId);
                if (run == null || string.IsNullOrEmpty(run.run_id))
                {
                    throw new InvalidOperationException("empty run state");
                }
                _currentRun = run;
                _lastResponse = null;
                _lastEndingKey = "";
                _lastSurveyEmitted = null;
                _telemetry.SetRunContext(run.run_id);
                RunCache.Clear();
                RunCache.SaveRunId(run.run_id);
                SaveRunStateToCache(run);
                _telemetry.TrackRunStarted(run.run_id, _playerId);
                _menu.SetBusy(false, "");
                _ending.SetBusy(false);
                await BeginDayAsync();
            }
            catch (Exception exception)
            {
                _menu.SetBusy(false, "");
                _ending.SetBusy(false);
                if (fromEnding)
                {
                    _ending.SetError("创建周目失败：" + exception.Message);
                }
                else
                {
                    _menu.SetError("创建周目失败：" + exception.Message);
                }
            }
        }

        public async Task ContinueAsync()
        {
            if (!_initialized || _screen != RunScreen.Menu)
            {
                return;
            }
            if (_currentRun == null || _currentRun.IsEnded)
            {
                ShowMenuState("没有可继续的周目。");
                return;
            }
            _menu.SetBusy(true, "正在回到第 " + _currentRun.day + " 夜…");
            await BeginDayAsync();
            _menu.SetBusy(false, "");
        }

        // -------------------------------------------------------------- day flow

        public async Task BeginDayAsync()
        {
            if (_currentRun == null || !_currentRun.IsActive)
            {
                ShowMenuState("周目已结束。");
                return;
            }
            var session = ++_daySession;
            var runId = _currentRun.run_id;
            var day = _currentRun.day;
            _loadingDay = true;
            _suppressStateCache = true;
            _dayModalShown = false;
            _lastSurveyEmitted = null;
            _lastResponse = null;
            try
            {
                var oldCache = RunCache.Load();
                var sameDayCache = oldCache != null && oldCache.run_id == runId && oldCache.day == day;

                // 1) Offline pending settlement: retry /complete first (idempotent).
                if (sameDayCache && oldCache.has_pending_completion)
                {
                    var pendingMetrics = ParseMetrics(oldCache.pending_metrics_json);
                    var pendingSurvey = string.IsNullOrEmpty(oldCache.pending_survey) ? null : oldCache.pending_survey;
                    try
                    {
                        var pendingResponse = await _api.CompleteDay(runId, day, pendingMetrics, pendingSurvey);
                        if (session != _daySession)
                        {
                            return;
                        }
                        HandleCompleteResponse(pendingResponse, pendingMetrics, pendingSurvey);
                        return;
                    }
                    catch (Exception exception)
                    {
                        Debug.LogWarning("[PuzzleForge] Pending settlement retry failed: " + exception.Message);
                    }
                }

                // 2) Fetch the day payload; fall back to the cached day when offline.
                DayPayload payload = null;
                SceneState cachedSnapshot = null;
                var offline = false;
                try
                {
                    payload = await _api.GetDay(runId, day);
                    if (session != _daySession)
                    {
                        return;
                    }
                }
                catch (Exception exception)
                {
                    if (session != _daySession)
                    {
                        return;
                    }
                    if (sameDayCache &&
                        TryParsePayload(oldCache.payload_json, out payload) &&
                        payload != null && payload.script != null)
                    {
                        offline = true;
                        Debug.LogWarning("[PuzzleForge] Offline: using cached day payload (" + exception.Message + ")");
                    }
                    else
                    {
                        _loadingDay = false;
                        _suppressStateCache = false;
                        ShowMenuState("加载第 " + day + " 夜失败：" + exception.Message);
                        return;
                    }
                }

                if (payload == null || payload.script == null)
                {
                    _loadingDay = false;
                    _suppressStateCache = false;
                    ShowMenuState("第 " + day + " 夜的内容为空。");
                    return;
                }

                if (sameDayCache && !string.IsNullOrEmpty(oldCache.snapshot_json))
                {
                    TryParseSnapshot(oldCache.snapshot_json, out cachedSnapshot);
                }

                // 3) Prime telemetry + runtime/view. For a same-day resume, restore the
                //    metric counters as well as the SceneState; otherwise a completed
                //    snapshot would be submitted with empty metrics (score ~55).
                _currentPayload = payload;
                _telemetry.BeginDay(runId, payload.day, payload.cycle, payload.script, _runtime);
                if (sameDayCache && !string.IsNullOrEmpty(oldCache.telemetry_json))
                {
                    TryImportTelemetry(oldCache.telemetry_json);
                }

                if (!_viewInitialized)
                {
                    if (_view == null)
                    {
                        _view = gameObject.AddComponent<SceneView>();
                    }
                    _runtime.Load(payload.script);
                    _view.Initialize(_runtime, payload.script);
                    _viewInitialized = true;
                }
                else
                {
                    _runtime.Load(payload.script);
                }
                ApplyM1Settings();

                // 4) Cache the day payload (preserving pending completion, if any).
                var cache = sameDayCache ? oldCache : new RunCacheData();
                cache.run_id = runId;
                cache.day = payload.day;
                cache.cycle = payload.cycle;
                cache.tier = payload.tier;
                cache.payload_json = JsonUtility.ToJson(payload);
                cache.run_state_json = JsonUtility.ToJson(_currentRun);
                if (!sameDayCache)
                {
                    cache.snapshot_json = "";
                    cache.telemetry_json = "";
                    cache.has_pending_completion = false;
                    cache.pending_metrics_json = "";
                    cache.pending_survey = "";
                    cache.ending_json = "";
                }
                RunCache.Save(cache);

                // 5) Restore snapshot (online or offline) for same-day resume.
                if (cachedSnapshot != null)
                {
                    _runtime.Restore(cachedSnapshot);
                }

                _loadingDay = false;
                _suppressStateCache = false;

                _menu.Hide();
                _menu.SetBusy(false, "");
                HideOverlaysExceptDay();
                _screen = RunScreen.Day;
                _hud.SetVisible(true);
                _hud.Refresh(_currentRun);
                _hud.SetButtonsEnabled(true);
                _hud.SetHint(offline ? "离线模式：使用本地缓存的第 " + day + " 夜。" : "");
                if (_view != null)
                {
                    _view.SetInputEnabled(!_runtime.Completed);
                }
                _telemetry.TrackDayStarted(payload);

                if (_runtime.Completed)
                {
                    ShowDayCompleteModal();
                }
            }
            finally
            {
                if (session == _daySession)
                {
                    _loadingDay = false;
                    _suppressStateCache = false;
                }
            }
        }

        private void ApplyM1Settings()
        {
            if (_view == null)
            {
                return;
            }
            _view.SetBottomActionButtonsVisible(false);
            _view.SetNarrativeEndingEnabled(false);
        }

        private void HideOverlaysExceptDay()
        {
            _dayComplete.Hide();
            _daySummary.Hide();
            _cycleSummary.Hide();
            _ending.Hide();
            _hud.HideAbandonConfirm();
        }

        // ------------------------------------------------------------- M1 events

        private void OnRuntimeEvent(SceneEvent ev)
        {
            if (!_initialized || _currentPayload == null || _telemetry == null)
            {
                return;
            }
            if (_screen != RunScreen.Day)
            {
                return;
            }
            _telemetry.HandleSceneEvent(ev);
        }

        private void OnRuntimeStateChanged()
        {
            if (!_initialized || _suppressStateCache || _loadingDay)
            {
                return;
            }
            if (_screen != RunScreen.Day || _currentPayload == null)
            {
                return;
            }
            SaveSnapshotToCache();
            if (_runtime != null && _runtime.Completed && !_dayModalShown)
            {
                ShowDayCompleteModal();
            }
        }

        private void ShowDayCompleteModal()
        {
            if (_dayModalShown || _currentPayload == null)
            {
                return;
            }
            _dayModalShown = true;
            _completionRequestInFlight = false;
            if (_view != null)
            {
                _view.SetInputEnabled(false);
            }
            _hud.HideAbandonConfirm();
            _hud.SetVisible(false);
            var title = _currentPayload.script == null ? "" : _currentPayload.script.title;
            _dayComplete.Show(title, "第 " + _currentPayload.day + " 天");
            _hud.SetButtonsEnabled(true);
            SaveSnapshotToCache();
        }

        private void OnSurveyClicked(string value)
        {
            if (_screen != RunScreen.Day || !IsDayCompleteModalOpen || _telemetry == null)
            {
                return;
            }
            if (string.IsNullOrEmpty(value) || value == _lastSurveyEmitted)
            {
                return;
            }
            _lastSurveyEmitted = value;
            _telemetry.TrackSurveyAnswered(value);
        }

        // ------------------------------------------------------ completion flow

        private void OnDayCompleteRequested(string survey)
        {
            var metrics = _telemetry.BuildMetrics();
            var task = RequestCompletionAsync(metrics, survey, true);
        }

        /// <summary>
        /// Complete the current day. Public so tests (and alternative UIs) can use the
        /// same path as the complete button.
        /// </summary>
        public async Task<bool> CompleteCurrentDayAsync(DayMetrics metrics, string survey)
        {
            return await RequestCompletionAsync(metrics, survey, false);
        }

        private async Task<bool> RequestCompletionAsync(DayMetrics metrics, string survey, bool fromModal)
        {
            if (_currentRun == null || _currentPayload == null || _completionRequestInFlight)
            {
                return false;
            }
            var runId = _currentRun.run_id;
            var day = _currentPayload.day;
            _completionRequestInFlight = true;
            _hud.SetButtonsEnabled(false);
            if (fromModal)
            {
                _dayComplete.SetBusy(true, "");
            }
            try
            {
                // Survey buttons are click-only; the default (no click) is null.
                if (string.IsNullOrEmpty(survey))
                {
                    survey = null;
                }
                var response = await _api.CompleteDay(runId, day, metrics, survey);
                _completionRequestInFlight = false;
                HandleCompleteResponse(response, metrics, survey);
                return true;
            }
            catch (Exception exception)
            {
                _completionRequestInFlight = false;
                _hud.SetButtonsEnabled(true);
                SavePendingCompletion(metrics, survey);
                Debug.LogWarning("[PuzzleForge] /complete failed: " + exception.Message);
                if (fromModal)
                {
                    _dayComplete.SetBusy(false, "结算失败，请检查网络后重试：" + exception.Message);
                }
                else
                {
                    _hud.SetHint("结算失败，请稍后重试。");
                }
                return false;
            }
        }

        private void HandleCompleteResponse(DayCompleteResponse response, DayMetrics metrics, string survey)
        {
            if (response == null || response.day_result == null)
            {
                _completionRequestInFlight = false;
                if (_dayComplete.gameObject.activeSelf)
                {
                    _dayComplete.SetBusy(false, "结算响应无效，请重试。");
                }
                return;
            }

            _lastResponse = response;
            var result = response.day_result;
            if (_currentRun != null)
            {
                _currentRun.lives = result.lives_after;
                _currentRun.tier = result.next_tier;
                _currentRun.updated_at = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture);
                if (response.ending != null)
                {
                    _currentRun.status = "ended";
                    _currentRun.ending_id = response.ending.ending_id;
                    _currentRun.day = result.day;
                }
                else
                {
                    _currentRun.day = response.next != null ? response.next.day : result.day + 1;
                    _currentRun.cycle = response.next != null ? response.next.cycle : _currentRun.cycle;
                }
                if (response.cycle != null)
                {
                    _currentRun.cycle_scores = Append(_currentRun.cycle_scores, response.cycle.average);
                }
                _currentRun.tier_curve = Append(_currentRun.tier_curve, result.tier);
                SaveRunStateToCache(_currentRun);
            }

            ClearPendingInCache();
            if (response.ending != null)
            {
                SaveEndingToCache(response.ending);
            }
            if (_telemetry != null)
            {
                _telemetry.TrackDayCompleted(result, metrics == null ? 0f : metrics.duration_seconds);
            }

            _dayComplete.Hide();
            _dayComplete.SetBusy(false, "");
            _menu.Hide();
            _menu.SetBusy(false, "");
            _hud.SetVisible(false);
            _hud.HideAbandonConfirm();
            if (_view != null)
            {
                _view.SetInputEnabled(false);
            }
            _dayModalShown = true;
            _screen = RunScreen.DaySummary;
            _daySummary.Show(result, SummaryButtonLabel(response));
        }

        private static string SummaryButtonLabel(DayCompleteResponse response)
        {
            if (response == null)
            {
                return "进入下一夜";
            }
            if (response.ending != null)
            {
                return "查看结局";
            }
            if (response.cycle != null)
            {
                return "查看周期总结";
            }
            return "进入下一夜";
        }

        private void OnDaySummaryNext()
        {
            if (_lastResponse == null)
            {
                return;
            }
            if (_lastResponse.ending != null)
            {
                ShowEnding(_lastResponse.ending, false);
            }
            else if (_lastResponse.cycle != null)
            {
                ShowCycle(_lastResponse.cycle);
            }
            else
            {
                var task = AdvanceToNextDayAsync();
            }
        }

        public async Task AdvanceToNextDayAsync()
        {
            _daySummary.Hide();
            _cycleSummary.Hide();
            await BeginDayAsync();
        }

        private void ShowCycle(CycleResult cycle)
        {
            _daySummary.Hide();
            _ending.Hide();
            _screen = RunScreen.CycleSummary;
            var nextLabel = cycle.passed ? "进入下个周期" : "查看结局";
            _cycleSummary.Show(cycle, nextLabel);
            if (_telemetry != null)
            {
                _telemetry.TrackCycleSummaryViewed(cycle);
            }
        }

        private void OnCycleNext()
        {
            if (_lastResponse == null)
            {
                return;
            }
            if (_lastResponse.cycle != null && !_lastResponse.cycle.passed)
            {
                if (_lastResponse.ending != null)
                {
                    ShowEnding(_lastResponse.ending, false);
                }
                return;
            }
            var task = AdvanceToNextDayAsync();
        }

        // ---------------------------------------------------------------- ending

        private void ShowEnding(EndingInfo ending, bool fromStartup)
        {
            if (ending == null)
            {
                return;
            }
            _dayComplete.Hide();
            _daySummary.Hide();
            _cycleSummary.Hide();
            _hud.SetVisible(false);
            _hud.HideAbandonConfirm();
            if (_view != null)
            {
                _view.SetInputEnabled(false);
            }
            _menu.Hide();
            _screen = RunScreen.Ending;
            _ending.Show(ending);
            SaveEndingToCache(ending);
            var key = (ending.ending_id ?? "") + ":" + ending.day;
            if (_telemetry != null && key != _lastEndingKey)
            {
                _lastEndingKey = key;
                _telemetry.TrackEndingTriggered(ending);
            }
        }

        private EndingInfo ResolveCachedEnding()
        {
            var cache = RunCache.Load();
            if (cache != null && !string.IsNullOrEmpty(cache.ending_json))
            {
                try
                {
                    var cached = JsonUtility.FromJson<EndingInfo>(cache.ending_json);
                    if (cached != null && !string.IsNullOrEmpty(cached.ending_id))
                    {
                        return cached;
                    }
                }
                catch (Exception)
                {
                    // fall through to a minimal ending from RunState
                }
            }
            return new EndingInfo
            {
                ending_id = _currentRun == null ? null : _currentRun.ending_id,
                title = MockRunApi.EndingTitle(_currentRun == null ? null : _currentRun.ending_id),
                text = "",
                cycles_passed = 0,
                day = _currentRun == null ? 0 : _currentRun.day
            };
        }

        private void ReturnToMenu()
        {
            if (_currentRun != null && _currentRun.IsActive)
            {
                _lastResponse = null;
                ShowMenuState("");
            }
            else
            {
                ReturnToMenuFromEnding();
            }
        }

        private void ReturnToMenuFromEnding()
        {
            _currentRun = null;
            _currentPayload = null;
            _lastResponse = null;
            _lastEndingKey = "";
            _screen = RunScreen.Menu;
            _daySummary.Hide();
            _cycleSummary.Hide();
            _ending.Hide();
            _dayComplete.Hide();
            if (_view != null)
            {
                _view.SetInputEnabled(false);
            }
            RunCache.ClearAll();
            ShowMenuState("");
        }

        // ------------------------------------------------------------- HUD actions

        private void OnHintClicked()
        {
            if (_screen != RunScreen.Day || IsDayCompleteModalOpen || _runtime == null ||
                !_runtime.Loaded || _hud.IsConfirmOpen)
            {
                return;
            }
            var hint = _runtime.RequestHint();
            if (hint == null)
            {
                _hud.SetHint(_runtime.HintsTotal == 0 ? "这个场景没有提示。" : "提示已经全部给过了。");
                return;
            }
            _hud.SetHint("提示：" + hint);
        }

        private void OnAbandonClicked()
        {
            if (_screen != RunScreen.Day || IsDayCompleteModalOpen || _completionRequestInFlight ||
                _hud.IsConfirmOpen)
            {
                return;
            }
            _hud.ShowAbandonConfirm();
            if (_view != null)
            {
                _view.SetInputEnabled(false);
            }
        }

        private void OnAbandonCancelled()
        {
            _hud.HideAbandonConfirm();
            if (_screen == RunScreen.Day && !IsDayCompleteModalOpen && _runtime != null && !_runtime.Completed)
            {
                if (_view != null)
                {
                    _view.SetInputEnabled(true);
                }
            }
        }

        private void OnAbandonConfirmed()
        {
            _hud.HideAbandonConfirm();
            if (_screen != RunScreen.Day || _completionRequestInFlight)
            {
                return;
            }
            _hud.SetButtonsEnabled(false);
            _hud.SetHint("正在放弃本夜…");
            var metrics = _telemetry.BuildAbandonedMetrics();
            var task = RequestCompletionAsync(metrics, null, false);
        }

        private void OnCheatSkipClicked()
        {
            if (!CheatMode || _screen != RunScreen.Day || IsDayCompleteModalOpen ||
                _completionRequestInFlight || _hud.IsConfirmOpen || _currentPayload == null ||
                _currentRun == null)
            {
                return;
            }
            var task = CheatSkipAsync();
        }

        private async Task CheatSkipAsync()
        {
            var script = _currentPayload == null ? null : _currentPayload.script;
            var mechanisms = script == null || script.mechanisms == null ? 0 : script.mechanisms.Length;
            var puzzleTotal = Mathf.Max(1, mechanisms);
            var metrics = new DayMetrics
            {
                duration_seconds = script != null && script.estimated_seconds > 0
                    ? script.estimated_seconds
                    : 1f,
                puzzle_total = puzzleTotal,
                puzzle_solved = puzzleTotal,
                hint_levels_used = 0,
                wrong_attempts = 0,
                item_interactions = 0,
                investigations_total = 0,
                investigations_done = 0,
                abandoned = false
            };
            _hud.SetHint("作弊模式：跳过本夜…");
            var ok = await CompleteCurrentDayAsync(metrics, null);
            if (!ok || _lastResponse == null || _lastResponse.ending != null)
            {
                return;
            }
            // Jump straight past the day/cycle summary into the next night.
            await AdvanceToNextDayAsync();
        }

        private void OnExitClicked()
        {
            if (_screen != RunScreen.Day)
            {
                return;
            }
            _hud.SetHint("进行中的夜晚需先放弃本夜，才能返回菜单。");
        }

        // ---------------------------------------------------------------- caching

        private void SaveSnapshotToCache()
        {
            if (_currentRun == null || _currentPayload == null || _runtime == null || !_runtime.Loaded)
            {
                return;
            }
            var cache = RunCache.Load();
            if (cache == null || cache.run_id != _currentRun.run_id || cache.day != _currentPayload.day)
            {
                cache = new RunCacheData
                {
                    run_id = _currentRun.run_id,
                    day = _currentPayload.day,
                    cycle = _currentPayload.cycle,
                    tier = _currentPayload.tier,
                    payload_json = JsonUtility.ToJson(_currentPayload),
                    snapshot_json = "",
                    telemetry_json = "",
                    has_pending_completion = false,
                    pending_metrics_json = "",
                    pending_survey = "",
                    ending_json = ""
                };
            }
            cache.snapshot_json = JsonUtility.ToJson(_runtime.Snapshot());
            cache.telemetry_json = _telemetry == null ? "" : JsonUtility.ToJson(_telemetry.ExportState());
            cache.run_state_json = JsonUtility.ToJson(_currentRun);
            RunCache.Save(cache);
        }

        private void SaveRunStateToCache(RunState run)
        {
            if (run == null)
            {
                return;
            }
            var cache = RunCache.Load();
            if (cache == null || cache.run_id != run.run_id)
            {
                cache = new RunCacheData { run_id = run.run_id };
            }
            cache.run_state_json = JsonUtility.ToJson(run);
            RunCache.Save(cache);
        }

        private void SavePendingCompletion(DayMetrics metrics, string survey)
        {
            if (_currentRun == null || _currentPayload == null)
            {
                return;
            }
            var cache = RunCache.Load();
            if (cache == null || cache.run_id != _currentRun.run_id || cache.day != _currentPayload.day)
            {
                cache = new RunCacheData
                {
                    run_id = _currentRun.run_id,
                    day = _currentPayload.day,
                    cycle = _currentPayload.cycle,
                    tier = _currentPayload.tier,
                    payload_json = JsonUtility.ToJson(_currentPayload),
                    snapshot_json = _runtime == null ? "" : JsonUtility.ToJson(_runtime.Snapshot()),
                    telemetry_json = "",
                    ending_json = ""
                };
            }
            cache.has_pending_completion = true;
            cache.pending_metrics_json = JsonUtility.ToJson(metrics ?? new DayMetrics());
            cache.pending_survey = survey ?? "";
            cache.telemetry_json = _telemetry == null ? "" : JsonUtility.ToJson(_telemetry.ExportState());
            cache.run_state_json = JsonUtility.ToJson(_currentRun);
            RunCache.Save(cache);
        }

        private void ClearPendingInCache()
        {
            if (_currentRun == null)
            {
                return;
            }
            var cache = RunCache.Load();
            if (cache == null || cache.run_id != _currentRun.run_id)
            {
                return;
            }
            cache.has_pending_completion = false;
            cache.pending_metrics_json = "";
            cache.pending_survey = "";
            RunCache.Save(cache);
        }

        private void SaveEndingToCache(EndingInfo ending)
        {
            if (ending == null || _currentRun == null)
            {
                return;
            }
            var cache = RunCache.Load();
            if (cache == null || cache.run_id != _currentRun.run_id)
            {
                cache = new RunCacheData { run_id = _currentRun.run_id };
            }
            cache.ending_json = JsonUtility.ToJson(ending);
            cache.run_state_json = JsonUtility.ToJson(_currentRun);
            RunCache.Save(cache);
        }

        private static DayMetrics ParseMetrics(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return new DayMetrics();
            }
            try
            {
                return JsonUtility.FromJson<DayMetrics>(json) ?? new DayMetrics();
            }
            catch (Exception)
            {
                return new DayMetrics();
            }
        }

        private static bool TryParsePayload(string json, out DayPayload payload)
        {
            payload = null;
            if (string.IsNullOrEmpty(json))
            {
                return false;
            }
            try
            {
                payload = JsonUtility.FromJson<DayPayload>(json);
                return payload != null && payload.script != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void TryParseSnapshot(string json, out SceneState snapshot)
        {
            snapshot = null;
            if (string.IsNullOrEmpty(json))
            {
                return;
            }
            try
            {
                snapshot = JsonUtility.FromJson<SceneState>(json);
            }
            catch (Exception)
            {
                snapshot = null;
            }
        }

        private void TryImportTelemetry(string json)
        {
            if (_telemetry == null || string.IsNullOrEmpty(json))
            {
                return;
            }
            try
            {
                var state = JsonUtility.FromJson<RunTelemetryState>(json);
                if (state != null)
                {
                    _telemetry.ImportState(state);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PuzzleForge] Could not restore day telemetry counters: " + exception.Message);
            }
        }

        private static float[] Append(float[] source, float value)
        {
            var list = new float[(source == null ? 0 : source.Length) + 1];
            if (source != null && source.Length > 0)
            {
                Array.Copy(source, list, source.Length);
            }
            list[list.Length - 1] = value;
            return list;
        }

        private static int[] Append(int[] source, int value)
        {
            var list = new int[(source == null ? 0 : source.Length) + 1];
            if (source != null && source.Length > 0)
            {
                Array.Copy(source, list, source.Length);
            }
            list[list.Length - 1] = value;
            return list;
        }
    }
}
