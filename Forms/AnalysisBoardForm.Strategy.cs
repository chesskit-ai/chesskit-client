using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    // Stable keys describe the board feature, not the turn or the prose. This lets
    // the review distinguish a new concession from one that was already present.
    private sealed record Plan(string Key, int Weight, string Title, string Evidence, string Contest,
        Position[] Squares);

    private static partial class PositionTutor
    {
        // Show what a thematic break would actually change. These are sample
        // continuations, not a claim that the push or the reply is best.
        private static string BreakExample(ChessBoard b, Move[] moves, Position from, Position to)
        {
            var push = moves.FirstOrDefault(m => m.OriginalPosition == from && m.NewPosition == to && !m.IsPromotion);
            if (push == null) return "";
            string san = FormatMoveText(push);
            var next = ChessBoard.LoadFromFen(b.ToFen(), AutoEndgameRules.All);
            next.Move(push);
            if (next.IsEndGame) return push.IsMate ? $" {san} is mate." : $" {san} draws immediately.";
            var replies = next.Moves(false, true);
            var mate = replies.FirstOrDefault(m => m.IsMate);
            if (mate != null) return $" The immediate {san} fails to {FormatMoveText(mate)}.";
            var takes = replies.Where(m => m.NewPosition == to || (m.IsEnPassant && m.NewPosition.X == to.X))
                .OrderBy(m => Value(At(next, m.OriginalPosition))).ToArray();
            string effect = "";
            var targets = Squares.Where(p => Value(At(next, p)) >= 3 && char.IsUpper(At(next, p)) != char.IsUpper(At(next, to))
                && Sees(next, to, p)).ToArray();
            if (targets.Length != 0)
                effect = $" {san} attacks {string.Join(" and ", targets.Select(PositionToSquare))}.";
            if (takes.Length == 0) return effect + $" No immediate capture of the pawn follows {san}.";
            Move take = takes[0];
            var replyBoard = ChessBoard.LoadFromFen(next.ToFen(), AutoEndgameRules.All);
            replyBoard.Move(take);
            string sample = $" After {san} {FormatMoveText(take)}, ";
            if (replyBoard.IsEndGame) return effect + sample + "the game is drawn.";
            var answers = replyBoard.Moves(false, true);
            var gain = answers.Where(m => m.NewPosition != take.NewPosition && Value(At(replyBoard, m.NewPosition)) >= 5)
                .OrderByDescending(m => Value(At(replyBoard, m.NewPosition))).FirstOrDefault();
            if (gain != null) return effect + sample + $"look at {FormatMoveText(gain)} before recapturing.";
            var back = answers.Where(m => m.NewPosition == take.NewPosition)
                .OrderBy(m => Value(At(replyBoard, m.OriginalPosition))).FirstOrDefault();
            if (back == null) return effect + sample + "there is no direct recapture. Where is the compensation?";
            string recapture = FormatMoveText(back);
            replyBoard.Move(back);
            string file = PositionToSquare(from)[0].ToString();
            bool open = !Squares.Any(p => p.X == from.X && At(replyBoard, p) is 'p' or 'P');
            return effect + sample + (open ? $"{recapture} leaves the {file}-file open. Which rook can use it first?"
                : $"{recapture} leaves a {Name(At(replyBoard, back.NewPosition))} on {PositionToSquare(back.NewPosition)}. Can it stay there?");
        }

        // Use the pieces, not the FEN move counter (often 1 for an imported ending).
        private static bool Developing(ChessBoard b) =>
            Squares.Count(p => At(b, p) != ' ') >= 26 &&
            Squares.Count(p => p.Y == 0 && At(b, p) is 'N' or 'B' ||
                               p.Y == 7 && At(b, p) is 'n' or 'b') >= 4;

        // A tempo test, not a recommended move. En passant expires if we pass.
        private static Plan? ImmediateMate(ChessBoard board)
        {
            if (Checked(board) || board.IsEndGame) return null;
            var fields = board.ToFen().Split(' ');
            fields[1] = fields[1] == "w" ? "b" : "w";
            fields[3] = "-";
            var opponent = ChessBoard.LoadFromFen(string.Join(" ", fields));
            var mate = opponent.Moves(false, true).FirstOrDefault(m => m.IsMate);
            if (mate == null) return null;

            string target = PositionToSquare(mate.NewPosition);
            string fact = $"If you lose a tempo, {SideName(opponent)} has {FormatMoveText(mate)}.";
            var king = Squares.Single(p => At(board, p) == (board.Turn == PieceColor.White ? 'K' : 'k'));
            var marks = new List<Position> { king, mate.OriginalPosition, mate.NewPosition };
            opponent.Move(mate);
            foreach (var p in Squares)
            {
                char piece = At(opponent, p);
                if (piece == ' ' || p == mate.NewPosition || char.IsUpper(piece) != (board.Turn == PieceColor.Black)
                    || !Sees(opponent, p, mate.NewPosition)) continue;
                marks.Add(p);
                fact += $" The {Name(piece)} on {PositionToSquare(p)} guards {target}.";
                break;
            }
            return new("mate:" + target, 200, $"Stop the mate on {target}", fact,
                "Can you block the route, defend the target or create an escape?", marks.ToArray());
        }

        private static Plan[] Plans(ChessBoard b, Move[] moves)
        {
            var plans = new List<Plan>();
            void Add(string key, int weight, string title, string fact, string contest, params Position[] squares)
                => plans.Add(new(key, weight, title, fact, contest, squares));
            string S(Position p) => PositionToSquare(p);
            var occupied = Squares.Where(p => At(b, p) != ' ').ToArray();
            Position[] Pieces(char c) => occupied.Where(p => At(b, p) == c).ToArray();
            bool heavy = occupied.Any(p => At(b, p) is 'r' or 'R' or 'q' or 'Q');
            int Complex(Position p) => (p.X + p.Y) % 2;
            string Shade(Position p) => Complex(p) == 0 ? "dark" : "light";

            bool opening = Developing(b);
            if (opening)
            {
                bool whiteToPlay = b.Turn == PieceColor.White;
                int home = whiteToPlay ? 0 : 7;
                var ready = moves.Where(m => m.OriginalPosition.Y == home && m.NewPosition.Y != home &&
                    At(b, m.OriginalPosition) is 'N' or 'n' or 'B' or 'b').ToArray();
                var castle = moves.FirstOrDefault(m => m.IsCastling);
                if (castle != null)
                    Add("castle", 97, "Choose the timing",
                        $"{FormatMoveText(castle)} is available. The king can leave the centre before the pawn tension changes.",
                        "Which central exchange would expose the king if you delayed? Compare castling with developing one more piece.",
                        castle.OriginalPosition, castle.NewPosition);
                if (ready.Length > 0)
                {
                    var first = ready.OrderByDescending(m => Centre.Contains(m.NewPosition) ? 2 :
                        m.NewPosition.X is >= 2 and <= 5 ? 1 : 0).First();
                    var from = first.OriginalPosition;
                    var squares = ready.Where(m => m.OriginalPosition == from).Select(m => m.NewPosition).Distinct().ToArray();
                    Add("development", 96, "Develop with a purpose",
                        $"The {Name(At(b, from))} on {S(from)} can leave the back rank via {string.Join(", ", squares.Select(S))}.",
                        "Which route fights for the centre without blocking a pawn break? Check whether the opponent can gain time by attacking the piece.",
                        [from, ..squares.Take(3)]);
                }
            }

            var wb = Pieces('B');
            var bb = Pieces('b');
            if (wb.Length == 1 && bb.Length == 1 && Complex(wb[0]) != Complex(bb[0]))
            {
                bool pure = !heavy && !occupied.Any(p => At(b, p) is 'n' or 'N');
                Add("opposite:" + pure, 86, "Opposite-coloured bishops",
                    $"White works on {Shade(wb[0])} squares from {S(wb[0])}; Black on {Shade(bb[0])} from {S(bb[0])}.",
                    pure ? "One bishop can hold a single front. Can you create a second passer on the other wing to pull the king away?"
                         : "On its colour each bishop has no rival bishop. Before trading, compare whose attack loses more support.",
                    wb[0], bb[0]);
            }

            foreach (bool white in new[] { b.Turn == PieceColor.White, b.Turn != PieceColor.White })
            {
                bool turn = (b.Turn == PieceColor.White) == white;
                char C(char piece) => white ? piece : char.ToLowerInvariant(piece);
                string us = white ? "White" : "Black", them = white ? "Black" : "White";
                int dir = white ? 1 : -1;
                int Rank(Position p) => white ? p.Y + 1 : 8 - p.Y;
                Position Relative(int file, int rank) => Sq(file, white ? rank - 1 : 8 - rank);
                var own = occupied.Where(p => char.IsUpper(At(b, p)) == white).ToArray();
                var pawns = Pieces(C('P'));
                var enemyPawns = Pieces(white ? 'p' : 'P');
                var rooks = Pieces(C('R'));
                var bishops = white ? wb : bb;
                var knights = Pieces(C('N'));
                bool Ahead(Position p, Position target) => (target.Y - p.Y) * dir > 0;
                bool SidePawn(Position p, Position q) => Math.Abs(p.X - q.X) == 1;

                foreach (var p in pawns.Where(p => p.Y is > 0 and < 7))
                {
                    var stop = Sq(p.X, p.Y + dir);
                    char block = At(b, stop);
                    string square = S(p), next = S(stop);
                    bool isolated = !pawns.Any(q => SidePawn(p, q));
                    bool passed = !enemyPawns.Any(q => Math.Abs(p.X - q.X) <= 1 && Ahead(p, q))
                        && !pawns.Any(q => p.X == q.X && Ahead(p, q));
                    if (passed && (!opening || Rank(p) == 7))
                    {
                        var rear = occupied.Where(r => char.ToUpperInvariant(At(b, r)) == 'R'
                            && r.X == p.X && Ahead(r, p) && Sees(b, r, p)).ToArray();
                        var promote = Relative(p.X, 8);
                        string fact = $"{us}'s {square} pawn has no enemy pawn ahead on its file or the adjacent files.";
                        string key = $"passer:{us}:{square}:{block}";
                        string plan;
                        Position focus = promote;
                        if (rear.Length > 0)
                        {
                            focus = rear[0];
                            bool support = At(b, focus) == C('R');
                            key += ":" + S(focus);
                            fact = $"The rook on {S(focus)} {(support ? "supports" : "attacks")} {us}'s passed pawn on {square} from behind.";
                            plan = support ? $"Can {them} hold {next} before the rook gains space with each advance?"
                                : $"Can {us} shelter the pawn or cut off the rook before pushing towards {S(promote)}?";
                        }
                        else plan = heavy
                            ? $"Can {them} hold {next} while keeping the rooks active? Compare pushing with supporting the pawn from behind."
                            : $"Can {them} control {next} without tying a piece to defence? Compare advancing with bringing the king closer.";
                        if (block != ' ')
                            plan = char.IsUpper(block) == white
                                ? $"{us}'s own {Name(block)} on {next} is in the way. What does it give up by moving?"
                                : $"The {Name(block)} on {next} stops the pawn. Can {us} dislodge it or use its absence on the other wing?";
                        Add(key, Rank(p) >= 6 ? 98 : 60 + Rank(p) * 3, "The passed pawn", fact, plan, p, stop, focus);
                    }
                    if (isolated && !passed && p.X is 3 or 4 && Rank(p) is 4 or 5)
                    {
                        string aim = string.Join(" and ", Squares.Where(q => Sees(b, p, q)).Select(S));
                        string plan = block == ' '
                            ? $"Can {us} play {square}-{next} before {them} blockades {next}? Each trade of attacking pieces may leave the pawn harder to defend."
                            : char.IsUpper(block) == white
                                ? $"{us}'s {Name(block)} on {next} blocks the advance. Would moving it free the pawn or surrender the square?"
                                : $"{them}'s {Name(block)} blockades {next}. Trading it may free the pawn; trade the attackers instead if you can keep the blockade.";
                        if (turn && block == ' ') plan += BreakExample(b, moves, p, stop);
                        Add($"isolated:{square}:{block}", 93, "Activity or a target?",
                            $"{us}'s isolated pawn on {square} controls {aim}, but no neighbouring pawn can protect it.", plan, p, stop);
                    }

                    // A ram and a supporting pawn identify a fixed chain, not just
                    // two diagonally adjacent pawns. A lever must make actual contact.
                    if (block == (white ? 'p' : 'P') && p.X is >= 2 and <= 5)
                    {
                        foreach (var root in pawns.Where(q => Sees(b, q, p) && !pawns.Any(r => Sees(b, r, q))))
                        {
                            var levers = enemyPawns.Where(q => SidePawn(q, root) && q.Y - root.Y == 2 * dir
                                && At(b, Sq(q.X, q.Y - dir)) == ' ').ToArray();
                            if (levers.Length == 0) continue;
                            Position lever = levers[0], thrust = Sq(lever.X, lever.Y - dir);
                            Add($"chain:{S(root)}:{square}:{S(lever)}", 91, "Undermine the base",
                                $"{square} is locked against {next}. The pawn on {S(root)} holds {square}, but no pawn holds {S(root)}.",
                                $"If {them} can arrange {S(lever)}-{S(thrust)}, compare reinforcing {S(root)} with exchanging on {S(thrust)}. Who holds {square} afterwards?"
                                    + (!turn ? BreakExample(b, moves, lever, thrust) : ""),
                                root, p, lever, thrust);
                        }
                    }
                }

                var bPawn = pawns.Where(p => p.X == 1 && Rank(p) is >= 2 and <= 4).ToArray();
                var target = Relative(2, 6);
                if (bPawn.Length == 1 && pawns.Count(p => p.X < 3) == 2 && pawns.Any(p => p.X == 0)
                    && enemyPawns.Any(p => p.X == 0) && enemyPawns.Contains(Relative(1, 7))
                    && enemyPawns.Contains(target) && enemyPawns.Contains(Relative(3, 5))
                    && pawns.Contains(Relative(3, 4)) && At(b, Relative(1, 5)) == ' ')
                {
                    var push = Relative(1, 5);
                    Add("minority:" + us, 94, "Create a second target",
                        $"{us} has two queenside pawns against at least three. The pawn on {S(target)} helps hold {S(Relative(3, 5))}.",
                        $"Can the b-pawn reach {S(push)}? After contact, compare opening the c-file with leaving a weak pawn on it. What can {them} do in the centre meanwhile?"
                            + (turn ? BreakExample(b, moves, bPawn[0], push) : ""),
                        bPawn[0], push, target, Relative(3, 5));
                }

                foreach (var n in knights.Where(n => Rank(n) >= 5))
                {
                    var guards = pawns.Where(p => Sees(b, p, n)).ToArray();
                    if (guards.Length == 0 || enemyPawns.Any(p => SidePawn(n, p) && Ahead(n, p))) continue;
                    var challengers = occupied.Where(q => char.IsUpper(At(b, q)) != white &&
                        At(b, q) is 'b' or 'B' or 'n' or 'N' && Sees(b, q, n)).ToArray();
                    var hits = occupied.Where(q => char.IsUpper(At(b, q)) != white && Sees(b, n, q)).Select(S).ToArray();
                    string plan = challengers.Length > 0
                        ? $"The {Name(At(b, challengers[0]))} on {S(challengers[0])} eyes {S(n)}. After an exchange, would a pawn there be stronger or weaker than the knight?"
                        : hits.Length > 0 ? $"The knight bears on {string.Join(", ", hits)}. Can {them} undermine {S(guards[0])} before {us} adds pressure?"
                        : $"Stability is not activity. Can {us} create a target in reach of the knight before {them} attacks {S(guards[0])}?";
                    Add("post:" + us + S(n) + ":" + string.Join(",", challengers.Select(S)), 89, "Can the outpost last?",
                        $"{S(guards[0])} supports {us}'s knight on {S(n)}. No opposing pawn on an adjacent file can chase it by advancing.",
                        plan, [n, guards[0], ..challengers]);
                }

                foreach (var r in rooks)
                {
                    if (pawns.Any(p => p.X == r.X) || enemyPawns.Any(p => p.X == r.X)) continue;
                    var entry = Relative(r.X, 7);
                    var other = Pieces(white ? 'r' : 'R').Where(q => q.X == r.X && Sees(b, q, r)).ToArray();
                    var invade = turn ? moves.FirstOrDefault(m => m.OriginalPosition == r && m.NewPosition == entry) : null;
                    string fact = $"{us}'s rook on {S(r)} occupies the open {S(r)[0]}-file.";
                    string plan;
                    if (other.Length > 0)
                        plan = $"The rook on {S(other[0])} contests it. After a swap, who can recapture with another rook and keep the file?";
                    else if (r == entry)
                    {
                        var hits = enemyPawns.Where(p => Sees(b, r, p)).Select(S).ToArray();
                        plan = hits.Length > 0 ? $"From the seventh it attacks {string.Join(", ", hits)}. Can {them} trade rooks before the king is cut off?"
                            : $"The rook reached the seventh. Can {us} cut off the king or attack a pawn from the side?";
                    }
                    else if (invade != null)
                        plan = $"{FormatMoveText(invade)} would reach the seventh. Which piece can contest {S(entry)}, and is the rook needed for defence?";
                    else plan = $"Can {us} secure {S(entry)} as an entry square? If {them} can cover it cheaply, look for a second file.";
                    Add($"file:{us}:{S(r)}:{other.Length}", r == entry ? 90 : 73, "An entry, not just a file",
                        fact, plan, [r, entry, ..other]);
                }

                foreach (var bishop in bishops)
                {
                    var fixedPawns = pawns.Where(p => Complex(p) == Complex(bishop) && p.Y is > 0 and < 7
                        && At(b, Sq(p.X, p.Y + dir)) == (white ? 'p' : 'P')).ToArray();
                    if (fixedPawns.Length < 2) continue;
                    string anchors = string.Join(", ", fixedPawns.Select(S));
                    Add($"colour:{us}:{S(bishop)}:{anchors}", 82, "A long-term restriction",
                        $"{us}'s bishop on {S(bishop)} shares its {Shade(bishop)} squares with the locked pawns on {anchors}.",
                        $"Before trading the bishop, check whether it holds those pawns. Can it work outside the chain, or can a pawn break open a diagonal?",
                        [bishop, ..fixedPawns]);
                }
                if (bishops.Select(Complex).Distinct().Count() == 2 && (white ? bb : wb).Length < 2)
                {
                    var locks = pawns.Where(p => p.X is >= 2 and <= 5 && p.Y is > 0 and < 7
                        && At(b, Sq(p.X, p.Y + dir)) == (white ? 'p' : 'P')).ToArray();
                    Add($"pair:{us}:{locks.Length}", 75, "The bishop pair",
                        $"{us} has both colours covered by bishops on {string.Join(", ", bishops.Select(S))}.",
                        locks.Length > 0 ? $"The centre is locked at {S(locks[0])}. Can {us} open a second diagonal before {them} consolidates?"
                            : $"Can {us} stretch play across both wings? For {them}, which bishop is worth exchanging to leave a weak colour complex?",
                        [..bishops, ..locks]);
                }
                if (!turn) continue;
                foreach (var piece in own.Where(p => At(b, p) is 'n' or 'N' or 'b' or 'B' or 'r' or 'R'))
                {
                    var exits = moves.Where(m => m.OriginalPosition == piece && !m.IsCastling).ToArray();
                    if (exits.Length > 2 || Checked(b)) continue;
                    string ways = exits.Length == 0 ? "has no legal move" : "can only play " + string.Join(" or ", exits.Select(FormatMoveText));
                    Add("mobility:" + S(piece) + ":" + exits.Length, 58 - exits.Length, "Which piece needs help?",
                        $"{us}'s {Name(At(b, piece))} on {S(piece)} {ways}.",
                        "Is it tied to a useful defensive job? If not, compare freeing it with improving an already active piece.", piece);
                }
            }

            if (Checked(b))
            {
                var king = Pieces(b.Turn == PieceColor.White ? 'K' : 'k').Single();
                var attackers = occupied.Where(p => char.IsUpper(At(b, p)) != (b.Turn == PieceColor.White) && Sees(b, p, king));
                Add("check:" + S(king), 110, "What survives the check?",
                    $"The king on {S(king)} is in check. There {(moves.Length == 1 ? "is one legal reply" : $"are {moves.Length} legal replies")}.",
                    "Which reply leaves the least exposed king without abandoning another target?", [king, ..attackers]);
            }
            else if (ImmediateMate(b) is { } threat) plans.Add(threat);
            if (plans.Count == 0)
            {
                var whiteKing = Pieces('K').Single();
                var blackKing = Pieces('k').Single();
                var key = Centre.MaxBy(p => occupied.Count(q => Sees(b, q, p)));
                var eyes = occupied.Where(q => Sees(b, q, key)).ToArray();
                if (eyes.Length > 0 && heavy)
                    Add("centre:" + S(key), 30, "The central contest",
                        $"The pieces on {string.Join(", ", eyes.Select(S))} bear on {S(key)}.",
                        $"If a pair of pieces comes off, who can still use {S(key)}? Check the recapture before exchanging.",
                        [key, ..eyes]);
                else
                    Add("kings", 25, heavy ? "Which king is safer?" : "King activity",
                        $"Compare White's king on {S(whiteKing)} with Black's on {S(blackKing)}.",
                        heavy ? "Whose king benefits from a major-piece trade? Which checking line would disappear?"
                            : "Where will the kings meet if both head for the centre? Look for a spare pawn move that changes the opposition.",
                        whiteKing, blackKing);
            }
            return plans.OrderByDescending(p => p.Weight).ToArray();
        }
    }
}
