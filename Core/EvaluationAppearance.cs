using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;

namespace ChessKit;

public enum EvalTheme { Classic, Ocean, Forest }

internal readonly record struct EvaluationAppearance(int Size, int Opacity, bool ShowScore, EvalTheme Theme)
{
    internal static readonly EvaluationAppearance Default = new(100,96,false,EvalTheme.Classic);
    internal EvaluationAppearance Normalize() => new(Math.Clamp(Size,60,180),Math.Clamp(Opacity,10,100),
        ShowScore, Enum.IsDefined(Theme) ? Theme : EvalTheme.Classic);
    internal static EvaluationAppearance Read(AppSettings s) =>
        new EvaluationAppearance(s.EvalSize,s.EvalOpacity,s.EvalShowScore,s.EvalColors).Normalize();

    internal void Write(AppSettings s)
    {
        s.EvalSize=Size;
        s.EvalOpacity=Opacity;
        s.EvalShowScore=ShowScore;
        s.EvalColors=Theme;
    }

    internal int Width(bool inline=false) => ShowScore ? 36+Size/5 : (int)Math.Round((inline?12:18)*Size/100d);

    internal (Color Light,Color Dark) Colors => Theme switch
    {
        EvalTheme.Ocean => (Color.FromArgb(179,224,255),Color.FromArgb(16,35,67)),
        EvalTheme.Forest => (Color.FromArgb(169,240,201),Color.FromArgb(14,48,41)),
        _ => (Color.FromArgb(233,236,240),Color.FromArgb(22,25,30))
    };

    internal static string ScoreText(double score,bool mate,int mateIn) => mate
        ? (mateIn<0 ? "-M" : mateIn>0 ? "+M" : "M")+Math.Abs((long)mateIn)
        : Math.Round(score,2).ToString("+0.00;-0.00;0.00",CultureInfo.InvariantCulture);

    // Independent of the easing animation: the label reports only a real value.
    internal Rectangle Draw(Graphics g,Rectangle bounds,float dpi,double whiteFraction,bool flipped,
        double score,bool mate,int mateIn,bool hasScore=true)
    {
        if (bounds.Width<4 || bounds.Height<12) return Rectangle.Empty;
        var state=g.Save();
        try
        {
            g.SetClip(bounds,CombineMode.Intersect);
            g.SmoothingMode=SmoothingMode.None;
            g.PixelOffsetMode=PixelOffsetMode.Default;
            (var light,var dark)=Colors;
            int edge=Math.Max(1,(int)Math.Round(dpi));
            var rail=Rectangle.Inflate(bounds,-edge,-edge);
            if(rail.Width<2 || rail.Height<2) return Rectangle.Empty;
            int white=(int)Math.Round(rail.Height*Math.Clamp(whiteFraction,0,1));
            int split=rail.Top+(flipped ? white : rail.Height-white);
            int alpha=(Opacity*255+50)/100;
            using var brush=new SolidBrush(Color.FromArgb(alpha,69,76,88));
            // Paint non-overlapping strips, so reducing alpha fades the whole rail evenly.
            g.FillRectangle(brush,bounds.Left,bounds.Top,bounds.Width,edge);
            g.FillRectangle(brush,bounds.Left,rail.Bottom,bounds.Width,edge);
            g.FillRectangle(brush,bounds.Left,rail.Top,edge,rail.Height);
            g.FillRectangle(brush,rail.Right,rail.Top,edge,rail.Height);
            brush.Color=Color.FromArgb(alpha,flipped ? light : dark);
            g.FillRectangle(brush,rail.Left,rail.Top,rail.Width,split-rail.Top);
            brush.Color=Color.FromArgb(alpha,flipped ? dark : light);
            g.FillRectangle(brush,rail.Left,split,rail.Width,rail.Bottom-split);
            int mid=rail.Top+rail.Height/2;
            brush.Color=Color.FromArgb(alpha,127,140,151);
            g.FillRectangle(brush,rail.Left,mid,rail.Width,edge);
            if (!ShowScore || !hasScore) return Rectangle.Empty;

            // Anchor on the leading side. During a reversal the animated fill can
            // still be the opposite color, so sample its geometry, not the score.
            bool bottom=(mate ? mateIn>=0 : Math.Round(score,2)>=0) != flipped;
            int h=Math.Min(rail.Height, (int)Math.Round((17+Size*.06)*dpi));
            var label=new Rectangle(rail.X,bottom ? rail.Bottom-h : rail.Top,rail.Width,h);
            bool onLight=(label.Top+label.Height/2>=split)!=flipped;
            brush.Color=onLight ? light : dark;
            g.FillRectangle(brush,label);
            brush.Color=onLight ? Color.FromArgb(9,15,20) : Color.White;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            string text=ScoreText(score,mate,mateIn);
            using var format=new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
                FormatFlags=StringFormatFlags.NoWrap | StringFormatFlags.NoClip
            };
            float px=Math.Min(h*.69f,(10+Size*.04f)*dpi);
            using var font=new Font("Segoe UI Semibold",Math.Max(1,px),GraphicsUnit.Pixel);
            var extent=g.MeasureString(text,font,PointF.Empty,format);
            float fit=Math.Min((label.Width-4*dpi)/extent.Width,(label.Height-2*dpi)/extent.Height);
            using var smaller=fit<1 ? new Font(font.FontFamily,Math.Max(1,px*fit),GraphicsUnit.Pixel) : null;
            g.DrawString(text,smaller ?? font,brush,label,format);
            return label;
        }
        finally { g.Restore(state); }
    }
}
