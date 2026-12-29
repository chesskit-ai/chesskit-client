using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace ChessKit;

// Private to the process: no font installation or system smoothing changes.
internal static class ArenaType
{
    private static readonly PrivateFontCollection Collection = new();
    private static readonly byte[] Bytes;
    private static readonly FontFamily Family;
    static ArenaType()
    {
        using var font=typeof(ArenaType).Assembly.GetManifestResourceStream("ChessKit.Nunito")!;
        Bytes=GC.AllocateArray<byte>(checked((int)font.Length),pinned:true);
        font.ReadExactly(Bytes);
        try
        {
            Collection.AddMemoryFont(Marshal.UnsafeAddrOfPinnedArrayElement(Bytes,0),Bytes.Length);
            Family=Collection.Families[0];
        }
        catch(ArgumentException){Family=SystemFonts.MessageBoxFont!.FontFamily;}
    }

    private static Font Face(float size)=>new(Family,size,Family.IsStyleAvailable(FontStyle.Bold)?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    internal static int Measure(Graphics g,string value,float size)
    {
        using var font=Face(size);
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        return (int)Math.Ceiling(g.MeasureString(value,font).Width)+4;
    }

    internal static void Label(Graphics g,string value,RectangleF bounds,float size,Color ink,bool center=false)
    {
        if(bounds.Width<=1)return;
        using var font=Face(size);
        using var brush=new SolidBrush(ink);
        using var format=new StringFormat{LineAlignment=StringAlignment.Center,Alignment=center?StringAlignment.Center:StringAlignment.Near,
            FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter};
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        g.DrawString(value,font,brush,bounds,format);
    }
}

internal sealed class MatchLabel : Label
{
    public MatchLabel(){ DoubleBuffered=true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor??BackColor);
        ArenaType.Label(e.Graphics,Text,ClientRectangle,Font.SizeInPoints*DeviceDpi/72f,ForeColor);
    }
}

