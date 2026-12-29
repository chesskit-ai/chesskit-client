using StudioButton = ChessKit.AnalysisBoardForm.StudioButton;

namespace ChessKit;

internal static class ReviewSizing
{
    internal static Size Fit(Rectangle area, Size minimum, Size saved, int dpi)
    {
        int maxH = Math.Max(minimum.Height, (int)(area.Height * .94));
        int maxW = Math.Max(minimum.Width, (int)(area.Width * .94));
        int h = Math.Clamp(saved.Height > 0 ? saved.Height : 874 * dpi / 96, minimum.Height, maxH);
        int w = saved.Width > 0 ? saved.Width : Math.Min(1300 * dpi / 96, (int)(h * 1.56));
        return new Size(Math.Clamp(w, minimum.Width, maxW), h);
    }
}

internal sealed class GameCoachReportForm : Form
{
    private readonly AnalysisBoardForm _practice = new(true);
    private readonly AppSettingsManager _settings = new(Path.Combine(AppContext.BaseDirectory, "settings.ini"));
    private readonly List<GameAnalysisMoveResult> _moves;
    private readonly Action<int> _activate;
    private readonly StudioSelector _filter = new(), _moment = new();
    private readonly Panel _timeline = new() { Cursor = Cursors.Hand, AccessibleName = "Move quality timeline" };
    private readonly ToolTip _tips = new();
    private readonly Label _counter=new() { TextAlign=ContentAlignment.MiddleCenter };
    private readonly Font _heading = new("Segoe UI", 15, FontStyle.Bold);
    private readonly Font _body = new("Segoe UI Semibold", 10);
    private readonly Font _small = new("Segoe UI", 9);
    private readonly Label _title = new(), _players = new(), _prompt = new(), _reason = new(), _sequence = new();
    private readonly StudioButton _windows, _prev, _next, _continue, _flip, _link, _reset, _played, _best, _step, _overview;
    private static readonly Color Ink = Color.FromArgb(236,240,244), Mint = Color.FromArgb(113,226,190),
        Field = Color.FromArgb(43,48,57), Muted = Color.FromArgb(172,185,203), Blue = Color.FromArgb(153,182,255);
    private static readonly string[] Forward = IconRenderer.Paths.ChevronRight;
    private readonly int[] _critical;
    private int[] _choices = [];
    private string[] _line = [];
    private int _index, _stepIndex;
    private bool _changing, _replaying, _flipped, _showingSolution;
    private readonly HashSet<int> _solved = new();
    private CancellationTokenSource? _checking;
    private bool Drilling => _filter.SelectedIndex is 4 or 5;
    private GameAnalysisMoveResult Current => _moves[_index];

