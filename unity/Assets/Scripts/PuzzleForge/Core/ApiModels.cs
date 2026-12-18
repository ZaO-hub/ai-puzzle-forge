using System;

namespace PuzzleForge.Core
{
    // ------------------------------------------------------------------ puzzle
    [Serializable]
    public class HintDto
    {
        public int level;
        public string text;
        public float penalty;
        public bool spoiler;
    }

    [Serializable]
    public class PuzzleStatsDto
    {
        public int attempts;
        public int solves;
        public float solve_rate;
        public float avg_seconds;
        public float hint_rate;
        public float quality;
    }

    [Serializable]
    public class PuzzleDto
    {
        public string id;
        public string title;
        public string narrative;
        public string type;
        public int difficulty;
        public float rating;
        public string diagram;
        public string[] clues;
        public HintDto[] hints;
        public string[] tags;
        public string locale;
        public int estimated_seconds;
        public string source;
        public string model;
        public string created_at;
        public PuzzleStatsDto stats;
    }

    // ----------------------------------------------------------------- session
    [Serializable]
    public class SessionDto
    {
        public string id;
        public string player_id;
        public string mode;
        public string status;
        public int current_index;
        public string[] puzzle_ids;
        public PuzzleDto[] puzzles;
        public float target_rating;
        public string created_at;
        public string completed_at;
    }

    [Serializable]
    public class AttemptResultDto
    {
        public string attempt_id;
        public string puzzle_id;
        public bool correct;
        public string feedback;
        public float score;
        public int hints_used;
        public float time_spent_seconds;
        public float rating_before;
        public float rating_after;
        public float rating_delta;
        public int streak;
        public string explanation;
        public PuzzleDto next_puzzle;
        public bool session_complete;
    }

    [Serializable]
    public class HintResponseDto
    {
        public string puzzle_id;
        public int level;
        public string text;
        public float penalty;
        public float total_penalty;
        public int hints_used;
        public int max_level;
    }

    // ------------------------------------------------------------------ player
    [Serializable]
    public class PlayerProfileDto
    {
        public string player_id;
        public float rating;
        public float confidence;
        public int attempts;
        public int solved;
        public float solve_rate;
        public int streak;
        public int best_streak;
        public float avg_seconds;
        public string[] preferred_tags;
        public string rank_label;
        public string created_at;
        public string updated_at;
    }

    [Serializable]
    public class RecommendationDto
    {
        public string puzzle_id;
        public string title;
        public int difficulty;
        public float rating;
        public string reason;
        public float score;
    }

    [Serializable]
    public class RecommendationResponseDto
    {
        public string player_id;
        public float target_rating;
        public RecommendationDto[] items;
    }

    // ---------------------------------------------------------------- requests
    [Serializable]
    public class StartSessionRequest
    {
        public string player_id;
        public string mode = "story";
        public int size = 5;
        public string theme;
        public int difficulty_offset = 0;
    }

    [Serializable]
    public class AnswerSubmissionRequest
    {
        public string puzzle_id;
        public string answer;
        public float time_spent_seconds;
        public int hints_used;
    }

    [Serializable]
    public class HintRequest
    {
        public string puzzle_id;
    }

    [Serializable]
    public class TelemetryEventDto
    {
        public string name;
        public string player_id;
        public string session_id;
        public string puzzle_id;
        public string payload_json;
        public string client_ts;
    }

    [Serializable]
    public class TelemetryBatchRequest
    {
        public TelemetryEventDto[] events;
    }

    // ------------------------------------------------------------------ errors
    [Serializable]
    public class ApiErrorBody
    {
        public string code;
        public string message;
    }

    [Serializable]
    public class ApiErrorEnvelope
    {
        public ApiErrorBody error;
    }

    [Serializable]
    public class HealthDto
    {
        public string status;
        public string version;
        public string storage;
        public bool storage_ok;
        public string llm_mode;
    }
}
