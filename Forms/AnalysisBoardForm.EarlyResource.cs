using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private static partial class PositionTutor
    {
        // Require two distinct reply witnesses and equal turn, rights and en passant.
        private static DecisionPrompt? CompareOrder(Choice[] moves,Reading[] lines,bool complete)
        {
            var a=moves[0];var b=moves[1];
            if(a.From==b.From||moves.Any(m=>m.San.StartsWith("O-")))return null;
            bool pawn=moves.Any(m=>Value(m.Piece)==1),king=moves.Any(m=>Value(m.Piece)==100);
            if(!pawn&&!king||!complete&&(!king||!moves.Any(m=>Value(m.Piece)==5)))return null;
            static string? Finish(Choice first,Move reply,Choice second)
            {
                var board=PlayCopy(first.Board,reply);
                if(board.IsEndGame)return null;
                var m=board.Moves(false,true).FirstOrDefault(t=>t.OriginalPosition==second.From&&t.NewPosition==second.To&&
                    Ordinary(t)&&!GivesCheck(t)&&!FormatMoveText(t).Contains('x'));
                if(m==null)return null;
                board.Move(m);
                var fields=board.ToFen().Split(' ');
                // Chess.js omits a nominal target without a legal en passant capture.
                if(fields[3]!="-"&&!board.Moves(false,true).Any(t=>Algebraic(t.NewPosition)==fields[3]&&
                    TypeAt(board,t.OriginalPosition)=='P'&&t.OriginalPosition.X!=t.NewPosition.X))fields[3]="-";
                return string.Join(" ",fields.Take(4));
            }
            var right=b.Replies.ToDictionary(ToUciMove);
            var left=a.Replies.OrderBy(ToUciMove,StringComparer.Ordinal).ToArray();
            var shared=new List<string>();
            foreach(var l in left)
            {
                if(!lines.Any(z=>z.Moves[1]==ToUciMove(l))||!right.TryGetValue(ToUciMove(l),out var r)
                   ||l.IsPromotion||GivesCheck(l)||GivesCheck(r)||FormatMoveText(l).Contains('x')||FormatMoveText(r).Contains('x'))continue;
                if(Finish(a,l,b) is string end&&end==Finish(b,r,a))shared.Add(FormatMoveText(l));
                if(shared.Count==2)break;
            }
            if(shared.Count<2)return null;
            string parent=$"After {shared[0]} or {shared[1]}, both move orders can reach the same setup. ";
            foreach(var l in left)
            {
                if(!right.TryGetValue(ToUciMove(l),out var r)||l.IsPromotion||FormatMoveText(l).EndsWith('#')||FormatMoveText(r).EndsWith('#'))continue;
                var src=l.OriginalPosition;var dst=l.NewPosition;string square=Algebraic(dst);
                var replies=new[]{l,r};int x=GivesCheck(l)?0:1;
                if(GivesCheck(l)!=GivesCheck(r)&&Value(moves[x].Piece)==100)
                {
                    var take=CapturesAt(PlayCopy(moves[x].Board,replies[x]),dst).FirstOrDefault(t=>t.OriginalPosition==moves[x].To);
                    if(take!=null)return new(0,"orderCheck","Can the check interrupt your plan?",
                        $"Compare the king’s reach. Is a check on {square} a reason to postpone the king move?",
                        parent+$"But after {moves[x].San} {FormatMoveText(replies[x])} you have {FormatMoveText(take)}. After {moves[1-x].San} the same {Name(At(a.Board,src))} move is not check. Count safe squares, not checks.",
                        new[]{a.To,b.To,src,dst}.Distinct().ToArray());
                }
                if(!complete||!pawn||At(a.Board,dst)==' '||At(a.Board,dst)!=At(b.Board,dst))continue;
                var takes=moves.Select((m,i)=>CapturesAt(PlayCopy(m.Board,replies[i]),dst)).ToArray();
                for(int i=0;i<2;i++)
                {
                    var take=takes[i].FirstOrDefault(t=>t.OriginalPosition==moves[i].To||t.OriginalPosition==moves[1-i].From);
                    if(take==null||takes[i].Length<=takes[1-i].Length||takes[1-i].Length==0||takes[1-i].Any(t=>t.OriginalPosition==take.OriginalPosition))continue;
                    return new(0,"orderExchange","What changes before the moves meet?",
                        $"Test the capture on {square} before you finish the setup. Which order keeps an extra recapture available?",
                        parent+$"{moves[i].San} {FormatMoveText(replies[i])} allows {FormatMoveText(take)}. With {moves[1-i].San} first, that recapture from {Algebraic(take.OriginalPosition)} is unavailable. Compare {FormatMoveText(takes[1-i][0])} instead.",
                        new[]{a.To,b.To,src,dst,take.OriginalPosition}.Distinct().ToArray());
                }
            }
            return null;
        }

        // Compare available resources, not the evaluation of a hypothetical continuation.
        private static DecisionPrompt? EarlyResource(Choice[] moves,Reading[] lines,bool complete)
        {
            if(moves.Any(m=>m.San.StartsWith("O-")))return null;
            static Move[] Sorted(ChessBoard b)=>b.IsEndGame?[]:b.Moves(false,true).OrderBy(ToUciMove,StringComparer.Ordinal).ToArray();
            static bool Quiet(Move m)=>Ordinary(m)&&!GivesCheck(m)&&!FormatMoveText(m).Contains('x');
            if(moves.FirstOrDefault(m=>m.San.EndsWith('+')) is Choice forcing)
            {
                if(!complete||moves.FirstOrDefault(m=>!m.San.EndsWith('+')) is not Choice quiet||Value(quiet.Piece)==1)return null;
                Move[]? Route(Choice c)
                {
                    var r=lines.First(l=>l.Moves[0]==c.Row.Moves[0]);
                    var t=c.Replies.FirstOrDefault(p=>ToUciMove(p)==r.Moves[1]);
                    if(t==null)return null;
                    var u=Sorted(PlayCopy(c.Board,t)).FirstOrDefault(p=>ToUciMove(p)==r.Moves[2]);
                    return u==null?null:[t,u];
                }
                var a=Route(forcing);var b=Route(quiet);
                if(a==null||b==null||b[1].OriginalPosition!=quiet.To||b[1].NewPosition==quiet.From||!Quiet(b[1])||forcing.Replies.Length<2)return null;
                var kept=Sorted(quiet.Board).Where(Quiet).Take(8).Where(m=>Sorted(PlayCopy(quiet.Board,m))
                    .Any(t=>ToUciMove(t)==ToUciMove(b[1])&&!FormatMoveText(t).Contains('x'))).Take(2).ToArray();
                if(kept.Length<2)return null;
                string other=FormatMoveText(kept.First(m=>ToUciMove(m)!=ToUciMove(b[0])));
                return new(0,"checkOrRoute","Force a reply or improve a piece?",
                    $"The check gives your opponent {forcing.Replies.Length} legal replies. Where could your {Name(quiet.Piece)} go next if you spent this tempo on {quiet.San} instead?",
                    $"{forcing.San} {FormatMoveText(a[0])} {FormatMoveText(a[1])} is one answer to the check. Compare {quiet.San} {FormatMoveText(b[0])} {FormatMoveText(b[1])}. The route to {Algebraic(b[1].NewPosition)} is also legal after {other}. Which position would you rather defend against?",
                    new[]{forcing.From,forcing.To,quiet.From,quiet.To,b[1].NewPosition}.Distinct().ToArray());
            }
            var evidence=lines.SelectMany(r=>r.Moves.Take(6).Where((_,i)=>i%2==1)).ToArray();
            DecisionPrompt? best=null;
            foreach(var l in moves[0].Replies.OrderBy(ToUciMove,StringComparer.Ordinal))
            {
                var r=moves[1].Replies.FirstOrDefault(m=>ToUciMove(m)==ToUciMove(l));
                if(r==null||l.IsPromotion||FormatMoveText(l).EndsWith('#')||FormatMoveText(r).EndsWith('#'))continue;
                int seen=evidence.Count(t=>t==ToUciMove(l));
                var src=l.OriginalPosition;var dst=l.NewPosition;string square=Algebraic(dst);
                var replies=new[]{l,r};
                char taken=At(moves[0].Board,dst);
                if(taken!=At(moves[1].Board,dst))continue;
                if(taken==' '&&TypeAt(moves[0].Board,src)=='Q'&&seen>0)
                {
                    for(int i=0;i<2;i++)
                    {
                        var a=moves[i];var b=moves[1-i];
                        if(Value(a.Piece)!=1||(seen<2&&!complete))continue;
                        var take=Sorted(PlayCopy(a.Board,replies[i])).FirstOrDefault(m=>m.OriginalPosition==a.To&&m.NewPosition==dst);
                        if(take==null||Sorted(PlayCopy(b.Board,replies[1-i])).Any(m=>m.NewPosition==dst))continue;
                        return new(0,"queenAccess","Deny the queen a landing square",
                            "Can the queen still use "+square+"? Compare the pawn's reach before committing to a piece move.",
                            $"{a.San} {FormatMoveText(replies[i])} allows {FormatMoveText(take)}. After {b.San} {FormatMoveText(replies[1-i])}, there is no immediate capture on {square}. Now look for the queen's next target.",
                            new[]{a.From,a.To,src,dst}.Distinct().ToArray());
                    }
                }
                if(!complete||taken==' '||!moves.Any(m=>Sees(m.Board,m.To,dst)))continue;
                var boards=moves.Select((m,i)=>PlayCopy(m.Board,replies[i])).ToArray();
                var takes=boards.Select(b=>Sorted(b).Where(t=>t.NewPosition==dst&&!t.IsPromotion).ToArray()).ToArray();
                if(takes.Any(ts=>ts.Length==0))continue;
                var own=takes.Select((ts,i)=>ts.FirstOrDefault(m=>m.OriginalPosition==moves[i].To)).ToArray();
                if(own.All(m=>m==null))continue;
                var backs=own.Select((m,i)=>m??takes[i][0]).ToArray();
                var types=backs.Select((t,i)=>TypeAt(boards[i],t.OriginalPosition)).ToArray();
                if(types[0]==types[1]||FormatMoveText(backs[0])==FormatMoveText(backs[1]))continue;
                bool both=own.All(m=>m!=null);
                int diff=Math.Abs(takes[0].Length-takes[1].Length);
                if(!both&&(diff==0||(seen==0&&diff<2&&!GivesCheck(l)&&!GivesCheck(r))))continue;
                int rank=(both?10:0)+3*seen+diff+(GivesCheck(l)?1:0);
                if(best!=null&&rank<=best.Rank)continue;
                var ends=boards.Select((z,i)=>PlayCopy(z,backs[i])).ToArray();
                var again=ends.Select(b=>Sorted(b).FirstOrDefault(m=>m.NewPosition==dst&&!m.IsPromotion)).ToArray();
                var marks=new List<Position>{src,dst,backs[0].OriginalPosition,backs[1].OriginalPosition};
                string consequence;
                if(again[0] is Move first&&again[1] is Move second&&FormatMoveText(first)==FormatMoveText(second))
                    consequence=$"In both examples {FormatMoveText(first)} is still possible. Compare the cost of giving up a {Name(types[0])} versus a {Name(types[1])} there.";
                else
                {
                    var focus=Squares.OrderBy(Algebraic,StringComparer.Ordinal).Where(p=>p!=dst&&TypeAt(ends[0],p)=='P'&&
                        OurMan(At(ends[0],p),char.IsUpper(moves[0].Piece))&&At(ends[1],p)==At(ends[0],p)&&Sees(ends[0],dst,p)!=Sees(ends[1],dst,p)).Take(1).ToArray();
                    if(focus.Length==0)continue;
                    int i=Sees(ends[0],dst,focus[0])?0:1;
                    consequence=$"From {square} the {Name(types[i])} covers the pawn on {Algebraic(focus[0])}; the {Name(types[1-i])} does not. What does that free you to do?";
                    if(again[0]==null)marks.Add(focus[0]);
                }
                best=new(rank,"choiceOfDefender","Choose who takes back",
                    $"Suppose the {Name(At(moves[0].Board,src))} takes on {square}. Which piece would you want there after the exchange? Check what it leaves behind.",
                    $"{moves[0].San} {FormatMoveText(l)} {FormatMoveText(backs[0])} or {moves[1].San} {FormatMoveText(r)} {FormatMoveText(backs[1])}. {consequence}",
                    marks.Distinct().ToArray());
            }
            return best;
        }
    }
}
