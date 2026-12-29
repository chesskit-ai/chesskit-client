using System.Globalization;
using System.Drawing.Drawing2D;
using System.ComponentModel;
using System.Text;

namespace ChessKit
{
    public sealed class GameAnalysisRequest
    {
        internal string? StudyPgn { get; init; }
        internal int[] StudyPath { get; init; } = [];
        internal int WhiteElo { get; init; }
        internal int BlackElo { get; init; }
        internal EngineSeat? WhiteEngine { get; init; }
        internal EngineSeat? BlackEngine { get; init; }
        public string WhiteName { get; init; } = "White";
        public string BlackName { get; init; } = "Black";
        public string Result { get; init; } = "*";
        public string TimeControlKey { get; init; } = "Analysis";
        public List<GameAnalysisMoveInput> Moves { get; init; } = new();
    }

    public sealed class GameAnalysisMoveInput
    {
        public int PlyIndex { get; init; }
        public int MoveNumber { get; init; }
        public bool IsWhiteMove { get; init; }
        public string MoveText { get; init; } = "";
        public string FenBefore { get; init; } = "";
        public string FenAfter { get; init; } = "";
    }

    public sealed class GameAnalysisMoveResult
    {
        public int PlyIndex { get; init; }
        public int MoveNumber { get; init; }
        public bool IsWhiteMove { get; init; }
        public string MoveText { get; init; } = "";
        public string FenBefore { get; init; } = "";
        public string FenAfter { get; init; } = "";
        public string BestMove { get; set; } = "";
        public string[] ReviewLine { get; init; } = [];
        public string[] ReplyLine { get; init; } = [];
        public double EvalBefore { get; set; }
        public double EvalAfterForMover { get; set; }
        public int? MateAfterForMover { get; set; }
        public double Loss { get; set; }
        public string Classification { get; set; } = "Book";
        public int Depth { get; set; }
        public bool IsMateScore { get; set; }
        public int? MateIn { get; set; }
        internal int Topics { get; set; }
        internal bool IsKeyMoment => Classification is "Inaccuracy" or "Mistake" or "Blunder" or "Miss";
        internal double ChanceDrop => Math.Max(0, ReviewScoring.WinPercent(EvalBefore) - ReviewScoring.WinPercent(EvalAfterForMover));
    }

    public sealed class GameAnalysisSummary
    {
        public string SideName { get; init; } = "";
        public int BookMoves { get; set; }
        public int BestMoves { get; set; }
        public int GoodMoves { get; set; }
        public int OkMoves { get; set; }
        public int Misses { get; set; }
        public int Inaccuracies { get; set; }
        public int Mistakes { get; set; }
        public int Blunders { get; set; }
        public double AverageCentipawnLoss { get; set; }
        public bool HasCentipawnLoss { get; set; }
        public double Accuracy { get; set; }
    }

    public sealed partial class GameAnalysisForm : Form
    {
        private readonly AppSettingsManager _settingsManager =
            new(Path.Combine(AppContext.BaseDirectory, "settings.ini"));

        private GameAnalysisRequest? _request;
        private string _engineName = "Engine";
        private int _depth;
        private int _engineThreads;
        private int _engineHashMb;
        private string _annotatedPgn = "";
        private List<GameAnalysisMoveResult> _results = new();
        private bool _analysisRunning;
        private int _openingBoundaryIndex = -1;
        private int _endgameBoundaryIndex = -1;
        private int _requestedDepth;
        private int _hoveredChartIndex = -1;
        private Rectangle _lastChartPlotBounds = Rectangle.Empty;
        private bool _syncingDepthInput;
        private static int _freeAnalysisRunsUsed;
        private static int _freeCoachReportsUsed;

        public event Func<GameAnalysisRequest, int, IProgress<GameAnalysisProgress>, CancellationToken, Task<GameAnalysisWindowData>>? AnalyzeRequested;
        public event Action<GameAnalysisWindowData>? AnalysisCompleted;
        public event Action<GameAnalysisMoveResult>? MoveSelected;

