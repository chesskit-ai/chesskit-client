using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal sealed record Decision(ImportedGame Game,int Index,string Fen,bool White,string[] Topics,double Drop)
    {
        public string Number=>ChessNotation.Turn(Game.Fen,Index+1).Number+(White?". ":"... ");
        public string Played=>Game.San[Index];
        public string Opponent=>Game.Name(!White);
        public string Source=>Game.Fen+(Index==0?"":" moves "+string.Join(" ",Game.Uci.Take(Index)));
    }
    internal sealed record Pattern(string Title,Decision[] Rows,int Games,int ErrorGames,int Errors,int Clean)
    {
        public bool Weak=>Rows.Length>=6&&ErrorGames>=3&&Errors*5>=Rows.Length;
        public bool Strong=>Games>=3&&Rows.Length>=10&&Clean*100>=85*Rows.Length&&Errors*10<=Rows.Length&&ErrorGames<2;
        public string Insight()
        {
            // Only contrast subgroups with repeated observations on both sides.
            var contrasts=Rows.SelectMany(d=>d.Topics).Where(t=>t!=Title).Distinct().Select(t=>
            {
                var inside=Rows.Where(d=>d.Topics.Contains(t)).ToArray();
                var outside=Rows.Where(d=>!d.Topics.Contains(t)).ToArray();
                int Hits(Decision[] a)=>a.Count(d=>Strong?d.Drop<2:d.Drop>=5);
                int hits=Hits(inside);
                double excess=hits/(inside.Length+2d)-Hits(outside)/(outside.Length+2d);
                bool enough=inside.Length>=5&&outside.Length>=5&&inside.Where(d=>Strong?d.Drop<2:d.Drop>=5)
                    .Select(d=>d.Game).Distinct().Count()>=3;
                return (t,excess,enough,hits,n:inside.Length);
            }).Where(x=>x.enough&&x.excess>=.1).OrderByDescending(x=>x.excess).ToArray();
            if((Weak||Strong)&&contrasts.Length>0)
            {
                var c=contrasts[0];
                return $"{c.t}: {c.hits}/{c.n} {(Strong?"clean decisions":"decisions lost 5+ points")}. "+TrainingData.Advice(c.t);
            }
            return TrainingData.Advice(Title);
        }
        public string Kind=>Weak?"Train":Strong?"Strength":"Observe";
    }
    internal sealed record TrainingData(Decision[] Decisions,Pattern[] Patterns,int? Elo)
    {
        internal static string Advice(string title)=>title switch
        {
            "In check"=>"List escapes, blocks and captures. For each, look for a second check or a loose piece before choosing.",
            "After a capture"=>"Before recapturing, test one forcing move elsewhere. Compare the final defenders after the exchange, not just the first trade.",
            "Holding an edge"=>"Find the opponent's most active reply first. Compare a trade with keeping your active piece. Which leaves fewer ways back?",
            "Under pressure"=>"Look for a forcing counter-threat before defending passively. Compare the worst ending you can hold after each trade.",
            "Opening"=>"Before moving a developed piece again, compare a central break with getting your king safe. Check which reply wins time.",
            "Endgame"=>"Mark both kings' entry squares. Count pawn races with each side moving first, then test whether a trade changes the count.",
            "Recapture available"=>"Calculate taking back now, then look for an in-between check. Compare the last piece left on the exchange square.",
            "Checks available"=>"Compare a forcing check with a quiet move. Where does their king go, and which of your pieces improves after the reply?",
            "Quiet replies"=>"After a quiet move, ask what changed: a file opened, a defender left, or a pawn break became possible. Name the threat before choosing your plan.",
            _=>"Choose two candidate plans. Name the pawn break or exchange each prepares, then calculate the opponent's most disruptive reply."
        };

        // A position is one observation even if it recurs in another game.
        // Count comparable opportunities, not just the errors that reached the drill queue.
        public static TrainingData Build(ImportedGame[] games,string player,int? elo,CancellationToken cancel)
        {
            var seen=new HashSet<string>();
            var rows=new List<Decision>();
            foreach(var game in games)
            {
                bool white=game.Name(true).Equals(player,StringComparison.OrdinalIgnoreCase);
                if(white==game.Name(false).Equals(player,StringComparison.OrdinalIgnoreCase))continue;
                var scores=game.TrainingScores??game.Eval;
                if(scores.All(s=>s==null))continue;
                var board=ChessBoard.LoadFromFen(game.Fen,AutoEndgameRules.None);
                for(int i=0;i<game.San.Length;i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var legal=board.Moves(false,true);
                    var played=legal.FirstOrDefault(m=>ToUciMove(m)==game.Uci[i])??throw new InvalidDataException("Could not replay "+game.San[i]);
                    if(i>0&&legal.Length>1&&(board.Turn==PieceColor.White)==white&&scores[i-1] is double before&&scores[i] is double after&&
                        double.IsFinite(before)&&double.IsFinite(after)&&Math.Abs(before)<4)
                    {
                        string fen=board.ToFen();
                        var fields=fen.Split(' ');
                        if(fields[3]!="-"&&!legal.Any(m=>ToUciMove(m)[2..4]==fields[3]&&FormatMoveText(m).Contains('x')))
                            fields[3]="-";
                        if(seen.Add(string.Join(" ",fields.Take(4))))
                        {
                            int sign=white?1:-1;
                            var drop=Math.Max(0,ReviewScoring.WinPercent(sign*before)-ReviewScoring.WinPercent(sign*after));
                            var previous=game.San[i-1];
                            var topics=new List<string>{ReviewInsights.Stages[ReviewInsights.Phase(fen)]};
                            if(previous.EndsWith('+'))topics.Add("In check");
                            if(previous.Contains('x'))
                            {
                                topics.Add("After a capture");
                                if(legal.Any(m=>FormatMoveText(m).Contains('x')&&ToUciMove(m)[2..4]==game.Uci[i-1][2..4]))
                                    topics.Add("Recapture available");
                            }
                            if(legal.Any(m=>FormatMoveText(m).EndsWith('+')||FormatMoveText(m).EndsWith('#')))
                                topics.Add("Checks available");
                            if(previous.IndexOfAny(['x','+','#','='])<0)topics.Add("Quiet replies");
                            if(sign*before>=1.5)topics.Add("Holding an edge");
                            if(sign*before<=-1.5)topics.Add("Under pressure");
                            rows.Add(new(game,i,fen,white,topics.ToArray(),drop));
                        }
                    }
                    board.Move(played);
                }
            }
            var patterns=rows.SelectMany(r=>r.Topics.Select(t=>(t,r))).GroupBy(x=>x.t).Select(group=>{
                var sample=group.Select(x=>x.r).ToArray();
                var errors=sample.Where(r=>r.Drop>=5).ToArray();
                return new Pattern(group.Key,sample,sample.Select(r=>r.Game).Distinct().Count(),
                    errors.Select(r=>r.Game).Distinct().Count(),errors.Length,sample.Count(r=>r.Drop<2));
            }).OrderByDescending(p=>p.Weak).ThenByDescending(p=>p.Strong)
              .ThenByDescending(p=>p.Weak?p.Errors/(double)(p.Rows.Length+5):p.Rows.Length).ToArray();
            return new(rows.ToArray(),patterns,elo);
        }

        public Decision[] Queue(string? topic)
        {
            var priorities=Patterns.Where(p=>p.Weak).Select(p=>p.Title).ToHashSet();
            // The profile Elo steers the order, never the grade or engine strength.
            double desired=Elo switch { <1800=>22, >=2200=>8, _=>13 };
            double Rank(Decision d)=>(d.Topics.Any(priorities.Contains)?0:8)+Math.Abs(d.Drop-desired);
            return Decisions.Where(d=>d.Drop>=5&&(topic==null||d.Topics.Contains(topic)))
                .GroupBy(d=>d.Game).SelectMany(g=>g.OrderBy(Rank).Select((d,i)=>(d,i)))
                .OrderBy(x=>x.i).ThenBy(x=>Rank(x.d)).Select(x=>x.d).ToArray();
        }
    }

    internal sealed record PuzzleStep(string Fen,string Move,string San,string[] Line,string[] Notation,string Explanation,double Gap);
    internal sealed record PersonalPuzzle(Decision From,PuzzleStep First,PuzzleStep? Follow,string Refutation,double Loss);
    internal static async Task<PersonalPuzzle?> VerifyPuzzle(PracticeEngine engine,Decision item,int? elo,CancellationToken cancel)
    {
        async Task<(PuzzleStep Step,double Chance)?> Find(string fen,string position)
        {
            var board=ChessBoard.LoadFromFen(fen);
            if(board.IsEndGame||board.Moves(false,true).Length<2)return null;
            string? first=null;
            foreach(int depth in new[]{12,15})
            {
                var response=await engine.Search(position,"depth "+depth,0,true,cancel,2).ConfigureAwait(false);
                var pv=response.Lines;
                if(pv.Length!=2||pv.Any(v=>v.Depth!=depth||v.Line.Length==0)||response.Move!=pv[0].Line[0]||
                    pv[0].Line[0]==pv[1].Line[0]||pv[0].Chance<15||pv[0].Chance-pv[1].Chance<4||
                    (first!=null&&first!=response.Move))return null;
                if(first==null){first=response.Move;continue;}
                var line=pv[0].Line.Take(5).ToArray();
                var (notation,idea)=DescribeLine(fen,line[0],line.Skip(1));
                if(notation.Length!=line.Length)return null;
                return (new(fen,response.Move,notation[0],line,notation,idea,pv[0].Chance-pv[1].Chance),pv[0].Chance);
            }
            return null;
        }
        var original=item.Game.Uci[item.Index];
        if(await Find(item.Fen,item.Source) is not {} start||start.Step.Move==original)return null;
        var played=await engine.Search(item.Source,"depth 15 searchmoves "+original,0,true,cancel,2).ConfigureAwait(false);
        var actual=played.Lines.FirstOrDefault();
        if(actual==null||actual.Depth!=15||played.Move!=original||actual.Line.FirstOrDefault()!=original||start.Chance-actual.Chance<5)return null;
        var bad=DescribeLine(item.Fen,original,actual.Line.Skip(1).Take(3));
        if(bad.Line.Length<2)return null;
        PuzzleStep? follow=null;
        if(elo>=2000&&start.Step.Line.Length>=3)
        {
            var b=ChessBoard.LoadFromFen(item.Fen);
            foreach(string token in start.Step.Line.Take(2))b.Move(ResolveMoveTokenForBoard(b,token)!);
            var position=item.Source+(item.Index==0?" moves ":" ")+string.Join(" ",start.Step.Line.Take(2));
            if(await Find(b.ToFen(),position) is {} next&&next.Step.Move==start.Step.Line[2])follow=next.Step;
        }
        return new(item,start.Step,follow,string.Join(" ",bad.Line),start.Chance-actual.Chance);
    }
}
