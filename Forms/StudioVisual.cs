using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ChessKit;

// Each workspace has its own mark in the title bar and in the content.
internal static class StudioVisual
{
    internal static readonly Color Match=Color.FromArgb(255,191,102),Coach=Color.FromArgb(188,166,255),
        Review=Color.FromArgb(113,200,255),Board=Color.FromArgb(113,226,190),
        Profile=Color.FromArgb(101,221,222),Training=Color.FromArgb(255,156,135);
    internal static readonly string[] Grid=["M3 3h7v7H3z","M14 3h7v7h-7z","M3 14h7v7H3z","M14 14h7v7h-7z"];
    internal static readonly string[] User=["M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2","M16 7a4 4 0 1 1-8 0a4 4 0 1 1 8 0"];
    internal static readonly string[] Target=["M22 12a10 10 0 1 1-20 0a10 10 0 1 1 20 0","M18 12a6 6 0 1 1-12 0a6 6 0 1 1 12 0","M14 12a2 2 0 1 1-4 0a2 2 0 1 1 4 0"];

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    internal static void Mark(Graphics g,Rectangle bounds,Color color,string[] glyph)
    {
        if(bounds.Width<4)return;
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int d=bounds.Width;
        using var shape=new GraphicsPath();
        shape.AddRoundedRectangle(bounds,new SizeF(d*.22f,d*.22f));
        using var fill=new LinearGradientBrush(bounds,ControlPaint.Light(color,.12f),color,60f);
        g.FillPath(fill,shape);
        IconRenderer.Draw(g,glyph,Rectangle.Inflate(bounds,-d/5,-d/5),Color.FromArgb(13,20,28),d/36f);
        g.Restore(state);
    }

    internal static AnalysisBoardForm.StudioButton Switcher(Form form, ToolTip tips)
    {
        var button = new AnalysisBoardForm.StudioButton {
            IconPaths=IconRenderer.Paths.Layers, AccessibleName="Switch window",
            BackColor=Color.FromArgb(42,48,58), ForeColor=Color.WhiteSmoke
        };
        form.Controls.Add(button);
        tips.SetToolTip(button,"Switch window");
        var menu = new ContextMenuStrip { ShowImageMargin=false, ShowCheckMargin=true,
            BackColor=Color.FromArgb(28,33,42), ForeColor=Color.WhiteSmoke,
            Renderer=new ToolStripProfessionalRenderer(new WindowColors()) { RoundedEdges=false } };
        form.Disposed+=(_,_)=>menu.Dispose();
        button.ContextMenuStrip=menu;
        menu.Opening+=(_,e)=>{
            e.Cancel=false;
            while(menu.Items.Count>0)menu.Items[0].Dispose();
            foreach(var target in Application.OpenForms.Cast<Form>().Where(f=>!f.IsDisposed && f.IsHandleCreated &&
                !f.InvokeRequired && f.TopLevel && f.Visible && f is AnalysisBoardForm or GameAnalysisForm or GameCoachReportForm))
            {
                var (title,color)=target switch {
                    GameAnalysisForm=>("Game analysis",Review),
                    GameCoachReportForm=>("Coach report",Coach),
                    _=>("Studio",Board)
                };
                var item=new ToolStripMenuItem(title){Checked=target==form,ForeColor=color,Enabled=target.Enabled,
                    Padding=new Padding(8,7,18,7)};
                menu.Items.Add(item);
                item.Click+=(_,_)=>form.BeginInvoke((Action)(()=>{
                    if(target.IsDisposed || !target.Enabled || !target.Visible)return;
                    foreach(var child in target.OwnedForms.OfType<GameCoachReportForm>())
                        if(child.Visible)child.WindowState=FormWindowState.Minimized;
                    if(target.WindowState==FormWindowState.Minimized)target.WindowState=FormWindowState.Normal;
                    target.BringToFront();
                    target.Activate();
                }));
            }
        };
        button.Click+=(_,_)=>{
            if(!menu.Visible)menu.Show(button,new Point(0,button.Height+3));
        };
        return button;
    }

