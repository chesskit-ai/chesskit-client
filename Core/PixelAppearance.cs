using System.Drawing.Drawing2D;

namespace ChessKit;

public enum PixelShape { Square, Circle, Diamond }
public enum PixelCorner { TopLeft, TopRight, BottomLeft, BottomRight }

internal readonly record struct PixelAppearance(PixelShape Shape, PixelCorner Corner, int Size, int Inset, int Opacity, RankColors Colors)
{
    internal static readonly PixelAppearance Default = new(PixelShape.Square,PixelCorner.BottomRight,3,3,80,
        new(0x183C30,0x1D2B4F,0x4D1E31,0x48360F,0x361E4C,0x143848));

    internal PixelAppearance Normalize() => new(
        Enum.IsDefined(Shape) ? Shape : Default.Shape, Enum.IsDefined(Corner) ? Corner : Default.Corner,
        Math.Clamp(Size,3,16),Math.Clamp(Inset,0,18),Math.Clamp(Opacity,10,100),Colors);

    internal static PixelAppearance Read(AppSettings s) => new PixelAppearance(s.PixelShape,s.PixelCorner,
        s.PixelSize,s.PixelInset,s.PixelOpacity,RankColors.Decode(s.PixelRankColors) ?? Default.Colors).Normalize();

    internal void Write(AppSettings s)
    {
        s.PixelShape=Shape;
        s.PixelCorner=Corner;
        s.PixelSize=Size;
        s.PixelInset=Inset;
        s.PixelOpacity=Opacity;
        s.PixelRankColors=Colors.Encode();
    }

    internal void Draw(Graphics g, Rectangle board, IReadOnlyList<MoveArrow> moves, bool overlay)
    {
        if (board.Width<80 || board.Height<80 || moves.Count==0) return;
        var state=g.Save();
        try
        {
            g.SetClip(board,CombineMode.Intersect);
            // Whole pixels on the keyed window. A partly blended edge would turn pink.
            g.SmoothingMode=SmoothingMode.None;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            // Cell 64 is a sentinel for invalid coordinates.
            var counts=new int[65];
            var slots=new int[64];
            foreach (var move in moves)
            {
                counts[Cell(move.FromFile,move.FromRank,move.IsFlipped)]++;
                counts[Cell(move.ToFile,move.ToRank,move.IsFlipped)]++;
            }
            foreach (var move in moves.OrderBy(m=>m.Strength))
            {
                Color ink=RankColors.Ink(Colors[move.Strength],overlay);
                using var brush=new SolidBrush(overlay ? ink : Color.FromArgb((Opacity*255+50)/100,ink));
                Mark(g,board,Cell(move.FromFile,move.FromRank,move.IsFlipped),brush,true,counts,slots);
                Mark(g,board,Cell(move.ToFile,move.ToRank,move.IsFlipped),brush,false,counts,slots);
            }
        }
        finally { g.Restore(state); }
    }

    private static int Cell(int file,int rank,bool flipped) =>
        (uint)file>7 || (uint)rank>7 ? 64 : flipped ? rank*8+7-file : (7-rank)*8+file;

    private void Mark(Graphics g,Rectangle board,int cell,Brush ink,bool source,int[] counts,int[] slots)
    {
        if (cell>=64 || slots[cell]>=BuildLimits.MaxLines) return;
        int col=cell%8, row=cell/8, slot=slots[cell]++;
        int X(int n) => board.Left+(int)Math.Round(n*board.Width/8d);
        int Y(int n) => board.Top+(int)Math.Round(n*board.Height/8d);
        int width=X(col+1)-X(col),height=Y(row+1)-Y(row);
        int cols=counts[cell]>1 ? 2 : 1, rows=(Math.Min(counts[cell],6)+1)/2;
        // Reserve room only for marks actually sharing this square. Reduce the
        // inset before shrinking the marks on small or non-integer grids.
        int gap=height<11 ? 0 : 1;
        int size=Math.Min(Size,Math.Min((width+gap)/cols,(height+gap)/rows)-gap);
        int dx=Math.Min(Inset,Math.Min((width-size)/2,width-cols*size-(cols-1)*gap))+slot%2*(size+gap);
        int dy=Math.Min(Inset,Math.Min((height-size)/2,height-rows*size-(rows-1)*gap))+slot/2*(size+gap);
        int x=Corner is PixelCorner.TopLeft or PixelCorner.BottomLeft ? X(col)+dx : X(col+1)-size-dx;
        int y=Corner is PixelCorner.TopLeft or PixelCorner.TopRight ? Y(row)+dy : Y(row+1)-size-dy;
        int stroke=Math.Max(1,size/4);
        // Keep the destination hollow without erasing any of the board.
        for(int i=0;i<size;i++)
        {
            float d=Math.Abs(2*i+1-size)/(float)size;
            int edge=Shape switch
            {
                PixelShape.Circle => (int)Math.Round(size*(1-Math.Sqrt(1-d*d))/2),
                PixelShape.Diamond => (int)Math.Round(size*d/2,MidpointRounding.AwayFromZero),
                _ => 0
            };
            edge=Math.Min(edge,(size-1)/2);
            int span=size-2*edge;
            if(source || i<stroke || i>=size-stroke || span<=2*stroke)
                g.FillRectangle(ink,x+edge,y+i,span,1);
            else
            {
                g.FillRectangle(ink,x+edge,y+i,stroke,1);
                g.FillRectangle(ink,x+size-edge-stroke,y+i,stroke,1);
            }
        }
    }
}
