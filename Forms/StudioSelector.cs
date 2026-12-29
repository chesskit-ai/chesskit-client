using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ChessKit;

// Keep native combo navigation, accessibility and list selection, but give
// the face a single painter. Repainting over a themed white frame after
// WM_PAINT leaves fragments during focus and partial invalidation.
internal sealed class StudioSelector : ComboBox
{
    private bool _hot;
    private static readonly Color Accent = Color.FromArgb(113,226,190);
    private static readonly Color Rail = Color.FromArgb(29,32,38);

    internal StudioSelector()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        FlatStyle = FlatStyle.Flat;
        DrawMode = DrawMode.OwnerDrawFixed;
        IntegralHeight = false;
        ItemHeight = Dpi.Scale(this,24);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ItemHeight = Dpi.Scale(this,24);
    }

    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnDropDown(EventArgs e) { base.OnDropDown(e); Invalidate(); }
    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }

    private const TextFormatFlags TextFlags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
        TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.State.HasFlag(DrawItemState.ComboBoxEdit)) return;
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        using var fill = new SolidBrush(selected ? Color.FromArgb(38,79,69) : BackColor);
        e.Graphics.FillRectangle(fill, e.Bounds);
        if (e.Index < 0 || e.Index >= Items.Count) return;
        TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,
            Rectangle.Inflate(e.Bounds,-Dpi.Scale(this,8),0),selected ? Accent : ForeColor,TextFlags);
    }

    protected override void WndProc(ref Message m)
    {
        if (!IsHandleCreated || Width < 4 || Height < 4) { base.WndProc(ref m); return; }
        switch (m.Msg)
        {
            case 0x0014: // WM_ERASEBKGND
                m.Result = (IntPtr)1;
                return;
            case 0x000F: // WM_PAINT
                IntPtr dc = BeginPaint(m.HWnd,out var paint);
                try { if (dc != IntPtr.Zero) PaintFace(dc); }
                finally { EndPaint(m.HWnd,ref paint); }
                return;
            case 0x0317 or 0x0318 when m.WParam != IntPtr.Zero: // WM_PRINT / WM_PRINTCLIENT
                PaintFace(m.WParam);
                return;
            default:
                base.WndProc(ref m);
                break;
        }
    }

    private void PaintFace(IntPtr dc)
    {
        using var graphics = Graphics.FromHdc(dc);
        using var buffer = BufferedGraphicsManager.Current.Allocate(graphics,ClientRectangle);
        DrawFace(buffer.Graphics, ClientRectangle, DeviceDpi / 96f, DroppedDown, Focused);
        buffer.Render();
    }

    internal void DrawFace(Graphics g, Rectangle bounds, float scale, bool open, bool focused)
    {
        int S(int n) => (int)Math.Round(n * scale);
        Color outside = Parent is AnalysisBoardForm ? Rail : Parent?.BackColor ?? Rail;
        using var background = new SolidBrush(outside);
        g.FillRectangle(background,bounds);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float inset = Math.Max(1f,scale);
        var area = RectangleF.Inflate(bounds,-inset,-inset);
        if (area.Width <= 1 || area.Height <= 1) return;
        var radius = Math.Min(6f*scale, Math.Min(area.Width,area.Height)/2);
        using var face = new GraphicsPath();
        face.AddRoundedRectangle(area, new SizeF(radius,radius));
        using var fill = new SolidBrush(BackColor);
        using var edge = new Pen((open || focused) && Enabled ? Accent :
            _hot && Enabled ? Color.FromArgb(99,114,129) : Color.FromArgb(64,72,85),scale);
        g.FillPath(fill,face);
        g.DrawPath(edge,face);
        Color ink = Enabled ? ForeColor : Color.FromArgb(145,154,166);
        int size = S(15);
        var icon = new Rectangle(bounds.Right - size - S(5),bounds.Y+(bounds.Height-size)/2,size,size);
        IconRenderer.Draw(g,open ? IconRenderer.Paths.ChevronUp : IconRenderer.Paths.ChevronDown,
            icon,open ? Accent : ink,scale);
        var text = Rectangle.FromLTRB(bounds.X+S(8),bounds.Y,icon.Left-S(2),bounds.Bottom);
        if (Parent is AnalysisBoardForm.LocalMatch) ArenaType.Label(g,Text,text,S(14),ink);
        else if (text.Width > 0) TextRenderer.DrawText(g,Text,Font,text,ink,TextFlags);
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct PaintData
    {
        internal IntPtr Dc;
        internal int Erase;
        internal int Left, Top, Right, Bottom;
        internal int Restore, IncUpdate;
        internal fixed byte Reserved[32];
    }

    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd,out PaintData paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd,ref PaintData paint);
}
