using Chess;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace ChessKit;

public sealed partial class AnalysisBoardForm
{
    private readonly TutorPane _tutor;
    private readonly Button _coachToggle;
    private bool _tutoring;

    private void SyncTutorAvailability()
    {
        _coachToggle.Enabled = !_matchRunning && !_mirrorModeEnabled && BuildLimits.AllowGameAnalysisCoach;
        if (_tutoring && !_coachToggle.Enabled) ToggleTutor();
    }

    private void ToggleTutor()
    {
        if (!_tutoring && !_coachToggle.Enabled) return;
        _tutoring = !_tutoring;
        UpdateAnalysisModeButton(_coachToggle, _tutoring);
        if (!_tutoring)
        {
            _tutor.Stop();
            _bookToggleButton.Enabled = true;
            RefreshBookButton();
        }
        LayoutControls();
        if (_tutoring) _tutor.Observe();
        Invalidate();
    }

    private sealed partial class TutorPane : Panel
    {
        private readonly AnalysisBoardForm _host;
        private readonly System.Windows.Forms.Timer _pulse = new() { Interval = 16 };
        private readonly Stopwatch _elapsed = new();
        private readonly Font _heading = new("Segoe UI", 18f, FontStyle.Bold);
        private readonly Label _turnBanner;
        private readonly Font _turnFont = new("Segoe UI", 14f, FontStyle.Bold);
        private readonly Font _body = new("Segoe UI", 11f);
        private readonly Font _small = new("Segoe UI Semibold", 9f);
        private readonly Color _green = Mint;
        private readonly Color _blue = Color.FromArgb(140, 202, 255);
        private readonly Color _gold = Color.FromArgb(250, 201, 111);
        private readonly Color _muted = Color.FromArgb(182, 187, 196);
        private readonly Panel _content = new();
        private readonly Label _eyebrow, _score, _title, _question, _perspective, _detail, _bookText;
        private readonly Button _hint, _another, _book, _retry;
        private readonly Button _drillAction, _drillNext;
        private readonly ComboBox _level = CreateSelectorComboBox();
        private readonly Label _levelCaption;
        private readonly TextBox _line = new();
        private readonly Button _verify;
        private Calculation? _exercise;
        private string? _firstLine;
        private readonly List<LineReview> _reviews = [];
        private int _selectedReview, _planIndex;
        private bool _mapVisible;
        private Lesson? _planHint;
        private readonly Button _watch, _counter, _revise, _map, _nextPlan;
        private readonly Label _method;
        private CancellationTokenSource? _checking;
        private bool _finished;
        private int _preview = -1;
        private int Level => _level.SelectedIndex;
        private readonly HashSet<string> _solved = new();
        private readonly Dictionary<string, int> _practice = new();
        private readonly Button[] _compare;
        private string? _retryTheme;
        private bool _revealed;
        private readonly Label _compareTitle, _note;
        private readonly Button _yes, _no;
        private bool? _guess;
        private CancellationTokenSource? _work;
        private LessonSet? _set;
        private Lesson? _challenge;
        private Attempt? _last;
        private string? _quickMove;
        private string _currentFen = "";
        private string _reviewFen = "";
        private string _previousTheme = "";
        private int _step;
        private bool _showBook = true;
        private string _openingMove = "";
        private int _returnIndex;
        private int _lessonIndex;
        private bool _ready;

