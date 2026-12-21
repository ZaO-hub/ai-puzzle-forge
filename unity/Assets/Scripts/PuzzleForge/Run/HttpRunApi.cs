using System;
using System.Threading.Tasks;
using PuzzleForge.Core;
using UnityEngine;

namespace PuzzleForge.Run
{
    /// <summary>
    /// Real Run API client (M3). Reuses <see cref="PuzzleForgeClient"/> so the API key,
    /// retries, timeout and error envelope stay identical to the rest of the game.
    /// </summary>
    public class HttpRunApi : IRunApi
    {
        private readonly PuzzleForgeClient _client;

        public HttpRunApi(PuzzleForgeClient client)
        {
            if (client == null)
            {
                throw new ArgumentNullException("client");
            }
            _client = client;
        }

        public async Task<RunState> CreateRun(string playerId)
        {
            var text = await _client.PostRaw("/v1/runs", RunJson.CreateRunRequestJson(playerId));
            return Parse<RunState>(text, "/v1/runs");
        }

        public async Task<RunState> GetRun(string runId)
        {
            var path = "/v1/runs/" + Uri.EscapeDataString(runId);
            var text = await _client.GetRaw(path);
            return Parse<RunState>(text, path);
        }

        public async Task<DayPayload> GetDay(string runId, int day)
        {
            var path = "/v1/runs/" + Uri.EscapeDataString(runId) + "/days/" + day;
            var text = await _client.GetRaw(path);
            return Parse<DayPayload>(text, path);
        }

        public async Task<DayCompleteResponse> CompleteDay(string runId, int day, DayMetrics metrics, string survey)
        {
            var path = "/v1/runs/" + Uri.EscapeDataString(runId) + "/days/" + day + "/complete";
            var body = RunJson.CompleteRequestJson(metrics, survey);
            var text = await _client.PostRaw(path, body);
            return Parse<DayCompleteResponse>(text, path);
        }

        private static T Parse<T>(string text, string path)
        {
            try
            {
                return JsonUtility.FromJson<T>(text);
            }
            catch (Exception exception)
            {
                throw new PuzzleForgeException(200, "parse_error",
                    "failed to parse response for " + path + ": " + exception.Message);
            }
        }
    }
}