    public GameCoachReportForm(GameAnalysisRequest game, List<GameAnalysisMoveResult> moves, string engine, int depth,
        int selected, Action<int> activate)
    {
        _moves = moves;
        _activate = activate;
        Text = "ChessKit  |  Coach Report";
        StartPosition = FormStartPosition.CenterParent;
        StudioVisual.Apply(this,StudioVisual.Coach,IconRenderer.Paths.Coach);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(19,21,25);
        ForeColor = Ink;
        var settings = _settings.Load();
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize = new Size(Math.Min(S(890), area.Width), Math.Min(S(645), area.Height));
        var saved = new Size(settings.GameCoachWindowWidth, settings.GameCoachWindowHeight);
        Size = ReviewSizing.Fit(area, MinimumSize, settings.GameCoachDefaultSizeVersion < 3 ? Size.Empty : saved, DeviceDpi);

        _critical = Enumerable.Range(0, moves.Count).Where(i => moves[i].IsKeyMoment)
            .OrderByDescending(i => moves[i].ChanceDrop).ToArray();
        void LabelStyle(Label l, Font f, Color color, string text = "")
        {
            l.Font = f;
            l.ForeColor = color;
            l.Text = text;
            l.UseMnemonic = false;
            l.AutoEllipsis = true;
            l.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(l);
        }
        LabelStyle(_title, _heading, Ink, "Coach report");
        LabelStyle(_counter,_body,StudioVisual.Coach);
        _counter.TextAlign=ContentAlignment.MiddleCenter;
        _counter.BackColor=Color.FromArgb(43,38,64);
        LabelStyle(_players, _small, Muted, $"{game.WhiteName}  vs  {game.BlackName}    /    {engine}  D{depth}");
        LabelStyle(_prompt, _body, Mint);
        LabelStyle(_reason, _body, Ink);
        LabelStyle(_sequence, _small, Muted);

        StudioButton Tool(string text, string[]? paths, string name, Action action)
        {
            var b = new StudioButton { IconPaths = paths, WithCaption = text.Length > 0, BackColor = Field,
                ForeColor = Ink, Font = _body, Text = text, AccessibleName = name, Cursor = Cursors.Hand };
            _tips.SetToolTip(b, name);
            b.Click += (_, _) => action();
            Controls.Add(b);
            return b;
        }
        _windows=StudioVisual.Switcher(this,_tips);
        _prev = Tool("", ["m15 18-6-6 6-6"], "Previous position", () => _moment.SelectedIndex--);
        _next = Tool("", Forward, "Next position", () => _moment.SelectedIndex++);
        _continue = Tool("Skip", Forward, "Continue through the selected positions", SkipMistake);
        _continue.BackColor=StudioVisual.Coach; _continue.ForeColor=BackColor;
        _flip = Tool("", IconRenderer.Paths.ArrowUpDown, "Flip board", () => { _flipped = !_flipped; _practice.FlipPractice(); });
        _link = Tool("", IconRenderer.Paths.BarChart, "Select in Game Analysis", ReturnToReport);
        _reset = Tool("", ["M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8", "M3 3v5h5"],
            "Retry this position", ResetPosition);
        _overview = Tool("", IconRenderer.Paths.List, "Training summary for both players", Overview);
        _played = Tool("Played", null, "Replay the game move and the engine response", () => Compare(false));
        _best = Tool("Best line", null, "Review the engine alternative", () => Compare(true));
        _step = Tool("Step line", Forward, "Play the next engine reply", Advance);
        foreach (var box in new[] { _filter, _moment })
        {
            box.Font = _body;
            box.BackColor = Field;
            box.ForeColor = Ink;
            box.DropDownHeight = S(290);
            Controls.Add(box);
        }
        _filter.AccessibleName = "Positions";
        _moment.AccessibleName = "Game moment";
        _filter.Items.AddRange(["Key moments", "All moves", "White", "Black", "White errors", "Black errors"]);
        _filter.SelectedIndexChanged += (_, _) => Filter();
        _moment.SelectedIndexChanged += (_, _) =>
        {
            if (_changing || _moment.SelectedIndex < 0) return;
            _index = _choices[_moment.SelectedIndex];
            _prev.Enabled = _moment.SelectedIndex > 0;
            _next.Enabled = _moment.SelectedIndex + 1 < _choices.Length;
            _flipped = !Current.IsWhiteMove;
            RefreshProgress();
            _timeline.Invalidate();
            ResetPosition();
        };
        _timeline.Paint += (_, e) =>
        {
            int w = _timeline.Width, h = _timeline.Height;
            for (int i = 0; i < _moves.Count; i++)
            {
                var m = _moves[i];
                int left = w * i / _moves.Count, right = w * (i + 1) / _moves.Count;
                var color = _solved.Contains(i)?Mint:GameAnalysisForm.GetClassificationColor(m.Classification);
                using var brush = new SolidBrush(Color.FromArgb(i == _index ? 255 : 160, color));
                int bar = i == _index ? h : m.IsKeyMoment ? h * 2 / 3 : h / 3;
                e.Graphics.FillRectangle(brush, left, h - bar, Math.Max(1, right - left - 2), bar);
            }
        };
        int Hit(int x) => Math.Clamp(x * _moves.Count / Math.Max(1, _timeline.Width), 0, _moves.Count - 1);
        _timeline.MouseMove += (_, e) =>
        {
            int index = Hit(e.X);
            if (Equals(_timeline.Tag, index)) return;
            _timeline.Tag = index;
            var m = _moves[index];
            _tips.SetToolTip(_timeline, $"{m.MoveNumber}. {(m.IsWhiteMove ? "White" : "Black")}  /  {m.Classification}");
        };
        _timeline.MouseClick += (_, e) =>
        {
            int i = Hit(e.X);
            if (Drilling && !_choices.Contains(i)) return;
            if (!_choices.Contains(i)) _filter.SelectedIndex = 1;
            _moment.SelectedIndex = Array.IndexOf(_choices, i);
        };
        Controls.Add(_timeline);
        Controls.Add(_practice);
        _practice.ReportPositionChanged += ply =>
        {
            if (_replaying) return;
            _checking?.Cancel();
            if (ply == 0) { ShowPrompt(); return; }
            _step.Enabled = false;
            _played.BackColor = _best.BackColor = Field;
            _practice.SetVerdict(null);
            if (ply == 1 && _best.Enabled) { CheckTry(); return; }
            _practice.DrillLesson(null);
            _prompt.Text = "Your variation";
            _sequence.Text = "";
            _reason.Text = "Compare your idea with the game or explore the reply on the board.";
        };
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => Arrange();
        Shown += (_, _) =>
        {
            Arrange();
            if (_filter.SelectedIndex < 0) StartReview(null, selected);
            _practice.Show();
        };
    }

