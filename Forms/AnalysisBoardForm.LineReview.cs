using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private sealed record LineReview(HistoryEntry[] Line, HistoryEntry[]? Alternative, string Finding,
        string Change, string Method, double? Candidate, string CandidateIdea);

    private static partial class PositionTutor
    {
        private static readonly SemaphoreSlim ReviewSlot = new(1, 1);
        private sealed record Reading(double Score, string[] Moves, int Depth)
        {
            public Reading[]? Reference { get; set; }
        }

        private static Reading[]? RootReference(UCIEngine engine)
        {
            var reference = new List<Reading>();
            foreach (string line in engine.CoachIteration(12,3))
            {
                var fields = line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                int pv = Array.IndexOf(fields,"pv"), score = Array.IndexOf(fields,"score");
                if (score < 0 || score+2 >= pv || fields[score+1]!="cp" ||
                    !int.TryParse(fields[score+2],out int cp) || pv+3>=fields.Length) return null;
                reference.Add(new(cp/100.0,fields.Skip(pv+1).Take(5).Select(x=>x.Trim()).ToArray(),12));
            }
            return reference.Count==3 ? reference.ToArray() : null;
        }
        private sealed record Pivot(int Ply, double Weight, HistoryEntry[] Line, string Why);

        public static async Task<(bool Accepted, string[] Replies)?> CheckAlternative(
            string fen, string child, string? path, CancellationToken token)
        {
            var reads = await Search([ChessBoard.LoadFromFen(fen, AutoEndgameRules.All),
                ChessBoard.LoadFromFen(child, AutoEndgameRules.All)], path, token).ConfigureAwait(false);
            if (reads is not { Length: 2 }) return null;
            double before = reads[0].Score, after = -reads[1].Score;
            // Do not reward entering a forced mate just because win chances saturate.
            bool safe = (before < 100 || after >= 100) && (after > -100 || before <= -100);
            return (safe && ReviewScoring.WinPercent(before) - ReviewScoring.WinPercent(after) < 2, reads[1].Moves);
        }

        // A short, isolated local check. Never borrow or reconfigure a user's running search.
        private static async Task<Reading[]?> Search(ChessBoard[] positions, string? path, CancellationToken token, int lines = 1,
            Func<Reading[], Func<string,Task<Reading?>>, Task>? compare = null)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path) || !ReviewSlot.Wait(0, token)) return null;
            try
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
                budget.CancelAfter(6500);
                using var engine = new UCIEngine(path);
                if (!await engine.StartAsync().ConfigureAwait(false)) return null;
                budget.Token.ThrowIfCancellationRequested();
                foreach (var option in new[] { "Threads value 1", "Hash value 16", $"MultiPV value {lines}" })
                    await engine.SendCommandAsync("setoption name " + option).ConfigureAwait(false);
                if (!await engine.EnsureReadyAsync().ConfigureAwait(false)) return null;
                var reads = new List<Reading>();
                foreach (var b in positions)
                {
                    budget.Token.ThrowIfCancellationRequested();
                    if (b.IsEndGame)
                    {
                        reads.Add(new(Checked(b) && b.Moves(false, true).Length == 0 ? -100 : 0, [], 0));
                        continue;
                    }
                    // Finish a complete MultiPV iteration where possible; don't mix
                    // scores from different depths when time runs out mid-iteration.
                    var result = await engine.GetBestMoveAsync(b.ToFen(), lines == 1 ? 180 : 900,
                        lines == 1 ? 0 : 15, budget.Token).ConfigureAwait(false);
                    var main = result.Variations.FirstOrDefault(v => v.Rank == 1 && v.Moves.Count > 0);
                    if (!result.Success || main == null || main.ScoreUnavailable || main.Depth < 6 && main.MateIn == null) return null;
                    if (lines > 1 && result.BestMove != main.Moves[0]) return null;
                    foreach (var pv in result.Variations.OrderBy(v => v.Rank).Take(lines))
                    {
                        if (pv.Moves.Count == 0 || pv.ScoreUnavailable || pv.Depth != main.Depth) continue;
                        double score = pv.MateIn.HasValue ? Math.Sign(pv.MateIn.Value) * 100 : Math.Clamp(pv.Score, -50, 50);
                        reads.Add(new(score, pv.Moves.Take(6).ToArray(), pv.Depth));
                    }
                }
                if (compare != null && reads.Count >= 2)
                {
                    if (reads[0].Depth>12) reads[0].Reference=RootReference(engine);
                    int checkDepth = reads[0].Depth >= 15 ? 14 : 12;
                    bool single = false;
                    async Task<Reading?> Probe(string fen)
                    {
                        budget.Token.ThrowIfCancellationRequested();
                        if (!single)
                        {
                            await engine.SendCommandAsync("setoption name MultiPV value 1").ConfigureAwait(false);
                            if (!await engine.EnsureReadyAsync().ConfigureAwait(false)) return null;
                            single = true;
                        }
                        var result = await engine.GetBestMoveAsync(fen, 550, checkDepth, budget.Token).ConfigureAwait(false);
                        var pv = result.Variations.FirstOrDefault(v => v.Rank == 1);
                        if (!result.Success || pv == null || pv.Depth != checkDepth || pv.MateIn.HasValue || pv.ScoreUnavailable ||
                            pv.Moves.Count == 0 || result.BestMove != pv.Moves[0]) return null;
                        return new(pv.Score, pv.Moves.Take(6).ToArray(), pv.Depth);
                    }
                    try { await compare(reads.ToArray(), Probe).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { /* Keep the completed root. */ }
                }
                return reads.ToArray();
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                System.Diagnostics.Debug.WriteLine($"Coach local check: {ex.Message}");
                return null;
            }
            finally { ReviewSlot.Release(); }
        }

        private static HistoryEntry[]? Continue(HistoryEntry[] line, int ply, IEnumerable<string> uci)
        {
            var branch = line.Take(ply + 1).ToList();
            var board = ChessBoard.LoadFromFen(line[ply].Fen, AutoEndgameRules.All);
            foreach (string text in uci)
            {
                if (board.IsEndGame) break;
                var m = board.Moves(false, true).FirstOrDefault(m => ToUciMove(m) == text);
                if (m == null) return null;
                branch.Add(Advance(board, m));
            }
            return branch.Count > ply + 1 ? branch.ToArray() : null;
        }

        private static string SideName(ChessBoard board) => board.Turn == PieceColor.White ? "White" : "Black";
        private static int Balance(ChessBoard board) => Squares.Sum(s =>
        {
            char c = At(board, s);
            return char.IsUpper(c) ? Value(c) : -Value(c);
        });

        // Find an immediate resource even when the optional engine is unavailable.
        // A capture is only a warning: check all legal recaptures, not just geometric defenders.
        private static Pivot? Tactics(HistoryEntry[] line, int ply, ChessBoard board, Move[] moves)
        {
            if (moves.Any(m => m.IsMate && FormatMoveText(m) == line[ply + 1].MoveText)) return null;
            var mate = moves.FirstOrDefault(m => m.IsMate);
            if (mate != null)
                return new(ply, 1000, Continue(line, ply, [ToUciMove(mate)])!, "There is mate in one.");
            foreach (var take in moves.Where(m => Value(At(board, m.NewPosition)) >= 3)
                .OrderByDescending(m => Value(At(board, m.NewPosition)) - Value(At(board, m.OriginalPosition))))
            {
                if (line[ply + 1].MoveText == FormatMoveText(take)) continue;
                var alt = Continue(line, ply, [ToUciMove(take)])!;
                var after = ChessBoard.LoadFromFen(alt[^1].Fen, AutoEndgameRules.All);
                if (after.IsEndGame) continue;
                var replies = after.Moves(false, true);
                if (replies.Any(m => m.IsMate)) continue;
                int value = Value(At(board, take.NewPosition));
                bool recapture = replies.Any(m => m.NewPosition == take.NewPosition);
                if (recapture && value - Value(At(after, take.NewPosition)) < 2) continue;
                string piece = Name(At(board, take.NewPosition));
                string why = recapture ? $"Compare the value of the {piece} with the piece offered in return."
                    : $"The {piece} can be taken without a direct recapture. Check for an intermediate threat.";
                return new(ply, value, alt, why);
            }
            return null;
        }

        private static string Swing(double value) => Math.Abs(value) == 100
            ? value > 0 ? "mating attack" : "facing mate"
            : value.ToString("+0.00;-0.00;0.00", System.Globalization.CultureInfo.InvariantCulture);

        private static Pivot? ComparePly(HistoryEntry[] line, int ply, Reading[] reads)
        {
            var best = reads[ply];
            // UCI scores are relative to the mover. Negate the child's score *once*.
            double chosen = -reads[ply + 1].Score;
            double loss = best.Score - chosen;
            if (loss < .85 || best.Moves.Length == 0) return null;
            var alt = Continue(line, ply, best.Moves);
            if (alt == null || alt[ply + 1].MoveText == line[ply + 1].MoveText) return null;
            return new(ply, loss, alt, $"For the mover: {Swing(chosen)} after your choice vs {Swing(best.Score)} in the alternative.");
        }

        private static Plan[] Features(ChessBoard board) => board.IsEndGame ? [] : Plans(board, board.Moves(false, true));
        private static Plan? NewPlan(Plan[] before, Plan[] after) =>
            after.FirstOrDefault(p => p.Weight >= 60 && !p.Key.StartsWith("check:") && !before.Any(old => p.Key == old.Key));

        private static string Consequence(Plan[] before, Plan[] after)
        {
            var gain = NewPlan(before, after);
            if (gain != null) return gain.Evidence + " " + gain.Contest;
            var lost = before.FirstOrDefault(p => p.Weight >= 73 && p.Weight < 100 && !after.Any(q => q.Key == p.Key));
            if (lost != null)
                return $"Before: {lost.Evidence} That relationship has changed. " + (after.FirstOrDefault()?.Contest ?? "");
            var remains = after.FirstOrDefault();
            return remains == null ? "" : remains.Evidence + " " + remains.Contest;
        }

        // Compare the same threat in two sibling positions. This catches quiet
        // defensive moves that a material count or a list of checks cannot explain.
        private static string Counterfactual(ChessBoard played, ChessBoard alternative, HistoryEntry step)
        {
            if (alternative.IsEndGame || played.IsEndGame) return "";
            var responses = alternative.Moves(false, true);
            foreach (var hit in played.Moves(false, true).Where(m => m.IsMate || Value(At(played, m.NewPosition)) >= 3)
                .OrderByDescending(m => m.IsMate ? 100 : Value(At(played, m.NewPosition))))
            {
                var other = responses.FirstOrDefault(m => ToUciMove(m) == ToUciMove(hit));
                string square = PositionToSquare(hit.NewPosition);
                if (hit.IsMate && other?.IsMate != true)
                    return $"{step.MoveText} prevents {FormatMoveText(hit)}.";
                char target = At(played, hit.NewPosition);
                if (target == ' ') continue;
                if (target != At(alternative, hit.NewPosition))
                {
                    if (step.LastMoveFrom == hit.NewPosition && step.LastMoveTo is Position escape
                        && At(alternative, escape) == target && !responses.Any(m => m.NewPosition == escape))
                        return $"{step.MoveText} moves the {Name(target)} out of reach. In your line it falls to {FormatMoveText(hit)}.";
                    continue;
                }
                if (other == null)
                {
                    var from = hit.OriginalPosition;
                    if (At(played, from) == At(alternative, from) && At(played, from) is 'B' or 'b' or 'R' or 'r' or 'Q' or 'q')
                    {
                        int dx = hit.NewPosition.X - from.X, dy = hit.NewPosition.Y - from.Y;
                        for (int i = 1; i < Math.Max(Math.Abs(dx), Math.Abs(dy)); i++)
                        {
                            var through = Sq(from.X + i * Math.Sign(dx), from.Y + i * Math.Sign(dy));
                            if (At(alternative, through) == ' ') continue;
                            return $"{FormatMoveText(hit)} works in your line. After {step.MoveText}, the {Name(At(alternative, through))} on {PositionToSquare(through)} blocks the line to {square}.";
                        }
                    }
                    return $"{FormatMoveText(hit)} hits the {Name(target)} in your line. After {step.MoveText} that capture is unavailable.";
                }
                Move? Recapture(ChessBoard b, Move m)
                {
                    var copy = ChessBoard.LoadFromFen(b.ToFen(), AutoEndgameRules.All);
                    copy.Move(m);
                    return copy.IsEndGame ? null : copy.Moves(false, true).FirstOrDefault(r => r.NewPosition == m.NewPosition);
                }
                if (Recapture(played, hit) != null) continue;
                var back = Recapture(alternative, other);
                if (back != null)
                    return $"In your line {FormatMoveText(hit)} takes the {Name(target)} without a direct recapture. " +
                        $"After {step.MoveText}, {FormatMoveText(back)} would answer {FormatMoveText(other)} on {square}.";
            }
            return "";
        }

        private static string KingRay(ChessBoard board)
        {
            bool white = board.Turn == PieceColor.White;
            var king = Squares.Single(p => At(board, p) == (white ? 'K' : 'k'));
            var sources = Squares.Where(p => At(board, p) != ' ' && char.IsUpper(At(board, p)) != white && Sees(board, p, king));
            foreach (var p in sources)
            {
                string start = PositionToSquare(p), end = PositionToSquare(king);
                int distance = Math.Max(Math.Abs(p.X - king.X), Math.Abs(p.Y - king.Y));
                if (distance > 1 && At(board, p) is 'r' or 'R' or 'q' or 'Q' or 'b' or 'B')
                {
                    var ray = Enumerable.Range(1, distance - 1).Select(i => PositionToSquare(
                        Sq(p.X + i * Math.Sign(king.X - p.X), p.Y + i * Math.Sign(king.Y - p.Y))));
                    return $"The {Name(At(board, p))} on {start} reaches {end} through {string.Join(" and ", ray)}. There is no block or escape.";
                }
                return $"The {Name(At(board, p))} on {start} checks the king on {end} with no legal answer.";
            }
            return "";
        }

        private static string MoveReason(ChessBoard b, ChessBoard next, HistoryEntry step)
        {
            if (next.IsEndGame) return Checked(next) && next.Moves(false, true).Length == 0 ? "Checkmate." : "Draw.";
            if (step.LastMoveFrom is not Position from || step.LastMoveTo is not Position to) return "";
            char moved = At(next, to);
            bool friend(Position p) => char.IsUpper(At(b, p)) == char.IsUpper(At(b, from));
            var threats = Squares.Where(p => !friend(p) && p != to && Value(At(next, p)) is >= 3 and < 100
                && Sees(next, to, p) && !Sees(b, from, p)).OrderByDescending(p => Value(At(next, p))).ToArray();
            if (threats.Length != 0)
                return (Checked(next) ? "It gives check and attacks " : "It puts pressure on ") +
                    string.Join(" and ", threats.Take(2).Select(p => $"the {Name(At(next, p))} on {PositionToSquare(p)}")) + ".";
            if (At(b, to) != ' ' && !friend(to))
            {
                var reply = next.Moves(false, true).FirstOrDefault(m => m.NewPosition == to);
                return $"It takes the {Name(At(b, to))} on {PositionToSquare(to)}" +
                    (reply == null ? " without a direct recapture." : $"; include {FormatMoveText(reply)} in the exchange calculation.");
            }
            if (Checked(next)) return "The check forces a response before the other plan can continue.";
            if (step.MoveText.StartsWith("O-")) return "Castling changes the king's shelter and brings a rook towards the centre.";
            var cover = Squares.Where(p => p != to && p != from && friend(p) && Value(At(next, p)) is > 0 and < 100
                && Sees(next, to, p) && !Sees(b, from, p)).OrderByDescending(p => Value(At(next, p))).ToArray();
            if (cover.Length > 0)
                return $"From {PositionToSquare(to)} the {Name(moved)} now covers the {Name(At(next, cover[0]))} on {PositionToSquare(cover[0])}.";
            var uncovered = Squares.Where(p => p != from && p != to && At(b, p) != ' ' && friend(p)
                && Sees(b, from, p) && !Sees(next, to, p)).OrderByDescending(p => Value(At(b, p))).ToArray();
            if (uncovered.Length > 0 && !step.MoveText.StartsWith("O-"))
                return $"The {Name(moved)} leaves {PositionToSquare(from)} and stops covering {PositionToSquare(uncovered[0])}. Can another piece take over?";
            return "";
        }

        public static async Task<LineReview> ReviewLine(LessonSet set, HistoryEntry[] line, string? enginePath,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var boards = line.Select(e => ChessBoard.LoadFromFen(e.Fen, AutoEndgameRules.All)).ToArray();
            var reads = await Search(boards, enginePath, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var pivots = new List<Pivot>();
            for (int i = 0; i < line.Length - 1; i++)
            {
                token.ThrowIfCancellationRequested();
                var moves = boards[i].Moves(false, true);
                var pivot = reads == null || moves.Any(m => m.IsMate) ? Tactics(line, i, boards[i], moves) : null;
                if (reads != null && (pivot == null || pivot.Weight < 1000)) pivot = ComparePly(line, i, reads);
                if (pivot != null) pivots.Add(pivot);
            }

            var critical = pivots.MaxBy(p => p.Weight);
            var end = boards[^1];
            string result = end.IsEndGame ? (Checked(end) && end.Moves(false, true).Length == 0 ? "Checkmate." : "Draw.") : "";
            string finding;
            HistoryEntry[]? alternative = null;
            if (critical != null)
            {
                int i = critical.Ply;
                alternative = critical.Line;
                var step = alternative[i + 1];
                var altBoard = ChessBoard.LoadFromFen(step.Fen, AutoEndgameRules.All);
                string why = critical.Weight >= 1000 ? KingRay(altBoard) : Counterfactual(boards[i + 1], altBoard, step);
                if (why.Length == 0) why = MoveReason(boards[i], altBoard, step);
                if (why.Length == 0) why = NewPlan(Features(boards[i]), Features(altBoard))?.Evidence ?? "";
                string who = i % 2 == 1 ? "A tougher defence" : "Reconsider your move";
                string branch = string.Join(" ", alternative.Skip(i + 1).Select(e => e.MoveText));
                finding = $"{who} at ply {i + 1}: {SideName(boards[i])} can try {branch} instead of {line[i + 1].MoveText}. " +
                    (why.Length > 0 ? why + " " : "") + critical.Why;
                var other = pivots.Where(p => p.Ply % 2 != i % 2).MaxBy(p => p.Weight);
                if (other != null)
                    finding += $" Also compare {other.Line[other.Ply + 1].MoveText} with {line[other.Ply + 1].MoveText} at ply {other.Ply + 1}.";
            }
            else if (!end.IsEndGame)
            {
                string[] continuation = reads == null ? [] : reads[^1].Moves;
                if (continuation.Length == 0)
                {
                    var reply = end.Moves(false, true).OrderByDescending(m => m.IsMate ? 100 : Value(At(end, m.NewPosition)))
                        .FirstOrDefault(m => m.IsMate || m.IsCheck || At(end, m.NewPosition) != ' ');
                    if (reply != null) continuation = [ToUciMove(reply)];
                }
                alternative = Continue(line, line.Length - 1, continuation.Take(3));
                finding = reads == null ? "No immediate material warning in the moves entered." : "No large swing found in this short search.";
                if (alternative != null)
                {
                    var response = alternative[line.Length];
                    var reply = ChessBoard.LoadFromFen(response.Fen, AutoEndgameRules.All);
                    string sequence = string.Join(" ", alternative.Skip(line.Length).Select(e => e.MoveText));
                    finding += $" Now consider {sequence}. " + MoveReason(end, reply, response);
                }
            }
            else finding = "Your line ends the game.";

            var firstPlans = Features(boards[1]);
            string idea = NewPlan(set.Plans, firstPlans)?.Evidence ?? MoveReason(boards[0], boards[1], line[1]);
            int material = Balance(end) - Balance(boards[0]);
            string change = result.Length > 0 ? result : Consequence(set.Plans, Features(end));
            if (critical?.Weight >= 1000 && result.Length == 0)
                change = "Work backwards: which earlier move allowed the mating pattern, and which square needed protection?";
            if (material != 0 && result.Length == 0 && critical?.Weight != 1000)
                change = $"{(material > 0 ? "White" : "Black")} gains {Math.Abs(material)} in material over this line. " + change;
            if (critical != null && critical.Weight < 1000) change = "Your line: " + change;
            string method = reads == null ? "Board review only / immediate tactics" :
                $"Stockfish / short search / min depth {reads.Where(r => r.Depth > 0).Min(r => (int?)r.Depth) ?? 0}";
            return new(line, alternative, finding.TrimEnd(), change, method, reads == null ? null : -reads[1].Score, idea);
        }

        public static string ComparePlans(string side, LineReview first, LineReview second)
        {
            string a = first.Line[1].MoveText, b = second.Line[1].MoveText;
            string comparison = $"{a} or {b}?";
            if (first.Candidate is double x && second.Candidate is double y)
                comparison = $"{side}: {a} {Swing(x)} vs {b} {Swing(y)}. " +
                    (Math.Abs(x - y) < .45 ? "Close in this search." : $"Revisit the defence against {(x < y ? a : b)}.");
            if (first.CandidateIdea != second.CandidateIdea)
            {
                if (first.CandidateIdea.Length > 0) comparison += $"\n{a}: {first.CandidateIdea}";
                if (second.CandidateIdea.Length > 0) comparison += $"\n{b}: {second.CandidateIdea}";
            }
            return comparison;
        }
    }
}
