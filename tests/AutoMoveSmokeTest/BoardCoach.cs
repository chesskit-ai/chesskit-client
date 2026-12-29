using System.Collections;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using Chess;
using ChessKit;

internal static partial class Program
{

    private static void TestBoardCoach(string output)
    {
        Directory.CreateDirectory(output);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Control.CheckForIllegalCrossThreadCalls = true;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        static T F<T>(object target, string name) => (T)target.GetType().GetField(name, flags)!.GetValue(target)!;
        static object? Invoke(object target, string name, params object[] args) =>
            target.GetType().GetMethod(name, flags)!.Invoke(target, args);
        static object Prop(object target, string name) => target.GetType().GetProperty(name)!.GetValue(target)!;
        using var board = new AnalysisBoardForm { StartPosition = FormStartPosition.Manual, Location = new(-9000, -9000) };
        board.Region = new Region(Rectangle.Empty);
        board.Show();
        board.Size = new(1160, 900);
        Application.DoEvents();
        var pane = F<Panel>(board, "_tutor");
        var toggle = F<Button>(board, "_coachToggle");
        var level = F<ComboBox>(pane, "_level");
        var compare = F<Button[]>(pane, "_compare");
        level.SelectedIndex = 1;
        string LabelText(string name) => F<Label>(pane, name).Text;
        void Hit(string name)
        {
            var control = F<Button>(pane, name);
            Check(control.Visible && control.Enabled, "Cannot use " + name);
            control.PerformClick();
            if (name == "_verify")
            {
                var watch = Stopwatch.StartNew();
                while (F<object?>(pane, "_checking") != null && watch.ElapsedMilliseconds < 12000)
                {
                    Application.DoEvents();
                    Thread.Sleep(2);
                }
                Check(F<object?>(pane, "_checking") == null, "Line check did not stop");
            }
        }
        void Wait()
        {
            var watch = Stopwatch.StartNew();
            while (F<object?>(pane, "_work") != null && watch.ElapsedMilliseconds < 8000)
            {
                Application.DoEvents();
                Thread.Sleep(2);
            }
            Application.DoEvents();
            var set = F<object?>(pane, "_set");
            Check(set != null && (string)Prop(set, "Fen") == F<ChessBoard>(board, "_board").ToFen(),
                "Stale lesson: " + LabelText("_title"));
            Console.WriteLine($"{LabelText("_title")} (pump {watch.ElapsedMilliseconds}ms)");
        }
        void LayoutCheck()
        {
            var content = F<Panel>(pane, "_content");
            Check(!pane.HorizontalScroll.Visible, $"Horizontal scrollbar: {pane.ClientSize} {content.Bounds}");
            foreach (Control c in content.Controls)
            {
                if (!c.Visible) continue;
                Check(content.ClientRectangle.Contains(c.Bounds), "Out of bounds: " + c.Text);
                if (c is Label)
                {
                    int height = TextRenderer.MeasureText(c.Text, c.Font, new Size(c.Width, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height;
                    Check(c.Height >= height, "Clipped: " + c.Text);
                }
                foreach (Control other in content.Controls)
                    if (other != c && other.Visible) Check(!c.Bounds.IntersectsWith(other.Bounds), c.Text + " overlaps " + other.Text);
            }
            Check(!toggle.Bounds.IntersectsWith(F<Button>(board,"_moveReplayButton").Bounds), "Replay button overlap");
            Check(!toggle.Bounds.IntersectsWith(F<Label>(board,"_turnLabel").Bounds), "Turn label overlap");
            Check(pane.Bottom < F<Button>(board,"_jumpStartButton").Top,"Navigation overlaps");
        }
        Bitmap Capture()
        {
            var rect = board.ClientRectangle;
            var bitmap = new Bitmap(rect.Width, rect.Height);
            using var g = Graphics.FromImage(bitmap);
            using var e = new PaintEventArgs(g, rect);
            g.Clear(board.BackColor);
            Invoke(board, "OnPaint", e);
            foreach (Control c in board.Controls)
                if (c.Visible && c.Width > 0 && c.Height > 0) c.DrawToBitmap(bitmap, c.Bounds);
            return bitmap;
        }
        void Snap(string file)
        {
            Application.DoEvents();
            LayoutCheck();
            using var frame = Capture();
            if (pane.AutoScrollPosition.Y == 0 && F<Label>(pane, "_title") is { Visible: true } title)
            {
                var rect = board.RectangleToClient(title.RectangleToScreen(title.ClientRectangle));
                int bright = 0;
                for (int y = rect.Top; y < rect.Bottom; y++)
                    for (int x = rect.Left; x < rect.Right; x++)
                        if (frame.GetPixel(x,y).G > 165) bright++;
                Check(bright > 12, "Overpainted heading: " + file);
            }
            frame.Save(Path.Combine(output, file + ".png"), ImageFormat.Png);
        }
        void Play(string uci, bool wait = true)
        {
            Point Centre(int i)
            {
                var rect = F<Rectangle>(board, "_boardRect");
                var pos = new Position((short)(uci[i] - 'a'), (short)(uci[i + 1] - '1'));
                return Point.Round((PointF)Invoke(board,"GetBoardSquareCenter",pos,rect.Width / 8)!);
            }
            foreach (var p in new[] { Centre(0), Centre(2) })
            {
                var click = new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0);
                Invoke(board, "AnalysisBoardForm_MouseDown", board, click);
                Invoke(board, "AnalysisBoardForm_MouseUp", board, click);
            }
            if (wait) Wait();
        }
        void Load(string fen, string theme)
        {
            Invoke(board, "LoadFenText", fen);
            Wait();
            string title = LabelText("_title");
            for (int i = 0; i < 5 && title != theme && F<Button>(pane, "_another").Visible; i++)
            {
                Hit("_another");
                title = LabelText("_title");
            }
            Check(title == theme, "Missing " + theme + " for " + fen + ", found " + title);
        }

        using (var toolbar = new SettingsToolbarForm())
        {
            void Set(string name, object value) => toolbar.GetType().GetField(name, flags)!.SetValue(toolbar,value);
            Set("_lastLatencyMs", (long)137);
            Set("_signalBars", 3);
            foreach (bool on in new[]{ false, true, false })
            {
                Set("_toolbarNetworkStatsEnabled", on);
                var metrics = (string)Invoke(toolbar,"BuildMetricsText")!;
                Check(on ? metrics.StartsWith("137 ms") && metrics.Contains("KB/s") : metrics.Length == 0, "Inverted readout");
                int edge = ((IEnumerable)F<object>(toolbar,"_buttons")).Cast<object>().Max(b =>
                    ((Rectangle)(b.GetType().GetProperty("Bounds")?.GetValue(b) ?? b.GetType().GetField("Bounds")!.GetValue(b)!)).Right);
                foreach (int width in new[]{edge + 275,edge + 820})
                {
                    using var frame = new Bitmap(width,32);
                    using var g = Graphics.FromImage(frame);
                    g.Clear(toolbar.BackColor);
                    Invoke(toolbar,"DrawPerformanceMetrics",g,new Rectangle(0,0,width,32));
                    var dot = F<Rectangle>(toolbar,"_dotHitRect");
                    Check(!dot.IsEmpty && (dot.Left - edge >= 54) == on, $"Missing latency: {dot} / {on}");
                    frame.Save(Path.Combine(output,$"network-{on}-{width}.png"), ImageFormat.Png);
                }
            }
        }

        Check(!pane.Visible && toggle.Enabled,"Initial state");
        foreach (var size in new[]{new Size(920,760),new Size(1160,900),new Size(1920,1080),new Size(1024,1200)})
        {
            board.Size = size;
            foreach (string tab in new[]{"_matchTab","_movesTab","_analysisTab"})
            {
                F<Button>(board,tab).PerformClick();
                Application.DoEvents();
                var visible = board.Controls.Cast<Control>().Where(c=>c.Visible && c.Width>1 && c.Height>1).ToList();
                foreach(var c in visible)
                {
                    Check(board.ClientRectangle.Contains(c.Bounds), $"Out of bounds {c.Text} {c.Bounds}");
                    foreach(var d in visible)
                        if (c!=d) Check(!c.Bounds.IntersectsWith(d.Bounds), $"{size}: {c.Text} {c.Bounds} overlaps {d.Text} {d.Bounds}");
                }
                var playArea = F<Rectangle>(board, "_boardRect");
                Check(playArea.Width==playArea.Height && playArea.Width%8==0,"Uneven squares");
                using var screenshot = Capture();
                screenshot.Save(Path.Combine(output,$"{tab}-{size.Width}.png"),ImageFormat.Png);
            }
        }
        board.Size = new(1160,900);
        toggle.PerformClick();
        Wait();
        Check(pane.Visible, "Tutor invisible");
        void Theory()
        {
            Check(F<object?>(pane, "_challenge") == null && F<object?>(pane, "_last") == null,
                "Exercise left active during theory");
            foreach (string name in new[] { "_yes", "_no", "_hint", "_retry", "_another", "_line", "_verify", "_map", "_nextPlan", "_counter", "_watch", "_revise" })
                Check(!F<Control>(pane, name).Visible, "Theory contains " + name);
            Check(F<Button>(pane, "_book").Visible && !LabelText("_question").Contains('?'), "Missing commentary");
            Check(!LabelText("_score").Contains("solved"), "Score in opening");
            Check(!F<bool>(pane,"_scanning") && F<object?>(pane,"_loadingTour")==null,
                "Guided scan interrupted book without an explicit request");
            LayoutCheck();
        }
        Theory();
        Snap("opening");
        var gameTabs = F<Button[]>(pane, "_gameTitles");
        var played = F<Button[]>(pane, "_playedMoves");
        Hit("_games");
        Check(gameTabs.All(t => t.Visible) && played.All(t => t.Visible), "Missing initial title choices");
        Check(LabelText("_title").Contains("Carlsen") && LabelText("_detail").StartsWith("1. e4"), "Wrong GM game");
        Thread.Sleep(520);
        Snap("games-start");
        played[1].PerformClick();
        Check(LabelText("_detail").StartsWith("1. d4"), "Did not switch GM example");
        foreach (var t in gameTabs)
        {
            t.PerformClick();
            Check(LabelText("_title").StartsWith(t.Text.Split('\n')[0]), "Wrong title");
            LayoutCheck();
        }
        Hit("_games");
        Theory();
        Check(LabelText("_note").Contains("2700+") && !LabelText("_bookText").Contains("2200"), "Opening not elite");
        Check(compare.Any(b => b.Text == "e4"), "Missing opening book");
        if (Environment.GetEnvironmentVariable("CHESSKIT_COACH_REPEAT") == "1")
        {
            F<TextBox>(board, "_fenTextBox").TextChanged += (_, _) =>
            {
                if (F<ChessBoard>(board, "_board").ToFen() == Start && F<int>(board, "_historyIndex") != 0)
                    Console.WriteLine(Environment.StackTrace);
            };
            for (int iteration = 0; iteration < 35; iteration++)
            {
                Invoke(board,"LoadFenText",Start);
                Wait();
                Hit("_games");
                played[1].PerformClick();
                foreach (var t in gameTabs) t.PerformClick();
                Hit("_games");
                var expected = new ChessBoard();
                foreach (string uci in new[] { "e2e4", "e7e5", "g1f3", "b8c6", "f1b5", "a7a6" })
                {
                    expected.Move(expected.Moves(false, true).First(m => (string)typeof(AnalysisBoardForm)
                        .GetMethod("ToUciMove", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [m])! == uci));
                    Play(uci);
                    string actual = F<ChessBoard>(board,"_board").ToFen();
                    Check(expected.ToFen() == actual, $"Unexpected board after {iteration} {uci}: {actual}");
                }
            }
            Console.WriteLine("Repeated games audit: 35 runs x 6 plies");
            board.Close();
            return;
        }
        Play("e2e4");
        Theory();
        Play("e7e5");
        Theory();
        Play("g1f3");
        Theory();
        Snap("theory");
        Check(LabelText("_detail").Contains("Nf3") && LabelText("_detail").Contains("e5"), "Missing last-move reason");
        Check(compare.Any(b => b.Text == "Nc6"), "Empty book: " + LabelText("_bookText"));
        compare[1].PerformClick();
        Thread.Sleep(520);
        Snap("variation");
        Check(LabelText("_note").Contains(compare[1].Text), "Continuation not selected");
        Hit("_book");
        Theory();
        Check(compare.All(b => !b.Visible), "Hide continuations failed");
        Hit("_book");
        Play("a7a5");
        if (F<Button>(pane,"_book").Visible) Play("h2h4");
        Check(!F<Button>(pane,"_book").Visible && F<Button>(pane,"_hint").Visible &&
            !F<Button>(pane,"_yes").Visible, "Book exit incorrectly graded");
        Invoke(board, "StepHistory", -1);
        Wait();
        Theory();
        Invoke(board,"LoadFenText",Start);
        Wait();
        foreach (var m in new[]{"g1f3","d7d5","d2d4","g8f6","c2c4","e7e6"}) Play(m);
        Theory();
        string transposed = LabelText("_title");
        Hit("_games");
        string gameLine = LabelText("_detail");
        Invoke(board,"LoadFenText",Start);
        Wait();
        foreach (var m in new[]{"d2d4","g8f6","c2c4","e7e6","g1f3","d7d5"}) Play(m);
        Theory();
        Check(transposed == LabelText("_title"), "Different move order changed the opening");
        Hit("_games");
        Check(LabelText("_detail") == gameLine, "Recorded game changed by transposition");
        Hit("_games");
        Invoke(board,"LoadFenText",Start);
        Wait();
        foreach (var m in new[]{"e2e4","e7e6","d2d4","d7d5","e4e5"}) Play(m);
        Theory();
        for (int i = 0; i < 5; i++)
        {
            level.SelectedIndex = i;
            Theory();
            Check(LabelText("_title").Contains("French") && LabelText("_question").Contains("d4"), "Missing pawn chain");
        }
        Snap("french");
        board.Size = new(920, 760);
        Snap("compact-french");
        pane.AutoScrollPosition = new Point(0, 1000);
        Snap("compact-detail");
        board.Size = new(1160, 900);
        level.SelectedIndex = 1;
        const string rooks = "r4rk1/ppp2ppp/2npbn2/4p3/4P3/2NP1N2/PPP2PPP/R1B2RK1 w - - 0 11";
        Load(rooks, "Connect the rooks");
        Snap("rook-plan");
        Hit("_hint");
        Snap("rook-hint");
        Check(LabelText("_detail").Contains("bishop"), "Wrong connecting piece");
        Hit("_hint");
        var watchHint = Stopwatch.StartNew();
        for (int i = 0; i < 6; i++)
        {
            while (watchHint.ElapsedMilliseconds < i * 120) { Application.DoEvents(); Thread.Sleep(1); }
            Snap("line" + i);
        }
        Check(compare[1].Visible && compare.Where(b => b.Visible).All(b => b.Text != "Bh6"), "Missing comparison or hanging bishop");
        string first = LabelText("_detail");
        compare[1].PerformClick();
        Check(first != LabelText("_detail") && LabelText("_detail").Contains(compare[1].Text), "Compare did not update");
        board.SetBoardFlipped(true);
        Snap("flipped");
        Play("c1e3");
        level.SelectedIndex = 2;
        Snap("feedback");
        Check(LabelText("_eyebrow") == "WHITE PLAYED" && !LabelText("_detail").Contains("unprotected"), "Defended pawn treated as free");
        var line = F<TextBox>(pane, "_line");
        Check(line.Visible && !F<Button>(pane, "_yes").Visible, "Advanced lesson not active");
        line.Text = "Qa99";
        Hit("_verify");
        Check(LabelText("_note").Contains("legal") && line.Visible, "Invalid line passed");
        level.SelectedIndex = 0;
        Check(!line.Visible && !F<Button>(pane,"_yes").Visible, "Beginner input");
        level.SelectedIndex = 1;
        Hit("_yes");
        Snap("prediction");
        Check(LabelText("_question").Contains("rooks"), "Missed alternative bishop move");
        Hit("_retry");
        Wait();
        Check(F<ChessBoard>(board,"_board").ToFen() == rooks, "Retry changed board");
        Play("c1e3");
        string score = LabelText("_score");
        Hit("_retry");
        Wait();
        Play("c1e3");
        Check(LabelText("_score") == score, "Repeat score");
        Hit("_another");
        board.SetBoardFlipped(false);
        board.Size = new Size(920, 760);
        Load("4k3/8/4q3/1N6/8/8/8/K7 w - - 0 1", "Two targets");
        Hit("_hint");
        Hit("_hint");
        Thread.Sleep(520);
        Snap("fork");
        level.SelectedIndex = 4;
        Play("b5c7");
        Snap("master");
        Check(line.Visible && LabelText("_detail").Contains("Line 1"), "No calculation");
        string unchanged = F<ChessBoard>(board,"_board").ToFen();
        string ExampleLine()
        {
            var exercise = F<object>(pane, "_exercise");
            var moves = (HashSet<string>)Prop(exercise, "Replies");
            var sim = ChessBoard.LoadFromFen(unchanged, AutoEndgameRules.All);
            var uci = moves.First();
            var variation = new List<string>();
            for (int ply = 0; ply < (int)Prop(exercise,"Depth") && !sim.IsEndGame; ply++)
            {
                var m = ply == 0 ? (Move)typeof(AnalysisBoardForm).GetMethod("ResolveMoveTokenForBoard",
                    BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [sim, uci])! : sim.Moves(false,true).First();
                variation.Add(m.San!);
                sim.Move(m);
            }
            return string.Join(" ", variation);
        }
        var branch = ExampleLine();
        line.Text = branch;
        Hit("_verify");
        Check(LabelText("_detail").Contains("Line 2"), $"Missing alternative: {branch} -> {LabelText("_detail")} {LabelText("_note")}");
        line.Text = branch;
        Hit("_verify");
        Check(line.Visible && LabelText("_note").Contains("repeats"), "Duplicate branch counted");
        line.Text = ExampleLine();
        Hit("_verify");
        Check(!line.Visible && unchanged == F<ChessBoard>(board,"_board").ToFen(), "Calculation changed the board");
        Snap("master-feedback");
        Check(F<Button>(pane, "_watch").Visible && compare[0].Visible && compare[1].Visible, "Missing branch controls");
        Console.WriteLine(LabelText("_method") + " / " + LabelText("_detail"));
        compare[0].PerformClick();
        Check(LabelText("_perspective").StartsWith(compare[0].Text), "Selected wrong branch");
        Hit("_revise");
        Check(line.Visible && line.Text.Length > 0 && LabelText("_detail").Contains("Line 1"), "Cannot revise");
        foreach (int i in new[]{2,3})
        {
            level.SelectedIndex = i;
            string sample = ExampleLine();
            Check(sample.Split(' ').Length == (i == 2 ? 1 : 3), "Wrong depth");
            Check(unchanged == F<ChessBoard>(board,"_board").ToFen(), "Line validator moved pieces");
            line.Text = sample;
            Hit("_verify");
            Check(!line.Visible && LabelText("_detail").Length > 0 && LabelText("_method").Length > 0, "Review missing: " + LabelText("_note"));
        }
        // Calculate without playing either side. 1.g4? allows ...Qh4#, but
        // 1...Nc6 cooperates. Both lines are legal; only one tests the threat.
        level.SelectedIndex = 3;
        const string mateThreat = "rnbqkbnr/1ppp1ppp/p7/4p3/8/P4P2/1PPPP1PP/RNBQKBNR w KQkq - 0 3";
        Invoke(board, "LoadFenText", mateThreat);
        Wait();
        line.Text = "g4 Nc6 d3";
        Hit("_verify");
        Check(!line.Visible && LabelText("_detail").Contains("Qh4#") && LabelText("_detail").Contains("ply 2"),
            "Cooperative defence was accepted: " + LabelText("_detail") + LabelText("_note"));
        Check(F<Button>(pane, "_counter").Visible && F<ChessBoard>(board,"_board").ToFen() == mateThreat, "Counterline mutated board");
        Check(LabelText("_detail").Contains("g3") && LabelText("_detail").Contains("f2"), "Missing mating diagonal");
        Snap("defence");
        var review = ((IList)F<object>(pane,"_reviews"))[0]!;
        Array counterline = (Array)Prop(review,"Alternative");
        Check(counterline.Length == 3 && (string)Prop(counterline.GetValue(1)!, "MoveText") == "g4", "Lost played prefix");
        var dialogType = typeof(AnalysisBoardForm).GetNestedType("MoveReplay", BindingFlags.NonPublic)!;
        using (var window = (Form)Activator.CreateInstance(dialogType, board, counterline)!)
        {
            Check(window.Text == "ChessKit  |  Coach variation" && F<int>(window, "_index") == 0, "Wrong replay");
            Invoke(window, "Seek", 2);
            Check(F<int>(window, "_index") == 2, "Did not reach counterexample");
        }
        Hit("_revise");
        line.Text = "g4 Qh4#";
        Hit("_verify");
        Check(!line.Visible && LabelText("_note").Contains("Checkmate"), "Missed terminal branch");
        Hit("_revise");
        line.Text = "g4 Nc6 d3";
        F<Button>(pane,"_verify").PerformClick();
        F<Button>(pane,"_verify").PerformClick();
        Check(!F<Button>(pane,"_verify").Enabled, "Search allowed duplicate submission");
        level.SelectedIndex = 0;
        Check(F<object?>(pane,"_checking") == null && !line.Visible, "Level change did not cancel");
        level.SelectedIndex = 4;
        board.Size = new(1160, 900);
        const string isolated = "2r2rk1/pp2qppp/4pn2/8/3P4/2N2N2/PP2QPPP/2R2RK1 w - - 0 17";
        Invoke(board, "LoadFenText", isolated);
        Wait();
        Check(LabelText("_title")=="Evaluate the alternatives" && !F<Button>(pane,"_map").Visible,
            "Master practice revealed the plan before the player compared candidates");
        level.SelectedIndex = 3;
        Wait();
        Check(LabelText("_question").Contains("isolated") && LabelText("_perspective").Contains("d5"), "No IQP plan");
        Check(LabelText("_perspective").Contains("d5 exd5") && LabelText("_perspective").Contains("Qxe7"), "Missing intermediate capture");
        void OpenScan()
        {
            Hit("_scan");
            var watch = Stopwatch.StartNew();
            while (F<object?>(pane, "_loadingTour") != null && watch.ElapsedMilliseconds < 12000)
            {
                Application.DoEvents();
                Thread.Sleep(2);
            }
            Check(F<bool>(pane,"_scanning"), "Failed to build guided scan: " + LabelText("_note"));
        }
        const string bishop = "rn1qkb1r/pp2pppp/5n2/2p2b2/2B5/2N2N2/PPPP1PPP/R1BQ1RK1 w kq - 6 7";
        Invoke(board, "LoadFenText", "rnbqkb1r/pp2pppp/5n2/2p5/2B5/2N2N2/PPPP1PPP/R1BQ1RK1 b kq - 5 6");
        Wait();
        Play("c8f5");
        Check(F<ChessBoard>(board, "_board").ToFen() == bishop, "Did not reproduce Bf5");
        Wait();
        OpenScan();
        ValidateTour(F<object>(pane,"_tour"), F<ChessBoard>(board,"_board"));
        F<Button[]>(pane, "_lenses")[2].PerformClick();
        Hit("_playScan");
        Check(LabelText("_turnBanner") == "White to play" && F<Label>(pane,"_turnBanner").Visible &&
            (string)Prop(F<object>(pane,"_set"),"Side") == "White", "Wrong turn in scan");
        var picks = F<Button[]>(pane,"_predict");
        Check(picks.All(b=>b.Visible), "Missing prediction");
        Snap("bishop");
        if (LabelText("_question").Contains("Ne5"))
            Check(LabelText("_question").Contains("f7") && LabelText("_question").Contains("c4"), "Missed joint pressure");
        foreach (var pick in picks)
        {
            pick.PerformClick();
            Check(LabelText("_detail").Length > 0, "Reply feedback missing");
        }
        board.Size = new(1920,1080);
        Snap("bishop-reveal");
        Hit("_scan");
        Hit("_scan");
        Invoke(board, "LoadFenText", Start);
        Wait();
        Check(!F<bool>(pane,"_scanning") && F<object?>(pane,"_loadingTour") == null, "Scan survived change of board");
        board.Size = new(1160,900);
        const string shared = "1nbq1rk1/r2pnppp/p3p3/1p6/4P3/1NNB4/PPP1QPPP/R3K2R w KQ - 0 12";
        Invoke(board, "LoadFenText", shared);
        Wait();
        int gameIndex = F<int>(board, "_historyIndex");
        Hit("_games");
        Thread.Sleep(550);
        Snap("games-shared");
        Check(gameTabs.All(b => b.Visible) && played[0].Text.Contains("e5") &&
            played[1].Visible && LabelText("_detail").StartsWith("11. e5"), "Missing GM comparison on shared board: " + LabelText("_detail"));
        Check(LabelText("_note").Contains("Nbc6 attacks the pawn on e5") &&
            LabelText("_note").Contains("f4 reinforces e5"), "Missed reinforcement: " + LabelText("_note"));
        board.Size = new(920, 760);
        gameTabs[1].PerformClick();
        Check(LabelText("_detail").Contains("O-O-O") && !played[1].Visible, "Wrong FM game");
        board.SetBoardFlipped(true);
        Thread.Sleep(550);
        Snap("games-flipped");
        Hit("_contrast");
        Check(LabelText("_note").Contains("e5 claims space") && LabelText("_note").Contains("O-O-O settles the king"), "Comparison used a third game");
        Snap("games-split");
        Hit("_contrast");
        gameTabs[0].PerformClick();
        gameTabs[2].PerformClick();
        Hit("_contrast");
        Check(!LabelText("_note").Contains("instead of Qe3"), "Same first move mistaken for a different one");
        Snap("shared-first");
        Hit("_contrast");
        gameTabs[1].PerformClick();
        board.SetBoardFlipped(false);
        var selectedGame = F<object>(pane, "_selectedGame");
        var lineToReplay = (Array)Prop(selectedGame, "Line");
        Check(((Uri)Prop(selectedGame, "Source")).Host == "lichess.org", "No game source");
        using (var window = (Form)Activator.CreateInstance(dialogType, board, lineToReplay)!)
        {
            Invoke(window, "Seek", lineToReplay.Length - 1);
            Check(F<int>(window, "_index") == lineToReplay.Length - 1, "Game replay failed");
        }
        Hit("_games");
        Check(F<int>(board,"_historyIndex") == gameIndex && F<ChessBoard>(board,"_board").ToFen() == shared, "Game replay changed the board");
        board.Size = new(1160, 900);
        OpenScan();
        Hit("_games");
        Check(!F<bool>(pane,"_playing") && !F<Button>(pane,"_forwardStep").Visible, "Scan is still playing");
        Hit("_games");
        Check(F<Button>(pane,"_forwardStep").Visible, "Lost scan");
        Hit("_scan");
        Invoke(board, "LoadFenText", "1n1q1rk1/rb2bppp/p3pn2/1p6/3N4/1P2PB2/PB1N1PPP/R2Q1RK1 w - - 0 11");
        Wait();
        Hit("_games");
        Check(!gameTabs[1].Visible && gameTabs.Count(t => t.Visible) == 3, "Invented a title");
        Snap("games-three");
        Invoke(board, "LoadFenText", isolated);
        Wait();
        Check(!F<Button>(pane, "_games").Visible && !gameTabs.Any(t => t.Visible), "Stale game comparison");
        OpenScan();
        var lenses = F<Button[]>(pane, "_lenses");
        Check(lenses.Length == 4 && lenses.All(l => l.Visible), "Missing title comparison");
        Check(F<bool>(pane, "_playing"), "Playback did not start");
        if (F<EngineManager>(board, "_analysisEngineManager").LocalEngines.Any(e => e.Type == EngineType.Stockfish))
            Check(LabelText("_method").Contains("Stockfish"), "No tactical check for scan");
        else Check(LabelText("_method").Contains("Analysis unavailable"), "Unlabelled fallback");
        var area = F<Rectangle>(board, "_boardRect");
        using (var startFrame = Capture())
        {
            Thread.Sleep(830);
            Application.DoEvents();
            using var finishFrame = Capture();
            int changed = 0;
            for (int y = area.Top; y < area.Bottom; y += 2)
                for (int x = area.Left; x < area.Right; x += 2)
                    if (startFrame.GetPixel(x, y) != finishFrame.GetPixel(x, y)) changed++;
            Check(changed > 50, "Guided scan did not animate the board");
        }
        var headings = new HashSet<string>();
        for (int i = 0; i < 4; i++)
        {
            lenses[i].PerformClick();
            Check(F<bool>(pane,"_playing") == (i != 3), "Unexpected autoplay for lens " + i);
            if (i != 3) Hit("_playScan");
            Check(!F<bool>(pane,"_playing") && LabelText("_note").Length == 0 &&
                !LabelText("_bookText").Contains("Similar decisions"), "Unrelated statistics in scan");
            if (i == 2) Check(LabelText("_title").Contains("Black's reply"), "Missing defensive perspective");
            headings.Add(LabelText("_method"));
            Snap("scan-" + new[]{"CM","FM","IM","GM"}[i]);
            bool single = LabelText("_score") == "1 / 1";
            if (single)
                Check(i == 3 && LabelText("_question").StartsWith("No verified plan comparison") &&
                    !F<Button>(pane,"_forwardStep").Enabled && !F<Button>(pane,"_backStep").Enabled &&
                    F<Button>(pane,"_inspectA").Visible && !F<Button>(pane,"_inspectB").Visible &&
                    LabelText("_bookText") == "", "Misleading single-line scan");
            else Hit("_forwardStep");
            Snap("step-" + new[]{"CM","FM","IM","GM"}[i]);
            if (F<Button>(pane,"_expand").Visible)
            {
                Hit("_expand");
                Check(LabelText("_detail").Length > 0,"No detail");
                Hit("_expand");
            }
            if (!single) Hit("_backStep");
            Check(F<int>(pane,"_scene") == 0, "Previous step failed");
            Check(F<ChessBoard>(board,"_board").ToFen() == isolated, "Tour changed host FEN");
        }
        Check(headings.Count == 4, "Duplicate perspectives");
        if (LabelText("_score") != "1 / 1") Hit("_forwardStep");
        board.SetBoardFlipped(true);
        Thread.Sleep(820);
        Snap("scan-flipped");
        board.SetBoardFlipped(false);
        board.Size = new(920, 760);
        while (F<Button>(pane,"_forwardStep").Enabled) Hit("_forwardStep");
        ValidateTour(F<object>(pane,"_tour"), F<ChessBoard>(board,"_board"));
        if (LabelText("_method").Contains("Illustrative"))
            Check(LabelText("_question").Contains("recaptures and attacks the queen on e7") &&
            LabelText("_question").Contains("nothing can recapture on d5"), "No comparison: " + LabelText("_question"));
        Snap("scan-compact");
        pane.AutoScrollPosition = new Point(0, 3000);
        Snap("scan-bottom");
        Hit("_playScan");
        Check(F<int>(pane,"_scene") == 0 && F<bool>(pane,"_playing"), "No scan restart");
        Hit("_scan");
        Check(!F<bool>(pane,"_scanning") && !F<System.Windows.Forms.Timer>(pane,"_tourClock").Enabled, "Scan timer leaked");
        board.Size = new(1160, 900);
        OpenScan();
        Hit("_scan");
        Check(line.Visible && F<Button>(pane, "_map").Visible, "Practice did not return");
        Hit("_map");
        Snap("strategy");
        string previous = LabelText("_title");
        Hit("_nextPlan");
        Check(previous != LabelText("_title"), "No second perspective");
        Snap("alternative");
        board.SetBoardFlipped(true);
        Snap("alternative-flipped");
        board.SetBoardFlipped(false);
        level.SelectedIndex = 3;
        line.Text = "d5 exd5 Qxe7";
        Hit("_verify");
        Check(!line.Visible && LabelText("_note").Length > 0, "Expected an exchange: " + LabelText("_note"));
        Console.WriteLine("IQP: " + LabelText("_detail") + " / " + LabelText("_note") + " / " + LabelText("_method"));
        if (F<EngineManager>(board, "_analysisEngineManager").LocalEngines.Any(e => e.Type == EngineType.Stockfish))
            Check(LabelText("_method").Contains("Stockfish"), "Real engine did not run");
        Snap("break");
        board.Size = new(920, 760);
        Snap("break-compact");
        pane.AutoScrollPosition = new Point(0, 2000);
        Snap("break-scrolled");
        level.SelectedIndex = 1;
        Load("4k3/4n3/8/8/8/8/8/3R2K1 w - - 0 1", "Pin a defender");
        Load("6k1/8/8/8/3P4/5N2/8/6K1 w - - 0 1", "Build an outpost");
        Load("6k1/8/8/4p3/8/3P4/8/6K1 w - - 0 1", "Activate the king");
        Check(!((IEnumerable)Prop(F<object>(pane,"_set"), "Lessons")).Cast<object>().Any(l =>
            (string)Prop(Prop(l,"Idea"),"Title") == "Change the pawn structure"), "Unprotected pawn push recommended");
        Load("6k1/8/8/4p3/8/2PP4/8/6K1 w - - 0 1", "Change the pawn structure");
        Load("6k1/8/8/3p4/8/5N2/8/6K1 w - - 0 1", "Blockade the isolated pawn");
        Load("k7/8/8/3pP3/8/8/8/K7 w - d6 0 2", "A fleeting chance");
        Load("7k/2P5/8/8/8/8/8/K7 w - - 0 1", "Choose a promotion");
        object AttemptFor(string uci) => ((IEnumerable)Prop(F<object>(pane, "_set"), "Attempts"))
            .Cast<object>().Single(a => (string)Prop(a, "Uci") == uci);
        bool TeachesExchange(string uci) => ((IEnumerable)Prop(AttemptFor(uci), "Ideas"))
            .Cast<object>().Any(i => (string)Prop(i, "Title") == "Count the exchange");
        Check(!TeachesExchange("c7c8q"), "Promotion on an empty square counted as a capture");
        Load("3r3k/2P5/8/8/8/8/8/K7 w - - 0 1", "Choose a promotion");
        Check(TeachesExchange("c7d8q"), "Capture with promotion was missed");
        Load("7k/8/8/8/3p4/8/4P3/K7 w - - 0 1", "Activate the king");
        Check(((string)Prop(AttemptFor("e2e4"), "Capture")).StartsWith("dxe3"), "En passant reply was missed");
        Load("7k/8/8/8/8/8/8/K3r3 w - - 0 1", "Answer the check");
        Load("7k/5Q2/6K1/8/8/8/8/8 w - - 0 1", "Close the net");
        Load("7k/6Q1/6K1/8/8/8/8/8 b - - 0 1", "Checkmate");
        Load("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1", "Stalemate");
        Snap("stalemate");
        Load("8/8/2k5/8/4P3/8/8/3K4 w - - 0 1", "Activate the king");
        for (int i = 0; i < 30; i++) Invoke(board, "LoadFenText", i % 2 == 0 ? Start : rooks);
        Wait();
        Check(F<ChessBoard>(board,"_board").ToFen() == rooks, "Last FEN did not win");
        foreach (var size in new[] { new Size(920,760), new Size(1160,900), new Size(1280,1024), new Size(1600,1200) })
        {
            board.Size = size;
            Application.DoEvents();
            LayoutCheck();
        }
        Hit("_scan");
        Invoke(board, "LoadFenText", Start);
        Check(!F<bool>(pane,"_scanning") && F<object?>(pane,"_loadingTour") == null, "Board change leaked scan");
        Play("d2d4", false);
        Play("d7d5");
        Theory();
        toggle.PerformClick();
        Check(!pane.Visible, "Coach still visible");
        Invoke(board, "ToggleMirrorMode");
        Check(!toggle.Enabled, "Coach available on mirror");
        Invoke(board, "ToggleMirrorMode");
        toggle.PerformClick();
        board.SetMatchDisplay(10, true, false, "01:00", "01:00", "White", 0, "Black", 0, 0, "Running");
        Check(!toggle.Enabled && !pane.Visible, "Coach active during a match");
        board.Close();
        var assembly = typeof(AnalysisBoardForm).Assembly;
        var path = assembly.GetManifestResourceNames().Single(s => s.EndsWith(".lichess_openings.coach.tsv"));
        using var data = new StreamReader(assembly.GetManifestResourceStream(path)!);
        int positions = 0, options = 0;
        var uciFor = typeof(AnalysisBoardForm).GetMethod("ToUciMove", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Move,string>>();
        var asKey = typeof(AnalysisBoardForm).GetNestedType("PositionTutor",BindingFlags.NonPublic)!
            .GetMethod("Key", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Func<string,Move[],string>>();
        while (data.ReadLine() is { } row)
        {
            if (row.StartsWith('#')) continue;
            var fields = row.Split('\t');
            var b = ChessBoard.LoadFromFen(fields[0] + " 0 1");
            var moves = b.Moves(false, true);
            Check(asKey(b.ToFen(), moves) == fields[0], "Key mismatch: " + fields[0]);
            positions++;
            int count = 0, elite = 0, lastElite = int.MaxValue;
            foreach (var option in fields[4].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = option.Split(':');
                Check(moves.Any(m => uciFor(m) == p[0]), $"Illegal option {p[0]} in {fields[0]}");
                int top = int.Parse(p[3]);
                Check(top <= lastElite && top <= int.Parse(p[1]), "Elite sort / count");
                lastElite = top;
                elite += top;
                if (int.Parse(p[1]) > 0)
                {
                    var game = ChessBoard.LoadFromFen(b.ToFen());
                    Check(p[4].Split(',')[0] == p[0], "Recorded continuation mismatch");
                    foreach (var uci in p[4].Split(','))
                    {
                        var move = game.Moves(false,false).FirstOrDefault(m => uciFor(m) == uci);
                        Check(move != null, "Illegal game sequence " + p[4]);
                        game.Move(move!);
                    }
                }
                count += int.Parse(p[1]);
                options++;
            }
            Check(elite == int.Parse(fields[5]) && count <= int.Parse(fields[3]), "Invalid game count");
        }
        Console.WriteLine($"Book audit: {positions} positions, {options} moves");
        var logic = typeof(AnalysisBoardForm).GetNestedType("PositionTutor", BindingFlags.NonPublic)!.GetMethod("Read")!;
        var tutor = typeof(AnalysisBoardForm).GetNestedType("PositionTutor", BindingFlags.NonPublic)!;
        var readGames = tutor.GetMethod("GamesAt")!;
        Array Matches(string fen) => (Array)readGames.Invoke(null, [fen, CancellationToken.None])!;
        Check(Matches(shared).Length == 5 && Matches(shared.Replace("0 12", "7 21")).Length == 5,
            "Clock-dependent matching");
        Check(Matches(shared.Replace("KQ", "-")).Length == 0 &&
            Matches(shared.Replace(" w ", " b ")).Length == 0, "Castling or turn mismatch");
        const string legalEp = "1nbq1rk1/1p1nbppp/3p4/2pPp3/1PP1P3/5N2/1B1NBPPP/Q3K2R w K c6 0 15";
        Check(Matches(legalEp).Length > 0 && Matches(legalEp.Replace(" c6 ", " - ")).Length == 0,
            "En passant mismatch");
        var zip = assembly.GetManifestResourceNames().Single(s => s.EndsWith(".lichess_openings.decisions.zip"));
        using (var archive = new System.IO.Compression.ZipArchive(assembly.GetManifestResourceStream(zip)!))
        {
            int matched = 0;
            foreach (var block in archive.Entries.Where((_, i) => i % 53 == 0))
            {
                using var reader = new StreamReader(block.Open());
                var row = reader.ReadLine()!.Split('\t');
                var records = Matches(row[0] + " 0 1");
                using var raw = System.Text.Json.JsonDocument.Parse(row[1]);
                Check(records.Length == raw.RootElement.GetArrayLength(), "Lost a game at " + row[0]);
                foreach (var record in records)
                {
                    var history = (Array)Prop(record!, "Line");
                    Check(((string)Prop(history.GetValue(0)!, "Fen")).StartsWith(row[0]) &&
                        !string.IsNullOrWhiteSpace((string)Prop(record!, "Comment")), "Empty or wrong game");
                    matched++;
                }
            }
            Console.WriteLine($"Game audit: {matched} excerpts in separate index blocks");
        }
        var tactic = tutor.GetMethod("Counterfactual", BindingFlags.Static | BindingFlags.NonPublic)!;
        var parse = tutor.GetMethod("Advance", BindingFlags.Static | BindingFlags.NonPublic)!;
        var wrong = ChessBoard.LoadFromFen(isolated);
        wrong.Move("d5");
        var better = ChessBoard.LoadFromFen(wrong.ToFen());
        wrong.Move("exd5");
        var defence = better.Moves(false, true).First(m => m.San == "Rce8");
        var snapshot = parse.Invoke(null, [better, defence])!;
        string reason = (string)tactic.Invoke(null, [wrong, better, snapshot])!;
        Check(reason.Contains("e6") && reason.Contains("blocks"), "Missing blocker: " + reason);
        var openFile = ChessBoard.LoadFromFen("2r2rk1/pp2qppp/2p2n2/3P4/8/2N2N2/PP2QPPP/2R2RK1 b - - 0 17");
        var undefended = ChessBoard.LoadFromFen(openFile.ToFen());
        undefended.Move("cxd5");
        var cover = openFile.Moves(false, true).First(m => m.San == "Rce8");
        var guarded = parse.Invoke(null, [openFile, cover])!;
        string defenceText = (string)tactic.Invoke(null, [undefended, openFile, guarded])!;
        Check(defenceText.Contains("Rxe7") && defenceText.Contains("Qxe7"), "Missing recapture: " + defenceText);
        var planner = tutor.GetMethod("Plans", BindingFlags.Static | BindingFlags.NonPublic)!;
        object[] Plans(string fen)
        {
            var b = ChessBoard.LoadFromFen(fen, AutoEndgameRules.All);
            return ((IEnumerable)planner.Invoke(null, [b, b.Moves(false,true)])!).Cast<object>().ToArray();
        }
        void Has(string fen, string key, string expected)
        {
            var plan = Plans(fen).FirstOrDefault(p => ((string)Prop(p,"Key")).StartsWith(key));
            Check(plan != null && ((string)Prop(plan!, "Evidence") + " " + Prop(plan!, "Contest")).Contains(expected),
                "Incorrect strategic reading: " + key + " " + expected + " " + fen);
        }
        void Lacks(string fen, string key) =>
            Check(!Plans(fen).Any(p => ((string)Prop(p,"Key")).StartsWith(key)), "False positive: " + key + " " + fen);
        Has("4r1k1/5ppp/8/3p4/3N4/4P3/5PPP/4R1K1 b - - 0 1", "isolated:d5", "knight blockades d4");
        Lacks("4r1k1/5ppp/4p3/3p4/3N4/4P3/5PPP/4R1K1 b - - 0 1", "isolated:d5");
        Has("6k1/8/3P4/8/8/8/6p1/3R2K1 w - - 0 1", "passer:White:d6", "supports");
        Has("6k1/8/3P4/8/8/8/3r4/6K1 w - - 0 1", "passer:White:d6", "attacks");
        Lacks("6k1/2p5/3P4/8/8/8/8/3R2K1 w - - 0 1", "passer:White:d6");
        Has("6k1/5n2/8/3N4/2P5/8/8/6K1 w - - 0 1", "post:Whited5", "c4");
        Lacks("6k1/2p2n2/8/3N4/2P5/8/8/6K1 w - - 0 1", "post:Whited5");
        Has("6k1/8/8/4p3/3n4/8/8/6K1 b - - 0 1", "post:Blackd4", "e5");
        Has("6k1/8/2p1p3/4P3/3P4/8/8/6K1 b - - 0 1", "chain:d4:e5", "c6-c5");
        Has("2r3k1/pp3ppp/2p5/3p4/3P4/8/PP3PPP/2R3K1 w - - 0 1", "minority:White", "b5");
        Has("2r3k1/5ppp/8/8/8/8/5PPP/2R3K1 w - - 0 1", "file:White", "c8");
        Has("5bk1/5ppp/8/8/8/8/5PPP/5BK1 w - - 0 1", "opposite:True", "second passer");
        Has("5bkr/5ppp/8/8/8/8/5PPP/5BK1 w - - 0 1", "opposite:False", "attack");
        Has("6k1/8/8/2p1p3/2P1P3/8/8/5BK1 w - - 0 1", "colour:White", "c4, e4");
        Has("6k1/5ppp/8/8/8/8/5PPP/2B2BK1 w - - 0 1", "pair:White", "both colours");
        Console.WriteLine("Strategic fixtures: passers, IQP, outposts, locked chains, minority attack, files and bishops");
        int early = 0;
        var startBoard = new ChessBoard();
        void Early(ChessBoard before, Move m)
        {
            var next = ChessBoard.LoadFromFen(before.ToFen());
            next.Move(m);
            var view = logic.Invoke(null, [next.ToFen(), 3, CancellationToken.None])!;
            string info = System.Text.Json.JsonSerializer.Serialize(view);
            var insight = MoveInsightExtractor.Extract(new GameAnalysisMoveResult { MoveNumber = 1, Classification = "Good",
                MoveText = m.San!, FenBefore = before.ToFen(), FenAfter = next.ToFen(), IsWhiteMove = before.Turn == PieceColor.White });
            Check(!info.Contains("promotion", StringComparison.OrdinalIgnoreCase) && !insight.PrimaryMotif.Contains("Promotion"),
                "Opening promotion lesson: " + next.ToFen());
            early++;
        }
        foreach (var m in startBoard.Moves(false,true))
        {
            Early(startBoard,m);
            var child = ChessBoard.LoadFromFen(startBoard.ToFen());
            child.Move(m);
            foreach (var reply in child.Moves(false,true)) Early(child, reply);
        }
        Console.WriteLine("Opening phase audit: " + early);
        var times = new List<double>();
        var random = new Random(451);
        var buildTour = tutor.GetMethod("BuildTour")!;
        static void ValidateTour(object tour, ChessBoard root)
        {
            var moves = root.Moves(false, true);
            foreach (Array route in (Array)Prop(tour, "Routes"))
            foreach (object step in route)
            {
                if (!(bool)Prop(step, "Arrow")) continue;
                var p = (Position[])Prop(step, "Focus");
                Check(moves.Any(m => m.OriginalPosition == p[0] && m.NewPosition == p[1]),
                    $"Wrong turn or illegal arrow: {Prop(step, "Heading")} {root.ToFen()}");
            }
            foreach (Array branch in (Array)Prop(tour,"Lines"))
            {
                var sim = ChessBoard.LoadFromFen(root.ToFen());
                foreach (var step in branch.Cast<object>().Skip(1))
                {
                    sim.Move((string)Prop(step, "MoveText"));
                    Check(sim.ToFen() == (string)Prop(step, "Fen"), "Replay diverged");
                }
            }
        }
        var engine = F<EngineManager>(board, "_analysisEngineManager").LocalEngines.FirstOrDefault(e =>
            e.Type == EngineType.Stockfish && File.Exists(e.ExecutablePath))?.ExecutablePath;
        string[] deviations = [
            "e4 c5 Nf3 d6 Rg1",
            "e4 e6 d4 d5 Qh5",
            "e4 c6 d4 d5 Bd3 h6",
            "e4 d5 exd5 Qxd5 Nc3 Qa5 g4",
            "e4 e5 Nf3 Nc6 Bc4 Bc5 Rg1",
            "e4 e5 Nf3 Nc6 Bb5 a6 Ba4 b5 Bb3 h5",
            "d4 d5 c4 e6 Nc3 Nf6 Qd3",
            "d4 Nf6 Bf4 g6 Nd2 h5",
            "c4 e5 Nc3 Nf6 Qb3",
            "Nf3 d5 g3 Nf6 Bg2 c6 c4 Qa5",
            "d4 Nf6 c4 g6 Nc3 Bg7 e4 d6 Bd3 a5",
            "e4 c5 c3 d5 exd5 Qxd5 c4 Qe4+"
        ];
        int checks = 0;
        foreach (var sanLine in deviations)
        {
            var root = new ChessBoard();
            foreach (var san in sanLine.Split(' ')) root.Move(san);
            var view = logic.Invoke(null, [root.ToFen(), 3, CancellationToken.None])!;
            if (Prop(view,"Book") != null) { Console.WriteLine("Still in book: " + sanLine); continue; }
            var job = (Task)buildTour.Invoke(null, [view, 0, engine, CancellationToken.None])!;
            job.GetAwaiter().GetResult();
            var scan = Prop(job,"Result");
            ValidateTour(scan,root);
            string source = (string)Prop(scan,"Source");
            Check(source.Contains(engine == null ? "Analysis unavailable" : "Stockfish"), "Scan source: " + source);
            var starts = ((Array)Prop(scan,"Lines")).Cast<Array>().Select(b => (string)Prop(b.GetValue(1)!, "MoveText")).ToArray();
            Console.WriteLine($"Scan audit: {sanLine} | {source} | {string.Join(" ",starts)}");
            checks++;
        }
        Check(checks >= 8, "Not enough opening deviations");
        int scanCount = 0;
        for (int game = 0; game < 6; game++)
        {
            var gameBoard = new ChessBoard();
            for (int ply = 0; ply < 32; ply++)
            {
                Move[] moves = gameBoard.Moves(false, true);
                if (gameBoard.IsEndGame || moves.Length == 0) break;
                string fen = gameBoard.ToFen();
                var watch = Stopwatch.StartNew();
                object set = logic.Invoke(null, [fen, 3, CancellationToken.None])!;
                times.Add(watch.Elapsed.TotalMilliseconds);
                var examples = ((IEnumerable)Prop(set, "Lessons")).Cast<object>().ToArray();
                if (Prop(set,"Book") is object page)
                {
                    Check(examples.Length == 0, "In-book exercise");
                    foreach (var choice in ((IEnumerable)Prop(page, "Options")).Cast<object>())
                        Check(moves.Any(m => m.San == (string)Prop(choice,"San")), "Illegal book move");
                }
                else
                {
                    Check(examples.Length > 0 && examples.Length <= 5, "No lesson: " + fen);
                    if (Prop(set, "Plans") is Array { Length: > 0 })
                    {
                        if (scanCount == 0)
                        {
                            var offline = (Task)buildTour.Invoke(null, [set, 0, null, CancellationToken.None])!;
                            offline.GetAwaiter().GetResult();
                            var missing = Prop(offline, "Result");
                            Check((string)Prop(missing, "Source") == "Analysis unavailable" &&
                                ((Array)Prop(missing, "Lines")).Length == 0, "Fabricated analysis without an engine");
                        }
                        var job = (Task)buildTour.Invoke(null, [set, 0, engine, CancellationToken.None])!;
                        job.GetAwaiter().GetResult();
                        var tour = Prop(job, "Result");
                        ValidateTour(tour,gameBoard);
                        var routes = (Array)Prop(tour, "Routes");
                        Check(routes.Length == 4, "Missing study route: " + fen);
                        Check(engine == null || ((Array)Prop(tour, "Lines")).Length > 0, "No engine line: " + fen);
                        for (int index = 0; index < routes.Length; index++)
                        {
                            var route = (Array)routes.GetValue(index)!;
                            Check(route.Length >= 2 || (route.Length == 1 && (engine == null ||
                                (index == 3 && (string)Prop(route.GetValue(0)!, "Heading") is
                                    "Only legal move" or "Check the mating line" or "Engine line"))), "Missing follow-up: " + fen);
                            foreach (object scene in route)
                                Check(!string.IsNullOrWhiteSpace((string)Prop(scene, "Text")), "Empty study scene: " + fen);
                        }
                        scanCount++;
                    }
                }
                foreach (var lesson in examples)
                {
                    var example = Prop(lesson, "Example");
                    var san = (string)Prop(example, "San");
                    Check(moves.Any(m => m.San == san), "Illegal example: " + san);
                    var after = ChessBoard.LoadFromFen(fen);
                    after.Move(san);
                    var counter = (string)Prop(example, "Counter");
                    if (counter.Length > 0)
                        Check(after.Moves(false,true).Any(m => m.San == counter), "Illegal reply: " + counter);
                }
                gameBoard.Move(moves[random.Next(moves.Length)]);
            }
        }
        Check(scanCount >= 100, "Insufficient position coverage");
        Console.WriteLine($"Scan audit: {scanCount} out-of-book positions");
        times.Sort();
        Console.WriteLine($"Legal positions: {times.Count}; lesson computation median {times[times.Count/2]:F1}ms, p95 {times[(int)(.95 * times.Count)]:F1}ms");
    }
}
