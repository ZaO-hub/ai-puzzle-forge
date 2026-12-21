using System;
using PuzzleForge.Night;

namespace PuzzleForge.Run
{
    // M2 · Run loop DTOs.
    // Field names match the snake_case contract in docs/work-packages/00-shared-contracts.md §5.
    // All types are JsonUtility-friendly: public fields, no dictionaries, no polymorphism.

    [Serializable]
    public class RunState
    {
        public string run_id;
        public string player_id;
        public string status = "active";
        public string ending_id;
        public int day = 1;
        public int cycle = 1;
        public int lives = 3;
        public int tier = 1;
        public float skill_rating = 1200f;
        public float[] cycle_scores = new float[0];
        public int[] tier_curve = new int[0];
        public string created_at;
        public string updated_at;

        public bool IsActive { get { return status == "active"; } }
        public bool IsEnded { get { return status == "ended"; } }
    }

    [Serializable]
    public class DayPayload
    {
        public string run_id;
        public int day;
        public int cycle;
        public int tier;
        public SceneScript script;
        public bool already_completed;
    }

    [Serializable]
    public class DayMetrics
    {
        public float duration_seconds;
        public int puzzle_total;
        public int puzzle_solved;
        public int hint_levels_used;
        public int wrong_attempts;
        public int item_interactions;
        public int investigations_total;
        public int investigations_done;
        public bool abandoned;
    }

    [Serializable]
    public class DayComponents
    {
        public float completion;
        public float speed;
        public float hint;
        public float mistake;
        public float investigation;
    }

    [Serializable]
    public class DayResult
    {
        public int day;
        public float score;
        public DayComponents components;
        public int lives_before;
        public int lives_after;
        public int lives_delta;
        public int tier;
        public int next_tier;
        public string survey;
    }

    [Serializable]
    public class CycleResult
    {
        public int cycle;
        public float[] scores = new float[0];
        public float average;
        public float threshold = 60f;
        public bool passed;
        public int[] tier_curve = new int[0];
        public string summary_text;
    }

    [Serializable]
    public class EndingInfo
    {
        public string ending_id;
        public string title;
        public string text;
        public int cycles_passed;
        public int day;
    }

    [Serializable]
    public class NextDay
    {
        public int day;
        public int cycle;
    }

    [Serializable]
    public class DayCompleteResponse
    {
        public DayResult day_result;
        public CycleResult cycle;
        public EndingInfo ending;
        public NextDay next;
    }

    [Serializable]
    public class RunCreateRequest
    {
        public string player_id;
    }
}
