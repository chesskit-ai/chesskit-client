using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace ChessKit
{
    public sealed class EvalBarForm : Form
    {
        private static readonly Color TransparentBackColor = Color.FromArgb(255, 1, 2, 3);
        private readonly object _lock = new();
        private Rectangle _barRect;
        private Rectangle _lastBoardRect = Rectangle.Empty;
        private double _evaluation = 0.0;
        private bool _isMate = false;
        private int _mateIn = 0;
        private bool _enabled = false;
        private bool _shouldBeVisible = false;
        private EvalDisplayMode _displayMode = EvalDisplayMode.Bar;
        private bool _boardFlipped = false;
        private readonly WinFormsTimer _updateTimer;
        private Control? _toolbar;

        private double _displayedEvaluation = 0.0;
        private double _targetEvaluation = 0.0;
        private readonly EvaluationSurface _surface = new();
        private EvaluationAppearance _appearance = EvaluationAppearance.Default;
        private bool _fallback;
        private bool _dirty = true;

        internal void SetAppearance(EvaluationAppearance value)
        {
            if (InvokeRequired) { BeginInvoke(() => SetAppearance(value)); return; }
            _appearance=value.Normalize();
            if (!_lastBoardRect.IsEmpty) UpdatePosition(_lastBoardRect);
            RefreshSurface();
        }

        private void RefreshSurface()
        {
            _dirty=true;
            if (_fallback) Invalidate();
        }

        public EvalBarForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            ShowIcon = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = Dpi.Scale(this, new Size(18, 400));
            BackColor = TransparentBackColor;
            DoubleBuffered = true;

            _updateTimer = new WinFormsTimer { Interval = 16 };
            _updateTimer.Tick += (s, e) =>
            {
                bool shouldShow = _shouldBeVisible && _enabled;

                if (shouldShow && !Visible)
                {
                    Show();
                    TopMost = true;
                    RefreshSurface();
                }
                else if (!shouldShow && Visible)
                {
                    Hide();
                }

                if (Visible && _displayMode == EvalDisplayMode.Bar && _displayedEvaluation != _targetEvaluation)
                {
                    AnimateEvaluation();
                    RefreshSurface();
                }
                if (Visible && _dirty && !_fallback)
                {
                    _dirty=false;
                    if (!_surface.Present(Handle,Bounds,PaintEvaluation))
                    {
                        _fallback=true;
                        SetLayeredWindowAttributes(Handle,(uint)ColorTranslator.ToWin32(TransparentBackColor),255,LWA_COLORKEY|LWA_ALPHA);
                        Invalidate();
                    }
                }
            };
            _updateTimer.Start();

            // Hide the eval bar from screen capture (stream-safety + no vision
            // feedback); re-applied per-HWND. See CaptureExclusion.
            CaptureExclusion.Register(this);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            int ex = (int)GetWindowLong(Handle, GWL_EXSTYLE);
            ex |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetWindowLong(Handle, GWL_EXSTYLE, (IntPtr)ex);
            _fallback=false;
            _dirty=true;
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            // Re-lay-out the bar/notch bounds against the last anchored board rect
            // so dragging the overlay between mixed-DPI monitors rescales the bar
            // width, notch size, and inset margins. Then repaint for the new DPI.
            if (!_lastBoardRect.IsEmpty)
                UpdatePosition(_lastBoardRect);
            RefreshSurface();
        }

        private void AnimateEvaluation()
        {
            if (Math.Abs(_displayedEvaluation - _targetEvaluation) > 0.01)
            {
                double diff = _targetEvaluation - _displayedEvaluation;
                _displayedEvaluation += diff * 0.18;
            }
            else
            {
                _displayedEvaluation = _targetEvaluation;
            }
        }

        public void SetEnabled(bool enabled)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetEnabled(enabled)));
                return;
            }

            lock (_lock)
            {
                _enabled = enabled;
                if (!enabled)
                {
                    _shouldBeVisible = false;
                }
            }
        }

        public void SetBoardVisible(bool visible)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetBoardVisible(visible)));
                return;
            }

            lock (_lock)
            {
                _shouldBeVisible = visible;
            }

            // Hide inline instead of waiting for the reconcile timer's next
            // tick: on a minimize the bar must vanish with the window, and
            // the extra ~16ms was visible as a lingering sliver.
            if (!visible && Visible)
            {
                try { Hide(); } catch { }
            }
        }

        /// <summary>Mirror the displayed board's orientation: when flipped (viewing from
        /// Black), Black sits at the bottom of the bar and fills upward for its advantage.</summary>
        public void SetBoardFlipped(bool flipped)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetBoardFlipped(flipped)));
                return;
            }

            if (_boardFlipped == flipped)
                return;
            _boardFlipped = flipped;
            RefreshSurface();
        }

        public void SetDisplayMode(EvalDisplayMode mode)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetDisplayMode(mode)));
                return;
            }

            lock (_lock)
            {
                _displayMode = mode;
            }

            if (!_lastBoardRect.IsEmpty)
                UpdatePosition(_lastBoardRect);
            RefreshSurface();
        }

        internal void TrackToolbar(Control? toolbar)
        {
            if (_toolbar != null)
            {
                _toolbar.LocationChanged -= ReanchorNotch;
                _toolbar.SizeChanged -= ReanchorNotch;
                _toolbar.VisibleChanged -= ReanchorNotch;
            }
            _toolbar = toolbar;
            if (toolbar == null) return;
            toolbar.LocationChanged += ReanchorNotch;
            toolbar.SizeChanged += ReanchorNotch;
            toolbar.VisibleChanged += ReanchorNotch;
            ReanchorNotch(null, EventArgs.Empty);
        }

        private void ReanchorNotch(object? sender, EventArgs e)
        {
            if (_displayMode == EvalDisplayMode.Notch && !_lastBoardRect.IsEmpty && !IsDisposed && !Disposing)
                UpdatePosition(_lastBoardRect);
        }

        private static Rectangle NotchBounds(Rectangle board, Rectangle screen, Rectangle toolbar, Size size)
        {
            int x = board.X + (board.Width - size.Width) / 2;
            bool Fits(Rectangle r) => screen.Contains(r) && !toolbar.IntersectsWith(r);
            // Keep the entire back rank clear. At the top edge use an outside
            // corner instead of placing the score on the king and queen.
            var above = new Rectangle(x, board.Top - size.Height, size.Width, size.Height);
            if (Fits(above)) return above;
            int y = Math.Max(board.Top, screen.Top);
            Rectangle Beside(int left)
            {
                var slot = new Rectangle(left, y, size.Width, size.Height);
                if (toolbar.IntersectsWith(slot)) slot.Y = toolbar.Bottom;
                return slot;
            }
            var right = Beside(board.Right);
            if (Fits(right)) return right;
            var left = Beside(board.Left - size.Width);
            if (Fits(left)) return left;
            // Borderless boards may occupy every available pixel.
            var fallback = Beside(x);
            return new Rectangle(Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - size.Width)),
                Math.Clamp(fallback.Top, screen.Top, Math.Max(screen.Top, screen.Bottom - size.Height)),
                size.Width, size.Height);
        }

        public void UpdatePosition(Rectangle boardRect)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => UpdatePosition(boardRect)));
                return;
            }

            lock (_lock)
            {
                _lastBoardRect = boardRect;
                if (_displayMode == EvalDisplayMode.Notch)
                {
                    var toolbar = _toolbar is { Visible: true, IsDisposed: false } ? _toolbar.Bounds : Rectangle.Empty;
                    _barRect = NotchBounds(boardRect, Screen.FromRectangle(boardRect).WorkingArea, toolbar,
                        Dpi.Scale(this, new Size(76, 24)));
                    if (Bounds!=_barRect) { Bounds=_barRect; RefreshSurface(); }
                    return;
                }

                int barWidth = Dpi.Scale(this, _appearance.Width());
                int barMargin = Dpi.Scale(this, 5);
                var area=Screen.FromRectangle(boardRect).Bounds;
                int left=boardRect.Left-barWidth-barMargin;
                if (left<area.Left)
                {
                    if (boardRect.Left-barWidth>=area.Left) left=area.Left;
                    else if (boardRect.Right+barWidth<=area.Right)
                        left=Math.Min(boardRect.Right+barMargin,area.Right-barWidth);
                }
                _barRect=new Rectangle(Math.Clamp(left,area.Left,Math.Max(area.Left,area.Right-barWidth)),
                    boardRect.Top,barWidth,boardRect.Height);
                if (Bounds!=_barRect) { Bounds=_barRect; RefreshSurface(); }
            }
        }

        public void UpdateWindowPosition(Rectangle windowRect, Rectangle boardRect)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => UpdateWindowPosition(windowRect, boardRect)));
                return;
            }

            _ = windowRect;
            UpdatePosition(boardRect);
        }

        public void UpdateEvaluation(double eval, bool isMate = false, int mateIn = 0)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => UpdateEvaluation(eval, isMate, mateIn)));
                return;
            }

            lock (_lock)
            {
                _evaluation = eval;
                _targetEvaluation = eval;
                _isMate = isMate;
                _mateIn = mateIn;
                if (_displayMode == EvalDisplayMode.Notch)
                    _displayedEvaluation = eval;
            }
            RefreshSurface();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                TrackToolbar(null);
                _updateTimer?.Dispose();
                _surface.Dispose();
            }
            base.Dispose(disposing);
        }

        public void ForceHide()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => ForceHide()));
                return;
            }

            _enabled = false;
            _shouldBeVisible = false;
            Hide();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            const int HTTRANSPARENT = -1;

            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = (IntPtr)HTTRANSPARENT;
                return;
            }

            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_fallback || !Visible) PaintEvaluation(e.Graphics);
        }

        private void PaintEvaluation(Graphics g)
        {
            double evaluation;
            bool isMate;
            int mateIn;
            EvalDisplayMode displayMode;

            lock (_lock)
            {
                // The rail eases between positions; numbers must never show an invented intermediate score.
                evaluation = _displayMode == EvalDisplayMode.Notch ? _evaluation : _displayedEvaluation;
                isMate = _isMate;
                mateIn = _mateIn;
                displayMode = _displayMode;
            }

            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            Rectangle rect = ClientRectangle;
            if (displayMode == EvalDisplayMode.Notch)
            {
                DrawNotch(g, rect, evaluation, isMate, mateIn);
                return;
            }

            if (rect.Width < Dpi.Scale(this, 8) || rect.Height < Dpi.Scale(this, 40))
                return;

            double scaleMax = GetScaleMaxAbs(evaluation,isMate);
            double white = isMate ? (mateIn>0 ? 1 : 0) : .5+Math.Clamp(evaluation/scaleMax,-1,1)*.5;
            _appearance.Draw(g,rect,DeviceDpi/96f,white,_boardFlipped,_evaluation,isMate,mateIn);
        }

        private static void DrawNotch(Graphics g, Rectangle rect, double evaluation, bool isMate, int mateIn)
        {
            if (rect.Width < 8 || rect.Height < 8) return;
            float scale = rect.Height / 24f;
            int S(int n) => (int)Math.Round(n * scale);
            string text = EvaluationAppearance.ScoreText(evaluation,isMate,mateIn);

            // Anti-aliased glyphs must blend with an opaque surface, not the
            // transparency key. Only the corners outside the plate are keyed out.
            var saved = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int d = Math.Min(S(12), rect.Width);
            using var plate = new GraphicsPath();
            plate.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            plate.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            plate.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            plate.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            plate.CloseFigure();
            using var background = new SolidBrush(Color.FromArgb(22, 25, 30));
            g.FillPath(background, plate);

            int side = isMate ? Math.Sign(mateIn) : text[0] switch { '+' => 1, '-' => -1, _ => 0 };
            var disc = new Rectangle(rect.Left + S(7), rect.Top + S(8), S(8), S(8));
            using var ink = new SolidBrush(Color.FromArgb(245, 248, 251));
            using var rim = new Pen(Color.FromArgb(201, 210, 221), scale);
            if (side > 0) g.FillEllipse(ink, disc);
            else if (side == 0) g.FillPie(ink, disc, 90, 180);
            else g.FillEllipse(Brushes.Black, disc);
            g.DrawEllipse(rim, disc);
            using var font = new Font("Segoe UI Semibold", S(15), FontStyle.Regular, GraphicsUnit.Pixel);
            using var format = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap
            };
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            var slot = Rectangle.FromLTRB(rect.Left + S(17), rect.Top, rect.Right - S(3), rect.Bottom);
            g.DrawString(text, font, ink, slot, format);
            g.Restore(saved);
        }

        private static double GetScaleMaxAbs(double evaluation, bool isMate)
        {
            if (isMate)
                return 10.0;

            double absEval = Math.Abs(evaluation);
            if (absEval <= 4.0)
                return 4.0;
            if (absEval <= 8.0)
                return 8.0;
            if (absEval <= 12.0)
                return 12.0;
            if (absEval <= 20.0)
                return 20.0;
            if (absEval <= 50.0)
                return 50.0;
            if (absEval <= 100.0)
                return 100.0;

            return Math.Ceiling(absEval / 50.0) * 50.0;
        }

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_LAYERED = 0x80000;
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int LWA_COLORKEY = 0x1;
        private const int LWA_ALPHA = 0x2;
        [DllImport("user32.dll")] private static extern IntPtr GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern IntPtr SetWindowLong(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
    }
}