        public TutorPane(AnalysisBoardForm host)
        {
            _host = host;
            Visible = false;
            DoubleBuffered = AutoScroll = true;
            BackColor = Surface;
            ForeColor = Color.FromArgb(239, 241, 245);
            Controls.Add(_content);
            Label TextBlock(Font font, Color ink)
            {
                var label = new Label { ForeColor = ink, Font = font, UseMnemonic = false, AutoSize = false };
                _content.Controls.Add(label);
                return label;
            }
            Button Action(string caption, Action handler)
            {
                var b = CreateButton(caption, (_, _) => handler());
                b.Font = _small;
                b.FlatAppearance.BorderSize = 0;
                _content.Controls.Add(b);
                return b;
            }
            _turnBanner = TextBlock(_turnFont, Ink);
            _turnBanner.TextAlign = ContentAlignment.MiddleLeft;
            _turnBanner.Padding = new Padding(Dpi.Scale(this,52),0,0,0);
            _turnBanner.Paint += (_,e) =>
            {
                using var accent = new SolidBrush(_turnBanner.ForeColor);
                e.Graphics.FillRectangle(accent,0,0,Dpi.Scale(this,4),_turnBanner.Height);
                var white = _host._board.Turn == PieceColor.White;
                if (_host._verdict is not null) white = !white;
                int icon = Dpi.Scale(this,32);
                if (_host._pieceImages.TryGetValue(white?'K':'k',out var king))
                {
                    var r = new Rectangle(Dpi.Scale(this,12),(_turnBanner.Height-icon)/2,icon,icon);
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using var tile = new SolidBrush(white?Color.FromArgb(95,117,142):Color.FromArgb(183,204,227));
                    e.Graphics.FillEllipse(tile,r);
                    e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    r.Inflate(-Dpi.Scale(this,3),-Dpi.Scale(this,3));
                    e.Graphics.DrawImage(king,r);
                }
            };
            _eyebrow = TextBlock(_small, _green);
            _score = TextBlock(_small, _muted);
            _score.TextAlign = ContentAlignment.TopRight;
            _title = TextBlock(_heading, ForeColor);
            _question = TextBlock(_body, ForeColor);
            _levelCaption = TextBlock(_small, _muted);
            _levelCaption.Text = "Training";
            _level.Items.AddRange(["Beginner   /   Find a move", "Club   /   Read the reply",
                "Advanced   /   Explain a move", "Expert   /   Calculate 3 plies", "Master   /   Compare 2 lines"]);
            _level.AccessibleName = "Coaching level";
            _level.SelectedIndex = 1;
            _level.SelectedIndexChanged += (_, _) =>
            {
                if (!_ready || !_host._tutoring) return;
                ResetCalculation();
                _guess = null;
                _step = 0;
                _preview = -1;
                _pulse.Stop();
                AutoScrollPosition = Point.Empty;
                Render();
                _host.Invalidate(_host._boardRect);
            };
            _level.SelectionChangeCommitted += (_, _) =>
            {
                var settings = _host._appSettingsManager.Load();
                settings.AnalysisBoardCoachLevel = Level;
                _host._appSettingsManager.Save(settings);
            };
            _line.BackColor = Field;
            _line.ForeColor = ForeColor;
            _line.BorderStyle = BorderStyle.FixedSingle;
            _line.Font = _body;
            _line.PlaceholderText = "SAN or coordinates";
            _line.AccessibleName = "Calculated variation";
            _line.MaxLength = 100;
            _line.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                VerifyLine();
            };
            _content.Controls.AddRange([_level, _line]);
            _verify = Action("Check line", VerifyLine);
            _drillAction = Action("", () => _drill?.Primary());
            _drillNext = Action("", () => _drill?.Next());
            _watch = Action("Play your line", () => ReplayReview(false));
            _counter = Action("Play alternative", () => ReplayReview(true));
            _revise = Action("Edit line", Revise);
            _method = TextBlock(_small, _muted);
            _games = Action("Compare games", ToggleGames);
            _contrast = Action("", () => { _showContrast = !_showContrast; Render(); _host.Invalidate(_host._boardRect); });
            _replayGame = Action("Replay game", ReplayGame);
            _sourceGame = Action("Open on Lichess", OpenGame);
            Button GameChoice()
            {
                Button? button = null;
                button = Action("", () => { if (button?.Tag is PlayedGame game) SelectGame(game); });
                return button;
            }
            _gameTitles = ScanTitles.Select(_ => GameChoice()).ToArray();
            _playedMoves = [GameChoice(), GameChoice()];
            _scan = Action("Guided scan", ToggleTour);
            _expand = Action("Why?", () => { _expanded = !_expanded; _playing = false; Render(); });
            _predict = [Action("", () => PickReply(0)), Action("", () => PickReply(1))];
            _lenses = LensNames.Select((name, i) => Action(name, () => StartLens(i))).ToArray();
            for (int i = 0; i < _lenses.Length; i++)
                _lenses[i].AccessibleName = LensNames[i];
            _backStep = Action("Previous", () => SetScene(_scene - 1, false));
            _playScan = Action("Play", PauseScan);
            _forwardStep = Action("Next", () => SetScene(_scene + 1, false));
            _inspectA = Action("", () => InspectCandidate(0));
            _inspectB = Action("", () => InspectCandidate(1));
            _dataLabel = TextBlock(_small, _green);
            _tourClock.Tick += (_, _) => TickTour();
            _map = Action("Show squares", ToggleMap);
            _nextPlan = Action("Next plan", NextPlan);
            _nextPlan.AccessibleName = "Cycle through positional plans";
            VisibleChanged += (_, _) =>
            {
                if (!Visible && _checking != null) ResetCalculation();
                if (!Visible && (_scanning || _loadingTour != null)) EndTour(true);
                if (Visible && _ready && _host._tutoring) Render();
            };
            _perspective = TextBlock(_body, _muted);
            _detail = TextBlock(_body, _blue);
            _hint = Action("Hint", Hint);
            _another = Action("New idea", Another);
            _retry = Action("Try again", Retry);
            _book = Action("Opening book", ToggleBook);
            _bookText = TextBlock(_small, _muted);
            _compareTitle = TextBlock(_small, _muted);
            _yes = Action("Yes", () => Guess(true));
            _no = Action("No", () => Guess(false));
            _note = TextBlock(_body, _blue);
            _compare = Enumerable.Range(0, 3).Select(i => Action("", () => Compare(i))).ToArray();
            _pulse.Tick += (_, _) =>
            {
                _host.Invalidate(_host._boardRect);
                if (_elapsed.ElapsedMilliseconds > 680) _pulse.Stop();
            };
            _ready = true;
            Resize += (_, _) =>
            {
                Arrange();
                if (HorizontalScroll.Visible && IsHandleCreated)
                    BeginInvoke(() => { if (!IsDisposed) PerformLayout(); });
            };
        }

        public void SetLevel(int value) => _level.SelectedIndex = Math.Clamp(value, 0, _level.Items.Count - 1);

        public void ToggleBook()
        {
            if (_set?.Book == null) return;
            _selectedGame = null;
            _showBook = !_showBook;
            _preview = -1;
            _host.Invalidate(_host._boardRect);
            Render();
        }

        private DrillPrompt? _drill;
        private Move? _drillMove;

        public void SetDrill(DrillPrompt? prompt)
        {
            _drill = prompt;
            // Resolve SAN on the original position, not on each repaint or after the reply.
            _drillMove = prompt is { Arrow.Length: > 0 } && _host._historyIndex == 0
                ? ResolveMoveTokenForBoard(_host._board, prompt.Arrow) : null;
            AutoScrollPosition = Point.Empty;
            if (_ready) Render();
            _host.Invalidate(_host._boardRect);
        }

        public void Stop()
        {
            ResetCalculation();
            _preview = -1;
            _work?.Cancel();
            _work = null;
            _pulse.Stop();
            _matches = [];
            _currentFen = _reviewFen = "";
            _set = null;
            _challenge = null;
            _last = null;
            _step = 0;
            _retryTheme = _quickMove = null;
        }

