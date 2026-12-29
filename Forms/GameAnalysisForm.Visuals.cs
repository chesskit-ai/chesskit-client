using System.Drawing.Drawing2D;
using System.Globalization;
using StudioButton = ChessKit.AnalysisBoardForm.StudioButton;

namespace ChessKit;

public sealed partial class GameAnalysisForm
{
    private static readonly Color Canvas = Color.FromArgb(19, 21, 25);
    private static readonly Color Surface = Color.FromArgb(29, 32, 38);
    private static readonly Color Field = Color.FromArgb(43, 48, 57);
    private static readonly Color Line = Color.FromArgb(53, 59, 70);
    private static readonly Color Ink = Color.FromArgb(236, 240, 244);
    private static readonly Color Muted = Color.FromArgb(164, 177, 195);
    private static readonly Color Mint = Color.FromArgb(113, 226, 190);
    private static readonly Color Blue = Color.FromArgb(153, 182, 255);
    private static readonly Color Coral = Color.FromArgb(255, 142, 131);
    private static readonly string[] Play = ["M6 4l14 8-14 8z"];
    private static readonly string[] Stop = ["M6 6h12v12H6z"];

    private StudioButton _windows=null!;
    private readonly StudioButton _analysisToggleButton = Button("Analyze", Play);
    private readonly StudioButton _coachButton = Button("Coach", IconRenderer.Paths.Coach);
    private readonly StudioButton _copyPgnButton = Button("Copy PGN",
        ["M8 2h8v4H8z", "M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"]);
    private readonly Label _statusLabel = new()
    {
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false,
        BackColor = Canvas, ForeColor = Mint, AccessibleName = "Analysis status"
    };
    private readonly TextBox _depthValueLabel = new()
    {
        BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center, MaxLength = 2,
        BackColor = Field, ForeColor = Ink, AccessibleName = "Search depth"
    };
    private readonly StudioScale _depthSlider = new() { Maximum=BuildLimits.MaxDepth, AccessibleName="Analysis depth", Accent=StudioVisual.Review };
    private readonly ReviewPanel _chart = new() { AccessibleName = "Evaluation after each move" };
    private readonly ReviewPanel _summary = new() { AccessibleName = "Player comparison" };
    private readonly ReviewGrid _movesGrid = new();
    private readonly ReviewPanel _scroll = new() { Cursor = Cursors.Hand, AccessibleName = "Scroll moves" };
    private readonly ToolTip _tips = new() { InitialDelay = 350, ShowAlways = true };
    private readonly Dictionary<(int, bool), Font> _fonts = new();
    private Rectangle _info, _track, _depthBox, _rail;
    private float _scale = 1;

