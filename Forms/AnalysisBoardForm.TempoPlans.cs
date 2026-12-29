using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private static partial class PositionTutor
    {
        private static string Sequence(PathStudy v,int n=3) => string.Join(" ",v.Steps.Take(n).Select(m=>m.San));
        private static bool Untouched(PathStudy v,Position t,int n,int start=0) =>
            v.Steps.Take(n).Skip(start).All(m=>m.From!=t&&m.To!=t&&(!m.Castle||t.Y!=m.From.Y||t.X is not (0 or 3 or 5 or 7)));
        private static string ListSquares(Position[] squares) => string.Join(", ",squares.Select(Algebraic));
        private static string ActionId(PlanStep step)=>Algebraic(step.From)+Algebraic(step.To);

        // A second pass when the longer-horizon comparisons have no evidence.
        // Every highlighted square belongs to the replay or a checked legal reply.
        private static QuietLesson? TempoLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var a=x.First;
            var b=y.First;
            var r=x.Reply;
            var s=y.Reply;
            var c=x.Steps[2];
            var d=y.Steps[2];
            var us=x.White;
            var op=Colour(!us);
            var first=x.Choice.Board;
            var second=y.Choice.Board;
            string prefix=Sequence(x),alt=Sequence(y),from=Algebraic(a.From),dest=Algebraic(a.To),end=Algebraic(c.To);
            string start=Algebraic(r.From),finish=Algebraic(r.To);
            string NewThreat(PlanStep step,int index,bool specify)
            {
                var after=step.After;
                var before=x.Steps[index-1].After;
                foreach(var t in Men(after))
                {
                    if(!OurMan(At(after,t),!us)||!Sees(after,step.To,t)||Sees(before,step.From,t))continue;
                    return (specify?$" From {Algebraic(step.To)} it":" It")+$" attacks the {Name(At(after,t))} on {Algebraic(t)}.";
                }
                return "";
            }
            for(int n=3;n<=Math.Min(5,x.Steps.Length);n++)
            {
                if(PositionKey(x.Steps[n-1].After)!=PositionKey(y.Steps[n-1].After))continue;
                var resource=x.Choice.Replies.Where(p=>!p.IsPromotion&&(At(first,p.NewPosition)!=' '||FormatMoveText(p).EndsWith('+'))&&
                    !y.Choice.Replies.Any(q=>ToUciMove(p)==ToUciMove(q))).OrderBy(ToUciMove,StringComparer.Ordinal).FirstOrDefault();
                return new("convergence","Where do the lines meet?", $"Compare the positions after {n} half-moves. Which intervening reply could make the order matter?",
                    $"{Sequence(x,n)} starts with {a.San}. {op} gets the option of {r.San} first.",
                    $"{Sequence(y,n)} reaches the same board with the same side to move and the same rights.",
                    "Look before the lines merge",resource!=null?$"Test {FormatMoveText(resource)} after {a.San}. That move is unavailable after {b.San}. The final diagram cannot tell you whether it was worth taking this detour.":
                    $"Once the positions match, neither order has a lasting edge on the board. Compare alternatives to {r.San} after {a.San} and to {s.San} after {b.San} before committing.",[a.To,b.To,x.Steps[n-1].To]);
            }
            bool bothQuiet=a.Quiet&&b.Quiet;
            if(!bothQuiet&&!(a.Quiet&&Value(b.Captured)==1&&!b.San.Contains('+')&&!b.San.Contains('#')))return null;
            if(bothQuiet&&!a.Castle&&!b.Castle)
            {
                var h=r.After;
                if(c.From==a.To&&c.Piece==a.Piece&&Sees(h,r.To,a.To)&&!Sees(first,r.From,a.To)&&At(second,a.To)==' '&&
                   Value(a.Piece)!=100&&Value(r.Piece)!=100&&!r.Castle)
                    return new("tempo","Does the chase help?", $"After {a.San}, can {op} improve a piece by attacking yours? Compare where your {Name(a.Piece)} finishes.",
                        $"{prefix}: the {Name(r.Piece)} hits {dest} and your {Name(c.Piece)} moves again."+NewThreat(c,2,true),
                        $"{alt} spends the first turn on {b.San}. There is no target on {dest} immediately after it.",
                        "Count useful moves, not moves", $"Compare the job of the {Name(r.Piece)} on {start} and {finish}. If {end} was your intended destination, the chase may have improved both sides.",[a.From,a.To,r.To,c.To]);
                if(r.To==a.To&&r.Captured==a.Piece&&c.Captured!=' '&&c.To==a.To&&At(second,a.To)==' '&&Value(a.Piece)>1&&
                   Value(a.Piece)==Value(r.Piece)&&c.From!=a.From)
                {
                    var pressure=Sight(c.After,a.To,!us);
                    var job=NewThreat(c,2,false);
                    return new("replacement","Who inherits the square?", $"If {op} trades on {dest}, which piece or pawn replaces your {Name(a.Piece)}? Evaluate the recapture before choosing.",
                        $"{prefix} replaces your {Name(a.Piece)} with a {Name(c.Piece)}."+(job!=""?job:pressure.Length>0?$" The square is still attacked from {ListSquares(pressure)}.":$" No opposing piece attacks {dest} just then."),
                        $"{alt} avoids that immediate exchange on {dest}. Compare the role of the {Name(c.Piece)} that would have recaptured.",
                        "Price the recapture",Value(c.Piece)==1?$"The pawn has changed files. Check the open lines behind {Algebraic(c.From)} and whether {dest} is a target or a barrier.":
                        $"The {Name(c.Piece)} gains {dest} but gives up {Algebraic(c.From)}. Check what it used to protect before calling the exchange an improvement.",[a.From,a.To,r.From,c.From]);
                }
                if(!r.Castle&&r.From!=a.To&&Value(a.Piece)!=100&&Value(r.Piece)!=100&&r.To!=a.To&&Sees(first,a.To,r.From)&&!Sees(root,a.From,r.From)&&
                   !Sees(second,b.To,r.From)&&Untouched(y,r.From,3)&&Untouched(x,a.To,3,1))
                {
                    var jobs=FileOrder.Where(t=>OurMan(At(root,t),!us)&&TypeAt(root,t)!='K'&&t!=r.From&&Untouched(x,t,3)&&Untouched(y,t,3)&&
                        Sees(root,r.From,t)&&!Sees(h,r.To,t)&&Sees(d.After,r.From,t)).ToArray();
                    string name=Name(r.Piece);
                    return new("displacement","What does the retreat give up?", $"Start with the {name} on {start}. Which squares change hands if it moves? Compare the two replies.",
                        $"{prefix}: {a.San} attacks {start} and the {name} moves to {finish}."+(jobs.Length>0?$" From there it no longer covers {Algebraic(jobs[0])}.":""),
                        $"{alt} leaves the {name} on {start}. Compare {s.San} with having to decide where that {name} belongs.",
                        "Did you gain a tempo?",jobs.Length>0?$"Check whether {c.San} helps you reach {Algebraic(jobs[0])} before another defender takes over. The retreat is useful only if you can exploit the change.":
                        $"Compare {finish} with {start} from the other side. Does {r.San} actually improve the {name} while you spend a turn on {a.San}?",[a.To,r.From,r.To,..jobs.Take(1)]);
                }
            }
            // Require a cleared route to be used, not just geometrically possible.
            foreach(int j in new[]{2,4})
            {
                var m=x.Steps[j];
                if(m.From==a.To||m.Castle||a.Castle||!Untouched(x,m.From,j)||!Untouched(x,a.From,j,1)||
                    !Untouched(y,a.From,j+1)||!Untouched(y,m.From,j+1)||Value(m.Piece)==1)continue;
                if(m.To!=a.From&&(!"BRQ".Contains(char.ToUpperInvariant(m.Piece))||Sees(root,m.From,m.To)||!Sees(first,m.From,m.To)))continue;
                string t=Algebraic(m.To);
                return new("clearance","Which piece needs the space?", $"Trace the route from {Algebraic(m.From)} to {t}. What has to move first, and how much time does {op} get?",
                    $"{Sequence(x,j+1)}: clearing {from} lets the {Name(m.Piece)} "+(m.To==a.From?"use that square.":$"reach {t}.")+NewThreat(m,j,false),
                    $"{Sequence(y,j+1)}{(b.Captured!=' '?" takes a pawn but keeps the ":" keeps the ")}{Name(a.Piece)} on {from}. That route is still blocked.",
                    "Can you afford the preparation?", $"Before {m.San}, {op} has time for {r.San}. Compare its effect on {t} with the duties the {Name(a.Piece)} gave up on {from}.",[a.From,a.To,m.From,m.To]);
            }
            if(!bothQuiet)return null;
            var pos=c.After;
            var other=d.After;
            if(a.Castle&&!b.Castle)
            {
                var corner=Sq(a.To.X==6?7:0,a.To.Y);
                var path=Sq(a.To.X==6?5:3,a.To.Y);
                int j=Array.FindIndex(x.Steps,1,m=>m.From==path&&m.Piece==(us?'R':'r'));
                if(j>0&&Untouched(y,corner,3)&&Untouched(y,a.From,3)&&Untouched(x,path,j,1))
                {
                    var move=x.Steps[j];
                    return new("activation","Which rook joins first?", $"Castling moves two pieces. Look at the rook on {Algebraic(corner)} rather than the king. Where can the rook contribute?",
                        $"{Sequence(x,j+1)}: the rook uses {Algebraic(path)} to reach {Algebraic(move.To)}.",
                        $"{alt} leaves the king on {from} and the rook on {Algebraic(corner)}. What did you get for waiting?",
                        "Compare the two clocks",$"The rook reaches {Algebraic(move.To)} only after {op} plays {r.San}. Compare its activity there with the effect of {b.San} on the other line.",[corner,path,move.To,a.To]);
                }
            }
            if(Value(a.Piece)==100&&!a.Castle&&Value(c.Piece)==100&&c.From==a.To&&c.Quiet&&!Men(root).Any(p=>TypeAt(root,p)=='Q'))
            {
                var race=FileOrder.Where(p=>At(root,p)==(us?'p':'P')&&(us?p.Y<=3:p.Y>=4)&&Untouched(x,p,3)&&Untouched(y,p,3)).ToArray();
                if(race.Length>0)
                {
                    var t=race[0];
                    var goal=Sq(t.X,us?0:7);
                    var k=Squares.First(p=>At(other,p)==a.Piece);
                    if(KingSteps(c.To,t)<KingSteps(a.From,t)&&KingSteps(c.To,t)<KingSteps(k,t))
                        return new("approach","How far can the king get?", $"Track the pawn on {Algebraic(t)}. Which route gets the king closer before that pawn moves?",
                            $"{prefix} brings your king to {end}, {KingSteps(c.To,t)} king steps from {Algebraic(t)} on an empty board.",
                            $"{alt} leaves it on {Algebraic(k)}, {KingSteps(k,t)} steps away by the same count.",
                            "Look for a cut-off", $"The pawn heads toward {Algebraic(goal)}. "+EntryRoute(pos,c.To,t),[a.From,c.To,t,goal]);
                }
            }
            ChessBoard[] boards=[root,first,second,pos,other];
            bool PawnCover(ChessBoard board,Position t)=>Sight(board,t,us).Any(p=>TypeAt(board,p)=='P');
            if(Value(a.Piece)==1&&Untouched(x,a.To,3,1)&&Untouched(y,a.From,3))
            {
                foreach(string square in new[]{"d4","e4","d5","e5","c4","c5","f4","f5","b4","b5","g4","g5","c6","f6","c3","f3","b3","b6","g3","g6"})
                {
                    var t=Sq(square[0]-'a',square[1]-'1');
                    if(!Sees(first,a.To,t)||boards.Any(z=>At(z,t)!=' ')||PawnCover(second,t)||PawnCover(other,t))continue;
                    var invader=y.Choice.Replies.Where(m=>m.NewPosition==t&&Value(At(second,m.OriginalPosition)) is >1 and <100&&
                        Untouched(x,m.OriginalPosition,3)&&Untouched(y,m.OriginalPosition,3)).OrderBy(ToUciMove,StringComparer.Ordinal).FirstOrDefault();
                    if(invader==null)continue;
                    var attempt=x.Choice.Replies.FirstOrDefault(m=>ToUciMove(m)==ToUciMove(invader));
                    if(attempt==null)continue;
                    var take=PlayCopy(first,attempt).Moves(false,true).FirstOrDefault(m=>m.OriginalPosition==a.To&&m.NewPosition==t&&!m.IsPromotion);
                    if(take==null)continue;
                    var lost=Centre.Where(h=>Sees(root,a.From,h)&&!PawnCover(first,h)).ToArray();
                    return new("restriction","Which entry gets expensive?", $"Try placing the {Name(At(first,attempt.OriginalPosition))} from {Algebraic(attempt.OriginalPosition)} on {square} against both moves. Which pawn changes the answer?",
                        $"After {a.San}, test {FormatMoveText(attempt)}. You can play {FormatMoveText(take)}. The line here is {prefix}.",
                        $"After {b.San}, {FormatMoveText(invader)} is legal and no pawn covers {square}. {op} actually plays {s.San}.",
                        "What did the pawn give up?", (lost.Length>0?$"The pawn was the last pawn guard of {Algebraic(lost[0])}. ":$"The pawn cannot go back to {from}. ")+$"Is preventing a landing on {square} worth that commitment? A legal capture is not proof the sacrifice fails.",[a.From,a.To,t,attempt.OriginalPosition]);
                }
            }

            // The piece that arrives later must come from the same origin,
            // and the opponent's intervening move must still have a job.
            foreach(int j in new[]{2,4})
            {
                var late=y.Steps[j];
                if(a.Castle||late.From!=a.From||late.To!=a.To||late.Piece!=a.Piece||late.Captured!=a.Captured||!Untouched(y,a.From,j)||!Untouched(y,a.To,j))continue;
                var after=late.After;
                for(int i=1;i<j;i+=2)
                {
                    var m=y.Steps[i];
                    var t=m.To;
                    if(m.Castle||!Untouched(y,m.From,i)||!Untouched(y,t,j+1,i+1)||!Untouched(x,t,j+1)||At(root,t)!=' ')continue;
                    var before=y.Steps[i-1].After;
                    var jobs=FileOrder.Where(p=>At(after,p)!=' '&&TypeAt(after,p)!='K'&&Untouched(y,p,j+1,i+1)&&
                        Sees(after,t,p)&&!Sees(before,m.From,p)&&(OurMan(At(after,p),us)||Sight(after,p,us).Length>0))
                        .OrderByDescending(p=>OurMan(At(after,p),us)).ToArray();
                    bool hit=Sees(after,t,a.To);
                    if(!hit&&jobs.Length==0)continue;
                    var target=hit?a.To:jobs[0];
                    string action=hit||OurMan(At(after,target),us)?"attacks":"defends";
                    var capture=after.Moves(false,true).FirstOrDefault(p=>p.OriginalPosition==t&&p.NewPosition==a.To);
                    string resource=capture!=null?$"Here {FormatMoveText(capture)} is legal. Check the recapture before counting material.":
                        $"Can you contest {Algebraic(t)} before the {Name(m.Piece)} affects {Algebraic(target)}? The same destination does not mean the same plan.";
                    return new("timing","What changes if you wait?", $"Both lines move from {from} to {dest}. Look at the {Name(m.Piece)} on {Algebraic(m.From)}. What job can it take on before you get there?",
                        $"{Sequence(x,j+1)} starts with {a.San} and leaves {Algebraic(t)} empty through this sequence.",
                        $"{Sequence(y,j+1)}: {op} fits in {m.San}. From {Algebraic(t)} the {Name(m.Piece)} {action} {Algebraic(target)}.",
                        "Price the delay", $"Compare the delayed line after {late.San}. "+resource,[a.To,m.From,t,target]);
                }
            }
            if(!a.Castle&&Untouched(x,a.To,3,1))
            {
                foreach(string square in new[]{"d4","e4","d5","e5","c4","c5","f4","f5","d3","e3","d6","e6"})
                {
                    var t=Sq(square[0]-'a',square[1]-'1');
                    if(!Sees(first,a.To,t)||!Sees(pos,a.To,t)||Sees(root,a.From,t)||boards.Any(z=>At(z,t)!=' '))continue;
                    var sources=Sight(pos,t,!us).Where(h=>Untouched(x,h,3)&&Untouched(y,h,3)&&Sees(root,h,t)&&Sees(other,h,t)).ToArray();
                    var our=Sight(pos,t,us);
                    var their=Sight(other,t,us);
                    if(sources.Length==0||Sight(first,t,us).Length<=Sight(second,t,us).Length||our.Length<=their.Length)continue;
                    var h=sources[0];
                    var entry=pos.Moves(false,true).FirstOrDefault(m=>m.NewPosition==t&&m.OriginalPosition==h&&!m.IsPromotion);
                    var response=entry==null?null:PlayCopy(pos,entry).Moves(false,true).FirstOrDefault(m=>m.OriginalPosition==a.To&&m.NewPosition==t&&!m.IsPromotion);
                    if(response==null&&TypeAt(pos,h)!='P')continue;
                    return new("foothold",$"Who can use {square}?", $"The square is empty. Follow the {Name(At(root,h))} on {Algebraic(h)} and compare what would oppose it on {square}.",
                        $"{prefix} gives you control from {ListSquares(our)}. {op} still covers {square} from {Algebraic(h)}.",
                        alt+(their.Length>0?$" leaves you covering {square} from {ListSquares(their)}.":$" leaves no friendly piece covering {square}.")+" What did you gain instead?",
                        "Turn control into access",response!=null?$"After {c.San}, test {FormatMoveText(entry!)} {FormatMoveText(response)}. Does exchanging on {square} open a route behind the {Name(At(pos,h))} or simply trade off your guard?":
                        $"The {Name(a.Piece)} on {dest} covers {square}, but the pawn on {Algebraic(h)} can challenge a landing there. Which advance or exchange would draw that pawn away? Check the square it would open behind it.",[a.To,t,h]);
                }
            }
            return null;
        }

        // Compare legal access on the next turn. Keep a check only if the
        // checking piece itself gives it (not an unrelated discovered check).
        private static QuietLesson? AccessLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var a=x.First;
            var b=y.First;
            if(!a.Quiet||!b.Quiet)return null;
            var r=x.Reply;
            var s=y.Reply;
            var c=x.Steps[2];
            var d=y.Steps[2];
            var us=x.White;
            var op=Colour(!us);
            Position King(PathStudy v)=>Squares.First(p=>At(v.Choice.Board,p)==(us?'K':'k'));
            var k=King(x);
            var q=King(y);
            if(k!=q)
            {
                foreach(var m in x.Choice.Replies.Where(m=>FormatMoveText(m).EndsWith('+')&&!m.IsPromotion).OrderBy(ToUciMove,StringComparer.Ordinal))
                {
                    bool Ep(ChessBoard board,Move v)=>TypeAt(board,v.OriginalPosition)=='P'&&v.OriginalPosition.X!=v.NewPosition.X&&At(board,v.NewPosition)==' ';
                    if(Ep(x.Choice.Board,m))continue;
                    var copy=y.Choice.Replies.FirstOrDefault(t=>ToUciMove(t)==ToUciMove(m)&&!FormatMoveText(t).EndsWith('+')&&!FormatMoveText(t).EndsWith('#')&&
                        At(y.Choice.Board,t.NewPosition)==At(x.Choice.Board,m.NewPosition));
                    if(copy==null)continue;
                    var check=PlayCopy(x.Choice.Board,m);
                    if(!Sees(check,m.NewPosition,k))continue;
                    var answers=check.Moves(false,true);
                    int blocks=answers.Count(v=>TypeAt(check,v.OriginalPosition)!='K'&&v.NewPosition!=m.NewPosition);
                    int takes=answers.Count(v=>v.NewPosition==m.NewPosition);
                    int exits=answers.Length-blocks-takes;
                    var sample=answers.Where(v=>!v.IsPromotion).OrderBy(ToUciMove,StringComparer.Ordinal).FirstOrDefault();
                    if(sample==null||answers.Any(v=>Ep(check,v)))continue;
                    string turn=sample.NewPosition==m.NewPosition?"take the checking piece":TypeAt(check,sample.OriginalPosition)=='K'?"move the king":"interpose";
                    return new("shelter","Can the check wait?", $"Compare the king on {Algebraic(k)} and {Algebraic(q)}. Try the same move from {Algebraic(m.OriginalPosition)} to {Algebraic(m.NewPosition)} in both positions.",
                        $"After {a.San}, {FormatMoveText(m)} gives check. You can {turn} with {FormatMoveText(sample)}. "+(ToUciMove(m)==x.ReplyId?$"The line goes {Sequence(x)}.":$"In the engine line {op} chooses {r.San}."),
                        $"After {b.San}, {FormatMoveText(copy)} is legal but comes without check. The line here is {Sequence(y)}.",
                        "What is the check worth?", $"Count the legal replies to {FormatMoveText(m)}: {takes} capture{(takes==1?"":"s")} of the checker, {blocks} block{(blocks==1?"":"s")}, {exits} other king move{(exits==1?"":"s")}. Does the check force a concession, or does {FormatMoveText(sample)} help your plan?",[k,q,m.OriginalPosition,m.NewPosition]);
                }
            }
            if(Value(a.Piece) is <=1 or >=100||a.From!=b.From||a.Piece!=b.Piece||r.To==a.To||s.To==b.To)return null;
            var left=r.After;
            var right=s.After;
            if(Checked(left)||Checked(right))return null;
            bool PawnCover(ChessBoard board,Position t)=>Sight(board,t,!us).Any(p=>TypeAt(board,p)=='P');
            var replies=right.Moves(false,true);
            var entries=left.Moves(false,true).Where(m=>m.OriginalPosition==a.To&&m.NewPosition!=a.From&&At(left,m.NewPosition)==' '&&
                At(right,m.NewPosition)==' '&&!PawnCover(left,m.NewPosition)&&!PawnCover(right,m.NewPosition)&&
                !replies.Any(t=>t.OriginalPosition==b.To&&t.NewPosition==m.NewPosition)).OrderBy(ToUciMove,StringComparer.Ordinal);
            foreach(var m in entries)
            {
                var z=PlayCopy(left,m);
                if(Checked(z)||z.IsEndGame||z.Moves(false,true).Any(v=>v.NewPosition==m.NewPosition))continue;
                var targets=FileOrder.Where(p=>TypeAt(z,p)!='K'&&OurMan(At(z,p),!us)&&Sees(z,m.NewPosition,p)&&
                    !Sees(left,a.To,p)&&At(right,p)==At(z,p)&&!Sees(right,b.To,p)).ToArray();
                if(targets.Length==0)continue;
                var t=targets[0];
                var cover=Sight(z,t,!us);
                string dest=Algebraic(m.NewPosition),target=Algebraic(t);
                return new("reach","Which post gives you a second move?", $"Compare the {Name(a.Piece)} on {Algebraic(a.To)} and {Algebraic(b.To)}. Can it reach {dest} without stepping into a pawn attack?",
                    $"After {a.San} {r.San}, test {FormatMoveText(m)}. From {dest} the {Name(a.Piece)} attacks the {Name(At(z,t))} on {target}. "+(ToUciMove(m)==ActionId(c)?"The engine uses that route.":$"The engine chooses {c.San} instead."),
                    $"After {b.San} {s.San}, the {Name(b.Piece)} on {Algebraic(b.To)} cannot move straight to {dest}. Compare the idea behind {d.San}.",
                    "Look beyond mobility",(cover.Length>0?$"{op} covers {target} from {ListSquares(cover)}. ":$"No piece covers {target} after {FormatMoveText(m)}. ")+$"Test whether {op} can answer the attack while improving a piece. The route is legal, not a forced gain.",[a.To,b.To,m.NewPosition,t]);
            }
            return null;
        }

        // A common reply is only useful when it demonstrably changes a legal
        // continuation or permits a lower-value capture. Never infer intent.
        // Same destination, different access to a file or cost in tempi.
        private static QuietLesson? SequenceLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var a=x.First; var r=x.Reply; var c=x.Steps[2]; var f=x.Steps[3]; var g=x.Steps[4];
            var b=y.First; var s=y.Reply; var d=y.Steps[2]; var h=y.Steps[3]; var i=y.Steps[4];
            bool us=x.White;
            string op=Colour(!us),target=Algebraic(a.To),other=Algebraic(b.To),start=Algebraic(c.From),end=Algebraic(c.To);
            var left=c.After;
            var right=d.After;
            char pawn=us?'p':'P';
            if(c.Castle&&d.Castle&&a.To.X is >=2 and <=5&&c.To==d.To&&a.Captured!=' '&&r.Captured==a.Piece&&r.To==a.To&&r.Piece==pawn&&
               Value(a.Piece)==Value(a.Captured)&&Value(a.Piece)>1&&b.Quiet&&s.Captured==' ')
            {
                string square=Algebraic(r.From);
                char lane=square[0];
                if(Math.Abs(r.From.X-c.To.X)<=1&&!Squares.Any(p=>p.X==r.From.X&&At(left,p)==pawn)&&At(right,r.From)==pawn)
                {
                    bool rook=char.ToUpperInvariant(f.Piece)=='R'&&f.To.X==r.From.X;
                    return new("wing","Which file points at your king?", $"Both lines castle on {end}. Trace the {op} pawn on {square}. Does trading on {target} give a rook a file near your king?",
                        $"{Sequence(x,4)}: the recapture clears the {lane}-file of enemy pawns. "+(rook?"The rook uses it immediately.":"The file is available in principle. Check what still blocks it."),
                        $"{Sequence(y,4)} leaves the pawn on {square} when you castle. Compare the rook routes before and after the exchange.",
                        "Look past the equal trade",$"After {r.San}, the pawn on {target} changes the centre as well. Is that worth giving {op} a line of play on the {lane}-file? Check the first entry square, not just the material.",[c.To,r.From,a.To,f.To]);
                }
            }
            if(a.Castle&&d.Castle&&a.To==d.To&&b.Captured==pawn&&At(root,b.To)==pawn&&At(left,b.To)==pawn&&
               Untouched(x,b.To,3,1)&&c.Quiet&&Value(c.Piece)==1&&At(right,c.From)==c.Piece&&OurMan(At(right,b.To),us))
                return new("priority","Safety or material first?", $"You can castle in either line. If you leave the pawn on {other} alone, what can you do with the extra move?",
                    $"{Sequence(x)} leaves the enemy pawn on {other} and gets in {c.San}. How quickly can {op} challenge the advance?",
                    $"{Sequence(y)} removes the pawn first. Your pawn is still on {start} when the king reaches {target}.",
                    "Check the price of waiting",$"After {c.San}, the reply is {f.San}. Compare its effect on your centre with {h.San} after the capture and castling. Can you still afford to recover the pawn?",[a.To,b.To,c.From,c.To]);
            if(!a.Quiet||!b.Quiet||a.Castle||b.Castle)return null;
            if(a.From==b.From&&a.Piece==b.Piece&&Value(a.Piece) is >1 and <100&&c.From==a.To&&i.From==b.To&&
               c.To==i.To&&c.To!=a.From&&c.Piece==i.Piece&&c.Quiet&&i.Quiet&&
               Untouched(y,b.To,4,1)&&!d.Castle&&d.Quiet&&g.From!=c.To&&f.To!=c.To&&g.Piece!=a.Piece&&ActionId(g)!=ActionId(d))
                return new("detour","Who gets the spare move?", $"Both routes bring your {Name(a.Piece)} to {end}. Compare the other pieces that get to move along the way.",
                    $"{Sequence(x,5)}: the {Name(a.Piece)} reaches {end} before {f.San}. You then play {g.San}.",
                    $"{Sequence(y,5)} fits in {d.San} first. {op} has played {h.San} by the time you reach {end}.",
                    "Compare the supporting moves",$"Set the {Name(a.Piece)} aside. Which of {g.San} and {d.San} improves the position behind it, and how does the opponent’s reply change that judgement?",[a.To,b.To,c.To,g.To,d.To]);
            if(x.ReplyId!=y.ReplyId||!r.Quiet||!c.Quiet||!d.Quiet)return null;
            if(char.ToUpperInvariant(c.Piece) is not ('B' or 'R' or 'Q')||b.To==c.To||b.To==c.From)return null;
            var pos=s.After;
            if(Checked(pos)||At(pos,c.From)!=c.Piece||At(pos,c.To)!=' '||!Sees(pos,c.From,b.To))return null;
            if(!OurMan(At(pos,b.To),us)||!Sees(pos,c.From,c.To,b.To)||Sees(pos,c.From,c.To))return null;
            return new("traffic","Which route stays clear?", $"Assume {op} answers both moves with {r.San}. Trace the path from {start} to {end}. Which piece would need to move again to clear it?",
                $"{Sequence(x)} keeps the route clear for your {Name(c.Piece)}. {op} replies {f.San}.",
                $"{Sequence(y)}: after {s.San}, your {Name(b.Piece)} on {other} blocks that path. The line uses {d.San} instead.",
                "Value the alternative",$"Compare what {c.San} achieves after {f.San} with {d.San} after {h.San}. A blocked route only matters if you need it before you can clear it.",[c.From,b.To,c.To,d.To]);
        }

        private static QuietLesson? HingeLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var a=x.First;
            var b=y.First;
            var r=x.Reply;
            var s=y.Reply;
            var c=x.Steps[2];
            var d=y.Steps[2];
            if(!a.Quiet||!b.Quiet||x.ReplyId!=y.ReplyId||r.Piece!=s.Piece||r.Captured!=s.Captured||ActionId(c)==ActionId(d))return null;
            var board=s.After;
            char from=At(board,c.From);
            string label=Colour(!x.White);
            string first=$"Give {label} the same reply, {r.San}, in both lines. ";
            var moves=board.Moves(false,true);
            var replay=moves.FirstOrDefault(p=>ToUciMove(p)==ActionId(c)&&from==c.Piece);
            string name=Name(c.Piece),dest=Algebraic(c.To);
            if(replay==null)
            {
                if(from!=c.Piece)
                {
                    if(Value(c.Piece)==1||c.From!=a.To||a.Castle||c.Castle||c.To==a.From)return null;
                    if(At(board,c.To)==c.Piece||moves.Any(m=>At(board,m.OriginalPosition)==c.Piece&&m.NewPosition==c.To))return null;
                    return new("staging","Which route saves time?",first+$"Can your {name} reach {dest} on the next turn either way?",
                        $"{Sequence(x)} uses {Algebraic(a.To)} as a staging square. {r.San} does not interrupt the route.",
                        $"{Sequence(y)}: after {s.San}, no {name} of yours can reach {dest} in one legal move.",
                        "Is the destination worth it?", $"Compare the work your {name} can do on {dest} with what {d.San} achieves immediately. A shorter route matters only if the destination matters.",[a.To,c.To,d.To]);
                }
                string? reason=Checked(board)?"Your king is in check.":OurMan(At(board,c.To),x.White)?$"Your own {Name(At(board,c.To))} occupies {dest}.":
                    c.Castle?"Castling is unavailable.":null;
                if(reason==null)return null;
                return new("interruption","Which move stays available?",first+$"Can the {name} still go from {Algebraic(c.From)} to {dest}?",
                    $"{Sequence(x)} keeps that option open.",$"{Sequence(y)}: after {s.San}, the same move is illegal. {reason}",
                    "Value the extra option",$"Compare {c.San} with {d.San}. Does keeping the option justify playing {a.San} first, or is the change of plan welcome?",[a.To,b.To,c.To]);
            }
            if(At(board,c.To)!=c.Captured||c.Castle||Value(c.Piece)==100)return null;
            var after=PlayCopy(board,replay);
            var good=c.After;
            var take=after.Moves(false,true).Where(m=>m.NewPosition==c.To&&!m.IsPromotion&&Value(At(after,m.OriginalPosition))<Value(c.Piece))
                .OrderBy(ToUciMove,StringComparer.Ordinal).FirstOrDefault();
            if(take==null||good.Moves(false,true).Any(m=>m.NewPosition==c.To&&Value(At(good,m.OriginalPosition))<Value(c.Piece)))return null;
            return new("exposure","Can you copy the continuation?",first+$"Try the {name} on {dest} against each setup. Which one allows a cheaper piece to take it?",
                $"{Sequence(x)}: no lower-value piece can legally take on {dest} right away.",
                $"After {b.San} {s.San}, copying the idea with {FormatMoveText(replay)} allows {FormatMoveText(take)}. The line uses {d.San} instead.",
                "Recalculate after the change",$"Look for compensation after {FormatMoveText(take)}. A cheaper capture is a reason to calculate, not proof of a material loss.",[a.To,b.To,c.To,take.OriginalPosition]);
        }
    }
}