        public async void Observe()
        {
            string fen = _host._board.ToFen();
            if (fen == _currentFen) return;
            string? quick = _quickMove;
            _quickMove = null;
            bool reviewed = _reviewFen == fen && _last != null;
            if (!reviewed)
            {
                _last = null;
                _challenge = null;
                _reviewFen = "";
            }
            _matches = [];
            _currentFen = fen;
            _guess = null;
            AutoScrollPosition = Point.Empty;
            _revealed = false;
            _step = 0;
            _set = null;
            _pulse.Stop();
            _work?.Cancel();
            ResetCalculation();
            _preview = -1;
            using var work = _work = new CancellationTokenSource();
            var token = work.Token;
            var history = _host._history;
            int limit = BuildLimits.OpeningBookMoveLimit;
            int index = _host._historyIndex - 1;
            string? previous = index >= 0 ? history[index].Fen : null;
            string played = index >= 0 ? StripResultSuffix(history[index + 1].MoveText) : "";
            try
            {
                var pending = Task.Run(() =>
                {
                    var set = PositionTutor.Read(fen, limit, token);
                    var prior = previous == null || quick == null || set.Book != null ? null : PositionTutor.Read(previous, 0, token);
                    string explanation = previous != null && set.Book != null
                        ? PositionTutor.LastMove(previous, fen, played) : "";
                    PlayedGame[] games = [];
                    try { games = PositionTutor.GamesAt(fen, token); }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or System.Text.Json.JsonException)
                    {
                        Debug.WriteLine($"Coach games: {ex.Message}");
                    }
                    return (set, prior, explanation, games);
                }, token);
                if (await Task.WhenAny(pending, Task.Delay(100, token)).ConfigureAwait(false) != pending)
                    await OnBoard(token, () => { if (!pending.IsCompleted) Render(); });
                var result = await pending.ConfigureAwait(false);
                await OnBoard(token, () =>
                {
                    if (_currentFen != fen || _work != work) return;
                    _work = null;
                    _matches = result.games;
                    _set = result.set;
                    _openingMove = result.explanation;
                    if (_set.Book != null)
                    {
                        _last = null;
                        _challenge = null;
                        _reviewFen = "";
                        _retryTheme = null;
                        Render();
                        return;
                    }
                    // Free play can outrun the lesson. Explain the latest move without
                    // awarding a challenge the student never saw.
                    if (result.prior != null && quick != null)
                    {
                        RecordFreeMove(result.prior, quick, index, fen);
                        reviewed = _last != null;
                    }
                    if (!reviewed) Choose();
                    Render();
                });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"Board coach: {ex}");
                await OnBoard(token, () =>
                {
                    if (_work != work) return;
                    _work = null;
                    _last = null;
                    _challenge = null;
                    Render();
                    if (_drill != null) return;
                    _title.Text = "Lesson unavailable";
                    _question.Text = "Try another position.";
                    _currentFen = "";
                    Arrange();
                });
            }
        }

        // The form can also run under a custom message pump without a WinForms
        // synchronization context. Always post results to the owning window.
        private async Task OnBoard(CancellationToken token, Action update)
        {
            if (token.IsCancellationRequested) return;
            try
            {
                await _host.InvokeAsync(() =>
                {
                    if (!token.IsCancellationRequested && !IsDisposed && _host._tutoring) update();
                }, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (InvalidOperationException) when (_host.IsDisposed || !_host.IsHandleCreated) { }
        }

        private void Choose()
        {
            _lessonIndex = 0;
            if (_set == null || _set.Lessons.Count == 0) { _challenge = null; return; }
            var lessons = _set.Lessons;
            if (_retryTheme != null)
            {
                _lessonIndex = Math.Max(0, lessons.FindIndex(l => l.Idea.Title == _retryTheme));
                _retryTheme = null;
            }
            else if (lessons.Count > 1 && lessons[0].Idea.Priority < 100)
            {
                // In quiet positions, revisit missed ideas and give familiar ones a rest.
                // Keep forcing tactics, checks and explicit retries in their original order.
                string position = NormalizeFenForRepetition(_set.Fen);
                int Score(Idea topic) => topic.Priority
                    - (_solved.Contains(position + "|" + topic.Title) ? 70 : 0)
                    - (topic.Title == _previousTheme ? 18 : 0)
                    - 7 * _practice.GetValueOrDefault(topic.Title);
                for (int i = 1; i < lessons.Count; i++)
                    if (lessons[i].Example.Risk.Length == 0 &&
                        Score(lessons[i].Idea) > Score(lessons[_lessonIndex].Idea))
                        _lessonIndex = i;
            }
            _challenge = lessons[_lessonIndex];
            _previousTheme = _challenge.Idea.Title;
        }

        private void RecordFreeMove(LessonSet set, string uci, int index, string fen)
        {
            _last = set.Attempts.FirstOrDefault(a => a.Uci == uci);
            if (_last == null) return;
            _challenge = new Lesson(_last.Ideas.MaxBy(i => i.Priority)!, _last);
            _returnIndex = index;
            _reviewFen = fen;
        }

        public void Review(Move move)
        {
            string uci = ToUciMove(move);
            if (_host._historyIndex == 0 || _set?.Book != null) return;
            // A book move is never graded, including the first departure from theory.
            if (_set == null || _set.Fen != _host._history[_host._historyIndex - 1].Fen)
            {
                _quickMove = uci;
                return;
            }
            if (_last != null || _challenge == null)
            {
                RecordFreeMove(_set, uci, _host._historyIndex - 1, _host._board.ToFen());
                return;
            }
            _last = _set.Attempts.FirstOrDefault(a => a.Uci == uci);
            if (_last == null) return;
            _returnIndex = _host._historyIndex - 1;
            _reviewFen = _host._board.ToFen();
            // A free strategic choice is not a solution to a hidden tactical puzzle.
            if (Level >= 2 && _step == 0)
            {
                RecordFreeMove(_set, uci, _host._historyIndex - 1, _host._board.ToFen());
                return;
            }
            string theme = _challenge.Idea.Title;
            int practice = _practice.GetValueOrDefault(theme);
            if (_last.Risk.Length != 0)
                _practice[theme] = Math.Max(-2, practice - 1);
            else if (!_revealed && _last.Ideas.Any(i => i.Title == theme) &&
                _solved.Add(NormalizeFenForRepetition(_set.Fen) + "|" + theme))
                _practice[theme] = Math.Min(3, practice + 1);
        }

        private void Retry()
        {
            if (_set == null || _last == null || _host._historyIndex != _returnIndex + 1 || _reviewFen != _currentFen) return;
            _retryTheme = _challenge?.Idea.Title;
            _host.JumpToHistory(_returnIndex);
        }

        private void Another()
        {
            if (_set == null || _set.Lessons.Count == 0) return;
            ResetCalculation();
            if (_last != null)
            {
                _last = null;
                _reviewFen = "";
                Choose();
            }
            else
            {
                _lessonIndex = (_lessonIndex + 1) % _set.Lessons.Count;
                _challenge = _set.Lessons[_lessonIndex];
                _previousTheme = _challenge.Idea.Title;
            }
            _revealed = false;
            _step = 0;
            _pulse.Stop();
            Render();
            _host.Invalidate(_host._boardRect);
        }

        private void Compare(int index)
        {
            if (_compare[index].Tag is LineReview)
            {
                _selectedReview = index;
                Render();
                return;
            }
            if (_set?.Book != null)
            {
                _preview = index;
                _elapsed.Restart();
                _pulse.Start();
                Render();
                _host.Invalidate(_host._boardRect);
                return;
            }
            if (_compare[index].Tag is not Lesson lesson || _last != null || _set == null) return;
            _challenge = lesson;
            _step = 1;
            Hint();
        }

        private void Hint()
        {
            if (_set == null || _challenge == null) return;
            if (_step == 0 && Level >= 2 && _set.Plans.Length > 0)
            {
                if (_planHint == null) return;
                _challenge = _planHint;
                _mapVisible = false;
            }
            _step = _step == 2 ? 0 : _step + 1;
            if (_step == 2) _revealed = true;
            _elapsed.Restart();
            _pulse.Enabled = _step != 0;
            Render();
            _host.Invalidate(_host._boardRect);
        }

        private static string Counterplay(Attempt move)
        {
            if (move.Risk.Length > 0) return move.Risk;
            if (move.Counter.Length == 0) return "No legal reply.";
            if (move.Follow.Length > 0) return $"After {move.Counter}, you can answer {move.Follow}. Who benefits from the trade?";
            return $"{move.Counter} {move.ReplyIdea}. What would you play next?";
        }

        private void Style(Button b, bool selected, Color color)
        {
            b.BackColor = selected ? color : Field;
            b.ForeColor = selected ? Color.FromArgb(24, 30, 34) : ForeColor;
            b.FlatAppearance.MouseOverBackColor = selected ? ControlPaint.Light(color, .2f) : Color.FromArgb(64, 68, 75);
            b.FlatAppearance.MouseDownBackColor = selected ? ControlPaint.Dark(color, .1f) : Color.FromArgb(45, 48, 53);
        }

        private void ResetCalculation()
        {
            EndTour(true);
            _selectedGame = _compareAgainst = null;
            _checking?.Cancel();
            _checking = null;
            _exercise = null;
            _firstLine = null;
            _reviews.Clear();
            _selectedReview = 0;
            _finished = false;
            _mapVisible = false;
            _planHint = null;
            _planIndex = 0;
            _line.Clear();
        }

        private void ToggleMap()
        {
            _mapVisible = !_mapVisible;
            Render();
            _host.Invalidate(_host._boardRect);
        }

        private void NextPlan()
        {
            if (_set == null || _set.Plans.Length < 2) return;
            _planIndex = (_planIndex + 1) % Math.Min(4, _set.Plans.Length);
            Render();
            _host.Invalidate(_host._boardRect);
        }

        private void ReplayReview(bool alternative)
        {
            if (_reviews.Count == 0) return;
            var review = _reviews[_selectedReview];
            var entries = alternative ? review.Alternative : review.Line;
            if (entries == null) return;
            var replay = new MoveReplay(_host, entries);
            replay.Show(_host.TopLevelControl??_host);
        }

        private void Revise()
        {
            if (_reviews.Count == 0 || _checking != null) return;
            string line = string.Join(" ", _reviews[_selectedReview].Line.Skip(1).Select(e => e.MoveText));
            if (_selectedReview == 0)
            {
                ResetCalculation();
                _host.Invalidate(_host._boardRect);
            }
            else
            {
                _reviews.RemoveAt(1);
                _selectedReview = 0;
                _finished = false;
            }
            Render();
            _line.Text = line;
            _line.Focus();
            _line.SelectAll();
        }

        private async void VerifyLine()
        {
            if (_set == null || _exercise == null || _finished || !_line.Visible || _checking != null || _work != null) return;
            var set = _set;
            var exercise = _exercise;
            string input = _line.Text;
            string? path = LocalReviewEngine();
            using var check = _checking = new CancellationTokenSource();
            var token = check.Token;
            Render();
            void Failed(string message)
            {
                _checking = null;
                Render();
                _note.Text = message;
                _note.ForeColor = _gold;
                Arrange();
                _line.SelectAll();
                _line.Focus();
            }
            try
            {
                var response = await Task.Run(async () =>
                {
                    var (line, message) = PositionTutor.Parse(set, exercise, input);
                    var review = line == null ? null : await PositionTutor.ReviewLine(set, line, path, token).ConfigureAwait(false);
                    return (review, message);
                }, token).ConfigureAwait(false);
                await OnBoard(token, () =>
                {
                    if (_checking != check || _set != set) return;
                    if (response.review == null) { Failed(response.message); return; }
                    _checking = null;
                    if (_mapVisible)
                    {
                        _mapVisible = false;
                        _host.Invalidate(_host._boardRect);
                    }
                    _reviews.Add(response.review);
                    _selectedReview = _reviews.Count - 1;
                    if (exercise.Branches == 2 && _firstLine == null)
                    {
                        _firstLine = response.message;
                        _exercise = null;
                        _line.Clear();
                    }
                    else _finished = true;
                    AutoScrollPosition = Point.Empty;
                    Render();
                    if (!_finished) _line.Focus();
                });
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"Line review: {ex}");
                await OnBoard(token, () => Failed("Could not check the line. Try again."));
            }
        }

        private void ShowReview(LessonSet set)
        {
            _exercise ??= PositionTutor.Exercise(set, Level, _firstLine);
            _line.Visible = _verify.Visible = !_finished;
            _line.Enabled = _verify.Enabled = _checking == null;
            _verify.Text = _checking == null ? "Check line" : "Checking...";
            _detail.Text = _exercise.Prompt;
            if (_reviews.Count == 0)
            {
                if (_last != null) _perspective.Text = "";
                return;
            }

            var current = _reviews[_selectedReview];
            if (_finished)
            {
                _eyebrow.Text = "LINE REVIEW";
                _eyebrow.ForeColor = _blue;
                _title.Text = _reviews.Count == 1 ? "Your calculation" : "Compare plans";
                _question.Text = _reviews.Count == 2 ? PositionTutor.ComparePlans(set.Side, _reviews[0], _reviews[1]) : "";
                _detail.Text = current.Finding;
                _detail.ForeColor = _blue;
                _perspective.Text = string.Join("  ", current.Line.Skip(1).Select(e => e.MoveText));
                if (_reviews.Count == 2)
                {
                    _compareTitle.Text = "Inspect line";
                    for (int i = 0; i < 2; i++)
                    {
                        var button = _compare[i];
                        button.Tag = _reviews[i];
                        button.Text = _reviews[i].Line[1].MoveText;
                        button.Visible = true;
                        Style(button, i == _selectedReview, _blue);
                    }
                }
            }
            else
            {
                _perspective.Text = "First line: " + string.Join("  ", current.Line.Skip(1).Select(e => e.MoveText));
                _question.Text = "";
            }
            _note.ForeColor = _muted;
            _note.Text = (_finished ? "" : current.Finding + "\n") + current.Change;
            _method.Text = current.Method;
            _watch.Visible = true;
            _counter.Visible = current.Alternative != null;
            _counter.Text = current.Alternative?.Take(current.Line.Length).SequenceEqual(current.Line) == true
                ? "Play continuation" : "Play alternative";
            _revise.Visible = _checking == null;
        }

        private static Lesson? RelatedMove(LessonSet set, Plan plan)
        {
            // Keep the hint tied to a highlighted square. A thematic example isn't
            // necessarily the best move; do not invent one if the plan needs preparation.
            var direct = set.Attempts.Where(a => a.Risk.Length == 0 && !RimDevelopment(a) &&
                (plan.Squares.Contains(a.From) || plan.Squares.Contains(a.To)));
            return direct.SelectMany(a => a.Ideas.Select(i => new Lesson(i, a)))
                .OrderByDescending(l => l.Idea.Priority + (plan.Squares.Contains(l.Example.To) ? 20 : 0))
                .FirstOrDefault();
        }

        private void Guess(bool answer)
        {
            if (_last == null || _set == null) return;
            _guess = answer;
            Render();
        }

        private string Quiz(Attempt played)
        {
            if (_set == null) return "";
            string question, explanation;
            bool answer;
            if (played.Replies < 5)
            {
                question = "Is there only one legal reply?";
                answer = played.Replies == 1;
                explanation = answer ? $"Only {played.Counter} works." : $"There are {played.Replies} legal replies.";
            }
            else if (played.Capture.Length > 0 || _returnIndex % 3 == 2)
            {
                question = $"Can {_set.Side} capture the piece on {PositionToSquare(played.To)} immediately?";
                answer = played.Capture.Length > 0;
                explanation = answer ? $"{played.Capture} takes it." : $"The piece on {PositionToSquare(played.To)} cannot be captured this turn.";
            }
            else if (played.CheckReply.Length != 0 || _returnIndex % 3 == 0)
            {
                question = $"Can {_set.Side} give check in one move?";
                answer = played.CheckReply.Length != 0;
                explanation = answer ? $"{played.CheckReply} gives check." : $"None of the {played.Replies} legal replies gives check.";
            }
            else
            {
                question = $"Can {_set.Side} make a capture now?";
                answer = played.AnyCapture.Length != 0;
                explanation = answer ? $"For instance, {played.AnyCapture}." : "There are no legal captures.";
            }
            if (_guess == null)
            {
                _yes.Visible = _no.Visible = true;
                return question;
            }
            _detail.ForeColor = answer == _guess ? _green : _gold;
            return (answer == _guess ? "Exactly. " : "Not quite. ") + explanation + " " + Counterplay(played);
        }

        private void Render()
        {
            if (!_host._tutoring) return;
            SuspendLayout();
            _content.SuspendLayout();
            try
            {
                Populate();
                bool white = _host._board.Turn == PieceColor.White;
                _turnBanner.Text = _host._verdict switch
                {
                    true => "Correct  /  " + _host.PracticeMove,
                    false => "Try again  /  " + _host.PracticeMove,
                    _ => _host._board.IsEndGame ? "Game over" : white ? "White to play" : "Black to play"
                };
                _turnBanner.Invalidate();
                _turnBanner.ForeColor = _host._verdict switch
                {
                    true => Mint, false => Color.FromArgb(255,154,151), _ => white ? Ink : Color.FromArgb(166,202,255)
                };
                _turnBanner.BackColor = _host._verdict switch
                {
                    true => Color.FromArgb(22,65,56), false => Color.FromArgb(77,37,44), _ => Color.FromArgb(38,48,65)
                };
                if (_eyebrow.Text.EndsWith("TO MOVE")) _eyebrow.Text = "GUIDED SCAN";
                if (_host._verdict is not null) _title.ForeColor = _turnBanner.ForeColor;
                Arrange();
            }
            finally
            {
                _content.ResumeLayout(false);
                ResumeLayout();
            }
        }

        private void ShowTheory(OpeningPage page)
        {
            _eyebrow.Text = page.Source;
            _score.Text = "";
            _title.Text = page.Name;
            _question.Text = page.Plan;
            bool expanded = Level >= 1 && _showBook;
            _perspective.Text = Level == 0 || _showBook ? "" : page.Contrast;
            _detail.Text = _openingMove;
            _bookText.Text = "Opening names: Lichess (CC0)";
            if (!_showBook) return;
            if (page.Games > 0)
                _bookText.Text = "Lichess broadcasts (CC BY-SA 4.0)\nJan 2025 to Nov 2026  /  GM vs GM\nFiltered by ChessKit.  database.lichess.org";
            if (page.Options.Count == 0)
            {
                _note.Text = "No further continuation in this sample.";
                _note.ForeColor = _muted;
                return;
            }
            _compareTitle.Text = page.Games > 0 ? "Continuations" : "Book moves";
            for (int i = 0; i < page.Options.Count; i++)
            {
                var choice = page.Options[i];
                var b = _compare[i];
                b.Tag = choice;
                b.Text = choice.San;
                b.Visible = true;
                Style(b, i == Math.Max(0, _preview), _blue);
            }
            int pick = Math.Max(0, _preview);
            var branch = page.Options[pick];
            string source = branch.Elite > 0 ? $"{branch.Elite:N0} of {page.Elite:N0} games at 2700+"
                : branch.Games > 0 ? $"{branch.Games:N0} of {page.Games:N0} games at 2500+" : "Named theory";
            if (branch.Games > 0)
                _bookText.Text = (branch.Elite > 0 ? "Both players 2700+" : "Wider sample: both players 2500+") + "\n" + _bookText.Text;
            _note.ForeColor = _blue;
            _note.Text = $"{branch.San}   /   {source}\n{branch.Effect}";
            if (expanded && branch.Continuation != branch.San)
                _note.Text += $"\nGame line:  {branch.Continuation}";
        }

        private void Populate()
        {
            bool reviewing = _last != null && _challenge != null;
            bool question = !reviewing && _set != null && _challenge != null;
            _yes.Visible = _no.Visible = false;
            _drillAction.Visible = _drillNext.Visible = false;
            _title.ForeColor = ForeColor;
            _line.Visible = _verify.Visible = false;
            _map.Visible = _nextPlan.Visible = _watch.Visible = _counter.Visible = _revise.Visible = false;
            _method.Text = "";
            _dataLabel.Text = "";
            _games.Text = "Compare games";
            _games.Visible = _matches.Length > 0 && _reviews.Count == 0 && _checking == null &&
                _loadingTour == null && _step == 0 && (_set?.Book == null || _showBook);
            _contrast.Visible = _replayGame.Visible = _sourceGame.Visible = false;
            foreach (var b in _gameTitles.Concat(_playedMoves)) { b.Visible = false; b.Tag = null; }
            _expand.Visible = _predict[0].Visible = _predict[1].Visible = false;
            _backStep.Visible = _playScan.Visible = _forwardStep.Visible = _inspectA.Visible = _inspectB.Visible = false;
            foreach (var lens in _lenses) lens.Visible = false;
            _scan.Visible = (_set?.Plans.Length > 0 || _set?.Book != null) && _reviews.Count == 0 && _checking == null && _step == 0;
            _scan.Text = "Guided scan";
            Style(_scan, !_scanning, _blue);
            _line.PlaceholderText = Level <= 2 ? "Enter a move" : "Enter a variation";
            _note.Text = "";
            _note.ForeColor = _green;
            _bookText.Visible = false;
            Style(_yes, false, _green);
            Style(_no, false, _green);
            _yes.ForeColor = _no.ForeColor = _blue;
            Style(_verify, true, _blue);
            _score.Text = Level < 2 ? $"{_solved.Count} solved" : "";
            _compareTitle.Text = "";
            _compareTitle.Visible = false;
            foreach (var button in _compare)
            {
                button.Visible = false;
                button.Tag = null;
            }
            _eyebrow.ForeColor = _green;
            _detail.ForeColor = _blue;
            _hint.Visible = question;
            _retry.Visible = reviewing;
            _another.Visible = reviewing ? _set?.Lessons.Count > 0 : question && _set!.Lessons.Count > 1;
            _book.Visible = _set?.Book != null;
            _bookText.Text = "";
            bool expanded = _set?.Book != null && _showBook;
            _host._bookToggleButton.Text = expanded ? "Book On" : "Book";
            _host._bookToggleButton.Enabled = _set?.Book != null;
            UpdateAnalysisModeButton(_host._bookToggleButton, expanded);
            Style(_hint, true, _green);
            Style(_another, _last != null, _green);
            Style(_retry, false, _green);
            Style(_book, false, _green);
            _book.ForeColor = _showBook ? _green : _muted;
            _book.Text = _showBook ? "Hide continuations" : "Show continuations";
            if (_drill is { } drill && !_scanning && _loadingTour == null && _selectedGame == null)
            {
                _title.Text = drill.Title;
                _eyebrow.Text = drill.Progress;
                _score.Text = drill.Solved;
                _title.ForeColor = _drillMove == null ? ForeColor : drill.Solution ? _green : Color.FromArgb(255,167,153);
                _drillAction.Text = drill.PrimaryLabel;
                _drillNext.Text = drill.NextLabel;
                _drillAction.Visible = _drillNext.Visible = true;
                Style(_drillAction, _host._verdict!=true, _green);
                Style(_drillNext, _host._verdict==true, StudioVisual.Coach);
                Style(_scan, false, _blue);
                _scan.ForeColor = _blue;
                _question.Text = drill.Text;
                _perspective.Text = _detail.Text = "";
                _hint.Visible = _another.Visible = _retry.Visible = _book.Visible = _games.Visible = false;
                _scan.Visible = _drillMove != null && !drill.Solution && (_set?.Plans.Length > 0 || _set?.Book != null) && _host._historyIndex == 0;
                return;
            }
            if (_selectedGame != null)
            {
                ShowGame(_selectedGame);
                return;
            }
            if (_set?.Book != null && !_scanning && _loadingTour == null)
            {
                ShowTheory(_set.Book);
                return;
            }
            if (_scanning || _loadingTour != null)
            {
                _book.Visible = _hint.Visible = _retry.Visible = _another.Visible = false;
                if (_scanning) ShowTour();
                else
                {
                    _title.Text = "Checking candidates...";
                    _eyebrow.Text = "GUIDED SCAN";
                    _score.Text = _question.Text = _perspective.Text = _detail.Text = "";
                    _scan.Text = "Cancel";
                }
                return;
            }

            if (_last is Attempt played && _challenge != null)
            {
                Idea? match = played.Ideas.FirstOrDefault(i => i.Title == _challenge.Idea.Title);
                Idea idea = match ?? played.Ideas.MaxBy(i => i.Priority)!;
                _eyebrow.Text = played.Risk.Length > 0 ? "LOOK AGAIN" : match == null ? "ANOTHER PLAN" : "IDEA FOUND";
                _eyebrow.ForeColor = played.Risk.Length > 0 ? _gold : match == null ? _blue : _green;
                if (_set != null)
                {
                    _eyebrow.Text = _set.Side == "White" ? "BLACK PLAYED" : "WHITE PLAYED";
                    _score.Text = _set.Side + " to move";
                }
                _title.Text = $"{played.San}   {idea.Title}";
                _question.Text = idea.Effect;
                _perspective.Text = match == null
                    ? $"Compare {_challenge.Example.San}: {_challenge.Idea.Effect}" : idea.Test;
                if (_set?.Ending.Length > 0) _detail.Text = _set.Ending;
                else if (Level >= 2 && _set?.Attempts.Count > 0)
                {
                    ShowReview(_set);
                    if (!_finished && played.Risk.Length > 0) _question.Text += " " + played.Risk;
                }
                else if (played.Risk.Length > 0) _detail.Text = played.Risk;
                else if (Level == 0)
                {
                    _perspective.Text = idea.Plan;
                    _detail.Text = Counterplay(played);
                }
                else _detail.Text = Quiz(played);
                if (!_finished && played.Risk.Length > 0) _detail.ForeColor = _gold;
                _another.Text = "Next turn";
            }
            else if (_set != null && _challenge != null)
            {
                Idea topic = _challenge.Idea;
                Attempt move = _challenge.Example;
                _eyebrow.Text = $"{_set.Side.ToUpperInvariant()}   /   {_lessonIndex + 1} of {_set.Lessons.Count}";
                _title.Text = topic.Title;
                _question.Text = topic.Question;
                _another.Text = "New idea";
                _hint.Text = _step switch { 0 => "Hint", 1 => "Reveal move", _ => "Hide hint" };
                _perspective.Text = Level >= 2 ? topic.Test : topic.Plan;
                if (Level >= 2 && _step == 0 && _set.Plans.Length > 0)
                {
                    var plan = _set.Plans[_planIndex];
                    if (Level == 4 && _reviews.Count == 0)
                    {
                        _title.Text = "Evaluate the alternatives";
                        _question.Text = "Choose two moves and predict the opponent's best response to each.";
                        _perspective.Text = _detail.Text = "";
                        _hint.Visible = _another.Visible = false;
                        _scan.Text = "Compare plans";
                        return;
                    }
                    _title.Text = plan.Title;
                    _question.Text = plan.Evidence;
                    _perspective.Text = plan.Contest;
                    _map.Visible = true;
                    _map.Text = _mapVisible ? "Hide squares" : "Show squares";
                    Style(_map, _mapVisible, _blue);
                    _nextPlan.Visible = _set.Plans.Length > 1;
                    _nextPlan.Text = $"Next plan  {_planIndex + 1}/{Math.Min(4, _set.Plans.Length)}";
                    _eyebrow.Text = $"{_set.Side.ToUpperInvariant()}   /   POSITION";
                    _another.Visible = false;
                    _planHint = RelatedMove(_set, plan);
                    _hint.Visible = _planHint != null && _checking == null && _reviews.Count == 0;
                    _hint.Text = "Explore a move";
                    _detail.Text = "";
                    if (Level >= 3)
                    {
                        ShowReview(_set);
                        if (_reviews.Count != 0)
                        {
                            _map.Visible = _nextPlan.Visible = false;
                            _another.Visible = true;
                            _another.Text = "Back to plans";
                        }
                    }
                    return;
                }
                if (_step == 0) _detail.Text = Level == 0 ? $"Start with the {move.Piece} on {PositionToSquare(move.From)}." : "";
                if (_step == 1) _detail.Text = $"Look at the {move.Piece} on {PositionToSquare(move.From)}.";
                if (_step == 2)
                {
                    _detail.Text = $"Example: {move.San}   {topic.Effect}";
                    if (move.Difference.Length > 0 && (topic.Focus.Length == 0 || topic.Title == "Connect the rooks"))
                        _detail.Text += " " + move.Difference;
                    if (Level >= 2 || move.Risk.Length != 0) _detail.Text += " " + Counterplay(move);
                    // Compare moves that demonstrate the same idea before contrasting other plans.
                    var examples = _set.Attempts.Where(a => a.Risk.Length == 0 && !RimDevelopment(a))
                        .SelectMany(a => a.Ideas.Where(i => i.Title == topic.Title).Select(i => new Lesson(i, a)))
                        .Prepend(_set.Lessons[_lessonIndex].Idea.Title == topic.Title
                            ? _set.Lessons[_lessonIndex] : _challenge)
                        .DistinctBy(l => l.Example.Uci).Take(3).ToArray();
                    if (examples.Length > 1)
                    {
                        _compareTitle.Text = "Compare moves";
                        for (int i = 0; i < examples.Length; i++)
                        {
                            var button = _compare[i];
                            button.Text = examples[i].Example.San;
                            button.Tag = examples[i];
                            button.Visible = true;
                            Style(button, examples[i].Example.Uci == move.Uci, _blue);
                        }
                    }
                }
            }
            else
            {
                _eyebrow.Text = "BOARD COACH";
                _title.Text = _set?.Ending ?? "Reading position...";
                _perspective.Text = _detail.Text = "";
                _question.Text = _set?.Ending switch
                {
                    null => "",
                    "Checkmate" => $"The {_set.Side.ToLowerInvariant()} king is in check with no escape. Which piece took away the last flight square?",
                    "Stalemate" => $"{_set.Side} has no legal move, but the king is safe. Can you change the last move to keep play alive?",
                    _ => "What was the last position where either side could change the result?"
                };
            }
        }

        private void Arrange()
        {
            if (!_ready || Width < 60) return;
            int S(int v) => Dpi.Scale(this, v);
            int pad = S(10), gap = S(8), h = S(34);
            int available = Width - Math.Max(SystemInformation.VerticalScrollBarWidth, S(18));
            int width = Math.Min(available, S(578));
            int w = width - 2 * pad, half = (w - gap) / 2;
            if (half < 1) return;
            _content.SuspendLayout();
            int y = pad;
            _turnBanner.SetBounds(pad,y,w,S(46));
            y += S(58);
            _levelCaption.SetBounds(pad, y + S(4), S(76), S(24));
            _level.SetBounds(pad + S(80), y, w - S(80), h);
            y += _level.Height + S(12);
            int caption = S(22);
            _eyebrow.SetBounds(pad, y, w * 2 / 3, caption);
            _score.SetBounds(pad + w * 2 / 3, y, w - w * 2 / 3, caption);
            y += caption + S(4);

            void Block(Label label, int after)
            {
                bool show = label.Text.Length > 0;
                label.Visible = show;
                if (!show) return;
                int height = TextRenderer.MeasureText(label.Text, label.Font, new Size(w - S(4), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height + S(3);
                // The WinForms label and TextRenderer wrap short trailing words differently.
                height = Math.Max(height, label.GetPreferredSize(new Size(w - S(4), 0)).Height + S(4));
                label.SetBounds(pad, y, w, height);
                y += height + S(after);
            }

            void Pair(Button first, Button second)
            {
                if (!first.Visible && !second.Visible) return;
                first.SetBounds(pad, y, second.Visible ? half : w, h);
                second.SetBounds(first.Visible ? pad + half + gap : pad, y, first.Visible ? half : w, h);
                y += h + S(14);
            }

            void Row(params Button[] buttons)
            {
                int rowHeight = buttons.Any(b => b.Text.Contains('\n')) ? S(48) : h;
                int col = (w - (buttons.Length - 1) * gap) / buttons.Length;
                for (int i = 0; i < buttons.Length; i++)
                    buttons[i].SetBounds(pad + (col + gap) * i, y, col, rowHeight);
                y += rowHeight + S(10);
            }
            if (_selectedGame != null)
            {
                Block(_method, 4);
                Row(_gameTitles.Where(b => b.Visible).ToArray());
                Row(_playedMoves.Where(b => b.Visible).ToArray());
            }
            else if (_scanning)
            {
                Row(_lenses);
                Block(_method, 7);
            }
            Block(_title, 6);
            Block(_question, 8);
            Block(_perspective, 7);
            Block(_detail, 8);
            Pair(_drillAction, _drillNext);
            Pair(_yes, _no);
            Pair(_map, _nextPlan);
            if (_scanning && _selectedGame == null)
            {
                Pair(_predict[0], _predict[1]);
                if (_expand.Visible) Row(_expand);
                Row(_backStep, _playScan, _forwardStep);
                Pair(_inspectA, _inspectB);
            }
            if (_selectedGame != null)
            {
                Row(_contrast);
            }
            else if (!_scanning && !_book.Visible) Pair(_scan, _games);
            if (_line.Visible)
            {
                int buttonWidth = S(94);
                _line.SetBounds(pad, y + S(3), w - buttonWidth - gap, h);
                _verify.SetBounds(pad + w - buttonWidth, y, buttonWidth, h);
                y += Math.Max(h, _line.Height) + S(14);
            }
            if (_compareTitle.Text.Length > 0)
            {
                Block(_compareTitle, 3);
                int count = _compare.Count(b => b.Tag != null);
                int col = (w - gap * (count - 1)) / count;
                for (int i = 0; i < count; i++) _compare[i].SetBounds(pad + (col + gap) * i, y, col, S(30));
                y += S(44);
            }
            Block(_dataLabel, 4);
            Block(_note, 7);
            if (_selectedGame != null)
            {
                Pair(_replayGame, _sourceGame);
                Row(_games);
                Block(_bookText, 6);
            }
            else if (!_scanning) Block(_method, 6);
            else
            {
                Block(_bookText, 6);
                Pair(_scan, _games);
            }
            Pair(_watch, _counter);
            if (_revise.Visible)
            {
                _revise.SetBounds(pad, y, w, h);
                y += h + S(10);
            }
            Pair(_last == null ? _hint : _retry, _another);
            if (_book.Visible)
            {
                Row(_scan);
                if (_games.Visible) Pair(_games, _book);
                else Row(_book);
                Block(_bookText, 2);
            }
            _content.SetBounds(Math.Max(0, (available - width) / 2), AutoScrollPosition.Y,
                width, y + pad);
            _content.ResumeLayout();
            if (HorizontalScroll.Visible && IsHandleCreated)
                BeginInvoke(() => { if (!IsDisposed) PerformLayout(); });
        }

        public void PaintHint(Graphics g, int cell)
        {
            if (_drill is { } drill && !_scanning)
            {
                if (_loadingTour == null && _host._historyIndex == 0 && _host._selectedSquare is null &&
                    _drillMove is { } move)
                    _host.DrawManualBoardArrow(g, move.OriginalPosition, move.NewPosition, cell,
                        drill.Solution ? Color.FromArgb(205, 0, 134, 89) : Color.FromArgb(156, 194, 75, 61));
                return;
            }
            if (_set == null || _set.Fen != _host._board.ToFen()) return;
            if (_selectedGame is { } game && game.Line[1].LastMoveFrom is Position from &&
                game.Line[1].LastMoveTo is Position to)
            {
                if (_showContrast && _compareAgainst is { } other && game.Move != other.Move &&
                    other.Line[1].LastMoveFrom is Position startB && other.Line[1].LastMoveTo is Position endB)
                    DrawScene(g, cell, new Scene("", "", [startB, endB], true), 1f, secondary: true);
                DrawScene(g, cell, new Scene("", "", [from, to], true), Math.Min(1, _elapsed.ElapsedMilliseconds / 500f));
                return;
            }
            if (_scanning) { DrawTour(g, cell); return; }
            if (_loadingTour != null) return;
            var branch = _preview >= 0 ? _set?.Book?.Options[_preview] : null;
            if (_mapVisible && _step == 0 && _last == null && _set?.Plans.Length > 0)
            {
                var old = g.Save();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var ring = new Pen(Color.FromArgb(230, _blue), Math.Max(2, cell * .045f));
                using var fill = new SolidBrush(Color.FromArgb(58, _blue));
                foreach (var square in _set.Plans[_planIndex].Squares.Distinct())
                {
                    var point = _host.GetBoardSquareCenter(square, cell);
                    var rect = new RectangleF(point.X - cell * .45f, point.Y - cell * .45f, cell * .9f, cell * .9f);
                    g.FillEllipse(fill, rect);
                    g.DrawEllipse(ring, rect);
                }
                g.Restore(old);
                return;
            }
            if (branch == null && (_step == 0 || _challenge == null || _last != null)) return;
            var start = _host.GetBoardSquareCenter(branch?.From ?? _challenge!.Example.From, cell);
            var end = _host.GetBoardSquareCenter(branch?.To ?? _challenge!.Example.To, cell);
            float t = Math.Min(1, _elapsed.ElapsedMilliseconds / 500f);
            var saved = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Color.FromArgb(235, _green));
            using var shadow = new Pen(Color.FromArgb(175, 26, 44, 37), Math.Max(3, cell * .066f));
            using var pen = new Pen(brush, Math.Max(2, cell * .038f));
            void Ring(PointF center, float radius)
            {
                var rect = new RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2);
                g.DrawEllipse(shadow, rect);
                g.DrawEllipse(pen, rect);
            }
            Ring(start, cell * (.424f - .09f * MathF.Sin(t * MathF.PI)));
            if (branch != null || _step == 2)
            {
                float dx = end.X - start.X, dy = end.Y - start.Y;
                float length = MathF.Sqrt(dx * dx + dy * dy);
                if (length > 0)
                {
                    var first = new PointF(start.X + dx * cell * .43f / length, start.Y + dy * cell * .43f / length);
                    var tip = new PointF(end.X - dx * cell * .20f / length, end.Y - dy * cell * .20f / length);
                    float ease = 1 - (1 - t) * (1 - t) * (1 - t);
                    var head = new PointF(first.X + (tip.X - first.X) * ease, first.Y + (tip.Y - first.Y) * ease);
                    g.DrawLine(shadow, first, head);
                    g.DrawLine(pen, first, head);
                    Ring(head, cell * .07f);
                    if (t > .45f && _challenge != null && _challenge.Idea.Focus.Length > 0)
                    {
                        float reveal = Math.Min(1, (t - .45f) / .55f);
                        using var relation = new Pen(Color.FromArgb((int)(220 * reveal), 22, 92, 149),
                            Math.Max(2, cell * .045f)) { DashStyle = DashStyle.Dash };
                        using var outline = new Pen(Color.FromArgb((int)(235 * reveal), 132, 220, 255), Math.Max(2, cell * .04f));
                        var focus = _challenge.Idea.Focus;
                        bool rooks = _challenge.Idea.Title == "Connect the rooks";
                        var origin = rooks ? _host.GetBoardSquareCenter(focus[0], cell) : end;
                        foreach (var target in focus)
                        {
                            var point = _host.GetBoardSquareCenter(target, cell);
                            float vx = point.X - origin.X, vy = point.Y - origin.Y;
                            float dist = MathF.Sqrt(vx * vx + vy * vy);
                            if (dist > 0)
                            {
                                float offset = .38f * cell / dist;
                                float extent = offset + (1 - 2 * offset) * reveal;
                                g.DrawLine(relation, origin.X + vx * offset, origin.Y + vy * offset,
                                    origin.X + vx * extent, origin.Y + vy * extent);
                            }
                            var ring = new RectangleF(point.X - cell * .4f, point.Y - cell * .4f, cell * .8f, cell * .8f);
                            g.DrawEllipse(shadow, ring);
                            g.DrawEllipse(outline, ring);
                        }
                    }
                }
            }
            g.Restore(saved);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Stop();
                _pulse.Dispose();
                _tourClock.Dispose();
                _turnFont.Dispose();
                _heading.Dispose();
                _body.Dispose();
                _small.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
