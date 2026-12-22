using System.Collections.Generic;

namespace PuzzleForge.Night
{
    /// <summary>One visited grid cell and the beam direction when it left the cell.</summary>
    public class MirrorBeamStep
    {
        public int row;
        public int col;
        public string dir;
    }

    /// <summary>
    /// Pure solver for the mirror_light mechanism. Mirrors are ordered exactly as
    /// they appear in MechanismParams.mirrors; each answer entry is "/" or "\".
    /// </summary>
    public static class MirrorLightSolver
    {
        private static readonly int[] DeltaRow = { 0, 1, 0, -1 };
        private static readonly int[] DeltaCol = { 1, 0, -1, 0 };
        private static readonly string[] DirectionNames = { "E", "S", "W", "N" };
        private static readonly int[] SlashMap = { 3, 2, 1, 0 };
        private static readonly int[] BackslashMap = { 1, 0, 3, 2 };

        public static bool Trace(MechanismParams p, string[] orientations, List<MirrorBeamStep> path)
        {
            if (path != null)
            {
                path.Clear();
            }
            if (p == null || p.cols <= 0 || p.rows <= 0 || p.start == null || p.target == null ||
                p.mirrors == null || orientations == null || orientations.Length != p.mirrors.Length)
            {
                return false;
            }

            var direction = DirectionIndex(p.start.dir);
            if (direction < 0)
            {
                return false;
            }

            var mirrorValues = new Dictionary<int, string>();
            for (var i = 0; i < p.mirrors.Length; i++)
            {
                var mirror = p.mirrors[i];
                if (mirror == null)
                {
                    return false;
                }
                var value = orientationAt(orientations, i);
                if (value == null)
                {
                    return false;
                }
                mirrorValues[CellKey(p.cols, mirror.row, mirror.col)] = value;
            }

            var row = p.start.row;
            var col = p.start.col;
            var seen = new HashSet<int>();
            while (row >= 0 && row < p.rows && col >= 0 && col < p.cols)
            {
                if (row == p.target.row && col == p.target.col)
                {
                    // Include the receiver cell in the visual path. The panel
                    // draws an incoming segment to its centre; tracing for
                    // correctness is unaffected because IsSolved passes no path.
                    if (path != null)
                    {
                        path.Add(new MirrorBeamStep { row = row, col = col, dir = DirectionNames[direction] });
                    }
                    return true;
                }

                var stateKey = (CellKey(p.cols, row, col) * 4) + direction;
                if (!seen.Add(stateKey))
                {
                    return false;
                }

                if (path != null)
                {
                    path.Add(new MirrorBeamStep { row = row, col = col, dir = DirectionNames[direction] });
                }

                string mirror;
                if (mirrorValues.TryGetValue(CellKey(p.cols, row, col), out mirror))
                {
                    direction = mirror == "/" ? SlashMap[direction] : BackslashMap[direction];
                }

                row += DeltaRow[direction];
                col += DeltaCol[direction];
            }
            return false;
        }

        public static bool IsSolved(MechanismParams p, string[] orientations)
        {
            return Trace(p, orientations, null);
        }

        /// <summary>Count orientations that reach the target, stopping at limit.</summary>
        public static int SolutionCount(MechanismParams p, int limit)
        {
            if (p == null || p.mirrors == null)
            {
                return 0;
            }
            var count = 0;
            var n = p.mirrors.Length;
            if (n <= 0 || n > 16)
            {
                return 0;
            }
            var combinations = 1 << n;
            for (var mask = 0; mask < combinations; mask++)
            {
                var answer = new string[n];
                for (var i = 0; i < n; i++)
                {
                    answer[i] = ((mask >> i) & 1) == 0 ? "/" : "\\";
                }
                if (Trace(p, answer, null))
                {
                    count++;
                    if (count >= limit)
                    {
                        return count;
                    }
                }
            }
            return count;
        }

        public static string OrientationAt(string[] orientations, int index)
        {
            return orientationAt(orientations, index);
        }

        public static string ArrowGlyph(string direction)
        {
            switch (direction)
            {
                case "E": return "→";
                case "S": return "↓";
                case "W": return "←";
                case "N": return "↑";
                default: return "";
            }
        }

        public static string ReflectDirection(string direction, string orientation)
        {
            var index = DirectionIndex(direction);
            if (index < 0 || (orientation != "/" && orientation != "\\"))
            {
                return direction;
            }
            var outgoing = orientation == "/" ? SlashMap[index] : BackslashMap[index];
            return DirectionNames[outgoing];
        }

        private static string orientationAt(string[] orientations, int index)
        {
            if (orientations == null || index < 0 || index >= orientations.Length)
            {
                return null;
            }
            var value = orientations[index];
            return value == "/" || value == "\\" ? value : null;
        }

        private static int DirectionIndex(string value)
        {
            for (var i = 0; i < DirectionNames.Length; i++)
            {
                if (DirectionNames[i] == value)
                {
                    return i;
                }
            }
            return -1;
        }

        private static int CellKey(int cols, int row, int col)
        {
            return (row * cols) + col;
        }
    }
}
