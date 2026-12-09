using System;
using System.Threading;
using System.Threading.Tasks;
using PuzzleForge.Core;
using PuzzleForge.Telemetry;
using PuzzleForge.UI;
using UnityEngine;

namespace PuzzleForge.Runtime
{
    /// <summary>
    /// Gameplay state machine: bootstrap -> session -> puzzle loop -> summary.
    ///
    /// The server owns content, answers, ratings and hint accounting; this
    /// controller only renders state and measures time. Every transition also
    /// emits a telemetry event so the analytics dashboard sees the same funnel.
    /// </summary>
    public class GameSessionController : MonoBehaviour
    {
        [Header("Wiring")]
        [SerializeField] private PuzzleForgeClient client;
        [SerializeField] private TelemetryBuffer telemetry;
        [SerializeField] private PuzzleHUD hud;
        [SerializeField] private OfflineCache offlineCache;

        [Header("Debug")]
        [SerializeField] private bool autoStart = true;
        [SerializeField] private string themeOverride = "";

        public SessionDto Session { get; private set; }
        public PuzzleDto CurrentPuzzle { get; private set; }
        public PlayerProfileDto Profile { get; private set; }
        public int HintsUsed { get; private set; }

        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private AttemptResultDto _lastResult;
        private float _shownAt;
        private bool _busy;
        private bool _hintSuggested;

        private string PlayerId => client != null && client.Config != null
            ? client.Config.playerId
            : "player-local";

        private void Start()
        {
            if (autoStart)
            {
                _ = BootstrapAsync();
            }
        }

        private void OnDestroy()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        }

        private void Update()
        {
            if (CurrentPuzzle == null || _busy)
            {
                return;
            }
            var elapsed = Time.realtimeSinceStartup - _shownAt;
            hud.UpdateTimer(elapsed);
            if (!_hintSuggested && Profile != null &&
                DifficultyDirector.ShouldPromptHint(
                    Profile.rating, CurrentPuzzle.rating, elapsed, CurrentPuzzle.estimated_seconds, HintsUsed))
            {
                _hintSuggested = true;
                hud.SuggestHint();
            }
        }

        // ------------------------------------------------------------- bootstrap
        public async Task BootstrapAsync()
        {
            try
            {
                hud.SetBusy(true, "连接谜境工坊…");
                var health = await client.Health(_lifetime.Token);
                if (health.status != "ok")
                {
                    hud.ShowError("服务暂时不可用，已切换到离线模式。");
                }
                telemetry.Configure(PlayerId);
                Profile = await client.GetProfile(PlayerId, _lifetime.Token);
                hud.RenderProfile(Profile);
                await StartSessionAsync();
            }
            catch (OperationCanceledException)
            {
                // scene unloaded
            }
            catch (PuzzleForgeException exception)
            {
                HandleError(exception);
                var cached = offlineCache != null ? offlineCache.LoadSession() : null;
                if (cached != null && cached.puzzles != null && cached.puzzles.Length > 0)
                {
                    Session = cached;
                    hud.ShowInfo("当前为离线缓存关卡，成绩将在联网后同步。");
                    ShowPuzzle(cached.puzzles[0]);
                }
            }
            finally
            {
                hud.SetBusy(false);
            }
        }

