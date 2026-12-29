using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private sealed record Calculation(string Prompt, HashSet<string> Replies, int Depth, int Branches);

    private static partial class PositionTutor
    {
        public static Calculation Exercise(LessonSet set, int level, string? first)
        {
            var replies = set.Attempts.Where(a => a.Uci != first).ToArray();
            int branches = level == 4 && set.Attempts.Count > 1 ? 2 : 1;
            int depth = level switch { 2 => 1, 3 => 3, _ => 5 };
            // Strong players must be able to defend a quiet move or a sacrifice.
            // A forcing-move whitelist would exclude both before we saw their idea.
            if (level > 2)
            {
                string prefix = branches == 1 ? "" : first == null ? "Line 1 of 2. " :
                    $"Line 2 of 2. Instead of {set.Attempts.First(a => a.Uci == first).San}: ";
                return new($"{prefix}{set.Side} to move. Calculate {depth} plies against the toughest reply, or to the end.",
                    replies.Select(a => a.Uci).ToHashSet(), depth, branches);
            }
            var targets = replies.Where(a => a.San.EndsWith('#')).ToArray();
            string what = "deliver mate";
            if (targets.Length == 0 && replies[0].Ideas.Any(i => i.Title == "Answer the check"))
            {
                targets = replies.Where(a => a.Risk.Length == 0).ToArray();
                if (targets.Length == 0) targets = replies;
                what = "escape check and account for the next threat";
            }
            if (targets.Length == 0)
            {
                targets = replies.Where(a => a.San.EndsWith('+') && a.Risk.Length == 0).ToArray();
                what = "give check without an immediate material loss";
            }
            if (targets.Length == 0)
            {
                targets = replies.Where(a => a.San.Contains('x') && a.Risk.Length == 0).ToArray();
                what = "capture without losing material in the immediate exchange";
            }
            if (targets.Length == 0)
            {
                var goal = replies.Where(a => a.Risk.Length == 0).SelectMany(a => a.Ideas)
                    .MaxBy(i => i.Priority);
                targets = goal == null ? replies : replies.Where(a => a.Risk.Length == 0 &&
                    a.Ideas.Any(i => i.Title == goal.Title)).ToArray();
                what = goal == null ? "find a defensive resource" : goal.Title.ToLowerInvariant();
            }
            return new($"{set.Side}: {what}.", targets.Select(a => a.Uci).ToHashSet(), depth, branches);
        }

        public static (HistoryEntry[]? Line, string Message) Parse(LessonSet set, Calculation exercise, string input)
        {
            var board = ChessBoard.LoadFromFen(set.Fen, AutoEndgameRules.All);
            var tokens = System.Text.RegularExpressions.Regex.Replace(input, @"\b\d+\.+", " ")
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length > exercise.Depth) return (null, $"Enter at most {exercise.Depth} plies.");
            var line = new List<HistoryEntry> { new() { Fen = set.Fen } };
            string first = "";
            foreach (string token in tokens)
            {
                if (board.IsEndGame) return (null, $"The game ended after {line[^1].MoveText}.");
                string moveText = NormalizeMoveToken(token).TrimEnd('+', '#');
                var move = board.Moves(false, true).FirstOrDefault(m =>
                    FormatMoveText(m).TrimEnd('+', '#') == moveText ||
                    ToUciMove(m).Equals(moveText, StringComparison.OrdinalIgnoreCase));
                if (move == null) return (null, $"{token} is not a legal move here (ply {line.Count}). Use SAN or coordinates.");
                if (line.Count == 1)
                {
                    first = ToUciMove(move);
                    if (!exercise.Replies.Contains(first))
                        return (null, exercise.Depth > 1 ? "That repeats the first candidate. Try another first move."
                            : $"{FormatMoveText(move)} is legal but misses this target. {exercise.Prompt}");
                }
                line.Add(Advance(board, move));
            }
            int more = exercise.Depth - tokens.Length;
            if (tokens.Length == 0 || (!board.IsEndGame && more > 0))
                return (null, $"Continue the line for {more} more {(more == 1 ? "ply" : "plies")}.");
            return (line.ToArray(), first);
        }

        private static HistoryEntry Advance(ChessBoard board, Move move)
        {
            string san = FormatMoveText(move);
            board.Move(move);
            return new HistoryEntry { Fen = board.ToFen(), LastMoveFrom = move.OriginalPosition,
                LastMoveTo = move.NewPosition, MoveText = san };
        }
    }
}
