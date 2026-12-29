using System.Drawing.Drawing2D;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private static readonly Color Canvas = Color.FromArgb(19, 21, 25);
    private static readonly Color Surface = Color.FromArgb(29, 32, 38);
    private static readonly Color Field = Color.FromArgb(43, 48, 57);
    private static readonly Color Mint = Color.FromArgb(113, 226, 190);
    private static readonly Color Ink = Color.FromArgb(236, 240, 244);
    private readonly ToolTip _studioTips = new() { ShowAlways = true, InitialDelay = 340 };
    private readonly Font _studioTitle = new("Segoe UI", 13f, FontStyle.Bold);
    private readonly Font _uiFont = new("Segoe UI Semibold", 9.5f);

    /*
    Lucide 0.468.0 paths, rendered by the application's IconRenderer.
    ISC License

    Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022 as part of Feather (MIT). All other copyright (c) for Lucide are held by Lucide Contributors 2022.

    Permission to use, copy, modify, and/or distribute this software for any
    purpose with or without fee is hereby granted, provided that the above
    copyright notice and this permission notice appear in all copies.

    THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
    WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
    MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
    ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
    WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
    ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
    OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
    */
    private void ConfigureStudio()
    {
        void Tool(Button b, string[] paths, string? tip = null, bool caption = false)
        {
            var control = (StudioButton)b;
            control.IconPaths = paths;
            control.WithCaption = caption;
            control.AccessibleName = tip ?? b.Text;
            _studioTips.SetToolTip(b, control.AccessibleName);
        }
        Tool(_resetButton, ["M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8", "M3 3v5h5"], "Reset position");
        Tool(_undoButton, ["M9 14 4 9l5-5", "M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5a5.5 5.5 0 0 1-5.5 5.5H11"]);
        Tool(_clipboardButton, ["M8 2h8v4H8z", "M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"]);
        Tool(_flipButton, IconRenderer.Paths.ArrowUpDown, "Flip board");
        Tool(_mirrorButton, ["m3 7 5 5-5 5V7", "m21 7-5 5 5 5V7", "M12 20v2", "M12 14v2", "M12 8v2", "M12 2v2"], "Mirror board");
        Tool(_bookToggleButton, ["M12 7v14", "M3 18a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h5a4 4 0 0 1 4 4 4 4 0 0 1 4-4h5a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1h-6a3 3 0 0 0-3 3 3 3 0 0 0-3-3z"], "Opening book");
        Tool(_matchAnalyzeGameButton, IconRenderer.Paths.BarChart, caption: true);
        Tool(_restoreSizeButton, ["M8 3H5a2 2 0 0 0-2 2v3", "M21 8V5a2 2 0 0 0-2-2h-3", "M3 16v3a2 2 0 0 0 2 2h3", "M16 21h3a2 2 0 0 0 2-2v-3"]);
        Tool(_coachToggle, IconRenderer.Paths.Coach, "Board coach", true);
        Tool(_moveReplayButton, PlayIcon, "Move replay", true);
        Tool(_jumpStartButton, ["m11 17-5-5 5-5", "m18 17-5-5 5-5"], "First position");
        Tool(_stepBackButton, ["m15 18-6-6 6-6"], "Previous move");
        Tool(_stepForwardButton, ["m9 18 6-6-6-6"], "Next move");
        Tool(_jumpEndButton, ["m6 17 5-5-5-5", "m13 17 5-5-5-5"], "Last position");
        foreach (var b in new[] { _matchTimeButton, _matchLengthButton, _matchWhiteEngineButton, _matchBlackEngineButton })
            ((StudioButton)b).Selector = true;
        foreach (var b in Controls.OfType<StudioButton>()) b.Font = _uiFont;
    }

    private void PaintStudio(Graphics g)
    {
        int S(int n) => Dpi.Scale(this, n);
        var badge = new Rectangle(_boardRect.Left, _resetButton.Top, _resetButton.Height, _resetButton.Height);
        StudioVisual.Mark(g,badge,Mint,StudioVisual.Grid);
        TextRenderer.DrawText(g, "Studio", _studioTitle, new Rectangle(badge.Right + S(6), badge.Y,
            _resetButton.Left - badge.Right - S(8), badge.Height), Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        using var rule = new Pen(Field);
        int x = _clipboardButton.Right + (_flipButton.Left - _clipboardButton.Right) / 2;
        g.DrawLine(rule, x, badge.Top + S(6), x, badge.Bottom - S(6));
        TextRenderer.DrawText(g, "FEN", _uiFont, new Rectangle(badge.Left, _fenTextBox.Top, S(40), _fenTextBox.Height),
            Color.FromArgb(155, 169, 184), TextFormatFlags.VerticalCenter);
    }

    internal sealed class StudioButton : Button
    {
        public string[]? IconPaths;
        public bool WithCaption;
        public bool Selector;
        public float? LayoutScale;
        public StudioButton(){DoubleBuffered=true;Cursor=Cursors.Hand;}
        private bool _hot;
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 2 || Height < 2) return;
            var g = e.Graphics;
            Rectangle rail = (Parent as AnalysisBoardForm)?._sidebarRect ?? Rectangle.Empty;
            if (Parent is SingleInstancePromptForm prompt)
            {
                var previous=g.Save();
                g.TranslateTransform(-Left,-Top);
                prompt.PaintBackdrop(g);
                g.Restore(previous);
            }
            else g.Clear(rail.Contains(Bounds) ? Surface : Parent?.BackColor ?? Canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int S(int n) => LayoutScale is float scale ? (int)Math.Round(n * scale) : Dpi.Scale(this, n);
            var bg = !Enabled ? Color.FromArgb(34, 38, 45) : !_hot ? BackColor :
                MouseButtons == MouseButtons.Left ? ControlPaint.Dark(BackColor, .10f) : ControlPaint.Light(BackColor, .12f);
            var ink = Enabled ? ForeColor : Color.FromArgb(126, 137, 151);
            var body = new Rectangle(0, 0, Width - 1, Height - 1);
            using var fill = new SolidBrush(bg);
            using var path = CreateRoundedRect(body, Math.Min(S(6), Math.Max(1, Height / 3)));
            g.FillPath(fill, path);
            if (Focused && ShowFocusCues)
            {
                using var ring = new Pen(Parent is SingleInstancePromptForm?Color.White:ink, Math.Max(1,S(1)));
                using var inset=CreateRoundedRect(Rectangle.Inflate(body,-2,-2),S(4));
                g.DrawPath(ring, inset);
            }
            int size = S(Selector ? 15 : 18);
            if (IconPaths != null || Selector)
            {
                int x = (Width - size) / 2;
                if (Selector)
                {
                    x = Width - size - S(8);
                    body.Width = x - S(2);
                }
                else if (WithCaption)
                {
                    int caption=Parent is LocalMatch ? ArenaType.Measure(g,Text,S(14)) : TextRenderer.MeasureText(Text,Font).Width;
                    int content = size + S(6) + caption;
                    x = Math.Max(S(3), (Width - content) / 2);
                    body.X = x + size + S(6);
                    body.Width = Width - body.X - x;
                }
                IconRenderer.Draw(g, IconPaths ?? IconRenderer.Paths.ChevronDown,
                    new Rectangle(x, (Height - size) / 2, size, size), ink, LayoutScale ?? DeviceDpi / 96f);
                if (!WithCaption && !Selector) return;
            }
            if (Parent is LocalMatch && !Text.Contains('\n'))
            {
                ArenaType.Label(g,Text,body,S(14),ink,true);
                return;
            }
            TextRenderer.DrawText(g, Text, Font, body, ink, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                (Text.Contains('\n') ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine));
        }
    }

}