        // --------------------------------------------------------------- session
        public async Task StartSessionAsync(string theme = null)
        {
            var effectiveTheme = !string.IsNullOrEmpty(theme)
                ? theme
                : (!string.IsNullOrEmpty(themeOverride) ? themeOverride : client.Config.defaultTheme);
            try
            {
                hud.SetBusy(true, "正在为你生成谜题…");
                Session = await client.StartSession(
                    PlayerId, effectiveTheme, client.Config.sessionSize, "story", _lifetime.Token);
                telemetry.Track("session_started", Session.id, null,
                    $"{{\"mode\":\"{TelemetryBuffer.JsonEscape(Session.mode)}\"," +
                    $"\"size\":{Session.puzzle_ids.Length}}}");
                if (offlineCache != null)
                {
                    offlineCache.SaveSession(Session);
                }
                if (Session.puzzles != null && Session.puzzles.Length > 0)
                {
                    ShowPuzzle(Session.puzzles[0]);
                }
                else
                {
                    hud.ShowError("这一批谜题生成失败，请重试。");
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (PuzzleForgeException exception)
            {
                HandleError(exception);
            }
            finally
            {
                hud.SetBusy(false);
            }
        }

        private void ShowPuzzle(PuzzleDto puzzle)
        {
            CurrentPuzzle = puzzle;
            HintsUsed = 0;
            _hintSuggested = false;
            _lastResult = null;
            _shownAt = Time.realtimeSinceStartup;

            var total = Session != null && Session.puzzle_ids != null ? Session.puzzle_ids.Length : 1;
            var index = Session != null && Session.puzzle_ids != null
                ? Mathf.Max(0, Array.IndexOf(Session.puzzle_ids, puzzle.id))
                : 0;
            hud.Render(puzzle, Profile, index, total);

            telemetry.Track("puzzle_viewed", Session.id, puzzle.id,
                $"{{\"difficulty\":{puzzle.difficulty},\"rating\":{puzzle.rating:F1}}}");
        }

        // ----------------------------------------------------------------- hints
        public async void RequestHint()
        {
            if (_busy || CurrentPuzzle == null || Session == null)
            {
                return;
            }
            _busy = true;
            hud.SetBusy(true, null);
            try
            {
                var hint = await client.RequestHint(Session.id, CurrentPuzzle.id, 0, _lifetime.Token);
                HintsUsed = hint.hints_used;
                hud.ShowHint(hint);
                telemetry.Track("hint_viewed", Session.id, CurrentPuzzle.id,
                    $"{{\"level\":{hint.level},\"penalty\":{hint.penalty:F2}}}");
            }
            catch (PuzzleForgeException exception) when (exception.StatusCode == 409)
            {
                hud.ShowInfo("这道题的提示已经全部解锁了。");
            }
            catch (OperationCanceledException)
            {
            }
            catch (PuzzleForgeException exception)
            {
                HandleError(exception);
            }
            finally
            {
                _busy = false;
                hud.SetBusy(false);
            }
        }

        // ----------------------------------------------------------------- answer
        public async void SubmitAnswer()
        {
            if (_busy || CurrentPuzzle == null || Session == null)
            {
                return;
            }
            var answer = hud.GetAnswer();
            if (string.IsNullOrWhiteSpace(answer))
            {
                hud.ShowInfo("先写下你的答案。");
                return;
            }

            _busy = true;
            hud.SetBusy(true, null);
            var elapsed = Time.realtimeSinceStartup - _shownAt;
            try
            {
                var result = await client.SubmitAnswer(
                    Session.id, CurrentPuzzle.id, answer, elapsed, HintsUsed, _lifetime.Token);
                _lastResult = result;
                hud.ShowResult(result);
                telemetry.TrackAnswer(Session.id, CurrentPuzzle.id, result.correct,
                    result.time_spent_seconds, result.hints_used);

                if (result.correct)
                {
                    Profile = await client.GetProfile(PlayerId, _lifetime.Token);
                    hud.RenderProfile(Profile);
                    if (offlineCache != null)
                    {
                        offlineCache.CompletePuzzle(CurrentPuzzle.id);
                    }
                }

                if (result.session_complete)
                {
                    telemetry.Track("session_completed", Session.id, null,
                        $"{{\"rating\":{Profile.rating:F1},\"streak\":{Profile.streak}}}");
                    hud.ShowSessionComplete(Profile);
                }
            }
            catch (PuzzleForgeException exception) when (exception.StatusCode == 409)
            {
                hud.ShowInfo("这道题已经完成，继续下一题吧。");
            }
            catch (OperationCanceledException)
            {
            }
            catch (PuzzleForgeException exception)
            {
                HandleError(exception);
                if (offlineCache != null)
                {
                    offlineCache.QueueAttempt(Session.id, CurrentPuzzle.id, answer, elapsed, HintsUsed);
                    hud.ShowInfo("网络中断，答案已缓存，联网后自动提交。");
                }
            }
            finally
            {
                _busy = false;
                hud.SetBusy(false);
            }
        }

        // -------------------------------------------------------------- controls
        public void Continue()
        {
            if (_lastResult == null)
            {
                return;
            }
            if (_lastResult.correct && _lastResult.next_puzzle != null)
            {
                ShowPuzzle(_lastResult.next_puzzle);
            }
            else if (_lastResult.session_complete)
            {
                _ = StartSessionAsync();
            }
        }

        public void SkipPuzzle()
        {
            if (CurrentPuzzle == null || Session == null)
            {
                return;
            }
            telemetry.Track("level_abandoned", Session.id, CurrentPuzzle.id,
                $"{{\"elapsed\":{Time.realtimeSinceStartup - _shownAt:F1},\"hints\":{HintsUsed}}}");
            var next = FindNextUnsolved();
            if (next != null)
            {
                ShowPuzzle(next);
            }
            else
            {
                _ = StartSessionAsync();
            }
        }

        private PuzzleDto FindNextUnsolved()
        {
            if (Session?.puzzles == null)
            {
                return null;
            }
            for (var index = Session.current_index; index < Session.puzzles.Length; index++)
            {
                if (Session.puzzles[index].id != CurrentPuzzle.id)
                {
                    return Session.puzzles[index];
                }
            }
            return null;
        }

        private void HandleError(PuzzleForgeException exception)
        {
            if (exception.IsAuthError)
            {
                hud.ShowError("API Key 无效或权限不足，请检查 ApiConfig。");
                return;
            }
            if (exception.IsRateLimited)
            {
                hud.ShowError("请求过于频繁，请稍后再试。");
                return;
            }
            hud.ShowError($"请求失败：{exception.Message}");
            Debug.LogWarning($"[PuzzleForge] {exception.Code} ({exception.StatusCode}): {exception.Message}");
        }
    }
}
