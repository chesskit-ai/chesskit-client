using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private static partial class PositionTutor
    {
        private static bool Ordinary(Move m) => !m.IsPromotion&&!FormatMoveText(m).StartsWith("O-");
        private static bool GivesCheck(Move m) => FormatMoveText(m).EndsWith('+')||FormatMoveText(m).EndsWith('#');
        private static Move[] CapturesAt(ChessBoard z,Position t) => z.Moves(false,true)
            .Where(m=>m.NewPosition==t&&Ordinary(m)).OrderBy(ToUciMove,StringComparer.Ordinal).ToArray();

        // Both replies must be legal from their respective positions. These
        // tests describe an option, not what the engine is predicted to play.
        private static QuietLesson? DecisionLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var a=x.First; var r=x.Reply; var c=x.Steps[2]; var f=x.Steps[3]; var g=x.Steps[4];
            var b=y.First; var s=y.Reply; var d=y.Steps[2]; var h=y.Steps[3]; var i=y.Steps[4];
            var xb=x.Choice.Board;
            var yb=y.Choice.Board;
            if(a.Castle||b.Castle||Checked(xb)||Checked(yb))return null;
            bool us=x.White;
            string op=Colour(!us),origin=Algebraic(a.From),dest=Algebraic(a.To),name=Name(a.Piece);
            bool Queen(char p)=>Value(p)==9;
            bool HasQueen(ChessBoard z)=>Men(z).Any(p=>Queen(At(z,p)));
            if(Queen(f.Captured)&&Queen(f.Piece)&&Queen(h.Captured)&&Queen(h.Piece)&&Queen(g.Captured)&&Queen(i.Captured)&&
               f.To==g.To&&h.To==i.To&&Value(g.Piece)==100&&Value(i.Piece)!=100&&ActionId(c)==ActionId(d)&&c.Piece==d.Piece&&
               c.San==d.San&&!HasQueen(g.After)&&!HasQueen(i.After))
                return new("recapturer","Who takes over after the queens go?", $"Both lines include {c.San}. Compare the piece that recaptures the queen and the square it leaves behind.",
                    $"{Sequence(x,5)} brings the king from {Algebraic(g.From)} to {Algebraic(g.To)}.",
                    $"{Sequence(y,5)} brings the {Name(i.Piece)} from {Algebraic(i.From)} to {Algebraic(i.To)} instead.",
                    "Price the transition",$"Without queens, the king can be a useful defender. Compare the entry squares it covers on {Algebraic(g.To)} with the activity of the {Name(i.Piece)} on {Algebraic(i.To)}. Which pawn break is harder to meet?",[g.From,g.To,i.From,i.To]);

            bool LegalSample(ChessBoard z,Move m)=>Ordinary(m)&&!(FormatMoveText(m).Contains('x')&&At(z,m.NewPosition)==' ');
            var pairs=(from t in x.Choice.Replies.Where(m=>LegalSample(xb,m))
                       join u in y.Choice.Replies.Where(m=>LegalSample(yb,m)) on ToUciMove(t) equals ToUciMove(u)
                       where At(xb,t.NewPosition)==At(yb,u.NewPosition)
                       select (t,u)).OrderBy(p=>ToUciMove(p.t),StringComparer.Ordinal).ToArray();
            bool Direct(Move m)=>ToUciMove(m)==x.ReplyId||ToUciMove(m)==y.ReplyId;
            var checks=pairs.Where(p=>FormatMoveText(p.u).EndsWith('+')&&!GivesCheck(p.t)).ToArray();
            foreach(var (t,u) in checks)
            {
                if(!Direct(t)&&checks.Any(p=>Direct(p.t)))continue;
                Position King(ChessBoard z)=>Squares.First(p=>At(z,p)==(us?'K':'k'));
                var k=King(xb); var j=King(yb);
                var left=PlayCopy(xb,t); var right=PlayCopy(yb,u);
                var v=t.NewPosition;
                if(k==j&&(!"BRQ".Contains(TypeAt(left,v))||!Sees(right,v,j)||!Sees(left,v,a.To)||!Sees(left,v,k,a.To)))continue;
                if(k==j&&!Direct(t)&&!right.Moves(false,true).Any(m=>m.NewPosition==v))continue;
                var response=CapturesAt(left,v).FirstOrDefault(m=>m.OriginalPosition==a.To);
                string answer=response!=null?FormatMoveText(response):"";
                return new("intercept","Can the check be neutralised?", $"Test the move from {Algebraic(t.OriginalPosition)} to {Algebraic(v)} after both choices. Do you still have to answer a check?",
                    $"After {a.San}, {FormatMoveText(t)} comes without check. "+(k==j?$"The {name} on {dest} cuts the line to {Algebraic(k)}.":$"The king is on {Algebraic(k)}.")+(response!=null?$" {answer} is legal.":"")+$" The search gives {Sequence(x)}.",
                    $"{Sequence(y)}: "+(y.ReplyId==ToUciMove(t)?$"{FormatMoveText(u)} forces a reply.":$"the alternative {FormatMoveText(u)} would force a reply.")+$" The king is on {Algebraic(j)}.",
                    "Check the cost of prevention",response!=null?$"After {answer}, count the material again. A legal capture is not necessarily a safe one.":$"What did {a.San} give up on {origin}? Compare that cost with answering {FormatMoveText(u)} only if it comes.",[a.To,k,j,t.OriginalPosition,v]);
            }
            if(!a.Quiet||!b.Quiet)return null;
            foreach(var (t,u) in pairs)
            {
                var v=t.NewPosition;
                if(At(xb,v)==' '||v==a.To||v==b.To||v==a.From||v==b.From||Sees(root,a.From,v))continue;
                var left=PlayCopy(xb,t); var right=PlayCopy(yb,u);
                var first=CapturesAt(left,v); var second=CapturesAt(right,v);
                var extra=first.FirstOrDefault(m=>m.OriginalPosition==a.To&&!second.Any(n=>At(right,n.OriginalPosition)==a.Piece));
                if(extra==null||second.Length==0)continue;
                var keep=second.FirstOrDefault(m=>TypeAt(right,m.OriginalPosition)!='P')??second[0];
                var z=keep.OriginalPosition;
                if(z==a.From||z==b.To||!first.Any(m=>m.OriginalPosition==z&&At(left,z)==At(right,z)))continue;
                string target=Algebraic(v);
                return new("reserve","Which piece can stay put?", $"Test {op} taking on {target} from {Algebraic(t.OriginalPosition)}. Which move gives you a different way to recapture?",
                    $"After {a.San} {FormatMoveText(t)}, {FormatMoveText(extra)} is legal. The engine line starts {Sequence(x)}.",
                    $"After {b.San} {FormatMoveText(u)}, no {name} can recapture there. You could play {FormatMoveText(keep)}. The line starts {Sequence(y)}.",
                    "Compare the pieces left behind",$"With {FormatMoveText(extra)}, the {Name(At(right,z))} on {Algebraic(z)} can stay put. What would it stop guarding after {FormatMoveText(keep)} instead? Check the next capture before choosing.",[a.From,a.To,t.OriginalPosition,v,z]);
            }
            if(Value(c.Piece)==1&&c.From==a.To&&c.Quiet&&Value(a.Piece)==1&&f.From!=c.To&&Value(f.Piece) is >1 and <100&&
               OurMan(At(root,f.From),!us)&&r.From!=f.From&&r.To!=f.From&&Sees(c.After,c.To,f.From)&&!Sees(xb,a.To,f.From)&&
               Untouched(y,f.From,3)&&Untouched(y,a.From,3))
                return new("race","What is the second push for?", $"Track the pawn on {origin} and the {Name(f.Piece)} on {Algebraic(f.From)}. Can you gain space and make a piece move at the same time?",
                    $"{Sequence(x)} attacks the {Name(f.Piece)}. {op} moves it with {f.San}.",
                    $"{Sequence(y)} leaves the pawn on {origin}. Compare the job of the {Name(f.Piece)} on {Algebraic(f.From)} with what it can do from {Algebraic(f.To)}.",
                    "Price the space",$"After {f.San}, the line goes {g.San}. Did the advance to {Algebraic(c.To)} drive the {Name(f.Piece)} to a worse square, or help it regroup?",[a.From,a.To,c.To,f.From,f.To]);
            foreach(var (t,u) in pairs)
            {
                var v=t.NewPosition;
                if(TypeAt(xb,t.OriginalPosition)!='P'||At(xb,v)!=' '||GivesCheck(t)||GivesCheck(u))continue;
                var left=PlayCopy(xb,t); var right=PlayCopy(yb,u);
                string target=Algebraic(v);
                if(Value(a.Piece)>1)
                {
                    if(!Sees(left,v,a.To)||At(right,a.To)!=' '||Sees(xb,t.OriginalPosition,a.To)||
                       Squares.Any(p=>OurMan(At(right,p),us)&&Sees(right,v,p)))continue;
                    var escape=left.Moves(false,true).Where(m=>m.OriginalPosition==a.To&&Ordinary(m)&&At(left,m.NewPosition)==' '&&m.NewPosition!=a.From)
                        .OrderBy(ToUciMove,StringComparer.Ordinal).FirstOrDefault(m=>!PlayCopy(left,m).Moves(false,true).Any(n=>n.NewPosition==m.NewPosition));
                    if(escape==null)continue;
                    return new("harass","Which pawn push gains time?", $"Test the pawn advance from {Algebraic(t.OriginalPosition)} to {target}. Which placement lets {op} attack a piece while gaining space?",
                        $"{a.San} {FormatMoveText(t)} attacks your {name} on {dest}. One legal escape is {FormatMoveText(escape)}. The engine line starts {Sequence(x)}.",
                        $"After {b.San} {FormatMoveText(u)}, that pawn attacks none of your pieces. The line here is {Sequence(y)}.",
                        "Do you welcome the chase?", $"Compare the {name} on {Algebraic(escape.NewPosition)} with its job on {dest}. If the escape helps you, the pawn advance may have spent a move without gaining time.",[a.To,t.OriginalPosition,v,escape.NewPosition]);
                }
                var targets=FileOrder.Where(p=>OurMan(At(left,p),us)&&Value(At(left,p))>1&&Sees(left,v,p)&&At(right,p)==At(left,p)).ToArray();
                if(targets.Length==0)continue;
                var hit=targets[0];
                var answer=CapturesAt(left,v).FirstOrDefault(m=>m.OriginalPosition==a.To);
                var others=CapturesAt(right,v);
                if(answer==null||others.Length==0||others.Any(m=>TypeAt(right,m.OriginalPosition)=='P'))continue;
                var keeper=others[0].OriginalPosition;
                return new("leverguard","Can you meet the push with a pawn?", $"Test {op} advancing to {target} against your {Name(At(left,hit))} on {Algebraic(hit)}. Which defender could stay put?",
                    $"{a.San} {FormatMoveText(t)} allows {FormatMoveText(answer)}. The engine line begins {Sequence(x)}.",
                    $"{b.San} {FormatMoveText(u)} leaves no pawn capture on {target}. {FormatMoveText(others[0])} is possible. The line begins {Sequence(y)}.",
                    "Weigh the pawn commitment",$"The pawn cannot go back to {origin}. Is keeping the {Name(At(right,keeper))} on {Algebraic(keeper)} worth the change in cover? Check what can take back on {target}.",[a.From,a.To,v,hit]);
            }
            return null;
        }

        // A root line can teach a concrete idea even when comparing scores
        // would be misleading. Never present these as two verified plans.
        private static Scene[]? StudyPlan(string fen,Reading[] rows)
        {
            if(rows.Length<2||rows[0].Depth<12||ReadChoice(fen,rows[0]) is not Choice first)return null;
            var root=ChessBoard.LoadFromFen(fen,AutoEndgameRules.All);
            if(root.IsEndGame||Checked(root)||MakePath(root,first,first.Row,first.Line) is not PathStudy x||x.Steps.Length<5)return null;
            var line=x.Steps;
            var a=line[0]; var r=line[1]; var c=line[2]; var f=line[3]; var g=line[4];
            if(!a.Quiet||a.Castle)return null;
            var others=rows.Skip(1).Take(2).Where(p=>p.Depth==first.Row.Depth&&p.Moves.Length>0&&p.Moves[0]!=first.Row.Moves[0])
                .Select(p=>ReadChoice(fen,p)).OfType<Choice>().ToArray();
            if(others.Length==0)return null;
            string seq3=Sequence(x),seq5=Sequence(x,5),dest=Algebraic(a.To),mover=Name(a.Piece),opp=Colour(!x.White);
            Scene[] Lesson(string title,string question,string evidence,string ending,string test,Position[] marks)=>[
                new(title,question,marks.Distinct().ToArray()),
                new("Trace one line",evidence,[a.From,a.To],true,Detail:Sequence(x,line.Length)),
                new(ending,test,marks.Distinct().ToArray(),Detail:"One search line, not a verified comparison of scores.")];
            var after3=c.After;
            foreach(var y in others)
            {
                if(y.Row.Moves[1]!=ActionId(r)||PositionKey(ChessBoard.LoadFromFen(y.Line[3].Fen))!=PositionKey(after3))continue;
                string alt=string.Join(" ",y.Line.Skip(1).Take(3).Select(m=>m.MoveText)),reply=r.San,finish=c.San;
                return Lesson("Compare the move orders",
                $"After {reply}, can you reach the same position from two different starting moves?",
                $"{seq3} and {alt} converge: same pieces, turn and move rights.",
                "Test the first reply",
                $"The shared position is not proof of equal value. Where could {opp} deviate before {finish}?",[a.From,a.To,y.To,c.To]);
            }
            bool repeated=first.Row.Reference?.Any(p=>p.Depth==12&&p.Moves.Take(5).SequenceEqual(first.Row.Moves.Take(5))&&ReadChoice(fen,p)!=null)==true;
            if(!repeated&&Math.Abs(first.Row.Score)<=4.5&&others.Any(y=>Math.Abs(first.Row.Score-y.Row.Score)<=.650001))return null;
            string response=f.San;
            var pawns=FileOrder.Where(t=>At(root,t)==(x.White?'p':'P')).ToArray();
            bool Still(Position t,int n)=>line.Take(n).All(m=>m.To!=t&&m.From!=t);
            if(c.To==a.From&&c.Quiet&&!c.Castle)
            {
                string start=Algebraic(c.From),piece=Name(c.Piece),attacker=Name(r.Piece),home=Algebraic(a.From),attack=Algebraic(r.To);
                foreach(var t in FileOrder.Where(p=>At(root,p)==(x.White?'P':'p')))
                {
                    if(!Still(t,3)||!Sees(after3,a.From,t)||!Sees(after3,r.To,t))continue;
                    string target=Algebraic(t);
                    return Lesson("Make room for a defender",
                $"Where could the {piece} on {start} defend {target} if you first clear {home}?",
                $"{seq3} puts the {piece} on the square your {mover} vacated. It now covers {target}, attacked by the {attacker} on {attack}.",
                "Reassess the pressure",
                $"Can {opp} bring another attacker to {target}? Check whether the {piece} can leave {home} without conceding that pawn.",[c.From,a.From,t,r.To]);
                }
            }
            if(Value(r.Piece)==1&&r.Quiet&&c.Quiet&&c.From==a.To&&Sees(first.Board,a.To,r.From)&&Sees(after3,c.To,r.To))
            {
                string target=Algebraic(r.From),finish=Algebraic(c.To),attack=Algebraic(r.To);
                return Lesson("The target moves too",
                $"Follow the pawn on {target}. Can it shake off the {mover} by advancing?",
                $"{seq3} keeps the pawn under attack on {attack}. The {mover} has followed it from {dest} to {finish}.",
                "Count the defenders",
                $"Which piece has to protect {attack} now? Check what it would give up elsewhere before assuming you can take the pawn.",[a.From,r.From,r.To,c.To]);
            }
            foreach(var (j,k) in new[]{(0,2),(0,4),(2,4)})
            {
                var u=line[j]; var v=line[k];
                if(!"BRQ".Contains(char.ToUpperInvariant(u.Piece))||v.From!=u.To||v.Piece!=u.Piece||!u.Quiet||!v.Quiet||
                   line.Skip(j+1).Take(k-j-1).Any(m=>m.From==u.To||m.To==u.To||(m.Castle&&OurMan(m.Piece,x.White))))continue;
                var origin=j==2&&u.From==a.To?a.From:u.From;
                string start=Algebraic(origin),entry=Algebraic(u.To),finish=Algebraic(v.To),piece=Name(u.Piece);
                var firstBoard=u.After; var secondBoard=v.After;
                foreach(var t in pawns)
                {
                    if(!Still(t,5)||!Sees(firstBoard,u.To,t)||!Sees(secondBoard,v.To,t))continue;
                    string target=Algebraic(t);
                    return Lesson("Keep the target in sight",
                $"Trace the {piece} from {start}. Which enemy pawn stays in its sights from two different squares?",
                $"{seq5}: the {piece} attacks {target} from both {entry} and {finish}. Compare the defender's options at each step.",
                "Look for a second job",
                $"Compare the lines from {entry} and {finish}. What else does the {piece} now cover, and can a defender of {target} afford to move?",[origin,u.To,v.To,t]);
                }
            }
            foreach(var (u,v) in new[]{(a,c),(c,g)})
            {
                if(Value(u.Piece)!=100||v.From!=u.To||!u.Quiet||!v.Quiet||u.Castle||v.Castle)continue;
                string start=Algebraic(u.From),entry=Algebraic(u.To),finish=Algebraic(v.To);
                foreach(var t in pawns.Where(t=>Still(t,5)).OrderBy(t=>KingSteps(t,v.To)))
                {
                    int before=KingSteps(u.From,t),after=KingSteps(v.To,t);
                    string target=Algebraic(t);
                    if(after<before&&after<=2)return Lesson("Improve the king in stages",
                $"Which pawn comes within reach if the king moves twice? Count from {start} before you calculate.",
                $"{seq5} takes the king via {entry} to {finish}. The distance to {target} drops from {before} to {after} king steps on an empty board.",
                "Account for the opposition",
                $"Those steps ignore controlled squares. Which approach can {opp} cut off, and what can you do on the other wing in the meantime?",[u.From,u.To,v.To,t]);
                }
                if(u!=a||Value(r.Piece)!=100||Value(f.Piece)!=100)continue;
                foreach(var t in FileOrder.Where(p=>p.Y==r.To.Y))
                {
                    if(KingSteps(t,v.To)!=1||Math.Abs(t.X-r.To.X)!=2||Math.Abs(t.X-v.To.X)>=Math.Abs(v.To.X-r.To.X)||
                       KingSteps(t,a.From)<=1||At(after3,t)!=' ')continue;
                    string target=Algebraic(t),attack=Algebraic(r.To);
                    return Lesson("Cut off the king",
                "Look at the gap between the kings. Which square could you deny without giving check?",
                $"{seq3} puts your king on {finish}. It now controls {target}, two files from the opposing king on {attack}.",
                "Test the detour",
                $"In the line, {opp} plays {response}. What route is left around {target}, and how can you use the time that costs?",[a.From,v.To,t,r.To]);
                }
            }
            if(Value(c.Piece)==1&&c.Quiet&&Value(g.Piece)>Value(f.Piece)&&g.Quiet&&g.From!=a.To&&Still(g.From,3)&&
               Sees(f.After,f.To,g.From)&&!Sees(after3,f.From,g.From))
            {
                string start=Algebraic(c.From),entry=Algebraic(c.To),finish=Algebraic(g.To),home=Algebraic(g.From),piece=Name(g.Piece);
                foreach(var t in pawns)
                {
                    string target=Algebraic(t);
                    if(Still(t,5)&&Sees(g.After,c.To,t))return Lesson("What interrupts the break?",
                $"Before committing the pawn from {start}, look for a reply that attacks a more valuable piece.",
                $"{seq5}: the pawn on {entry} attacks {target}, but {response} attacks your {piece} on {home}. It moves to {finish}.",
                "Return to the pawn tension",
                $"After moving the {piece}, check the contact between {entry} and {target} again. Who benefits from opening the file now?",[c.From,t,g.From,f.To]);
                }
            }
            if(r.To==a.To&&r.Captured==a.Piece&&c.Captured!=' '&&c.San.EndsWith('+')&&g.San.EndsWith('+')&&g.From==c.To&&Value(f.Piece)==100)
            {
                string attacker=Name(r.Piece),piece=Name(c.Captured),entry=Algebraic(c.To),finish=Algebraic(g.To);
                return Lesson("Can the offer be taken?",
                $"If {opp} takes your {mover} on {dest}, where does your first check come from?",
                $"{seq5}: the {attacker} takes on {dest}. You take the {piece} on {entry} with check and give a second check from {finish}.",
                "Calculate the exit",
                $"Look at the king after {response}. Does the second check keep the initiative, or can {opp} offer an exchange? Count the material before trading.",[a.From,a.To,c.To,g.To]);
            }
            var after5=g.After;
            if(Value(f.Piece)==1&&f.Quiet&&Still(f.From,3)&&g.Quiet&&g.From==a.To&&Sees(first.Board,a.To,f.From)&&Sees(after5,g.To,f.To))
            {
                string target=Algebraic(f.From),attack=Algebraic(f.To),finish=Algebraic(g.To);
                return Lesson("The target moves too",
                $"Does {opp} have to defend the pawn on {target}, or can it advance?",
                $"{seq5}: your {mover} attacks {target} from {dest}. After {response} the pawn is on {attack}, still under pressure from {finish}.",
                "Trace the blockade",
                $"What does the pawn control from {attack}? Compare stopping it with exchanging it, and check which file would open.",[a.From,f.From,f.To,g.To]);
            }
            if(Value(a.Piece)==100&&Value(r.Piece)==100&&c.From==a.To&&c.Quiet&&Value(f.Piece)==100&&char.ToUpperInvariant(g.Piece)=='B'&&g.San.EndsWith('+')&&!Sees(after5,g.To,f.To))
            {
                string finish=Algebraic(c.To),blocker=Name(g.Piece),entry=Algebraic(g.To),check=g.San;
                foreach(var p in Sight(after5,f.To,x.White).Where(p=>Still(p,5)))
                {
                    string start=Algebraic(p),piece=Name(At(root,p));
                    return Lesson("Open the line with tempo",
                $"Which piece is standing in front of your {piece} on {start}? Where could it move with check?",
                $"{seq5}: the king reaches {finish} via {dest}. After {response}, the {blocker} moves to {entry}, uncovering check from {start}.",
                "Use the discovered check",
                $"Look for the king’s legal exits after {check}. Which route does your king on {finish} rule out?",[p,g.From,g.To,f.To,c.To]);
                }
            }
            if(Value(a.Piece)==1&&Value(g.Piece)==1&&g.Quiet&&g.From!=a.To&&!line.Skip(1).Take(3).Any(m=>m.From==a.To||m.To==a.To)&&
               Sees(after5,a.To,g.To)&&line.Length>5&&Value(line[5].Piece)==1&&line[5].To==g.To&&Value(line[5].Captured)==1&&Men(after5).Any(p=>At(after5,p)==(x.White?'R':'r')))
            {
                string target=Algebraic(g.To),take= line[5].San;
                return Lesson("Prepare the pawn break",
                "Which pawn move would open a file, and what would protect the advancing pawn?",
                $"{seq5} {take}: the pawn on {dest} supports the advance to {target}. The reply {take} takes the pawn on that square.",
                "Find the entry square",
                "After the exchange, which file has fewer pawns? Find a route in for a rook before you commit to the break.",[a.From,a.To,g.From,g.To,line[5].From]);
            }
            if("BRQ".Contains(char.ToUpperInvariant(c.Piece))&&c.Quiet&&g.Quiet&&g.From==c.To&&g.To!=c.From&&c.From!=a.To)
            {
                string piece=Name(c.Piece),entry=Algebraic(c.To),finish=Algebraic(g.To);
                foreach(var t in pawns)
                {
                    if(!Still(t,5)||!Sees(after5,g.To,t)||Sees(after3,c.To,t))continue;
                    foreach(var p in Sight(root,t,x.White).Where(p=>Still(p,5)&&Sees(after5,p,t)))
                    {
                        string partner=Name(At(root,p)),start=Algebraic(p),target=Algebraic(t);
                        return Lesson("Build pressure in stages",
                $"Which pawn is already under pressure, and how can the {piece} join the attack?",
                $"{seq5}: the {piece} goes via {entry} to {finish}, where it joins the {partner} on {start} in attacking {target}.",
                "Test the defence",
                $"Can {opp} move the pawn on {target} with tempo? Look for a check before counting attackers and defenders.",[c.From,c.To,g.To,p,t]);
                    }
                }
            }
            return null;
        }
    }
}