    private int S(int n) => Dpi.Scale(this,n);

    internal void StartReview(bool? side, int selected)
    {
        _index = side.HasValue ? _critical.Where(i => _moves[i].IsWhiteMove == side.Value && !_solved.Contains(i))
            .Order().FirstOrDefault(-1) : selected >= 0 ? selected : _critical.FirstOrDefault();
        int filter = side.HasValue ? (side.Value ? 4 : 5) : _critical.Contains(_index) ? 0 : 1;
        if (_filter.SelectedIndex == filter) Filter();
        else _filter.SelectedIndex = filter;
    }

    private string ProgressText() =>
        $"{_moment.SelectedIndex + 1} / {_choices.Length}    /    {_choices.Count(_solved.Contains)} solved";

    private void ReturnToReport()
    {
        _checking?.Cancel();
        _activate(_index);
        WindowState = FormWindowState.Minimized;
        Owner?.Activate();
    }

    private bool AllSolved => _choices.Length > 0 && _choices.All(_solved.Contains);

    private void RefreshProgress()
    {
        if(_moment.SelectedIndex<0)return;
        _counter.Text=$"{_moment.SelectedIndex+1} / {_choices.Length}";
        _tips.SetToolTip(_counter,ProgressText());
        _continue.Text=AllSolved ? "Finish" : (_next.Enabled ? _solved.Contains(_index)||_showingSolution ? "Next moment" : "Skip moment" :
            NextUnsolved()>=0 ? "Revisit" : "Finish");
        _continue.AccessibleName=_continue.Text;
        _timeline.Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Control? focus=ActiveControl;
        while(focus is ContainerControl c && c.ActiveControl!=null)focus=c.ActiveControl;
        if(focus is not (TextBoxBase or ComboBox) && keyData is Keys.Left or Keys.Right)
        {
            var button=keyData==Keys.Left?_prev:_next;
            if(button.Enabled)button.PerformClick();
            return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }

    private int NextUnsolved()
    {
        int next=Array.FindIndex(_choices,_moment.SelectedIndex+1,i=>!_solved.Contains(i));
        if(next<0&&_solved.Contains(_index)) next=Array.FindIndex(_choices,0,_moment.SelectedIndex,i=>!_solved.Contains(i));
        return next;
    }

    private void SkipMistake()
    {
        int next = AllSolved ? -1 : _next.Enabled?_moment.SelectedIndex+1:NextUnsolved();
        if (next < 0) ReturnToReport();
        else _moment.SelectedIndex = next;
    }

    private string PlayedLabel => $"{Current.MoveNumber}{(Current.IsWhiteMove ? "." : "...")} {Current.MoveText} was played";

    private void ShowDrill(string title, string text, string arrow = "", bool solution = false, bool checking = false, bool correct = false)
    {
        RefreshProgress();
        if (correct)
        {
            _practice.DrillLesson(new(title,text,$"{_filter.Text}    {_counter.Text}",
                $"{_choices.Count(_solved.Contains)} solved","Try again",ResetPosition,_continue.Text,SkipMistake,arrow,false));
            return;
        }
        if (!Drilling)
        {
            string progress=$"{_filter.Text}    {_counter.Text}";
            _practice.DrillLesson(new(title, text, progress, $"{_choices.Count(_solved.Contains)} solved",
                checking ? "Cancel" : "Try again", ResetPosition, "Best line", () => Compare(true), arrow, solution));
            return;
        }
        bool solved = _solved.Contains(_index);
        bool retry = solution || (solved && arrow.Length == 0) || checking || !_best.Enabled;
        string side = Current.IsWhiteMove ? "White" : "Black";
        string next = solution || solved ? "Best line" : "Played line";
        _practice.DrillLesson(new(title, text, $"{side} mistakes   {_moment.SelectedIndex + 1} / {_choices.Length}",
            $"{_choices.Count(_solved.Contains)} solved", checking ? "Cancel" : retry ? "Try again" : "View solution",
            retry ? ResetPosition : RevealSolution, next, () => Compare(solution || solved), arrow, solution));
    }

    private void RevealSolution()
    {
        ResetPosition();
        var m = Current;
        var (line, idea) = AnalysisBoardForm.DescribeLine(m.FenBefore, m.BestMove, m.ReviewLine.Skip(1));
        if (line.Length == 0) { _reason.Text = "No legal continuation available for this move."; return; }
        _line = line;
        _showingSolution = true;
        _prompt.Text = PlayedLabel;
        _step.Enabled = true;
        _reason.Text = "Step through the solution or try the position again.";
        _tips.SetToolTip(_reason, idea);
        ShowDrill("Solution: " + line[0], idea, line[0], solution: true);
    }

    private async void CheckTry()
    {
        var m = Current;
        string san = _practice.PracticeMove;
        static string Normal(string text) => text.Trim().TrimEnd('+', '#', '!', '?').Replace('0','O');
        bool best = Normal(san) == Normal(m.BestMove);
        bool original = Normal(san) == Normal(m.MoveText);
        var replies = best ? m.ReviewLine.Skip(1).ToArray() : m.ReplyLine;
        using var source = new CancellationTokenSource();
        _checking = source;
        try
        {
            bool correct = best || san.EndsWith('#');
            if (!correct && (!original || !m.IsKeyMoment))
            {
                _prompt.Text = $"Checking {san}...";
                ShowDrill("Checking your move", "Testing your candidate against the strongest reply.", checking: true);
                _reason.Text = "Comparing your line with a fresh local Stockfish search.";
                var check = await _practice.CheckPracticeMove(m.FenBefore, source.Token);
                if (source.IsCancellationRequested || IsDisposed) return;
                if (check == null)
                {
                    _prompt.Text = "Alternative not verified";
                    ShowDrill(_prompt.Text, "Compare the recorded best line or try another move.");
                    _reason.Text = "Local Stockfish was unavailable. Compare the best line or retry this position.";
                    return;
                }
                (correct, replies) = check.Value;
            }
            var (line, idea) = AnalysisBoardForm.DescribeLine(m.FenBefore, san, replies);
            if (original && !correct) idea = AnalysisBoardForm.ExplainError(m, idea);
            _practice.SetVerdict(correct);
            if (correct) _solved.Add(_index);
            _prompt.ForeColor = correct ? Mint : Color.FromArgb(255,130,130);
            _prompt.Text = correct ? AllSolved ? "Review complete" : best ? "Best move found" : "Sound alternative"
                : original ? "That was the game move. Try again." : "Try a stronger move";
            _sequence.Text = ProgressText();
            ShowDrill(correct ? best ? "Best move found" : "Sound alternative" : original ? "Find a different plan" : "Look for a stronger move", idea, correct:correct);
            _reason.Text = correct ? AllSolved ? "All positions solved. Finish to return to Game analysis." :
                _continue.Text == "Revisit" ? "Revisit a position you skipped." :
                line.Length > 1 ? "Step through the reply or move to the next position." : "Compare the played move or continue to the next position." :
                "Retry from the same position or compare the played move with the best line.";
            _tips.SetToolTip(_reason, idea);
            _line = line;
            _stepIndex = 1;
            _step.Enabled = line.Length > 1;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (!IsDisposed && !source.IsCancellationRequested)
            {
                _prompt.Text = "Move not verified";
                ShowDrill(_prompt.Text, "Retry or compare the recorded line.");
                _reason.Text = "Retry or compare the recorded line.";
            }
        }
        finally { if (_checking == source) _checking = null; }
    }

    private void Filter()
    {
        int filter = _filter.SelectedIndex;
        _choices = filter == 0 ? _critical.Order().ToArray() : Enumerable.Range(0, _moves.Count)
            .Where(i => filter == 1 || (_moves[i].IsWhiteMove == (filter is 2 or 4) &&
                (!Drilling || _moves[i].IsKeyMoment))).ToArray();
        _changing = true;
        _moment.SelectedIndex = -1;
        _moment.Items.Clear();
        foreach (int i in _choices)
        {
            var m = _moves[i];
            _moment.Items.Add($"{m.MoveNumber}{(m.IsWhiteMove ? "." : "...")} {m.Classification}");
        }
        _changing = false;
        if (_choices.Length == 0)
        {
            _filter.SelectedIndex = 1;
            return;
        }
        _moment.SelectedIndex = Math.Max(0, Array.IndexOf(_choices, _index));
        Arrange();
    }

    private void ResetPosition()
    {
        _checking?.Cancel();
        _line = [];
        _showingSolution = false;
        RefreshProgress();
        _stepIndex = 0;
        _practice.DrillLesson(null);
        _practice.PracticePosition(Current.FenBefore, _flipped);
        ShowPrompt();
    }

    private void Overview()
    {
        _checking?.Cancel();
        if (_overview.BackColor != Field) { ResetPosition(); return; }
        _overview.BackColor = Color.FromArgb(35,81,73);
        _prompt.Text = "Training focus";
        _sequence.Text = $"{_critical.Length} key moments   /   {_moves.Count(m => m.Classification == "Book")} book moves";
        string Focus(bool white)
        {
            string player = white ? "White" : "Black";
            var misses = _critical.Select(i => _moves[i]).Where(m => m.IsWhiteMove == white).ToList();
            if (misses.Count == 0) return $"{player}: No major loss outside theory. Replay a move and predict the reply.";
            var top = misses[0];
            string topic = top.MateAfterForMover < 0 ? "king safety and escape squares"
                : MoveInsightExtractor.Extract(top).CoachPhrase;
            return $"{player}: {misses.Count} to review. Start at move {top.MoveNumber} with {topic}.";
        }
        _reason.Text = Focus(true) + Environment.NewLine + Focus(false);
        _tips.SetToolTip(_reason, _reason.Text);
    }

    private void ShowPrompt()
    {
        _overview.BackColor = Field;
        _best.Enabled = Current.BestMove is not ("" or "-");
        _step.Enabled = false;
        _played.BackColor = _best.BackColor = Field;
        _tips.SetToolTip(_reason, "");
        _prompt.ForeColor = Mint;
        _prompt.Text = PlayedLabel;
        _reason.Text = Current.Classification switch
        {
            "Blunder" when Current.MateAfterForMover != null => "There is a mating threat here. Find a move that keeps your king safe.",
            "Blunder" => "Before you commit, check what your opponent can take or attack with tempo.",
            "Miss" => "Look for a forcing sequence. What is the strongest reply to your first choice?",
            "Book" => "Which move fits the opening plan? Try it on the board.",
            _ => "Try your candidate on the board, then compare it with the game."
        };
        _sequence.Text = $"{ProgressText()}   /   {Current.Classification}";
        if (Drilling)
        {
            string question = Current.MateAfterForMover < 0 ? "Can you prevent the mating sequence?" :
                Current.MateIn > 0 ? "Your opponent has a vulnerable king. Can you force mate?" :
                (Current.Topics & 4) != 0 ? "Which response to the check leaves the least counterplay?" :
                $"Find a better move for {(Current.IsWhiteMove ? "White" : "Black")}.";
            ShowDrill(PlayedLabel, question, Current.MoveText);
            _reason.Text = Current.Classification + " for " + (Current.IsWhiteMove ? "White." : "Black.");
        }
    }

    private void Compare(bool best)
    {
        ResetPosition();
        var m = Current;
        var (line, idea) = AnalysisBoardForm.DescribeLine(m.FenBefore, best ? m.BestMove : m.MoveText,
            best ? m.ReviewLine.Skip(1) : m.ReplyLine);
        if (line.Length == 0) { _reason.Text = "No legal continuation available for this move."; return; }
        if (!best) idea = AnalysisBoardForm.ExplainError(m, idea);
        _line = line;
        (best ? _best : _played).BackColor = Color.FromArgb(35,81,73);
        _prompt.ForeColor = best ? Mint : Blue;
        _prompt.Text = best ? "Engine line" : "Game move";
        _reason.Text = idea.Length == 0 ? line[0] : idea;
        _tips.SetToolTip(_reason, _reason.Text);
        if (Drilling) _reason.Text = best ? "Step through the defence, then try the position again." :
            "Compare the reply with the best line or retry the original position.";
        Advance();
    }

    private void Advance()
    {
        if (_stepIndex >= _line.Length) return;
        _practice.SetVerdict(null);
        _practice.DrillLesson(null);
        _replaying = true;
        try
        {
            if (!_practice.PracticePly(_line[_stepIndex])) { ResetPosition(); return; }
            _stepIndex++;
        }
        finally { _replaying = false; }
        _step.Enabled = _stepIndex < _line.Length;
        _sequence.Text = $"{_stepIndex} / {_line.Length}    {string.Join("    ", _line)}";
        if (Drilling) ShowDrill(_showingSolution ? "Solution: " + _line[0] : _prompt.Text,
            _tips.GetToolTip(_reason) ?? _reason.Text, solution: _showingSolution);
    }

    private void Arrange()
    {
        if (WindowState == FormWindowState.Minimized) return;
        int pad = S(16), gap = S(8), w = ClientSize.Width, h = ClientSize.Height;
        int right = w - pad;
        void FromRight(Control c, int width, int y)
        {
            right -= S(width);
            c.SetBounds(right, y, S(width), S(34));
            right -= gap;
        }
        int top = S(18);
        FromRight(_windows,36,top);
        FromRight(_link, 36, top);
        FromRight(_flip, 36, top);
        FromRight(_next, 36, top);
        FromRight(_counter, _choices.Length>=100?88:69, top);
        FromRight(_prev, 36, top);
        FromRight(_moment, w<S(1020)?155:195, top);
        FromRight(_filter, 143, top);
        int badge=S(52);
        _title.SetBounds(pad+badge, S(6), right - pad-badge, S(30));
        _players.SetBounds(pad+badge, S(36), right - pad-badge, S(23));
        int bottom = h - S(107);
        _timeline.SetBounds(pad, S(60), w - 2 * pad, S(16));
        _practice.SetBounds(pad, S(87), w - 2 * pad, bottom - S(96));
        right = w - pad;
        FromRight(_continue, 149, bottom + S(4));
        FromRight(_step, 114, bottom + S(4));
        FromRight(_best, 93, bottom + S(4));
        FromRight(_played, 84, bottom + S(4));
        FromRight(_reset, 36, bottom + S(4));
        FromRight(_overview, 36, bottom + S(4));
        _prompt.SetBounds(pad, bottom, right - pad, S(23));
        _sequence.SetBounds(pad, bottom + S(23), right - pad, S(21));
        _reason.SetBounds(pad, bottom + S(44), w - 2 * pad, S(49));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        StudioVisual.Mark(e.Graphics,new Rectangle(S(16),S(12),S(42),S(42)),StudioVisual.Coach,IconRenderer.Paths.Coach);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || WindowState == FormWindowState.Minimized) return;
        var size = WindowState == FormWindowState.Maximized ? RestoreBounds.Size : Size;
        var settings = _settings.Load();
        settings.GameCoachWindowWidth = size.Width;
        settings.GameCoachWindowHeight = size.Height;
        settings.GameCoachDefaultSizeVersion = 3;
        _settings.Save(settings);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            _checking?.Cancel();
            _tips.Dispose();
            _body.Dispose();
            _small.Dispose();
            _heading.Dispose();
        }
        base.Dispose(disposing);
    }
}
