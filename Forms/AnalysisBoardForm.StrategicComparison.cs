using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private sealed record PlanComparison(string Kind, Scene[] Scenes, HistoryEntry[][] Lines, bool Tested)
    {
        public string? Frame { get; init; }
        public bool BoardOnly { get; init; }
    }

    private static partial class PositionTutor
    {
        // Keep the search boundary separate from the lesson rules. The same
        // Stockfish packet can then exercise this and the browser implementation.
        private sealed record Choice(HistoryEntry[] Line, ChessBoard Board, Reading Row, Move[] Replies,
            Position From, Position To, char Piece, bool Lever)
        {
            public string San => Line[1].MoveText;
        }
        private sealed record Challenge(Move Push, Move? Prep, Position? Loose, int Index);
        private sealed record Evidence(HistoryEntry[] Line, Reading Row, int Start);

        private static Choice? ReadChoice(string fen, Reading r)
        {
            if (r.Depth < 9 || !double.IsFinite(r.Score) || Math.Abs(r.Score) >= 100 || r.Moves.Length < 3 || r.Moves[0].Length != 4) return null;
            var line = Continue([new HistoryEntry { Fen = fen }], 0, r.Moves.Take(6));
            if (line == null || line.Length < 4 || line[1].LastMoveFrom is not Position from || line[1].LastMoveTo is not Position to) return null;
            var b = ChessBoard.LoadFromFen(line[1].Fen, AutoEndgameRules.All);
            if (b.IsEndGame) return null;
            char p = At(b, to);
            bool lever = char.ToUpperInvariant(p) == 'P' && from.X == to.X &&
                Squares.Any(s => At(b, s) == (p == 'P' ? 'p' : 'P') && Sees(b, to, s));
            return new(line, b, r, b.Moves(false, true), from, to, p, lever);
        }

        private static bool Enemy(char p, char q) => q != ' ' && char.IsUpper(p) != char.IsUpper(q);
        private static ChessBoard PlayCopy(ChessBoard b, Move m)
        {
            var next = ChessBoard.LoadFromFen(b.ToFen(), AutoEndgameRules.All);
            next.Move(m);
            return next;
        }

        private static Challenge? PressureTest(Choice a, Choice b, bool shared)
        {
            bool Push(Move m) => char.ToUpperInvariant(At(a.Board,m.OriginalPosition)) == 'P' &&
                m.OriginalPosition.X == m.NewPosition.X && !m.IsPromotion;
            bool Common(Move m) => b.Replies.Any(t => ToUciMove(m) == ToUciMove(t));
            var pushes = a.Replies.Where(m => Push(m) && Common(m)).OrderBy(ToUciMove, StringComparer.Ordinal).ToArray();
            int rank = 0;
            Challenge? best = null;
            foreach (var m in pushes)
            {
                var left = PlayCopy(a.Board,m);
                var right = PlayCopy(b.Board,b.Replies.First(r => ToUciMove(r) == ToUciMove(m)));
                if (left.IsEndGame || right.IsEndGame) continue;
                Position to = m.NewPosition;
                bool h1 = Sees(left,to,a.To), h2 = Sees(right,to,b.To);
                bool hit = Squares.Any(p => Enemy(At(left,to),At(left,p)) && Value(At(left,p)) > 1 && Sees(left,to,p));
                Position? loose = null;
                int index = -1;
                // Require a legal capture, not just a geometric attack by a pinned piece.
                foreach (var p in Squares.Where(s => Enemy(a.Piece,At(a.Board,s)) &&
                    Value(At(a.Board,s)) is > 1 and < 100 && Sees(a.Board,m.OriginalPosition,s))
                    .OrderBy(PositionToSquare,StringComparer.Ordinal))
                {
                    var x = left.Moves(false,true).Where(t => t.NewPosition == p).ToArray();
                    var y = right.Moves(false,true).Where(t => t.NewPosition == p).ToArray();
                    if ((x.Length == 0) == (y.Length == 0)) continue;
                    if (!(x.Length > 0 ? x : y).Any(t => t.OriginalPosition == (x.Length > 0 ? a.To : b.To))) continue;
                    loose = p;
                    index = x.Length > 0 ? 0 : 1;
                    break;
                }
                int score = (loose != null ? hit ? 120 : 100 : 0) + (h1 != h2 ? 45 : h1 && shared ? 35 : 0);
                if (score <= rank) continue;
                rank = score;
                best = new(m,null,loose,index);
            }
            if (best == null || best.Loose != null) return best;
            var target = best.Push.NewPosition;
            bool Guarded(ChessBoard board) => Squares.Any(p => Enemy(a.Piece,At(board,p)) && Sees(board,p,target));
            if (Guarded(a.Board) || Guarded(b.Board)) return best;
            return best with { Prep = pushes.FirstOrDefault(m => Sees(PlayCopy(a.Board,m),m.NewPosition,target)) };
        }

        private static async Task<Evidence[]?> TestBoth(Choice[] pair, Challenge test, Func<string,Task<Reading?>> probe)
        {
            var checks = new List<Evidence>();
            foreach (var c in pair)
            {
                var line = c.Line.Take(2).ToArray();
                if (test.Prep != null)
                {
                    var prep = Continue(line,1,[ToUciMove(test.Prep)]);
                    if (prep == null) return null;
                    var reply = await probe(prep[^1].Fen).ConfigureAwait(false);
                    if (reply == null || reply.Moves.Length == 0 || reply.Depth < 9 || Math.Abs(reply.Score) >= 100) return null;
                    var next = Continue(prep,2,[reply.Moves[0]]);
                    if (next == null) return null;
                    line = next;
                }
                var push = Continue(line,line.Length-1,[ToUciMove(test.Push)]);
                if (push == null || ChessBoard.LoadFromFen(push[^1].Fen,AutoEndgameRules.All).IsEndGame) return null;
                var row = await probe(push[^1].Fen).ConfigureAwait(false);
                if (row == null || row.Depth < 9 || !double.IsFinite(row.Score) || Math.Abs(row.Score) >= 100) return null;
                var evidence = Continue(push,push.Length-1,row.Moves.Take(6));
                if (evidence == null) return null;
                if (test.Index == checks.Count && (evidence[push.Length].LastMoveTo != test.Loose ||
                    evidence[push.Length].LastMoveFrom != c.To)) return null;
                checks.Add(new(evidence,row,push.Length));
            }
            return checks[0].Row.Depth == checks[1].Row.Depth ? checks.ToArray() : null;
        }

        private static string StrategicChange(ChessBoard root, Choice c, Choice other)
        {
            var b = c.Board;
            string dest = PositionToSquare(c.To), origin = PositionToSquare(c.From);
            string list(IEnumerable<Position> cells) => string.Join(" and ",cells.Select(PositionToSquare));
            bool pawn = char.ToUpperInvariant(c.Piece) == 'P';
            if (pawn)
            {
                var points = new List<string>();
                var targets = Squares.Where(p => Enemy(c.Piece,At(b,p)) && Value(At(b,p)) == 1 && Sees(b,c.To,p)).ToArray();
                if (targets.Length > 0) points.Add($"The pawn on {dest} attacks {list(targets)}.");
                var reach = Centre.Where(s => Sees(b,c.To,s)).ToArray();
                if (reach.Length > 0) points.Add((points.Count > 0 ? "It" : $"The pawn on {dest}") + $" covers {list(reach)}.");
                if (Squares.Count(s => s.X == c.To.X && At(b,s) == c.Piece) > 1)
                    points.Add($"You now have doubled pawns on the {dest[0]}-file.");
                if (c.To.X != c.From.X && !Squares.Any(s => s.X == c.From.X && At(b,s) == c.Piece))
                    points.Add($"The {origin[0]}-file no longer has a friendly pawn.");
                foreach (var p in Centre.Where(s => Sees(root,c.From,s) &&
                    !Squares.Any(q => At(b,q) != ' ' && !Enemy(c.Piece,At(b,q)) && Sees(b,q,s))))
                {
                    points.Add($"Your last guard of {PositionToSquare(p)} moved away.");
                    break;
                }
                if (points.Count > 0) return string.Join(" ",points);
            }
            if ((c.Piece == 'b' && origin == "f8" && b.ToFen().Split(' ')[2].Contains('k')) ||
                (c.Piece == 'B' && origin == "f1" && b.ToFen().Split(' ')[2].Contains('K')))
                return $"The bishop clears {origin} for kingside castling. Can the opponent gain time by attacking it on {dest}?";
            foreach (var p in Squares.Where(p => Enemy(c.Piece,At(b,p)) && Sees(b,c.To,p) && !Sees(root,c.From,p))
                .OrderBy(p => "KQRBNP".IndexOf(char.ToUpperInvariant(At(b,p)))).ThenByDescending(p => p.Y).ThenBy(p => p.X))
                return $"From {dest} the {Name(c.Piece)} now attacks the {Name(At(b,p))} on {PositionToSquare(p)}.";
            var squares = Centre.Where(p => Sees(b,c.To,p) && !Sees(other.Board,other.To,p)).ToArray();
            return squares.Length > 0 ? $"From {dest} the {Name(c.Piece)} covers {list(squares)}."
                : $"The {Name(c.Piece)} moves from {origin} to {dest}.";
        }

        private static string Consequence(HistoryEntry[] line, int start)
        {
            var r = line[start];
            var prior = ChessBoard.LoadFromFen(line[start-1].Fen);
            var b = ChessBoard.LoadFromFen(r.Fen);
            Position to = r.LastMoveTo!.Value;
            var p = At(b,to);
            var targets = Squares.Where(s=>Enemy(p,At(b,s)) && Value(At(b,s))>1 && Sees(b,to,s))
                .Select(PositionToSquare).Order(StringComparer.Ordinal).ToArray();
            if (r.MoveText.Contains('x'))
            {
                var taken = At(prior,to);
                var captured = taken == ' ' ? "pawn" : Name(taken);
                if (targets.Length>=2) return $"{r.MoveText} takes the {captured} and attacks {string.Join(", ",targets)}.";
                if (start+1<line.Length && line[start+1].LastMoveTo==to && line[start+1].MoveText.Contains('x'))
                    return $"{r.MoveText} is met by {line[start+1].MoveText}" +
                        (start+2<line.Length && line[start+2].LastMoveTo==to ? $" and then {line[start+2].MoveText}." : ".");
                return $"{r.MoveText} takes the {captured} on {PositionToSquare(to)}.";
            }
            if (r.LastMoveFrom == line[1].LastMoveTo && line[start-1].LastMoveTo is Position push &&
                push != r.LastMoveFrom && Sees(prior,push,r.LastMoveFrom!.Value))
                return $"The {Name(p)} spends another tempo in this line: {r.MoveText}.";
            if (r.MoveText.StartsWith("O-")) return $"The engine uses the time to castle with {r.MoveText}.";
            return $"One continuation is {string.Join(" ",line.Skip(start).Take(3).Select(x=>x.MoveText))}.";
        }

        // Test a delayed push after the engine's first reply. This establishes
        // a recapture, not that delaying is the best move.
        private static string? Replacement(Choice c, Challenge test, Position target)
        {
            var b=ChessBoard.LoadFromFen(c.Line[3].Fen,AutoEndgameRules.All);
            if (b.IsEndGame || At(b,target)!=At(c.Board,target) || At(b,c.To)!=c.Piece) return null;
            var push=b.Moves(false,true).FirstOrDefault(m=>ToUciMove(m)==ToUciMove(test.Push));
            if (push==null) return null;
            var advance=Advance(b,push);
            if (b.IsEndGame) return null;
            var take=b.Moves(false,true).FirstOrDefault(m=>m.OriginalPosition==c.To && m.NewPosition==target);
            if (take==null) return null;
            var capture=Advance(b,take);
            if (b.IsEndGame) return null;
            var back=b.Moves(false,true).FirstOrDefault(m=>m.NewPosition==target && m.OriginalPosition==c.Line[2].LastMoveTo);
            if (back==null) return null;
            string start=string.Join(" ",c.Line[1..4].Select(x=>x.MoveText));
            string piece=Name(At(b,back.OriginalPosition));
            return $"After {start}, try {advance.MoveText} again. Now {capture.MoveText} allows {FormatMoveText(back)}. The {piece} on {PositionToSquare(back.OriginalPosition)} took over the pawn’s job. That removes this tactic, not every possible reply.";
        }

        private static Move? Counterplay(Choice a, Choice b)
        {
            foreach (var c in new[]{a,b})
            {
                var m=c.Replies.FirstOrDefault(x=>ToUciMove(x)==c.Row.Moves[1]);
                if(m==null || Value(At(c.Board,m.OriginalPosition))!=1 || m.IsPromotion ||
                    m.OriginalPosition.X!=m.NewPosition.X ||
                    !(c==a?b:a).Replies.Any(x=>ToUciMove(x)==c.Row.Moves[1])) continue;
                var after=PlayCopy(c.Board,m);
                if(Squares.Any(p=>Enemy(At(after,m.NewPosition),At(after,p)) && Sees(after,m.NewPosition,p))) return m;
            }
            return null;
        }

        private static async Task<PlanComparison?> CompareEvidence(string fen, Reading[] rows, Func<string,Task<Reading?>> probe)
        {
            if (rows.Length < 2 || Math.Abs(rows[0].Score)>4.5 || ReadChoice(fen,rows[0]) is not Choice a) return null;
            Choice? b = null;
            var alternatives = new List<Choice>();
            bool shared = false, counter = false;
            foreach (var row in rows.Skip(1).Take(2))
            {
                if (row.Depth!=a.Row.Depth || Math.Abs(row.Score-a.Row.Score)>.650001 ||
                    ReadChoice(fen,row) is not Choice alt || a.Row.Moves[0]==row.Moves[0]) continue;
                alternatives.Add(alt);
                if (a.San.Contains('x') && a.To==alt.To && alt.San.Contains('x'))
                {
                    shared = true; counter = false;
                    b = alt;
                    break;
                }
                if ((b==null || counter) && (a.Lever || alt.Lever)) { b=alt; counter=false; }
                if (b==null && Counterplay(a,alt)!=null) { b=alt; counter=true; }
            }
            // If a former counter is no longer the top reply, test it as a
            // hypothetical only if both candidates remain in the final set.
            Move? earlier=null;
            if(b==null && a.Row.Depth>12 && a.Row.Reference is {Length:3} refs &&
                refs.All(r=>r.Depth==12&&Math.Abs(r.Score)<100) && Math.Abs(refs[0].Score)<=4.5 &&
                ReadChoice(fen,refs[0]) is Choice lead)
            {
                bool foundCounter=false;
                foreach(var row in refs.Skip(1))
                {
                    if(Math.Abs(row.Score-lead.Row.Score)>.650001||ReadChoice(fen,row) is not Choice alt||
                        lead.Row.Moves[0]==row.Moves[0])continue;
                    if(lead.Lever||alt.Lever||lead.San.Contains('x')&&alt.San.Contains('x')&&lead.To==alt.To)
                    { earlier=null;b=null;break; }
                    if(foundCounter||Counterplay(lead,alt) is not Move priorPush)continue;
                    foundCounter=true;
                    string[] moves=[lead.Row.Moves[0],row.Moves[0]];
                    if(!moves.Contains(a.Row.Moves[0]))continue;
                    var match=alternatives.FirstOrDefault(c=>moves.Contains(c.Row.Moves[0]));
                    if(match!=null&&a.Replies.Any(m=>ToUciMove(m)==ToUciMove(priorPush))&&match.Replies.Any(m=>ToUciMove(m)==ToUciMove(priorPush)))
                    { earlier=priorPush;b=match; }
                }
                counter=earlier!=null;
            }
            if (b==null) return await QuietPlans(fen,a,alternatives,probe).ConfigureAwait(false);
            Choice[] pair = [a,b];
            var root = ChessBoard.LoadFromFen(fen);
            var test = counter ? null : PressureTest(a,b,shared);
            bool response = test == null;
            if (response && (earlier??Counterplay(a,b)) is Move reply) test = new Challenge(reply,null,null,-1);
            var evidence = test==null ? null : await TestBoth(pair,test,probe).ConfigureAwait(false);
            if(counter && evidence==null)return earlier==null?null:await QuietPlans(fen,a,alternatives,probe).ConfigureAwait(false);
            var pivot = counter ? test!.Push.NewPosition : shared || a.Lever ? a.To : b.To;
            var target = PositionToSquare(pivot);
            string rival = SideName(a.Board);
            string push = evidence==null ? "" : PositionToSquare(test!.Push.NewPosition);
            string plan = (test?.Prep is Move prep ? PositionToSquare(prep.NewPosition)+" followed by " : "") + push;
            string heading = counter ? $"Can you meet {target}?" : shared ? $"Who belongs on {target}?" : $"When to break on {target}?";
            string question = evidence!=null ? response ?
                $"{rival} can play {push} against both. Predict where the pawn will make contact and compare your replies. Does either move let you keep the tension?" : test!.Loose is Position loose
                ? $"Before {rival} plays {push}, the pawn guards {PositionToSquare(loose)}. Which choice gives you a capture there after the push?"
                : Value(a.Piece)==1 && Value(b.Piece)==1 ? $"Suppose {rival} tries {plan}. Who can recapture on {push}? Look one exchange further before you decide."
                : $"Suppose {rival} tries {plan}. Where could the push gain time against a piece? Can you change that before it lands?"
                : shared ? Value(a.Piece)==1 && Value(b.Piece)==1
                    ? "Which pawn file would you clear? Check the lines to your queen and king before exchanging."
                    : "Could a pawn advance chase either piece after the exchange? Compare the central squares each one covers."
                : "Compare the pawn contact with the alternative. What does the opponent gain by exchanging or leaving the tension?";
            var marks = new List<Position>{pivot,a.From,b.From};
            if (evidence!=null) marks.Add(test!.Push.NewPosition);
            var scenes = new List<Scene>{new(heading,$"{a.San} or {b.San}? {question}",marks.Distinct().ToArray())};
            var lines = new List<HistoryEntry[]>();
            for(int i=0;i<2;i++)
            {
                var c=pair[i];
                var line=evidence?[i].Line ?? c.Line;
                int start=evidence?[i].Start ?? 3;
                string sample=string.Join(" ",line[1..start].Select(x=>x.MoveText));
                string effect=Consequence(line,start);
                string retreat=evidence!=null && test?.Prep!=null && line[3].LastMoveFrom==c.To ?
                    $" The {Name(c.Piece)} leaves {PositionToSquare(c.To)} before the push." : "";
                string text=$"{StrategicChange(root,c,pair[1-i])} {sample}. {effect}{retreat}";
                scenes.Add(new(c.San+" / "+(evidence!=null ? "Test "+plan : "Engine line"),text,[c.From,c.To],true,
                    string.Join("  ",line.Skip(1).Select(x=>x.MoveText))));
                lines.Add(line);
            }

            // Root and probe both have the original mover on turn. Display
            // White's scores, but assess the cost of the push for the opponent.
            double side=root.Turn==PieceColor.White ? 1 : -1;
            string detail=(earlier!=null?"Depth 12 suggested this test, not necessarily the strongest reply. ":"")+$"White scores at depth {a.Row.Depth}: {a.San} {Swing(side*a.Row.Score)} / {b.San} {Swing(side*b.Row.Score)}.";
            string point=Math.Abs(a.Row.Score-b.Row.Score)<=.300001 ? "The two moves score similarly. " :
                $"Stockfish leans toward {a.San} at this depth. ";
            string title="Compare the replies";
            var focus=new List<Position>{pivot};
            if(evidence!=null)
            {
                var costs=evidence.Select((e,i)=>(int)Math.Round(100*(e.Row.Score-pair[i].Row.Score))).ToArray();
                var better=costs[0]>costs[1] ? a : b;
                detail+=$" After the test at depth {evidence[0].Row.Depth}: {a.San} {Swing(side*evidence[0].Row.Score)} / {b.San} {Swing(side*evidence[1].Row.Score)}. The test is hypothetical, not a forced line.";
                focus.Add(test!.Loose ?? test.Push.NewPosition);
                if(test.Loose is Position square)
                {
                    var c=pair[test.Index];
                    string s=PositionToSquare(square);
                    title=$"Who takes over on {s}?";
                    point+=Replacement(c,test,square) ?? $"After {c.San} {push}, the {Name(c.Piece)} on {PositionToSquare(c.To)} can take on {s}. Could {rival} guard {s} another way before pushing?";
                }
                else if(costs.Min()>=80)
                {
                    title="Both pushes look expensive";
                    point+=$"Both continuations cost evaluation for {rival}. What preparation would change the exchange on {push}?";
                }
                else if(Math.Abs(costs[0]-costs[1])>=65)
                {
                    title="Timing matters on "+push;
                    point+=$"In these lines {plan} works less well for {rival} after {better.San}. What could {rival} change before advancing?";
                }
                else
                {
                    title="Is the push worth it?";
                    var left=evidence[0].Line[evidence[0].Start];
                    var right=evidence[1].Line[evidence[1].Start];
                    point+=evidence[0].Row.Moves[0]==evidence[1].Row.Moves[0] ?
                        $"Both lines use {left.MoveText} against {push}. What changes about the resulting position?" :
                        $"Compare the two responses to {push}: {left.MoveText} and {right.MoveText}. What does each leave defended?";
                }
            }
            else
            {
                var trade=pair.FirstOrDefault(c=>c.Line[2].MoveText.StartsWith("Qx") &&
                    c.Line[3].MoveText.Contains('x') && c.Line[2].LastMoveTo==c.Line[3].LastMoveTo &&
                    Value(At(c.Board,c.Line[2].LastMoveTo!.Value))==9);
                if(trade!=null && !(trade==a?b:a).Replies.Any(m=>ToUciMove(m)==trade.Row.Moves[1]))
                    point+=$"Only {trade.San} allows {trade.Line[2].MoveText} {trade.Line[3].MoveText}. Who benefits from taking the queens off?";
                else if(a.Row.Moves[1]==b.Row.Moves[1])point+=$"Both face {a.Line[2].MoveText}. Compare the resulting structure after {a.Line[3].MoveText} and {b.Line[3].MoveText}.";
                else point+=$"Compare {a.San} {a.Line[2].MoveText} with {b.San} {b.Line[2].MoveText}. Which reply would you most want to prevent?";
            }
            scenes.Add(new(title,point,focus.ToArray(),Detail:detail));
            return new(shared?"capture":counter?"counter":"break",scenes.ToArray(),lines.ToArray(),evidence!=null){BoardOnly=!shared&&!counter&&test==null};
        }
    }
}
