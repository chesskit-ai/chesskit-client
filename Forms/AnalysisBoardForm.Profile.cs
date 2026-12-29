namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal sealed class PlayerProfile : Form
    {
        private readonly List<ImportedGame> games=[];
        private readonly HashSet<ImportedGame> evaluated=[];
        private readonly HashSet<string> unique=new(StringComparer.Ordinal);
        private readonly List<string> errors=[];
        private readonly Label heading=new(),summary=new(),note=new(),status=new();
        private readonly ComboBox player=CreateSelectorComboBox();
        private readonly ListBox list=new(){BackColor=Surface,ForeColor=Ink,BorderStyle=BorderStyle.None,IntegralHeight=false};
        private readonly Button import,paste,analyze,open,train;
        private PlayerStrength.Estimate? estimate;
        private EngineSeat? selectedEngine;
        private readonly StudioButton explain=new(){IconPaths=IconRenderer.Paths.Info,BackColor=Field,ForeColor=StudioVisual.Profile,AccessibleName="How Elo is calculated"};
        private readonly string? path;
        private CancellationTokenSource? job;
        private int duplicates;
        private ImportedGame[] filtered=[];
        internal string? Selected {get; private set;}
        internal PlayerProfile(AnalysisBoardForm owner)
        {
            Text="ChessKit  |  Player profile";BackColor=Canvas;ForeColor=Ink;StudioVisual.Apply(this,StudioVisual.Profile,StudioVisual.User);
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;
            Font=new Font("Segoe UI Semibold",10);
            MinimumSize=new Size(S(670),S(590));Size=new Size(S(815),S(695));
            path=owner._analysisEngineManager.LocalEngines.FirstOrDefault(e=>e.Type==EngineType.Stockfish&&File.Exists(e.ExecutablePath))?.ExecutablePath;
            import=CreateButton("Import PGNs",(_,_)=>Files());
            paste=CreateButton("Paste",(_,_)=>Work(false));
            analyze=CreateButton("Analyze locally",(_,_)=>Work(true));
            open=CreateButton("Open game",(_,_)=>{
                if(list.SelectedIndex<0)return;
                if(owner._matchRunning||owner._mirrorModeEnabled){status.Text="Stop mirroring or the board match first";return;}
                Selected=filtered[list.SelectedIndex].Export();
                DialogResult=DialogResult.OK;
                if(!Modal) Close();
            });
            train=CreateButton("Training plan",(_,_)=>Train());
            train.BackColor=Mint;train.ForeColor=Canvas;
            import.ForeColor=Canvas;import.BackColor=Mint;
            heading.Font=new Font("Segoe UI",18,FontStyle.Bold);heading.Text="Player profile";
            summary.Font=new Font("Segoe UI",14,FontStyle.Bold);summary.ForeColor=Mint;
            note.ForeColor=Color.FromArgb(188,201,220);
            player.AccessibleName="Player";list.AccessibleName="Imported games";
            player.SelectedIndexChanged+=(_,_)=>RefreshGames();
            list.DrawMode=DrawMode.OwnerDrawFixed;
            list.ItemHeight=S(36);
            list.DrawItem+=PaintGame;
            list.SelectedIndexChanged+=(_,_)=>open.Enabled=job==null&&list.SelectedIndex>=0;
            list.DoubleClick+=(_,_)=>open.PerformClick();
            status.Click+=(_,_)=>{if(errors.Count>0)MessageBox.Show(this,string.Join(Environment.NewLine,errors.Take(15)),"Skipped games");};
            explain.Click+=(_,_)=>{
                var guide=new StrengthGuide(player.Text,selectedEngine,estimate,filtered.Length==1&&selectedEngine==null?PlayerStrength.Header(filtered[0].Tags,IsWhite(filtered[0])):0);
                guide.Show(this);
            };
            Controls.AddRange([explain,heading,summary,note,status,player,list,import,paste,analyze,open,train]);
            Resize+=(_,_)=>Arrange();
            Arrange();RefreshGames();
        }
        private int S(int n)=>Dpi.Scale(this,n);
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            StudioVisual.Mark(e.Graphics,new Rectangle(S(24),S(18),S(42),S(42)),StudioVisual.Profile,StudioVisual.User);
        }
        private void PaintGame(object? sender,DrawItemEventArgs e)
        {
            if(e.Index<0||e.Index>=filtered.Length)return;
            var game=filtered[e.Index];
            var r=e.Bounds;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            using var brush=new SolidBrush(selected?Color.FromArgb(29,63,68):e.Index%2==0?Surface:Color.FromArgb(25,30,38));
            e.Graphics.FillRectangle(brush,r);
            if(selected)
            {
                brush.Color=StudioVisual.Profile;
                e.Graphics.FillRectangle(brush,0,r.Top,S(3),r.Height);
            }
            int x=S(12),name=(r.Width-S(311))/2;
            void Cell(string text,int w,Color color)
            {
                TextRenderer.DrawText(e.Graphics,text,Font,new Rectangle(x,r.Y,Math.Max(1,w-S(5)),r.Height),color,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
                x+=w;
            }
            var soft=Color.FromArgb(181,196,214);
            Cell(game.Name(true),name,IsWhite(game)?StudioVisual.Profile:Ink);
            Cell("vs",S(28),soft);
            Cell(game.Name(false),name,IsWhite(game)?Ink:StudioVisual.Profile);
            Cell(game.Result,S(70),Ink);
            Cell($"{game.San.Length} plies",S(79),soft);
            Cell((string)list.Items[e.Index]!,r.Width-x,soft);
        }
        private void Arrange()
        {
            int w=ClientSize.Width-S(48),x=S(24),h=ClientSize.Height;
            heading.SetBounds(x+S(55),S(18),w-S(305),S(42));
            import.SetBounds(x+w-S(229),S(23),S(135),S(36));
            paste.SetBounds(x+w-S(86),S(23),S(86),S(36));
            player.SetBounds(x,S(78),w-S(185),S(32));
            analyze.SetBounds(x+w-S(176),S(74),S(176),S(35));
            summary.SetBounds(x,S(124),w-S(44),S(39));
            explain.SetBounds(x+w-S(38),S(121),S(38),S(36));
            note.SetBounds(x,S(166),w,S(103));
            list.SetBounds(x,S(272),w,Math.Max(S(30),h-S(354)));
            status.SetBounds(x,h-S(68),w-S(293),S(58));
            train.SetBounds(x+w-S(140),h-S(63),S(140),S(36));
            open.SetBounds(x+w-S(288),h-S(63),S(140),S(36));
        }
        private bool IsWhite(ImportedGame game)=>string.Equals(game.Name(true),player.Text,StringComparison.OrdinalIgnoreCase);
        private void RefreshGames()
        {
            if(job!=null)return;
            filtered=games.Where(g=>IsWhite(g)||string.Equals(g.Name(false),player.Text,StringComparison.OrdinalIgnoreCase)).ToArray();
            list.BeginUpdate();list.Items.Clear();
            var valid=new List<PlayerStrength.Sample>();
            foreach(var game in filtered)
            {
                var sample=game.Sample(IsWhite(game));
                if(sample!=null)valid.Add(sample);
                list.Items.Add(sample!=null?$"{sample.Count} decisions":game.San.Length<41?"Short game":"Needs analysis");
            }
            list.EndUpdate();
            if(filtered.Length>0)list.SelectedIndex=0;
            int ids=filtered.Select(g=>g.Tags.GetValueOrDefault(IsWhite(g)?"WhiteFideId":"BlackFideId"))
                .Where(id=>long.TryParse(id,out long value)&&value>0).Distinct().Take(2).Count();
            bool ambiguous=ids>1 || player.Text is "White" or "Black" or "?" or "-" || filtered.Any(g=>string.Equals(g.Name(true),g.Name(false),StringComparison.OrdinalIgnoreCase));
            train.Enabled=!ambiguous&&filtered.Any(g=>g.San.Length>=2&&(g.TrainingScores??g.Eval).Count(s=>s.HasValue)>=2);
            var engines=filtered.Select(g=>EngineSeat.Read(g.Tags,IsWhite(g))).Distinct().ToArray();
            selectedEngine=engines.Length==1?engines[0]:engines.Any(x=>x!=null)?new EngineSeat("Mixed"):null;
            explain.Visible=!ambiguous&&filtered.Length>0;
            estimate=ambiguous||selectedEngine?.NeedsProxy(player.Text)==false?null:PlayerStrength.Predict(valid);
            int reported=filtered.Length==1&&selectedEngine==null?PlayerStrength.Header(filtered[0].Tags,IsWhite(filtered[0])):0;
            summary.Text=games.Count==0?"No games loaded":ids>1?"Multiple FIDE IDs for this name":ambiguous?"Player name needed":reported>0?$"{reported} Elo   /   PGN rating":estimate?.ToString()??"Insufficient evaluated moves";
            note.Text=estimate is {} e?
                $"{e.Decisions} decisions in {e.Games} {(e.Games==1?"game":"games")}   /   "+(e.Rated?"Move quality, opponent ratings and results":"Move quality only")+
                $"\nExperimental. Reference coverage: {e.Coverage}% on held-out tournament data. Not an official rating. Calibrated for tournament ratings 1400-2850, not online play.\nLichess broadcasts 2025-26   /   database.lichess.org   /   CC BY-SA 4.0":
                "Use named players and at least 41 plies per game. Each side needs 15 evaluated decisions after move six in competitive positions. Local Stockfish can fill missing evaluations.";
            if(!ambiguous&&selectedEngine!=null)
            {
                summary.Text=selectedEngine.Label(player.Text,estimate);
                note.Text=selectedEngine.NeedsProxy(player.Text)
                    ?"Inconclusive. A human move-quality proxy does not measure engine Elo."
                    :"Engine settings and rating lists are separate from human tournament Elo. Open the information panel for the source.";
            }
            status.Text=$"{games.Count} {(games.Count==1?"game":"games")}   /   {duplicates} duplicates   /   {errors.Count} skipped"+(errors.Count>0?"   /   View errors":"");
            status.Cursor=errors.Count>0?Cursors.Hand:Cursors.Default;
            analyze.Enabled=filtered.Any(g=>!evaluated.Contains(g)&&g.San.Length>=2&&g.Eval.Any(s=>!s.HasValue));
            open.Enabled=list.SelectedIndex>=0;
        }
        private async void Train()
        {
            if(job!=null||!train.Enabled)return;
            using var cts=new CancellationTokenSource();
            job=cts;
            var name=player.Text;
            var batch=filtered;
            player.Enabled=train.Enabled=open.Enabled=paste.Enabled=import.Enabled=false;
            analyze.Enabled=true;analyze.Text="Cancel";
            status.Text="Reading positions...";
            string? problem=null;
            try
            {
                var data=await Task.Run(()=>TrainingData.Build(batch,name,selectedEngine==null?estimate?.Elo:null,cts.Token),cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                if(IsDisposed)return;
                var studio=new TrainingRoom(name,data,path);
                studio.Show(this);
            }
            catch(OperationCanceledException) when(cts.IsCancellationRequested){problem="Canceled";}
            catch(Exception e){problem=e.Message;}
            finally
            {
                job=null;
                if(!IsDisposed)
                {
                    player.Enabled=import.Enabled=paste.Enabled=true;analyze.Text="Analyze locally";
                    RefreshGames();if(problem!=null)status.Text=problem;
                }
            }
        }
        private void Files()
        {
            using var dialog=new OpenFileDialog{Multiselect=true,Filter="Chess games|*.pgn;*.txt|All files|*.*"};
            if(dialog.ShowDialog(this)==DialogResult.OK)Work(false,dialog.FileNames);
        }
        private async void Work(bool evaluate,string[]? paths=null)
        {
            if(job!=null){job.Cancel();return;}
            using var cts=new CancellationTokenSource();job=cts;
            var token=cts.Token;
            player.Enabled=train.Enabled=open.Enabled=paste.Enabled=import.Enabled=false;
            analyze.Enabled=true;analyze.Text="Cancel";
            status.Text=evaluate?"Starting local engine...":"Validating games...";
            string? problem=null;
            try
            {
                if(evaluate)
                {
                    if(path==null)throw new IOException("No local Stockfish installed.");
                    using var engine=await PracticeEngine.Start(path,token);
                    var todo=filtered.Where(g=>g.San.Length>=2&&g.Eval.Any(s=>!s.HasValue)&&!evaluated.Contains(g)).Take(20).ToArray();
                    for(int n=0;n<todo.Length;n++)
                    {
                        var game=todo[n];
                        var scores=new double?[game.Uci.Length];
                        var trainingScores=new double?[scores.Length];
                        for(int i=0;i<scores.Length;i++)
                        {
                            token.ThrowIfCancellationRequested();
                            status.Text=$"Game {n+1} / {todo.Length}     Ply {i+1} / {scores.Length}     Stockfish D12";
                            var answer=await engine.Search(game.Fen+" moves "+string.Join(" ",game.Uci.Take(i+1)),"depth 12",0,i==0,token);
                            int sign=ChessNotation.Turn(game.Fen,i+1).White?-1:1;
                            if(answer.Cp.HasValue)scores[i]=answer.Cp.Value*sign/100d;
                            trainingScores[i]=answer.Mate is int mate&&mate!=0?Math.Sign(mate)*sign*10:scores[i];
                        }
                        game.TrainingScores=trainingScores;
                        scores.CopyTo(game.Eval,0);
                        evaluated.Add(game);
                    }
                }
                else
                {
                    string? clip=paths==null?Clipboard.GetText():null;
                    var batch=new List<ImportedGame>();var rejected=new List<string>();
                    await Task.Run(()=>{
                        foreach(string file in paths??["Clipboard"])
                        {
                            token.ThrowIfCancellationRequested();
                            if(clip==null&&new FileInfo(file).Length>64*1024*1024)throw new IOException("Split files larger than 64 MB.");
                            batch.AddRange(ReadGames(clip??File.ReadAllText(file),e=>rejected.Add(Path.GetFileName(file)+" / "+e),token));
                        }
                    },token);
                    if(IsDisposed)return;
                    errors.AddRange(rejected);
                    foreach(var game in batch)
                        if(unique.Add(game.Identity))games.Add(game);else duplicates++;
                    string previous=player.Text;
                    player.BeginUpdate();player.Items.Clear();
                    player.Items.AddRange(games.SelectMany(g=>new[]{g.Name(true),g.Name(false)}).GroupBy(x=>x,StringComparer.OrdinalIgnoreCase)
                        .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key).Select(g=>g.Key).ToArray());
                    player.EndUpdate();
                    if(player.Items.Count>0)player.SelectedIndex=Math.Max(0,player.Items.IndexOf(previous));
                }
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){problem="Canceled";}
            catch(Exception e){problem=e.Message;}
            finally
            {
                job=null;
                if(!IsDisposed)
                {
                    player.Enabled=import.Enabled=paste.Enabled=true;analyze.Text="Analyze locally";
                    RefreshGames();if(problem!=null)status.Text=problem;
                }
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)job?.Cancel();
            base.Dispose(disposing);
        }
    }
}