    private sealed class WindowColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground=>Color.FromArgb(28,33,42);
        public override Color MenuItemSelected=>Color.FromArgb(50,60,74);
        public override Color MenuItemBorder=>MenuItemSelected;
        public override Color MenuBorder=>MenuItemSelected;
        public override Color ImageMarginGradientBegin=>ToolStripDropDownBackground;
        public override Color ImageMarginGradientMiddle=>ToolStripDropDownBackground;
        public override Color ImageMarginGradientEnd=>ToolStripDropDownBackground;
        public override Color CheckBackground=>ToolStripDropDownBackground;
        public override Color CheckSelectedBackground=>MenuItemSelected;
    }

    internal static void Apply(Form form,Color color,string[] glyph)
    {
        using var bitmap=new Bitmap(40,40);
        using(var g=Graphics.FromImage(bitmap))Mark(g,new Rectangle(1,1,38,38),color,glyph);
        IntPtr handle=bitmap.GetHicon();
        Icon icon;
        try{icon=(Icon)Icon.FromHandle(handle).Clone();}
        finally{DestroyIcon(handle);}
        form.Icon=icon;
        form.ShowIcon=true;
        form.Disposed+=(_,_)=>icon.Dispose();
        void Style()
        {
            if(!form.TopLevel || form.FormBorderStyle==FormBorderStyle.None)return;
            int dark=1,accent=ColorTranslator.ToWin32(color);
            int caption=ColorTranslator.ToWin32(Color.FromArgb(19+color.R/22,22+color.G/22,27+color.B/22));
            DwmSetWindowAttribute(form.Handle,20,ref dark,4);
            DwmSetWindowAttribute(form.Handle,35,ref caption,4);
            DwmSetWindowAttribute(form.Handle,36,ref accent,4);
        }
        form.HandleCreated+=(_,_)=>Style();
        if(form.IsHandleCreated)Style();
    }
}

internal sealed class StudioScale : Control
{
    private int lo,hi=100,position;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Minimum {get=>lo;set{lo=value;hi=Math.Max(hi,lo);Value=position;Invalidate();}}
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum {get=>hi;set{hi=value;lo=Math.Min(lo,hi);Value=position;Invalidate();}}
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SmallChange {get;set;}=1;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int LargeChange {get;set;}=4;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Accent {get;set;}=StudioVisual.Board;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get=>position;
        set
        {
            int next=Math.Clamp(value,lo,hi);
            if(position==next)return;
            position=next;
            Invalidate();
            ValueChanged?.Invoke(this,EventArgs.Empty);
        }
    }
    internal event EventHandler? ValueChanged;
    public StudioScale()
    {
        Cursor=Cursors.Hand;
        AccessibleRole=AccessibleRole.Slider;
        DoubleBuffered=ResizeRedraw=TabStop=true;
        LostFocus+=(_,_)=>Invalidate();
        GotFocus+=(_,_)=>Invalidate();
    }
    private int Radius=>Math.Max(4,Height/5);
    private void Slide(int x)
    {
        double f=Math.Clamp((x-Radius)/(double)Math.Max(1,Width-2*Radius),0,1);
        Value=f>=1?hi:lo+(int)Math.Round(f*(hi-lo)/SmallChange)*SmallChange;
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if(e.Button!=MouseButtons.Left)return;
        Focus();Capture=true;Slide(e.X);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if(Capture&&e.Button==MouseButtons.Left)Slide(e.X);
    }
    protected override bool IsInputKey(Keys keys)=> keys is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End ||base.IsInputKey(keys);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int? next=e.KeyCode switch
        {
            Keys.Home=>lo,Keys.End=>hi,Keys.PageUp=>Value+LargeChange,Keys.PageDown=>Value-LargeChange,
            Keys.Left or Keys.Down=>Value-SmallChange,Keys.Up or Keys.Right=>Value+SmallChange,_=>null
        };
        if(next.HasValue){Value=next.Value;e.Handled=true;}
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int r=Radius,cy=Height/2,w=Math.Max(1,Width-2*r);
        float x=r+w*((Value-lo)/(float)Math.Max(1,hi-lo));
        Color color=Enabled?Accent:Color.FromArgb(96,105,117);
        using var track=new Pen(Color.FromArgb(62,71,84),Math.Max(3,r*.65f)){StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.DrawLine(track,r,cy,r+w,cy);
        track.Color=color;
        if(x>r)g.DrawLine(track,r,cy,x,cy);
        using var knob=new SolidBrush(color);
        g.FillEllipse(knob,x-r,cy-r,2*r,2*r);
        knob.Color=Focused?Color.White:BackColor;
        g.FillEllipse(knob,x-r*.48f,cy-r*.48f,r*.96f,r*.96f);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}
