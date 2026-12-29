using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private static partial class PositionTutor
    {
        private sealed record DecisionPrompt(int Rank,string Id,string Heading,string Question,string Answer,Position[] Focus);

        // Only the opening exercise is shared across depths. Current analysis
        // still determines the pair, replays, scores and final assessment.
        private static async Task<PlanComparison?> ComparePlans(string fen,Reading[] rows,Func<string,Task<Reading?>> probe)
        {
            var result=await CompareEvidence(fen,rows,probe).ConfigureAwait(false);
            if(result==null||(!result.Tested&&!result.BoardOnly)||result.Scenes.Length<4||rows[0].Depth<=12||rows[0].Reference is not {Length:3} refs||
               refs.Select(p=>p.Moves.FirstOrDefault()).Distinct().Count()!=3||
               refs.Any(p=>p.Depth!=12||!double.IsFinite(p.Score)||Math.Abs(p.Score)>=100))return result;
            var ids=result.Lines.Select(l=>Algebraic(l[1].LastMoveFrom!.Value)+Algebraic(l[1].LastMoveTo!.Value))
                .Order(StringComparer.Ordinal).ToArray();
            var earlier=refs.Where(p=>Math.Abs(p.Score-refs[0].Score)<=.650001).ToArray();
            bool complete=ids.All(id=>earlier.Any(p=>p.Moves.Length>0&&p.Moves[0]==id));
            // An omitted candidate is not a rejected one. A direct timing proof
            // still needs one shared move and three close, valid reference lines.
            if(!complete&&(earlier.Length!=3||!ids.Any(id=>refs.Any(p=>p.Moves.FirstOrDefault()==id))))return result;
            var choices=ids.Select(id=>ReadChoice(fen,rows.First(p=>p.Moves.Length>0&&p.Moves[0]==id))).OfType<Choice>().ToArray();
            if(choices.Length!=2||choices.Any(p=>p.San.Contains('x')||p.San.EndsWith('#')))return result;
            bool normal=complete||choices.Any(c=>Value(c.Piece)==1)&&choices.Any(c=>char.ToUpperInvariant(c.Piece) is 'Q' or 'B');
            var root=ChessBoard.LoadFromFen(fen);
            if(Checked(root))return result;
            var suggested=new HashSet<string>();
            foreach(var r in refs)
            {
                if(ReadChoice(fen,r)==null)return result;
                if(Math.Abs(r.Score-refs[0].Score)<=.650001)
                    for(int i=1;i<Math.Min(6,r.Moves.Length);i+=2)suggested.Add(r.Moves[i]);
            }
            bool checking=choices.Any(c=>c.San.EndsWith('+'));
            var frame=!checking&&complete?DecisionFrame(root,choices[0],choices[1],suggested,refs):null;
            if(!checking&&normal)frame??=PawnTiming(root,choices,earlier,complete);
            if(normal)frame??=EarlyResource(choices,earlier,complete);
            if(!checking)frame??=CompareOrder(choices,earlier,complete);
            if(frame==null||!result.Tested&&frame.Id!="reserveChoice")return result;
            string pair=string.Join(" or ",result.Lines.Select(l=>l[1].MoveText).Order(StringComparer.Ordinal));
            result.Scenes[3]=result.Scenes[3] with {Detail=result.Scenes[3].Detail+" Search question: "+result.Scenes[0].Text};
            string detail="Legal example: "+frame.Answer;
            result.Scenes[0]=new(frame.Heading,pair+"? "+frame.Question,frame.Focus,Detail:detail);
            return result with {Frame=frame.Id};
        }

        // Test the same legal reply in both positions. A capture requires
        // legal move generation, never just a geometric line of attack.
        private static DecisionPrompt? DecisionFrame(ChessBoard root,Choice left,Choice right,HashSet<string> suggested,Reading[] refs)
        {
            bool us=root.Turn==PieceColor.White;
            string op=Colour(!us);
            static bool Regular(ChessBoard b,Move m)=>Ordinary(m)&&!(FormatMoveText(m).Contains('x')&&At(b,m.NewPosition)==' ');
            static Move[] Sorted(ChessBoard z)=>z.Moves(false,true).Where(m=>Regular(z,m)).OrderBy(ToUciMove,StringComparer.Ordinal).ToArray();
            Position[] Hit(ChessBoard z,Position at)=>FileOrder.Where(p=>OurMan(At(z,p),us)&&Sees(z,at,p)).ToArray();
            DecisionPrompt? best=null;
            void Add(int rank,string id,string title,string text,string detail,Position[] marks)
            {
                if(best==null||rank<best.Rank)best=new(rank,id,title,text,detail,marks.Distinct().ToArray());
            }
            var replies=right.Replies.Where(m=>Regular(right.Board,m)).ToDictionary(ToUciMove);
            foreach(var l in left.Replies.Where(m=>Regular(left.Board,m)).OrderBy(ToUciMove,StringComparer.Ordinal))
            {
                if(!replies.TryGetValue(ToUciMove(l),out var h)||At(left.Board,l.OriginalPosition)!=At(right.Board,h.OriginalPosition)||
                   FormatMoveText(l).EndsWith('#')||FormatMoveText(h).EndsWith('#'))continue;
                foreach(var (a,b,t,u) in new[]{(left,right,l,h),(right,left,h,l)})
                {
                    var src=t.OriginalPosition; var dst=t.NewPosition;
                    char type=TypeAt(a.Board,src),taken=At(a.Board,dst),otherTaken=At(b.Board,dst);
                    bool seen=suggested.Contains(ToUciMove(t));
                    if(taken==' '&&type!='P'&&type!='N'&&!seen)continue;
                    string x=a.San,y=b.San,play=FormatMoveText(t),check=play,other=FormatMoveText(u),
                        start=Algebraic(src),square=Algebraic(dst),piece=Name(type),mover=Name(a.Piece);
                    if(seen&&play.EndsWith('+')&&!other.EndsWith('+')&&Value(a.Piece)==100&&taken==' '&&otherTaken==' ')
                    {
                        var z=PlayCopy(a.Board,t); var w=PlayCopy(b.Board,u);
                        foreach(var p in Hit(z,dst).Where(p=>TypeAt(z,p)=='P'&&At(w,p)==At(z,p)&&Sees(w,dst,p)&&Sees(z,dst,a.To)))
                        {
                            string hit=Algebraic(p);
                            Add(1,"doubleDuty",
                        "A check with a second target",
                        $"If the {piece} goes from {start} to {square}, which king placement lets {op} check and attack your pawn on {hit} at once?",
                        $"{x} {check} attacks both. After {y} {other}, the pawn is still attacked but there is no check. Compare the time available to save it or create a threat elsewhere.",[a.To,a.From,src,dst,p]);
                        }
                        continue;
                    }
                    if(GivesCheck(t)||GivesCheck(u))continue;
                    // A rook move can expose a fork's hidden cost or a knight's obstruction.
                    if(type=='R'&&seen&&taken==' '&&otherTaken==' '&&char.ToUpperInvariant(a.Piece)=='N')
                    {
                        var z=PlayCopy(a.Board,t); var w=PlayCopy(b.Board,u);
                        if(Sees(a.Board,a.To,src))
                        foreach(var q in Hit(z,dst).Where(q=>TypeAt(z,q)=='Q'&&At(w,q)==At(z,q)&&Sees(w,dst,q)))
                        {
                            var first=Sorted(z).FirstOrDefault(m=>m.OriginalPosition==a.To&&TypeAt(z,m.NewPosition)=='Q');
                            var reply=first==null?null:CapturesAt(PlayCopy(z,first),q).FirstOrDefault(m=>m.OriginalPosition==dst);
                            if(first==null||reply==null)continue;
                            string guard=Algebraic(q),hit=Algebraic(first.NewPosition),take=FormatMoveText(first),back=FormatMoveText(reply);
                            Add(8,"counterTempo",
                        "Can the fork wait?",
                        $"The knight can attack {hit} and {start}. What if the rook saves itself with tempo instead of waiting for you to take?",
                        $"After {x} {play}, the rook attacks your queen on {guard}. Count both captures: {take} permits {back}. After {y} {other}, the queen still has to reckon with the rook. Where could it move with a threat?",[a.To,src,first.NewPosition,q,dst]);
                        }
                        if(b.From==a.From)
                        foreach(var m in CapturesAt(w,dst))
                        {
                            var p=m.OriginalPosition;
                            if(TypeAt(w,p)!='R'||TypeAt(z,p)!='R'||!Sees(z,p,a.To)||Sees(z,p,dst)||CapturesAt(PlayCopy(w,m),dst).Length!=0)continue;
                            string hit=Algebraic(p),keep=FormatMoveText(m);
                            Add(9,"fileAccess",
                        "Who blocks the rook?",
                        $"Test {play}. Which knight placement cuts your own rook off from {square}, and could {op} exploit that to contest the file?",
                        $"{x} {play} puts your knight between {hit} and {square}. After {y} {other}, {keep} is legal and there is no immediate recapture on {square}. What does the knight gain in return for blocking the file?",[a.To,b.To,p,dst]);
                            break;
                        }
                    }
                    if(dst==a.To&&taken==a.Piece&&Value(type)==Value(a.Piece)&&otherTaken==' '&&Value(a.Piece)>1)
                    {
                        var z=PlayCopy(a.Board,t);
                        var takes=CapturesAt(z,dst);
                        if(takes.Length!=1)continue;
                        var rec=CapturesAt(PlayCopy(b.Board,u),dst);
                        var second=rec.FirstOrDefault(m=>m.OriginalPosition==a.From&&At(b.Board,a.From)==a.Piece);
                        if(second==null)continue;
                        string take=FormatMoveText(takes[0]),keep=FormatMoveText(second);
                        if(TypeAt(z,takes[0].OriginalPosition)=='Q'&&type=='R'&&char.ToUpperInvariant(a.Piece)=='R'&&
                           char.ToUpperInvariant(b.Piece)=='Q'&&rec.Any(m=>m.OriginalPosition==b.To)&&seen)
                            Add(10,"heavyChoice",
                        "Which heavy piece takes back?",
                        $"If the rooks meet on {square}, can you decide whether to put a queen or a rook on the file?",
                        $"{x} {check} leaves only {take} to recapture. After {y} {other} you also have {keep}. Compare the queen's other duties with the value of putting a rook on the file.",[a.From,dst,takes[0].OriginalPosition,src,b.To]);
                        if(TypeAt(z,takes[0].OriginalPosition)=='P'&&rec.Any(m=>ToUciMove(m)==ToUciMove(takes[0]))&&PawnState(PlayCopy(z,takes[0]),dst)=="isolated")
                            Add(0,"fileChoice",
                        $"Who recaptures on {square}?",
                        $"If {op} puts the {piece} on {square}, how does the order affect your choice of recapture?",
                        $"{x} {check} forces {take} if you want to recapture. That isolates the pawn on {square}. After {y} {other}, {keep} is also legal. Would {op} even offer that exchange?",[a.From,dst,takes[0].OriginalPosition,src]);
                        continue;
                    }
                    if(taken!=otherTaken||Value(a.Piece)==100)continue;
                    if(seen&&taken==' '&&type=='P'&&Value(a.Piece)>1&&Math.Abs(a.To.X-dst.X)==1&&a.To.Y-dst.Y==(us?-1:1))
                    {
                        var z=PlayCopy(a.Board,t); var w=PlayCopy(b.Board,u);
                        if(Hit(w,dst).Length==0)
                        {
                            var strike=Sorted(z).FirstOrDefault(m=>m.OriginalPosition==a.To&&At(z,m.NewPosition)!=' '&&FormatMoveText(m).EndsWith('+'));
                            if(strike!=null&&CapturesAt(PlayCopy(z,strike),strike.NewPosition).FirstOrDefault() is Move answer)
                            {
                                string take=FormatMoveText(strike),back=FormatMoveText(answer);
                                Add(5,"counterCheck",
                        "Is the check a trap?",
                        $"After {play}, which placement exposes your {mover}? Compare a retreat with taking material with check. What is left after the king is safe?",
                        $"After {x} {play}, the tempting {take} permits {back}. What justifies giving up your {mover}? If you cannot show compensation, look for a retreat. After {y} {other}, the pawn attacks none of your pieces.",[a.From,a.To,src,dst,strike.NewPosition]);
                            }
                        }
                    }
                    if(seen&&taken==' '&&type=='P'&&char.ToUpperInvariant(a.Piece)=='N'&&KingSteps(a.To,src)<=2&&b.From!=a.From&&
                       refs.Any(p=>(p.Moves[0]==a.Row.Moves[0]||p.Moves[0]==b.Row.Moves[0])&&p.Moves[1]==ToUciMove(t)))
                    {
                        var entry=Sorted(PlayCopy(a.Board,t)).FirstOrDefault(m=>m.OriginalPosition==a.To&&m.NewPosition==src);
                        if(entry!=null)
                        {
                            var w=PlayCopy(b.Board,u);
                            var options=Sorted(w);
                            var grab=options.FirstOrDefault(m=>m.OriginalPosition==a.From&&m.NewPosition==dst);
                            if(grab!=null&&!options.Any(m=>m.NewPosition==src&&At(w,m.OriginalPosition)==a.Piece))
                            {
                                string enter=FormatMoveText(entry),take=FormatMoveText(grab);
                                Add(4,"vacancy",
                        "Use the square or take the pawn?",
                        $"If {op} advances from {start} to {square}, should your knight occupy the vacated square or take the pawn?",
                        $"{x} {play} allows {enter}. After {y} {other}, {take} takes the pawn instead. Weigh the material against the threats from {start}. Can the knight be driven away?",[a.From,a.To,src,dst]);
                            }
                        }
                    }
                    if(taken==' '&&Value(a.Piece)!=1&&!(type=='N'&&Value(a.Piece)>3))continue;
                    if(taken!=' '&&Value(a.Piece) is 1 or 9)continue;
                    if(!Sees(a.Board,a.To,dst)||Sees(root,a.From,dst))continue;
                    {
                        var z=PlayCopy(a.Board,t); var w=PlayCopy(b.Board,u);
                        var answers=CapturesAt(z,dst);
                        var capture=answers.FirstOrDefault(m=>m.OriginalPosition==a.To);
                        if(capture==null||FormatMoveText(capture).EndsWith('#'))continue;
                        string take=FormatMoveText(capture);
                        var options=CapturesAt(w,dst);
                        var targets=Hit(z,dst).Where(p=>Value(At(z,p))!=100&&At(w,p)==At(z,p)&&Sees(w,dst,p)).ToArray();
                        if(taken!=' ')
                        {
                            var held=options.FirstOrDefault(m=>TypeAt(w,m.OriginalPosition)=='Q'&&targets.Contains(m.OriginalPosition)&&
                                answers.Any(n=>ToUciMove(m)==ToUciMove(n)));
                            if(held==null||b.San.StartsWith("O-")||options.Any(m=>At(w,m.OriginalPosition)==a.Piece))continue;
                            string hit=Algebraic(held.OriginalPosition),guard="queen",keep=FormatMoveText(held);
                            Add(3,"reserveChoice",
                        "Which defender can stay put?",
                        $"Suppose {op} plays {play}, attacking your {guard} on {hit}. Which move adds a {mover} recapture, and what does that free the {guard} to do?",
                        $"{x} {play} allows {take}, keeping the {guard} on {hit}. After {y} {other}, {keep} is legal but no {mover} can recapture there. What does the {guard} stop covering if it moves?",[a.From,a.To,src,dst,held.OriginalPosition]);
                            continue;
                        }
                        var answer=CapturesAt(PlayCopy(z,capture),dst).FirstOrDefault();
                        if(answer==null)continue;
                        string back=FormatMoveText(answer);
                        if(Value(a.Piece)>Value(type)&&type=='N'&&options.Length==0&&targets.Length>=2)
                        {
                            string hits=string.Join(" and ",targets.Take(2).Select(Algebraic));
                            string resource=" Can you answer with a stronger threat instead?";
                            foreach(var m in Sorted(z).Where(m=>m.OriginalPosition==a.To&&TypeAt(z,m.NewPosition)=='P'))
                            {
                                var after=PlayCopy(z,m);
                                var hit=FileOrder.Where(p=>Enemy(a.Piece,At(after,p))&&TypeAt(after,p) is 'R' or 'Q'&&Sees(after,m.NewPosition,p)).ToArray();
                                if(hit.Length==0||CapturesAt(after,m.NewPosition).Length!=0)continue;
                                resource=" Instead, test "+FormatMoveText(m)+" after "+x+" "+play+": it attacks the "+Name(TypeAt(after,hit[0]))+" on "+Algebraic(hit[0])+".";
                                break;
                            }
                            Add(2,"entryCost",
                        $"Can you afford to take on {square}?",
                        $"Test {play} against both moves. The {piece} would attack {hits}. Which move lets you take it, and what would you pay?",
                        $"{x} {play} {take} allows {back}: your {mover} for a {piece}. After {y} {other} there is no immediate capture on {square}.{resource}",[a.From,a.To,src,dst,targets[0],targets[1]]);
                        }
                        if(Value(a.Piece)!=1||options.Any(m=>TypeAt(w,m.OriginalPosition)=='P'))continue;
                        if(type!='P'&&Value(b.Piece)==1)
                        {
                            foreach(var p in targets.Where(p=>TypeAt(z,p)=='Q'))
                            {
                                string hit=Algebraic(p),guard="queen";
                                Add(6,"pawnChallenge",
                        "What does the pawn stop?",
                        $"Try {play} against both moves. The {piece} would attack your {guard} on {hit}. Which pawn move lets you answer the threat directly?",
                        $"{x} {play} allows {take} {back}. Count what came off: your pawn for a {piece}. After {y} {other}, no pawn can take on {square}. Would {op} still try {play} against {x}?",[a.From,a.To,src,dst,p]);
                            }
                        }
                        if(type=='P'&&options.Length==0&&Value(b.Piece)!=1&&Centre.Contains(dst)&&Sees(z,dst,a.To)&&At(w,a.To)==' ')
                            Add(7,"tensionChoice",
                        "Who decides the pawn tension?",
                        $"Suppose {op} advances to {square}. Which move lets you capture immediately? What would you gain by keeping the tension instead?",
                        $"{x} {play} allows {take}, but {op} can reply {back}. After {y} {other} there is no immediate capture on {square}. Which enemy piece would you invite into the centre by exchanging?",[a.From,a.To,src,dst]);
                    }
                }
            }
            return best;
        }

        // A quiet pawn move is often a choice about timing. Each branch
        // belongs to its own board; only generate continuations we actually use.
        private sealed class TimingStep(ChessBoard before, Move move)
        {
            public Position From => move.OriginalPosition;
            public Position To => move.NewPosition;
            public string San => FormatMoveText(move);
            public string Id => ToUciMove(move);
            public char Piece => TypeAt(before,From);
            public char Captured => TypeAt(before,To);
            public bool Quiet => Captured==' '&&!GivesCheck(move);
            private ChessBoard? _after;
            private TimingStep[]? _options;
            public ChessBoard After => _after??=PlayCopy(before,move);
            public TimingStep[] Options => _options??=Steps(After,After.Moves(false,true));
            public TimingStep? Same(string id)=>Options.FirstOrDefault(m=>m.Id==id&&m.Quiet);
            public TimingStep? Take(Position to,Position from)=>Options.FirstOrDefault(m=>m.To==to&&m.From==from&&m.Captured!=' ');
            public static TimingStep[] Steps(ChessBoard board,IEnumerable<Move> moves)=>moves
                .Where(m=>Ordinary(m)&&!(FormatMoveText(m).Contains('x')&&At(board,m.NewPosition)==' '))
                .OrderBy(ToUciMove,StringComparer.Ordinal).Select(m=>new TimingStep(board,m)).ToArray();
        }

        private static DecisionPrompt? PawnTiming(ChessBoard root,Choice[] choices,Reading[] earlier,bool complete)
        {
            var pawn=choices.FirstOrDefault(c=>Value(c.Piece)==1);
            var alt=choices.FirstOrDefault(c=>Value(c.Piece)!=1);
            if(pawn==null||alt==null||alt.San.StartsWith("O-"))return null;
            char kind=char.ToUpperInvariant(alt.Piece);
            if(kind is not ('K' or 'Q' or 'B' or 'N'))return null;
            bool us=char.IsUpper(pawn.Piece);
            string p=pawn.San,b=alt.San,op=Colour(!us);
            static DecisionPrompt Entry(string id,string heading,string text,string detail,Position[] marks)
                =>new(0,id,heading,text,detail,marks.Distinct().ToArray());
            static string Key(TimingStep t)=>string.Join(' ',t.After.ToFen().Split(' ').Take(4));
            var a=TimingStep.Steps(pawn.Board,pawn.Replies);
            var d=TimingStep.Steps(alt.Board,alt.Replies);
            var replies=earlier.Where(e=>choices.Any(c=>c.Row.Moves[0]==e.Moves[0])).Select(e=>e.Moves[1]).ToHashSet();
            foreach(var r in a.Where(m=>replies.Contains(m.Id)&&m.Quiet))
            {
                var q=d.FirstOrDefault(m=>m.Id==r.Id&&m.Quiet);
                if(q==null)continue;
                string reply=r.San;
                if(kind=='B'&&r.Piece=='N'&&earlier.Count(e=>e.Moves[1]==r.Id)>=2)
                {
                    var develop=r.Same(alt.Row.Moves[0]);
                    var delay=q.Same(pawn.Row.Moves[0]);
                    if(develop==null||delay==null||Key(develop)!=Key(delay))continue;
                    foreach(var m in d.Where(m=>m.Piece=='B'&&m.Quiet&&Sees(pawn.Board,pawn.To,m.To)))
                    {
                        var other=a.FirstOrDefault(n=>n.Id==m.Id&&n.Quiet);
                        var grabMove=other?.Take(m.To,pawn.To);
                        var push=m.Same(pawn.Row.Moves[0]);
                        if(grabMove==null||push==null||grabMove.Options.Any(n=>n.To==m.To))continue;
                        foreach(var t in push.Options.Where(t=>t.From==m.To&&t.Captured=='N'))
                        {
                            var rear=FileOrder.Where(s=>OurMan(At(t.After,s),us)&&TypeAt(t.After,s) is 'R' or 'Q' or 'K'&&Sees(t.After,t.To,s)&&
                                KingSteps(m.To,t.To)+KingSteps(t.To,s)==KingSteps(m.To,s)&&
                                Math.Abs(m.To.X-s.X)==Math.Abs(m.To.Y-s.Y)).ToArray();
                            var rec=t.Options.FirstOrDefault(n=>n.To==t.To&&n.Piece=='P'&&FileOrder.Any(s=>
                                s!=t.To&&s.X==t.To.X&&At(n.After,s)==At(n.After,t.To)));
                            if(rear.Length==0||rec==null)continue;
                            string start=Algebraic(m.From),pin=m.San,take=t.San,back=rec.San,grab=grabMove.San;
                            return Entry("pinOrder",
                        "Does the move order matter?",
                        $"If {op} plays {reply}, both orders can reach the same position. Which order makes it costly for the bishop on {start} to pin your knight instead?",
                        $"Compare {b} {pin} {p} {take} {back} with {p} {pin} {grab}. In the first line the bishop can trade for the knight and double your pawns. In the second it walks into a pawn capture. Is the extra activity worth that risk?",[pawn.To,alt.To,m.From,m.To,t.To,rear[0]]);
                        }
                    }
                }
                if(kind=='Q'&&q.Piece=='Q'&&pawn.To.X!=alt.From.X&&Sees(r.After,r.To,pawn.To)&&!Sees(pawn.Board,r.From,pawn.To))
                {
                    var rook=q.Options.FirstOrDefault(n=>n.Piece=='R'&&n.To==alt.From&&n.Quiet);
                    if(rook==null)continue;
                    var targets=FileOrder.Where(s=>OurMan(At(rook.After,s),!us)&&TypeAt(rook.After,s)=='P'&&
                        Sees(rook.After,rook.To,s)&&!Sees(alt.Board,rook.From,s)).ToArray();
                    if(targets.Length==0)continue;
                    foreach(var g in r.Options.Where(m=>m.Piece=='P'&&m.Quiet&&Sees(m.After,m.To,pawn.To)))
                    {
                        var capture=g.Take(pawn.To,r.To);
                        if(capture==null||!capture.San.EndsWith('+')||capture.Take(pawn.To,g.To) is not TimingStep rec)continue;
                        string home=Algebraic(alt.From),target=Algebraic(pawn.To),lift=rook.San,hit=Algebraic(targets[0]);
                        string guard=g.San,take=capture.San,back=rec.San;
                        return Entry("rookLift",
                        "Free the rook or secure the flank?",
                        $"Use {reply} as the test. Which move frees {home} for a rook, and which gives the opposing queen a target?",
                        $"After {b} {reply}, {lift} attacks {hit}. After {p} {reply}, the queen eyes a check on {target}. Test {guard}: now {take} allows {back}. Which plan makes your opponent spend a move reacting?",[alt.From,rook.From,targets[0],pawn.To,g.To,r.To]);
                    }
                }
                if(!complete)continue;
                if(kind=='K'&&r.Piece=='K')
                {
                    var delay=q.Same(pawn.Row.Moves[0]);
                    if(delay==null)continue;
                    foreach(var step in r.Options.Where(t=>t.From==pawn.To&&t.Quiet))
                    {
                        var e=delay.Options.FirstOrDefault(n=>n.From==q.To&&n.Quiet&&Sees(step.After,step.To,n.To)&&!step.Options.Any(o=>o.Id==n.Id));
                        if(e==null||e.Options.FirstOrDefault(n=>n.Id==step.Id&&n.San.EndsWith('+')) is not TimingStep c)continue;
                        string gate=Algebraic(e.To),enter=e.San,advance=step.San,chase=c.San;
                        // The knight check must also uncover a rook on the same file.
                        foreach(var strike in e.Options.Where(n=>n.Piece=='N'&&n.San.EndsWith('+')&&n.Captured==' '))
                        foreach(var capture in strike.Options.Where(n=>n.To==strike.To&&n.Piece!='K'))
                        foreach(var one in capture.Options.Where(n=>n.Piece=='R'&&n.Captured=='R'&&n.From.X==n.To.X&&n.To.X==strike.From.X&&
                            !Sees(e.After,n.From,n.To)&&Sees(capture.After,n.From,n.To)&&
                            Math.Min(n.From.Y,n.To.Y)<strike.From.Y&&Math.Max(n.From.Y,n.To.Y)>strike.From.Y))
                        {
                            var two=one.Options.FirstOrDefault(n=>n.Piece=='R'&&n.To==one.To);
                            var three=two?.Options.FirstOrDefault(n=>n.Piece=='R'&&n.To==one.To);
                            if(two==null||three==null||three.Options.Any(n=>n.To==one.To)||!strike.Options.Any(n=>n.Piece=='K'&&n.Captured==' '))continue;
                            string check=strike.San,take=capture.San,first=one.San,second=two.San,third=three.San,hit=Algebraic(one.To);
                            return Entry("kingGate",
                        "Can you close the gate in time?",
                        $"If {op} tries {reply}, should you close {gate} now or let the king in? Look for a check that does two jobs.",
                        $"{p} {reply} {advance} controls {gate}. After {b} {reply} {p}, {enter} is legal, but test {check} before {chase}. The knight clears the file: {take} {first} {second} {third} leaves your rook on {hit}. Can the king escape without taking?",[pawn.To,step.To,e.To,strike.From,strike.To,one.To]);
                        }
                    }
                }
                if(kind=='K'&&r.Piece=='P'&&!Men(root).Any(t=>TypeAt(root,t)=='Q'))
                {
                    if(r.Same(alt.Row.Moves[0])==null)continue;
                    var pos=q.After;
                    foreach(var t in FileOrder.Where(t=>OurMan(At(pos,t),!us)&&TypeAt(pos,t)=='P'&&KingSteps(t,alt.To)==2&&KingSteps(t,alt.From)>=2))
                    {
                        var defenders=Sight(pos,t,!us);
                        if(defenders.Length!=1||TypeAt(pos,defenders[0])!='R')continue;
                        var approach=q.Options.FirstOrDefault(m=>m.From==alt.To&&m.Quiet&&KingSteps(m.To,t)==1&&KingSteps(m.To,alt.From)>1);
                        if(approach==null)continue;
                        string hit=Algebraic(t),guard=Algebraic(defenders[0]),enter=approach.San;
                        return Entry("kingEscort",
                        "Bring the king, or push first?",
                        $"The pawn on {hit} is guarded by the rook on {guard}. Can your king help another piece take it without walking into the rook's line?",
                        $"After {b} {reply} {enter}, the king supports a capture on {hit}. The rook could take back, but would then be next to your king. After {p} {reply} {b}, the king is a move short. What did that pawn tempo buy?",[alt.To,approach.To,t,defenders[0],pawn.To]);
                    }
                }
                if(kind=='Q'&&r.Piece=='P')
                {
                    var bishop=r.Options.FirstOrDefault(n=>n.Piece=='B'&&n.To==pawn.From&&n.Quiet);
                    if(bishop==null)continue;
                    foreach(var m in a.Where(m=>m.Piece=='N'&&Centre.Contains(m.To)&&m.Quiet&&Sees(pawn.Board,pawn.To,m.To)))
                    {
                        var other=d.FirstOrDefault(t=>t.Id==m.Id&&t.Quiet);
                        if(other==null||other.Options.Any(t=>t.To==m.To&&t.Piece=='P'))continue;
                        var take=m.Take(m.To,pawn.To);
                        var answer=take?.Options.FirstOrDefault(t=>t.To==m.To&&t.Piece=='P');
                        if(take==null||answer==null)continue;
                        var move=other.Options.FirstOrDefault(n=>n.Piece=='B'&&n.Captured=='P'&&Math.Abs(n.To.X-m.To.X)>=3&&
                            Sees(n.After,alt.To,n.To)&&!Sees(alt.Board,alt.To,n.To));
                        if(move==null)continue;
                        string counter=move.San,home=Algebraic(bishop.From),start=Algebraic(m.From),develop=bishop.San,jump=m.San,grab=take.San,back=answer.San;
                        return Entry("clearAndDeny",
                        "One pawn move, two jobs",
                        $"How can you open a route for the bishop on {home} while denying the knight on {start} a central post? Which job is more urgent?",
                        $"{p} {reply} {develop} uses the vacated square. If {op} tries {jump} instead, {grab} {back} trades a pawn for a knight. After {b} {jump}, you lack that capture, but {counter} hits the other wing. What can {op} do with the time?",[bishop.From,pawn.From,pawn.To,m.From,m.To,move.To]);
                    }
                }
                if(kind=='N'&&r.Piece=='P')
                {
                    foreach(var step in r.Options.Where(m=>m.Piece=='P'&&m.Quiet&&Sees(pawn.Board,pawn.To,m.To)&&Sees(alt.Board,alt.To,m.To)))
                    {
                        var second=q.Same(step.Id);
                        var tx=step.Take(step.To,r.To); var ty=second?.Take(step.To,q.To);
                        var x=tx?.Take(step.To,pawn.To); var y=ty?.Take(step.To,alt.To);
                        if(tx==null||x==null||y==null)continue;
                        var end=x.Options.FirstOrDefault(n=>n.Piece is 'R' or 'Q'&&n.To==step.To&&y.Options.Any(v=>v.Id==n.Id&&v.San==n.San));
                        if(end==null||end.Options.Any(n=>n.To==step.To)||y.Options.First(n=>n.Id==end.Id).Options.Any(n=>n.To==step.To))continue;
                        string start=Algebraic(end.From),piece=Name(end.Piece),push=step.San,take=tx.San,pawnBack=x.San,pieceBack=y.San;
                        string last=end.San,mover=Name(alt.Piece),pivot=Algebraic(step.To);
                        return Entry("recaptureTail",
                        "Who gets the last capture?",
                        $"Both moves cover {pivot}. After {reply}, is {push} ready? Look past the first recapture to the {piece} on {start}.",
                        $"After either move, test {reply} {push} {take}. With {p}, {pawnBack} {last} loses a pawn. With {b}, {pieceBack} {last} loses a {mover} instead. Can you deflect the {piece} before you break?",[step.To,pawn.To,alt.To,end.From,r.To]);
                    }
                }
            }
            return null;
        }
    }
}
