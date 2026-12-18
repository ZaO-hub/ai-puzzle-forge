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
    /// Gameplay state machine: one active session -> puzzle loop -> completion
    /// event. The server owns content, answers, ratings and hint accounting;
    /// this controller only renders state, measures time and reports results.
    ///
    /// Screen flow is owned by <see cref="GameManager"/>; this component is
    /// driven by it via <see cref="StartSessionAsync"/> / <see cref="StartDailyAsync"/>.
    /// </summary>
    public class GameSessionController : MonoBehaviour
    {
        [Header("Wiring")]
        [SerializeField] private PuzzleForgeClient client;
        [SerializeField] private TelemetryBuffer telemetry;
        [SerializeField] private PuzzleHUD hud;
        [SerializeField] private OfflineCache offlineCache;

        [Header("Debug")]
        [SerializeField] private string themeOverride = "";

        public SessionDto Session { get; private set; }
        public PuzzleDto CurrentPuzzle { get; private set; }
        public PlayerProfileDto Profile { get; private set; }
        public int HintsUsed { get; private set; }
        public bool IsPlaying { get; private set; }

        public event Action<SessionSummary> SessionCompleted;

        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private AttemptResultDto _lastResult;
        private float _shownAt;
        private bool _busy;
        private bool _hintSuggested;
        private int _solvedCount;
        private float _totalScore;
        private float _startRating = 1200f;

        private string PlayerId => client != null && client.Config != null
            ? client.Config.playerId
            : "player-local";

        private void Awake()
        {
            if (hud != null)
            {
                hud.Bind(this);
            }
        }

        private void OnDestroy()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        }

        private void Update()
        {
            if (!IsPlaying || CurrentPuzzle == null || _busy)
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

        // ------------------------------------------------------------- profile
        public void SetProfile(PlayerProfileDto profile)
        {
            Profile = profile;
            _startRating = profile != null ? profile.rating : 1200f;
            hud.RenderProfile(profile);
        }

        // -------------------------------------------------------------- session
        public async Task StartSessionAsync(string theme = null)
        {
            var effectiveTheme = !string.IsNullOrEmpty(theme)
                ? theme
                : (!string.IsNullOrEmpty(themeOverride) ? themeOverride : client.Config.defaultTheme);
            hud.SetBusy(true, "正在为你生成谜题…");
            try
            {
                var session = await client.StartSession(
                    PlayerId, effectiveTheme, client.Config.sessionSize, "story", _lifetime.Token);
                BeginSession(session);
            }
            finally
            {
                hud.SetBusy(false);
            }
        }

        public async Task StartDailyAsync(int size = 5)
        {
            hud.SetBusy(true, "正在生成今日挑战…");
            try
            {
                var session = await client.GetDaily(PlayerId, size, _lifetime.Token);
                BeginSession(session);
            }
            finally
            {
                hud.SetBusy(false);
            }
        }

        public void BeginSession(SessionDto session)
        {
            Session = session;
            _solvedCount = 0;
            _totalScore = 0f;
            IsPlaying = true;
            telemetry.Track("session_started", Session != null ? Session.id : null, null,
                Session != null
                    ? $"{{\"mode\":\"{TelemetryBuffer.JsonEscape(Session.mode)}\",\"size\":{Session.puzzle_ids.Length}}}"
                    : "{}");
            if (offlineCache != null)
            {
                offlineCache.SaveSession(Session);
            }
            if (Session != null && Session.puzzles != null && Session.puzzles.Length > 0)
            {
                ShowPuzzle(Session.puzzles[0]);
            }
            else
            {
                hud.ShowError("这一批谜题生成失败，请重试。");
            }
        }

        public void EndSession()
        {
            IsPlaying = false;
            _busy = false;
            hud.SetBusy(false);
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
                    _solvedCount += 1;
                    _totalScore += result.score;
                    Profile = await client.GetProfile(PlayerId, _lifetime.Token);
                    hud.RenderProfile(Profile);
                    if (offlineCache != null)
                    {
                        offlineCache.CompletePuzzle(CurrentPuzzle.id);
                    }
                }

                if (result.session_complete)
                {
                    var ratingVal = Profile != null ? Profile.rating : 0f;
                    var streakVal = Profile != null ? Profile.streak : 0;
                    telemetry.Track("session_completed", Session.id, null,
                        $"{{\"rating\":{ratingVal:F1},\"streak\":{streakVal}}}");
                    var summary = new SessionSummary
                    {
                        solved = _solvedCount,
                        total = Session.puzzle_ids != null ? Session.puzzle_ids.Length : 0,
                        total_score = _totalScore,
                        start_rating = _startRating,
                        end_rating = Profile != null ? Profile.rating : _startRating,
                        streak = Profile != null ? Profile.streak : 0
                    };
                    var handler = SessionCompleted;
                    if (handler != null)
                    {
                        handler(summary);
                    }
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