        public bool HasSameRequest(GameAnalysisRequest request)
        {
            if (_request == null)
                return false;

            if (_request.StudyPgn!=request.StudyPgn || !_request.StudyPath.SequenceEqual(request.StudyPath) ||
                _request.WhiteElo!=request.WhiteElo || _request.BlackElo!=request.BlackElo ||
                _request.WhiteEngine!=request.WhiteEngine || _request.BlackEngine!=request.BlackEngine ||
                !string.Equals(_request.WhiteName, request.WhiteName, StringComparison.Ordinal) ||
                !string.Equals(_request.BlackName, request.BlackName, StringComparison.Ordinal) ||
                !string.Equals(_request.Result, request.Result, StringComparison.Ordinal) ||
                !string.Equals(_request.TimeControlKey, request.TimeControlKey, StringComparison.Ordinal) ||
                _request.Moves.Count != request.Moves.Count)
            {
                return false;
            }

            for (int i = 0; i < _request.Moves.Count; i++)
            {
                GameAnalysisMoveInput left = _request.Moves[i];
                GameAnalysisMoveInput right = request.Moves[i];
                if (left.PlyIndex != right.PlyIndex ||
                    left.MoveNumber != right.MoveNumber ||
                    left.IsWhiteMove != right.IsWhiteMove ||
                    !string.Equals(left.MoveText, right.MoveText, StringComparison.Ordinal) ||
                    !string.Equals(left.FenBefore, right.FenBefore, StringComparison.Ordinal) ||
                    !string.Equals(left.FenAfter, right.FenAfter, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        // The worker publishes complete, immutable snapshots. Only the newest is needed per frame.
        private sealed class ReviewProgress : IProgress<GameAnalysisProgress>
        {
            private GameAnalysisProgress? _latest;
            public void Report(GameAnalysisProgress value) => Interlocked.Exchange(ref _latest, value);
            public GameAnalysisProgress? Take() => Interlocked.Exchange(ref _latest, null);
        }

        private readonly System.Windows.Forms.Timer _animation = new() { Interval = 16 };
        private CancellationTokenSource? _active;
        private ReviewProgress? _progress;
        private GameAnalysisSummary _white = new(), _black = new();
        private int Total => Math.Min(_request?.Moves.Count ?? 0, BuildLimits.GameAnalysisPlyLimit);
        private double _displayFraction;
        private bool _complete;
        private int _selected = -1;
        private int _hotMoment = -1;
        private int[] _moments = [];
        private int[] _rowMap = [];

        public GameAnalysisForm()
        {
            Text = "ChessKit  |  Game Analysis";
            StudioVisual.Apply(this,StudioVisual.Review,IconRenderer.Paths.Activity);
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            DoubleBuffered = true;
            MinimumSize = GetScreenAwareMinimumSize(new Size(900, 630), new Size(760, 550));
            ApplySavedOrDefaultWindowSize();
            InitializeReview();
            _animation.Tick += (_, _) => AdvanceReview();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            CancelReview();
            SaveWindowSize();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                CancelReview();
                _animation.Dispose();
                _tips.Dispose();

                foreach (var font in _fonts.Values) font.Dispose();
            }
            base.Dispose(disposing);
        }

        private void ApplySavedOrDefaultWindowSize()
        {
            AppSettings settings = _settingsManager.Load();
            Size saved = new(settings.GameAnalysisWindowWidth, settings.GameAnalysisWindowHeight);
            if (settings.GameAnalysisDefaultSizeVersion < 3 && saved.Width > saved.Height * 1.9)
                saved = Size.Empty;
            Size = ReviewSizing.Fit(Screen.FromPoint(Cursor.Position).WorkingArea, MinimumSize, saved, DeviceDpi);
        }

        private void SaveWindowSize()
        {
            if (WindowState == FormWindowState.Minimized)
                return;

            Size size = WindowState == FormWindowState.Normal
                ? Size
                : RestoreBounds.Size;

            if (size.Width <= 0 || size.Height <= 0)
                return;

            AppSettings settings = _settingsManager.Load();
            settings.GameAnalysisDefaultSizeVersion = 3;
            settings.GameAnalysisWindowWidth = size.Width;
            settings.GameAnalysisWindowHeight = size.Height;
            _settingsManager.Save(settings);
        }

        private static Size GetScreenAwareMinimumSize(Size preferredMinimum, Size absoluteMinimum)
        {
            Rectangle workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            int screenMaxWidth = Math.Max(absoluteMinimum.Width, (int)Math.Round(workArea.Width * 0.96));
            int screenMaxHeight = Math.Max(absoluteMinimum.Height, (int)Math.Round(workArea.Height * 0.96));
            return new Size(
                Math.Min(preferredMinimum.Width, screenMaxWidth),
                Math.Min(preferredMinimum.Height, screenMaxHeight));
        }

        public void LoadAnalysis(GameAnalysisRequest request, string engineName, int depth, int engineThreads, int engineHashMb)
        {
            CancelReview();
            _request = request;
            _engineName = string.IsNullOrWhiteSpace(engineName) ? "Engine" : engineName;
            _depth = BuildLimits.ClampDepth(depth);
            _engineThreads = BuildLimits.ClampThreads(engineThreads);
            _engineHashMb = BuildLimits.ClampHashMb(engineHashMb);
            ResetReview();
            SyncDepthControls(_depth, true, true);
            SetRunning(false);
            _statusLabel.Text = Total == 0 ? "No moves to analyze" :
                Total < request.Moves.Count ? $"Free Edition: first {Total} plies" : "Ready";
        }

        private void ResetReview()
        {
            _report?.Close();
            _report = null;
            _complete = false;
            _annotatedPgn = "";
            _results = [];
            _white = new();
            _black = new();
            _moments = [];
            _selected = _hoveredChartIndex = _hotMoment = -1;
            _openingBoundaryIndex = _endgameBoundaryIndex = -1;
            _stageScores = default;
            RefreshDrills();
            _displayFraction = 0;
            _rowMap = Enumerable.Range(0, Total).ToArray();
            _movesGrid.RowCount = Total;
            _movesGrid.ClearSelection();
            _movesGrid.CurrentCell = null;
            if (Total > 0) _movesGrid.FirstDisplayedScrollingRowIndex = 0;
            foreach (DataGridViewColumn column in _movesGrid.Columns)
                column.HeaderCell.SortGlyphDirection = SortOrder.None;
            Invalidate(true);
        }


        private void StartCurrentAnalysis()
        {
            if (_request == null || AnalyzeRequested == null || Total == 0 || _analysisRunning)
                return;

            if (BuildLimits.IsFreeEdition && _freeAnalysisRunsUsed >= BuildLimits.GameAnalysisRunLimitPerLaunch)
            {
                _statusLabel.Text = "Free Edition: one analysis per launch.";
                AppUsageTelemetryClient.QueueFreeLimitHit("game_analysis", cooldownBlocked: false);
                return;
            }

            if (BuildLimits.IsFreeEdition)
                _freeAnalysisRunsUsed++;

            CommitDepthText();
            _depth = _requestedDepth;
            ResetReview();
            SetRunning(true);
            _statusLabel.Text = "Starting engine...";
            _progress = new ReviewProgress();
            _active = new CancellationTokenSource();
            _animation.Start();
            _ = RunAnalysisAsync(_request, _active, _progress);
        }

        private async Task RunAnalysisAsync(GameAnalysisRequest request, CancellationTokenSource run, ReviewProgress updates)
        {
            try
            {
                await Task.Yield();
                run.Token.ThrowIfCancellationRequested();
                GameAnalysisWindowData data = await AnalyzeRequested!(request, _depth, updates, run.Token);
                if (_active != run) return;

                _annotatedPgn = data.AnnotatedPgn;
                _complete = true;
                ApplyResults(data.MoveResults, data.WhiteSummary, data.BlackSummary,
                    data.OpeningBoundaryIndex, data.EndgameBoundaryIndex);
                _statusLabel.Text = Total < request.Moves.Count ? $"Free Edition: {Total} plies reviewed" : "Analysis complete";
                SetRunning(false);
                AnalysisCompleted?.Invoke(data);
                PlayAudio.InWindow(this,PlayCue.Ready);
            }
            catch (OperationCanceledException) when (run.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (_active != run) return;
                _statusLabel.Text = $"Analysis failed: {ex.Message}";
                SetRunning(false);
            }
            finally
            {
                if (_active == run)
                {
                    _active = null;
                    _progress = null;
                }
                run.Dispose();
            }
        }

        private void CancelReview()
        {
            _animation.Stop();
            var run = _active;
            _active = null;
            _progress = null;
            run?.Cancel();
        }

        private void StopCurrentAnalysis()
        {
            CancelReview();
            _displayFraction = _results.Count / (double)Math.Max(1, Total);
            _statusLabel.Text = "Analysis stopped";
            SetRunning(false);
        }

        private void AdvanceReview()
        {
            if (_progress?.Take() is { } p)
            {
                ApplyResults(p.MoveResults, p.WhiteSummary, p.BlackSummary, p.OpeningBoundaryIndex, p.EndgameBoundaryIndex);
                _statusLabel.Text = "Analyzing";
            }
            double target = _results.Count / (double)Math.Max(1, Total);
            double diff = target - _displayFraction;
            _displayFraction = Math.Abs(diff) < 0.0005 ? target : target - Math.Min(.025, diff * .62);
            if (!_analysisRunning && _displayFraction == target) _animation.Stop();
            if (diff != 0 || _results.Count == 0) Invalidate(_track);
        }

        private void ApplyResults(List<GameAnalysisMoveResult> moves, GameAnalysisSummary white, GameAnalysisSummary black,
            int opening, int endgame)
        {
            int previous = _results.Count;
            _results = moves;
            _white = white;
            _black = black;
            _openingBoundaryIndex = opening;
            _endgameBoundaryIndex = endgame;
            _stageScores = ReviewInsights.PhaseScores(moves, opening, endgame);
            RefreshDrills();
            _moments = Enumerable.Range(0, moves.Count)
                .Where(i => moves[i].IsKeyMoment)
                .OrderByDescending(i => moves[i].ChanceDrop).Take(6).ToArray();

            // Row identities and scroll position stay stable throughout the search.
            if (!_complete && _selected < 0 && _movesGrid.FirstDisplayedScrollingRowIndex +
                _movesGrid.DisplayedRowCount(false) >= previous && moves.Count > previous)
                ScrollTo(moves.Count + 1 - Math.Max(1, _movesGrid.DisplayedRowCount(false)));
            if (_complete && Total > 0 && _selected < 0) ScrollTo(0);
            _movesGrid.Invalidate();
            _scroll.Invalidate();
            _chart.Invalidate();
            _summary.Invalidate();
            Invalidate(_info);
            QueueVisibleGameAnalysisTelemetry(moves, previous, _complete);
        }

        private static void QueueVisibleGameAnalysisTelemetry(
            IReadOnlyList<GameAnalysisMoveResult> results,
            int previouslyVisibleCount,
            bool analysisCompleted)
        {
            int firstNewIndex = Math.Clamp(previouslyVisibleCount, 0, results.Count);
            if (firstNewIndex == 0 && results.Count > 0)
            {
                string firstVisibleFen = results[0].FenAfter;
                if (!string.IsNullOrWhiteSpace(firstVisibleFen))
                    AppUsageTelemetryClient.QueuePositionDetected("game_analysis", firstVisibleFen, "game_analysis");
            }

            for (int index = firstNewIndex; index < results.Count; index++)
            {
                GameAnalysisMoveResult move = results[index];
                if (!string.IsNullOrWhiteSpace(move.FenAfter))
                {
                    AppUsageTelemetryClient.QueueMoveDetected(
                        "game_analysis",
                        move.FenAfter,
                        "game_analysis",
                        "game_analysis");
                }
            }

            if (analysisCompleted && results.Count > 0)
            {
                GameAnalysisMoveResult finalMove = results[^1];
                string analysisFen = !string.IsNullOrWhiteSpace(finalMove.FenBefore)
                    ? finalMove.FenBefore
                    : finalMove.FenAfter;
                if (!string.IsNullOrWhiteSpace(analysisFen))
                    AppUsageTelemetryClient.QueueAnalysisResult("game_analysis", analysisFen, finalMove.Depth, lines: 1);
            }
        }

        private void CopyAnnotatedPgn()
        {
            if (BuildLimits.IsFreeEdition)
            {
                _statusLabel.Text = "Annotated PGN export is available in the full version.";
                return;
            }

            if (string.IsNullOrWhiteSpace(_annotatedPgn))
                return;

            try
            {
                Clipboard.SetText(_annotatedPgn);
                _statusLabel.Text = "Annotated PGN copied.";
            }
            catch
            {
                _statusLabel.Text = "Could not copy annotated PGN.";
            }
        }

        private GameCoachReportForm? _report;
        private void ShowCoachReport(bool? side = null)
        {
            if (_report is { IsDisposed: false })
            {
                if (_report.WindowState == FormWindowState.Minimized) _report.WindowState = FormWindowState.Normal;
                _report.StartReview(side,_selected);
                _report.Activate();
                return;
            }

            if (BuildLimits.IsFreeEdition && _freeCoachReportsUsed >= BuildLimits.GameAnalysisCoachLimitPerLaunch)
            {
                _statusLabel.Text = "Free Edition: one coach report per launch.";
                AppUsageTelemetryClient.QueueFreeLimitHit("coach", cooldownBlocked: false);
                return;
            }

            if (_request == null || _results.Count == 0)
                return;

            if (BuildLimits.IsFreeEdition)
                _freeCoachReportsUsed++;

            var reviewed = _results;
            _report = new GameCoachReportForm(_request, reviewed, _engineName, _depth, _selected, index =>
            {
                if (reviewed == _results) SelectMove(index);
            });
            _report.Show(this);
            if (side.HasValue) _report.StartReview(side,_selected);
            AppUsageTelemetryClient.QueueFeatureOpen("coach", "game_analysis");
        }


        internal static Color GetClassificationColor(string classification)
        {
            return classification switch
            {
                "Book" => Color.FromArgb(148, 190, 255),
                "Best" => Color.FromArgb(117, 224, 145),
                "Good" => Color.FromArgb(86, 214, 204),
                "Ok" => Color.FromArgb(172, 190, 214),
                "Miss" => Color.FromArgb(199, 155, 255),
                "Inaccuracy" => Color.FromArgb(102, 182, 255),
                "Mistake" => Color.FromArgb(255, 197, 80),
                "Blunder" => Color.FromArgb(255, 116, 116),
                _ => Color.FromArgb(210, 210, 215)
            };
        }

        private void CommitDepthText()
        {
            if (_syncingDepthInput)
                return;

            string text = _depthValueLabel.Text.Trim();
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int depth))
            {
                SyncDepthControls(_requestedDepth, updateSlider: true, updateText: true);
                return;
            }

            SyncDepthControls(depth, updateSlider: true, updateText: true);
        }

        private void SyncDepthControls(int depth, bool updateSlider, bool updateText)
        {
            int next = BuildLimits.ClampDepth(Math.Clamp(depth, _depthSlider.Minimum, _depthSlider.Maximum));
            _syncingDepthInput = true;
            try
            {
                _requestedDepth = next;
                if (updateSlider && _depthSlider.Value != next)
                    _depthSlider.Value = next;
                if (updateText)
                    _depthValueLabel.Text = next.ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _syncingDepthInput = false;
            }
        }

    }

