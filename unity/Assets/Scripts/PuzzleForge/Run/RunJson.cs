using System.Globalization;
using System.Text;

namespace PuzzleForge.Run
{
    /// <summary>
    /// Small JSON writer for the Run API / telemetry payloads. JsonUtility is used for
    /// responses, but request bodies need explicit null handling ("survey": null) and
    /// snake_case numbers, so they are built by hand.
    /// </summary>
    public static class RunJson
    {
        public static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }
            return value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\n", "\\n")
                .Replace("\r", "\\r")
                .Replace("\t", "\\t");
        }

        public static string Quote(string value)
        {
            return "\"" + Escape(value) + "\"";
        }

        public static string Num(float value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        public static string Num1(float value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        public static string Bool(bool value)
        {
            return value ? "true" : "false";
        }

        public static string MetricsJson(DayMetrics metrics)
        {
            var m = metrics ?? new DayMetrics();
            var sb = new StringBuilder(256);
            sb.Append('{');
            sb.Append("\"duration_seconds\":").Append(Num1(m.duration_seconds)).Append(',');
            sb.Append("\"puzzle_total\":").Append(m.puzzle_total).Append(',');
            sb.Append("\"puzzle_solved\":").Append(m.puzzle_solved).Append(',');
            sb.Append("\"hint_levels_used\":").Append(m.hint_levels_used).Append(',');
            sb.Append("\"wrong_attempts\":").Append(m.wrong_attempts).Append(',');
            sb.Append("\"item_interactions\":").Append(m.item_interactions).Append(',');
            sb.Append("\"investigations_total\":").Append(m.investigations_total).Append(',');
            sb.Append("\"investigations_done\":").Append(m.investigations_done).Append(',');
            sb.Append("\"abandoned\":").Append(Bool(m.abandoned));
            sb.Append('}');
            return sb.ToString();
        }

        public static string CompleteRequestJson(DayMetrics metrics, string survey)
        {
            var sb = new StringBuilder(320);
            sb.Append("{\"metrics\":").Append(MetricsJson(metrics));
            if (!string.IsNullOrEmpty(survey))
            {
                sb.Append(",\"survey\":").Append(Quote(survey));
            }
            sb.Append('}');
            return sb.ToString();
        }

        public static string CreateRunRequestJson(string playerId)
        {
            return "{\"player_id\":" + Quote(playerId) + "}";
        }
    }
}
