using Chess;
using System.Drawing.Drawing2D;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    internal sealed partial class LocalMatch
    {
        // Child control, not a desktop window: coordinates, DPI and lifetime
        // follow the match even when it moves between monitors.
        private sealed class PromotionStack : Control
        {
            private readonly LocalMatch match;
            private readonly Position destination;
            private readonly string[] tokens;
            private readonly bool white;
            private bool reversed;
            private int hot=-1, pressed=-1;

            internal PromotionStack(LocalMatch owner,Move[] choices)
            {
                match=owner;
                destination=choices[0].NewPosition;
                tokens=choices.Select(ToUciMove).OrderBy(t=>"qnrb".IndexOf(t[^1])).ToArray();
                white=match.WhiteTurn;
                DoubleBuffered=ResizeRedraw=true;
                SetStyle(ControlStyles.SupportsTransparentBackColor,true);
                BackColor=Color.Transparent;
                TabStop=true;
                AccessibleName="Promote pawn";
                AccessibleDescription="Queen Q, knight N, rook R, bishop B. Escape cancels.";
                Cursor=Cursors.Hand;
            }

            internal void AnchorToSquare()
            {
                var view=match.board;
                int cell=view.Width/8;
                if(cell<=0)return;
                var target=view.GetBoardSquareRect(destination,cell);
                target.Offset(view.Left,view.Top);
                bool bottom=target.Y>view.Top+view.Height/2;
                int height=cell*tokens.Length;
                // Keep the clocks clear. When there is no exterior gutter,
                // put the queen on the drop square and open towards the centre.
                bool outside=bottom ? match.ClientSize.Height-view.Bottom>=height+match.S(56)
                    : view.Top>=height+match.S(56);
                match.top.Top=view.Top-match.S(52)-(outside&&!bottom?height:0);
                match.bottom.Top=view.Bottom+match.S(8)+(outside&&bottom?height:0);
                reversed=bottom!=outside;
                int y=outside ? (bottom?target.Bottom:target.Top-height)
                    : (bottom?target.Bottom-height:target.Top);
                Control host=outside?match:view;
                if(Parent!=host){Parent=host;BringToFront();}
                Bounds=new Rectangle(target.Left-(outside?0:view.Left),y-(outside?0:view.Top),cell,height);
                pressed=-1;
                Hover(PointToClient(MousePosition));
            }

            private int Hit(Point pt)
            {
                if(!ClientRectangle.Contains(pt)||Width<=0)return -1;
                var index=pt.Y/Width;
                return reversed?tokens.Length-index-1:index;
            }
            private void Hover(Point pt)
            {
                int next=Hit(pt);
                if(next!=hot){hot=next;Invalidate();}
            }
            protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);Hover(e.Location);}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=-1;Invalidate();}
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if(e.Button==MouseButtons.Right){match.ClearInput();return;}
                if(e.Button==MouseButtons.Left){pressed=Hit(e.Location);Invalidate();}
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                int index=pressed;
                pressed=-1;Invalidate();
                if(e.Button==MouseButtons.Left&&index>=0&&index==Hit(e.Location))Choose(index);
            }
            internal void Choose(int index)
            {
                if(match.promotion!=this || (uint)index>=tokens.Length)return;
                var token=tokens[index];
                match.ClearInput();
                if(!match.running||!match.Mine||match.paused||match.offering||match.WhiteTurn!=white)return;
                match.board.Focus();
                match.board.PracticePly(token);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                int cell=Width;
                for(int i=0;i<tokens.Length;i++)
                {
                    int y=(reversed?tokens.Length-1-i:i)*cell;
                    var box=new Rectangle(0,y,cell,cell);
                    bool active=i==hot;
                    int inset=Math.Max(2,cell/24);
                    var face=Rectangle.Inflate(box,-inset,-inset);
                    using var fill=new LinearGradientBrush(face,active?Color.FromArgb(255,230,167):Color.FromArgb(253,254,255),
                        active?Amber:Color.FromArgb(191,205,216),90);
                    g.FillEllipse(fill,face);
                    if(active){
                        using var outline=new Pen(Amber,Math.Max(1f,cell*.022f));
                        g.DrawEllipse(outline,Rectangle.Inflate(face,1,1));
                    }
                    char key=tokens[i][^1];
                    int pad=cell/(active && pressed!=i?13:9);
                    match.board.DrawPieceImage(g,white?char.ToUpperInvariant(key):key,Rectangle.Inflate(box,-pad,-pad),cache:false);
                }
            }
        }
    }
}