    public sealed class GameAnalysisWindowData
    {
        public List<GameAnalysisMoveResult> MoveResults { get; init; } = new();
        public GameAnalysisSummary WhiteSummary { get; init; } = new() { SideName = "White" };
        public GameAnalysisSummary BlackSummary { get; init; } = new() { SideName = "Black" };
        public string AnnotatedPgn { get; init; } = "";
        public string StatusText { get; init; } = "Analysis complete.";
        public int OpeningBoundaryIndex { get; init; } = 12;
        public int EndgameBoundaryIndex { get; init; } = -1;
    }

    public sealed class MoveInsight
    {
        public string PrimaryMotif { get; init; } = "General decision";
        public string CoachPhrase { get; init; } = "the position's main demand";
        public string LineHint { get; init; } = "";
    }

    public static class MoveInsightExtractor
    {
        private static readonly Dictionary<char, int> PieceValues = new()
        {
            ['p'] = 100,
            ['n'] = 320,
            ['b'] = 330,
            ['r'] = 500,
            ['q'] = 900
        };

        public static MoveInsight Extract(GameAnalysisMoveResult move)
        {
            string played = move.MoveText.Trim();
            string best = move.BestMove.Trim();
            string bestLower = best.ToLowerInvariant();
            string playedLower = played.ToLowerInvariant();
            double materialDrop = EstimateMaterialDropForMover(move);
            bool playedCheck = played.Contains('+') || played.Contains('#');
            bool bestCheck = best.Contains('+') || best.Contains('#');
            bool playedCapture = played.Contains('x');
            bool bestCapture = best.Contains('x');

            if (string.Equals(move.Classification, "Book", StringComparison.Ordinal))
                return Create("Opening book", "known opening structure and development priorities", best);

            if (move.IsMateScore || move.MateAfterForMover.HasValue || move.MateIn.HasValue || best.Contains('#'))
                return Create("Mate pattern", "forcing checks and mating geometry", best);

            if (string.Equals(move.Classification, "Miss", StringComparison.Ordinal) && bestCheck && !playedCheck)
                return Create("Missed forcing move", "checks before quiet moves", best);

            if (string.Equals(move.Classification, "Miss", StringComparison.Ordinal) && bestCapture && !playedCapture)
                return Create("Missed capture", "a concrete capture or tactical pickup", best);

            if (materialDrop >= 300 || (move.Loss >= 180 && LooksQuiet(played) && bestCapture))
                return Create("Hanging material", "loose pieces and undefended material", best);

            if (bestCheck && !playedCheck)
                return Create("Forcing check", "forcing moves that restrict the opponent first", best);

            if (IsCastle(played) || IsCastle(best))
                return Create("King safety", "king safety and rook coordination", best);

            if (IsPromotion(played) || IsPromotion(best))
                return Create("Promotion", "the choice of promotion piece and the reply it allows", best);

            if (move.MoveNumber is > 0 and <= 10 && move.FenBefore.TakeWhile(ch => ch != ' ').Count(char.IsLetter) >= 26)
                return Create("Opening development", "central control, piece development and king safety", best);

            if (TouchesQueen(played) || TouchesQueen(best))
                return Create("Queen activity", "queen activity and tactical exposure", best);

            if (TouchesKnight(played) || TouchesKnight(best))
                return Create("Knight tactic", "fork squares and knight tempo", best);

            if (TouchesBishop(played) || TouchesBishop(best))
                return Create("Diagonal control", "diagonals, pins, and long-range pressure", best);

            if (TouchesRook(played) || TouchesRook(best))
                return Create("Open file", "rook activity, files, and rank pressure", best);

            if (move.Classification is "Mistake" or "Blunder")
                return Create("Critical tempo", "move order and tempo", best);

            if (move.IsKeyMoment)
                return Create("Small concession", "precision and keeping useful tension", best);

            return Create("General decision", "the position's main demand", best);
        }

