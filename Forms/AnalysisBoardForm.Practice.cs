using Chess;
using System.Drawing.Drawing2D;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private bool _boardLocked, _localBoard;
    private LocalMatch? _arena;
    private LocalMatch? _matchHost;
    private bool? _verdict;
    private StudioButton _windows=null!, _localTool = null!, _profileTool = null!;

    internal void SetVerdict(bool? result)
    {
        _verdict = result;
        Invalidate(_boardRect);
    }

    private void PaintVerdict(Graphics g, int cell, bool correct)
    {
        if (!TryGetLastMoveSquares(out _,out var to) || !to.HasValue) return;
        var square = GetBoardSquareRect(to.Value,cell);
        float d = cell * .35f;
        float x = square.Right-d-1, y = square.Top+1;
        using var fill = new SolidBrush(correct ? Color.FromArgb(0,125,83) : Color.FromArgb(189,41,61));
        using var pen = new Pen(Color.White, Math.Max(1f,d*.085f)){StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.FillEllipse(fill,x,y,d,d);
        g.DrawEllipse(pen,x,y,d,d);
        PointF P(float a,float b) => new(x+d*a,y+d*b);
        if (correct) g.DrawLines(pen, new PointF[]{P(.23f,.51f),P(.42f,.7f),P(.77f,.31f)});
        else { g.DrawLine(pen,P(.31f,.31f),P(.69f,.69f));g.DrawLine(pen,P(.31f,.69f),P(.69f,.31f)); }
    }

    private Form? _analysisPromotion;
    private void ChoosePromotion(Move[] choices)
    {
        if(_analysisPromotion is {IsDisposed:false}){_analysisPromotion.Activate();return;}
        var source=_board;
        var position=_board.ToFen();
        ResetDragState();
        Invalidate();
        int S(int n)=>Dpi.Scale(this,n);
        var dialog = _analysisPromotion = new Form {Text="Promote pawn", FormBorderStyle=FormBorderStyle.FixedDialog,
            StartPosition=FormStartPosition.CenterParent, MinimizeBox=false, MaximizeBox=false,
            AutoScaleMode=AutoScaleMode.None, ClientSize=new Size(S(376),S(85)),BackColor=Canvas};
        foreach(var move in choices)
        {
            var key = ToUciMove(move)[^1];
            var button = CreateButton(char.ToUpperInvariant(key).ToString(), (_,_)=>{
                dialog.Close();
                if(IsDisposed||!Visible||source!=_board||_matchRunning||_boardLocked||position!=_board.ToFen())return;
                _selectedMoves=[move];
                TryPerformMoveTo(move.NewPosition);
            });
            button.Bounds = new Rectangle(S(8+90*dialog.Controls.Count),S(8),S(86),S(68));
            button.Text = key switch {'q'=>"Queen",'b'=>"Bishop",'r'=>"Rook",_=>"Knight"};
            dialog.Controls.Add(button);
        }
        dialog.FormClosed+=(_,_)=>_analysisPromotion=null;
        dialog.Show(TopLevelControl??this);
    }

    private void InstallPracticeTools()
    {
        _windows=StudioVisual.Switcher(this,_studioTips);
        _localTool=(StudioButton)CreateButton("Play CPU",(_,_)=>{
            if (_matchRunning || _mirrorModeEnabled) {MessageBox.Show(this,"Stop the engine match or mirroring before playing.");return;}
            if (_arena is {IsDisposed:false} open)
            {
                if(open.WindowState==FormWindowState.Minimized) open.WindowState=FormWindowState.Normal;
                open.Activate();
                return;
            }
            var arena = _arena = new LocalMatch(this);
            arena.FormClosed+=(_,_)=>{
                _arena=null;
                if(IsDisposed || Disposing || arena.Export is not string pgn) return;
                ShowAnalysisBoard();
                LoadPgnText(pgn);
                JumpToHistory(_history.Count-1);
                if (arena.Review) _matchAnalyzeGameButton.PerformClick();
            };
            arena.StartPosition = FormStartPosition.Manual;
            var work=Screen.FromControl(this).WorkingArea;
            arena.Location=new Point(work.X+Math.Max(0,(work.Width-arena.Width)/2),work.Y+Math.Max(0,(work.Height-arena.Height)/2));
            arena.Show();
        });
        _localTool.IconPaths=PlayIcon;
        _localTool.WithCaption=true;
        _localTool.BackColor=Mint;
        _localTool.ForeColor=Canvas;
        _studioTips.SetToolTip(_localTool,"Play against a local engine");
        _profileTool=(StudioButton)CreateButton("Player profile",(_,_)=>{
            var form = new PlayerProfile(this);
            form.FormClosed+=(_,_)=>{
                if(IsDisposed||Disposing||form.Selected is not string game)return;
                ShowAnalysisBoard();
                LoadPgnText(game);
            };
            form.Show(this);
        });
        _profileTool.IconPaths=["M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2","M13 7a4 4 0 1 1-8 0a4 4 0 1 1 8 0","M18 8v6","M21 5v9"];
        _studioTips.SetToolTip(_profileTool,"Player profile and multi-game PGN import");
        Controls.AddRange([_localTool,_profileTool]);
    }
}
