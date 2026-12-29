using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal static string ExplainError(GameAnalysisMoveResult m, string fallback)
    {
        if (!m.IsKeyMoment || m.ReplyLine.Length == 0 || m.BestMove is "" or "-") return fallback;
        var board = ChessBoard.LoadFromFen(m.FenBefore);
        var best = ResolveMoveTokenForBoard(board, m.BestMove);
        var actual = ChessBoard.LoadFromFen(m.FenAfter);
        if (best == null || actual.IsEndGame) return fallback;
        var reply = ResolveMoveTokenForBoard(actual, m.ReplyLine[0]);
        if (reply == null) return fallback;
        board.Move(best);
        string why = PositionTutor.ContrastReply(board, best, reply);
        if (m.MateAfterForMover < 0 && m.MateIn == null)
            return fallback + $" {m.BestMove} avoids that forced mate at this depth.";
        if (m.MateIn > 0) return $"The game move misses a forced mate. Start with {m.BestMove}. " + why;
        return $"{m.MoveText} gives {PositionTutor.PlayerName(actual)} {FormatMoveText(reply)}. {why}";
    }

    private static partial class PositionTutor
    {
        public static string PlayerName(ChessBoard b) => SideName(b);

        public static string ContrastReply(ChessBoard board, Move best, Move reply)
        {
            string san = FormatMoveText(best);
            string response = FormatMoveText(reply).TrimEnd('+', '#');
            if (best.IsMate) return $"{san} ends the game immediately.";
            if (board.IsEndGame) return $"{san} ends the game.";
            var alternative = board.Moves(false, true).FirstOrDefault(m => ToUciMove(m) == ToUciMove(reply));
            if (alternative == null) return $"After {san}, the same reply from {PositionToSquare(reply.OriginalPosition)} is no longer legal.";
            if (reply.IsMate || reply.IsCheck || FormatMoveText(reply).EndsWith('#'))
            {
                string otherReply = FormatMoveText(alternative);
                if (!alternative.IsCheck && !alternative.IsMate && !otherReply.EndsWith('+') && !otherReply.EndsWith('#'))
                    return $"After {san}, {otherReply} no longer gives check.";
                if ((reply.IsMate || FormatMoveText(reply).EndsWith('#')) && !alternative.IsMate && !otherReply.EndsWith('#'))
                {
                    board.Move(alternative);
                    var blocks = board.Moves(false, true).Where(m => !FormatMoveText(m).StartsWith('K'))
                        .Select(FormatMoveText).Take(2).ToArray();
                    if (blocks.Length > 0)
                        return $"After {san}, {otherReply} is only check. {string.Join(" or ", blocks)} answers it.";
                    return $"After {san}, {otherReply} is only check. The king has an escape square.";
                }
            }
            if (best.IsCheck) return $"{san} gives check first. Which replies still protect the king?";
            if (Sees(board,best.NewPosition,reply.OriginalPosition))
                return $"{san} attacks the {Name(At(board,reply.OriginalPosition))} on {PositionToSquare(reply.OriginalPosition)} first.";
            if (Sees(board,best.NewPosition,reply.NewPosition))
                return $"{san} puts the {Name(At(board,best.NewPosition))} in control of {PositionToSquare(reply.NewPosition)}. Recalculate {response} with that defender in place.";
            if (FormatMoveText(best).Contains('x'))
                return $"{san} takes material first. Compare what is left if the same piece replies.";
            return $"That reply is also legal after {san}. Compare the two continuations before choosing.";
        }

        // Work from replayed positions, not just SAN. An engine line illustrates
        // one branch; neither a threat nor a reply is necessarily forced.
        public static string PlanStory(HistoryEntry[] line)
        {
            if (line.Length < 3) return "";
            var start = ChessBoard.LoadFromFen(line[0].Fen);
            var first = ChessBoard.LoadFromFen(line[1].Fen);
            var second = ChessBoard.LoadFromFen(line[2].Fen);
            var a = ResolveMoveTokenForBoard(start, line[1].MoveText);
            var b = ResolveMoveTokenForBoard(first, line[2].MoveText);
            if (a == null || b == null) return "";
            string x = line[1].MoveText, y = line[2].MoveText;
            string square(Position p) => PositionToSquare(p);
            string label(ChessBoard board, Position p) => $"{Name(At(board,p))} on {square(p)}";
            bool own(char p) => p != ' ' && char.IsUpper(p) == (start.Turn == PieceColor.White);
            string guard(ChessBoard board, Position to, bool us)
            {
                foreach (var p in Squares)
                    if (own(At(board,p)) == us && Sees(board,p,to))
                        return $" The {label(board,p)} guards {square(to)}.";
                return "";
            }
            if (line[^1].MoveText.EndsWith('#'))
            {
                int i = line.Length-1;
                var beforeMate = ChessBoard.LoadFromFen(line[i-1].Fen);
                var finish = ResolveMoveTokenForBoard(beforeMate,line[i].MoveText);
                if (finish?.IsMate == true)
                {
                    bool ourMate = i%2 == 1;
                    string mate = line[i].MoveText;
                    var board = ChessBoard.LoadFromFen(line[i].Fen);
                    string setup = i == 2 ? $"{x} allows {mate}." :
                        $"After {x}, {SideName(first)} can play {y}. In this line {line[i-1].MoveText} is met by {mate}.";
                    return setup + guard(board,finish.NewPosition,ourMate) + " There is no legal capture, block or escape.";
                }
            }
            if (line.Length < 4) return "";
            var c = ResolveMoveTokenForBoard(second, line[3].MoveText);
            if (c == null) return "";
            var end = ChessBoard.LoadFromFen(line[3].Fen);
            Position from = c.OriginalPosition, to = c.NewPosition, via = a.NewPosition;
            string z = line[3].MoveText, answer = $"{SideName(first)} can answer with {y}";
            char piece = At(end, to);
            bool recapture = y.Contains('x') && z.Contains('x') && b.NewPosition.Equals(to);
            string story;
            bool connected(ChessBoard board) => Squares.Any(p => own(At(board,p)) && Name(At(board,p)) == "rook" &&
                Squares.Any(q => own(At(board,q)) && Name(At(board,q)) == "rook" && Sees(board,p,q)));
            string? development = Name(At(start,a.OriginalPosition)) is "knight" or "bishop" &&
                a.OriginalPosition.Y == (start.Turn == PieceColor.White ? 0 : 7) && via.Y != a.OriginalPosition.Y ? Name(At(first,via)) : null;
            if (connected(first) && !connected(start))
                story = $"{x} connects the rooks: they now guard each other. After {y}, consider {z}.";
            else if (connected(end) && !connected(second))
                story = $"Look beyond {x}. After {y}, {z} connects the rooks so they can defend each other.";
            else if (from.Equals(via) && Name(piece) != "pawn")
                story = $"Think of {square(via)} as a staging square. {answer}, but the same {Name(piece)} can then play {z}.";
            else if (own(At(second,via)) && Sees(second,via,to) && !Sees(start,a.OriginalPosition,to))
                story = $"{x} adds support to {square(to)}. After {y}, the {label(second,via)} helps cover {z}.";
            else if (to.Equals(a.OriginalPosition) || (!x.StartsWith("O-") && !(x.Contains('x') && At(start,via) == ' ') && "BRQ".Contains(char.ToUpperInvariant(piece)) &&
                !Sees(start,from,to) && Sees(first,from,to) && At(start,from) == At(first,from)))
                story = $"{x} clears {square(a.OriginalPosition)} for the {label(second,from)}. After {y}, {z} uses that space.";
            else if (recapture)
                story = $"{answer}. Before trading on {square(to)}, decide which piece you want there: {z} leaves your {Name(piece)} there.";
            else if (b.IsCheck || Sees(second,b.NewPosition,from))
                story = answer + (b.IsCheck ? " with check." : $" and attack your {label(second,from)}.") +
                    (to.Equals(b.NewPosition) ? $" Remove the attacker with {z}." : $" The line meets that threat with {z}.");
            else if (development != null && At(end,via)==At(first,via) && !from.Equals(via))
            {
                var joint = Centre.Where(s => Sees(end,via,s) && Sees(end,to,s)).Select(square).ToArray();
                story = joint.Length > 0
                    ? $"Why {x}? After {y}, {z} joins the {development} on {square(via)} in controlling {joint[0]}."
                    : LastMove(line[0].Fen,line[1].Fen,x) + $" After {y}, consider {z}.";
            }
            else
                story = LastMove(line[0].Fen,line[1].Fen,x) + $" After {y}, look at {z}.";
            var seen = Squares.Where(p => Sees(end,to,p)).ToArray();
            var targets = seen.Where(p => At(end,p) != ' ' && !own(At(end,p)))
                .OrderByDescending(p => Value(At(end,p))).Take(2).Select(p => label(end,p)).ToArray();
            if (targets.Length > 0) return story + $" From {square(to)} the {Name(piece)} attacks the " +
                string.Join(" and the ", targets) + ".";
            if (Name(piece) == "rook" && Squares.All(p => p.X != to.X || Name(At(end,p)) != "pawn"))
                return story + $" The {square(to)[0]}-file is open: no pawn blocks the rook.";
            foreach (var p in seen)
                if (own(At(end,p)) && Name(At(end,p)) != "king" &&
                    Squares.Any(s => !own(At(end,s)) && Sees(end,s,p)))
                    return story + $" It guards the attacked {label(end,p)}.";
            var centre = seen.Where(p => Centre.Contains(p)).Select(square).ToArray();
            return centre.Length == 0 ? story : story + $" From {square(to)} it covers " + string.Join(" and ", centre) + ".";
        }
    }
}