        private static MoveInsight Create(string motif, string phrase, string best)
        {
            return new MoveInsight
            {
                PrimaryMotif = motif,
                CoachPhrase = phrase,
                LineHint = string.IsNullOrWhiteSpace(best) || best == "-" ? "" : best
            };
        }

        private static bool LooksQuiet(string move)
        {
            return !move.Contains('x') && !move.Contains('+') && !move.Contains('#');
        }

        private static bool IsCastle(string move)
        {
            return move.StartsWith("O-O", StringComparison.Ordinal) || move.StartsWith("0-0", StringComparison.Ordinal);
        }

        private static bool TouchesQueen(string move) => move.StartsWith("Q", StringComparison.Ordinal);
        private static bool TouchesRook(string move) => move.StartsWith("R", StringComparison.Ordinal);
        private static bool TouchesBishop(string move) => move.StartsWith("B", StringComparison.Ordinal);
        private static bool TouchesKnight(string move) => move.StartsWith("N", StringComparison.Ordinal);

        private static double EstimateMaterialDropForMover(GameAnalysisMoveResult move)
        {
            if (string.IsNullOrWhiteSpace(move.FenBefore) || string.IsNullOrWhiteSpace(move.FenAfter))
                return 0;

            int before = MaterialBalance(move.FenBefore);
            int after = MaterialBalance(move.FenAfter);
            int deltaForWhite = after - before;
            int deltaForMover = move.IsWhiteMove ? deltaForWhite : -deltaForWhite;
            return Math.Max(0, -deltaForMover);
        }

        private static int MaterialBalance(string fen)
        {
            string board = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            int white = 0;
            int black = 0;
            foreach (char ch in board)
            {
                char lower = char.ToLowerInvariant(ch);
                if (!PieceValues.TryGetValue(lower, out int value))
                    continue;

                if (char.IsUpper(ch))
                    white += value;
                else
                    black += value;
            }

            return white - black;
        }

        private static bool IsPromotion(string notation) =>
            System.Text.RegularExpressions.Regex.IsMatch(notation,
                @"^(?:[a-h](?:x[a-h])?[18]=[QRBN]|[a-h][27][a-h][18][qrbn])[+#?!]*$");
    }

    public sealed class GameAnalysisProgress
    {
        public List<GameAnalysisMoveResult> MoveResults { get; init; } = new();
        public GameAnalysisSummary WhiteSummary { get; init; } = new() { SideName = "White" };
        public GameAnalysisSummary BlackSummary { get; init; } = new() { SideName = "Black" };
        public string StatusText { get; init; } = "Analyzing...";
        public int ProgressPercent { get; init; }
        public int OpeningBoundaryIndex { get; init; } = 12;
        public int EndgameBoundaryIndex { get; init; } = -1;
    }
}
