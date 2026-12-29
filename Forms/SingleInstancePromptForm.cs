using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ChessKit;

public sealed class SingleInstancePromptForm : Form
{
    private static readonly Color Mint = Color.FromArgb(119, 246, 202);
    private const int BaseWidth = 624, BaseHeight = 260;
    private readonly AnalysisBoardForm.StudioButton primary, cancel, close;
    private readonly Font heading = new("Segoe UI", 30, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font status = new("Consolas", 14, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font body = new("Segoe UI", 16, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Bitmap? artwork;
    private Font? buttonFont;
    private const string Title = "ChessKit is already open";
    private const string Detail = "Switch to your existing session to continue.";

    public SingleInstancePromptForm()
    {
        Text = AccessibleName = Title;
        AccessibleDescription = Detail;
        DoubleBuffered = ResizeRedraw = TopMost = true;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowIcon = ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(5, 14, 17);
        using var stream = typeof(StartupStatusForm).Assembly.GetManifestResourceStream("ChessKit.StartupKnight");
        if (stream != null)
        {
            using var image = Image.FromStream(stream);
            artwork = new Bitmap(image);
        }
        primary = ActionButton("Switch to ChessKit", DialogResult.OK);
        cancel = ActionButton("Cancel", DialogResult.Cancel);
        close = ActionButton("", DialogResult.Cancel);
        close.AccessibleName = "Close";
        close.IconPaths = IconRenderer.Paths.Close;
        close.TabStop = false;
        Controls.AddRange([primary,cancel,close]);
        AcceptButton = primary;
        CancelButton = cancel;
        BorderlessFormDrag.Enable(this);
        FitScreen(Screen.FromPoint(Cursor.Position).WorkingArea, DeviceDpi);
    }

    private AnalysisBoardForm.StudioButton ActionButton(string caption, DialogResult result)
    {
        var b = new AnalysisBoardForm.StudioButton {
            Text = caption, DialogResult = result, FlatStyle = FlatStyle.Flat,
            BackColor = result == DialogResult.OK ? Mint : Color.FromArgb(28, 47, 49),
            ForeColor = result == DialogResult.OK ? BackColor : Color.FromArgb(225, 238, 236)
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    private void FitScreen(Rectangle work, int dpi)
    {
        float s = Math.Min(Math.Max(1f, dpi / 96f),
            Math.Min(work.Width / (float)BaseWidth, work.Height / (float)BaseHeight));
        if (s <= 0) return;
        int S(int v) => (int)Math.Round(v*s);
        SuspendLayout();
        // WinForms retains the previous Font when an equal value is assigned.
        if (buttonFont == null || Math.Abs(buttonFont.Size - 14*s) > .01f)
        {
            var previous = buttonFont;
            buttonFont = new Font("Segoe UI", 14*s, FontStyle.Bold, GraphicsUnit.Pixel);
            foreach (var b in new[]{primary,cancel,close}) { b.LayoutScale = s; b.Font = buttonFont; }
            previous?.Dispose();
        }
        ClientSize = new Size(S(BaseWidth), S(BaseHeight));
        Location = new Point(work.Left + (work.Width-Width)/2, work.Top + (work.Height-Height)/2);
        primary.SetBounds(S(34), S(185), S(190), S(42));
        cancel.SetBounds(S(234), S(185), S(102), S(42));
        close.SetBounds(S(576), S(16), S(31), S(31));
        ResumeLayout();
        Invalidate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitScreen(Screen.FromRectangle(e.SuggestedRectangle).WorkingArea,e.DeviceDpiNew);
    }

    internal void PaintBackdrop(Graphics g)
    {
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        if(artwork!=null)g.DrawImage(artwork,ClientRectangle);
        // Keep both gradient endpoints outside the painted area. A tiled
        // GDI+ gradient otherwise repeats its dark edge at fractional DPI.
        using var shade=new LinearGradientBrush(new Rectangle(-2,0,Width+4,Height),BackColor,Color.FromArgb(0,BackColor),0f);
        shade.Blend=new Blend { Positions=[0,.44f,.69f,1],Factors=[0,.51f,1,1] };
        g.FillRectangle(shade,ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g=e.Graphics;
        PaintBackdrop(g);
        g.ScaleTransform(ClientSize.Width/(float)BaseWidth,ClientSize.Height/(float)BaseHeight);
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var accent=new SolidBrush(Mint);
        using var soft=new SolidBrush(Color.FromArgb(197,218,217));
        using var edge=new Pen(Color.FromArgb(100,123,188,171));
        g.DrawRectangle(edge,.5f,.5f,BaseWidth-1,BaseHeight-1);
        g.FillEllipse(accent,35,43,8,8);
        g.DrawString("SESSION ACTIVE",status,accent,51,37);
        g.DrawString(Title,heading,Brushes.White,29,69);
        g.DrawString(Detail,body,soft,32,118);
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){
            artwork?.Dispose();
            heading.Dispose();status.Dispose();body.Dispose();buttonFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
