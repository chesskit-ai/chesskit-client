using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private static partial class PositionTutor
    {
        // The piece placement is not enough for a transposition.
        private static string PositionKey(ChessBoard b)
        {
            var fields=b.ToFen().Split(' ');
            if(fields[3]!="-"&&!b.Moves(false,true).Any(m=>TypeAt(b,m.OriginalPosition)=='P'&&
               m.OriginalPosition.X!=m.NewPosition.X&&At(b,m.NewPosition)==' '))fields[3]="-";
            return string.Join(" ",fields.Take(4));
        }

        // Require the feature to survive the first reply and follow-up
        // in both lines. These are geometric comparisons, not tactics.
        private static QuietLesson? AnchorLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var m=x.First;
            if(!m.Quiet||!y.First.Quiet||Men(root).Length>12)return null;
            bool white=x.White;
            var dest=m.To;
            var from=m.From;
            string s=Algebraic(dest),f=Algebraic(from),label=Colour(!white);
            char man=char.ToUpperInvariant(m.Piece);
            ChessBoard[] left=[x.Choice.Board,x.Reply.After,x.Steps[2].After];
            ChessBoard[] right=[y.Choice.Board,y.Reply.After,y.Steps[2].After];
            bool Stays(PathStudy path,Position t)=>path.Steps.Take(3).All(p=>p.From!=t&&p.To!=t&&!p.Castle);
            bool Fixed(Position t)=>Stays(x,t)&&Stays(y,t);
            bool stable=left.All(b=>At(b,dest)==m.Piece);
            var men=FileOrder.Where(p=>At(root,p)!=' ').ToArray();
            var pawns=men.Where(p=>TypeAt(root,p)=='P').ToArray();
            string Three(PathStudy path)=>string.Join(" ",path.Steps.Take(3).Select(p=>p.San));
            string reply=Three(y),main=Three(x);
            Position Forward(Position p,bool w)=>Sq(p.X,p.Y+(w?1:-1));
            Position Goal(Position p,bool w)=>Sq(p.X,w?7:0);
            bool Passed(Position p)=>!pawns.Any(q=>At(root,q)!=At(root,p)&&Math.Abs(p.X-q.X)<=1&&
                (At(root,p)=='P'?p.Y<q.Y:p.Y>q.Y));
            string Join(Position[] list)=>string.Join(", ",list.Select(Algebraic));
            if(stable&&!m.Castle)
            {
                foreach(var pawn in pawns)
                {
                    if(!OurMan(At(root,pawn),!white)||!Passed(pawn)||Forward(pawn,!white)!=dest||
                        !Fixed(pawn)||!right.All(b=>At(b,dest)==' '))continue;
                    string t=Algebraic(pawn);
                    return new("blockade","Who stops the passer?", $"The pawn on {t} has no opposing pawn ahead on its file or its neighbours. Where does it tie down a piece?",
                        $"{main} keeps the {Name(man)} on {s}. The pawn cannot advance straight through it.",
                        $"{reply} leaves {s} empty. Check whether the push is safe before committing a piece to the blockade.",
                        "Can the blockader leave?", $"If {label} drives the {Name(man)} off {s}, what still covers the route to {Algebraic(Goal(pawn,!white))}? A blockade costs activity if no one else can take over.",[pawn,dest,Goal(pawn,!white)]);
                }
                if(man=='P'&&Passed(from)&&Stays(y,from)&&KingSteps(dest,Goal(dest,white))<=4)
                {
                    var stop=Goal(dest,white);
                    var next=Forward(dest,white);
                    int d=KingSteps(dest,stop);
                    string n=Algebraic(next);
                    string block=At(left[2],next)!=' '?$"A {Name(At(left[2],next))} occupies {n}.":$"The next square, {n}, is empty.";
                    return new("passer","Push now or improve first?", $"Compare the passed pawn on {f} with the time needed to bring a piece in front of it.",
                        $"{main} leaves it on {s}, {d} single step{(d==1?"":"s")} from {Algebraic(stop)}. {block}",
                        $"{reply} leaves the pawn on {f}. What did you gain for delaying its advance?",
                        "Find the blockade", $"Test whether {label} can stop the pawn on {n} without giving up activity elsewhere. Distance alone does not win a race.",[from,dest,next,stop]);
                }
                var lane=FileOrder.Where(p=>p.X==dest.X).ToArray();
                if(man=='R'&&dest.X!=from.X&&left.All(b=>!lane.Any(p=>At(b,p)==(white?'P':'p')))&&
                    right.All(b=>!lane.Any(p=>At(b,p)==m.Piece)))
                {
                    var targets=pawns.Where(p=>OurMan(At(root,p),!white)&&p.X==dest.X&&Fixed(p)&&left.All(b=>Sees(b,dest,p))).ToArray();
                    var entry=Sq(dest.X,white?6:1);
                    bool access=left.All(b=>!lane.Any(p=>TypeAt(b,p)=='P')&&At(b,entry)==' '&&Sees(b,dest,entry));
                    if(targets.Length>0||access)
                    {
                        bool hit=targets.Length>0;
                        var square=hit?targets[0]:entry;
                        var defend=Sight(left[2],square,!white);
                        string t=Algebraic(square);
                        string cover=defend.Length>0?$"{label} covers {t} from {Join(defend)}.":$"No enemy piece covers {t} there.";
                        return new("file","What is the file for?", $"Look past the rook move. Which square on the {s[0]}-file gives you a reason to occupy it?",
                            $"{main} gives the rook on {s} a clear line to {(hit?"the pawn on ":"the entry square ")}{t}. {cover}",
                            $"{reply} leaves your rooks off the {s[0]}-file. What does {y.Steps[2].San} achieve before you commit a rook?",
                            hit?"Tie down the defence":"Check the entry square",hit?$"If the pawn advances, check what it stops guarding. If it stays, can you add an attacker before {label} contests the file?":
                            $"A clear file is not a safe landing. Can {label} contest {t} or exchange the rook before it gets there?",[from,dest,square]);
                    }
                }
                if(man=='K'&&!men.Any(p=>TypeAt(root,p)=='Q')&&right.All(b=>At(b,dest)!=m.Piece))
                {
                    var choices=pawns.Where(p=>Fixed(p)&&KingSteps(from,p)>KingSteps(dest,p)&&KingSteps(dest,p)<=3&&
                        right.All(b=>KingSteps(Squares.First(k=>At(b,k)==m.Piece),p)>KingSteps(dest,p))).OrderBy(p=>KingSteps(dest,p)).ToArray();
                    if(choices.Length>0)
                    {
                        var p=choices[0];
                        string t=Algebraic(p);
                        bool own=OurMan(At(root,p),white);
                        return new("king","Which wing needs the king?", $"Count the king steps to {(own?"your":"the enemy")} pawn on {t}. What is the cost of spending a tempo elsewhere?",
                            $"{main} brings the king to {s}, cutting the distance to {t} from {KingSteps(from,p)} to {KingSteps(dest,p)} on an empty board.",
                            $"{reply} leaves your king farther from {t}. Is the activity you gained worth the extra distance?",
                            "What blocks the approach?",own?$"Can the king take over the defence of {t} and free another piece? First check which approach squares {label} controls.":EntryRoute(left[2],dest,p),[from,dest,p]);
                    }
                }
                if(man=='P'&&Stays(y,from))
                {
                    var bishops=men.Where(p=>At(root,p)==(white?'B':'b')&&Fixed(p)&&Sees(root,p,from)).ToArray();
                    if(bishops.Length>0)
                    {
                        var bishop=bishops[0];
                        string t=Algebraic(bishop);
                        var horizons=men.Where(p=>OurMan(At(root,p),!white)&&TypeAt(root,p)!='K'&&Fixed(p)&&!Sees(root,bishop,p)&&
                            left.All(b=>Sees(b,bishop,p))).ToArray();
                        int col=from.X+Math.Sign(from.X-bishop.X),row=from.Y+Math.Sign(from.Y-bishop.Y);
                        if(horizons.Length>0||col is >=0 and <8&&row is >=0 and <8&&left.All(b=>At(b,Sq(col,row))==' '&&Sees(b,bishop,Sq(col,row))))
                        {
                            var target=horizons.Length>0?horizons[0]:Sq(col,row);
                            string end=Algebraic(target);
                            string gain=horizons.Length>0?$"The bishop now attacks the {Name(At(root,target))} there.":"The bishop has a new line into play.";
                            return new("diagonal","Which bishop needs space?", $"The pawn on {f} stands in front of the bishop on {t}. What would moving it uncover?",
                                $"{main} opens the diagonal from {t} through {f} to {end}. {gain}",
                                $"{reply} keeps the pawn on {f} and that diagonal closed. Which other piece can do the bishop’s job?",
                                "Can the diagonal stay open?", $"Look for a way for {label} to interpose on the line to {end}. Then check the squares the pawn stopped guarding when it left {f}.",[bishop,from,target]);
                        }
                    }
                }
                foreach(var p in pawns)
                {
                    string t=Algebraic(p),weak=PawnState(root,p);
                    if(weak==""||!Fixed(p)||Sees(root,from,p)||!left.All(b=>Sees(b,dest,p)&&PawnState(b,p)==weak))continue;
                    int Count(ChessBoard b)=>Sight(b,p,white).Length;
                    if(!Enumerable.Range(0,3).All(i=>Count(left[i])>Count(right[i])&&Count(left[i])>Count(root)))continue;
                    bool own=OurMan(At(root,p),white);
                    string noun=own?"defender":"attacker";
                    string release=Count(left[2])>1?$"Which defender can you now release from {t}? Check its other duties before you move it.":
                        $"Can {label} chase the only defender of {t} away from {s}? Look for a second way to support the pawn.";
                    return new("pressure",own?"Who takes over the defence?":"Which pawn ties down a piece?", $"Count the {(own?"defenders":"attackers")} of the {weak} pawn on {t} before and after the first move.",
                        $"{main} keeps the {Name(man)} on {s} bearing on {t}. The count goes from {Count(root)} to {Count(left[2])}.",
                        $"{reply} leaves {Count(right[2])} {noun}{(Count(right[2])==1?"":"s")} on {t}. Can the pawn move instead?",
                        "Follow the second job",own?release:$"An extra attack is not a win. If {label} reinforces {t}, which square does the new defender give up?",[p,from,dest]);
                }
            }
            if(x.ReplyId==y.ReplyId&&PositionKey(left[2])==PositionKey(right[2]))
            {
                string r=x.Reply.San;
                var resource=x.Choice.Replies.Where(p=>At(left[0],p.NewPosition)!=' '||FormatMoveText(p).EndsWith('+'))
                    .OrderBy(ToUciMove,StringComparer.Ordinal).FirstOrDefault(p=>!y.Choice.Replies.Any(q=>ToUciMove(q)==ToUciMove(p)));
                return new("order","Are these different plans?", $"Assume {label} plays {r} against both. Can you reach the same position in a different order?",
                    $"{main} gets there by starting with {m.San}. What can the opponent do before {x.Steps[2].San}?",
                    $"{reply} reaches exactly the same position, including the side to move and castling rights.",
                    "Test the move order",resource!=null?$"After {m.San}, test {FormatMoveText(resource)} instead of {r}. That move is not legal after {y.First.San}. Does the extra option matter?":
                    $"Both lines converge after {r}. Look for a reason to deviate on the first reply, not a difference in the resulting board.",[dest,y.First.To,x.Reply.To]);
            }
            if(stable&&"BNRQ".Contains(man))
            {
                foreach(var p in men)
                {
                    if(TypeAt(root,p)=='K'||!Fixed(p)||Sees(root,from,p)||!Enumerable.Range(0,3).All(i=>Sees(left[i],dest,p)&&
                        Sight(left[i],p,white).Length>Sight(right[i],p,white).Length))continue;
                    bool own=OurMan(At(root,p),white);
                    string t=Algebraic(p);
                    if(own&&Sight(root,p,!white).Length==0)continue;
                    if(!own&&TypeAt(root,p)=='P'&&!"cdef".Contains(t[0]))continue;
                    var attack=Sight(left[2],p,!white);
                    var cover=Sight(left[2],p,white);
                    if(own&&attack.Length==0)continue;
                    string support=attack.Length>0?$"{label} covers {t} from {Join(attack)}.":$"No enemy piece covers {t} there.";
                    string name=Name(At(root,p));
                    var extra=cover.Where(u=>u!=dest).ToArray();
                    string point=own?(extra.Length>0?$"With {s} covering {t}, can the piece on {Algebraic(extra[0])} take a more active role? Check the exchange sequence first.":
                        $"The {Name(man)} on {s} is the only defender of {t}. Test whether {label} can drive it away."):
                        (attack.Length>0?$"If you trade on {t}, who recaptures? Check whether the defender on {Algebraic(attack[0])} also guards another entry square.":
                        $"The {name} on {t} has no defender in this position. It may still move or gain time with a threat. Check whose turn it is.");
                    return new("coordination",own?"Can a defender change jobs?":"How much pressure is enough?",
                        $"Compare the {(own?"defence of your ":"pressure on the ")}{name} on {t}. Which piece changes the count?",
                        $"{main} brings the {Name(man)} on {s} into contact with {t}. "+(own?$"{label} attacks from {Join(attack)}.":support),
                        $"{reply} leaves fewer pieces {(own?"defending ":"attacking ")}{t}. What did you gain instead?",
                        own?"Find the spare defender":"Look for a second duty",point,[dest,p]);
                }
            }
            if(man=='P'&&Stays(y,from))
            {
                if(stable)
                {
                    foreach(var p in pawns)
                    {
                        if(At(root,p)!=m.Piece||!Fixed(p)||!Sees(left[0],dest,p)||Sight(root,p,!white).Length==0||
                            !left.All(b=>Sight(b,p,!white).Length>0))continue;
                        string u=Algebraic(p),t=Algebraic(Forward(dest,white));
                        return new("chain","Which pawn holds the chain?", $"What changes if you defend {u} with a pawn instead of a piece?",
                            $"{main} keeps the pawn on {s} supporting {u} under pressure from {Join(Sight(left[2],p,!white))}.",
                            $"{reply} leaves the pawn on {f}. Count the pieces still needed to hold {u}.",
                            "Test the base", $"Before advancing {s} to {t}, check what would defend {u} afterwards. Could {label} attack the support pawn instead?",[dest,p,from]);
                    }
                }
                foreach(string t in new[]{"d4","e4","d5","e5","c4","c5","f4","f5","d3","e3","d6","e6"})
                {
                    var p=Sq(t[0]-'a',t[1]-'1');
                    if(!Sees(root,from,p)||!right.All(b=>At(b,p)==' '&&Sees(b,from,p))||
                        !left.All(b=>At(b,p)==' '&&!Sight(b,p,white).Any(v=>TypeAt(b,v)=='P')))continue;
                    var knights=men.Where(u=>At(root,u)==(white?'n':'N')&&Fixed(u)&&Sees(root,u,p)).ToArray();
                    if(knights.Length==0||!x.Choice.Replies.Any(r=>r.OriginalPosition==knights[0]&&r.NewPosition==p))continue;
                    return new("concession","Which square did the pawn leave?", $"Track the knight on {Algebraic(knights[0])}. What changes if your pawn no longer controls {t}?",
                        $"{m.San} leaves {t} without pawn protection. The knight can legally jump there. In this example {label} chooses {x.Reply.San}.",
                        $"{reply} keeps the pawn on {f} controlling {t}. Compare the other duties of that pawn.",
                        "Is the square usable?", $"Test a knight landing on {t} against a piece exchange. A hole matters only if {label} can use it without losing time or material.",[from,p,knights[0]]);
                }
            }
            return null;
        }
    }
}
