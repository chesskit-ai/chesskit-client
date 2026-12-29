using Chess;
using System.Diagnostics;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal sealed partial class LocalMatch : Form
    {
        private readonly AnalysisBoardForm board=new(true);
        private readonly string origin;
        private readonly ComboBox opponent=CreateSelectorComboBox();
        private readonly List<string> paths=[];
        private readonly StudioButton browse=new(){AccessibleName="Choose local UCI engine",ForeColor=StudioVisual.Match,
            BackColor=Color.FromArgb(37,44,55),IconPaths=["M3 19V5a2 2 0 0 1 2-2h4l2 3h8a2 2 0 0 1 2 2v2","M3 19l3-8h16l-3 9H4a1 1 0 0 1-1-1Z"]};
        private readonly StudioButton[] presets=new StudioButton[4];
        private readonly Label engineLabel=new MatchLabel(), strengthRange=new MatchLabel();
        private readonly ToolTip tips=new();
        private CancellationTokenSource? connecting;
        private string matchName="";
        private int? searchTarget;
        private static readonly Color Amber=StudioVisual.Match;
        private static readonly Color Soft=Color.FromArgb(179,193,213);
        private static readonly Color ButtonFill=Color.FromArgb(37,44,55);
        private readonly Label heading=new MatchLabel(),state=new MatchLabel(),limit=new MatchLabel(),clockLabel=new MatchLabel(),incrementLabel=new MatchLabel();
        private readonly MatchSeat top=new(),bottom=new();
        private readonly AnalysisBoardForm parentBoard;
        private readonly ComboBox side=CreateSelectorComboBox(),start=CreateSelectorComboBox(),speed=CreateSelectorComboBox();
        private readonly ComboBox increment=CreateSelectorComboBox();
        private readonly StudioScale strength=new(){Minimum=0,Maximum=1,Accent=StudioVisual.Match};
        private sealed class MatchGrid : DataGridView
        {
            public MatchGrid(){ DoubleBuffered=true; }
        }
        private readonly DataGridView moves=new MatchGrid() { ReadOnly=true,AutoGenerateColumns=false,AllowUserToAddRows=false,
            AllowUserToDeleteRows=false,AllowUserToResizeColumns=false,AllowUserToResizeRows=false,RowHeadersVisible=false,
            BorderStyle=BorderStyle.None,CellBorderStyle=DataGridViewCellBorderStyle.None,ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,
            BackgroundColor=Surface,EnableHeadersVisualStyles=false,ScrollBars=ScrollBars.Vertical,TabStop=false,
            ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,MultiSelect=false };
        private bool liveLayout;
        private sealed class StrengthToggle : CheckBox
        {
            public StrengthToggle(){DoubleBuffered=true;}
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(Canvas);
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int u=Dpi.Scale(this,6), d=Height/2,x=Width-d-u*2,y=(Height-d)/2;
                using var body=CreateRoundedRect(new Rectangle(0,0,Width-1,Height-1),u);
                using var fill=new SolidBrush(Checked?Color.FromArgb(70,50,27):Field);
                g.FillPath(fill,body);
                fill.Color=!Enabled?Soft:Checked?Amber:Soft;
                g.FillEllipse(fill,x,y,d,d);
                if(!Checked){fill.Color=Field;g.FillEllipse(fill,x+2,y+2,d-4,d-4);}
                ArenaType.Label(g,Text,new Rectangle(u*2,0,x-u*2,Height),Dpi.Scale(this,14),!Enabled?Soft:Checked?Amber:Ink);
                if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-3,-3));
            }
        }
        private readonly CheckBox full=new StrengthToggle(){Text="Full strength",ForeColor=Ink,Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,TextAlign=ContentAlignment.MiddleCenter,Cursor=Cursors.Hand};
        private readonly Button begin,pause,takeback,resign,draw,flip,copy,review,load;
        private readonly System.Windows.Forms.Timer tick=new(){Interval=70};
        private readonly CancellationTokenSource life=new();
        private CancellationTokenSource? search;
        private PracticeEngine? engine;
        private readonly List<(long White,long Black,string Uci,int? Limit)> history=[];
        private readonly Stopwatch timer=new();
        private bool started,running,paused,white,changing,offering,firstSearch;
        private string result="*",initial=ChessNotation.InitialFen;
        private long w,b,bonus;
        private int baseSeconds;
        private static readonly int[] Seconds=[60,180,300,600,900,1800,3600,0,15,30,45,120,420,1200,1500,2700,5400,7200];
        private readonly Action RefreshPresets;
        private bool WhiteTurn=>board._board.Turn==PieceColor.White;
        private bool Mine=>white==WhiteTurn;
        private int Target=>full.Checked?0:strength.Value;
        internal string? Export {get; private set;}
        internal bool Review {get; private set;}

        internal LocalMatch(AnalysisBoardForm owner,string? testPath=null)
        {
            parentBoard=owner;
            origin=owner._board.ToFen();
            if(testPath!=null){paths.Add(testPath);opponent.Items.Add("Stockfish");}
            foreach(var local in owner._analysisEngineManager.LocalEngines.OrderByDescending(e=>e.Type==EngineType.Stockfish))
            {
                if(!File.Exists(local.ExecutablePath)||paths.Contains(local.ExecutablePath,StringComparer.OrdinalIgnoreCase))continue;
                paths.Add(local.ExecutablePath);
                opponent.Items.Add(local.DisplayName);
            }
            foreach(var name in RemoteEngineClient.GetRemoteEngineNames())
            {
                // The LC0 broker worker enforces a one-second GPU minimum.
                if(name is not ("stockfish" or "humanuci"))continue;
                paths.Add(RemoteEngineClient.RemoteEnginePathPrefix+name);
                opponent.Items.Add(PracticeEngine.CloudName(name));
            }
            if(paths.Count>0)opponent.SelectedIndex=0;
            opponent.AccessibleName="Opponent engine";
            opponent.DropDownWidth=S(362);
            engineLabel.Text="OPPONENT";engineLabel.ForeColor=Soft;
            strengthRange.ForeColor=Soft;strengthRange.TextAlign=ContentAlignment.MiddleLeft;
            full.FlatAppearance.BorderSize=0;
            full.FlatAppearance.CheckedBackColor=Amber;
            full.BackColor=Field;
            full.Enabled=strength.Enabled=false;
            Text="ChessKit  |  Play against computer";
            BackColor=Canvas;ForeColor=Ink;DoubleBuffered=true;StudioVisual.Apply(this,Amber,IconRenderer.Paths.Cpu);
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;
            Font=new Font("Segoe UI Semibold",10);
            MinimumSize=new Size(S(820),S(620));
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            Size=new Size(Math.Min(area.Width,S(1090)),Math.Min(area.Height,S(806)));
            board._localBoard=true;board._boardLocked=true;board._tutoring=false;board._tutor.Visible=false;
            board._matchHost=this;
            board.ReportPositionChanged+=Moved;
            Deactivate+=(_,_)=>{ if(promotion==null) ClearInput(); };
            board.MouseCaptureChanged+=(_,_)=>{
                if (!board.Capture && (board._mouseDownOnBoard || held))ClearInput();
            };
            heading.Text="Local arena";heading.Font=new Font("Segoe UI",18,FontStyle.Bold);
            state.ForeColor=Amber;state.Text="Connecting...";state.AutoEllipsis=true;state.UseMnemonic=false;
            foreach(var seat in new[]{top,bottom})seat.Cancel+=()=>ClearQueue(true);
            side.Items.AddRange(["Play White","Play Black","Random side"]);side.SelectedIndex=0;
            start.Items.AddRange(["New game","This position"]);start.SelectedIndex=0;
            speed.Items.AddRange(Seconds.Select(s=>s switch {
                0=>"Unlimited",15=>"15s Ultra",30=>"30s Hyper",45=>"45 sec",_=>$"{s/60} min"
            }).ToArray());speed.SelectedIndex=2;
            Controls.Add(timePicker);
            tips.SetToolTip(timePicker,"Time controls: Bullet, Blitz, Rapid, Classical, FIDE and custom");
            timePicker.Click+=(_,_)=>ShowClocks();
            for(int i=0;i<=180;i++)increment.Items.Add(i==0?"None":$"+ {i} sec");
            increment.SelectedIndex=0;
            var times=new[]{(0,0),(1,2),(2,3),(3,0)};
            for(int i=0;i<times.Length;i++)
            {
                var (index,inc)=times[i];
                var button=new StudioButton{Text=$"{Seconds[index]/60} + {inc}",BackColor=ButtonFill,ForeColor=Ink,
                    AccessibleName=$"{Seconds[index]/60} minutes and {inc} seconds increment"};
                button.Click+=(_,_)=>SelectTime(StudioClock.Custom(Seconds[index],inc));
                tips.SetToolTip(button,button.AccessibleName);
                Controls.Add(presets[i]=button);
            }
            void TimeChanged(object? sender,EventArgs e)
            {
                if(applying||speed.SelectedIndex<0)return;
                if(sender==speed && speed.SelectedIndex<Seconds.Length)
                {
                    preset=null;
                    if(speed.Items.Count>Seconds.Length)speed.Items.RemoveAt(Seconds.Length);
                    incrementLabel.Text="INCREMENT";
                }
                if(sender==increment && preset!=null && preset.After40==0)
                {
                    if(preset.Seconds==0 && increment.SelectedIndex==0){increment.SelectedIndex=1;return;}
                    preset=StudioClock.Custom(preset.Seconds,increment.SelectedIndex);
                }
                increment.Enabled=!running&&SelectedClock.Initial>0&&SelectedClock.After40==0;
                tips.SetToolTip(speed,SelectedClock.Detail);
                for(int i=0;i<times.Length;i++)
                {
                    bool match=times[i]==(speed.SelectedIndex,increment.SelectedIndex)&&SelectedClock.After40==0;
                    presets[i].BackColor=match?Color.FromArgb(76,55,32):ButtonFill;
                    presets[i].ForeColor=match?Amber:Soft;
                }
                Display();
            }
            speed.SelectedIndexChanged+=TimeChanged;
            RefreshPresets=()=>TimeChanged(null,EventArgs.Empty);
            increment.SelectedIndexChanged+=TimeChanged;
            tips.SetToolTip(browse,"Choose a local UCI engine for this session");
            tips.SetToolTip(resources,"Local opponent resources");
            resources.Click+=(_,_)=>ConfigureOpponent();
            Controls.Add(resources);
            browse.Click+=(_,_)=>{
                using var dialog=new OpenFileDialog{Title="Choose a trusted UCI engine",Filter="UCI executable (*.exe)|*.exe",
                    CheckFileExists=true,RestoreDirectory=true};
                if(dialog.ShowDialog(this)!=DialogResult.OK || running)return;
                if(MessageBox.Show(this,$"Start this program as your local chess opponent?\n\n{dialog.FileName}\n\nOnly run engines you trust.",
                    "Run local engine",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                    SelectEngine(dialog.FileName);
            };
            clockLabel.Text="TIME";incrementLabel.Text="INCREMENT";
            foreach(var label in new[]{clockLabel,incrementLabel,engineLabel})
                label.Font=new Font("Segoe UI",8.5f,FontStyle.Bold);
            limit.Font=new Font("Segoe UI",12,FontStyle.Bold);
            limit.TextAlign=ContentAlignment.MiddleLeft;
            incrementLabel.ForeColor=clockLabel.ForeColor=Color.FromArgb(180,195,211);
            limit.ForeColor=Amber;
            strength.ValueChanged+=(_,_)=>UpdateLimit();
            full.CheckedChanged+=(_,_)=>UpdateLimit();
            side.SelectedIndexChanged+=(_,_)=>PreviewStart();
            start.SelectedIndexChanged+=(_,_)=>PreviewStart();
            moves.AccessibleName="Local game moves";
            moves.ColumnHeadersHeight=S(31);
            moves.RowTemplate.Height=S(29);
            moves.DefaultCellStyle=new DataGridViewCellStyle{Font=Font,BackColor=Surface,ForeColor=Ink,
                SelectionBackColor=Color.FromArgb(76,55,32),SelectionForeColor=Amber,Padding=new Padding(S(8),0,0,0)};
            moves.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(26,31,38);
            moves.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{Font=Font,BackColor=Field,ForeColor=Soft,
                SelectionBackColor=Field,SelectionForeColor=Soft,Padding=new Padding(S(8),0,0,0)};
            foreach(string header in new[]{"#","White","Black"})
                moves.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=header,SortMode=DataGridViewColumnSortMode.NotSortable,
                    Width=S(60),AutoSizeMode=header=="#"?DataGridViewAutoSizeColumnMode.None:DataGridViewAutoSizeColumnMode.Fill});
            moves.Columns[0].DefaultCellStyle.ForeColor=Soft;
            ChessNotation.Attach(moves,1,2);
            Button B(string text,Action action)=>CreateButton(text,(_,_)=>action());
            begin=B("Start game",Start);begin.Enabled=false;begin.BackColor=Amber;begin.ForeColor=Canvas;
            pause=B("Pause",TogglePause);takeback=B("Undo turn",Undo);
            resign=B("Resign",()=>{if(running&&(paused||Charge(WhiteTurn)))End(white?"0-1":"1-0","Resignation");});
            draw=B("Offer draw",Offer);
            flip=B("Flip",()=>{ClearInput();board.FlipPractice();Display();});
            copy=B("Copy PGN",()=>{try{Clipboard.SetText(Pgn());state.Text="PGN copied";}catch(Exception){state.Text="Clipboard unavailable";}});
            review=B("Analyze game",()=>Finish(true));load=B("Open on board",()=>Finish(false));
            Controls.AddRange([browse,opponent,engineLabel,strengthRange,board,heading,state,top,bottom,limit,moves,side,start,speed,increment,clockLabel,incrementLabel,strength,full,begin,pause,takeback,resign,draw,flip,copy,review,load]);
            foreach(var cb in new[]{side,start,speed,increment,opponent})
            {
                cb.DropDownStyle=ComboBoxStyle.DropDownList;
                cb.Font=new Font("Segoe UI Semibold",10);
                cb.BackColor=ButtonFill;
                cb.DropDownHeight=S(248);
                if(cb!=opponent)cb.DropDownWidth=S(163);
            }
            void Style(Button b,string[] glyph)
            {
                var control=(StudioButton)b;
                control.IconPaths=glyph;control.WithCaption=true;
                control.Font=new Font("Segoe UI Semibold",10);
                if(b!=begin)b.BackColor=ButtonFill;
            }
            Style(begin,PlayIcon);Style(pause,PauseIcon);
            Style(takeback,["m9 14-5-5 5-5","M4 9h10.5a5.5 5.5 0 0 1 0 11H11"]);
            Style(flip,IconRenderer.Paths.ArrowUpDown);Style(copy,["M8 3h8v4H8z","M16 5h4v16H4V5h4"]);
            Style(review,IconRenderer.Paths.Activity);Style(load,StudioVisual.Grid);
            Style(draw,["M5 9h14","M5 15h14"]);Style(resign,["M4 22V4","M4 4c6-6 10 5 16 0v11c-6 5-10-6-16 0"]);
            resign.ForeColor=Color.FromArgb(255,157,150);
            review.ForeColor=StudioVisual.Review;
            opponent.SelectedIndexChanged+=async(_,_)=>{if(!running)await Connect();};
            side.AccessibleName="Your color";start.AccessibleName="Initial position";speed.AccessibleName="Base time";
            increment.AccessibleName="Increment in seconds";strength.AccessibleName="UCI Elo target";
            tick.Tick+=(_,_)=>Display();
            Resize+=(_,_)=>Arrange();
            Shown+=async(_,_)=>{board.Show();Arrange();Display();await Connect();};
            Arrange();UpdateControls();
            PlayAudio.Changed+=OptionsChanged;
        }
        private int S(int n)=>Dpi.Scale(this,n);
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            StudioVisual.Mark(g,new Rectangle(limit.Left,heading.Top,S(40),S(40)),Amber,IconRenderer.Paths.Cpu);
            using var divider=new Pen(Color.FromArgb(49,56,68));
            int x=limit.Left-S(14);
            g.DrawLine(divider,x,S(17),x,ClientSize.Height-S(17));
            if(running)return;
            int l=engineLabel.Right+S(6),y=engineLabel.Top+S(8);
            if(l<opponent.Right)g.DrawLine(divider,l,y,opponent.Right,y);
        }
        private void Arrange()
        {
            int pad=S(16),gap=S(8),rail=Math.Clamp((int)(ClientSize.Width*.333),S(313),S(392)),h=ClientSize.Height;
            int sw=ClientSize.Width-3*pad-rail-S(12);
            int edge=Math.Max(8,Math.Min(sw,h-S(122))/8*8), x=pad+(sw-edge)/2;
            top.SetBounds(x,(h-edge)/2-S(52),edge,S(44));
            bottom.SetBounds(x,(h+edge)/2+S(8),edge,S(44));
            board.SetBounds(x,(h-edge)/2,edge,edge);
            promotion?.AnchorToSquare();
            int left=ClientSize.Width-pad-rail;
            int space=Math.Clamp((h-S(500))/15,S(4),S(11));
            int y=pad;
            void Row(Control a,int height,Control? c=null)
            {
                int width=c==null?rail:(rail-gap)/2;
                a.SetBounds(left,y,width,S(height));c?.SetBounds(left+width+gap,y,width,S(height));
                y+=S(height)+space;
            }
            heading.SetBounds(left+S(52),y-S(6),rail-S(52),S(34));
            state.SetBounds(left+S(53),y+S(26),rail-S(53),S(25));
            y+=S(52)+space;
            liveLayout=running;
            timePicker.Visible=!running;
            foreach(var button in presets)button.Visible=!started;
            foreach(var c in new Control[]{resources,browse,engineLabel,opponent,side,start,clockLabel,incrementLabel,speed,increment,begin})
                c.Visible=!running;
            if(!running)
            {
                engineLabel.SetBounds(left,y,S(85),S(20));y+=S(21);
                Row(opponent,31);
                opponent.Width=rail-2*(S(36)+gap);
                resources.SetBounds(opponent.Right+gap,opponent.Top,S(36),opponent.Height);
                browse.SetBounds(left+rail-S(36),opponent.Top,S(36),opponent.Height);
                Row(side,31,start);
                Row(clockLabel,19,incrementLabel);y-=space;
                Row(speed,31,increment);
                increment.Width-=S(36)+gap;
                timePicker.SetBounds(left+rail-S(36),increment.Top,S(36),increment.Height);
                if(!started)
                {
                    int width=(rail+gap)/presets.Length;
                    for(int i=0;i<presets.Length;i++)
                        presets[i].SetBounds(left+i*width,y,width-gap,S(30));
                    y+=S(30)+space;
                }
                y+=space;
            }
            Row(limit,31,full);
            Row(strength,29);y-=space;
            Row(strengthRange,23);
            if(!running)Row(begin,40);
            pause.Visible=draw.Visible=resign.Visible=running;
            takeback.Visible=copy.Visible=load.Visible=review.Visible=started;
            flip.Visible=started;
            if(running)
            {
                Row(pause,35,takeback);
                Row(draw,35,resign);
                load.Visible=review.Visible=false;
            }
            if(started)
            {
                Row(flip,35,copy);
                if(!running)
                {
                    Row(load,36,review);
                    Row(takeback,34);
                }
            }
            if(!started)begin.Top+=space;
            moves.SetBounds(left,y,rail,Math.Max(1,h-y-pad));
            moves.Visible=started&&moves.Height>S(64);
            Invalidate();
        }
        private void ScoreSheet()
        {
            int plies=board._history.Count-1;
            var first=ChessNotation.Turn(initial,1);
            int offset=first.White?0:1;
            int rows=plies>0?(plies+offset+1)/2:0;
            while(moves.Rows.Count>rows)moves.Rows.RemoveAt(moves.Rows.Count-1);
            while(moves.Rows.Count<rows)moves.Rows.Add((first.Number+moves.Rows.Count).ToString(),"","");
            // Undo can leave the same number of rows with the last reply removed.
            if(rows==0)return;
            for(int i=Math.Max(0,plies-2);i<plies;i++)
                moves.Rows[(i+offset)/2].Cells[1+(i+offset)%2].Value=board._history[i+1].MoveText;
            if((plies+offset)%2==1)moves.Rows[rows-1].Cells[2].Value="";
            moves.CurrentCell=moves.Rows[rows-1].Cells[1+(plies+offset-1)%2];
        }
        private void SelectEngine(string path)
        {
            if(running)return;
            int index=paths.FindIndex(p=>string.Equals(p,path,StringComparison.OrdinalIgnoreCase));
            if(index<0)
            {
                index=paths.Count;
                paths.Add(path);
                opponent.Items.Add(Path.GetFileNameWithoutExtension(path));
            }
            if(opponent.SelectedIndex==index)_=Connect();
            else opponent.SelectedIndex=index;
        }
        private async Task Connect()
        {
            if(opponent.SelectedIndex<0){state.Text="Choose a local UCI engine";return;}
            using var request=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            connecting?.Cancel();connecting=request;
            var path=paths[opponent.SelectedIndex];
            engine?.Dispose();engine=null;
            full.Enabled=strength.Enabled=false;
            state.Text="Connecting...";limit.Text="Reading limits";strengthRange.Text="";
            UpdateControls();
            try
            {
                var ready=await PracticeEngine.StartMatch(path,request.Token,OpponentLimits.Read(parentBoard._appSettingsManager.Load()));
                if(IsDisposed||request.IsCancellationRequested){ready.Dispose();return;}
                engine=ready;
                strength.Maximum=ready.MaxElo;
                strength.Minimum=ready.MinElo;
                strength.Value=Math.Clamp(ready.DefaultElo>0?ready.DefaultElo:1700,ready.MinElo,ready.MaxElo);
                strength.SmallChange=10;strength.LargeChange=100;
                full.Checked=ready.MaxElo==0;full.Enabled=ready.MaxElo>0;
                state.Text=ready.IsRemote?"Access checked on first move":ready.Name+"   /   Ready";
                tips.SetToolTip(opponent,ready.Name+"\n"+Path.GetFileName(path));
                UpdateLimit();UpdateControls();
            }
            catch(Exception e)
            {
                if(!IsDisposed&&!request.IsCancellationRequested)
                {
                    state.Text="Unavailable: "+e.Message;
                    limit.Text="Unavailable";
                }
            }
            finally
            {
                if(connecting==request)connecting=null;
                if(!IsDisposed)tips.SetToolTip(state,state.Text);
            }
        }
        private void UpdateLimit()
        {
            if(engine==null)return;
            full.Text=engine.IsRemote?"Server default":"Full strength";
            strength.Enabled=engine.MaxElo>0&&!full.Checked;
            limit.Text=full.Checked?(engine.IsRemote?(engine.DefaultElo>0?$"Default  {engine.DefaultElo}":"Server limits"):"Unrestricted"):"UCI target  "+Target;
            full.ForeColor=full.Checked?Canvas:Ink;
            strengthRange.Text=engine.IsRemote?
                (engine.MaxElo>0?$"UCI  {engine.MinElo} - {engine.MaxElo}    /    ":"")+
                (engine.Name.Contains("Human")?"License required":"Shared move limits apply"):
                engine.MaxElo==0?"No UCI Elo control for this engine":
                full.Checked?EngineSeat.Reference(engine.Name) is int r?$"{r} CCRL Blitz reference":"No Elo limit applied":
                engine.IsStockfish?"CCRL Blitz estimate, not a Lichess rating":
                $"Engine target  {engine.MinElo} - {engine.MaxElo}";
            var hint=full.Checked?(engine.IsRemote?"Use the server default.":"No strength limit."):$"UCI_LimitStrength = true, UCI_Elo = {Target} ({engine.MinElo} - {engine.MaxElo}).\nAn engine target, not a human or online rating. Playing strength varies with clock, hardware and position.";
            if(engine.IsRemote)hint+=engine.Name.Contains("Human")?"\nRequires an active Human Engine license.":"\nFree play shares the existing cloud move allowance.";
            tips.SetToolTip(limit,hint);
            tips.SetToolTip(strengthRange,hint);
            if(running&&!Mine&&!paused)state.Text="New target on next search";
        }
        private void PreviewStart()
        {
            if(running||started)return;
            board.PracticePosition(start.SelectedIndex==1?origin:ChessNotation.InitialFen,side.SelectedIndex==1);
            Display();
        }
        private void Start()
        {
            if(running||engine==null)return;
            clockWindow?.Close();
            initial=start.SelectedIndex==1?origin:ChessNotation.InitialFen;
            if (ChessBoard.LoadFromFen(initial,AutoEndgameRules.All).IsEndGame){state.Text="Choose a playable position.";return;}
            white=side.SelectedIndex==0||side.SelectedIndex==2&&Random.Shared.Next(2)==0;
            gameClock=SelectedClock;
            baseSeconds=gameClock.Initial;bonus=gameClock.Increment*1000L;
            tick.Interval=baseSeconds is >0 and <=60?25:70;
            w=b=baseSeconds*1000L;
            matchName=engine.Name;
            history.Clear();result="*";paused=false;started=running=firstSearch=true;
            warned=false;queue.Clear();ClearInput();
            ResetBoard();
            tick.Start();Turn();
        }
        private void ResetBoard()
        {
            changing=true;
            try
            {
                board.PracticePosition(initial,!white);
                foreach(var item in history)
                    if(!board.PracticePly(item.Uci))throw new InvalidOperationException("Cannot restore game history.");
            }
            finally{changing=false;}
        }
        private void Moved(int ply)
        {
            if(changing||!running||ply==0||ply!=history.Count+1)return;
            bool mover=!WhiteTurn;
            var entry=board._history[ply];
            if(entry.LocalUci==null){ResetBoard();End("*","Cannot verify the last move");return;}
            if(!Charge(mover)){ResetBoard();UpdateControls();return;}
            history.Add((turnWhite,turnBlack,entry.LocalUci,mover==white?null:searchTarget));
            long award=gameClock==null?bonus:1000L*gameClock.Extra((history.Count+1)/2);
            if(mover)w+=award;else b+=award;
            if(mover==white && (white?w:b)>Pref.FlagSeconds*1000L)warned=false;
            // A second gesture can span both the engine reply and our first
            // queued move. Only restore it if the projected piece still exists.
            var pending=(picked,held,dragging,deselect,placing);
            char source=Mine && queue.Count>0 && picked is Position sq ? At(sq) : '\0';
            bool handoff=Mine && queue.Count==0 && picked!=null;
            if(!handoff)ClearInput();
            // The live board carries the full history and AutoEndgameRules.All.
            if(board._board.IsEndGame)
            {
                var won=board._board.EndGame?.WonSide;
                End(won==PieceColor.White?"1-0":won==PieceColor.Black?"0-1":"1/2-1/2",won==null?"Draw":"Checkmate");
                return;
            }
            PlayAudio.InWindow(this,entry.MoveText.Contains('+')?PlayCue.Check:entry.MoveText.Contains('x')?PlayCue.Capture:PlayCue.Move);
            Turn();
            if(handoff && running && Mine) ResumePick();
            else if(CanQueue && Own(source) && pending.picked is Position origin && At(origin)==source)
            {
                (picked,held,dragging,deselect,placing)=pending;
                board.Invalidate();
            }
        }
        private long turnWhite,turnBlack;
        private bool Charge(bool mover)
        {
            timer.Stop();
            if(baseSeconds==0){timer.Reset();return true;}
            if(mover)w-=timer.ElapsedMilliseconds;else b-=timer.ElapsedMilliseconds;
            timer.Reset();
            if(mover==white)Warn(white?w:b);
            if((mover?w:b)>0)return true;
            // A flag cannot win for a lone king. If a click arrived after
            // the deadline, use the position before that unaccepted move.
            string fen=history.Count<board._history.Count?board._history[history.Count].Fen:board._board.ToFen();
            bool bare=!fen.Split(' ')[0].Any(c=>(mover?"prnbq":"PRNBQ").Contains(c));
            End(bare?"1/2-1/2":mover?"0-1":"1-0",bare?"Time expired / bare king":"Time expired");return false;
        }
        private void Turn(bool resume=false)
        {
            if(!resume){turnWhite=w;turnBlack=b;}
            bool attempted=!resume && Mine && queue.Count!=0;
            if(attempted && ExecuteNext())return;
            timer.Restart();
            state.Text=attempted?"Premove cancelled   /   Your move":
                Mine?"Your move":queue.Count==0?engine!.Name+"   /   Thinking":QueueStatus;
            UpdateControls();
            if(running && !Mine) Think(false);
        }
        private void UpdateControls()
        {
            side.Enabled=start.Enabled=speed.Enabled=opponent.Enabled=!running;
            if(liveLayout!=running)Arrange();
            bool cloud=engine?.IsRemote==true;
            resources.Enabled=!running&&engine!=null&&!cloud;
            resources.ForeColor=resources.Enabled?Amber:Color.FromArgb(101,114,126);
            heading.Text=!running?(cloud?"Cloud arena":"Local arena"):paused?"Paused":baseSeconds==0?"Untimed game":
                gameClock?.After40>0?"FIDE  /  "+gameClock.Label:
                StudioClock.Name(gameClock?.Seconds??baseSeconds,(int)(bonus/1000))+(cloud?"   /   Cloud":"   /   Local");
            if(!running&&started&&engine!=null&&engine.Name!=matchName)
                state.Text="Next game: "+engine.Name;
            ScoreSheet();
            ((StudioButton)pause).IconPaths=paused?PlayIcon:PauseIcon;
            increment.Enabled=!running&&SelectedClock.Initial>0&&SelectedClock.After40==0;
            begin.Enabled=!running&&engine!=null;
            begin.Text=started?"New game":"Start game";
            pause.Text=paused?"Resume":"Pause";
            pause.Enabled=resign.Enabled=running;
            draw.Enabled=running&&Mine&&!paused&&!offering&&promotion==null&&history.Count>=2;
            takeback.Enabled=started&&history.Count>=(!Mine?1:2)&&engine!=null&&engine.Name==matchName;
            review.Enabled=load.Enabled=!running&&history.Count>0;
            copy.Enabled=history.Count>0;
            board._boardLocked=!running||!Mine||paused||offering||promotion!=null;
            if(board._boardLocked && promotion==null)ClearInput();
            Display();
        }
        private void Warn(long remaining)
        {
            if(warned || baseSeconds==0 || remaining<=0 || remaining>Math.Clamp(Pref.FlagSeconds,1,120)*1000L)return;
            warned=true;
            PlayAudio.InWindow(this,PlayCue.Alert);
        }
        private void Display()
        {
            if(running&&paused&&engine?.IsRemote==true&&waitingForQuota)
            {
                int secondsLeft=FreeTierServerState.CooldownRemainingSeconds;
                pause.Enabled=secondsLeft<=0;
                state.Text=secondsLeft>0?$"Free limit   /   {FreeTierServerState.FormatCooldown(secondsLeft)}":"Ready to resume";
            }
            long elapsed=timer.ElapsedMilliseconds;
            if(running&&!paused&&baseSeconds!=0&&elapsed>=(WhiteTurn?w:b)){Charge(WhiteTurn);return;}
            if(running&&!paused&&Mine) Warn((white?w:b)-elapsed);
            void Seat(MatchSeat l,bool isWhite)
            {
                bool active=running&&!paused&&WhiteTurn==isWhite;
                int seconds=started?baseSeconds:SelectedClock.Initial;
                long remaining=started?(isWhite?w:b)-(active?elapsed:0):seconds*1000L;
                var clock=TimeSpan.FromMilliseconds(Math.Max(0,remaining));
                string text=seconds==0?"--:--":$"{(int)clock.TotalMinutes:00}:{clock.Seconds:00}"+(clock.TotalSeconds<10?$".{clock.Milliseconds/100}":"");
                bool mine=started?isWhite==white:l==bottom;
                string player=!started&&side.SelectedIndex==2?"Random":mine?"You":started?matchName:engine?.Name??"Computer";
                l.UpdateSeat(isWhite,mine,player,text,active,seconds!=0&&remaining<10000,mine?queue.Count:0,
                    started&&seconds>0?Math.Clamp(remaining/(double)(seconds*1000),0,1):1);
            }
            Seat(top,board._boardFlipped);Seat(bottom,!board._boardFlipped);
        }
        private void Cancel(){search?.Cancel();search=null;offering=false;queue.Clear();ClearInput();}
        private bool waitingForQuota;
        private void TogglePause()
        {
            if(!running)return;
            if(paused){paused=false;waitingForQuota=false;Turn(true);return;}
            if(!Charge(WhiteTurn))return;
            paused=true;Cancel();state.Text="Paused";UpdateControls();
        }
        private void Undo()
        {
            int n=Mine?2:1;
            if(history.Count<n||engine==null)return;
            Cancel();timer.Reset();waitingForQuota=false;
            (w,b,_,_)=history[^n];history.RemoveRange(history.Count-n,n);
            if((white?w:b)>Pref.FlagSeconds*1000L)warned=false;
            running=true;result="*";paused=false;
            ResetBoard();tick.Start();Turn();
        }
        private void Offer()
        {
            if(!running||paused||!Mine||offering||promotion!=null)return;
            offering=true;state.Text="Considering your offer...";UpdateControls();Think(true);
        }
        private async void Think(bool offer)
        {
            using var request=new CancellationTokenSource();
            search=request;
            try
            {
                long left=(WhiteTurn?w:b)-timer.ElapsedMilliseconds;
                int moveNumber=history.Count/2+1;
                long add=gameClock==null?bonus:gameClock.Inc(moveNumber)*1000L;
                int movesToGo=gameClock?.ToGo(moveNumber)??0;
                long budget=Math.Max(10, Math.Min(Math.Min(6000,left/4),left/36+add/2));
                // Allow Stockfish to manage its own clock, including increments.
                // Retain the bounded fallback for time-only third party engines.
                long Remaining(bool side)=>Math.Max(1,(side?w:b)-(WhiteTurn==side?timer.ElapsedMilliseconds:0));
                string go=offer?"depth 12":baseSeconds==0?"movetime 1200":
                    left<=500?"movetime 5":engine!.IsStockfish ?
                    $"movetime {budget} wtime {Remaining(true)} btime {Remaining(false)} winc {add} binc {add}"+
                        (movesToGo>0?$" movestogo {movesToGo}":""):
                    $"movetime {budget}";
                string input=engine!.IsRemote ? board._board.ToFen() :
                    initial+(history.Count>0?" moves "+string.Join(" ",history.Select(h=>h.Uci)):"");
                int target=offer?0:Target;
                var a=await engine.Search(input,go,target,firstSearch,request.Token);
                if(request.IsCancellationRequested||IsDisposed||search!=request)return;
                firstSearch=false;search=null;
                if(offer)
                {
                    offering=false;
                    if(!Charge(WhiteTurn))return;
                    timer.Restart();
                    if(a.Cp>=-15||a.Mate>0)End("1/2-1/2","Draw agreed");
                    else {state.Text="Draw declined   /   Your move";UpdateControls();}
                    return;
                }
                if(baseSeconds>0 && timer.ElapsedMilliseconds>=(WhiteTurn?w:b)){Charge(WhiteTurn);return;}
                searchTarget=target;
                if(!board.PracticePly(a.Move))End("*","No legal engine reply");
            }
            catch(OperationCanceledException) when(request.IsCancellationRequested){}
            catch(Exception ex)
            {
                if(!IsDisposed&&!request.IsCancellationRequested)
                {
                    if(engine?.IsRemote==true)
                    {
                        if(ex is UnauthorizedAccessException){End("*","Engine license required");return;}
                        timer.Reset();paused=true;Cancel();
                        waitingForQuota=FreeTierServerState.IsInCooldown;
                        state.Text="Cloud unavailable   /   Resume to retry";
                        tips.SetToolTip(state,ex.Message);
                        UpdateControls();
                        return;
                    }
                    engine?.Dispose();engine=null;search=null;
                    End("*","Engine error: "+ex.Message);
                }
            }
            finally{if(search==request)search=null;}
        }
        private void End(string score,string reason)
        {
            running=paused=false;
            waitingForQuota=false;
            Cancel();tick.Stop();timer.Reset();result=score;
            PlayAudio.InWindow(this,PlayCue.Finish);
            state.Text=score+"    "+reason;UpdateControls();
        }
        private string Pgn()
        {
            // Derive settings from moves actually played, not the current slider.
            var played=history.Where(h=>h.Limit.HasValue).Select(h=>h.Limit!.Value).Distinct().ToArray();
            EngineSeat seat=played.Length switch
            {
                0=>new("Unused"),1 when played[0]==0=>new("Full"),1=>new("Target",played[0]),_=>new("Mixed")
            };
            if(played.Length==1 && played[0]==0 && matchName.StartsWith("Cloud / "))seat=EngineSeat.Unknown;
            return BuildPgn(white?"You":matchName,white?matchName:"You",
                gameClock?.Tag??(baseSeconds==0?"-":$"{baseSeconds}+{bonus/1000}"),result,DateTime.UtcNow,
                board._history.Skip(1).Select(h=>h.MoveText).ToArray(),initial,white?null:seat,white?seat:null)
                .Replace("Chess Kit Engine Match",matchName.StartsWith("Cloud / ")?"ChessKit Cloud Match":"ChessKit Local Match");
        }
        private void Finish(bool analyze)
        {
            if(parentBoard._matchRunning||parentBoard._mirrorModeEnabled) {state.Text="Stop mirroring or the board match first";return;}
            Export=Pgn(); Review=analyze;
            DialogResult=DialogResult.OK;
            if(!Modal) Close();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing&&!IsDisposed){
                PlayAudio.Changed-=OptionsChanged;
                running=false;Cancel();tick.Dispose();tips.Dispose();life.Cancel();life.Dispose();engine?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
