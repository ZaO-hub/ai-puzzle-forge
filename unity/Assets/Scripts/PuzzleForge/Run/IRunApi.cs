using System.Threading.Tasks;

namespace PuzzleForge.Run
{
    /// <summary>
    /// Run API used by <see cref="RunController"/>. Implemented by
    /// <see cref="HttpRunApi"/> (M3 backend) and <see cref="MockRunApi"/> (local JSON).
    /// Switching implementations is the only change needed to go from Mock to M3.
    /// </summary>
    public interface IRunApi
    {
        Task<RunState> CreateRun(string playerId);
        Task<RunState> GetRun(string runId);
        Task<DayPayload> GetDay(string runId, int day);
        Task<DayCompleteResponse> CompleteDay(string runId, int day, DayMetrics metrics, string survey);
    }
}
