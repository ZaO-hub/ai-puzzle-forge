namespace PuzzleForge.Runtime
{
    /// <summary>Client-side summary of a finished session, handed to the summary screen.</summary>
    public class SessionSummary
    {
        public int solved;
        public int total;
        public float total_score;
        public float start_rating;
        public float end_rating;
        public int streak;
    }
}