internal sealed class MatchSeat:Control
{
    private readonly record struct View(bool White,bool Mine,string Player,string Clock,bool Active,bool Low,int Count,int Fraction);
    private View current;
    private Rectangle cancel;
    private bool hot;
    internal event Action? Cancel;
    private int S(int n)=>Dpi.Scale(this,n);
    internal MatchSeat()
    {
        DoubleBuffered=true;
        ResizeRedraw=true;
        TabStop=false;
        AccessibleRole=AccessibleRole.Grouping;
    }
    internal void UpdateSeat(bool white,bool mine,string player,string clock,bool active,bool low,int count,double fraction)
    {
        var next=new View(white,mine,player,clock,active,low,count,(int)Math.Round(fraction*100));
        if(current==next)return;
        current=next;
        if(count==0){cancel=Rectangle.Empty;Cursor=Cursors.Default;hot=false;}
        TabStop=count>0;
        AccessibleName=$"{(white?"White":"Black")}, {player}, {clock}"+(count==0?"":$", cancel {count} premoves");
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool on=cancel.Contains(e.Location);
        if(hot!=on){hot=on;Cursor=on?Cursors.Hand:Cursors.Default;Invalidate();}
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e){hot=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseClick(MouseEventArgs e)
    {
        if(e.Button==MouseButtons.Left&&cancel.Contains(e.Location))Cancel?.Invoke();
        base.OnMouseClick(e);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(current.Count>0 && e.KeyCode is Keys.Enter or Keys.Space){Cancel?.Invoke();e.Handled=true;}
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if(Width<S(200)||Height<S(24))return;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor??BackColor);
        var v=current;
        Color rgb(int r,int green,int b)=>Color.FromArgb(r,green,b);
        Color ink=rgb(243,246,251),black=rgb(13,16,22);
        var accent=v.Mine?rgb(108,235,199):rgb(255,195,112);
        int h=Height,w=Width,cy=h/2;
        void Fill(Rectangle r,Color color,int radius,Color? line=null)
        {
            using var shape=new GraphicsPath();
            int d=2*S(radius);
            shape.AddArc(r.Left,r.Top,d,d,180,90);shape.AddArc(r.Right-d,r.Top,d,d,270,90);
            shape.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);shape.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            shape.CloseFigure();
            using var brush=new SolidBrush(color);
            g.FillPath(brush,shape);
            if(line.HasValue){using var border=new Pen(line.Value);g.DrawPath(border,shape);}
        }
        Fill(new Rectangle(1,1,w-2,h-2),v.Active?(v.Mine?rgb(25,49,49):rgb(50,41,33)):rgb(29,34,43),8,
            v.Active?Color.FromArgb(110,accent):rgb(49,56,68));
        bool compact=w<S(520);
        var badge=new Rectangle(S(10),cy-S(13),S(compact?67:82),S(26));
        Fill(badge,v.White?ink:black,6,v.White?null:rgb(88,100,119));
        var glyph=v.White?black:ink;
        using(var fill=new SolidBrush(glyph))g.FillEllipse(fill,badge.X+S(9),cy-S(4),S(8),S(8));
        ArenaType.Label(g,v.White?"WHITE":"BLACK",Rectangle.FromLTRB(badge.X+S(17),badge.Top,badge.Right-S(2),badge.Bottom),
            S(compact?11:12),glyph,true);
        var time=new Rectangle(w-S(compact?115:139),S(4),S(compact?110:134),h-S(8));
        var clockColor=v.Low?rgb(255,137,142):accent;
        Fill(time,v.Low?rgb(78,31,42):v.Active?accent:rgb(40,47,59),6);
        Color digits=v.Low?rgb(255,178,180):v.Active?black:ink;
        if(!compact)IconRenderer.Draw(g,IconRenderer.Paths.Clock,new Rectangle(time.Left+S(11),cy-S(8),S(16),S(16)),digits);
        var face=Rectangle.FromLTRB(time.Left+S(compact?1:24),time.Top,time.Right-S(1),time.Bottom);
        ArenaType.Label(g,v.Clock??"",face,S(v.Clock?.Length>5?21:24),digits,true);
        if(v.Fraction<100)
        {
            using var line=new Pen(clockColor,Math.Max(1f,DeviceDpi/65f)){StartCap=LineCap.Round,EndCap=LineCap.Round};
            g.DrawLine(line,time.Left+S(7),h-S(3),time.Left+S(7)+(time.Width-S(14))*v.Fraction/100f,h-S(3));
        }
        int end=time.Left-S(8);
        if(v.Count>0)
        {
            cancel=new Rectangle(end-S(compact?93:122),cy-S(14),S(compact?93:122),S(28));
            Fill(cancel,hot||Focused?rgb(95,71,162):rgb(62,49,103),6,rgb(144,121,209));
            var text=compact?$"{v.Count} queued":$"{v.Count} premove"+(v.Count==1?"":"s");
            ArenaType.Label(g,text,Rectangle.FromLTRB(cancel.X,cancel.Y,cancel.Right-S(21),cancel.Bottom),S(13),ink,true);
            using var pen=new Pen(ink,S(2)){StartCap=LineCap.Round,EndCap=LineCap.Round};
            int x=cancel.Right-S(14),r=S(4);
            g.DrawLine(pen,x-r,cy-r,x+r,cy+r);g.DrawLine(pen,x-r,cy+r,x+r,cy-r);
            end=cancel.Left-S(6);
        }
        else if(v.Active && !compact)
        {
            ArenaType.Label(g,v.Mine?"YOUR TURN":"THINKING",new Rectangle(end-S(95),0,S(95),h),S(12),accent,true);
            end-=S(95);
        }
        ArenaType.Label(g,v.Player??"",Rectangle.FromLTRB(badge.Right+S(10),0,end,h),S(compact?16:18),ink);
    }
}
