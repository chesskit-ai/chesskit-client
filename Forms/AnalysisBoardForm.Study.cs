using Chess;
using System.Text;
using System.Text.RegularExpressions;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    // One node per occurrence, not per FEN. A transposition can have different
    // notes, repetition history and children on each path.
    private sealed class StudyNode(HistoryEntry entry, StudyNode? parent=null)
    {
        public readonly HistoryEntry Entry=entry;
        public readonly StudyNode? Parent=parent;
        public readonly int Ply=(parent?.Ply ?? -1)+1;
        public readonly List<StudyNode> Children=[];
        public readonly List<string> Before=[],Notes=[];
        public GameAnalysisMoveResult? Analysis;
        public bool Folded;
        public string Uci => Entry.LocalUci ?? "";
        public string San => StripResultSuffix(Entry.MoveText);
        public string Label {
            get {
                if(Parent==null)return "Start";
                var t=ChessNotation.Turn(Parent.Entry.Fen,1);
                return t.Number+(t.White?". ":"... ")+San;
            }
        }
        public string NoteText => string.Join(" ",Before.Concat(Notes).Select(s=>
            s.StartsWith('{')?s[1..^1]:s switch {"$1"=>"!","$2"=>"?","$3"=>"!!","$4"=>"??","$5"=>"!?","$6"=>"?!",_=>s}));
        public IEnumerable<StudyNode> Path(){
            var path=new Stack<StudyNode>();
            for(var p=this;p!=null;p=p.Parent)path.Push(p);
            return path;
        }
        public bool IsMain => Path().All(n=>n.Parent==null||n.Parent.Children[0]==n);
        public StudyNode Follow(HistoryEntry next,bool merge=true){
            if(merge && Children.FirstOrDefault(c=>c.Uci==next.LocalUci) is {} child)return child;
            var node=new StudyNode(next,this);
            Children.Add(node);
            return node;
        }
    }

    private sealed class Study(StudyNode root)
    {
        public readonly StudyNode Root=root;
        public readonly Dictionary<string,string> Tags=new(StringComparer.OrdinalIgnoreCase);
        public string? FileName;
        public string? Original;
        public int Count;
        public bool Dirty;
        public string Result => Tags.GetValueOrDefault("Result","*");
        public static Study Start(string fen)=>new(new StudyNode(new HistoryEntry{Fen=fen}));
        public static HistoryEntry Play(string fen,string token)
        {
            var board=ChessBoard.LoadFromFen(fen,AutoEndgameRules.None);
            var move=ResolveMoveTokenForBoard(board,token)??throw new FormatException($"Illegal move: {token}");
            string uci=ToUciMove(move);
            board.Move(move);
            return new(){Fen=board.ToFen(),MoveText=FormatMoveText(move),LocalUci=uci,
                LastMoveFrom=move.OriginalPosition,LastMoveTo=move.NewPosition};
        }
        public static Study Parse(string input)
        {
            if(input.Length>4_000_000)throw new FormatException("Study exceeds 4 MB.");
            var text=input.TrimStart('\uFEFF').ReplaceLineEndings("\n").Replace('\u00a0',' ');
            var tags=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var stack=new Stack<StudyNode>();
            var before=new List<string>();
            Study? parsed=null;
            StudyNode? node=null;
            bool needMove=false,number=false;
            int count=0,last=0;
            string? result=null;
            foreach(Match token in PgnTokens.Matches(text)){
                bool Is(string key)=>token.Groups[key].Success;
                string v=token.Value;
                if(Is("tag")){
                    if(node!=null || !tags.TryAdd(token.Groups["key"].Value,
                        token.Groups["value"].Value.Replace("\\\"","\"").Replace("\\\\","\\")))
                        throw new FormatException("Load one PGN game at a time.");
                    continue;
                }
                if(node==null){
                    if(!new[]{"standard","chess","normal","from position"}.Contains(tags.GetValueOrDefault("Variant","standard"),StringComparer.OrdinalIgnoreCase))
                        throw new FormatException("Unsupported chess variant.");
                    if(tags.GetValueOrDefault("SetUp")=="1" && !tags.ContainsKey("FEN"))throw new FormatException("Missing setup FEN.");
                    var b=ChessBoard.LoadFromFen(tags.GetValueOrDefault("FEN",ChessNotation.InitialFen),AutoEndgameRules.None);
                    parsed=Start(b.ToFen());node=parsed.Root;
                    foreach(var kv in tags)parsed.Tags.Add(kv.Key,kv.Value);
                }
                if(Is("comment")){
                    if(v[0]=='%')continue;
                    if(v[0]==';')v="{"+v[1..].Replace('}',']')+"}";
                    (needMove||number?before:node.Notes).Add(v);
                    continue;
                }
                if(result!=null)throw new FormatException("Unexpected text after game result.");
                if(Is("left")){
                    if(node.Parent==null || needMove || number)throw new FormatException("Variation needs a preceding move.");
                    stack.Push(node);node=node.Parent;needMove=true;continue;
                }
                if(Is("right")){
                    if(needMove || number || !stack.TryPop(out node))throw new FormatException("Empty or unmatched variation.");
                    continue;
                }
                if(Is("result")){
                    if(stack.Count>0 || number)throw new FormatException("Invalid variation or result.");
                    result=v.Replace("½","1/2");continue;
                }
                if(v.StartsWith('$') || v.All(c=>c is '!' or '?')){
                    if(needMove || node.Parent==null || Is("bad"))throw new FormatException("Invalid annotation.");
                    node.Notes.Add(Glyph(v));continue;
                }
                if(Is("number")){
                    if(stack.Count==0 && v=="1." && count>0 && text.AsSpan(last,token.Index-last).TrimEnd(" \t".AsSpan()).EndsWith("\n\n"))
                        throw new FormatException("Use Player profile for multiple games.");
                    number=true;continue;
                }
                if(!Is("move"))throw new FormatException("Unexpected PGN token: "+v);
                if(v is "e.p." or "ep")continue;
                string san=v.TrimEnd('!','?');
                if(++count>30000 || node.Ply>=3000)throw new FormatException("Study exceeds 30,000 moves or 3,000 plies on one line.");
                node=node.Follow(Play(node.Entry.Fen,san),false);
                node.Before.AddRange(before);before.Clear();
                if(san.Length<v.Length)node.Notes.Add(Glyph(v[san.Length..]));
                last=token.Index+token.Length;
                needMove=number=false;
            }
            if(parsed==null || count==0 && !tags.ContainsKey("FEN") && result==null)throw new FormatException("No game found.");
            if(stack.Count>0||needMove||number)throw new FormatException("Unfinished variation or move number.");
            string declared=parsed.Result.Replace("½","1/2");
            if(declared!=NormalizePgnResult(declared) || result is not (null or "*") && declared!="*" && declared!=result)
                throw new FormatException("Conflicting game result.");
            parsed.Count=count;
            parsed.Tags["Result"]=result is null or "*"?declared:result;
            return parsed;
        }
        private static string Glyph(string v)=>v switch {
            "!"=>"$1","?"=>"$2","!!"=>"$3","??"=>"$4","!?"=>"$5","?!"=>"$6",_=>v
        };

        // Iterative RAV walk. Emit the selected move, its siblings in
        // parentheses, then continue with the selected move's own children.
        public string Export(string white,string black)
        {
            var tags=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
                ["Event"]="ChessKit Studio",["Site"]="?",["Date"]=DateTime.UtcNow.ToString("yyyy.MM.dd"),
                ["Round"]="-",["White"]=white,["Black"]=black,["Result"]=Result};
            foreach(var pair in Tags)tags[pair.Key]=pair.Value;
            if(Root.Entry.Fen!=ChessNotation.InitialFen || tags.ContainsKey("FEN")){
                tags["FEN"]=Root.Entry.Fen;tags["SetUp"]="1";
            }
            var b=new StringBuilder();
            foreach(var pair in tags)b.Append('[').Append(pair.Key).Append(" \"")
                .Append(pair.Value.Replace("\\","\\\\").Replace("\"","\\\"")).AppendLine("\"]");
            b.AppendLine();
            int col=0;
            void Write(string word){
                if(col!=0 && col+word.Length>90){b.AppendLine();col=0;}
                if(col!=0 && word!=")" && b[^1]!='('){b.Append(' ');col++;}
                b.Append(word);col+=word.Length;
            }
            foreach(string note in Root.Notes)Write(note);
            var work=new Stack<(StudyNode? node,bool alt)>();
            if(Root.Children.Count>0)work.Push((Root.Children[0],false));
            while(work.TryPop(out var job)){
                if(job.node is not {} n){Write(")");continue;}
                if(job.alt)Write("(");
                var t=ChessNotation.Turn(n.Parent!.Entry.Fen,1);
                Write(t.Number+(t.White?".":"..."));
                foreach(var s in n.Before)Write(s);
                Write(n.San);
                foreach(var s in n.Notes)Write(s);
                if(n.Children.Count>0)work.Push((n.Children[0],false));
                if(!job.alt){
                    var siblings=n.Parent.Children;
                    for(int i=siblings.Count-1;i>0;i--){work.Push((null,false));work.Push((siblings[i],true));}
                }
            }
            Write(Result);return b.ToString();
        }
    }

    // Review runs asynchronously. Use child ordinals in the exported snapshot
    // (not FEN or SAN keys) so even duplicate sibling moves retain their notes.
    internal static string AnnotateStudy(string pgn,int[] route,IEnumerable<string> comments){
        var snapshot=Study.Parse(pgn);
        var node=snapshot.Root;
        int i=0;
        foreach(string comment in comments){
            node=node.Children[route[i++]];
            node.Notes.Add(comment);
        }
        return snapshot.Export("White","Black");
    }

    private Study _study=Study.Start(ChessNotation.InitialFen);
    private readonly List<StudyNode> _path=[];
    private StudyNode CurrentNode=>_path[_historyIndex];
    private readonly System.Windows.Forms.Timer _studyTimer=new(){Interval=450};
    private readonly List<Rectangle> _lineTargets=[];
    private string? _linePosition;
    private Button? _mainLine,_noteButton,_studyFiles;
    private bool EditingStudy => !_reportMode&&!_localBoard&&!_matchRunning&&!_matchPaused&&!_mirrorModeEnabled;
    private string _studyDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ChessKit","Studies");
    private void StartTree(){
        _treeLayoutDirty=true;
        _study=new(new StudyNode(_history[0]));
        _path.Clear();_path.Add(_study.Root);
    }
    private void ChangedTree(){
        _treeLayoutDirty=true;
        if(!EditingStudy)return;
        _study.Dirty=true;
        _studyTimer.Stop();_studyTimer.Start();
    }
    private string ExportStudy()=>_study.Export(GetDisplayPlayerName(PieceColor.White),GetDisplayPlayerName(PieceColor.Black));

    private void SaveStudy()
    {
        _studyTimer.Stop();
        if(!_study.Dirty)return;
        Directory.CreateDirectory(_studyDirectory);
        _study.FileName??=Path.Combine(_studyDirectory,$"{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.pgn");
        var pgn=ExportStudy();
        if(pgn.Length>4_000_000)throw new IOException("Study exceeds the PGN import limit. Save a separate PGN.");
        WriteStudy(_study.FileName,pgn);
        _study.Dirty=false;
        if(_studyFiles!=null)_studyFiles.Text="Studies";
    }
    private static void WriteStudy(string path,string text)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,text,new UTF8Encoding(false));
        File.Move(temp,path,true);
    }
    private void AutoSaveStudy()
    {
        try{SaveStudy();}
        catch(Exception ex){
            if(_studyFiles!=null){
                _studyFiles.Text="Unsaved";
                _studioTips.SetToolTip(_studyFiles,ex.Message);
            }
            DebugRuntime.WriteLine(ex.Message);
        }
    }

    private bool CanLeaveStudy()
    {
        try{SaveStudy();return true;}
        catch(Exception ex){
            MessageBox.Show(this,ex.Message+"\nSave a PGN copy from Studies before leaving.","Study not saved",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return false;
        }
    }
    private void LoadStudy(Study tree)
    {
        var board=ChessBoard.LoadFromFen(tree.Root.Entry.Fen,AutoEndgameRules.None);
        SaveStudy();
        _study=tree;
        _treeLayoutDirty=true;
        tree.Original=tree.Export("White","Black");
        var headers=tree.Tags;
        ClearLoadedGameMetadata();
        _loadedGameWhiteName=GetPgnHeaderValue(headers,"White","White");
        _loadedGameBlackName=GetPgnHeaderValue(headers,"Black","Black");
        _loadedGameTimeControlKey=GetPgnHeaderValue(headers,"TimeControl","Analysis");
        _loadedGameResult=tree.Result;
        _loadedGameMetadataActive=true;
        _whiteSeat=EngineSeat.Read(headers,true);
        _blackSeat=EngineSeat.Read(headers,false);
        _whiteElo=_whiteSeat==null?PlayerStrength.Header(headers,true):0;
        _blackElo=_blackSeat==null?PlayerStrength.Header(headers,false):0;
        Project(tree.Root);
        _board=board;
        StudyPositionChanged();
        ChangedTree();
    }
    // Existing replay, coaching and review consumers see only the selected
    // path. Exploring a variation never changes the preferred child.
    private void Project(StudyNode selected)
    {
        _path.Clear();_path.AddRange(selected.Path());
        while(_path[^1].Children.Count>0)_path.Add(_path[^1].Children[0]);
        _historyIndex=selected.Ply;
        _history.Clear();_moveAnalysisByPly.Clear();
        foreach(var n in _path){
            _history.Add(n.Entry);
            if(n.Analysis!=null)_moveAnalysisByPly[n.Ply]=n.Analysis;
        }
    }
    private void StudyPositionChanged(){
        ClearSelection();ResetDragState(clearSelection:false);
        ClearAnalysisArrows();ClearAnalysisVariations();
        SyncStatus();RefreshMoveGrid();RefreshMatchConfigButtons();
        ApplyStoredGameAnalysisPreviewForCurrentHistory();
        Invalidate();EmitSnapshot();
    }
    private void SelectNode(StudyNode selected){
        if(!EditingStudy)return;
        var board=ChessBoard.LoadFromFen(selected.Entry.Fen,AutoEndgameRules.None);
        Project(selected);_board=board;StudyPositionChanged();
    }
    private bool WithinStudyLimit(Move move)=>!EditingStudy ||
        (_study.Count<30000 && CurrentNode.Ply<3000) || CurrentNode.Children.Any(n=>n.Uci==ToUciMove(move));

    private void FoldNode(StudyNode node){
        _treeLayoutDirty=true;
        node.Folded=!node.Folded;
        if(node.Folded && CurrentNode!=node && CurrentNode.Path().Contains(node))SelectNode(node);
        else TreeRows();
    }
    private void PreferNode(StudyNode selected)
    {
        if(!EditingStudy || selected.IsMain)return;
        foreach(var node in selected.Path()){
            if(node.Parent is not {} parent || parent.Children[0]==node)continue;
            parent.Children.Remove(node);parent.Children.Insert(0,node);
        }
        _study.Tags["Result"]=_loadedGameResult="*";
        ChangedTree();SelectNode(selected);
    }
    private void PushStudy(HistoryEntry entry){
        var parent=CurrentNode;
        var existing=parent.Children.FirstOrDefault(n=>n.Uci==entry.LocalUci);
        if(existing==null && _study.Result!="*" && parent.Children.Count==0 && parent.IsMain)
            _study.Tags["Result"]=_loadedGameResult="*";
        var node=existing??parent.Follow(entry);
        if(_historyIndex==_history.Count-1 && existing==null){
            _path.Add(node);_history.Add(entry);_historyIndex++;
        }else Project(node);
        if(existing==null){_study.Count++;ChangedTree();}
        ClearAnalysisVariations();ClearAnalysisArrows();
        RefreshMoveGrid();RefreshMatchConfigButtons();
    }
    private void AddEngineLines(IEnumerable<IEnumerable<string>> candidates)
    {
        if(!EditingStudy)return;
        var start=CurrentNode;
        // Validate every line against its own board before adding any moves.
        var validated=candidates.Select(tokens=>{
            string fen=start.Entry.Fen;
            var moves=new List<HistoryEntry>();
            foreach(var token in tokens){
                var entry=Study.Play(fen,token);
                moves.Add(entry);fen=entry.Fen;
            }
            return moves;
        }).ToArray();
        if(validated.Sum(v=>v.Count)+_study.Count>30000 || validated.Any(v=>start.Ply+v.Count>3000))
            throw new InvalidOperationException("The selected lines exceed the study limit.");
        foreach(var moves in validated){
            var n=start;
            foreach(var entry in moves){
                if(_study.Result!="*" && n.Children.Count==0 && n.IsMain)_study.Tags["Result"]=_loadedGameResult="*";
                if(!n.Children.Any(c=>c.Uci==entry.LocalUci))_study.Count++;
                n=n.Follow(entry);
            }
        }
        if(_historyIndex==_history.Count-1)Project(start);
        ChangedTree();RefreshMoveGrid();RefreshMatchConfigButtons();
    }
    private void EngineLineMenu(int row,Point location)
    {
        if(_linePosition!=_board.ToFen() || !EditingStudy)return;
        var start=CurrentNode;
        var choices=_analysisVariations.Take(_analysisLineCount).Select(v=>v.Moves.ToArray()).ToArray();
        if(row<0 || row>=choices.Length || choices[row].Length==0)return;
        var menu=CreateDarkMenu();
        void Insert(IEnumerable<string[]> lines){
            if(start!=CurrentNode || !EditingStudy)return;
            try{AddEngineLines(lines);SelectSidebarTab(_movesTab);}
            catch(Exception e){MessageBox.Show(this,e.Message,"Could not add line");}
        }
        menu.Items.Add("Add line "+(row+1),null,(_,_)=>Insert([choices[row]]));
        menu.Items.Add("Add all lines",null,(_,_)=>Insert(choices));
        menu.Closed+=(_,_)=>{if(IsHandleCreated)BeginInvoke((Action)menu.Dispose);};
        menu.Show(this,location);
    }

    private void SetStudyNote(StudyNode node,string text)
    {
        if(text.Contains('}'))throw new FormatException("A PGN comment cannot contain a closing brace.");
        node.Notes.RemoveAll(s=>s.StartsWith('{')&&!s.Contains("[%"));
        if(text.Trim().Length>0)node.Notes.Add("{"+text.Trim()+"}");
        ChangedTree();RefreshMoveGrid();
    }
    private void EditNote(){
        if(!EditingStudy)return;
        var node=CurrentNode;
        using var form=new Form{Text="ChessKit  |  "+node.Label+"  |  Note",ClientSize=new(448,211),
            FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,
            MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,BackColor=Canvas,ForeColor=Ink,Font=_uiFont};
        var note=new TextBox{Multiline=true,BackColor=Field,ForeColor=Ink,BorderStyle=BorderStyle.FixedSingle,
            ScrollBars=ScrollBars.Vertical,MaxLength=100000,Text=string.Join(Environment.NewLine,node.Notes
            .Where(s=>s.StartsWith('{')&&!s.Contains("[%")).Select(s=>s[1..^1]))};
        var save=CreateButton("Save note",(_,_)=>{
            if(note.Text.Contains('}')){MessageBox.Show(form,"Remove the closing brace from the note.");return;}
            if(node==CurrentNode && EditingStudy)SetStudyNote(node,note.Text);
            form.Close();
        });
        var cancel=CreateButton("Cancel",(_,_)=>form.Close());
        note.SetBounds(14,14,420,135);cancel.SetBounds(201,163,105,34);save.SetBounds(315,163,119,34);
        save.BackColor=Mint;save.ForeColor=Canvas;
        form.CancelButton=cancel;form.Controls.AddRange([note,cancel,save]);form.ShowDialog(this);
    }

    private void StudyMenu()
    {
        if(!EditingStudy || _studyFiles==null)return;
        var menu=CreateDarkMenu();
        void Run(Action operation){
            try{operation();}
            catch(Exception e){MessageBox.Show(this,e.Message,"Study files");}
        }
        void Open(string file){
            string text=File.ReadAllText(file);
            LoadPgnText(text);
        }
        menu.Items.Add("Copy study PGN",null,(_,_)=>CopyCurrentGamePgnToClipboard());
        if(_study.Original is {} original)
            menu.Items.Add("Reopen original game",null,(_,_)=>Run(()=>LoadPgnText(original)));
        menu.Items.Add("Save PGN as...",null,(_,_)=>Run(()=>{
            using var save=new SaveFileDialog{Filter="PGN game|*.pgn",FileName="Study.pgn"};
            if(save.ShowDialog(this)==DialogResult.OK)WriteStudy(save.FileName,ExportStudy());
        }));
        menu.Items.Add("Open PGN...",null,(_,_)=>Run(()=>{
            using var open=new OpenFileDialog{Filter="PGN game|*.pgn|All files|*.*"};
            if(open.ShowDialog(this)==DialogResult.OK)Open(open.FileName);
        }));
        menu.Items.Add("Open autosave...",null,(_,_)=>Run(()=>{
            SaveStudy();Directory.CreateDirectory(_studyDirectory);
            using var open=new OpenFileDialog{InitialDirectory=_studyDirectory,Filter="Saved studies|*.pgn",Title="Open a saved study"};
            if(open.ShowDialog(this)==DialogResult.OK)Open(open.FileName);
        }));
        Run(()=>{
            if(!Directory.Exists(_studyDirectory))return;
            foreach(var f in new DirectoryInfo(_studyDirectory).EnumerateFiles("*.pgn")
                .Where(f=>f.FullName!=_study.FileName).OrderByDescending(f=>f.LastWriteTimeUtc).Take(6)){
                string label=f.LastWriteTime.ToString("MMM d  HH:mm:ss");
                var items=File.ReadLines(f.FullName).SkipWhile(l=>l.Length>0).Skip(1).FirstOrDefault();
                if(items!=null)label+="   "+items[..Math.Min(40,items.Length)].Replace("&","&&");
                menu.Items.Add(label,null,(_,_)=>Run(()=>Open(f.FullName)));
            }
        });
        menu.Closed+=(_,_)=>{if(IsHandleCreated)BeginInvoke((Action)menu.Dispose);};
        menu.Show(_studyFiles,new Point(0,_studyFiles.Height));
    }


    private void InstallStudy()
    {
        _studyTimer.Tick+=(_,_)=>AutoSaveStudy();
        _mainLine=CreateButton("Make main",(_,_)=>PreferNode(CurrentNode));
        _noteButton=CreateButton("Note",(_,_)=>EditNote());
        _studyFiles=CreateButton("Studies",(_,_)=>StudyMenu());
        _studioTips.SetToolTip(_mainLine,"Promote the selected route to the main line");
        _studioTips.SetToolTip(_noteButton,"Edit this position's note");
        _studioTips.SetToolTip(_studyFiles,"Saved studies, import and export");
        Controls.AddRange([_mainLine,_noteButton,_studyFiles]);
        _movesGrid.BackgroundColor=Surface;
        _movesGrid.DefaultCellStyle.BackColor=Surface;
        _movesGrid.DefaultCellStyle.ForeColor=Ink;
        _movesGrid.DefaultCellStyle.SelectionBackColor=Mint;
        _movesGrid.DefaultCellStyle.SelectionForeColor=Canvas;
    }
    private void ArrangeStudy(bool visible,int top,int width,int h){
        if(_mainLine==null)return;
        int x=_sidebarRect.Left+Dpi.Scale(this,12),gap=Dpi.Scale(this,6),w=(width-2*gap)/3;
        foreach(var b in new[]{_studyFiles!,_noteButton!,_mainLine}){
            b.Visible=visible;b.SetBounds(x,top,w,h);x+=w+gap;
        }
        if(visible)RefreshMoveGrid();
    }
    private readonly Dictionary<StudyNode,DataGridViewRow> _visibleStudyRows=[];
    private HashSet<StudyNode> _highlighted=[];
    private bool _treeLayoutDirty=true;
    private void TreeRows(){
        if(_path.Count==0)return;
        _suppressGridSelection=true;
        try{
            _mainLine!.Enabled=EditingStudy&&!CurrentNode.IsMain;
            _studyFiles!.Enabled=_noteButton!.Enabled=EditingStudy;
            _noteButton.Text=CurrentNode.NoteText.Length>0?"Edit note":"Note";
            var route=CurrentNode.Path().ToHashSet();
            foreach(var ancestor in route)if(ancestor!=CurrentNode && ancestor.Folded){
                ancestor.Folded=false;_treeLayoutDirty=true;
            }
            Color Background(StudyNode n)=>route.Contains(n)?Color.FromArgb(36,58,60):n.IsMain?Surface:Color.FromArgb(37,39,52);
            if(!_treeLayoutDirty && _visibleStudyRows.TryGetValue(CurrentNode,out var current)){
                _highlighted.SymmetricExceptWith(route);
                foreach(var n in _highlighted)
                    if(_visibleStudyRows.TryGetValue(n,out var item))item.DefaultCellStyle.BackColor=Background(n);
                _highlighted=route;
                _movesGrid.CurrentCell=current.Cells[1];current.Selected=true;
                return;
            }
            _visibleStudyRows.Clear();_highlighted=route;
            _movesGrid.CurrentCell=null;
            _movesGrid.Rows.Clear();
            _movesGrid.Columns[0].Width=Dpi.Scale(this,90);
            _movesGrid.Columns[1].FillWeight=40;
            _movesGrid.Columns[2].FillWeight=60;
            // The main move is followed by indented alternatives, then its
            // continuation. Do not rely on row index for move navigation.
            var pending=new Stack<(StudyNode node,int level,bool first)>();
            pending.Push((_study.Root,0,false));
            int active=-1;
            while(pending.TryPop(out var item)){
                var (n,level,first)=item;
                var t=ChessNotation.Turn(n.Parent?.Entry.Fen??n.Entry.Fen,1);
                string label=n.Parent==null?"Start":t.Number+(t.White?".":"...");
                var analysis=n.Analysis;
                string detail=n.NoteText;
                if(analysis!=null)detail=FormatCompactAnalysisEval(analysis)+" "+FormatCompactAnalysisClass(analysis.Classification)+"  "+detail;
                if(n.Parent==null)detail=(detail.Length>0?detail+"   ":"")+(_study.Result=="*"?"Study":"Result "+_study.Result);
                var marker=n.Folded?"\u25b8 ":n.Children.Count>0?"\u25be ":"";
                int i=_movesGrid.Rows.Add(marker+(first?"\u251c ":"")+label,n.San,detail);
                var row=_movesGrid.Rows[i];row.Tag=n;
                _visibleStudyRows[n]=row;
                row.Cells[0].Style.Padding=new Padding(3+Math.Min(level,5)*4,0,0,0);
                row.Cells[1].Style.Padding=new Padding(3+Math.Min(level,7)*Dpi.Scale(this,12),0,0,0);
                row.Cells[0].Style.ForeColor=level==0?Mint:Color.FromArgb(188,166,255);
                row.Cells[1].Style.ForeColor=level==0?Ink:Color.FromArgb(196,210,229);
                row.Cells[2].Style.ForeColor=Color.FromArgb(166,187,209);
                row.DefaultCellStyle.BackColor=route.Contains(n)?Color.FromArgb(36,58,60):level==0?Surface:Color.FromArgb(37,39,52);
                foreach(DataGridViewCell c in row.Cells)c.ToolTipText=n.Label+"  "+detail;
                if(n==CurrentNode)active=i;
                if(n.Children.Count>0)row.Cells[0].ToolTipText=n.Folded?"Expand replies":"Collapse replies";
                if(n.Children.Count>0&&!n.Folded)pending.Push((n.Children[0],level,false));
                if(!first && n.Parent is {} parent)
                    for(int j=parent.Children.Count-1;j>=1;j--)pending.Push((parent.Children[j],level+1,true));
            }
            if(active>=0){
                _movesGrid.CurrentCell=_movesGrid.Rows[active].Cells[1];
                _movesGrid.Rows[active].Selected=true;
            }
            _treeLayoutDirty=false;
        }finally{_suppressGridSelection=false;}
    }
    private void SelectTreeRow(int row){
        if(_suppressGridSelection||row<0||row>=_movesGrid.Rows.Count)return;
        if(_movesGrid.Rows[row].Tag is StudyNode n && n!=CurrentNode)SelectNode(n);
    }
}
