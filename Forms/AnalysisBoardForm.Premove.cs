using Chess;
using System.Drawing.Drawing2D;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    // Match input is already UCI. Ask the rules library only for this piece,
    // preserving SAN disambiguation, castling rights, checks and promotions.
    private Move? LocalMove(string token)
    {
        if (token.Length is not (4 or 5) || token[0] is < 'a' or > 'h' || token[1] is < '1' or > '8')return null;
        var from=new Position((short)(token[0]-'a'),(short)(token[1]-'1'));
        if (_board[from]?.Color!=_board.Turn)return null;
        return _board.Moves(from,false,true).FirstOrDefault(m=>ToUciMove(m)==token);
    }

    internal sealed partial class LocalMatch
    {
        private sealed record Plan(Position From,Position To,char Piece,string Uci);
        private readonly List<Plan> queue=[];
        private string QueueStatus => queue.Count<=3
            ? "Queued   /   "+string.Join("  ",queue.Select(p=>p.Uci))
            : $"{queue.Count} queued   /   Next: {queue[0].Uci}";
        private Position? picked;
        private Point down, pointer;
        private bool held,dragging,deselect,placing;
        internal bool Lifting(Position square)=>held&&!placing&&picked==square&&CanQueue;
        private PromotionStack? promotion;
        private bool warned;
        private static AppSettings Pref => PlayAudio.Options;
        private static int Capacity => Pref.PremoveMode switch {1=>1,2=>Math.Clamp(Pref.PremoveCount,2,8),_=>0};
        private bool CanQueue=>running&&!paused&&!Mine&&!offering&&Capacity>0;
        private void OptionsChanged()
        {
            if (queue.Count>Capacity || queue.Any(q=>q.Uci.Length==5 && q.Uci[^1]!=PromotionType))
                ClearQueue();
            if(Capacity==0) ClearPick();
            Display();board.Invalidate();
        }

        private void ClearPick()
        {
            picked=null;held=dragging=deselect=placing=false;
            board.Invalidate();
        }
        private void ClearInput()
        {
            ClearPick();
            board.ResetDragState();
            board.ResetRightAnnotationState();
            board.ClearManualBoardAnnotations();
            if (promotion!=null)
            {
                var picker=promotion;promotion=null;picker.Dispose();
                top.Top=board.Top-S(52);
                bottom.Top=board.Bottom+S(8);
                board._boardLocked=!running||paused||!Mine||offering;
                draw.Enabled=running&&Mine&&!paused&&!offering&&history.Count>=2;
            }
            board.Invalidate();
        }
        private void ClearQueue(bool sound=false)
        {
            bool had=queue.Count>0;
            queue.Clear();
            ClearPick();
            if(had&&sound)PlayAudio.InWindow(this,PlayCue.Cancel);
            if(had) {
                if(running)state.Text=Mine?"Your move":matchName+"   /   Thinking";
                Display();
            }
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if(promotion!=null)
            {
                if(keyData==Keys.Escape){ClearInput();return true;}
                int index=keyData switch { Keys.Q=>0, Keys.N=>1, Keys.R=>2, Keys.B=>3, _=>-1 };
                if(index>=0){promotion.Choose(index);return true;}
            }
            if(keyData==Keys.Escape && (queue.Count>0||picked!=null)){ClearQueue(true);return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }

        internal void Promote(Move[] choices)
        {
            if(promotion!=null||!running||paused||!Mine||offering)return;
            ClearInput();
            board._boardLocked=true;
            draw.Enabled=false;
            promotion=new PromotionStack(this,choices);
            promotion.AnchorToSquare();
            promotion.BringToFront();
            promotion.Focus();
            board.Invalidate();
        }

        internal void DrawPromotionShade(Graphics g)
        {
            if(promotion==null)return;
            using var dim=new SolidBrush(Color.FromArgb(153,8,13,20));
            g.FillRectangle(dim,board._boardRect);
        }

        private char PromotionType => "qrbn"[Math.Clamp(Pref.PremovePromotion,0,3)];
        // A reply arrived between mouse down and up. Transfer just the
        // selection, never a destination, to the normal legal move handler.
        private void ResumePick()
        {
            if(picked is not Position from)return;
            bool downNow=held, wasPlacing=placing, wasDragging=dragging, wasDeselect=deselect;
            ClearPick();
            if(board._board[from]?.Color!=board._board.Turn)return;
            board.SelectSquare(from);
            if(!downNow || board._selectedMoves.Length==0)return;
            board._mouseDownOnBoard=true;
            board._mouseDownWasSelectedSquare=wasDeselect;
            board._mouseDownLocation=down;
            if(wasPlacing)return;
            board._dragOriginSquare=from;
            board._dragPiece=board._board[from];
            board._dragLocation=pointer;
            board._isDraggingPiece=wasDragging;
            board.AnalysisBoardForm_MouseMove(board,new MouseEventArgs(MouseButtons.Left,1,pointer.X,pointer.Y,0));
        }
        private bool Own(char piece)=>piece!='\0' && char.IsUpper(piece)==white;
        // Project our previous intentions for picking only. The real board
        // never advances until the engine actually returns a legal reply.
        private char At(Position sq)
        {
            for(int i=queue.Count-1;i>=0;i--)
            {
                var q=queue[i];
                if(q.From==sq)return '\0';
                if(q.To==sq)return q.Uci.Length==5?(white?char.ToUpperInvariant(q.Uci[4]):q.Uci[4]):q.Piece;
                if(char.ToLowerInvariant(q.Piece)=='k' && Math.Abs(q.From.X-q.To.X)==2 && sq.Y==q.From.Y)
                {
                    if(sq.X==(q.To.X==6?7:0))return '\0';
                    if(sq.X==(q.To.X==6?5:3))return white?'R':'r';
                }
            }
            return board._board[sq]?.ToFenChar()??'\0';
        }

        internal bool BoardDown(MouseEventArgs e)
        {
            if(promotion!=null){ClearInput();return true;}
            if (e.Button==MouseButtons.Right && (queue.Count>0||picked!=null) && Pref.PremoveRightClick)
            {
                ClearQueue(true);return true;
            }
            if (!CanQueue || e.Button!=MouseButtons.Left)return false;
            if (board.TryResolveSquareFromPoint(e.Location) is not Position sq)return true;
            if(queue.Count>=Capacity) {state.Text="Queue full   /   Click the count to clear";return true;}
            held=true;dragging=false;down=pointer=e.Location;
            deselect=picked.HasValue && picked.Value==sq;
            // A friendly target can be taken on the imminent reply. Keep the
            // original source for click-click recaptures as well as dragging.
            placing=picked is Position origin && origin!=sq && Plausible(origin,sq);
            if(!placing && Own(At(sq)))picked=sq;
            board.Invalidate();
            return true;
        }
        internal bool BoardMove(MouseEventArgs e)
        {
            if(!held || picked==null)return false;
            var old=pointer;
            pointer=e.Location;
            if (Math.Abs(pointer.X-down.X)+Math.Abs(pointer.Y-down.Y)>S(5))dragging=true;
            board.RepaintDrag(old,pointer);
            return true;
        }
        internal bool BoardUp(MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left||!held)return false;
            held=false;
            bool drag=dragging;
            dragging=false;
            if(!CanQueue || board.TryResolveSquareFromPoint(e.Location) is not Position to ||
                picked is not Position from || (deselect&&!drag)) {ClearPick();return true;}
            if(from!=to)
            {
                if(!Enqueue(from,to))state.Text="Not queued   /   Choose another square";
                ClearPick();
            }
            board.Invalidate();
            return true;
        }

        private bool Plausible(Position from,Position to)
        {
            char piece=At(from);
            char dst=At(to);
            if(!Own(piece) || from==to || dst==(white?'K':'k'))return false;
            int x=Math.Abs(from.X-to.X),y=Math.Abs(from.Y-to.Y);
            int forward=(to.Y-from.Y)*(white?1:-1);
            // Reject impossible gestures, not speculative captures/checks.
            return char.ToLowerInvariant(piece) switch {
                'n'=>x*y==2, 'b'=>x==y, 'r'=>x==0||y==0, 'q'=>x==0||y==0||x==y,
                'k'=>Math.Max(x,y)==1 || y==0 && from.X==4 && from.Y==(white?0:7) &&
                     (x==2 || to.X is 0 or 7 && dst==(white?'R':'r')),
                'p'=>x<=1 && forward==1 || forward==2 && x==0 && from.Y==(white?1:6),
                _=>false
            };
        }

        private bool Enqueue(Position from,Position to)
        {
            if(!CanQueue || queue.Count>=Capacity)return false;
            char piece=At(from);
            if(char.ToLowerInvariant(piece)=='k' && from.X==4 && from.Y==(white?0:7)
                && from.Y==to.Y && to.X is 0 or 7 && At(to)==(white?'R':'r'))
                to=new Position((short)(to.X==0?2:6),from.Y);
            if(!Plausible(from,to))return false;
            string uci=PositionToSquare(from)+PositionToSquare(to);
            if(char.ToLowerInvariant(piece)=='p' && to.Y is 0 or 7)uci+=PromotionType;
            queue.Add(new(from,to,piece,uci));
            state.Text=QueueStatus;
            PlayAudio.InWindow(this,PlayCue.Queued);
            Display();
            return true;
        }

        private bool ExecuteNext()
        {
            if(!running||!Mine||paused||queue.Count==0)return false;
            var next=queue[0];
            var move=board.LocalMove(next.Uci);
            if(move==null || board._board[next.From]?.ToFenChar()!=next.Piece ||
                Pref.PremoveCapturesOnly && board._board[next.To]==null &&
                    !(char.ToLowerInvariant(next.Piece)=='p' && next.From.X!=next.To.X))
            {
                ClearQueue(true);
                if(running)state.Text="Premove cancelled   /   Your move";
                return false;
            }
            queue.RemoveAt(0);
            if(baseSeconds>0)
            {
                int cost=Math.Clamp(Pref.PremoveCost,0,2)*50;
                if(white)w-=cost;else b-=cost;
                if((white?w:b)<=0){Charge(white);return true;}
            }
            if(board.PracticePly(next.Uci))return true;
            ClearQueue(true);
            return false;
        }

        internal void DrawQueue(Graphics g,int cell)
        {
            if(!CanQueue || (picked==null&&queue.Count==0))return;
            Rectangle Box(Position p)=>board.GetBoardSquareRect(p,cell);
            using var shade=new SolidBrush(Color.FromArgb(95,99,66,235));
            using var ink=new SolidBrush(Color.FromArgb(72,40,154));
            using var pen=new Pen(Color.FromArgb(205,196,181,255),Math.Max(2,cell*.045f)){EndCap=LineCap.ArrowAnchor};
            if(Pref.PremoveMarks)
            {
                var painted=new HashSet<Position>();
                var steps=new Dictionary<Position,List<int>>();
                for(int i=0;i<queue.Count;i++)
                {
                    var plan=queue[i];
                    var src=Box(plan.From);var dst=Box(plan.To);
                    if(painted.Add(plan.From))g.FillRectangle(shade,src);
                    if(painted.Add(plan.To))g.FillRectangle(shade,dst);
                    if(!steps.TryGetValue(plan.To,out var ids))steps[plan.To]=ids=[];
                    ids.Add(i+1);
                    g.DrawLine(pen,src.X+cell/2,src.Y+cell/2,dst.X+cell/2,dst.Y+cell/2);
                }
                foreach(var (square,ids) in steps)
                {
                    var dst=Box(square);
                    int d=Math.Clamp(cell/3,S(16),S(24));
                    int columns=Math.Max(1,(cell-4)/d);
                    for(int i=0;i<ids.Count;i++)
                    {
                        var mark=new Rectangle(dst.Left+2+i%columns*d,dst.Top+2+i/columns*d,d,d);
                        g.FillEllipse(ink,mark);
                        ArenaType.Label(g,ids[i].ToString(),mark,d*.66f,Color.White,true);
                    }
                }
            }
            if(picked is Position from)
            {
                g.FillRectangle(shade,Box(from));
                if(Lifting(from)&&board._pieceImages.TryGetValue(At(from),out var image))
                {
                    int d=cell-2*Math.Max(2,cell/18);
                    g.DrawImageUnscaled(board.ScaledPiece(At(from),image,d),pointer.X-d/2,pointer.Y-d/2);
                }
            }
        }
    }
}
