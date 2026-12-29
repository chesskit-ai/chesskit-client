using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    // A lesson is a board feature, not a single "correct" move. Keep all legal
    // attempts so the feedback can explain alternatives as well as the example.
    private sealed record Idea(int Priority, string Title, string Question, string Plan, string Test, string Effect, Position[] Focus);
    private sealed record Attempt(string Uci, string San, string Piece, Position From, Position To,
        List<Idea> Ideas, string Counter, string Follow, string Risk, string Difference, string ReplyIdea,
        int Replies, string Capture, string CheckReply, string AnyCapture);
    // Keep every legal attempt for feedback. Do not teach a quiet knight on
    // the rim as ordinary development when a more active illustration exists.
    private static bool RimDevelopment(Attempt a) => a.Piece == "knight" && a.From.Y is 0 or 7 &&
        a.To.X is 0 or 7 && !a.San.Contains('x') && !a.San.EndsWith('+') && !a.San.EndsWith('#');

    private sealed record Lesson(Idea Idea, Attempt Example);
    private sealed record LessonSet(string Fen, string Side, OpeningPage? Book,
        List<Attempt> Attempts, List<Lesson> Lessons, string Ending)
    {
        public Plan[] Plans { get; init; } = [];
    }

    private static partial class PositionTutor
    {
        private static string Name(char code) => char.ToUpperInvariant(code) switch
        {
            'P' => "pawn", 'N' => "knight", 'B' => "bishop",
            'R' => "rook", 'Q' => "queen", 'K' => "king", _ => "piece"
        };

        private static int Value(char code) => char.ToUpperInvariant(code) switch
        {
            'P' => 1, 'N' or 'B' => 3, 'R' => 5, 'Q' => 9, 'K' => 100, _ => 0
        };

        private static char At(ChessBoard b, Position p) => b[p]?.ToFenChar() ?? ' ';
        private static Position Sq(int x, int y) => new((short)x, (short)y);
        private static readonly Position[] Squares =
            Enumerable.Range(0, 64).Select(i => Sq(i % 8, i / 8)).ToArray();
        private static readonly Position[] Centre = [Sq(3, 3), Sq(4, 3), Sq(3, 4), Sq(4, 4)];

        // Geometry for teaching lines of sight, never a substitute for legal move generation.
        private static bool Sees(ChessBoard b, Position from, Position to, Position? vacated = null)
        {
            int dx = to.X - from.X, dy = to.Y - from.Y;
            if (dx == 0 && dy == 0) return false;
            char p = At(b, from);
            bool straight = dx == 0 || dy == 0;
            bool diagonal = Math.Abs(dx) == Math.Abs(dy);
            switch (char.ToUpperInvariant(p))
            {
                case 'P': return Math.Abs(dx) == 1 && dy == (p == 'P' ? 1 : -1);
                case 'N': return Math.Abs(dx * dy) == 2;
                case 'K': return Math.Max(Math.Abs(dx), Math.Abs(dy)) == 1;
                case 'B' when diagonal:
                case 'R' when straight:
                case 'Q' when diagonal || straight: break;
                default: return false;
            }
            int sx = Math.Sign(dx), sy = Math.Sign(dy);
            for (int x = from.X + sx, y = from.Y + sy; x != to.X || y != to.Y; x += sx, y += sy)
                if (Sq(x, y) != vacated && b[Sq(x, y)] != null) return false;
            return true;
        }

        private static bool Connected(ChessBoard board, char rook)
        {
            var rooks = Squares.Where(p => At(board, p) == rook).ToArray();
            return rooks.Length == 2 && Sees(board, rooks[0], rooks[1]);
        }

        private static bool Checked(ChessBoard b) =>
            b.Turn == PieceColor.White ? b.WhiteKingChecked : b.BlackKingChecked;

        public static LessonSet Read(string fen, int bookLimit, CancellationToken token)
        {
            ChessBoard before = ChessBoard.LoadFromFen(fen, AutoEndgameRules.All);
            bool white = before.Turn == PieceColor.White;
            string side = white ? "White" : "Black";
            var legal = before.Moves(false, true);
            if (before.IsEndGame || legal.Length == 0)
                return new(fen, side, null, [], [], Checked(before) && legal.Length == 0
                    ? "Checkmate" : legal.Length == 0 ? "Stalemate" : "Game over");

            var book = bookLimit < 0 ? null : OpenBook(fen, before, legal, bookLimit);
            if (book != null) return new(fen, side, book, [], [], "");

            var attempts = new List<Attempt>();
            bool check = Checked(before);
            bool opening = Developing(before);
            char rook = white ? 'R' : 'r';
            bool linked = Connected(before, rook);
            int home = white ? 0 : 7;
            bool endgame = Squares.Sum(p => At(before, p) is 'K' or 'k' or 'P' or 'p' ? 0 : Value(At(before, p))) <= 12;
            foreach (Move candidate in legal)
            {
                token.ThrowIfCancellationRequested();
                Position from = candidate.OriginalPosition, to = candidate.NewPosition;
                string src = PositionToSquare(from), dst = PositionToSquare(to);
                char piece = At(before, from), kind = char.ToUpperInvariant(piece);
                string name = Name(piece);
                string san = FormatMoveText(candidate);
                var after = ChessBoard.LoadFromFen(fen, AutoEndgameRules.All);
                after.Move(candidate);
                Move[] replies = after.Moves(false, true);
                bool givesCheck = Checked(after);
                bool mate = givesCheck && replies.Length == 0;
                var ideas = new List<Idea>();
                void Add(int priority, string title, string question, string plan, string test, string effect, params Position[] focus)
                    => ideas.Add(new(priority, title, question, plan, test, effect, focus));

                // Evaluate the immediate exchange, not just the value on the attacked square.
                // A legal recapture may be impossible (pin, check) even with geometric defenders.
                int capturedValue = candidate.IsEnPassant ? 1 : Value(At(before, to));
                int gain = capturedValue + (candidate.IsPromotion ? Value(At(after, to)) - 1 : 0);
                string counter = "", risk = "", follow = "", replyIdea = "";
                int replyScore = int.MinValue;
                foreach (var reply in replies)
                {
                    bool mates = reply.IsMate || reply.San?.EndsWith('#') == true;
                    Position hit = reply.NewPosition;
                    int captured = reply.IsEnPassant ? 1 : Value(At(after, hit));
                    int swing = captured - gain;
                    string recapture = "";
                    if (captured != 0 && !mates)
                    {
                        var trial = ChessBoard.LoadFromFen(after.ToFen(), AutoEndgameRules.All);
                        trial.Move(reply);
                        var back = trial.Moves(false, false).Where(m => m.NewPosition == hit)
                            .MinBy(m => Value(At(trial, m.OriginalPosition)));
                        if (back != null)
                        {
                            swing -= Value(At(trial, hit));
                            recapture = trial.ParseToSan(back);
                        }
                    }
                    int score = mates ? 10000 : (reply.IsPromotion ? 500 : 0)
                        + Math.Max(0, swing) * 100 + (reply.IsCheck ? 30 : 0)
                        + (hit == to && captured > 0 ? 8 : 0) + (Centre.Contains(hit) ? 4 : 0)
                        + (reply.OriginalPosition.Y == 7 - home ? 2 : 0) + Math.Sign(swing);
                    if (score <= replyScore) continue;
                    replyScore = score;
                    counter = FormatMoveText(reply);
                    follow = recapture;
                    string enemy = Name(At(after, reply.OriginalPosition));
                    string landing = PositionToSquare(hit);
                    replyIdea = reply.IsCheck ? "puts your king in check"
                        : reply.IsCastling ? "castles and brings a rook into play"
                        : captured > 0 ? $"captures on {landing}"
                        : Centre.Contains(hit) ? $"puts a {enemy} in the centre"
                        : reply.OriginalPosition.Y == 7 - home && enemy is "bishop" or "knight"
                            ? $"develops the {enemy}" : $"moves the {enemy} to {landing}";
                    risk = "";
                    if (mates) risk = $"{counter} is mate. Which escape square or defender did you lose?";
                    else if (reply.IsPromotion && recapture.Length == 0)
                        risk = $"{counter} promotes a pawn. Can you stop it first?";
                    else if (captured > 0 && swing > 0)
                    {
                        string target = reply.IsEnPassant ? "pawn" : Name(At(after, hit));
                        string detail = reply.IsEnPassant ? "your pawn en passant" : $"the {target} on {PositionToSquare(hit)}";
                        risk = recapture.Length > 0
                            ? $"{counter} takes {detail}. Even after {recapture}, count the material you gave up."
                            : $"{counter} takes {detail} without an immediate recapture.";
                    }
                }

                if (mate)
                    Add(200, "Close the net", "Can you finish the game in one move?",
                        "Count the king's exits before looking for a check. Which piece can cover the last one?",
                        "Test all three escapes: move the king, capture the checker, or block the line.",
                        $"{san} leaves no legal reply.");
                if (check)
                    Add(150, "Answer the check", "Can you make your king safe?",
                        legal.Length == 1 ? "There is only one legal escape. Look beyond king moves."
                            : $"There are {legal.Length} legal replies. Compare capturing, blocking and stepping away.",
                        "Which escape also improves your least active piece or forces the opponent to respond?",
                        kind == 'K' ? $"The king escapes to {dst}." : $"{san} removes the check without moving the king.");
                if (candidate.IsPromotion)
                    Add(130, "Choose a promotion", "How can you turn a pawn into a piece?",
                        "Trace the pawn's path to the back rank. A capture can change its file.",
                        "Before choosing the queen, check whether the other king has a move. A smaller piece can avoid stalemate.",
                        $"The pawn becomes a {Name(At(after, to))} on {dst}.");
                if (candidate.IsEnPassant)
                    Add(125, "A fleeting chance", "Which capture expires after this turn?",
                        "A pawn just crossed a square you control. You can capture as if it had moved one step.",
                        "Two pawns leave the same rank. Recheck the lines this opens for the heavy pieces.",
                        $"{san} takes the pawn en passant.");
                if (!linked && Connected(after, rook))
                    Add(114, "Connect the rooks", "Can you give both rooks a clear line to each other?",
                        kind == 'R' ? "Which rank or file could both rooks share without a piece between them?"
                            : "Find the last piece between your rooks. Can you improve it while clearing the line?",
                        "Compare the squares that clear the line. Which placement also challenges a central square or an entry file?",
                        candidate.IsCastling ? "Castling brings the rooks into contact."
                            : $"Moving the {name} off {src} lets the rooks defend each other.",
                        Squares.Where(p => At(after, p) == rook).ToArray());

                var targets = Squares.Where(p => At(after, p) != ' ' && char.IsUpper(At(after, p)) != white &&
                    Sees(after, to, p)).OrderByDescending(p => Value(At(after, p))).ToArray();
                var valuable = targets.Where(p => Value(At(after, p)) >= 3).ToArray();
                if (valuable.Length >= 2 && !candidate.IsCastling)
                {
                    string Target(Position p) => $"{Name(At(after, p))} on {PositionToSquare(p)}";
                    Add(120, "Two targets", "Can one piece attack two valuable targets at once?",
                        $"Trace the squares shared by the {Target(valuable[0])} and {Target(valuable[1])}.",
                        "A fork is only a threat. Can the opponent take the attacker or save both targets with a check?",
                        $"From {dst} the {Name(At(after, to))} attacks the {Target(valuable[0])} and {Target(valuable[1])}.", valuable[0], valuable[1]);
                }
                if (kind is 'B' or 'R' or 'Q' && !candidate.IsPromotion)
                {
                    var king = Squares.First(p => At(after, p) == (white ? 'k' : 'K'));
                    foreach (var target in targets.Where(p => At(after, p) is not ('K' or 'k')))
                    {
                        int sx = Math.Sign(target.X - to.X), sy = Math.Sign(target.Y - to.Y);
                        int x = target.X + sx, y = target.Y + sy;
                        while (x is >= 0 and < 8 && y is >= 0 and < 8 && after[Sq(x, y)] == null) { x += sx; y += sy; }
                        if (x != king.X || y != king.Y) continue;
                        string pinned = $"{Name(At(after, target))} on {PositionToSquare(target)}";
                        Add(102, "Pin a defender", "Can you line up a defender with its king?",
                            $"Look through the {pinned}. What stands behind it?",
                            "A pinned piece may still slide along the pin. Can your opponent break it with tempo?",
                            $"The {pinned} cannot leave the line from {dst} to {PositionToSquare(king)}.", target, king);
                    }
                }
                if (candidate.IsCastling)
                    Add(93, "Castle with a plan", "Can you reposition your king and a rook in one move?",
                        "Compare the pawn cover on each wing and the open files around your king.",
                        "Castling chooses a target for both sides. Which pawn break could open the shelter you just chose?",
                        $"The king reaches {dst} and the rook comes toward the centre.");
                if (kind == 'N' && from.Y == home && to.X is 0 or 7 && capturedValue == 0 && !givesCheck)
                    Add(28, "A knight on the rim", "What job needs this knight on the edge?",
                        $"From {dst} it has fewer routes. Compare a central square.",
                        "Which concrete target or escape justifies giving up central influence?",
                        $"On {dst} the knight has only {Squares.Count(p => Sees(after, to, p))} possible destinations before accounting for other pieces.");
                else if (kind is 'N' or 'B' && from.Y == home && to.Y != home)
                {
                    var controlled = Centre.Where(p => Sees(after, to, p)).Select(PositionToSquare).ToArray();
                    Add(80 + controlled.Length, "Develop with purpose", "Which back-rank minor piece could join the game?",
                        "A useful developing move gives the piece a job. Look for a central square to guard or a target to attack.",
                        "Compare two routes for the same piece. Can a pawn chase it away while gaining space?",
                        controlled.Length > 0 ? $"The {name} joins play and eyes {string.Join(" and ", controlled)}."
                            : $"The {name} leaves {src}, freeing a back-rank square.",
                        Centre.Where(p => Sees(after, to, p)).ToArray());
                }
                if (kind == 'R' && !Squares.Any(p => p.X == to.X && At(after, p) is 'P' or 'p')
                    && from.X != to.X)
                    Add(94, "Own an open file", "Can a rook find a file with no pawns on it?",
                        "Scan each file from bottom to top. Ignore pieces for a moment and count only pawns.",
                        "The file is a route, not a destination. Which entry square can the opponent contest?",
                        $"The {dst[0]}-file is free of pawns. Your rook now has a route to investigate.");
                if (kind == 'R' && to.Y == (white ? 6 : 1) && from.Y != to.Y)
                    Add(101, "Invade the seventh", "Can a rook reach the enemy pawn rank?",
                        "Look for a route behind the opposing pawns, where a rook can attack sideways.",
                        "Check how the rook gets out again. Is there a safe retreat or a second rook to follow?",
                        $"The rook enters on {dst}. Look across rank {dst[1]} for targets.");
                if (kind == 'P' && Centre.Contains(to))
                    Add(81, "Claim the centre", "Can a pawn take a central square?",
                        "Look at d4, e4, d5 and e5. Which pawn can put a footprint there?",
                        "A central pawn also leaves squares behind. Compare the diagonal it opens with the squares it stops defending.",
                        $"A pawn occupies {dst} and controls {string.Join(" and ", Squares.Where(s => Sees(after, to, s)).Select(PositionToSquare))}.");
                if (kind == 'P' && !candidate.IsPromotion && !opening &&
                    (endgame || (white ? to.Y >= 5 : to.Y <= 2)))
                {
                    bool Ahead(Position p) => white ? p.Y > to.Y : p.Y < to.Y;
                    if (!Squares.Any(p => Ahead(p) && Math.Abs(p.X - to.X) <= 1 && At(after, p) == (white ? 'p' : 'P'))
                        && !Squares.Any(p => Ahead(p) && p.X == to.X && At(after, p) == piece))
                        Add(98, "Push a passer", "Can you advance a pawn with no enemy pawns ahead on its file or its neighbours?",
                            "Scan three files at a time. Only opposing pawns in front can challenge a passer directly.",
                            "Count the steps to promotion, then the defender's route to the blockade square. A passed pawn can still be stopped.",
                            $"The pawn on {dst} is passed. Its promotion square is {dst[0]}{(white ? 8 : 1)}.");
                }
                if (kind == 'K' && endgame && !candidate.IsCastling)
                {
                    int Distance(Position p) => Math.Abs(2 * p.X - 7) + Math.Abs(2 * p.Y - 7);
                    if (Distance(to) < Distance(from))
                        Add(87, "Activate the king", "Can the king get closer to the centre?",
                            "With fewer pieces on the board, the king can help fight for squares itself.",
                            "Check which king will reach the critical pawn first. Does centralising give up the opposition?",
                            $"The king is closer to the centre on {dst}.");
                }
                if (givesCheck)
                    Add(76, "Force a reply", "Can you give check?", "Trace the king's rank, file, diagonals and knight jumps.",
                        "Compare how many replies each check allows. A check that improves the defending king may help the wrong side.",
                        $"{san} gives check and leaves {replies.Length} legal {(replies.Length == 1 ? "reply" : "replies")}.");
                if (capturedValue > 0 && !candidate.IsEnPassant)
                    Add(capturedValue >= 5 ? 105 : 72, "Count the exchange", "Which enemy piece or pawn can you take?",
                        "Count attackers and defenders on the target. Include pieces hidden behind the first attacker.",
                        "Imagine the last capture first. Who will be left on the square, and is there a stronger in-between check?",
                        $"The {name} takes the {Name(At(before, to))} on {dst}.");
                if (kind != 'K' && !candidate.IsPromotion)
                {
                    var friend = Squares.Where(p => At(after, p) != ' ' && char.IsUpper(At(after, p)) == white &&
                        At(after, p) is not ('K' or 'k') && p != to && Sees(after, to, p) && !Sees(before, from, p))
                        .OrderByDescending(p => Value(At(after, p))).ToArray();
                    if (friend.Length > 0)
                    {
                        string ally = $"{Name(At(after, friend[0]))} on {PositionToSquare(friend[0])}";
                        Add(62, "Add a defender", "Can you give a friendly piece or pawn a new defender?",
                            "Look for a square where a piece can support a teammate it cannot reach yet.",
                            "Giving one unit a defender may leave another loose. Compare the squares covered before and after.",
                            $"The {name} on {dst} now covers the {ally}.", friend[0]);
                    }
                }
                if (kind == 'N' && (white ? to.Y >= 4 : to.Y <= 3))
                {
                    var guards = Squares.Where(p => At(after, p) == (white ? 'P' : 'p') && Sees(after, p, to)).ToArray();
                    bool pawnCanChase = Squares.Any(p => At(after, p) == (white ? 'p' : 'P')
                        && Math.Abs(p.X - to.X) == 1 && (white ? p.Y > to.Y : p.Y < to.Y));
                    if (guards.Length > 0 && !pawnCanChase)
                        Add(108, "Build an outpost", "Where can a knight settle beyond the centre without a pawn chasing it?",
                            "Look for a square guarded by your pawn and beyond the reach of both neighbouring enemy pawns.",
                            "Find the piece that could exchange the knight. Decide whether the pawn recapture would create a passer or a target.",
                            $"The pawn on {PositionToSquare(guards[0])} supports {dst}. No enemy pawn on a neighbouring file can advance to challenge it.", guards);
                }
                if (kind == 'P' && !candidate.IsPromotion && capturedValue == 0)
                {
                    var contact = targets.Where(p => Value(At(after,p)) == 1).ToArray();
                    if (contact.Length > 0)
                    {
                        string point = PositionToSquare(contact[0]);
                        Add(96, "Change the pawn structure", "Which pawn advance could force a decision about the centre or a flank?",
                            $"Look for a pawn lever against {point}. Compare the open lines after a trade with the space gained if the tension stays.",
                            $"Trace both recaptures after contact on {point}. Which file would each side rather open, and which square loses pawn cover?",
                            $"The pawn on {dst} challenges {point}. Advancing it gives up control of the squares it attacked from {src}.", contact);
                    }
                }
                if (kind is 'N' or 'B' or 'R' && to.X == 3)
                {
                    var front = Sq(3, to.Y + (white ? 1 : -1));
                    if (front.Y is >= 1 and <= 6 && At(after, front) == (white ? 'p' : 'P') &&
                        !Squares.Any(p => p.X is 2 or 4 && At(after, p) == (white ? 'p' : 'P')))
                        Add(110, "Blockade the isolated pawn", "How can you stop the isolated d-pawn without trading it off?",
                            "Put a piece in front of the pawn. The pawn cannot drive that piece away by itself.",
                            "Compare a blockade with a direct attack. Which exchange reduces the activity that compensates for the isolated pawn?",
                            $"The {name} on {dst} blocks the pawn on {PositionToSquare(front)}. There is no neighbouring pawn to dislodge it.", front);
                }
                if (ideas.Count == 0)
                    Add(20, "Think one turn ahead", "Choose a move and predict the opponent's next idea.",
                        $"Start with the {name} on {src}. Which squares does it want to reach?",
                        "Compare your candidate with a waiting move. What would you be giving the opponent time to do?",
                        $"The {name} reaches {dst}. Check the squares it no longer covers.");
                if (replies.Length == 0 && !mate) risk = "This leaves no legal reply, but the king is not in check: stalemate.";
                var newControl = Centre.Where(p => Sees(after, to, p) && !Sees(before, from, p)).ToArray();
                string landed = Name(At(after, to));
                var lostControl = Centre.Where(p => Sees(before, from, p) && !Sees(after, to, p)).ToArray();
                var cover = Squares.Where(p => p != to && At(after, p) != ' ' && char.IsUpper(At(after, p)) == white
                    && Sees(after, to, p) && !Sees(before, from, p)).OrderByDescending(p => Value(At(after, p))).ToArray();
                string difference = valuable.Length > 0 ? $"From {dst}, notice the pressure on the {Name(At(after, valuable[0]))} at {PositionToSquare(valuable[0])}."
                    : newControl.Length > 0 ? $"The {landed} now eyes {string.Join(" and ", newControl.Select(PositionToSquare))}."
                    : cover.Length > 0 ? $"From {dst} it also covers the {Name(At(after, cover[0]))} on {PositionToSquare(cover[0])}."
                    : lostControl.Length > 0 ? $"The {name} stops covering {PositionToSquare(lostControl[0])}."
                    : "";
                attempts.Add(new(ToUciMove(candidate), san, name, from, to, ideas, counter, follow, risk, difference, replyIdea,
                    replies.Length, replies.FirstOrDefault(m => m.NewPosition == to ||
                        (m.IsEnPassant && m.NewPosition.X == to.X && m.OriginalPosition.Y == to.Y))?.San ?? "",
                    replies.FirstOrDefault(m => m.IsCheck || m.IsMate)?.San ?? "",
                    replies.FirstOrDefault(m => m.IsEnPassant || At(after, m.NewPosition) != ' ')?.San ?? ""));
            }

            // Prefer a clean illustration. A tactical warning is not a verdict on a sacrifice.
            bool cleanAlternative = attempts.Any(a => a.Risk.Length == 0 && !RimDevelopment(a));
            var choices = attempts.Where(a => !cleanAlternative || !RimDevelopment(a))
                .SelectMany(a => a.Ideas.Select(i => new Lesson(i, a)))
                .Where(l => l.Example.Risk.Length == 0 || check || attempts.All(a => a.Risk.Length != 0))
                .Where(l => !check || l.Idea.Priority >= 150)
                .OrderByDescending(l => l.Idea.Priority - (l.Example.Risk.Length > 0 ? 85 : 0))
                .ThenByDescending(l => l.Example.Uci.EndsWith('q'))
                .ThenBy(l => l.Example.Replies)
                .ThenBy(l => l.Example.Uci, StringComparer.Ordinal)
                .DistinctBy(l => l.Idea.Title).Take(5).ToList();
            return new(fen, side, null, attempts, choices, "") { Plans = Plans(before, legal) };
        }
    }
}
