using Chess;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private static partial class PositionTutor
    {
        private sealed record PlanStep(Position From, Position To, char Piece, char Captured, HistoryEntry Entry)
        {
            public string San => Entry.MoveText;
            public bool Castle => San.StartsWith("O-");
            public bool Quiet => Captured==' ' && !San.Contains('+') && !San.Contains('#');
            public ChessBoard After => ChessBoard.LoadFromFen(Entry.Fen);
        }

        private sealed record PathStudy(Choice Choice, Reading Check, PlanStep[] Steps, ChessBoard End)
        {
            public bool Alternative { get; init; }
            public PlanStep First => Steps[0];
            public PlanStep Reply => Steps[1];
            public string ReplyId => Algebraic(Reply.From) + Algebraic(Reply.To);
            public bool White => char.IsUpper(First.Piece);
            public bool Stays(Position s,int start=0) => Steps.Skip(start).All(m=>m.From!=s && m.To!=s && !m.Castle);
            public HistoryEntry[] Replay => [Choice.Line[0],..Steps.Select(m=>m.Entry)];
        }

        private sealed record QuietLesson(string Kind,string Title,string Question,string Left,string Right,
            string Lesson,string Point,Position[] Marks);

        private static readonly Position[] FileOrder=Enumerable.Range(0,64)
            .Select(i=>Sq(i/8,i%8)).ToArray();
        private static string Algebraic(Position p)=>PositionToSquare(p);
        private static string Colour(bool white)=>white?"White":"Black";
        private static int KingSteps(Position a,Position b)=>Math.Max(Math.Abs(a.X-b.X),Math.Abs(a.Y-b.Y));
        private static char TypeAt(ChessBoard b,Position p)=>char.ToUpperInvariant(At(b,p));
        private static Position[] Men(ChessBoard b)=>FileOrder.Where(p=>Value(At(b,p)) is >1 and <100).ToArray();
        private static bool OurMan(char piece,bool white)=>piece!=' ' && char.IsUpper(piece)==white;
        private static Position[] Sight(ChessBoard b,Position target,bool white)=>FileOrder
            .Where(s=>OurMan(At(b,s),white)&&Sees(b,s,target)).ToArray();

        private static string PawnState(ChessBoard b,Position p)
        {
            if(TypeAt(b,p)!='P')return "";
            var friends=Squares.Where(t=>At(b,t)==At(b,p) && t!=p).ToArray();
            if(!friends.Any(t=>Math.Abs(t.X-p.X)==1))return "isolated";
            return friends.Any(t=>t.X==p.X)?"doubled":"";
        }

        private static string EndingType(ChessBoard b)
        {
            var men=Men(b);
            if(men.Length>4||men.Any(t=>TypeAt(b,t)=='Q'))return "";
            if(men.Length==0)return "pawn ending";
            if(men.All(t=>TypeAt(b,t)=='R'))return "rook ending";
            return men.Any(t=>TypeAt(b,t)=='R')?"rook and minor-piece ending":"minor-piece ending";
        }

        // Static, non-capturing route to a square beside the target. Ignore
        // the king's old square when tracing enemy sliding attacks.
        private static string EntryRoute(ChessBoard b,Position king,Position target)
        {
            string k=Algebraic(king),t=Algebraic(target);
            var queue=new Queue<Position[]>();
            queue.Enqueue([king]);
            var seen=new HashSet<Position>{king};
            var enemy=Squares.Where(s=>Enemy(At(b,king),At(b,s))).ToArray();
            while(queue.TryDequeue(out var path))
            {
                var s=path[^1];
                if(KingSteps(s,target)==1)
                {
                    if(path.Length==1)return $"The king on {k} is already next to {t}. Check who protects it before counting the pawn as won.";
                    return $"With the other pieces fixed, {string.Join(" → ",path.Select(Algebraic))} reaches a square beside {t}. Can the opponent cut off {Algebraic(path[1])} or push first?";
                }
                foreach(var next in FileOrder)
                {
                    if(seen.Contains(next)||KingSteps(s,next)!=1||At(b,next)!=' '||enemy.Any(e=>Sees(b,e,next,king)))continue;
                    seen.Add(next);
                    queue.Enqueue([..path,next]);
                }
            }
            return $"With the other pieces fixed, the king on {k} has no safe path to a square beside {t}. Which exchange could open an entry?";
        }

        private static QuietLesson? TradeLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var a=Men(x.End);
            var b=Men(y.End);
            if(a.Length+2>b.Length || Balance(root)!=Balance(x.End) || Balance(root)!=Balance(y.End))return null;
            int i=Enumerable.Range(0,Math.Min(4,x.Steps.Length-1)).FirstOrDefault(j=>{
                var m=x.Steps[j];
                var recapture=x.Steps[j+1];
                return Value(m.Captured)>1&&recapture.To==m.To&&recapture.Captured==m.Piece&&Value(m.Piece)==Value(m.Captured);
            },-1);
            if(i<0||x.Steps.Skip(i+2).Any(m=>m.Captured!=' ')||y.Steps[^1].Captured!=' ')return null;
            var take=x.Steps[i];
            var back=x.Steps[i+1];
            var s=take.To;
            string square=Algebraic(s),trade=take.San+" "+back.San,type=EndingType(x.End),kept=EndingType(y.End);
            string description=kept!=""?"a "+kept:b.Any(p=>TypeAt(y.End,p)=='Q')?"a queen on the board":"more pieces in play";
            string vs=$"After {y.First.San} {y.Reply.San}, the line ends with {description}. ";
            if(type!=""&&type!=kept&&EndingType(root)!=type)
            {
                var pawns=FileOrder.Where(p=>TypeAt(x.End,p)=='P').ToArray();
                var passer=pawns.Cast<Position?>().FirstOrDefault(pp=>{
                    var p=pp!.Value;
                    return !pawns.Any(q=>At(x.End,q)!=At(x.End,p)&&Math.Abs(q.X-p.X)<=1&&
                        (At(x.End,p)=='P'?q.Y>p.Y:q.Y<p.Y));
                });
                Position King(bool white)=>Squares.First(t=>At(x.End,t)==(white?'K':'k'));
                if(passer is Position pawn && y.Stays(pawn)&&At(root,pawn)==At(x.End,pawn))
                {
                    bool white=At(x.End,pawn)=='P';
                    var stop=Sq(pawn.X,white?7:0);
                    var k=King(!white);
                    int d=KingSteps(k,stop);
                    return new("transition","What survives the trade?", $"Before trading on {square}, which pawn could force a piece into a defensive role?",
                        $"{trade} leads to a {type}. {Colour(white)} has a passed pawn on {Algebraic(pawn)}. Mark its promotion square, {Algebraic(stop)}.",
                        vs+"Can a piece hold the pawn back instead of committing the king?",
                        "Count the king steps",$"The defending king on {Algebraic(k)} is {d} king step{(d==1?"":"s")} from {Algebraic(stop)} on an empty board. Check the move order, checks and blockades before calling it a race.",[s,pawn,stop]);
                }
                var king=King(x.White);
                var targets=pawns.Where(p=>!OurMan(At(x.End,p),x.White)).OrderBy(p=>KingSteps(king,p)).ToArray();
                if(targets.Length==0)return null;
                string t=Algebraic(targets[0]),from=Algebraic(king);
                int steps=KingSteps(king,targets[0]);
                return new("transition","Would you take the ending?", $"Look past the exchange on {square}. Where would you send the king if the pieces came off?",
                    $"{trade} leads to a {type}. From {from}, the {Colour(x.White)} king is {steps} king step{(steps==1?"":"s")} from the enemy pawn on {t} on an empty board.",
                    vs+"Which piece could cut off the king before it reaches the pawns?",
                    "Test the entry route",EntryRoute(x.End,king,targets[0]),[s,king,targets[0]]);
            }
            string weak=PawnState(x.End,s);
            if(weak!=""&&weak!=PawnState(y.End,s)&&At(x.End,s)==back.Piece&&x.Stays(s,i+2)&&weak!=PawnState(root,s))
            {
                string side=Colour(char.IsUpper(back.Piece));
                char gain=Algebraic(back.From)[0];
                bool fileOpen=!Squares.Any(p=>p.X==back.From.X&&At(x.End,p)==back.Piece);
                string point=fileOpen?$"The recapture clears the {gain}-file of {side} pawns. Can a rook use it before the pawn on {square} needs help?":
                    $"Can {side} advance the pawn on {square} before a piece has to defend it? If it stays put, test a blockade.";
                string defect=weak=="isolated"?"an isolated pawn on "+square:"doubled pawns on the "+square[0]+"-file";
                return new("exchange","What is the price of trading?", $"The material balance is unchanged. Compare the pawn files after the exchange on {square}.",
                    $"{trade} leaves {side} with {defect}.",
                    $"After {y.First.San} {y.Reply.San} the same weakness is absent on {square} at the end of the line. What did the recapture change on the {gain}-file?",
                    "Test the compensation",point,[s,back.From]);
            }
            foreach(bool white in new[]{true,false})
            {
                char bishop=white?'B':'b',other=white?'b':'B';
                if(b.Count(p=>At(y.End,p)==bishop)!=2||a.Count(p=>At(x.End,p)==bishop)!=2||
                    a.Count(p=>At(x.End,p)==other)!=1||b.Count(p=>At(y.End,p)==other)!=2)continue;
                string side=Colour(white);
                return new("exchange","Who keeps two bishops?", $"If you exchange on {square}, which side would benefit from opening a second front?",
                    $"{trade} leaves {side} with two bishops against one. A pawn break can bring both diagonals into play.",
                    vs+"Both sides still have at least two bishops in this line. Compare who controls each square colour.",
                    "Test the bishop pair",$"For {side}, look for a pawn break that opens a diagonal. For the other side, can you close the centre or trade one more bishop?",[s]);
            }
            if(At(root,s)!=take.Captured||At(y.End,s)!=take.Captured||!y.Stays(s))return null;
            bool owner=char.IsUpper(take.Captured);
            foreach(var p in FileOrder)
            {
                if(At(root,p)!=(owner?'P':'p')||!Sees(root,s,p)||!x.Stays(p)||!y.Stays(p)||!Sees(y.End,s,p)||
                    Sight(x.End,p,owner).Length>=Sight(y.End,p,owner).Length)continue;
                string t=Algebraic(p),name=Name(take.Captured);
                return new("exchange","Trade away a defender?", $"Which pawn depends on the {name} on {square}? Count its defenders at the end of each line.",
                    $"{trade} removes the {name}. The pawn on {t} has fewer defenders in this line.",
                    $"After {y.First.San} the {name} stays on {square} and still covers {t}.",
                    "Can the defender be replaced?", $"Look for a second attack on {t}. If the pawn can advance or another piece can cover it, swapping on {square} may have achieved little.",[s,p]);
            }
            return null;
        }

        private static QuietLesson? PreventLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var r=y.Reply;
            var m=x.First;
            if(!m.Quiet||!y.First.Quiet||m.Castle||y.First.Castle)return null;
            var same=x.Choice.Replies.FirstOrDefault(t=>ToUciMove(t)==y.ReplyId);
            string rival=Colour(!x.White),s=Algebraic(r.To),from=Algebraic(r.From),to=Algebraic(m.To);
            if(same!=null&&Value(m.Piece)==1&&Value(r.Piece) is >1 and <100&&r.Quiet&&Sees(x.Choice.Board,m.To,r.To)&&
                !Sees(root,m.From,r.To)&&!Sight(y.Choice.Board,r.To,x.White).Any(t=>TypeAt(y.Choice.Board,t)=='P'))
            {
                var capture=PlayCopy(x.Choice.Board,same).Moves(false,true).FirstOrDefault(t=>t.OriginalPosition==m.To&&t.NewPosition==r.To);
                if(capture!=null&&x.ReplyId!=y.ReplyId)
                {
                    string san=FormatMoveText(same);
                    return new("prophylaxis","Deny the entry square?", $"Which pawn move would challenge the {Name(r.Piece)} if it came to {s}?",
                        $"{m.San} puts {s} under pawn control. Now {san} permits {FormatMoveText(capture)}. The actual line instead starts {x.Reply.San}.",
                        $"{y.First.San} allows {r.San} without a pawn attack on {s}. The engine responds with {y.Steps[2].San}.",
                        "What did the pawn leave?", $"The pawn cannot go back to {Algebraic(m.From)}. Compare the squares it used to cover against the value of denying {s}. Check for a sacrifice before ruling out {san}.",[m.From,m.To,r.To]);
                }
            }
            if(Value(r.Piece)==1&&r.Captured==' '&&same==null&&m.To.X==r.To.X&&KingSteps(m.To,r.From)==1&&
                TypeAt(root,r.From)=='P'&&At(root,m.To)==' '&&!x.Steps.Skip(1).Take(3).Any(p=>p.From==m.To||p.To==m.To))
            {
                var after=r.After;
                foreach(var p in FileOrder)
                {
                    if(!OurMan(At(after,p),x.White)||!Sees(after,r.To,p)||p==y.First.To)continue;
                    return new("prophylaxis","Stop the break or allow it?", $"Give {rival} one free move. What would the pawn on {from} attack from {s}?",
                        $"{m.San} blocks the pawn on {from}. Instead {rival} plays {x.Reply.San} in this line. How long can the blockade hold?",
                        $"{y.First.San} allows {r.San}, attacking the {Name(At(after,p))} on {Algebraic(p)}. The reply here is {y.Steps[2].San}.",
                        "Price of the blockade",$"The {Name(m.Piece)} on {to} stops the advance now. Compare its other duties with the cost of meeting {r.San} directly.",[r.From,r.To,p]);
                }
                return null;
            }
            if(r.Captured!=' '&&r.To==m.From&&same==null&&r.Captured==m.Piece&&!x.Choice.Replies.Any(t=>t.NewPosition==m.To)&&y.Steps[2].To!=r.To)
                return new("prophylaxis","What happens if you wait?", $"Before improving another piece, check what {rival} can take on {s}. Is there compensation for allowing it?",
                    $"{m.San} removes the target from {s}. There is no immediate capture on {to}. {rival} can switch to {x.Reply.San}.",
                    $"{y.First.San} permits {r.San}. Instead of recapturing on {s}, the line continues {y.Steps[2].San}.",
                    "Compare the initiative",$"What does {y.Steps[2].San} gain for the material? Compare that with the time spent saving the {Name(m.Piece)} on {s}.",[r.To,r.From,m.To]);
            if(same!=null&&r.Captured==' '&&r.San.EndsWith('+')&&!FormatMoveText(same).EndsWith('+')&&Value(m.Piece)==100&&Value(y.First.Piece)!=100)
            {
                string san=FormatMoveText(same);
                return new("prophylaxis","Step out of the check?", $"Which king square takes the sting out of {rival}’s move to {s}?",
                    $"{m.San} changes the geometry. {san} is legal but no longer gives check. {rival} tries {x.Reply.San} here.",
                    $"After {y.First.San}, {r.San} forces an answer. The engine meets it with {y.Steps[2].San}.",
                    "Who sets the tempo?", $"Compare the reply to the check with the move you could play if {san} came without check. Did the king move actually save time?",[m.From,m.To,r.To]);
            }
            return null;
        }

        // Test an escape only when the owner is actually on move. The probe
        // changes perspective; its score is not a second root evaluation.
        private static async Task<string> PawnEscape(ChessBoard b,Position p,Position attacker,Func<string,Task<Reading?>> probe)
        {
            bool white=At(b,p)=='P';
            var dest=Sq(p.X,p.Y+(white?1:-1));
            string to=Algebraic(dest),t=Algebraic(attacker);
            char blocker=At(b,dest);
            if(blocker!=' ')return $"The {Colour(char.IsUpper(blocker))} {Name(blocker)} on {to} blocks the pawn. Can {Colour(white)} trade the attacker on {t} or open another front?";
            string fallback=$"Check whether {Colour(white)} can advance to {to} or exchange the attacker on {t}. If a defender is tied down, look for a second target.";
            if((b.Turn==PieceColor.White)!=white)return fallback;
            var push=b.Moves(false,true).FirstOrDefault(m=>m.OriginalPosition==p&&m.NewPosition==dest&&!m.IsPromotion);
            if(push==null)return fallback;
            var after=PlayCopy(b,push);
            if(after.IsEndGame)return fallback;
            string fen=after.ToFen();
            var reply=await probe(fen).ConfigureAwait(false);
            if(reply==null||reply.Depth<12||!double.IsFinite(reply.Score)||Math.Abs(reply.Score)>=100)return fallback;
            var line=Continue([new HistoryEntry{Fen=fen}],0,reply.Moves.Take(6));
            if(line==null||line.Length<2)return fallback;
            var first=line[1];
            string plan=first.MoveText.Contains('x')&&first.LastMoveTo==dest?"The pawn moves, but it can be taken immediately.":"Does the advance free a defender or leave a new entry square?";
            return $"After {FormatMoveText(push)}, Stockfish answers {first.MoveText} at depth {reply.Depth}. {plan}";
        }

        private static QuietLesson? WeakLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            foreach(var p in FileOrder)
            {
                if(TypeAt(x.End,p)!='P'||At(root,p)!=At(x.End,p)||!x.Stays(p)||!y.Stays(p))continue;
                string weak=PawnState(x.End,p);
                if(weak==""||PawnState(root,p)!=weak||PawnState(y.End,p)!=weak)continue;
                bool white=char.IsUpper(At(root,p));
                Position[] Attack(ChessBoard b)=>Sight(b,p,!white).Where(t=>Value(At(b,t)) is >1 and <100).ToArray();
                var attackers=Attack(x.End);
                var other=Attack(y.End);
                var old=Attack(root);
                if(attackers.Length<=old.Length||attackers.Length<=other.Length)continue;
                var hits=attackers.Where(t=>!old.Contains(t)&&!other.Contains(t)&&x.Steps.Any(m=>m.To==t)&&x.Steps[^1].To!=t).ToArray();
                if(hits.Length==0)continue;
                var target=hits[0];
                int j=Array.FindIndex(x.Steps,m=>m.To==target);
                if(!x.Stays(target,j+1)||!x.Steps.Skip(j).All(m=>Sees(m.After,target,p)))continue;
                string s=Algebraic(p),t=Algebraic(target),owner=Colour(white),piece=Name(At(x.End,target));
                string reason=weak=="isolated"?"There is no friendly pawn on either neighbouring file to support it.":"Two pawns share its file. Advancing the rear one may take preparation.";
                return new("weakness","Which target will still be there?", $"Track {owner}’s {weak} pawn on {s}. Which line leaves it under greater pressure?",
                    $"The {piece} reaches {t} and bears on {s} through the opponent’s next turn. {reason}",
                    $"After {y.First.San} {y.Reply.San} the pawn stays on {s}. Compare the pressure from minor and heavy pieces: {other.Length} attacker{(other.Length==1?"":"s")} here versus {attackers.Length} in the other line.",
                    "Can the target escape?", "",[p,target]);
            }
            return null;
        }

        private static QuietLesson? RouteLesson(ChessBoard root,PathStudy x,PathStudy y)
        {
            var m=x.First;
            if(Value(m.Piece)<3||!m.Quiet||m.Castle||Sight(root,m.From,!x.White).Length>0)return null;
            int j=Array.FindIndex(x.Steps,1,p=>p.From==m.To);
            if(j is not (2 or 4)||j>=x.Steps.Length-1||x.Steps.Skip(1).Take(j-1).Any(p=>p.To==m.To||p.Castle)||
                x.Steps.Take(j+1).Any(p=>!p.Quiet))return null;
            var f=x.Steps[j];
            var dest=f.To;
            if(f.Piece!=m.Piece||dest==m.From||f.Castle||!x.Stays(dest,j+1)||
                Sight(x.Steps[j-1].After,m.To,!x.White).Length>0||Sight(x.End,dest,!x.White).Length>0||OurMan(At(y.End,dest),x.White))return null;
            string piece=Name(m.Piece),s=Algebraic(dest),to=Algebraic(m.To),path=$"{Algebraic(m.From)} to {to} to {s}";
            var targets=FileOrder.Where(p=>OurMan(At(x.End,p),!x.White)&&TypeAt(x.End,p)!='K'&&x.Stays(p)&&
                Sees(x.End,dest,p)&&!Sees(root,m.From,p)&&!Sees(x.Choice.Board,m.To,p)).ToArray();
            bool post=char.ToUpperInvariant(m.Piece)=='N'&&dest.X is >=2 and <=5&&dest.Y is >=2 and <=5&&
                Sight(x.End,dest,x.White).Any(t=>TypeAt(x.End,t)=='P')&&!Squares.Any(p=>At(x.End,p)==(x.White?'p':'P')&&
                    Math.Abs(p.X-dest.X)==1&&(x.White?p.Y>dest.Y:p.Y<dest.Y));
            bool open=Value(m.Piece)==5&&!Squares.Any(p=>TypeAt(x.End,p)=='P'&&p.X==dest.X)&&m.To.X!=dest.X&&m.From.X!=dest.X;
            bool walk=Value(m.Piece)==100&&EndingType(root)!=""&&Centre.Min(t=>KingSteps(dest,t))<Centre.Min(t=>KingSteps(m.From,t));
            if(targets.Length==0&&!post&&!open&&!walk)return null;
            string job=targets.Length>0?$"From {s} it attacks the {Name(At(x.End,targets[0]))} on {Algebraic(targets[0])}, a new target along this route.":
                post?"A pawn supports "+s+" and no enemy pawn on a neighbouring file can chase it by advancing.":
                open?$"The {s[0]}-file is open. Can the rook penetrate without giving up the back rank?":
                "The king is closer to the centre. Which wing is now within reach?";
            return new("maneuver",$"Where is the {piece} heading?", $"Treat {to} as a staging square. What would justify spending two turns on the same {piece}?",
                $"Trace {path}. {job}",
                $"{y.First.San} spends the first tempo differently. After {y.Reply.San}, compare {y.Steps[2].San} with continuing the route to {s}.",
                "Can the route be interrupted?", $"Between {m.San} and {f.San}, the opponent has {x.Reply.San}. Look for a more urgent threat that would make you abandon the trip.",[m.From,m.To,dest,..targets.Take(1)]);
        }

        // Extend each line after the opponent's first reply. At that point
        // both scores have the same perspective. Never pad a short replay.
        private static async Task<PathStudy?> ExtendPath(ChessBoard root,Choice c,Func<string,Task<Reading?>> probe)
        {
            string fen=c.Line[2].Fen;
            if(ChessBoard.LoadFromFen(fen,AutoEndgameRules.All).IsEndGame)return null;
            var check=await probe(fen).ConfigureAwait(false);
            if(check==null||check.Depth<12||!double.IsFinite(check.Score)||Math.Abs(check.Score-c.Row.Score)>.850001)return null;
            var line=Continue(c.Line,2,check.Moves.Take(5));
            if(line==null||line.Length<6)return null;
            return MakePath(root,c,check,line);
        }

        private static PathStudy? MakePath(ChessBoard root,Choice c,Reading check,HistoryEntry[] line)
        {
            var steps=new List<PlanStep>();
            var board=root;
            foreach(var h in line.Skip(1))
            {
                if(h.LastMoveFrom is not Position from||h.LastMoveTo is not Position to||h.MoveText.Contains('=')||
                   (h.MoveText.Contains('x')&&At(board,to)==' '))return null;
                steps.Add(new(from,to,At(board,from),At(board,to),h));
                board=ChessBoard.LoadFromFen(h.Fen,AutoEndgameRules.All);
            }
            return new(c,check,steps.ToArray(),board);
        }

        private static PlanComparison PathScenes(PathStudy a,PathStudy b,PathStudy x,QuietLesson lesson,bool overlap,bool retained,bool repeats)
        {
            double gap=a.Choice.Row.Score-b.Choice.Row.Score,verified=a.Check.Score-b.Check.Score;
            string verdict=a.Alternative||b.Alternative?"Alternative replies, not the main line. ":
                gap>=.349999&&verified>=.349999&&(a.Choice.Row.Reference==null||overlap)?$"Both searches favour {a.First.San}. ":
                Math.Abs(gap)<.249999&&Math.Abs(verified)<.249999?"The scores are close. ":"The margin is uncertain. ";
            int sign=a.White?1:-1;
            string evidence=retained?$"Same theme and squares at depths 12 and {a.Choice.Row.Depth}. ":overlap?"Both moves were also candidates at depth 12. ":
                repeats?"The root line and follow-up show the same idea. ":"This example depends on the continuation. ";
            string detail=evidence+$"White scores at depth {a.Choice.Row.Depth}: {a.First.San} {Swing(sign*a.Choice.Row.Score)} / {b.First.San} {Swing(sign*b.Choice.Row.Score)}. "+
                $"After each reply at depth {a.Check.Depth}: {Swing(sign*a.Check.Score)} / {Swing(sign*b.Check.Score)}.";
            var focus=lesson.Kind is "timing" or "exposure"?(a==x?b:a):x;
            Scene Branch(PathStudy path)=>new($"{path.First.San} / {path.Reply.San}"+(path.Alternative?" (alternative)":""),path==x?lesson.Left:lesson.Right,
                [path.First.From,path.First.To],true,string.Join("  ",path.Steps.Select(m=>m.San)));
            Scene[] scenes=[
                new(lesson.Title,$"{a.First.San} or {b.First.San}? {lesson.Question}",lesson.Marks),
                Branch(a),Branch(b),new(lesson.Lesson,verdict+"In the "+focus.First.San+" line: "+lesson.Point,lesson.Marks,Detail:detail)];
            return new(lesson.Kind,scenes,[a.Replay,b.Replay],true);
        }

        private static async Task<PlanComparison?> QuietPlans(string fen,Choice first,List<Choice> others,Func<string,Task<Reading?>> probe)
        {
            if(first.Row.Depth<12||others.Count==0)return null;
            var root=ChessBoard.LoadFromFen(fen,AutoEndgameRules.All);
            if(Checked(root)||root.IsEndGame)return null;
            var main=await ExtendPath(root,first,probe).ConfigureAwait(false);
            if(main==null)return null;
            var pairs=new List<(PathStudy,PathStudy)>();
            foreach(var other in others)
            {
                var alt=await ExtendPath(root,other,probe).ConfigureAwait(false);
                if(alt==null||main.Check.Depth!=alt.Check.Depth)continue;
                int length=Math.Min(main.Steps.Length,alt.Steps.Length);
                PathStudy Trim(PathStudy path)=>path with {Steps=path.Steps[..length],
                    End=ChessBoard.LoadFromFen(path.Steps[length-1].Entry.Fen,AutoEndgameRules.All)};
                var a=Trim(main);
                var b=Trim(alt);
                if(!a.End.IsEndGame&&!b.End.IsEndGame)pairs.Add((a,b));
            }
            var anchors=new Dictionary<string,HistoryEntry[]>();
            if(first.Row.Depth>12&&first.Row.Reference is {Length:3} reference&&reference.All(r=>r.Depth==12))
            {
                foreach(var row in reference)
                {
                    if(Math.Abs(row.Score-reference[0].Score)>.650001||Math.Abs(row.Score)>=100)continue;
                    var line=Continue(first.Line,0,row.Moves.Take(5));
                    if(line?.Length==6)anchors[row.Moves[0]]=line;
                }
            }

            // Only replay legal branch evidence. A prior iteration is a
            // tie-breaker, not a source of current engine scores.
            PathStudy? Sample(PathStudy path,HistoryEntry[] line)
            {
                if(line.Length<6)return null;
                return MakePath(root,path.Choice,path.Check,line.Take(6).ToArray());
            }
            static string Key(QuietLesson l)=>l.Kind+"|"+l.Title+"|"+string.Join("|",l.Marks.Select(Algebraic));
            static string MoveId(PathStudy path)=>path.Choice.Row.Moves[0];
            (PathStudy A,PathStudy B,PathStudy X,QuietLesson Lesson,int Score,string Id,bool Overlap,bool Retained,bool Repeats)? pick=null;
            (Func<ChessBoard,PathStudy,PathStudy,QuietLesson?> Rule,int Weight)[] rules=[
                (TradeLesson,92),(PreventLesson,90),(WeakLesson,82),(RouteLesson,77),(AnchorLesson,53)];
            void Consider(PathStudy a,PathStudy b)
            {
                foreach(var (x,y) in new[]{(a,b),(b,a)})
                {
                    anchors.TryGetValue(MoveId(x),out var refX);
                    anchors.TryGetValue(MoveId(y),out var refY);
                    bool overlap=refX!=null&&refY!=null;
                    foreach(var (rule,weight) in rules)
                    {
                        if(x.End.IsEndGame||y.End.IsEndGame)continue;
                        var lesson=rule(root,x,y);
                        if(lesson==null)continue;
                        bool Same(HistoryEntry[] l,HistoryEntry[] r)=>Sample(x,l) is PathStudy xx&&Sample(y,r) is PathStudy yy&&
                            rule(root,xx,yy) is QuietLesson other&&Key(other)==Key(lesson);
                        bool repeats=Same(x.Choice.Line,y.Choice.Line);
                        bool rootFact=lesson.Kind is "intercept" or "reserve" or "harass" or "leverguard" or "shelter" or "restriction";
                        bool retained=overlap&&Same(refX!,refY!);
                        int score=(lesson.Kind=="transition"?100:lesson.Kind=="exchange"?87:weight)+(repeats?2:0)+(overlap?3:0)+(retained?16:0)+(rootFact&&repeats&&retained?9:0);
                        string id=MoveId(x)+":"+MoveId(y)+":"+Key(lesson);
                        if(pick==null||score>pick.Value.Score||score==pick.Value.Score&&string.CompareOrdinal(id,pick.Value.Id)<0)
                            pick=(a,b,x,lesson,score,id,overlap,retained,repeats);
                    }
                }
            }
            foreach(var (a,b) in pairs)Consider(a,b);
            if(pick==null&&anchors.ContainsKey(first.Row.Moves[0]))
            {
                var saved=new Dictionary<string,PathStudy?>();
                async Task<PathStudy?> Alternative(PathStudy c)
                {
                    string key=MoveId(c);
                    if(!anchors.TryGetValue(key,out var line))return null;
                    if(c.Reply.From==line[2].LastMoveFrom&&c.Reply.To==line[2].LastMoveTo)return c;
                    if(saved.TryGetValue(key,out var stored))return stored;
                    var v=await ExtendPath(root,c.Choice with {Line=line},probe).ConfigureAwait(false);
                    var alt=v!=null&&v.Check.Depth==c.Check.Depth&&Math.Abs(v.Check.Score-c.Choice.Row.Score)<=.350001?
                        v with {Choice=c.Choice,Alternative=true}:null;
                    return saved[key]=alt;
                }
                foreach(var (a,b) in pairs)
                {
                    if(!anchors.ContainsKey(MoveId(b)))continue;
                    var x=await Alternative(a).ConfigureAwait(false);
                    if(x==null)break;
                    var y=await Alternative(b).ConfigureAwait(false);
                    if(y!=null&&(x.Alternative||y.Alternative))
                    {
                        int n=Math.Min(x.Steps.Length,y.Steps.Length);
                        PathStudy Short(PathStudy c)=>c with {Steps=c.Steps[..n],End=ChessBoard.LoadFromFen(c.Steps[n-1].Entry.Fen,AutoEndgameRules.All)};
                        Consider(Short(x),Short(y));
                        if(pick!=null)break;
                    }
                }
            }
            if(pick==null)
            {
                rules=[(TempoLesson,40),(AccessLesson,32),(SequenceLesson,30),(DecisionLesson,26)];
                foreach(var (a,b) in pairs)Consider(a,b);
            }
            if(pick==null)
            {
                rules=[(HingeLesson,40)];
                foreach(var (a,b) in pairs)Consider(a,b);
                bool attempted=false;
                foreach(var (a,b) in pairs)
                {
                    if(pick!=null||attempted)break;
                    foreach(var (x,y) in new[]{(a,b),(b,a)})
                    {
                        if(x.ReplyId==y.ReplyId||!x.First.Quiet||!y.First.Quiet)continue;
                        var m=y.Choice.Replies.FirstOrDefault(p=>ToUciMove(p)==x.ReplyId&&At(y.Choice.Board,p.NewPosition)==x.Reply.Captured);
                        if(m==null||m.IsPromotion||FormatMoveText(m).Contains('x')&&x.Reply.Captured==' ')continue;
                        var line=Continue(y.Choice.Line,1,[x.ReplyId]);
                        if(line==null)continue;
                        // The third step is only a placeholder during eligibility
                        // testing. No example is shown without a fresh probe.
                        var reply=x.Reply with {Entry=line[2]};
                        var sample=y with {Steps=[y.First,reply,y.Steps[2]]};
                        if(HingeLesson(root,x,sample)==null)continue;
                        attempted=true;
                        var v=await ExtendPath(root,y.Choice with {Line=line},probe).ConfigureAwait(false);
                        if(v!=null&&v.Check.Depth==x.Check.Depth&&Math.Abs(v.Check.Score-y.Choice.Row.Score)<=.350001)
                        {
                            int n=Math.Min(x.Steps.Length,v.Steps.Length);
                            PathStudy Trim(PathStudy q)=>q with {Steps=q.Steps[..n],End=ChessBoard.LoadFromFen(q.Steps[n-1].Entry.Fen,AutoEndgameRules.All)};
                            var xs=Trim(x);
                            var ys=Trim(v with {Choice=y.Choice,Alternative=true});
                            if(x==a)Consider(xs,ys);
                            else Consider(ys,xs);
                        }
                        break;
                    }
                }
            }
            if(pick is not { } chosen)return null;
            var selected=chosen.Lesson;
            if(selected.Kind=="weakness")selected=selected with {Point=await PawnEscape(chosen.X.End,selected.Marks[0],selected.Marks[1],probe).ConfigureAwait(false)};
            return PathScenes(chosen.A,chosen.B,chosen.X,selected,chosen.Overlap,chosen.Retained,chosen.Repeats);
        }
    }
}