    private sealed class ReviewPanel : Panel
    {
        public ReviewPanel() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Surface; }
    }

    private sealed class ReviewGrid : DataGridView
    {
        public ReviewGrid() { DoubleBuffered = true; }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ((GameAnalysisForm)Parent!).ScrollTo(FirstDisplayedScrollingRowIndex -
                Math.Sign(e.Delta) * Math.Max(1, SystemInformation.MouseWheelScrollLines));
        }
    }

    private static StudioButton Button(string text, string[] paths) => new()
    {
        Text = text, AccessibleName = text, IconPaths = paths, WithCaption = true, BackColor = Field,
        ForeColor = Ink, Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
    };

    private int S(int px) => (int)Math.Round(_scale * px);
    private Font Typeface(int px, bool bold = false)
    {
        var key = (S(px), bold);
        if (!_fonts.TryGetValue(key, out var font))
            _fonts[key] = font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", key.Item1, FontStyle.Regular, GraphicsUnit.Pixel);
        return font;
    }

    private static void Caption(Graphics g, string text, Font font, Color color, int x, int centerY, int width,
        TextFormatFlags align = TextFormatFlags.Left)
    {
        if (width <= 0) return;
        TextRenderer.DrawText(g, text, font, new Rectangle(x, centerY - font.Height, width, font.Height * 2), color,
            align | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private static void Fill(Graphics g, Color color, Rectangle rect, int radius = 0)
    {
        if (rect.Width < 1 || rect.Height < 1) return;
        using var brush = new SolidBrush(color);
        int d = Math.Min(2 * radius, Math.Min(rect.Width, rect.Height));
        if (d < 2) { g.FillRectangle(brush, rect); return; }
        using var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.FillPath(brush, path);
    }

    private void InitializeReview()
    {
        BackColor = Canvas;
        ForeColor = Ink;
        ResizeRedraw = true;
        _windows=StudioVisual.Switcher(this,_tips);
        Controls.AddRange([_depthSlider, _depthValueLabel, _analysisToggleButton, _coachButton, _copyPgnButton,
            _statusLabel, _chart, _movesGrid, _summary, _scroll]);
        _tips.SetToolTip(_depthSlider, "Search depth in plies. Zero uses a short timed search.");
        _tips.SetToolTip(_depthValueLabel, "Search depth (0 to " + BuildLimits.MaxDepth + ")");
        _tips.SetToolTip(_coachButton, "Open coach report");
        _tips.SetToolTip(_copyPgnButton, "Copy annotated PGN");
        _statusLabel.TextChanged += (_, _) => _tips.SetToolTip(_statusLabel, _statusLabel.Text);
        _analysisToggleButton.Click += (_, _) =>
        {
            if (_analysisRunning) StopCurrentAnalysis();
            else StartCurrentAnalysis();
        };
        _coachButton.Click += (_, _) => ShowCoachReport();
        _copyPgnButton.Click += (_, _) => CopyAnnotatedPgn();
        _depthSlider.ValueChanged += (_, _) => SyncDepthControls(_depthSlider.Value, false, true);
        _depthValueLabel.Leave += (_, _) => CommitDepthText();
        _depthValueLabel.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Escape)) return;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Enter) CommitDepthText();
            else SyncDepthControls(_requestedDepth, true, true);
            _analysisToggleButton.Focus();
        };
        _chart.Paint += (_, e) => PaintChart(e.Graphics);
        _chart.MouseMove += (_, e) => HoverChart(ChartIndex(e.Location));
        _chart.MouseLeave += (_, _) => HoverChart(-1);
        _chart.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) SelectMove(ChartIndex(e.Location)); };
        _tips.SetToolTip(_summary,"Select the information icon for the source of each rating and what it measures.");
        _summary.Paint += (_, e) => PaintComparison(e.Graphics);
        _summary.MouseMove += (_, e) => HoverMoment(MomentAt(e.Location));
        _summary.MouseLeave += (_, _) => HoverMoment(-1);
        _summary.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) SelectMove(MomentAt(e.Location)); };
        SetupReports();
        InitializeGrid();
        ChessNotation.Attach(_movesGrid,2,4);
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => Arrange();
        Shown += (_, _) =>
        {
            Arrange();
            if (_selected < 0) _movesGrid.ClearSelection();
        };
        Arrange();
        SetRunning(false);
    }

    private void SetRunning(bool running)
    {
        _analysisRunning = running;
        _depthSlider.Enabled = _depthValueLabel.Enabled = !running;
        _analysisToggleButton.Enabled = Total > 0;
        _analysisToggleButton.Text = _analysisToggleButton.AccessibleName = running ? "Stop" : _complete ? "Reanalyze" : "Analyze";
        _analysisToggleButton.IconPaths = running ? Stop : Play;
        _analysisToggleButton.BackColor = running ? Coral : Mint;
        _analysisToggleButton.ForeColor = Canvas;
        _copyPgnButton.Enabled = _complete && BuildLimits.AllowAnnotatedPgnExport && !string.IsNullOrEmpty(_annotatedPgn);
        _coachButton.Enabled = _complete && BuildLimits.AllowGameAnalysisCoach && _results.Count > 0;
        _statusLabel.ForeColor = running || _complete ? Mint : Muted;
        Invalidate(true);
    }

    private void Arrange()
    {
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 300 || h < 300 || WindowState == FormWindowState.Minimized) return;
        SuspendLayout();
        _scale = Math.Min(DeviceDpi / 96f, Math.Min(w / 775f, h / 530f));
        int pad = S(w >= S(1100) ? 22 : 14), gap = S(14);
        int top = S(118);
        int railWidth = Math.Clamp((int)(w * .324), S(300), S(440));
        _rail = new Rectangle(w - pad - railWidth, top, railWidth, h - top - pad);
        _summary.Bounds = _rail;
        RefreshDrills();
        int leftWidth = _rail.Left - gap - pad;
        _chart.Bounds = new Rectangle(pad, top, leftWidth, Math.Clamp((int)(_rail.Height * .42), S(156), S(400)));
        int tableY = _chart.Bottom + gap;
        _movesGrid.Bounds = new Rectangle(pad, tableY, leftWidth - S(12), h - pad - tableY);
        _scroll.Bounds = new Rectangle(_movesGrid.Right, tableY, S(12), _movesGrid.Height);
        _info = new Rectangle(pad, S(68), w - 2 * pad, S(36));
        _track = new Rectangle(pad, S(99), w - 2 * pad, S(4));
        int right = w - pad;
        int y = S(19), bh = S(36);
        void Place(StudioButton button, int width)
        {
            button.LayoutScale = _scale;
            button.Font = Typeface(13, true);
            button.SetBounds(right - S(width), y, S(width), bh);
            right = button.Left - S(8);
        }
        Place(_windows, 36);
        Place(_analysisToggleButton, 123);
        Place(_copyPgnButton, 118);
        Place(_coachButton, 99);
        _depthBox = new Rectangle(right - S(56), y, S(44), bh);
        _depthValueLabel.Font = Typeface(14, true);
        _depthValueLabel.SetBounds(_depthBox.X + S(4), y + (bh - _depthValueLabel.PreferredHeight) / 2,
            _depthBox.Width - S(8), _depthValueLabel.PreferredHeight);
        int sliderWidth = Math.Clamp(_depthBox.Left - pad - S(365), S(66), S(236));
        _depthSlider.SetBounds(_depthBox.Left - S(10) - sliderWidth, y, sliderWidth, bh);
        _statusLabel.Font = Typeface(13, true);
        _statusLabel.SetBounds(pad + S(15), S(66), (int)(_info.Width * .39) - S(16), S(26));
        _movesGrid.Font = Typeface(13);
        _movesGrid.DefaultCellStyle.Font = Typeface(13);
        _movesGrid.ColumnHeadersDefaultCellStyle.Font = Typeface(12, true);
        _movesGrid.ColumnHeadersHeight = S(35);
        if (_movesGrid.RowTemplate.Height != S(33))
        {
            _movesGrid.RowTemplate.Height = S(33);
            for (int i = 0; i < _movesGrid.RowCount; i++) _movesGrid.Rows[i].Height = S(33);
        }
        ResumeLayout(true);
        Invalidate(true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_track.IsEmpty) return;
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int left = _track.Left;
        if (e.ClipRectangle.Top < _track.Top)
        {
            StudioVisual.Mark(g,new Rectangle(left,S(16),S(42),S(42)),StudioVisual.Review,IconRenderer.Paths.Activity);
            int x = left + S(54), right = _depthSlider.Left - S(56);
            Caption(g, "Game analysis", Typeface(19, true), Ink, x, S(25), right - x);
            string matchup = _request == null ? "" : $"{_request.WhiteName}  vs  {_request.BlackName}";
            if (_request?.Result is { Length: > 0 } result && result != "*") matchup += "    " + result;
            Caption(g, matchup, Typeface(13), Muted, x, S(48), right - x - S(10));
            Caption(g, "Depth", Typeface(13, true), Muted, right, S(37), S(50));
            Fill(g, Field, _depthBox, S(6));

            int cy = _info.Y + S(11);
            Fill(g, _statusLabel.ForeColor, new Rectangle(left, cy - S(4), S(8), S(8)), S(4));
            string count = $"{_results.Count} / {Total} plies";
            if (_analysisRunning || _complete) count += $"    {(int)(100L * _results.Count / Math.Max(1, Total))}%";
            int textEnd = _track.Right - S(165);
            string engine = $"{_engineName}    /    {_engineThreads}T    /    {_engineHashMb} MB";
            if (_results.Count > 0 || _analysisRunning) engine += $"    /    Depth {_depth}";
            Caption(g, engine, Typeface(12), Muted, _statusLabel.Right, cy, textEnd - _statusLabel.Right, TextFormatFlags.Right);
            Caption(g, count, Typeface(13, true), Ink, textEnd, cy, S(165), TextFormatFlags.Right);
        }
        Fill(g, Field, _track, S(2));
        if (_analysisRunning && _results.Count == 0)
        {
            int length = _track.Width / 7;
            int x = (int)((_track.Width - length) * (.5 + .5 * Math.Sin(Environment.TickCount64 / 310d)));
            Fill(g, Mint, new Rectangle(left + x, _track.Top, length, _track.Height), S(2));
        }
        else Fill(g, Mint, new Rectangle(left, _track.Top, (int)(_track.Width * _displayFraction), _track.Height), S(2));
    }

    private static double WhiteScore(GameAnalysisMoveResult move) =>
        move.IsWhiteMove ? move.EvalAfterForMover : -move.EvalAfterForMover;

    private static string Score(GameAnalysisMoveResult move)
    {
        double value = WhiteScore(move);
        if (move.MoveText.EndsWith('#')) return move.IsWhiteMove ? "1-0" : "0-1";
        return move.MateAfterForMover is int mate ? (value < 0 ? "-M" : "+M") + Math.Abs(mate)
            : value.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);
    }

    private static string San(GameAnalysisMoveResult move) =>
        $"{move.MoveNumber}{(move.IsWhiteMove ? "." : "...")} {move.MoveText}";

    private static string LossText(GameAnalysisMoveResult move, bool unit = false)
    {
        if (move.MateAfterForMover < 0 && !move.IsMateScore) return "Mate";
        return move.Loss.ToString("0") + (unit ? " cp" : "");
    }

    private int ChartIndex(Point point)
    {
        Rectangle r = _lastChartPlotBounds;
        if (_results.Count == 0 || !Rectangle.Inflate(r, S(5), S(5)).Contains(point) || r.Width == 0) return -1;
        int i = Math.Max(0, (int)Math.Round((Math.Min(point.X, r.Right) - r.X) * (double)Total / r.Width) - 1);
        return i < _results.Count ? i : -1;
    }

    private void HoverChart(int index)
    {
        if (_hoveredChartIndex == index) return;
        _hoveredChartIndex = index;
        _chart.Cursor = index < 0 ? Cursors.Default : Cursors.Hand;
        _chart.Invalidate();
    }

    private void PaintChart(Graphics g)
    {
        int w = _chart.Width, h = _chart.Height;
        if (w < S(175) || h < S(100)) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        IconRenderer.Draw(g, IconRenderer.Paths.Activity, new Rectangle(S(16), S(13), S(19), S(19)), Mint, _scale);
        Caption(g, "Evaluation", Typeface(15, true), Ink, S(44), S(22), S(95));
        int active = _hoveredChartIndex >= 0 ? _hoveredChartIndex : _hotMoment >= 0 ? _hotMoment : _selected;
        int idx = active < 0 ? _results.Count - 1 : active;
        int end = w - S(18);
        if (idx >= 0 && idx < _results.Count)
        {
            var move = _results[idx];
            Caption(g, San(move), Typeface(14, true), Ink, S(142), S(22), end - S(312), TextFormatFlags.Right);
            Caption(g, move.Classification, Typeface(13, true), GetClassificationColor(move.Classification),
                end - S(165), S(22), S(95), TextFormatFlags.HorizontalCenter);
            var accent = WhiteScore(move) < 0 ? Blue : Mint;
            Fill(g, Color.FromArgb(32, accent), new Rectangle(end - S(65), S(10), S(65), S(25)), S(5));
            Caption(g, Score(move), Typeface(13, true), accent, end - S(65), S(22), S(65), TextFormatFlags.HorizontalCenter);
        }
        else Caption(g, "White perspective", Typeface(12), Muted, S(145), S(22), end - S(145), TextFormatFlags.Right);

        bool showPhases = _openingBoundaryIndex >= 0 && Total >= 12 && h >= S(194);
        var r = _lastChartPlotBounds = Rectangle.FromLTRB(S(42), S(51), end, h - S(showPhases ? 52 : 30));
        int total = Math.Max(Total, 1);
        float X(int n) => r.Left + r.Width * n / (float)total;
        int mid = r.Y + r.Height / 2;
        float Y(double value) => (float)(mid - (ReviewScoring.WinPercent(value)/50-1)*(r.Height/2f-S(3)));
        using var guide = new Pen(Line);
        using var dash = new Pen(Color.FromArgb(73, 84, 99)) { DashStyle = DashStyle.Dash };
        foreach (int v in new[] { 10, 0, -10 })
        {
            int y = (int)Y(v);
            Caption(g, v > 0 ? "98%" : v < 0 ? "2%" : "50%", Typeface(11), Muted, 0, y, S(31), TextFormatFlags.Right);
            g.DrawLine(v == 0 ? dash : guide, r.X, y, r.Right, y);
        }
        if (_request == null || Total == 0) return;
        int interval = (int)Math.Ceiling(total / Math.Max(2d, r.Width / (double)S(70)));
        interval = interval <= 2 ? 2 : interval <= 4 ? 4 : (int)Math.Ceiling(interval / 10d) * 10;
        int lastX = -999;
        for (int i = 0; i < total; i++)
        {
            var input = _request.Moves[i];
            if (i != 0 && (!input.IsWhiteMove || (input.MoveNumber * 2) % interval != 0)) continue;
            int x = (int)X(i + 1);
            if (x - lastX < S(37)) continue;
            lastX = x;
            Caption(g, input.MoveNumber.ToString(), Typeface(12), Muted, x - S(17), r.Bottom + S(14), S(34), TextFormatFlags.HorizontalCenter);
        }
        if (_results.Count == 0)
        {
            int cw = S(194);
            Fill(g, Surface, new Rectangle(r.Left + (r.Width - cw) / 2, mid - S(13), cw, S(26)));
            Caption(g, _analysisRunning ? "Evaluating first position..." : "Awaiting analysis", Typeface(13), Muted,
                r.Left, mid, r.Width, TextFormatFlags.HorizontalCenter);
            return;
        }

        if (showPhases)
        {
            void Phase(int start, int finish, string title)
            {
                if (start >= finish) return;
                int left = (int)X(start), right = (int)X(finish);
                if (start > 0) g.DrawLine(dash, left, r.Top, left, r.Bottom);
                if (right - left < S(85)) return;
                int y = h - S(17), center = (left + right) / 2;
                int half = TextRenderer.MeasureText(title, Typeface(11)).Width / 2 + S(3);
                if (left + S(4) < center - half)
                {
                    g.DrawLine(guide, left + S(4), y, center - half, y);
                    g.DrawLine(guide, center + half, y, right - S(4), y);
                }
                Caption(g, title, Typeface(11), Muted, left, y, right - left, TextFormatFlags.HorizontalCenter);
            }
            int middle = Math.Min(total, _openingBoundaryIndex);
            int late = _endgameBoundaryIndex >= middle ? Math.Min(total, _endgameBoundaryIndex) : total;
            Phase(0, middle, "Opening");
            Phase(middle, late, "Middlegame");
            Phase(late, total, "Endgame");
        }
        var curve = new PointF[_results.Count + 1];
        curve[0] = new PointF(X(0), Y(_results[0].EvalBefore * (_results[0].IsWhiteMove ? 1 : -1)));
        for (int i = 0; i < _results.Count; i++)
            curve[i + 1] = new PointF(X(i + 1), Y(WhiteScore(_results[i])));

        // Clip the same polygon at zero to keep both fills exact at every sign change.
        using var area = new GraphicsPath();
        area.AddLines(curve);
        area.AddLine(curve[^1].X, mid, curve[0].X, mid);
        area.CloseFigure();
        void PaintHalf(Color color, int y, int bottom, bool positive)
        {
            var state = g.Save();
            var half = Rectangle.FromLTRB(r.X - S(2), y, r.Right + S(2), bottom);
            g.SetClip(half);
            var strong = Color.FromArgb(109, color);
            var soft = Color.FromArgb(18, color);
            using var brush = new LinearGradientBrush(half, positive ? strong : soft, positive ? soft : strong, 90f);
            g.FillPath(brush, area);
            using var stroke = new Pen(color, 2.2f * _scale) { LineJoin = LineJoin.Round };
            g.DrawLines(stroke, curve);
            g.Restore(state);
        }
        PaintHalf(Mint, r.Top, mid, true);
        PaintHalf(Blue, mid, r.Bottom, false);
        for (int i = 0; i < _results.Count; i++)
        {
            var m = _results[i];
            if (!m.IsKeyMoment && i != idx) continue;
            int x = (int)curve[i + 1].X, y = (int)curve[i + 1].Y;
            if (i == active) g.DrawLine(dash, x, r.Top, x, r.Bottom);
            int size = S(i == idx ? 6 : 4);
            Fill(g, Surface, new Rectangle(x - size, y - size, size * 2, size * 2), size);
            size -= S(1);
            Fill(g, GetClassificationColor(m.Classification), new Rectangle(x - size, y - size, size * 2, size * 2), size);
        }
    }

    private static readonly string[] Classes = ["Book", "Best", "Good", "Ok", "Inaccuracy", "Mistake", "Blunder"];
    private static int[] Counts(GameAnalysisSummary s) => [s.BookMoves, s.BestMoves, s.GoodMoves, s.OkMoves,
        s.Inaccuracies, s.Mistakes, s.Blunders];

    private readonly StudioButton _stages = Button("Game phases", []), _decisions = Button("Decisions", []);
    private readonly StudioButton _whiteDrill = Button("Review White", Play), _blackDrill = Button("Review Black", Play);
    private (string[]? White,string[]? Black) _stageScores;
    private bool _byTopic;
    private int SectionHeight => Math.Min(S(226), (_summary.Height-S(46))/2);
    private int MomentsY => S(46) + 2 * SectionHeight;
    private readonly StudioButton _whiteInfo=Button("",IconRenderer.Paths.Info), _blackInfo=Button("",IconRenderer.Paths.Info);
    private (string Name,EngineSeat? Seat,PlayerStrength.Estimate? Estimate) Strength(bool white)
    {
        string name=(white?_request?.WhiteName:_request?.BlackName)??(white?"White":"Black");
        var seat=white?_request?.WhiteEngine:_request?.BlackEngine;
        int opponent=_request==null||_request.WhiteEngine!=null||_request.BlackEngine!=null?0:white?_request.BlackElo:_request.WhiteElo;
        var estimate=_analysisRunning || _request==null || _results.Count!=_request.Moves.Count || seat?.NeedsProxy(name)==false ? null :
            PlayerStrength.FromReview(_results,_results.Count,white,opponent,_request.Result);
        return (name,seat,estimate);
    }
    private void ExplainStrength(bool white)
    {
        var item=Strength(white);
        var guide=new StrengthGuide(item.Name,item.Seat,item.Estimate,(white?_request?.WhiteElo:_request?.BlackElo)??0);
        guide.Show(this);
    }

    private void SetupReports()
    {
        _summary.Controls.AddRange([_stages, _decisions, _whiteDrill, _blackDrill,_whiteInfo,_blackInfo]);
        foreach(var info in new[]{_whiteInfo,_blackInfo})
        {
            info.WithCaption=false;
            info.BackColor=Surface;
            info.ForeColor=StudioVisual.Review;
            info.AccessibleName="Explain "+(info==_whiteInfo?"White":"Black")+" strength";
            info.Click+=(_,_)=>ExplainStrength(info==_whiteInfo);
            _tips.SetToolTip(info,"How is this Elo determined?");
        }
        _stages.Click += (_,_)=>{ _byTopic=false;RefreshDrills(); };
        _decisions.Click += (_,_)=>{ _byTopic=true;RefreshDrills(); };
        _whiteDrill.Click += (_,_)=> ShowCoachReport(true);
        _blackDrill.Click += (_,_)=> ShowCoachReport(false);
        _tips.SetToolTip(_stages,"Accuracy over each phase, based on the position before the move.");
        _tips.SetToolTip(_decisions,"Mean move accuracy; counts can overlap. Not skill ratings.\nTactics: forcing first choice or mate available.\nStrategy: quiet development, central pawn play, castling or open-file rook play.\nDefence: in check. Conversion: at least +2 by evaluation without forced mate.");
        _tips.SetToolTip(_chart,"White winning chances. The evaluation label is in pawns.");
        RefreshDrills();
    }
    private void RefreshDrills()
    {
        foreach(var b in new[]{_stages,_decisions,_whiteDrill,_blackDrill})
        {
            b.LayoutScale=_scale;
            b.Font=Typeface(13,true);
            b.ForeColor=Ink;
            b.BackColor=Field;
        }
        (_byTopic?_decisions:_stages).BackColor=Color.FromArgb(52,73,81);
        int half=_summary.Width/2;
        _stages.SetBounds(S(10),S(8),half-S(12),S(29));
        _decisions.SetBounds(half+S(2),S(8),half-S(12),S(29));
        foreach(bool white in new[]{true,false})
        {
            var info=white?_whiteInfo:_blackInfo;
            info.LayoutScale=_scale;
            int center=S(46)+(white?0:SectionHeight)+3*((SectionHeight-S(45))/6);
            int size=Math.Min(S(26),Math.Max(S(18),(SectionHeight-S(45))/6));
            info.SetBounds(_summary.Width-S(12)-size,center-size/2,size,size);
            var b=white?_whiteDrill:_blackDrill;
            int n=_results.Count(m=>m.IsWhiteMove==white && m.IsKeyMoment);
            b.Enabled=_complete && BuildLimits.AllowGameAnalysisCoach && n>0;
            b.Text=b.AccessibleName=!_complete?"Awaiting analysis":n==0?"No flagged moves":
                $"Review {(white?"White":"Black")} mistakes ({n})";
            b.SetBounds(S(12),S(46)+(white?1:2)*SectionHeight-S(39),Math.Max(1,_summary.Width-S(24)),S(30));
            b.ForeColor=white?Mint:Blue;
            b.BackColor=white?Color.FromArgb(35,63,60):Color.FromArgb(36,51,70);
        }
        _summary.Invalidate();
    }
    private int MomentCount => Math.Min(_moments.Length, Math.Max(0, (_summary.Height - MomentsY - S(44)) / S(35)));
    private int MomentAt(Point p)
    {
        int y = p.Y - MomentsY - S(36);
        if (y < 0 || p.X < S(8) || p.X > _summary.Width - S(8)) return -1;
        int row = y / S(35);
        return row < MomentCount ? _moments[row] : -1;
    }
    private void HoverMoment(int index)
    {
        if (_hotMoment == index) return;
        _hotMoment = index;
        _summary.Cursor = index < 0 ? Cursors.Default : Cursors.Hand;
        _summary.Invalidate();
        _chart.Invalidate();
    }

    private void PaintComparison(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = _summary.Width, mid = w / 2, pad = S(16);
        if (w < S(180)) return;
        void Center(string s, int y, Font font, Color ink, int x, int width) =>
            Caption(g, s, font, ink, x - width / 2, y, width, TextFormatFlags.HorizontalCenter);
        void Rule(int y) => Fill(g, Line, new Rectangle(pad, y, w - pad * 2, 1));
        void Player(bool white,string name,GameAnalysisSummary summary,int[] counts)
        {
            int y=S(46)+(white?0:SectionHeight);
            var side=white?"White":"Black";
            var accent=white?Mint:Blue;
            var moves=_results.Where(m=>m.IsWhiteMove==white).ToArray();
            int gap=(SectionHeight-S(45))/6;
            Fill(g,white?Ink:Muted,new Rectangle(pad,y+gap-S(6),S(12),S(12)),S(6));
            if(!white)Fill(g,Canvas,new Rectangle(pad+S(1),y+gap-S(5),S(10),S(10)),S(5));
            Caption(g,name==side?side:side+" / "+name,Typeface(14,true),Ink,pad+S(19),y+gap,w-2*pad-S(140));
            Caption(g,"Accuracy",Typeface(11),Muted,w-pad-S(126),y+gap,S(55),TextFormatFlags.Right);
            Caption(g,moves.Length==0?"--":$"{summary.Accuracy:0.0}%",Typeface(19,true),accent,w-pad-S(82),y+gap,S(82),TextFormatFlags.Right);
            var (_,seat,rating)=Strength(white);
            int reported=(white?_request?.WhiteElo:_request?.BlackElo)??0;
            string strengthLabel=seat?.Label(name,rating)??(reported>0?$"{reported} Elo   /   PGN rating":_analysisRunning?"Estimating strength...":rating==null?
                "Elo estimate   /   More play needed":rating.Summary+"   /   Beta");
            Caption(g,strengthLabel,Typeface(12,true),seat==null?Muted:StudioVisual.Review,pad,y+gap*3,w-2*pad-S(28));
            int content=w-2*pad;
            int x=pad;
            string[] labels=["Inacc.","Mist.","Blund."];
            for(int i=0;i<3;i++)
            {
                Caption(g,counts[4+i]+" "+labels[i],Typeface(12,true),GetClassificationColor(Classes[4+i]),x,y+gap*2+S(4),content/4);
                x+=content/4;
            }
            Caption(g,summary.HasCentipawnLoss?$"{Math.Round(summary.AverageCentipawnLoss,MidpointRounding.AwayFromZero):0} cp":"--",Typeface(12),Muted,x,y+gap*2+S(4),content/4,TextFormatFlags.Right);
            if(!_byTopic)
            {
                var stage=white?_stageScores.White:_stageScores.Black;
                for(int i=0;i<3;i++)
                {
                    int cx=pad+content*(2*i+1)/6;
                    Center(ReviewInsights.Stages[i],y+gap*4-S(3),Typeface(w<S(300)?11:12),Muted,cx,content/3);
                    Center(stage?[i]??"--",y+gap*5,Typeface(14,true),Ink,cx,content/3);
                }
            }
            else for(int i=0;i<4;i++)
            {
                int col=(content-S(9))/2, left=pad+i%2*(col+S(9));
                int cy=y+gap*(4+i/2)-S(2);
                var sample=moves.Where(m=>(m.Topics&(1<<i))!=0).ToArray();
                var label=ReviewInsights.Subjects[i];
                string val=sample.Length==0?"--":$"{sample.Average(m=>ReviewScoring.MoveAccuracy(m.ChanceDrop)):0.#}%";
                Caption(g,$"{label} ({sample.Length})",Typeface(w<S(330)?10:12),Muted,left,cy,col-S(46));
                Caption(g,val,Typeface(12,true),Ink,left+col-S(48),cy,S(43),TextFormatFlags.Right);
            }
            Rule(y+SectionHeight-1);
        }
        Player(true,_request?.WhiteName??"White",_white,Counts(_white));
        Player(false,_request?.BlackName??"Black",_black,Counts(_black));

        int start = MomentsY;
        if (start + S(75) > _summary.Height) return;
        Rule(start);
        Caption(g, "Key moments", Typeface(15, true), Ink, pad, start + S(21), w - 2 * pad);
        if (MomentCount == 0)
        {
            Caption(g, _complete ? "No flagged errors" : "No key moments yet", Typeface(13), Muted,
                pad, start + S(52), w - 2 * pad);
        }
        for (int i = 0; i < MomentCount; i++)
        {
            int index = _moments[i], y = start + S(36) + i * S(35) + S(17);
            var m = _results[index];
            if (_selected == index || index == _hotMoment)
                Fill(g, Field, new Rectangle(S(8), y - S(16), w - S(16), S(32)), S(5));
            Caption(g, San(m), Typeface(13, true), Ink, pad, y, w - S(174));
            Caption(g, m.Classification, Typeface(12, true), GetClassificationColor(m.Classification), w - S(157), y, S(73));
            Caption(g, LossText(m, true), Typeface(12), Muted, w - S(92), y, S(60), TextFormatFlags.Right);
            IconRenderer.Draw(g, IconRenderer.Paths.ChevronRight, new Rectangle(w - S(27), y - S(7), S(14), S(14)), Muted, _scale);
        }
    }

    private int ScrollLimit => Math.Max(0, _movesGrid.RowCount - Math.Max(1, _movesGrid.DisplayedRowCount(false)));

    private void ScrollTo(int row)
    {
        if (_movesGrid.RowCount == 0) return;
        int next = Math.Clamp(row, 0, ScrollLimit);
        if (next != _movesGrid.FirstDisplayedScrollingRowIndex)
            _movesGrid.FirstDisplayedScrollingRowIndex = next;
        _scroll.Invalidate();
    }

    private Rectangle ScrollThumb()
    {
        int height = _scroll.Height - _movesGrid.ColumnHeadersHeight;
        int count = Math.Max(1, _movesGrid.RowCount);
        int range = ScrollLimit;
        if (range == 0 || height <= 0) return Rectangle.Empty;
        int size = Math.Max(S(28), height * (count - range) / count);
        int offset = (height - size) * Math.Max(0, _movesGrid.FirstDisplayedScrollingRowIndex) / range;
        return new Rectangle(S(2), _movesGrid.ColumnHeadersHeight + offset, S(6), size);
    }

    private void InitializeGrid()
    {
        var grid = _movesGrid;
        grid.ScrollBars = ScrollBars.None;
        grid.Scroll += (_, _) => _scroll.Invalidate();
        _scroll.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Fill(e.Graphics, Field, new Rectangle(0, 0, _scroll.Width, grid.ColumnHeadersHeight));
            Fill(e.Graphics, _scroll.Capture ? Mint : Color.FromArgb(86, 97, 113), ScrollThumb(), S(3));
        };
        int grip = 0;
        void Drag(int y)
        {
            int length = _scroll.Height - grid.ColumnHeadersHeight - ScrollThumb().Height;
            if (length > 0) ScrollTo((int)Math.Round((y - grip - grid.ColumnHeadersHeight) * (double)ScrollLimit / length));
        }
        _scroll.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            Rectangle thumb = ScrollThumb();
            grip = e.Y >= thumb.Top && e.Y < thumb.Bottom ? e.Y - thumb.Top : thumb.Height / 2;
            Drag(e.Y);
        };
        _scroll.MouseMove += (_, e) => { if (_scroll.Capture && e.Button == MouseButtons.Left) Drag(e.Y); };
        _scroll.MouseCaptureChanged += (_, _) => _scroll.Invalidate();
        grid.AccessibleName = "Game moves";
        grid.VirtualMode = true;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = grid.AllowUserToResizeColumns = false;
        grid.MultiSelect = grid.RowHeadersVisible = grid.EnableHeadersVisualStyles = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.BorderStyle = BorderStyle.None;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.BackgroundColor = Surface;
        grid.GridColor = Color.FromArgb(39, 43, 51);
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Surface, ForeColor = Ink, SelectionBackColor = Color.FromArgb(39, 66, 65),
            SelectionForeColor = Ink, Alignment = DataGridViewContentAlignment.MiddleCenter,
            WrapMode = DataGridViewTriState.False
        };
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Field, ForeColor = Muted, SelectionBackColor = Field, SelectionForeColor = Ink,
            Alignment = DataGridViewContentAlignment.MiddleCenter, WrapMode = DataGridViewTriState.False
        };
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.CellPainting += (_, e) =>
        {
            if (e.RowIndex != -1 || e.ColumnIndex < 0 || e.Graphics == null) return;
            var rect = e.CellBounds;
            Fill(e.Graphics, Field, rect);
            var column = grid.Columns[e.ColumnIndex];
            var order = column.HeaderCell.SortGlyphDirection;
            int icon = order == SortOrder.None ? 0 : S(14);
            int y = rect.Y + rect.Height / 2;
            Caption(e.Graphics, column.HeaderText, Typeface(12, true), icon == 0 ? Muted : Mint,
                rect.X, y, rect.Width - icon, TextFormatFlags.HorizontalCenter);
            if (icon != 0)
                IconRenderer.Draw(e.Graphics, order == SortOrder.Ascending ? IconRenderer.Paths.ChevronUp : IconRenderer.Paths.ChevronDown,
                    new Rectangle(rect.Right - icon, y - icon / 2, icon, icon), Mint, _scale);
            e.Handled = true;
        };
        string[] columns = ["#", "Side", "Played", "Eval", "Best", "Loss", "Quality", "Depth"];
        int[] widths = [9, 10, 14, 14, 14, 12, 19, 12];
        for (int i = 0; i < columns.Length; i++)
        {
            var c = new DataGridViewTextBoxColumn
            {
                Name = columns[i], HeaderText = columns[i], FillWeight = widths[i],
                SortMode = DataGridViewColumnSortMode.Programmatic
            };
            c.ToolTipText = i switch
            {
                3 => "Evaluation after the move, from White's perspective",
                4 => "Best move before the played move",
                5 => "Centipawn loss", _ => columns[i]
            };
            grid.Columns.Add(c);
        }
        grid.CellValueNeeded += (_, e) =>
        {
            if (_request == null || (uint)e.RowIndex >= _rowMap.Length) return;
            int idx = _rowMap[e.RowIndex];
            var input = _request.Moves[idx];
            var m = idx < _results.Count ? _results[idx] : null;
            e.Value = e.ColumnIndex switch
            {
                0 => input.MoveNumber.ToString(), 1 => input.IsWhiteMove ? "W" : "B", 2 => input.MoveText,
                3 when m != null => Score(m), 4 when m != null => m.BestMove, 5 when m != null => LossText(m),
                6 when m != null => m.Classification == "Ok" ? "OK" : m.Classification, 7 when m != null => m.Depth.ToString(),
                6 when _analysisRunning && idx == _results.Count => "Analyzing", _ => "-"
            };
        };
        grid.CellFormatting += (_, e) =>
        {
            if ((uint)e.RowIndex >= _rowMap.Length || e.CellStyle == null) return;
            int idx = _rowMap[e.RowIndex];
            var m = idx < _results.Count ? _results[idx] : null;
            Color color = e.ColumnIndex switch
            {
                0 or 7 => Muted, 1 => e.Value as string == "W" ? Ink : Blue,
                2 => Ink, 6 when m != null => GetClassificationColor(m.Classification),
                3 when m != null => WhiteScore(m) < 0 ? Blue : Mint,
                _ => m == null ? Muted : Ink
            };
            e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = color;
            if (e.ColumnIndex is 2 or 6) e.CellStyle.Font = Typeface(13, true);
        };
        grid.ColumnHeaderMouseClick += (_, e) => { if (e.Button == MouseButtons.Left) SortGrid(e.ColumnIndex); };
        grid.CellClick += (_, e) =>
        {
            if ((uint)e.RowIndex < _rowMap.Length) SelectMove(_rowMap[e.RowIndex]);
        };
        grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || grid.CurrentCell == null) return;
            e.SuppressKeyPress = true;
            SelectMove(_rowMap[grid.CurrentCell.RowIndex]);
        };
        grid.KeyUp += (_, e) =>
        {
            if (e.KeyCode is Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageDown or Keys.PageUp &&
                grid.CurrentCell is { } cell) SelectMove(_rowMap[cell.RowIndex]);
        };
    }

    private void SortGrid(int col)
    {
        if (!_complete || col < 0 || _results.Count == 0) return;
        var grid = _movesGrid;
        var header = grid.Columns[col].HeaderCell;
        bool desc = header.SortGlyphDirection == SortOrder.Ascending ||
            (header.SortGlyphDirection == SortOrder.None && col == 5);
        foreach (DataGridViewColumn c in grid.Columns) c.HeaderCell.SortGlyphDirection = SortOrder.None;
        header.SortGlyphDirection = desc ? SortOrder.Descending : SortOrder.Ascending;
        IComparable Key(int i)
        {
            var m = _results[i];
            return col switch
            {
                1 => !m.IsWhiteMove, 2 => m.MoveText, 3 => WhiteScore(m), 4 => m.BestMove, 5 => m.Loss,
                6 => Array.IndexOf(Classes, m.Classification), 7 => m.Depth, _ => i
            };
        }
        var indices = Enumerable.Range(0, _results.Count);
        _rowMap = (desc ? indices.OrderByDescending(Key) : indices.OrderBy(Key)).ToArray();
        grid.CurrentCell = null;
        grid.FirstDisplayedScrollingRowIndex = 0;
        if (_selected >= 0) grid.Rows[Array.IndexOf(_rowMap, _selected)].Selected = true;
        grid.Invalidate();
    }

    private void SelectMove(int index)
    {
        if ((uint)index >= _results.Count) return;
        int row = Array.IndexOf(_rowMap, index);
        if (row < 0) return;
        _selected = index;
        if (row < _movesGrid.FirstDisplayedScrollingRowIndex ||
            row >= _movesGrid.FirstDisplayedScrollingRowIndex + _movesGrid.DisplayedRowCount(false))
            ScrollTo(row - _movesGrid.DisplayedRowCount(false) / 2);
        _movesGrid.CurrentCell = _movesGrid[2, row];
        _movesGrid.Rows[row].Selected = true;
        _summary.Invalidate();
        _chart.Invalidate();
        if (!_analysisRunning) MoveSelected?.Invoke(_results[index]);
    }
}
