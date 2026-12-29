using Chess;

namespace ChessKit;

// Reuse the board's legal input, variations and tutor. A report has an isolated
// history, no match controls and no subscriptions to the live board controller.
public sealed partial class AnalysisBoardForm
{
    private readonly bool _reportMode;
    internal event Action<int>? ReportPositionChanged;
    internal string PracticeMove => _historyIndex > 0 ? _history[1].MoveText : "";
    internal sealed record DrillPrompt(string Title, string Text, string Progress, string Solved,
        string PrimaryLabel, Action Primary, string NextLabel, Action Next, string Arrow, bool Solution);
    internal void DrillLesson(DrillPrompt? prompt) => _tutor.SetDrill(prompt);
    internal Task<(bool Accepted, string[] Replies)?> CheckPracticeMove(string fen, CancellationToken token)
    {
        string? path = _analysisEngineManager.AvailableEngines.FirstOrDefault(e =>
            e.Source == EngineSource.Local && e.Type == EngineType.Stockfish && File.Exists(e.ExecutablePath))?.ExecutablePath;
        var child = _board.ToFen();
        return Task.Run(() => PositionTutor.CheckAlternative(fen, child, path, token), token);
    }

    internal static string ReplySan(ChessBoard board, string[] pv)
    {
        if (pv.Length < 2 || board.IsEndGame) return "";
        var first = ResolveMoveTokenForBoard(board, pv[0]);
        if (first == null) return "";
        board.Move(first);
        if (board.IsEndGame) return "";
        var reply = ResolveMoveTokenForBoard(board, pv[1]);
        return reply == null ? "" : FormatMoveText(reply);
    }
    internal void FlipPractice() { _boardFlipped = !_boardFlipped; Invalidate(); }

    private void PrepareReportBoard()
    {
        TopLevel = false;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        foreach (Control control in Controls) control.Visible = control == _tutor;
        LoadAnalysisSettings();
        ResetHistory();
        _tutoring = true;
        LayoutReportBoard();
    }

    private void LayoutReportBoard()
    {
        int pad = Dpi.Scale(this, 16);
        int width = ClientSize.Width, height = ClientSize.Height;
        if (_localBoard)
        {
            int size = Math.Max(8, Math.Min(width,height)/8*8);
            _boardRect = new Rectangle((width-size)/2,(height-size)/2,size,size);
            Invalidate();
            return;
        }
        int available = Math.Min(width - Dpi.Scale(this, 372) - pad, height);
        int side = Math.Max(8, available / 8 * 8);
        int railWidth = Math.Min(Dpi.Scale(this, 612), Math.Max(1, width - side - pad));
        int left = (width - side - pad - railWidth) / 2;
        _boardRect = new Rectangle(left, (height - side) / 2, side, side);
        _sidebarRect = new Rectangle(_boardRect.Right + pad, 0, railWidth, height);
        _tutor.Bounds = _sidebarRect;
        Invalidate();
    }

    internal void PracticePosition(string fen, bool flipped)
    {
        SetVerdict(null);
        _tutor.Stop();
        ClearManualBoardAnnotations();
        ResetRightAnnotationState();
        _boardFlipped = flipped;
        LoadFenText(fen);
    }

    internal bool PracticePly(string token)
    {
        if (_board.IsEndGame) return false;
        Move? move = _localBoard ? LocalMove(token) : ResolveMoveTokenForBoard(_board, token);
        if (move == null) return false;
        // A replay is a demonstration, not an attempt at the current challenge.
        if (!_localBoard) _tutor.Stop();
        _board.Move(move);
        PushHistory(FormatMoveText(move), move);
        ClearSelection();
        SyncStatus();
        Invalidate();
        return true;
    }

    internal static (string[] Line, string Idea) DescribeLine(string fen, string first, IEnumerable<string> rest)
    {
        var board = ChessBoard.LoadFromFen(fen, AutoEndgameRules.All);
        var line = new List<string>();
        var path = new List<HistoryEntry> { new() { Fen = fen } };
        string idea = "";
        foreach (string token in rest.Prepend(first).Take(5))
        {
            if (board.IsEndGame) break;
            var move = ResolveMoveTokenForBoard(board, token);
            if (move == null) break;
            string san = FormatMoveText(move);
            board.Move(move);
            if (line.Count == 0) idea = PositionTutor.LastMove(fen, board.ToFen(), san);
            line.Add(san);
            path.Add(new() { Fen = board.ToFen(), MoveText = san });
            if (board.IsEndGame) break;
        }
        var story = PositionTutor.PlanStory(path.ToArray());
        return (line.ToArray(), story.Length > 0 ? story : idea);
    }
}
