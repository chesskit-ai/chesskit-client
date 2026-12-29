using Chess;
using ChessKit;
using System.Drawing.Imaging;
using System.Reflection;

internal static partial class Program
{
    private static void TestGameReview(string directory)
    {
        Directory.CreateDirectory(directory);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        BuildLimits.SetLicensedAccessor(() => true);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var controller = new AnalysisBoardController(Console.WriteLine, null!, null!, null!, null!, (_, _) => true, null!,
            File.Exists, _ => false, (_, message) => message, null!, (_, _) => false, Console.WriteLine, _ => { },
            null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        string engine = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "engines"), "stockfish*.exe").First();
        typeof(AnalysisBoardController).GetField("_analysisBoardEnginePath", flags)!.SetValue(controller, engine);
        typeof(AnalysisBoardController).GetField("_analysisBoardEngineName", flags)!.SetValue(controller, "Stockfish");

        var game = new GameAnalysisRequest { WhiteName = "Paul Morphy", BlackName = "Duke & Count", Result = "1-0" };
        var board = ChessBoard.LoadFromFen(Start, AutoEndgameRules.All);
        const string line = "e4 e5 Nf3 d6 d4 Bg4 dxe5 Bxf3 Qxf3 dxe5 Bc4 Nf6 Qb3 Qe7 Nc3 c6 Bg5 b5 Nxb5 cxb5 Bxb5+ Nbd7 O-O-O Rd8 Rxd7 Rxd7 Rd1 Qe6 Bxd7+ Nxd7 Qb8+ Nxb8 Rd8#";
        foreach (var san in line.Split(' '))
        {
            int ply = game.Moves.Count;
            string before = board.ToFen();
            board.Move(san);
            game.Moves.Add(new GameAnalysisMoveInput { MoveNumber = ply / 2 + 1, PlyIndex = ply, IsWhiteMove = ply % 2 == 0,
                MoveText = san, FenBefore = before, FenAfter = board.ToFen() });
        }
        Check(board.IsEndGame, "Game must reach mate");
        using var form = new GameAnalysisForm { StartPosition = FormStartPosition.Manual, Location = new(-9000, -9000),
            Region = new Region(Rectangle.Empty), ShowInTaskbar = false };
        T Field<T>(string name) => (T)typeof(GameAnalysisForm).GetField(name, flags)!.GetValue(form)!;
        object? Call(string name, params object[] args) => typeof(GameAnalysisForm).GetMethod(name, flags)!.Invoke(form, args);
        var button = Field<Button>("_analysisToggleButton");
        var grid = Field<DataGridView>("_movesGrid");
        var status = Field<Label>("_statusLabel");
        static void Pump(int ms)
        {
            long until = Environment.TickCount64 + ms;
            do { Application.DoEvents(); Thread.Sleep(2); } while (Environment.TickCount64 < until);
        }
        void WaitFor(Func<bool> ready, int ms = 30000)
        {
            long end = Environment.TickCount64 + ms;
            while (!ready() && Environment.TickCount64 < end) Pump(5);
            Check(ready(), "Timed out: " + status.Text);
        }
        void Screenshot(string name, int width = 1260, int height = 840)
        {
            form.Size = new Size(width, height);
            Pump(25);
            var visible = form.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
            foreach (var c in visible)
            {
                Check(form.ClientRectangle.Contains(c.Bounds), "Out of bounds: " + c.AccessibleName);
                Check(!visible.Any(x => x != c && c.Bounds.IntersectsWith(x.Bounds)), "Overlap: " + c.AccessibleName);
            }
            using var image = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            image.Save(Path.Combine(directory, name + ".png"), ImageFormat.Png);
        }
        form.LoadAnalysis(game, "Stockfish", 9, 1, 32);
        form.Show();
        Screenshot("ready", 960, 670);
        var input = Field<TextBox>("_depthValueLabel");
        input.Text = "98";
        Call("CommitDepthText");
        Check(input.Text == BuildLimits.MaxDepth.ToString(), "Depth clamp");
        input.Text = "9";
        Call("CommitDepthText");
        Check(grid.RowCount == 33, "Preloaded moves");
        int completed = 0;
        GameAnalysisWindowData? result = null;
        GameAnalysisMoveResult? selected = null;
        form.AnalysisCompleted += data => { result = data; completed++; };
        form.MoveSelected += move => selected = move;
        form.AnalyzeRequested += controller.AnalyzeGameAsync;
        button.PerformClick();
        WaitFor(() => Field<List<GameAnalysisMoveResult>>("_results").Count > 0 || button.Text != "Stop");
        Check(button.Text == "Stop", "First result: " + status.Text);
        Screenshot("loading", 1080, 730);
        WaitFor(() => button.Text != "Stop");
        Pump(540);
        Check(completed == 1 && result!.MoveResults.Count == 33, "Analysis failed: " + status.Text);
        foreach (var m in result!.MoveResults)
            Check(m.BestMove.TrimEnd('+','#') != m.MoveText.TrimEnd('+','#') || m.Loss == 0, "Best move penalized");
        Call("ScrollTo", 9999);
        Check(grid.FirstDisplayedScrollingRowIndex > 0 && grid.Rows[32].Displayed, "Scroll to end");
        Call("ScrollTo", 0);
        Check(Field<Button>("_copyPgnButton").Enabled && Field<Button>("_coachButton").Enabled, "Actions after completion");
        Screenshot("done");
        Field<Button>("_coachButton").PerformClick();
        Pump(120);
        var coach = Field<Form>("_report");
        T Part<T>(string name) => (T)coach.GetType().GetField(name, flags)!.GetValue(coach)!;
        var practice = Part<Form>("_practice");
        var tutor = (Control)practice.GetType().GetField("_tutor", flags)!.GetValue(practice)!;
        T Lesson<T>(string name) => (T)tutor.GetType().GetField(name, flags)!.GetValue(tutor)!;
        var level = Lesson<ComboBox>("_level");
        var filter = Part<ComboBox>("_filter");
        var moment = Part<ComboBox>("_moment");
        void ReportShot(string file, int w, int h)
        {
            coach.Size = new(w, h);
            Pump(200);
            var visible = coach.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
            foreach (var c in visible)
            {
                Check(coach.ClientRectangle.Contains(c.Bounds), "Coach overflow: " + c.AccessibleName);
                Check(!visible.Any(x => x != c && c.Bounds.IntersectsWith(x.Bounds)), "Coach overlap: " + c.AccessibleName);
            }
            Check(tutor.Visible && level.Items.Count == 5, "Training toolbar");
            using var image = new Bitmap(coach.Width, coach.Height);
            coach.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            image.Save(Path.Combine(directory, file + ".png"), ImageFormat.Png);
        }
        WaitFor(() => Lesson<object?>("_set") != null);
        ReportShot("coach", 1280,860);
        Part<Button>("_overview").PerformClick();
        ReportShot("summary", 900,665);
        Check(Part<Label>("_reason").Text.Contains("Black:"), "Missing coaching summary");
        Part<Button>("_overview").PerformClick();
        filter.SelectedIndex = 1;
        Check(moment.Items.Count == game.Moves.Count, "All positions");
        moment.SelectedIndex = 0;
        WaitFor(() => Lesson<object?>("_set") != null);
        ReportShot("opening", 890,645);
        moment.SelectedIndex = 22;
        WaitFor(() => Lesson<object?>("_set") != null);
        level.SelectedIndex = 4;
        ReportShot("master", 1040,740);
        Lesson<Button>("_scan").PerformClick();
        Pump(1200);
        ReportShot("guided",1300,890);
        Part<Button>("_reset").PerformClick();
        WaitFor(() => Lesson<object?>("_set") != null);
        Part<Button>("_played").PerformClick();
        Pump(100);
        Check(((TextBox)practice.GetType().GetField("_fenTextBox", flags)!.GetValue(practice)!).Text == game.Moves[22].FenAfter,
            "Played move preview");
        Part<Button>("_best").PerformClick();
        Check(Lesson<Label>("_score").Text != "1 solved", "Engine replay counted as solved");
        ReportShot("alternative", 1420,930);
        Part<Button>("_step").PerformClick();
        Part<Button>("_reset").PerformClick();
        filter.SelectedIndex = 3;
        Check(moment.Items.Count == 16, "Black filter");
        Part<Button>("_flip").PerformClick();
        ReportShot("flipped", 960,680);
        coach.Close();
        Pump(80);
        Check(coach.IsDisposed, "Coach close");
        var fit = typeof(GameAnalysisForm).Assembly.GetType("ChessKit.ReviewSizing")!.GetMethod("Fit",BindingFlags.NonPublic|BindingFlags.Static)!;
        var ultra = (Size)fit.Invoke(null,[new Rectangle(0,0,5120,1440),new Size(890,645),Size.Empty,96])!;
        Check(ultra.Width <= 1300 && ultra.Height <= 900,"Ultrawide default");
        Call("SortGrid", 5);
        var rows = Field<int[]>("_rowMap");
        Check(result!.MoveResults[rows[0]].Loss == result.MoveResults.Max(m => m.Loss), "Loss ordering");
        var bounds = Field<Rectangle>("_lastChartPlotBounds");
        var point = new Point(bounds.Left + (int)Math.Round(bounds.Width * 19 / 33d), bounds.Top + 20);
        int index = (int)Call("ChartIndex", point)!;
        Call("SelectMove", index);
        Check(index == 18 && selected!.MoveText == "Nxb5" && grid.CurrentRow!.Index == Array.IndexOf(rows, index), "Linked chart and table");
        Screenshot("selected", 900, 630);
        Check(grid.CurrentRow!.Displayed, "Selected move was lost during resize");
        if (Field<int[]>("_moments").Length > 0)
        {
            form.Size = new Size(1440, 980);
            int i = (int)Call("MomentAt", new Point(32,(int)typeof(GameAnalysisForm).GetProperty("MomentsY",flags)!.GetValue(form)! + 50))!;
            Call("SelectMove", i);
            Check(selected == result.MoveResults[i], "Moment selects correct move");
        }
        Screenshot("wide", 1520, 960);
        var shortGame = new GameAnalysisRequest { Result = "0-1" };
        var shortBoard = ChessBoard.LoadFromFen(Start, AutoEndgameRules.All);
        foreach (var san in new[] { "f3", "e5", "g4", "Qh4#" })
        {
            int ply = shortGame.Moves.Count;
            string before = shortBoard.ToFen();
            shortBoard.Move(san);
            shortGame.Moves.Add(new GameAnalysisMoveInput { MoveNumber = ply / 2 + 1, PlyIndex = ply, IsWhiteMove = ply % 2 == 0,
                MoveText = san, FenBefore = before, FenAfter = shortBoard.ToFen() });
        }
        form.LoadAnalysis(shortGame, "Stockfish", 9, 1, 32);
        button.PerformClick();
        WaitFor(() => button.Text != "Stop");
        Pump(420);
        Check(completed == 2 && result.MoveResults.Count == 4 && grid.Rows[3].Cells[3].Value as string == "0-1", "Black mate");
        Check((string)grid.Rows[2].Cells[3].Value! == "-M1", "White evaluation before mate");
        Check((string)grid.Rows[2].Cells[5].Value! == "Mate" && (string)grid.Rows[2].Cells[6].Value! == "Blunder",
            "Opening trap should not hide forced mate");
        Check(Field<int[]>("_moments").Contains(2), "Missing critical move in short game");
        Screenshot("black", 1120, 760);
        bounds = Field<Rectangle>("_lastChartPlotBounds");
        Check((int)Call("ChartIndex", new Point(bounds.Right, bounds.Bottom))! == 3, "Final chart point");
        form.LoadAnalysis(game, "Stockfish", 25, 1, 32);
        button.PerformClick();
        Pump(250);
        var token = Field<CancellationTokenSource>("_active").Token;
        button.PerformClick();
        Check(token.IsCancellationRequested && button.Text == "Analyze", "Engine cancellation");
        form.AnalyzeRequested -= controller.AnalyzeGameAsync;
        var late = new TaskCompletionSource<GameAnalysisWindowData>();
        form.AnalyzeRequested += (_, _, _, _) => late.Task;
        button.PerformClick();
        Pump(15);
        button.PerformClick();
        form.LoadAnalysis(new GameAnalysisRequest { WhiteName = "White: exceptionally long player name",
            BlackName = "Black: exceptionally long player name", Moves = game.Moves }, "Stockfish Universal", 12, 4, 256);
        late.SetResult(result);
        Pump(120);
        Check(completed == 2 && Field<List<GameAnalysisMoveResult>>("_results").Count == 0, "Stale result accepted");
        Screenshot("long", 920, 640);
        BuildLimits.SetLicensedAccessor(() => false);
        form.LoadAnalysis(game, "Stockfish", 9, 1, 32);
        Check(grid.RowCount == BuildLimits.GameAnalysisPlyLimit, "Free game review limit");
        Screenshot("free", 1024, 700);
        late = new TaskCompletionSource<GameAnalysisWindowData>(TaskCreationOptions.RunContinuationsAsynchronously);
        button.PerformClick();
        Pump(20);
        var closing = Field<CancellationTokenSource>("_active").Token;
        form.Dispose();
        late.SetResult(result);
        Pump(250);
        Check(closing.IsCancellationRequested && completed == 2, $"Close cancels pending run: token {closing.IsCancellationRequested}, completed {completed}");
    }
}
