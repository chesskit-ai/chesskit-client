namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal sealed class TrainingRoom : Form
    {
        private readonly TrainingData data;
        private readonly string? path;
        private readonly AnalysisBoardForm board=new(true);
        private readonly Label title=new(),meta=new(),tag=new(),headline=new(),caption=new(),count=new(),context=new(),info=new();
        private readonly ListBox topics=new(){DrawMode=DrawMode.OwnerDrawFixed,IntegralHeight=false,BorderStyle=BorderStyle.None,BackColor=Surface};
        private readonly ComboBox examples=CreateSelectorComboBox();
        private readonly Button build,mixed,back,hint,retry,reveal,next;
        private readonly Color muted=Color.FromArgb(184,198,215),red=Color.FromArgb(255,131,129),gold=Color.FromArgb(255,201,117);
        private readonly Dictionary<Decision,PersonalPuzzle?> cache=[];
        private readonly List<PersonalPuzzle> deck=[];
        private readonly HashSet<Decision> solved=[],assisted=[];
        private Decision[] evidence=[];
        private int index;
        private bool training,second,changing,flipped;
        private string? selectedSkill;
        private CancellationTokenSource? job;
        private Pattern? Selected=>topics.SelectedIndex<0?null:data.Patterns[topics.SelectedIndex];
        private PersonalPuzzle Current=>deck[index];
        private PuzzleStep Step=>second?Current.Follow!:Current.First;
        private int S(int n)=>Dpi.Scale(this,n);

        internal TrainingRoom(string player,TrainingData data,string? path)
        {
            this.data=data;this.path=path;
            Text="ChessKit  |  Personal training";
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;StudioVisual.Apply(this,StudioVisual.Training,StudioVisual.Target);
            BackColor=Canvas;ForeColor=Ink;DoubleBuffered=true;Font=new Font("Segoe UI",10);
            MinimumSize=new Size(S(870),S(655));
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            Size=new Size(Math.Min(area.Width,S(1090)),Math.Min(area.Height,S(790)));
            board._localBoard=true;board._tutoring=false;board._tutor.Visible=false;board._boardLocked=true;
            board.ReportPositionChanged+=Moved;
            title.Font=new Font("Segoe UI",18,FontStyle.Bold);
            headline.Font=new Font("Segoe UI",15,FontStyle.Bold);
            tag.Font=new Font("Segoe UI",10,FontStyle.Bold);
            context.Font=new Font("Segoe UI Semibold",11);
            tag.ForeColor=Mint;caption.ForeColor=meta.ForeColor=info.ForeColor=muted;
            count.ForeColor=Mint;
            foreach(var l in new[]{title,meta,tag,headline,caption,count,context,info})l.AutoEllipsis=true;
            meta.Text=player+"   /   "+(data.Elo is int elo?$"~{elo} Elo":"Unrated")+$"   /   {data.Decisions.Length} decisions in {data.Decisions.Select(d=>d.Game).Distinct().Count()} games";
            examples.DropDownStyle=ComboBoxStyle.DropDownList;examples.AccessibleName="Game examples";
            examples.SelectedIndexChanged+=(_,_)=>Example();
            topics.AccessibleName="Decision patterns";
            topics.DrawItem+=PaintTopic;topics.SelectedIndexChanged+=(_,_)=>ShowTopic();
            topics.Items.AddRange(data.Patterns.Select(p=>p.Title).ToArray());
            Button B(string text,Action click)=>CreateButton(text,(_,_)=>click());
            build=B("Train topic",()=>Generate(false));mixed=B("Mixed practice",()=>Generate(true));
            back=B("Training plan",Overview);retry=B("Retry",ResetPuzzle);
            hint=B("Hint",Hint);reveal=B("Solution",Reveal);
            next=B("Next puzzle",()=>{if(index+1<deck.Count){index++;ResetPuzzle();}else Overview();});
            build.BackColor=next.BackColor=Mint;build.ForeColor=next.ForeColor=Canvas;
            Controls.AddRange([title,meta,tag,headline,caption,count,context,info,topics,examples,board,build,mixed,back,hint,retry,reveal,next]);
            Resize+=(_,_)=>Arrange();
            Shown+=(_,_)=>{board.Show();Overview();};
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            StudioVisual.Mark(e.Graphics,new Rectangle(S(22),S(19),S(44),S(44)),StudioVisual.Training,StudioVisual.Target);
        }

        private void Arrange()
        {
            int p=S(22),gap=S(22),h=ClientSize.Height,w=ClientSize.Width-2*p;
            int rail=Math.Clamp((int)(w*.45),S(372),S(505)),side=Math.Min(w-gap-rail,h-S(206));
            rail=w-side-gap;
            int x=training?p+side+gap:p,y=S(96);
            title.SetBounds(p,S(14),w-S(155),S(36));meta.SetBounds(p,S(53),w,S(30));
            back.SetBounds(p+w-S(144),S(19),S(144),S(36));
            if(!training)
            {
                int right=x+rail+gap;
                topics.ItemHeight=S(47);
                int visible=Math.Max(1,(h-S(367))/S(47));
                topics.SetBounds(x,y,rail,visible*S(47));
                tag.SetBounds(x,h-S(257),rail,S(24));
                headline.SetBounds(x,h-S(231),rail,S(35));
                caption.SetBounds(x,h-S(191),rail,S(92));
                count.SetBounds(x,h-S(99),rail,S(26));
                build.SetBounds(x,h-S(61),(rail-S(10))/2,S(39));
                mixed.SetBounds(build.Right+S(10),h-S(61),build.Width,S(39));
                examples.SetBounds(right,y,side,S(35));
                board.SetBounds(right,S(137),side,side);
                info.SetBounds(right,board.Bottom+S(7),side,Math.Max(S(45),h-board.Bottom-S(10)));
            }
            else
            {
                side=Math.Min(w-gap-S(350),h-y-p);
                x=p+side+gap;rail=p+w-x;
                board.SetBounds(p,y,side,side);
                tag.SetBounds(x,y,rail,S(30));headline.SetBounds(x,y+S(36),rail,S(70));
                caption.SetBounds(x,y+S(111),rail,S(83));context.SetBounds(x,y+S(201),rail,S(64));
                info.SetBounds(x,y+S(269),rail,Math.Max(S(60),h-y-S(424)));
                count.SetBounds(x,h-S(139),rail,S(24));
                int button=(rail-2*S(8))/3;
                hint.SetBounds(x,h-S(108),button,S(36));retry.SetBounds(hint.Right+S(8),hint.Top,button,hint.Height);
                reveal.SetBounds(retry.Right+S(8),hint.Top,button,hint.Height);
                next.SetBounds(x,h-S(62),rail,S(40));
            }
        }

        private void PaintTopic(object? sender,DrawItemEventArgs e)
        {
            if(e.Index<0)return;
            var t=data.Patterns[e.Index];int x=e.Bounds.X,y=e.Bounds.Y,w=e.Bounds.Width;
            var accent=t.Strong?Mint:t.Weak?gold:muted;
            using var stripe=new SolidBrush(accent);
            using var bg=new SolidBrush(e.Index==topics.SelectedIndex?Color.FromArgb(45,59,72):Surface);
            e.Graphics.FillRectangle(bg,e.Bounds);
            if(e.Index==topics.SelectedIndex)e.Graphics.FillRectangle(stripe,x,y,S(3),e.Bounds.Height);
            void Label(string text,int left,int width,Color color,TextFormatFlags align=TextFormatFlags.Left)=>
                TextRenderer.DrawText(e.Graphics,text,Font,new Rectangle(x+left,y,width,e.Bounds.Height-S(5)),color,
                    align|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            Label(t.Title,S(10),w-S(206),Ink);
            Label($"{t.Errors}/{t.Rows.Length} errors",w-S(191),S(109),muted);
            Label(t.Kind,w-S(82),S(72),accent,TextFormatFlags.Right);
            e.Graphics.FillRectangle(stripe,x+S(12),e.Bounds.Bottom-S(6),(int)((w-S(24))*t.Clean/(double)t.Rows.Length),S(2));
        }

        private void Mode(bool play)
        {
            training=play;
            topics.Visible=examples.Visible=mixed.Visible=build.Visible=!play;
            back.Visible=retry.Visible=hint.Visible=reveal.Visible=next.Visible=context.Visible=play;
            Arrange();
        }
        private void Overview()
        {
            Mode(false);title.Text="Training plan";board._boardLocked=true;
            if(data.Patterns.Length>0&&topics.SelectedIndex<0)topics.SelectedIndex=0;
            else ShowTopic();
        }
        private void ShowTopic()
        {
            if(training||job!=null)return;
            build.Text="Train topic";
            examples.Items.Clear();
            if(Selected is not {} p)
            {
                board.Visible=build.Enabled=mixed.Enabled=false;
                headline.Text="More play needed";
                caption.Text="Import more games or analyze locally. Only decisions with two evaluations and a legal alternative count.";
                return;
            }
            tag.ForeColor=p.Weak?gold:p.Strong?Mint:muted;
            tag.Text=p.Weak?$"TRAIN   /   Errors in {p.ErrorGames} games":p.Strong?$"STRENGTH   /   {p.Clean} clean decisions":"OBSERVE   /   No clear trend yet";
            headline.Text=p.Title;headline.ForeColor=Ink;caption.Text=p.Insight();
            count.Text=$"{p.Games} games    /    {p.Clean} clean    /    {p.Errors} errors";
            evidence=p.Rows.OrderBy(d=>p.Strong?d.Drop:-d.Drop).ToArray();
            examples.Items.AddRange(evidence.Select(d=>d.Number+d.Played+"   /   vs "+d.Opponent+"   /   "+(d.Drop<2?"Clean":d.Drop<5?"Small slip":"Error")).ToArray());
            examples.SelectedIndex=0;
            build.Enabled=path!=null&&p.Errors>0;
            mixed.Enabled=path!=null&&data.Decisions.Any(d=>d.Drop>=5);
        }
        private void Example()
        {
            if(training||examples.SelectedIndex<0)return;
            var d=evidence[examples.SelectedIndex];
            board.PracticePosition(d.Fen,!d.White);
            board.PracticePly(d.Game.Uci[d.Index]);
            board.SetVerdict(d.Drop<2?true:d.Drop>=5?false:null);
            info.ForeColor=muted;
            info.Text=path==null?"Install local Stockfish to verify puzzles.":
                $"{d.Number}{d.Played}   /   {d.Drop:0.0} win percentage points lost\nClean: under 2 points. Error: 5 or more.";
        }

        private async void Generate(bool all)
        {
            if(job!=null){job.Cancel();return;}
            if(path==null||Selected==null)return;
            using var cts=new CancellationTokenSource();
            job=cts;
            var token=cts.Token;
            selectedSkill=all?null:Selected.Title;
            var queue=data.Queue(selectedSkill).Where(d=>!cache.TryGetValue(d,out var prior)||prior!=null)
                .OrderBy(d=>solved.Contains(d)||assisted.Contains(d)).Take(24).ToArray();
            build.Enabled=true;build.Text="Cancel";
            topics.Enabled=examples.Enabled=mixed.Enabled=false;
            deck.Clear();string? error=null;
            try
            {
                using var engine=await PracticeEngine.Start(path,token);
                foreach(var d in queue)
                {
                    token.ThrowIfCancellationRequested();
                    info.Text=$"Checking {d.Number}{d.Played} against Stockfish\n{deck.Count} verified   /   depth 12 + 15";
                    if(!cache.TryGetValue(d,out var puzzle))
                    {
                        puzzle=await VerifyPuzzle(engine,d,data.Elo,token);
                        token.ThrowIfCancellationRequested();
                        cache.Add(d,puzzle);
                    }
                    if(puzzle!=null)deck.Add(puzzle);
                    if(deck.Count==5)break;
                }
                if(deck.Count==0)error="No clear improvement survived both searches. Try another topic or import more games.";
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){error="Practice canceled.";}
            catch(Exception e){error=e.Message;}
            finally
            {
                job=null;
                if(!IsDisposed)
                {
                    topics.Enabled=examples.Enabled=true;
                    if(error!=null){ShowTopic();info.ForeColor=gold;info.Text=error;}
                    else{Mode(true);index=0;ResetPuzzle();}
                }
            }
        }

        private void ResetPuzzle()
        {
            second=false;
            var from=Current.From;
            title.Text=$"Practice   /   {index+1} of {deck.Count}";
            next.Text=index+1==deck.Count?"Finish session":"Next puzzle";
            flipped=!from.White;
            LoadStep();
        }
        private string Prompt(string skill)
        {
            var d=Current.From;
            string last=d.Game.San[d.Index-1];
            string side=d.White?"Black":"White";
            string pieces=d.Fen.Split(' ')[0];
            string target=d.Game.Uci[d.Index-1][2..4];
            string reply=Current.Refutation.Split(' ')[1];
            int capture=reply.IndexOf('x');
            string question;
            if(d.Topics.Contains("In check"))
                question="Compare your legal replies. Which allow another check, and which leave a piece loose?";
            else if(reply.EndsWith('#'))
                question="Your game move allowed mate in one. Find their mating square, then keep it covered or create a flight square.";
            else if(reply.EndsWith('+'))
                question="Your game move allowed a check. Which of their pieces could give it, and what else would that piece attack?";
            else if(d.Topics.Contains("Recapture available"))
                question=$"You can take back on {target}. Compare the resulting position with your strongest move elsewhere before committing.";
            else if(skill=="Endgame"&&pieces.Contains('Q')&&pieces.Contains('q'))
                question="Both queens are still on. Who can force a check first? Compare king safety now with what a queen trade would leave.";
            else if(skill=="Endgame"&&pieces.IndexOfAny(['Q','q','R','r'])>=0)
                question="Where can the heavy pieces give checks or enter behind the pawns? Compare a trade with keeping them active.";
            else if(capture>0 && capture+2<reply.Length)
                question="Your game move allowed a capture on "+reply.Substring(capture+1,2)+". Compare defending with creating a stronger threat.";
            else if(d.Topics.Contains("Quiet replies")&&last is not ("O-O" or "O-O-O"))
                question=$"Compare what they attack from {target} with what they defended from {d.Game.Uci[d.Index-1][..2]}. Do you need to respond, or can you press elsewhere?";
            else question=TrainingData.Advice(skill);
            return $"{side} played {last}. {question}";
        }

        private void LoadStep()
        {
            changing=true;
            try
            {
                board.PracticePosition(Step.Fen,flipped);
                board._boardLocked=false;
                var skill=selectedSkill??data.Patterns.First(p=>Current.From.Topics.Contains(p.Title)).Title;
                tag.Text=(flipped?"BLACK":"WHITE")+" TO PLAY   /   "+(second?"Follow-up":skill);
                tag.ForeColor=Mint;headline.ForeColor=Ink;
                headline.Text=second?"Find the continuation":"Improve your move";
                caption.Text=second?$"Stockfish answered {Current.First.Notation[1]}. What was the point of your first move?":
                    Prompt(skill);
                context.Text=second?"Your line   "+string.Join("  ",Current.First.Notation.Take(2)):$"Move {Current.From.Number.TrimEnd(' ','.')}   /   vs {Current.From.Opponent}";
                info.ForeColor=muted;info.Text="Stockfish   /   Verified at depths 12 and 15";
                hint.Enabled=reveal.Enabled=true;retry.Enabled=second;
                Progress();
            }
            finally{changing=false;}
        }
        private void Progress()=>count.Text=$"{deck.Count(t=>solved.Contains(t.From))} solved   /   {deck.Count(t=>assisted.Contains(t.From))} assisted";
        private void Hint()
        {
            if(!solved.Contains(Current.From))assisted.Add(Current.From);Progress();
            context.Text=$"Start with the piece on {Step.Move[..2]}.";
            hint.Enabled=false;
        }
        private void Moved(int ply)
        {
            if(!training||changing||ply!=1||board._boardLocked)return;
            board._boardLocked=true;
            bool ok=board.PracticeMove==Step.San;
            board.SetVerdict(ok);hint.Enabled=false;retry.Enabled=true;
            if(ok&&!second&&Current.Follow!=null)
            {
                second=true;
                LoadStep();
                return;
            }
            if(ok)
            {
                if(!assisted.Contains(Current.From))solved.Add(Current.From);
                Result(true);
                return;
            }
            headline.ForeColor=red;headline.Text="Try another move";
            caption.Text=board.PracticeMove==Current.From.Played&&!second?
                "That repeats the game. Compare the reply below with your other candidates.":"That was not the clear first choice in the two searches. Try again.";
            context.Text=board.PracticeMove==Current.From.Played&&!second?"Game move and reply   "+Current.Refutation:"You played   "+board.PracticeMove;
        }
        private void Reveal()
        {
            if(!solved.Contains(Current.From))assisted.Add(Current.From);
            changing=true;
            try
            {
                board._boardLocked=true;
                board.PracticePosition(Step.Fen,flipped);
                board.PracticePly(Step.Move);
                Result(false);
            }
            finally{changing=false;}
        }
        private void Result(bool correct)
        {
            hint.Enabled=reveal.Enabled=false;retry.Enabled=true;
            headline.ForeColor=correct?Mint:gold;
            headline.Text=(correct?"Correct   /   ":"Solution   /   ")+Step.San;
            caption.Text="Game move and engine reply   "+Current.Refutation+$"\n{Current.From.Played} lost {Current.Loss:0.#} win percentage points at depth 15.";
            context.Text="Better line   "+string.Join("  ",second?Current.First.Notation.Take(2).Concat(Step.Notation.Take(3)):Step.Notation);
            info.ForeColor=Ink;info.Text=Step.Explanation;
            Progress();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)job?.Cancel();
            base.Dispose(disposing);
        }
    }
}
