using System.Drawing.Drawing2D;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace ChessKit
{
    /// <summary>
    /// A small always-on-top floating HUD that shows runtime diagnostics: FPS,
    /// capture mode, engine, execution mode, tracking state, etc. Toggleable
    /// from the settings toolbar. Unlike DebugRuntime (which intercepts the
    /// console), this works in Release builds and is meant to be visible
    /// alongside normal gameplay.
    ///
    /// The form invalidates at 5 Hz which is plenty for a stats panel and
    /// avoids fighting the main capture loop for compositor time.
    /// </summary>
    public sealed partial class DebugHudForm : Form
    {
        // Fields the main app updates on every metrics tick.
        private readonly object _stateLock = new();
        private double _fps = 0;
        private double _fenPerSec = 0;
        private string _captureMode = "?";
        private string _engineName = "?";
        private string _executionMode = "?";
        private bool _tracking = false;
        private bool _boardTracked = false;
        private bool _analysisOn = false;
        private string _analysisSide = "OFF";
        private int _arrowCount = 0;
        private bool _waitingForOpponent = false;
        private double _lastMoveLatencyMs = -1;
        private string _lastEvent = "";
        private string _lastEngineFen = "";
        private string _streamTransport = "none";
        private bool _mirrorActive = false;

        private bool _enabled = false;
        private readonly WinFormsTimer _updateTimer;

        private HudAppearance _style = new();
        private int _line, _pad;
        private Rectangle _area;
        private float Unit => DeviceDpi / 96f;
        private int S(int n) => (int)Math.Round(n * Unit);

        public DebugHudForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            ShowIcon = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(28, 28, 30);
            DoubleBuffered = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(16, 20, 25);
            components = new System.ComponentModel.Container();
            _updateTimer = new WinFormsTimer(components) { Interval = 200 };
            _updateTimer.Tick += (_, _) => Invalidate();
        }

        internal void Place(HudAppearance style, Point anchor)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(() => Place(style, anchor));
                return;
            }
            var screen = style.Monitor == 0 ? Screen.FromPoint(anchor) : Screen.PrimaryScreen;
            Rectangle area = screen?.WorkingArea ?? Screen.FromControl(this).WorkingArea;
            if (_style == style && _area == area) return;
            _style = style;
            _area = area;
            Opacity = style.Alpha / 100d;
            Reflow();
        }

        internal static Rectangle CornerBounds(Rectangle area, Size size, int corner, int x, int y)
        {
            int w = Math.Min(size.Width, area.Width), h = Math.Min(size.Height, area.Height);
            x = Math.Clamp(x, 0, area.Width - w);
            y = Math.Clamp(y, 0, area.Height - h);
            return new Rectangle((corner & 1) == 0 ? area.Left + x : area.Right - w - x,
                corner < 2 ? area.Top + y : area.Bottom - h - y, w, h);
        }

        private void Reflow()
        {
            if (_area.IsEmpty) return;
            _pad = S(14);
            int units = 0;
            for (int i = 0; i < HudAppearance.Labels.Length; i++)
                if (_style.Shows(i)) units += i == 13 ? 3 : i == 12 ? 2 : 1;
            _line = Math.Max(S(_style.Spacing), S(18) * _style.Scale / 100);
            _line = Math.Min(_line, Math.Max(1, (_area.Height - 2 * _pad) / (units + 2)));
            var size = new Size(S(_style.Width), 2 * _pad + _line * (units + 1) + S(9));
            Bounds = CornerBounds(_area, size, _style.Corner, S(_style.X), S(_style.Y));
            Invalidate();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            Reflow();
        }

        public void SetEnabled(bool on)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(() => SetEnabled(on)); return; }
            _enabled = on;
            if (on)
            {
                if (_area.IsEmpty) Place(_style, Cursor.Position);
                Show();
                _updateTimer.Start();
            }
            else
            {
                _updateTimer.Stop();
                Hide();
            }
        }

        public bool IsEnabled => _enabled;

        public void UpdateMetrics(double fps, double fenPerSec, string captureMode,
                                  string engineName, string executionMode,
                                  bool tracking, bool boardTracked, bool analysisOn,
                                  string analysisSide, int arrowCount,
                                  bool waitingForOpponent, double lastMoveLatencyMs,
                                  string lastEvent, string lastEngineFen,
                                  string streamTransport, bool mirrorActive)
        {
            lock (_stateLock)
            {
                _fps = fps;
                _fenPerSec = fenPerSec;
                _captureMode = captureMode ?? "?";
                _engineName = engineName ?? "?";
                _executionMode = executionMode ?? "?";
                _tracking = tracking;
                _boardTracked = boardTracked;
                _analysisOn = analysisOn;
                _analysisSide = analysisSide ?? "OFF";
                _arrowCount = arrowCount;
                _waitingForOpponent = waitingForOpponent;
                _lastMoveLatencyMs = lastMoveLatencyMs;
                _lastEvent = lastEvent ?? "";
                _lastEngineFen = lastEngineFen ?? "";
                _streamTransport = streamTransport ?? "none";
                _mirrorActive = mirrorActive;
            }
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_EX_NOACTIVATE: don't steal focus when shown.
                // WS_EX_TOOLWINDOW: don't show in alt-tab.
                // WS_EX_TOPMOST: stay on top.
                cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008 | 0x00000020; // click through
                return cp;
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var accent = _style.Theme switch
            {
                1 => Color.FromArgb(121,205,255), 2 => Color.FromArgb(255,200,112), _ => Color.FromArgb(113,226,190)
            };
            var ink = Color.FromArgb(240,245,249);
            var muted = Color.FromArgb(173,187,203);
            var rule = Color.FromArgb(49,58,68);
            string[] values;
            lock (_stateLock)
            {
                values = [
                    $"{_fps:0.0}", $"{_fenPerSec:0.0}", _lastMoveLatencyMs < 0 ? "--" : $"{_lastMoveLatencyMs:0} ms",
                    _captureMode, _engineName, _executionMode, _streamTransport.ToLowerInvariant() switch
                    {
                        "ws" => "WebSocket", "http" => "HTTP fallback", "tcp" => "TCP", "none" or "" => "--", _ => _streamTransport
                    },
                    _tracking ? "Active" : "Off", _boardTracked ? "Detected" : "Waiting", _analysisOn ? _analysisSide : "Off",
                    _waitingForOpponent ? "Waiting" : _arrowCount.ToString(), _mirrorActive ? "On" : "Off", _lastEvent, _lastEngineFen
                ];
            }
            float size = Math.Min(13f * Unit * _style.Scale / 100f, _line * .71f);
            using var font = new Font("Segoe UI", size, GraphicsUnit.Pixel);
            using var bold = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel);
            using var mono = new Font("Consolas", Math.Min(size * .91f, Math.Max(10f, (Width-2*_pad) / 17f)), GraphicsUnit.Pixel);
            using var border = new Pen(rule);
            void Label(string s, Font f, Rectangle rect, Color color, bool right = false, bool wrap = false) =>
                TextRenderer.DrawText(g, s, f, rect, color, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                    TextFormatFlags.EndEllipsis | (right ? TextFormatFlags.Right : TextFormatFlags.Left) |
                    (wrap ? TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl :
                        TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter));
            int w = Width - _pad * 2;
            int y = _pad;
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            IconRenderer.Draw(g, IconRenderer.Paths.Activity, new Rectangle(_pad,y + (_line-S(18))/2,S(18),S(18)),accent,Unit);
            Label("Performance", bold, new Rectangle(_pad+S(25),y,w-S(25),_line),accent);
            y += _line + S(4);
            g.DrawLine(border,_pad,y,Width-_pad,y);
            y += S(5);
            string[] labels = ["FPS", "FEN/s", "Latency", "Capture", "Engine", "Execution", "Stream", "Tracking",
                "Board", "Analysis", "Markers", "Mirror"];
            for (int i = 0; i < values.Length; i++)
            {
                if (!_style.Shows(i)) continue;
                if (i < labels.Length)
                {
                    int split = Math.Min((int)(w * .48), (int)(size * 6.1));
                    Label(labels[i], font, new Rectangle(_pad,y,split,_line),muted);
                    var valueFont = TextRenderer.MeasureText(values[i], bold).Width <= w - split ? bold : mono;
                    Label(values[i], valueFont, new Rectangle(_pad+split,y,w-split,_line),i < 3 ? accent : ink,true);
                    y += _line;
                }
                else
                {
                    int h = _line * (i == 13 ? 3 : 2);
                    var value = values[i].Length > 0 ? values[i] : "--";
                    Label((i == 13 ? "FEN  " : "Event  ") + value, mono, new Rectangle(_pad,y+S(3),w,h-S(3)),muted,wrap:true);
                    y += h;
                }
            }
        }
    }
}
