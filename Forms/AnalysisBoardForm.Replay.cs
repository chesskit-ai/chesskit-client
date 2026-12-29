using Chess;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    // Lucide play, pause, skip-back and step controls in the same 24-unit viewBox as IconRenderer.
    private static readonly string[] PlayIcon = ["M6 4l14 8-14 8z"];
    private static readonly string[] PauseIcon = ["M6 4h4v16H6z", "M14 4h4v16h-4z"];
    private static readonly string[] StartIcon = ["M4 4v16", "M20 5 9 12l11 7z"];
    private static readonly string[] BackIcon = ["M6 5v14", "M18 5l-8 7 8 7"];
    private static readonly string[] ForwardIcon = ["M18 5v14", "M6 5l8 7-8 7"];

    private sealed record ReplayOptions(bool Natural = false, int MinTravel = 360, int MaxTravel = 650,
        int MinPause = 180, int MaxPause = 560);

    private ReplayOptions _replayOptions = new();

    private void OpenMoveReplay()
    {
        var replay = new MoveReplay(this);
        replay.Show(this);
    }

    private static HistoryEntry[] ReplayExample()
    {
        var board = CreateNewBoard();
        var line = new List<HistoryEntry> { new() { Fen = board.ToFen() } };
        foreach (var uci in "e2e4 e7e5 g1f3 b8c6 f1b5 a7a6 b5a4 g8f6 e1g1 f8e7 f1e1 b7b5 a4b3 d7d6 c2c3 e8g8".Split(' '))
        {
            Move move = board.Moves(false, true).First(m => ToUciMove(m) == uci);
            string notation = FormatMoveText(move);
            board.Move(move);
            line.Add(new HistoryEntry { Fen = board.ToFen(), LastMoveFrom = move.OriginalPosition,
                LastMoveTo = move.NewPosition, MoveText = notation });
        }
        return line.ToArray();
    }

    // Only the replay surface advances. Even a live analysis line can change behind this snapshot.
    private sealed class MoveReplay : Form
    {
        private static readonly Color Ink = Color.FromArgb(238, 240, 244);
        private static readonly Color Muted = Color.FromArgb(175, 180, 191);
        private static readonly Color Accent = StudioVisual.Review;
        private static readonly Color Panel = Color.FromArgb(43, 45, 50);
        private readonly AnalysisBoardForm _host;
        private readonly HistoryEntry[] _line;
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
        private readonly Stopwatch _clock = new();
        private readonly ToolTip _tip = new();
        private readonly Button _play, _first, _back, _next, _instant, _natural;
        private readonly Label _notation, _progress, _durations;
        private readonly NumericUpDown _minTravel, _maxTravel, _minPause, _maxPause;
        private readonly Rectangle _surface;
        private readonly Rectangle _timeline;
        private readonly Font _heading = new("Segoe UI", 15f, FontStyle.Bold);
        private readonly Font _ui = new("Segoe UI", 10f);
        private ChessBoard _position;
        private int _index;
        private bool _flip;
        private bool _active, _single;
        private int _travel, _pause;
        private float _bow, _gripX, _gripY, _hesitation;
        private PointF? _lastDrop;

        public MoveReplay(AnalysisBoardForm host) : this(host, null) { }

        public MoveReplay(AnalysisBoardForm host, HistoryEntry[]? review)
        {
            _host = host;
            _flip = host._boardFlipped;
            bool sample = review == null && host._history.Count < 2;
            _line = review ?? (sample ? ReplayExample() : host._history.ToArray());
            _index = review == null && !sample && host._historyIndex < _line.Length - 1 ? host._historyIndex : 0;
            _position = ChessBoard.LoadFromFen(_line[_index].Fen, AutoEndgameRules.All);
            Text = review == null ? "ChessKit  |  Move replay" : "ChessKit  |  Coach variation";
            ShowInTaskbar = MaximizeBox = MinimizeBox = false;
            StudioVisual.Apply(this,review==null?StudioVisual.Review:StudioVisual.Coach,PlayIcon);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(25, 26, 29);
            ForeColor = Ink;
            Font = _ui;

            int S(int n) => Dpi.Scale(host, n);
            int pad = S(20), gap = S(12), width = S(246), row = S(36);
            var screen = Screen.FromControl(host).WorkingArea;
            int side = Math.Min(S(480), Math.Min(screen.Height - S(154), screen.Width - width - 4 * pad));
            side = Math.Max(S(368), side) / 8 * 8;
            _surface = new Rectangle(pad, pad, side, side);
            _timeline = new Rectangle(pad, _surface.Bottom + gap, side, S(4));
            int right = _surface.Right + pad;
            int bottom = _timeline.Bottom + gap;
            ClientSize = new Size(right + width + pad, bottom + row + pad);

            Label Caption(string text, int x, int y, int w, int h, bool title = false)
            {
                var label = new Label { Text = text, ForeColor = title ? Ink : Muted, Font = title ? _heading : _ui,
                    TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Bounds = new(x, y, w, h) };
                Controls.Add(label);
                return label;
            }
            Button ActionButton(string name, int x, int y, int w, Action action, string[]? icon = null)
            {
                var button = CreateButton(icon == null ? name : "", (_, _) => action());
                button.Name = button.AccessibleName = name;
                button.SetBounds(x, y, w, row);
                button.BackColor = Panel;
                button.FlatAppearance.BorderSize = 0;
                if (icon != null)
                {
                    _tip.SetToolTip(button, name);
                    ((StudioButton)button).IconPaths=icon;
                }
                Controls.Add(button);
                return button;
            }

            Caption(review != null ? "Coach variation" : sample ? "Sample line" : "Analysis line", right, pad, width, S(22));
            _notation = Caption("", right, pad + S(24), width, S(38), true);
            _progress = Caption("", right, pad + S(64), width, S(24));
            int top = pad + S(108);
            Caption("Motion", right, top, width, S(24)).ForeColor = Ink;
            int half = (width - S(4)) / 2;
            _instant = ActionButton("Instant", right, top + S(30), half, () => SetMode(false));
            _natural = ActionButton("Natural", right + width - half, top + S(30), half, () => SetMode(true));

            (NumericUpDown, NumericUpDown) Range(string name, int y, int floor, int min, int max)
            {
                Caption(name, right, y, width, S(24)).ForeColor = Ink;
                int w = (width - S(34)) / 2;
                Caption("to", right + w, y + S(30), width - 2 * w, S(26)).TextAlign = ContentAlignment.MiddleCenter;
                NumericUpDown Field(int x, string end, int value)
                {
                    var input = new NumericUpDown { Minimum = floor, Maximum = 5000, Increment = 20,
                        BackColor = Panel, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle,
                        TextAlign = HorizontalAlignment.Center, Value = value, AccessibleName = name + " " + end };
                    input.SetBounds(x, y + S(30), w, S(26));
                    Controls.Add(input);
                    return input;
                }
                var low = Field(right, "minimum", min);
                var high = Field(right + width - w, "maximum", max);
                low.ValueChanged += (_, _) => { if (low.Value > high.Value) high.Value = low.Value; SaveRanges(); };
                high.ValueChanged += (_, _) => { if (high.Value < low.Value) low.Value = high.Value; SaveRanges(); };
                return (low, high);
            }

            var prefs = host._replayOptions;
            (_minTravel, _maxTravel) = Range("Travel (ms)", top + S(88), 120, prefs.MinTravel, prefs.MaxTravel);
            (_minPause, _maxPause) = Range("Pause (ms)", top + S(166), 0, prefs.MinPause, prefs.MaxPause);
            _durations = Caption("", right, top + S(237), width, S(30));
            _durations.ForeColor = Accent;

            _first = ActionButton("Go to start", pad, bottom, row, () => Seek(0), StartIcon);
            _back = ActionButton("Previous move", _first.Right + S(6), bottom, row,
                () => Seek(_active ? _index : _index - 1), BackIcon);
            _play = ActionButton("Play", _back.Right + S(6), bottom, S(66), Toggle, PlayIcon);
            _next = ActionButton("Next move", _play.Right + S(6), bottom, row, () => Play(true), ForwardIcon);
            ActionButton("Flip board", _surface.Right - row, bottom, row,
                () => { _flip = !_flip; Invalidate(_surface); }, IconRenderer.Paths.ArrowUpDown);
            var close = ActionButton("Close", right + width - S(94), bottom, S(94), Close);
            CancelButton = close;
            _timer.Tick += (_, _) => Advance();
            StyleMode(prefs.Natural);
            RefreshPlayback();
            ActiveControl = _play;
        }

        private void SaveRanges()
        {
            _host._replayOptions = new ReplayOptions(_host._replayOptions.Natural,
                (int)_minTravel.Value, (int)_maxTravel.Value, (int)_minPause.Value, (int)_maxPause.Value);
        }

        private void StyleMode(bool natural)
        {
            _minTravel.Enabled = _maxTravel.Enabled = _minPause.Enabled = _maxPause.Enabled = natural;
            SelectStyle(_instant, !natural);
            SelectStyle(_natural, natural);
        }

        private void SetMode(bool natural)
        {
            if (_host._replayOptions.Natural == natural) return;
            _host._replayOptions = _host._replayOptions with { Natural = natural };
            StyleMode(natural);
            _lastDrop = null;
            _durations.Text = "";
            if (_active)
            {
                // A switch to Instant finishes only the current animation, even when paused.
                LoadPosition(_index + 1);
                _active = false;
                if (_single || _index == _line.Length - 1) _timer.Stop();
            }
            _clock.Reset();
            if (_timer.Enabled)
            {
                _pause = natural ? (int)_minPause.Value : 650;
                _clock.Start();
            }
            RefreshPlayback();
        }

        private static void SelectStyle(Button button, bool selected)
        {
            button.BackColor = selected ? Accent : Panel;
            button.ForeColor = selected ? Color.FromArgb(25, 30, 25) : Ink;
            button.FlatAppearance.MouseOverBackColor = selected ? Color.FromArgb(184, 231, 153) : Color.FromArgb(61, 64, 69);
            button.FlatAppearance.MouseDownBackColor = button.FlatAppearance.MouseOverBackColor;
        }

        public void ShowResult() => Seek(_line.Length - 1);

        private void Seek(int index)
        {
            _timer.Stop();
            _clock.Reset();
            _lastDrop = null;
            _active = false;
            _durations.Text = "";
            LoadPosition(index);
            RefreshPlayback();
        }

        private void LoadPosition(int index)
        {
            _index = Math.Clamp(index, 0, _line.Length - 1);
            _position = ChessBoard.LoadFromFen(_line[_index].Fen, AutoEndgameRules.All);
        }

        private void Toggle()
        {
            if (_timer.Enabled)
            {
                _timer.Stop();
                _clock.Stop();
                RefreshPlayback();
                return;
            }
            if (_index == _line.Length - 1) Seek(0);
            Play(false);
        }

        private void Play(bool single)
        {
            _single = single;
            if (!_active) BeginPly();
            _timer.Start();
            _clock.Start();
            RefreshPlayback();
            Advance();
        }

        private void BeginPly()
        {
            var prefs = _host._replayOptions;
            var target = _line[_index + 1];
            _active = true;
            _clock.Reset();
            // The chosen timing and grip stay fixed across repaints and pause/resume.
            _travel = prefs.Natural && target.LastMoveFrom.HasValue && target.LastMoveTo.HasValue
                ? Random.Shared.Next(prefs.MinTravel, prefs.MaxTravel + 1) : 0;
            _pause = prefs.Natural ? Random.Shared.Next(prefs.MinPause, prefs.MaxPause + 1) : 650;
            if (_travel == 0)
            {
                _lastDrop = null;
                _durations.Text = "";
                return;
            }
            _bow = (Random.Shared.NextSingle() - .5f) * .68f;
            _gripX = (Random.Shared.NextSingle() - .5f) * .34f;
            _gripY = (Random.Shared.NextSingle() - .5f) * .32f;
            _hesitation = Random.Shared.Next(4) == 0 ? .12f : 0;
            _durations.Text = $"{_travel} ms travel   /   {_pause} ms pause";
        }

        private void Advance()
        {
            if (!_timer.Enabled) return;
            if (!_active && _clock.ElapsedMilliseconds >= _pause)
            {
                BeginPly();
                _clock.Start();
                RefreshPlayback();
            }
            if (!_active) return;
            if (_clock.ElapsedMilliseconds < _travel)
            {
                Invalidate(_surface);
                Invalidate(_timeline);
                return;
            }

            var target = _line[_index + 1];
            if (_travel > 0 && target.LastMoveTo is Position to)
                _lastDrop = new PointF(to.X + .5f + _gripX, to.Y + .5f + _gripY);
            // Commit the recorded board, including captures, rook moves and promotions.
            LoadPosition(_index + 1);
            _active = false;
            _clock.Reset();
            if (_single || _index == _line.Length - 1) _timer.Stop();
            else _clock.Start();
            RefreshPlayback();
        }

        private void RefreshPlayback()
        {
            bool running = _timer.Enabled;
            _play.AccessibleName = running ? "Pause" : _index == _line.Length - 1 ? "Play again" : "Play";
            _tip.SetToolTip(_play, _play.AccessibleName);
            SelectStyle(_play, true);
            ((StudioButton)_play).IconPaths=running?PauseIcon:PlayIcon;
            _play.Invalidate();
            _first.Enabled = _back.Enabled = _index > 0 || _active;
            _next.Enabled = _index < _line.Length - 1 && !running;
            int ply = _index + (_active ? 1 : 0);
            _notation.Text = ply == 0 ? "Start position" : _line[ply].MoveText;
            _progress.Text = $"Ply {ply} of {_line.Length - 1}";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            float fraction = _active && _travel > 0 ? Math.Min(1, (float)_clock.Elapsed.TotalMilliseconds / _travel) : 0;
            using var track = new SolidBrush(Panel);
            using var progress = new SolidBrush(Accent);
            g.FillRectangle(track, _timeline);
            g.FillRectangle(progress, _timeline.X, _timeline.Y, _timeline.Width * (_index + fraction) / (_line.Length - 1), _timeline.Height);
            if (!e.ClipRectangle.IntersectsWith(_surface)) return;

            var saved = g.Save();
            g.SetClip(_surface);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            int cell = _surface.Width / 8;
            var entry = _line[_active ? _index + 1 : _index];
            float pickup = _lastDrop.HasValue ? .42f : .14f;
            bool dragging = _active && fraction >= pickup;
            using var light = new SolidBrush(_host._lightSquare);
            using var dark = new SolidBrush(_host._darkSquare);
            using var marker = new SolidBrush(_host._highlightSquare);
            for (short y = 0; y < 8; y++)
            for (short x = 0; x < 8; x++)
            {
                var square = new Position(x, y);
                var rect = new Rectangle(_surface.Left + (_flip ? 7 - x : x) * cell,
                    _surface.Top + (_flip ? y : 7 - y) * cell, cell, cell);
                g.FillRectangle((x + y) % 2 == 0 ? dark : light, rect);
                if (square == entry.LastMoveFrom || square == entry.LastMoveTo) g.FillRectangle(marker, rect);
                if (_position[square] is not Piece piece) continue;
                if (dragging && square == entry.LastMoveFrom) _host.DrawGhostPiece(g, piece, rect);
                else _host.DrawPiece(g, piece, rect);
            }

            if (_host._replayOptions.Natural)
            {
                Point Pixel(float x, float y) => new(_surface.Left + (int)Math.Round((_flip ? 8 - x : x) * cell),
                    _surface.Top + (int)Math.Round((_flip ? y : 8 - y) * cell));
                if (_active && entry.LastMoveFrom is Position from && entry.LastMoveTo is Position to
                    && _position[from] is Piece moving)
                {
                    // Board-space artwork only. Approach the grip, lift, then settle on the destination.
                    var grip = new PointF(from.X + .5f + _gripX, from.Y + .5f + _gripY);
                    var start = dragging ? grip : _lastDrop ?? new PointF(grip.X + .22f, grip.Y - .12f);
                    var end = dragging ? new PointF(to.X + .5f + _gripX, to.Y + .5f + _gripY) : grip;
                    float t = dragging ? (fraction - pickup) / (1 - pickup) : Math.Min(1, fraction / (pickup * .9f));
                    if (dragging) t = Math.Clamp((t - _hesitation) / (1 - _hesitation), 0, 1);
                    float ease = t * t * (3 - 2 * t);
                    float dx = end.X - start.X, dy = end.Y - start.Y;
                    float bend = _bow * 4 * ease * (1 - ease) / Math.Max(1, MathF.Sqrt(dx * dx + dy * dy));
                    float x = start.X + dx * ease - dy * bend, y = start.Y + dy * ease + dx * bend;
                    if (dragging)
                        _host.DrawFloatingPiece(g, moving, Pixel(x - _gripX, y - _gripY), cell);
                    PaintGrip(g, Pixel(x, y), cell, dragging);
                }
                else if (_lastDrop is PointF drop)
                    PaintGrip(g, Pixel(drop.X, drop.Y), cell, false);
            }
            g.Restore(saved);
        }

        private static void PaintGrip(Graphics g, Point p, int cell, bool pressed)
        {
            float radius = cell * (pressed ? .18f : .12f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var halo = new SolidBrush(Color.FromArgb(pressed ? 175 : 100, Accent));
            using var ring = new Pen(Color.FromArgb(215, Color.White), 1.5f);
            g.FillEllipse(halo, p.X - radius, p.Y - radius, radius * 2, radius * 2);
            g.DrawEllipse(ring, p.X - radius, p.Y - radius, radius * 2, radius * 2);
            Cursors.Arrow.Draw(g, new Rectangle(p, Cursors.Arrow.Size));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _tip.Dispose();
                _ui.Dispose();
                _heading.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
